using BaseCore.DBCore.Model;
using BaseCore.Redis;
using BaseCore.Redis.Domain;
using Furion;
using Furion.FriendlyException;
using Mapster;
using SqlSugar;
using StackExchange.Redis;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Reflection;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Yitter.IdGenerator;
using Furion.DependencyInjection;

namespace BaseCore.DBCore.Domain
{
    /// <summary>
    /// SysNumberRule服务 — 流水号规则管理 + 分布式流水号生成
    /// </summary>
    [Injection(Proxy = typeof(DlsTranProxy))]
    public class SysNumberRuleService(SequenceService SequenceService): BaseServiceT<SysNumberRule, SysNumberRuleSaveDto, SysNumberRuleOutDto, SysNumberRuleSearchDto>, ISysNumberRuleService
    {
        protected override async Task<(bool, string)> AddCheckBefore(SysNumberRuleSaveDto data)
        {
            var error = Normalize(data);
            if (error is not null)
            {
                return (false, error);
            }

            var exists = await Db.Queryable<SysNumberRule>()
                .Where(x => x.Code == data.Code)
                .WithTenant()
                .NotDel()
                .AnyAsync();

            if (exists)
            {
                return (false, $"规则编码 {data.Code} 已存在！");
            }

            return (true, string.Empty);
        }

        /// <summary>
        /// 修改流水号规则前：同样的规范化校验 + 编码不能与其它规则重复
        /// （规则一旦生成过流水号就不能再改编码，否则序号会从头开始，历史编号直接乱掉）
        /// </summary>
        protected override async Task<(bool, string)> UpdCheckBeforeAsync(SysNumberRuleSaveDto data)
        {
            var error = Normalize(data);
            if (error is not null)
            {
                return (false, error);
            }

            var old = await Db.Queryable<SysNumberRule>().NotDel().Where(x => x.Id == data.Id).WithTenant().FirstAsync();
            if (old is null)
            {
                return (false, "流水号规则不存在或已删除！");
            }

            if (!string.IsNullOrEmpty(old.LastNumber) && !string.Equals(old.Code, data.Code, StringComparison.Ordinal))
            {
                return (false, "该规则已经生成过流水号，不允许修改编码！");
            }

            var duplicated = await Db.Queryable<SysNumberRule>()
                .NotDel()
                .WithTenant()
                .AnyAsync(x => x.Id != data.Id && x.Code == data.Code);

            return duplicated ? (false, $"规则编码 {data.Code} 已存在！") : (true, string.Empty);
        }

        /// <summary>
        /// 规范化并校验规则字段：
        /// 1. 编码必填、去空格转大写（流水号规则编码是业务标识，大小写混用只会让调用方踩坑）；
        /// 2. 名称空则用编码兜底；
        /// 3. SequenceDigit 允许 1~12（这个上限直接决定流水号能不能装下，超了就是溢出错误）；
        /// 4. StartSequence 至少为 1；
        /// 5. DateFormat 就是「号码中间那段日期」，**留空 = 号码里不带日期**，不再按重置类型自动补：
        ///    自动补会让「只想拼 前缀+后缀+序号」的规则凭空多出一段日期（例如 TASK + TASK 变成
        ///    TASK20261111TASK0001）。要带日期就在前缀/后缀里写 {yyyyMMdd} 占位符，或显式填日期格式。
        ///    也不能把 null 归一成空串——更新走的是「null 不写库」的补丁语义，归一了会把别的调用
        ///    没带这个字段时的已配日期清掉。
        /// </summary>
        private static string? Normalize(SysNumberRuleSaveDto data)
        {
            data.Code = data.Code?.Trim().ToUpperInvariant();
            if (string.IsNullOrWhiteSpace(data.Code))
            {
                return "规则编码不能为空！";
            }

            if (string.IsNullOrWhiteSpace(data.Name))
            {
                data.Name = data.Code;
            }

            if (data.SequenceDigit <= 0)
            {
                data.SequenceDigit = 6;
            }

            if (data.SequenceDigit > 12)
            {
                return "流水号位数不能超过 12 位！";
            }

            if (data.StartSequence < 1)
            {
                data.StartSequence = 1;
            }

            // 只清理显式传上来的空白的日期格式（"  " → 空串），null 保持 null（不写库）
            if (data.DateFormat is not null)
            {
                data.DateFormat = data.DateFormat.Trim();
            }

            // DateFormat 不再按重置类型补默认值：留空就是「号码里不带日期」。
            // （重置周期与号码里是否带日期是两件事：每日重置但不带日期，跨天号码会重复，由调用方自行决定。）
            data.Prefix ??= string.Empty;
            data.Suffix ??= string.Empty;
            data.Description ??= string.Empty;

            // 前后缀里的占位符要能在保存时就被拦下：要么是合法的时间格式（{yyyyMMdd}），
            // 要么是合法参数名（{PARTCODE}），写成 {yyyyyyy} / {P-ART} 这种坏格式，等到生成流水号时才报错，
            // 用户根本不知道是哪条规则坏了。
            var prefixError = ValidateTokens(data.Prefix, "前缀");
            if (prefixError is not null)
            {
                return prefixError;
            }

            return ValidateTokens(data.Suffix, "后缀");
        }

