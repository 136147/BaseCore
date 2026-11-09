using SqlSugar;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using BaseCore.DBCore.Model;
using BaseCore.DBCore.ViewModel;

namespace BaseCore.Base.Application.Controller
{
    /// <summary>
    /// 后台界面下拉用的数据字典候选项（登录即可读）
    /// </summary>
    /// <remarks>
    /// 为什么不直接复用 <c>SysParamType/List</c> + <c>SysParam/List</c>：那两个是「数据字典」管理接口，
    /// 动作名 List 会被 JwtHandler 映射成 <c>sys_param_type:list</c> / <c>sys_param:list</c> 权限码，
    /// 没有授权「数据字典」菜单的租户用户一进列表页就弹 403
    /// （“未授权访问接口 sys_param_type:list，请联系管理员授权”）。
    /// 下拉候选项是只读的展示数据，登录用户读自己的字典不该再要一次授权，所以单开这个接口：
    /// 动作名故意用 <c>Items</c>（不符合 List/Get*/Add*/Upd*/Del* 约定），不会派权限码，只要求登录。
    /// 租户作用域：本租户 → 模板租户 BASEDATA（平台身份没字典行时兜底）→ 默认租户。
    /// </remarks>
    [ApiDescriptionSettings("系统服务", Tag = "界面数据字典", Description = "后台界面下拉用的数据字典候选项（登录即可读）")]
    public class UiDictController(ISqlSugarClient Db) : IDynamicApiController
    {
        /// <summary>
        /// 读某个字典类型下的全部候选项（Value 当值、Name 当文本）
        /// </summary>
        /// <param name="request">只区分字典类型编码</param>
        /// <returns>候选项；类型不存在时返回空集合，前端按“无选项”处理</returns>
        [HttpPost]
        public async Task<List<UiDictOptionData>> Items(UiDictRequest request)
        {
            return await LoadAsync(request?.Code);
        }

        /// <summary>
        /// 一次取多个字典：页面（页签）打开时把这一页需要的字典编码一起传上来
        /// </summary>
        /// <param name="request">字典类型编码集合</param>
        /// <returns>编码 → 候选项（没找到的编码返回空数组，界面按“无选项”处理）</returns>
        /// <remarks>
        /// 为什么要批量：一个网格页往往要好几本字典（状态、类型、打开方式…），逐个请求会打一串小请求；
        /// 批量一次取齐后，界面侧按电路缓存，之后刷新列表、重开表单都不再请求。
        /// 动作名 Batch 同样不符合 List/Get*/Add*/Upd*/Del* 约定，只要求登录、不需要字典管理权限。
        /// </remarks>
        [HttpPost]
        public async Task<Dictionary<string, List<UiDictOptionData>>> Batch(UiDictBatchRequest request)
        {
            var result = new Dictionary<string, List<UiDictOptionData>>(StringComparer.OrdinalIgnoreCase);
            var codes = request?.Codes?
                .Select(x => x?.Trim())
                .Where(x => !string.IsNullOrWhiteSpace(x))
                .Select(x => x!)
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .Take(64)
                .ToList() ?? new List<string>();

            if (codes.Count == 0)
            {
                return result;
            }

            foreach (var code in codes)
            {
                result[code] = await LoadAsync(code);
            }

            return result;
        }

        /// <summary>按编码查一本字典的候选项（找不到返回空集合）</summary>
        private async Task<List<UiDictOptionData>> LoadAsync(string? dictCode)
        {
            var code = dictCode?.Trim();
            if (string.IsNullOrWhiteSpace(code))
            {
                return new List<UiDictOptionData>();
            }

            foreach (var tenantId in TenantScopes())
            {
                // ClearFilter + 显式 TenantId：这里要“跨作用域兜底”，不能被全局租户过滤挡住
                var type = await Db.Queryable<SysParamType>().ForPlatform()
                    .Where(x => !x.IsDeleted && x.IsEnabled && x.MstId != 0)
                    .Where(x => x.TenantId == tenantId && x.Code == code)
                    .OrderBy(x => x.Id)
                    .FirstAsync();

                if (type is null)
                {
                    continue;
                }

                var items = await Db.Queryable<SysParam>().ForPlatform()
                    .Where(x => !x.IsDeleted && x.IsEnabled)
                    .Where(x => x.TenantId == tenantId && x.MstId == type.Id)
                    .OrderBy(x => x.Id)
                    .ToListAsync();

                // 找到就用这一份，不要混租户：否则同一个编码会出现两份选项，值还可能重复
                return items.Select(x => new UiDictOptionData
                {
                    Value = string.IsNullOrWhiteSpace(x.Value) ? x.Code ?? string.Empty : x.Value!,
                    Label = string.IsNullOrWhiteSpace(x.Name) ? x.Code ?? string.Empty : x.Name!
                }).ToList();
            }

            return new List<UiDictOptionData>();
        }

        /// <summary>
        /// 依次尝试的租户作用域：本租户 → 模板租户 → 默认租户（去重，保持顺序）
        /// </summary>
        /// <remarks>
        /// 平台管理员（不带 <c>X-Act-Tenant</c>）的租户是 PLATFORM，而字典只种在模板租户和默认租户上，
        /// 所以必须有兜底，否则平台页面上的下拉会是空的。
        /// BASEDATA 是 <c>TenantInitService.TemplateTenantCode</c>，DEFAULT 是配置里的 DefaultCode。
        /// </remarks>
        private static List<string> TenantScopes()
        {
            var scopes = new List<string>();
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            void Add(string? tenantId)
            {
                if (string.IsNullOrWhiteSpace(tenantId))
                {
                    return;
                }

                if (seen.Add(tenantId))
                {
                    scopes.Add(tenantId);
                }
            }

            Add(HttpContextHelper.DataTenantId);
            Add("BASEDATA");
            Add(ConfigAccessor.Get<string>("DefaultCode") ?? "DEFAULT");

            return scopes;
        }
    }
}
