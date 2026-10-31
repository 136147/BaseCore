namespace BaseCore.DBCore.Domain
{
    /// <summary>
    /// 平台配置服务
    /// </summary>
    public class PlatConfigService : BaseServiceT<PlatConfig, PlatConfigSaveDto, PlatConfigOutDto, PlatConfigSearchDto>, IPlatConfigService, ITransient
    {
        /// <summary>
        /// 根据编码获取配置值
        /// </summary>
        public async Task<string?> GetValueByCode(string code)
        {
            return await DbNow.Queryable<PlatConfig>()
                .NotDel()
                .Where(x => x.Code == code)
                .Select(x => x.Value)
                .FirstAsync();
        }

        /// <summary>
        /// 根据分组获取配置列表
        /// </summary>
        public async Task<List<PlatConfigOutDto>> GetListByGroup(string groupName)
        {
            return await DbNow.Queryable<PlatConfig>()
                .NotDel()
                .Where(x => x.GroupName == groupName)
                .Select(x => new PlatConfigOutDto { Id = x.Id }, true)
                .ToListAsync();
        }
    }

    public interface IPlatConfigService : IBaseServiceT<PlatConfig, PlatConfigSaveDto, PlatConfigOutDto, PlatConfigSearchDto>
    {
        Task<string?> GetValueByCode(string code);
        Task<List<PlatConfigOutDto>> GetListByGroup(string groupName);
    }
}