        /// <summary>
        /// 前后缀里的占位符统一按 <c>{xxx}</c> 识别，分两类：
        /// 1. <b>时间占位符</b>：<c>{yyyyMMdd}</c>、<c>{yyyyHHmm}</c>、<c>{yyyy年MM月}</c> 等，
        ///    花括号内按 .NET 的日期时间格式字符串解析（DateTime.ToString(format)）；
        /// 2. <b>外部参数占位符</b>：<c>{PARTCODE}</c>、<c>{ORDERNO}</c> 等，花括号内是参数名，
        ///    生成时由调用方通过 <c>Params</c> 字典逐项供值（如 {"PARTCODE":"TESTPARCODE"}）。
        /// </summary>
        private static readonly Regex DateTokenRegex = new(@"\{([^{}]*)\}", RegexOptions.Compiled);

        /// <summary>外部参数名：字母/下划线开头，只允许字母、数字、下划线（如前缀 DDD{PARTCODE} 里的 PARTCODE）</summary>
        private static readonly Regex ParamNameRegex = new(@"^[A-Za-z_][A-Za-z0-9_]*$", RegexOptions.Compiled);

        /// <summary>
        /// 时间占位符里允许出现的字符：.NET 自定义日期格式符 + 常见分隔符 + 中文字段。
        /// 占位符里一旦出现其它字符（例如 <c>{PARTCODE}</c> 的 P、<c>{ORDERNO}</c> 的 O），就按外部参数处理。
        /// 不能只靠「DateTime.ToString 是否抛异常」来区分：ToString("PARTCODE") 会把不认识的字母原样输出、并不抛错，
        /// 那样参数占位符会被当成固定文字，永远替换不进去。
        /// </summary>
        private const string DateFormatCharSet = "yMdHhmsftzKFg -/.,:年月日时分秒";

        /// <summary>
        /// 判断 <c>{...}</c> 里的内容是不是时间格式：只允许日期格式符/分隔符/中文字段，
        /// 至少含一个格式符，且能按 .NET 日期格式成功格式化（防止引号不配对之类的非法写法）。
        /// </summary>
        private static bool IsDateToken(string token)
        {
            if (string.IsNullOrEmpty(token))
            {
                return false;
            }

            var hasSpecifier = false;
            foreach (var c in token)
            {
                if ("yMdHhmsftzKFg".IndexOf(c) >= 0)
                {
                    hasSpecifier = true;
                }
                else if (DateFormatCharSet.IndexOf(c) < 0)
                {
                    return false;
                }
            }

            if (!hasSpecifier)
            {
                return false;
            }

            try
            {
                _ = DateTime.Now.ToString(token, CultureInfo.InvariantCulture);
                return true;
            }
            catch (FormatException)
            {
                return false;
            }
        }

