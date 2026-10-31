
using System;
using System.Collections.Generic;
using System.ComponentModel.DataAnnotations;
using System.Text;

namespace BaseCore.DBCore.ViewModel
{
    /// <summary>
    /// 登录视图模型，包含登录所需的用户名和密码等信息，可以根据实际需求添加其他字段，例如验证码、记住我等
    /// </summary>
    public class LoginDto
    {
        /// <summary>
        /// 登录账号-用户名、手机号、邮箱等，根据实际需求进行调整
        /// </summary>
        [Required(ErrorMessage = "登录账号不能为空！")]
        public string Account { get; set; }

        [Required(ErrorMessage = "密码不能为空！")]
        public string Password { get; set; }

        [Required(ErrorMessage = "请选择登录家族！")]
        public string TenantId { get; set; }

        /// <summary>
        /// 验证码，可以根据实际需求添加，例如图形验证码、短信验证码等
        /// </summary>
        public string Captcha { get; set; }

        /// <summary>
        /// 登录设备类型
        /// </summary>
        public DeviceTypeEnum DeviceType { get; set; }

        /// <summary>
        /// 当前访问的时间戳，后端比较系统时间，如果相差过大，直接报错
        /// DateTimeOffset.UtcNow.ToUnixTimeSeconds()
        /// </summary>
        public long Timestamp { get; set; }

    }

    /// <summary>
    /// 登录成功返回结构体，可以根据实际需求添加其他字段，例如Token、过期时间等
    /// </summary>
    public class LoginOutDto
    {
        /// <summary>
        /// Token
        /// </summary>
        public string? Token { get; set; }

        /// <summary>
        /// RefreshToken
        /// </summary>
        public string? RefreshToken { get; set; }

        /// <summary>
        /// Token过期时间
        /// </summary>
        public int ExpiredTime { get; set; }

        /// <summary>
        /// 家族信息
        /// </summary>
        public SysTenantOutDto? Tenant { get; set; }

        /// <summary>
        /// 家庭信息(暂时不用)
        /// </summary>
        public SysOrgOutDto? Org { get; set; }

        /// <summary>
        /// 用户基本信息
        /// </summary>
        public SysUserOutDto? User { get; set; }

        /// <summary>
        /// 角色Id列表
        /// </summary>
        public List<decimal> RoleIds { get; set; }

        /// <summary>
        /// 权限Id列表
        /// </summary>
        public List<decimal> PermissionIds { get; set; }

        /// <summary>
        /// 权限列表如 /api/A/B
        /// </summary>
        public List<string> PermissionCodes { get; set; }

        /// <summary>
        /// 菜单Id列表
        /// </summary>
        public List<decimal> MenuIds { get; set; }

        /// <summary>
        /// 在线表ID
        /// </summary>
        public decimal OnlineId { get; set; }

        /// <summary>
        /// 登录IP
        /// </summary>
        public string IP { get; set; }

        /// <summary>
        /// 登录时间
        /// </summary>
        public DateTime LoginTime { get; set; }

        /// <summary>
        /// 登录设备类型
        /// </summary>
        public DeviceTypeEnum DeviceType { get; set; }

    }

    /// <summary>
    /// 登录成功后缓存到Redis中的结构体，可以根据实际需求添加其他字段，例如Token、过期时间等
    /// </summary>
    public class LoginCacheDto : LoginOutDto
    {

        /// <summary>
        /// 用户ID
        /// </summary>
        public decimal? UserId { get { return User?.Id; } }

        /// <summary>
        /// 登录设备类型
        /// </summary>
        public string DeviceTypeStr { get { return DeviceType.ToString(); } }

        /// <summary>
        /// 是否超级管理员身份
        /// </summary>
        public bool IsSuperAdmin { get; set; }

    }

    /// <summary>
    /// 注册申请类
    /// </summary>
    public class RegisterDto
    {
        /// <summary>
        /// 注册账号-手机号，根据实际需求进行调整
        /// </summary>
        [Required(ErrorMessage = "注册账号不能为空！")]
        public string Account { get; set; }

        [Required(ErrorMessage = "密码不能为空！")]
        public string Password { get; set; }

        [Required(ErrorMessage = "请选择注册家族！")]
        public string TenantId { get; set; }
        /// <summary>
        /// 验证码，可以根据实际需求添加，例如图形验证码
        /// </summary>
        public string Captcha { get; set; }

        /// <summary>
        /// 请求时间戳
        /// </summary>
        public long Timestamp { get; set; }
    }

    /// <summary>
    /// 刷新token方法
    /// </summary>
    public class ValidateReqDto
    {
        public decimal UserId { get; set; }

        public string TenantId { get; set; }

        public DeviceTypeEnum DeviceType { get; set; }

    }
}
