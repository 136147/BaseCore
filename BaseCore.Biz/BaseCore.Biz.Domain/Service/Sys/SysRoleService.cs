using System;
using System.Collections.Generic;
using System.Text;

namespace BaseCore.Biz.Domain
{
    /// <summary>
    /// 角色服务
    /// </summary>
    public class SysRoleService : BaseServiceT<SysRole, SysRoleSaveDto, SysRoleOutDto, SysRoleSearchDto>, ISysRoleService
    {
		public SysRoleService()
		{

		}

		/// <summary>
		/// 角色查询同时包含全局角色
		/// </summary>
		/// <remarks>
		/// DBInit 种下的内置角色（id=1 管理员、id=2 普通用户）TenantId 是空串，表示"所有租户都要用"。
		/// 严格等值过滤会把它们从租户侧的角色列表里全部屏蔽掉（历史现象：/api/sysRole/list 返回 0，
		/// 但登录又能拿到 roleIds=[1]）。这里显式声明需要"租户数据 + 全局数据"，
		/// 而不是去放宽 WithTenant（那会把平台管理员账号泄漏到租户的用户列表）。
		/// </remarks>
		protected override bool IncludeGlobalRows => true;

		/// <summary>
		/// 检查是否有超级管理员权限
		/// </summary>
		/// <param name="ids"></param>
		/// <returns></returns>
		public async Task<bool> CheckIsAdmin(List<decimal> ids)
		{
            return await Db.Queryable<SysRole>().NotDel().IsActived().AnyAsync(x => ids.Contains(x.Id) && x.IsSuperAdmin);
        }

        /// <summary>
        /// 新增角色前：名称必填、同租户下不允许重名，普通角色固定为租户角色且不是内置角色
        /// </summary>
        protected override async Task<(bool, string)> AddCheckBefore(SysRoleSaveDto data)
        {
            data.Name = data.Name?.Trim();
            if (string.IsNullOrWhiteSpace(data.Name))
            {
                return (false, "角色名称不能为空！");
            }

            var duplicated = await Db.Queryable<SysRole>().NotDel().AnyAsync(x => x.Name == data.Name);
            if (duplicated)
            {
                return (false, $"角色名称 {data.Name} 已存在！");
            }

            // 界面新增的角色一律是普通租户角色，内置角色（IsSys/IsSuperAdmin）只能由代码初始化
            data.RoleType = SysRoleTypeEnum.TenantRole;
            data.IsSys = false;
            data.IsSuperAdmin = false;

            // 没选数据范围（空值/非法值）按「全部数据」落库，避免 0 这种未定义枚举混进数据范围判断
            if (data.DataScope != DataScopeType.All && data.DataScope != DataScopeType.Org && data.DataScope != DataScopeType.Self)
            {
                data.DataScope = DataScopeType.All;
            }

            return (true, string.Empty);
        }

        /// <summary>
        /// 修改角色前：内置角色只允许改名称/描述（用于纠正历史乱码名称），内置标记与角色类型不可变；
        /// 普通角色不允许重名
        /// </summary>
        protected override async Task<(bool, string)> UpdCheckBeforeAsync(SysRoleSaveDto data)
        {
            var exists = await Db.Queryable<SysRole>().NotDel().Where(x => x.Id == data.Id).FirstAsync();
            if (exists is null)
            {
                return (false, "角色不存在或已删除！");
            }

            var name = string.IsNullOrWhiteSpace(data.Name) ? exists.Name : data.Name.Trim();
            if (string.IsNullOrWhiteSpace(name))
            {
                return (false, "角色名称不能为空！");
            }

            var duplicated = await Db.Queryable<SysRole>().NotDel().AnyAsync(x => x.Id != data.Id && x.Name == name);
            if (duplicated)
            {
                return (false, $"角色名称 {name} 已存在！");
            }

            data.Name = name;
            // 内置标记、角色类型、归属始终以库里的为准（补丁语义下传什么都不能改）
            data.IsSys = exists.IsSys;
            data.IsSuperAdmin = exists.IsSuperAdmin;
            data.RoleType = exists.RoleType;
            data.TenantId = null;

            // 界面没选数据范围（空值/非法值）时保留库里的值，不要把范围意外放宽成「全部」
            if (data.DataScope != DataScopeType.All && data.DataScope != DataScopeType.Org && data.DataScope != DataScopeType.Self)
            {
                data.DataScope = exists.DataScope;
            }

            return (true, string.Empty);
        }

        /// <summary>
        /// 修改角色后的业务处理：换了数据范围就立刻清掉解析缓存，避免 30 秒内还按旧范围查数据
        /// </summary>
        protected override Task<(bool, string)> UpdCheckAfterAsync(SysRoleSaveDto data)
        {
            DataScopeContext.InvalidateAll();
            return Task.FromResult((true, string.Empty));
        }

        /// <summary>
        /// 删除角色前：内置角色不允许删除；已经分配给用户的角色也不允许直接删
        /// </summary>
        protected override async Task<(bool, string)> DelCheckBeforeAsync(List<decimal> ids)
        {
            var builtIn = await Db.Queryable<SysRole>().NotDel().AnyAsync(x => ids.Contains(x.Id) && (x.IsSys || x.IsSuperAdmin));
            if (builtIn)
            {
                return (false, "内置角色不允许删除！");
            }

            var inUse = await Db.Queryable<SysRoleUser>().NotDel().AnyAsync(x => ids.Contains(x.RoleId));
            return inUse ? (false, "该角色已分配给用户，请先解除用户角色关联！") : (true, string.Empty);
        }

	}

	public interface ISysRoleService : IBaseServiceT<SysRole, SysRoleSaveDto, SysRoleOutDto, SysRoleSearchDto>
	{
		/// <summary>
		/// 检查是否有超级管理员权限
		/// </summary>
		/// <param name="ids"></param>
		/// <returns></returns>
		Task<bool> CheckIsAdmin(List<decimal> ids);
    }
}
