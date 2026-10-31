namespace BaseCore.DBCore.Domain
{
    /// <summary>
    /// 平台用户-角色关联服务
    /// </summary>
    public class PlatRoleUserService : BaseServiceT<PlatRoleUser, PlatRoleUserSaveDto, PlatRoleUserOutDto, PlatRoleUserSearchDto>, IPlatRoleUserService, ITransient
    {
        /// <summary>
        /// 获取用户的平台角色ID列表
        /// </summary>
        public async Task<List<decimal>> GetRoleIdsByUserId(decimal userId)
        {
            return await DbNow.Queryable<PlatRoleUser>()
                .NotDel()
                .Where(x => x.UserId == userId)
                .Select(x => x.RoleId)
                .ToListAsync();
        }

        /// <summary>
        /// 获取用户的完整角色信息
        /// </summary>
        public async Task<(List<decimal> Ids, bool IsSuperAdmin)> GetRolesByUserId(decimal userId)
        {
            var roleIds = await DbNow.Queryable<PlatRoleUser>()
                .NotDel()
                .Where(x => x.UserId == userId)
                .Select(x => x.RoleId)
                .ToListAsync();

            var isSuperAdmin = false;
            if (roleIds.Any())
            {
                isSuperAdmin = await DbNow.Queryable<PlatRole>()
                    .NotDel()
                    .Where(x => roleIds.Contains(x.Id) && x.IsSuperAdmin)
                    .AnyAsync();
            }

            return (roleIds, isSuperAdmin);
        }
    }

    public interface IPlatRoleUserService : IBaseServiceT<PlatRoleUser, PlatRoleUserSaveDto, PlatRoleUserOutDto, PlatRoleUserSearchDto>
    {
        Task<List<decimal>> GetRoleIdsByUserId(decimal userId);
        Task<(List<decimal> Ids, bool IsSuperAdmin)> GetRolesByUserId(decimal userId);
    }
}
