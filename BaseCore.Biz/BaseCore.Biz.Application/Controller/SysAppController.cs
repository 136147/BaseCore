using BaseCore.DBCore.Model;

namespace BaseCore.Biz.Application.Controller
{
    /// <summary>
    /// 应用配置服务（前端服务：内部/外部）
    /// </summary>
    [ApiDescriptionSettings("系统服务", Tag = "应用配置服务", Description = "应用配置服务")]
    public class SysAppController(ISysAppService ISysAppService)
        : IBaseTController<SysAppSaveDto, SysAppOutDto, SysAppSearchDto>
    {
        /// <summary>
        /// 新增
        /// </summary>
        [HttpPost]
        public async Task<bool> Add(SysAppSaveDto data)
        {
            return await ISysAppService.AddAsync(data);
        }

        /// <summary>
        /// 删除批量
        /// </summary>
        [HttpPost]
        public async Task<bool> Dels(IdsRequest request)
        {
            return await ISysAppService.DelByIdsAsync(request.Ids);
        }

        /// <summary>
        /// 获取单个
        /// </summary>
        [HttpPost]
        public async Task<SysAppOutDto> Get(IdRequest request)
        {
            return await ISysAppService.GetByIdAsync(request.Id);
        }

        /// <summary>
        /// 分页数据
        /// </summary>
        [HttpPost]
        public async Task<PagedRes<SysAppOutDto>> List(SysAppSearchDto data)
        {
            return await ISysAppService.GetPageListAsync(data);
        }

        /// <summary>
        /// 修改单个
        /// </summary>
        [HttpPost]
        public async Task<bool> Upd(SysAppSaveDto data)
        {
            return await ISysAppService.UpdAsync(data);
        }

        /// <summary>
        /// 修改批量
        /// </summary>
        [HttpPost]
        public async Task<bool> Upds(UpdsRequest<SysAppSaveDto> data)
        {
            return await ISysAppService.UpdsAsync(data.Datas);
        }
    }
}
