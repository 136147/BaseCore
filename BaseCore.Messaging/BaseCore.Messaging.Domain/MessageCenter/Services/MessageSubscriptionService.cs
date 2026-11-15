// MessageSubscriptionService.cs：消息订阅：订阅规则、渠道位掩码、订阅目标（用户/组织/角色），以及按用户查看的视图模型。
// 自 MessageCenterServices.cs 拆出（原 2,598 行单文件）：一个文件只放一类职责，改模板逻辑时不必在两千多行里翻。

using BaseCore;
using BaseCore.DBCore.ViewModel;
using Mapster;
using System.Text.Json;

namespace BaseCore.Messaging.Domain;

/// <summary>消息订阅服务。</summary>
public interface IMessageSubscriptionService
{
    /// <summary>分页查询（平台管理员可按租户编码查全部租户）。</summary>
    Task<PagedRes<SysMessageSubscriptionOutDto>> ListAsync(SysMessageSubscriptionSearchDto search);

    /// <summary>新增。</summary>
    Task AddAsync(SysMessageSubscriptionSaveDto input);

    /// <summary>批量新增：一次给多个用户/角色订阅同一个模板，返回实际新增条数（已存在的跳过）。</summary>
    Task<int> AddsAsync(MessageSubscriptionBatchAddDto input);

    /// <summary>批量修改：原订阅人留在列表里就地改，新增的人各建一条、被移除的人软删，返回新增条数。</summary>
    Task<int> UpdsAsync(MessageSubscriptionBatchUpdDto input);

    /// <summary>修改。</summary>
    Task UpdAsync(SysMessageSubscriptionSaveDto input);

    /// <summary>删除（软删）。</summary>
    Task DelAsync(List<decimal> ids);

    /// <summary>按用户列出订阅（查看某个用户订阅了哪些主题/渠道）。</summary>
    Task<List<SysMessageSubscriptionOutDto>> ListByUserAsync(decimal userId);

    /// <summary>用户列表（带订阅数量），平台/租户管理员改订阅时挑用户用。</summary>
    Task<PagedRes<SysMessageSubscriberViewDto>> ListSubscribersAsync(SysMessageSubscriberViewSearchDto search);

    /// <summary>后端枚举出的渠道类型（界面按它动态生成「每渠道一列开关」）。</summary>
    List<MessageChannelTypeDto> ChannelTypes();

    /// <summary>可订阅的按钮动作（来自菜单按钮权限码，参照角色授权）。</summary>
    Task<List<MessageActionOptionDto>> ListActionsAsync();

    /// <summary>模板下拉（只列启用中的模板）。</summary>
    Task<List<MessageTemplateOptionDto>> TemplateOptionsAsync(string? keyword);

    /// <summary>订阅主体下拉（用户或角色，可搜索）。</summary>
    Task<List<MessageSubscriberOptionDto>> SubscriberOptionsAsync(MessageSubscriberOptionRequest request);

    /// <summary>网格里的渠道开关：单渠道开/关，直接改 ChannelMask。</summary>
    Task<bool> ToggleChannelAsync(MessageSubscriptionChannelRequest request);
}

/// <summary>消息订阅服务实现。</summary>
public sealed class MessageSubscriptionService(ISqlSugarClient db) : IMessageSubscriptionService
{
    private readonly ISqlSugarClient _db = db;

