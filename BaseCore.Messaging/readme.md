# 消息中心（BaseCore.Messaging · MessageCenter）

站内信 + 多渠道通知的公共底座：业务代码只描述「发什么、给谁」，模板渲染、订阅解析、渠道发送、重试与死信全部异步完成。

## 组成

| 位置 | 内容 |
| --- | --- |
| `BaseCore.DBCore.Model/系统架构/消息中心/` | `SysMessageTemplate`（模板）、`SysMessageSubscription`（用户/角色订阅）、`SysMessage`（站内消息）、`SysMessageLog`（发送日志）、`SysMessageChannel`（渠道配置） |
| `BaseCore.DBCore.ViewModel/消息中心/` | DTO、`MessageSendRequest`、`IMessageCenterPublisher`、`IMessagePushNotifier` |
| `BaseCore.Messaging.Domain/MessageCenter/` | 队列契约、渠道抽象工厂（6 渠道）、分发服务、消费者、CRUD 服务 |
| `BaseCore.Messaging.Application/Controller/MessageCenterControllers.cs` | `UiMessage*`（后台）、`OpenMessage`（外部令牌接口） |
| `BaseCore.Admin` | 模板 / 订阅 / 发送日志 / 我的消息页、顶栏铃铛、渠道配置卡 |

## 发送链路

```
业务代码 → IMessageCenterPublisher.PublishAsync()      // 先入队：只写 SYS_OUTBOX（与业务同事务）
        → basecore.message.dispatch                     // 分发消费者：解析模板 + 订阅 + 收件人
        → basecore.message.{internal|wecom|feishu|dingtalk|sms|email}   // 每个渠道一条队列
        → 渠道消费者：站内信写 SYS_MESSAGE + SignalR 推送；其它渠道调 Webhook/API/SMTP
```

- 交换机：`basecore.message`（direct），队列由各消费者的 `[Consumer(..., BindExchange=..., RoutingKey=...)]` 自动声明并绑定。
- 发送日志状态：0 待发送 / 1 发送中 / 2 已发送 / 3 异常 / 4 死信（`MessageLogStatus`）。
- 重试：MaomiMQ 每条消息最多重试 3 次；耗尽后转投**本渠道自己的**死信队列（`basecore.message.<渠道>.dlq`，分发是 `basecore.message.dispatch.dlq`），落 `Data/logs` 本地日志。
- **「重试也不会成功」的前置条件失败不排队、不重试、不进死信**：渠道未启用（`渠道未启用或未配置：X`）、
  收件人没邮箱/手机号（`收件人未配置有效邮箱，已跳过发送`）在派发时就落「异常」行、不写 `SYS_OUTBOX`
  （消费者里还有一道兜底，拦历史遗留行）。否则每发一条通知就白重试 3 次、再进死信、再触发一封管理员告警邮件。
  这类「配置问题」不进死信：死信是给「重试多次仍失败、需要人工排查」的消息用的停车场，配置缺失重试多少次都不会变好，
  放进去只会制造噪音。作为补偿，派发时会**给收件人本人补一条站内信**提醒去补邮箱/手机号（来源标记
  `sys.notify.addressMissing`，同一人 24 小时内只提醒一次），否则邮箱空着的账号永远不知道自己漏了通知。
- 死信队列**一渠道一条**：`MessageDeadLetterPublisher` 只负责投递（默认交换机 + routingKey = 队列名）；
  队列的声明与消费由死信消费者负责（见下条），声明口径只有一份（`durable=true / exclusive=false / autoDelete=false`）。
- 死信处理统一收口在 `MessageDeadLetterConsumerBase` 的 7 个 `[Consumer]` 子类（每个死信队列一个）：
  Maomi.MQ 长连接消费 → 交给 `IMessageDeadLetterHandler` → ACK；
  处理成功后在 `SYS_MQ_INBOX` 落一条「已完成」标记（messageId = 载荷 SHA256），重投时命中标记直接确认，**不会重复发告警邮件**；
  处理失败由 Maomi.MQ 重试，重试耗尽后 `FallbackAsync` 明确 ACK 并写一条 error 文件日志（带队列/租户/日志 ID/原因），
  库里的 `SYS_MESSAGE_LOG` 仍是「死信」行，界面可重试。
  > 2026-11-15 之前是 `MessageDeadLetterProcessor` 每 10 秒 `BasicGet` 轮询 7 条队列，已删除：
  > RabbitMQ 官方不推荐 pull 轮询（空转、无 prefetch 背压、慢 SMTP 拖住整轮），且多副本各自轮询时 ACK 前崩溃会重复告警。
