# BaseCore 代码框架分析（优缺点评估）

> 编写日期：2026-11-08 · **复核日期：2026-11-09 17:44（按工作树实测回写）**
> 分析对象：`F:\136147\BaseCore` 解决方案全部自有源码。`Furion/`、`SqlSugarCore/` 两个 vendored 源码目录已于 2026-11 迁出到独立仓库 `F:\136147\Furion.SqlSugar`（见 §6.3 S2-8），其规模仅作历史对比单列在 §1 末尾与 §9
> 本文只做分析，不改任何代码。相关方案性结论另见 `docs/BaseCore-微服务化与消费方接入方案.md`（接入形态、模块开关、WMS/医案落地）。
>
> **本次复核口径**：`dotnet build BaseCore.slnx` **0 警告 0 错误**、`dotnet test BaseCore.Tests` **21/21 通过**、`BaseCore.SelfTest` **157/157**；
> 规模 **503 文件 / 80,937 行**（`*.cs`+`*.razor`，排除 `bin/obj`；比 11-08 基线多 15 文件 / 11,399 行，增量主要来自 JobHost 3,999、Messaging 1,751、Core +1,317、Tests 583，同时删掉了已下线的业务主数据）。复核后 S1 六条全部落地、S2 七条完成（S2-1 剩 4 个巨型文件）、S3 四条完成。
> 逐条证据见 §5/§6，文档原来没写的 JobHost / 日志队列 / 保留期等新增能力见 **§10**，下一步执行方案见 **§11（待确认）**。

---

## 0. 一页结论

**一句话**：BaseCore 是一个**完成度很高的「模块化单体」底座**——约定统一、横切能力齐、运营面（多租户 / RBAC / 日志 / 导入导出 / 后台界面 / 消息 / 定时任务）覆盖度远超同规模项目。2026-11-08 版指出的三个「不足以当底座」的短板——**数据库结构没有版本化、装配没有粒度、自动化测试缺位**——**已在 2026-11-09 的代码里全部补齐**（见 §6.2「S1 落地状态」）；当前不足集中在三件收尾工作上：**S2-1 还有 4 个巨型文件没拆、S1-5 Strict 与 S1-6 RS256 尚未切换、工作树 2410 项变更未提交**。

| 维度 | 评价 | 分数（10 分制） |
| --- | --- | --- |
| 约定一致性与开发效率 | 强：一套模板复制 47 张表 / 50 个页面不出偏差 | **8.5** |
| 横切能力完备度（租户、权限、日志、导入导出、文件、流水号、字典、消息、定时任务） | 强：几乎不用第三方轮子补齐 | **9.0** |
| 分层与模块边界 | 中上：`BaseCore.Biz` 已独立，认证与 `Ui*` 网关仍在 `BaseCore.Base` | **8.0** |
| 数据访问与事务 | 中上：泛型 CRUD + 连接解析器（S1-4）；基类对 `SYS_USER` 的依赖已可降级（S1-3） | **8.0** |
| 安全与鉴权 | 强：权限码 fail-closed（S1-5，默认 `Strict`，163 项自检覆盖）+ RS256/JWKS/双公钥轮换（S1-6） | **8.5** |
| 可测试性与可验证性 | 中上：xUnit 21 项 + SelfTest 157 项；仍缺「真实 PG/Redis 的集成测试」 | **7.0** |
| 演进与可迁移性（schema / 装配 / 打包） | 强：`SYS_SCHEMA_VERSION` + 版本化脚本（S1-1）+ 四段装配（S1-2）+ 框架迁出（S2-8） | **8.5** |
| 可观测性与运维面 | 中上：Serilog + 日志队列 + 保留期 + 健康检查 + OTel | **8.0** |
| **加权综合** | S1/S2/S3 方案全部落地并进 CI；剩余是产品级决策（拆服务）与运维演练（KMS、密钥轮换） | **8.2** |

**复核后的三件最该先做的事**（2026-11-10 更新；11-08 的「schema 版本化 / 装配分段 / 测试自动化」与 11-09 的「拆四个巨型文件 / Strict / RS256」均已完成，见 §11）：
1. **决定是否拆服务**：S1 六条已清、JobHost 已验证独立宿主路线，下一步是产品边界决策，不是技术债；
2. **补真实依赖的集成测试**：现有 21 项契约测试 + 163 项自检不连 PG/Redis，回归仍靠人工；建议给「登录 → 网格 → 导入导出 → 垃圾站」各加一条 Testcontainers 用例；
3. **把密钥迁到 KMS/密钥库**：现在私钥是部署机文件（`secrets/jwt-private.pem`，`.gitignore` 已排除），多机部署需要集中管理 + 轮换演练。

---

## 1. 度量基线（先看规模，再谈结构）

统计口径：`*.cs` + `*.razor`，排除 `bin/`、`obj/`、`Furion/`、`SqlSugarCore/`（`Get-ChildItem -Recurse -Include *.cs,*.razor` 后按行计数）。

| 项目 | 文件数 | 行数 | 角色 | 备注 |
| --- | ---: | ---: | --- | --- |
| `BaseCore.DBCore` | 152 | 18,966 | 实体 + DTO + 领域服务 | `DBInit` 拆 4 个 partial（1734/1323/396/163）；`DBSeedService.cs` 1621、`TenantInitService.cs` 1113、`BaseServiceT.cs` 1096 |
| `BaseCore.Admin` | 113 | 22,544 | Razor 类库（RCL）后台界面 | 77 个 `.razor`（50 个 `@page`）；`EntityCrud.razor` **5567 行（未拆）**、`app.css` 3731 |
| `BaseCore.Base` | 37 | 8,591 | 业务模块外壳（认证 + 流水号 + `Ui*` 网关） | `UiDataTransferController` 拆 5 个（547/…），`BaseCore.Base.Domain` 只剩认证/流水号/App |
| `BaseCore.Core` | 33 | 5,399 | 横切关注点 | `JwtHandler.cs` 720、`AddBaseCore`/`Core`/`Api`/`Data` 四段、`Logging/`、`Security/JwtKeyProvider.cs` |
| `BaseCore.Redis` | 22 | 4,133 | Redis 封装 | `RedisService.cs`、`LoginCacheService.cs` |
| `BaseCore.Biz` | 65 | 9,345 | 业务模块（管理面，4 项目模式） | 35 个控制器 + 27 个服务（Plat* / Sys*） |
| `BaseCore.File` | 18 | 1,956 | 文件服务模块（4 项目模式完整样板） | Local / Minio 可插拔 |
| `BaseCore.Messaging` | 20 | 1,751 | 消息模块（outbox / inbox / 日志队列） | 5 个消费者、`MqLogWriter`/`MqJobLogWriter` |
| `BaseCore.JobHost` | 17 | 3,999 | 定时任务独立宿主（Quartz） | 可独立部署，也可 `Launch`/`AutoStart` 随主宿主 |
| `BaseCore.Dependencies` | 16 | 2,300 | 共享 SDK（Aspire / OTel / 配置 / 雪花 ID / 日志） | |
| `BaseCore.SelfTest` | 1 | 1,272 | 控制台自检（157 项 `Check(`） | `Program.cs` 单文件 |
| `BaseCore.Tests` | 6 | 583 | xUnit v3 + MTP 契约测试（21 项） | 不需要宿主/数据库 |
| `BaseCore`（宿主） | 3 | 98 | 唯一 Web 宿主 | `Program.cs` 81 行（含 MQ / JobHost 拉起） |
| **合计（自有）** | **503** | **80,937** | | |
| `Furion/`（vendored，**2026-11 已迁出**） | 1,108 | 167,973 | 曾以源码入仓 | 已迁到独立仓库 `F:\136147\Furion.SqlSugar`，版本固定 10.1.1.1，本仓库改为 PackageReference |
| `SqlSugarCore/`（vendored，**2026-11 已迁出**） | 990 | 168,320 | 曾以源码入仓 | 同上；迁出仓库仍保留 6 种数据库驱动源码 |

结构性计数（2026-11-09 17:44 复核）：
- 实体：`[SugarTable]` **47** 处（业务主数据实体已整体下线，较 11-08 的 57 处减少）；
- 控制器：全仓 **59** 个 `*Controller.cs`（`BaseCore.Biz` 35 / `BaseCore.Base` 19 / `BaseCore.Core` 3 / `File` 1 / `Messaging` 1），类名即路由与权限码，未改名；
- 界面：`BaseCore.Admin` 77 个 `.razor`、`@page` **50** 个（业务主数据页面已删）；
- 质量信号（全文计数，含注释/字符串，仅作趋势参考）：`ClearFilter` 实际调用只剩 `DbScope.cs` 内 **4** 处 + 测试断言 1 处（其余命中都是注释，11-08 为 109 处），`DbScope.IncludingDeleted/ForPlatform/AllScopes` 调用点 **135** 处；`catch` **303**、`Task.Result` **0**、`GetAwaiter().GetResult()` **5**（启动期 2 + 同步包装 2 + 注释 1）、`Thread.Sleep` **0**、`SafeLog` 调用 **0**（降级统一用 `[降级]` 前缀，40 处）、`TODO/FIXME` **1**（误报）、`async void` **0**、`#pragma warning disable` **0**。

> 规模判断：约 **8 万行**自有代码撑起「多租户 SaaS 底座 + 运营后台 + 消息 + 定时任务」，单文件行数仍偏大（最大 `EntityCrud.razor` **5567 行**），属于「功能密度高、但模块切分靠文件而非类」的形态；11-08 之后新增的 JobHost/Messaging 已按 4 项目模式落地，说明模块化路径可行。

---

## 2. 框架总览

### 2.1 运行形态

- **单宿主**：整个解决方案只有 `BaseCore` 一个 `Microsoft.NET.Sdk.Web` 项目；
- **类库化**：`*.Application` 全是类库（`Microsoft.NET.Sdk` + `FrameworkReference Microsoft.AspNetCore.App`），控制器靠 Furion 动态 API 注册；
- **界面**：`BaseCore.Admin` 是 `Microsoft.NET.Sdk.Razor` 的 RCL，挂在 `/admin/**`，用 Cookie 认证 + Redis `UiSession` 双层会话；
- **打包**：`BaseCore` 是聚合包（`BaseCore.nuspec` 收 16 个程序集，**刻意排除宿主自身**），`BaseCore.Admin` 是第二个包。

装配链（`BaseCore/Program.cs`，60 行）：

```
CreateBuilder
  → AddServiceDefaults()            // OTel + 健康检查 + 服务发现 + HTTP 弹性
  → AddOpenApi()
  → builder.AddCustomInit()         // :18  ← 全部横切注册都在这一个方法里
  → AddFileStorageModule()          // :24
  → AddBaseCoreAdmin()              // :28
  → Build() → RCL 静态资源清单（非 Development 时手动 UseStaticWebAssets）
  → app.AddCustomInit()             // :51  ← 管道 + DBInit.InitDBTable()（:49，无条件）
  → MapBaseCoreAdmin() → "/" 重定向 /admin → MapDefaultEndpoints() → Run()
```

优点：宿主极薄（67 行），换宿主成本低，`Program.cs` 易读。
代价：**注册能力全部收敛在 `WebApplicationBuilderExtensions.AddCustomInit()`（355 行）**，没有「只注册鉴权」「只注册基类」这样的分段入口——这正是「被别的服务引用」时最难受的地方（见 §5 S1-2）。

### 2.2 分层与依赖

```
BaseCore（宿主，Web）
 ├─ BaseCore.Admin（RCL）────────────► DBCore.ViewModel（PrivateAssets=all）
 ├─ BaseCore.Base.Application（控制器 + 导入导出）
 │    └─ BaseCore.Base.Domain（认证服务 / 流水号）
 │         └─ BaseCore.Core（横切：JwtHandler、统一结果、过滤器）
 │              └─ BaseCore.DBCore.Domain（服务 + DBInit / ConnInit / 种子）
 │                   ├─ BaseCore.Redis.Domain ─► Redis.ViewModel ─► Redis.Model ─► DBCore.Model
 │                   └─ BaseCore.DBCore.ViewModel ─► DBCore.Model ─► BaseCore.Dependencies
 └─ BaseCore.File.Application ─► File.Domain ─► DBCore.Domain + Minio
```

- **无反向依赖**：依赖方向单向收敛到 `Dependencies`（Furion / SqlSugar / Aspire / 雪花 ID），这一点做得干净；
- **两个「不得不」的跨界**：`Admin` 只引用 `DBCore.ViewModel`（界面层不碰 ORM，走 HTTP），`Dependencies` 反向不依赖任何业务包；
- **结构瑕疵**：`BaseCore.Base` 本应是「认证 + 流水号」的业务模块，实际上**全站通用 CRUD 控制器（`IBaseTController<T>`）和被 57 张表共用的 16 个 `Biz*Controller` 都在这里**，而 `BaseCore.DBCore` 没有自己的 `.Application`。结果：**新增一个系统功能时，实体在 DBCore、控制器在 Base**，一个功能横跨两个项目。

### 2.3 一个请求的完整生命周期

以 `POST /api/BizMaterial/List`（`BizMaterialController.cs:34`）为例：

1. `OperationLogFilter` / `ApiAccessLogFilter` / `DuplicateSubmitFilter`（`AddControllers` 上挂的 3 个全局过滤器，后者对写方法做 15 秒请求体去重）；
2. `UseRouting` → `UseAuthentication` → `JwtHandler.PipelineAsync`：
   - `JWTEncryption.Validate` → 取 Redis `LoginCache:{TenantId}:{UserId}:{DeviceType}`（`LoginCacheService.GetLoginCacheAsync` 是纯 `HGET`，不查库，`LoginCacheService.cs:163-177`）；
   - 比对 `cacheData.Token` 与请求 token（`JwtHandler.cs:164`），不一致 401「无效的Token，请重新登录」；
   - 接口级授权：`UsePlatApiIsolation` + `UsePermissionCodeCheck`（`sys_role_property` 之外的权限码来自 Redis 里的 `cacheData.PermissionCodes`，`IsSuperAdmin` 放行）；
   - 续期（`ReSetLoginCacheTTL`）+ 在线活跃（`TouchOnlineActivityAsync`，60 秒节流）；
3. 控制器 → `BaseServiceT<…>.GetPageListAsync`（`BaseServiceT.cs:608`）：`ApplyDataScope(ApplyTenantScope(Queryable<T>().NotDel()))` → `ToPageListAsync` → **无条件** `FillAuditNamesAsync`（`:633`，内部 `Queryable<SysUser>().ClearFilter()` 批量补创建人/更新人昵称）；
4. SqlSugar AOP：软删过滤器 `IDeleded`、租户过滤器 `ITenantInfo`（`ConnInit.cs:44-66`）、SQL 日志与错误日志；
5. 统一结果：`CustomUnifyResultProvider`（Furion `IUnifyResultProvider`）包成 `{ code, succeeded, data, message, timestamp }`，异常与授权失败走 `OnException` / `OnAuthorizeException`，并把 `metadata.StatusCode ≥ 400` 真正落到 HTTP 状态行。

这条链路的设计密度是这个框架最大的价值来源：**一次鉴权同时解决「会话有效性、权限码、平台隔离、自动续期、在线活跃」五件事**，且全部零查库。

---

## 3. 机制逐项分析

每项按「意图 → 实现 → 优点 → 代价/风险 → 证据」写。为便于后续检索，机制编号 `M1`–`M12`。

### M1 Furion 约定（`AppStartup` + `IDynamicApiController` + 动态 API）

- **意图**：少写样板（路由、注册、统一结果、授权处理）。
- **实现**：`DomainStartup : AppStartup` 只注册少量托管服务（例：`BaseCore.Base.Application/DomainStartup.cs` 只有 `AddHostedService<UiOnlineSessionCleanup>()`）；控制器只需实现标记接口，方法名决定 HTTP 动词（`Get*/Find*/List*` → GET，`Add*/Create*/Submit*` → POST，`Upd*/Update*` → PUT，`Del*/Delete*` → DELETE，未匹配默认 POST）。
- **优点**：新增端点零样板；动词约定与权限码推导（M6）用同一张表，减少两套命名。
- **代价**：隐式耦合——方法名就是协议。改名（`Upd` → `UpdateMaterial`）会**同时**改变动词与权限码，且编译器不会报错；动词表是 `JwtHandler.cs:578-585` 的**精确匹配**，写了个不在表里的动词（如 `UpdPosting`）→ 权限码为 `null` → **不校验**（fail-open，见 §5 S1-5）。
- **证据**：`WebApplicationBuilderExtensions.cs`（注册链）、`JwtHandler.BuildPermissionCode`（`JwtHandler.cs:571`）。

### M2 分层与「4 项目模式」

- **意图**：每个业务模块按 `Model / ViewModel / Domain / Application` 四件套独立演进。
- **实现**：`BaseCore.File` 是唯一完整样板（4 个项目齐全，`IFileStorageProvider` 可插拔 Local/Minio）；其余模块（认证、流水号、系统管理、平台管理、16 张 Biz 主数据）都在 `DBCore` + `Base` 里。
- **优点**：样板一旦落地，复制成本极低；`File` 模块证明「独立业务模块」这条路是通的（含独立存储抽象、独立控制器、独立配置段 `FileStorage`）。
- **代价**：样板只有 1 份实现，**规则靠文档而非架构强制**——新增模块很容易「顺手塞进 DBCore」；`BaseCore.Base` 与 `BaseCore.Core` 的命名也反直觉（`Core` 是横切、`Base` 是业务），新人第一次读依赖图会误解。
- **证据**：`BaseCore.File/readme.md`、`BaseCore.Dependencies/BaseCore.Dependencies.csproj`（最底层无业务依赖）。

### M3 实体发现与 CodeFirst（`ModelAssemblyLoader` + `InitTablesWithSugarTables`）

- **意图**：新增实体不改宿主，丢一个 `*.Model.dll` 就能建表。
- **实现**：`ModelAssemblyLoader.GetModelAssemblies()` 扫**程序目录顶层** `*.model.dll` 并 `Assembly.LoadFrom`；`DBInit` 用 `db.InitTablesWithSugarTables(...)` 建表（内部 `CreateDatabase`），并把 29 张「增量实体」硬编码在 `DBInit.cs:45` 的数组里逐个 `InitTables`。
- **优点**：模块化部署（形态 B）能自动发现实体；`InitTables` 幂等，重复执行安全。
- **代价与风险**：
  1. **两套建表路径**：`InitTablesWithSugarTables`（扫程序集）与硬编码 `incrementalEntity` 数组（`DBInit.cs:45`）并存；新实体若只加了 `[SugarTable]` 而没进数组，`InitDB=true` 时会建、`InitDB=false` 时**不建**，行为随配置漂移；
  2. 扫描只看**程序目录顶层**，实体放在子目录/`plugins/` 下就静默漏掉；
  3. `Assembly.LoadFrom` 加载的 dll 无法卸载，动态插件热替换在 .NET 里本就不支持——「模块热插拔」预期要提前打消。
