// MessageTemplateService.cs：消息模板：模板/主题/动作三张表的增删改查、动作与按钮权限码的对应、模板预览数据。
// 自 MessageCenterServices.cs 拆出（原 2,598 行单文件）：一个文件只放一类职责，改模板逻辑时不必在两千多行里翻。

using BaseCore;
using BaseCore.DBCore.ViewModel;
using Mapster;
using System.Text.Json;

namespace BaseCore.Messaging.Domain;

/// <summary>消息模板服务。</summary>
public interface IMessageTemplateService
{
    /// <summary>分页查询（平台身份 = 所有租户 + 平台内置，可按租户筛选）。</summary>
    Task<PagedRes<SysMessageTemplateOutDto>> ListAsync(SysMessageTemplateSearchDto search);

    /// <summary>归属租户下拉（平台页区分「平台内置 / 某个租户」用）。</summary>
    Task<List<TenantOptionDto>> TenantsAsync();

    /// <summary>详情。</summary>
    Task<SysMessageTemplateOutDto?> GetAsync(decimal id);

    /// <summary>可订阅模板选项（订阅页/发送页用）。</summary>
    Task<List<SysMessageTemplateOutDto>> OptionsAsync();

    /// <summary>按钮动作选项（模板页选「哪个按钮动作成功后发通知」）。</summary>
    Task<List<MessageActionOptionDto>> ActionsAsync();

    /// <summary>模板绑定的按钮动作（子表，按顺序返回）。</summary>
    Task<List<SysMessageTemplateActionOutDto>> ActionsOfAsync(decimal templateId);

    /// <summary>整体替换模板的按钮动作（主子表的子表保存入口），返回写入条数。</summary>
    Task<int> SetActionsAsync(MessageTemplateActionsRequest input);

    /// <summary>
    /// 按钮动作所属页面的可参数字段（模板弹窗的「参数说明 / 跳转查询串」从这里选，
    /// 不再手输）。来源 = 该页面在列设置里保存的列（个人偏好优先，其次管理员默认）。
    /// </summary>
    Task<List<MessageActionFieldDto>> FieldsAsync(MessageActionFieldsRequest input);

    /// <summary>新增。</summary>
    Task AddAsync(SysMessageTemplateSaveDto input);

    /// <summary>修改。</summary>
    Task UpdAsync(SysMessageTemplateSaveDto input);

    /// <summary>删除（软删）。</summary>
    Task DelAsync(List<decimal> ids);
}

/// <summary>消息模板服务实现。</summary>
public sealed class MessageTemplateService(ISqlSugarClient db) : IMessageTemplateService
{
    private readonly ISqlSugarClient _db = db;

    /// <summary>
    /// 列表/详情统一回填按钮动作：优先读子表（主子表后的权威数据），老模板没子表行时回落到主表缓存列。
    /// </summary>
    private async Task ApplyActionsAsync(IReadOnlyCollection<SysMessageTemplateOutDto> items)
    {
        if (items.Count == 0)
        {
            return;
        }

        var templateIds = items.Select(x => x.Id).ToList();
        var childRows = await _db.Queryable<SysMessageTemplateAction>()
            .Where(x => !x.IsDeleted && templateIds.Contains(x.MstId))
            .OrderBy(x => x.OrderNo)
            .OrderBy(x => x.Id)
            .ToListAsync();
        var byTemplate = childRows
            .GroupBy(x => x.MstId)
            .ToDictionary(x => x.Key, x => x.Select(action => action.ActionCode).ToList());

        List<string> CodesOf(SysMessageTemplateOutDto item)
            => byTemplate.TryGetValue(item.Id, out var childCodes) && childCodes.Count > 0
                ? childCodes
                : MessageActionCodes.Split(item.ActionCode, item.ActionCodes).ToList();

        var names = await MessageActionNames.LoadAsync(_db, items.SelectMany(CodesOf));
        foreach (var item in items)
        {
            var codes = CodesOf(item);
            item.ActionName = codes.Count > 0
                ? (names.TryGetValue(codes[0], out var firstName) ? firstName : codes[0])
                : null;
            item.ActionNames = MessageActionNames.ComposeNames(codes, names);
            item.ActionCount = codes.Count;
        }
    }

