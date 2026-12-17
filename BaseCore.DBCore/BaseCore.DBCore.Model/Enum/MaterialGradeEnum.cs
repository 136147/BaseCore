using System.ComponentModel;

namespace BaseCore.DBCore.Model
{
    /// <summary>
    /// 物料等级（ABC 分类）
    /// </summary>
    /// <remarks>
    /// ABC 分类法的意思是「按占用资金 / 关键程度把物料分成三档，档位决定管控强度」：
    /// A 类物料品种少但占用资金大（约占 70%~80% 金额、10%~20% 品种），要重点管控——逐件盘点、严格安全库存、优先保供；
    /// B 类是中间的常规物料，按月/季盘点、按经济批量补货；
    /// C 类物料品种多但占资金很少，简化管控——多备些安全库存、按年盘点，不值得为它花管理成本。
    /// 所以这一列的作用不是「分类」（分类树解决"是什么"），而是「该花多少管理成本」。
    /// <para>
    /// 成员名必须是英文标识符：数据字典 <c>MATERIAL_GRADE</c> 的编码直接取成员名，
    /// 界面文案取 <see cref="DescriptionAttribute"/>；字典 Value 由枚举数字生成（0/1/2/3），
    /// 与库里 <c>PlatMaterial.Grade</c> 的存值一致，页面写 <c>dict:MATERIAL_GRADE</c> 即可。
    /// </para>
    /// </remarks>
    public enum MaterialGradeEnum
    {
        /// <summary>
        /// 未分级 - 建物料时还没定档（存量数据与"暂时不想分"的物料都落这里）
        /// </summary>
        [Description("未分级")]
        None = 0,

        /// <summary>
        /// A 类 - 高价值 / 关键物料（重点管控）
        /// </summary>
        [Description("A 类（高价值关键）")]
        ClassA = 1,

        /// <summary>
        /// B 类 - 中等价值物料（常规管控）
        /// </summary>
        [Description("B 类（中等价值）")]
        ClassB = 2,

        /// <summary>
        /// C 类 - 低值通用物料（简化管控）
        /// </summary>
        [Description("C 类（低值通用）")]
        ClassC = 3
    }
}
