namespace BaseCore.DBCore.Domain
{
    /// <summary>
    /// 平台菜单服务
    /// </summary>
    public class PlatMenuService : BaseServiceT<PlatMenu, PlatMenuSaveDto, PlatMenuOutDto, PlatMenuSearchDto>, IPlatMenuService, ITransient
    {
        /// <summary>
        /// 获取菜单树
        /// </summary>
        public async Task<List<PlatMenuOutDto>> GetTreeAsync()
        {
            var all = await DbNow.Queryable<PlatMenu>()
                .NotDel()
                .Where(x => x.IsVisible)
                .OrderBy(x => x.OrderNo)
                .Select(x => new PlatMenuOutDto { Id = x.Id }, true)
                .ToListAsync();
            return all;
        }
    }

    public interface IPlatMenuService : IBaseServiceT<PlatMenu, PlatMenuSaveDto, PlatMenuOutDto, PlatMenuSearchDto>
    {
        Task<List<PlatMenuOutDto>> GetTreeAsync();
    }
}