    /// <inheritdoc />
    public async Task<PagedRes<SysMessageSubscriptionOutDto>> ListAsync(SysMessageSubscriptionSearchDto search)
    {
        search ??= new SysMessageSubscriptionSearchDto();
        var pageIndex = search.PageIndex <= 0 ? 1 : search.PageIndex;
        var pageSize = search.PageSize is <= 0 or > 200 ? 20 : search.PageSize;

        // 平台身份下全局租户过滤器不生效：默认看「所有租户 + 平台」的订阅（菜单文案就是这么写的），
        // 并允许按租户编码筛；租户身份只走全局过滤器（= 本租户）。
        // 派发时只按 x.TenantId == tenantId 取，平台通知落在 PLATFORM 上。
        var query = !string.IsNullOrWhiteSpace(search.TenantCode)
            ? DbScope.AllScopes(_db.Queryable<SysMessageSubscription>()).Where(x => x.TenantId == search.TenantCode)
            : HttpContextHelper.IsPlatformUser
                ? DbScope.ForPlatform(_db.Queryable<SysMessageSubscription>())
                : _db.Queryable<SysMessageSubscription>();

        // 主子表：列表只列「订阅配置」主表行（SubscriberId=0，一个模板一行），订阅人在子表里。
        query = query.Where(x => x.SubscriberId == 0);

        // 订阅页的模糊框按「动作码 / 备注」多列命中，先摘出来自己拼 OR
        var keyword = TakeKeyword(search)
                      ?? (string.IsNullOrWhiteSpace(search.Keyword) ? null : search.Keyword.Trim());
        if (!string.IsNullOrWhiteSpace(keyword))
        {
            query = query.Where(x => (x.ActionCode != null && x.ActionCode.Contains(keyword))
                                     || (x.Remark != null && x.Remark.Contains(keyword)));
        }

        // 派生列（订阅人 / 消息模板）不是实体列，标准管线拿到会 400「不支持的查询字段」。
        // 这里把它们摘出来翻译成子查询：名字命中 → id 列表 → 主表的 id 列 IN (...)。
        var subscriberKeyword = TakeField(search, "subscriberName");
        if (subscriberKeyword is not null)
        {
            // 平台身份：平台用户（TenantId 为 PLATFORM 或空串）+ PLAT_ROLE；租户身份：本租户用户 + SYS_ROLE。
            // 两张角色表不能混：平台行的 SubscriberId 指向 PLAT_ROLE.Id，租户行指向 SYS_ROLE.Id。
            // 注意：身份分支必须在表达式树外面拼（写进 Where 的 lambda 会被 SqlSugar 当成 SqlFunc.IIF 报错）。
            var isPlatform = HttpContextHelper.IsPlatformUser;
            var scopeTenantId = HttpContextHelper.TenantId;
            var userQuery = _db.Queryable<SysUser>()
                .ForPlatform()
                .Where(x => !x.IsDeleted);
            userQuery = isPlatform
                ? userQuery.Where(x => x.TenantId == BrandingScope.PlatformTenantCode || x.TenantId == null || x.TenantId == "")
                : userQuery.Where(x => x.TenantId == scopeTenantId);
            var userIds = await userQuery
                .Where(x => (x.UserName != null && x.UserName.Contains(subscriberKeyword))
                            || (x.NickName != null && x.NickName.Contains(subscriberKeyword)))
                .Select(x => x.Id)
                .ToListAsync();
            var roleIds = isPlatform
                ? await _db.Queryable<PlatRole>()
                    .ForPlatform()
                    .Where(x => !x.IsDeleted)
                    .Where(x => (x.Name != null && x.Name.Contains(subscriberKeyword))
                                || (x.Code != null && x.Code.Contains(subscriberKeyword)))
                    .Select(x => x.Id)
                    .ToListAsync()
                : await _db.Queryable<SysRole>()
                    .Where(x => !x.IsDeleted)
                    .Where(x => x.Name != null && x.Name.Contains(subscriberKeyword))
                    .Select(x => x.Id)
                    .ToListAsync();

            var subscriberIds = userIds.Concat(roleIds).Distinct().ToList();
            if (subscriberIds.Count == 0)
            {
                return EmptyPage(pageIndex, pageSize);
            }

            var matchedMstIds = await _db.Queryable<SysMessageSubscriptionTarget>()
                .Where(x => !x.IsDeleted && subscriberIds.Contains(x.SubscriberId))
                .Select(x => x.MstId)
                .ToListAsync();
            if (matchedMstIds.Count == 0)
            {
                return EmptyPage(pageIndex, pageSize);
            }

            query = query.Where(x => matchedMstIds.Contains(x.Id));
        }

        var templateKeyword = TakeField(search, "templateName");
        if (templateKeyword is not null)
        {
            var templateIds = await _db.Queryable<SysMessageTemplate>()
                .Where(x => !x.IsDeleted)
                .Where(x => (x.Name != null && x.Name.Contains(templateKeyword))
                            || (x.Code != null && x.Code.Contains(templateKeyword)))
                .Select(x => x.Id)
                .ToListAsync();
            if (templateIds.Count == 0)
            {
                return EmptyPage(pageIndex, pageSize);
            }

            query = query.Where(x => templateIds.Contains(x.TemplateId));
        }

        // 订阅人/角色的筛选在子表上：先按条件找出命中的主表 ID，再回到主表过滤。
        if (search.SubscriberType is not null || search.SubscriberId is not null)
        {
            var targetMstIds = await _db.Queryable<SysMessageSubscriptionTarget>()
                .Where(x => !x.IsDeleted)
                .WhereIF(search.SubscriberType is not null, x => x.SubscriberType == search.SubscriberType!.Value)
                .WhereIF(search.SubscriberId is not null, x => x.SubscriberId == search.SubscriberId!.Value)
                .Select(x => x.MstId)
                .ToListAsync();
            if (targetMstIds.Count == 0)
            {
                return EmptyPage(pageIndex, pageSize);
            }

            query = query.Where(x => targetMstIds.Contains(x.Id));
        }

        RefAsync<int> total = 0;
        var rows = await query
            // 表头查询行/排序走标准动态条件管线（列必须是实体真实可写列）
            .Where(search)
            .ToPageListAsync(pageIndex, pageSize, total);

        var result = rows.Adapt<List<SysMessageSubscriptionOutDto>>();
        await FillSubscriberAsync(result);
        var tenantNames = await MessageTenantScope.NamesAsync(_db, result.Select(x => x.TenantId));
        foreach (var item in result)
        {
            item.TenantName = tenantNames.Label(item.TenantId);
        }

        return new PagedRes<SysMessageSubscriptionOutDto>
        {
            PageIndex = pageIndex,
            PageSize = pageSize,
            TotalCount = total,
            Datas = result
        };
    }

    /// <summary>
    /// 取出网格「快捷模糊框」发来的那条条件（<see cref="FiledParam.IsKeyword"/>）并从动态条件里摘掉：
    /// 模糊词要按页面自己的多列 OR 语义拼，交给标准管线只会变成单列 LIKE。
    /// </summary>
    private static string? TakeKeyword(BaseSearch search)
    {
        var filedParams = search.QueryParams?.FiledParams;
        if (filedParams is null || filedParams.Count == 0)
        {
            return null;
        }

        string? keyword = null;
        foreach (var item in filedParams.Where(x => x.IsKeyword).ToList())
        {
            keyword ??= item.FiledValue;
            filedParams.Remove(item);
        }

        return string.IsNullOrWhiteSpace(keyword) ? null : keyword.Trim();
    }

    /// <summary>
    /// 取出网格给某个「派生列」发的查询条件（如 subscriberName），并从动态条件里摘掉：
    /// 派生列不是实体列，交给标准管线会直接 400「不支持的查询字段」。
    /// </summary>
    private static string? TakeField(BaseSearch search, string filedName)
    {
        var filedParams = search.QueryParams?.FiledParams;
        if (filedParams is null || filedParams.Count == 0)
        {
            return null;
        }

        string? value = null;
        foreach (var item in filedParams
                     .Where(x => !x.IsKeyword && string.Equals(x.FiledName, filedName, StringComparison.OrdinalIgnoreCase))
                     .ToList())
        {
            if (string.IsNullOrWhiteSpace(value))
            {
                value = item.FiledValue;
            }

            filedParams.Remove(item);
        }

        return string.IsNullOrWhiteSpace(value) ? null : value.Trim();
    }

    /// <summary>子查询一个都没命中时的空页（省掉一次必然为空的 count+select）</summary>
    private static PagedRes<SysMessageSubscriptionOutDto> EmptyPage(int pageIndex, int pageSize) => new()
    {
        PageIndex = pageIndex,
        PageSize = pageSize,
        TotalCount = 0,
        Datas = []
    };

    /// <summary>
    /// 写侧租户：只认当前登录身份（租户用户 → 本租户；平台管理员 → PLATFORM；平台「基础数据」切换身份 → 模板租户）。
    /// 请求体里的 TenantId 一律不认 —— 它来自客户端，等于让人自己挑一个租户编码写进别人家里。
    /// </summary>
    private static string ScopeTenantForWrite()
    {
        var tenantId = NormalizeScopeTenant(HttpContextHelper.DataTenantId);
        if (string.IsNullOrWhiteSpace(tenantId))
        {
            // 无登录态的调用（后台任务等）没有明确的归属租户，写订阅必须有人负责，拒绝而不是落一条无主行。
            throw new InvalidOperationException("无法确定订阅归属的租户，请在登录态下操作。");
        }

        return tenantId;
    }

