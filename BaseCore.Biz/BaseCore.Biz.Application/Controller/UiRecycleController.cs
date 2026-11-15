using BaseCore.DBCore.Method;
using BaseCore.DBCore.Model;
using BaseCore.DBCore.Model.Base;
using BaseCore.DBCore.ViewModel;
using Furion.FriendlyException;
using LogHelper;
using MiniExcelLibs;
using SqlSugar;
using System.Globalization;
using Yitter.IdGenerator;

namespace BaseCore.Biz.Application.Controller
{
    /// <summary>
    /// 网格「垃圾站」：查看并恢复被软删除（<c>ISDELETED = true</c>）的数据。
    /// </summary>
    /// <remarks>
    /// <para>可用性由系统配置 <c>SYS_CONFIG.Code = "sys.recycle"</c> 控制（默认关闭）：关闭时网格不显示入口，
    /// 接口也直接返回 Enabled=false，避免有人直接打接口绕过开关。</para>
    /// <para>作用域与在线用户一致：租户身份固定本租户；平台身份是 PLATFORM（平台「基础数据」页带 X-Act-Tenant 时是模板租户）。
    /// 恢复只认登录身份算出来的租户，不接受界面传租户代码——否则改个参数就能把别家删掉的数据捞回来。</para>
    /// <para>权限码是 <c>ui_recycle:status / ui_recycle:list / ui_recycle:restore / ui_recycle:purge / ui_recycle:setenabled / ui_recycle:export</c>，
    /// 已在 <c>JwtHandler.CustomActionPermissions</c> 里显式登记（这些动作名都不在「控制器:动词」约定表里，不登记就等于不校验）。
    /// 2026-11 起它们都有菜单承载（「系统配置」/「平台配置」页签下的隐藏按钮 <c>ui_recycle_*</c>）：页面上没有按钮控件，
    /// 但菜单管理与角色授权里可以勾。除超管直通外，<c>EntityCrud</c> 的 <c>_canRecycle</c> 按 <c>ui_recycle:list</c> 判定入口，
    /// 而 <c>Status</c> 额外接受 <c>ui_recycle:setenabled</c>（配置页的开关要先问状态），任一命中即可，不需要把两个页面的授权绑成一个。</para>
    /// </remarks>
    [ApiDescriptionSettings("系统服务", Tag = "垃圾站", Description = "软删除数据的查看与恢复")]
    public class UiRecycleController(ISqlSugarClient Db) : IDynamicApiController
    {
        /// <summary>一次最多返回多少条已删除数据（防止大表把接口拖死）</summary>
        /// <summary>单次扫描上限：垃圾站按页展示，但关键字过滤要在内存里做，最多扫这么多行</summary>
        private const int MaxScanRows = 2000;

        /// <summary>默认每页条数（与网格的默认分页大小一致）</summary>
        private const int DefaultPageSize = 15;

        /// <summary>每页条数上限（防止前端传个大数把弹窗撑爆）</summary>
        private const int MaxPageSize = 200;

        /// <summary>
        /// 当前作用域下垃圾站是否开启（网格首帧用它决定要不要显示「垃圾站」按钮）
        /// </summary>
        [HttpPost]
        public UiRecycleStatusOutDto Status()
        {
            var scope = CurrentScope();
            return new UiRecycleStatusOutDto
            {
                Enabled = RuntimeSettingHelper.ResolveRecycleBinEnabled(Db, scope),
                Scope = scope
            };
        }