    /// <inheritdoc />
    public async Task<PagedRes<SysMessageTemplateOutDto>> ListAsync(SysMessageTemplateSearchDto search)
    {
        search ??= new SysMessageTemplateSearchDto();
        var pageIndex = search.PageIndex <= 0 ? 1 : search.PageIndex;
        var pageSize = search.PageSize is <= 0 or > 200 ? 20 : search.PageSize;

        // 网格（EntityCrud）发来的是标准动态条件：queryParams.filedParams + 排序字段。
        // 模糊框那一条带 isKeyword 标记（它只说「模糊」不说「哪一列」），模板页要在
        // 编码/名称/主题/动作码上一起模糊，所以先把它摘出来自己拼 OR，其余条件仍走标准管线。
        // 网格走 filedParams 里带 isKeyword 的那条；老的直连调用方直接塞 search.Keyword 也照旧生效。
        var keyword = TakeKeyword(search)
                      ?? (string.IsNullOrWhiteSpace(search.Keyword) ? null : search.Keyword.Trim());
        // 平台身份下全局租户过滤器不生效：这里显式看「所有租户 + 平台内置」，并允许按租户编码筛。
        // 租户身份只走全局过滤器（= 本租户），平台内置模板由订阅页的下拉单独提供。
        var isPlatform = HttpContextHelper.IsPlatformUser;
        var query = isPlatform
            ? DbScope.ForPlatform(_db.Queryable<SysMessageTemplate>())
            : _db.Queryable<SysMessageTemplate>();
        if (isPlatform && !string.IsNullOrWhiteSpace(search.TenantCode))
        {
            query = query.Where(x => x.TenantId == search.TenantCode);
        }
        if (!string.IsNullOrWhiteSpace(keyword))
        {
            query = query.Where(x => (x.Code != null && x.Code.Contains(keyword))
                                     || (x.Name != null && x.Name.Contains(keyword))
                                     || (x.ActionCode != null && x.ActionCode.Contains(keyword))
                                     || (x.ActionCodes != null && x.ActionCodes.Contains(keyword)));
        }

        RefAsync<int> total = 0;
        var rows = await query
            .WhereIF(!string.IsNullOrWhiteSpace(search.Code), x => x.Code!.Contains(search.Code!))
            .WhereIF(!string.IsNullOrWhiteSpace(search.Name), x => x.Name!.Contains(search.Name!))
            .WhereIF(!string.IsNullOrWhiteSpace(search.Category), x => x.Category == search.Category)
            // 表头查询行/排序都由标准管线接：filedParams 里的列必须是实体真实可写列，
            // 排序没传时按主键倒序（雪花 Id ≈ 最新在前），与其它页面口径一致。
            .Where(search)
            .ToPageListAsync(pageIndex, pageSize, total);

        var datas = rows.Adapt<List<SysMessageTemplateOutDto>>();
        // 一个模板可以绑多个动作（子表）：列表显示「A、B」，并回填动作数量。
        await ApplyActionsAsync(datas);
        // 平台身份下同一张表里混着「平台内置」和「各租户」的模板，必须回填归属名，否则看不出是谁的。
        var tenantNames = await MessageTenantScope.NamesAsync(_db, datas.Select(x => x.TenantId));
        foreach (var item in datas)
        {
            item.TenantName = tenantNames.Label(item.TenantId);
        }

        return new PagedRes<SysMessageTemplateOutDto>
        {
            PageIndex = pageIndex,
            PageSize = pageSize,
            TotalCount = total,
            Datas = datas
        };
    }

