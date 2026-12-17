using System.Reflection;
using System.Text;
using System.Text.RegularExpressions;
using BaseCore.Biz.Domain;
using BaseCore.DBCore.Domain;
using BaseCore.DBCore.Domain.Method;
using BaseCore.DBCore.Model;
using BaseCore.DBCore.Model.Base;
using BaseCore.DBCore.ViewModel;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc.Filters;
using SqlSugar;

namespace BaseCore.SelfTest;

/// <summary>
/// BaseCore 最小回归自检程序。
/// 覆盖本次修复的三个点：
/// 1) <see cref="BaseSearchExtensions"/>.ToConditionalModels 的条件语义（原实现把判断写反，所有常规条件都不生效）；
/// 2) <c>ConditionTypeMapper</c> 的 "rangeDate" 分支（原分支名与 ToLower 之后的值不匹配，永不命中）；
/// 3) 接口级权限码约定（控制器+动作 → sys_user:list 形式），以及配置一致性（Redis 库号、验证码、代理信任列表）。
/// 另外顺带回归 <see cref="PasswordHelper"/>（登录密码 PBKDF2 校验链路）与 <see cref="CaptchaGenerator"/>（图形验证码 PNG 输出）。
/// 退出码：0 = 全部通过，1 = 有失败用例。
/// </summary>
internal static class Program
{
    private static int _total;
    private static readonly List<string> _failed = [];

    private static int Main()
    {
        TrySetUtf8Output();

        Console.WriteLine("=== BaseCore 自检用例（无第三方依赖） ===");
        Console.WriteLine();

        Run("查询 DSL - 条件", DslConditions);
        Run("查询 DSL - 排序", DslOrderBy);
        Run("条件类型映射", ConditionTypeMapping);
        Run("接口权限码约定", PermissionCodeMapping);
        Run("接口权限码覆盖率（Strict 就绪）", PermissionCodeCoverage);
        Run("接口权限码都有菜单按钮承载", PermissionCodesHaveMenuButtons);
        Run("装饰性状态接口带备选权限码", DecorativeStatusAcceptsEntryCode);
        Run("入口锚点（S3-6 关键入口存在性）", EntryPointAnchors);
        Run("DTO 契约", DtoContracts);
        Run("租户写入保护", TenantWriteProtection);
        Run("租户删除保护", TenantDeleteGuard);
        Run("Razor 注释位置", RazorCommentPlacement);
        Run("查询字段白名单", SearchFieldWhitelist);
        Run("接口动词（一律 POST）", EndpointsArePost);
        Run("接口参数（一律请求体类）", ActionParametersAreClasses);
        Run("密码哈希与校验", PasswordHashing);
        Run("图形验证码", CaptchaGeneration);
        Run("配置一致性", ConfigConsistency);
        Run("鉴权链路（不回查数据库）", AuthPipelineStaysCacheOnly);
        Run("代码卫生（无残留无关 using）", NoStrayUsings);
        Run("项目约定（csproj）", ProjectConventions);
        Run("后台界面后端（导航树 / 界面配置）", UiBackendReady);
        Run("种子菜单与界面页面对齐", SeedMenusMatchUi);
        Run("打包（不含宿主程序集）", PackageExcludesHost);
        Run("Redis 键带应用命名空间（AppCode）", RedisKeysCarryAppScope);
        Run("静态约定回归（锁 / 事务 / 租户范围）", ArchitectureInvariants);

        Console.WriteLine();
        Console.WriteLine($"汇总：{_total - _failed.Count}/{_total} 通过");

        if (_failed.Count == 0)
        {
            Console.WriteLine("结论：全部通过 ✅");
            return 0;
        }

        Console.WriteLine("失败用例：");
        foreach (var item in _failed)
        {
            Console.WriteLine("  - " + item);
        }

        return 1;
    }

    #region 查询 DSL

    private static BaseSearch Search(params FiledParam[] fields)
        => new() { QueryParams = new QueryParams { FiledParams = [.. fields] } };

    private static void DslConditions()
    {
        var like = Search(new FiledParam { FiledName = "UserName", FiledValue = "zhang" }).ToConditionalModels();
        Check("Like 带值时生成 %值% 条件",
            like.Count == 1
            && like[0] is ConditionalModel { FieldName: "UserName", FieldValue: "%zhang%", ConditionalType: ConditionalType.Like },
            Describe(like));

        var likeEmpty = Search(new FiledParam { FiledName = "UserName", FiledValue = "" }).ToConditionalModels();
        Check("Like 无值时跳过（回归：原实现判断写反，普通条件全被丢弃）",
            likeEmpty.Count == 0, $"实际 {likeEmpty.Count} 条");

        var blank = Search(new FiledParam { FiledName = "UserName", FiledValue = "   " }).ToConditionalModels();
        Check("Like 只有空白字符时同样跳过", blank.Count == 0, $"实际 {blank.Count} 条");

        var alias = Search(new FiledParam
        {
            FiledName = "UserCode",
            TableAs = "u",
            FiledValue = "admin",
            ConditionalType = ConditionalType.Equal
        }).ToConditionalModels();
        Check("TableAs 生成 别名.字段",
            alias.Count == 1 && alias[0] is ConditionalModel { FieldName: "u.UserCode" },
            Describe(alias));

        var likeLeft = Search(new FiledParam { FiledName = "Code", FiledValue = "ABC", ConditionalType = ConditionalType.LikeRight }).ToConditionalModels();
        Check("LikeRight 生成 值%",
            likeLeft.Count == 1 && likeLeft[0] is ConditionalModel { FieldValue: "ABC%" },
            Describe(likeLeft));

        var rangeOk = Search(new FiledParam { FiledName = "Age", FiledValue = "10|100", ConditionalType = ConditionalType.Range }).ToConditionalModels();
        Check("Range 带 开始|结束 时生效", rangeOk.Count == 1, Describe(rangeOk));

        var rangeBad = Search(new FiledParam { FiledName = "Age", FiledValue = "10", ConditionalType = ConditionalType.Range }).ToConditionalModels();
        Check("Range 缺少分隔符时跳过（回归：避免拼出非法 SQL）", rangeBad.Count == 0, $"实际 {rangeBad.Count} 条");

        var nullCond = Search(new FiledParam { FiledName = "Remark", FiledValue = "", ConditionalType = ConditionalType.IsNullOrEmpty }).ToConditionalModels();
        Check("IsNullOrEmpty 允许空值放行", nullCond.Count == 1, Describe(nullCond));

        var noName = Search(new FiledParam { FiledName = "", FiledValue = "x" }).ToConditionalModels();
        Check("缺少字段名时跳过", noName.Count == 0, $"实际 {noName.Count} 条");

        var none = new BaseSearch().ToConditionalModels();
        Check("未传任何条件时返回空集合", none.Count == 0, $"实际 {none.Count} 条");
    }

    private static void DslOrderBy()
    {
        var order = Search(
            new FiledParam { FiledName = "CreatedTime", IsDesc = true },
            new FiledParam { FiledName = "Id", IsDesc = false }).ToOrderByModels();

        Check("ToOrderByModels 保持入参顺序与方向",
            order.Count == 2
            && order[0].FieldName is "CreatedTime"
            && order[0].OrderByType == OrderByType.Desc
            && order[1].FieldName is "Id"
            && order[1].OrderByType == OrderByType.Asc,
            DescribeOrder(order));

        var empty = new BaseSearch().ToOrderByModels();
        Check("无参数时排序集合为空", empty.Count == 0, $"实际 {empty.Count} 条");
    }

    private static void ConditionTypeMapping()
    {
        // ConditionTypeMapper 是嵌套在 BaseSearchExtensions 里的静态类（易被忽略）
        Check("Map(\"Like\") 大小写不敏感", BaseSearchExtensions.ConditionTypeMapper.Map("Like") == ConditionalType.Like);
        Check("Map(\"eq\") 映射 Equal", BaseSearchExtensions.ConditionTypeMapper.Map("eq") == ConditionalType.Equal);
        Check("Map(\"RangeDate\") 命中 RangeDate（回归：原分支名大小写不匹配，永不命中）",
            BaseSearchExtensions.ConditionTypeMapper.Map("RangeDate") == ConditionalType.RangeDate);
        Check("未知值回落 Equal", BaseSearchExtensions.ConditionTypeMapper.Map("no-such-type") == ConditionalType.Equal);
    }

    #endregion

    #region 权限码

    private static void PermissionCodeMapping()
    {
        var method = typeof(BaseCore.Core.Middle.JwtHandler)
            .GetMethod("BuildPermissionCode", BindingFlags.NonPublic | BindingFlags.Static);

        if (method is null)
        {
            Check("JwtHandler.BuildPermissionCode 可反射访问", false, "方法签名可能已变更");
            return;
        }

        string? Map(string controller, string action)
            => (string?)method.Invoke(null, [controller, action]);

        static bool Same(string? actual, string expected) => string.Equals(actual, expected, StringComparison.Ordinal);

        Check("SysUser + List → sys_user:list", Same(Map("SysUser", "List"), "sys_user:list"), Map("SysUser", "List"));
        Check("SysUser + Add → sys_user:add", Same(Map("SysUser", "Add"), "sys_user:add"), Map("SysUser", "Add"));
        Check("SysUser + GetById → sys_user:list", Same(Map("SysUser", "GetById"), "sys_user:list"), Map("SysUser", "GetById"));
        Check("SysUser + Modify → sys_user:upd", Same(Map("SysUser", "Modify"), "sys_user:upd"), Map("SysUser", "Modify"));
        Check("SysRolePermission + Dels → sys_role_permission:del",
            Same(Map("SysRolePermission", "Dels"), "sys_role_permission:del"),
            Map("SysRolePermission", "Dels"));
        Check("未约定的动作不产生权限码（不拦截）", Map("SysUser", "Export") is null, Map("SysUser", "Export"));
        Check("控制器名缺失时不产生权限码", Map("", "List") is null, Map("", "List"));
    }

    /// <summary>
    /// Strict 就绪检查（S1-5）：所有控制器动作都必须能落到权限码。
    /// </summary>
    /// <remarks>
    /// 切 <c>Security:PermissionMode=Strict</c> 前必须让这个用例通过——Strict 下推导不出权限码的动作
    /// 会回落成 <c>控制器:蛇形动作</c> 并被 fail-closed 拦截，界面按钮又没有对应授权，表现就是点击即 403。
    /// 自检进程没有宿主配置，<c>BuildPermissionCode</c> 走 Lenient 分支返回 null，正好暴露漏登记的动作。
    /// 跳过清单与 <c>appsettings.json</c> 的 <c>Security:PermissionCheckSkipControllers</c> 保持一致。
    /// </remarks>
    private static void PermissionCodeCoverage()
    {
        var resolve = typeof(BaseCore.Core.Middle.JwtHandler)
            .GetMethod("ResolvePermissionCodes", BindingFlags.NonPublic | BindingFlags.Static);

        // 显式免校验的动作（自服务偏好 / 字典 / 登录页展示配置）：与运行期同一份判定
        var isExempt = typeof(BaseCore.Core.Middle.JwtHandler)
            .GetMethod("IsPermissionExempt", BindingFlags.NonPublic | BindingFlags.Static);

        if (resolve is null)
        {
            Check("JwtHandler.ResolvePermissionCodes 可反射访问", false, "方法签名可能已变更");
            return;
        }

        if (isExempt is null)
        {
            Check("JwtHandler.IsPermissionExempt 可反射访问", false, "方法签名可能已变更");
            return;
        }

        var skipControllers = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "Auth", "PlatAuth", "Captcha",
        };