        /// <summary>
        /// 列出某个实体被软删除的行
        /// </summary>
        [HttpPost]
        public UiRecycleListOutDto List(UiRecycleQueryDto? request = null)
        {
            request ??= new UiRecycleQueryDto();
            var scope = CurrentScope();
            var enabled = RuntimeSettingHelper.ResolveRecycleBinEnabled(Db, scope);
            var result = new UiRecycleListOutDto
            {
                Enabled = enabled,
                Scope = scope,
                Entity = request.Entity
            };

            if (!enabled)
            {
                return result;
            }

            var resolved = ResolveTable(request.Entity);
            result.Entity = resolved.EntityName;
            result.Table = resolved.Table;

            // 模块名称 = 用户从哪个菜单点进来的。菜单名只有界面知道（同一个实体可能有多个入口、
            // 菜单名还可以改），所以界面通过 Module 传上来；没传就回落实体显示名，导出时也不至于空一列。
            var moduleName = string.IsNullOrWhiteSpace(request.Module) ? resolved.EntityName : request.Module.Trim();
            result.ModuleName = moduleName;

            // 删除人：软删时 DelByIdsAsync 会把操作人写进 UPDATEDID（单条删除在本次改造后同样写），
            // 所以这里读 updatedid 列再换成昵称；历史数据是 0，界面显示「—」。
            var deletedIdColumn = resolved.Columns.TryGetValue("updatedid", out var updatedIdName) ? updatedIdName : null;

            // 展示用的列：不同实体能拿到的列不一样（编码 / 名称 / 账号 / 标题 / 动作码），有哪个拼哪个。
            // **不要再把 subscriberid / mstid 这类外键数字塞进来**——拼出来就是一串看不懂的雪花 ID
            // （用户报过「垃圾站内容都是数字，看不明白」）。纯外键子表的文案走下面的 BuildFriendlyLabels 换名。
            var labelColumns = new[] { "code", "name", "usercode", "username", "title", "actioncode" }
                .Where(x => resolved.Columns.ContainsKey(x))
                .Select(x => resolved.Columns[x])
                .ToList();

            // 这里查的正是「被软删除」的行：全局软删过滤器（ConnInit 的 AddTableFilter<IDeleded>）会给它补
            // 一个 ISDELETED = false，直接查永远是空 —— 所以先临时摘掉这条过滤器，用纯 ORM 查，查完 finally 里 Restore。
            // ISqlSugarClient 是 Scoped（Furion AddSqlSugar 注册的），过滤器状态只在本次请求里被改动。
            // 走 ORM 的好处：标识符引号、布尔字面量、分页（TOP / FETCH FIRST / LIMIT）全由 SqlSugar 按当前方言生成。
            var orderColumn = resolved.UpdatedColumn ?? resolved.CreatedColumn ?? resolved.IdColumn;

            // 条件用 ConditionalModel 表达（列名 + 值 + CLR 类型名），不用 FormattableString 动态表达式：
            // 后者依赖 StaticConfig.DynamicExpressionParserType（要额外引 Dynamic.Core 包），没配就直接抛
            // 「请在程序启动时赋值: StaticConfig.DynamicExpressionParserType…」。
            var where = new List<IConditionalModel>
            {
                new ConditionalModel
                {
                    FieldName = resolved.DeletedColumn,
                    ConditionalType = ConditionalType.Equal,
                    FieldValue = "true",
                    CSharpTypeName = nameof(Boolean)
                }
            };

            // 平台级表（最典型的是租户表 SYS_TENANT：它自己的 TENANTID 存的是租户编码，不是 PLATFORM）
            // 不能按登录作用域过滤，否则平台删掉的租户在 "PLATFORM" 作用域下永远查不到。
            // 这类表的删除行对平台管理员全局可见（恢复/永久删除也只按主键定位）。
            if (resolved.IsTenantScoped)
            {
                where.Add(new ConditionalModel
                {
                    FieldName = resolved.TenantColumn,
                    ConditionalType = ConditionalType.Equal,
                    FieldValue = scope,
                    CSharpTypeName = nameof(String)
                });
            }

            var table = new System.Data.DataTable();
            Db.QueryFilter.ClearAndBackup<IDeleded>();
            try
            {
                table = Db.QueryableByObject(resolved.EntityType)
                    .AS(resolved.Table)
                    .Where(where)
                    .OrderBy(new List<OrderByModel>
                    {
                        new() { FieldName = orderColumn, OrderByType = OrderByType.Desc }
                    })
                    .Take(MaxScanRows)
                    .ToDataTable();
            }
            finally
            {
                Db.QueryFilter.Restore();
            }

            // 自身没有任何文字列的子表（订阅人/角色）：把「订阅ID + 主体ID」换成「订阅名 · 用户/角色名」。
            // 换不出来时下面仍然回落成通用拼法，不会让列表变成空白。
            var friendlyLabels = BuildFriendlyLabels(resolved, table);

            var keyword = request.Keyword?.Trim();

            object? Cell(System.Data.DataRow row, string? column)
            {
                if (string.IsNullOrWhiteSpace(column))
                {
                    return null;
                }

                var col = table.Columns[column]
                          ?? table.Columns.Cast<System.Data.DataColumn>()
                              .FirstOrDefault(x => string.Equals(x.ColumnName, column, StringComparison.OrdinalIgnoreCase));

                return col is null || row[col] is System.DBNull ? null : row[col];
            }

            // 先按关键字过滤出全部命中行，再在内存里切页：关键字匹配的是「编码 · 名称」拼出来的展示文案（跨多列），
            // SQL 里没法直接表达；而垃圾站的数据就是软删行（最多扫 MaxScanRows 条），内存切页与改造前行为一致。
            var all = new List<UiRecycleRowDto>();
            foreach (System.Data.DataRow row in table.Rows)
            {
                var rowId = ToDecimal(Cell(row, resolved.IdColumn));

                // 关键字要同时能搜到「换过名的文案」和通用拼法：订阅人/角色 这种行换名后
                // 原文案里只有数字，只按 summary 过滤会出现「看得见却搜不到」。
                var summary = friendlyLabels.TryGetValue(rowId, out var friendly) && !string.IsNullOrWhiteSpace(friendly)
                    ? friendly
                    : string.Join(" · ", labelColumns
                        .Select(c => Cell(row, c)?.ToString())
                        .Where(x => !string.IsNullOrWhiteSpace(x)));

                if (!string.IsNullOrWhiteSpace(keyword)
                    && summary.IndexOf(keyword, StringComparison.OrdinalIgnoreCase) < 0)
                {
                    continue;
                }

                all.Add(new UiRecycleRowDto
                {
                    Id = rowId,
                    TenantId = Cell(row, resolved.TenantColumn)?.ToString(),
                    CreatedTime = ToDateTime(Cell(row, resolved.CreatedColumn)),
                    UpdatedTime = ToDateTime(Cell(row, resolved.UpdatedColumn)),
                    Summary = string.IsNullOrWhiteSpace(summary) ? "(无标题列)" : summary,
                    ModuleName = moduleName,
                    DeletedId = ToDecimal(Cell(row, deletedIdColumn))
                });
            }

            // 批量把删除人 Id 换成昵称（与列表页的审计人回填同一套取值顺序：昵称 → 账号 → 工号）。
            // 查询用 ForPlatform()：平台管理员删的行，租户侧也要看到名字。
            var deletedIds = all.Select(x => x.DeletedId).Where(x => x > 0).Distinct().ToList();
            if (deletedIds.Count > 0)
            {
                try
                {
                    var users = Db.Queryable<SysUser>().ForPlatform()
                        .Where(x => deletedIds.Contains(x.Id))
                        .Select(x => new SysUser { Id = x.Id, NickName = x.NickName, UserCode = x.UserCode, UserName = x.UserName })
                        .ToList();

                    var names = new Dictionary<decimal, string>();
                    foreach (var user in users)
                    {
                        names[user.Id] = !string.IsNullOrWhiteSpace(user.NickName)
                            ? user.NickName!
                            : (!string.IsNullOrWhiteSpace(user.UserName) ? user.UserName! : user.UserCode ?? string.Empty);
                    }

                    foreach (var row in all)
                    {
                        if (row.DeletedId > 0 && names.TryGetValue(row.DeletedId, out var name))
                        {
                            row.DeletedBy = name;
                        }
                    }
                }
                catch (Exception ex)
                {
                    // 降级：删除人留空，列表照常返回
                    LogSaveHelper.LogSaveError(ex, "[降级] 垃圾站回填删除人昵称失败，本次列表的删除人列为空（不影响数据）");
                }
            }

            var pageSize = request.PageSize <= 0 ? DefaultPageSize : Math.Min(request.PageSize, MaxPageSize);
            var total = all.Count;
            var totalPages = Math.Max(1, (int)Math.Ceiling(total / (double)pageSize));
            var pageIndex = Math.Clamp(request.PageIndex, 1, totalPages);

            result.Total = total;
            result.PageIndex = pageIndex;
            result.PageSize = pageSize;
            result.TotalPages = totalPages;
            result.Truncated = table.Rows.Count >= MaxScanRows;
            result.Items = all.Skip((pageIndex - 1) * pageSize).Take(pageSize).ToList();
            return result;
        }

