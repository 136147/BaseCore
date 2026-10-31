using System;
using System.Collections.Generic;
using System.Text;
using System.Text.Json.Serialization;

namespace BaseCore
{
    /// <summary>
    /// 在线状态枚举
    /// </summary>
    public enum OnlineStatusEnum
    {
        [System.ComponentModel.Description("在线")]
        Online = 1,

        [System.ComponentModel.Description("下线")]
        Offline = 2
    }

    /// <summary>
    /// 设备类型枚举
    /// </summary>
    public enum DeviceTypeEnum
    {
        [System.ComponentModel.Description("网页端")]
        Web = 1,

        [System.ComponentModel.Description("iOS端")]
        Ios = 2,

        [System.ComponentModel.Description("Android端")]
        Android = 3,

        [System.ComponentModel.Description("PC客户端")]
        Pc = 4,

        [System.ComponentModel.Description("TV客户端")]
        TV = 5,

        [System.ComponentModel.Description("PAD客户端")]
        PAD = 6,

        [System.ComponentModel.Description("后台管理端")]
        Sys = 7
    }

    /// <summary>
    /// 网络类型枚举
    /// </summary>
    public enum NetworkTypeEnum
    {
        [System.ComponentModel.Description("WiFi")]
        Wifi = 1,

        [System.ComponentModel.Description("4G")]
        FourG = 2,

        [System.ComponentModel.Description("5G")]
        FiveG = 3,

        [System.ComponentModel.Description("有线网络")]
        Ethernet = 4
    }

}
