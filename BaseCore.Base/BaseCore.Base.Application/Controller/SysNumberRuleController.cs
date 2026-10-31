
using BaseCore.DBCore.Model;

namespace BaseCore.Base.Application.Controller
{
    /// <summary>
    /// 流水号规则服务
    /// </summary>
    [ApiDescriptionSettings("系统服务", Tag = "流水号规则服务", Description = "流水号规则服务")]
    public class SysNumberRuleController(ISysNumberRuleService ISysNumberRuleService) 
        : IBaseTController<SysNumberRuleSaveDto, SysNumberRuleOutDto, SysNumberRuleSearchDto>
    {

        /// <summary>
        /// 新增
        /// </summary>
        [HttpPost]
        public async Task<bool> Add(SysNumberRuleSaveDto data)
        {
            return await ISysNumberRuleService.AddAsync(data);
        }

        /// <summary>
        /// 删除批量
        /// </summary>
        [HttpPost]
        public async Task<bool> Dels(List<decimal> ids)
        {
            return await ISysNumberRuleService.DelByIdsAsync(ids);
        }

        /// <summary>
        /// 获取单个
        /// </summary>
        [HttpGet]
        public async Task<SysNumberRuleOutDto> Get(decimal id)
        {
            return await ISysNumberRuleService.GetByIdAsync(id);
        }

        /// <summary>
        /// 分页数据
        /// </summary>
        [HttpPost]
        public async Task<PagedRes<SysNumberRuleOutDto>> List(SysNumberRuleSearchDto data)
        {
            return await ISysNumberRuleService.GetPageListAsync(data);
        }

        /// <summary>
        /// 修改单个
        /// </summary>
        [HttpPost]
        public async Task<bool> Upd(SysNumberRuleSaveDto data)
        {
            return await ISysNumberRuleService.UpdAsync(data);
        }

        /// <summary>
        /// 修改批量
        /// </summary>
        [HttpPost]
        public async Task<bool> Upds(List<SysNumberRuleSaveDto> data)
        {
            return await ISysNumberRuleService.UpdsAsync(data);
        }

        /// <summary>
        /// 生成流水号（分布式并发安全：Redis锁 + Redis原子计数器）
        /// </summary>
        /// <param name="ruleCode">规则编码</param>
        /// <param name="count">生成数量，默认1</param>
        /// <returns>生成的流水号列表</returns>
        [HttpPost]
        [DlsTranLock(key: "NumberDlsApi层:{data.Code}:TTTT{TenantId}", Tran = true)]
        public async Task<NumberSequenceOutDto> Generate(NumberSequenceReqDto data)
        {
            return await ISysNumberRuleService.GenerateAsync(data);
        }
    }
}
