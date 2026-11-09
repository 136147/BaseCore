using System.ComponentModel;

namespace BaseCore.DBCore.Model
{
    /// <summary>
    /// 操作日志的动作
    /// </summary>
    /// <remarks>
    /// 数据字典 <c>LOG_ACTION</c> 由这个枚举生成：编码 = 枚举名（Create/Update/…），
    /// 名称与「值」都取 Description（新增/修改/…）。
    /// 值必须是中文动作文案：<c>SYS_OPERATION_LOG.ACTIONNAME</c> 里存的就是中文串，
    /// 操作日志页的「动作」下拉筛选提交的是字典值，改这里等于改库里的历史数据，别动。
    /// 新增一种动作 → 在这里加成员，并把写日志的调用点改成用这个枚举，不要再手写字符串。
    /// </remarks>
    public enum LogActionEnum
    {
        [Description("新增")]
        Create = 0,

        [Description("修改")]
        Update = 1,

        [Description("删除")]
        Delete = 2,

        [Description("状态变更")]
        StatusChange = 3,

        [Description("审核")]
        Audit = 4,

        [Description("初始化")]
        Init = 5,

        [Description("生成")]
        Generate = 6,

        [Description("导入")]
        Import = 7,

        [Description("导出")]
        Export = 8,

        [Description("重置")]
        Reset = 9,

        [Description("调用失败")]
        CallFailed = 10
    }
}