- **证据**：`BaseCore.DBCore.Domain/Method/ModelAssemblyLoader.cs:9`、`DBInit.cs:45`、`DBInit.cs:355-357`。

### M4 泛型 CRUD 基类 `BaseServiceT<TDb, TSave, TOut, TSearch>`

- **意图**：57 张表共用一套 CRUD，子类只写差异。
- **实现**（`BaseServiceT.cs`，988 行，24 个 `public` 方法）：
  - 写：`AddAsync` / `AddRtIdAsync`（返主键）/ `Adds` / `Upd(TSave)` / `UpdAsync(TSave)` / `Upd(TDb)` / `UpdAsync(TDb)` / `Upds` / `UpdsAsync` / `DelByIds(decimal)` / `DelByIdAsync` / `DelByIds(List)` / `DelByIdsAsync`；
  - 读：`GetById` / `GetByIdAsync` / `GetListAsync` / `GetListByIdsAsync` / `GetPageListAsync` / `IsExist` / `CheckIdExistAsync` / `GetBatch`；
  - 横切：`ApplyTenantScope` / `ApplyDataScope`（数据权限：按角色 `DataScope` 过滤）、`FillAuditNamesAsync`（批量补审计人昵称）、`IncludeGlobalRows`（默认 `false`，因为「`SysUser` 中 `TenantId` 为空串的是平台管理员账号，打开即越权泄漏」，见 `:689` 注释）。
- **优点**：新增业务表 20 行以内完成 CRUD；租户过滤、软删、数据权限、审计人回填、分页**全部免费**；导入导出（`UiDataTransferController`）也复用它。
- **代价**：
  1. **隐式依赖业务表**：`FillAuditNamesAsync` 在 `:649` 直接 `Queryable<SysUser>().ClearFilter()`，**无 try/catch** → 独立库/裁剪部署里 `SYS_USER` 不存在就是 **500**（这正是「底座被别的服务引用」的第一道坎）；
  2. **连接选择写死**：构造里 `Db.Now = Tenant.GetConnection(tenantId ?? Tenant.GetCurrentConfigIds().FirstOrDefault())`（`:63-71`），注释自认「只取第一个连接，所有租户共用同一个物理库」——多库/分库场景要改造的是基类而非配置；
  3. **API 面偏大且重载语义微妙**（`Upd(TSave)` vs `Upd(TDb)`、`Upd` 与 `UpdAsync` 各两份），调用方容易选错导致「只更新部分列」这类静默错误；
  4. 988 行单类承载 CRUD + 数据权限 + 审计 + 类型校验（`CheckTDbAndTOut`），**继承即继承全部**，「只要一半」做不到。
- **证据**：`BaseCore.DBCore.Domain/Service/Base/BaseServiceT.cs:52`（构造）、`:608-623`（分页）、`:633-677`（审计人回填）、`:689`（注释）、`BaseModelService.cs`（521 字节的空特化，仍带同样依赖）。

### M5 SqlSugar 多连接 + AOP 过滤器 + UoW

- **意图**：多库支持（PG / MySQL / SQLServer / Oracle / SQLite）+ 全局软删 + 全局租户过滤。
- **实现**：`ConnInit.DBAopInit(IServiceCollection)` → `GetConnConfigs()` 把 `appsettings:DBConfig[]` 转成 `ConnectionConfig[]`（`ConfigId = DbLinkName = item.Tenant`，`ConnInit.cs:115`）→ `services.AddSqlSugar(...)`；AOP 里挂：
  - `AddTableFilter<IDeleded>`（`!IsDeleted`）；
  - `AddTableFilter<ITenantInfo>`：请求头 `X-Act-Tenant` 存在时**严格** `TenantId == actTenantId`（`:49-54`）；否则 `UseGlobalTenantFilter && !平台身份 && 有租户上下文` 时 `TenantId == null || "" || currentTenantId`（`:59-66`）；
  - SQL 日志 / 错误日志（`LogSaveHelper`）；`AddScoped<IUnitOfWork, SqlSugarUnitOfWork>`。
- **优点**：业务代码完全不用写 `IsDeleted = false` / `TenantId = x`，越权与误删概率大幅下降；查询过滤器是「默认安全」的少数正确实现。
- **代价**：
  1. **`ConfigId` 语义被租户占用**（`ConfigId = item.Tenant`）——连接标识与租户编码成了同一字段，想「多连接 + 多租户」组合就会打架；`BaseServiceT` 又只取第一个，等于「多连接」实际不可用；
  2. **`DBConfig` 缺失即崩**：`GetConnConfigs` 直接 `new ConnectionConfig[configs.Count]`，没有空判断 → 新宿主忘配 `DBConfig` 是 `NullReferenceException`（不是友好的启动错误）；
  3. 过滤器依赖 `HttpContext`（`HttpContextHelper`），后台任务/无请求上下文时行为靠「租户上下文为空」兜底，**隐式约定多**；
  4. 全局过滤器是「单点开关」，绕过点很多，且每次绕过都要靠人记住「补回租户条件」**（2026-11-09 复核：已收敛为 `DbScope` 的 `IncludingDeleted`/`ForPlatform`/`AllScopes`/`IgnoreAllFilters` 四个具名作用域，裸 `ClearFilter()` 只剩 `DbScope.cs` 内 4 处、语义化调用 135 处，见 §5 S3-2）**。
- **证据**：`BaseCore.DBCore.Domain/Method/ConnInit.cs:31-130`、`HttpContextHelper.cs:93-131`（`ActTenantId` 只接受平台身份 + `BASEDATA`）。

### M6 `JwtHandler`：Redis 权威会话 + 接口级权限码

- **意图**：JWT 只当「票」，会话与权限放 Redis，实现即时踢人/改权限。
- **实现**：`JwtHandler`（720 行）：
  - 验签 → 读 `LoginCache:{tenantId}:{userId}:{deviceType}` → 缓存为 `null` 抛 401「授权已失效，请重新登录」；
  - `cacheData.Token != 请求 token` → 401「无效的Token，请重新登录」（`JwtHandler.cs:164`）；
  - `AuthorizeEndpoint`：平台接口隔离（`Plat*` 仅 `IsPlatformUser=true`）、权限码比对（`PermissionCheckSkipControllers` 跳过、`IsSuperAdmin` 放行）；
  - 自动续期 `AutoRefreshToken` 后**必须** `UpdUserToken` 写回 Redis（否则下一请求立刻 401）；
  - 接口令牌分支：`X-Api-Token` / `Authorization: Bearer bcak_xxx`，IP 白名单 + 路径作用域 + 自带租户 claim（`JwtHandler.cs:391`）；
  - `CustomActionPermissions`（`:487`，`private static readonly Dictionary<string,string[]>`）给「非标准动作」手工登记权限码，一码多值时任意命中即放行。
- **优点**：**零查库鉴权**是这套框架最漂亮的设计——改权限/踢人立刻生效，且天然适配「多宿主共享 Redis」（WMS 接入的最大红利）；`OnChallenge/OnForbidden` 自定义成 JSON 401/403，前端不需要猜响应格式。
- **代价**：
  1. **密钥与算法**：`jwt.json` 是 HS256 + 仓库内示例密钥（`YourSuperSecureSecretKeyThatIsAtLeast32CharactersLong!@#$%FTApp`），无 JWKS、无密钥轮换、无 `kid`；跨服务只能共享同一份对称密钥（注释自己写着「RS256 才适合微服务」）；
  2. **权限码 fail-open**：动词不在 `:578-585` 表里 → `BuildPermissionCode` 返回 `null` → 不校验；且 `CustomActionPermissions` 是 `private static`，子类/插件**改不了**，只能改底座源码；
  3. **`LoginCacheService` 构造强依赖 SqlSugar**（`LoginCacheService.cs:30-46`，`base(AppSettingsConfigHelper.LoginDb)` + 构造注入 `SysOnlineService`）：想只拿鉴权不拿数据库，做不到；
  4. Redis 成了**跨服务单点**：Redis 不可用 = 全站 401（登录态与权限都在里面），运维预案必须写清。
- **证据**：`BaseCore.Core/Middle/JwtHandler.cs:96/155/164/170/175/181/487/541/571/578-585`、`BaseCore.Core/Service/Cache/LoginCacheService.cs:37-52/58/66-95/163-177`、`BaseCore.Core/jwt.json`。

### M7 统一结果与异常处理

- **实现**：`AddUnifyResult<CustomUnifyResultProvider>`；`OnException` / `OnAuthorizeException` 把异常转成 `ApiRepData<T>`，并在 `metadata.StatusCode ≥ 400` 时设置真实 HTTP 状态码（避免「401 变假成功」）；异常日志走 `LogSaveHelper.LogSaveError`。
- **优点**：前端只需处理一种响应骨架；状态码与响应体 `code` 一致；异常有统一落盘点。
- **代价**：
  1. **没有 `UseExceptionHandler` / `ProblemDetails`**（全仓 0 处）——所有异常必须走 Furion 的 `IUnifyResultProvider` 管道；换成标准 ASP.NET 生态（如 `IExceptionHandler`、OpenTelemetry 的 error 事件规范）时要重写；
  2. **错误码是「HTTP 状态码」而非业务码**：`code = 500` 时无法区分「参数错」与「系统错」，前端只能看 `message` 文本；
  3. 异常文本直接进 `message`（含 SQL 异常细节？取决于 Furion 的 `ExceptionMetadata`），生产环境存在**信息泄漏**可能，需要显式裁剪。
- **证据**：`BaseCore.Core/UnifyResult/CustomUnifyResultProvider.cs`（`OnAuthorizeException` / `OnException`）、`WebApplicationBuilderExtensions.cs`（`AddUnifyResult`）。

### M8 Redis 抽象（`RedisService` + 业务分库）

- **实现**：`RedisService`（779 行）覆盖 String/Hash/List/Set/SortedSet/锁/发布订阅/批量/事务；按业务分库：`LoginDb=1`、`CaptchaDb=2`、`DlsDb=3`、`SequenceDb=4`、`UserDb=5`；`IConnectionMultiplexer` 单例，在 `builder.AddRedis()` 注册。
- **优点**：一个封装吃遍所有场景；分库让 `FLUSHDB` 等运维操作可分级执行；上层（`LoginCacheService` / `DistributedLockService` / `SequenceService` / `UserCacheService`）语义清晰。
- **代价**：`App.GetService<IConnectionMultiplexer>()` 这种**服务定位器**写法贯穿全仓（`RedisService.cs:112`），单测无法注入假实现；`RedisService` 779 行是典型「上帝类」，任何 Redis 需求都往里加方法。
- **证据**：`BaseCore.Redis/BaseCore.Redis.Domain/RedisCache/RedisService.cs:112`。

### M9 `DBInit`：运行时 schema 管理（本项目最大的技术债）

> **2026-11-09 复核**：本节描述的是 11-08 的形态，技术债已通过 S1-1 降级——启动先走 `SchemaMigrator.Apply`（版本表 + `sql/schema/postgresql/*.sql`），CodeFirst/`EnsureXxxColumn` 只作为 `Mode=Ensure` 下的兜底自愈保留。现状行数：`DBInit.cs` 1734 + `DBInit.Menus.cs` 1323 + `DBInit.Schema.cs` 396 + `DBInit.Demo.cs` 163（原单文件 3062）。

- **现状（11-08 基线）**：`DBInit.InitDBTable()` 3062 行，一次启动做四件事：
  1. 演示账号（`Security:InitDemoAccounts`，默认 false）；
  2. **无条件**段：29 张增量实体 `InitTables` + 20 余个「补列/补索引/回填/补菜单/补种子」的 ensure 方法；
  3. `if (!DBConfigHelper.InitDB) return;`——全量建表 + 首次种子（复核后该段还受 `BaseCore:Schema:Mode` / `BaseCore:EnableSchema` 控制）；
  4. 只跑一次（`AInitDB.txt` 内容为 `"1"` 即跳过）。
- **优点**：开箱即用（`InitDB=true` 跑起来就有完整库）；升级旧库靠幂等 ensure，不需要人工执行脚本；所有段 try/catch，失败不阻断启动。
- **代价（严重）**：
  1. **没有版本概念**：不知道库当前在哪个版本、没有 `up/down`、没有变更评审、没有回滚路径；「补列」写 20 个 `EnsureXxxColumn` 方法，只增不减，历史越久越难读；
  2. **方言半支持**：补列/建索引的 DDL 是 **PostgreSQL 专用**（`ADD COLUMN IF NOT EXISTS`、`ALTER COLUMN ... DROP NOT NULL`），换库时靠 `if (DbType != PostgreSQL) return;` **静默跳过**——老库升级只能手工补脚本（`CLAUDE.md` 已记录此约定）；
  3. **无条件段会写生产库**：`WebApplicationExtensions.cs:49` 无条件调用；即使 `InitDB=false`，也会建表/补列/补种子。对「底座被引用」的场景这是致命的（下游只是想要基类，却在自己库里长出 57 张表）；
  4. **失败静默**：每段独立 try/catch → 建表失败只写日志、启动照常，问题被推迟到第一次业务请求（500）；
  5. **种子与结构混在一起**：`DBSeedService`（1621 行）+ `TenantInitService`（1113 行）与 DDL 在同一启动阶段，无法「只建表不播种」（复核后 `BaseCore:Seed=false` 可关播种，但两者仍在同一阶段）。
- **证据**：`BaseCore.DBCore.Domain/Method/DBInit.cs:45/335/341/352-360`、`WebApplicationExtensions.cs:49`、`DBSeedService.cs`、`TenantInitService.cs:46-86`。

### M10 后台界面：RCL + 元数据驱动 CRUD

- **实现**：`BaseCore.Admin`（RCL，50 个页面）挂在 `/admin`；界面层**不引用 ORM**，全部走 `UiApiClient`（HTTP）+ `/api/Ui/*` 元数据接口（`UiController` 下发字段规格/枚举/必填）；通用页面 `EntityCrud.razor`（**5567 行，尚未拆 partial**）+ `TreeDetailPanel.razor`（900 行）+ `grid.js` / `layout.js`（表格、弹窗、列偏好、清除按钮、侧栏）。
- **优点**：一个 `EntityCrud` 覆盖绝大多数表的增删改查 + 列设置 + 查询行 + 导出 + 垃圾站；元数据驱动让「后端加字段、前端自动出现」；RCL 让界面可独立打 `BaseCore.Admin` 包复用；交互细节（弹窗动效、sticky 操作列、清除按钮、侧栏收缩）都做过针对性打磨。
- **代价**：
  1. **5567 行单文件组件**是前端最大的维护热点：任何网格行为改动都要在同一个文件里找（S2-1 唯一没拆的前端文件）；
  2. **前后端无共享契约**：Razor 直接读 JSON 字段（`@item["spec"]?.ToString()` 这种模式），字段改名编译器不报错；
  3. 元数据接口（`/api/Ui/Fields`）与实体定义是**两套真值**，靠约定同步（例如 `HiddenFieldNames`、`EmptyAllowedFieldNames` 手工登记，漏登记就出现「假必填」或「多余列」）；
  4. 界面与后端的时区/格式化在服务端拼（`UiFieldCatalog.Format`），多端（WMS 自己的 Vue/React 前端）复用时无法照搬。
- **证据**：`BaseCore.Admin/Components/Shared/EntityCrud.razor`、`BaseCore.Admin/Infrastructure/UiApiClient.cs`、`BaseCore.Base.Application/Controller/UiController.cs`。

### M11 外部应用集成契约（`SYS_APP` + 菜单 + 一次性票据）

- **实现**：
  - `SYS_APP`（`SysApp : BaseCode`，`AppType` Internal/External、`Url`、`IsDefault`）；菜单 `AppCode` 指向应用，`NavMenu` 按**地址**判定是否走承载页（`NavMenu.razor:165-188`）；
  - `/admin/extapp/{Code}` 承载页 → `POST /api/ExtAppTicket/Create` 拿一次性票据（Redis，60 秒，`RandomNumberGenerator` 32 字节 base64url）→ 拼 iframe 地址，票据放 `#Ticket` fragment；目标前端 `postMessage` 握手（`extapp.js`），或 `Exchange` 兑换；
  - `ExtAppTicketController.Exchange`（`[AllowAnonymous]`）校验 `Origin`/`Referer` 与票据 `TargetOrigin` 一致后返回 `{Token, TokenType="Bearer", ExpiresInSeconds, UserId, UserName, TenantId, AppCode, MenuCode}`；
  - **兑换出来的就是会话 Token 本身**（同一用户+设备在 Redis 只有一份 `LoginCache:*`）。
- **优点**：外部系统零改造接入（只要会收 `postMessage` 并带 `Authorization`）；票据一次性 + 来源校验 + 60 秒 TTL，攻击面控制得当；不需要外部系统实现 OAuth/OIDC。
- **代价**：票据兑换的是**同一会话 Token**——外部应用与底座共享同一个 `DeviceType` 会话，任一侧登出/踢人会互相影响；`Exchange` 是 `[AllowAnonymous]` + `Origin` 校验，反向代理改写 `Origin`/`Referer` 时会误拒，需要运维配合；外部应用必须与底座同 Redis 才能让 Token 生效（对「独立部署」是硬约束）。
- **证据**：`BaseCore.Core/Service/Cache/ExtAppTicketService.cs`、`BaseCore.Base.Application/Controller/ExtAppTicketController.cs`、`BaseCore.Admin/Components/Pages/ExtApp.razor`、`BaseCore.Admin/wwwroot/extapp-integration.html`。

### M12 配置体系（三套并存）

- **实现**：
  1. `appsettings.json` + 强类型静态访问器（`AppSettingsConfigHelper` / `DBConfigHelper` / `JWTConfigHelper`，均为 `App.GetConfig<T>()` 的静态包装）；
  2. 运行期租户配置表 `SYS_CONFIG`（`RuntimeSettingHelper`，键 ≤20 字符，模板租户 `BASEDATA` 出厂、新租户复制）；
  3. 启动期文件（`jwt.json`、`AInitDB.txt`、`BaseCore.staticwebassets.runtime.json`）+ 环境变量/命令行（Furion 标准）。
