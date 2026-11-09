using System;
using System.Collections.Generic;
using System.Text;

namespace BaseCore.DBCore.ViewModel
{
    /// <summary>
    /// 在线用户查询参数
    /// </summary>
    /// <remarks>
    /// 作用域不由界面决定：平台管理员只看得到平台自身的在线用户（SYS_ONLINE.TenantId = PLATFORM），
    /// 租户用户只看得到本租户的在线用户，服务端按登录身份强制过滤。
    /// </remarks>
    public class UiOnlineUserQueryDto : BaseSearch
    {
        /// <summary>
        /// 关键字：匹配账号 / 用户姓名 / 客户端 IP / 设备 ID
        /// </summary>
        public string? Keyword { get; set; }

        /// <summary>
        /// 账号（包含匹配，查询行「账号」格）
        /// </summary>
        public string? Account { get; set; }

        /// <summary>
        /// 用户姓名（包含匹配，查询行「姓名」格）
        /// </summary>
        public string? UserName { get; set; }

        /// <summary>
        /// 客户端 IP（包含匹配，查询行「客户端 IP」格）
        /// </summary>
        public string? ClientIp { get; set; }

        /// <summary>
        /// 设备 ID / 指纹（包含匹配，查询行「设备 ID」格）
        /// </summary>
        public string? DeviceId { get; set; }

        /// <summary>
        /// 设备类型（等值匹配，null 表示全部）
        /// </summary>
        public DeviceTypeEnum? DeviceType { get; set; }

        /// <summary>
        /// 访问令牌（按令牌查在线会话：支持完整令牌，也支持令牌开头片段；空值不限制）
        /// </summary>
        public string? Token { get; set; }

        /// <summary>
        /// 浏览器 / 设备信息（包含匹配：手动把「浏览器信息」加成列之后，查询行里就有对应的框）
        /// </summary>
        public string? UserAgent { get; set; }

        /// <summary>
        /// 地理位置（包含匹配，同上）
        /// </summary>
        public string? Location { get; set; }

        /// <summary>
        /// 会话标识（包含匹配，同上）
        /// </summary>
        public string? SessionId { get; set; }

        /// <summary>
        /// 刷新令牌（与 Token 同一套匹配规则：完整值 / 中间一段 / 掩码都能定位）
        /// </summary>
        public string? RefreshToken { get; set; }

        /// <summary>
        /// 登录时间起（含）：按日期查时是当天零点
        /// </summary>
        public DateTime? LoginTimeFrom { get; set; }

        /// <summary>
        /// 登录时间止（不含）：按日期查时是次日零点，所以一整天都能查出来
        /// </summary>
        public DateTime? LoginTimeTo { get; set; }

        /// <summary>
        /// 最后活跃时间起（含）
        /// </summary>
        public DateTime? LastActiveFrom { get; set; }

        /// <summary>
        /// 最后活跃时间止（不含）
        /// </summary>
        public DateTime? LastActiveTo { get; set; }
    }

    /// <summary>
    /// 在线用户分页结果（字段名与界面侧 UiPagedResult&lt;T&gt; 对齐）
    /// </summary>
    public class UiOnlineUserPageOutDto
    {
        /// <summary>当前页号（从 1 开始）</summary>
        public int PageIndex { get; set; }

        /// <summary>每页条数</summary>
        public int PageSize { get; set; }

        /// <summary>总条数</summary>
        public int TotalCount { get; set; }

        /// <summary>总页数</summary>
        public int TotalPages { get; set; }

        /// <summary>当前页数据</summary>
        public List<UiOnlineUserOutDto> Datas { get; set; } = [];
    }

    /// <summary>
    /// 强制下线参数
    /// </summary>
    public class UiOnlineUserOfflineDto
    {
        /// <summary>
        /// 在线记录主键（SYS_ONLINE.ID）
        /// </summary>
        public decimal Id { get; set; }
    }

    /// <summary>
    /// 在线用户输出（行来自 SYS_ONLINE，账号 / 姓名来自 SYS_USER）
    /// </summary>
    public class UiOnlineUserOutDto
    {
        /// <summary>
        /// 在线记录主键
        /// </summary>
        public decimal Id { get; set; }

        /// <summary>
        /// 用户主键
        /// </summary>
        public decimal? UserId { get; set; }

        /// <summary>
        /// 登录账号
        /// </summary>
        public string? Account { get; set; }

        /// <summary>
        /// 用户姓名
        /// </summary>
        public string? UserName { get; set; }

        /// <summary>
        /// 租户编码（平台自身为 PLATFORM）
        /// </summary>
        public string? TenantId { get; set; }

        /// <summary>
        /// 设备类型
        /// </summary>
        public DeviceTypeEnum DeviceType { get; set; }

        /// <summary>
        /// 设备类型说明（网页端 / iOS端 …）
        /// </summary>
        public string? DeviceTypeText { get; set; }

        /// <summary>
        /// 登录（上线）时间
        /// </summary>
        public DateTime? LoginTime { get; set; }

        /// <summary>
        /// 最后活跃时间
        /// </summary>
        public DateTime? LastActiveTime { get; set; }

        /// <summary>
        /// 界面会话的剩余时长（分钟，向上取整）：比绝对时间直观，一眼能看出还剩多久掉线
        /// </summary>
        /// <remarks>与 <see cref="SessionExpireTime"/> 同源；没有界面会话（纯 API 登录）时按登录缓存的剩余时长算。</remarks>
        public int? SessionRemainingMinutes { get; set; }

        /// <summary>
        /// 登录会话的过期时间（登录缓存里的剩余有效期换算成绝对时间；滑动续期，随活跃往后推）
        /// </summary>
        /// <remarks>
        /// 优先取界面会话（UiSession）的滑动过期时间，取不到再退回登录缓存；
        /// 两者都没有时为 null，界面显示“—”；这里只读 Redis 的 TTL，不写库，对在线用户列表没有副作用。
        /// </remarks>
        public DateTime? SessionExpireTime { get; set; }

        /// <summary>
        /// 客户端 IP
        /// </summary>
        public string? ClientIp { get; set; }

        /// <summary>
        /// 浏览器 / 设备信息（登录时的 User-Agent）
        /// </summary>
        public string? UserAgent { get; set; }

        /// <summary>
        /// 地理位置（暂无采集，留字段给多端复用）
        /// </summary>
        public string? Location { get; set; }

        /// <summary>
        /// 会话标识（登录缓存里的会话段，强制下线时据此只作废这一个会话）
        /// </summary>
        public string? SessionId { get; set; }

        /// <summary>
        /// 登录设备标识（同一台电脑的 Chrome / Edge 是同一个指纹，形如 mf_xxxxxxxxxxxxxxxx）
        /// </summary>
        public string? DeviceId { get; set; }

        /// <summary>
        /// 界面会话标识（<c>UiSession:{sid}</c> 的 sid）：这一行自己那次登录的界面会话，
        /// 判定「是否已过期」只看它，不再受同设备后续登录覆盖设备索引的影响。
        /// </summary>
        public string? UiSessionId { get; set; }

        /// <summary>
        /// 访问令牌（掩码：保前 14 位与后 6 位，完整令牌只存库、不下发浏览器）
        /// </summary>
        public string? Token { get; set; }

        /// <summary>
        /// 刷新令牌（掩码，规则同上）
        /// </summary>
        public string? RefreshToken { get; set; }
    }
}