        /// <summary>
        /// 展开前后缀里的占位符：
        /// <c>{yyyyMMdd}</c> → <c>20261101</c>、<c>{yyyyHHmm}</c> → <c>20261430</c>（14:30）；
        /// 外部参数 <c>{PARTCODE}</c> → 参数字典里的值（显式传参优先，同名参数可以覆盖日期格式）；
        /// 未供值的外部参数原样保留 <c>{PARTCODE}</c>，由 <see cref="EnsureParamsProvided"/> 在生成前拦住。
        /// </summary>
        private static string ExpandTokens(string? template, DateTime now, IReadOnlyDictionary<string, string>? parameters)
        {
            if (string.IsNullOrEmpty(template))
            {
                return string.Empty;
            }

            return DateTokenRegex.Replace(template, match =>
            {
                var token = match.Groups[1].Value;
                if (string.IsNullOrEmpty(token))
                {
                    return match.Value;
                }

                // 显式传参优先：调用方给了同名参数就按参数值替换（即使写法恰好是日期格式）
                if (parameters is not null && parameters.TryGetValue(token, out var value))
                {
                    return value;
                }

                if (!IsDateToken(token))
                {
                    return match.Value;
                }

                try
                {
                    return now.ToString(token, CultureInfo.InvariantCulture);
                }
                catch (FormatException)
                {
                    return match.Value;
                }
            });
        }

        /// <summary>收集前后缀里需要外部供值的参数名（非时间占位符），去重且保留出现顺序</summary>
        private static List<string> CollectParamNames(params string?[] templates)
        {
            var names = new List<string>();
            foreach (var template in templates)
            {
                if (string.IsNullOrEmpty(template))
                {
                    continue;
                }

                foreach (var match in DateTokenRegex.Matches(template).Cast<Match>())
                {
                    var token = match.Groups[1].Value;
                    if (string.IsNullOrWhiteSpace(token) || IsDateToken(token))
                    {
                        continue;
                    }

                    if (!names.Contains(token, StringComparer.OrdinalIgnoreCase))
                    {
                        names.Add(token);
                    }
                }
            }

            return names;
        }

        /// <summary>生成前校验：规则里声明的参数必须逐个供值，缺一个都不生成（避免产出 DDD{PARTCODE}000001 这种残缺号码）</summary>
        private static void EnsureParamsProvided(SysNumberRule rule, IReadOnlyDictionary<string, string> parameters)
        {
            foreach (var name in CollectParamNames(rule.Prefix, rule.Suffix))
            {
                if (!parameters.TryGetValue(name, out var value) || string.IsNullOrWhiteSpace(value))
                {
                    throw Oops.Oh($"流水号参数 {{{name}}} 未提供值，请在生成时输入参数值！");
                }
            }
        }

        /// <summary>
        /// 把外部输入参数（<c>object?</c>，约定为字典形式）转换成 KeyValue 字典。
        /// 支持：<c>IDictionary&lt;string, string&gt;</c>、<c>IDictionary&lt;string, object&gt;</c>、匿名对象、
        /// System.Text.Json 反序列化后的 <c>JsonElement</c> 对象、JSON 字符串；默认空（null）→ 空字典。
        /// </summary>
        private static Dictionary<string, string> ResolveParams(object? parameters)
        {
            var result = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            switch (parameters)
            {
                case null:
                    return result;

                case JsonElement element:
                    // MVC（System.Text.Json）把 object 属性绑定成 JsonElement：
                    //   {"PARTCODE":"X"}          → Object，直接取键值
                    //   "{\"PARTCODE\":\"X\"}"    → String，再解析一次
                    //   null                      → Null/Undefined，按空参数处理
                    switch (element.ValueKind)
                    {
                        case JsonValueKind.Object:
                            foreach (var property in element.EnumerateObject())
                            {
                                if (!string.IsNullOrWhiteSpace(property.Name))
                                {
                                    result[property.Name.Trim()] = JsonValueToText(property.Value);
                                }
                            }

                            return result;

                        case JsonValueKind.Null or JsonValueKind.Undefined:
                            return result;

                        case JsonValueKind.String:
                            return ParseJsonParams(element.GetString());

                        default:
                            throw Oops.Oh("参数必须是字典形式（{\"名称\":\"值\"}）！");
                    }

                case IDictionary<string, string> textMap:
                    foreach (var pair in textMap)
                    {
                        if (!string.IsNullOrWhiteSpace(pair.Key))
                        {
                            result[pair.Key.Trim()] = pair.Value ?? string.Empty;
                        }
                    }

                    return result;

                case IDictionary<string, object?> objectMap:
                    foreach (var pair in objectMap)
                    {
                        if (!string.IsNullOrWhiteSpace(pair.Key))
                        {
                            result[pair.Key.Trim()] = pair.Value?.ToString() ?? string.Empty;
                        }
                    }

                    return result;

                case string json:
                    return ParseJsonParams(json);
                default:
                    // 匿名对象等：按公共可读属性转成字典（从代码里直接调用服务时常用）
                    foreach (var property in parameters.GetType().GetProperties(BindingFlags.Public | BindingFlags.Instance))
                    {
                        if (!property.CanRead || property.GetIndexParameters().Length > 0)
                        {
                            continue;
                        }

                        result[property.Name] = Convert.ToString(property.GetValue(parameters), CultureInfo.InvariantCulture) ?? string.Empty;
                    }

                    return result;
            }
        }

