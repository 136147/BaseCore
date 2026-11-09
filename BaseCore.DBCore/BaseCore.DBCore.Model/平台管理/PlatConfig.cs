using SqlSugar;

namespace BaseCore.DBCore.Model
{
    /// <summary>
    /// 平台级系统配置表（邮件、短信、存储等平台全局配置）
    /// </summary>
    [SugarTable("PLAT_CONFIG", IsCreateTableFiledSort = true)]
    public class PlatConfig : BaseModel
    {
        /// <summary>
        /// 配置编码
        /// </summary>
        [SugarColumn(ColumnDescription = "配置编码", IsNullable = false, Length = 50)]
        public string? Code { get; set; } = string.Empty;

        /// <summary>
        /// 配置名称
        /// </summary>
        [SugarColumn(ColumnDescription = "配置名称", IsNullable = false, Length = 50)]
        public string? Name { get; set; } = string.Empty;

        /// <summary>
        /// 配置值
        /// </summary>
        [SugarColumn(ColumnDescription = "配置值", IsNullable = true, Length = 500)]
        public string? Value { get; set; }

        /// <summary>
        /// 配置分组（Smtp, Sms, Storage, System）
        /// </summary>
        [SugarColumn(ColumnDescription = "配置分组", IsNullable = true, Length = 30)]
        public string? GroupName { get; set; }

        /// <summary>
        /// 备注
        /// </summary>
        [SugarColumn(ColumnDescription = "备注", IsNullable = true, Length = 200)]
        public string? Remark { get; set; }
    }
}
