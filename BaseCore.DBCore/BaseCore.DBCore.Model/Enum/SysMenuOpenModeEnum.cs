using System.ComponentModel;

namespace BaseCore
{
    /// <summary>
    /// 菜单打开方式：在后台的页签里打开，还是开一个新浏览器窗口（新窗口不占页签）
    /// </summary>
    /// <remarks>
    /// 成员名必须是英文标识符：数据字典 <c>MENU_OPEN_MODE</c> 的编码直接取成员名，
    /// 界面文案取 <see cref="DescriptionAttribute"/>。
    /// </remarks>
    public enum SysMenuOpenModeEnum
    {
        /// <summary>
        /// 页签内打开（默认）：走后台外壳的页签，左侧菜单/页签栏保持可见
        /// </summary>
        [Description("页签打开")]
        Tab = 0,

        /// <summary>
        /// 新窗口打开：直接用 <c>target="_blank"</c> 打开目标地址，后台页签栏不新增页签
        /// </summary>
        [Description("新窗口打开")]
        NewWindow = 1
    }
}
