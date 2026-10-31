namespace BaseCore.DBCore.Domain
{
    /// <summary>
    /// 平台角色-菜单权限服务
    /// </summary>
    public class PlatRolePermissionService : BaseServiceT<PlatRolePermission, PlatRolePermissionSaveDto, PlatRolePermissionOutDto, PlatRolePermissionSearchDto>, IPlatRolePermissionService, ITransient
    {
        /// <summary>
        /// 根据角色ID列表获取权限
        /// </summary>
        public async Task<List<PlatRolePermissionOutDto>> GetListByRoleIds(List<decimal> roleIds)
        {
            if (roleIds == null || !roleIds.Any())
                return [];

            return await DbNow.Queryable<PlatRolePermission>()
                .NotDel()
                .Where(x => roleIds.Contains(x.MstId))
                .Select(x => new PlatRolePermissionOutDto { Id = x.Id }, true)
                .ToListAsync();
        }
    }

    public interface IPlatRolePermissionService : IBaseServiceT<PlatRolePermission, PlatRolePermissionSaveDto, PlatRolePermissionOutDto, PlatRolePermissionSearchDto>
    {
        Task<List<PlatRolePermissionOutDto>> GetListByRoleIds(List<decimal> roleIds);
    }
}
