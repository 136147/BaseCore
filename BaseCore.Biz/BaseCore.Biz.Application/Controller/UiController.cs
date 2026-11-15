using SqlSugar;
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.ComponentModel;
using System.Linq;
using System.Reflection;
using System.Threading.Tasks;
using BaseCore.DBCore.Model;
using BaseCore.DBCore.Method;
using BaseCore.DBCore.ViewModel;

namespace BaseCore.Biz.Application.Controller
{
    /// <summary>
    /// 后台界面运行信息
    /// </summary>
    /// <remarks>
    /// 登录页也要能读（标题/租户下拉/字段元数据），所以整类匿名；
    /// 只暴露“界面渲染要用”的元数据，不返回任何业务数据行。
    /// 动作名都不带 Get/List/Add/Upd/Del 前缀，不会被权限码约定拦下。
    /// </remarks>
    [ApiDescriptionSettings("系统服务", Tag = "界面配置", Description = "后台界面品牌与运行信息")]
    public class UiController(ISqlSugarClient Db) : IDynamicApiController
    {
        private static readonly ConcurrentDictionary<string, List<UiFieldMeta>> FieldCache = new(StringComparer.OrdinalIgnoreCase);

        /// <summary>
        /// 会话探活：界面登录页「按设备自动恢复登录」用它确认这个令牌是不是还在线。
        /// </summary>
        /// <remarks>
        /// 类级 <c>[AllowAnonymous]</c> 被这里的 <c>[Authorize]</c> 覆盖——必须走鉴权，
        /// 因为鉴权判定就是「Redis 登录缓存还在、且缓存里的令牌与请求令牌一致」，
        /// 所以 200 = 确实在线（可以跳过登录页），401 = 已被踢下线或令牌已作废（必须回登录页）。
        /// </remarks>
        [HttpPost]
        [Authorize]
        public bool SessionAlive() => true;

        /// <summary>
        /// 读取界面品牌与运行信息（标题 / Logo / 主色 / 路由前缀 / 版本号）
        /// </summary>
        /// <returns></returns>
        [HttpPost]
        [AllowAnonymous]
        public UiProfileOut Profile(UiProfileIn? request = null)
        {
            // 品牌信息优先取数据库（平台配置里 ui.* 这几行，可在“平台配置”页面直接改），
            // 数据库没有对应行时回落到 appsettings 的 Ui 段，保证开箱即用。
            var branding = ReadBranding();

            // 租户配置优先：登录页可以把选中的租户编码传进来（此时还没有登录态），
            // 已登录的租户用户在没传时按自己的租户编码取。
            var tenantCode = ResolveTenantCode(request?.TenantId);
            var tenantBranding = string.IsNullOrWhiteSpace(tenantCode)
                ? new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
                : ReadTenantBranding(Db, tenantCode!);

            var useTenant = tenantBranding.Count > 0;

            // 租户侧不沿用平台配置：租户没配的项一律走默认值（appsettings 的 Ui 段兜底），
            // 否则平台改个名字会把所有租户的界面一起改掉，租户会以为自己配了。
            var defaultTitle = AppSettingsConfigHelper.UiTitle;
            var defaultLogo = AppSettingsConfigHelper.UiLogo ?? string.Empty;
            var defaultFooter = AppSettingsConfigHelper.UiFooter ?? string.Empty;
            var defaultPrimaryColor = AppSettingsConfigHelper.UiPrimaryColor;

            return new UiProfileOut
            {
                Enabled = AppSettingsConfigHelper.UiEnabled,
                Title = useTenant
                    ? Pick(tenantBranding, UiBrandingCodes.Title, defaultTitle)
                    : Pick(branding, UiBrandingCodes.Title, defaultTitle),
                Logo = useTenant
                    ? Pick(tenantBranding, UiBrandingCodes.Logo, defaultLogo)
                    : Pick(branding, UiBrandingCodes.Logo, defaultLogo),
                Footer = useTenant
                    ? Pick(tenantBranding, UiBrandingCodes.Footer, defaultFooter)
                    : Pick(branding, UiBrandingCodes.Footer, defaultFooter),
                PrimaryColor = useTenant
                    ? Pick(tenantBranding, UiBrandingCodes.PrimaryColor, defaultPrimaryColor)
                    : Pick(branding, UiBrandingCodes.PrimaryColor, defaultPrimaryColor),
                RoutePrefix = AppSettingsConfigHelper.UiRoutePrefix,
                AllowTenantSwitch = AppSettingsConfigHelper.UiAllowTenantSwitch,
                FromTenant = useTenant,
                TenantCode = useTenant ? tenantCode : null,
                // 版本号取自程序集，跟随 Directory.Packages.props 的 VersionPrefix 一起走
                Version = typeof(UiProfileOut).Assembly.GetName().Version?.ToString(3) ?? string.Empty
            };
        }

