namespace BaseCore
{
    /// <summary>
    /// 默认密码 / JWT 超时的读写视图（存在 SYS_CONFIG，平台行 TenantId=PLATFORM，租户行按租户编码）。
    /// </summary>
    /// <remarks>
    /// 这里只放“形状”，不引用 Domain 层的 RuntimeSettingHelper（ViewModel 不能反向依赖 Domain），
    /// 默认值按约定写死，与 RuntimeSettingHelper 的同名常量保持一致。
    /// </remarks>
    public class UiSecuritySettingDto
    {
        /// <summary>当前作用域生效的默认密码（新增用户不填密码时使用）</summary>
        public string DefaultPassword { get; set; } = "123456";

        /// <summary>当前作用域生效的 JWT 超时（分钟）</summary>
        public int JwtExpiredMinutes { get; set; }

        /// <summary>默认密码是否来自上级（本作用域没有自己的行）</summary>
        public bool DefaultPasswordInherited { get; set; }

        /// <summary>JWT 超时是否来自上级/配置文件（本作用域没有合法配置）</summary>
        public bool JwtExpiredInherited { get; set; }

        /// <summary>当前作用域（平台为 PLATFORM，租户为租户编码）</summary>
        public string Scope { get; set; } = "PLATFORM";

        /// <summary>默认密码在 SYS_CONFIG 里的编码</summary>
        public string DefaultPasswordCode { get; set; } = "sys.defaultPassword";

        /// <summary>JWT 超时在 SYS_CONFIG 里的编码（CODE 列 varchar(20)，所以是短码）</summary>
        public string JwtExpiredCode { get; set; } = "sys.jwtTimeout";

        /// <summary>默认密码的兜底值（界面用于提示）</summary>
        public string FallbackPassword { get; set; } = "123456";

        /// <summary>服务配置文件里的 JWT 超时（分钟），未配置时界面显示它作为兜底</summary>
        public int FallbackJwtExpiredMinutes { get; set; } = JWTConfigHelper.ExpiredTime;

        // ===== 下面这几个只给界面用：把「本作用域的配置」与「当前生效值」分开 =====
        // 以前的界面把生效值直接塞进输入框，用户在租户页点开就看到平台默认密码，
        // 不改直接保存也会把它写成一条租户行 —— 看起来「不分平台/租户」，实际是自己覆盖掉了自己。

        /// <summary>本作用域自己配的默认密码；空 = 本作用域没有这一行（跟随上级/兜底）</summary>
        public string? OwnDefaultPassword { get; set; }

        /// <summary>本作用域自己配的 JWT 超时（分钟）；0 = 本作用域没有合法配置</summary>
        public int OwnJwtExpiredMinutes { get; set; }

        /// <summary>上级（平台作用域）配的默认密码；本作用域就是平台时为空</summary>
        public string? PlatformDefaultPassword { get; set; }

        /// <summary>上级（平台作用域）配的 JWT 超时（分钟）；0 = 平台也没单独配</summary>
        public int PlatformJwtExpiredMinutes { get; set; }

        /// <summary>默认密码生效值来源：own（本作用域）/ platform（平台默认）/ fallback（兜底值）</summary>
        public string DefaultPasswordSource { get; set; } = "fallback";

        /// <summary>JWT 超时生效值来源：own（本作用域）/ platform（平台默认）/ file（服务配置文件）</summary>
        public string JwtExpiredSource { get; set; } = "file";
    }
}