    /// <inheritdoc />
    public Task<List<TenantOptionDto>> TenantsAsync() => MessageTenantScope.OptionsAsync(_db);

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

    /// <inheritdoc />
    public async Task<SysMessageTemplateOutDto?> GetAsync(decimal id)
    {
        var row = await _db.Queryable<SysMessageTemplate>().Where(x => x.Id == id).FirstAsync();
        if (row is null)
        {
            return null;
        }

        var entity = row.Adapt<SysMessageTemplateOutDto>();
        await ApplyActionsAsync([entity]);
        return entity;
    }

    /// <inheritdoc />
    public async Task<List<SysMessageTemplateOutDto>> OptionsAsync()
    {
        // 下拉里只能出现「能订阅的模板」：平台内置（所有租户可继承）+ 本租户自己的。
        // 平台身份只给平台内置——把别的租户的私有模板列出来等于串租户。
        var query = DbScope.ForPlatform(_db.Queryable<SysMessageTemplate>());
        if (HttpContextHelper.IsPlatformUser)
        {
            query = query.Where(x => x.TenantId == BrandingScope.PlatformTenantCode || x.TenantId == null || x.TenantId == "");
        }
        else
        {
            var own = HttpContextHelper.TenantId?.Trim();
            query = query.Where(x => x.TenantId == BrandingScope.PlatformTenantCode || x.TenantId == null || x.TenantId == "" || x.TenantId == own);
        }

        var rows = await query
            .OrderBy(x => x.Name)
            .ToListAsync();
        var datas = rows.Adapt<List<SysMessageTemplateOutDto>>();
        await ApplyActionsAsync(datas);

        return datas;
    }

    /// <inheritdoc />
    public Task<List<MessageActionOptionDto>> ActionsAsync() => MessageActionNames.LoadOptionsAsync(_db);

    /// <inheritdoc />
    public async Task<List<SysMessageTemplateActionOutDto>> ActionsOfAsync(decimal templateId)
    {
        if (templateId <= 0)
        {
            return [];
        }

        var rows = await _db.Queryable<SysMessageTemplateAction>()
            .Where(x => !x.IsDeleted && x.MstId == templateId)
            .OrderBy(x => x.OrderNo)
            .OrderBy(x => x.Id)
            .ToListAsync();
        var datas = rows.Adapt<List<SysMessageTemplateActionOutDto>>();
        var names = await MessageActionNames.LoadAsync(_db, rows.Select(x => x.ActionCode));
        foreach (var item in datas)
        {
            item.ActionName = names.TryGetValue(item.ActionCode, out var name) ? name : item.ActionCode;
        }

        return datas;
    }

    /// <inheritdoc />
    public async Task<int> SetActionsAsync(MessageTemplateActionsRequest input)
    {
        ArgumentNullException.ThrowIfNull(input);
        var template = await _db.Queryable<SysMessageTemplate>()
                           .Where(x => x.Id == input.TemplateId && !x.IsDeleted)
                           .FirstAsync()
                       ?? throw new InvalidOperationException("模板不存在或已删除。");
        EnsureTemplateWritable(template.TenantId);

        var codes = (input.ActionCodes ?? [])
            .Select(x => x?.Trim())
            .Where(x => !string.IsNullOrWhiteSpace(x))
            .Select(x => x!)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();

        await ReplaceActionsAsync(template, codes);
        return codes.Count;
    }

