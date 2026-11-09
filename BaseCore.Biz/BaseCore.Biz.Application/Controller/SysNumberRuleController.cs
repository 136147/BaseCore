
using BaseCore.DBCore.Model;

namespace BaseCore.Biz.Application.Controller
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
        public async Task<bool> Dels(IdsRequest request)
        {
            return await ISysNumberRuleService.DelByIdsAsync(request.Ids);
        }

        /// <summary>
        /// 获取单个
        /// </summary>
        [HttpPost]
        public async Task<SysNumberRuleOutDto> Get(IdRequest request)
        {
            return await ISysNumberRuleService.GetByIdAsync(request.Id);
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
        public async Task<bool> Upds(UpdsRequest<SysNumberRuleSaveDto> data)
        {
            return await ISysNumberRuleService.UpdsAsync(data.Datas);
        }

        /// <summary>
        /// 生成流水号（分布式并发安全：Redis锁 + Redis原子计数器）
        /// <para>
        /// 同一规则并发调用时<b>排队</b>执行，不直接回 409：流水号是“必须拿到号”的接口，
        /// 并发提交若被立刻拒绝，前端只能报错重试。这里 Wait 模式最多等 50×100ms ≈ 5 秒，
        /// 服务层还有自己的锁 + Redis 原子计数器兜底（号码不重复）；
        /// 真等不到锁才回 409「流水号正在生成中，请稍后再试」。
        /// </para>
        /// </summary>
        /// <param name="ruleCode">规则编码</param>
        /// <param name="count">生成数量，默认1</param>
        /// <param name="params">外部参数（字典形式 {"参数名":"参数值"}），用于替换前后缀里的 {PARTCODE} 这类非时间占位符；默认空</param>
        /// <returns>生成的流水号列表</returns>
        [HttpPost]
        [DlsTranLock(key: "NumberDlsApi层:{data.Code}:TTTT{TenantId}", Tran = true, Wait = true, WaitMilliseconds = 100, ErrorMessage = "流水号正在生成中，请稍后再试")]
        public async Task<NumberSequenceOutDto> Generate(NumberSequenceReqDto data)
        {
            return await ISysNumberRuleService.GenerateAsync(data);
        }

        /// <summary>
        /// 预览流水号（把前后缀里的 {yyyyMMdd}、{yyyyHHmm} 等日期占位符展开后拼一个示例，不占序号）；
        /// 同时返回 <see cref="NumberPreviewResult.Parameters"/>（前缀/后缀里需要外部供值的参数名），
        /// 供界面「生成」弹窗自动填“参数名称”列。
        /// </summary>
        [HttpPost]
        public NumberPreviewResult Preview(NumberPreviewRequest data)
        {
            return ISysNumberRuleService.Preview(data);
        }
    }
}
