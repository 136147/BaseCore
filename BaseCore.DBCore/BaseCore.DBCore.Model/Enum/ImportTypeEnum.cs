using System.ComponentModel;

namespace BaseCore.DBCore.Model
{
    /// <summary>
    /// 导入配置的表类型：0=主表、1=子表
    /// </summary>
    /// <remarks>
    /// 数据字典 <c>IMPORT_TYPE</c> 由这个枚举生成（编码 = 枚举名英文、值 = 数字、名称 = Description），
    /// 所以界面下拉的「主表/子表」和导入服务里的 <c>SYS_IMPORT_CONFIG.TYPE</c> 永远对得上。
    /// 加一张表的类型 → 在这里加一个成员，不要再去 DBSeedService 手写文案。
    /// </remarks>
    public enum ImportTypeEnum
    {
        /// <summary>
        /// 主表：一次导入的主体实体
        /// </summary>
        [Description("主表")]
        Master = 0,

        /// <summary>
        /// 子表：挂在主表下的明细（用 ParentField/ParentKeyTitle 关联）
        /// </summary>
        [Description("子表")]
        Detail = 1
    }
}
