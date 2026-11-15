using System;
using SqlSugar;

namespace BaseCore.DBCore.Model
{
    /// <summary>
    /// 打印日志（SYS_PRINT_LOG）
    /// </summary>
    /// <remarks>
    /// 打印链路分两段，两段都要留痕，出问题才能复盘：
    /// <list type="bullet">
    /// <item>BaseCore 侧：外部系统调 <c>PrintJob/Invoke</c> 生成任务、打印终端认领（claim）、完成（print）/取消（cancel）；</item>
    /// <item>打印服务侧：用户在预览弹窗里点「打印」、或只是预览（preview）——这两步发生在浏览器，由打印服务回调写日志。</item>
    /// </list>
    /// 所以日志表既不是纯服务端审计（那会把打印动作漏掉），也不是纯前端埋点（那会漏掉外部调用）。
    /// 一条日志只记一件已经发生过的事，按 <see cref="Action"/> 区分，不做状态机。
    /// </remarks>
    [SugarTable("SYS_PRINT_LOG", IsCreateTableFiledSort = true)]
    public class SysPrintLog : BaseEntity
    {
        /// <summary>
        /// 打印任务号（Invoke 生成；预览/打印按钮没有任务号，为空）
        /// </summary>
        [SugarColumn(ColumnDescription = "打印任务号", IsNullable = true, Length = 40)]
        public string? TaskNo { get; set; }

        /// <summary>
        /// 模板主键（模板可能已被删除，所以不做外键）
        /// </summary>
        [SugarColumn(ColumnDescription = "模板主键", IsNullable = true)]
        public decimal? TemplateId { get; set; }

        /// <summary>
        /// 模板编码
        /// </summary>
        [SugarColumn(ColumnDescription = "模板编码", IsNullable = true, Length = 20)]
        public string? TemplateCode { get; set; }

        /// <summary>
        /// 模板名称（冗余一份：模板改名/删除后日志仍然可读）
        /// </summary>
        [SugarColumn(ColumnDescription = "模板名称", IsNullable = true, Length = 100)]
        public string? TemplateTitle { get; set; }

        /// <summary>
        /// 动作：invoke / claim / print / preview / cancel / fail
        /// </summary>
        [SugarColumn(ColumnDescription = "动作", IsNullable = true, Length = 20)]
        public string? Action { get; set; }

        /// <summary>
        /// 打印份数
        /// </summary>
        [SugarColumn(ColumnDescription = "打印份数", IsNullable = false)]
        public int Copies { get; set; } = 1;

        /// <summary>
        /// 打印参数（JSON 原文，便于复盘「当时传了什么」）
        /// </summary>
        [SugarColumn(ColumnDescription = "打印参数", ColumnDataType = "text", IsNullable = true)]
        public string? Params { get; set; }

        /// <summary>
        /// 调用来源：api（外部接口）/ web（打印服务页面）
        /// </summary>
        [SugarColumn(ColumnDescription = "调用来源", IsNullable = true, Length = 50)]
        public string? Source { get; set; }

        /// <summary>
        /// 客户端 IP
        /// </summary>
        [SugarColumn(ColumnDescription = "客户端 IP", IsNullable = true, Length = 64)]
        public string? ClientIp { get; set; }

        /// <summary>
        /// 操作人主键（接口调用与匿名预览可能为空）
        /// </summary>
        [SugarColumn(ColumnDescription = "操作人主键", IsNullable = true)]
        public decimal? UserId { get; set; }

        /// <summary>
        /// 操作人账号
        /// </summary>
        [SugarColumn(ColumnDescription = "操作人账号", IsNullable = true, Length = 50)]
        public string? UserName { get; set; }

        /// <summary>
        /// 是否成功
        /// </summary>
        [SugarColumn(ColumnDescription = "是否成功", IsNullable = false)]
        public bool Success { get; set; } = true;

        /// <summary>
        /// 结果说明（失败原因 / 补充信息）
        /// </summary>
        [SugarColumn(ColumnDescription = "结果说明", IsNullable = true, Length = 500)]
        public string? Message { get; set; }
    }

    /// <summary>
    /// 打印日志的动作取值
    /// </summary>
    public static class SysPrintLogAction
    {
        /// <summary>外部系统调用接口生成打印任务</summary>
        public const string Invoke = "invoke";

        /// <summary>打印终端认领任务</summary>
        public const string Claim = "claim";

        /// <summary>打印终端完成打印</summary>
        public const string Print = "print";

        /// <summary>模板预览（含参数填写后的预览窗口）</summary>
        public const string Preview = "preview";

        /// <summary>取消任务</summary>
        public const string Cancel = "cancel";

        /// <summary>执行失败</summary>
        public const string Fail = "fail";

        /// <summary>动作的中文名（界面展示与筛选共用，未知值原样返回）</summary>
        public static string Text(string? action)
        {
            return action switch
            {
                Invoke => "接口调用",
                Claim => "认领任务",
                Print => "打印",
                Preview => "预览",
                Cancel => "取消",
                Fail => "失败",
                _ => action ?? string.Empty
            };
        }
    }
}