    /// <summary>
    /// 按「目标动作列表」增量同步模板的按钮动作子表，并同步主表缓存列（第一个动作 + JSON 数组）。
    /// </summary>
    /// <remarks>
    /// 只软删被移除的动作、只插入新增的动作，保留的动作原地更新排序——
    /// 以前是「全部软删 + 全部重插」，改一次模板垃圾站里就多出一整批已删动作行。
    /// 派发链路读主表缓存，不回连子表；子表只给人看/给后续扩展用。
    /// </remarks>
    private async Task ReplaceActionsAsync(SysMessageTemplate template, IReadOnlyList<string> codes)
    {
        var existing = await _db.Queryable<SysMessageTemplateAction>()
            .Where(x => x.MstId == template.Id && !x.IsDeleted)
            .OrderBy(x => x.OrderNo)
            .ToListAsync();

        var desired = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        for (var index = 0; index < codes.Count; index++)
        {
            desired[codes[index]] = index;
        }

        var keptCodes = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var removeIds = new List<decimal>();
        var updates = new List<SysMessageTemplateAction>();
        foreach (var row in existing)
        {
            // 同一个动作重复出现（历史数据/手工改库）只留第一条，其余按移除处理
            if (desired.TryGetValue(row.ActionCode, out var order) && keptCodes.Add(row.ActionCode))
            {
                if (row.OrderNo != order)
                {
                    row.OrderNo = order;
                    row.UpdatedId = HttpContextHelper.UserId;
                    row.UpdatedTime = DateTime.Now;
                    updates.Add(row);
                }

                continue;
            }

            removeIds.Add(row.Id);
        }

        if (removeIds.Count > 0)
        {
            var updatedId = HttpContextHelper.UserId;
            var updatedTime = DateTime.Now;
            await _db.Updateable<SysMessageTemplateAction>()
                .SetColumns(x => x.IsDeleted == true)
                .SetColumns(x => x.UpdatedId == updatedId)
                .SetColumns(x => x.UpdatedTime == updatedTime)
                .Where(x => removeIds.Contains(x.Id) && !x.IsDeleted)
                .ExecuteCommandAsync();
        }

        if (updates.Count > 0)
        {
            await _db.Updateable(updates)
                .UpdateColumns(x => new { x.OrderNo, x.UpdatedId, x.UpdatedTime })
                .ExecuteCommandAsync();
        }

        var inserts = new List<SysMessageTemplateAction>();
        foreach (var code in codes)
        {
            if (keptCodes.Contains(code))
            {
                continue;
            }

            inserts.Add(new SysMessageTemplateAction
            {
                Id = YitIdHelper.NextId(),
                MstId = template.Id,
                ActionCode = code,
                OrderNo = desired[code],
                TenantId = template.TenantId,
                OrgId = template.OrgId,
                IsDeleted = false,
                IsEnabled = true,
                CreatedId = HttpContextHelper.UserId,
                CreatedTime = DateTime.Now
            });
        }

        if (inserts.Count > 0)
        {
            await _db.Insertable(inserts).ExecuteCommandAsync();
        }

        template.ActionCode = codes.FirstOrDefault();
        template.ActionCodes = MessageActionCodes.Join(codes);

        template.UpdatedId = HttpContextHelper.UserId;
        template.UpdatedTime = DateTime.Now;
        await _db.Updateable(template).ExecuteCommandAsync();
    }

    /// <inheritdoc />
    public async Task<List<MessageActionFieldDto>> FieldsAsync(MessageActionFieldsRequest input)
    {
        var requested = (input?.ActionCodes ?? [])
            .Where(x => !string.IsNullOrWhiteSpace(x))
            .Select(x => x.Trim())
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();
        if (requested.Count == 0)
        {
            return [];
        }

        // 只认菜单里真实存在、且祖先都启用的动作：旧模板里可能还留着已下线的权限码。
        var actions = await MessageActionNames.LoadOptionsAsync(_db);
        var pages = actions
            .Where(x => requested.Contains(x.Code, StringComparer.OrdinalIgnoreCase))
            .Select(x => (x.Code, x.PageCode, x.PagePath))
            .DistinctBy(x => x.PagePath ?? x.PageCode)
            .ToList();
        if (pages.Count == 0)
        {
            return [];
        }

        var tenantId = string.IsNullOrWhiteSpace(HttpContextHelper.TenantId) ? "PLATFORM" : HttpContextHelper.TenantId;
        var userId = HttpContextHelper.UserId;
        var userPrefs = userId > 0
            ? await _db.Queryable<SysUserGridPref>().NotDel().Where(x => x.UserId == userId).ToListAsync()
            : [];
        var defaults = await _db.Queryable<SysGridDefault>().NotDel().Where(x => x.TenantId == tenantId).ToListAsync();

        var fields = new List<MessageActionFieldDto>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var page in pages)
        {
            var columnsJson = ResolveColumnsJson(page.PageCode, page.PagePath, page.Code, userPrefs, defaults);
            foreach (var column in ParseColumns(columnsJson))
            {
                if (!seen.Add(column.Field))
                {
                    continue;
                }

                fields.Add(new MessageActionFieldDto
                {
                    Field = column.Field,
                    Name = string.IsNullOrWhiteSpace(column.Title) ? column.Field : column.Title!
                });
            }
        }

