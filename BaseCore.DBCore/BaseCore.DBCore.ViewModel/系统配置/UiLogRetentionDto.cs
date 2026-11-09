namespace BaseCore
{
    /// <summary>
    /// 日志保留天数的读写视图（存在 SYS_CONFIG，平台行 TenantId=PLATFORM，租户行按租户编码）。
    /// </summary>
    /// <remarks>
    /// 与 <see cref="UiSecuritySettingDto"/> 同一套「本作用域值 / 生效值 / 来源」三段式：
    /// 输入框放 <see cref="OwnDays"/>（0 = 本作用域没配，跟随上级），
    /// 生效值 <see cref="EffectiveDays"/> 只用于显示，避免用户点开就误以为已经覆盖了平台默认。
    /// 取值优先级：本租户行 → 平台行 → 默认 180 天（见 RuntimeSettingHelper.ResolveLogRetentionDays）。
    /// </remarks>
    public class UiLogRetentionDto
    {
        /// <summary>当前作用域（平台为 PLATFORM，租户为租户编码）</summary>
        public string Scope { get; set; } = "PLATFORM";

        /// <summary>配置在 SYS_CONFIG 里的编码（CODE 列 varchar(20)，所以是短码）</summary>
        public string Code { get; set; } = "sys.logRetention";

        /// <summary>本作用域自己配的天数；0 = 本作用域没有这一行（跟随上级 / 默认值）</summary>
        public int OwnDays { get; set; }

        /// <summary>当前作用域生效的天数</summary>
        public int EffectiveDays { get; set; } = 180;

        /// <summary>生效值是否来自上级（本作用域没有自己的合法配置）</summary>
        public bool Inherited { get; set; }

        /// <summary>上级（平台作用域）配的天数；本作用域就是平台时为 0</summary>
        public int PlatformDays { get; set; }

        /// <summary>生效值来源：own（本作用域）/ platform（平台默认）/ default（代码兜底 180 天）</summary>
        public string Source { get; set; } = "default";

        /// <summary>代码兜底的默认天数（界面提示用）</summary>
        public int DefaultDays { get; set; } = 180;

        /// <summary>允许填写的最小天数</summary>
        public int MinDays { get; set; } = 1;

        /// <summary>允许填写的最大天数</summary>
        public int MaxDays { get; set; } = 3650;
    }
}