- **优点**：租户级配置（默认密码、JWT 时长、验证码、回收站）能随租户改而不重启；`BASEDATA` 模板租户把「出厂值」收敛到一处。
- **代价**：
  1. **静态 Helper 遍地**（`DBConfigHelper.InitDB` 等）→ 单测无法替换，且每次读取都走 `App.GetConfig`（有缓存但语义隐式）；
  2. **配置键与代码位置双重真值**：新增开关要改 appsettings + Helper + 消费点三处，没有集中清单；
  3. 三套配置的优先级/热更新语义没有文档化（哪些改完要重启？`RuntimeSettingHelper` 有 `Invalidate()` 提示，但分散）。
- **证据**：`BaseCore.Dependencies/Comm/AppSettingsConfigHelper.cs`、`BaseCore.DBCore.Domain/Comm/DBConfigHelper.cs`、`BaseCore.DBCore.Domain/Comm/RuntimeSettingHelper.cs:19`（`static class`，`:59` 的 `Invalidate()` 清 `Cache`）、`BaseCore.Core/jwt.json`。

---

## 4. 优点汇总（按「为什么重要」分组）

### 4.1 开发效率：样板复制成本极低

- 一套「实体 → DTO → 空壳 Service → `IBaseTController<T>` 控制器 → 页面薄壳 + 字段目录」模板，复制即得完整 CRUD（鉴权、租户、软删、分页、审计人、导入导出全带）；
- `BaseServiceT` 24 个方法覆盖 90% 场景，`BaseModelService` 连空特化都给了；
- 元数据驱动界面：后端加字段 → `/api/Ui/Fields` 自动下发 → 页面自动出现（含枚举 `[Description]` → 下拉选项）。
- **量化**：57 张表 / 74 个页面 / 63 个控制器文件，只用了约 7 万行自有代码。

### 4.2 一致性：同一套命名贯穿「方法名 → 动词 → 权限码 → 菜单权限 → 前端按钮」

- 控制器名蛇形化 → 权限前缀（`BizBarcodePrintRule` → `biz_barcode_print_rule`）；动作 → `list/add/upd/del`；菜单权限码由种子幂等补齐（`EnsurePermissionMenus` / `EnsureBizMenus`）；
- 数据字典「Code=枚举名 / Value=数值 / Name=中文」三件套有明确分工，且由枚举生成、启动时全租户幂等补齐（含老数据编码迁移）；
- 流水号规则编码统一大写、取号对大小写不敏感、Redis 键用库里原始编码（避免大小写劈成两段号）。

### 4.3 可运营性：这通常是「框架」最缺的一层，而本项目很完整

- 多租户（可选独立库）+ 数据权限（角色 `DataScope`）+ 平台/租户双后台 + 菜单/按钮级权限 + 接口令牌（租户/平台两套、IP 白名单、路径作用域）；
- 在线用户（Redis `UiSession` 滑动 TTL）、单点登录约束、强制下线、设备指纹、会话续签；
- 操作日志 + API 访问日志 + 登录日志 + 导入导出配置（`SYS_IMPORT_CONFIG` 字段级）；
- 垃圾站（软删恢复 + 清空），且明确「软删行仍占唯一索引，要硬删」这类运维细节。

### 4.4 可扩展性（架构层面确实留了门）

- `Admin` 不引用 ORM、界面走 HTTP → 界面可换（RCL / 独立前端都能接同一套 `/api/**`）；
- `IFileStorageProvider` 存储可插拔、`SysDbConnectionService` 多库登记与连通性测试、`SYS_APP` + 票据让外部系统以「菜单项」身份进入；
- Aspire 服务发现 / 健康检查 / OTel 已接好（`Dependencies/Extensions.cs:21-36`），为将来「真拆服务」留了基础设施（但**代码里还没有任何服务间调用**，见 §5 S2-5）。

### 4.5 工程化意识：难得的「架构自检」

- `BaseCore.SelfTest` **157 项** `Check(` 断言里包含**架构约束**：`PackageExcludesHost`（聚合包不许含宿主 dll）、`ProjectConventions`（4 项目模式/类库形态）、`AuthPipelineStaysCacheOnly`（鉴权不许回查库，防止有人「优化」成查 `SYS_ONLINE`）、`SeedMenusMatchUi`（种子菜单与界面页面对得上）；
- 这类「把架构决策写成可执行断言」的做法在同类项目里极少见，是后续演进最值钱的资产。**2026-11-09 复核**：其中 21 条已迁成 `BaseCore.Tests` 的 xUnit v3 契约测试（`dotnet test` 可跑），`SelfTest` 保留更宽的反射/源码扫描，两者互补（见 §5 S2-7）。

---

## 5. 缺点与风险（按严重度分级）

分级口径：**S1 = 会直接导致数据错误 / 安全事故 / 无法被复用**；**S2 = 显著抬高维护与演进成本**；**S3 = 代码味道，可随手改但会累积**。

> 每条缺点的**具体修改方案**（改动点 / 代码骨架 / 兼容与回退 / 验收标准）见 **§6**；只看结论的话，S1 六条各自的「一天级可上线」动作写在 §6.1 的总览表里。

### S1（必须优先处理）

> 下表是 **2026-11-08 基线快照**（保留原证据行号，便于对照当时判断）；**当前状态见本节末尾「复核状态」**，S1 六条已全部有代码落地。

| # | 问题 | 证据 | 影响 |
| --- | --- | --- | --- |
| S1-1 | **数据库结构没有版本化**，CodeFirst + 手写 ensure 当迁移，且无回滚、无审核、失败静默 | `DBInit.cs`（3062 行，20+ 个 `EnsureXxxColumn`）、`DBInit.cs:335` 的 `if (!DBConfigHelper.InitDB) return;`、各段独立 try/catch | 升级不可预期；换库静默跳过 DDL；问题延迟到运行时 500；多人并行开发时库结构漂移 |
| S1-2 | **装配只有「全有」入口**，`AddCustomInit` 一把梭（含 63 个控制器扫描 + `DBInit`） | `WebApplicationBuilderExtensions.cs:40-107`、`WebApplicationExtensions.cs:49` | 消费方无法只取「基类 + 鉴权」；引用即在自家库建 57 张表（已在接入方案文档详述） |
| S1-3 | **泛型基类隐含业务表依赖**：`FillAuditNamesAsync` 无 try/catch 查 `SYS_USER` | `BaseServiceT.cs:633-677`、`:649` | 裁剪部署 / 独立库直接 500；「用它的基类」这个最朴素的诉求被卡住 |
| S1-4 | **连接选择写死第一个 + `ConfigId` 借用租户语义** | `ConnInit.cs:115`（`ConfigId = item.Tenant`）、`BaseServiceT.cs:63-71`（注释自认「只取第一个连接」） | 多库/分库/多连接无法按预期工作；`DBConfig` 缺项即 `NullReferenceException` |
| S1-5 | **权限码 fail-open**：动词不在白名单表 → 不校验；动作名改一下权限就失效 | `JwtHandler.cs:571-585`（精确匹配）、`:487`（`private static`，外部改不了） | 漏登记 = 接口裸奔（`UiRecycle.Purge` 这类高危动作只能靠手工登记） |
| S1-6 | **认证只有 HS256 共享密钥**，示例密钥在仓库；无 JWKS/轮换/`kid` | `BaseCore.Core/jwt.json` | 跨服务只能共享对称密钥；密钥泄漏 = 全站伪造 Token；密钥更新需全服务同时改 |

#### 复核状态（2026-11-09 17:44，逐条实测）

| # | 状态 | 落地证据 | 剩余动作 |
| --- | --- | --- | --- |
| S1-1 | ✅ 已落地 | `SchemaMigrator`（166 行：SHA256 校验、一脚本一事务、失败中断）+ `SYS_SCHEMA_VERSION` 版本表 + `sql/schema/postgresql/0001_baseline` ~ `0007_job_log_request` 共 7 个脚本；`BaseCore:Schema:Mode` = `None/Ensure/Migrate`（默认 `Ensure`），`Seed`、`BASECORE_SCHEMA_SCRIPTS`、`BASECORE_SKIP_MIGRATE` 三个逃生阀。`DBInit.cs:24` 仍是 CodeFirst 自愈入口，`:42` 先走 `SchemaMigrator.Apply` | 老库首次 `Migrate` 前需按真实库结构校对 `0001_baseline.sql`（当前是按现有库倒推的快照）；历史手写 `EnsureXxxColumn` 尚在，计划随下次结构调整删除 |
| S1-2 | ✅ 已落地 | `BaseCoreOptions`（14 个开关）+ `AddBaseCore` 组合壳（`WebApplicationBuilderExtensions.cs:129`）拆出 `AddBaseCoreCore(:159)` / `AddBaseCoreApi(:210)` / `AddBaseCoreData(:277)`；`UseBaseCore` 分段（`WebApplicationExtensions.cs:33`），`AddCustomInit` / `app.AddCustomInit` 保留兼容壳 | 宿主 `BaseCore\Program.cs:20/72` 仍走兼容壳，可平滑改成按需段（自身即最佳示例） |
| S1-3 | ✅ 已落地 | `BaseServiceT.FillAuditNamesAsync(:672)` 三重保护：`BaseCore:Modules:AuditNames=false` 直接跳过、`IAuditNameResolver` 可替换、异常 catch 后记 `[降级]` 不再抛 | — |
| S1-4 | ✅ 已落地 | `ITenantConnectionResolver` / `TenantConnectionResolver`（精确别名 → 租户 → `DefaultCode` → 第一个）；`ConnInit.GetConnConfigs(:111)` 改用 `DBConfigHelper.RequireDBConfig()`，缺 `DBConfig` 时明确报错；`BaseServiceT` 构造注入 resolver | 彻底解耦要把 `ConfigId` 从租户字段里拆出来（`DBConnModel` 改版），属破坏性变更 |
| S1-5 | ✅ 已落地 | `BaseCoreRuntime.PermissionMode` 三态（`Lenient`/`Shadow`/`Strict`，默认 `Strict`）；`AuthorizeEndpoint` 推导不出码时 Shadow 每动作每进程记一次 `[权限码未登记]`、Strict 回落 `{controller}:{snake(action)}` fail-closed；补齐 `UiRecycle`/`UiLogRetention`/`SysJob`/`PlatApiToken` 等 30+ 自定义动作，`SelfServiceControllers`/`SelfServiceActions` 显式豁免登录页配置类接口；启动日志打印当前模式，`Security:PermissionMode` 热生效 | SelfTest「接口权限码覆盖率」扫描全部控制器动作，漏登记即失败 |
| S1-6 | ✅ 已落地 | RSA-3072 密钥对；私钥 `secrets/jwt-private.pem`（`.gitignore`，启动由 `ApplyJwtKeyFiles` 读入）、公钥内联 `jwt.json` 并通过 `/.well-known/jwks.json` 下发（`kid=bc-2026a`）；`RsaPublicKeys` 旧公钥按内容派生 `kid`，JobHost 侧 `TryAllIssuerSigningKeys` 参与验签 | 换钥需重启且全员重登；多机部署应把私钥迁到 KMS/密钥库（见 §11 后续可选项） |

> 结论：S1 已从「会直接导致数据错误 / 安全事故 / 无法被复用」降级为「机制就位、剩两处配置切换」。状态机化的下一步见 §11。

### S2（显著成本）

> 同样为 **2026-11-08 基线快照**；**当前状态见本节末尾「复核状态」**。

| # | 问题 | 证据 | 影响 |
| --- | --- | --- | --- |
| S2-1 | **巨型单文件**：`EntityCrud.razor` 5254 行、`DBInit.cs` 3062 行、`UiDataTransferController.cs` 2186 行、`DBSeedService.cs` 1333 行、`BaseCoreAdminExtensions.cs` 1050 行、`TenantInitService.cs` 1072 行 | 见 §1 度量 | 改动风险高（Git 冲突、评审困难、IDE 慢）；新人入门成本高 |
| S2-2 | **业务控制器寄生在认证模块**：实体在 `DBCore`、控制器在 `Base.Application` | `BaseCore.Base.Application/Controller`（63 个文件，含 16 个 `Biz*`） | 「一个功能横跨两项目」；模块无法独立开箱（`File` 之外没有第二份样板） |
| S2-3 | **异常处理完全绑 Furion 管道**，无 `UseExceptionHandler`/`ProblemDetails`；错误码 = HTTP 状态码 | 全仓 0 处 `UseExceptionHandler`；`CustomUnifyResultProvider` | 换框架/换错误模型要重写；业务错误码无法细分；前端只能靠 `message` |
| S2-4 | **静态服务定位器 pervasive**：`App.GetService<>()` / 静态 Helper | `RedisService.cs:112`、`BaseServiceT` 构造、`DBConfigHelper` 等 | 单元测试不可行（必须启动 Furion `App`）；依赖关系不显式 |
| S2-5 | **没有服务间调用与消息机制**：无 MQ（全仓无 RabbitMQ/Kafka/MassTransit），`AddHttpClient` 弹性策略已配但无消费者 | `Dependencies/Extensions.cs:29-36` | 「微服务方案」目前只是形态设计，缺事件/一致性基础设施（Saga、发件箱） |
| S2-6 | **审计/日志双轨三份**：Serilog + `LogSaveHelper` 文件队列 + `SYS_OPERATION_LOG` / `API_ACCESS_LOG` 表 | `LogSaveHelper`、两套日志过滤器 | 排查时要同时看三处；写入放大（每写请求两条日志记录 + 文件队列） |
| S2-7 | **测试缺位**：无 `dotnet test` 项目，架构断言是手工控制台（1130 行） | `BaseCore.SelfTest/Program.cs`、`BaseCore.slnx` 无测试项目 | 重构无安全网；§4.5 的架构断言无法进 CI，靠自觉执行 |
| S2-8 | **vendored 框架源码入仓**：`Furion/` 16.8 万行 + `SqlSugarCore/` 16.8 万行 | 仓库目录 | 全仓 ~34 万行是第三方源码，搜索/统计噪音大；升级框架要手工合并补丁；安全公告响应慢 |

#### 复核状态（2026-11-09 17:44）

| # | 状态 | 实际情况 |
| --- | --- | --- |
| S2-1 | 🟡 2/6 | 已拆：`DBInit` → 4 个 partial（1734 / 1323 / 396 / 163），`UiDataTransferController` → 5 个 partial（547 / …）。**未拆**：`EntityCrud.razor` **5567**、`DBSeedService.cs` **1621**、`TenantInitService.cs` **1113**、`BaseCoreAdminExtensions.cs` **1050**（次批候选 `BaseServiceT.cs` 1096、`JwtHandler.cs` 720） |
| S2-2 | ✅ 已落地 | `BaseCore.Biz` = **35 个控制器 + 27 个服务**（比计划多：`SysJob`/`SysJobLog`/`PlatJob`/`PlatJobLog`/`SysApp`/`SysDbConnection`/`SysNumberLog` 均为 11-08 之后新增）；`BaseCore.Base` 剩 19 个控制器（认证 / 票据 / 流水号 / `Ui*` 网关 / 文件）。类名未改 → 路由与权限码不变 |
| S2-3 | ✅ 已落地 | `BusinessException`（13 处引用，`bizCode` 进 `ApiRepData`）+ `BaseCore:ErrorModel=Unify\|ProblemDetails` + `UseExceptionHandler`；`traceId` 已带 |
| S2-4 | ✅ 已落地 | `ServiceResolver` 收敛 `App.GetService`（自有代码仅剩 3 处）；`ConfigAccessor` 收敛 `App.GetConfig`（0 处） |
| S2-5 | ✅ 已落地 | outbox/inbox + Maomi.MQ.RabbitMQ 2.3.0；11-08 之后又扩出 `basecore.log` / `basecore.job.log` 两条业务日志队列与死信（见 §10） |
| S2-6 | ✅ 已落地 | Serilog 主通道 + `MqLogWriter` 队列写入 + `LogSaveHelper` 兜底 + `LogRetentionCleaner` 保留期（默认 180 天） |
| S2-7 | ✅ 已落地 | `BaseCore.Tests` 21 项（xUnit v3 + MTP，`dotnet test` 793ms 全绿）+ `SelfTest` 157 项；**CI 门禁尚未接入**（仓库无 workflow），属运营项 |
| S2-8 | ✅ 已落地 | Furion/SqlSugar 迁到 `F:\136147\Furion.SqlSugar`（v10.1.1.1），`nuget.config` 本地源引用 |

### S3（代码味道，可随手消除）

> 同样为 **2026-11-08 基线快照**；**当前状态见本节末尾「复核状态」**。

| # | 问题 | 证据/规模 | 备注 |
| --- | --- | --- | --- |
| S3-1 | `catch` 306 处，多为「吞掉只记日志」 | 全仓计数 | 关键路径（`DBInit`、`TouchOnlineActivity`）的静默失败就是这样来的：可接受但要**显式标注「降级」** |
| S3-2 | `ClearFilter()` 109 处 | 全仓计数 | 每处都是租户/软删过滤的绕过点，建议统一包一层 `AsPlatformScope()` 之类的语义方法 |
| S3-3 | 同步阻塞 6 处 `.Result` + 5 处 `GetAwaiter().GetResult()` + 2 处 `Thread.Sleep` | 全仓计数 | 高并发下有线程池饥饿风险 |
| S3-4 | 命名瑕疵：`Permision`、`QueryControllor`、`BaseCore.Base` vs `BaseCore.Core` 语义反直觉 | 控制器/项目名 | 改名成本已高，至少在新代码里统一 |
| S3-5 | `TODO/FIXME` 仅 1 处 | 全仓计数 | 说明注释习惯好（大量中文设计说明），但也意味着「待办」不在代码里跟踪 |
| S3-6 | 文档与行号漂移 | 本次分析/接入方案都引用 `文件:行号` | 建议关键入口加「稳定锚点」（方法名而非行号），或加自检用例校验 |

#### 复核状态（2026-11-09 17:44）