        /// <summary>
        /// 解析 JSON 字符串形式的参数字典（如 <c>{"PARTCODE":"TESTPARCODE"}</c>）。
        /// </summary>
        private static Dictionary<string, string> ParseJsonParams(string? json)
        {
            if (string.IsNullOrWhiteSpace(json))
            {
                return new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            }

            try
            {
                using var document = JsonDocument.Parse(json);
                return ResolveParams(document.RootElement);
            }
            catch (JsonException)
            {
                throw Oops.Oh("参数不是合法的 JSON 字典！");
            }
        }

        private static string JsonValueToText(JsonElement value)
        {
            return value.ValueKind switch
            {
                JsonValueKind.String => value.GetString() ?? string.Empty,
                JsonValueKind.Null or JsonValueKind.Undefined => string.Empty,
                JsonValueKind.Number or JsonValueKind.True or JsonValueKind.False => value.ToString(),
                _ => value.GetRawText(),
            };
        }

        /// <summary>
        /// 「日期/时间分量」格式符：年 y、月 M、日 d、时 H/h、分 m、秒 s。
        /// 用小写 s/m/h 与 y/M/d 一起组成集合（.NET 区分大小写，无需额外处理）。
        /// </summary>
        private const string DateComponentCharSet = "yMdHhms";

        /// <summary>
        /// 判断时间占位符里是否含真正的日期/时间分量。
        /// 只有小数秒 <c>{FFF}</c>/<c>{fff}</c>、纪元 <c>{gg}</c>、时区 <c>{zzz}</c>/<c>{K}</c>、上午下午 <c>{tt}</c>
        /// 这类「修饰符」没有分量，不能代表一整段日期，否则后缀 <c>F{FFF}</c> 会把 DateFormat 的日期段整个吞掉（号码里丢日期）。
        /// </summary>
        private static bool HasDateComponent(string token)
        {
            foreach (var c in token)
            {
                if (DateComponentCharSet.IndexOf(c) >= 0)
                {
                    return true;
                }
            }

            return false;
        }

        /// <summary>
        /// 前后缀里出现时间占位符时，日期段就由占位符负责，不再额外拼 DateFormat 那一段（否则会出现两段日期）。
        /// 两个条件都要满足：① 是时间占位符（<c>{PARTCODE}</c> 这类参数占位符不算，否则带参数的前缀会把日期段整个吞掉）；
        /// ② 含真正的日期/时间分量（纯 <c>{FFF}</c> 这类小数秒不算，否则日期段会被吞掉、号码里没有日期）。
        /// </summary>
        private static bool HasDateToken(string? template)
            => !string.IsNullOrEmpty(template)
               && DateTokenRegex.Matches(template).Cast<Match>()
                   .Any(m => IsDateToken(m.Groups[1].Value) && HasDateComponent(m.Groups[1].Value));

        /// <summary>把规则的日期格式片段按当前时间格式化；格式为空返回空串，非法格式也不让生成直接崩掉</summary>
        private static string FormatDatePart(string? format, DateTime now)
        {
            if (string.IsNullOrWhiteSpace(format))
            {
                return string.Empty;
            }

            try
            {
                return now.ToString(format, CultureInfo.InvariantCulture);
            }
            catch (FormatException)
            {
                return string.Empty;
            }
        }

        /// <summary>
        /// 校验前后缀里的占位符：要么是合法的时间格式（{yyyyMMdd}），要么是合法的参数名（{PARTCODE}）。
        /// 保存规则时就拦下 <c>{yyyyyyy}</c> / <c>{P-ART}</c> 这类写坏的占位符，避免生成时才报错、还看不出是哪条规则。
        /// </summary>
        private static string? ValidateTokens(string? template, string fieldName)
        {
            if (string.IsNullOrEmpty(template))
            {
                return null;
            }

            foreach (var match in DateTokenRegex.Matches(template).Cast<Match>())
            {
                var token = match.Groups[1].Value;
                if (string.IsNullOrWhiteSpace(token))
                {
                    return $"{fieldName}里的占位符 {{}} 不能为空！";
                }

                if (IsDateToken(token) || ParamNameRegex.IsMatch(token))
                {
                    continue;
                }

                return $"{fieldName}里的占位符 {{{token}}} 既不是合法的 .NET 日期格式（如 yyyyMMdd），也不是合法的参数名（字母/下划线开头，只能字母、数字、下划线）！";
            }

            return null;
        }

