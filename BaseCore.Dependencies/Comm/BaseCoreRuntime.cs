using Furion;
using System;

namespace BaseCore
{
    /// <summary>
    /// 建库模式
    /// </summary>
    /// <remarks>
    /// <list type="bullet">
    /// <item><description><see cref="None"/>：完全不碰库（不建表、不补列、不写种子），消费方自己管库结构；</description></item>
    /// <item><description><see cref="Ensure"/>：默认值，保持历史行为——CodeFirst 增量建表/补列 + 幂等种子；</description></item>
    /// <item><description><see cref="Migrate"/>：在 Ensure 之上执行 <c>sql/schema/{dialect}</c> 下的版本化脚本，
    /// 并把已应用脚本记录到 <c>SYS_SCHEMA_VERSION</c>（校验和防篡改、一脚本一事务、失败中断启动）。</description></item>
    /// </list>
    /// </remarks>
    public enum BaseSchemaMode
    {
        /// <summary>完全不碰库</summary>
        None = 0,

        /// <summary>增量建表/补列 + 幂等种子（历史行为）</summary>
        Ensure = 1,

        /// <summary>版本化脚本迁移</summary>
        Migrate = 2,
    }

    /// <summary>
    /// BaseCore 运行期开关
    /// </summary>
    /// <remarks>
    /// 全部通过配置读取、缺省值等于历史行为，因此升级本身不会改变任何现有部署的表现：
    /// <list type="bullet">
    /// <item><c>BaseCore:Schema:Mode</c> —— <c>None</c> / <c>Ensure</c> / <c>Migrate</c>，默认 <c>Ensure</c>；</item>
    /// <item><c>BaseCore:Schema:Seed</c> —— 是否写种子数据（菜单/字典/模板租户等），默认 <c>true</c>；</item>
    /// <item><c>BaseCore:Modules:AuditNames</c> —— 列表是否回填「创建人/修改人」昵称（需要 <c>SYS_USER</c>），默认 <c>true</c>；</item>
    /// <item><c>BaseCore:Modules:OnlineTracking</c> —— 已认证请求是否刷新 <c>SYS_ONLINE</c> 最后活跃时间，默认 <c>true</c>；</item>
    /// <item><c>Security:PermissionMode</c> —— <c>Lenient</c>（历史行为：无法推导的动作不校验）/ <c>Shadow</c>（只记录未登记动作、不拦截，上线前收集用）/ <c>Strict</c>（fail-closed）。</item>
    /// </list>
    /// 环境变量 <c>BASECORE_SKIP_MIGRATE=1</c> 优先级最高，等价于 <c>Schema:Mode=None</c>（数据库坏了要先把服务拉起来时的逃生阀）。
    /// </remarks>
    public static class BaseCoreRuntime
    {
        /// <summary>逃生阀环境变量名</summary>
        public const string SkipMigrateEnvironmentVariable = "BASECORE_SKIP_MIGRATE";

        /// <summary>
        /// 当前建库模式（每次读取配置，便于运维热改 / 测试覆盖）
        /// </summary>
        public static BaseSchemaMode SchemaMode
        {
            get
            {
                // 逃生阀：数据库结构损坏、脚本写错时先把服务拉起来再排查
                if (string.Equals(Environment.GetEnvironmentVariable(SkipMigrateEnvironmentVariable), "1", StringComparison.Ordinal))
                {
                    return BaseSchemaMode.None;
                }

                var raw = ReadString("BaseCore:Schema:Mode");
                return raw?.Trim().ToLowerInvariant() switch
                {
                    "none" or "off" or "disabled" => BaseSchemaMode.None,
                    "migrate" or "migration" => BaseSchemaMode.Migrate,
                    "ensure" or "auto" => BaseSchemaMode.Ensure,
                    _ => BaseSchemaMode.Ensure, // 未配置 = 历史行为
                };
            }
        }

