using BaseCore.DBCore.Model;

namespace BaseCore.Biz.Application.Controller
{
    /// <summary>
    /// 平台流水号规则服务
    /// </summary>
    /// <remarks>
    /// <para>
    /// 平台管理端「流水号规则」页专用：维护的是<b>平台自己</b>（租户编码 <c>PLATFORM</c>）的号码规则，
    /// 和「基础数据 → 流水号规则」（模板租户 BASEDATA 的规则，审核通过时拷给新租户）是两套数据、两套权限码。
    /// </para>
    /// <para>
    /// 两者为什么不共用一个控制器：平台角色按菜单按钮授权（权限码 = 控制器名 + 动作），
    /// 若平台页也复用 <c>SysNumberRule</c>，权限码就只有一份 <c>sys_number_rule:*</c>，
    /// 想「基础数据能改、平台管理只读」就无法表达。
    /// </para>
    /// <para>
    /// 租户隔离：平台令牌里 <c>TenantId = PLATFORM</c>，<c>BaseServiceT</c> 的查询/新增都按
    /// <c>HttpContextHelper.DataTenantId</c> 收口（<c>WithTenant</c> / <c>ApplyTenantScope</c>），
    /// 所以这里不需要再写租户条件——平台页看到的、写的都只会是 PLATFORM 自己的规则。
    /// 代码里的 <c>DataTenantId</c> 在「平台身份 + X-Act-Tenant: BASEDATA」时才变成模板租户，
    /// 平台页不发这个请求头。
    /// </para>
    /// </remarks>
    [ApiDescriptionSettings("平台服务", Tag = "平台流水号规则", Description = "平台管理端流水号规则")]
    public class PlatNumberRuleController(ISysNumberRuleService ISysNumberRuleService)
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
        /// 分页数据（平台自己的规则）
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
        /// 启用 / 停用平台自己的规则（停用后取号直接报「已停用」，历史号码与计数全部保留）。
        /// <para>权限码在 <c>JwtHandler.CustomActionPermissions</c> 显式登记为 <c>plat_number_rule:upd</c>
        /// （与租户侧同一口径：能改规则的人就能启停）。</para>
        /// </summary>
        [HttpPost]
        public async Task<bool> SetStatus(SysNumberRuleSetStatusRequest data)
        {
            return await ISysNumberRuleService.SetStatusAsync(data.Id, data.Enabled);
        }

        /// <summary>
        /// 生成流水号（分布式并发安全：Redis锁 + Redis原子计数器）
        /// <para>
        /// 与租户侧 <c>SysNumberRuleController.Generate</c> 同一套实现，只是租户口径变成平台（PLATFORM）：
        /// 同一规则并发调用时排队执行，服务层锁 + Redis 原子计数器兜底，号码不重复。
        /// </para>
        /// </summary>
        /// <param name="data">规则编码 + 生成数量 + 外部参数</param>
        /// <returns>生成的流水号列表</returns>
        [HttpPost]
        [DlsTranLock(key: "NumberDlsApi层:{data.Code}:TTTT{TenantId}", Tran = true, Wait = true, WaitMilliseconds = 100, ErrorMessage = "流水号正在生成中，请稍后再试")]
        public async Task<NumberSequenceOutDto> Generate(NumberSequenceReqDto data)
        {
            return await ISysNumberRuleService.GenerateAsync(data);
        }

        /// <summary>
        /// 预览流水号（占位符展开后的示例号码，不占序号）
        /// </summary>
        [HttpPost]
        public NumberPreviewResult Preview(NumberPreviewRequest data)
        {
            return ISysNumberRuleService.Preview(data);
        }
    }
}