        /// <summary>
        /// 预览流水号：不占序号、不写 Redis、不改规则表，只按当前时间把前后缀与序号拼一遍。
        /// </summary>
        public NumberPreviewResult Preview(NumberPreviewRequest data)
        {
            var result = new NumberPreviewResult();
            if (data is null)
            {
                result.Error = "请求参数不能为空！";
                return result;
            }

            var prefixError = ValidateTokens(data.Prefix, "前缀");
            if (prefixError is not null)
            {
                result.Error = prefixError;
                return result;
            }

            var suffixError = ValidateTokens(data.Suffix, "后缀");
            if (suffixError is not null)
            {
                result.Error = suffixError;
                return result;
            }

            var digit = data.SequenceDigit is <= 0 or > 12 ? 6 : data.SequenceDigit;
            var start = data.StartSequence < 1 ? 1 : data.StartSequence;
            var now = DateTime.Now;

            // 外部参数：{PARTCODE} 这类非时间占位符按 data.Params 的字典值展开；
            // Parameters 回给界面，用于“生成”弹窗自动预填参数名称列（参数值由用户逐行输入）。
            var parameters = ResolveParams(data.Params);
            result.Parameters = CollectParamNames(data.Prefix, data.Suffix);

            result.Prefix = ExpandTokens(data.Prefix, now, parameters);
            // 前后缀里已经有日期占位符时，不再重复拼 DateFormat 的日期段
            var affixHasDate = HasDateToken(data.Prefix) || HasDateToken(data.Suffix);
            result.DatePart = affixHasDate ? string.Empty : FormatDatePart(data.DateFormat, now);
            result.Suffix = ExpandTokens(data.Suffix, now, parameters);
            result.Sample = $"{result.Prefix}{result.DatePart}{result.Suffix}{start.ToString(CultureInfo.InvariantCulture).PadLeft(digit, '0')}";
            return result;
        }

        /// <summary>
        /// 根据规则编码生成流水号（分布式并发安全）
        ///
        /// 并发保障：
        ///   - 外层：[DlsTranLock("NumberGen:{ruleCode}:{TenantId}")] 按 编号+租户 串行化请求
        ///   - 内层：Redis Lua 脚本原子执行 INCRBY + EXPIRE
        ///   - 溢出校验：SequenceDigit 范围检查，超出提示用户修改规则
        ///   - 不依赖 SysNumberLog 获取序号，SysNumberLog 仅作审计日志
        ///
        /// Key 设计（按重置类型分区）：
        ///   Daily:   number:seq:{tenant}:{code}:{yyyyMMdd}
        ///   Monthly: number:seq:{tenant}:{code}:{yyyyMM}
        ///   Yearly:  number:seq:{tenant}:{code}:{yyyy}
        ///   None:    number:seq:{tenant}:{code}
        /// </summary>
        /// <param name="code">规则编码</param>
        /// <param name="count">生成数量，默认1</param>
        /// <returns>生成的流水号列表</returns>
        /// <summary>单次生成数量上限：不设固定上限（界面显示「1 - N 个」），
        /// 真正的容量由规则「序号位数」决定（例如 9 位最多 999,999,999），越界会抛「流水号超出范围」。</summary>
        public const int MaxGenerateCount = int.MaxValue;

        /// <summary>
        /// 号码明细的铺开阈值：超过它就不再构造 <c>Numbers</c> 数组，只返回起止号码。
        /// <para>每个号码是十几字符的字符串，1000 万个约 170MB，铺开既撑爆响应体也撑爆内存；
        /// 阈值内的列表仍然照旧返回，超过后由调用方按「起始号 + 数量」自己推算——
        /// 号码在 Redis 里是 INCRBY 原子占用的，跳过的明细同样真实占号、不会重号。</para>
        /// </summary>
        private const int MaxMaterializeCount = 100_000;