        // 模块在宿主装配时通过 PermissionMapRegistry 注册的权限码：自检进程没有宿主，
        // 这里显式执行一次登记，覆盖率检查才能按运行期口径计算。
        BaseCore.Messaging.MessagingServiceCollectionExtensions.RegisterPermissionCodes();
        BaseCore.Messaging.Domain.MessageCenterServiceCollectionExtensions.RegisterPermissionCodes();
        BaseCore.Biz.Domain.DomainStartup.RegisterPermissionCodes();

        var assemblies = new[]
        {
            typeof(BaseCore.Base.Application.Controller.AuthController).Assembly,
            typeof(BaseCore.Files.Application.FileController).Assembly,
            typeof(BaseCore.Biz.Application.Controller.PlatMenuController).Assembly,
            typeof(BaseCore.Messaging.Application.Controller.MqOutboxController).Assembly,
        };

        var unresolved = new List<string>();
        var scanned = 0;
        var exempt = 0;

        foreach (var assembly in assemblies)
        {
            foreach (var type in assembly.GetTypes())
            {
                if (!type.IsClass || type.IsAbstract || !type.Name.EndsWith("Controller", StringComparison.Ordinal))
                {
                    continue;
                }

                var controllerName = type.Name[..^"Controller".Length];
                if (skipControllers.Contains(controllerName))
                {
                    continue;
                }

                foreach (var method in type.GetMethods(BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly))
                {
                    if (method.IsSpecialName || method.IsGenericMethod)
                    {
                        continue;
                    }

                    // 与运行期一致：AllowAnonymous 的动作不会走到权限码校验（登录、验证码、首次登录引导等）
                    if (method.GetCustomAttributes(inherit: true)
                        .Any(a => a.GetType().Name == "AllowAnonymousAttribute"))
                    {
                        continue;
                    }

                    scanned++;
                    if (isExempt.Invoke(null, [controllerName, method.Name]) is true)
                    {
                        exempt++;
                        continue;
                    }

                    var codes = resolve.Invoke(null, [controllerName, method.Name]) as List<string>;
                    if (codes is null || codes.Count == 0)
                    {
                        unresolved.Add($"{controllerName}.{method.Name}");
                    }
                }
            }
        }