    /// <summary>租户编码归一：空白一律当「没有租户」（平台行历史上既有 null 也有 ""）。</summary>
    private static string? NormalizeScopeTenant(string? tenantId)
        => string.IsNullOrWhiteSpace(tenantId) ? null : tenantId.Trim();

    /// <summary>两个租户编码是不是同一个归属（null 与 "" 视为同一个「无租户」）。</summary>
    private static bool SameScope(string? left, string? right)
        => string.Equals(NormalizeScopeTenant(left), NormalizeScopeTenant(right), StringComparison.OrdinalIgnoreCase);

    /// <summary>写侧租户归属校验：要操作的主表行必须属于当前请求的租户。</summary>
    private static void EnsureOwnedScope(SysMessageSubscription master) => EnsureOwnedScope(master.TenantId);

    /// <summary>
    /// 写侧租户归属校验（按租户编码）。
    /// 平台身份与后台任务下全局租户过滤器不生效，只按 Id 取行的写操作必须自己补这一道。
    /// </summary>
    private static void EnsureOwnedScope(string? ownerTenantId)
    {
        if (!SameScope(ownerTenantId, ScopeTenantForWrite()))
        {
            throw new InvalidOperationException("无权操作其它租户的订阅！");
        }
    }

    /// <summary>
    /// 订阅人必须属于订阅所在租户。跨租户的订阅人能写进子表，但分发时会被
    /// MessageDispatchService 的 `SysUser.TenantId == tenantId` 静默丢掉 —— 界面上显示「已订阅」，却永远收不到消息。
    /// </summary>
    private async Task EnsureSubscribersInScopeAsync(SysMessageSubscription master, int subscriberType, List<decimal> subscriberIds)
    {
        var ids = (subscriberIds ?? []).Where(x => x > 0).Distinct().ToList();
        if (ids.Count == 0)
        {
            return;
        }

        var scope = NormalizeScopeTenant(master.TenantId);
        var platformScope = scope is null || IsPlatformRow(scope);

        var validIds = subscriberType == (int)MessageSubscriberType.Role
            ? platformScope
                // 平台行的角色是 PLAT_ROLE，租户行是 SYS_ROLE —— 两张表不能混
                ? await _db.Queryable<PlatRole>()
                    .ForPlatform()
                    .Where(x => !x.IsDeleted && ids.Contains(x.Id))
                    .Select(x => x.Id)
                    .ToListAsync()
                : await _db.Queryable<SysRole>()
                    // 内置角色（管理员 / 访客）的 TenantId 是空串：它们是租户初始化时建的全局角色，租户内共用
                    .Where(x => !x.IsDeleted && ids.Contains(x.Id)
                                                 && (x.TenantId == scope || x.TenantId == null || x.TenantId == ""))
                    .Select(x => x.Id)
                    .ToListAsync()
            : platformScope
                // 平台用户的 SYS_USER.TenantId 可能是 PLATFORM，也可能是空串（「平台管理员」就是空）
                ? await _db.Queryable<SysUser>()
                    .ForPlatform()
                    .Where(x => !x.IsDeleted && ids.Contains(x.Id))
                    .Where(x => x.TenantId == BrandingScope.PlatformTenantCode || x.TenantId == null || x.TenantId == "")
                    .Select(x => x.Id)
                    .ToListAsync()
                : await _db.Queryable<SysUser>()
                    .Where(x => !x.IsDeleted && ids.Contains(x.Id) && x.TenantId == scope)
                    .Select(x => x.Id)
                    .ToListAsync();

        var invalidCount = ids.Except(validIds).Count();
        if (invalidCount > 0)
        {
            throw new InvalidOperationException($"选中的订阅人不属于本租户，无法订阅（{invalidCount} 个）。");
        }
    }

    /// <inheritdoc />
    public async Task AddAsync(SysMessageSubscriptionSaveDto input)
    {
        ArgumentNullException.ThrowIfNull(input);
        if (input.SubscriberId <= 0)
        {
            throw new InvalidOperationException("请选择订阅用户或角色。");
        }

        if (input.TemplateId <= 0)
        {
            throw new InvalidOperationException("请选择要订阅的消息模板（模板里已经绑定按钮动作与主题）。");
        }

        // 写侧租户只认当前登录身份（平台管理员 → PLATFORM，租户用户 → 本租户）。
        // 以前这里读的是 input.TenantId，等于让客户端自己挑一个租户编码把订阅写进别人家里；
        // SysMessageSubscriptionSaveDto 直接继承实体，TenantId 是能被请求体带进来的。
        var tenantId = ScopeTenantForWrite();
        var template = await ResolveTemplateAsync(input.TemplateId, tenantId)
                       ?? throw new InvalidOperationException("模板不存在或已删除。");

        var master = await EnsureMasterAsync(tenantId, template, input.ChannelMask, input.Remark, input.IsEnabled);
        var created = await AddTargetsAsync(master, input.SubscriberType, [input.SubscriberId]);
        if (created == 0)
        {
            throw new InvalidOperationException("该订阅者已订阅此模板，直接改渠道开关即可。");
        }
    }

    /// <inheritdoc />
    public async Task<int> AddsAsync(MessageSubscriptionBatchAddDto input)
    {
        ArgumentNullException.ThrowIfNull(input);
        var subscriberIds = (input.SubscriberIds ?? [])
            .Where(x => x > 0)
            .Distinct()
            .ToList();
        if (subscriberIds.Count == 0)
        {
            throw new InvalidOperationException("请选择订阅用户或角色。");
        }

        if (input.TemplateId <= 0)
        {
            throw new InvalidOperationException("请选择要订阅的消息模板（模板里已经绑定按钮动作与主题）。");
        }

        var tenantId = ScopeTenantForWrite();
        var template = await ResolveTemplateAsync(input.TemplateId, tenantId)
                       ?? throw new InvalidOperationException("模板不存在或已删除。");

        var master = await EnsureMasterAsync(tenantId, template, input.ChannelMask, input.Remark, input.IsEnabled);
        var created = await AddTargetsAsync(master, input.SubscriberType, subscriberIds);
        if (created == 0)
        {
            throw new InvalidOperationException("选中的订阅者都已订阅此模板，直接改渠道开关即可。");
        }

        return created;
    }