        /// <summary>
        /// 启用 / 停用规则：停用只是不再允许取号，历史号码、当前序号、日志全部保留。
        /// <para>取号侧 <see cref="GenerateAsync"/> 对停用规则会直接回「已停用」，
        /// 不会再落到「规则不存在」，避免调用方去查编码写错没写错。</para>
        /// </summary>
        public async Task<bool> SetStatusAsync(decimal id, bool enabled)
        {
            var row = await DbNow.Queryable<SysNumberRule>()
                .WithTenant()
                .Where(x => x.Id == id && !x.IsDeleted)
                .FirstAsync();

            if (row == null)
            {
                throw Oops.Oh("流水号规则不存在或已删除！");
            }

            // 停用是把值改成 false：基类通用更新会把默认值当「没填」忽略，所以这里显式写列。
            await DbNow.Updateable<SysNumberRule>()
                .SetColumns(x => x.IsEnabled == enabled)
                .Where(x => x.Id == id)
                .ExecuteCommandAsync();

            return true;
        }

        [DlsTranLock(key: "NumberDls服务内部:{data.Code}:{TenantId}", Tran = true, Wait = true)]
        public async Task<NumberSequenceOutDto> GenerateAsync(NumberSequenceReqDto data)
        {
            var result = new NumberSequenceOutDto();
            var count = data.Count;
            var code = data.Code?.Trim().ToUpperInvariant() ?? string.Empty;
            if (data.Count < 1)
            {
                throw Oops.Oh("生成数量必须大于0！");
            }

            if (data.Count > MaxGenerateCount)
            {
                throw Oops.Oh($"单次最多生成 {MaxGenerateCount} 个流水号！");
            }
            // 1. 查询规则
            // 编码按「忽略大小写」比对：规则保存时会被 Normalize 收敛成大写，但老数据/种子可能是小写
            // （sys_api_token），而调用方手输的是大写，直接等值比对就会报「规则不存在」。
            // 单个租户的规则通常只有几条，取回来在内存里比，避免依赖 SqlSugar 对 upper() 的翻译。
            // 停用的规则也要取回来：只有在内存里认出它，才能回「规则已停用」这句明确的话。
            // 用 IsActived() 在 SQL 里过滤掉的话，停用规则会落到下面那句「不存在」，调用方会去查编码拼写。
            var tenantRules = await Db.Queryable<SysNumberRule>()
                .NotDel()
                .WithTenant()
                .ToListAsync();

            var rule = tenantRules.FirstOrDefault(x =>
                string.Equals(x.Code?.Trim(), code, StringComparison.OrdinalIgnoreCase));

            if (rule == null)
            {
                throw Oops.Oh($"流水号规则 {code} 不存在！");
            }

            if (!rule.IsEnabled)
            {
                throw Oops.Oh($"流水号规则 {code} 已停用，请先在「流水号规则」里启用后再取号！");
            }

            // 库里的编码是唯一权威：Redis 键、日志都用它，大小写不同的调用才不会劈成两个号段
            code = rule.Code?.Trim() ?? code;

            // 外部参数：规则前后缀里的 {参数名}（如 DDD{PARTCODE}）必须由调用方逐项供值。
            // 缺任何一个都直接报错，不能生成出 DDD{PARTCODE}000001 这种残缺号码。
            var parameters = ResolveParams(data.Params);
            EnsureParamsProvided(rule, parameters);

            var now = Db.GetDate();
            // 取实际作用域的租户：平台在「基础数据」页替模板租户取号时，ActTenantId=BASEDATA，
            // 用 TenantId 会把 Redis 序列键和审计日志记到平台自己名下，号段却给模板租户用。
            var tenantId = HttpContextHelper.DataTenantId;

            // 2. 构建 Redis Key（按重置类型决定日期粒度）
            //    2026-11：加应用前缀（AppKeyScope），同机多应用共库时不会抢同一个号段。
            var datePart = GetDatePart(now, rule.ResetType, rule.DateFormat ?? "yyyyMMdd");
            var redisKey = AppKeyScope.Scope($"number:seq:{tenantId}:{code}:{datePart}");

            // 3. 数据库侧的“已知最大裸序号”：Redis 序列键被删掉（或换了 Redis 实例/库）时用它垫底续号。
            //    不垫底的话 Lua 里的 INCRBY 会从 1 重新开始，界面表现就是“号回到 1 了”。
            var dbSeedRaw = GetDbSeedSeqRaw(rule, now);

            // 4. 溢出校验：当前序号 + 生成数量是否超过 SequenceDigit 允许的最大值。
            //    当前序号取「Redis 现有值」与「数据库最大值」中较大者，两边一起看才不会漏判。
            var maxSeq = (long)Math.Pow(10, rule.SequenceDigit) - 1;
            var redisValue = await SequenceService.GetStringAsync(redisKey);
            var currentRaw = Math.Max((long)redisValue.ToDecimalN(), dbSeedRaw);
            var projectedEnd = currentRaw + count + rule.StartSequence - 1;
            if (projectedEnd > maxSeq)
            {
                throw Oops.Oh(
                    $"流水号超出范围！当前序号 {currentRaw + rule.StartSequence - 1}，" +
                    $"本次请求 {count} 个，预计到达 {projectedEnd}，" +
                    $"最大允许 {maxSeq}。请修改规则 （流水号位数）或 （重置类型）！");
            }

            // 5. Lua 脚本原子执行「按种子垫底 + INCRBY + EXPIRE」
            var endSeqRaw = await SequenceService.IncrWithSeedAndExpireAsync(redisKey, count, GetTtlSeconds(rule.ResetType), dbSeedRaw);

            // 5. 计算实际序号（考虑 StartSequence 偏移）
            // rawEndSeq 是纯 INCRBY 结果（从1开始），需加上 StartSequence-1 的偏移
            var startSeq = endSeqRaw - count + rule.StartSequence;

            // 6. 构建流水号列表
            // 前后缀都支持 .NET 日期占位符（{yyyyMMdd}、{yyyyHHmm}…），中间保留规则的日期格式片段，
            // 这样“日期落在序号前还是后”“要不要带时分”都能由使用者决定；
            // 前后缀里已经带了日期占位符时，中间的日期段让位（否则同一个日期会出现两遍）。
            var affixHasDate = HasDateToken(rule.Prefix) || HasDateToken(rule.Suffix);
            var dateStr = affixHasDate ? string.Empty : FormatDatePart(rule.DateFormat, now);
            var prefix = $"{ExpandTokens(rule.Prefix, now, parameters)}{dateStr}{ExpandTokens(rule.Suffix, now, parameters)}";

            // 号码串 = 前缀 + 补齐位数的纯序号；先算首尾两个，明细列表按阈值决定是否铺开。
            string BuildNumber(long seq) => $"{prefix}{seq.ToString().PadLeft(rule.SequenceDigit, '0')}";

            var firstNumber = BuildNumber(startSeq);
            var lastNumber = BuildNumber(startSeq + count - 1L);

            var numbers = new List<string>();
            if (count <= MaxMaterializeCount)
            {
                numbers = new List<string>(count);
                for (var i = 0; i < count; i++)
                {
                    numbers.Add(BuildNumber(startSeq + i));
                }
            }

            // 7. 记录审计日志到 SysNumberLog
            var logEntity = new SysNumberLog
            {
                Id = YitIdHelper.NextId(),
                RuleCode = code,
                StartNumber = firstNumber,
                EndNumber = lastNumber,
                Nums = count,
                CreatedId = UserContextService.UserId,
                TenantId = tenantId,
            };
            await DbNow.Insertable(logEntity).ExecuteCommandAsync();

            // 8. 回写规则表（LastNumber + NowSeq，用于展示和 Redis 故障时的降级恢复）
            //    必须按主键回写：Updateable 不吃租户全局过滤器，只按 Code 过滤会把这个租户的
            //    取号结果写进所有租户的同编码规则行（BASEDATA/G2/TEST2 的计数器会一起被顶到高位，
            //    「基础数据」页看上去就像在读 DEFAULT 的数据）。
            await DbNow.Updateable<SysNumberRule>()
                .SetColumns(x => new SysNumberRule
                {
                    LastNumber = lastNumber,
                    NowSeq = (int)endSeqRaw,
                })
                .Where(x => x.Id == rule.Id)
                .ExecuteCommandAsync();

            result.Code = code;
            result.Count = count;
            result.StartSeq = startSeq;
            result.StartNumber = firstNumber;
            result.EndNumber = lastNumber;
            result.Numbers = numbers;
            result.NumbersTruncated = count > MaxMaterializeCount;

            return result;
        }