        /// <summary>
        /// 决定本次profile 该用哪个租户的品牌：
        /// 显式传入优先；否则登录态里的租户编码（平台身份没有租户编码，直接走平台配置）。
        /// </summary>
        private static string? ResolveTenantCode(string? explicitTenantId)
        {
            if (!string.IsNullOrWhiteSpace(explicitTenantId))
            {
                return explicitTenantId!.Trim();
            }

            var isPlatformUser = App.User?.HasClaim(TokenEnum.IsPlatformUser, "true") ?? false;
            if (isPlatformUser)
            {
                return null;
            }

            var claimTenant = HttpContextHelper.TenantId;
            return string.IsNullOrWhiteSpace(claimTenant) ? null : claimTenant;
        }

        /// <summary>
        /// 读取某个租户的品牌行（SYS_BRANDING 里 Scope=租户、TenantId=租户编码的那一行）
        /// </summary>
        /// <remarks>
        /// 用 ClearFilter：登录页访问时还没有租户上下文，全局租户过滤器不会拼条件，
        /// 但仍要显式按 TenantId 过滤，避免读到别的租户的行。
        /// </remarks>
        internal static Dictionary<string, string> ReadTenantBranding(ISqlSugarClient db, string tenantCode)
        {
            try
            {
                var row = db.Queryable<SysBranding>()
                    .ForPlatform()
                    .Where(x => !x.IsDeleted)
                    .Where(x => x.Scope == BrandingScope.Tenant)
                    .Where(x => x.TenantId == tenantCode)
                    .OrderByDescending(x => x.UpdatedTime)
                    .First();

                return ToBrandingDictionary(row);
            }
            catch (Exception)
            {
                return new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            }
        }

        /// <summary>
        /// 读取平台品牌行（SYS_BRANDING 里 Scope=平台的那一行）
        /// </summary>
        /// <remarks>
        /// 用 ClearFilter 忽略租户过滤：品牌是全局的，匿名访问时没有租户上下文，
        /// 登录后的租户用户也不该因为租户过滤而看不到平台配置的品牌。
        /// </remarks>
        internal static Dictionary<string, string> ReadBranding(ISqlSugarClient db)
        {
            try
            {
                var row = db.Queryable<SysBranding>()
                    .ForPlatform()
                    .Where(x => !x.IsDeleted)
                    .Where(x => x.Scope == BrandingScope.Platform)
                    .OrderByDescending(x => x.UpdatedTime)
                    .First();

                return ToBrandingDictionary(row);
            }
            catch (Exception)
            {
                // 读不到就用 appsettings 的默认品牌，不能因为一次查询失败让登录页打不开
                return new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            }
        }

        /// <summary>
        /// 把一行品牌配置转成 {ui.title: …} 形式的字典，供 Pick() 逐项回落
        /// </summary>
        private static Dictionary<string, string> ToBrandingDictionary(SysBranding? row)
        {
            var result = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            if (row is null)
            {
                return result;
            }

            if (!string.IsNullOrWhiteSpace(row.Title))
            {
                result[UiBrandingCodes.Title] = row.Title!;
            }

            if (!string.IsNullOrWhiteSpace(row.Logo))
            {
                result[UiBrandingCodes.Logo] = row.Logo!;
            }

            if (!string.IsNullOrWhiteSpace(row.Footer))
            {
                result[UiBrandingCodes.Footer] = row.Footer!;
            }

            if (!string.IsNullOrWhiteSpace(row.PrimaryColor))
            {
                result[UiBrandingCodes.PrimaryColor] = row.PrimaryColor!;
            }

            if (!string.IsNullOrWhiteSpace(row.HomePath))
            {
                result[UiBrandingCodes.HomePath] = row.HomePath!;
            }

            return result;
        }

        private Dictionary<string, string> ReadBranding() => ReadBranding(Db);

        private static string Pick(Dictionary<string, string> overrides, string code, string fallback)
            => overrides.TryGetValue(code, out var value) && !string.IsNullOrWhiteSpace(value) ? value : fallback;

