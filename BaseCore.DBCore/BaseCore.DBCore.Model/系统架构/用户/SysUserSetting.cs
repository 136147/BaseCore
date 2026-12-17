using BaseCore;
using SqlSugar;

namespace BaseCore.DBCore.Model
{
    /// <summary>
    /// 个人设置（每个账号一行，按 用户 + 租户 唯一）
    /// </summary>
    /// <remarks>
    /// <para>
    /// 「个人信息」（昵称/邮箱/手机/头像）存在 <c>SYS_USER</c> 上，属于账号本身；
    /// 这里存的是**这个人使用时的工作偏好**：界面主题与密度、默认首页、列表分页大小、
    /// 消息提醒开关、自动锁屏等。两者刻意分开：账号资料给管理员看，个人偏好只影响自己那一份体验，
    /// 换租户登录时偏好可以各租户独立（唯一键含 TenantId）。
    /// </para>
    /// <para>
    /// <c>ExtJson</c> 是给行业包/插件留的扩展位（例如医案系统想存"默认煎法/常用医嘱"），
    /// 这样新增少量个性化字段不必再改表；结构变化频繁、需要按字段查询的偏好仍应加列。
    /// </para>
    /// </remarks>
    [SugarTable("SYS_USER_SETTING", IsCreateTableFiledSort = true)]
    [SugarIndex("index_sys_user_setting_user", new[] { nameof(SysUserSetting.TenantId), nameof(SysUserSetting.UserId) }, new[] { OrderByType.Asc, OrderByType.Asc }, isUnique: true)]
    public class SysUserSetting : BaseModel
    {
        /// <summary>用户Id（SYS_USER.Id）</summary>
        [SugarColumn(ColumnDescription = "用户Id", IsNullable = false)]
        public decimal UserId { get; set; }

        /// <summary>主题色：teal / blue / indigo / green / graphite</summary>
        [SugarColumn(ColumnDescription = "主题色", Length = 20, IsNullable = true)]
        public string? ThemeColor { get; set; }

        /// <summary>明暗模式：light / dark / auto</summary>
        [SugarColumn(ColumnDescription = "明暗模式", Length = 20, IsNullable = true)]
        public string? ThemeMode { get; set; }

        /// <summary>界面密度：comfortable / compact</summary>
        [SugarColumn(ColumnDescription = "界面密度", Length = 20, IsNullable = true)]
        public string? Density { get; set; }

        /// <summary>侧边栏默认收起</summary>
        [SugarColumn(ColumnDescription = "侧边栏默认收起", IsNullable = false)]
        public bool NavCollapsed { get; set; }

        /// <summary>登录后默认首页（站内路径，如 /admin/home）</summary>
        [SugarColumn(ColumnDescription = "默认首页", Length = 200, IsNullable = true)]
        public string? HomePath { get; set; }

        /// <summary>列表默认每页条数</summary>
        [SugarColumn(ColumnDescription = "列表默认分页大小", IsNullable = false)]
        public int PageSize { get; set; } = 20;

        /// <summary>界面语言：zh-CN / en-US</summary>
        [SugarColumn(ColumnDescription = "界面语言", Length = 20, IsNullable = true)]
        public string? Language { get; set; }

        /// <summary>日期显示格式</summary>
        [SugarColumn(ColumnDescription = "日期格式", Length = 20, IsNullable = true)]
        public string? DateFormat { get; set; }

        /// <summary>金额/数值小数位</summary>
        [SugarColumn(ColumnDescription = "小数位", IsNullable = false)]
        public int DecimalDigits { get; set; } = 2;

        /// <summary>站内消息提醒</summary>
        [SugarColumn(ColumnDescription = "站内消息提醒", IsNullable = false)]
        public bool NotifyMessage { get; set; } = true;

        /// <summary>待办/任务提醒</summary>
        [SugarColumn(ColumnDescription = "待办提醒", IsNullable = false)]
        public bool NotifyTodo { get; set; } = true;

        /// <summary>桌面通知（浏览器通知权限由前端申请）</summary>
        [SugarColumn(ColumnDescription = "桌面通知", IsNullable = false)]
        public bool NotifyDesktop { get; set; }

        /// <summary>提示音</summary>
        [SugarColumn(ColumnDescription = "消息提示音", IsNullable = false)]
        public bool NotifySound { get; set; }

        /// <summary>免打扰开始时间（HH:mm）</summary>
        [SugarColumn(ColumnDescription = "免打扰开始", Length = 10, IsNullable = true)]
        public string? QuietFrom { get; set; }

        /// <summary>免打扰结束时间（HH:mm）</summary>
        [SugarColumn(ColumnDescription = "免打扰结束", Length = 10, IsNullable = true)]
        public string? QuietTo { get; set; }

        /// <summary>无操作自动锁屏分钟数（0 = 不锁）</summary>
        [SugarColumn(ColumnDescription = "自动锁屏分钟", IsNullable = false)]
        public int AutoLockMinutes { get; set; }

        /// <summary>登录/异地登录提醒</summary>
        [SugarColumn(ColumnDescription = "登录提醒", IsNullable = false)]
        public bool NotifyLogin { get; set; } = true;

        /// <summary>扩展偏好（JSON，行业包与插件使用，本模块原样保存）</summary>
        [SugarColumn(ColumnDescription = "扩展偏好(JSON)", Length = 4000, IsNullable = true)]
        public string? ExtJson { get; set; }
    }
}
