using BaseCore.DBCore.Method;
using BaseCore.DBCore.Model;
using LogHelper;
using SqlSugar;
using Yitter.IdGenerator;

namespace BaseCore.DBCore.Domain;

/// <summary>
/// 消息中心种子：租户/平台菜单、内置模板、渠道默认行。
/// </summary>
/// <remarks>
/// <para>菜单不走 <c>InitSysMenu()</c>/<c>InitPlatMenu()</c>：那两份清单的节点数被
/// <c>BaseCore.Tests/SeedContractTests.cs</c> 与 <c>BaseCore.SelfTest</c> 断言（39 个），
/// 消息中心是后加模块，按「幂等补齐」处理（与「导入配置」「运维管理」同一套路）。</para>
/// <para>必须排在 <c>TenantInitService.EnsureTenantAdminMenus</c> 之前调用，否则超管角色拿不到新菜单授权。</para>
/// </remarks>
public static partial class DBSeedService
{
    /// <summary>渠道配置行的编码前缀（与消息中心运行期的 <c>msg.channel.{枚举值}</c> 一致）。</summary>
    public const string MessageChannelCodePrefix = "msg.channel.";

    /// <summary>平台兜底行的租户标识。</summary>
    public const string MessagePlatformTenant = "PLATFORM";

    /// <summary>内置模板（平台兜底行，租户可覆盖同 Code 的版本）。</summary>
    /// <remarks>
    /// 最后一段是「按钮动作」权限码：配了它，对应按钮执行成功后框架会自动发通知（<c>BaseServiceT</c> 钩子），
    /// 业务代码不用写模板编号；参数取自实体字段（camelCase 属性名，如 {name}/{code}）。
    /// 模板不再有「主题编码」——订阅/派发都按 <c>TemplateId</c> + 按钮动作走。
    /// </remarks>
    private static readonly (string Code, string Name, string Title, string Content, string Category, string? LinkPath, string? LinkQuery, string? Params, string? Action)[] MessageTemplates =
    [
        ("msg.notice", "通用通知", "{title}", "{content}", "通用", null, null, "title,content", null),
        ("msg.todo", "待办提醒", "待办提醒：{title}", "{content}\n处理人：{receiverName}\n时间：{now}", "待办", null, null, "title,content", null),
        ("msg.alert", "异常告警", "异常告警：{title}", "{content}", "告警", null, null, "title,content", null),
        ("msg.tenant.audit", "新增租户待审核", "有要审核的新增租户 {name}",
            "租户 {name}（租户编号 {code}）已提交入驻申请，请及时审核。", "审核",
            "/admin/plat/tenant-audit", "code={code}", "name,code", "sys_tenant:add"),
        ("msg.job.failed", "定时任务执行失败", "任务执行失败：{jobName}",
            "任务 {jobName}（{jobCode}）执行失败：{message}", "告警", null, null, "jobName,jobCode,message", null)
    ];

    /// <summary>
    /// 内置模板额外绑定的按钮动作（第一个永远是模板清单里那个 <c>Action</c>）。
    /// </summary>
    /// <remarks>
    /// 「新增租户」有两个入口、两套按钮权限码：平台端「租户管理 → 新增」是 <c>plat_tenant:add</c>，
    /// 租户资料页是 <c>sys_tenant:add</c>（<c>BaseServiceT.NotificationActionCode</c> 按入口发不同的码）。
    /// 内置模板两个都绑，才不用管租户是从哪一边建的。多动作存 <c>ActionCodes</c>（JSON 数组），
    /// 派发时 <c>MessageActionCodes.Matches</c> 任一命中即可。
    /// </remarks>
    private static readonly Dictionary<string, string[]> TemplateExtraActions = new(StringComparer.OrdinalIgnoreCase)
    {
        ["msg.tenant.audit"] = ["plat_tenant:add"]
    };

    /// <summary>取某条内置模板要绑定的全部按钮动作（首个 = 主表 <c>ActionCode</c>）。</summary>
    private static List<string> ResolveTemplateActions(string templateCode, string? action)
    {
        var actions = new List<string>();
        if (!string.IsNullOrWhiteSpace(action))
        {
            actions.Add(action.Trim());
        }

        if (TemplateExtraActions.TryGetValue(templateCode, out var extra))
        {
            foreach (var code in extra)
            {
                var value = code?.Trim();
                if (!string.IsNullOrWhiteSpace(value)
                    && !actions.Contains(value, StringComparer.OrdinalIgnoreCase))
                {
                    actions.Add(value);
                }
            }
        }

        return actions;
    }

    /// <summary>把动作列表序列化成 <c>ActionCodes</c>（JSON 数组；只有一个动作时返回 null，库里保持 NULL）。</summary>
    private static string? JoinActionCodes(IReadOnlyList<string> actions)
        => actions.Count <= 1 ? null : "[" + string.Join(",", actions.Select(x => "\"" + x + "\"")) + "]";