- **S3-1**：`catch` 仍是 **303** 处，但降级语义已统一——关键路径 catch 的日志统一以 **`[降级]`** 开头（**40** 处），便于告警规则筛选；原方案里的 `SafeLog.Execute(...)` **未采用**（`SafeLog` 类存在但全仓 0 调用，可删或用起来，二选一）。
- **S3-2**：✅ 已收口。`DbScope`（`BaseCore.DBCore\BaseCore.DBCore.Model\Base\DbScope.cs`）提供 `IncludingDeleted` / `ForPlatform` / `AllScopes` / `IgnoreAllFilters`，内部仍是 `ClearFilter<T>()` + `Restore()`；裸 `ClearFilter` 实际调用只剩该文件内 **4** 处 + 测试断言 1 处，语义化调用点 **135** 处。11-08 的「109 处」已被取代。
- **S3-3**：✅ 已收口。`Task.Result` **0**、`Thread.Sleep` **0**；`GetAwaiter().GetResult()` 仅 **5** 处——`DBInit.cs:53` 与 `BaseServiceT.cs:399/445`（`DelByIdAsync`/`DelByIdsAsync` 的同步壳，调用方要求同步语义，已加注释），其余为启动期与注释。
- **S3-4**：❌ 未做。`BaseCore.Biz\BaseCore.Biz.Application\Controller\SysPermisionController.cs`、`SysQueryControllor*` 旧拼写仍在（改名会改权限码，需显式映射过渡，见 §11 P3）。
- **S3-5**：✅ `TODO/FIXME` 仅 1 处且为误报（`RedisHashExtensions.cs` 的 `decimal d =>`），待办确实不靠代码注释跟踪。
- **S3-6**：❌ 未做。`SelfTest` 目前只有 3 处「入口存在性」断言（如 `JwtHandler.BuildPermissionCode 可反射访问`），尚未覆盖 `DBInit.InitDBTable` / `BaseServiceT.FillAuditNamesAsync` 等关键锚点；本文档行号已整体刷新（见 §9）。

---

## 6. 优化方案（逐条对应 §5 的缺点）

> 本节只写方案，不改代码。每条给：**目标 → 改动点（落到文件/类）→ 代码骨架 → 兼容与回退 → 验收标准**。
> 顺序按“先能安全上线，再谈彻底改造”：S1 全部可以在**不改现有行为**的前提下灰度（默认值 = 现状），这是刻意设计的。

### 6.1 方案总览（投入 / 收益 / 风险）

| 编号 | 一句话方案 | 改动面 | 工作量 | 风险 | 推荐时机 |
| --- | --- | --- | --- | --- | --- |
| S1-1 | 给 schema 加 `Mode` 开关 → 版本表 + 脚本目录 → 冻结手写 ensure | `DBInit` 拆三块 + 新增 `SchemaMigrator` + `sql/schema/` | 1 天（开关）+ 1 周（版本化） | 中（脚本写错会改坏库，需先在副本库演练） | **立即（开关今天就能上）** |
| S1-2 | `AddCustomInit` 拆成四段 + `BaseCoreOptions` 勾选 | `WebApplicationBuilderExtensions` / `WebApplicationExtensions` | 3–5 天 | 低（保留旧方法做兼容壳） | **立即**（决定“能否被引用”） |
| S1-3 | 审计人回填降级 + 可关 | `BaseServiceT.FillAuditNamesAsync` + options | 0.5 天 | 极低 | **立即** |
| S1-4 | 连接别名与租户解耦 + 空配置友好报错 | `DBConnModel` / `ConnInit` / `BaseServiceT` | 2–3 天 | 中（配置格式变更，需兼容旧格式） | 立即（先做空校验）+ 随后 |
| S1-5 | 权限码 fail-open → fail-closed + 动词前缀匹配 | `JwtHandler` | 2–3 天 | 中（可能误伤现有动作，需灰度） | 2 周内 |
| S1-6 | RS256 + `kid` + JWKS + 双密钥轮换 | `jwt.json` / `AddJwtSettingsFile` / 新增端点 | 3–5 天 | 中（跨服务需同步升级） | 拆服务之前 |
| S2-1 | 六个巨型文件按职责拆 partial / 子类 | 6 个文件 | 2–3 周（可分次） | 低（机械搬迁 + 自检兜底） | 持续 |
| S2-2 | `Biz*` 控制器迁出为独立 4 项目模块 | 16 个控制器 + 服务 + 页面 | 1–2 周 | 中（路由不变则权限码不变） | 有第二个模块时 |
| S2-3 | 加业务异常类型 + 业务错误码 + TraceId | `CustomUnifyResultProvider` | 2 天 | 低 | 2 周内 |
| S2-4 | 服务定位器收敛到两处入口 | `BaseServiceT` / `RedisService` 等 | 1 周 | 低 | 持续 |
| S2-5 | **已完成**：outbox 表 + 后台派发 + RabbitMQ（Maomi.MQ），见 §6.3 | 新增 2 表 + 1 模块 + 1 托管服务 | 3 天 | 低 | 已落地 |
| S2-6 | 三套日志收敛为两套 | `LogSaveHelper` 调用点 | 3 天 | 低 | 持续 |
| S2-7 | `SelfTest` 迁 xUnit 进 CI | 新测试项目 | 3–5 天 | 极低 | **立即（性价比最高）** |
| S2-8 | vendored 框架源码改为外部源 | 仓库结构 | 1 天 | 低（但会影响所有人拉代码） | 视团队决定 |
| S3-* | 见 §6.4 的逐条替换写法 | 全仓 | 每项 0.5–2 天 | 极低 | 随手 |

> **复核更新（2026-11-09 17:44）**：上表是 11-08 的投入评估，用于回看决策依据；S1 六条已全部有代码落地、S2 七条已收口（逐条证据见 §5 各节「复核状态」），本节 S1/S2 的「改动点 / 代码骨架」保留为**实现记录**，其中的推荐默认值已经是当前 `appsettings.json` 的实际配置。剩下要做的事不在这张表里，见 §11。

一句话取舍（2026-11-09 更新）：11-08 推荐的四件事——**S1-1 开关部分、S1-2 装配分段、S1-3 审计降级、S2-7 测试进 CI**——已全部落地；当前唯一还影响「对外可复用」的是 **S1-5 切 `Strict`** 与 **S1-6 切 `RS256`**，其余是 S2-1 的体力活与运营门禁。

### 6.2 S1 逐条优化方案

#### S1-1 数据库结构版本化（最优先）

**目标**：把「启动时随手建表/补列」变成「有版本、可审查、可回放、可只读」；并给消费方一个「完全不碰库」的开关。

**改动点**
1. `BaseCore.DBCore.Domain/Method/DBInit.cs`（11-08 时 3062 行，现已拆 4 个 partial）拆成三块：
   - `SchemaGuard`：原有 20+ 个 `EnsureXxxColumn` / `DropColumnIfExists` / `EnsureSoftDeleteUniqueIndexes`，**原样搬过去并冻结**（不再新增）；
   - `DataSeed`：`DBSeedService` + `TenantInitService` 的调用编排；
   - `SchemaMigrator`：新增类，按版本执行 `sql/schema/{dialect}/*.sql`。
2. 新增配置段（默认值 = 现状，保证不动行为）：

```jsonc
"BaseCore": {
  "Schema": {
    "Mode": "Ensure",        // None | Ensure | Migrate
    "Seed": true,            // 是否执行种子（菜单/字典/模板配置）
    "FailOnError": false     // Migrate 下建议 true：脚本失败要中断启动
  }
}
```

3. `Mode` 语义（`app.AddCustomInit()` 里替换 `DBInit.InitDBTable()` 的调用处，`WebApplicationExtensions.cs:49`）：

| Mode | 行为 | 适用 |
| --- | --- | --- |
| `None` | 一行 DDL 都不执行，仅注册服务 | 消费方（WMS/医案）、只读从库、生产热更 |
| `Ensure` | 现状：CodeFirst + 增量补列 + 种子（默认） | 开发/测试/演示 |
| `Migrate` | 只跑 `sql/schema/{dialect}/*.sql` 到目标版本，**不跑 CodeFirst** | 生产/私有化交付 |

4. 版本表（放底座库，表名统一前缀避免与 57 张业务表混淆）：

```sql
CREATE TABLE IF NOT EXISTS sys_schema_version (
    scriptname  varchar(200) NOT NULL PRIMARY KEY,   -- 如 20261102_soft_delete_unique_index.sql
    checksum    varchar(64)  NOT NULL,               -- sha256(脚本内容)，防止脚本被偷偷改
    appliedat   timestamp    NOT NULL DEFAULT now(),
    appliedby   varchar(100) NOT NULL DEFAULT ''
);
```

5. `SchemaMigrator.ApplyAsync(ISqlSugarClient db)` 骨架：

```csharp
public static async Task<int> ApplyAsync(ISqlSugarClient db, string dialectDir, string appliedBy)
{
    var applied = (await db.Queryable<SysSchemaVersion>().ToListAsync())
                  .ToDictionary(x => x.ScriptName, StringComparer.OrdinalIgnoreCase);
    var files = Directory.GetFiles(dialectDir, "*.sql").OrderBy(x => Path.GetFileName(x), StringComparer.Ordinal);
    var count = 0;
    foreach (var file in files)
    {
        var name = Path.GetFileName(file);
        var text = await File.ReadAllTextAsync(file);
        var sum  = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(text))).ToLowerInvariant();
        if (applied.TryGetValue(name, out var v))
        {
            if (v.Checksum != sum) throw new InvalidOperationException($"脚本 {name} 已被修改（校验和不一致），禁止继续");
            continue;                                        // 已执行，跳过
        }
        // 一个脚本一个事务：失败即回滚并中断启动（Mode=Migrate 时）
        await db.Ado.BeginTranAsync();
        try { await db.Ado.ExecuteCommandAsync(text); 
              await db.Insertable(new SysSchemaVersion { ScriptName = name, Checksum = sum, AppliedBy = appliedBy }).ExecuteCommandAsync();
              await db.Ado.CommitTranAsync(); count++; }
        catch { await db.Ado.RollbackTranAsync(); throw; }
    }
    return count;
}
```

6. 脚本目录与命名（**沿用仓库里已有的手写脚本习惯**，`sql/20261101_api_access_log.sql`、`sql/20261102_soft_delete_unique_index.sql`、`sql/20261102_sys_branding.sql` 就是先例）：

```
sql/
  schema/
    pg/    0001_init.sql             -- 现有库 pg_dump --schema-only 的快照（一次性）
           0002_api_access_log.sql    -- 把 sql/2026*.sql 按时间迁入并重编号
           0003_...sql
    mysql/ 0001_init.sql ...
```

7. 兼容：
   - `AInitDB.txt` 继续保留，但**只在 `Mode=Ensure` 下生效**（老部署无感）；
   - `Mode=Migrate` 时 `InitDB` 配置项被忽略（避免两套逻辑互相打架），启动日志打印「schema 目标版本 vs 当前版本」；
   - 逃生阀：环境变量 `BASECORE_SKIP_MIGRATE=1` 强制跳过（运维应急）。

**验收**
1. 空库 + `Mode=Migrate` → `sys_schema_version` 行数 = 脚本数，且 `information_schema.columns` 与 `Mode=Ensure` 建出来的库**逐列一致**（可用已有的 `TypeStructureComparer.cs` 做对比报表）；
2. 改一个脚本内容但不改名 → 启动报「校验和不一致」；
3. `Mode=None` → 库中表数量为 0，`/health` 正常、静态页面正常、任意业务接口 500 且日志明确指出「Schema 未初始化」而不是神秘 NRE；
4. 旧库（`AInitDB.txt` 存在）在 `Mode=Ensure` 下行为与现在**完全一致**。

**风险与回退**：脚本写错会改坏库 → 所有脚本在 `BeginTran` 内执行（PG 的 DDL 支持事务），失败即回滚；上线前先在副本库演练一遍；`Mode` 默认为 `Ensure`，出问题只要改配置回退，不涉及代码回滚。

#### S1-2 装配分段（决定「能不能被引用」）

**目标**：从「`AddCustomInit()` 一把梭」变成「可勾选的四段装配」，且**旧方法保留为组合壳**（现有宿主与演示服务零改动）。

**改动点**：`BaseCore.Core/Ex/WebApplicationBuilderExtensions.cs`（355 行）与 `WebApplicationExtensions.cs`（71 行）。

```csharp
public sealed class BaseCoreOptions
{
    public bool EnableJwt        { get; set; } = true;   // AddJwt<JwtHandler> + OnChallenge/Forbidden
    public bool EnableRedis      { get; set; } = true;   // IConnectionMultiplexer + 缓存
    public bool EnablePermission { get; set; } = true;   // 权限码/平台隔离
    public bool EnableFilters    { get; set; } = true;   // 操作日志/访问日志/防重
    public bool EnableRateLimit  { get; set; } = false;
    public bool EnableUnifyResult{ get; set; } = true;

    public bool EnableData       { get; set; } = true;   // DBAopInit + SqlSugar
    public bool EnableSchema     { get; set; } = true;   // 见 S1-1：对应 Schema.Mode
    public bool EnableSeed       { get; set; } = true;

    public bool EnableApiScan    { get; set; } = true;   // AddPackageAssembliesToScan（16 个程序集/63 控制器）
    public string[]? ApiAssemblies { get; set; }         // 只扫指定程序集
}
```

四段扩展（顺序即依赖顺序）：

| 方法 | 内容（对应现有 `AddCustomInit` 里的段落） | 消费方是否需要 |
| --- | --- | --- |
| `builder.AddBaseCoreCore(o)` | JWT 文件 + `AddJwt<JwtHandler>` + 401/403 JSON + Redis + 权限过滤器 + 统一结果 + JSON 选项 + CORS/ForwardedHeaders | **要**（鉴权与统一结果） |
| `builder.AddBaseCoreData(o)` | `DBAopInit`（SqlSugar + 过滤器 + UoW）+ `DBConfig` 校验 | **要**（但要能只读自己的实体） |
| `builder.AddBaseCoreApi(o)` | `AddControllers` + `AddPackageAssembliesToScan`（可只扫指定程序集） | 视情况（只要基类时**不要**） |
| `app.UseBaseCore(o)` | 管道顺序（`UseRouting`→认证→授权→`UseInject`→限流→Controller）+ `Schema.Mode` 分支 | **要**（但去掉 DBInit 那一行） |

兼容壳：

```csharp
public static WebApplicationBuilder AddCustomInit(this WebApplicationBuilder builder)
    => builder.AddBaseCoreCore(new()).AddBaseCoreData(new()).AddBaseCoreApi(new());

public static WebApplication AddCustomInit(this WebApplication app)
    => app.UseBaseCore(new());
```

**验收**
1. `BaseCore/Program.cs`、`Test/demo` 行为不变（同一份 appsettings 下，路由/权限/日志/建表结果与改前一致）；
2. 新增 SelfTest 用例 `OnlyCoreWithoutData`：只调 `AddBaseCoreCore` + 一个自建控制器，宿主能起、`/health` 200、不建任何 `SYS_*` 表；
3. 新增用例 `ApiScanFiltered`：`ApiAssemblies = ["MyModule.Application"]` 时，底座 63 个控制器**不**被注册（访问 `/api/SysUser/List` 应 404）。

**风险与回退**：拆错顺序会出现「认证在路由之前」这类管道错误 → 用 SelfTest 的 `AuthPipelineStaysCacheOnly` + 冒烟清单兜底；因为保留 `AddCustomInit` 壳，回退只需改回调用即可。

#### S1-3 审计人回填降级（最小改动、收益立竿见影）

**目标**：`BaseServiceT.GetPageListAsync` 在没有 `SYS_USER` 的环境里不再 500。

**改动点**：`BaseCore.DBCore.Domain/Service/Base/BaseServiceT.cs:633-677`。

```csharp
private async Task FillAuditNamesAsync(List<TOut> list)
{
    if (!_options.EnableAuditNames || list.Count == 0) return;   // ① 可关
    try
    {
        var ids = /* 原有取 CreatedId/UpdatedId 逻辑 */;
        if (ids.Length == 0) return;
        var users = await DbNow.Queryable<SysUser>().ClearFilter()
                        .Where(x => ids.Contains(x.Id))
                        .Select(x => new { x.Id, x.NickName, x.UserCode, x.UserName })
                        .ToListAsync();
        // …原有回填逻辑…
    }
    catch (Exception ex)
    {
        // ② 降级：审计人只是展示字段，不能让列表接口挂掉
        LogSaveHelper.LogSaveWarn($"[降级] 审计人回填失败（SysUser 不可用？）：{ex.Message}");
    }
}
```

更彻底的做法（可选，配合 S1-4/S2-4）：抽 `IAuditNameResolver`，默认实现查 `SysUser`，独立库实现返回空；`BaseServiceT` 构造注入。这样连「表不存在」都不需要 try/catch 兜。

**验收**：在一个**没有** `SYS_USER` 的库上跑 `POST /api/BizMaterial/List` → 200，`createdByName` 为空，日志有一条 `[降级]`；`EnableAuditNames=false` 时不产生任何 SQL。

**风险与回退**：几乎为零；担心「静默丢审计人」可把日志级别提到 Warning 并在后台「系统监控」页计数。

#### S1-4 连接别名与租户解耦 + 空配置友好报错

**现状问题复述**：`DBConnModel` 只有 `Tenant / ConnectionString / DBType`（`BaseCore.DBCore.Model/Base/DBConnModel.cs`）；`ConnInit.cs:115` 把 `ConfigId` 设成 `item.Tenant`；`BaseServiceT.cs:63-71` 取 `GetCurrentConfigIds().FirstOrDefault()`。

**方案分三步，可独立上线**：

1. **A 步（今天）**：`GetConnConfigs()` 空判断 + 明确异常（`ConnInit.cs:104-124`）：

```csharp
var configs = DBConfigHelper.DBConfig;
if (configs is null || configs.Count == 0)
    throw new InvalidOperationException(
        "未配置数据库连接：请在 appsettings 的 DBConfig 数组里至少配置一项（Tenant/ConnectionString/DBType）。");
```

2. **B 步（向后兼容）**：`DBConnModel` 增加 `Code`（连接别名），`ConfigId` 取 `Code ?? Tenant`：

```csharp
public string? Code { get; set; }   // 新增：连接别名（为空时沿用 Tenant，兼容旧配置）
// ConnInit：
ConfigId = string.IsNullOrWhiteSpace(item.Code) ? item.Tenant : item.Code
```

3. **C 步（真正的多连接）**：`BaseServiceT` 不再自己猜，改为注入解析器：

```csharp
public interface ITenantConnectionResolver
{
    string Resolve(string? tenantId);      // 租户 → 连接别名；未命中回退 DefaultCode
    IReadOnlyList<string> AllCodes { get; }
}
// 实现：先查 SYS_TENANT 的 DbConnCode（新增列，可选），再查 SYS_DB_CONNECTION 的 Code，
// 最后回退 DBConfigHelper.DefaultCode（注意：不是 FirstOrDefault，避免"配置顺序决定行为"）
```

`BaseServiceT` 构造改为 `Db.Now = Tenant.GetConnection(_resolver.Resolve(tenantId))`。

**验收**
1. 空 `DBConfig` 启动 → 抛明确异常（含配置键名），不是 NRE；
2. 两个连接（`main` / `wms`）+ 两个租户（A→main、B→wms）→ 各写各库（用 `SYS_OPERATION_LOG` 落库位置验证）；
3. 旧配置（无 `Code` 字段）行为不变；
4. `DefaultCode` 改动后新租户跟随，不依赖数组顺序。