        /// <summary>
        /// 代码级覆盖种子开关（<c>AddBaseCore(o =&gt; o.EnableSeed = false)</c> 时由装配层写入）
        /// </summary>
        /// <remarks>为空表示不覆盖，仍按 <c>BaseCore:Schema:Seed</c> 配置走。</remarks>
        public static bool? SeedOverride { get; set; }

        /// <summary>
        /// 是否允许写种子数据（菜单、字典、模板租户、导入配置等）
        /// </summary>
        public static bool SeedEnabled => SeedOverride ?? (ReadBool("BaseCore:Schema:Seed") ?? true);

        /// <summary>
        /// 是否允许回填审计人昵称（列表在独立库里没有 <c>SYS_USER</c> 时可关掉）
        /// </summary>
        public static bool AuditNamesEnabled => ReadBool("BaseCore:Modules:AuditNames") ?? true;

        /// <summary>
        /// 是否允许刷新在线用户最后活跃时间
        /// </summary>
        public static bool OnlineTrackingEnabled => ReadBool("BaseCore:Modules:OnlineTracking") ?? true;

        /// <summary>
        /// 权限码模式：Lenient（默认，无法推导的动作不校验）/ Shadow（记录但不拦截）/ Strict（fail-closed）
        /// </summary>
        public static string PermissionMode => ReadString("Security:PermissionMode") ?? "Lenient";

        /// <summary>
        /// 是否 fail-closed（无法推导出权限码时拒绝访问）
        /// </summary>
        public static bool IsPermissionStrict
            => string.Equals(PermissionMode, "Strict", StringComparison.OrdinalIgnoreCase);

        /// <summary>
        /// 是否只记录不拦截（无法推导出权限码时记一次告警，仍放行）
        /// </summary>
        /// <remarks>
        /// 灰度切换用：先跑一段 <c>Shadow</c>，按日志把未登记的 <c>控制器:动作</c> 补进
        /// <c>JwtHandler.CustomActionPermissions</c>，确认日志不再增长后再切 <c>Strict</c>。
        /// </remarks>
        public static bool IsPermissionShadow
            => string.Equals(PermissionMode, "Shadow", StringComparison.OrdinalIgnoreCase);

        /// <summary>
        /// 错误响应模型：<c>Unify</c>（默认，<see cref="ApiRepData{T}"/> 信封）/ <c>ProblemDetails</c>（RFC 7807）。
        /// </summary>
        /// <remarks>
        /// 选 <c>ProblemDetails</c> 时异常走标准 `UseExceptionHandler` + `AddProblemDetails()`，
        /// 与 Furion 的统一结果不再叠加；只在「新服务、前端按标准协议写」时打开。
        /// </remarks>
        public static string ErrorModel => ReadString("BaseCore:ErrorModel") ?? "Unify";

        /// <summary>
        /// 是否使用 RFC 7807 标准错误响应
        /// </summary>
        public static bool IsProblemDetails
            => string.Equals(ErrorModel, "ProblemDetails", StringComparison.OrdinalIgnoreCase);

        /// <summary>
        /// 业务码是否随响应返回（前端已按 message 判断时可关掉，减小响应体）
        /// </summary>
        public static bool BizCodeEnabled => ReadBool("BaseCore:Modules:BizCode") ?? true;

        /// <summary>
        /// 读字符串配置：容错处理（单元自检 / 控制台宿主里 Furion 的静态 App 尚未初始化，
        /// 直接调 <c>ConfigAccessor.Get</c> 会抛空引用，权限码推导又在自检里被反射调用）。
        /// </summary>
        private static string? ReadString(string key)
        {
            try
            {
                return ConfigAccessor.Get<string>(key);
            }
            catch (Exception)
            {
                return null;
            }
        }

        /// <summary>
        /// 读布尔配置（同上：拿不到配置就返回 null，由调用方回落到默认值）
        /// </summary>
        private static bool? ReadBool(string key)
        {
            try
            {
                return ConfigAccessor.Get<bool?>(key);
            }
            catch (Exception)
            {
                return null;
            }
        }
    }
}
