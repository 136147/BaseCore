using BaseCore.DBCore.Model.Base;
using System;
using System.Collections.Generic;
using System.Text;
using System.Text.Json.Serialization;

namespace BaseCore.DBCore.ViewModel
{
    /// <summary>
    /// 查询对外DTO类
    /// </summary>
    public class SysUserOutDto : SysUser
    {
        /// <summary>
        /// 不对外输出
        /// </summary>
        [JsonIgnore]
        public new string? Password  // 使用 new 而不是 override
        {
            get;set;
        }

    }

    /// <summary>
    /// 保存DTO类
    /// </summary>
    public class SysUserSaveDto : SysUser
    {

    }

    /// <summary>
    /// 查询参数DTO类
    /// </summary>
    public class SysUserSearchDto : BaseSearch
    {

    }
}