        /// <summary>
        /// 给「只有外键数字、没有任何文字列」的表拼一条人能看懂的展示文案
        /// </summary>
        /// <remarks>
        /// <para>垃圾站的通用拼法只会取「编码/名称/账号/标题/主题/动作码」这些文字列，遇到纯外键表就只剩一串雪花 ID：
        /// 用户看到「订阅人/角色 869618553028677 866370798604357」时既分不清是哪条订阅、也分不清订阅给了谁；
        /// 「模板动作 869611896451141」同样只有父级 ID。这里按表名分派到各自的换名逻辑。</para>
        /// <para>反查一律用 <see cref="DbScope.AllScopes{T}"/>（跨租户 + 含已软删）：父行本身也可能已经被软删，
        /// 用默认过滤器查就查不到名字，等于白换。</para>
        /// <para>**新增同类「纯外键表」时在这里加一个分支**，不要往 <c>labelColumns</c> 里塞 ID 列凑数。</para>
        /// </remarks>
        /// <returns>行主键 → 展示文案。不认识的实体返回空字典，调用方回落成通用拼法。</returns>
        private Dictionary<decimal, string> BuildFriendlyLabels(RecycleTarget target, System.Data.DataTable table)
        {
            if (table.Rows.Count == 0)
            {
                return [];
            }

            if (string.Equals(target.EntityName, nameof(SysMessageSubscriptionTarget), StringComparison.OrdinalIgnoreCase))
            {
                return BuildSubscriptionTargetLabels(target, table);
            }

            if (string.Equals(target.EntityName, nameof(SysMessageTemplateAction), StringComparison.OrdinalIgnoreCase))
            {
                return BuildTemplateActionLabels(target, table);
            }

            if (string.Equals(target.EntityName, nameof(SysMessageSubscription), StringComparison.OrdinalIgnoreCase))
            {
                return BuildSubscriptionLabels(target, table);
            }

            return [];
        }

        /// <summary>读表里某一列的值（列名按不区分大小写匹配；DBNull 当 null）</summary>
        private static object? CellValue(System.Data.DataTable table, System.Data.DataRow row, string? column)
        {
            if (string.IsNullOrWhiteSpace(column))
            {
                return null;
            }

            var col = table.Columns[column]
                      ?? table.Columns.Cast<System.Data.DataColumn>()
                          .FirstOrDefault(x => string.Equals(x.ColumnName, column, StringComparison.OrdinalIgnoreCase));

            return col is null || row[col] is System.DBNull ? null : row[col];
        }

