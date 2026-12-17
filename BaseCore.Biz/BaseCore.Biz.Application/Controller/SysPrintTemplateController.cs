using Furion.FriendlyException;
using SqlSugar;
namespace BaseCore.Biz.Application.Controller
{
    /// <summary>
    /// 打印模板服务（.rtpf 模板管理）
    /// </summary>
    /// <remarks>
    /// <para>
    /// 模板正文（.rtpf JSON）随保存动作同名上传到文件管理（<c>bizType = print-template</c>），
    /// 「打印模板统一用文件管理上传下载接口管理」即指这份副本：<see cref="List"/> / <see cref="Get"/> 回显
    /// <c>FileKey</c>，需要原始文件时按 <c>/api/File/Stream?fileKey=</c> 取。
    /// </para>
    /// <para>
    /// 界面在 BaseCore.PrintHost（<c>/print</c> 模板列表、<c>/design</c> 设计器），它用「打印服务令牌」
    /// （Scopes 含 <c>job:*</c>）调这里，令牌调用不参与权限码校验；下面这些码是给登录态调试/后台页面兜底的。
    /// </para>
    /// </remarks>
    [ApiDescriptionSettings("系统服务", Tag = "打印模板", Description = "打印模板（.rtpf）管理")]
    public class SysPrintTemplateController(ISysPrintTemplateService ISysPrintTemplateService, ISqlSugarClient Db) : IDynamicApiController
    {
        /// <summary>
        /// 「归属租户」下拉候选（平台「运维管理 → 打印模板」跨租户总览用）
        /// </summary>
        /// <remarks>
        /// 与消息中心 / 定时任务那几页同一个数据源（<c>TenantScopeLabels.OptionsAsync</c>），不要再各查一次 SYS_TENANT。
        /// 只有平台页会显示这个下拉；权限码复用 <c>sys_print_template:list</c>（在 DomainStartup 登记），不新增按钮。
        /// </remarks>
        [HttpPost]
        public Task<List<TenantOptionDto>> Tenants() => TenantScopeLabels.OptionsAsync(Db);

        /// <summary>
        /// 分页数据
        /// </summary>
        [HttpPost]
        public async Task<PagedRes<SysPrintTemplateOutDto>> List(SysPrintTemplateSearchDto data)
        {
            return await ISysPrintTemplateService.GetPageListAsync(data);
        }

        /// <summary>
        /// 获取单个（含模板正文，设计器/预览用）
        /// </summary>
        [HttpPost]
        public async Task<SysPrintTemplateOutDto> Get(IdRequest request)
        {
            return await ISysPrintTemplateService.GetByIdAsync(request.Id);
        }

        /// <summary>
        /// 新增
        /// </summary>
        [HttpPost]
        public async Task<bool> Add(SysPrintTemplateSaveDto data)
        {
            return await ISysPrintTemplateService.AddAsync(data);
        }

        /// <summary>
        /// 修改
        /// </summary>
        [HttpPost]
        public async Task<bool> Upd(SysPrintTemplateSaveDto data)
        {
            return await ISysPrintTemplateService.UpdAsync(data);
        }

        /// <summary>
        /// 复制（以指定模板为源，克隆出新的编码/名称与正文）
        /// </summary>
        [HttpPost]
        public async Task<SysPrintTemplateOutDto> Copy(PrintTemplateCopyRequest data)
        {
            return await ISysPrintTemplateService.CopyAsync(data);
        }

        /// <summary>
        /// 删除批量
        /// </summary>
        [HttpPost]
        public async Task<bool> Dels(PrintTemplateDeleteRequest request)
        {
            return await ISysPrintTemplateService.DelByIdsAsync(request.Ids);
        }

        /// <summary>
        /// 按编码取渲染载荷（打印服务用：正文 + 参数定义 + 文件键）
        /// </summary>
        [HttpPost]
        public async Task<PrintTemplatePayload> ByCode(PrintTemplateByCodeRequest data)
        {
            return await ISysPrintTemplateService.GetPayloadAsync(data.Code)
                   ?? throw Oops.Oh($"打印模板 {data.Code} 不存在或已被删除！");
        }
    }
}
