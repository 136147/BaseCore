using System.Collections.Generic;

namespace BaseCore.DBCore.ViewModel
{
    /// <summary>
    /// 垃圾站开关状态
    /// </summary>
    /// <remarks>
    /// 开关写在系统配置 <c>SYS_CONFIG.Code = "sys.recycle"</c> 里，按租户隔离：
    /// 平台身份对应 PLATFORM 行（平台「基础数据」页按 X-Act-Tenant 走模板租户），租户身份对应本租户行。
    /// 网格刷新右侧的「垃圾站」按钮只在 Enabled = true 时出现。
    /// </remarks>
    public class UiRecycleStatusOutDto
    {
        /// <summary>
        /// 是否开启垃圾站（恢复软删除数据的功能入口）
        /// </summary>
        public bool Enabled { get; set; }

        /// <summary>
        /// 当前作用域（租户代码）
        /// </summary>
        public string? Scope { get; set; }
    }

    /// <summary>
    /// 垃圾站查询参数
    /// </summary>
    public class UiRecycleQueryDto
    {
        /// <summary>
        /// 实体类名（网格对应的实体，如 SysParam）
        /// </summary>
        public string? Entity { get; set; }

        /// <summary>
        /// 模块名称（当前页面的菜单名，如「用户管理」）：只做展示与导出用，参与不了任何过滤
        /// </summary>
        /// <remarks>
        /// 垃圾站弹窗是从某个页面的网格里点开的，一行数据属于哪张表由 <see cref="Entity"/> 决定，
        /// 而「用户看到的模块名」只有界面知道（菜单名可改、同一实体也可能有多个入口），所以由界面传上来。
        /// 不传时服务端回落到实体显示名。
        /// </remarks>
        public string? Module { get; set; }

        /// <summary>
        /// 关键字（匹配编码 / 名称 / 账号 / 标题）
        /// </summary>
        public string? Keyword { get; set; }

        /// <summary>
        /// 页码（从 1 开始，越界会被夹到 1..总页数）
        /// </summary>
        public int PageIndex { get; set; } = 1;

        /// <summary>
        /// 每页条数（默认 15，最大 200）
        /// </summary>
        public int PageSize { get; set; } = 15;
    }

    /// <summary>
    /// 垃圾站里的一行（已软删除的数据）
    /// </summary>
    public class UiRecycleRowDto
    {
        /// <summary>
        /// 主键
        /// </summary>
        public decimal Id { get; set; }

        /// <summary>
        /// 所属租户
        /// </summary>
        public string? TenantId { get; set; }

        /// <summary>
        /// 创建时间
        /// </summary>
        public System.DateTime? CreatedTime { get; set; }

        /// <summary>
        /// 更新时间（软删时间通常就是它）
        /// </summary>
        public System.DateTime? UpdatedTime { get; set; }

        /// <summary>
        /// 展示文案（编码 / 名称 / 账号里能取到的几列拼起来）
        /// </summary>
        public string? Summary { get; set; }

        /// <summary>
        /// 模块名称（当前页面的菜单名）：同一实体的数据只会从同一个入口看到，所以整页一致
        /// </summary>
        public string? ModuleName { get; set; }

        /// <summary>
        /// 删除人账号 Id（软删时写进 UPDATEDID；历史数据可能为 0 → 界面显示「—」）
        /// </summary>
        public decimal DeletedId { get; set; }

        /// <summary>
        /// 删除人（按 UPDATEDID 换成昵称 / 账号；取不到为空）
        /// </summary>
        public string? DeletedBy { get; set; }
    }

    /// <summary>
    /// 垃圾站列表
    /// </summary>
    public class UiRecycleListOutDto
    {
        /// <summary>
        /// 开关是否开启（关闭时界面不弹窗）
        /// </summary>
        public bool Enabled { get; set; }

        /// <summary>
        /// 当前作用域（租户代码）
        /// </summary>
        public string? Scope { get; set; }

        /// <summary>
        /// 实体类名
        /// </summary>
        public string? Entity { get; set; }

        /// <summary>
        /// 真实表名（给用户看的提示信息用）
        /// </summary>
        public string? Table { get; set; }

        /// <summary>
        /// 模块名称（当前页面的菜单名；界面没传时回落实体显示名）
        /// </summary>
        public string? ModuleName { get; set; }

        /// <summary>
        /// 命中行数（当前筛选条件下的总数，用于分页）
        /// </summary>
        public int Total { get; set; }

        /// <summary>
        /// 当前页码
        /// </summary>
        public int PageIndex { get; set; } = 1;

        /// <summary>
        /// 每页条数
        /// </summary>
        public int PageSize { get; set; } = 10;

        /// <summary>
        /// 总页数（至少为 1）
        /// </summary>
        public int TotalPages { get; set; } = 1;

        /// <summary>
        /// 是否因为扫描上限（2000 条）被截断：为 true 时界面提示「仅统计最近 2000 条」
        /// </summary>
        public bool Truncated { get; set; }

        /// <summary>
        /// 当前页的行数据
        /// </summary>
        public List<UiRecycleRowDto> Items { get; set; } = [];
    }

    /// <summary>
    /// 恢复请求
    /// </summary>
    public class UiRecycleRestoreDto
    {
        /// <summary>
        /// 实体类名
        /// </summary>
        public string? Entity { get; set; }

        /// <summary>
        /// 要恢复的主键集合
        /// </summary>
        public List<decimal> Ids { get; set; } = [];
    }

    /// <summary>
    /// 恢复结果
    /// </summary>
    public class UiRecycleRestoreOutDto
    {
        /// <summary>
        /// 成功恢复的行数
        /// </summary>
        public int Restored { get; set; }

        /// <summary>
        /// 失败的行数（多半是唯一索引被活动数据占着）
        /// </summary>
        public int Failed { get; set; }

        /// <summary>
        /// 失败说明（逐条）
        /// </summary>
        public List<string> Messages { get; set; } = [];
    }

    /// <summary>
    /// 垃圾站开关请求
    /// </summary>
    public class UiRecycleSwitchDto
    {
        /// <summary>
        /// 是否开启
        /// </summary>
        public bool Enabled { get; set; }
    }

    /// <summary>
    /// 永久删除结果（永久删除把行从表里物理删掉，之后垃圾站里也不会再出现）
    /// </summary>
    public class UiRecyclePurgeOutDto
    {
        /// <summary>
        /// 成功永久删除的行数
        /// </summary>
        public int Purged { get; set; }

        /// <summary>
        /// 失败的行数
        /// </summary>
        public int Failed { get; set; }

        /// <summary>
        /// 失败说明（逐条）
        /// </summary>
        public List<string> Messages { get; set; } = [];
    }
}