    /// <inheritdoc />
    public async Task<int> UpdsAsync(MessageSubscriptionBatchUpdDto input)
    {
        ArgumentNullException.ThrowIfNull(input);
        var subscriberIds = (input.SubscriberIds ?? [])
            .Where(x => x > 0)
            .Distinct()
            .ToList();
        if (subscriberIds.Count == 0)
        {
            throw new InvalidOperationException("请选择订阅用户或角色。");
        }

        if (input.TemplateId <= 0)
        {
            throw new InvalidOperationException("请选择要订阅的消息模板（模板里已经绑定按钮动作与主题）。");
        }

        var master = await _db.Queryable<SysMessageSubscription>()
                         .Where(x => x.Id == input.Id && !x.IsDeleted)
                         .FirstAsync()
                     ?? throw new InvalidOperationException("订阅不存在或已删除。");

        EnsureOwnedScope(master);

        var template = await ResolveTemplateAsync(input.TemplateId, master.TenantId)
                       ?? throw new InvalidOperationException("模板不存在或已删除。");

        ApplyMaster(master, template, input.ChannelMask, input.Remark, input.IsEnabled);
        await _db.Updateable(master).ExecuteCommandAsync();
        await ReplaceTargetsAsync(master, input.SubscriberType, subscriberIds);
        return subscriberIds.Count;
    }

    /// <inheritdoc />
    public async Task UpdAsync(SysMessageSubscriptionSaveDto input)
    {
        ArgumentNullException.ThrowIfNull(input);
        var master = await _db.Queryable<SysMessageSubscription>()
                         .Where(x => x.Id == input.Id && !x.IsDeleted)
                         .FirstAsync()
                     ?? throw new InvalidOperationException("订阅不存在或已删除。");

        EnsureOwnedScope(master);

        if (input.TemplateId <= 0)
        {
            throw new InvalidOperationException("请选择要订阅的消息模板（模板里已经绑定按钮动作与主题）。");
        }

        if (input.SubscriberId <= 0)
        {
            throw new InvalidOperationException("请选择订阅用户或角色。");
        }

        var template = await ResolveTemplateAsync(input.TemplateId, master.TenantId)
                       ?? throw new InvalidOperationException("模板不存在或已删除。");

        ApplyMaster(master, template, input.ChannelMask, input.Remark, input.IsEnabled);
        await _db.Updateable(master).ExecuteCommandAsync();
        await ReplaceTargetsAsync(master, input.SubscriberType, [input.SubscriberId]);
    }

    /// <summary>把模板信息与渠道/备注/启停写到主表（不落库）。</summary>
    private static void ApplyMaster(SysMessageSubscription master, SysMessageTemplate template, int channelMask, string? remark, bool isEnabled)
    {
        master.TemplateId = template.Id;
        master.ActionCode = template.ActionCode;
        master.ActionCodes = template.ActionCodes;
        // 渠道可以全不选：订阅保留（模板/订阅人不变），只是不再往任何渠道发送。
        master.ChannelMask = Math.Max(0, channelMask);
        master.Remark = remark;
        master.IsEnabled = isEnabled;
        master.UpdatedId = HttpContextHelper.UserId;
        master.UpdatedTime = DateTime.Now;
    }

    /// <summary>按（租户 + 模板）取主表；没有就新建一条（SubscriberId=0 表示这是订阅配置主行）。</summary>
    private async Task<SysMessageSubscription> EnsureMasterAsync(
        string? tenantId,
        SysMessageTemplate template,
        int channelMask,
        string? remark,
        bool isEnabled)
    {
        var master = await DbScope.ForPlatform(_db.Queryable<SysMessageSubscription>())
            .Where(x => !x.IsDeleted && x.SubscriberId == 0 && x.TemplateId == template.Id)
            .WhereIF(!string.IsNullOrWhiteSpace(tenantId), x => x.TenantId == tenantId)
            .WhereIF(string.IsNullOrWhiteSpace(tenantId), x => x.TenantId == null || x.TenantId == "")
            .FirstAsync();

        if (master is not null)
        {
            ApplyMaster(master, template, channelMask, remark, isEnabled);
            await _db.Updateable(master).ExecuteCommandAsync();
            return master;
        }

        master = new SysMessageSubscription
        {
            Id = YitIdHelper.NextId(),
            TenantId = tenantId,
            SubscriberType = 0,
            SubscriberId = 0,
            IsDeleted = false,
            CreatedId = HttpContextHelper.UserId,
            CreatedTime = DateTime.Now
        };
        ApplyMaster(master, template, channelMask, remark, isEnabled);
        await _db.Insertable(master).ExecuteCommandAsync();
        return master;
    }

    /// <summary>给主表追加订阅人（已存在的跳过），返回新增条数。</summary>
    private async Task<int> AddTargetsAsync(SysMessageSubscription master, int subscriberType, List<decimal> subscriberIds)
    {
        await EnsureSubscribersInScopeAsync(master, subscriberType, subscriberIds);

        var existing = await _db.Queryable<SysMessageSubscriptionTarget>()
            .Where(x => !x.IsDeleted && x.MstId == master.Id && x.SubscriberType == subscriberType)
            .Select(x => x.SubscriberId)
            .ToListAsync();

        var created = 0;
        foreach (var subscriberId in subscriberIds.Where(x => !existing.Contains(x)))
        {
            var target = new SysMessageSubscriptionTarget
            {
                Id = YitIdHelper.NextId(),
                MstId = master.Id,
                TenantId = master.TenantId,
                SubscriberType = subscriberType,
                SubscriberId = subscriberId,
                IsDeleted = false,
                CreatedId = HttpContextHelper.UserId,
                CreatedTime = DateTime.Now
            };
            await _db.Insertable(target).ExecuteCommandAsync();
            created++;
        }

        return created;
    }

