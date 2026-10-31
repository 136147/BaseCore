namespace BaseCore.DBCore.Domain
{
    /// <summary>
    /// 平台角色服务
    /// </summary>
    public class PlatRoleService : BaseServiceT<PlatRole, PlatRoleSaveDto, PlatRoleOutDto, PlatRoleSearchDto>, IPlatRoleService, ITransient
    {
        protected override async Task<(bool, string)> DelCheckBeforeAsync(List<decimal> ids)
        {
            var isSys = await DbNow.Queryable<PlatRole>()
                .NotDel()
                .Where(x => ids.Contains(x.Id) && x.IsSys)
                .AnyAsync();
            if (isSys)
            {
                return (false, "系统内置角色不允许删除");
            }
            return (true, "检查通过");
        }
    }

    public interface IPlatRoleService : IBaseServiceT<PlatRole, PlatRoleSaveDto, PlatRoleOutDto, PlatRoleSearchDto>
    {
    }
}
