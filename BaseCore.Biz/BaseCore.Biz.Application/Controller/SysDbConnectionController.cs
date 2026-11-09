namespace BaseCore.Biz.Application.Controller
{
    /// <summary>
    /// 数据库连接服务
    /// </summary>
    /// <remarks>
    /// 平台、平台基础数据（模板租户 BASEDATA）、租户三处共用这一个控制器：
    /// 落库归属由 <c>HttpContextHelper.DataTenantId</c> 决定（平台身份 = PLATFORM，基础数据页 = BASEDATA）。
    /// 连接字符串在服务层加密，且列上带 <c>[JsonIgnore]</c>，任何读接口都不会回传，前端没有可复制的值。
    /// </remarks>
    [ApiDescriptionSettings("系统服务", Tag = "数据库连接服务", Description = "数据库连接配置（平台 / 租户共用，连接串加密存储）")]
    public class SysDbConnectionController(ISysDbConnectionService SysDbConnectionService) : IBaseTController<SysDbConnectionSaveDto, SysDbConnectionOutDto, SysDbConnectionSearchDto>
    {
        /// <summary>
        /// 删除批量
        /// </summary>
        /// <param name="request">request body</param>
        /// <returns></returns>
        [HttpPost]
        public async Task<bool> Dels(IdsRequest request)
        {
            return await SysDbConnectionService.DelByIdsAsync(request.Ids);
        }

        /// <summary>
        /// 获取单个
        /// </summary>
        /// <param name="request">request body</param>
        /// <returns></returns>
        [HttpPost]
        public async Task<SysDbConnectionOutDto> Get(IdRequest request)
        {
            return await SysDbConnectionService.GetByIdAsync(request.Id);
        }

        /// <summary>
        /// 分页数据
        /// </summary>
        /// <param name="data"></param>
        /// <returns></returns>
        [HttpPost]
        public async Task<PagedRes<SysDbConnectionOutDto>> List(SysDbConnectionSearchDto data)
        {
            return await SysDbConnectionService.GetPageListAsync(data);
        }

        /// <summary>
        /// 新增单个
        /// </summary>
        /// <param name="data"></param>
        /// <returns></returns>
        [HttpPost]
        public async Task<bool> Add(SysDbConnectionSaveDto data)
        {
            return await SysDbConnectionService.AddAsync(data);
        }

        /// <summary>
        /// 修改单个
        /// </summary>
        /// <param name="data"></param>
        /// <returns></returns>
        [HttpPost]
        public async Task<bool> Upd(SysDbConnectionSaveDto data)
        {
            return await SysDbConnectionService.UpdAsync(data);
        }

        /// <summary>
        /// 修改批量
        /// </summary>
        /// <param name="data"></param>
        /// <returns></returns>
        [HttpPost]
        public async Task<bool> Upds(UpdsRequest<SysDbConnectionSaveDto> data)
        {
            return await SysDbConnectionService.UpdsAsync(data.Datas);
        }

        /// <summary>
        /// 测试连接：解密已保存的连接串并真的连一次，返回是否可用与耗时
        /// </summary>
        /// <param name="request">request body</param>
        /// <returns></returns>
        [HttpPost]
        public async Task<SysDbConnectionTestOutDto> Test(IdRequest request)
        {
            return await SysDbConnectionService.TestAsync(request.Id);
        }
    }
}
