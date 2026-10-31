using BaseCore.DBCore.Model.Base;
using SqlSugar;
using System;
using System.Collections.Generic;
using System.Text;

namespace BaseCore.DBCore.Model
{
    /// <summary>
    /// 用户配置扩展表
    /// </summary>
    [SqlSugar.SugarTable("SYS_USER_CONFIG", IsCreateTableFiledSort = true)]
    public class SysUserConfig : BaseMst
    {

        /// <summary>
        /// 密码明文，作为备份使用，防止用户忘记密码无法登录系统
        /// </summary>
        [SugarColumn(ColumnDescription = "密码明文", Length = 200, IsNullable = true)]
        public string? Password { get; set; } = string.Empty;

    }
}
