using BaseCore;
using BaseCore.DBCore.Model;

namespace BaseCore.DBCore.ViewModel
{
    /// <summary>
    /// 个人设置 · 输出
    /// </summary>
    public class SysUserSettingOutDto : SysUserSetting
    {
    }

    /// <summary>
    /// 个人设置 · 保存
    /// </summary>
    public class SysUserSettingSaveDto : SysUserSetting
    {
    }

    /// <summary>
    /// 个人设置 · 查询（个人设置只读自己那一行，这里只为复用标准管线而留）
    /// </summary>
    public class SysUserSettingSearchDto : BaseSearch
    {
    }

    /// <summary>
    /// 个人设置 · 可选项
    /// </summary>
    /// <remarks>
    /// 前端不该把「有哪些主题色/哪些分页档位」写死：选项由服务端下发，
    /// 加一个主题色只改后端一处，管理端与移动端同时生效。
    /// </remarks>
    public class SysUserSettingOptionsDto
    {
        /// <summary>主题色选项</summary>
        public List<SettingOptionDto> ThemeColors { get; set; } = [];

        /// <summary>明暗模式选项</summary>
        public List<SettingOptionDto> ThemeModes { get; set; } = [];

        /// <summary>界面密度选项</summary>
        public List<SettingOptionDto> Densities { get; set; } = [];

        /// <summary>每页条数选项</summary>
        public List<int> PageSizes { get; set; } = [];

        /// <summary>语言选项</summary>
        public List<SettingOptionDto> Languages { get; set; } = [];

        /// <summary>日期格式选项</summary>
        public List<SettingOptionDto> DateFormats { get; set; } = [];

        /// <summary>默认首页候选（取当前用户可见菜单里 Type=菜单 的路径）</summary>
        public List<SettingOptionDto> HomePaths { get; set; } = [];
    }

    /// <summary>下拉选项</summary>
    public class SettingOptionDto
    {
        /// <summary>值</summary>
        public string Value { get; set; } = string.Empty;

        /// <summary>显示名</summary>
        public string Label { get; set; } = string.Empty;

        /// <summary>说明（可选）</summary>
        public string? Hint { get; set; }
    }
}
