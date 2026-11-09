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
            /// Password: never returned to callers
            /// </summary>
            [JsonIgnore]
            public new string? Password { get; set; }
    }

    /// <summary>
    /// 保存DTO类
    /// </summary>
    public class SysUserSaveDto : SysUser
    {
        /// <summary>
        /// 角色集合：新增/修改时整体替换用户-角色关联。
        /// 租户用户写 SYS_ROLE_USER，平台管理员写 SYS_PLAT_ROLE_USER（由服务层按 UserType 判断）。
        /// 为 null 表示“不改动角色”。
        /// </summary>
        public List<decimal>? RoleIds { get; set; }
    }

    /// <summary>
    /// 查询参数DTO类
    /// </summary>
    public class SysUserSearchDto : BaseSearch
    {

    }

    /// <summary>
    /// 修改密码请求体：管理员为本租户（或平台）的用户重置密码
    /// </summary>
    /// <remarks>
    /// 这里传的是明文，服务层负责加盐哈希后只更新密码列；
    /// 不允许叫 <c>*OutDto</c>——<c>BaseCore.SelfTest</c> 要求 OutDto 必须继承同名实体。
    /// </remarks>
    public class SysUserPasswordDto
    {
        /// <summary>
        /// 目标用户主键
        /// </summary>
        public decimal Id { get; set; }

        /// <summary>
        /// 新密码（明文，至少 6 位）
        /// </summary>
        public string? Password { get; set; }
    }
}