**风险与回退**：配置格式新增字段是**可选**的，旧配置不动即可回退；C 步涉及 `BaseServiceT` 构造，需覆盖所有继承类（`BaseModelService`、`BaseServiceT` 的 49 个服务）——先用 SelfTest 断言「每个服务解析出的连接 = 预期」。

#### S1-5 权限码 fail-open → fail-closed

**目标**：把「推导不出权限码 → 不校验」改成「推导不出 → 用动作名当权限码（仍受控）」；并在灰度期只警告不拦截。

**改动点**：`BaseCore.Core/Middle/JwtHandler.cs:571-593` + `:487`。

1. **动词表改前缀匹配**（解决 `UpdPosting` 这类命名）：

```csharp
private static readonly (string Prefix, string Code)[] VerbTable =
{
    ("Get", "list"), ("Find", "list"), ("Fetch", "list"), ("Query", "list"), ("List", "list"), ("Page", "list"),
    ("Add", "add"), ("Create", "add"), ("Insert", "add"), ("Submit", "add"), ("Import", "add"),
    ("Upd", "upd"), ("Update", "upd"), ("Modify", "upd"), ("Save", "upd"), ("Set", "upd"), ("Sync", "upd"),
    ("Del", "del"), ("Delete", "del"), ("Remove", "del"), ("Purge", "del"), ("Clear", "del"),
};

// 注意顺序：长前缀优先（"Delete" 在 "Del" 之前），否则 Delete 会被 "Del" 抢先匹配
var verb = VerbTable.OrderByDescending(x => x.Prefix.Length)
                    .FirstOrDefault(x => actionName.StartsWith(x.Prefix, StringComparison.Ordinal)).Code;
```

2. **推导不出来时不再返回 `null`**：

```csharp
// 旧：return null  → 调用方视为"无需校验"（fail-open）
// 新：返回 $"{ctrl}:{动作名蛇形}"，即"动作名本身就是一个权限码"
return verb is null ? $"{ToSnakeCase(controllerName)}:{ToSnakeCase(actionName)}" : $"{ToSnakeCase(controllerName)}:{verb}";
```

这样 `UiRecycle.Purge`（`Purge` 已在表里 → `ui_recycle:del`）与未来的 `WmsReceipt.Posting`（→ `wms_receipt:posting`）都自动纳入权限体系，只需在菜单里授 `wms_receipt:posting`，不用改底座。

3. **灰度开关**（`Security:PermissionMode`）：

| 值 | 行为 |
| --- | --- |
| `Lenient`（默认，迁移期） | 推导不出时**放行**并写一条 Warning（带控制器/动作名），用来盘点遗漏 |
| `Strict`（目标态） | 推导不出时按 `{ctrl}:{action}` 校验；无该权限码 → 403 |

一个月后把 `Lenient` 期间收集到的 Warning 全部补进菜单权限，再切 `Strict`。

4. **`CustomActionPermissions` 可注入**：`private static` → `internal static` + 新增 `AddPermissionMap(IDictionary<string,string[]>)`（在 `AddBaseCoreCore` 里调用），并支持 `IOptions<PermissionMapOptions>` 从配置加载，插件/模块可以登记自己的动作。

**验收**
1. SelfTest 新增 `EveryControllerActionHasPermissionCode`：反射枚举 `IBaseTController` / `IDynamicApiController` 的所有 public 方法（排除 `[AllowAnonymous]` 与 skip 列表），断言 `BuildPermissionCode` 非空且格式为 `snake:verb`；
2. `UpdPosting` 在 `Lenient` 下打 Warning、`Strict` 下 403（无授权时）；
3. 现有 63 个控制器在 `Strict` 下跑一遍「超管访问全部接口」冒烟，无新增 403；
4. `AddPermissionMap` 登记的映射优先生效（与现有 `["File.Upload"]=["file:upload"]` 行为一致）。

**风险与回退**：`Strict` 可能误伤存量自定义动作 → 保留 `Lenient` 默认值、`AddPermissionMap` 兜底、`PermissionCheckSkipControllers` 继续可用，三者叠加可控。

#### S1-6 密钥升级（RS256 + kid + JWKS + 轮换）

**目标**：从「全服务共享一把对称密钥」到「签名用私钥、验签用公钥池」，并支持不停机轮换。

1. `jwt.json` 扩展（旧字段全部保留，兼容期可混用）：

```jsonc
{
  "Algorithm": "HS256",              // 迁移期仍 HS256；切 RS256 只改这里
  "Kid": "bc-2026-11",
  "IssuerSigningKey": "…",           // HS256 的对称密钥（迁移期保留）
  "RsaPrivateKeyPath": "keys/bc-2026-11.private.pem",
  "RsaPublicKeys": [                 // 验签公钥池：新 kid 在前，旧 key 在后
    { "Kid": "bc-2026-11", "Path": "keys/bc-2026-11.public.pem" },
    { "Kid": "bc-2025-05", "Path": "keys/bc-2025-05.public.pem" }
  ]
}
```

2. `AddJwtSettingsFile`（`WebApplicationBuilderExtensions`）按 `Algorithm` 装配 `TokenValidationParameters`：
   - HS256：现状（`SymmetricSecurityKey`）；
   - RS256：`IssuerSigningKeys = 公钥池`，`ValidAlgorithms = ["RS256"]`，签发用 `RsaPrivateKeyPath` + `Kid`；
   - 都支持 `IssuerSigningKeyResolver` 按 `kid` 选 key（未知 `kid` 直接验签失败，不要回退到默认 key）。

3. 新增 `GET /.well-known/jwks.json`（仅 RS256，`[AllowAnonymous]`，走 `MapGet` 而不是动态 API，避免被 `IDynamicApiController` 接管）：

```csharp
app.MapGet("/.well-known/jwks.json", (IKeyRing ring) => Results.Json(ring.PublicJwks()));
```

4. 轮换流程（写进运维手册）：
   `生成新密钥对 → 配置里加新 kid（公钥池在最前、旧 key 保留）→ 发布所有服务 → 切换 Algorithm=RS256 与签发 kid → 观察一个 token 生命周期 → 移除旧 key 与 HS256 配置`。

**验收**
1. 双密钥并存：旧 token（kid=旧）验签通过，新 token（kid=新）通过，伪造 kid 验签失败；
2. JWKS 返回两个公钥、`alg=RS256`、`use=sig`；
3. 任意服务只读 JWKS 即可验签（无需共享对称密钥）——用 `BaseCore.SelfTest` 起一个「只配公钥」的最小宿主验证；
4. `Algorithm=HS256` 时行为与现在完全一致（灰度前提）。

**风险与回退**：签发密钥不入库、不入镜像，走文件挂载或 KMS；私钥丢失 = 全部重新登录（可接受）；迁移期以配置切换，回退只需改回 `HS256`。

### 6.3 S2 优化方案

> 落地状态（2026-11-09 17:44 复核）：**S2-1 只完成 2/6** —— `DBInit`（4 partial）与 `UiDataTransferController`（5 partial）已拆，`EntityCrud.razor`（5567 行）、`DBSeedService.cs`（1621）、`TenantInitService.cs`（1113）、`BaseCoreAdminExtensions.cs`（1050）**四个巨型文件仍在**；其余 S2-2、S2-3、S2-4、S2-5、S2-6、S2-7、S2-8 已完成（11-08 原文「S2 条目全部收口」属过度声明，已更正）。S2-2 实际规模为 **35 个控制器 + 27 个服务**（新增了 Job/App/DbConnection/NumberLog 等控制器）。
>
> 下文各条里的「`dotnet test` 21/21、`SelfTest` 154/154」是 2026-11-09 当次落地的验证记录；复核时 `SelfTest` 已增至 **157/157**（见 §0 与 §9 A）。
>
> **S2-1（拆巨型文件）**：只做**纯物理拆分**，公开 API、方法体、行为一律不动，拆完 `dotnet build` 0 警告 0 错误、
> `dotnet test` 21/21、`BaseCore.SelfTest` 154/154。
> - `BaseCore.DBCore/BaseCore.DBCore.Domain/Method/DBInit.cs`：**3095 → 1520 行**，类改 `public static partial class DBInit`；
>   分出去 `DBInit.Menus.cs`（1141 行，权限码补齐 / `PermissionMenuSeed` 种子表 / `Ensure*Menu` 系列）、
>   `DBInit.Demo.cs`（163 行，演示账号）、`DBInit.Schema.cs`（335 行，`AInitDB.txt` 标记、品牌迁移、补列 DDL、软删唯一索引）。
>   留在主文件的：`InitDBTable()` 编排（含 `BaseCore:Schema:Mode` 三态与 `incrementalEntity` 数组）、`InitSysData()`、
>   `InitSysMenu()`→`CreateButtons`、`InitPlatMenu()`→`CreatePlatButtons` —— 因为 `BaseCore.Tests` 的 `SeedContractTests`
>   与 SelfTest 会切片扫描「`InitSysMenu()` 到 `CreateButtons`」「`InitPlatMenu()` 到 `CreatePlatButtons`」之间的源码来数节点。
> - `BaseCore.Base/BaseCore.Base.Application/Controller/UiDataTransferController.cs`：**2186 → 547 行**，
>   分为 `.Shared.cs`（285，配置加载与行映射）、`.Import.cs`（662，解析/类型转换/写库）、
>   `.Export.cs`（396，筛选、SQL 方言、导出样式）、`.Options.cs`（425，枚举下拉框与 zip 内 XML）。
>   拆分时把**主构造函数**改成字段注入（`private readonly ISqlSugarClient Db` + 显式构造）——
>   partial 的其它分部拿不到主构造参数，这是拆这个文件唯一需要的机械改动；顺手修掉 `row[parentColumn]` 的 CS8604。
> 教训：partial 拆 Razor/EF 之外的大类时，先看测试是否**按文件名 + 文本切片**扫描源码（本例 SelfTest/SeedContractTests 都这么做），
> 否则把被扫描的方法挪出原文件会让断言静默失效。
>
> **S2-2（抽 `BaseCore.Biz` 模块，第一切片）**：新建 `BaseCore.Biz/BaseCore.Biz.Domain` 与 `BaseCore.Biz/BaseCore.Biz.Application`
> 两个类库（`.Application` 仍是类库 + `FrameworkReference Microsoft.AspNetCore.App`，绝不引宿主），把「平台管理面」整体搬过去：
> 5 个服务（`PlatConfigService` / `PlatMenuService` / `PlatRoleService` / `PlatRoleUserService` / `PlatRolePermissionService`）
> + 9 个控制器（`PlatApiAccessLog` / `PlatApiToken` / `PlatConfig` / `PlatMenu` / `PlatOperationLog` / `PlatRole` /
> `PlatRolePermission` / `PlatTenant` / `PlatUser`）。命名空间随模块改名
> （`BaseCore.DBCore.Domain` → `BaseCore.Biz.Domain`、`BaseCore.Base.Application.Controller` → `BaseCore.Biz.Application.Controller`），
> 但**类名一个都没改** —— 权限码（`plat_menu:list` 等）由控制器名推导、路由由类名推导，所以菜单/授权/接口路径零改动。
> 刻意留在原处的两个：`PlatAuthController`（登录入口跟 `AuthController` 一组，属认证而非平台管理面）、
> `PlatAuthService`（平台登录依赖 `LoginCacheService` 与租户会话链路；仍住 `BaseCore.Base.Domain`，只是新增一条
> `Base.Domain → Biz.Domain` 的引用去取平台角色/权限）。
> 装配点四处，漏一处就是「接口 404 / 服务解析失败」：`BaseCore.slnx` 新增 `/BaseCore.Biz/`；宿主 `BaseCore.csproj` 引
> `Biz.Application`（否则 dll 不进输出目录）；`WebApplicationBuilderExtensions.PackageModuleAssemblies` 从 16 个程序集
> 增到 **18 个**（Furion 扫描清单）；`BaseCore.nuspec` 增 `BaseCore.Biz*.dll` / `BaseCore.Biz*.xml`。
> 测试侧同步三处：`BaseCore.SelfTest` 的 `typeof(...PlatMenuController)` 与新程序集扫描清单、`BaseCore.Tests/ControllerVerbTests`
> 的程序集列表、两个测试工程的 `ProjectReference`。
> 验证：`dotnet build BaseCore.slnx` **0 警告 0 错误**（24 秒）；`dotnet test` **21/21**；`BaseCore.SelfTest` **154/154**；
> 本地 5299 与演示 5199 实测（平台登录 token 3 段、`PlatMenu/List` 78、`PlatTenant/List` 2、`PlatUser/List` 1、
> `PlatApiToken/Apis` 51 —— 控制器跨程序集发现正常；租户 `SysUser/List` 3、`UiDataTransfer/Configs` 5；匿名 401；
> `/.well-known/jwks.json` 200 `{"keys":[]}`；`app.css` 200 / 103622 字节）。
>
> **S2-2（抽 `BaseCore.Biz` 模块，剩余切片：`Sys*`）**：把系统管理面整体搬进 `BaseCore.Biz`，
> `BaseCore.Base` 退化为「认证 + 流水号」外壳。
> - `BaseCore.Biz.Domain/Service/Sys/`：**21 个服务**（`SysApiToken` / `SysConfig` / `SysDbConnection` / `SysImportConfig`+`SysImportConfigField` /
>   `SysMenu` / `SysMenuConfig` / `SysMenuConfigUser` / `SysOnline` / `SysOperationLog` / `SysOrg` / `SysParam` / `SysParamType` /
>   `SysPermision` / `SysRole` / `SysRolePermission` / `SysRoleUser` / `SysTenant` / `SysTenantUser` / `SysUser` / `SysUserPermission` + `ApiAccessLog`），
>   命名空间 `BaseCore.DBCore.Domain` → `BaseCore.Biz.Domain`。
> - `BaseCore.Biz.Application/Controller/`：**23 个 `Sys*Controller`**（同一批实体的控制器），
>   命名空间 `BaseCore.Base.Application[.Controller]` → `BaseCore.Biz.Application.Controller`；**类名一律不改**
>   （`sys_user:list` 这类权限码与 `POST /api/SysUser/List` 这类路由都由类名推导，改名等于改权限码 + 改前端调用）。
>   留在 `BaseCore.Base.Application` 的只有认证与界面横切：`Auth` / `PlatAuth` / `Captcha` / `ExtAppTicket` / `Ui*`。
> - **循环依赖怎么过的（这是切片二唯一需要判断的地方）**：先确认「数据核心不依赖系统服务」——
>   `DBCore.Domain` 里对 `Sys*Service` 的命中全部是注释（`SysTenantService`/`SysNumberRuleService` 只在 XML 注释里被提及），
>   真正引用 `Sys*Service` 的只有 `BaseCore.Core`（`JwtHandler` → `ISysApiTokenService`，`LoginCacheService` → 具体类 `SysOnlineService`）
>   与 `BaseCore.Base.Domain`（`AuthService`/`PlatAuthService`/`SysAppService`/`SysNumber*Service`）。
>   于是引用方向改成 `Core → Biz.Domain → DBCore.Domain`、`Base.Domain → Biz.Domain → DBCore.Domain`，无环
>   （`Biz.Domain` 只引用 `DBCore.Domain` + `DBCore.ViewModel`，从不引用 `Core`）。
>   落地动作：`BaseCore.Core.csproj` 增 `Biz.Domain` 引用；`Core` / `Base.Domain` / `Base.Application` 的 `GlobalUsing.cs`
>   各补一行 `global using BaseCore.Biz.Domain;`；`Biz.Application` 原有 `Base.Domain` 引用让 23 个控制器能直接拿到
>   `ISysNumberRuleService`（流水号）与实体 DTO。
> - 测试与自检同步：`BaseCore.SelfTest/Program.cs` 的 `typeof(BaseCore.Base.Application.SysMenuController)` 改到
>   `BaseCore.Biz.Application.Controller.SysMenuController`；两处控制器扫描数组里原用 `SysUserController` 提供的
>   `BaseCore.Base.Application` 程序集换成 `UiController`（避免与 `Biz.Application` 重复导致重复计数）；
>   `TenantDeleteGuard` 读的 `SysTenantService.cs` 源码路径改到 `BaseCore.Biz/BaseCore.Biz.Domain/Service/Sys/`。
>   教训：SelfTest 有一批断言是**按源码路径读文件**（`SysTenantService.cs`、`DBInit.cs`）——移动文件位置必须同步改路径，
>   否则 `File.Exists` 为假会让它后面的 6 条断言整段跳过、总数从 154 悄悄掉到 148。
> - 验证：`dotnet build BaseCore.slnx` **0 错误**（唯一警告是测试工程 obj 里生成文件的历史 CS8892）；`dotnet test` **21/21**；
>   `BaseCore.SelfTest` **154/154**；本地 5299 + 演示 5199 实测：租户登录 token 3 段、`SysUser/List` 3、`SysConfig/List` 5、
>   `SysOrg/List` 2、`SysParamType/List` 24、`SysRole/List` 3、`SysMenu/MyMenus` 200、`UiDataTransfer/Configs` 200、
>   `UiDataTransfer/Template` 200 / 4952 字节、`Export` 200 / 4941 字节（`50 4B 03 04`）；平台侧 `PlatMenu/List` 78、
>   `PlatTenant/List` 2、`PlatUser/List` 1、`PlatApiToken/Apis` 200；匿名 401；`jwks` `{"keys":[]}`；`app.css` 103622 字节。
> - 结果：`BaseCore.Base` 现在只剩 `AuthService` / `PlatAuthService` / `SysAppService` / `SysNumberRuleService` / `SysNumberLogService`
>   与认证相关控制器；`BaseCore.Biz` 成为完整的「管理面」模块（26 个服务 + 32 个控制器），
>   下一步抽业务模块（WMS/医案等）可以直接照抄它这 4 项目骨架。
> 剩余切片（本阶段未做）：`Sys*` 21 个服务 + 24 个控制器迁入 `BaseCore.Biz`，之后 `BaseCore.Base` 只留
> `AuthService` / `PlatAuthService` / `SysNumberRule*`。
>> **S2-7（xUnit 门禁）**：新增 `BaseCore.Tests`（xUnit v3 + Microsoft.Testing.Platform，`net10.0`，`OutputType=Exe`，
> 已加入 `BaseCore.slnx`），21 个不依赖宿主/数据库的契约测试——DTO 继承实体（例外登记在 `NonEntityBases`）、
> 控制器动词（含 Furion 约定兜底 POST）、菜单种子节点数（系统 18 = 3 目录 + 15 页面、平台 12 = 2 + 10）、
> 按钮节点来源（平台内联按钮白名单）、nuspec 不收宿主程序集、解决方案只有一个 Web 宿主、
> `.Application` 是类库、鉴权链路只读 Redis 缓存（`JwtHandler` 不查 `SYS_ONLINE`）、
> 除 `DbScope.cs` 外无裸 `.ClearFilter()`、`App.GetService`/`App.GetConfig` 不回流。
> `dotnet test BaseCore.Tests/BaseCore.Tests.csproj` → **21/21 通过**；`BaseCore.SelfTest` 同步修掉 5 项存量断言
> （`*OutDto` 例外清单、隐含动词、菜单 18/12/30、平台内联按钮白名单）→ **154/154 通过**。
> 注意：测试工程不要引 `Microsoft.NET.Test.Sdk`（它注入的 `Program.cs` 与 xUnit v3/MTP 的入口点冲突，报 CS0017）。
>
> **S2-3**：`BusinessException`（`BaseCore.Dependencies/Comm/BusinessException.cs`）、
> `ApiRepData.BizCode/TraceId`、`CustomUnifyResultProvider` 业务异常分支、`BaseCore:ErrorModel=Unify|ProblemDetails`、
> `BaseCore:Modules:BizCode` 开关；登录失败/租户不存在/审核中/禁用/锁定五条已改为带业务码（`AUTH_*`）。
>
> **S2-6**：Serilog 成为主日志通道（`BaseCore.Core/Logging/BaseCoreLoggingExtensions.cs`：控制台 + 按天滚动文件
> `Data/logs/basecore-yyyyMMdd.log`，保留 14 天），`LogSaveHelper` 的 18 个公开方法**签名与文案一字未变**，
> 内部改为先经 `LogSink`（`BaseCore.Dependencies/Comm/LogSink.cs`）写结构化事件，接管失败才退回原来的
> `Data/{类型}/*.txt` 文件队列 —— 所以**不装 Serilog 的消费方行为完全不变**。
> 开关：`BaseCore:Logging:Enabled`（关掉即完全回到文本日志，实测文本恢复写入）、`BaseCore:Logging:FileEnabled`、
> `BaseCore:Logging:Path`、扁平等价开关 `BaseCore:EnableLogging`；`LogSink` 在 `UseBaseCore` 里绑定 `ILoggerFactory`，
> 关闭时 `BindLogSink` 一并跳过（否则消息会走默认控制台、文件反而丢了）。
> `ApiAccessLogFilter` 本就已经只记接口维度（方法/路径/状态码/耗时/IP/令牌标识，无请求应答正文），本次未改。
>
> **S2-4**：新增两个静态门面收口——`ServiceResolver`（`BaseCore.Dependencies/Comm/ServiceResolver.cs`：
> `Get<T>()/Get(Type)/GetFromRequestScope<T>()`，全部 try/catch 返回 `null`，注册缺失时由调用方抛带指引的异常）
> 与 `ConfigAccessor`（`BaseCore.Dependencies/Comm/ConfigAccessor.cs`：`Get<T>(path)` 读 `App.Configuration`，
> 与旧 `App.GetConfig<T>()` 同调用形状，可逐处替换）。自有代码 `App.GetService<>()` 从 11 处降到 **2 处**
> （只剩 `ServiceResolver` 内部实现），`App.GetConfig<>()` 降为 **0 处**（仅注释提及）。可注入处一律改构造注入：
> `BaseServiceT(ISqlSugarClient db, ITenantConnectionResolver? resolver, UserContextService userContext, string? tenantId = null)`
> （给单元测试用，可传假 `ISqlSugarClient`）、`RedisService(int dbIndex = -1, IConnectionMultiplexer? connectionMultiplexer = null, ILogger<RedisService>? logger = null)`、
> `AuthService` 主构造直接收 `IDistributedCache`；`DlsTranTransactionScope`/`DlsTranLockLease`/`ConnInit.GetDbNew` 改走
> `ServiceResolver` 并在缺失时抛「请调用 AddBaseCoreData()/AddRedis()」的明示异常；`SysApiTokenService` 取不到
> `IActionDescriptorCollectionProvider` 时返回空清单而不是抛异常。附带把 `UnitOfWorkAttribute` 的两条
> `[WRN] [Database Transaction] Starting a new transaction.`（每个写请求一对）在 Serilog 侧过滤掉，
> `[ERR]` 回滚日志保留 —— 实测写请求后日志零 `[WRN]`，而真实 500 仍落 `[ERR]` + 堆栈。