        return fields;
    }

    /// <summary>
    /// 找到动作所属页面在列设置里的 ColumnsJson：个人偏好优先，其次管理员默认；
    /// 页面标识按「动作权限码前缀 / 菜单编码 / 路径分段」生成一批候选再大小写不敏感匹配
    /// （列设置的 key 是页面的 Controller 名，和菜单编码不是一一对应的）。
    /// </summary>
    private static string? ResolveColumnsJson(
        string? pageCode,
        string? pagePath,
        string? actionCode,
        IReadOnlyList<SysUserGridPref> userPrefs,
        IReadOnlyList<SysGridDefault> defaults)
    {
        foreach (var key in PageKeyCandidates(pageCode, pagePath, actionCode))
        {
            var json = userPrefs.FirstOrDefault(x => string.Equals(x.PageKey, key, StringComparison.OrdinalIgnoreCase))?.ColumnsJson;
            if (string.IsNullOrWhiteSpace(json))
            {
                json = defaults.FirstOrDefault(x => string.Equals(x.PageKey, key, StringComparison.OrdinalIgnoreCase))?.ColumnsJson;
            }

            if (!string.IsNullOrWhiteSpace(json))
            {
                return json;
            }
        }

        return null;
    }

    /// <summary>页面标识候选：如 /admin/plat/tenant + plat_tenant:add → PlatTenant、PlatTenant、Tenant…</summary>
    private static List<string> PageKeyCandidates(string? pageCode, string? pagePath, string? actionCode)
    {
        var keys = new List<string>();

        void Add(params string?[] values)
        {
            foreach (var value in values)
            {
                if (string.IsNullOrWhiteSpace(value))
                {
                    continue;
                }

                var key = value.Trim();
                if (!keys.Contains(key, StringComparer.OrdinalIgnoreCase))
                {
                    keys.Add(key);
                }
            }
        }

        var segments = (pagePath ?? string.Empty)
            .Split('/', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Where(x => !string.Equals(x, "admin", StringComparison.OrdinalIgnoreCase))
            .ToList();

        var actionPrefix = actionCode?.Split(':')[0];
        Add(Pascal(actionPrefix));
        Add(Pascal(pageCode));

        if (segments.Count > 0)
        {
            var last = segments[^1];
            Add(Pascal(string.Join('-', segments)));
            Add("Plat" + Pascal(last), "Sys" + Pascal(last), Pascal(last));
            Add(string.Join('.', segments.TakeLast(2)));
            if (segments.Count > 2)
            {
                Add(string.Join('.', segments.TakeLast(3)));
            }
        }

        return keys;
    }

    /// <summary>plat_tenant / tenant-audit / message.template → PlatTenant / TenantAudit / MessageTemplate</summary>
    private static string? Pascal(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return null;
        }

        var parts = value.Split(['_', '-', '.', '/', ' '], StringSplitOptions.RemoveEmptyEntries);
        return parts.Length == 0
            ? null
            : string.Concat(parts.Select(x => char.ToUpperInvariant(x[0]) + x[1..].ToLowerInvariant()));
    }

    /// <summary>列设置 JSON 只取「字段名 + 标题 + 显隐 + 顺序」，按顺序返回可见列。</summary>
    private static List<(string Field, string? Title, bool Visible, int Order)> ParseColumns(string? columnsJson)
    {
        var columns = new List<(string Field, string? Title, bool Visible, int Order)>();
        if (string.IsNullOrWhiteSpace(columnsJson))
        {
            return columns;
        }

        try
        {
            using var document = JsonDocument.Parse(columnsJson);
            if (document.RootElement.ValueKind != JsonValueKind.Array)
            {
                return columns;
            }

            foreach (var item in document.RootElement.EnumerateArray())
            {
                if (item.ValueKind != JsonValueKind.Object)
                {
                    continue;
                }

                var field = item.TryGetProperty("field", out var fieldElement) && fieldElement.ValueKind == JsonValueKind.String
                    ? fieldElement.GetString()
                    : null;
                if (string.IsNullOrWhiteSpace(field))
                {
                    continue;
                }

                var title = item.TryGetProperty("title", out var titleElement) && titleElement.ValueKind == JsonValueKind.String
                    ? titleElement.GetString()
                    : null;
                var visible = !item.TryGetProperty("visible", out var visibleElement) || visibleElement.ValueKind != JsonValueKind.False;
                var order = item.TryGetProperty("order", out var orderElement) && orderElement.TryGetInt32(out var orderValue)
                    ? orderValue
                    : 0;

                columns.Add((field, title, visible, order));
            }
        }
        catch (JsonException)
        {
            return [];
        }

        return columns.Where(x => x.Visible).OrderBy(x => x.Order).ToList();
    }

    /// <inheritdoc />
    public async Task AddAsync(SysMessageTemplateSaveDto input)
    {
        ArgumentNullException.ThrowIfNull(input);
        var code = input.Code?.Trim();
        if (string.IsNullOrWhiteSpace(code))
        {
            throw new InvalidOperationException("模板编码不能为空。");
        }

        var tenantId = ResolveTemplateTenantForWrite(input.TenantId);

        var exists = await _db.Queryable<SysMessageTemplate>()
            .Where(x => x.Code == code && x.TenantId == tenantId)
            .AnyAsync();
        if (exists)
        {
            throw new InvalidOperationException($"模板编码 {code} 已存在。");
        }

        var entity = input.Adapt<SysMessageTemplate>();
        entity.Id = YitIdHelper.NextId();
        entity.Code = code;
        entity.TenantId = tenantId;
        // 一个模板可以同时绑多个按钮动作：多值存 ActionCodes（JSON），ActionCode 保留第一个。
        var actionCodes = MessageActionCodes.Split(input.ActionCode, input.ActionCodes);
        entity.ActionCode = actionCodes.FirstOrDefault();
        entity.ActionCodes = MessageActionCodes.Join(actionCodes);
        entity.IsDeleted = false;
        entity.CreatedId = HttpContextHelper.UserId;
        entity.CreatedTime = DateTime.Now;
        await _db.Insertable(entity).ExecuteCommandAsync();

        // 子表：一条模板的按钮动作（主表 ActionCode/ActionCodes 只是派发用的缓存）
        await ReplaceActionsAsync(entity, actionCodes);
    }

    /// <inheritdoc />
    public async Task UpdAsync(SysMessageTemplateSaveDto input)
    {
        ArgumentNullException.ThrowIfNull(input);
        var entity = await _db.Queryable<SysMessageTemplate>().Where(x => x.Id == input.Id).FirstAsync()
                     ?? throw new InvalidOperationException("模板不存在或已删除。");
        EnsureTemplateWritable(entity.TenantId);

        entity.Code = input.Code?.Trim() ?? entity.Code;
        entity.Name = input.Name;
        // 模板绑定的按钮动作（可多选）：多值存 ActionCodes，ActionCode 保留第一个兼容旧数据/旧查询。
        // 配了它，业务动作发生后就能自动发通知（不用业务代码写死模板）。
        var actionCodes = MessageActionCodes.Split(input.ActionCode, input.ActionCodes);
        entity.ActionCode = actionCodes.FirstOrDefault();
        entity.ActionCodes = MessageActionCodes.Join(actionCodes);
        entity.TitleTemplate = input.TitleTemplate;
        entity.ContentTemplate = input.ContentTemplate;
        entity.ParamsSchema = input.ParamsSchema;
        entity.LinkPath = input.LinkPath;
        entity.LinkQuery = input.LinkQuery;
        entity.Category = input.Category;
        entity.IsEnabled = input.IsEnabled;
        entity.UpdatedId = HttpContextHelper.UserId;
        entity.UpdatedTime = DateTime.Now;
        await _db.Updateable(entity).ExecuteCommandAsync();

        // 子表整体替换，并回写主表缓存列（多动作时第一个动作 + JSON 数组）
        await ReplaceActionsAsync(entity, actionCodes);
    }

    /// <inheritdoc />
    public async Task DelAsync(List<decimal> ids)
    {
        if (ids is null || ids.Count == 0)
        {
            return;
        }

        // 先查归属再删：租户身份只允许删自己的；平台身份按职责可以删任意租户的覆盖模板。
        var owners = await DbScope.ForPlatform(_db.Queryable<SysMessageTemplate>())
            .Where(x => ids.Contains(x.Id))
            .Select(x => new { x.Id, x.TenantId })
            .ToListAsync();
        if (owners.Count == 0)
        {
            return;
        }

        foreach (var owner in owners)
        {
            EnsureTemplateWritable(owner.TenantId);
        }

        var ownedIds = owners.Select(x => x.Id).ToList();
        await _db.Updateable<SysMessageTemplate>()
            .SetColumns(it => new SysMessageTemplate { IsDeleted = true, UpdatedId = HttpContextHelper.UserId, UpdatedTime = DateTime.Now })
            .Where(it => ownedIds.Contains(it.Id))
            .ExecuteCommandAsync();
    }

    /// <summary>
    /// 模板写操作的归属租户：租户身份只能写本租户；平台身份可以指定租户（空 = 平台内置模板）。
    /// </summary>
    /// <remarks>
    /// 以前是「请求体里的 TenantId 优先」，而 <see cref="SysMessageTemplateSaveDto"/> 直接继承实体，
    /// 客户端传一个别的租户编码就能把模板塞进那个租户。
    /// </remarks>
    private static string ResolveTemplateTenantForWrite(string? inputTenantId)
    {
        if (!HttpContextHelper.IsPlatformUser)
        {
            var own = HttpContextHelper.TenantId?.Trim();
            if (string.IsNullOrWhiteSpace(own))
            {
                throw new InvalidOperationException("无法确定模板归属的租户，请在登录态下操作。");
            }

            return own;
        }

        // 平台管理员维护的内置模板存 PLATFORM，发送时对所有租户兜底可见。
        return string.IsNullOrWhiteSpace(inputTenantId) ? MessageChannelConfigResolver.PlatformTenant : inputTenantId.Trim();
    }

    /// <summary>
    /// 租户身份只能改/删本租户的模板；平台内置模板（PLATFORM）对租户是只读的——
    /// 要改就自己建一条同名覆盖模板，否则一处修改会影响所有租户。
    /// </summary>
    private static void EnsureTemplateWritable(string? ownerTenantId)
    {
        if (HttpContextHelper.IsPlatformUser)
        {
            return;
        }

        var own = HttpContextHelper.TenantId?.Trim();
        if (string.IsNullOrWhiteSpace(own) || !string.Equals(own, ownerTenantId?.Trim(), StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidOperationException("无权操作其它租户的消息模板！");
        }
    }
}

