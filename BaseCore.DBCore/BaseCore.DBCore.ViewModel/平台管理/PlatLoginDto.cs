using System.ComponentModel.DataAnnotations;

namespace BaseCore.DBCore.ViewModel
{
    /// <summary>
    /// 平台登录请求
    /// </summary>
    public class PlatLoginDto
    {
        /// <summary>
        /// 登录账号
        /// </summary>
        [Required(ErrorMessage = "登录账号不能为空！")]
        public string Account { get; set; } = string.Empty;

        /// <summary>
        /// 密码
        /// </summary>
        [Required(ErrorMessage = "密码不能为空！")]
        public string Password { get; set; } = string.Empty;

        /// <summary>
        /// 登录设备类型
        /// </summary>
        public DeviceTypeEnum DeviceType { get; set; } = DeviceTypeEnum.Web;

        /// <summary>
        /// 设备标识（可选）：同一台设备（浏览器 / App 安装实例）上的多次登录共用同一个标识，
        /// 后端据此保证「一台设备同时只允许登录一个账户」。为空则不启用该约束。
        /// </summary>
        public string? DeviceId { get; set; }

        /// <summary>
        /// 界面会话标识（可选）：管理界面登录时先生成 <c>UiSession:{sid}</c> 的 sid 再调登录接口，
        /// 后端把它写进在线行，之后判定「这条在线记录对应的界面会话还在不在」就只看这一列。
        /// 为空表示不通过管理界面登录（纯接口调用），在线行没有界面会话可查。
        /// </summary>
        public string? UiSessionId { get; set; }

        /// <summary>
        /// 当前访问时间戳
        /// </summary>
        public long Timestamp { get; set; }
    }

    /// <summary>
    /// 平台登录返回
    /// </summary>
    public class PlatLoginOutDto
    {
        public string? Token { get; set; }
        public string? RefreshToken { get; set; }
        public int ExpiredTime { get; set; }
        public SysUserOutDto? User { get; set; }
        public List<decimal> RoleIds { get; set; } = [];
        public List<decimal> PermissionIds { get; set; } = [];
        public List<string> PermissionCodes { get; set; } = [];

        /// <summary>
        /// 被「是否可见」关掉的平台按钮权限码（超级管理员的按钮显隐不看权限码，靠这份黑名单压掉）
        /// </summary>
        public List<string> HiddenPermissionCodes { get; set; } = [];
        public List<decimal> MenuIds { get; set; } = [];
        public decimal OnlineId { get; set; }
        public string IP { get; set; } = string.Empty;
        public DateTime LoginTime { get; set; }
        public DeviceTypeEnum DeviceType { get; set; }

        /// <summary>
        /// 是否超级管理员（由平台角色信息计算，界面据此决定是否跳过按钮级权限码判断）
        /// </summary>
        public bool IsSuperAdmin { get; set; }
    }

    /// <summary>
    /// 平台登录缓存 DTO
    /// </summary>
    public class PlatLoginCacheDto : PlatLoginOutDto
    {
        public decimal? UserId { get { return User?.Id; } }
        public string DeviceTypeStr { get { return DeviceType.ToString(); } }
    }
}
