using BaseCore.DBCore.Model.Base;
using SqlSugar;
using System.Diagnostics.CodeAnalysis;
using System.Text.Json.Serialization;

namespace BaseCore.DBCore.Model
{
    /// <summary>
    /// 用户信息表
    /// </summary>
    [SugarTable("SYS_USER", IsCreateTableFiledSort = true)]
    
    public class SysUser : BaseModel
    {
        /// <summary>
        /// 用户编码-系统自动生成
        /// </summary> 
        [SugarColumn(ColumnDescription = "用户编码", IsNullable = false, Length = 20)]
        public string? UserCode { get; set; } = string.Empty;

        /// <summary>
        /// 用户名
        /// </summary>
        [SugarColumn(ColumnDescription = "用户名", Length = 20, IsNullable = false)]
        public string? UserName { get; set;  } = string.Empty;

        /// <summary>
        /// 用户昵称
        /// </summary>
        [SugarColumn(ColumnDescription = "昵称", Length = 20, IsNullable = true)]
        public string? NickName { get; set; }

        /// <summary>
        /// 密码，加密后存储
        /// 格式：存储格式：salt（Base64）:hash（Base64）
        /// </summary>
        [SugarColumn(ColumnDescription = "密码", Length = 200, IsNullable = false)]
        public virtual string? Password { get; set; }

        /// <summary>
        /// 加盐值
        /// </summary>
        [SugarColumn(ColumnDescription = "加盐值", Length = 200, IsNullable = true)]
        [JsonIgnore]
        public virtual string? Salt { get; set; }

        /// <summary>
        /// 头像地址HttpUrl，默认空字符串，表示没有头像，可以使用默认头像图片URL
        /// </summary>
        [SugarColumn(ColumnDescription = "头像地址HttpUrl", Length = 200, IsNullable = true)]
        public string? AvatarUrl { get; set; } = string.Empty;

        /// <summary>
        /// 邮箱
        /// </summary>
        [SugarColumn(ColumnDescription = "邮箱", Length = 50, IsNullable = true)]
        public string? Email { get; set; }

        /// <summary>
        /// 电话
        /// </summary>
        [SugarColumn(ColumnDescription = "电话", Length = 20, IsNullable = true)]
        public string? Phone { get; set; } = string.Empty;

        /// <summary>
        /// 状态
        /// </summary>
        [SugarColumn(ColumnDescription = "状态", IsNullable = true)]
        public SysUserEnum Status { get; set; } = SysUserEnum.WaitAudit;

        /// <summary>
        /// 用户类型：0=租户用户, 1=平台管理员, 2=超级管理员
        /// </summary>
        [SugarColumn(ColumnDescription = "用户类型", IsNullable = false, DefaultValue = "0")]
        public SysUserTypeEnum UserType { get; set; } = SysUserTypeEnum.TenantUser;

        /// <summary>
        /// 用户级数据范围：与角色的数据范围<b>并行叠加（并集）</b>，不是覆盖
        /// 0=不设置（默认，只看角色）、1=全部数据、2=本组织及下级、4=仅本人
        /// 例：用户=组织、角色=本人 → 组织数据与本人数据一起返回
        /// </summary>
        [SugarColumn(ColumnDescription = "数据范围(用户级)", IsNullable = false, DefaultValue = "0")]
        public int DataScope { get; set; } = 0;

    }
}



