    /// <summary>按目标订阅人增量同步（只软删移除的、只追新增的），避免每次保存都在垃圾站堆一批订阅人行。</summary>
    private async Task ReplaceTargetsAsync(SysMessageSubscription master, int subscriberType, List<decimal> subscriberIds)
    {
        var desired = subscriberIds.ToHashSet();
        var existing = await _db.Queryable<SysMessageSubscriptionTarget>()
            .Where(x => !x.IsDeleted && x.MstId == master.Id)
            .ToListAsync();

        var kept = new HashSet<decimal>();
        var removeIds = new List<decimal>();
        foreach (var row in existing)
        {
            // 同一订阅人重复出现（历史数据）只留一条；类型不同（用户↔角色）按移除处理
            if (row.SubscriberType == subscriberType && desired.Contains(row.SubscriberId) && kept.Add(row.SubscriberId))
            {
                continue;
            }

            removeIds.Add(row.Id);
        }

        if (removeIds.Count > 0)
        {
            var updatedId = HttpContextHelper.UserId;
            var updatedTime = DateTime.Now;
            await _db.Updateable<SysMessageSubscriptionTarget>()
                .SetColumns(it => new SysMessageSubscriptionTarget
                {
                    IsDeleted = true,
                    UpdatedId = updatedId,
                    UpdatedTime = updatedTime
                })
                .Where(it => removeIds.Contains(it.Id) && !it.IsDeleted)
                .ExecuteCommandAsync();
        }

        await AddTargetsAsync(master, subscriberType, subscriberIds);
    }

    /// <summary>
    /// 按 ID 取模板（含平台全局模板），用于把主题/动作从模板带到订阅上。
    /// 只允许「本租户私有模板 + 平台全局模板」：不加这层过滤，A 租户的订阅就能绑到 B 租户的私有模板，
    /// 消息正文/标题会用 B 的文案（收件人还是 A 的，属于模板内容跨租户）。
    /// </summary>
    private Task<SysMessageTemplate?> ResolveTemplateAsync(decimal templateId, string? scopeTenantId)
    {
        var scope = NormalizeScopeTenant(scopeTenantId);
        return DbScope.ForPlatform(_db.Queryable<SysMessageTemplate>())
            .Where(x => x.Id == templateId && !x.IsDeleted)
            .Where(x => x.TenantId == BrandingScope.PlatformTenantCode
                        || x.TenantId == null
                        || x.TenantId == ""
                        || x.TenantId == scope)
            .FirstAsync()!;
    }

    /// <summary>按模板 ID 批量取模板，列表填充模板编码/名称用。</summary>
    private async Task<Dictionary<decimal, SysMessageTemplate>> LoadTemplatesAsync(IEnumerable<decimal> templateIds)
    {
        var ids = templateIds.Where(x => x > 0).Distinct().ToList();
        if (ids.Count == 0)
        {
            return [];
        }

        var rows = await DbScope.ForPlatform(_db.Queryable<SysMessageTemplate>())
            .Where(x => ids.Contains(x.Id))
            .ToListAsync();
        return rows.ToDictionary(x => x.Id);
    }

    /// <inheritdoc />
    public async Task DelAsync(List<decimal> ids)
    {
        if (ids is null || ids.Count == 0)
        {
            return;
        }

        // 先按主键把归属租户取出来校验，再删：平台身份/后台任务里全局租户过滤器是不生效的，
        // 只写 `ids.Contains(Id)` 等于「知道主键就能删掉任何租户的订阅」。
        var owners = await DbScope.ForPlatform(_db.Queryable<SysMessageSubscription>())
            .Where(x => ids.Contains(x.Id))
            .Select(x => new { x.Id, x.TenantId })
            .ToListAsync();
        if (owners.Count == 0)
        {
            return;
        }

        foreach (var owner in owners)
        {
            EnsureOwnedScope(owner.TenantId);
        }

        var ownedIds = owners.Select(x => x.Id).ToList();

        // 主表与子表一起软删：只删主表会留下孤儿订阅人，重建成同模板时名字还会串。
        await _db.Updateable<SysMessageSubscriptionTarget>()
            .SetColumns(it => new SysMessageSubscriptionTarget { IsDeleted = true, UpdatedId = HttpContextHelper.UserId, UpdatedTime = DateTime.Now })
            .Where(it => ownedIds.Contains(it.MstId))
            .ExecuteCommandAsync();

        await _db.Updateable<SysMessageSubscription>()
            .SetColumns(it => new SysMessageSubscription { IsDeleted = true, UpdatedId = HttpContextHelper.UserId, UpdatedTime = DateTime.Now })
            .Where(it => ownedIds.Contains(it.Id))
            .ExecuteCommandAsync();
    }

    /// <inheritdoc />
    public async Task<List<SysMessageSubscriptionOutDto>> ListByUserAsync(decimal userId)
    {
        var masterIds = await _db.Queryable<SysMessageSubscriptionTarget>()
            .Where(x => !x.IsDeleted && x.SubscriberType == (int)MessageSubscriberType.User && x.SubscriberId == userId)
            .Select(x => x.MstId)
            .ToListAsync();
        if (masterIds.Count == 0)
        {
            return [];
        }

        var rows = await _db.Queryable<SysMessageSubscription>()
            .Where(x => !x.IsDeleted && masterIds.Contains(x.Id))
            .OrderBy(x => x.TemplateId)
            .ToListAsync();
        var result = rows.Adapt<List<SysMessageSubscriptionOutDto>>();
        await FillSubscriberAsync(result);
        return result;
    }

    /// <inheritdoc />
    public async Task<PagedRes<SysMessageSubscriberViewDto>> ListSubscribersAsync(SysMessageSubscriberViewSearchDto search)
    {
        search ??= new SysMessageSubscriberViewSearchDto();
        var pageIndex = search.PageIndex <= 0 ? 1 : search.PageIndex;
        var pageSize = search.PageSize is <= 0 or > 200 ? 20 : search.PageSize;

        var query = string.IsNullOrWhiteSpace(search.TenantCode)
            ? _db.Queryable<SysUser>()
            : DbScope.AllScopes(_db.Queryable<SysUser>()).Where(x => x.TenantId == search.TenantCode);

        RefAsync<int> total = 0;
        var users = await query
            .WhereIF(!string.IsNullOrWhiteSpace(search.Keyword), x => x.UserName!.Contains(search.Keyword!) || x.NickName!.Contains(search.Keyword!) || x.Phone!.Contains(search.Keyword!))
            .OrderByDescending(x => x.CreatedTime)
            .ToPageListAsync(pageIndex, pageSize, total);

        var userIds = users.Select(x => x.Id).ToList();
        var counts = userIds.Count == 0
            ? []
            : await _db.Queryable<SysMessageSubscription>()
                .Where(x => userIds.Contains(x.SubscriberId) && x.SubscriberType == (int)MessageSubscriberType.User)
                .GroupBy(x => x.SubscriberId)
                .Select(x => new { x.SubscriberId, Count = SqlFunc.AggregateCount(x.Id) })
                .ToListAsync();

        var countMap = counts.ToDictionary(x => x.SubscriberId, x => x.Count);
        return new PagedRes<SysMessageSubscriberViewDto>
        {
            PageIndex = pageIndex,
            PageSize = pageSize,
            TotalCount = total,
            Datas = users.Select(u => new SysMessageSubscriberViewDto
            {
                UserId = u.Id,
                UserName = u.UserName,
                NickName = u.NickName,
                Email = u.Email,
                Phone = u.Phone,
                TenantId = u.TenantId,
                SubscriptionCount = countMap.TryGetValue(u.Id, out var c) ? c : 0
            }).ToList()
        };
    }