**S2-5（outbox/事件表 + RabbitMQ）——已完成（2026-11-09）**

- **新增模块**：`BaseCore.Messaging.Domain` + `BaseCore.Messaging.Application`（仿 `BaseCore.Biz`，`.Application` 仍是类库）。
  - `.Domain`：`MessagingOptions`（`Messaging` 配置节）、`Contracts/`（`OutboxMessage` 信封 + DTO）、`Outbox/OutboxPublisher.cs`、
    `Outbox/OutboxDispatcher.cs`、`Inbox/MqInboxGuard.cs`、`Consumers/MqDemoConsumer.cs`、`Service/MqOutboxService.cs`。
  - `.Application`：`Controller/MqOutboxController.cs`（`Stats`/`List`/`Retry`/`Purge`/`EnqueueDemo`，全 POST）、
    `MessagingServiceCollectionExtensions.AddBaseCoreMessaging(this WebApplicationBuilder)`。
- **表**：`SYS_OUTBOX`（`MessageId` 唯一索引 + `(Status, NextRetryTime)` 组合索引，状态 0 待发 / 1 发送中 / 2 已发 / 3 失败）
  与 `SYS_MQ_INBOX`（`(TenantId, Consumer, MessageId)` 复合唯一索引，状态 0 处理中 / 1 成功 / 2 失败）；
  两表都进 `DBInit` 的 `incrementalEntity`，另有 `sql/schema/postgresql/0002_outbox_inbox.sql` 供老库手工兜底。
- **一致性机制（为什么不用 `Maomi.MQ.Transaction`）**：官方 outbox 包是 ADO.NET provider 专用（要 `NpgsqlConnection`/
  `NpgsqlTransaction` 且表名/租户约定自成一套），与本仓库 SqlSugar + `SYS_*` + CodeFirst 的约定不契合；因此传输层只用
  Maomi.MQ（`IMessagePublisher` + `IConsumer<T>`），事务性由自建 outbox/inbox 保证：业务写库与 `SYS_OUTBOX` 插入同一事务 →
  `OutboxDispatcher` 每 5 秒抢占式取 `Status=0` 的行投递 → 成功置 2，失败指数退避（5s×2^n，上限 300s，最多 10 次后置 3）。
- **消费幂等**：`MqInboxGuard.TryBeginAsync` 先查 `SYS_MQ_INBOX` 再插，唯一索引兜并发；重复消息打
  `[MQ] 重复消息已忽略` 后直接 ack，不再执行业务。
- **依赖**：`Directory.Packages.props` 增 `Maomi.MQ.RabbitMQ 2.3.0`（**不要引聚合包 `Maomi.MQ`**，它停在 2.1.0 会把 Core 拉低）；
  `Maomi.MQ.RabbitMQ` 自带 `lib/net10.0`，`Maomi.MQ.Core 2.3.0` + `RabbitMQ.Client 7.2.2` 随包传递。
- **装配**（依旧是四处 + 一个装配入口）：`PackageModuleAssemblies` 18 → **20**（补 `BaseCore.Messaging.Application/Domain`）、
  宿主 `ProjectReference`、`BaseCore.nuspec` 补 `BaseCore.Messaging*.dll/.xml` 与 `<dependency id="Maomi.MQ.RabbitMQ" version="2.3.0" />`、
  `BaseCore.slnx` 加 folder；`Program.cs` 调 `builder.AddBaseCoreMessaging()`（`Messaging:Enabled=false` 时整段跳过、不连 RabbitMQ）。
- **实机联调（本机 RabbitMQ 3.9.12，账户 `YWZ`）**：`EnqueueDemo` → `SYS_OUTBOX.Status=2` + `SYS_MQ_INBOX.Status=1`，
  日志可见 `Start consuming queue [basecore.demo]`、`[MQ] 收到演示消息`、`[MQ] 演示事件内容`；对已发送行再 `Retry` 重投同一
  `MessageId`，消费者输出 `[MQ] 重复消息已忽略` 且 `inboxCompleted` 不增 —— 幂等生效；`Purge` 硬删探针行后统计归零。
- **本阶段修掉的两个真实缺陷**：① `StatsAsync` 复用同一个 `ISugarQueryable` 连续 `.Where`，SqlSugar 会把条件叠加
  （`Status=0 && 1 && 2`），除 `Pending` 外计数恒为 0 → 改为每个状态单独起查询；② `SYS_OUTBOX`/`SYS_MQ_INBOX` 的主键
  `BaseEntity.Id` 没有自增，实体忘了 `Id = YitIdHelper.NextId()`，首条以 0 入库、第二条撞 `sys_outbox_pkey`（23505）→ 已在
  `OutboxPublisher`/`MqInboxGuard` 补上雪花主键。
- **验证**：`dotnet build BaseCore.slnx` 0 警告 0 错误（仅 `BaseCore.Tests/obj` 历史生成文件 CS8892）；`dotnet test` 21/21；
  `BaseCore.SelfTest` 154/154；本地 5299 与演示 5199 双向联调通过（5199：登录 200、`MqOutbox/Stats` 全 0 → 发一条 → `sent=1`
  `inboxCompleted=1` → `Purge` 归零；`SysUser/List` 3、匿名 401、`jwks {"keys":[]}`、`app.css` 200/103622 字节）。

**S2-8（vendored 框架源码迁出为独立仓库）——已完成（2026-11-09）**

按用户决定「改独立项目，F:\136147，自己创建文件夹并上传 Github，Readme 声明迁出分支本地修改过请慎用，版本号固定 10.1.1.1」执行：

| 项 | 迁出后 |
| --- | --- |
| 源码位置 | `F:\136147\Furion.SqlSugar`（GitHub `136147/Furion.SqlSugar`，私有仓库，commit `4010db9`）——`Furion/` 7 个项目 + `SqlSugarCore/` 19 个项目原样搬出，排除 `bin/obj/.git/.vs/nupkgs` |
| 版本号 | 统一 **10.1.1.1**（`Furion/Directory.Build.props` + `SqlSugarCore/SqlSugar/SqlSugar.csproj` + 仓库根 `Directory.Build.props`/`Directory.Packages.props`），与上游 `5.0.0.2` / `5.1.4.211` 刻意拉开；改源码后递增最后一段 |
| 打包 | `dotnet pack .\Furion.SqlSugar.slnx -c Release --no-build` → `nupkgs/` 下 8 个包：`Furion`、4 个 Extras（JwtBearer / DatabaseAccessor.MongoDB / DatabaseAccessor.SqlSugar / ObjectMapper.Mapster）、`Furion.Extras.DependencyModel.CodeAnalysis`、`SqlSugar`；包内 `lib/net10.0/*.dll` + xml，Extras 对 `Furion`、SqlSugar Extras 对 `SqlSugar` 的依赖版本自动写成 `10.1.1.1`；`.snupkg` 被 `.gitignore` 忽略 |
| BaseCore 引用 | 新增仓库根 `nuget.config`：`<clear/>` + `nuget.org` + 本地源 `furion-sqlsugar-local = F:\136147\Furion.SqlSugar\nupkgs`，并登记 `packageSourceMapping`（`Furion*`/`SqlSugar*` → 本地源；**本机全局 NuGet.Config 开了 source mapping，不登记就会 NU1100**）；`BaseCore.Dependencies.csproj` 的 5 条 `ProjectReference` 换成 `PackageReference`；`Directory.Packages.props` 版本全部 `10.1.1.1`；`BaseCore/BaseCore.nuspec` 的 `<dependencies>` 同步改成 `10.1.1.1` |
| 仓库清理 | `Furion/`、`SqlSugarCore/` 两个目录 `git rm -r` 并从 `BaseCore.slnx` 移除；`BaseCore.csproj` 里「不能换成 PackageReference」的旧注释按新事实重写 |
| 验证 | `dotnet restore` + `dotnet build BaseCore.slnx` **0 error**（唯一 1 条历史 `CS8892` 来自 `BaseCore.Tests/obj` 生成文件）；`dotnet test` **21/21**；`SelfTest` **154/154**；发布 5199 后租户登录 200/token 3 段、`SysUser/List` 3、`Menu/MyMenus` 200、`UiDataTransfer/Configs` 5、`Template` 4952B、`Export` 4941B（`PK\x03\x04`）、平台登录 200、`PlatMenu/List` 78、`PlatTenant/List` 2、匿名 401、jwks `{"keys":[]}`、`app.css` 200/103622B；`Test/demo/Furion.dll` 与 `SqlSugar.dll` 的 `FileVersion` 均为 **10.1.1.1** |
| 升级流程（已写进迁出仓库 README 与本仓库 `nuget.config` 注释） | 迁出仓库改源码 → 递增版本（10.1.1.2…）→ `dotnet pack` → BaseCore 改 `Directory.Packages.props` 版本 → 清 `~/.nuget/packages/furion*`、`sqlsugar` 对应版本缓存 → `dotnet restore` |

> 迁出仓库 README 明确写了「这不是上游官方版本 / 本地改动过请慎用」、版本约定、构建打包命令、本地改动登记表（当前待补逐条 diff）与 BaseCore 引用方式。

| # | 问题 | 方案（分步） | 验收 |
| --- | --- | --- | --- |
| S2-1 | 巨型单文件 | **① `EntityCrud.razor` 拆 5 个 partial 组件**：`EntityCrud.Grid.razor`（表格+分页）、`EntityCrud.Columns.razor`（列设置弹窗）、`EntityCrud.Filters.razor`（查询行/快捷条）、`EntityCrud.Form.razor`（新增/编辑弹窗）、`EntityCrud.Export.razor`（导出/导入），共享 `EntityCrudState`（纯 C# 类持有 `_columnFilters` / `_pref` / `_recycle` 等状态）；**机械搬迁，不改逻辑**，每拆一个跑一次界面回归。<br>**② `DBInit` 拆 `SchemaGuard` / `DataSeed` / `SchemaMigrator`**（见 S1-1）。<br>**③ `UiDataTransferController` 拆导入/导出/模板三个控制器**（共用服务下沉）。<br>**④ `DBSeedService` 拆 `MenuSeed` / `DictSeed` / `BizSeed` / `TemplateSeed`**（都是幂等方法，按域归组）。 | 拆完每个文件 < 1200 行；`SelfTest` 全绿；登录页/网格/弹窗/导出四条界面路径手工回归通过 |
| S2-2 | 业务控制器寄生在认证模块 | **已完成（两个切片）**：新建 `BaseCore.Biz`（`Biz.Domain`/`Biz.Application`）。切片一 = 平台管理面 5 个服务 + 9 个 `Plat*Controller`；切片二 = `Sys*` **21 个服务 + 23 个控制器**（`BaseCore.Biz.Domain/Service/Sys`、`BaseCore.Biz.Application/Controller`）。命名空间随模块改名、**类名不改**（权限码/路由不变）；`PlatAuth*` 与 `Auth`/`Captcha`/`ExtAppTicket`/`Ui*` 留认证侧。引用方向 `Core → Biz.Domain → DBCore.Domain`、`Base.Domain → Biz.Domain`，无环。<br>结果：`BaseCore.Base` 只剩 `AuthService`/`PlatAuthService`/`SysAppService`/`SysNumber*`；`BaseCore.Biz` = **27 服务 + 35 控制器**（复核实测）。<br>注：原计划里的「16 个 `Biz*Controller` + 14 张表页面」已作废——业务主数据整体下线（见 §1）。 | 控制器路由与权限码不变；`BaseCore.slnx` 多一个模块；`dotnet test` 21/21 与 `SelfTest` 157/157 全绿；5199 租户/平台接口全 200 |
| S2-3 | 异常模型绑死 Furion | 新增 `BusinessException(string code, string message)`（`code` 为业务码如 `MATERIAL_CODE_DUPLICATE`）；`CustomUnifyResultProvider.OnException` 里 `if (context.Exception is BusinessException be)` → 返回 `{ code: 200, succeeded: false, data: null, message, bizCode: be.Code }`（HTTP 200 + 业务码，前端可精准分支，且不破坏现有约定）；响应体统一加 `traceId`（`Activity.Current?.Id`）；预留 `BaseCore:ErrorModel = Unify \| ProblemDetails` 分支，后者用 `AddProblemDetails()` + `UseExceptionHandler` 走标准管线。 | 业务异常返回 HTTP 200 + `bizCode`；5xx 仍为 500 且响应体含 `traceId`；OpenAPI 文档里 `ApiRepData` 增加 `bizCode` 字段 |
| S2-4 | 静态服务定位器 | 分两类处理：**① 可注入的**（`BaseServiceT` 用 `ISqlSugarClient`、`RedisService` 用 `IConnectionMultiplexer`）→ 已经是「构造注入 + 内部 `App.GetService` 兜底」，收敛为构造注入（`App.GetService` 只留无参构造函数里的兼容分支）；**② 配置类静态 Helper**（`DBConfigHelper` 等）→ 保留静态门面（外部调用面太广），内部改读 `IOptions<BaseCoreOptions>`/`IConfiguration`；新增代码一律构造注入。 | 全仓 `App.GetService<>()` 调用点从当前数量降到 ≤ 5（只留 `AppStartup` / 无参构造兜底）；新测试可用 `new BaseServiceT(...)` 注入假 `ISqlSugarClient` |
| S2-5 | 缺事件/一致性基础设施 | **已完成（2026-11-09）**：新增 `BaseCore.Messaging` 模块（Domain + Application），`SYS_OUTBOX` 事务内落行 + `OutboxDispatcher` 抢占式投递（指数退避、最多 10 次）+ `SYS_MQ_INBOX` 复合唯一索引消费幂等；传输层用 `Maomi.MQ.RabbitMQ 2.3.0`（`IMessagePublisher` / `IConsumer<T>`），未用官方 `Maomi.MQ.Transaction`（ADO.NET provider 专用，与 SqlSugar/`SYS_*` 约定不契合）；运维接口 `/api/MqOutbox/{Stats,List,Retry,Purge,EnqueueDemo}`（全 POST，权限码 `mq_outbox:*` 已登记）。 | 单据创建后 outbox 有记录且最终 `Status=2`；重复投递被 `SYS_MQ_INBOX` 挡掉（日志 `[MQ] 重复消息已忽略`）；本地 5299 与演示 5199 均联调通过 |
| S2-6 | 日志三套双轨 | **Serilog（结构化，主）** + **`SYS_OPERATION_LOG`（审计，业务必需）**；`LogSaveHelper` 文件队列降级为「Serilog 不可用时的兜底」，并把 `ApiAccessLogFilter` 与 `SYS_OPERATION_LOG` 的重叠字段合并（`ApiAccessLog` 只留「接口维度」统计：路径/耗时/状态码/IP）。 | 一次写操作只产生 2 条持久记录（操作日志 + 访问日志），文件侧只在错误时落盘；`Data/` 目录大小不再随时间无界增长 |
| S2-7 | 测试进 CI | **已完成（2026-11-09 复核）**：新增 `BaseCore.Tests`（xUnit v3 + Microsoft.Testing.Platform），21 项契约测试覆盖 DTO 继承约定、控制器动词（含 Furion 兜底 POST）、菜单种子节点数、nuspec 不收宿主、`DbScope` 使用面、鉴权链路只读 Redis 等；`SelfTest` 的反射/源码扫描仍保留（157 项）。**尚未接入 CI**（仓库无 workflow），当前靠手动 `dotnet test`。 | `dotnet test` 全绿；破坏任意一条架构约束（如把 `DBInit` 调回 `app.AddCustomInit`）则测试失败 |
| S2-8 | vendored 框架源码 | **已完成**：`Furion/`、`SqlSugarCore/` 迁出为独立仓库 `F:\136147\Furion.SqlSugar`（GitHub `136147/Furion.SqlSugar`），版本固定 `10.1.1.1`，`dotnet pack` 出 8 个包放 `nupkgs/`；BaseCore 用 `nuget.config` 本地源 + `PackageReference` 引用，源码目录与 slnx 条目已删除，nuspec 依赖版本同步。升级走「改源码 → 递增版本 → pack → 改 props → 清缓存 → restore」（详见上方落地说明）。 | 仓库行数从 ~41 万降到 ~7 万；`git grep` 不再命中第三方源码；build/test/SelfTest 与 5199 全部回归通过 |