        Check("控制器动作可被反射扫描", scanned > 0, $"扫描到 {scanned} 个动作");
        Check("显式免校验动作数量合理（自服务偏好 / 字典 / 登录页展示配置）",
            exempt is > 0 and < 40, $"实际 {exempt} 个");
        Check("所有控制器动作都能推导出权限码（推导不出的登记到 JwtHandler.CustomActionPermissions）",
            unresolved.Count == 0, string.Join(", ", unresolved.OrderBy(x => x, StringComparer.Ordinal)));
    }

    /// <summary>
    /// 装饰性的「状态 / 开关」接口必须挂备选权限码：只认一个精确码，就会变成「页面一打开就 403」。
    /// </summary>
    /// <remarks>
    /// <para>真实反例（2026-11-14，TEST 账号）：<c>UiRecycle/Status</c> 只认 <c>ui_recycle:status</c>，
    /// 而垃圾站入口是按 <c>ui_recycle:list</c> 显隐的（<c>EntityCrud._canRecycle</c>）。角色勾了「查询」没勾「状态」时，
    /// 网格首帧照样去问开关，于是弹出「未授权访问接口 ui_recycle:status，请联系管理员授权」——用户看到的是页面坏了，
    /// 而不是「少勾了一个界面上根本没出现的按钮」。这类接口的判定必须和入口同一口径，
    /// <c>CustomActionPermissions</c> 的值本来就支持「多码任一命中」，所以这里断言它确实带了入口码。</para>
    /// </remarks>
    private static void DecorativeStatusAcceptsEntryCode()
    {
        var root = FindRepositoryRoot();
        if (root is null)
        {
            Check("定位到仓库根目录（BaseCore.slnx）", false, "自检进程找不到仓库根，无法做源码扫描");
            return;
        }

        var jwtPath = Path.Combine(root, "BaseCore.Core", "Middle", "JwtHandler.cs");
        if (!File.Exists(jwtPath))
        {
            Check("JwtHandler.CustomActionPermissions 源码可读", false, jwtPath);
            return;
        }

        var jwt = File.ReadAllText(jwtPath);
        var match = Regex.Match(jwt, "\\[\"UiRecycle\\.Status\"\\]\\s*=\\s*\\[([^\\]]*)\\]");
        if (!match.Success)
        {
            Check("JwtHandler 里能找到 UiRecycle.Status 的权限码映射", false, "正则没匹配到，映射写法可能已变");
            return;
        }

        var codes = Regex.Matches(match.Groups[1].Value, "\"([a-z][a-z0-9_]*:[a-z][a-z0-9_]*)\"")
            .Select(x => x.Groups[1].Value)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);

        Check("UiRecycle.Status 的映射可解析（自证扫描有效）", codes.Count > 0, $"实际解析出 {codes.Count} 个码");
        Check("UiRecycle.Status 接受入口码 ui_recycle:list（否则有查询权限的普通角色一进网格就弹 403）",
            codes.Contains("ui_recycle:list"), string.Join(", ", codes.OrderBy(x => x, StringComparer.Ordinal)));
        Check("UiRecycle.Status 接受配置页开关码 ui_recycle:setenabled",
            codes.Contains("ui_recycle:setenabled"), string.Join(", ", codes.OrderBy(x => x, StringComparer.Ordinal)));
    }

    /// <summary>
    /// 接口授权不许硬编码成「只有超管能用」：<c>JwtHandler.CustomActionPermissions</c> 与各模块
    /// <c>PermissionMapRegistry.Register(...)</c> 里出现的权限码，必须在菜单种子里有按钮承载
    /// （菜单管理里看得见、角色授权里勾得到）；否则普通角色永远拿不到，只能靠超管直通。
    /// 页面之外的动作（打印服务 / 外部发信）没有按钮，列入下面的白名单并写明理由。
    /// </summary>
    private static void PermissionCodesHaveMenuButtons()
    {        var root = FindRepositoryRoot();
        if (root is null)
        {
            Check("定位到仓库根目录（BaseCore.slnx）", false, "自检进程找不到仓库根，无法做源码扫描");
            return;
        }

        var interfaceCodes = new SortedSet<string>(StringComparer.OrdinalIgnoreCase);

        // 1) JwtHandler.CustomActionPermissions 的值
        var jwtPath = Path.Combine(root, "BaseCore.Core", "Middle", "JwtHandler.cs");
        if (!File.Exists(jwtPath))
        {
            Check("JwtHandler.CustomActionPermissions 源码可读", false, jwtPath);
            return;
        }

        var jwt = File.ReadAllText(jwtPath);
        foreach (Match map in Regex.Matches(jwt, "\\[\"[A-Za-z0-9_]+\\.[A-Za-z0-9_]+\"\\]\\s*=\\s*\\[([^\\]]*)\\]"))
        {
            foreach (Match code in Regex.Matches(map.Groups[1].Value, "\"([a-z][a-z0-9_]*:[a-z][a-z0-9_]*)\""))
            {
                interfaceCodes.Add(code.Groups[1].Value);
            }
        }

        // 2) 各业务模块通过 PermissionMapRegistry 自行登记的权限码（模块自治，不写回 Core）
        foreach (var moduleDir in Directory.EnumerateDirectories(root, "BaseCore*"))
        {
            foreach (var file in EnumerateSourceFiles(moduleDir))
            {
                var text = File.ReadAllText(file);
                if (!text.Contains("PermissionMapRegistry.Register", StringComparison.Ordinal))
                {
                    continue;
                }

                // 逐行扫，跳过注释行：PermissionMapRegistry 的 XML 文档里有示例写法，
                // 整段正则会把示例码（如 wms_stock:upd）也算成「接口用到的码」。
                foreach (var line in text.Split('\n'))
                {
                    var trimmed = line.TrimStart();
                    if (trimmed.StartsWith("//", StringComparison.Ordinal) || trimmed.StartsWith("*", StringComparison.Ordinal))
                    {
                        continue;
                    }

                    foreach (Match m in Regex.Matches(trimmed,
                                 "PermissionMapRegistry\\.Register\\(\\s*\"[^\"]*\"\\s*,\\s*\"([a-z][a-z0-9_]*:[a-z][a-z0-9_]*)\""))
                    {
                        interfaceCodes.Add(m.Groups[1].Value);
                    }
                }
            }
        }

        // 3) 菜单种子里真正落库的按钮权限码
        var seeded = CollectSeededButtonCodes(root);
        if (seeded.Count == 0)
        {
            Check("菜单种子按钮权限码可扫描", false, "没扫到任何按钮码，扫描规则可能已失效");
            return;
        }

        // 页面之外、没有菜单按钮的权限码白名单（每条都写明「为什么不需要按钮」）：
        // - print_job:* / print_log:add / print_barcode:list：打印服务页面用；映射里都挂了备选码
        //   sys_print_template:list，能看模板的人就能打，不需要额外的菜单按钮；
        // - open_message:*：外部系统调用走接口令牌（X-Api-Token），令牌路径在
        //   JwtHandler.TryAuthorizeApiTokenAsync 已放行，不经过权限码校验；
        // - mq_outbox:*：消息发件箱运维接口（/api/MqOutbox/*），只有超管/接口令牌在用，没有菜单页。
        var outsidePage = new[]
        {
            "print_job:", "print_barcode:list", "print_log:add", "open_message:", "mq_outbox:",
        };

        var missing = interfaceCodes
            .Where(code => !seeded.Contains(code))
            .Where(code => !outsidePage.Any(prefix => prefix.EndsWith(":", StringComparison.Ordinal)
                ? code.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)
                : string.Equals(code, prefix, StringComparison.OrdinalIgnoreCase)))
            .ToList();

        // 自证：扫描真的跑过（两个集合都不为空），否则「missing 为空」可能是假绿
        Check("接口权限码扫描到足够样本", interfaceCodes.Count > 30, $"扫描到 {interfaceCodes.Count} 个权限码");
        Check("菜单按钮权限码扫描到足够样本", seeded.Count > 100, $"扫描到 {seeded.Count} 个按钮码");
        Check("接口权限码都有菜单按钮承载（页面之外的码已列入白名单）",
            missing.Count == 0, string.Join(", ", missing));
    }

    /// <summary>只扫源码：跳过 bin/obj（里面有旧副本，会让缺口检查失真）。</summary>
    private static IEnumerable<string> EnumerateSourceFiles(string root)
    {
        foreach (var file in Directory.EnumerateFiles(root, "*.cs", SearchOption.AllDirectories))
        {
            if (file.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}", StringComparison.Ordinal)
                || file.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}", StringComparison.Ordinal))
            {
                continue;
            }

            yield return file;
        }
    }

    /// <summary>
    /// 从菜单种子源码里收集按钮权限码：权限码补齐清单（<c>new("父", "前缀", "后缀", "名称")</c>）、
    /// <c>CreateButtons</c>/<c>CreatePlatButtons</c>（中文动作映射成后缀）、显式 <c>PermissionCode</c>、
    /// 以及消息中心那种 <c>SysMenuEnum.Button, 序号, "code"</c> 的写法。
    /// </summary>
    private static SortedSet<string> CollectSeededButtonCodes(string root)
    {
        var codes = new SortedSet<string>(StringComparer.OrdinalIgnoreCase);
        var seedDir = Path.Combine(root, "BaseCore.DBCore", "BaseCore.DBCore.Domain", "Method");
        if (!Directory.Exists(seedDir))
        {
            return codes;
        }

        var actionSuffix = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["查询"] = "list",
            ["新增"] = "add",
            ["修改"] = "upd",
            ["删除"] = "del",
            ["上传"] = "upload",
            ["审核"] = "audit",
            ["驳回"] = "reject",
            ["禁用"] = "disable",
            ["启用"] = "enable",
            ["有效期"] = "expire",
            ["分配角色"] = "assign_role",
        };

        foreach (var file in Directory.EnumerateFiles(seedDir, "*.cs", SearchOption.TopDirectoryOnly))
        {
            var text = File.ReadAllText(file);

            // 权限码补齐清单：new("父菜单", "前缀", "后缀", "名称")
            foreach (Match m in Regex.Matches(text, "new\\(\"[a-zA-Z0-9_]+\",\\s*\"([a-z0-9_]+)\",\\s*\"([a-z0-9_]+)\""))
            {
                codes.Add($"{m.Groups[1].Value}:{m.Groups[2].Value}");
            }

            // CreateButtons / CreatePlatButtons：前缀 + 中文动作
            foreach (Match m in Regex.Matches(text, "Create(?:Plat)?Buttons\\(\\s*\\d+,\\s*\"([a-z0-9_]+)\",\\s*new\\[\\]\\s*\\{([^}]*)\\}"))
            {
                var prefix = m.Groups[1].Value;
                foreach (var raw in m.Groups[2].Value.Split(','))
                {
                    var action = raw.Trim().Trim('"');
                    if (action.Length == 0)
                    {
                        continue;
                    }

                    codes.Add($"{prefix}:{(actionSuffix.TryGetValue(action, out var suffix) ? suffix : action)}");
                }
            }

            // 显式 PermissionCode = "xxx:yyy"
            foreach (Match m in Regex.Matches(text, "PermissionCode\\s*=\\s*\"([a-z][a-z0-9_]*:[a-z][a-z0-9_]*)\""))
            {
                codes.Add(m.Groups[1].Value);
            }

            // 消息中心的写法：SysMenuEnum.Button, 序号, "xxx:yyy"
            foreach (Match m in Regex.Matches(text, "SysMenuEnum\\.Button,\\s*\\d+,\\s*\"([a-z][a-z0-9_]*:[a-z][a-z0-9_]*)\""))
            {
                codes.Add(m.Groups[1].Value);
            }
        }

        return codes;
    }

    /// <summary>
    /// S3-6：关键入口存在性锚点。
    /// </summary>
    /// <remarks>
    /// 这几处是文档 §6/§11 反复引用的入口；有人重命名/搬迁而不改文档时，这里先失败，
    /// 比等读者按行号找不到方法要早。
    /// </remarks>
    private static void EntryPointAnchors()
    {
        const BindingFlags PublicStatic = BindingFlags.Public | BindingFlags.Static;
        const BindingFlags AnyInstance = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance;

        static bool HasMethod(Type? type, string name, BindingFlags flags)
            => type?.GetMethod(name, flags) is not null;

        Check("入口锚点：SchemaMigrator.Apply（S1-1 建表脚本迁移入口）",
            HasMethod(typeof(BaseCore.DBCore.Method.SchemaMigrator), "Apply", PublicStatic));

        Check("入口锚点：DBInit.InitDBTable（CodeFirst 建表入口）",
            HasMethod(typeof(BaseCore.DBCore.Method.DBInit), "InitDBTable", PublicStatic));

        Check("入口锚点：BaseServiceT.FillAuditNamesAsync（S1-3 审计人回填）",
            HasMethod(typeof(BaseServiceT<,,,>), "FillAuditNamesAsync", AnyInstance));

        Check("入口锚点：JwtHandler.BuildPermissionCode（S1-5 权限码推导）",
            HasMethod(typeof(BaseCore.Core.Middle.JwtHandler), "BuildPermissionCode", BindingFlags.NonPublic | BindingFlags.Static));

        Check("入口锚点：JwtKeyProvider.BuildJwksJson（S1-6 JWKS 发布）",
            HasMethod(typeof(BaseCore.Core.Security.JwtKeyProvider), "BuildJwksJson", PublicStatic));

        Check("入口锚点：LogRetentionCleaner.ExecuteAsync（日志保留期清理）",
            HasMethod(typeof(BaseCore.Core.Logging.SystemLog.LogRetentionCleaner), "ExecuteAsync", AnyInstance));
    }

    #endregion

    #region 密码

    private static void PasswordHashing()
    {
        const string password = "Tenant@2026";
        var hash = PasswordHelper.HashPassword(password);

        Check("HashPassword 输出 salt:hash 结构", hash.Contains(':') && hash.Length > 40);
        Check("正确密码校验通过", PasswordHelper.VerifyPassword(password, hash));
        Check("错误密码校验失败", !PasswordHelper.VerifyPassword("Tenant@2025", hash));
        Check("空 hash 返回 false 而不抛异常", !PasswordHelper.VerifyPassword(password, null));
        Check("MockVerify 不抛异常（防时序枚举）", Safe(() => PasswordHelper.MockVerify(password)));

        var hash2 = PasswordHelper.HashPassword(password);
        Check("同一密码两次哈希不同（随机 salt）", hash != hash2);
    }

    #endregion

    #region DTO 契约 / 字段白名单

    private static void DtoContracts()
    {
        var viewModelAssembly = typeof(SysUserOutDto).Assembly;

        // 纯输出模型：没有同名实体，属于例外
        var standalone = new[] { "LoginOutDto", "PlatLoginOutDto", "NumberSequenceOutDto" };

        var dtoTypes = viewModelAssembly.GetTypes()
            .Where(x => x.IsClass && x.Name.EndsWith("OutDto", StringComparison.Ordinal))
            .Where(x => !standalone.Contains(x.Name))
            .ToList();

        Check("OutDto 数量符合预期（≥ 25 个）", dtoTypes.Count >= 25, "实际 " + dtoTypes.Count);

        // 「每个 *OutDto 都继承同名实体」的**登记例外**：每条都要有理由，且列表本身必须有效（不能留着已删除的类型）。
        // 新增页面包装 / 动作结果型 DTO 时往这里补一条，不要为了过断言去放宽通用规则。
        var nonEntityBases = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["UiOnlineUserPageOutDto"] = "分页包装（datas + 在线状态扩展），没有同名实体",
            ["UiOnlineUserOutDto"] = "在线用户行是视图模型（SYS_ONLINE 列 + 会话 TTL 组合），没有单一同名实体",
            ["SysDbConnectionTestOutDto"] = "连通性测试结果，不是实体投影",
            ["UiRecycleStatusOutDto"] = "垃圾站开关状态",
            ["UiRecycleListOutDto"] = "垃圾站列表行（实体名运行时才确定，无法静态继承）",
            ["UiRecycleRestoreOutDto"] = "垃圾站恢复结果",
            ["UiRecyclePurgeOutDto"] = "垃圾站物理删除结果",
            ["SysApiTokenOutDto"] = "令牌契约有意收窄：不继承 SysApiToken，避免 SecretHash/Scopes 原样外泄",
            ["ReportColumnOutDto"] = "报表查询结果的列描述（字段名 / 显示名 / 是否数值），不是实体行",
            ["SysReportShareOutDto"] = "分享记录 + 报表编码/名称 + 完整分享地址的合成视图，不是实体行",
        };

        var staleExceptions = nonEntityBases.Keys.Where(k => dtoTypes.All(t => t.Name != k)).ToList();
        Check("DTO 例外清单没有失效条目（列了例外但该类型已不存在）", staleExceptions.Count == 0,
            string.Join(", ", staleExceptions));

        var wrongBase = dtoTypes
            .Where(t => !nonEntityBases.ContainsKey(t.Name))
            .Where(t => t.BaseType is null || t.BaseType.Name != t.Name[..^"OutDto".Length])
            .Select(t => t.Name + " : " + (t.BaseType?.Name ?? "null"))
            .ToList();
        Check("每个 *OutDto 都继承同名实体（例外见代码里的 nonEntityBases）", wrongBase.Count == 0,
            wrongBase.Count == 0 ? null : string.Join(" | ", wrongBase));

        // 敏感 / 内部列靠实体上的 [JsonIgnore] 挡住，不需要在每个 DTO 里重写一遍。
        // 例外：Password 必须保持实体可反序列化（新增用户要从请求体收密码），
        // 所以它由 SysUserOutDto 的 new + [JsonIgnore] 挡输出，见下面的断言。
        foreach (var member in new[] { "Salt" })
        {
            var prop = typeof(SysUser).GetProperty(member);
            var hidden = prop is not null
                && prop.IsDefined(typeof(System.Text.Json.Serialization.JsonIgnoreAttribute), inherit: true);
            Check($"SysUser.{member} 已标 [JsonIgnore]（不会随 OutDto 外泄）", hidden);
        }

        foreach (var member in new[] { "IsDeleted", "RowIndex" })
        {
            var prop = typeof(BaseEntity).GetProperty(member);
            var hidden = prop is not null
                && prop.IsDefined(typeof(System.Text.Json.Serialization.JsonIgnoreAttribute), inherit: true);
            Check($"BaseEntity.{member} 已标 [JsonIgnore]", hidden);
        }

        Check("SysUserOutDto 用 new 隐藏 Password 且标 [JsonIgnore]",
            typeof(SysUserOutDto).GetProperty("Password",
                BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly) is { } pw
            && pw.IsDefined(typeof(System.Text.Json.Serialization.JsonIgnoreAttribute), inherit: true));

        Check("SysUserOutDto 继承到业务列（UserCode / UserName / Phone）",
            typeof(SysUserOutDto).GetProperty("UserCode") is not null
            && typeof(SysUserOutDto).GetProperty("UserName") is not null
            && typeof(SysUserOutDto).GetProperty("Phone") is not null);

        Check("PlatRolePermissionOutDto 用 new 提供可写 PermissionCode（派生列由服务层赋值）",
            typeof(PlatRolePermissionOutDto).GetProperty("PermissionCode",
                BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly) is { CanWrite: true });

        // ---- 文件模块同样继承实体 ----
        Check("SysFileOutDto 继承 SysFile",
            typeof(BaseCore.Files.ViewModel.SysFileOutDto).BaseType == typeof(BaseCore.Files.Model.SysFile));
        Check("SysFileSaveDto 继承 SysFile",
            typeof(BaseCore.Files.ViewModel.SysFileSaveDto).BaseType == typeof(BaseCore.Files.Model.SysFile));
    }

    /// <summary>
    /// 租户写入保护：Upd/Upds 统一忽略 TenantId，只有租户信息接口（SysTenantService）放行。
    /// 这里只断言元数据 + 常量返回值，不需要宿主进程。
    /// </summary>
    private static void TenantWriteProtection()
    {
        const BindingFlags flags = BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public;

        static PropertyInfo? Prop(Type t, string name = "AllowTenantColumnUpdate") => t.GetProperty(name, flags);

        static bool? ReadValue(Type t, string name = "AllowTenantColumnUpdate")
        {
            var prop = Prop(t, name);
            if (prop?.GetMethod is null || !t.IsClass) return null;
            try
            {
                // 属性体只是返回常量，不会碰到基类构造函数里的 App.GetService，可安全用未初始化实例读取
                var instance = System.Runtime.CompilerServices.RuntimeHelpers.GetUninitializedObject(t);
                return (bool?)prop.GetValue(instance);
            }
            catch
            {
                return null;
            }
        }

        var baseDeclaring = Prop(typeof(SysUserService))?.DeclaringType;
        Check("BaseServiceT 声明可覆写的 AllowTenantColumnUpdate（默认禁止改 TenantId）",
            baseDeclaring is not null && baseDeclaring.Name.StartsWith("BaseServiceT", StringComparison.Ordinal),
            "声明方：" + (baseDeclaring?.Name ?? "null"));

        Check("SysTenantService 覆写 AllowTenantColumnUpdate（唯一允许改 TenantId 的接口）",
            Prop(typeof(SysTenantService))?.DeclaringType == typeof(SysTenantService));

        Check("SysUserService 未覆写（仍走默认禁止）",
            Prop(typeof(SysUserService))?.DeclaringType != typeof(SysUserService));

        Check("默认值：普通服务 AllowTenantColumnUpdate = false", ReadValue(typeof(SysUserService)) == false,
            "实际 " + ReadValue(typeof(SysUserService)));

        Check("例外值：SysTenantService AllowTenantColumnUpdate = true", ReadValue(typeof(SysTenantService)) == true,
            "实际 " + ReadValue(typeof(SysTenantService)));

        // 新增侧同样要防“平台管理员建租户 → 归属被写成 PLATFORM”，否则登录按归属列查不到租户
        const string addSwitch = "AllowTenantColumnOnAdd";

        Check("BaseServiceT 声明可覆写的 AllowTenantColumnOnAdd（默认禁止新增时指定归属）",
            Prop(typeof(SysUserService), addSwitch)?.DeclaringType == baseDeclaring,
            "声明方：" + (Prop(typeof(SysUserService), addSwitch)?.DeclaringType?.Name ?? "null"));

        Check("SysTenantService 覆写 AllowTenantColumnOnAdd（新增租户归属以 Code 为准）",
            Prop(typeof(SysTenantService), addSwitch)?.DeclaringType == typeof(SysTenantService));

        Check("默认值：普通服务 AllowTenantColumnOnAdd = false", ReadValue(typeof(SysUserService), addSwitch) == false,
            "实际 " + ReadValue(typeof(SysUserService), addSwitch));

        Check("例外值：SysTenantService AllowTenantColumnOnAdd = true", ReadValue(typeof(SysTenantService), addSwitch) == true,
            "实际 " + ReadValue(typeof(SysTenantService), addSwitch));
    }

    /// <summary>
    /// 租户删除保护：需求「租户列表删除按钮加回来，但启用状态不允许删除」。
    /// 界面置灰与服务层拦截两道都要在——只靠界面，直接调 /api/PlatTenant/Dels 就删掉了。
    /// </summary>
    private static void TenantDeleteGuard()
    {
        var root = FindRepositoryRoot();
        if (root is null)
        {
            Check("定位到仓库根目录（BaseCore.slnx）", false, "未找到 BaseCore.slnx");
            return;
        }

        var tenantPage = Path.Combine(root, "BaseCore.Admin", "Components", "Pages", "Plat", "Tenant.razor");
        var entityCrud = Path.Combine(root, "BaseCore.Admin", "Components", "Shared", "EntityCrud.razor");
        // 2026-11：Sys* 服务已随 S2-2 迁到 BaseCore.Biz 模块（类名与行为不变）
        var tenantService = Path.Combine(root, "BaseCore.Biz", "BaseCore.Biz.Domain", "Service", "Sys", "SysTenantService.cs");

        Check("租户列表源码可读（Plat/Tenant.razor）", File.Exists(tenantPage), tenantPage);
        Check("通用列表源码可读（EntityCrud.razor）", File.Exists(entityCrud), entityCrud);
        Check("租户服务源码可读（SysTenantService.cs）", File.Exists(tenantService), tenantService);
        if (!File.Exists(tenantPage) || !File.Exists(entityCrud) || !File.Exists(tenantService))
        {
            return;
        }

        var page = File.ReadAllText(tenantPage);
        Check("租户列表打开了删除按钮（AllowDelete=\"true\"）",
            page.Contains("AllowDelete=\"true\"", StringComparison.Ordinal));
        Check("租户列表按行给出删除规则（RowDeletable=\"@CanDeleteRow\"）",
            page.Contains("RowDeletable=\"@CanDeleteRow\"", StringComparison.Ordinal));
        Check("启用状态（status == 1）的行判为不可删",
            page.Contains("StatusOf(row) != 1", StringComparison.Ordinal));

        var crud = File.ReadAllText(entityCrud);
        Check("EntityCrud 支持按行控制删除（IsRowDeletable）",
            crud.Contains("IsRowDeletable(row)", StringComparison.Ordinal));
        Check("不可删的行按钮置灰（disabled 绑定 rowDeletable）",
            crud.Contains("disabled=\"@(!rowDeletable)\"", StringComparison.Ordinal));

        var service = StripComments(File.ReadAllText(tenantService));
        var start = service.IndexOf("DelCheckBeforeAsync", StringComparison.Ordinal);
        var delCheck = start < 0 ? string.Empty : service.Substring(start, Math.Min(1200, service.Length - start));
        Check("服务层删除前拦截启用状态（DelCheckBeforeAsync 判 SysTenantEnum.Enabled）",
            delCheck.Contains("SysTenantEnum.Enabled", StringComparison.Ordinal)
            && delCheck.Contains("启用状态的租户不允许删除", StringComparison.Ordinal));
    }

    /// <summary>
    /// Razor 注释不能写在标签的属性位置：那里会被 Blazor 当成属性名，编译期不报错，
    /// 运行期抛 `InvalidOperationException: Object of type 'X' does not have a property matching the name '@* ... *@'`。
    /// 2026-11-03 的租户删除按钮就是这么炸的，这里补一条回归守则。
    /// </summary>
    private static void RazorCommentPlacement()
    {
        var root = FindRepositoryRoot();
        if (root is null)
        {
            Check("定位到仓库根目录（BaseCore.slnx）", false, "未找到 BaseCore.slnx");
            return;
        }

        var adminDir = Path.Combine(root, "BaseCore.Admin");
        var files = Directory.Exists(adminDir)
            ? Directory.GetFiles(adminDir, "*.razor", SearchOption.AllDirectories)
            : Array.Empty<string>();
        Check("找到 Razor 页面文件", files.Length > 0, $"共 {files.Length} 个");
        if (files.Length == 0)
        {
            return;
        }

        var violations = new List<string>();
        foreach (var file in files)
        {
            var text = File.ReadAllText(file);
            var inTag = false;
            var line = 1;
            for (var i = 0; i < text.Length; i++)
            {
                var ch = text[i];
                if (ch == '\n')
                {
                    line++;
                }
                else if (ch == '<' && i + 1 < text.Length && (char.IsLetter(text[i + 1]) || text[i + 1] == '/'))
                {
                    inTag = true;
                }
                else if (ch == '>' && inTag)
                {
                    inTag = false;
                }
                else if (inTag && ch == '@' && i + 1 < text.Length && text[i + 1] == '*')
                {
                    violations.Add($"{Path.GetRelativePath(root, file)}:{line}");
                }
            }
        }

        Check("没有 Razor 注释写在标签属性位置（@* 会被当成属性名）",
            violations.Count == 0,
            string.Join("；", violations.Take(5)));
    }

    private static void SearchFieldWhitelist()
    {
        var validate = typeof(SqlSugarExtensions)
            .GetMethod("ValidateSearchFields", BindingFlags.NonPublic | BindingFlags.Static);
        if (validate is null)
        {
            Check("SqlSugarExtensions.ValidateSearchFields 存在", false, "私有静态方法未找到，白名单校验可能已被移除");
            return;
        }

        // 签名锚点：ValidateSearchFields<TQuery>(BaseSearch search, JoinQueryOptions? joinOptions = null)。
        // 早先版本按「一个参数」反射调用，方法加了联表参数后这里抛 TargetParameterCountException，
        // 整个用例直接红掉而不是给出「哪个用例失败」。签名单列成断言，改签名时先在这里失败。
        var parameters = validate.GetParameters();
        Check("ValidateSearchFields 签名符合预期（BaseSearch + JoinQueryOptions?）",
            parameters.Length == 2
            && parameters[0].ParameterType == typeof(BaseSearch)
            && parameters[1].ParameterType == typeof(JoinQueryOptions),
            string.Join(", ", parameters.Select(x => x.ParameterType.Name)));

        if (parameters.Length != 2)
        {
            return;
        }

        var closed = validate.MakeGenericMethod(typeof(ISugarQueryable<SysUser>));

        var executed = 0;
        var rejected = 0;
        var allowed = 0;

        // 第二个参数为 null = 单表动态查询（联表别名校验走另一条分支）
        bool Throws(BaseSearch search)
        {
            executed++;
            try
            {
                closed.Invoke(null, [search, null]);
                allowed++;
                return false;
            }
            catch (TargetInvocationException)
            {
                rejected++;
                return true;
            }
        }

        Check("按 Password 过滤被拒绝（避免用查询条件探测/比对密码）",
            Throws(Search(new FiledParam { FiledName = "Password", FiledValue = "x" })));
        Check("按 Salt 过滤被拒绝",
            Throws(Search(new FiledParam { FiledName = "Salt", FiledValue = "x" })));
        Check("按 IsDeleted 过滤被拒绝（软删除状态不允许由请求体指定）",
            Throws(Search(new FiledParam { FiledName = "IsDeleted", FiledValue = "true" })));
        Check("实体上不存在的列被拒绝",
            Throws(Search(new FiledParam { FiledName = "NoSuchColumn", FiledValue = "x" })));
        Check("正常业务列（UserName）可以通过校验",
            !Throws(Search(new FiledParam { FiledName = "UserName", FiledValue = "admin" })));
        Check("表别名条件（u.UserName）被拒绝：动态查询没有别名，放行会在 SQL 层 500",
            Throws(Search(new FiledParam { TableAs = "u", FiledName = "UserName", FiledValue = "admin" })));

        // 自证：上面的 Check 只有在真的调用过校验方法时才有意义。
        // 名字对不上 / 泛型参数变了 / 提前 return，都会让 6 条断言「静默全过」——这里把执行面钉死。
        Check("白名单断言真的执行了（6 次调用、5 拒 1 放行）",
            executed == 6 && rejected == 5 && allowed == 1,
            $"执行 {executed} 次，拒绝 {rejected}，放行 {allowed}");
    }

    #endregion

    #region 配置

    private static void ConfigConsistency()
    {
        var root = FindRepositoryRoot();
        if (root is null)
        {
            Check("定位到仓库根目录（BaseCore.slnx）", false, "从 " + AppContext.BaseDirectory + " 向上未找到 BaseCore.slnx");
            return;
        }

        var appsettings = Path.Combine(root, "BaseCore", "appsettings.json");
        var json = File.ReadAllText(appsettings);

        Check("流水号使用独立 Redis 库（SequenceDb: 4）", json.Contains("\"SequenceDb\": 4"));
        Check("分布式锁仍使用 DlsDb: 3", json.Contains("\"DlsDb\": 3"));
        Check("验证码使用独立 Redis 库（CaptchaDb: 2）", json.Contains("\"CaptchaDb\": 2"));
        Check("验证码有效期与键前缀已配置（CaptchaExpirySeconds / CaptchaKeyPrefix）",
            json.Contains("\"CaptchaExpirySeconds\"") && json.Contains("\"CaptchaKeyPrefix\""));
        Check("验证码不参与权限码校验（PermissionCheckSkipControllers 含 Captcha）",
            json.Contains("PermissionCheckSkipControllers") && json.Contains("\"Captcha\""));
        Check("代理信任列表仍在配置中（KnownProxies / KnownNetworks）",
            json.Contains("KnownProxies") && json.Contains("KnownNetworks"));

        // P1-1 回归守卫：健康端点的开关不能又退回「只在 Development 才映射」。
        // 生产形态（直接跑 BaseCore.exe）曾因为 MapDefaultEndpoints 把 /health、/alive 关进
        // IsDevelopment() 而一律 404，而集成测试的 HostFixture 恒为 Development，CI 永远看不到这个缺口。
        var endpoints = Path.Combine(root, "BaseCore.Dependencies", "Extensions.cs");
        var endpointsCode = File.Exists(endpoints) ? StripComments(File.ReadAllText(endpoints)) : string.Empty;
        Check("健康端点不再只认 Development（读 BaseCore:HealthChecks:Public）",
            endpointsCode.Contains("BaseCore:HealthChecks:Public", StringComparison.Ordinal),
            endpoints);
        Check("appsettings.json 显式写出 HealthChecks 开关（生产形态也有 /health）",
            json.Contains("\"HealthChecks\"", StringComparison.Ordinal));

        // P1-6 回归守卫：破坏性迁移（报表布局收敛）必须先归档再删，别把「先删后备份」写回来。
        var dbInit = Path.Combine(root, "BaseCore.DBCore", "BaseCore.DBCore.Domain", "Method", "DBInit.cs");
        var dbInitCode = File.Exists(dbInit) ? File.ReadAllText(dbInit) : string.Empty;
        var archiveIndex = dbInitCode.IndexOf("ArchiveDoomedReports(layoutDb)", StringComparison.Ordinal);
        var deleteIndex = dbInitCode.IndexOf("DELETE FROM sys_report WHERE layoutmode IN (1, 3)", StringComparison.Ordinal);
        Check("报表布局收敛先归档再删（ArchiveDoomedReports 出现在第一条 DELETE 之前）",
            archiveIndex > 0 && deleteIndex > archiveIndex, $"{archiveIndex} / {deleteIndex}");

        // P2-3 回归守卫：JobHost 的 POCO 是手抄的（它不引用 DBCore，独立部署），
        // 历史上 baseurl / fullurl / requestparams / runningsince / runnowtime 都漏过一次。
        // 这里只钉「后加过的列」，不试图做全量一致性比对（SugarColumn 改名会让全量比对误报）。
        var jobEntities = Path.Combine(root, "BaseCore.JobHost", "Data", "JobEntities.cs");
        var jobPoco = File.Exists(jobEntities) ? File.ReadAllText(jobEntities) : string.Empty;
        var missingPoco = new[] { "BaseUrl", "FullUrl", "RequestParams", "RunningSince", "RunNowTime" }
            .Where(name => !jobPoco.Contains(" " + name + " {", StringComparison.Ordinal))
            .ToList();
        Check("JobHost 手抄 POCO 仍带齐后加的列（BaseUrl/FullUrl/RequestParams/RunningSince/RunNowTime）",
            missingPoco.Count == 0, "缺：" + string.Join(", ", missingPoco));
    }

    private static string? FindRepositoryRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        for (var i = 0; i < 10 && dir is not null; i++, dir = dir.Parent)
        {
            if (File.Exists(Path.Combine(dir.FullName, "BaseCore.slnx")))
            {
                return dir.FullName;
            }
        }

        return null;
    }

    #endregion

    #region 静态约定回归

    /// <summary>
    /// 本轮改造的两条硬约束：
    /// 1) 分布式锁/事务特性必须能在"没有配置系统"的环境里被实例化——属性初始化器不能读 <c>App.GetConfig</c>；
    /// 2) <c>BaseServiceT</c> 的所有查询方法都必须套租户范围，不允许某个方法只靠数据库过滤器兜底。
    /// </summary>
    private static void ArchitectureInvariants()
    {
        DlsTranLockAttribute? attribute = null;
        Check("DlsTranLockAttribute 可在无配置环境下实例化（属性初始化器不读配置）",
            Safe(() => attribute = new DlsTranLockAttribute("selftest:{TenantId}")));

        Check("默认启用 Redis 锁与事务", attribute is not null && attribute.Lock && attribute.Tran);
        Check("默认锁超时表示“未指定”，由运行时回落配置", attribute is not null && attribute.TimeoutSeconds == 0);

        var root = FindRepositoryRoot();
        if (root is null)
        {
            Check("定位到仓库根目录（BaseCore.slnx）", false, "从 " + AppContext.BaseDirectory + " 向上未找到 BaseCore.slnx");
            return;
        }

        var baseService = Path.Combine(root, "BaseCore.DBCore", "BaseCore.DBCore.Domain", "Service", "Base", "BaseServiceT.cs");
        Check("BaseServiceT 源码可读", File.Exists(baseService), baseService);
        if (!File.Exists(baseService))
        {
            return;
        }

        // GetById / GetByIdAsync / CheckIdExistAsync / GetListAsync / GetListByIdsAsync(x2) / GetPageListAsync
        var scopeCalls = Regex.Matches(File.ReadAllText(baseService), @"ApplyTenantScope\(").Count;
        Check("所有查询方法都套租户范围（ApplyTenantScope 出现 >= 6 次）", scopeCalls >= 6, scopeCalls.ToString());

        CheckDlsTranLockSplit();
    }

    /// <summary>
    /// 分布式锁/事务特性已按职责拆类：特性只留元数据，执行逻辑在四个协作类里。
    /// 这里用反射断言「拆干净了」——特性不再自己实现过滤器接口，协作类都真实存在。
    /// 目标是防止后续有人图省事把几千行逻辑又塞回特性里。
    /// </summary>
    private static void CheckDlsTranLockSplit()
    {
        var attributeType = typeof(DlsTranLockAttribute);

        Check("DlsTranLockAttribute 只做元数据（不再实现 IAsyncActionFilter）",
            !typeof(IAsyncActionFilter).IsAssignableFrom(attributeType),
            attributeType.GetInterfaces().Select(i => i.Name).Aggregate("", (a, b) => a + " " + b));

        Check("DlsTranLockAttribute 通过 IFilterFactory 产出过滤器",
            typeof(IFilterFactory).IsAssignableFrom(attributeType));

        var assembly = attributeType.Assembly;
        foreach (var name in new[]
                 {
                     "BaseCore.DlsTranLockFilter",
                     "BaseCore.DlsTranLockExecutor",
                     "BaseCore.DlsTranLockLease",
                     "BaseCore.DlsTranTransactionScope",
                     "BaseCore.DlsTranLockKeyBuilder"
                 })
        {
            Check($"协作类存在：{name[(name.LastIndexOf('.') + 1)..]}", assembly.GetType(name) is not null);
        }

        // AOP 代理仍走特性上的 OnExec* 入口，这三个方法不能丢
        foreach (var method in new[] { "OnExec", "OnExecAsync" })
        {
            Check($"AOP 入口保留：{method}", attributeType.GetMethods().Any(m => m.Name == method));
        }
    }

    #endregion

    #region 代码卫生

    /// <summary>
    /// 静态卫生检查：自有代码不得残留与本项目无关的 using。
    /// 历史遗留的 Azure.Core / EF Core / Blazor Components / 达梦驱动 / HttpResults
    /// 都是复制粘贴留下的噪音，它们会把无关依赖（以及 Linux 上不存在的类型）带进编译面。
    /// </summary>
    private static void NoStrayUsings()
    {
        var root = FindRepositoryRoot();
        if (root is null)
        {
            Check("定位到仓库根目录（BaseCore.slnx）", false, "从 " + AppContext.BaseDirectory + " 向上未找到 BaseCore.slnx");
            return;
        }

        string[] ownProjects = ["BaseCore", "BaseCore.Base", "BaseCore.Core", "BaseCore.DBCore",
            "BaseCore.Dependencies", "BaseCore.File", "BaseCore.Redis", "BaseCore.SelfTest"];

        string[] bogus =
        [
            "using Azure.Core;",
            "using Microsoft.EntityFrameworkCore",
            "using Microsoft.AspNetCore.Components;",
            "using Microsoft.AspNetCore.Http.HttpResults;",
            "using static Dm.net.buffer"
        ];

        var files = ownProjects
            .Select(p => Path.Combine(root, p))
            .Where(Directory.Exists)
            .SelectMany(d => Directory.EnumerateFiles(d, "*.cs", SearchOption.AllDirectories))
            .Where(f => !f.Contains(@"\obj\", StringComparison.Ordinal) && !f.Contains(@"\bin\", StringComparison.Ordinal))
            // 自检项目自己的源码里就写着这些待检查的字符串字面量，必须排除，否则永远自我命中
            .Where(f => !f.Contains(Path.Combine("BaseCore.SelfTest", ""), StringComparison.Ordinal))
            .ToArray();

        Check("扫描到自有源码文件（> 150 个）", files.Length > 150, files.Length.ToString());

        var hits = new List<string>();
        foreach (var file in files)
        {
            var text = File.ReadAllText(file);
            foreach (var bogusUsing in bogus)
            {
                if (text.Contains(bogusUsing, StringComparison.Ordinal))
                {
                    hits.Add(Path.GetFileName(file) + " → " + bogusUsing);
                }
            }
        }

        Check("没有残留的无关 using（Azure.Core / EF Core / Components / 达梦驱动 / HttpResults）",
            hits.Count == 0, string.Join("; ", hits));
    }

    #endregion

    #region 项目约定（csproj）

    /// <summary>
    /// 静态回归：分层约定的两条硬约束。
    /// 1) 所有自有项目都开启可空引用类型（<c>&lt;Nullable&gt;enable&lt;/Nullable&gt;</c>）——
    ///    历史报告里曾误判“多数项目未开启”，实测是全开，这里把它固化成用例防止回退；
    /// 2) 整个解决方案只有 <c>BaseCore</c> 一个 <c>Microsoft.NET.Sdk.Web</c> 宿主，
    ///    各模块 <c>.Application</c> 必须是类库（否则会被误当成可运行站点）。
    /// </summary>
    private static void ProjectConventions()
    {
        var root = FindRepositoryRoot();
        if (root is null)
        {
            Check("定位到仓库根目录（BaseCore.slnx）", false, "从 " + AppContext.BaseDirectory + " 向上未找到 BaseCore.slnx");
            return;
        }

        var csprojs = Directory.EnumerateFiles(root, "*.csproj", SearchOption.AllDirectories)
            .Where(f => !f.Contains(@"\obj\", StringComparison.Ordinal) && !f.Contains(@"\bin\", StringComparison.Ordinal))
            // 排除仓库内以源码形式引入的第三方框架
            .Where(f => !f.Contains(Path.DirectorySeparatorChar + "Furion" + Path.DirectorySeparatorChar, StringComparison.Ordinal)
                        && !f.Contains(Path.DirectorySeparatorChar + "SqlSugarCore" + Path.DirectorySeparatorChar, StringComparison.Ordinal))
            .ToArray();

        Check("自有 csproj 数量 >= 19", csprojs.Length >= 19, csprojs.Length.ToString());

        var withoutNullable = csprojs
            .Where(f => !File.ReadAllText(f).Contains("<Nullable>enable</Nullable>", StringComparison.Ordinal))
            .Select(Path.GetFileName)
            .ToArray();
        Check("所有自有项目都开启 Nullable", withoutNullable.Length == 0, string.Join(", ", withoutNullable));

        var webHosts = csprojs
            .Where(f => File.ReadAllText(f).Contains("Microsoft.NET.Sdk.Web", StringComparison.Ordinal))
            .Select(Path.GetFileName)
            .OrderBy(x => x, StringComparer.OrdinalIgnoreCase)
            .ToArray();
        // 2026-11：定时任务调度独立成 BaseCore.JobHost、打印服务独立成 BaseCore.PrintHost、
        // 报表设计/数据源独立成 BaseCore.ReportHost（都自带前后端、可独立部署），
        // 与主宿主 BaseCore 一起是仅有的四个 Web 宿主；模块 .Application 仍然一律是类库。
        Check("解决方案里只有 BaseCore / BaseCore.JobHost / BaseCore.PrintHost / BaseCore.ReportHost 四个 Web 宿主（模块 .Application 都是类库）",
            webHosts.Length == 4
            && webHosts.Contains("BaseCore.csproj", StringComparer.OrdinalIgnoreCase)
            && webHosts.Contains("BaseCore.JobHost.csproj", StringComparer.OrdinalIgnoreCase)
            && webHosts.Contains("BaseCore.PrintHost.csproj", StringComparer.OrdinalIgnoreCase)
            && webHosts.Contains("BaseCore.ReportHost.csproj", StringComparer.OrdinalIgnoreCase),
            string.Join(", ", webHosts));
    }

    #endregion

    #region 后台界面后端（导航树 / 界面配置 / 打包）

    /// <summary>
    /// 后台界面的后端契约：导航树 DTO、两个 MyMenus 接口、匿名界面配置接口、Ui 配置段、Token 里的菜单 claim。
    /// 这些是 BaseCore.Admin 前端唯一的取数入口，形状一变前端就白屏，所以用自检锁住。
    /// 注意：这里只用反射看类型/特性，**不调用** AppSettingsConfigHelper（无宿主时 App.GetConfig 未初始化会抛异常）。
    /// </summary>
    private static void UiBackendReady()
    {
        // 1. 导航树 DTO
        var treeType = typeof(MenuTreeOut);
        Check("导航节点包含 Path（前端路由）", treeType.GetProperty("Path") != null);
        Check("导航节点包含 Icon（BootstrapBlazor 菜单图标）", treeType.GetProperty("Icon") != null);
        Check("导航节点包含 Children（树形结构）",
            treeType.GetProperty("Children")?.PropertyType == typeof(List<MenuTreeOut>));

        // 2. 两个导航接口：必须是 POST，且返回导航树
        var sysMenuController = typeof(BaseCore.Biz.Application.Controller.SysMenuController);
        var sysMyMenus = sysMenuController.GetMethod("MyMenus");
        Check("SysMenuController.MyMenus 存在", sysMyMenus != null);
        Check("SysMenuController.MyMenus 标注 [HttpPost]",
            sysMyMenus?.GetCustomAttributes(typeof(Microsoft.AspNetCore.Mvc.HttpPostAttribute), false).Length == 1);
        Check("SysMenuController.MyMenus 返回 Task<List<MenuTreeOut>>",
            sysMyMenus?.ReturnType == typeof(Task<List<MenuTreeOut>>));

        var platMenuController = typeof(BaseCore.Biz.Application.Controller.PlatMenuController);
        var platMyMenus = platMenuController.GetMethod("MyMenus");
        Check("PlatMenuController.MyMenus 存在", platMyMenus != null);
        Check("PlatMenuController.MyMenus 标注 [HttpPost]",
            platMyMenus?.GetCustomAttributes(typeof(Microsoft.AspNetCore.Mvc.HttpPostAttribute), false).Length == 1);
        Check("PlatMenuController.MyMenus 返回 Task<List<MenuTreeOut>>",
            platMyMenus?.ReturnType == typeof(Task<List<MenuTreeOut>>));

        // 3. 界面配置接口：匿名 + POST（登录页就要取标题）
        var uiController = typeof(BaseCore.Biz.Application.Controller.UiController);
        var profile = uiController.GetMethod("Profile");
        Check("UiController.Profile 返回 UiProfileOut", profile?.ReturnType == typeof(UiProfileOut));
        Check("UiController.Profile 标注 [HttpPost]",
            profile?.GetCustomAttributes(typeof(Microsoft.AspNetCore.Mvc.HttpPostAttribute), false).Length == 1);
        Check("UiController.Profile 允许匿名访问",
            profile?.GetCustomAttributes(typeof(Microsoft.AspNetCore.Authorization.AllowAnonymousAttribute), true).Length > 0);

        // 4. 读取菜单 claim 的辅助属性（导航树按 Token 过滤的依据）
        var httpContextHelper = typeof(HttpContextHelper);
        Check("HttpContextHelper 暴露 MenuIds（系统菜单 claim）", httpContextHelper.GetProperty("MenuIds") != null);
        Check("HttpContextHelper 暴露 PlatformMenuIds（平台菜单 claim）", httpContextHelper.GetProperty("PlatformMenuIds") != null);

        // 5. Ui 配置段：属性存在（值要在宿主里才能读，这里只看形状）
        var configHelper = typeof(AppSettingsConfigHelper);
        var uiProps = new[] { "UiEnabled", "UiTitle", "UiLogo", "UiFooter", "UiPrimaryColor", "UiRoutePrefix", "UiAllowTenantSwitch" };
        var missing = uiProps.Where(name => configHelper.GetProperty(name) is null).ToArray();
        Check("AppSettingsConfigHelper 提供全部 Ui 配置项", missing.Length == 0, string.Join(", ", missing));

        var root = FindRepositoryRoot();
        if (root is null)
        {
            Check("定位到仓库根目录（BaseCore.slnx）", false, "从 " + AppContext.BaseDirectory + " 向上未找到 BaseCore.slnx");
            return;
        }

        var appsettings = Path.Combine(root, "BaseCore", "appsettings.json");
        Check("宿主 appsettings.json 可读", File.Exists(appsettings), appsettings);
        if (!File.Exists(appsettings))
        {
            return;
        }

        var json = File.ReadAllText(appsettings);
        Check("appsettings.json 含 Ui 段", json.Contains("\"Ui\": {", StringComparison.Ordinal));
        Check("appsettings.json 的 Ui:RoutePrefix 为 /admin", json.Contains("\"RoutePrefix\": \"/admin\"", StringComparison.Ordinal));
        Check("appsettings.json 启用内置界面（Ui:Enabled = true）", json.Contains("\"Enabled\": true", StringComparison.Ordinal));
    }

    /// <summary>
    /// 种子菜单必须和界面页面一一对应：删掉了没有后端的 /family 与 /message，
    /// 剩下的节点数固定为 23（系统 13 + 平台 10，含 3 个目录、20 个页面）。
    /// </summary>
    private static void SeedMenusMatchUi()
    {
        var root = FindRepositoryRoot();
        if (root is null)
        {
            Check("定位到仓库根目录（BaseCore.slnx）", false, "从 " + AppContext.BaseDirectory + " 向上未找到 BaseCore.slnx");
            return;
        }

        var file = Path.Combine(root, "BaseCore.DBCore", "BaseCore.DBCore.Domain", "Method", "DBInit.cs");
        Check("种子数据源码可读（DBInit.cs）", File.Exists(file), file);
        if (!File.Exists(file))
        {
            return;
        }

        var code = StripComments(File.ReadAllText(file));

        Check("种子菜单不再包含无后端的 /family（族谱遗留）", !code.Contains("\"/family\"", StringComparison.Ordinal));
        Check("种子菜单不再包含无后端的 /message（消息中心）", !code.Contains("\"/message\"", StringComparison.Ordinal));

        // 只统计节点定义（Type = Menu/Tab），CreateButtons 生成的按钮不算导航节点
        var sysBody = Slice(code, "public static List<SysMenu> InitSysMenu()", "private static List<SysMenu> CreateButtons");
        var platBody = Slice(code, "public static List<PlatMenu> InitPlatMenu()", "private static List<PlatMenu> CreatePlatButtons");

        var sysNodes = Regex.Matches(sysBody, @"Type = SysMenuEnum\.(Menu|Tab)").Count;
        var platNodes = Regex.Matches(platBody, @"Type = SysMenuEnum\.(Menu|Tab)").Count;
        var sysDirs = Regex.Matches(sysBody, @"Type = SysMenuEnum\.Menu").Count;
        var sysTabs = Regex.Matches(sysBody, @"Type = SysMenuEnum\.Tab").Count;
        var platDirs = Regex.Matches(platBody, @"Type = SysMenuEnum\.Menu").Count;
        var platTabs = Regex.Matches(platBody, @"Type = SysMenuEnum\.Tab").Count;

        // 节点数随种子扩张而变：改 InitSysMenu/InitPlatMenu 的导航节点后，要同步这里的期望值
        //（2026-11：业务主数据（Biz*）整体下线；新增「运维管理」分组：系统 定时任务 / 任务执行日志 / 在线用户，
        //  平台 定时任务 / 任务执行日志 / 在线用户，数据库连接从平台「基础数据」挪到运维管理；
        //  同月系统侧再补「打印服务」页签，打印服务二期又补「打印模板」「打印日志」两个后台页签
        //   → 25 = 4 目录 + 21 页面，合计 42）
        Check($"系统菜单节点 {sysDirs + sysTabs} 个（{sysDirs} 个目录 + {sysTabs} 个页面）",
            sysNodes == 24 && sysDirs == 4 && sysTabs == 20, $"节点 {sysNodes} / 目录 {sysDirs} / 页面 {sysTabs}");
        // 2026-11：平台管理新增「联表查询演示」页签（plat_join_demo，/plat/join-demo）→ 18；
        // 同月运维管理新增「文件管理」页签（plat_ops_file，/plat/file）→ 19 = 3 目录 + 16 页面；
        // 同月运维管理再补「打印模板」页签（plat_ops_print，/plat/ops/print）→ 20 = 3 目录 + 17 页面
        Check($"平台菜单节点 {platDirs + platTabs} 个（{platDirs} 个目录 + {platTabs} 个页面）",
            platNodes == 20 && platDirs == 3 && platTabs == 17, $"节点 {platNodes} / 目录 {platDirs} / 页面 {platTabs}");
        Check($"菜单节点合计 {sysNodes + platNodes} 个（{sysDirs + platDirs} 个目录 + {sysTabs + platTabs} 个页面）",
            sysNodes + platNodes == 44, (sysNodes + platNodes).ToString());
        Check("系统菜单种子不含按钮节点（按钮统一由 CreateButtons 生成）",
            !sysBody.Contains("Type = SysMenuEnum.Button", StringComparison.Ordinal));

        // 平台菜单允许「行内按钮」直接种在页签下（没有独立对话框的动作，靠按钮授权）。
        // 这里要求任何内联按钮都必须登记在下面这张清单里，新增时补一条。
        var inlinePlatButtonCodes = Regex
            .Matches(platBody, @"Code = ""(?<code>[a-z0-9_]+)""[\s\S]{0,160}?Type = SysMenuEnum\.Button")
            .Select(m => m.Groups["code"].Value)
            .Distinct(StringComparer.Ordinal)
            .ToList();
        var allowedInlinePlatButtons = new HashSet<string>(StringComparer.Ordinal) { "plat_api_token_regenerate" };
        Check("平台菜单种子的内联按钮仅限已登记清单",
            inlinePlatButtonCodes.All(allowedInlinePlatButtons.Contains),
            string.Join(", ", inlinePlatButtonCodes));
    }

    /// <summary>
    /// 取两个标记之间的源码片段（用于把“节点定义”与“按钮生成”分开统计）
    /// </summary>
    private static string Slice(string source, string startMarker, string endMarker)
    {
        var start = source.IndexOf(startMarker, StringComparison.Ordinal);
        if (start < 0)
        {
            return string.Empty;
        }

        var end = source.IndexOf(endMarker, start + startMarker.Length, StringComparison.Ordinal);
        return end < 0 ? source[start..] : source[start..end];
    }

    /// <summary>
    /// 打包约定：框架包只收可复用的模块程序集，宿主 BaseCore.dll（带 Main 与 appsettings.json）不进包。
    /// </summary>
    private static void PackageExcludesHost()
    {
        var root = FindRepositoryRoot();
        if (root is null)
        {
            Check("定位到仓库根目录（BaseCore.slnx）", false, "从 " + AppContext.BaseDirectory + " 向上未找到 BaseCore.slnx");
            return;
        }

        var file = Path.Combine(root, "BaseCore", "BaseCore.nuspec");
        Check("BaseCore.nuspec 可读", File.Exists(file), file);
        if (!File.Exists(file))
        {
            return;
        }

        var xml = File.ReadAllText(file);

        Check("nuspec 不再使用 BaseCore*.dll 通配（会把宿主程序集收进包）",
            !xml.Contains(@"net10.0\BaseCore*.dll", StringComparison.Ordinal));

        foreach (var pattern in new[]
                 {
                     @"BaseCore.Base*.dll",
                     @"BaseCore.Core.dll",
                     @"BaseCore.DBCore*.dll",
                     @"BaseCore.Dependencies.dll",
                     @"BaseCore.File*.dll",
                     @"BaseCore.Redis*.dll"
                 })
        {
            Check("nuspec 收集模块程序集 " + pattern, xml.Contains(pattern, StringComparison.Ordinal));
        }

        Check("nuspec 不收集宿主程序集 BaseCore.dll",
            !xml.Contains(@"net10.0\BaseCore.dll""", StringComparison.Ordinal));
    }

    /// <summary>
    /// Redis 键统一带应用命名空间（<see cref="AppKeyScope"/>）：同一台服务器上多个引用 BaseCore 的应用
    /// 连同一个 Redis 时，同租户同用户会共用会话 / 菜单权限缓存 / 流水号 / 分布式锁 / 限流计数 / Socket 频道，
    /// 表现为「A 应用登录把 B 应用踢下线」「两个应用抢同一个流水号号段」。
    /// 这里守住每个建键点都调过 <c>AppKeyScope.Scope</c> —— 新增一类键时漏了，隔离就有一个口子。
    /// </summary>
    private static void RedisKeysCarryAppScope()
    {
        var root = FindRepositoryRoot();
        if (root is null)
        {
            Check("定位到仓库根目录（BaseCore.slnx）", false, "自检进程找不到仓库根，无法做源码扫描");
            return;
        }

        // 每个建键点一条：路径 + 该文件里的「建键语义」标记（标记不存在说明文件改了名/挪了位置，这条守卫要跟着改）
        var sites = new (string RelativePath, string Marker)[]
        {
            (@"BaseCore.Core\Service\Cache\LoginCacheService.cs", "LoginCache"),
            (@"BaseCore.Redis\BaseCore.Redis.Domain\RedisCache\UserCacheService.cs", "Permission:RolePermissionCache"),
            (@"BaseCore.Redis\BaseCore.Redis.Domain\RedisCache\CaptchaService.cs", "CaptchaKeyPrefix"),
            (@"BaseCore.Base\BaseCore.Base.Domain\SysNumberRuleService.cs", "number:seq"),
            (@"BaseCore.Core\Filter\DuplicateSubmit\DuplicateSubmitFilter.cs", "DuplicateSubmit"),
            (@"BaseCore.Core\Filter\DlsTranLock\DlsTranLockLease.cs", "AcquireAsync"),
            (@"BaseCore.Admin\Infrastructure\InternalSocket\InternalSocketBackplane.cs", "BaseCore:InternalSocket"),
            (@"BaseCore.Messaging\BaseCore.Messaging.Domain\MessageCenter\Contracts\MessageCenterContracts.cs", "msg:token"),
            (@"BaseCore.Admin\Infrastructure\UiSessionStore.cs", "UiSession"),
            (@"BaseCore.Base\BaseCore.Base.Application\Hosting\UiOnlineSessionCleanup.cs", "UiOnline:CleanupLock"),
            (@"BaseCore.Core\Ex\WebApplicationBuilderExtensions.cs", "AddStackExchangeRedisCache"),
        };

        foreach (var (relativePath, marker) in sites)
        {
            var file = Path.Combine(root, relativePath);
            if (!File.Exists(file))
            {
                Check("Redis 建键点存在：" + marker, false, relativePath);
                continue;
            }

            var text = File.ReadAllText(file);
            Check("Redis 建键点带应用前缀：" + marker,
                text.Contains("AppKeyScope.", StringComparison.Ordinal), relativePath);
        }

        // 开关本身：没有 AppCode 配置，AppKeyScope.Prefix 恒为空，上面全部形同虚设
        var appsettings = Path.Combine(root, "BaseCore", "appsettings.json");
        var json = File.Exists(appsettings) ? File.ReadAllText(appsettings) : string.Empty;
        Check("appsettings.json 提供 AppCode 标记（同机多应用隔离的开关）",
            json.Contains("\"AppCode\"", StringComparison.Ordinal), appsettings);
    }

    #endregion

    #region 鉴权链路（不回查数据库）

    /// <summary>
    /// 静态回归：每条已认证请求只允许打一次 Redis、不允许回查数据库。
    /// 历史实现里 JwtHandler.PipelineAsync 会按 OnlineId 去 SYS_ONLINE 表取在线记录，
    /// 等于把鉴权成本放大成一次数据库往返，并把在线表变成鉴权的第二权威来源。
    /// 现在 Redis 登录缓存是会话有效性的唯一权威来源，SYS_ONLINE 只做在线统计。
    /// </summary>
    private static void AuthPipelineStaysCacheOnly()
    {
        var root = FindRepositoryRoot();
        if (root is null)
        {
            Check("定位到仓库根目录（BaseCore.slnx）", false, "从 " + AppContext.BaseDirectory + " 向上未找到 BaseCore.slnx");
            return;
        }

        var file = Path.Combine(root, "BaseCore.Core", "Middle", "JwtHandler.cs");
        Check("鉴权处理器源码可读（BaseCore.Core/Middle/JwtHandler.cs）", File.Exists(file), file);
        if (!File.Exists(file))
        {
            return;
        }

        // 只看代码，注释里解释“为什么不用这个调用”不算违规
        var code = StripComments(File.ReadAllText(file));

        Check("鉴权管道不回查在线表（不含 GetOnlineById）", !code.Contains("GetOnlineById", StringComparison.Ordinal));
        Check("鉴权管道不重复判断缓存是否存在（不含 CheckIsLoginAsync，一次 GetLoginCacheAsync 足够）",
            !code.Contains("CheckIsLoginAsync", StringComparison.Ordinal));
        Check("鉴权管道按 Redis 缓存里的 Token 比对（cacheData.Token）", code.Contains("cacheData.Token", StringComparison.Ordinal));
    }

    private static string StripComments(string source)
    {
        var withoutBlock = Regex.Replace(source, @"/\*.*?\*/", " ", RegexOptions.Singleline);
        return Regex.Replace(withoutBlock, @"//[^\r\n]*", " ");
    }

    #endregion

    #region 图形验证码

    /// <summary>
    /// 验证码生成器（零依赖实现：5x7 点阵字模 + 手写 PNG 编码）的回归用例：
    /// 校验字符集、PNG 文件结构与 IHDR 尺寸、Data URL 前缀、随机性、参数越界与缓存服务约定。
    /// </summary>
    private static void CaptchaGeneration()
    {
        var generator = new CaptchaGenerator();
        var result = generator.Generate(200, 80, 4);

        Check("验证码长度等于请求长度", result.Code.Length == 4, result.Code);
        Check("验证码字符全部来自默认字符集",
            result.Code.All(c => CaptchaGenerator.DefaultAlphabet.Contains(c)), result.Code);
        Check("默认字符集不含易混淆字符 0/O/1/I",
            !CaptchaGenerator.DefaultAlphabet.Any(c => c is '0' or 'O' or '1' or 'I'),
            CaptchaGenerator.DefaultAlphabet);

        var bytes = result.ImageBytes;
        byte[] signature = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A];
        Check("输出是 PNG（8 字节文件头正确）",
            bytes.Length > 8 && bytes.Take(8).SequenceEqual(signature),
            bytes.Length > 8 ? Convert.ToHexString(bytes, 0, 8) : "<空>");
        Check("PNG 以 IEND 块结束",
            bytes.Length > 12 && Encoding.ASCII.GetString(bytes, bytes.Length - 8, 4) == "IEND");

        // IHDR 数据区从第 16 字节开始：宽 4 字节 + 高 4 字节 + 位深 + 颜色类型
        var width = ReadInt32(bytes, 16);
        var height = ReadInt32(bytes, 20);
        Check("IHDR 尺寸与请求一致（200x80）", width == 200 && height == 80, $"{width}x{height}");
        Check("PNG 为 8bit TrueColor（位深 8 / 颜色类型 2）",
            bytes.Length > 26 && bytes[24] == 8 && bytes[25] == 2,
            bytes.Length > 26 ? $"位深={bytes[24]}, 颜色类型={bytes[25]}" : "字节不足");

        Check("Base64Image 是可直接用于 <img src> 的 Data URL",
            result.Base64Image.StartsWith("data:image/png;base64,", StringComparison.Ordinal)
            && result.Base64Image.Length > 64);

        var codes = Enumerable.Range(0, 5).Select(_ => generator.GenerateCode(4)).ToHashSet(StringComparer.Ordinal);
        Check("连续生成的验证码互不相同", codes.Count == 5, string.Join(",", codes));

        var again = generator.Generate(200, 80, 4);
        Check("两张验证码图片字节不相同（随机噪点/抖动生效）", !again.ImageBytes.SequenceEqual(bytes));

        Check("宽度越界被拒绝（10 < 60）", !Safe(() => generator.Generate(10, 80, 4)));
        Check("高度越界被拒绝（401 > 400）", !Safe(() => generator.Generate(200, 401, 4)));
        Check("验证码长度 0 被拒绝", !Safe(() => generator.GenerateCode(0)));

        Check("CaptchaService 使用独立库号 2（与 Redis:CaptchaDb 一致）", Redis.CaptchaService.DefaultDb == 2);
        Check("CaptchaService 实现 ICaptchaService（可被 DI 以接口注入）",
            typeof(Redis.ICaptchaService).IsAssignableFrom(typeof(Redis.CaptchaService)));
    }

    private static int ReadInt32(byte[] data, int offset)
        => (data[offset] << 24) | (data[offset + 1] << 16) | (data[offset + 2] << 8) | data[offset + 3];

    #endregion

    #region 接口动词约定

    /// <summary>
    /// 所有接口一律 POST（唯一例外：文件流式读取同时保留 GET）。
    /// 原因：① GET 只能靠查询串承载条件，长度有限（Kestrel 请求行上限 + 浏览器/代理限制），
    /// 结构化搜索（<c>QueryParams.FiledParams</c>）一旦变大就会被截断或 414；
    /// ② 统一动词后前端不用再记"哪个用 GET、哪个用 POST"，改动成本最低。
    /// <c>FileController.Stream</c> 保留 GET 是因为 <c>SYS_FILE.Url</c> 里存的就是
    /// <c>/api/file/stream?fileKey=...</c>，且浏览器 <c>&lt;img src&gt;</c> 只能发 GET；
    /// 它同时支持 POST，调用方仍然可以统一用 POST。
    /// </summary>
    private static void EndpointsArePost()
    {
        // 唯一允许同时保留 GET 的动作（且必须同时支持 POST）
        var allowGet = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "Stream" };

        var assemblies = new[]
        {
            typeof(BaseCore.Base.Application.Controller.AuthController).Assembly,
            typeof(BaseCore.Files.Application.FileController).Assembly,
            typeof(BaseCore.Biz.Application.Controller.PlatMenuController).Assembly,
            typeof(BaseCore.Messaging.Application.Controller.MqOutboxController).Assembly,
        };

        var notPost = new List<string>();
        var unexpectedGet = new List<string>();
        var streamMissingPost = false;
        var scanned = 0;
        var implicitVerb = 0;

        foreach (var assembly in assemblies)
        {
            foreach (var type in assembly.GetTypes())
            {
                if (!type.IsClass || type.IsAbstract || !type.Name.EndsWith("Controller", StringComparison.Ordinal))
                {
                    continue;
                }

                foreach (var method in type.GetMethods(BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly))
                {
                    // 只取路由动词特性本身：GetCustomAttributes() 会把方法上所有特性都实例化一遍，
                    // 其中像 DlsTranLockAttribute 这类特性在属性初始化时会读配置（App.GetConfig），
                    // 自检进程没有宿主，Furion.App 的静态构造会抛 NullReferenceException。
                    var verbs = method
                        .GetCustomAttributes<Microsoft.AspNetCore.Mvc.Routing.HttpMethodAttribute>(inherit: false)
                        .SelectMany(x => x.HttpMethods)
                        .Select(x => x.ToUpperInvariant())
                        .ToHashSet(StringComparer.Ordinal);

                    scanned++;

                    // 没有显式动词特性的动作走 Furion 的命名约定：Get/Find/Fetch/Query → GET，
                    // Add/Create/Insert/Submit → POST，其余兜底 POST（AuthController.Session 就是兜底 POST）。
                    // 所以判定「是否支持 POST」要把约定算进来，只看特性会把隐含 POST 误报成失败。
                    if (verbs.Count == 0)
                    {
                        implicitVerb++;

                        if (IsGetByConvention(method.Name))
                        {
                            notPost.Add($"{type.Name}.{method.Name}[约定 GET]");
                        }
                    }
                    else if (!verbs.Contains("POST"))
                    {
                        notPost.Add($"{type.Name}.{method.Name}[{string.Join("|", verbs)}]");
                    }

                    if (verbs.Contains("GET") && !allowGet.Contains(method.Name))
                    {
                        unexpectedGet.Add($"{type.Name}.{method.Name}");
                    }

                    if (method.Name == "Stream" && !verbs.Contains("POST"))
                    {
                        streamMissingPost = true;
                    }
                }
            }
        }

        Check("控制器动作可被反射扫描", scanned > 0, $"扫描到 {scanned} 个动作");
        Check("所有动作都支持 POST（含 Logout / Download / Get / List）",
            notPost.Count == 0, string.Join(", ", notPost));
        Check("未显式声明动词的动作只按 Furion 约定兜底 POST（不会退化成 GET）",
            implicitVerb == 0 || notPost.Count == 0, $"隐含动词动作 {implicitVerb} 个");
        Check("除 Stream 外没有任何动作声明 GET",
            unexpectedGet.Count == 0, string.Join(", ", unexpectedGet));
        Check("Stream 同时支持 GET 与 POST（历史文件链接 + <img src> 与统一 POST 都可用）",
            !streamMissingPost);
    }

    /// <summary>
    /// Furion 的命名约定里会被映射成 GET 的动作前缀（其余未显式声明动词的动作都兜底为 POST）
    /// </summary>
    private static bool IsGetByConvention(string actionName)
        => actionName.StartsWith("Get", StringComparison.OrdinalIgnoreCase)
           || actionName.StartsWith("Find", StringComparison.OrdinalIgnoreCase)
           || actionName.StartsWith("Fetch", StringComparison.OrdinalIgnoreCase)
           || actionName.StartsWith("Query", StringComparison.OrdinalIgnoreCase);

    #endregion

    #region 接口参数约定

    /// <summary>
    /// 所有接口参数都必须是类（请求体 DTO），不允许裸主键/集合/字符串。
    /// 原因：<c>/api/xxx/get/{id}</c> 这种路由段写法会把"参数位置"焊死在路由里——
    /// 想加一个参数就得改路由（老调用方全挂），想传复杂条件只能用查询串（有长度上限），
    /// 而且前端必须记住"哪个参数走路径、哪个走 query"。
    /// 统一成请求体类后：加字段不动路由，条件大小不受 URL 限制，前端只发 JSON。
    /// 允许的例外只有两类：<c>CancellationToken</c>（框架基建）、<c>IFormFile</c>（multipart 文件本体），
    /// 以及 <c>FileController.Stream</c> 的 <c>fileKey</c>（它同时是浏览器直链/<c>&lt;img src&gt;</c> 的 GET 地址）。
    /// </summary>
    private static void ActionParametersAreClasses()
    {
        var assemblies = new[]
        {
            typeof(BaseCore.Base.Application.Controller.AuthController).Assembly,
            typeof(BaseCore.Files.Application.FileController).Assembly,
            typeof(BaseCore.Biz.Application.Controller.PlatMenuController).Assembly,
            typeof(BaseCore.Messaging.Application.Controller.MqOutboxController).Assembly,
        };

        var offenders = new List<string>();
        var dtoCount = 0;
        var scanned = 0;

        foreach (var assembly in assemblies)
        {
            foreach (var type in assembly.GetTypes())
            {
                if (!type.IsClass || type.IsAbstract || !type.Name.EndsWith("Controller", StringComparison.Ordinal))
                {
                    continue;
                }

                foreach (var method in type.GetMethods(BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly))
                {
                    var verbs = method
                        .GetCustomAttributes<Microsoft.AspNetCore.Mvc.Routing.HttpMethodAttribute>(inherit: false)
                        .SelectMany(x => x.HttpMethods)
                        .ToHashSet(StringComparer.OrdinalIgnoreCase);

                    if (verbs.Count == 0)
                    {
                        continue;
                    }

                    scanned++;

                    foreach (var parameter in method.GetParameters())
                    {
                        var t = parameter.ParameterType;

                        if (t == typeof(CancellationToken) || typeof(IFormFile).IsAssignableFrom(t))
                        {
                            continue;
                        }

                        // 唯一例外：流式读取的直链地址（?fileKey=xxx）
                        if (method.Name == "Stream" && parameter.Name == "fileKey")
                        {
                            continue;
                        }

                        var isDtoClass = t.IsClass
                            && !t.IsArray
                            && t.Namespace is not null
                            && t.Namespace.StartsWith("BaseCore", StringComparison.Ordinal);

                        if (!isDtoClass)
                        {
                            offenders.Add($"{type.Name}.{method.Name}({parameter.Name}: {t.Name})");
                            continue;
                        }

                        dtoCount++;
                    }
                }
            }
        }

        Check("控制器动作可被反射扫描", scanned > 0, $"扫描到 {scanned} 个动作");
        Check("所有动作参数都是请求体类（无裸主键/集合/字符串）",
            offenders.Count == 0, string.Join(", ", offenders));
        Check("请求体类参数数量合理（接口确实用了 DTO 传参）",
            dtoCount >= 40, $"统计到 {dtoCount} 个 DTO 参数");
    }

    #endregion

    #region 基础设施

    private static void Run(string group, Action action)
    {
        Console.WriteLine($"[{group}]");
        try
        {
            action();
        }
        catch (Exception ex)
        {
            var root = ex.GetBaseException();
            Check($"{group} 执行未抛异常", false, $"{root.GetType().Name}: {root.Message}");
        }

        Console.WriteLine();
    }

    private static void Check(string name, bool ok, string? detail = null)
    {
        _total++;
        if (ok)
        {
            Console.WriteLine("  [PASS] " + name);
            return;
        }

        _failed.Add(string.IsNullOrWhiteSpace(detail) ? name : $"{name} → {detail}");
        Console.WriteLine("  [FAIL] " + name + (string.IsNullOrWhiteSpace(detail) ? "" : " → " + detail));
    }

    private static bool Safe(Action action)
    {
        try
        {
            action();
            return true;
        }
        catch
        {
            return false;
        }
    }

    private static string Describe(IReadOnlyList<IConditionalModel> models)
        => models.Count == 0
            ? "实际 0 条"
            : "实际 " + string.Join("; ", models.Cast<ConditionalModel>()
                .Select(x => $"{x.FieldName} {x.ConditionalType} {(x.FieldValue is null ? "<null>" : "'" + x.FieldValue + "'")}"));

    private static string DescribeOrder(IReadOnlyList<OrderByModel> models)
        => models.Count == 0
            ? "实际 0 条"
            : "实际 " + string.Join("; ", models.Select(x => $"{x.FieldName} {x.OrderByType}"));

    private static void TrySetUtf8Output()
    {
        try
        {
            Console.OutputEncoding = Encoding.UTF8;
        }
        catch
        {
            // 某些终端不支持切换编码，忽略即可
        }
    }

    #endregion
}