- 默认处理器 `MessageDeadLetterAdminAlertHandler`：给**平台配置/租户配置的管理员邮箱**发告警邮件——
  平台租户（`PLATFORM`，含分发队列的死信）发给「超级管理员」角色下所有有邮箱的账号，其它租户发给「租户管理员/管理员」角色下的账号，
  并附带当前渠道配置里的 `AdminEmail`；去重、最多 10 个收件人。某个渠道要特殊处理（比如短信死信改发工单），
  就再写一个 `MessageDeadLetterHandlerBase` 子类把 `Channel` 指向该渠道并注册，消费者会优先用它、其余仍走默认处理器。
- **死信只由「发送失败、重试次数用尽」自动产生**：消息日志页原来有个「转死信」按钮（把行改成状态 4 并投进队列），
  2026-11 已下线——手标出来的死信在告警邮件里是「失败原因：人工转入死信队列」，排查时误导。
  要让某条行重新走一遍，就点「重试」（状态 3/4 都允许），真失败、重试用尽后自然进死信。
  `Messaging:Enabled=false` 时队列不建，只记一条警告。
- 站内信：写 `SYS_MESSAGE` 后通过 `IMessagePushNotifier` 推 SignalR（实现在 `BaseCore.Admin/Infrastructure/InternalSocket/InternalSocketMessagePushNotifier.cs`，推 `ReceiveMessage`，前端铃铛即时刷新）。
- 渠道临时令牌：企业微信/飞书/钉钉的 access_token 存 Redis，key `msg:token:{tenant|PLATFORM}:{channel}:{appKey}`，TTL 取 `expires_in - 120s`。

## 渠道配置

- 平台行：`SYS_MESSAGE_CHANNEL.TenantId = "PLATFORM"`，作为所有租户的默认值；租户行逐字段覆盖，空值不覆盖。
- 后台入口：平台配置页「消息渠道（全局默认）」、租户配置页「消息渠道」。
- 站内信无需配置；其它渠道未启用/未配置时，发送日志直接记异常（`渠道未启用或未配置：X`）。

## 给新菜单加一条通知（共用机制）

1. **建模板**（SYS_MESSAGE_TEMPLATE 或后台「消息模板」页）：`Code`、`TitleTemplate`/`ContentTemplate`（用 `{参数名}` 占位）、`LinkPath`/`LinkQuery`。
   例：`msg.tenant.audit` → 标题「有要审核的新增租户 {name}」，跳转 `/admin/plat/tenant-audit` + `code={code}`。
   **「按钮动作」可以多选**：一条模板能同时绑多个菜单按钮（如「审核通过」+「驳回」，或自定义状态按钮的 `启用/停用`），
   界面上逐个添加即可；库里 `ActionCode` 保留第一个（兼容旧数据/旧查询），完整列表存 `ActionCodes`（JSON 数组文本）。
   候选按身份分域：**平台身份只列平台菜单（`PLAT_MENU`）按钮，租户身份只列租户菜单（`SYS_MENU`）按钮**；
   停用的节点及停用子树下的按钮不会出现。
   绑定动作后只要对应按钮执行成功（`BaseServiceT` 的 add/upd/del 钩子，或服务里显式调用
   `NotifyMessageActionAsync` / `NotifyMessageActionCodeAsync`），就会按动作码匹配模板自动发通知，业务代码不用再写模板编号。
2. **业务处发送**：