    /// <summary>
    /// 回填主表列表的派生列：订阅人摘要/数量（子表）、渠道文案、模板编码名称、按钮动作显示名。
    /// 订阅人名称一律「用户编号 · 昵称」或角色名，ID 只用于落库，不给人看。
    /// </summary>
    private async Task FillSubscriberAsync(List<SysMessageSubscriptionOutDto> rows)
    {
        if (rows.Count == 0)
        {
            return;
        }

        var masterIds = rows.Select(x => x.Id).Distinct().ToList();
        var targets = await _db.Queryable<SysMessageSubscriptionTarget>()
            .Where(x => !x.IsDeleted && masterIds.Contains(x.MstId))
            .ToListAsync();
        var targetMap = targets.GroupBy(x => x.MstId).ToDictionary(x => x.Key, x => x.ToList());

        var userIds = targets.Where(x => x.SubscriberType == (int)MessageSubscriberType.User)
            .Select(x => x.SubscriberId).Distinct().ToList();
        // 角色分两张表：平台行的 SubscriberId 是 PLAT_ROLE.Id，租户行是 SYS_ROLE.Id。
        // 不分成两组，同名角色会把平台行显示成租户角色（或反过来）。
        var platformRoleIds = targets
            .Where(x => x.SubscriberType == (int)MessageSubscriberType.Role && IsPlatformRow(x.TenantId))
            .Select(x => x.SubscriberId).Distinct().ToList();
        var tenantRoleIds = targets
            .Where(x => x.SubscriberType == (int)MessageSubscriberType.Role && !IsPlatformRow(x.TenantId))
            .Select(x => x.SubscriberId).Distinct().ToList();

        var users = userIds.Count == 0
            ? []
            : await _db.Queryable<SysUser>().ForPlatform().Where(x => userIds.Contains(x.Id)).ToListAsync();
        var userMap = users.ToDictionary(x => x.Id);

        var roleMap = new Dictionary<decimal, (string? Name, string? Code)>();
        if (tenantRoleIds.Count > 0)
        {
            var tenantRoles = await _db.Queryable<SysRole>().ForPlatform().Where(x => tenantRoleIds.Contains(x.Id)).ToListAsync();
            foreach (var role in tenantRoles)
            {
                // 租户角色表没有编码列，编号留空，界面只显示角色名
                roleMap[role.Id] = (role.Name, null);
            }
        }

        if (platformRoleIds.Count > 0)
        {
            var platformRoles = await _db.Queryable<PlatRole>().ForPlatform().Where(x => platformRoleIds.Contains(x.Id)).ToListAsync();
            foreach (var role in platformRoles)
            {
                roleMap[role.Id] = (string.IsNullOrWhiteSpace(role.Name) ? role.Code : role.Name, role.Code);
            }
        }

        var templateMap = await LoadTemplatesAsync(rows.Select(x => x.TemplateId));
        var actionNames = await LoadActionNamesAsync(rows.SelectMany(x => MessageActionCodes.Split(x.ActionCode, x.ActionCodes)));

        foreach (var row in rows)
        {
            targetMap.TryGetValue(row.Id, out var rowTargets);
            rowTargets ??= [];

            // 订阅人摘要：细分到「类型 · 名称」，超过 3 个折叠成「等 N 个」。
            var displays = rowTargets.Select(target =>
            {
                if (target.SubscriberType == (int)MessageSubscriberType.User && userMap.TryGetValue(target.SubscriberId, out var user))
                {
                    var name = string.IsNullOrWhiteSpace(user.NickName) ? user.UserName : user.NickName;
                    return string.IsNullOrWhiteSpace(user.UserCode) ? name : $"{user.UserCode} · {name}";
                }

                if (roleMap.TryGetValue(target.SubscriberId, out var role))
                {
                    return string.IsNullOrWhiteSpace(role.Code) ? role.Name ?? "角色" : $"{role.Code} · {role.Name}";
                }

                return null;
            }).Where(x => !string.IsNullOrWhiteSpace(x)).Select(x => x!).ToList();

            row.SubscriberCount = rowTargets.Count;
            row.SubscriberSummary = SummarizeNames(displays);
            row.SubscriberName = displays.FirstOrDefault();
            row.SubscriberCode = rowTargets.FirstOrDefault()?.SubscriberId.ToString();
            row.SubscriberTypeText = rowTargets.Count == 0
                ? null
                : rowTargets.All(x => x.SubscriberType == (int)MessageSubscriberType.User) ? "用户" : "角色";

            // 迁移前的旧行（SubscriberId != 0）如果还在（DBInit 没跑），兜底按旧逻辑显示，避免整列空白。
            if (rowTargets.Count == 0 && row.SubscriberId != 0)
            {
                if (row.SubscriberType == (int)MessageSubscriberType.User && userMap.TryGetValue(row.SubscriberId, out var user))
                {
                    row.SubscriberName = string.IsNullOrWhiteSpace(user.NickName) ? user.UserName : user.NickName;
                    row.SubscriberCode = user.UserCode;
                    row.SubscriberTypeText = "用户";
                }
                else if (roleMap.TryGetValue(row.SubscriberId, out var role))
                {
                    row.SubscriberName = role.Name;
                    row.SubscriberCode = role.Code;
                    row.SubscriberTypeText = "角色";
                }

                row.SubscriberCount = 1;
                row.SubscriberSummary = row.SubscriberName;
            }

            row.ChannelText = MessageChannelNames.Text(row.ChannelMask);
            row.ChannelInternal = MessageChannelMask.Has(row.ChannelMask, MessageChannelType.Internal);
            row.ChannelWeCom = MessageChannelMask.Has(row.ChannelMask, MessageChannelType.WeCom);
            row.ChannelFeishu = MessageChannelMask.Has(row.ChannelMask, MessageChannelType.Feishu);
            row.ChannelDingTalk = MessageChannelMask.Has(row.ChannelMask, MessageChannelType.DingTalk);
            row.ChannelSms = MessageChannelMask.Has(row.ChannelMask, MessageChannelType.Sms);
            row.ChannelEmail = MessageChannelMask.Has(row.ChannelMask, MessageChannelType.Email);

            if (row.TemplateId > 0 && templateMap.TryGetValue(row.TemplateId, out var template))
            {
                row.TemplateCode = template.Code;
                row.TemplateName = template.Name;
                // 老订阅没存动作时按模板回填（单值 + 多值都补），展示才不会空
                row.ActionCode ??= template.ActionCode;
                row.ActionCodes ??= template.ActionCodes;
            }

            // 一个模板可绑多个动作：显示名顿号拼接（找不到就用权限码本身）
            var rowCodes = MessageActionCodes.Split(row.ActionCode, row.ActionCodes);
            row.ActionName = MessageActionNames.ComposeNames(rowCodes, actionNames);
        }
    }

