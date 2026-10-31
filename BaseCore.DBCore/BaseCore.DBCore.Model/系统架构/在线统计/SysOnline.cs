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
        /// 连接ID（如SignalR连接ID、WebSocket会话ID）
        /// </summary>
        [SugarColumn(ColumnDescription = "连接ID", IsNullable = true)]
        public string ConnectionId { get; set; } = string.Empty;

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
        [SugarColumn(ColumnDescription = "下线时间", IsNullable = true, UpdateServerTime = true)]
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
