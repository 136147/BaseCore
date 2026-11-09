using System.Collections.Generic;
using System.Linq;

namespace BaseCore.Admin.Infrastructure
{
    /// <summary>
    /// 菜单图标目录：给「图标」字段提供下拉候选，并负责默认值与显示。
    /// </summary>
    /// <remarks>
    /// 菜单的 <c>icon</c> 列存的就是 FontAwesome 的整串 class（如 <c>fa-solid fa-house</c>），
    /// 界面直接把它塞进 <c>&lt;i class="…"&gt;</c> 就能显示。这里维护一份常用图标，
    /// 让用户从下拉里挑而不是手敲 class（手敲极易写错，写错了界面上就是一片空白）。
    /// 允许列表之外的自定义值：编辑老数据时会把库里已有的值原样保留在下拉里。
    /// </remarks>
    public static class UiIconCatalog
    {
        /// <summary>没填图标时的默认值（与菜单树/侧栏的兜底一致）</summary>
        public const string Default = "fa-solid fa-folder";

        /// <summary>常用菜单图标（class → 中文说明）</summary>
        public static IReadOnlyList<KeyValuePair<string, string>> All { get; } = new List<KeyValuePair<string, string>>
        {
            Icon("fa-solid fa-house", "首页 / 主页"),
            Icon("fa-solid fa-gauge", "仪表盘 / 看板"),
            Icon("fa-solid fa-gear", "设置 / 配置"),
            Icon("fa-solid fa-sliders", "参数 / 选项"),
            Icon("fa-solid fa-users", "用户组 / 成员"),
            Icon("fa-solid fa-user", "用户 / 个人"),
            Icon("fa-solid fa-user-shield", "权限 / 管理员"),
            Icon("fa-solid fa-sitemap", "组织架构 / 层级"),
            Icon("fa-solid fa-building", "公司 / 机构"),
            Icon("fa-solid fa-store", "门店 / 商户"),
            Icon("fa-solid fa-hotel", "房产 / 物业"),
            Icon("fa-solid fa-clipboard-list", "清单 / 任务"),
            Icon("fa-solid fa-list", "列表 / 目录"),
            Icon("fa-solid fa-list-ol", "编号列表 / 排序"),
            Icon("fa-solid fa-book", "手册 / 文档集"),
            Icon("fa-solid fa-file-lines", "文档 / 记录"),
            Icon("fa-solid fa-file", "文件"),
            Icon("fa-solid fa-folder", "文件夹"),
            Icon("fa-solid fa-folder-open", "文件夹（展开）"),
            Icon("fa-solid fa-box", "模块 / 容器"),
            Icon("fa-solid fa-cube", "产品 / 单元"),
            Icon("fa-solid fa-table", "表格 / 明细"),
            Icon("fa-solid fa-th-large", "卡片 / 宫格"),
            Icon("fa-solid fa-chart-line", "趋势 / 统计"),
            Icon("fa-solid fa-chart-pie", "占比 / 分析"),
            Icon("fa-solid fa-money-bill", "金额 / 财务"),
            Icon("fa-solid fa-credit-card", "支付 / 结算"),
            Icon("fa-solid fa-truck", "物流 / 配送"),
            Icon("fa-solid fa-calendar", "日历 / 日程"),
            Icon("fa-solid fa-clock", "时间 / 时长"),
            Icon("fa-solid fa-bell", "通知 / 提醒"),
            Icon("fa-solid fa-envelope", "邮件 / 消息"),
            Icon("fa-solid fa-comment-dots", "反馈 / 评论"),
            Icon("fa-solid fa-shield-halved", "安全 / 防护"),
            Icon("fa-solid fa-lock", "锁定 / 密级"),
            Icon("fa-solid fa-key", "密钥 / 凭证"),
            Icon("fa-solid fa-database", "数据 / 数据库"),
            Icon("fa-solid fa-server", "服务 / 节点"),
            Icon("fa-solid fa-cloud", "云 / 存储"),
            Icon("fa-solid fa-code", "接口 / 代码"),
            Icon("fa-solid fa-globe", "站点 / 全局"),
            Icon("fa-solid fa-link", "链接 / 外部"),
            Icon("fa-solid fa-tags", "标签 / 分类"),
            Icon("fa-solid fa-filter", "筛选 / 条件"),
            Icon("fa-solid fa-search", "查询 / 检索"),
            Icon("fa-solid fa-star", "收藏 / 常用"),
            Icon("fa-solid fa-flag", "标记 / 里程碑"),
            Icon("fa-solid fa-tools", "运维 / 工具"),
            Icon("fa-solid fa-wrench", "维护 / 参数"),
            Icon("fa-solid fa-print", "打印 / 报表"),
            Icon("fa-solid fa-download", "导入 / 下载"),
            Icon("fa-solid fa-upload", "导出 / 上传"),
            Icon("fa-solid fa-right-from-bracket", "退出 / 离开")
        };

        private static readonly Dictionary<string, string> Labels =
            All.ToDictionary(x => x.Key, x => x.Value, System.StringComparer.OrdinalIgnoreCase);

        /// <summary>取值对应的说明文字；不在目录里的自定义图标返回空串</summary>
        public static string LabelOf(string? icon)
            => string.IsNullOrWhiteSpace(icon) ? string.Empty : (Labels.TryGetValue(icon.Trim(), out var label) ? label : string.Empty);

        /// <summary>
        /// 渲染用 class：空值回落 <see cref="Default"/>；只写了 <c>fa-house</c> 这类短名的补上 <c>fa-solid </c> 前缀。
        /// </summary>
        public static string ClassOf(string? icon)
        {
            if (string.IsNullOrWhiteSpace(icon))
            {
                return Default;
            }

            var value = icon.Trim();
            return value.StartsWith("fa-", System.StringComparison.OrdinalIgnoreCase) && !value.Contains(' ')
                ? "fa-solid " + value
                : value;
        }

        /// <summary>
        /// 下拉候选：目录 + （库里已有但目录里没有的）自定义值，保证编辑老数据时不会被下拉冲掉。
        /// </summary>
        public static IReadOnlyList<KeyValuePair<string, string>> OptionsOf(string? current)
        {
            if (string.IsNullOrWhiteSpace(current) || Labels.ContainsKey(current.Trim()))
            {
                return All;
            }

            var value = current.Trim();
            var options = new List<KeyValuePair<string, string>>(All)
            {
                new(value, "自定义：" + value)
            };
            return options;
        }

        private static KeyValuePair<string, string> Icon(string name, string label) => new(name, label);
    }
}