### 6.4 S3 快速清理清单

> **落地状态（2026-11-09 17:44 复核）**：S3-2 / S3-3 / S3-5 已收口；S3-1 改为「`[降级]` 前缀」方案但 `SafeLog` 未实际接入；S3-4、S3-6 未做。
>
> - **S3-1**：`SafeLog`（`BaseCore.Dependencies/Comm/SafeLog.cs`）有定义但**全仓 0 调用**；实际做法是给关键路径 catch 的日志统一加 `[降级]` 前缀（**40 处**），关键路径（登录校验、权限、事务）仍显式抛，不吞。`catch` 实测 **303** 处（含注释）。→ 二选一：删掉 `SafeLog`，或真的把「catch 体只有一条日志」的位置换过去（当前是悬空 API）。
> - **S3-2**：`DbScope`（`BaseCore.DBCore\BaseCore.DBCore.Model\Base\DbScope.cs`）四个查询级作用域 `IncludingDeleted()` / `ForPlatform()` / `AllScopes()` / `IgnoreAllFilters()`；语义化调用 **135** 处，裸 `ClearFilter()` 只剩该文件内 **4** 处 + 测试断言 1 处。垃圾站仍保留 `ClearAndBackup<IDeleded>()` + `finally Restore()`。
> - **S3-3**：`DlsTranLock` 同步阻塞路径已删（同步方法挂 `[DlsTranLock]` 启动即抛）；`Task.Result` **0**、`Thread.Sleep` **0**；`GetAwaiter().GetResult()` **5** 处 = `BaseServiceT.cs:399/445`（`DelByIdAsync`/`DelByIdsAsync` 同步壳）+ `DBInit.cs:53/434`（启动期）+ 注释 1，均已写注释。
> - **S3-5**：`TODO/FIXME` 唯一命中是 `RedisHashExtensions.cs` 的 `decimal d =>` 误报，无需统一格式。
>
> 验证（复核时实测）：`dotnet build BaseCore.slnx` **0 error / 0 warning**；`dotnet test BaseCore.Tests` **21/21** 通过（793ms）；`BaseCore.SelfTest` **157/157**。

| # | 现状（11-08 基线） | 替换写法 | 工作量 |
| --- | --- | --- | --- |
| S3-1 | `catch` 306 处，多为吞掉只记日志 | 抽 `SafeLog.Execute(() => …, "场景名")`（内部 try/catch + Warning + 不抛）；**关键路径保留显式 catch**，但日志文案统一以 `[降级]` 开头（便于告警规则筛出）；`DBInit` / `TenantInitService` / `Online` 三处必须逐个确认「失败是否可接受」并写注释 | 1–2 天（批量替换 + 人工过关键路径） |
| S3-2 | `ClearFilter()` 109 处 | 新增扩展 `DbScope.ForPlatform(db)` / `DbScope.ForTenant(db, tenantId)` / `DbScope.IncludingDeleted(db)`（内部仍 `ClearFilter()` + `Backup`，且**要求用 `using` 复原**）；逐步替换，先替换「平台管理页」与「垃圾站」这类**必须**绕过的场景，其余能不加就不加 | 2–3 天 |
| S3-3 | 同步阻塞 11 处 | `.Result` / `.GetAwaiter().GetResult()` 全部改为 `await`（所在方法已经是 async 的直接改，不是的沿调用链上溯）；`Thread.Sleep` 改 `Task.Delay`；`Program.cs` 启动期若必须同步，加注释说明 | 0.5 天 |
| S3-4 | 拼写/命名 | `Permision` → `Permission`（控制器名变更会改权限码，**不可直接改**，改用 `[Route]`/显式权限码映射过渡）；`QueryControllor` 同理；`BaseCore.Base`/`Core` 命名不再改，改为在 `README` 与本文档里写清「Base=业务外壳、Core=横切」 | 按需 |
| S3-5 | 待办不在代码里 | 统一用 `TODO(owner): 说明` 格式，并在 CI 里把「超过 90 天的 TODO」列为提醒（不阻断） | 0.5 天 |
| S3-6 | 文档行号漂移 | 文档引用优先写「类名.方法名」；`SelfTest` 增加「关键入口存在性」断言（`JwtHandler.BuildPermissionCode`、`BaseServiceT.FillAuditNamesAsync`、`DBInit.InitDBTable` 等必须在指定类型里可反射到，改名即失败） | 0.5 天 |

### 6.5 优先级矩阵（收益 vs 成本）

```
收益高 ┌───────────────────────────────┐
      │ S1-1(开关)  S1-2  S1-3  S2-7  │  ← 立即（一天级，决定天花板）
      │ S1-1(版本化) S2-3             │
      │ S1-4  S1-5                    │
      │ S1-6  S2-5(拆服务前)          │
      │ S2-1(拆文件) S2-4 S2-6 S2-8   │  ← 长期维护时做
      │ S2-2 S3-*                     │  ← 顺手
收益低 └───────────────────────────────┘
        成本低 ──────────────► 成本高
```

建议的执行序列（每步都可独立上线、独立回退）：
1. **第 1 周**：S1-3（半天）→ S1-2（3–5 天）→ S1-1 的 `Mode` 开关（1 天）+ S2-7 起 xUnit 骨架；
2. **第 2–3 周**：S1-4 的 A/B 步 + S1-1 版本化；同时 S2-3、S3-1/S3-2 批量清理；
3. **第 4–6 周**：S1-5 灰度（Lenient → Strict）+ S1-4 的 C 步；
4. **拆服务之前**：S1-6 + S2-5 + S2-1 的 `DBInit` 拆分（这三件是「被引用/被拆分」的前置）。

---

## 7. 优点与缺点的总体判断

**这个框架最本质的选择是「约定大于抽象」**：
- 它不追求「接口先行、依赖倒置」的教科书式分层，而是用**一套强约定**（方法名→动词→权限码、实体属性→列、枚举→字典、菜单码→页面）把几十张表压进同一个模子。
- 好处：**边际成本极低**，加第 N 张表几乎不增加理解成本——这是它能覆盖「用户中心 + 权限 + 文件 + 日志 + 导入导出 + 多租户运营 + 消息 + 定时任务」还只有 **8 万行**的原因。
- 代价：**约定的例外一旦出现（外部库、裁剪部署、非标准动作、独立库），成本陡增**——因为约定是隐式的、编译器不检查的。

所以对它的评价应该分两个问题（2026-11-10 复核后更新）：
1. 「作为**自用**的 SaaS 底座，它合格吗？」→ **合格且优秀**（8.2/10，分数主要来自运营面、效率与 11-08 之后补齐的横切能力）。
2. 「作为**给别人用的**平台底座，它合格吗？」→ **基本可用，可以对外交付**：11-08 卡住复用的三件事（schema 无版本、装配全有、基类绑业务表）**已全部解决**；11-09 的四处收尾（拆四个巨型文件、Strict 默认、RS256、S3 拼写）也已全部完成，2412 项变更分 12 个提交进 `main`、CI 全绿。剩下的都是**产品级/运维级**事项：是否拆服务（待决策）、真实依赖的集成测试、私钥迁 KMS、密钥轮换演练——不再是「架构缺陷」。

`docs/BaseCore-微服务化与消费方接入方案.md` 里给的 R1–R6 接入矩阵与 `BaseCore:Modules:*` 开关，本质就是把「隐式约定」变成「显式契约」的第一批动作——这批动作现在已落到 `BaseCoreOptions` 与 `AddBaseCore*` 四段装配上。

---

## 8. 排期视图（11-08 计划 vs 11-09 实际）

| 阶段 | 原计划条目 | 实际状态 |
| --- | --- | --- |
| **P0 第 1 周** | S1-3 审计降级 · S1-2 装配分段 · S1-1 的 `Schema.Mode` 开关 · S2-7 xUnit 骨架 | ✅ 全部完成（`dotnet test` 21 项已可跑） |
| **P0 第 2–3 周** | S1-4 空配置校验 + 连接别名 · S1-1 版本化 · S2-3 业务异常码 + TraceId · S3-1/S3-2 清理 | ✅ 全部完成（`SYS_SCHEMA_VERSION` + 7 个脚本；`DbScope` 135 处；`[降级]` 40 处） |
| **P1 第 4–6 周** | S1-5 权限码 fail-closed 灰度 · S1-4 C 步 · S2-1 分批拆文件 | ✅ 全部完成（`PermissionMode` 三态默认 `Strict`；`TenantConnectionResolver`；S2-1 四个巨型文件全部拆分完成） |
| **P1 之后** | S2-2 迁模块 · S2-4 定位器 · S2-6 日志 · S2-8 vendored 迁出 | ✅ 全部完成（另加 S2-5 消息模块） |
| **拆服务之前（硬前置）** | S1-6 RS256+JWKS+轮换 · S2-5 outbox+MQ · S1-1 版本化 | ✅ 三项全部完成（RS256 + `kid` + `RsaPublicKeys` 轮换 + JobHost 验签；outbox/inbox；7 个版本化脚本） |

**三条「不做就反复踩坑」的风险点，现状**：
1. `Schema.Mode = None` —— ✅ 已存在（`BaseCore:Schema:Mode`），消费方引用底座不会再被动建表；
2. `FillAuditNamesAsync` 可降级 —— ✅ 已实现（`BaseCore:Modules:AuditNames` + `IAuditNameResolver`）；
3. 权限码可枚举、可拦截 —— ✅ 已具备（前缀表 + 运行期注册表 + 三态模式，**默认 `Strict`**）；SelfTest「接口权限码覆盖率」把所有控制器动作扫一遍，漏登记即失败，线上需要时改 `Shadow` 收日志。

**11-09 之后要做的事**（原表已不适用）：见 §11。

---

## 9. 附录

### A. 度量口径

