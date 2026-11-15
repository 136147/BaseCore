using System.ComponentModel;

namespace BaseCore.DBCore.Model
{
    /// <summary>
    /// 打印模板类型：0 = 网页打印、1 = 蓝牙打印
    /// </summary>
    /// <remarks>
    /// 数据字典 <c>PRINT_TEMPLATE_TYPE</c> 由这个枚举生成（编码 = 枚举名英文、值 = 数字、名称 = Description）。
    /// 与 <see cref="SysPrintTemplateType"/> 里的常量一一对应：枚举供界面下拉/字典使用，常量供实体默认值与服务端归一。
    /// 新增类型时两处一起加（还要改 designer.js / print-page.js 的打印出口分支）。
    /// </remarks>
    public enum SysPrintTemplateTypeEnum
    {
        /// <summary>
        /// 网页打印（PC 浏览器打印，默认）
        /// </summary>
        [Description("网页打印")]
        Web = 0,

        /// <summary>
        /// 蓝牙打印（CPCL 指令直连蓝牙标签机）
        /// </summary>
        [Description("蓝牙打印")]
        Bluetooth = 1
    }
}