    /// <summary>订阅人摘要：最多列 3 个，更多时折叠成「等 N 个」。</summary>
    private static string? SummarizeNames(List<string> names)
    {
        if (names.Count == 0)
        {
            return null;
        }

        return names.Count <= 3
            ? string.Join("、", names)
            : $"{string.Join("、", names.Take(3))} 等 {names.Count} 个";
    }

    /// <summary>这一行订阅是不是平台自己的：平台行的角色来自 PLAT_ROLE，租户行的来自 SYS_ROLE。</summary>
    private static bool IsPlatformRow(string? tenantId)
        => string.Equals(tenantId, BrandingScope.PlatformTenantCode, StringComparison.OrdinalIgnoreCase);

    /// <summary>动作编码 → 「菜单名 · 按钮名」；菜单里找不到就用权限码本身。</summary>
    private async Task<Dictionary<string, string>> LoadActionNamesAsync(IEnumerable<string?> actionCodes)
    {
        var codes = actionCodes.Where(x => !string.IsNullOrWhiteSpace(x)).Select(x => x!).Distinct().ToList();
        if (codes.Count == 0)
        {
            return [];
        }

        var sysMenus = await DbScope.ForPlatform(_db.Queryable<SysMenu>())
            .Where(x => x.PermissionCode != null && codes.Contains(x.PermissionCode))
            .ToListAsync();
        var platMenus = await DbScope.ForPlatform(_db.Queryable<PlatMenu>())
            .Where(x => x.PermissionCode != null && codes.Contains(x.PermissionCode))
            .ToListAsync();

        var parentNames = await LoadMenuNamesAsync(sysMenus.Select(x => x.MstId).Concat(platMenus.Select(x => x.MstId)));
        var result = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var menu in sysMenus)
        {
            result[menu.PermissionCode!] = ComposeActionName(menu.Name, menu.MstId, parentNames);
        }

        foreach (var menu in platMenus)
        {
            result[menu.PermissionCode!] = ComposeActionName(menu.Name, menu.MstId, parentNames);
        }

