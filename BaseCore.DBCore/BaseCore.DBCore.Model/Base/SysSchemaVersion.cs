using SqlSugar;
using System;

namespace BaseCore.DBCore.Model.Base
{
    /// <summary>
    /// 数据库结构版本记录（BaseCore:Schema:Mode=Migrate 时使用）
    /// </summary>
    /// <remarks>
    /// 一行 = 一个已执行的版本化脚本。校验和用于识别「脚本已应用后被改动」的情况：
    /// 脚本内容变了但库里记录的是旧校验和，启动会直接报错，而不是悄悄跳过。
    /// </remarks>
    [SugarTable("SYS_SCHEMA_VERSION")]
    public class SysSchemaVersion
    {
        /// <summary>
        /// 脚本名（相对 <c>sql/schema/{dialect}</c> 的路径，如 0001_baseline.sql）
        /// </summary>
        [SugarColumn(IsPrimaryKey = true, Length = 200)]
        public string ScriptName { get; set; } = string.Empty;

        /// <summary>
        /// 脚本内容的 SHA256（大写十六进制）
        /// </summary>
        [SugarColumn(Length = 64)]
        public string Checksum { get; set; } = string.Empty;

        /// <summary>
        /// 应用时间
        /// </summary>
        public DateTime AppliedAt { get; set; } = DateTime.Now;

        /// <summary>
        /// 应用者（部署时写入机器名/环境，便于审计）
        /// </summary>
        [SugarColumn(Length = 200, IsNullable = true)]
        public string? AppliedBy { get; set; }
    }
}