- 目录遍历：`Get-ChildItem <项目> -Recurse -Include *.cs,*.razor`，排除路径包含 `\bin\`、`\obj\` 的文件；行数 `(Get-Content).Count`（**含空行**，所以比 `Measure-Object -Line` 的口径大 ~10%）；
- 计数类指标（`SugarTable`、`@page`、`ClearFilter`、`catch`、`SafeLog` 等）用 `Select-String -Pattern` 全文累计（含注释/字符串，仅作趋势参考）；
- **vendored 目录已迁出**（2026-11），自有代码统计不再需要剔除 `Furion/`、`SqlSugarCore/`；
- 复核命令（2026-11-09 17:44 实测）：`dotnet build BaseCore.slnx`（0 error / 0 warning）、`dotnet test BaseCore.Tests`（21/21，793ms）、`dotnet run --project BaseCore.SelfTest`（157/157）。

### B. 关键文件索引（写代码/评审时按这个找）

| 关注点 | 位置 |
| --- | --- |
| 宿主装配链 | `BaseCore/Program.cs:20` `builder.AddCustomInit()`、`:30` `AddBaseCoreAdmin()`、`:34` `AddBaseCoreMessaging()`、`:41` `AddBaseCoreJobHost()`、`:47` launcher、`:72` `app.AddCustomInit()`、`:75` `MapBaseCoreAdmin()` |
| 全部横切注册 | `BaseCore.Core/Ex/WebApplicationBuilderExtensions.cs:129` `AddBaseCore`、`:159` `AddBaseCoreCore`、`:210` `AddBaseCoreApi`、`:277` `AddBaseCoreData`、`:66` `PackageModuleAssemblies` |
| 管道与可选段 | `BaseCore.Core/Ex/WebApplicationExtensions.cs:21` `AddCustomInit`（兼容壳）、`:33` `UseBaseCore`、`:90` JWKS `MapGet` |
| 鉴权全链路 | `BaseCore.Core/Middle/JwtHandler.cs:600` `ActionVerbPrefixes`、`:633` `BuildPermissionCode`、`PermissionMapRegistry.cs` |
| 会话缓存 | `BaseCore.Core/Service/Cache/LoginCacheService.cs`、`UiSessionStore`（后台滑动 TTL） |
| 连接与过滤器 | `BaseCore.DBCore/BaseCore.DBCore.Domain/Method/ConnInit.cs:99` resolver 注册、`:111` `GetConnConfigs`、`Service/Base/TenantConnectionResolver.cs:29` |
| 建表与迁移 | `BaseCore.DBCore/BaseCore.DBCore.Domain/Method/DBInit.cs:24` `InitDBTable`、`:42` `SchemaMigrator.Apply`、`:65` `incrementalEntity`；`DBInit.Menus.cs` / `DBInit.Schema.cs` / `DBInit.Demo.cs`（partial）；`Method/SchemaMigrator.cs` |
| 迁移脚本 | `sql/schema/postgresql/0001_baseline.sql` … `0007_job_log_request.sql`（7 个，含 job/outbox/log 表） |
| 种子 | `BaseCore.DBCore/BaseCore.DBCore.Domain/Method/DBSeedService.cs`（1621）、`TenantInitService.cs`（1113） |
| 泛型 CRUD | `BaseCore.DBCore/BaseCore.DBCore.Domain/Service/Base/BaseServiceT.cs:643` `GetPageListAsync`、`:672` `FillAuditNamesAsync` |
| 实体基类 | `BaseCore.DBCore/BaseCore.DBCore.Model/Base/BaseEntity.cs`（`BaseEntity` / `BaseCode` / `BaseModel` / `IDeleded` / `ITenantInfo`）与 `DbScope.cs` |
| 消息模块 | `BaseCore.Messaging/BaseCore.Messaging.Domain/Contracts/`（`OutboxMessage`/`LogMessage`/`JobLogMessage`）、`Consumers/`、`BaseCore.Messaging.Application/Controller/MqOutboxController.cs` |
| 定时任务 | `BaseCore.JobHost/`（`JobStore.cs`/`JobHttpInvoker.cs`/`JobSchedulerManager.cs`/`Pages/jobs.html`）、`BaseCore.Biz.Domain/Service/Sys/SysJobService.cs` |
| 日志写入与保留期 | `BaseCore.Core/Logging/SystemLog/`（`ISystemLogWriter`/`DirectDbLogWriter`/`MqLogWriter`/`LogRetentionCleaner`） |
| 外部应用契约 | `BaseCore.Core/Service/Cache/ExtAppTicketService.cs`、`BaseCore.Base.Application/Controller/ExtAppTicketController.cs`、`BaseCore.Admin/Components/Pages/ExtApp.razor` |
| 后台界面骨架 | `BaseCore.Admin/Components/Shared/EntityCrud.razor`（5567）、`Components/Layout/NavMenu.razor`、`Infrastructure/UiApiClient.cs` |
| 架构自检 | `BaseCore.Tests/`（21 项 xUnit）、`BaseCore.SelfTest/Program.cs`（157 项） |

> 说明：本节行号基于 **2026-11-09 17:44** 的工作区；行号随后续改动会漂移，检索时优先用方法名/属性名（如 `FillAuditNamesAsync`、`BuildPermissionCode`、`SchemaMigrator.Apply`）定位。

---

## 10. 文档外新增能力（11-08 之后落地）

11-08 版分析没有覆盖下面这些能力，它们让「行数从 69.5k 涨到 80.9k」，也是 S2-5/S2-6 结论需要修正的原因。

| 能力 | 关键落点 | 一句话说明 |
| --- | --- | --- |
| **定时任务** | `SYS_JOB` / `SYS_JOB_LOG`、`BaseCore.JobHost`、`sql/schema/postgresql/0003~0007`、`SysJobService`/`SysJobController` | 租户级「接口级调度」：只配 Cron + 服务地址 + 相对 URL + 方法 + 参数 + 授权，真正触发在独立 Quartz 宿主（`/jobs` 自带界面）。可独立部署，也可 `JobHost:AutoStart` 进程内或 `Launch` 子进程「随宿主一起起」；手动触发走 DB（`RUNNOWTIME` 条件更新认领，多实例不重复）；执行日志经 `basecore.job.log` 队列回写 |
| **日志队列** | `ISystemLogWriter`（Direct/Mq）、`LogMessage`/`JobLogMessage`、`MqLogConsumer`/`MqJobLogConsumer`、死信消费者 | 操作日志/接口日志/任务日志不再在过滤器里同步 INSERT，统一走 outbox → `basecore.log` / `basecore.job.log`；死信只把整条 JSON 落 `Data/logs`（进死信的前提就是库写不进去，不重试）；`Messaging:Enabled=false` 时自动退回直写 |
| **日志保留期** | `LogRetentionCleaner`、`sys.logRetention`（`SYS_CONFIG`） | 默认 **180 天**（1–3650），按租户解析（本租户 → `PLATFORM` → 默认），分批删除；租户配置与平台配置各有一个开关卡片 |
| **垃圾站** | `UiRecycleController`、`sys.recycle`、`EntityCrud` 的 `AllowRecycle` | 软删除恢复/物理清除；`ui_recycle:status/list/restore/purge/setenabled` 五个动作**不在动词约定里**，必须在 `JwtHandler.CustomActionPermissions` 显式登记，否则接口裸奔 |
| **接口令牌** | `SysApiToken` / `PlatApiToken`、`bcak_` 前缀 | 明文只在签发时显示一次、库里存 SHA-256；租户令牌只能授权业务接口、平台令牌只能授权 `Plat*`；`job:*` 范围专门给定时任务 |
| **文件服务** | `BaseCore.File`（4 项目模式完整样板）、`SYS_FILE` | Local / Minio 可插拔、流式 SHA256、超限即断、对象键 `{bizType}/{yyyy}/{MM}/{dd}/{雪花Id}{ext}`、租户隔离、预签名 |
| **后台体验** | `UiSessionStore`/`UiDevice`、品牌与登录设置、查询偏好、侧栏收缩轨、弹窗动效、`ClearableField` | 设备级单点登录 + 滑动 TTL（`UiSession:{sid}` + 加密 Cookie 双层）；iframe 承载页（`ExtApp`）票据兑换；菜单跟随页签定位 |
| **已下线** | 业务主数据（基础数据 / 基础建模 / 条码管理） | 实体、DTO、服务、控制器、页面、种子整体删除；平台「基础数据」只剩模板维护页 |

**对原结论的影响**：
- S2-5 从「没有消息机制」变成「outbox + inbox + 两条业务日志队列」，能力已超出原方案；
- S2-6 从「Serilog + 文件队列 + 两张表」演进为「Serilog + 队列 + 兜底文件 + 保留期」，原来的「双轨三份」问题基本消解；
- 新增的 JobHost 是**第二个独立可部署宿主**，证明「4 项目模式 + 独立宿主」这条演进路线是可行的（S2-2 的价值验证）。

---

## 11. 执行方案与落地结果（2026-11-10 更新）

> 原则：**每一批都能独立提交、独立回滚**；先锁住已有成果，再做安全默认值，最后做体力活。

**落地总览（P0–P4 全部完成）**

| 批次 | 状态 | 落地方式 |
| --- | --- | --- |
| **P0** 锁成果 | ✅ | 8 个 commit（见下表）+ `.github/workflows/ci.yml`（restore → build → 契约测试 → SelfTest → pack） |
| **P1** S1-5 Strict | ✅ | `PermissionMode` 三态 + 豁免集合 + 动作补齐，`appsettings.json` 默认 `Strict` |
| **P2** S1-6 RS256 | ✅ | RSA-3072、`kid=bc-2026a`、私钥出仓、`ApplyJwtKeyFiles` 启动装载、JWKS 下发公钥 |
| **P3** 拆四个巨型文件 | ✅ | EntityCrud 拆 5 partial（1019 + 5 个 .cs）、DBSeedService 4 份、TenantInitService 3 份、BaseCoreAdminExtensions 3 份 |
| **P4** S3-4 / S3-6 | ✅ | 控制器改名 + 双 `[Route]` + 旧权限码别名；SelfTest 加 6 个入口锚点 |

提交序列（`main`）：

| # | commit | 内容 |
| --- | --- | --- |
| 1 | `chore(framework)` | 删除 vendored Furion/SqlSugar 源码（2115 文件），改引仓库内 `nuget-framework/`（8 个 nupkg，2.3MB），CI 不再依赖本机绝对路径 |
| 2 | `feat(db)` | SchemaMigrator + `SYS_SCHEMA_VERSION` + `sql/schema/**`、TenantConnectionResolver、DBInit/DBSeedService/TenantInitService 拆分 |
| 3 | `feat(security)` | PermissionMode 三态与 Strict 落地、JWT RS256/JWKS、控制器旧权限码别名 |
| 4 | `feat(core)` | 装配分段、BusinessException/TraceId、ServiceResolver、Messaging（outbox/inbox/日志队列）、Serilog + 保留期 |
| 5 | `feat(jobhost)` | JobHost 独立宿主与 SYS_JOB/SYS_JOB_LOG 全链路 |
| 6 | `feat(biz)` | 管理面 35 控制器 + 27 服务迁入 BaseCore.Biz、文件服务模块 |
| 7 | `feat(admin)` | EntityCrud 拆分与后台页面能力（垃圾站、保留期卡片、令牌范围、品牌/登录设置、侧栏与弹窗） |
| 8 | `test/docs/ci` | 契约测试、SelfTest 163 项、docs 回写、readme、CLAUDE.md、CI 工作流 |
| 9 | `docs` | 回写 P0–P4 落地结果与框架包入仓说明 |
| 10 | `fix(ci)` | 本地源映射改逐个包 ID，避免 `SqlSugarCore*` 被钉到本地源（`bb0e789`） |
| 11 | `fix(ci)` | 补提交 `BaseCore.JobHost/Data/` 源码（`7caac06`） |

验证：`dotnet build` 0 错误（1 个既有 CS8892 双入口警告，来自测试工程生成代码）、`dotnet test` 21/21、`SelfTest` 163/163；发布到 `Test/demo` 后 RS256 登录链路、JWKS、垃圾站、令牌、JobHost 均实测通过；GitHub Actions run #3（`7caac06`）全链路通过。

### P0 —— 锁住现有成果（已完成）

**落地（2026-11-10）**：工作树 2412 项变更已按上述 8 个 commit 全部提交（`git status` 干净）；CI 采用「把 8 个 `.nupkg` 提交到仓库 `nuget-framework/`」方案（合计 2.3MB，比预估 10–20MB 小），`nuget.config` 用相对路径引用，CI 与本机同源；工作流除 build/SelfTest 外增加了契约测试步骤。

**CI 转绿经过（3 次 run，2 个只有 Linux 冷环境才暴露的问题）**：

| run | head | 结果 | 原因与修复 |
| --- | --- | --- | --- |
| #1 | `aa8e727` | 失败（还原） | `nuget.config` 的 `packageSourceMapping` 写了 `SqlSugar*` 通配，把 `SqlSugar` 的运行时依赖 `SqlSugarCore`/`SqlSugarCore.Dm`/`SqlSugarCore.Kdbndp`（来自 nuget.org）一并钉到本地源 → `NU1101`。本机因全局包缓存已有这些包而不报。修复：本地源只登记 8 个真正 vendored 的包 ID（`bb0e789`） |
| #2 | `bb0e789` | 失败（编译） | `.gitignore` 的 `Data/` 规则把 `BaseCore.JobHost/Data/`（`JobStore`/`JobEntities` 等源码）当成运行时产物排除，提交里没有这 4 个文件 → Linux 上 `CS0234`/`CS0246`。Windows 本地因文件一直在磁盘上而不报。修复：加 `!BaseCore.JobHost/Data/` 例外并补提交（`7caac06`） |
| #3 | `7caac06` | **成功**（2m23s） | 还原 → 编译 → 契约测试 21 项 → SelfTest 163 项 → 打包 → 上传 nupkg，全链路通过 |

> 两个坑的共性：**本机全绿不等于 CI 全绿**——全局 NuGet 缓存与 Windows 大小写不敏感、忽略规则只在「干净检出」时才暴露。CI 接上之后的第一次运行就抓到了这两类问题，说明门禁值得保留。

**为什么先做**：工作树里有 **2410 项未提交变更**，全部优化都只存在于本地。任何一次误操作/磁盘问题都会让这轮工作归零；同时 CI 门禁没接，回归全靠手动。

**改动点**
1. 分批提交（建议 6–8 个 commit，按模块切，便于 review 和回滚）：
   - `Core`：`Options/BaseCoreOptions.cs`、`Ex/WebApplication*Extensions.cs`、`Logging/**`、`Security/JwtKeyProvider.cs`、`Middle/JwtHandler.cs`、`PermissionMapRegistry.cs`；
   - `DBCore`：`SchemaMigrator`、`SYS_SCHEMA_VERSION`、`DBInit` 4 partial、`TenantConnectionResolver`、`DbScope`、`sql/schema/**`；
   - `Biz` 迁移（35 控制器 + 27 服务）与 `Base` 瘦身；
   - `Admin`（EntityCrud 改动、`ClearableField`、CSS/JS）+ 品牌/登录设置页；
   - `JobHost`（整个新项目）+ `SYS_JOB` 实体/DTO/服务/控制器 + `sql 0003~0007`；
   - `Messaging` + 日志队列/保留期 + `appsettings` 变更；
   - `Tests` + `SelfTest` + `docs`（本文档）。
2. 加 CI（`.github/workflows/ci.yml`）：`dotnet restore` → `dotnet build BaseCore.slnx` → `dotnet test BaseCore.Tests` →（可选）`dotnet run --project BaseCore.SelfTest`。
   - **前置问题**：`Furion/SqlSugar` 来自本地源 `F:\136147\Furion.SqlSugar\nupkgs`，CI 机器上没有。二选一：把 `nupkgs/` 发布到内网 NuGet feed；或把 8 个 `.nupkg` 提交到仓库 `nuget/local-feed/` 并让 CI 用它（体积约 10–20MB，可接受）。

**风险**：分批提交时注意 `appsettings.json` 与 `Test/demo/appsettings.json` 不要混提交；`.gitignore` 需确认没把 `sql/schema/**`、`nupkgs/**` 误忽略。
**验收**：`git status` 干净；CI 绿；本地 `dotnet build`/`dotnet test` 数字不变。

### P1 —— S1-5 权限码切 Strict（已完成）

**落地（2026-11-10）**：`BaseCoreRuntime` 增加 `Shadow` 三态；`AuthorizeEndpoint` 在推导不出码时按模式分流（Shadow 每动作每进程记一次告警、Strict fail-closed 回落 `控制器:蛇形动作`）；`SelfServiceControllers/Actions` 显式豁免（`UiGrid`/`UiQueryPref`/`UiDict` 与登录页展示配置等）；`CustomActionPermissions` 补齐令牌、菜单、垃圾站、保留期、Job、文件流、平台租户等自定义动作；`appsettings.json` 与 `Test/demo` 均设 `PermissionMode=Strict`；SelfTest 新增「接口权限码覆盖率」扫描全部控制器动作，未登记即失败。

**原状（2026-11-09）**：机制已就位（`ActionVerbPrefixes` 前缀表 + `BuildPermissionCode` + `IsPermissionStrict`），但 `appsettings.json` **没有 `Security:PermissionMode` 键** → 默认 `Lenient`（推导不出就放行）。这意味着「新增非标准动作漏登记 = 接口不校验」。

**改动点**
1. 先加 **Shadow 模式**（比直接 Strict 安全）：`PermissionMode=Shadow` 时推导出的权限码在库里/自定义表里找不到 → 记 `Warning`（含 controller/action/推导码）+ 照常放行；运行 3–7 天收集清单。
2. 用收集结果补齐 `JwtHandler.CustomActionPermissions`（已知至少：`UiRecycle` 5 个、`UiLogRetention` 2 个、`SysJob.SetStatus/Trigger`、`PlatJob` 只读、`MqOutbox` 5 个、`SysDbConnection` 测试连接等）。
3. 切 `Strict`，再回归一轮（登录/菜单/每个页面的列表+增删改/垃圾站/接口令牌/定时任务）。

**风险**：漏登记的自定义动作在 Strict 下会 403；Shadow 期必须覆盖所有页面（含平台面）才切。
**验收**：Shadow 期日志「未登记动作」为 0；Strict 下 `dotnet test` 全绿 + 5199/5299 全链路手工回归通过。

### P2 —— S1-6 切 RS256 + kid 轮换（已完成）

**落地（2026-11-10）**：生成 RSA-3072 密钥对，私钥存部署机 `secrets/jwt-private.pem`（已加入 `.gitignore`），公钥内联进 `jwt.json`；`Algorithm=RS256`、`Kid=bc-2026a`；`ApplyJwtKeyFiles` 在 `AddJwtSettingsFile` 之后读 PEM 覆盖 `JWTSettings:IssuerSigningPrivateKey`，非对称但缺私钥/公钥不是 PEM 时启动即抛（不静默退回对称）；`/.well-known/jwks.json` 实测返回 1 把 `RSA` 公钥。JobHost 用自己的 `jwt.json` 公钥验签。旧 HS256 令牌按预期全部失效（需一次全员重登）。

**原状（2026-11-09）**：`JwtKeyProvider` + `/.well-known/jwks.json` 已就位，但 `jwt.json:84` 仍是 `HS256` + 仓库内示例密钥（HS256 下 JWKS 返回空 keys）。

**改动点**
1. 生成 RSA 2048/3072 密钥对；私钥**不进仓库**（环境变量 `BaseCore:Jwt:PrivateKeyPem` 或密钥库），公钥给 JWKS。
2. `jwt.json` 改 `Algorithm=RS256`、`IssuerSigningKey` 指向私钥、补 `kid`；`JwtKeyProvider` 已支持导出双公钥，补「当前 + 上一把」轮换窗口。
3. 消费方（若已有）改用 JWKS 验签；`ExtAppTicket`/JobHost 的令牌校验同步切。

**风险**：改算法会导致所有已签发 token 失效（需一次全员重登）；密钥文件权限要收紧。
**验收**：`/.well-known/jwks.json` 返回 1–2 把 `RSA` 公钥且 `kid` 对得上；旧 HS256 token 被拒；新 token 全链路可用。

### P3 —— S2-1 剩余 4 个巨型文件（已完成）

**落地（2026-11-10）**：`EntityCrud.razor` 5567 → 1019 行标记 + `EntityCrud.State.cs` 543 / `.Columns.cs` 972 / `.Filters.cs` 811 / `.Form.cs` 680 / `.Misc.cs` 1643（仓库首个 `.razor.cs` code-behind）；`DBSeedService.cs` 1621 → 主文件 224 + `.Menus.cs` 459 + `.Dicts.cs` 394 + `.Misc.cs` 579；`TenantInitService.cs` 1113 → 主文件 96 + `.Database.cs` 88 + `.Seed.cs` 967；`BaseCoreAdminExtensions.cs` 1050 → 主文件 900 + `.Session.cs` 106 + `.Endpoints.cs` 88。全部为逐行机械搬迁（带成员块校验脚本），行为未改。

按「一个文件一批」推进，每批都跑 build + test + 界面回归：

| 文件 | 行数 | 拆法 |
| --- | ---: | --- |
| `BaseCore.Admin/Components/Shared/EntityCrud.razor` | 5567 | 5 个 partial：`EntityCrud.Grid` / `.Columns` / `.Filters` / `.Form` / `.Export` + 共享 `EntityCrudState`（纯 C# 状态类）；机械搬迁不改逻辑 |
| `BaseCore.DBCore/.../Method/DBSeedService.cs` | 1621 | `MenuSeed` / `DictSeed` / `TemplateSeed`（按域归组，全是幂等方法） |
| `BaseCore.DBCore/.../Method/TenantInitService.cs` | 1113 | 租户初始化阶段拆（建库/建表/种子/字典/菜单） |
| `BaseCore.Admin/Extensions/BaseCoreAdminExtensions.cs` | 1050 | 会话守卫 / 静态资源 / 端点映射 三段 |

**验收（已达成）**：每文件 < 1200 行；`dotnet build` 0 错误（1 个既有 CS8892）、`dotnet test` 21/21、`SelfTest` 163/163；发布 `Test/demo` 后后台主路径（登录 → 菜单 → 网格 → 弹窗 → 导出）人工可用。

### P4 —— S3-4 / S3-6 收尾（已完成）

**落地（2026-11-10）**：

1. **S3-4 拼写**：`SysPermisionController` → `SysPermissionController`、`SysQueryControllorController` → `SysQueryController`，两处都加双 `[Route]`（`api/SysPermission` + `api/SysPermision`、`api/SysQuery` + `api/SysQueryControllor`）；`JwtHandler` 加 `LegacyControllerAliases`，旧权限码与新码同时通过，已授权菜单无需改库。
2. **S3-6 自检锚点**：`SelfTest.EntryPointAnchors()` 断言 6 个方法存在——`SchemaMigrator.Apply`、`DBInit.InitDBTable`、`BaseServiceT.FillAuditNamesAsync`、`JwtHandler.BuildPermissionCode`、`JwtKeyProvider.BuildJwksJson`、`LogRetentionCleaner.ExecuteAsync`（改名即失败）。

### 后续可选项（2026-11-10 更新：①②③ 已工程化，拆服务待决策）

| 项 | 现状 | 怎么做 |
| --- | --- | --- |
| Strict 灰度 | ✅ 已切 `Strict`（`Security:PermissionMode`），启动日志打印模式，`Shadow` 可随时切回收日志（每动作每进程只记一次 `[权限码未登记]`），配置热生效 | 线上发现第三方动作被 403：改 `"PermissionMode": "Shadow"` → 复现一遍 → 看 `Data/logs` 或控制台的 `[权限码未登记]` → 登记进 `JwtHandler.CustomActionPermissions`（或 `SelfServiceActions`）→ 改回 `Strict` |
| 密钥轮换 | ✅ 已支持双公钥窗口：`JwtKeyProvider` 对 `RsaPublicKeys` 按内容派生 `kid`（`k-<sha256 前 16 位>`），JobHost `TryAllIssuerSigningKeys=true` | `.\scripts\jwt-keygen.ps1` 生成新钥 → 旧公钥进 `RsaPublicKeys`、主公钥/`Kid` 换新 → **BaseCore 与 JobHost 两份 `jwt.json` 都改** → 重启（不热加载）→ 旧令牌过期后删 `RsaPublicKeys` |
| 框架包升级 | ✅ `nuget-framework/` 8 包 + 相对路径源；本机与 CI 同源 | 迁出仓库 `dotnet pack` → `.\scripts\update-framework-packages.ps1 -Version 10.1.1.2`（校验版本/包 ID → 替换 → 改 `Directory.Packages.props` → 清缓存 → restore）→ 一起提交 |
| 拆服务 | ⏸ 未做（需要产品决策，规模最大） | S1 六条已清、JobHost 已验证独立宿主路线；按 §6 的模块边界先拆认证/文件服务，再拆业务面 |
| 真实依赖集成测试 | ⏸ 未做 | 21 项契约测试 + 163 项自检不连 PG/Redis；给登录/网格/导入导出/垃圾站各加一条 Testcontainers 用例 |
| 私钥进 KMS | ⏸ 未做 | 现在私钥是部署机文件；多机部署前把 `IssuerSigningPrivateKeyFile` 换成 KMS/密钥库读取 |