    /// <summary>拆主表缓存的动作码（<c>ActionCode</c> + <c>ActionCodes</c>，JSON 数组或逗号/分号分隔），与 <c>DBInit.Schema</c> 同口径。</summary>
    private static List<string> SplitTemplateActionCodes(string? actionCode, string? actionCodes)
    {
        var list = new List<string>();

        void Add(string? value)
        {
            var code = value?.Trim().Trim('"', '\'').Trim();
            if (!string.IsNullOrWhiteSpace(code) && !list.Contains(code, StringComparer.OrdinalIgnoreCase))
            {
                list.Add(code);
            }
        }

        Add(actionCode);
        if (!string.IsNullOrWhiteSpace(actionCodes))
        {
            var text = actionCodes.Trim();
            if (text.StartsWith('[') && text.EndsWith(']'))
            {
                text = text[1..^1];
            }

            foreach (var item in text.Split([',', ';', '\n', '\r'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            {
                Add(item);
            }
        }

        return list;
    }

    /// <summary>渠道默认行（平台兜底）：站内默认开启，其它渠道需要管理员填配置后再启用。</summary>
    private static readonly (int Channel, string Code, string Name, bool Enabled)[] MessageChannels =    [
        (0, "internal", "站内信", true),
        (1, "wecom", "企业微信", false),
        (2, "feishu", "飞书", false),
        (3, "dingtalk", "钉钉", false),
        (4, "sms", "短信", false),
        (5, "email", "邮件", false)
    ];

    /// <summary>
    /// 补齐租户侧「消息中心」菜单（目录 + 3 个页签 + 按钮），幂等。
    /// </summary>
    /// <returns>本次新增/恢复/校正的行数。</returns>
    public static int EnsureMessageCenterMenus(ISqlSugarClient db)
    {
        if (!db.DbMaintenance.IsAnyTable("SYS_TENANT", false) || !db.DbMaintenance.IsAnyTable("SYS_MENU", false))
        {
            return 0;
        }

        var tenantIds = db.Queryable<SysTenant>()
            .IgnoreAllFilters()
            .Where(x => !x.IsDeleted)
            .Select(x => x.TenantId)
            .ToList()
            .Where(x => !string.IsNullOrWhiteSpace(x))
            .Select(x => x!.Trim())
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();

        if (tenantIds.Count == 0)
        {
            return 0;
        }

        // 早期版本用的菜单编码超过 sys_menu.code 的 varchar(20) 上限（PostgreSQL 22001），这里物理清掉，按新编码重建。
        var legacyCodes = new[]
        {
            "sys_message_template", "sys_message_template_list", "sys_message_template_add",
            "sys_message_template_upd", "sys_message_template_del", "sys_message_channel_list",
            "sys_message_channel_upd", "sys_message_subscription", "sys_message_subscription_list",
            "sys_message_subscription_add", "sys_message_subscription_upd", "sys_message_subscription_del",
            "sys_message_log", "sys_message_log_list", "sys_message_log_upd"
        };
        db.Deleteable<SysMenu>().Where(x => legacyCodes.Contains(x.Code)).ExecuteCommand();

        var menus = db.Queryable<SysMenu>().IgnoreAllFilters().ToList();
        var nextId = GetNextMenuId(db, "sys_menu");
        var added = 0;

        foreach (var tenantId in tenantIds)
        {
            var group = EnsureMenuRow(db, menus, ref nextId, tenantId, 0, "msg", "消息中心", null,
                "fa-solid fa-comments", SysMenuEnum.Menu, 60, null, "消息模板、订阅与发送日志", ref added);

            // 分组顺序也要就地校正：老库里首次种下的 60 会一直留着，消息中心就永远排在侧边栏最后。
            if (group.OrderNo != 4)
            {
                db.Updateable<SysMenu>().SetColumns(x => x.OrderNo == 4).Where(x => x.Id == group.Id).ExecuteCommand();
                group.OrderNo = 4;
            }

            var templateTab = EnsureMenuRow(db, menus, ref nextId, tenantId, group.Id, "sys_msg_tpl", "消息模板",
                "/sys/message/template", "fa-solid fa-file-lines", SysMenuEnum.Tab, 1,
                "ui_message_template:list", "维护消息模板与内置参数占位符", ref added);
            EnsureMenuRow(db, menus, ref nextId, tenantId, templateTab.Id, "sys_msg_tpl_list", "列表",
                null, null, SysMenuEnum.Button, 1, "ui_message_template:list", null, ref added);
            EnsureMenuRow(db, menus, ref nextId, tenantId, templateTab.Id, "sys_msg_tpl_add", "新增",
                null, null, SysMenuEnum.Button, 2, "ui_message_template:add", null, ref added);
            EnsureMenuRow(db, menus, ref nextId, tenantId, templateTab.Id, "sys_msg_tpl_upd", "修改",
                null, null, SysMenuEnum.Button, 3, "ui_message_template:upd", null, ref added);
            EnsureMenuRow(db, menus, ref nextId, tenantId, templateTab.Id, "sys_msg_tpl_del", "删除",
                null, null, SysMenuEnum.Button, 4, "ui_message_template:del", null, ref added);
            // 渠道配置挂在「租户配置」页的卡片上，但权限码要有菜单按钮节点才授得出去。
            EnsureMenuRow(db, menus, ref nextId, tenantId, templateTab.Id, "sys_msg_ch_list", "渠道配置查看",
                null, null, SysMenuEnum.Button, 5, "ui_message_channel:list", null, ref added);
            EnsureMenuRow(db, menus, ref nextId, tenantId, templateTab.Id, "sys_msg_ch_upd", "渠道配置保存",
                null, null, SysMenuEnum.Button, 6, "ui_message_channel:upd", null, ref added);

            var subscriptionTab = EnsureMenuRow(db, menus, ref nextId, tenantId, group.Id, "sys_msg_sub", "消息订阅",
                "/sys/message/subscription", "fa-solid fa-bell", SysMenuEnum.Tab, 2,
                "ui_message_subscription:list", "用户/角色订阅的消息主题与接收渠道", ref added);
            EnsureMenuRow(db, menus, ref nextId, tenantId, subscriptionTab.Id, "sys_msg_sub_list", "列表",
                null, null, SysMenuEnum.Button, 1, "ui_message_subscription:list", null, ref added);
            EnsureMenuRow(db, menus, ref nextId, tenantId, subscriptionTab.Id, "sys_msg_sub_add", "新增",
                null, null, SysMenuEnum.Button, 2, "ui_message_subscription:add", null, ref added);
            EnsureMenuRow(db, menus, ref nextId, tenantId, subscriptionTab.Id, "sys_msg_sub_upd", "修改",
                null, null, SysMenuEnum.Button, 3, "ui_message_subscription:upd", null, ref added);
            EnsureMenuRow(db, menus, ref nextId, tenantId, subscriptionTab.Id, "sys_msg_sub_del", "删除",
                null, null, SysMenuEnum.Button, 4, "ui_message_subscription:del", null, ref added);

            // 需求：消息发送日志放「日志管理」下，和操作日志、接口访问日志并排；没有该分组时才留在消息中心下。
            var logGroup = menus.FirstOrDefault(x => x.TenantId == tenantId && x.Code == "log" && !x.IsDeleted);
            var logParentId = logGroup?.Id ?? group.Id;
            var logTab = EnsureMenuRow(db, menus, ref nextId, tenantId, logParentId, "sys_msg_log", "消息发送日志",
                "/sys/message/log", "fa-solid fa-paper-plane", SysMenuEnum.Tab, 4,
                "ui_message_log:list", "消息发送状态、异常重试与死信", ref added);
            if (logTab.MstId != logParentId)
            {
                db.Updateable<SysMenu>().SetColumns(x => x.MstId == logParentId).Where(x => x.Id == logTab.Id).ExecuteCommand();
                logTab.MstId = logParentId;
            }
            if (logTab.OrderNo != 4)
            {
                db.Updateable<SysMenu>().SetColumns(x => x.OrderNo == 4).Where(x => x.Id == logTab.Id).ExecuteCommand();
                logTab.OrderNo = 4;
            }
            EnsureMenuRow(db, menus, ref nextId, tenantId, logTab.Id, "sys_msg_log_list", "列表",
                null, null, SysMenuEnum.Button, 1, "ui_message_log:list", null, ref added);
            EnsureMenuRow(db, menus, ref nextId, tenantId, logTab.Id, "sys_msg_log_upd", "重试",
                null, null, SysMenuEnum.Button, 2, "ui_message_log:upd", null, ref added);
        }

        // 「人工转死信」已下线：按钮名从「重试/转死信」改成「重试」。EnsureMenuRow 只在缺行时插入，
        // 老库那行名字不会自己变，这里幂等纠一次（跨租户一条 UPDATE，名字已是「重试」就不命中）。
        db.Updateable<SysMenu>()
            .SetColumns(x => x.Name == "重试")
            .Where(x => x.Code == "sys_msg_log_upd" && (x.Name == null || x.Name != "重试"))
            .ExecuteCommand();

        if (added > 0)
        {
            LogSaveHelper.LogSysData($"补齐「消息中心」租户菜单 +{added} 条", "DBSeed");
        }

        return added;
    }

    /// <summary>
    /// 补齐平台侧「消息中心」菜单（目录 + 3 个页签 + 按钮），幂等。
    /// </summary>
    public static int EnsurePlatformMessageCenterMenus(ISqlSugarClient db)
    {
        if (!db.DbMaintenance.IsAnyTable("PLAT_MENU", false))
        {
            return 0;
        }

        var menus = db.Queryable<PlatMenu>().IgnoreAllFilters().ToList();
        var nextId = GetNextMenuId(db, "PLAT_MENU");
        var added = 0;

        // 消息中心挂在「平台管理」下（挂在顶层时侧边栏排在最后，平台管理员经常找不到）；
        // 发送日志与租户侧一致，挂到「日志管理」下。
        var sysGroup = menus.FirstOrDefault(x => x.TenantId == MessagePlatformTenant
            && string.Equals(x.Code, "plat_sys", StringComparison.OrdinalIgnoreCase) && !x.IsDeleted);
        var logGroup = menus.FirstOrDefault(x => x.TenantId == MessagePlatformTenant
            && string.Equals(x.Code, "plat_log", StringComparison.OrdinalIgnoreCase) && !x.IsDeleted);
        var sysGroupId = sysGroup?.Id ?? 0;
        var logGroupId = logGroup?.Id ?? 0;

        var group = EnsurePlatMenuRow(db, menus, ref nextId, sysGroupId, "plat_msg", "消息中心", null,
            "fa-solid fa-comments", SysMenuEnum.Menu, 8, null, "平台消息模板与订阅", ref added);
        if (group.MstId != sysGroupId)
        {
            db.Updateable<PlatMenu>().SetColumns(x => x.MstId == sysGroupId).Where(x => x.Id == group.Id).ExecuteCommand();
            group.MstId = sysGroupId;
        }
        // 「平台管理」下的页签顺序：老库里首次种在顶层时 OrderNo=90，改挂后也要挪到配置/应用配置之间。
        if (group.OrderNo != 5)
        {
            db.Updateable<PlatMenu>().SetColumns(x => x.OrderNo == 5).Where(x => x.Id == group.Id).ExecuteCommand();
            group.OrderNo = 5;
        }

        var templateTab = EnsurePlatMenuRow(db, menus, ref nextId, group.Id, "plat_msg_template", "消息模板",
            "/plat/message/template", "fa-solid fa-file-lines", SysMenuEnum.Tab, 1,
            "ui_message_template:list", "平台内置模板与租户覆盖模板", ref added);
        var templateButtons = new List<PlatMenu>
        {
            EnsurePlatMenuRow(db, menus, ref nextId, templateTab.Id, "plat_msg_template_list", "列表",
                null, null, SysMenuEnum.Button, 1, "ui_message_template:list", null, ref added),
            EnsurePlatMenuRow(db, menus, ref nextId, templateTab.Id, "plat_msg_template_add", "新增",
                null, null, SysMenuEnum.Button, 2, "ui_message_template:add", null, ref added),
            EnsurePlatMenuRow(db, menus, ref nextId, templateTab.Id, "plat_msg_template_upd", "修改",
                null, null, SysMenuEnum.Button, 3, "ui_message_template:upd", null, ref added),
            EnsurePlatMenuRow(db, menus, ref nextId, templateTab.Id, "plat_msg_template_del", "删除",
                null, null, SysMenuEnum.Button, 4, "ui_message_template:del", null, ref added),
            EnsurePlatMenuRow(db, menus, ref nextId, templateTab.Id, "plat_msg_channel_list", "渠道配置查看",
                null, null, SysMenuEnum.Button, 5, "ui_message_channel:list", null, ref added),
            EnsurePlatMenuRow(db, menus, ref nextId, templateTab.Id, "plat_msg_channel_upd", "渠道配置保存",
                null, null, SysMenuEnum.Button, 6, "ui_message_channel:upd", null, ref added)
        };

        var subscriptionTab = EnsurePlatMenuRow(db, menus, ref nextId, group.Id, "plat_msg_subscription", "消息订阅",
            "/plat/message/subscription", "fa-solid fa-bell", SysMenuEnum.Tab, 2,
            "ui_message_subscription:list", "所有租户用户与平台用户的消息订阅", ref added);
        var subscriptionButtons = new List<PlatMenu>
        {
            EnsurePlatMenuRow(db, menus, ref nextId, subscriptionTab.Id, "plat_msg_subscription_list", "列表",
                null, null, SysMenuEnum.Button, 1, "ui_message_subscription:list", null, ref added),
            EnsurePlatMenuRow(db, menus, ref nextId, subscriptionTab.Id, "plat_msg_subscription_add", "新增",
                null, null, SysMenuEnum.Button, 2, "ui_message_subscription:add", null, ref added),
            EnsurePlatMenuRow(db, menus, ref nextId, subscriptionTab.Id, "plat_msg_subscription_upd", "修改",
                null, null, SysMenuEnum.Button, 3, "ui_message_subscription:upd", null, ref added),
            EnsurePlatMenuRow(db, menus, ref nextId, subscriptionTab.Id, "plat_msg_subscription_del", "删除",
                null, null, SysMenuEnum.Button, 4, "ui_message_subscription:del", null, ref added)
        };

        var logParentId = logGroupId > 0 ? logGroupId : group.Id;
        var logTab = EnsurePlatMenuRow(db, menus, ref nextId, logParentId, "plat_msg_log", "消息发送日志",
            "/plat/message/log", "fa-solid fa-paper-plane", SysMenuEnum.Tab, 4,
            "ui_message_log:list", "所有租户的消息发送状态与失败原因", ref added);
        if (logTab.MstId != logParentId)
        {
            db.Updateable<PlatMenu>().SetColumns(x => x.MstId == logParentId).Where(x => x.Id == logTab.Id).ExecuteCommand();
            logTab.MstId = logParentId;
        }

        var logButtons = new List<PlatMenu>
        {
            EnsurePlatMenuRow(db, menus, ref nextId, logTab.Id, "plat_msg_log_list", "列表",
                null, null, SysMenuEnum.Button, 1, "ui_message_log:list", null, ref added),
            EnsurePlatMenuRow(db, menus, ref nextId, logTab.Id, "plat_msg_log_upd", "重试",
                null, null, SysMenuEnum.Button, 2, "ui_message_log:upd", null, ref added)
        };

        // 与租户侧同一口径：「人工转死信」下线后按钮名只剩「重试」，老库那行名字幂等纠一次。
        db.Updateable<PlatMenu>()
            .SetColumns(x => x.Name == "重试")
            .Where(x => x.Code == "plat_msg_log_upd" && (x.Name == null || x.Name != "重试"))
            .ExecuteCommand();

        // 平台超管取全部菜单（不看授权行）；其它平台角色要能在「角色授权」里看到并勾选这几棵新菜单，
        // 所以给所有平台角色补上**页签**行。按钮行不在这里一把梭地授给所有人——
        // 「谁能改模板/渠道/订阅」已经由 PlatRoleSeeds（审计员只读、运营人员可维护）按角色口径下发，
        // 全授等于把审计员也变成可写角色。自定义角色由管理员在「角色授权」里自行勾选。
        var messageMenus = new List<PlatMenu> { group, templateTab, subscriptionTab, logTab };
        var messageMenuIds = messageMenus.Select(x => x.Id).Distinct().ToList();
        var roles = db.Queryable<PlatRole>().IgnoreAllFilters().Where(x => !x.IsDeleted).ToList();
        foreach (var role in roles)
        {
            GrantPlatMenus(db, role.Id, messageMenuIds, role.Code ?? MessagePlatformTenant);
        }

        if (added > 0)
        {
            LogSaveHelper.LogSysData($"补齐「消息中心」平台菜单 +{added} 条", "DBSeed");
        }

        return added;
    }

    /// <summary>
    /// 补齐内置消息模板（平台兜底行，幂等）。
    /// </summary>
    public static int EnsureMessageTemplates(ISqlSugarClient db)
    {
        if (!db.DbMaintenance.IsAnyTable("SYS_MESSAGE_TEMPLATE", false))
        {
            return 0;
        }

        var existing = db.Queryable<SysMessageTemplate>()
            .IgnoreAllFilters()
            .Where(x => x.TenantId == MessagePlatformTenant)
            .ToList();

        var added = 0;

        foreach (var seed in MessageTemplates)
        {
            // 多动作模板：主表 ActionCode 存首个、ActionCodes 存全部，子表逐条落行。
            var actions = ResolveTemplateActions(seed.Code, seed.Action);
            var row = existing.FirstOrDefault(x => string.Equals(x.Code, seed.Code, StringComparison.OrdinalIgnoreCase));
            if (row is not null)
            {
                // 内置模板的按钮动作「以代码为准」但**不抹掉界面上额外绑的**：
                // 模板页允许编辑内置模板的动作，整份覆盖会让用户自己绑的按钮动作每次重启都被清掉
                // （2026-11-14「给新增租户待审核绑了 plat_tenant:del，删除租户却收不到通知」就是被覆盖过）。
                // 做法：种子的码在前，库里已有的码追加在后，重复忽略。
                var merged = new List<string>(actions);
                foreach (var code in SplitTemplateActionCodes(row.ActionCode, row.ActionCodes))
                {
                    if (!merged.Contains(code, StringComparer.OrdinalIgnoreCase))
                    {
                        merged.Add(code);
                    }
                }

                actions = merged;

                if (row.IsDeleted)
                {
                    db.Updateable<SysMessageTemplate>()
                        .SetColumns(x => new SysMessageTemplate { IsDeleted = false, IsEnabled = true })
                        .Where(x => x.Id == row.Id)
                        .ExecuteCommand();
                    added++;
                }

                // 内置模板的文案/动作绑定以代码为准：老库里的系统行每次启动就地校正，
                // 否则改了模板文字或按钮动作，演示库/存量库永远停在旧版本。
                if (row.IsSystem)
                {
                    db.Updateable<SysMessageTemplate>()
                        .SetColumns(x => new SysMessageTemplate
                        {
                            Name = seed.Name,
                            TitleTemplate = seed.Title,
                            ContentTemplate = seed.Content,
                            ParamsSchema = seed.Params,
                            Category = seed.Category,
                            LinkPath = seed.LinkPath,
                            LinkQuery = seed.LinkQuery,
                            ActionCode = actions.FirstOrDefault(),
                            ActionCodes = JoinActionCodes(actions),
                        })
                        .Where(x => x.Id == row.Id)
                        .ExecuteCommand();
                }

                // 内置模板的动作也要落到子表（主子表结构），否则模板页的「按钮动作」列表是空的。
                SyncTemplateActions(db, row.Id, actions);
                continue;
            }

            var templateId = YitIdHelper.NextId();
            db.Insertable(new SysMessageTemplate
            {
                Id = templateId,
                TenantId = MessagePlatformTenant,
                Code = seed.Code,
                Name = seed.Name,
                TitleTemplate = seed.Title,
                ContentTemplate = seed.Content,
                ParamsSchema = seed.Params,
                Category = seed.Category,
                LinkPath = seed.LinkPath,
                LinkQuery = seed.LinkQuery,
                ActionCode = actions.FirstOrDefault(),
                ActionCodes = JoinActionCodes(actions),
                IsSystem = true,
                IsEnabled = true,
                IsDeleted = false,
                CreatedId = 1,
                CreatedTime = DateTime.Now
            }).ExecuteCommand();
            SyncTemplateActions(db, templateId, actions);
            added++;
        }

        if (added > 0)
        {
            LogSaveHelper.LogSysData($"补齐内置消息模板 +{added} 条", "DBSeed");
        }

        return added;
    }

    /// <summary>
    /// 把内置模板的按钮动作同步到子表（<c>SYS_MESSAGE_TEMPLATE_ACTION</c>）：多余行软删、缺的补插、<c>OrderNo</c> 按顺序重排。
    /// </summary>
    /// <remarks>
    /// 支持一条模板绑多个动作（如「新增租户」两个入口 <c>sys_tenant:add</c> / <c>plat_tenant:add</c>），
    /// 主表 <c>ActionCode</c>/<c>ActionCodes</c> 由调用方写，这里只管子表。
    /// </remarks>
    private static void SyncTemplateActions(ISqlSugarClient db, decimal templateId, IReadOnlyList<string> actions)
    {
        if (!db.DbMaintenance.IsAnyTable("SYS_MESSAGE_TEMPLATE_ACTION", false))
        {
            return;
        }

        var wanted = actions
            .Where(x => !string.IsNullOrWhiteSpace(x))
            .Select(x => x.Trim())
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();

        var rows = db.Queryable<SysMessageTemplateAction>()
            .IgnoreAllFilters()
            .Where(x => x.MstId == templateId)
            .ToList();

        // 不在清单里的行软删（改了动作绑定后老行不能继续生效），已被模板页手工删掉的行保持软删。
        foreach (var row in rows.Where(x => !x.IsDeleted && !wanted.Contains(x.ActionCode ?? string.Empty, StringComparer.OrdinalIgnoreCase)))
        {
            db.Updateable<SysMessageTemplateAction>()
                .SetColumns(x => x.IsDeleted == true)
                .Where(x => x.Id == row.Id)
                .ExecuteCommand();
        }

        for (var index = 0; index < wanted.Count; index++)
        {
            var code = wanted[index];
            var existing = rows.FirstOrDefault(x => string.Equals(x.ActionCode, code, StringComparison.OrdinalIgnoreCase));
            if (existing is null)
            {
                db.Insertable(new SysMessageTemplateAction
                {
                    Id = YitIdHelper.NextId(),
                    MstId = templateId,
                    ActionCode = code,
                    OrderNo = index,
                    TenantId = MessagePlatformTenant,
                    IsDeleted = false,
                    IsEnabled = true,
                    CreatedId = 1,
                    CreatedTime = DateTime.Now
                }).ExecuteCommand();
            }
            else if (existing.IsDeleted)
            {
                db.Updateable<SysMessageTemplateAction>()
                    .SetColumns(x => new SysMessageTemplateAction { IsDeleted = false, IsEnabled = true })
                    .Where(x => x.Id == existing.Id)
                    .ExecuteCommand();
            }
        }
    }

    /// <summary>
    /// 补齐渠道配置默认行（平台兜底，6 个渠道各一行；幂等）。
    /// </summary>
    public static int EnsureMessageChannels(ISqlSugarClient db)
    {
        if (!db.DbMaintenance.IsAnyTable("SYS_MESSAGE_CHANNEL", false))
        {
            return 0;
        }

        var existing = db.Queryable<SysMessageChannel>()
            .IgnoreAllFilters()
            .Where(x => x.TenantId == MessagePlatformTenant)
            .ToList();
        var added = 0;

        foreach (var seed in MessageChannels)
        {
            var code = MessageChannelCodePrefix + seed.Channel;
            var row = existing.FirstOrDefault(x => string.Equals(x.Code, code, StringComparison.OrdinalIgnoreCase));
            if (row is not null)
            {
                if (row.IsDeleted)
                {
                    db.Updateable<SysMessageChannel>()
                        .SetColumns(x => new SysMessageChannel { IsDeleted = false, IsEnabled = seed.Enabled })
                        .Where(x => x.Id == row.Id)
                        .ExecuteCommand();
                    added++;
                }

                continue;
            }

            db.Insertable(new SysMessageChannel
            {
                Id = YitIdHelper.NextId(),
                TenantId = MessagePlatformTenant,
                Code = code,
                Name = seed.Name,
                ChannelType = seed.Channel,
                IsEnabled = seed.Enabled,
                ConfigJson = "{}",
                Description = seed.Name + "渠道配置",
                IsDeleted = false,
                CreatedId = 1,
                CreatedTime = DateTime.Now
            }).ExecuteCommand();
            added++;
        }

        if (added > 0)
        {
            LogSaveHelper.LogSysData($"补齐消息渠道默认行 +{added} 条", "DBSeed");
        }

        return added;
    }

    /// <summary>
    /// 平台用户默认订阅「新增租户待审核」：开箱即用，审计/运维不用先自己配一遍订阅（幂等）。
    /// </summary>
    /// <remarks>
    /// 平台用户本来就不多（管理员/审计/运维），默认全部订阅站内信，渠道可在「消息订阅」页按需改成企微/飞书/邮件。
    /// 只补不删：用户主动取消（软删）后这里会复活，所以界面上「停用」用 IsEnabled=false，不写软删。
    /// </remarks>
    public static int EnsurePlatformAuditSubscriptions(ISqlSugarClient db)
    {
        if (!db.DbMaintenance.IsAnyTable("SYS_MESSAGE_SUBSCRIPTION", false)
            || !db.DbMaintenance.IsAnyTable("SYS_USER", false))
        {
            return 0;
        }

        var users = db.Queryable<SysUser>()
            .Where(x => x.TenantId == MessagePlatformTenant)
            .ToList();
        if (users.Count == 0)
        {
            return 0;
        }

        var existing = db.Queryable<SysMessageSubscription>()
            .IgnoreAllFilters()
            .Where(x => x.TenantId == MessagePlatformTenant)
            .ToList();

        // 模板行用来回填 TemplateId：订阅页只让人选模板，动作码由模板带出（模板已不再有主题编码）。
        var auditTemplate = db.Queryable<SysMessageTemplate>()
            .IgnoreAllFilters()
            .First(x => x.TenantId == MessagePlatformTenant && x.Code == "msg.tenant.audit" && !x.IsDeleted);
        var auditTemplateId = auditTemplate?.Id ?? 0;

        // 主子表：模板维度一条「订阅配置」主表行（SubscriberId=0），平台用户是它的订阅人子表行。
        var master = existing.FirstOrDefault(x => x.SubscriberId == 0 && !x.IsDeleted
                                                  && (auditTemplateId == 0 || x.TemplateId == auditTemplateId))
                     ?? existing.FirstOrDefault(x => x.SubscriberId == 0);
        var added = 0;
        // 新增租户有两个入口（平台 plat_tenant:add / 租户资料 sys_tenant:add），订阅行的动作与模板保持一致。
        var auditActions = ResolveTemplateActions("msg.tenant.audit", "sys_tenant:add");
        var auditActionCodes = JoinActionCodes(auditActions);
        if (master is null)
        {
            master = new SysMessageSubscription
            {
                Id = YitIdHelper.NextId(),
                TenantId = MessagePlatformTenant,
                SubscriberType = 0,
                SubscriberId = 0,
                ActionCode = auditActions.FirstOrDefault(),
                ActionCodes = auditActionCodes,
                TemplateId = auditTemplateId,
                ChannelMask = 1,
                Remark = "平台用户默认接收新增租户待审核提醒",
                IsEnabled = true,
                IsDeleted = false,
                CreatedId = 1,
                CreatedTime = DateTime.Now
            };
            db.Insertable(master).ExecuteCommand();
            added++;
        }
        else if (master.IsDeleted)
        {
            db.Updateable<SysMessageSubscription>()
                .SetColumns(x => new SysMessageSubscription { IsDeleted = false, IsEnabled = true })
                .Where(x => x.Id == master.Id)
                .ExecuteCommand();
            master.IsDeleted = false;
            master.IsEnabled = true;
            added++;
        }

        // 老数据只有动作、没有模板：就地补上，订阅页才能正常显示与改渠道。
        // 多动作也在这里校正（老库 ActionCodes 为空时补成与模板一致，订阅页「按钮动作」才显示全两个入口）。
        var needBackfill = string.IsNullOrWhiteSpace(master.ActionCode)
                           || (master.TemplateId == 0 && auditTemplateId > 0)
                           || (auditActionCodes is not null && string.IsNullOrWhiteSpace(master.ActionCodes));
        if (needBackfill)
        {
            db.Updateable<SysMessageSubscription>()
                .SetColumns(x => new SysMessageSubscription
                {
                    ActionCode = string.IsNullOrWhiteSpace(master.ActionCode) ? auditActions.FirstOrDefault() : master.ActionCode,
                    ActionCodes = string.IsNullOrWhiteSpace(master.ActionCodes) ? auditActionCodes : master.ActionCodes,
                    TemplateId = master.TemplateId == 0 ? auditTemplateId : master.TemplateId,
                })
                .Where(x => x.Id == master.Id)
                .ExecuteCommand();
        }

        if (!db.DbMaintenance.IsAnyTable("SYS_MESSAGE_SUBSCRIPTION_TARGET", false))
        {
            return added;
        }

        var targets = db.Queryable<SysMessageSubscriptionTarget>()
            .IgnoreAllFilters()
            .Where(x => x.MstId == master.Id)
            .ToList();
        foreach (var user in users)
        {
            var target = targets.FirstOrDefault(x => x.SubscriberType == 0 && x.SubscriberId == user.Id);
            if (target is not null)
            {
                if (target.IsDeleted)
                {
                    db.Updateable<SysMessageSubscriptionTarget>()
                        .SetColumns(x => new SysMessageSubscriptionTarget { IsDeleted = false, IsEnabled = true })
                        .Where(x => x.Id == target.Id)
                        .ExecuteCommand();
                    added++;
                }

                continue;
            }

            db.Insertable(new SysMessageSubscriptionTarget
            {
                Id = YitIdHelper.NextId(),
                MstId = master.Id,
                TenantId = MessagePlatformTenant,
                SubscriberType = 0,
                SubscriberId = user.Id,
                IsDeleted = false,
                IsEnabled = true,
                CreatedId = 1,
                CreatedTime = DateTime.Now
            }).ExecuteCommand();
            added++;
        }

        if (added > 0)
        {
            LogSaveHelper.LogSysData($"补齐平台用户待审核订阅 +{added} 条", "DBSeed");
        }

        return added;
    }

    /// <summary>平台菜单：按 Code 找行，缺就插、软删复活、路径/权限码就地校正。</summary>
    private static PlatMenu EnsurePlatMenuRow(
        ISqlSugarClient db, List<PlatMenu> menus, ref decimal nextId, decimal mstId,
        string code, string name, string? path, string? icon, SysMenuEnum type, decimal orderNo,
        string? permissionCode, string? description, ref int added)
    {
        var existed = menus.FirstOrDefault(x =>
            string.Equals(x.Code, code, StringComparison.OrdinalIgnoreCase)
            && string.Equals((x.TenantId ?? string.Empty).Trim(), MessagePlatformTenant, StringComparison.OrdinalIgnoreCase));

        if (existed is not null)
        {
            if (existed.IsDeleted)
            {
                db.Updateable<PlatMenu>()
                    .SetColumns(x => new PlatMenu { IsDeleted = false, IsEnabled = true })
                    .Where(x => x.Id == existed.Id)
                    .ExecuteCommand();
                existed.IsDeleted = false;
                existed.IsEnabled = true;
                added++;
            }

            if (type == SysMenuEnum.Tab && !string.IsNullOrWhiteSpace(path)
                && !string.Equals(existed.Path, path, StringComparison.OrdinalIgnoreCase))
            {
                db.Updateable<PlatMenu>()
                    .SetColumns(x => new PlatMenu { Path = path })
                    .Where(x => x.Id == existed.Id)
                    .ExecuteCommand();
                existed.Path = path;
            }

            if (!string.IsNullOrWhiteSpace(permissionCode)
                && !string.Equals(existed.PermissionCode, permissionCode, StringComparison.OrdinalIgnoreCase))
            {
                db.Updateable<PlatMenu>()
                    .SetColumns(x => new PlatMenu { PermissionCode = permissionCode })
                    .Where(x => x.Id == existed.Id)
                    .ExecuteCommand();
                existed.PermissionCode = permissionCode;
            }

            // 查询类按钮的「记录操作日志」开关必须关掉（菜单管理的界面开关只是显示，见 MenuLogRules）。
            // 老库里历史行可能开着（例如 file_list），顺手纠正一次，别再让死开关误导人。
            if (type == SysMenuEnum.Button)
            {
                var shouldLog = MenuLogRules.ShouldLog(permissionCode ?? code);
                if (existed.IsLogOperation != shouldLog)
                {
                    db.Updateable<PlatMenu>()
                        .SetColumns(x => new PlatMenu { IsLogOperation = shouldLog })
                        .Where(x => x.Id == existed.Id)
                        .ExecuteCommand();
                    existed.IsLogOperation = shouldLog;
                }
            }

            return existed;
        }

        var row = new PlatMenu
        {
            Id = nextId++,
            MstId = mstId,
            Code = code,
            Name = name,
            Path = path,
            Icon = icon,
            Type = type,
            PermissionCode = permissionCode,
            Description = description ?? string.Empty,
            // 敏感按钮出厂不画界面入口，权限码照常可授权（见 MenuButtonDefaults）。
            IsVisible = MenuButtonDefaults.ResolveVisible(permissionCode),
            IsEnabled = true,
            IsLogOperation = type == SysMenuEnum.Button && MenuLogRules.ShouldLog(permissionCode ?? code),
            OrderNo = orderNo,
            CreatedId = 1,
            TenantId = MessagePlatformTenant,
            OrgId = 0
        };

        db.Insertable(row).ExecuteCommand();
        menus.Add(row);
        added++;
        return row;
    }
}