        /// <summary>订阅人/角色（<see cref="SysMessageSubscriptionTarget"/>）：「订阅名 · 用户/角色名」</summary>
        private Dictionary<decimal, string> BuildSubscriptionTargetLabels(RecycleTarget target, System.Data.DataTable table)
        {
            var labels = new Dictionary<decimal, string>();

            if (!target.Columns.TryGetValue("mstid", out var mstColumn)
                || !target.Columns.TryGetValue("subscribertype", out var typeColumn)
                || !target.Columns.TryGetValue("subscriberid", out var subjectColumn))
            {
                return labels;
            }

            object? Cell(System.Data.DataRow row, string? column) => CellValue(table, row, column);

            // 先把要换名的 ID 一次收齐，避免逐行查库（垃圾站一次最多扫 2000 行）
            var rows = new List<(decimal RowId, decimal MstId, int SubjectType, decimal SubjectId)>();
            var userIds = new HashSet<decimal>();
            var roleIds = new HashSet<decimal>();

            foreach (System.Data.DataRow row in table.Rows)
            {
                var rowId = ToDecimal(Cell(row, target.IdColumn));
                if (rowId <= 0)
                {
                    continue;
                }

                // 主体类型：0 用户 / 1 角色（见实体注释；非 0 一律按角色处理，历史脏数据也不会拼错成"用户"）
                var subjectType = (int)ToDecimal(Cell(row, typeColumn));
                var subjectId = ToDecimal(Cell(row, subjectColumn));
                rows.Add((rowId, ToDecimal(Cell(row, mstColumn)), subjectType, subjectId));

                if (subjectId > 0)
                {
                    if (subjectType == 0)
                    {
                        userIds.Add(subjectId);
                    }
                    else
                    {
                        roleIds.Add(subjectId);
                    }
                }
            }

            if (rows.Count == 0)
            {
                return labels;
            }

            var subscriptionLabels = ResolveSubscriptionLabels(rows.Select(x => x.MstId).Where(x => x > 0).Distinct().ToList());
            var userLabels = ResolveUserLabels(userIds);
            var roleLabels = ResolveRoleLabels(roleIds);

            foreach (var (rowId, mstId, subjectType, subjectId) in rows)
            {
                var subscription = subscriptionLabels.TryGetValue(mstId, out var subscriptionName)
                    ? subscriptionName
                    : $"订阅#{mstId}";

                var subject = subjectType == 0
                    ? "用户：" + (userLabels.TryGetValue(subjectId, out var userName) ? userName : $"#{subjectId}")
                    : "角色：" + (roleLabels.TryGetValue(subjectId, out var roleName) ? roleName : $"#{subjectId}");

                labels[rowId] = $"订阅：{subscription} · {subject}";
            }

            return labels;
        }

        /// <summary>模板动作（<see cref="SysMessageTemplateAction"/>）：「模板名 · 动作码」</summary>
        private Dictionary<decimal, string> BuildTemplateActionLabels(RecycleTarget target, System.Data.DataTable table)
        {
            var labels = new Dictionary<decimal, string>();

            if (!target.Columns.TryGetValue("mstid", out var mstColumn))
            {
                return labels;
            }

            var actionColumn = target.Columns.TryGetValue("actioncode", out var actionName) ? actionName : null;
            var rows = table.Rows.Cast<System.Data.DataRow>()
                .Select(row => (
                    RowId: ToDecimal(CellValue(table, row, target.IdColumn)),
                    TemplateId: ToDecimal(CellValue(table, row, mstColumn)),
                    ActionCode: CellValue(table, row, actionColumn)?.ToString()))
                .Where(x => x.RowId > 0)
                .ToList();

            var templateLabels = ResolveTemplateLabels(rows.Select(x => x.TemplateId).Where(x => x > 0).Distinct().ToList());

            foreach (var (rowId, templateId, actionCode) in rows)
            {
                var templateName = templateLabels.TryGetValue(templateId, out var name) ? name : $"#{templateId}";
                labels[rowId] = string.IsNullOrWhiteSpace(actionCode)
                    ? $"模板：{templateName}"
                    : $"模板：{templateName} · 动作：{actionCode}";
            }

            return labels;
        }

        /// <summary>订阅（<see cref="SysMessageSubscription"/>）：「订阅名（模板名） · 动作码」</summary>
        private Dictionary<decimal, string> BuildSubscriptionLabels(RecycleTarget target, System.Data.DataTable table)
        {
            var labels = new Dictionary<decimal, string>();

            var templateColumn = target.Columns.TryGetValue("templateid", out var templateName) ? templateName : null;
            var actionColumn = target.Columns.TryGetValue("actioncode", out var actionName) ? actionName : null;

            var rows = table.Rows.Cast<System.Data.DataRow>()
                .Select(row => (
                    RowId: ToDecimal(CellValue(table, row, target.IdColumn)),
                    TemplateId: ToDecimal(CellValue(table, row, templateColumn)),
                    ActionCode: CellValue(table, row, actionColumn)?.ToString()))
                .Where(x => x.RowId > 0)
                .ToList();

            var templateLabels = ResolveTemplateLabels(rows.Select(x => x.TemplateId).Where(x => x > 0).Distinct().ToList());

            foreach (var (rowId, templateId, actionCode) in rows)
            {
                var name = templateLabels.TryGetValue(templateId, out var template)
                    ? template
                    : $"#{templateId}";

                labels[rowId] = string.IsNullOrWhiteSpace(actionCode)
                    ? $"订阅：{name}"
                    : $"订阅：{name} · 动作：{actionCode}";
            }

            return labels;
        }

        /// <summary>模板ID → 展示名（Name 优先，其次 Code）</summary>
        private Dictionary<decimal, string> ResolveTemplateLabels(List<decimal> templateIds)
        {
            var result = new Dictionary<decimal, string>();
            if (templateIds.Count == 0)
            {
                return result;
            }

            try
            {
                var templates = Db.Queryable<SysMessageTemplate>()
                    .AllScopes()
                    .Where(x => templateIds.Contains(x.Id))
                    .Select(x => new SysMessageTemplate { Id = x.Id, Name = x.Name, Code = x.Code })
                    .ToList();

                foreach (var template in templates)
                {
                    if (template.Id <= 0)
                    {
                        continue;
                    }

                    var name = !string.IsNullOrWhiteSpace(template.Name) ? template.Name : template.Code;
                    if (!string.IsNullOrWhiteSpace(name))
                    {
                        result[template.Id] = name!;
                    }
                }
            }
            catch (Exception ex)
            {
                LogSaveHelper.LogSaveError(ex, "[降级] 垃圾站反查消息模板名称失败，本次展示回落成 ID");
            }

            return result;
        }

