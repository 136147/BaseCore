using BaseCore.DBCore.Model;
using BaseCore.DBCore.ViewModel;
using SqlSugar;

namespace BaseCore.Biz.Application.Controller
{
    /// <summary>
    /// 联表查询演示（需求 5）：找一个本来就要联表的业务（用户 → 租户 / 组织），
    /// 做一条返回联表字段的测试接口，后台用 EntityCrud 的 <c>JoinFields</c> 在列设置里配置这些字段。
    /// 测试完成后**保留**，挂在「平台管理」下给后续项目当样板。
    /// </summary>
    /// <remarks>
    /// 网格发来的请求体与普通列表接口完全一致：<c>{ pageIndex, pageSize, queryParams: { filedParams, sortField, sortTableAs, sortDesc } }</c>，
    /// 所以页面只换 ListPath，不换查询/分页/列设置那一整套逻辑。
    /// 条件与排序都交给通用管线（<c>.Where(data)</c>，别名由 Join 自动推导）：页面的 <c>QueryColumns</c> 已经把列名
    /// 翻译成「表别名 + 真实列名」（<c>tenantName</c> → <c>t.Name</c>），服务端再按别名白名单校验一次。
    /// 唯一留在代码里的是「跨列 OR 的模糊框」：通用管线一格一列，表达不了「三张表任意列包含关键字」。
    /// </remarks>
    [ApiDescriptionSettings("平台服务", Tag = "联表查询演示", Description = "演示接口返回联表字段（用户 + 租户名称 + 组织名称）")]
    public class UiJoinDemoController(ISqlSugarClient Db) : IDynamicApiController
    {
        /// <summary>
        /// 分页查询：用户主表 LEFT JOIN 租户、组织，联表字段随行一起返回。
        /// </summary>
        [HttpPost]
        public async Task<PagedRes<UiJoinDemoRowDto>> List(UiJoinDemoSearchDto data)
        {
            data ??= new UiJoinDemoSearchDto();
            var pageIndex = data.PageIndex <= 0 ? 1 : data.PageIndex;
            var pageSize = Math.Clamp(data.PageSize <= 0 ? 15 : data.PageSize, 1, 200);

            data.QueryParams ??= new QueryParams();
            var filters = data.QueryParams.FiledParams ??= [];

            // 模糊框是「跨列 OR」：用户、租户名、组织名任意一处命中都算匹配。
            // 通用管线只能一格一列，这一条在控制器里单独消化；从 filedParams 里摘掉，
            // 否则真实列名（u.UserName / t.Name）进了跨列 OR 之外还会多出一格单列条件。
            //
            // 认哪一条是模糊框：优先看网格打的 IsKeyword 标记（列名翻译之后名字已经不可靠）；
            // 没有标记时再按老规则认伪字段名，且**必须没带表别名**——带了别名说明它是
            // 「表头查询行/排序」按 QueryColumns 映射出来的单列条件（tenantName → t.Name），
            // 以前按名字匹配会把 t.Name 当成关键字吞掉，表现为「按组织名过滤没生效、结果还是全部」。
            var keywordFields = new[] { "keyword", "userCode", "userName", "name" };
            var keywordParam = filters.FirstOrDefault(x =>
                x.ConditionalType is ConditionalType.Like or ConditionalType.LikeLeft
                    or ConditionalType.LikeRight or ConditionalType.NoLike
                && !string.IsNullOrWhiteSpace(x.FiledValue)
                && (x.IsKeyword
                    || (string.IsNullOrWhiteSpace(x.TableAs)
                        && keywordFields.Contains(x.FiledName?.Trim(), StringComparer.OrdinalIgnoreCase))));
            var keyword = keywordParam?.FiledValue?.Trim();
            if (keywordParam is not null)
            {
                filters.Remove(keywordParam);
            }

            // 平台演示接口：显式摘掉全局租户过滤器，免得结果随当前登录身份变化（只读、只给平台菜单用）
            var query = DbScope.ForPlatform(Db.Queryable<SysUser>())
                .LeftJoin<SysTenant>((u, t) => u.TenantId == t.Code && t.IsDeleted == false)
                .LeftJoin<SysOrg>((u, t, o) => u.OrgId == o.Id && o.IsDeleted == false)
                .Where((u, t, o) => u.IsDeleted == false)
                .WhereIF(!string.IsNullOrEmpty(keyword), (u, t, o) =>
                    u.UserCode!.Contains(keyword!) ||
                    u.UserName!.Contains(keyword!) ||
                    t.Name!.Contains(keyword!) ||
                    o.Name!.Contains(keyword!))
                // 其余条件（状态、昵称、租户名、组织名、创建时间…）与排序都交给通用管线：
                // 两表/三表 Where 重载会从上面这几行 Join 里自动读别名（u/t/o）与实体，
                // 不用再手写 JoinQueryOptions；校验别名白名单、按列真实类型转换参数、
                // 默认 u.id 倒序也都在 ApplySearchConditions 里。
                .Where(data);

            RefAsync<int> total = 0;
            var rows = await query
                .Select((u, t, o) => new UiJoinDemoRowDto
                {
                    Id = u.Id,
                    UserCode = u.UserCode,
                    UserName = u.UserName,
                    NickName = u.NickName,
                    TenantId = u.TenantId,
                    // 这两个是联表字段：数据来自 SYS_TENANT / SYS_ORG，而不是 SYS_USER
                    TenantName = t.Name,
                    OrgName = o.Name,
                    Status = u.Status,
                    CreatedTime = u.CreatedTime
                })
                .ToPageListAsync(pageIndex, pageSize, total);

            return new PagedRes<UiJoinDemoRowDto>
            {
                PageIndex = pageIndex,
                PageSize = pageSize,
                TotalCount = total,
                Datas = rows
            };
        }
    }
}
