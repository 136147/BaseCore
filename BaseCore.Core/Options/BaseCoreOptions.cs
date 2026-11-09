using Microsoft.Extensions.Configuration;

namespace BaseCore.Core
{
    /// <summary>
    /// BaseCore 装配开关（对应 <c>appsettings.json</c> 的 <c>BaseCore</c> 段）
    /// </summary>
    /// <remarks>
    /// 老版本只有 <c>AddCustomInit()</c> 一个入口，它会一次性做完所有事：
    /// 扫 16 个模块程序集、注册 JWT/Redis/限流/统一结果、无条件建表补种子。
    /// 只借用底座鉴权、不需要底座数据表的消费方没法只取一半。
    /// <para>
    /// 现在的分层：<c>AddBaseCore()</c>（组合壳）→ <c>AddBaseCoreCore</c>（配置/Redis/限流/CORS/序列化）
    /// → <c>AddBaseCoreApi</c>（JWT/控制器/过滤器/统一结果）→ <c>AddBaseCoreData</c>（SqlSugar/AOP/事务）；
    /// 每一层都能单独调用，也能用本类型的开关关掉不需要的部分。旧的 <c>AddCustomInit()</c> 保留并等价于 <c>AddBaseCore()</c>。
    /// </para>
    /// </remarks>
    public sealed class BaseCoreOptions
    {
        /// <summary>
        /// 配置节名
        /// </summary>
        public const string SectionName = "BaseCore";

        /// <summary>
        /// 是否注册 JWT 认证与全局授权（<c>false</c> 时接口不再要求登录，慎用）
        /// </summary>
        public bool EnableJwt { get; set; } = true;

        /// <summary>
        /// 是否注册 Redis（单例连接 + 分布式缓存；JWT 会话缓存依赖它）
        /// </summary>
        public bool EnableRedis { get; set; } = true;

        /// <summary>
        /// 是否启用「接口级权限码」校验（配合 JWT 的 <c>enableGlobalAuthorize</c>）
        /// </summary>
        public bool EnablePermission { get; set; } = true;

        /// <summary>
        /// 是否挂操作日志 / 接口访问日志 / 重复提交三个过滤器
        /// </summary>
        public bool EnableFilters { get; set; } = true;

        /// <summary>
        /// 是否接入 Serilog（控制台 + 滚动文件），并把 <c>LogSaveHelper</c> 的文本文件降级为兜底
        /// </summary>
        /// <remarks>
        /// <c>false</c> 时完全回到「<c>Data/{类型}/*.txt</c>」的老行为；
        /// 只引用 <c>BaseCore.Dependencies</c> 的消费方本来就拿不到结构化日志，行为不受影响。
        /// </remarks>
        public bool EnableLogging { get; set; } = true;

        /// <summary>
        /// 是否启用 IP 限流
        /// </summary>
        public bool EnableRateLimit { get; set; } = true;

        /// <summary>
        /// 是否启用统一结果包装（<see cref="CustomUnifyResultProvider"/>）
        /// </summary>
        public bool EnableUnifyResult { get; set; } = true;

        /// <summary>
        /// 是否注册 SqlSugar 连接与 AOP（<c>false</c> 时底座数据访问整体不可用）
        /// </summary>
        public bool EnableData { get; set; } = true;

        /// <summary>
        /// 是否在建表阶段执行 <c>DBInit.InitDBTable()</c>（<c>false</c> 完全不碰库）
        /// </summary>
        /// <remarks>
        /// 与 <c>BaseCore:Schema:Mode</c> 的区别：本开关决定<b>调不调</b>建表，
        /// <c>Schema:Mode</c> 决定<b>怎么建</b>（None/Ensure/Migrate）。
        /// </remarks>
        public bool EnableSchema { get; set; } = true;

        /// <summary>
        /// 是否写入种子数据（菜单、字典、内置角色、模板租户等）
        /// </summary>
        /// <remarks>
        /// 为空时按 <c>BaseCore:Schema:Seed</c>（默认 <c>true</c>）；
        /// 显式赋值会覆盖配置，便于宿主用代码定制。
        /// </remarks>
        public bool? EnableSeed { get; set; }

        /// <summary>
        /// 是否把 <see cref="ApiAssemblies"/>（或内置的 16 个模块程序集）并入 Furion 扫描清单
        /// </summary>
        public bool EnableApiScan { get; set; } = true;

        /// <summary>
        /// 自定义需要扫描的模块程序集名；为空时用内置清单
        /// </summary>
        public string[]? ApiAssemblies { get; set; }

        /// <summary>
        /// 从配置读取
        /// </summary>
        public static BaseCoreOptions FromConfiguration(IConfiguration? configuration)
        {
            var options = new BaseCoreOptions();
            configuration?.GetSection(SectionName).Bind(options);
            return options;
        }
    }
}