        /// <summary>订阅ID → 展示名（模板名称，模板已删时回落到 #ID）</summary>
        private Dictionary<decimal, string> ResolveSubscriptionLabels(List<decimal> subscriptionIds)
        {
            var result = new Dictionary<decimal, string>();
            if (subscriptionIds.Count == 0)
            {
                return result;
            }

            try
            {
                var subscriptions = Db.Queryable<SysMessageSubscription>()
                    .AllScopes()
                    .Where(x => subscriptionIds.Contains(x.Id))
                    .Select(x => new SysMessageSubscription
                    {
                        Id = x.Id,
                        TemplateId = x.TemplateId
                    })
                    .ToList();

                var templateNames = ResolveTemplateLabels(
                    subscriptions.Select(x => x.TemplateId).Where(x => x > 0).Distinct().ToList());

                foreach (var subscription in subscriptions)
                {
                    var name = templateNames.TryGetValue(subscription.TemplateId, out var templateName)
                        ? templateName
                        : (subscription.TemplateId > 0 ? $"#{subscription.TemplateId}" : null);

                    if (!string.IsNullOrWhiteSpace(name))
                    {
                        result[subscription.Id] = name!;
                    }
                }
            }
            catch (Exception ex)
            {
                // 降级：名字查不出来就回落到「订阅#ID」，列表本身不能因为换名失败而整体报错
                LogSaveHelper.LogSaveError(ex, "[降级] 垃圾站反查订阅名称失败，本次展示回落成订阅ID");
            }

            return result;
        }

        /// <summary>用户ID → 昵称 / 账号 / 工号（与列表页审计人、删除人同一套取值顺序）</summary>
        private Dictionary<decimal, string> ResolveUserLabels(HashSet<decimal> userIds)
        {
            var result = new Dictionary<decimal, string>();
            if (userIds.Count == 0)
            {
                return result;
            }

            try
            {
                var users = Db.Queryable<SysUser>()
                    .AllScopes()
                    .Where(x => userIds.Contains(x.Id))
                    .Select(x => new SysUser { Id = x.Id, NickName = x.NickName, UserName = x.UserName, UserCode = x.UserCode })
                    .ToList();

                foreach (var user in users)
                {
                    if (user.Id <= 0)
                    {
                        continue;
                    }

                    var name = !string.IsNullOrWhiteSpace(user.NickName)
                        ? user.NickName!
                        : (!string.IsNullOrWhiteSpace(user.UserName) ? user.UserName! : user.UserCode);

                    if (!string.IsNullOrWhiteSpace(name))
                    {
                        result[user.Id] = name!;
                    }
                }
            }
            catch (Exception ex)
            {
                LogSaveHelper.LogSaveError(ex, "[降级] 垃圾站反查用户昵称失败，本次展示回落成用户ID");
            }

            return result;
        }

        /// <summary>角色ID → 角色名称</summary>
        private Dictionary<decimal, string> ResolveRoleLabels(HashSet<decimal> roleIds)
        {
            var result = new Dictionary<decimal, string>();
            if (roleIds.Count == 0)
            {
                return result;
            }

            try
            {
                var roles = Db.Queryable<SysRole>()
                    .AllScopes()
                    .Where(x => roleIds.Contains(x.Id))
                    .Select(x => new SysRole { Id = x.Id, Name = x.Name })
                    .ToList();

                foreach (var role in roles)
                {
                    if (role.Id > 0 && !string.IsNullOrWhiteSpace(role.Name))
                    {
                        result[role.Id] = role.Name!;
                    }
                }
            }
            catch (Exception ex)
            {
                LogSaveHelper.LogSaveError(ex, "[降级] 垃圾站反查角色名称失败，本次展示回落成角色ID");
            }

            return result;
        }

        /// <summary>
        /// 导出当前筛选条件下的已删除数据（Excel）
        /// </summary>
        /// <remarks>
        /// <para>列固定为「模块名称 / 主键 / 内容 / 删除人 / 删除时间」，与弹窗里看到的列一一对应：
        /// 用户导出就是为了拿去找人核对或交给开发恢复，字段对不上等于白导。</para>
        /// <para>复用 <see cref="List"/> 的分页逻辑逐页取（每页 50 条、总量仍受 <see cref="MaxScanRows"/> 约束），
        /// 这样关键字过滤、租户范围、删除人回填只有一份实现，改一处两端同时生效。</para>
        /// <para>权限码 <c>ui_recycle:export</c> 在 <c>JwtHandler.CustomActionPermissions</c> 里显式登记。</para>
        /// </remarks>
        [HttpPost]
        public async Task<IActionResult> Export(UiRecycleQueryDto? request = null)
        {
            request ??= new UiRecycleQueryDto();

            var rows = new List<UiRecycleRowDto>();
            var pageIndex = 1;
            UiRecycleListOutDto? page;
            do
            {
                page = List(new UiRecycleQueryDto
                {
                    Entity = request.Entity,
                    Module = request.Module,
                    Keyword = request.Keyword,
                    PageIndex = pageIndex,
                    PageSize = MaxPageSize
                });

                if (!page.Enabled)
                {
                    throw Oops.Oh("垃圾站未开启，请先到「系统配置」打开开关。");
                }

                rows.AddRange(page.Items);
                pageIndex++;
            }
            while (pageIndex <= page.TotalPages);

            var moduleName = string.IsNullOrWhiteSpace(page.ModuleName) ? request.Entity : page.ModuleName;
            var data = rows.Select(x => new Dictionary<string, object>
            {
                ["模块名称"] = x.ModuleName ?? moduleName ?? string.Empty,
                ["主键"] = x.Id.ToString(CultureInfo.InvariantCulture),
                ["内容"] = x.Summary ?? string.Empty,
                ["删除人"] = string.IsNullOrWhiteSpace(x.DeletedBy) ? "—" : x.DeletedBy!,
                ["删除时间"] = (x.UpdatedTime ?? x.CreatedTime)?.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture) ?? string.Empty
            }).ToList();