        /// <summary>
        /// 数据库侧已知的最大裸序号（不含 <see cref="SysNumberRule.StartSequence"/> 偏移），
        /// 用于 Redis 序列键丢失后恢复续号：每次生成都会把裸序号写回规则表的 <c>NowSeq</c>，
        /// 所以它天然就是“数据库里已知的最大序号”，和 Redis 里的值取最大即可。
        /// <para>
        /// 不从 <c>LastNumber</c>/日志的 <c>EndNumber</c> 反推序号：那是“前缀+日期+序号”拼出来的字符串，
        /// 后缀里带日期数字（如 <c>GG{MMdd}</c>）时结尾连续数字会把日期也算进去（实测 0002 位号被读成 11020002）。
        /// 对「每日/每月/每年重置」的规则，只有最近一次生成落在当前周期内才采信 <c>NowSeq</c>，
        /// 否则周期一换本来就该从起始号重新开始。
        /// </para>
        /// </summary>
        private static long GetDbSeedSeqRaw(SysNumberRule rule, DateTime now)
        {
            if (!IsSamePeriod(rule.UpdatedTime, now, rule.ResetType))
            {
                return 0;
            }

            return Math.Max(rule.NowSeq, 0);
        }


        /// <summary>
        /// 取重置周期的起点；「不重置」返回 null（表示不限时间）
        /// </summary>
        private static DateTime? GetPeriodStart(DateTime now, ResetTypeEnum resetType)
        {
            return resetType switch
            {
                ResetTypeEnum.Daily => now.Date,
                ResetTypeEnum.Monthly => new DateTime(now.Year, now.Month, 1),
                ResetTypeEnum.Yearly => new DateTime(now.Year, 1, 1),
                _ => null
            };
        }

