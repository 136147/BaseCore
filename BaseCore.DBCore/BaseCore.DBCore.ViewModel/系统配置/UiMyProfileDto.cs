namespace BaseCore.DBCore.ViewModel
{
    /// <summary>
    /// 当前登录用户的个人信息（自助读取，不做权限码校验）
    /// </summary>
    /// <remarks>
    /// 与 <see cref="UiProfileOut"/>（后台界面品牌/运行信息）不是一回事，这里只有“自己的账号资料”；
    /// 故意不叫 *OutDto：它不是实体派生类型，SelfTest 的“OutDto 必须继承同名实体”约定不适用。
    /// </remarks>
    public class UiMyProfileOut
    {
        /// <summary>用户主键</summary>
        public decimal UserId { get; set; }

        /// <summary>登录账号（SYS_USER.USERCODE）</summary>
        public string? Account { get; set; }

        /// <summary>用户名（不可自助修改）</summary>
        public string? UserName { get; set; }

        /// <summary>昵称（界面显示名）</summary>
        public string? NickName { get; set; }

        /// <summary>邮箱（消息中心的邮件收件地址）</summary>
        public string? Email { get; set; }

        /// <summary>手机号（短信渠道收件地址）</summary>
        public string? Phone { get; set; }

        /// <summary>头像地址；空 = 界面用昵称首字/账号首字母兜底</summary>
        public string? AvatarUrl { get; set; }

        /// <summary>所属租户编码（平台账号为 PLATFORM）</summary>
        public string? TenantId { get; set; }

        /// <summary>所属租户名称（平台账号为「平台」）</summary>
        public string? TenantName { get; set; }

        /// <summary>是否平台身份</summary>
        public bool IsPlatformUser { get; set; }

        /// <summary>用户类型文案（租户用户 / 平台管理员 / 超级管理员）</summary>
        public string? UserTypeText { get; set; }
    }

    /// <summary>
    /// 个人信息保存请求（只允许改自己的昵称/邮箱/手机号/头像）
    /// </summary>
    public class UiMyProfileSave
    {
        /// <summary>昵称</summary>
        public string? NickName { get; set; }

        /// <summary>邮箱</summary>
        public string? Email { get; set; }

        /// <summary>手机号</summary>
        public string? Phone { get; set; }

        /// <summary>头像地址</summary>
        public string? AvatarUrl { get; set; }
    }

    /// <summary>
    /// 自助修改密码请求（必须校验旧密码）
    /// </summary>
    public class UiMyPasswordDto
    {
        /// <summary>原密码</summary>
        public string? OldPassword { get; set; }

        /// <summary>新密码（至少 6 位）</summary>
        public string? NewPassword { get; set; }
    }
}