            using var stream = new MemoryStream();
            await MiniExcel.SaveAsAsync(stream, data, excelType: ExcelType.XLSX, printHeader: true);

            var fileName = $"{moduleName}-垃圾站-{DateTime.Now:yyyyMMddHHmmss}.xlsx";
            return new FileContentResult(stream.ToArray(), ExcelContentType) { FileDownloadName = fileName };
        }

        /// <summary>Excel 的 Content-Type（浏览器据此直接用 Excel 打开下载文件）</summary>
        private const string ExcelContentType = "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet";

        /// <summary>
        /// 恢复选中的行：把 <c>ISDELETED</c> 改回 false
        /// </summary>
        /// <remarks>
        /// 逐条恢复而不是一条 UPDATE ... IN：撞上唯一索引（比如同一个编码还占着一条活动数据）时能精确报出是哪一条，
        /// 而不是整批失败、用户不知道哪条有问题。恢复不改 UPDATEDTIME/CREATEDTIME，尽量少动审计字段。
        /// </remarks>
        [HttpPost]
        public UiRecycleRestoreOutDto Restore(UiRecycleRestoreDto? request = null)
        {
            var scope = CurrentScope();
            var result = new UiRecycleRestoreOutDto();

            if (!RuntimeSettingHelper.ResolveRecycleBinEnabled(Db, scope))
            {
                throw Oops.Oh("垃圾站未开启，请先在「系统配置」里打开后再恢复。");
            }

            if (request?.Ids is null || request.Ids.Count == 0)
            {
                throw Oops.Oh("请先勾选要恢复的数据。");
            }

            var resolved = ResolveTable(request.Entity);
            var restored = 0;

            // 恢复走纯 ORM：造一个只带上「主键 + 租户 + 软删标记」的实体实例，
            // WHERE 用 WhereColumns(主键, 租户)，SET 只改软删标记列 —— 引号、布尔字面量、参数前缀都由
            // SqlSugar 按当前方言生成，代码里没有任何 SQL 文本。
            // 注意别用 UpdateableByObject(Type).SetColumns(...)：那条链路的动态表达式要求参数类型与实体属性
            // 完全一致（界面传 decimal、主键是 long 就直接 0 行且不报错），曾导致「点了恢复没反应」。
            var idProperty = resolved.EntityType.GetProperty(resolved.Properties[resolved.IdColumn]);
            var tenantProperty = resolved.TenantProperty;
            var deletedProperty = resolved.EntityType.GetProperty(resolved.Properties[resolved.DeletedColumn]);

            if (idProperty is null || deletedProperty is null
                || (resolved.IsTenantScoped && tenantProperty is null))
            {
                throw Oops.Oh($"实体「{resolved.EntityName}」缺少主键/租户/软删属性，不能用垃圾站恢复。");
            }

            foreach (var id in request.Ids.Distinct())
            {
                try
                {
                    var entity = Activator.CreateInstance(resolved.EntityType);
                    if (entity is null)
                    {
                        result.Messages.Add($"{id}：无法创建实体「{resolved.EntityName}」的实例");
                        continue;
                    }

                    idProperty.SetValue(entity, CoerceId(id, idProperty.PropertyType));
                    if (resolved.IsTenantScoped)
                    {
                        tenantProperty!.SetValue(entity, scope);
                    }

                    deletedProperty.SetValue(entity, false);

                    // 平台级表只按主键定位（它没有"当前租户"这一维）；租户隔离表再加租户列，避免越权恢复别家的行
                    var affected = resolved.IsTenantScoped
                        ? Db.UpdateableByObject(entity)
                            .AS(resolved.Table)
                            .WhereColumns(idProperty.Name, tenantProperty!.Name)
                            .UpdateColumns(deletedProperty.Name)
                            .ExecuteCommand()
                        : Db.UpdateableByObject(entity)
                            .AS(resolved.Table)
                            .WhereColumns(idProperty.Name)
                            .UpdateColumns(deletedProperty.Name)
                            .ExecuteCommand();

                    if (affected > 0)
                    {
                        restored++;
                    }
                    else
                    {
                        result.Messages.Add($"{id}：没有恢复到（可能已被别人恢复，或不属于本租户）");
                    }
                }
                catch (Exception ex)
                {
                    // 唯一索引冲突最常见：活动数据里已有同编码的行
                    result.Messages.Add($"{id}：{ShortMessage(ex)}");
                }
            }

            result.Restored = restored;
            result.Failed = request.Ids.Distinct().Count() - restored;
            return result;
        }