        /// <summary>
        /// 登录页租户下拉：只返回启用/试用中的租户编码与名称
        /// </summary>
        /// <remarks>
        /// 平台管理员登录不需要租户（平台是最高权限），租户用户登录才要选租户，
        /// 所以这个接口必须匿名可读；只回编码与名称，不含连接串、联系人等任何敏感字段。
        /// </remarks>
        /// <returns></returns>
        [HttpPost]
        [AllowAnonymous]
        public async Task<List<UiTenantOption>> Tenants()
        {
            var list = await Db.Queryable<SysTenant>()
                .Where(x => !x.IsDeleted)
                .Where(x => x.Status == SysTenantEnum.Enabled || x.Status == SysTenantEnum.Trial)
                // 系统内置租户（基础数据模板 BASEDATA）是平台维护标准数据用的，不给人登录
                .Where(x => !x.IsSystem)
                .OrderBy(x => x.Code)
                .Select(x => new UiTenantOption { Code = x.Code ?? string.Empty, Name = x.Name ?? string.Empty })
                .ToListAsync();

            return list ?? new List<UiTenantOption>();
        }

        /// <summary>
        /// 实体字段元数据：枚举列给下拉选项、bool 给开关、非空列给必填、SugarColumn.Length 给长度上限
        /// </summary>
        /// <remarks>
        /// 界面不再手写枚举选项：页面只声明要显示哪些列，控件类型与选项由这里按实体类型自动给出，
        /// 接口里新增一个枚举值，界面下拉自动跟着变，不用改前端。
        /// </remarks>
        /// <param name="request"></param>
        /// <returns></returns>
        [HttpPost]
        [AllowAnonymous]
        public List<UiFieldMeta> Fields(UiFieldRequest request)
        {
            var entity = string.IsNullOrWhiteSpace(request?.Entity) ? null : request!.Entity.Trim();
            if (string.IsNullOrEmpty(entity))
            {
                return new List<UiFieldMeta>();
            }

            return FieldCache.GetOrAdd(entity, BuildFieldMetas);
        }

        /// <summary>
        /// 数据库 NOT NULL 但允许空串的列名：这些列在表单里不能标必填。
        /// </summary>
        /// <remarks>
        /// 典型例子是流水号规则的「前缀/后缀/日期格式」——库列不许为 NULL，但业务上完全可以留空
        /// （只想按序号出号时不写前后缀）。早先按「非空列即必填」处理，编辑弹窗会顶着红色星号挡住保存。
        /// </remarks>
        private static readonly HashSet<string> EmptyAllowedFieldNames = new(StringComparer.OrdinalIgnoreCase)
        {
            "Prefix", "Suffix", "DateFormat", "Description", "Remark", "Note", "Memo", "LastNumber"
        };

        /// <summary>
        /// 不下发到「列设置 / 字段」里的列。
        /// </summary>
        /// <remarks>
        /// <c>SysOnline</c> 的 <c>LastHeartbeat</c>（最后心跳时间）与 <c>LastActiveTime</c>（最后活跃时间）
        /// 是同一个口径：都在会话有动静时刷新（见 <c>SysOnlineService.UpdLastActiveAsync</c>，两列同时写）。
        /// 两列都放出来，用户会看到两个"最后时间"对不上（一个被整行更新刷、一个按 60 秒节流刷），
        /// 所以在线用户页只保留「最后活跃」，心跳列不再作为可选字段出现。
        ///
        /// <c>SysRole</c> 的 <c>RoleType</c>（角色类型）由所在页面固定：租户角色页恒为租户角色、
        /// 平台角色页（<c>PlatRole</c>）本身没有该列。服务端 <c>SysRoleService.AddCheckBefore</c>
        /// 会强制成租户角色、<c>UpdCheckBeforeAsync</c> 以库里为准，界面既不显示也不能在列设置里手动加回来。
        /// </remarks>
        private static readonly HashSet<string> HiddenFieldNames = new(StringComparer.OrdinalIgnoreCase)
        {
            "LastHeartbeat", "RoleType"
        };

