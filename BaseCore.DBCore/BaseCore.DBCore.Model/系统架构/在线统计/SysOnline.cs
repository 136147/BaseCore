using BaseCore.DBCore.Model.Base;

using SqlSugar;
using System;
using System.Collections.Generic;
using System.Text;
using System.Text.Json.Serialization;

namespace BaseCore.DBCore.Model
{
    /// <summary>
    /// 用户在线表-多端登录
    /// </summary>
    [SugarTable("SYS_ONLINE", IsCreateTableFiledSort = true)]
    public class SysOnline : BaseModel
    {
        /// <summary>
        /// 用户唯一标识
        /// </summary>
        [SugarColumn(ColumnDescription = "用户唯一标识", IsNullable = false)]
        public decimal? UserId { get; set; }

        /// <summary>
        /// 设备类型
        /// </summary>
        [SugarColumn(ColumnDescription = "设备类型", IsNullable = true)]
        public DeviceTypeEnum DeviceType { get; set; }

        /// <summary>
        /// 登录/上线时间
        /// </summary>
        [SugarColumn(ColumnDescription = "登录/上线时间", IsNullable = false, InsertServerTime = true)]
        public DateTime LoginTime { get; set; }

        /// <summary>
        /// 最后心跳时间
        /// </summary>
        [SugarColumn(ColumnDescription = "最后心跳时间", IsNullable = true, UpdateServerTime = true)]
        public DateTime LastHeartbeat { get; set; }

        /// <summary>
        /// 在线状态
        /// </summary>
        [SugarColumn(ColumnDescription = "在线状态", IsNullable = false)]
        public OnlineStatusEnum OnlineStatus { get; set; } = OnlineStatusEnum.Online;

        /// <summary>
        /// 客户端IP地址
        /// </summary>
        [SugarColumn(ColumnDescription = "客户端IP地址", IsNullable = true)]
        public string? ClientIp { get; set; }

        /// <summary>
        /// 浏览器/设备信息
        /// </summary>
        [SugarColumn(ColumnDescription = "浏览器/设备信息", IsNullable = true)]
        public string? UserAgent { get; set; }

        /// <summary>
        /// 会话标识
        /// </summary>
        [SugarColumn(ColumnDescription = "会话标识", IsNullable = true)]
        public string? SessionId { get; set; }

        /// <summary>
        /// 登录设备标识（界面传上来的设备指纹 / 设备 Cookie，同一台电脑的 Chrome、Edge 指纹相同）
        /// </summary>
        /// <remarks>
        /// 故意声明成可空列：老库升级时 CodeFirst 会走 ADD COLUMN，
        /// 存量在线行没有这个值，非空会因 23502 直接失败。
        /// </remarks>
        [SugarColumn(ColumnDescription = "登录设备标识", IsNullable = true)]
        public string? DeviceId { get; set; }

        /// <summary>
        /// 界面会话标识（界面工程的 <c>UiSession:{sid}</c>，不是上面的 JWT <see cref="SessionId"/>）
        /// </summary>
        /// <remarks>
        /// 为什么会多一列：设备索引 <c>UiDevice:{deviceId}</c> 会被同一台电脑的下一次登录覆盖，
        /// 昨天那条在线行去查索引时读到的是今天的活会话，于是永远判不成「已过期」。
        /// 让每一行记下「自己那次登录的界面会话」，判定就与设备、与谁后登录无关了。
        /// <para>
        /// 故意声明成可空列：老库升级时 CodeFirst 会走 ADD COLUMN，存量在线行没有这个值（回落按设备索引判定）。
        /// 纯接口登录（外部系统拿 token 调用）也没有界面会话，这一列本来就该是空的。
        /// </para>
        /// </remarks>
        [SugarColumn(ColumnDescription = "界面会话标识", IsNullable = true)]
        public string? UiSessionId { get; set; }

        /// <summary>
        /// 客户端版本号
        /// </summary>
        [SugarColumn(ColumnDescription = "客户端版本号", IsNullable = true)]
        public string? AppVersion { get; set; }

        /// <summary>
        /// 网络类型
        /// </summary>
        [SugarColumn(ColumnDescription = "网络类型", IsNullable = true)]
        public NetworkTypeEnum? NetworkType { get; set; }

        /// <summary>
        /// 地理位置
        /// </summary>
        [SugarColumn(ColumnDescription = "地理位置", IsNullable = true)]
        public string? Location { get; set; }

        /// <summary>
        /// 最后活跃时间
        /// </summary>
        [SugarColumn(ColumnDescription = "最后活跃时间", UpdateServerTime = true, IsNullable = true)]
        public DateTime? LastActiveTime { get; set; }

        /// <summary>
        /// 下线时间
        /// </summary>
        /// <remarks>
        /// 不要加 <c>UpdateServerTime = true</c>：那会让 SqlSugar 在<b>插入</b>和<b>每次整行更新</b>时
        /// 都把它写成服务器当前时间，结果是「在线中的行也带着下线时间」，
        /// 而且「离线且没有下线时间」这个判断（在线用户页的自愈逻辑）永远不成立。
        /// 下线时间只在真正下线时由业务代码显式赋值。
        /// </remarks>
        [SugarColumn(ColumnDescription = "下线时间", IsNullable = true)]
        public DateTime? LogoutTime { get; set; }

        /// <summary>
        /// Token
        /// </summary>
        [SugarColumn(ColumnDescription = "TOKEN", ColumnDataType = StaticConfig.CodeFirst_BigString, IsNullable = false)]
        public string Token { get; set; }

        /// <summary>
        /// Refresh Token
        /// </summary>
        [SugarColumn(ColumnDataType = StaticConfig.CodeFirst_BigString, ColumnDescription = "Refresh Token", IsNullable = false)]
        public string RefreshToken { get; set; }
    }

   
}