        /// <summary>
        /// 永久删除选中的行：直接物理删除，删掉之后垃圾站里也不会再出现
        /// </summary>
        /// <remarks>
        /// 只删「垃圾站里能看到的行」：先用与 <see cref="List"/> 完全相同的查询确认这些主键确实属于当前作用域
        /// 且已被软删除，再按主键物理删除 —— 别家租户的主键、或者已经恢复的活动行都不会被误删。
        /// 物理删除不经过软删过滤器（它只作用于 Queryable），所以 <c>DeleteableByObject</c> 是真删。
        /// </remarks>
        [HttpPost]
        public UiRecyclePurgeOutDto Purge(UiRecycleRestoreDto? request = null)
        {
            var scope = CurrentScope();
            var result = new UiRecyclePurgeOutDto();

            if (!RuntimeSettingHelper.ResolveRecycleBinEnabled(Db, scope))
            {
                throw Oops.Oh("垃圾站未开启，请先在「系统配置」里打开后再永久删除。");
            }

            if (request?.Ids is null || request.Ids.Count == 0)
            {
                throw Oops.Oh("请先勾选要永久删除的数据。");
            }

            var resolved = ResolveTable(request.Entity);

            // 可见性校验复用 List 的查询：垃圾站看不到的行一律不允许永久删除。
            // 这里要一次拿到全部可见行，所以把每页条数顶到扫描上限（默认 10 条只够一页，跨页勾选会误判「不可见」）。
            var visibleIds = List(new UiRecycleQueryDto { Entity = resolved.EntityName, PageIndex = 1, PageSize = MaxScanRows })
                .Items.Select(x => x.Id)
                .ToHashSet();

            var idProperty = resolved.EntityType.GetProperty(resolved.Properties[resolved.IdColumn]);
            if (idProperty is null)
            {
                throw Oops.Oh($"实体「{resolved.EntityName}」的主键列没有映射到属性，不能用垃圾站永久删除。");
            }

            var purged = 0;
            foreach (var id in request.Ids.Distinct())
            {
                if (!visibleIds.Contains(id))
                {
                    result.Messages.Add($"{id}：不属于当前作用域或已被永久删除");
                    continue;
                }

                try
                {
                    var entity = Activator.CreateInstance(resolved.EntityType);
                    if (entity is null)
                    {
                        result.Messages.Add($"{id}：无法创建实体「{resolved.EntityName}」的实例");
                        continue;
                    }

                    idProperty.SetValue(entity, CoerceId(id, idProperty.PropertyType));

                    var affected = Db.DeleteableByObject(entity).ExecuteCommand();
                    if (affected > 0)
                    {
                        purged++;
                    }
                    else
                    {
                        result.Messages.Add($"{id}：没有删除到（可能已被别人永久删除）");
                    }
                }
                catch (Exception ex)
                {
                    result.Messages.Add($"{id}：{ShortMessage(ex)}");
                }
            }

            result.Purged = purged;
            result.Failed = request.Ids.Distinct().Count() - purged;
            return result;
        }

        /// <summary>
        /// 打开 / 关闭当前作用域的垃圾站（写 SYS_CONFIG 的 sys.recycle 行）
        /// </summary>
        [HttpPost]
        public UiRecycleStatusOutDto SetEnabled(UiRecycleSwitchDto? request = null)
        {
            var scope = CurrentScope();
            var value = request?.Enabled == true ? "1" : "0";

            var existing = Db.Queryable<SysConfig>()
                .ForPlatform()
                .Where(x => !x.IsDeleted && x.TenantId == scope && x.Code == RuntimeSettingHelper.RecycleBinCode)
                .First();

            if (existing is null)
            {
                Db.Insertable(new SysConfig
                {
                    Id = YitIdHelper.NextId(),
                    Code = RuntimeSettingHelper.RecycleBinCode,
                    Name = RuntimeSettingHelper.RecycleBinName,
                    Value = value,
                    TenantId = scope,
                    OrgId = 0,
                    IsDeleted = false,
                    IsEnabled = true,
                    CreatedId = HttpContextHelper.UserId
                }).ExecuteCommand();
            }
            else
            {
                existing.Value = value;
                existing.IsEnabled = true;
                // 按主键更新两列：不整行回写，避免把审计字段一起改掉
                Db.Updateable(existing).UpdateColumns(x => new { x.Value, x.IsEnabled }).ExecuteCommand();
            }

            // 30 秒缓存要立刻失效，否则刚打开开关网格还看不到入口
            RuntimeSettingHelper.Invalidate();

            return new UiRecycleStatusOutDto { Enabled = value == "1", Scope = scope };
        }

        /// <summary>
        /// 当前作用域：租户身份固定本租户；平台身份 PLATFORM（平台「基础数据」页按 X-Act-Tenant 走模板租户）
        /// </summary>
        private static string CurrentScope()
        {
            var isPlatformUser = App.User?.HasClaim(TokenEnum.IsPlatformUser, "true") ?? false;
            if (!isPlatformUser)
            {
                var tenantCode = HttpContextHelper.TenantId;
                if (string.IsNullOrWhiteSpace(tenantCode))
                {
                    throw Oops.Oh("当前登录身份没有租户上下文，无法使用垃圾站。");
                }

                return tenantCode!;
            }

            var actTenant = HttpContextHelper.ActTenantId;
            return string.IsNullOrWhiteSpace(actTenant) ? "PLATFORM" : actTenant!;
        }

