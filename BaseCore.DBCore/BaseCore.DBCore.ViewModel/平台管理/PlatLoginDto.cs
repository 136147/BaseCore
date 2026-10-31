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
        /// 验证码
        /// </summary>
        public string? Captcha { get; set; }

        /// <summary>
        /// 登录设备类型
        /// </summary>
        public DeviceTypeEnum DeviceType { get; set; } = DeviceTypeEnum.Web;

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
        public List<decimal> MenuIds { get; set; } = [];
        public decimal OnlineId { get; set; }
        public string IP { get; set; } = string.Empty;
        public DateTime LoginTime { get; set; }
        public DeviceTypeEnum DeviceType { get; set; }
    }

    /// <summary>
    /// 平台登录缓存 DTO
    /// </summary>
    public class PlatLoginCacheDto : PlatLoginOutDto
    {
        public decimal? UserId { get { return User?.Id; } }
        public string DeviceTypeStr { get { return DeviceType.ToString(); } }
        public bool IsSuperAdmin { get; set; }
    }
}
