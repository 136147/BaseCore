using BaseCore.DBCore.Model;
using BaseCore.DBCore.ViewModel;
using Furion.FriendlyException;
using Microsoft.AspNetCore.Mvc.Controllers;
using Microsoft.AspNetCore.Mvc.Infrastructure;
using SqlSugar;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;

namespace BaseCore.Biz.Domain
{
    /// <summary>
    /// 外部接口访问授权（API Token / API Key）服务
    /// </summary>
    /// <remarks>
    /// 参照 AI 服务的 API Key 模式：
    /// <list type="number">
    /// <item>申请：生成明文令牌，只在申请/重新生成的响应里返回一次，库里只存 SHA-256 与前缀；</item>
    /// <item>使用：外部系统带 <c>X-Api-Token</c> 头调用本系统接口，鉴权链（JwtHandler）先校验令牌；</item>
    /// <item>授权：按「控制器:动作」白名单（Scopes）判定，留空即一律拒绝；</item>
    /// <item>生命周期：可设到期时间、可停用、可删除、可重新生成（旧的立即失效）。</item>
    /// </list>
    /// 令牌明文格式：<c>bcak_</c> + 43 位 base64url（32 字节随机数）。
    /// </remarks>
    public class SysApiTokenService
        : BaseServiceT<SysApiToken, SysApiTokenSaveDto, SysApiTokenOutDto, SysApiTokenSearchDto>, ISysApiTokenService
    {
        /// <summary>令牌明文前缀</summary>
        public const string TokenScheme = "bcak_";

        /// <summary>可访问范围的精确语法：*、控制器、控制器:*、控制器:动作、/路径前缀</summary>
        private static readonly Regex ScopeRegex = new(@"^(\*|/[^\s]*|[A-Za-z0-9_\-]+(:([A-Za-z0-9_\-\*]+))?)$", RegexOptions.Compiled);

        /// <summary>编码语法（与「应用配置」一致，小写字母/数字/下划线/中划线）</summary>
        private static readonly Regex CodeRegex = new(@"^[a-z0-9][a-z0-9_\-]*$", RegexOptions.Compiled);

        /// <summary>
        /// 当前请求是不是在为「平台」维护接口令牌
        /// </summary>
        /// <remarks>
        /// 平台页面登录身份的 <c>TenantId</c> 就是 <see cref="BrandingScope.PlatformTenantCode"/>（PLATFORM），
        /// 租户页面则是租户编码，所以用它就能区分两套令牌：
        /// <list type="bullet">
        /// <item><b>平台令牌</b>：只能授权 <c>Plat*</c> 控制器（平台接口），<c>*</c> 表示「全部平台接口」；</item>
        /// <item><b>租户令牌</b>：不能授权 <c>Plat*</c> 控制器（平台接口本来也被 <c>Security:UsePlatApiIsolation</c> 挡住）。</item>
        /// </list>
        /// 保存时按这个模式校验范围，调用时再由 <c>JwtHandler</c> 拦一次，界面与网关两边都不会串。
        /// </remarks>
        private static bool IsPlatformScopeMode =>
            string.Equals(HttpContextHelper.TenantId, BrandingScope.PlatformTenantCode, StringComparison.OrdinalIgnoreCase);

        /// <summary>平台控制器的名字前缀（PlatTenant / PlatRole / PlatApiToken …）</summary>
        public const string PlatformControllerPrefix = "Plat";

        /// <summary>
        /// 「定时任务令牌」的授权标记。
        /// </summary>
        /// <remarks>
        /// 调度服务（BaseCore.JobHost）按任务的 URL 调本系统的业务接口，接口清单没法预先枚举
        /// （任务随时新增），所以用这个固定标记表示「调度身份可访问全部业务接口」。
        /// 勾选它的令牌只由调度服务持有；租户隔离仍按令牌自身的 TenantId 生效，不会跨租户。
        /// </remarks>
        public const string JobScope = "job:*";

        #region 申请 / 重新生成

        /// <summary>
        /// 申请令牌：返回明文（仅此一次）
        /// </summary>
        public async Task<SysApiTokenCreateResult> CreateAsync(SysApiTokenCreateRequest request)
        {
            var save = new SysApiTokenSaveDto
            {
                Code = request.Code,
                Name = request.Name,
                Scopes = request.Scopes,
                ExpireTime = request.ExpireTime,
                AllowIps = request.AllowIps,
                Description = request.Description,
                IsEnabled = true
            };

            var token = NewSecret(out var prefix, out var hash);
            save.SecretPrefix = prefix;
            save.SecretHash = hash;

            var id = await AddRtIdAsync(save);

            return new SysApiTokenCreateResult
            {
                Id = id,
                Code = save.Code,
                Name = save.Name,
                Token = token,
                Scopes = save.Scopes,
                ExpireTime = save.ExpireTime
            };
        }

        /// <summary>
        /// 重新生成令牌：旧的明文立即失效（哈希被替换），其它配置保留
        /// </summary>
        public async Task<SysApiTokenCreateResult> RegenerateAsync(decimal id)
        {
            var row = await DbNow.Queryable<SysApiToken>().ForPlatform()
                .Where(x => x.Id == id && !x.IsDeleted)
                .FirstAsync();

            if (row == null)
            {
                throw Oops.Oh("令牌不存在或已删除。");
            }

            await EnsureInDataScopeAsync(id);

            var token = NewSecret(out var prefix, out var hash);
            await DbNow.Updateable<SysApiToken>()
                .SetColumns(x => x.SecretPrefix == prefix)
                .SetColumns(x => x.SecretHash == hash)
                .Where(x => x.Id == id)
                .ExecuteCommandAsync();

            return new SysApiTokenCreateResult
            {
                Id = row.Id,
                Code = row.Code,
                Name = row.Name,
                Token = token,
                Scopes = row.Scopes,
                ExpireTime = row.ExpireTime
            };
        }

        /// <summary>
        /// 启用 / 停用：给运维做应急处置（停用后令牌立刻不可用，配置、授权范围、历史日志都保留）
        /// </summary>
        public async Task<bool> SetStatusAsync(decimal id, bool enabled)
        {
            var row = await DbNow.Queryable<SysApiToken>().ForPlatform()
                .Where(x => x.Id == id && !x.IsDeleted)
                .FirstAsync();

            if (row == null)
            {
                throw Oops.Oh("令牌不存在或已删除。");
            }

            await EnsureInDataScopeAsync(id);

            // 停用是「把值改成 false」，基类的通用更新会因为 ignoreAllDefaultValue 把 false 当没填，
            // 所以这里单独写列，和 UpdAsync 里的处理一致。
            await DbNow.Updateable<SysApiToken>()
                .SetColumns(x => x.IsEnabled == enabled)
                .Where(x => x.Id == id)
                .ExecuteCommandAsync();

            return true;
        }

        #endregion

        #region 新增 / 修改

        /// <summary>
        /// 新增（通用入口也自动生成密钥，只是明文不回传——界面用 CreateAsync 走「申请」）
        /// </summary>
        public override async Task<bool> AddAsync(SysApiTokenSaveDto data)
        {
            // 通用「新增」入口也生成密钥，只是明文不回传（界面的「申请」走 CreateAsync 拿明文）
            NewSecret(out var prefix, out var hash);
            data.SecretPrefix = prefix;
            data.SecretHash = hash;

            return await base.AddAsync(data);
        }

        /// <summary>
        /// 新增前检查：编码/名称/范围/有效期
        /// </summary>
        protected override async Task<(bool, string)> AddCheckBefore(SysApiTokenSaveDto data)
        {
            NormalizeBasic(data);
            data.Scopes = await CompactScopesAsync(data.Scopes);

            var (valid, message) = ValidateFields(data.Code, data.Name, data.Scopes, data.ExpireTime, data.AllowIps, IsPlatformScopeMode);
            if (!valid)
            {
                return (false, message);
            }

            var exists = await DbNow.Queryable<SysApiToken>().ForPlatform()
                .AnyAsync(x => x.Code == data.Code && x.TenantId == data.TenantId && !x.IsDeleted && x.IsEnabled);

            if (exists)
            {
                return (false, $"应用编码 {data.Code} 已存在，请换一个。");
            }

            return (true, "检查通过");
        }

        /// <summary>
        /// 修改前检查（部分更新时承旧值）
        /// </summary>
        protected override async Task<(bool, string)> UpdCheckBeforeAsync(SysApiTokenSaveDto data)
        {
            var old = await DbNow.Queryable<SysApiToken>().ForPlatform()
                .Where(x => x.Id == data.Id && !x.IsDeleted)
                .FirstAsync();

            if (old == null)
            {
                throw Oops.Oh("令牌不存在或已删除。");
            }

            data.Code = string.IsNullOrWhiteSpace(data.Code) ? old.Code : data.Code.Trim().ToLowerInvariant();
            data.Name = string.IsNullOrWhiteSpace(data.Name) ? old.Name : data.Name.Trim();
            data.Scopes = data.Scopes is null ? old.Scopes : data.Scopes;
            data.AllowIps = data.AllowIps is null ? old.AllowIps : data.AllowIps;
            data.Description = data.Description ?? old.Description;
            // 省略/传 null = 清空到期时间（改回永久有效）；传值则统一成本地时间再校验
            data.ExpireTime = NormalizeExpireTime(data.ExpireTime);
            data.Scopes = await CompactScopesAsync(data.Scopes);

            var (valid, message) = ValidateFields(data.Code, data.Name, data.Scopes, data.ExpireTime, data.AllowIps, IsPlatformScopeMode);
            if (!valid)
            {
                return (false, message);
            }

            var duplicated = await DbNow.Queryable<SysApiToken>().ForPlatform().AnyAsync(x =>
                x.Code == data.Code && x.Id != data.Id && x.TenantId == old.TenantId && !x.IsDeleted && x.IsEnabled);
            if (duplicated)
            {
                return (false, $"应用编码 {data.Code} 已存在，请换一个。");
            }

            return (true, "检查通过");
        }

        /// <summary>
        /// 修改：显式写入「可空/可置零」的列
        /// </summary>
        /// <remarks>
        /// 基类用 <c>IgnoreColumns(ignoreAllNullColumns: true, ignoreAllDefaultValue: true)</c>，
        /// <c>false</c>/<c>0</c>/空串会被当成“没填”，所以「停用」「清空到期时间」这类更新必须自己写列。
        /// </remarks>
        public override async Task<bool> UpdAsync(SysApiTokenSaveDto data)
        {
            var updated = await base.UpdAsync(data);
            if (!updated)
            {
                return false;
            }

            await DbNow.Updateable<SysApiToken>()
                .SetColumns(x => x.IsEnabled == data.IsEnabled)
                .SetColumns(x => x.Scopes == data.Scopes)
                .SetColumns(x => x.ExpireTime == data.ExpireTime)
                .SetColumns(x => x.AllowIps == data.AllowIps)
                .Where(x => x.Id == data.Id)
                .ExecuteCommandAsync();

            return true;
        }

        #endregion

        #region 查询

        /// <summary>
        /// 分页：回填状态文案
        /// </summary>
        public override async Task<PagedRes<SysApiTokenOutDto>> GetPageListAsync(SysApiTokenSearchDto data, bool withTenant = true)
        {
            var page = await base.GetPageListAsync(data, withTenant);
            var now = DateTime.Now;
            foreach (var row in page.Datas)
            {
                row.TokenStatus = !row.IsEnabled
                    ? "已停用"
                    : row.ExpireTime.HasValue && row.ExpireTime.Value <= now ? "已过期" : "正常";
            }

            return page;
        }

        /// <summary>
        /// 可授权的接口清单（供界面勾选；排除令牌管理自身与登录类接口）
        /// </summary>
        public Task<List<SysApiScopeItem>> GetAvailableApisAsync()
        {
            // 排除：令牌管理自身、登录类接口、后台界面专用接口（Ui*）、框架泛型基类
            var skipControllers = new[] { "SysApiToken", "PlatApiToken", "Auth", "PlatAuth", "Captcha", "ExtAppTicket" };
            var skipPrefixes = new[] { "Ui", "BaseModel", "BaseMst" };
            // 平台模式（平台管理员在维护平台令牌）只列平台接口；租户模式排除平台接口
            var platformOnly = IsPlatformScopeMode;

            var list = new List<SysApiScopeItem>();
            try
            {
                var provider = ServiceResolver.Get<IActionDescriptorCollectionProvider>();
                if (provider is null)
                {
                    // 设计时/自检环境没有 ActionDescriptor 集合：返回空清单，而不是抛异常。
                    return Task.FromResult(list);
                }

                foreach (var descriptor in provider.ActionDescriptors.Items.OfType<ControllerActionDescriptor>())
                {
                    if (skipControllers.Any(x => string.Equals(x, descriptor.ControllerName, StringComparison.OrdinalIgnoreCase))
                        || skipPrefixes.Any(x => descriptor.ControllerName.StartsWith(x, StringComparison.OrdinalIgnoreCase)))
                    {
                        continue;
                    }

                    // 平台令牌只看得到平台接口，租户令牌只看得到租户接口
                    var isPlatformApi = descriptor.ControllerName.StartsWith(PlatformControllerPrefix, StringComparison.OrdinalIgnoreCase);
                    if (isPlatformApi != platformOnly)
                    {
                        continue;
                    }

                    var group = descriptor.ControllerTypeInfo.GetCustomAttributes(typeof(System.ComponentModel.DescriptionAttribute), false)
                        .OfType<System.ComponentModel.DescriptionAttribute>()
                        .FirstOrDefault()?.Description ?? descriptor.ControllerName;

                    list.Add(new SysApiScopeItem
                    {
                        Value = $"{descriptor.ControllerName}:{descriptor.ActionName}",
                        Text = $"{group} · {descriptor.ActionName}",
                        Group = group
                    });
                }
            }
            catch
            {
                // 接口清单只是界面辅助，取不到就返回空列表，不影响令牌功能
            }

            // 定时任务令牌：调度侧要按任务配置调任意业务接口，给一个固定范围 job:* 供界面勾选，
            // 勾了它就不用再逐个勾接口（解析见 IsPathAllowed / JwtHandler）。
            list.Add(new SysApiScopeItem
            {
                Value = JobScope,
                Text = "定时任务 · 全部业务接口",
                Group = "定时任务"
            });

            return Task.FromResult(list
                .GroupBy(x => x.Value, StringComparer.OrdinalIgnoreCase)
                .Select(x => x.First())
                .OrderBy(x => x.Group, StringComparer.OrdinalIgnoreCase)
                .ThenBy(x => x.Text, StringComparer.OrdinalIgnoreCase)
                .ToList());
        }

        #endregion

        #region 鉴权（供 JwtHandler 调用）

        /// <summary>
        /// 校验令牌：命中则返回调用身份，未命中返回 null
        /// </summary>
        public async Task<SysApiTokenAuthInfo?> ValidateTokenAsync(string rawToken)
        {
            if (string.IsNullOrWhiteSpace(rawToken) || rawToken.Length is < 10 or > 200)
            {
                return null;
            }

            var hash = Sha256Hex(rawToken.Trim());
            var row = await DbNow.Queryable<SysApiToken>().ForPlatform()
                .Where(x => x.SecretHash == hash && !x.IsDeleted)
                .FirstAsync();

            if (row == null || !row.IsEnabled)
            {
                return null;
            }

            if (row.ExpireTime.HasValue && row.ExpireTime.Value <= DateTime.Now)
            {
                return null;
            }

            return new SysApiTokenAuthInfo
            {
                TokenId = row.Id,
                Code = row.Code,
                Name = row.Name,
                Scopes = row.Scopes,
                AllowIps = row.AllowIps,
                TenantId = row.TenantId,
                CreatedId = row.CreatedId ?? 0
            };
        }

        /// <summary>
        /// 记录一次成功调用（次数 + 最后使用时间），失败不影响请求
        /// </summary>
        public async Task RecordUsageAsync(decimal tokenId)
        {
            try
            {
                var now = DateTime.Now;
                await DbNow.Updateable<SysApiToken>()
                    .SetColumns(x => x.LastUsedTime == now)
                    .SetColumns(x => x.UseCount == x.UseCount + 1)
                    .Where(x => x.Id == tokenId)
                    .ExecuteCommandAsync();
            }
            catch
            {
                // 统计信息写失败不影响业务调用
            }
        }

        /// <summary>
        /// 判断某个接口是否在令牌的授权范围内
        /// </summary>
        public static bool IsPathAllowed(string? scopes, string controller, string action, string path)
        {
            if (string.IsNullOrWhiteSpace(scopes))
            {
                return false;
            }

            var full = $"{controller}:{action}";
            foreach (var raw in scopes.Split(new[] { ',', ';', ' ', '\r', '\n', '\t' }, StringSplitOptions.RemoveEmptyEntries))
            {
                var pattern = raw.Trim();
                if (pattern.Length == 0)
                {
                    continue;
                }

                if (pattern == "*")
                {
                    return true;
                }

                // 定时任务令牌：调度侧要按任务配置调任意业务接口，这里统一放行。
                // 跨租户防护不依赖范围白名单，而是令牌自身的 TenantId（JwtHandler 写入 claim，全局租户过滤器生效）。
                if (string.Equals(pattern, JobScope, StringComparison.OrdinalIgnoreCase))
                {
                    return true;
                }

                // 路径前缀（如 /api/File/）
                if (pattern.StartsWith('/'))
                {
                    var prefix = pattern.TrimEnd('*');
                    if (path.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
                    {
                        return true;
                    }

                    continue;
                }

                var parts = pattern.Split(':');
                if (parts.Length == 1)
                {
                    if (string.Equals(parts[0], controller, StringComparison.OrdinalIgnoreCase))
                    {
                        return true;
                    }

                    continue;
                }

                if (!string.Equals(parts[0], controller, StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                if (parts[1] == "*" || string.Equals(parts[1], action, StringComparison.OrdinalIgnoreCase))
                {
                    return true;
                }
            }

            _ = full;
            return false;        }

        /// <summary>
        /// 是否是「定时任务令牌」（Scopes 里含 <see cref="JobScope"/>）
        /// </summary>
        /// <remarks>
        /// 定时任务是服务端到服务端调用，目标接口由任务配置决定，所以它要越过「平台接口隔离」这类按控制器前缀的静态规则；
        /// 仍然保留 IP 白名单、到期时间、启用状态与租户隔离，不会因此变成无限制令牌。
        /// </remarks>
        public static bool HasJobScope(string? scopes)
        {
            if (string.IsNullOrWhiteSpace(scopes))
            {
                return false;
            }

            foreach (var raw in scopes.Split(new[] { ',', ';', ' ', '\r', '\n', '\t' }, StringSplitOptions.RemoveEmptyEntries))
            {
                if (string.Equals(raw.Trim(), JobScope, StringComparison.OrdinalIgnoreCase))
                {
                    return true;
                }
            }

            return false;
        }

        /// <summary>
        /// 判断来源 IP 是否允许（留空=不限制；支持 10.0.0.* 这样的通配）
        /// </summary>
        public static bool IsIpAllowed(string? allowIps, string? ip)
        {
            if (string.IsNullOrWhiteSpace(allowIps))
            {
                return true;
            }

            if (string.IsNullOrWhiteSpace(ip))
            {
                return false;
            }

            foreach (var raw in allowIps.Split(new[] { ',', ';', ' ', '\r', '\n', '\t' }, StringSplitOptions.RemoveEmptyEntries))
            {
                var pattern = raw.Trim();
                if (pattern.Length == 0)
                {
                    continue;
                }

                if (pattern.EndsWith('*'))
                {
                    if (ip.StartsWith(pattern.TrimEnd('*'), StringComparison.OrdinalIgnoreCase))
                    {
                        return true;
                    }

                    continue;
                }

                if (string.Equals(pattern, ip, StringComparison.OrdinalIgnoreCase))
                {
                    return true;
                }
            }

            return false;
        }

        #endregion

        #region 内部方法

        /// <summary>规范化编码 / 名称 / 到期时间（校验放到压缩范围之后做）</summary>
        private static void NormalizeBasic(SysApiTokenSaveDto data)
        {
            data.Code = string.IsNullOrWhiteSpace(data.Code) ? null : data.Code.Trim().ToLowerInvariant();
            data.Name = string.IsNullOrWhiteSpace(data.Name) ? data.Code : data.Name.Trim();
            data.ExpireTime = NormalizeExpireTime(data.ExpireTime);
        }

        /// <summary>
        /// 压缩授权范围：整模块全选时合并成「控制器:*」
        /// </summary>
        /// <remarks>
        /// <c>Scopes</c> 列是 2000 字符（CodeFirst 只补列不改列，改不长），而可选接口有 200 多个，
        /// 界面上「全选 + 全部移入」之后逐条写「控制器:动作」必然超过 2000 字符，保存就会报「接口范围过长」。
        /// 整模块全选和「控制器:*」本来等价，所以入库前先合并：
        /// <list type="bullet">
        /// <item>出现 <c>*</c> → 只留 <c>*</c>；</item>
        /// <item>某控制器的动作全部被选中 → 换成 <c>控制器:*</c>；</item>
        /// <item><c>控制器:*</c> 与 <c>/路径</c> 这类范围原样保留。</item>
        /// </list>
        /// 输出按字符排序，保证同样输入得到同样字符串（便于比对与排查）。
        /// </remarks>
        private async Task<string?> CompactScopesAsync(string? scopes)
        {
            if (string.IsNullOrWhiteSpace(scopes))
            {
                return scopes;
            }

            var items = scopes
                .Split(new[] { ',', ';', ' ', '\r', '\n', '\t' }, StringSplitOptions.RemoveEmptyEntries)
                .Select(x => x.Trim())
                .Where(x => x.Length > 0)
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToList();

            if (items.Any(x => x == "*"))
            {
                return "*";
            }

            var apis = await GetAvailableApisAsync();
            var available = new Dictionary<string, HashSet<string>>(StringComparer.OrdinalIgnoreCase);
            foreach (var api in apis)
            {
                var parts = api.Value.Split(':', 2);
                if (parts.Length != 2)
                {
                    continue;
                }

                if (!available.TryGetValue(parts[0], out var set))
                {
                    available[parts[0]] = set = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                }

                set.Add(parts[1]);
            }

            var wildcards = new List<string>();
            var others = new List<string>();
            var exact = new Dictionary<string, HashSet<string>>(StringComparer.OrdinalIgnoreCase);

            foreach (var item in items)
            {
                if (item.EndsWith('*'))
                {
                    wildcards.Add(item);
                    continue;
                }

                var parts = item.Split(':', 2);
                if (parts.Length == 2 && available.ContainsKey(parts[0]))
                {
                    if (!exact.TryGetValue(parts[0], out var set))
                    {
                        exact[parts[0]] = set = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                    }

                    set.Add(parts[1]);
                }
                else
                {
                    others.Add(item);
                }
            }

            var merged = new List<string>();
            merged.AddRange(wildcards);
            merged.AddRange(others);

            foreach (var pair in exact)
            {
                if (wildcards.Contains(pair.Key + ":*", StringComparer.OrdinalIgnoreCase))
                {
                    continue;
                }

                var actions = pair.Value;
                if (available.TryGetValue(pair.Key, out var all) && all.Count > 0 && all.All(actions.Contains))
                {
                    merged.Add(pair.Key + ":*");
                }
                else
                {
                    merged.AddRange(actions.Select(action => pair.Key + ":" + action));
                }
            }

            return string.Join(", ", merged.Distinct(StringComparer.OrdinalIgnoreCase).OrderBy(x => x, StringComparer.Ordinal));
        }

        /// <summary>
        /// 到期时间统一成「本地时间」。
        /// </summary>
        /// <remarks>
        /// 接口调用方可能传 UTC（末尾带 Z），界面日期控件给的是「无时区」的本地日期；
        /// 库里存的是本地时间，混着比较会把「今天下午」误判成过去（DateTime 比较不看 Kind）。
        /// </remarks>
        private static DateTime? NormalizeExpireTime(DateTime? value)
        {
            if (!value.HasValue)
            {
                return null;
            }

            var time = value.Value;
            return time.Kind switch
            {
                DateTimeKind.Utc => time.ToLocalTime(),
                DateTimeKind.Unspecified => DateTime.SpecifyKind(time, DateTimeKind.Local),
                _ => time
            };
        }

        /// <summary>字段级校验</summary>
        private static (bool, string) ValidateFields(string? code, string? name, string? scopes, DateTime? expireTime, string? allowIps, bool platformScope)
        {
            if (string.IsNullOrWhiteSpace(code))
            {
                return (false, "应用编码不能为空！");
            }

            if (code.Length > 20 || !CodeRegex.IsMatch(code))
            {
                return (false, "应用编码只能是 20 个字符以内的小写字母、数字、下划线和中划线，且以字母或数字开头！");
            }

            if (string.IsNullOrWhiteSpace(name) || name.Length > 20)
            {
                return (false, "应用名称不能为空且不超过 20 个字符！");
            }

            if (expireTime.HasValue && expireTime.Value <= DateTime.Now)
            {
                return (false, "到期时间必须晚于当前时间！");
            }

            if (!string.IsNullOrWhiteSpace(scopes))
            {
                if (scopes.Length > 2000)
                {
                    return (false, "接口范围过长（最多 2000 字符）：请把整模块选中改成「控制器:*」，或用通配范围。");
                }

                foreach (var item in scopes.Split(new[] { ',', ';', ' ', '\r', '\n', '\t' }, StringSplitOptions.RemoveEmptyEntries))
                {
                    var scope = item.Trim();
                    if (!ScopeRegex.IsMatch(scope))
                    {
                        return (false, $"接口范围 {item} 格式不正确，应为 控制器:动作、控制器:*、* 或 /路径 前缀。");
                    }

                    // 平台 / 租户两套令牌不能互相授权：《平台令牌只能授权平台接口，租户令牌不能授权平台接口》
                    var controller = scope.Split(':', 2)[0];

                    // 定时任务标记例外：它表示「调度身份可以按任务配置调用全部业务接口」，
                    // 既不属于平台也不属于某个控制器，两套令牌都可能带它（实际只由调度宿主持有）。
                    if (string.Equals(scope, JobScope, StringComparison.OrdinalIgnoreCase))
                    {
                        continue;
                    }

                    if (controller == "*" || controller.StartsWith('/'))
                    {
                        continue;
                    }

                    var isPlatformApi = controller.StartsWith(PlatformControllerPrefix, StringComparison.OrdinalIgnoreCase);
                    if (isPlatformApi && !platformScope)
                    {
                        return (false, $"接口范围 {scope} 属于平台接口，租户令牌不能授权。");
                    }

                    if (!isPlatformApi && platformScope)
                    {
                        return (false, $"接口范围 {scope} 不是平台接口，平台令牌只能授权 {PlatformControllerPrefix}* 开头的平台接口。");
                    }
                }
            }

            if (!string.IsNullOrWhiteSpace(allowIps) && allowIps.Length > 500)
            {
                return (false, "允许来源 IP 过长（最多 500 字符）。");
            }

            return (true, "检查通过");
        }

        /// <summary>生成令牌明文 + 前缀 + 哈希</summary>
        private static string NewSecret(out string prefix, out string hash)
        {
            var bytes = RandomNumberGenerator.GetBytes(32);
            var body = Convert.ToBase64String(bytes).TrimEnd('=').Replace('+', '-').Replace('/', '_');
            var token = TokenScheme + body;

            prefix = token.Length <= TokenScheme.Length + 8 ? token : token[..(TokenScheme.Length + 8)];
            hash = Sha256Hex(token);

            return token;
        }

        /// <summary>SHA-256 十六进制小写</summary>
        private static string Sha256Hex(string text)
        {
            var bytes = SHA256.HashData(Encoding.UTF8.GetBytes(text));
            return Convert.ToHexString(bytes).ToLowerInvariant();
        }

        #endregion
    }

    /// <summary>
    /// 外部接口访问授权服务接口
    /// </summary>
    public interface ISysApiTokenService : IBaseServiceT<SysApiToken, SysApiTokenSaveDto, SysApiTokenOutDto, SysApiTokenSearchDto>
    {
        /// <summary>申请令牌（返回明文，仅一次）</summary>
        Task<SysApiTokenCreateResult> CreateAsync(SysApiTokenCreateRequest request);

        /// <summary>重新生成令牌</summary>
        Task<SysApiTokenCreateResult> RegenerateAsync(decimal id);

        /// <summary>启用 / 停用</summary>
        Task<bool> SetStatusAsync(decimal id, bool enabled);

        /// <summary>可授权的接口清单</summary>
        Task<List<SysApiScopeItem>> GetAvailableApisAsync();

        /// <summary>校验令牌（鉴权链使用）</summary>
        Task<SysApiTokenAuthInfo?> ValidateTokenAsync(string rawToken);

        /// <summary>记录一次成功调用</summary>
        Task RecordUsageAsync(decimal tokenId);
    }
}