        /// <summary>
        /// 实体名 → 真实表名 / 主键列 / 软删列 / 租户列 / 审计列 / 「数据库列名 → 实体属性名」映射
        /// </summary>
        private RecycleTarget ResolveTable(string? entityName)
        {
            var entityType = ResolveEntityType(entityName);
            var entityInfo = Db.EntityMaintenance.GetEntityInfo(entityType);

            // 数据库里真实的大小写：实体上的 DbTableName 可能与库里的表名大小写不一致
            var table = Db.DbMaintenance.GetTableInfoList(false)
                .FirstOrDefault(x => string.Equals(x.Name, entityInfo.DbTableName, StringComparison.OrdinalIgnoreCase))
                ?.Name ?? entityInfo.DbTableName;

            var columns = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (var column in Db.DbMaintenance.GetColumnInfosByTableName(table, false))
            {
                columns[column.DbColumnName] = column.DbColumnName;
            }

            // ORM 的动态条件认的是**属性名**，不是列名（两者多数时候同名，映射改过就不同名）。
            // 有些实体列没有 DbColumnName（只用于展示/计算的属性），这类跳过——写进字典会撞 null key。
            var properties = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (var column in entityInfo.Columns)
            {
                if (string.IsNullOrWhiteSpace(column.DbColumnName)
                    || string.IsNullOrWhiteSpace(column.PropertyName))
                {
                    continue;
                }

                properties[column.DbColumnName] = column.PropertyName;
            }

            string Require(string name)
            {
                if (!columns.TryGetValue(name, out var real))
                {
                    throw Oops.Oh($"实体「{entityType.Name}」不是软删除实体（没有 {name} 列），不能用垃圾站恢复。");
                }

                return real;
            }

            columns.TryGetValue("createdtime", out var created);
            columns.TryGetValue("updatedtime", out var updated);

            var idColumn = Require("id");
            var idProperty = entityInfo.Columns
                                 .FirstOrDefault(x => string.Equals(x.DbColumnName, idColumn, StringComparison.OrdinalIgnoreCase))
                                 ?? throw Oops.Oh($"实体「{entityType.Name}」的主键列没有映射到属性，不能用垃圾站恢复。");

            // 「租户隔离表」= 行归属于某个租户，查询/恢复必须带 TENANTID = 当前作用域。
            // 平台级表（典型是 SYS_TENANT 自己：TENANTID 存的是租户编码本身）不属于任何登录租户，
            // 按作用域过滤会让平台删掉的租户在垃圾站里永远查不到（用户报的「只有两条数据」）。
            var isTenantScoped = !typeof(SysTenant).IsAssignableFrom(entityType);
            var tenantColumn = columns.TryGetValue("tenantid", out var tenantReal) ? tenantReal : null;

            if (isTenantScoped && tenantColumn is null)
            {
                throw Oops.Oh($"实体「{entityType.Name}」不是租户隔离表（没有 tenantid 列），不能用垃圾站恢复。");
            }

            return new RecycleTarget(
                entityType,
                entityType.Name,
                table,
                columns,
                properties,
                idColumn,
                tenantColumn,
                Require("isdeleted"),
                created,
                updated,
                idProperty.PropertyInfo.PropertyType,
                isTenantScoped);
        }

        /// <summary>垃圾站要操作的实体：表名、列名、数据库列名 → 实体属性名（ORM 动态条件用）、主键类型、是否租户隔离</summary>
        private sealed record RecycleTarget(
            Type EntityType,
            string EntityName,
            string Table,
            Dictionary<string, string> Columns,
            Dictionary<string, string> Properties,
            string IdColumn,
            string? TenantColumn,
            string DeletedColumn,
            string? CreatedColumn,
            string? UpdatedColumn,
            Type IdPropertyType,
            bool IsTenantScoped)
        {
            /// <summary>租户列对应的实体属性（没有 tenantid 列时为 null）</summary>
            public System.Reflection.PropertyInfo? TenantProperty
                => TenantColumn is null ? null : EntityType.GetProperty(Properties[TenantColumn]);
        }

        // ---- 主键值转换：List/Restore 都不再手写 SQL，方言差异由 SqlSugar 负责 ----

        /// <summary>
        /// 把界面传上来的 decimal 主键转成实体主键属性的类型：
        /// 长整型主键（雪花 ID）在 PostgreSQL 上是 bigint，直接拿 decimal 去比会因类型不匹配查不到行，
        /// Oracle 上更会因为隐式转换规则不同直接报错，所以这里按属性类型显式转换。
        /// </summary>
        private static object CoerceId(decimal id, Type propertyType)
        {
            var target = Nullable.GetUnderlyingType(propertyType) ?? propertyType;
            if (target.IsInstanceOfType(id))
            {
                return id;
            }

            return target == typeof(string)
                ? id.ToString(CultureInfo.InvariantCulture)
                : Convert.ChangeType(id, target, CultureInfo.InvariantCulture);
        }

        /// <summary>按实体类名在 *.Model.dll 里找类型（只认软删除实体）</summary>
        private static Type ResolveEntityType(string? entityName)
        {
            if (string.IsNullOrWhiteSpace(entityName))
            {
                throw Oops.Oh("没有指定要恢复的实体。");
            }

            foreach (var assembly in ModelAssemblyLoader.GetModelAssemblies())
            {
                try
                {
                    var matched = assembly.GetTypes().FirstOrDefault(x =>
                        x.IsClass && !x.IsAbstract
                        && string.Equals(x.Name, entityName.Trim(), StringComparison.OrdinalIgnoreCase)
                        && typeof(BaseEntity).IsAssignableFrom(x));

                    if (matched is not null)
                    {
                        return matched;
                    }
                }
                catch (System.Reflection.ReflectionTypeLoadException)
                {
                    // 个别类型加载失败不影响其它类型
                }
            }

            throw Oops.Oh($"找不到实体类「{entityName}」。");
        }

        private static decimal ToDecimal(object? value)
            => value is null || value is System.DBNull ? 0m : Convert.ToDecimal(value);

        private static DateTime? ToDateTime(object? value)
            => value is null || value is System.DBNull ? null : Convert.ToDateTime(value);

        private static string ShortMessage(Exception ex)
        {
            var message = ex.InnerException?.Message ?? ex.Message;
            return message.Length <= 200 ? message : message[..200] + "…";
        }
    }
}