```csharp
var publisher = ServiceResolver.Get<IMessageCenterPublisher>();
await publisher?.PublishAsync(new MessageSendRequest
{
    TemplateCode = "msg.tenant.audit",
    TenantCode = "PLATFORM",              // 发给哪个租户的人（平台侧填 PLATFORM）
    Params = new() { ["tenantName"] = name, ["tenantCode"] = code },
    LinkPath = "/admin/plat/tenant-audit",
    LinkQuery = "code=" + code
});
```

3. **配订阅**：用户可在「消息订阅」页按用户/角色订阅**模板**并勾选渠道（掩码 1 站内 / 3 站内+企微 / 63 全部）；没有订阅时不会发送。
   内置：平台用户默认订阅「新增租户待审核」模板（`DBSeedService.EnsurePlatformAuditSubscriptions`）。
4. **点击定位**：目标页用 `[SupplyParameterFromQuery]` 接收参数，并把 `InitialKeyword` 传给 `EntityCrud`
   （见 `Plat/TenantAudit.razor`：`?code=XXX` 直接把租户编码填进查询框并查询）。

> **发送人**：消息中心 2026-11 起去掉「主题编码（`TopicCode`）」——模板/订阅/站内信/发送日志四张表都没有这一列，
> 订阅与派发一律按 `TemplateId` + 按钮动作匹配。同批新增「发送人」：`SYS_MESSAGE` / `SYS_MESSAGE_LOG` 的
> `SenderId`(bigint) + `SenderName`(varchar 50) 是**入队时**按当前登录账号查 `SYS_USER` 记下的快照
> （`OutboxMessageCenterPublisher`），分发在 MQ 消费者里没有 HttpContext 可用；系统自动发的两列为空，
> 列表统一回落「系统」。模板里可直接用 `{senderName}`。

## 占位符能取到什么（参数从哪里来）

模板里的 `{xxx}` 由 `MessageTemplateRenderer.Render` 用**参数字典**替换，字典的键都是 camelCase 属性名：

| 来源 | 键 |
| --- | --- |
| `BaseServiceT` 的 add/upd/del 钩子（`NotifyMessageActionAsync`） | `id`、`action`、`tenantId`、`service`；传了实体时再加实体自身的标量字段（`SysUser` → `userCode`/`userName`/`nickName`…，`BaseCode` 实体还有 `code`/`name`） |
| 收件人（`MessageDispatchService.BuildParameters`） | `receiverName`、`receiverId`、`userName`、`tenantId`、`now` |
| 调用方显式传的 `Params` | 任意键，优先于上面两类同名键 |

几条硬约定：

- **删除也必须带实体**：软删只把 `IsDeleted` 置 true，行还在库里。`DelByIdAsync` / `DelByIdsAsync` 在 UPDATE
  之前取实体快照再发通知；`NotifyMessageActionCodeAsync` 收到 `data = null` 时还会按主键 `IncludingDeleted()` 回查一次。
  不这么写，模板里的 `{userCode}` / `{name}` 就渲染不出来，用户看到的正文是「用户{userCode}被删除了」。
- **未提供的占位符原样保留**（便于一眼看出模板写错了缺哪个参数），只有 `LinkPath`/`LinkQuery` 会把没落地的
  `{...}` 直接删掉（否则链接变成 `?code={code}`）。正文里出现 `{xxx}` 就是**参数没给到**，不是渲染失败。
- **敏感字段不进参数**：`FillEntityParameters` 会跳过 `password`/`secret`/`salt`/`token`/`privatekey`/`connectionstring`
  这类键（参数会随消息进发件箱并落库，模板里写 `{password}` 就等于把口令哈希发到站内信/邮件）。
- 模板页的「参数说明」（`SysMessageTemplate.Params`）只是给人看的候选清单，**不参与渲染**——
  渲染只看实际传入的字典。加参数要改调用方，改模板页不会多出字段。

## 外部接口

`OpenMessageController`（`/api/OpenMessage/*`）只开放消息中心能力，走现有接口令牌链路（`X-Api-Token: bcak_...`），
申请令牌时在 `Scopes` 勾 `OpenMessage` 或 `OpenMessage:Send` 即可；令牌校验不经过权限码，平台令牌只能访问 `Plat*` 控制器。