        return result;
    }

    private async Task<Dictionary<decimal, string>> LoadMenuNamesAsync(IEnumerable<decimal> menuIds)
    {
        var ids = menuIds.Where(x => x > 0).Distinct().ToList();
        if (ids.Count == 0)
        {
            return [];
        }

        var sys = await DbScope.ForPlatform(_db.Queryable<SysMenu>()).Where(x => ids.Contains(x.Id)).ToListAsync();
        var plat = await DbScope.ForPlatform(_db.Queryable<PlatMenu>()).Where(x => ids.Contains(x.Id)).ToListAsync();
        var map = new Dictionary<decimal, string>();
        foreach (var item in sys)
        {
            map[item.Id] = item.Name ?? string.Empty;
        }

        foreach (var item in plat)
        {
            map[item.Id] = item.Name ?? string.Empty;
        }

        return map;
    }

    private static string ComposeActionName(string? buttonName, decimal parentId, Dictionary<decimal, string> parentNames)
        => parentNames.TryGetValue(parentId, out var parent) && !string.IsNullOrWhiteSpace(parent)
            ? parent + " · " + buttonName
            : buttonName ?? string.Empty;

    /// <inheritdoc />
    public List<MessageChannelTypeDto> ChannelTypes()
    {
        // 渠道由后端枚举下发：以后加渠道只改 MessageChannelType，界面自动多一列开关。
        return Enum.GetValues<MessageChannelType>()
            .Select(x => new MessageChannelTypeDto
            {
                Channel = (int)x,
                Name = MessageChannelNames.Of((int)x),
                Bit = MessageChannelMask.Of(x)
            })
            .OrderBy(x => x.Channel)
            .ToList();
    }

    /// <inheritdoc />
    public async Task<List<MessageActionOptionDto>> ListActionsAsync()
    {
        // 参照角色授权：候选动作 = 当前身份可见菜单里的按钮权限码（平台用户还能选平台菜单按钮）。
        return await MessageActionNames.LoadOptionsAsync(_db);
    }

    /// <inheritdoc />
    public async Task<List<MessageTemplateOptionDto>> TemplateOptionsAsync(string? keyword)
    {
        // 订阅能绑的模板 = 本租户私有模板 + 平台全局模板，和 ResolveTemplateAsync 的判定保持一致：
        // 下拉里列出别的租户的私有模板，用户选了保存时才报「模板不存在」，属于白等一场。
        var scope = NormalizeScopeTenant(HttpContextHelper.DataTenantId);
        var query = DbScope.ForPlatform(_db.Queryable<SysMessageTemplate>())
            .Where(x => !x.IsDeleted && x.IsEnabled)
            .Where(x => x.TenantId == BrandingScope.PlatformTenantCode
                        || x.TenantId == null
                        || x.TenantId == ""
                        || x.TenantId == scope);
        if (!string.IsNullOrWhiteSpace(keyword))
        {
            var kw = keyword.Trim();
            query = query.Where(x => x.Code!.Contains(kw) || x.Name!.Contains(kw)
                                                      || (x.ActionCode != null && x.ActionCode.Contains(kw))
                                                      || (x.ActionCodes != null && x.ActionCodes.Contains(kw)));
        }

        var rows = await query.OrderBy(x => x.Name).ToListAsync();
        var actionNames = await MessageActionNames.LoadAsync(_db, rows.SelectMany(x => MessageActionCodes.Split(x.ActionCode, x.ActionCodes)));
        return rows.Select(x =>
        {
            var codes = MessageActionCodes.Split(x.ActionCode, x.ActionCodes);
            return new MessageTemplateOptionDto
            {
                Id = x.Id,
                Code = x.Code ?? string.Empty,
                Name = x.Name ?? string.Empty,
                ActionCode = codes.FirstOrDefault(),
                ActionName = MessageActionNames.ComposeNames(codes, actionNames)
            };
        }).ToList();
    }

    /// <inheritdoc />
    public async Task<List<MessageSubscriberOptionDto>> SubscriberOptionsAsync(MessageSubscriberOptionRequest request)
    {
        request ??= new MessageSubscriberOptionRequest();
        var kw = string.IsNullOrWhiteSpace(request.Keyword) ? null : request.Keyword.Trim();

        // 平台角色与租户角色是**两张表**：平台是 PLAT_ROLE（超级管理员 / 审计员 / 运营人员），
        // 租户是 SYS_ROLE（每家租户各有一条「租户管理员」）。
        // 平台身份下全局租户过滤器不生效，拿 SYS_ROLE 跨租户查就会把「所有租户的租户管理员」一起列出来
        // ——它们是租户角色，不属于平台，平台订阅里根本不该出现。
        if (HttpContextHelper.IsPlatformUser)
        {
            if (request.SubscriberType == (int)MessageSubscriberType.Role)
            {
                var platRoles = await _db.Queryable<PlatRole>()
                    .ForPlatform()
                    .Where(x => !x.IsDeleted && x.IsEnabled)
                    .WhereIF(kw is not null, x => (x.Name != null && x.Name.Contains(kw!)) || (x.Code != null && x.Code.Contains(kw!)))
                    .OrderBy(x => x.Name)
                    .Take(200)
                    .ToListAsync();
                return platRoles.Select(x => new MessageSubscriberOptionDto
                {
                    Id = x.Id,
                    Name = string.IsNullOrWhiteSpace(x.Name) ? (x.Code ?? x.Id.ToString()) : x.Name!,
                    Code = x.Code
                }).ToList();
            }

            // 平台用户的 SYS_USER.TenantId 可能是 "PLATFORM"，也可能是空串（「平台管理员」就是空），
            // 只按 PLATFORM 等值查会漏人（MessageDispatchService 里也是按这三者一起认的）。
            var platUsers = await _db.Queryable<SysUser>()
                .ForPlatform()
                .Where(x => !x.IsDeleted && x.IsEnabled)
                .Where(x => x.TenantId == BrandingScope.PlatformTenantCode || x.TenantId == null || x.TenantId == "")
                .WhereIF(kw is not null, x => x.UserName!.Contains(kw!) || x.NickName!.Contains(kw!))
                .OrderBy(x => x.UserName)
                .Take(200)
                .ToListAsync();
            return platUsers.Select(x => new MessageSubscriberOptionDto
            {
                Id = x.Id,
                Name = string.IsNullOrWhiteSpace(x.NickName) ? (x.UserName ?? x.Id.ToString()) : x.NickName!,
                Code = x.UserCode
            }).ToList();
        }

        // 租户身份：只看本租户的角色/用户（全局租户过滤器本来就在，这里再写成等值条件闭环）。
        var tenantId = HttpContextHelper.TenantId;
        var scoped = !string.IsNullOrWhiteSpace(tenantId);

        if (request.SubscriberType == (int)MessageSubscriberType.Role)
        {
            var roles = await _db.Queryable<SysRole>()
                .Where(x => !x.IsDeleted && x.IsEnabled)
                // 内置角色（管理员 / 访客）的 TenantId 是空串：它们是租户初始化时建的全局角色，
                // 只按等值 TenantId 查会把它们漏掉，界面上就只剩「租户管理员」一条。
                .WhereIF(scoped, x => x.TenantId == tenantId || x.TenantId == null || x.TenantId == "")
                .WhereIF(kw is not null, x => x.Name != null && x.Name.Contains(kw!))
                .OrderBy(x => x.Name)
                .Take(200)
                .ToListAsync();
            return roles.Select(x => new MessageSubscriberOptionDto { Id = x.Id, Name = x.Name ?? string.Empty, Code = null }).ToList();
        }

        var users = await _db.Queryable<SysUser>()
            .Where(x => !x.IsDeleted && x.IsEnabled)
            .WhereIF(scoped, x => x.TenantId == tenantId)
            .WhereIF(kw is not null, x => x.UserName!.Contains(kw!) || x.NickName!.Contains(kw!))
            .OrderBy(x => x.UserName)
            .Take(200)
            .ToListAsync();
        return users.Select(x => new MessageSubscriberOptionDto
        {
            Id = x.Id,
            Name = string.IsNullOrWhiteSpace(x.NickName) ? x.UserName ?? x.Id.ToString() : x.NickName!,
            Code = x.UserCode
        }).ToList();
    }

    /// <inheritdoc />
    public async Task<bool> ToggleChannelAsync(MessageSubscriptionChannelRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (!Enum.IsDefined(typeof(MessageChannelType), request.Channel))
        {
            throw new InvalidOperationException($"未知的接收渠道：{request.Channel}");
        }

        var entity = await _db.Queryable<SysMessageSubscription>().Where(x => x.Id == request.Id).FirstAsync()
                     ?? throw new InvalidOperationException("订阅不存在或已删除。");

        EnsureOwnedScope(entity);

        var bit = MessageChannelMask.Of((MessageChannelType)request.Channel);
        entity.ChannelMask = request.Enabled ? entity.ChannelMask | bit : entity.ChannelMask & ~bit;

        entity.UpdatedId = HttpContextHelper.UserId;
        entity.UpdatedTime = DateTime.Now;
        await _db.Updateable(entity).ExecuteCommandAsync();
        return true;
    }
}