        private static List<UiFieldMeta> BuildFieldMetas(string entityName)
        {
            var result = new List<UiFieldMeta>();

            // 实体按类型名精确匹配。不能只扫 BaseCore.DBCore.Model：文件、打印等模块的实体
            // 在自己的 *.Model 程序集里（如 BaseCore.File.Model 的 SysFile），漏扫会让这些页面
            // 拿不到枚举说明，只能靠页面手写候选值，序号一对不上就显示成 "2"。
            var entityType = FindEntityType(entityName);

            if (entityType is null)
            {
                return result;
            }

            foreach (var property in entityType.GetProperties(BindingFlags.Public | BindingFlags.Instance))
            {
                if (property.GetSetMethod() is null || property.GetIndexParameters().Length > 0)
                {
                    continue;
                }

                // 导航属性/集合属性不是列
                var propertyType = property.PropertyType;
                var underlying = Nullable.GetUnderlyingType(propertyType) ?? propertyType;
                var isEnum = underlying.IsEnum;
                if (!isEnum && underlying != typeof(string) && !underlying.IsValueType)
                {
                    continue;
                }

                var sugar = property.GetCustomAttribute<SugarColumn>();
                if (sugar is not null && sugar.IsIgnore)
                {
                    continue;
                }

                // 冗余列不参与「列设置」和表单（见 HiddenFieldNames）
                if (HiddenFieldNames.Contains(property.Name))
                {
                    continue;
                }

                var meta = new UiFieldMeta
                {
                    Name = property.Name,
                    Title = string.IsNullOrWhiteSpace(sugar?.ColumnDescription) ? property.Name : sugar!.ColumnDescription!,
                    Kind = ResolveKind(underlying, isEnum),
                    // 只有“数据库非空 + 字符串列”才算必填：值类型（int/decimal/bool/enum）总有默认值，
                    // 一律标必填会让每个表单都被“请填写：排序”卡住。
                    // 但「非空」并不等于「必填」：前缀/后缀/日期格式/描述这类列 NOT NULL 是允许空串的，
                    // 标成必填会在编辑弹窗挡住保存（例如流水号规则的后缀本来就允许留空）。
                    Required = sugar?.IsNullable == false
                               && underlying == typeof(string)
                               && !EmptyAllowedFieldNames.Contains(property.Name),
                    MaxLength = sugar?.Length ?? 0
                };

                if (isEnum)
                {
                    foreach (var value in Enum.GetValues(underlying))
                    {
                        var name = Enum.GetName(underlying, value) ?? value.ToString()!;
                        var description = underlying.GetField(name)?.GetCustomAttribute<DescriptionAttribute>()?.Description;
                        meta.Options.Add(new UiFieldOption
                        {
                            Value = Convert.ToInt64(value).ToString(),
                            Text = string.IsNullOrWhiteSpace(description) ? name : description
                        });
                    }
                }

                result.Add(meta);
            }

            return result;
        }

        /// <summary>
        /// 在所有业务模型程序集里按类型名找实体（BaseCore.DBCore.Model + 各模块自己的 *.Model）
        /// </summary>
        private static Type? FindEntityType(string entityName)
        {
            var assemblies = new List<Assembly>();

            try
            {
                assemblies.AddRange(ModelAssemblyLoader.GetModelAssemblies());
            }
            catch (Exception ex)
            {
                Console.WriteLine($"扫描模型程序集失败：{ex.Message}");
            }

            // 兜底：至少保证 BaseCore.DBCore.Model 里的实体可用（GetModelAssemblies 依赖 *.model.dll 落地）
            if (!assemblies.Contains(typeof(SysUser).Assembly))
            {
                assemblies.Add(typeof(SysUser).Assembly);
            }

            foreach (var assembly in assemblies)
            {
                try
                {
                    var hit = assembly.GetTypes()
                        .FirstOrDefault(t => string.Equals(t.Name, entityName, StringComparison.OrdinalIgnoreCase) && t.IsClass && !t.IsAbstract);
                    if (hit is not null)
                    {
                        return hit;
                    }
                }
                catch (ReflectionTypeLoadException)
                {
                    // 个别程序集有加载不全的类型，跳过即可，下一个程序集继续找
                }
            }

            return null;
        }

        private static string ResolveKind(Type underlying, bool isEnum)
        {
            if (isEnum)
            {
                return "select";
            }

            if (underlying == typeof(bool))
            {
                return "switch";
            }

            if (underlying == typeof(DateTime) || underlying == typeof(DateTimeOffset))
            {
                return "date";
            }

            if (underlying == typeof(decimal) || underlying == typeof(double) || underlying == typeof(float)
                || underlying == typeof(int) || underlying == typeof(long) || underlying == typeof(short)
                || underlying == typeof(uint) || underlying == typeof(ulong))
            {
                return "number";
            }

            return "text";
        }
    }
}