        /// <summary>
        /// 判断某个时间点是否落在 <paramref name="now"/> 所属的重置周期内
        /// </summary>
        private static bool IsSamePeriod(DateTime? time, DateTime now, ResetTypeEnum resetType)
        {
            if (resetType == ResetTypeEnum.None)
            {
                return true;
            }

            if (!time.HasValue)
            {
                return false;
            }

            return GetPeriodStart(time.Value, resetType) == GetPeriodStart(now, resetType);
        }

        /// <summary>
        /// 根据重置类型获取 Redis Key 中的日期部分
        /// </summary>
        private static string GetDatePart(DateTime now, ResetTypeEnum resetType, string dateFormat)
        {
            return resetType switch
            {
                ResetTypeEnum.Daily => now.ToString("yyyyMMdd"),
                ResetTypeEnum.Monthly => now.ToString("yyyyMM"),
                ResetTypeEnum.Yearly => now.ToString("yyyy"),
                _ => dateFormat  // None: 永不重置，使用固定后缀
            };
        }

        /// <summary>
        /// Redis Key 的 TTL（秒），略大于重置周期，留缓冲防时区偏差
        /// </summary>
        private static int GetTtlSeconds(ResetTypeEnum resetType)
        {
            return resetType switch
            {
                ResetTypeEnum.Daily => 172800,       // 2 天
                ResetTypeEnum.Monthly => 2764800,    // 32 天
                ResetTypeEnum.Yearly => 31708800,    // 367 天
                _ => 0                               // 不过期
            };
        }
    }

    /// <summary>
    /// 流水号服务
    /// </summary>
    public interface ISysNumberRuleService  : IBaseServiceT<SysNumberRule, SysNumberRuleSaveDto, SysNumberRuleOutDto, SysNumberRuleSearchDto>
    {
        [DlsTranLock(key: "NumberDls:{data.Code}:{TenantId}", Tran = true)]
        Task<NumberSequenceOutDto> GenerateAsync(NumberSequenceReqDto data);

        /// <summary>
        /// 预览流水号：展开前后缀里的 .NET 日期占位符后拼一个示例，不占用序列号
        /// </summary>
        NumberPreviewResult Preview(NumberPreviewRequest data);

        /// <summary>
        /// 启用 / 停用规则（停用后 <see cref="GenerateAsync"/> 直接拒绝取号，历史数据全部保留）
        /// </summary>
        Task<bool> SetStatusAsync(decimal id, bool enabled);
        // 其他需要对外暴露的方法也可以在此声明
    }

}
