# BaseCore 微服务化与消费方接入方案

> 性质：方案与事实分析文档。**本次不改动任何代码**，文中提到的行号、开关名、包名都是「如果要做，应该这么做」的建议位置。
> 编写日期：2026-11-08。基线：`BaseCore` 1.0.0.9 / .NET 10 / Furion + SqlSugar。
> 关联文档：`docs/多模块复用可行性分析.md`（同一底座的「单宿主多模块 / 模块独立宿主 + iframe」形态调研，本文是它的上层方案）。

---

## 0. 一页结论

### 0.1 三个问题的直接回答

**问题一：底座要能被别的行业项目当独立模块引用，用户中心 / 授权 / 基础数据都由底座提供，有哪些好的微服务方案？**

按「拆分成本 → 收益」排序，只有三个阶段是现实的：

| 阶段 | 形态 | 一句话 | 适合 |
| --- | --- | --- | --- |
| A | 单体（现状） | 一个宿主、一个库、一份后台 | 现在 |
| B | **模块化单体 + 独立业务宿主** | 底座仍是唯一「用户中心 / 授权 / 基础数据」提供方，行业模块可以有自己的宿主和库，共享 Redis 会话与 JWT 密钥 | 12 个月内最划算 |
| C | 服务化（8 个候选边界逐个拆） | 先拆「无状态、无联表」的（文件、流水号、审计），最后才拆用户中心 | 有独立扩缩容 / 多团队诉求时 |

推荐 B，且把 C 的拆分顺序写进路线图而不是一次性上。理由见第 6 节：底座真正的耦合点是**会话（Redis）+ 审计回填（`BaseServiceT` 查 `SYS_USER`）**，不是表结构；不先解掉这两点就拆微服务，拆出来的每个服务都得反向依赖底座整套库，只是把单体拆成了分布式单体。

**问题二：别的项目引用 BaseCore 包启动服务，会不会初始化数据表？**

**会，而且比大多数人预期的多。** 只要消费方按推荐姿势调用了两个扩展方法：

```csharp
builder.AddCustomInit();   // BaseCore.Core/Ex/WebApplicationBuilderExtensions.cs:107
...
app.AddCustomInit();       // BaseCore.Core/Ex/WebApplicationExtensions.cs:28
```

那么 `app.AddCustomInit()` 的第 49 行会**无条件**执行 `DBInit.InitDBTable()`。`InitDB` 开关管不到这一段：

- `DBInit.InitDBTable()` 的前半段（`DBInit.cs:45` 的 29 个增量实体 + 之后的补列 / 补索引 / 补种子块）**不受 `InitDB` 约束**，每次启动都跑；
- `InitDB` 开关真正起作用的位置是 `DBInit.cs:335` 的 `if (!DBConfigHelper.InitDB) return;`，它只拦住「首次全量 `InitTables` + `InitSysData` 写入初始租户/角色/管理员」；
- 建出来的表落进 `DBConfig` 数组的**第一个连接**（`ConnInit.GetDbNew()` → `App.GetService<ISqlSugarClient>()`），也就是消费方自己的库；建出来的**数据**包括：模板租户 `BASEDATA`、字典、菜单/权限码、导入导出配置、`SYS_DB_CONNECTION` 种子行等；
- 若 `Security:InitDemoAccounts` 为 `true`（仓库自带 `appsettings.json` 就是 `true`），还会顺带写入演示账号（幂等、不覆盖已有密码）。

**结论：`InitDB=false` 不等于「不碰库」，它只等于「不做全量建表 + 不写初始业务数据」。** 消费方想「只拿基础类、自己建自己的表」，今天**做不到干净隔离**，必须靠第 5 节的模块开关（需要改代码）或第 3 节的做法绕开（不改代码，但要点取舍）。

**问题三：把分析写成方案文档，不改代码。**

本文即是。第 2、3 节讲「会不会建表 / 怎么接」；第 5 节讲「要改的话改哪里」；第 6 节讲微服务拆分；第 7 节讲包拆分；第 8 节讲分期；第 11 节讲基础数据（物料）怎么从平台流到租户与模块；**第 12、13 节是两个可直接照做的实例：WMS（独立前端 + 独立后端）与个人医案**。

### 0.2 推荐路线（一句话版）

> 近期不动代码：消费方按第 3 节矩阵选最小装配，接受「建表但不用」或按 R1 完全绕开；
> 中期改一处启动逻辑（第 5 节开关，预计 1~2 天）：让 `Schema=None` / `Seed=None` 成为正式支持形态；
> 再中期拆包（第 7 节）：`Abstractions / Data / Auth / Seed / Api`，消费方按需引用；
> 长期才拆服务（第 6 节）：文件 → 审计日志 → 流水号 → 认证 → 基础数据只读 → 用户中心。

---

## 1. 现状盘点（后面所有结论的事实依据）

### 1.1 进程与装配入口

整个解决方案只有**一个 Web 宿主**：`BaseCore/BaseCore/Program.cs`（60 行）。

```
CreateBuilder
  → builder.AddServiceDefaults()          // BaseCore.Dependencies/Extensions.cs:21（OTel/健康检查/服务发现/弹性）
  → builder.AddOpenApi()
  → builder.AddCustomInit()               // :18  底座装配（Core/Ex/WebApplicationBuilderExtensions.cs:107）
  → builder.Services.AddFileStorageModule()  // :24
  → builder.Services.AddBaseCoreAdmin()      // :28
  → builder.Build().UseDefaultServiceProvider()
  → StaticWebAssetsLoader.UseStaticWebAssets(...)   // 仅非 Development 且存在运行时清单
  → app.AddCustomInit()                   // :51  管道装配 + DBInit.InitDBTable()（:49）
  → app.MapBaseCoreAdmin() / MapGet("/" → /admin) / MapDefaultEndpoints() / Run()
```

三个 `DomainStartup`（Furion `AppStartup`）几乎为空，只挂了一个 `UiOnlineSessionCleanup` 后台服务；真正的装配逻辑全部集中在两个 `AddCustomInit` 里。这一点很重要：**消费方只要不调这两个方法，底座一行启动代码也不会执行**（不存在「引用包就自动跑」的隐藏钩子）。

对外公开的装配扩展方法一共只有 5 个：

| 方法 | 位置 | 作用 |
| --- | --- | --- |
| `AddCustomInit()` | `WebApplicationBuilderExtensions.cs:107` | 实体扫描 + JWT 文件 + 代理头 + Redis + 限流 + CORS + 认证/授权 + MVC 过滤器 + 统一结果 + **DBAopInit** |
| `AddRedis()` | `WebApplicationBuilderExtensions.cs:295` | 单例 `IConnectionMultiplexer` + `AddStackExchangeRedisCache` |
| `AddIpRateLimit()` | `WebApplicationBuilderExtensions.cs:271` | AspNetCoreRateLimit + Redis 存储 |
| `AddCustomInit()` | `WebApplicationExtensions.cs:28` | 管道 + `SnowflakeIdConfigurator.Init()` + **`DBInit.InitDBTable()`** + `MapControllers` |
| `AddIpRateLimit()` | `WebApplicationExtensions.cs:62` | `UseIpRateLimiting()` |

没有「只要认证不要库」「只要 MVC 不要 Redis」这类细粒度入口——这是第 5 节要补的第一件事。

### 1.2 启动时到底做了什么（按时序）

`app.AddCustomInit()` 内部顺序（`WebApplicationExtensions.cs`）：

| 行 | 动作 | 有副作用吗 |
| --- | --- | --- |
| :33 | `UseForwardedHeaders` | 否（依赖 `Security:KnownProxies/KnownNetworks`，为空即不信任任何代理） |
| :35 | `UseCorsAccessor` | 否 |
| :38 | `UseRouting` | 否（注释明确：必须早于 `UseAuthentication`，`JwtHandler` 靠 `GetEndpoint` 做接口级授权） |
| :40 | `SnowflakeIdConfigurator.Init()` | 是（初始化雪花 WorkerId，来自 `IdGenerator:WorkerId`） |
| :42-43 | `UseAuthentication/UseAuthorization` | 否 |
| :45 | `UseInject()` | 否 |
| :47 | `AddIpRateLimit` | 否 |
| **:49** | **`DBInit.InitDBTable()`** | **是：同步建表 + 补列 + 补种子（详见第 2 节）** |
| :51 | `MapControllers` | 否（但此时 63 个控制器已全部挂上，见 1.3） |

`builder.AddCustomInit()` 里的副作用与之不同，值得单独记住：

- `AddPackageAssembliesToScan()`（:78-100）把 16 个 `BaseCore.*` 程序集位置硬编码写进 `AppSettings:ExternalAssemblies`。Furion 的扫描清单是按 `DependencyContext.RuntimeLibraries` 的**库名**加载程序集的（`WebApplicationBuilderExtensions.cs:30-39` 的注释写得很清楚），一个 NuGet 包里塞多个程序集时只会扫到与包同名的那一个，所以必须显式补；这段代码必须在 `App` 静态初始化之前跑。
- `AddJwtSettingsFile()`：找 `ContentRoot`/程序目录下的 `jwt.json`，找不到且没有 `JWTSettings` 配置段就**告警并退回 Furion 内置默认密钥**（消费方漏带文件时，表现为「能启动但 token 永远验不过」或「验得过但可以被伪造」）。
- **`DBAopInit()` 在 builder 侧就被调用**（`ConnInit.DBAopInit` → `GetConnConfigs()` → `services.AddSqlSugar(...)`）。而 `GetConnConfigs()` 直接读 `DBConfigHelper.DBConfig`（`List<DBConnModel>`）并 `new ConnectionConfig[configs.Count]`——**`DBConfig` 缺失就是 `NullReferenceException`，启动即崩**，和 `InitDB` 开关无关。消费方哪怕只想用认证，也必须配一条 `DBConfig`。

### 1.3 库表归属

`DBInit` 的「增量实体」清单（`DBInit.cs:45` 硬编码的 29 个）就是底座认为「必须存在」的最小集合：

- 框架/平台侧：`SYS_USER_GRID_PREF`、`SYS_GRID_DEFAULT`、`SYS_USER_QUERY_PREF`、`API_ACCESS_LOG`、`SYS_OPERATION_LOG`、`SYS_BRANDING`、`SYS_IMPORT_CONFIG`、`SYS_IMPORT_CONFIG_FIELD`、`SYS_TENANT`、`SYS_MENU`、`PLAT_MENU`、`SYS_APP`、`SYS_API_TOKEN`、`SYS_ONLINE`、`SYS_DB_CONNECTION`；
- 业务主数据：14 张 `BIZ_*`（物料/供应商/客户/仓库/储位/产线/工位/工序/工艺路线/产品工艺路线/打印规则/条码模板/条码信息/库存）。

控制器 63 个（`BaseCore.Base.Application/Controller`），另有 `BaseCore.File.Application` 的 1 个文件控制器。也就是说：**只要 `MapControllers` 生效，这 64 个接口全部对外暴露**，它们背后引用的表远多于 29 张（`SYS_ROLE`、`SYS_ORG`、`SYS_CONFIG`、`SYS_PARAM`、`SYS_PARAM_TYPE`、`SYS_NUMBER_RULE`、`SYS_ROLE_PERMISSION`… 都不在增量清单里，靠 `InitDB=true` 的全量扫描或历史库自带）。这是一个「看着能起、点开就 500」的典型断层。

### 1.4 会话与鉴权链路（决定微服务能否拆的关键）

`BaseCore.Core/Middle/JwtHandler.cs` 的每个请求都走这段：

1. `:155` `LoginCacheService.GetLoginCacheAsync<LoginCacheDto>()` —— 纯 Redis `HGET`（`LoginCacheService.cs:163-177`），键为 `LoginCache:{TenantId}:{UserId}:{DeviceType}`；
2. 缓存为 `null` → 401「授权已失效，请重新登录」（**Redis 是会话唯一权威，不回查 `SYS_ONLINE`**，代码注释明写）；
3. `:164` 比对 `cacheData.Token` 与本次请求 token 字符串，不一致 → 401「无效的Token，请重新登录」；
4. `:170` `AuthorizeEndpoint`：平台接口隔离（`Plat*` 仅 `IsPlatformUser=true`）+ 权限码比对（`:447`，`cacheData.PermissionCodes`，`IsSuperAdmin` 放行，`PermissionCheckSkipControllers` 跳过）；
5. 通过后 `:175` 续 TTL、`:181` `TouchOnlineActivityAsync`（Redis SETNX 节流 60 秒 → 写 `SYS_ONLINE`；整段 try/catch 吞异常，库挂了不影响登录）。

由此得到三条硬约束：

- **跨宿主共享会话 = 共享 Redis + 同一 `LoginDb` + 同一 `jwt.json`（同密钥/同 Issuer/Audience）+ 同一 `DeviceType`**；
- `LoginCacheService` 的构造函数是 `LoginCacheService(SysOnlineService sysOnlineService, UserContextService userContextService) : base(AppSettingsConfigHelper.LoginDb)`（`LoginCacheService.cs:37-52`）——**必须注册 SqlSugar，否则认证组件根本构造不出来**。这是「认证微服务」的第一个拦路石；
- 权限码来自登录时写入 Redis 快照。改权限后要么重登、要么清缓存才生效——拆服务时这既是缺点（不能靠 token 自证），也是优点（改 Redis 即时生效）。

JWT 配置（`BaseCore.Core/jwt.json`）现状：`Algorithm = HS256`，`IssuerSigningKey` 是示例共享密钥，`ValidIssuer/ValidAudience = FTApp`，`ExpiredTime = 120` 分钟，`RfExpiredDay = 7`，`ClockSkew = 10`。文件里的注释自己就写了「RS256 才适合微服务」——这句话在「多服务共享密钥」场景下会被放大成安全问题。

---

## 2. 问题二详解：引用包会不会初始化数据表

### 2.1 结论按接法分三档

| 接法 | 会不会建表 | 会不会写种子数据 | 前置条件 |
| --- | --- | --- | --- |
| 只 `using` 基类/实体，自己 `new SqlSugarClient`，**不调任何** `AddCustomInit` | 不会 | 不会 | 无（但拿不到 Redis/认证/统一结果/过滤器） |
| 只调 `builder.AddCustomInit()`，不调 `app.AddCustomInit()` | 不会 | 不会 | **必须配 `DBConfig`**，否则 `ConnInit.GetConnConfigs()` 空引用崩启动；Redis 需可用 |
| 两个都调（推荐姿势） | **会**：29 个增量表 + 补列/补索引（`DBInit.cs:45`～`:213` 前） | **会**：字典/菜单/权限码/模板租户/导入配置/`SYS_DB_CONNECTION` 种子（`:213` 起），`InitDemoAccounts=true` 时还有演示账号 | 同上 |
| 两个都调 + `InitDB: true` | 在上一行基础上，再全量 `InitTables`（`ModelAssemblyLoader` 扫到的全部 `*.model.dll`）+ `InitSysData` 首次数据 | 再加上租户/组织/角色/管理员/菜单等初始业务数据 | `AInitDB.txt` 不存在或内容不是 `1`（`DBInit.cs:341`） |

### 2.2 为什么：`WebApplicationExtensions.cs:49` 那一行

```csharp
// BaseCore.Core/Ex/WebApplicationExtensions.cs:49
DBInit.InitDBTable();   // 无开关、无 try 包裹、同步阻塞
```

它没有接受任何参数，也没有 `if`。`DBInit.InitDBTable()`（`BaseCore.DBCore/BaseCore.DBCore.Domain/Method/DBInit.cs`，3062 行）内部的分段是：

```
InitDBTable()
├─ if (Security:InitDemoAccounts) InitDemoAccounts(...)        // :2676，独立开关，默认关
├─ 【无条件段】29 个增量实体逐个 CodeFirst.InitTables           // :45
├─ 【无条件段】DropColumnIfExists / EnsureBooleanColumn / EnsureIntColumn /
│              EnsureNullableBooleanColumn / EnsureNullableTextColumns /
│              EnsureSoftDeleteUniqueIndexes / EnsurePermissionMenus /
│              EnsureSysAppSeed ...                            // :213 起
├─ 【无条件段】DBSeedService.* / TenantInitService.* / MigrateBranding
├─ if (!DBConfigHelper.InitDB) return;                         // :335  ← 开关只到这儿
├─ CheckWriteDbInitOK() → 程序目录 AInitDB.txt 内容为 1 则跳过  // :341
├─ ConnInit.GetDbNew() → ModelAssemblyLoader.GetModelAssemblies()
├─ db.InitTablesWithSugarTables(listAs)                        // :357，含 CreateDatabase
├─ InitSysData(db)                                             // :360，内部再判 SYS_TENANT 是否已有行
└─ WriteDbInitOK()
```

每一段都各自 `try/catch` + `LogSaveHelper.LogSaveError`——**失败不阻断启动，也不会写 `AInitDB.txt`**。所以在消费方机器上出问题时的表现通常是「服务起来了、日志里几行红字、然后某些页面 500」，而不是「启动失败」，很容易被误判为代码 bug。

### 2.3 幂等 ≠ 无副作用

设计上这些段确实是幂等的（表已存在就跳过、列已存在就跳过、种子按 Code+TenantId 判重）。但对消费方来说，幂等的副作用依然是副作用：

- 消费方库的 `public` schema 里平白多出 29 张 `SYS_*/PLAT_*/BIZ_*` 表，和它自己的表混在一起；
- `SYS_TENANT` 里会多出模板租户 `BASEDATA` 一行；`SYS_MENU/PLAT_MENU` 会多出整套菜单与权限码；
- 这些行一旦被消费方自己的业务查询扫到（比如「统计所有表」「导出全库」），需要额外过滤；
- 反过来，消费方若在同一个库里也有 `SYS_*` 同名表（几乎不可能但非零概率），`InitTables` 会按实体改它的列。

### 2.4 「初始化数据表」分两层，要分开说

- **建表（DDL）**：`InitDB=false` 时只建 29 张增量表 + 补列；`InitDB=true` 时按实体全量建，并 `CreateDatabase`。
- **写数据（DML）**：`DBInit.cs:213` 起的补种子块**无条件**跑（字典、菜单、权限、模板配置、`SYS_APP` 的 local 行等）；`InitSysData` 才受 `InitDB` 管。

用户问的「初始化数据表」如果指「把底座整套表建出来 + 灌种子」，答案是：**不设 `InitDB` 也会灌一大半**。

### 2.5 今天想做到「只用自己的表」，只有一条不改代码的路

见第 3 节 R1：**不调用 `app.AddCustomInit()`，自己拼管道**。代价是底座提供的统一结果、三个 MVC 过滤器、Redis 认证、限流全部要自己接；且 `BaseServiceT` 依旧会在分页时查 `SYS_USER`（第 4 节 C2），所以连通用 CRUD 基类也不能用。

真正的解法是第 5 节的模块开关——只改底座启动逻辑，不改任何业务代码，也不改变现有宿主的默认行为。

---

## 3. 消费方接入矩阵

### 3.0 怎么读

- 「基线」= 必须引用的程序集/包；「不建表」= 是否能做到完全不碰底座 DDL。
- 所有场景都建议先读第 4 节的耦合点清单，再决定要不要用 `BaseServiceT`。
- 代码片段里的方法名与参数均为现有公开 API 的真实签名。

### 3.1 R1：只要实体基类 / 工具类（推荐给「独立服务、只要基础类」）

**目标**：自己的表、自己的 CRUD、不要底座的任何表。**这是用户问题二真正描述的场景。**

```csharp
// 1) 引用聚合包 BaseCore（会带进 16 个程序集，但只是编译期依赖，运行时不装配）
// 2) 自己的实体继承 BaseEntity / BaseCode，拿到 Id/TenantId/IsDeleted/审计列/Att 扩展列
public class MesWorkOrder : BaseCode { /* 自己的字段 */ }

// 3) 自己注册 SqlSugar（不要调 AddCustomInit）
services.AddSingleton<ISqlSugarClient>(_ => new SqlSugarClient(new ConnectionConfig {
    ConnectionString = cfg.GetConnectionString("Mes"),
    DbType = DbType.PostgreSQL,
    IsAutoCloseConnection = true,
    InitKeyType = InitKeyType.Attribute
}));
services.AddScoped<IUnitOfWork, SqlSugarUnitOfWork>();   // 需要事务时

// 4) 初始化雪花（BaseEntity.Id 是 decimal 主键、无自增，新增必须自己赋 Id）
SnowflakeIdConfigurator.Init();

// 5) 只建自己的表 —— 千万不要用底座的全量装配
db.CodeFirst.InitTables(typeof(MesWorkOrder));
```

**注意三点**：

1. `ModelAssemblyLoader.GetModelAssemblies()`（`BaseCore.DBCore.Domain/Method/ModelAssemblyLoader.cs:9`）扫的是程序目录顶层 `*.model.dll`，**不做 `SugarTable` 过滤**；消费方一旦顺手复用它并配合 `InitTablesWithSugarTables`，会把 `BaseCore.DBCore.Model.dll` 里所有实体都建出来（等价于 29 张 + 全量）。要自己建表就自己列类型。
2. `BaseEntity.Id` 无自增，新增时由基类/服务层赋雪花值；若自己写插入而不走 `BaseServiceT`，必须显式 `Id = ...`。
3. 这条路拿不到底座的认证与统一结果。要认证见 R3。

### 3.2 R2：要通用 CRUD 基类（`BaseServiceT` / `BaseModelService`）

```csharp
public class MesWorkOrderService : BaseServiceT<MesWorkOrder, MesWorkOrderDto, MesWorkOrderSearch> { }
```

看起来只差一个基类，实际上会连带这些要求（每一条都是实测）：

| 要求 | 原因 / 位置 |
| --- | --- |
| 必须配 `DBConfig` | `ConnInit.DBAopInit()` → `GetConnConfigs()` 直接 `configs.Count`（`ConnInit.cs:104-124`） |
| 必须调 `ConnInit.DBAopInit()`（或自己 `AddSqlSugar` + 过滤器） | 基类构造里 `App.GetService<ISqlSugarClient>()`（`BaseServiceT.cs:52-71`） |
| 必须注册 `UserContextService`、`HttpContextAccessor` | 同上；租户/组织从 claims 取 |
| 必须初始化雪花 | `SnowflakeIdConfigurator.Init()`，否则新增 Id 全 0 撞主键 |
| **必须存在 `SYS_USER` 表** | `GetPageListAsync` 末尾**无条件** `FillAuditNamesAsync`，`BaseServiceT.cs:649` 里 `DbNow.Queryable<SysUser>()`，**没有 try/catch** → 表不存在即 500 |
| 必须有租户/组织 claims（可为空） | `ConnInit.cs:59-66` 的全局租户过滤按 `TenantId` 走，空则只带出「全局行」 |
| 需要 `BaseCore.DBCore.Domain` 在 Furion 扫描清单里 | 用 `AddInject()` / `AddCustomInit()` 时由 `AddPackageAssembliesToScan` 自动补；自己拼管道要手动写 `AppSettings:ExternalAssemblies` |

**结论**：只要用了 `BaseServiceT` 的分页，就必须有 `SYS_USER`。今天的最小工作量不是「只建自己的表」，而是「把底座 29 张增量表建出来」——这正是第 5 节 `Modules:Schema` 与 `Modules:AuditNames` 两个开关要解决的。

### 3.3 R3：要登录 / 鉴权（用户中心与授权由底座提供）

最小依赖链：

```
jwt.json（密钥/Issuer/Audience 与底座完全一致）
+ Redis（同一实例、同一 LoginDb=1）
+ DBConfig（必须有，LoginCacheService 构造依赖 SqlSugar）
+ SYS_ONLINE（可选：写失败被吞，但 SYS_USER 仍可能被别处用到）
+ DeviceType 约定一致（1=Web/2=Ios/3=Android/4=Pc，未定义值 0 会被归一为 Web）
```

两种可选姿势：

- **共享会话（现状，零协议改动）**：消费方宿主引 `BaseCore.Core`，按 R2 配好库，`builder.AddCustomInit()` 里已经挂好 `AddJwt<JwtHandler>` + 全局授权。浏览器/客户端拿着底座签发的同一个 token 直接访问行业服务，`JwtHandler` 去同一个 Redis 键取会话，通过。**跨宿主复用的可行性由 `docs/多模块复用可行性分析.md` 已验证（形态 B 的票据也是兑换同一会话 token）**。
- **接口令牌（适合服务间调用）**：`bcak_` 前缀的 API Token（`SYS_API_TOKEN`，平台令牌 `TenantId=PLATFORM` 只能访问 `Plat*`），`JwtHandler` 校验哈希 + IP 白名单 + 作用域。**需要 `SYS_API_TOKEN` 表**，所以路径上仍然要建底座表。

### 3.4 R4：要完整后台界面（`/admin`）

必须：`AddBaseCoreAdmin()` + `MapBaseCoreAdmin()` + 完整底座库（`InitDB=true` 跑一遍最省事）+ 菜单/权限种子（`Ensure*Menus` 会自动补）+ `SYS_APP` 一行（`/admin/extapp/{code}` 外链需要）。这条路没有「不建表」的选项——后台本身的页面就是靠底座的菜单/权限/会话运行的。多模块接入请直接按 `docs/多模块复用可行性分析.md` 的形态 A/B 做。

### 3.5 R5：要文件服务

`builder.Services.AddFileStorageModule()` + 认证（R3）+ `SYS_FILE` 表（CodeFirst 自动建；或用 `DBInit` 的增量段）。`BaseCore.File` 是唯一按 4 项目模式完整实现的模块，存储后端 `IFileStorageProvider` 可插拔（Local/Minio），**也是最适合第一个拆成独立服务的模块**（第 6 节）。

### 3.6 R6：要对外 API（给外部系统调）

底座已有：`SysApiToken`（租户令牌，只能授权租户业务接口）+ `PlatApiToken`（平台令牌，`TenantId=PLATFORM`，只能访问 `Plat*`），权限码约定 `snake(控制器名):list/add/upd/del`。消费方自己的控制器若想被底座权限体系保护，**必须**：

- 控制器名蛇形 = 权限码前缀（`BuildPermissionCode`，`JwtHandler.cs:571`）；
- 若动作名不是 `list/add/upd/del`，必须在 `JwtHandler.CustomActionPermissions`（`:487`）登记，否则**完全不校验**；
- 或者把控制器名加进 `Security:PermissionCheckSkipControllers`（`AppSettingsConfigHelper.cs:130-131`，默认 `Auth/PlatAuth/Captcha`）。

### 3.7 速查：各场景必须准备的表

| 场景 | 必须存在的表 | 建议 |
| --- | --- | --- |
| R1 只用基类 | 无 | 自己 `CodeFirst.InitTables(自己的类型)` |
| R2 用 `BaseServiceT` 分页 | `SYS_USER` | 跑底座 `DBInit` 增量段最省事 |
| R3 登录鉴权 | `SYS_USER`、`SYS_ONLINE`（写入失败被吞，建议有）、`SYS_API_TOKEN`（用令牌时） | 共享 Redis + 同 `jwt.json` |
| R4 完整后台 | 底座全量（`InitDB=true`） | 直接在底座库上开 |
| R5 文件 | `SYS_FILE` | 需 R3 |
| R6 对外 API | 同 R3/R4 | 注意权限码与跳过清单 |

---

## 4. 基础类耦合点清单（用之前必须知道的「隐形依赖」）

| 编号 | 耦合点 | 位置 | 后果 | 今天怎么规避 |
| --- | --- | --- | --- | --- |
| C1 | `InitDBTable` 无条件执行 | `WebApplicationExtensions.cs:49` | 建表 + 种子 | 不调 `app.AddCustomInit()`（放弃底座管道） |
| C2 | 分页硬查 `SYS_USER` | `BaseServiceT.cs:649`（`FillAuditNamesAsync` 无 try/catch） | 表不存在 → 分页 500 | 建 `SYS_USER`，或重写 `GetPageListAsync` |
| C3 | `DBConfig` 为空即崩 | `ConnInit.cs:104-124` | 启动 NRE | 至少配一条连接 |
| C4 | 实体自动发现不过滤 `SugarTable` | `ModelAssemblyLoader.cs:9` + `SqlSugarExtensions.cs:29-35` | 复用 loader 会连坐建出全部实体 | 自己列类型，别用 `GetModelAssemblies()` |
| C5 | `LoginCacheService` 构造依赖 SqlSugar | `LoginCacheService.cs:37-52` | 不注册 ORM 就构造失败 | 必须配库 |
| C6 | 权限码默认开启 | `AppSettingsConfigHelper.cs:125`，`JwtHandler.cs:447` | 消费方控制器默认 403 | 加 `PermissionCheckSkipControllers` 或关 `UsePermissionCodeCheck` |
| C7 | 全局租户过滤 | `ConnInit.cs:44-66` | 平台身份不过滤；空租户只带出全局行 | 无（行为正确，但要理解） |
| C8 | `AInitDB.txt` 是单文件标记 | `DBInit.cs:341` | 多库场景会误判「已初始化」 | 多库时手工删标记 |
| C9 | 统一结果包装 | `AddUnifyResult<CustomUnifyResultProvider>` | 消费方 API 响应被套 `ApiRepData<T>` | 需要裸响应时自己控制 |
| C10 | 三个 MVC 过滤器默认挂载 | `AddControllers` 处 | 重复提交 15 秒去重 / 操作日志 / API 访问日志写库 | 写库失败失败开放，但会产生日志行 |

其中 C2 与 C5 是**微服务化的真正路障**：前者让「每个服务一个库」变成「每个服务都得带一份用户表」，后者让「无状态认证服务」变成「必须挂数据库」。

---

## 5. 模块化开关设计（把「引用即建表」变成可控）

### 5.1 设计原则

1. **默认值 = 今天的行为**（存量宿主零改动、行为不变）。
2. 开关只存在于**启动装配层**，业务代码不感知。
3. 开关粒度按「副作用种类」分，不按「模块」分——因为消费方要的往往不是「不要 BIZ_*」，而是「一张表都别建」。

### 5.2 建议的开关清单（`BaseCore:Modules:*`）

| 开关 | 取值 | 默认 | 控制什么 |
| --- | --- | --- | --- |
| `Modules:Schema` | `None` / `Incremental` / `Full` | `Incremental` | `None` = 连 `DBInit.cs:45` 与补列段都跳过；`Incremental` = 现状；`Full` = 追加 `:335` 以后（`InitTables` + `InitSysData`），等价于 `InitDB=true` |
| `Modules:Seed` | `None` / `Dictionary` / `Menu` / `All` | `All` | 控制 `EnsureAllTenantEnumDictionaries` / `Ensure*Menus` / `TenantInitService.*` / `EnsureTemplateConfigs` 这一批 |
| `Modules:AuditNames` | `true` / `false` | `true` | `false` 时 `FillAuditNamesAsync` 直接返回 → **解开 C2，允许没有 `SYS_USER`** |
| `Modules:Online` | `true` / `false` | `true` | `false` 时不做 `SYS_ONLINE` 写入；同时让 `LoginCacheService` 通过接口（`ISysOnlineTracker`）而不是具体服务依赖 ORM → **解开 C5** |
| `Modules:Api` | `All` / `Auth` / `None` | `All` | 控制 `MapControllers` 暴露哪些控制器（Auth/PlatAuth/Captcha 最小集，或全不暴露） |
| `Modules:Ui` | `true` / `false` | `true` | 是否 `MapBaseCoreAdmin()`（现在宿主里是无条件调用，没有开关） |
| `Modules:Persistence` | `Owned` / `Shared` | `Shared` | `Owned` = 只注册消费方自己的 SqlSugar 配置，不跑底座 DDL（等价 `Schema=None` + 不注册 `DBAopInit` 的过滤），供「底座只做用户中心」的部署形态 |
| `Modules:Jwt` | `Inherit` / `Own` | `Inherit` | `Own` 表示消费方用自己的密钥体系（配合第 6 节 RS256/JWKS），`Inherit` 即共享 `jwt.json` |

### 5.3 落点（如果要做，就是这几处）

| 开关 | 改哪里 | 改法 |
| --- | --- | --- |
| `Schema` | `BaseCore.Core/Ex/WebApplicationExtensions.cs:49` 与 `DBInit.InitDBTable()` 开头 | 把「无条件段」包成 `if (Schema != None)`；把 `:335` 的 `InitDB` 判断改成 `Schema == Full || InitDB`（保留旧开关兼容） |
| `Seed` | `DBInit.cs:213` 起的补种子块 | 按级别包 `if`，`Dictionary` 只放字典，`Menu` 放菜单+权限码 |
| `AuditNames` | `BaseServiceT.cs:633-677` | 方法开头读配置直接 `return`，或用 `virtual` 让消费方重写 |
| `Online` | `LoginCacheService.cs:37-52`、`:66-95` | 依赖抽象化：构造参数从 `SysOnlineService` 改为 `ISysOnlineTracker`，默认实现仍写 `SYS_ONLINE`，`Online=false` 时注册空实现 |
| `Api` | `WebApplicationExtensions.cs:51` `MapControllers` | 用 `MvcOptions.Conventions` 按命名空间/特性过滤，或 Furion 的控制器约定 |
| `Ui` | `BaseCore/Program.cs:28`、`:52` | `if (Modules.Ui) { AddBaseCoreAdmin(); ... }` |

### 5.4 开关组合 → 场景

| 场景 | 建议组合 |
| --- | --- |
| 底座自身（现状） | 全默认 |
| 行业模块独立宿主、共享底座会话与库 | `Schema=Incremental`, `Seed=None`, `Api=All`, `Ui=false`, `Jwt=Inherit` |
| 行业模块独立宿主、独立库（只借基类） | `Persistence=Owned`, `Schema=None`, `Seed=None`, `AuditNames=false`, `Online=false`, `Api=None`, `Ui=false`，自己拼管道 |
| 只做认证中心 | `Schema=Incremental`, `Seed=All`, `Api=Auth`, `Ui=false` |
| 只做用户中心 API | `Schema=Incremental`, `Seed=All`, `Api=All`, `Ui=false`, `Persistence=Owned` |

### 5.5 兼容性

- 新开关全部是「读不到就用默认」，`appsettings.json` 不用改；
- `InitDB` 保留但语义降级为「`Schema=Full` 的别名」；
- 存量宿主升级后启动日志建议打一行当前生效的模块组合，便于排查「为什么这次没建表」。

---

## 6. 微服务方案

### 6.1 三种形态

**形态 A：单体（现状）**。一个宿主、一个库。优点是简单，缺点是行业模块改一个字段就要跟随底座升级、后台菜单全混在一起。

**形态 B：模块化单体 + 独立业务宿主（推荐）**。底座继续作为「用户中心 + 授权 + 基础数据」的唯一数据源（注意：基础数据是「平台维护模板 `BASEDATA` → 租户审核通过时拷一份到本租户 → 租户自己维护」的三层模型，模块只读**本租户**的行，见第 11 节）；行业模块（WMS/MES/QMS…）可以有自己的宿主、自己的库、自己的后台入口（`/admin/extapp/{code}` + 一次性票据，见 `docs/多模块复用可行性分析.md`）。共享的是 Redis 会话 + `jwt.json` + 权限码，不共享表结构。**这就是用户说的「当独立模块用，用户中心/授权/基础数据从底座取」的最省成本实现**。

**形态 C：服务化**。把底座按 8 个边界拆成独立进程。只有在出现「独立扩缩容 / 独立发布 / 多团队并行」诉求时才值得，且必须按 6.3 的顺序拆。

### 6.2 形态对比

| 维度 | A 单体 | B 模块化单体 + 独立宿主 | C 服务化 |
| --- | --- | --- | --- |
| 部署单元 | 1 | 1 + N（模块宿主） | 8+ |
| 库 | 1 | 1 + N（可按模块） | 8（或共享） |
| 会话 | 进程内 Cookie/Redis | 共享 Redis + JWT | 需网关/内省/JWKS |
| 修改底座的影响面 | 全量 | 全量 | 仅依赖该服务的 |
| 改造量 | 0 | 小（已具备大部分能力） | 大（认证、事务、联表、报表全要重做） |
| 主要风险 | 无法独立演进 | 共享 Redis 成 SPOF；票据共享会话 | 分布式事务、跨服务联表、鉴权性能 |
| 适合 | 现在 | 12 个月内 | 有明确多团队/多租户规模诉求 |

### 6.3 候选服务边界（按「表簇 + 写路径」划分）

| # | 服务 | 表簇 | 现有代码 | 对外契约 | 拆分阻塞 |
| --- | --- | --- | --- | --- | --- |
| 1 | 文件服务 `file` | `SYS_FILE` | `BaseCore.File`（4 项目齐全，存储可插拔） | 上传/下载/预签名/流式 | 无（最易） |
| 2 | 审计日志 `audit` | `SYS_OPERATION_LOG`、`API_ACCESS_LOG`、`SYS_ONLINE` | `OperationLogFilter`/`ApiAccessLogFilter` 直接写库 | 异步批量写入（MQ 或 HTTP bulk） | 写路径在 MVC 过滤器里，同步改异步要缓冲 |
| 3 | 流水号 `sequence` | `SYS_NUMBER_RULE`（+Redis `SequenceDb`） | `SequenceService` | `next(code, n)` | 无（取号本就原子） |
| 4 | 认证与会话 `auth` | 无自有业务表（会话在 Redis） | `AuthController`/`AuthService`/`PlatAuthService`/`JwtHandler`/`LoginCacheService`/`Captcha` | login/refresh/logout/introspect/jwks | `LoginCacheService` 构造依赖 `SysOnlineService`→SqlSugar（C5） |
| 5 | 元数据/字典 `metadata` | `SYS_PARAM`、`SYS_PARAM_TYPE`、`SYS_IMPORT_CONFIG*`、`SYS_CONFIG` | `UiDict`/`UiImport`/`SysParam*` | 字典查询（强缓存）、导入配置 | 界面高频读取，拆出去必须带本地缓存 |
| 6 | 租户与平台 `tenant` | `SYS_TENANT`、`SYS_APP`、`SYS_DB_CONNECTION`、`SYS_BRANDING`、`PLAT_*` | `SysTenant*`/`Plat*` | 租户开通/品牌/应用注册 | 品牌与配置是每次请求 UI 读取 |
| 7 | 基础数据 `masterdata` | 14 张 `BIZ_*` | `BaseCore.Base.Application` 的 16 个 `Biz*Controller` | 只读 API + 变更事件 | 模块联表查询多，跨服务只能 API/视图 |
| 8 | 用户中心 `iam` | `SYS_USER`、`SYS_ROLE`、`SYS_ORG`、`SYS_MENU`、`PLAT_MENU`、`SYS_ROLE_PERMISSION`、`SYS_USER_PERMISSION` | `SysUser*`/`SysRole*`/`SysOrg*`/`SysMenu*` | 用户/角色/权限/菜单 CRUD + 授权快照 | 审计回填（C2）让所有业务表反向依赖 `SYS_USER` |

### 6.4 拆分顺序与理由

```
文件 → 审计日志 → 流水号 → 元数据/字典 → 认证 → 基础数据（只读） → 用户中心 → 租户平台
```

理由：

- **文件**无联表、无事务、已可插拔——先拆它验证「服务间调用 + 网关鉴权」链路；
- **审计日志**是纯写、可丢、可批量，最适合先引入 MQ（现在全仓没有 MQ，这是唯一必须新增的基础设施）；
- **流水号**是纯函数式 + Redis 原子操作，拆出去能立刻解决「多宿主重复取号」；
- **元数据/字典**读多写少，拆出去必须配本地缓存（否则每个网格都跨服务）；
- **认证**放后面：它一要解 `LoginCacheService` 的 ORM 依赖，二要定 HS256→RS256 的迁移；
- **基础数据**只读先行，写操作留到最后（因为写要发事件、要防跨服务事务）；
- **用户中心**最后拆：它是被依赖最多的一块，且要先把「审计回填」改成批量接口（否则拆完所有服务都要再查一次用户表）；
- **租户与平台**通常不拆（写少、强一致要求高）。

### 6.5 跨服务鉴权方案对比

| 方案 | 做法 | 每请求成本 | 失效时效 | 改造量 | 风险 |
| --- | --- | --- | --- | --- | --- |
| S0 共享 Redis 会话（现状） | 各服务都跑 `JwtHandler`，去同一 Redis 取会话 | 1 次 Redis HGET | 即时（删缓存即踢） | 0 | Redis 单点；每服务都要 SqlSugar |
| S1 共享 Redis + 去 ORM 依赖 | 同 S0，但 `LoginCacheService` 依赖 `ISysOnlineTracker` 抽象，`Modules:Online=false` 时不碰库 | 1 次 Redis HGET | 即时 | 小（第 5 节开关） | 同上，已解 |
| S2 网关统一验签 + 转发身份头 | 网关验签后注入 `X-User-Id/X-Tenant-Id/X-Perms`，后端不验 | 网关 1 次 | 即时 | 中 | 必须内网/mTLS，否则头可被伪造 |
| S3 内省接口 `POST /auth/introspect` | 每次请求向认证服务内省（可本地缓存 30~60 秒） | +1 RTT 或缓存命中 | ≤ 缓存 TTL | 中 | 认证服务成瓶颈 |
| S4 RS256/JWKS 本地验签 + 权限快照 | 认证服务暴露 JWKS，各服务本地验签；权限码放 token claim 或 Redis 快照 | 本地 CPU | 快照 TTL / 重登 | 大 | 权限变更生效延迟；token 变大 |

**推荐演进**：近期 S1（零协议改动，只需第 5 节的开关）→ 中期 S4（`jwt.json` 的 `Algorithm` 已经预留，注释自己写了 RS256）→ 与 S2 网关配合（网关只做限流/路由/统一入口，鉴权仍下沉到服务）。

关键取舍要写清：**权限码放 Redis 快照 = 改权限即时生效，但每个服务都得连 Redis；放 token = 服务解耦，但改权限要等重登。** 现状选的是前者，拆服务时若改成后者，运维与审计口径都要跟着改（「为什么刚授的权不生效」会成为新的高频工单）。

### 6.6 用户中心 / 授权 / 基础数据的服务化形态

用户要的是「三项都从底座获取」，对应三种能力、三种服务化程度：

| 能力 | 形态 B 怎么做（不改代码即可） | 形态 C 怎么做 |
| --- | --- | --- |
| 用户中心（用户/角色/组织/菜单） | 行业宿主共享底座库，直接用 `SysUserService` 等；或走底座 HTTP API | `iam` 服务，对外提供用户查询、权限快照、鉴权决策 |
| 授权（登录/会话/权限码） | 共享 Redis + 同 `jwt.json`，行业宿主自己跑 `JwtHandler` | `auth` 服务 + JWKS/内省；行业服务只验签 |
| 基础数据（14 张 `BIZ_*`） | 同库直读（最简单）或读底座只读 API；写操作留在底座 | `masterdata` 服务，读写都走 API，写发事件 |

这也是给用户的建议：**形态 B 下「从底座获取用户中心/授权/基础数据」是天然满足的**（要么同库、要么同会话），不需要先拆微服务；等真拆服务时，这三块正好是 6.3 里的 4/7/8 号。

### 6.7 服务间调用与技术选型建议

- **已有**：`AddServiceDefaults()` 提供 OTel、健康检查、服务发现、`AddStandardResilienceHandler`（`BaseCore.Dependencies/Extensions.cs:21-45`）——基础设施齐了，但**代码里一个服务间 HTTP 调用都没有**，也从没有 MQ（全仓无 RabbitMQ/Kafka/MassTransit）。
- **建议**：同步调用用 `IHttpClientFactory` + 服务发现（已有弹性策略）；异步用 RabbitMQ 或 Kafka，只在「审计日志、基础数据变更事件」两处引入，不要全局铺开。
- **不要**为了微服务引入 gRPC（底座现有契约全是 REST + `ApiRepData<T>` 包装，迁移成本远大于收益）。

### 6.8 不建议做的事

- 不建议现在就把「用户中心」拆出去——它会让每个服务反向依赖用户表（C2 未解时甚至要复制一份）。
- 不建议把 `BaseServiceT` 的联表查询改造成跨服务调用——那是把 SQL 变成 N+1 HTTP。
- 不建议删掉「单宿主」形态——消费方里必然有一批只想要现成后台的项目。

---

## 7. 包拆分建议

### 7.1 现状问题

- NuGet 上只有一个聚合包 `BaseCore`（+ `BaseCore.Admin`）。`BaseCore.nuspec:63-87` 收集 16 个程序集，**刻意排除宿主 `BaseCore.dll`**（因为宿主带 `Program.cs`/`appsettings.json`，且会连坐 Furion 的引用扫描）。
- 消费方无法「只引实体基类」，只能整包引用；升级时 16 个程序集一起换，任何一个内部重构都可能影响消费方。
- Furion 的程序集扫描依赖**包名**（`WebApplicationBuilderExtensions.cs:30-39`），拆包后每个新包都得有对应的扫描清单，否则新包里的控制器/服务会整体漏扫（表现为 404 / 服务解析失败）。

### 7.2 目标包结构（增量，不推翻现有）

| 包 | 内容（来自现有程序集） | 依赖 | 对应场景 |
| --- | --- | --- | --- |
| `BaseCore.Abstractions` | `BaseEntity`/`BaseCode`/`IDeleded`/`ITenantInfo`/`BaseSearch`/`ApiRepData`/`PageResult`/枚举常量 | 仅 SqlSugar 特性（或彻底无依赖） | R1 |
| `BaseCore.Data` | `DBCore.Model` + `DBCore.ViewModel` + `DBCore.Domain`（去掉 `DBInit`/种子的直接调用点） | `Abstractions` + `Dependencies` | R2 |
| `BaseCore.Auth` | `JwtHandler` + `LoginCacheService` + `Redis` 模块 | `Data`（目标：`Abstractions` + Redis） | R3 |
| `BaseCore.Seed` | `DBInit` / `DBSeedService` / `TenantInitService` | `Data` | 只有底座宿主引 |
| `BaseCore.Api` | `BaseCore.Base.Application` 63 个控制器 + `BaseCore.Base.Domain` | `Auth` + `Data` | R4/R6 |
| `BaseCore.File`（已有） | 文件 4 项目 | `Data` | R5 |
| `BaseCore.Admin`（已有） | 后台 RCL | `BaseCore` | R4 |

关键点：**`DBInit` 从 `Data` 里搬走**，这样「引用 `BaseCore.Data`」就不再隐含「启动会建表」——这正是用户问题二的根治办法。搬迁需要把 `InitDBTable` 的调用点从 `WebApplicationExtensions.cs:49` 移到 `BaseCore.Seed` 的装配扩展里。

### 7.3 拆包带来的连带改动

1. 每个包要维护自己的「扫描程序集清单」（现在是一份 16 元素的硬编码数组 `WebApplicationBuilderExtensions.cs:54-72`）；建议改成「各包通过 `[assembly: BaseCoreModule]` 标记自描述」，由扫描层聚合。
2. `AppSettings:ExternalAssemblies` 的写入逻辑要按包拆开，避免「引了 `Data` 却扫不到 `Auth`」。
3. `BaseCore.nuspec` 的 files 段要按包拆成多个 nuspec；版本号统一由 `Directory.Build.props` 驱动。
4. `BaseCore.SelfTest` 的 `PackageExcludesHost` / `ProjectConventions` 用例要同步扩展（现在只校验「宿主不进包」与「项目约定」）。

### 7.4 发布与版本

- 短期：`1.0.0.x` 继续单包发布，第 5 节开关是纯增量（不破坏现有消费方）。
- 中期：拆包后建议「同一版本号多包同时发布」（`BaseCore.Abstractions` 变更频率最低，`Api` 最高），消费方按需锁定。
- 长期：`Abstractions` 保证向后兼容（只加不改），`Data` 允许 `minor` 级变更，`Api` 不保证（控制器/权限码属于对外契约，要发变更说明）。

---

## 8. 分期路线

### 阶段 0：不改代码的验证与接入（今天就能做）

1. 在一台干净库上验证第一章的结论：`InitDB=false` + 两个 `AddCustomInit`，启动后用 `\dt` 看是否出现 29 张 `SYS_*/BIZ_*` 表（预期：出现），并看日志里 `DBInit` 相关行。
2. 按第 3 节矩阵给消费方出一份「接入检查清单」（`DBConfig` 必备、`jwt.json` 必备、Redis 同库、`DeviceType` 一致、权限码/跳过清单）。
3. 用形态 B 打通一个最小行业宿主：相同 Redis + 相同 `jwt.json` + `InitDB=false`，验证「底座登录的 token 能直接访问行业服务」，并记录 401 的具体原因分布（缓存缺失 / token 不一致 / 权限码）。

### 阶段 1：模块开关（1~2 天，纯底座改动）

1. 加 `Modules:Schema/Seed/AuditNames/Online/Api/Ui`（第 5 节）。
2. `Schema=None` 时启动不产生任何 DDL/DML；`AuditNames=false` 时 `BaseServiceT` 分页不再依赖 `SYS_USER`。
3. 用 `BaseCore.SelfTest` 补两个用例：`SchemaNoneCreatesNoTables`、`AuditNamesOffDoesNotQuerySysUser`。
4. 验收：消费方宿主在空库上启动，`\dt` 只有自己的表；分页/新增/编辑全部可用。

### 阶段 2：拆包（3~5 天）

1. 按 7.2 拆 `Abstractions/Data/Auth/Seed/Api`，`DBInit` 移入 `Seed`。
2. 消费方宿主改为只引 `BaseCore.Data`（+ `Auth`），体积与升级面同时下降。
3. 验收：只引 `Data` 的宿主编译通过、启动不建表；引 `Seed` 的宿主才出现建表行为。

### 阶段 3：服务化（按 6.4 顺序，逐个来）

1. 文件服务独立进程（验证网关 + 服务发现 + 令牌）。
2. 审计日志异步化（引入 MQ，过滤器改为投递）。
3. 流水号独立（多宿主共享号段）。
4. 元数据/字典 + 本地缓存。
5. 认证服务化（`Modules:Online=false` + `ISysOnlineTracker`，然后 RS256/JWKS）。
6. 基础数据只读 API；用户中心最后拆（先做审计回填的批量接口）。

每阶段结束后更新本文档的「现状盘点」与「风险表」，不要另起一份。

---

## 9. 风险登记表

| 级别 | 风险 | 触发条件 | 证据/位置 | 缓解 |
| --- | --- | --- | --- | --- |
| 高 | `InitDB=false` 仍建表、仍补种子 | 消费方调了 `app.AddCustomInit()` | `DBInit.cs:45`、`:213` 起；`WebApplicationExtensions.cs:49` | 阶段 1 `Modules:Schema/Seed` |
| 高 | 消费方控制器默认 403 | `UsePermissionCodeCheck` 默认 true，且权限码来自 Redis 快照 | `AppSettingsConfigHelper.cs:125`；`JwtHandler.cs:447/571` | 加 `PermissionCheckSkipControllers` 或关校验 |
| 高 | `BaseServiceT` 分页硬查 `SYS_USER` | 下游库里没有 `SYS_USER` | `BaseServiceT.cs:649`（无 try/catch） | `Modules:AuditNames=false` |
| 高 | 多服务共享 HS256 密钥 | 拆服务后仍用同一 `jwt.json` | `jwt.json` 的 `Algorithm=HS256` | 阶段 3 切 RS256 + JWKS |
| 中 | `DBConfig` 为空启动即崩 | 消费方漏配 | `ConnInit.cs:104-124` | 启动期配置校验 + 报错文案 |
| 中 | 复用 `ModelAssemblyLoader` 连坐建出全部表 | 下游想要「自动建自己的表」 | `ModelAssemblyLoader.cs:9`、`SqlSugarExtensions.cs:29-35` | 文档明确禁止；阶段 2 拆包后天然隔离 |
| 中 | `LoginCacheService` 依赖 SqlSugar | 认证要独立成服务 | `LoginCacheService.cs:37-52` | `ISysOnlineTracker` 抽象 |
| 中 | `AInitDB.txt` 单文件标记 | 多库/多次初始化 | `DBInit.cs:341` | 改为按连接名标记 |
| 中 | 拆包后程序集漏扫（404/服务解析失败） | 新包没进扫描清单 | `WebApplicationBuilderExtensions.cs:30-39`、`:54-72` | 自描述标记 + 自检用例 |
| 低 | 一次性票据共享同一会话 | 行业宿主登录/退出沿底座会话 | `docs/多模块复用可行性分析.md` | 明确退出联动口径 |
| 低 | `ApiRepData<T>` 统一包装改变对外响应 | 消费方直接对外 | `AddUnifyResult<CustomUnifyResultProvider>` | 对外 API 层再包一层或裸响应 |
| 低 | 三个 MVC 过滤器写日志失败 | 库不可用 | `OperationLogFilter`/`ApiAccessLogFilter` | 失败开放（现状），失败要告警 |

---

## 10. 待拍板问题

1. **会话权威**：继续以 Redis 为唯一权威（现状），还是把会话收进认证服务、由网关/内省分发？（影响 6.5 选型与 S0~S4 取舍）
2. **基础数据权威侧**（已定，留档）：三层——平台在模板租户 `BASEDATA` 维护出厂标准；**租户新增审核通过时拷一份到该租户**（快照拷贝，非引用）；租户此后自己维护，模块只读。**不使用全局行（`TenantId=''`）** 承载主数据。当前缺的正是「拷贝」这一步，见第 11 节。
3. **是否正式支持「只用自己的表」**：即 `Schema=None` 是不是一等公民形态。若只是「能做到但别依赖」，阶段 1 的 `AuditNames=false` 就不必做。
4. **包拆分的发布成本**：能否接受「同版本号多包」？团队是否有自动化发布流水线。
5. **权限码载体**：Redis 快照（即时生效）还是 token claim（服务解耦）？两者不能同时最优，需要业务确认「改权限要多快生效」。
6. **MQ 引入范围**：只在审计日志，还是基础数据变更事件也走？全仓目前没有任何消息中间件。
7. **模板改版后要不要向存量租户补**：审核时是快照拷贝，平台后加的物料不会自动出现在已有租户。选项：① 不补（现状）；② 账户管理加「同步模板主数据」按钮（幂等、只补缺、不覆盖，推荐）；③ 版本化下发。另需定：打印规则 / 条码模板这两张配置表要不要一起拷。见 11.3/11.2。
8. **WMS 的库策略**（已定，留档）：**独立库**——WMS 用自己的 PostgreSQL，表前缀 `WMS_*`，不建 `SYS_*`/`BIZ_*`，不调 `app.AddCustomInit()`（否则 `DBInit` 会在 WMS 库里建全套底座表）。装配配方见 §12.2.1，连带硬约束见 §12.0。
9. **库存的写方**（§12.6）：独立库下写方必须是 WMS（`WMS_STOCK`/`WMS_STOCK_TXN`）；底座 `BIZ_INVENTORY` 是保留为只读快照、还是由 WMS 回写、还是停用？**必须只有一个写方**。
10. **药物放哪**（§13.2）：底座 `BIZ_DRUG`（第 15 张主数据，走模板下发）还是医案库自有？推荐前者。
11. **医案的敏感级别**：证件号/手机号加密是底线；病例正文是否也要字段级加密（会牺牲检索与导出）？另定是否需要对「查看患者」单独留痕。
12. **自定义动作权限的收敛方式**（§12.9 第 10 条）：用 `Upd` + 请求体区分操作（零底座改动，推荐），还是允许 WMS 团队提 PR 改底座 `JwtHandler.CustomActionPermissions`？
13. **Redis 是否接受成为跨服务的单点**（§12.8 第 4 条）：独立库后，WMS 与底座共享同一 Redis 才能即时踢人；如果 Redis 要分区/多活，就得接受「改权限/踢人不能在 WMS 即时生效」。

---

## 11. 专题：基础数据（以物料为例）的权威与流通

### 11.0 三层模型（一句话：平台维护模板，租户各有一份拷贝，模块读租户那一份）

| 层 | 存在哪 | 谁维护 | 用途 |
| --- | --- | --- | --- |
| **模板层** | `TenantId = 'BASEDATA'`（内置模板租户，`TenantInitService.TemplateTenantCode`，`TenantInitService.cs:22`） | 平台，`/admin/plat/basedata/material` | 出厂标准 / 参考数据，是新建租户的拷贝来源 |
| **租户层** | `TenantId = <租户编码>` | 租户自己，`/admin/biz/material` | 真实主数据，模块读的就是这一层 |
| **全局行** | `TenantId = ''` / `NULL` | 不用于主数据 | 只留给「所有租户共享」的配置类；`BIZ_*` 不用全局行（全局过滤器会把它带给每个租户，等于共享） |

数据怎么流：

```
平台在 BASEDATA 维护模板物料
        │  租户新增 → 审核通过（Status 置 SysTenantEnum.Enabled）
        ▼
SysTenantService.SetStatus  ──►  TenantInitService.InitializeAsync（SysTenantService.cs:377-380）
        │                        拷贝：菜单 / 系统配置 / 字典类型 / 字典项 / 导入配置 / 数据库连接 / 角色
        │                        ✗ 缺：14 张 BIZ_*  ──► 这就是「租户侧空表」的根因
        ▼
租户自己维护（增删改），模块按本租户读取（M1 直连 / M3 接口）
```

### 11.1 现状缺口：不是「读法不对」，是「数据没下去」

`TenantInitService.Initialize`（`TenantInitService.cs:46-86`）目前拷贝的是：

```csharp
var menuCount      = CopyMenus(db, TemplateTenantCode, code, operatorId);        // :68
var configCount    = CopyConfigs(...);                                           // :69
var paramTypeCount = CopyParamTypes(...);                                        // :70
var paramCount     = CopyParams(...);                                            // :71
var importCount    = CopyImportConfigs(...);                                     // :72
var dbConnectionCount = CopyDbConnections(...);                                  // :74
var roleStats      = CopyRoles(...);                                             // :77
EnsureTenantAdmin(db, code, operatorId);                                         // :78
```

**没有一行是拷 `BIZ_*` 的**。于是：

- 平台在 BASEDATA 建的物料，只有 BASEDATA 自己看得到；
- 新租户的 `/admin/biz/material` 是**空表**，租户得从零手工建；
- 模块无论直连底座库（M1）还是调底座接口（M3），查出来都是空 —— **换什么读取方式都不管用**。

这也是为什么不能靠「全局行」或「视图」救：数据本身就没到租户层。

### 11.2 要补的改动：审核通过时把模板主数据拷一份（建议，本次未改代码）

补在 `TenantInitService.Initialize` 里那批 `CopyXxx` 之后（`:78` 之前），一次就同时覆盖两条入口：

| 入口 | 位置 | 触发时机 |
| --- | --- | --- |
| 审核通过 / 重新启用 | `SysTenantService.cs:377-380` | `Status` 置 `Enabled` 时调 `InitializeAsync` |
| 手动重建基础数据 | `SysTenantService.cs:392-413` `InitializeBaseDataAsync` | 平台「租户管理」里的补数据 / 老租户升级 |

拷贝范围建议（按「配置还是流水」分，不要 14 张一刀切）：

| 表 | 拷？ | 理由 |
| --- | --- | --- |
| 基础数据 5 张：`BIZ_MATERIAL`、`BIZ_SUPPLIER`、`BIZ_CUSTOMER`、`BIZ_WAREHOUSE`、`BIZ_STORAGE_BIN` | ✅ | 出厂标准主数据 |
| 基础建模 5 张：`BIZ_PRODUCTION_LINE`、`BIZ_WORKSTATION`、`BIZ_PROCESS`、`BIZ_ROUTING`、`BIZ_PRODUCT_ROUTING` | ✅ | 同上；工艺路线带版本字段，按行整体拷 |
| 条码配置 2 张：`BIZ_BARCODE_PRINT_RULE`、`BIZ_BARCODE_TEMPLATE` | ✅（可选） | 打印规则/模板属于配置，拷了省事 |
| 业务流水 2 张：`BIZ_BARCODE`（条码信息）、`BIZ_INVENTORY`（库存） | ❌ | 新租户的库存和条码必须从零开始，拷过去等于凭空多出库存 |

实现要点（照现有 `CopyMenus` / `CopyConfigs` 扩成一个 `CopyBizMasterData`）：

1. **读模板要 `ClearFilter()`**：全局租户过滤器会把 `TenantId='BASEDATA'` 的行挡在当前租户之外，现有 `CopyMenus` 就是这么读的（`TenantInitService.cs:57-60`）；
2. **主键必须重发**：`Id` 是 `decimal` 雪花主键、无自增（`BaseEntity.cs`），不能沿用模板行 Id，用 `YitIdHelper.NextId()` 逐行生成；
3. **改写租户列**：`TenantId = 目标租户`，`CreatedId/UpdatedId = operatorId`；时间列交给 `InsertServerTime`，不要手写；
4. **幂等判重键 = `Code`**：14 张表都带 `index_{table}_BizCode` 唯一索引并覆盖 `(Code, TenantId)`（如 `BizMaterial.cs:10-12`），「模板 Code 在目标租户已存在就跳过」即可重复执行，正好适配「重新启用 / 手动重建」；
5. **放在同一个事务里**（或每表独立提交 + 失败记日志）：审核通过是一个用户动作，半成功会让租户看到半套数据；
6. **记一条日志**：与现有 `LogSaveHelper.LogSysData` 一致，方便排查「为什么这个租户没物料」；
7. **新增表要进 `DBInit` 的 `incrementalEntity` 数组**（`DBInit.cs:45`），否则老库不会建这张表，拷贝逻辑直接报「表不存在」。

### 11.3 拷完之后，「模板变更」不会自动下发到存量租户（必须写清楚）

审核时是**快照拷贝**，不是引用。所以：

- 平台在 BASEDATA 新加一个物料，**已存在的租户不会自动出现**，只有「之后新审核通过的租户」会带上；
- 想补到存量租户，只有三条路：① 平台/租户手动再加一次（现状）；② 给租户管理加「同步模板主数据」按钮（复用同一个 `CopyBizMasterData`，幂等、只补缺、不覆盖租户改过的行）；③ 版本化下发（模板带版本号 + 每租户记录已同步版本，最重）。

**这是要拍板的一件事**：出厂标准改版后，存量租户要不要补、补的时候要不要覆盖租户改过的行。建议先做 ②（只补缺、不覆盖），幂等判重键就是 `Code`，成本最低。

### 11.4 拷完之后模块怎么读（M1 / M3 的分工没变）

数据到位后，模块读的是**本租户的行**；租户上下文自带在令牌里，模块**不需要也不应该**自己传 `tenantId`：

| 来源 | 位置 | 结果 |
| --- | --- | --- |
| 登录会话（JWT） | claim `TokenEnum.TenantId` → `HttpContextHelper.TenantId`（`HttpContextHelper.cs:121`） | 全局过滤器只放行本租户行（外加 `TenantId` 为空/空串的全局行，`BIZ_*` 不使用全局行），见 `ConnInit.cs:59-66` |
| 接口令牌（`bcak_`） | `JwtHandler.cs:391` 用令牌行的 `info.TenantId` 注入同名 claim | 令牌签给哪个租户，就只能读哪个租户 |

请求头 `X-Act-Tenant` 与模块无关：服务端只接受「平台身份 + `BASEDATA`」（`HttpContextHelper.cs:103-114`），模块是租户身份，带了等于没带。

| 方式 | 物理前提 | 能做什么 | 坑 | 成本 |
| --- | --- | --- | --- | --- |
| **M1 同库直读**（首选） | 模块宿主与底座同一个物理库 | 联表、排序、分页、导出、事务内一致读 | 必须保留租户语义，**不能 `ClearFilter()` 绕开**；模块**只读**，不写 `BIZ_MATERIAL` | 0 |
| **M2 同实例跨库直读** | `DBConfig` 加一条底座库连接别名（`ConfigId` 就是别名，`ConnInit.cs:115`） | 只读查询 | 跨连接不能联表；过滤器/AOP 是否作用于子连接需先用 SelfTest 验证 | 小 |
| **M3 只读 HTTP 接口** | 模块有同一会话 token，或本租户 `bcak_` 令牌 | 分页查询、按编码批量取 | 不能参与模块自己的联表/排序；列表页别「先分页再逐行 Get」 | 中 |
| **M4 库级复制 / 视图** | 同实例视图、`postgres_fdw`、逻辑复制 | 报表联表 | 视图无法按当前租户参数化，见 11.6 | 中 |

一句话：**同库直读（M1），独立库调接口（M3）；M2 用于少量同实例查询，M4 只给报表**。

### 11.5 具体到物料的推荐做法

1. **写入口只在底座**：租户在 `/admin/biz/material` 维护，模块**永远不写** `BIZ_MATERIAL`；
2. **模块业务表只存 `MaterialCode`**，再冗余几个显示字段（`MaterialName`、`Spec`、`BaseUnit`），列表/导出不必逐行回查；
3. **选择物料**：调 `POST /api/BizMaterial/List` 分页取一页 + 批量取名称，不要 N+1；
4. **要按物料属性过滤/排序/联表的报表**：M1 或 M4，不要走接口；
5. **模块独有的物料属性**（MES 工艺参数、WMS 包装规格）：放模块自己的 `{模块}_MATERIAL_EXT`，以 `MaterialCode` 关联，**不要往 `BIZ_MATERIAL` 加列**；
6. **租户切换**：租户随 token 走；模块若自己签 token（不推荐），必须保证 `TokenEnum.TenantId` claim 与底座登录时一致。

### 11.6 多租户共享表下，M4 视图/复制的越权坑

14 张 `BIZ_*` 是「一张表 + `TenantId` 列」的多租户共享结构，不是「每租户一个库 / schema」：

- **视图不能按当前登录租户参数化**：`CREATE VIEW v_material AS SELECT * FROM biz_material` 对模块是**全租户可见**的；真要做只能靠会话变量（`current_setting('app.tenant')`）+ 连接池里主动设置，属于额外工程；
- **逻辑复制 / FDW 同理**：同步的是整张表，所有租户的行都会过去，模块侧漏一个 `tenantid` 条件就串租户。

所以 M4 只适合「模块只服务单租户」或「报表库本身就允许全租户」；否则走 M3，过滤在服务端强制。

### 11.7 平台侧「物料」页签的定位（合法，不是 bug）

平台「基础数据 → 物料」（`/admin/plat/basedata/material`）复用同一个 `BizMasterDataPage`，进入时 `Api.ActTenantId = "BASEDATA"`（`BizMasterDataPage.razor:53`），写出的行落在模板租户名下 —— 这正是**模板维护**，语义正确。需要注意的只有两条：

- 它**只影响之后新建/重建的租户**（快照拷贝，见 11.3），不会自动改写存量租户；
- 模板租户 `BASEDATA` 由 `EnsureTemplateTenant` 保证存在（新库在 `DBInit.cs:285` 建，老库升级时从默认租户拷一份，见 `TenantInitService.cs:95-119`），不要手工删它。

### 11.8 结论

- **权威分两层**：模板 = `BASEDATA`（平台维护，出厂值）；租户 = 自己的 `TenantId` 行（租户维护，模块读取）；**不使用全局行**；
- **现状缺的是「拷」这一步**：`TenantInitService.Initialize` 没有拷 `BIZ_*`，所以租户空表、模块只能查到空 —— 读法再改也没用；
- **补法**：在 `Initialize` 里加 `CopyBizMasterData`（12 张，不拷条码信息 / 库存），审核通过与手动重建两条入口自动生效，`Code` 判重保证幂等，`YitIdHelper.NextId()` 重发主键；
- **模块侧**：同库直读（M1）、独立库调接口（M3），只存编码 + 冗余字段 + 可选快照，绝不写库；
- **还要拍板的**：① 模板改版后要不要给存量租户「同步模板」（建议只补缺、不覆盖）；② 打印规则 / 模板这两张配置表要不要一起拷。


## 12. 专题：WMS（独立前端 + 独立后端）怎么接入

### 12.0 一句话结论

界面侧**今天就能接、零改底座**：`SYS_APP`（外部应用）+ `SYS_MENU.AppCode` + `/admin/extapp/{code}` 承载页 + 60 秒一次性票据。
数据侧**已定：WMS 用自己独立的数据库**（不是 BaseCore 库，也不在其中建 `WMS_*` 表）。

这个决定会连带出三条硬约束，后面 12.2 讲怎么落：

1. **凡是要读底座表的底座能力，一律走 HTTP**（流水号、字典、物料/仓库/储位、文件）。跨库 JOIN 不存在。
2. **鉴权必须共享同一个 Redis**（`LoginDb`）：`JwtHandler` 的会话与权限码全部来自 Redis，不查库——这是独立库方案**最大的红利**（不用把 `SYS_USER/SYS_MENU` 搬过去），但也是**唯一的硬依赖**。
3. **不能跨库事务**：单据过账 + 取号要拆成「先取号（失败即作废，允许跳号）→ 再本地事务过账」。

### 12.1 接入面分解

| 面 | 谁提供 | 现状 |
| --- | --- | --- |
| 界面外壳（左侧菜单、页签、登录态） | 底座 `/admin` | 现成：菜单配 `AppCode` 即走 iframe 承载页 |
| 身份（登录、Token、租户、权限码） | 底座 | 现成：票据兑换出的是**当前会话 Token** |
| 主数据（物料/仓库/储位/供应商/客户） | 底座（租户副本） | 数据在租户库，模块直接读或走接口 |
| 业务数据（收货单、库存流水、库存余额） | WMS 自己 | WMS 独占写，底座不碰 |
| 单据编号 | 底座流水号服务 | 现成：`POST /api/SysNumberRule/Generate` |
| 字典（单据状态、库位类型…） | 底座 `SYS_PARAM*` | 现成：`POST /api/UiDict/Items` |
| 附件 | 底座文件服务 | 现成：`SYS_FILE`，按租户隔离 |

### 12.1.1 界面的落地步骤（全部是界面配置，不改代码）

1. **平台 → 应用配置** 新增应用 `wms`：`AppType=External`，`Url=https://wms.example.com`。
   `SysAppService`（`BaseCore.Base/BaseCore.Base.Domain/SysAppService.cs:93-101`）强制外部应用必须是 http(s) **绝对地址**；编码小写、≤20、匹配 `^[a-z0-9][a-z0-9_\-]*$`，被菜单引用的应用**不许改编码/删除**。
2. **菜单管理** 在目标分组下建页签：`AppCode=wms`、`Path=/receipt/list`、`OpenMode=页签打开`。
   `ExtApp.razor:182` 的 `Compose` 只接受以 `/` 开头、非 `//`、不含 `..`、无协议头的相对 Path，拼完还会用 `Uri` 复核最终 origin 必须等于应用 origin（防跳站）。
3. `OpenMode` 选 `NewWindow` 时走整页跳转，不进 iframe（`SysMenuOpenModeEnum`，字典 `MENU_OPEN_MODE`）。
4. 给角色授权该菜单 → 菜单可见（权限码仍是 `wms_receipt:list` 这套约定）。
5. WMS 前端按 `BaseCore.Admin/wwwroot/extapp-integration.html` 实现三条消息：`bc-extapp-ready` → 收 `bc-extapp-ticket` → `POST /api/ExtAppTicket/Exchange`。
6. WMS 后端**不需要**实现任何底座回调，只需接受 `Authorization: Bearer <token>`。

### 12.1.2 票据与 Token 的真实语义（三条必须知道）

- **60 秒、一次性**：`ExtAppTicketService.TicketTtlSeconds = 60`，`ConsumeAsync` 用 Lua `GET+DEL` 原子取用，并发只有一个能换到。
- **兑换出来的就是当前用户的会话 Token**（不是新会话）：同一用户 + 同一 `DeviceType` 在 Redis 只有一份 `LoginCache:{tenantId}:{userId}:{deviceType}`。
  → 这既是优点（无需二次登录、权限实时跟随），也是约束（**不能对票据做“只读降权”**；用户被踢，WMS 立刻 401）。
- **来源校验**：`Exchange`（`ExtAppTicketController.cs`，`[AllowAnonymous]`）校验请求 `Origin`（无则回退 `Referer`）必须等于票据里的 `TargetOrigin`，否则抛「票据与请求来源不匹配」。
  → `SYS_APP.Url` 的 origin 必须与 WMS 实际部署 origin 一致，反代改了 host 就要同步改配置。

### 12.1.3 WMS 后端的鉴权两条路

**路 A（推荐）：引用底座程序集，复用 `JwtHandler`**

- 不调 `AddCustomInit`，只按 §12.2.1 的清单注册 `AddJwt<JwtHandler>` 与 `DBAopInit` 等，`Plat*` 隔离、权限码校验、登录缓存续期、在线活跃都会生效。
- 权限码由 `JwtHandler.BuildPermissionCode`（`BaseCore.Core/Middle/JwtHandler.cs:571`）从控制器名蛇形推导：`WmsReceiptController` → `wms_receipt` + `:list|add|upd|del`。
- **但只有这四个动作被自动校验**（映射是精确匹配，`:578-585`）。过账/冲销/盘点确认这类自定义动词，默认等于**接口完全不校验**；`CustomActionPermissions` 是 `private static`，子类改不了 → 用 §12.9 第 10 条那三种办法之一。
- 代价：会连坐 `BaseServiceT` / `SysOnlineService` 对底座表的假设（§12.2.3 已列），WMS 侧要用自有服务层避免。

**路 B：只解析 JWT，自己实现授权**

- 需要同站点 `jwt.json`（HS256，`ValidIssuer/ValidAudience = FTApp`，`BaseCore.Core/jwt.json`）才能验签；换 RS256 才能真正“只给公钥”。
- 权限码、租户过滤、在线/单点、续期全部要自己写一遍——**不建议**，除非 WMS 必须用别的语言栈（那就只剩「网关内省 / 共享 Redis」两条，见 §6.5）。

### 12.2 数据侧：已定独立库（连带必做的三件事）

**结论**：WMS 建自己的 PostgreSQL（库名如 `wms`），只放 `WMS_*` 表 + 必要的编码镜像；**不建** `SYS_*` / `BIZ_*`，也不与底座同库。

| 备选（留档，不采用） | 为什么更适合小规模 | 为什么不选 |
| --- | --- | --- |
| 同库不同前缀 `WMS_*` | 可直接联表物料、白拿租户过滤/审计人回填/垃圾站 | 库的生命周期与底座绑死：底座升级建表、备份、扩容都要一起动 |
| 只引用基类（不引用管道） | 最彻底解耦 | 鉴权要重写一遍，连 Redis 会话也得自己实现 |

独立库的代价是**三处“看着能用、其实会炸”的底座能力**（12.2.3），以及一个必须共享的外部依赖（12.2.2 的 Redis）。

#### 12.2.1 后端装配配方：不要直接调 `AddCustomInit`

底座的两个 `AddCustomInit` 都是“全有”形态，独立库宿主直接用会带来两个副作用：

- `builder.AddCustomInit()` → `AddPackageAssembliesToScan` 把 16 个底座程序集塞进 Furion 扫描清单（`WebApplicationBuilderExtensions.cs:78-100`），**63 个底座控制器会一起被注册**（`/api/BizMaterial/List` 之类路由也在 WMS 宿主里出现，且会去查 WMS 库、报错）。
- `app.AddCustomInit()` → `DBInit.InitDBTable()` **无条件**在 WMS 库里建 `SYS_*` / `BIZ_*` 全套表（§2 已拆解）。

所以 WMS 宿主**自己抄一份精简管道**（照 `WebApplicationExtensions.cs:33-51` 去掉 `:49`）：

| 步骤 | 必须？ | 说明 |
| --- | --- | --- |
| `builder.Services.AddRedis()` | ✅ | 单例 `IConnectionMultiplexer`，**连接串必须与底座同一个，且 `LoginDb` 一致** |
| `builder.AddJwt<JwtHandler>(enableGlobalAuthorize: true)` + `OnChallenge/OnForbidden` | ✅ | 直接复用底座 `JwtHandler`；不复制它的代码 |
| `DBAopInit()` | ✅ | 注册 `ISqlSugarClient`（`LoginCacheService` 的构造依赖 `SysOnlineService` → `BaseServiceT` → SqlSugar，缺了启动就崩） |
| `AddControllers()` + `UseRouting/UseAuthentication/UseAuthorization` | ✅ | 顺序不能改（`UseRouting` 必须早于认证） |
| `AddPackageAssembliesToScan` / 三个过滤器 / `AddUnifyResult` / 限流 | ⭕ 可选 | 要与底座一致的响应结构就带上，否则可省 |
| `app.AddCustomInit()` 里的 `DBInit.InitDBTable()` | ❌ 禁止 | 这就是会往 WMS 库建表的那一行 |
| `MapBaseCoreAdmin()` / `AddBaseCoreAdmin()` | ❌ | WMS 没有 Razor 后台界面 |

`appsettings.json` 里 **`DBConfig` 必须配一条**（指向 WMS 库）：`ConnInit.GetConnConfigs()` 直接 `DBConfigHelper.DBConfig.Count`，缺配置是 `NullReferenceException`（`ConnInit.cs:104-108`），宿主启动即崩。

#### 12.2.2 红利：鉴权完全是 Redis 的，独立库不受影响

`JwtHandler.PipelineAsync` 的顺序是：验签 → `LoginCacheService.GetLoginCacheAsync<LoginCacheDto>()`（**纯 Redis HGET**，`LoginCacheService.cs:163-177`）→ 比对 `cacheData.Token` → 权限码比对（`cacheData.PermissionCodes`）。
整条链路**不查 `SYS_USER`/`SYS_MENU`**，所以：

- WMS 不需要在自己的库里建用户表、菜单表；
- 底座改权限后，WMS 的生效时机与底座界面完全一致（同一个 Redis 快照）；
- 用户被踢/单点下线，WMS 立刻 401。

代价是**部署硬约束**：WMS 与底座必须能访问同一个 Redis（同 `ConnectionString` + 同 `LoginDb`），否则每个请求都 401「授权已失效，请重新登录」。多环境/多区域部署时，Redis 是这条链路上不能分区的部分。

#### 12.2.3 独立库下会“静默出错”或直接 500 的三处

| 位置 | 条件 | 独立库下的表现 | 处置 |
| --- | --- | --- | --- |
| `BaseServiceT.GetPageListAsync` → `FillAuditNamesAsync`（`BaseServiceT.cs:620`、`:633-677`） | 出参有 `CreatedId/UpdatedId` | `DbNow.Queryable<SysUser>()` 查不到表 → **异常无 try/catch → 接口 500** | ① WMS 不继承 `BaseServiceT`；或 ② 建一张 `SYS_USER` 镜像表（只 Id/NickName/UserName/UserCode，随用户中心同步）；或 ③ override 该方法 |
| `LoginCacheService.TouchOnlineActivityAsync`（`:66-95`） | 每次已认证请求，60 秒节流一次 | 写 `SYS_ONLINE` 失败 → **被 try/catch 吞掉，只记一条错误日志**（不阻断接口） | 可接受（日志噪音）；想干净就建一张空的 `SYS_ONLINE` 表 |
| `JwtHandler` 的接口令牌分支（`X-Api-Token` / `bcak_` 前缀） | 外部系统用接口令牌调 WMS | 校验要查 `SYS_API_TOKEN`（`TryAuthorizeApiTokenAsync`） | 独立库**不支持接口令牌**；要支持就得把令牌表镜像过来，或改由底座代调 |

另外 `SysImportConfig` / 列设置 / 垃圾站 / 导入导出这些是 `BaseCore.Admin` 与 `UiController` 的能力，WMS 不挂后台界面就用不到，**不要**为它们建表。

#### 12.2.4 两条不能再犯的错

1. **别指望“数据库连接”页让 WMS 连到自己的库**：`SYS_DB_CONNECTION`（`SysDbConnection.cs`）目前只做登记 + 连通性测试（`SysDbConnectionService.TestAsync:226` 只连一次、不建表），运行时连接只认 `appsettings` 的 `DBConfig`（`ConnInit.cs:104-108`）。WMS 的连接串就写在 WMS 自己的配置文件里。
2. **别把 `WMS_*` 实体塞进底座的 `incrementalEntity`**（`DBInit.cs:45`）：那是底座给自己库建表用的清单；WMS 的表由 WMS 自己 CodeFirst 或 SQL 脚本管理。


### 12.3 WMS 表的约定（照抄底座，否则算白接）

- 实体继承 `BizBase`/`BaseModel`，列名与底座一致：`id`（decimal，雪花）、`tenantid`、`isdeleted`、`isEnabled`、`createdid/createdtime`、`updatedid/updatedtime`、`att1-3/num1-3/date1-3`。
  否则：垃圾站（要求 `id/tenantid/isdeleted` 三列）、列设置、导入导出、审计人回填全部不可用。
- 表名 `WMS_*`，业务编码列 `Code`（`varchar(50)`），唯一索引 `index_{table}_Code` 覆盖 `(Code, TenantId)`（与 `BaseCode`/`BizCode` 一致）。
- 主键一律 `YitIdHelper.NextId()`；时间列用 `InsertServerTime/UpdateServerTime`（见 `BaseEntity.cs`）。
- 单据头/行两张表：`WMS_RECEIPT`（头，带 `Status`、`Number`、`BusinessDate`）+ `WMS_RECEIPT_LINE`（行，`HeadId` 外键、`MaterialCode`、`Qty`）。
  状态机放头表（草稿/已提交/已过账/已作废），过账时在**同一事务**里写库存流水与余额。

### 12.4 单据编号：别自己写 Redis 计数器

- `POST /api/SysNumberRule/Generate`，入参 `NumberSequenceReqDto { Code, Count?, Params? }`，出参 `NumberSequenceOutDto`（`BaseCore.Base/BaseCore.Base.Application/Controller/SysNumberRuleController.cs:83-86`）。
- 并发是**排队**而不是拒绝：`[DlsTranLock(key:"NumberDlsApi层:{data.Code}:TTTT{TenantId}", Wait = true, WaitMilliseconds = 100, …)]` 最多等 ≈5 秒，真等不到才回 409「流水号正在生成中」。
- 每种单据一条规则：`WMS_RECEIPT` / `WMS_SHIPMENT` / `WMS_MOVE` / `WMS_COUNT` / `WMS_ADJUST`；规则编码必须**大写**（保存时 `Normalize` 才做大写归一，脚本/种子写库要自己大写）。
- 取号会写 `SYS_NUMBER_LOG`（`SysNumberLogController` 可查），这本身就是审计。

**独立库的事务边界要写死**：取号发生在底座库（HTTP），过账发生在 WMS 库（本地事务），两者**不可能原子**。所以流程固定为：

```
1) 先在界面/接口层点「保存草稿」（不取号）
2) 过账时：调 Generate 取号 → 拿到号码
3) 立刻在自己库的本地事务里：写单据状态 + 库存流水 + 库存余额
4) 3) 失败：把号码记进「作废号」表（或直接丢弃，规则允许跳号），并提示用户重试
```

不要采用「本地事务里再发 HTTP 取号」：那等于长事务里等网络，锁会被拖住。

### 12.5 基础数据：独立库只能走接口 + 本地镜像

已定独立库，所以「同库直读」不成立。推荐组合是 **接口取权威 + 本地镜像表供列表与离线**：

| 做法 | 说明 | 适用 |
| --- | --- | --- |
| **接口 + 内存缓存** | WMS 调底座 `POST /api/BizMaterial/List`（Body = `BizMaterialSearchDto`，分页），带用户 Token（租户由 Token claim 决定），按 Code 缓存 5~10 分钟 | 选择物料时的下拉/检索 |
| **本地镜像表**（推荐补上） | WMS 建 `WMS_MATERIAL_REF`：`Code/Name/Spec/Unit/MaterialType/IsEnabled/Version/SyncedAt`，只在展示与校验时读；权威永远是底座 | 单据行显示物料名、离线打印、防止单据因底座不可用而打不开 |
| 定时全量同步 | 每天/每次登录触发一次全量刷新镜像；增量按 `UpdatedTime` 拉 | 镜像表维护 |
| 变更事件（长期） | 底座物料变更发消息，WMS 订阅刷新 | 有 MQ 之后（§6.7） |

三条纪律：

- **不要**去读 `TenantId='BASEDATA'` 的模板行：那需要平台身份 + `X-Act-Tenant: BASEDATA`（`HttpContextHelper.cs:93-116`），普通租户读到的永远是空集。
- **不要**让 WMS 直连底座库做跨库查询（`dblink`/`postgres_fdw`/视图）：底座表结构演进会无声打断 WMS（§11.6 已列出越权与耦合风险）。
- 物料数据本身要先用 §11.2 的 `CopyBizMasterData` 落到租户库，否则接口返回的也是空列表。

### 12.6 库存：与底座 `BIZ_INVENTORY` 的关系要先拍板

底座“条码管理”分组里已经有 `BIZ_INVENTORY`（`BizInventoryController`），定位是**条码查询用的库存快照**；WMS 才是库存的**写方**。三种处置：

| 处置 | 说明 | 代价 |
| --- | --- | --- |
| **（推荐，独立库下唯一干净解）WMS 独占** | WMS 建 `WMS_STOCK` + `WMS_STOCK_TXN`；底座 `BIZ_INVENTORY` 保留为「条码查询用快照」，由 WMS 通过接口回写或直接停用 | 一次数据迁移；口径统一 |
| 共用一张表 | 两边都写 `BIZ_INVENTORY` | 独立库下**不可行**（跨库），只在同库方案里考虑 |
| 双向同步 | 各自写、定时对账 | 最贵，只在已有两套系统时考虑 |

无论哪种：**库存只能有一个写方**，否则盘点永远是错的。独立库方案里写方就是 WMS，底座侧不再提供“改库存”的入口（必要时改为调 WMS 接口）。

### 12.7 附件与打印

- 附件走 `BaseCore.File`（`POST /api/File/Upload` 等，`SYS_FILE` 按租户隔离，详见 §3.5）：收货单照片、签收单都放这里，不要自己建附件表。
- 条码打印规则/模板沿用底座 `BIZ_BARCODE_PRINT_RULE` / `BIZ_BARCODE_TEMPLATE`（§11 会一并拷到租户库）。

### 12.8 部署形态（四个坑，独立库后多一个）

1. **同站点反代最省事**：`/wms/**` → WMS 前端，`/wms/api/**` → WMS 后端；这样 iframe 同源、无 CORS、无混合内容。
2. **跨域必踩**：`Exchange` 校验 `Origin` 必须等于 `SYS_APP.Url` 的 origin；同时 WMS 要允许底座 origin 的 CORS，页面要放行 `frame-ancestors`。
3. **https 外壳 + http 内嵌会被浏览器拦**（`ExtApp.razor` 会在界面顶部直接提示「目标地址是 http，可能被拦截」）。内网部署也请一并上 TLS。
4. **Redis 必须与底座同一个实例、同一个 `LoginDb`**（独立库带来的新增硬依赖）：WMS 与底座之间的会话是 Redis 里的同一份 `LoginCache:*`；网络不能分区、不能各用一套 Redis，否则全部 401。Redis 不可用时 WMS 与底座一起登录失效——这是「即时踢人」换来的代价，写进运维预案。

### 12.9 WMS 接入清单

| # | 动作 | 落点 | 改底座？ |
| --- | --- | --- | --- |
| 1 | 建应用 `wms` | 平台 → 应用配置（`SYS_APP`） | 否 |
| 2 | 建菜单（收货/上架/移库/出库/盘点/库存查询） | 平台 → 菜单管理（`SYS_MENU.AppCode=wms`） | 否 |
| 3 | 授权角色 | 平台 → 角色权限 | 否 |
| 4 | WMS 后端自建精简管道（**不调** `app.AddCustomInit`） | WMS 代码（§12.2.1 清单） | 否 |
| 5 | WMS 的 `DBConfig` 指向自己的库 + 共享底座 Redis | WMS `appsettings.json` | 否 |
| 6 | 建 `WMS_*` 表（CodeFirst 或脚本，**不进** `incrementalEntity`） | WMS 库 | 否 |
| 7 | 基础数据：接口 + `WMS_MATERIAL_REF` 镜像 | WMS 代码 + 底座物料接口 | 否 |
| 8 | 建单据编号规则 | 平台/租户 → 流水号规则 | 否 |
| 9 | 基础数据先落到租户库 | 需 §11.2 的 `CopyBizMasterData` | **是**（未实现则租户物料为空） |
| 10 | 自定义动作权限（过账/冲销/盘点确认） | `JwtHandler.CustomActionPermissions` | **是**（复制 `JwtHandler` 时只在 WMS 侧自己的副本里加不了——见下方说明） |

> 第 10 条要特别说明：`CustomActionPermissions` 与 `BuildPermissionCode` 都是 `JwtHandler` 里的 **`private static`** 成员（`JwtHandler.cs:487`、`:571`），**子类继承不出去**，所以独立宿主要么改底座源码，要么绕开。按代价排序：
> ① **零改动**：把业务动词收敛成约定名——过账动作叫 `Upd`、发运确认叫 `Add`，具体操作类型放进请求体（`{ operate: "Posting" }`）。映射表（`:578-585`）是**精确匹配** `Upd/Add/List/Dels` 这些名字，所以换个名字不起作用，必须用这几个动词本身。
> ② **改底座一行**：在 `CustomActionPermissions` 里加 `["WmsReceipt.Posting"] = ["wms_receipt:upd"]`（这是同库方案/底座自己的模块该走的路）。
> ③ **自己实现授权**：WMS 写自己的授权处理器（不推荐，权限码规则要与底座完全一致才不越权）。

---

## 13. 专题：个人医案（药物 / 患者 / 病例 / 处方）怎么接入

### 13.0 与该系统其它模块的异同

- **相同**：界面外壳、登录态、菜单、票据、文件、流水号、字典、以及 **§12.2 的独立库 + 精简管道配方**，医案完全照抄。
- **不同**：数据敏感度高（健康信息），所以要在此基础上再加两条：字段级加密（证件号/手机号）与访问留痕（13.4）。医案库比 WMS 库更“孤岛”，不建任何底座表的镜像，连 `SYS_USER` 镜像都建议**不建**（改为出参不带审计人昵称）。

### 13.1 实体划分建议（新表，非现状）

| 表 | 定位 | 关键列（建议） |
| --- | --- | --- |
| `EMR_PATIENT` | 患者档案 | `Code`（患者编号）、`Name`、`Gender`、`BirthDate`、`IdNo`（密文）、`Phone`（密文）、`Address`、`PatientUserId`（可空，患者若也能登录时关联 `SYS_USER`） |
| `EMR_VISIT` | 就诊/病例 | `Code`、`PatientId`、`DoctorId`（= `SYS_USER.Id`）、`VisitTime`、`ChiefComplaint`、`Diagnosis`、`Note` |
| `EMR_PRESCRIPTION` | 处方头 | `Code`、`VisitId`、`PatientId`、`DoctorId`、`Status`（草稿/已开/已发药/作废）、`TotalQty` |
| `EMR_PRESCRIPTION_ITEM` | 处方明细 | `HeadId`、`DrugCode`、`Dose`、`Frequency`、`Days`、`Usage` |
| `BIZ_DRUG`（见 13.2） | 药物主数据 | `Code`、`Name`、`Spec`、`Unit`、`DosageForm`、`Manufacturer`、`ApprovalNo`、`IsRx` |

约定同 §12.3：继承 `BizBase`、`id` 雪花、`tenantid`、`isdeleted`、`Code + TenantId` 唯一索引。
患者 ≠ 登录用户：不要往 `SYS_USER` 里塞患者，也不要给患者发后台账号（除非产品确实要让患者登录）。

### 13.2 药物放哪（本专题唯一的架构决策）

| 选项 | 位置 | 优点 | 缺点 |
| --- | --- | --- | --- |
| **A（推荐）** | 底座 `BIZ_DRUG`，作为第 15 张主数据 | 跨模块共用（医案/药房/库存）；菜单、导入导出、审核、模板下发（§11）全部白送 | 需要动底座（新表 + `incrementalEntity` + 菜单种子 + 模板拷贝清单） |
| B | 医案库自有 `EMR_DRUG` | 不动底座 | 其他模块要用时得再拷一遍；字典/编码规则两套 |

推荐 A 的理由：药物是**行业通用主数据**，不是医案私产；它的字段（规格、剂型、批准文号）与“物料”高度重合但语义不同，所以应**新建 `BIZ_DRUG` 而不是复用 `BIZ_MATERIAL`**。落地动作就是把 §11.2 的 `CopyBizMasterData` 清单从 12 张扩到 13 张。

### 13.3 权限：最小必要 + 行级隔离

- 功能权限：`emr_patient:list|add|upd|del`、`emr_visit:*`、`emr_prescription:*`（由控制器名蛇形推导，`JwtHandler.cs:571`）。
- **自定义动作必须登记**：开方、作废、发药、打印、导出，全部要进 `JwtHandler.CustomActionPermissions`（`JwtHandler.cs:487`），否则不校验（这是本仓库最容易被漏的一条，§9 风险表已列）。
- 行级隔离：患者档案建议“本人医生 + 科室共享”两种可见性。可用底座数据权限（`ApplyDataScope`，`BaseServiceT.cs:608-623`），也可在医案库按 `DoctorId` 自行过滤——**独立库时底座的数据权限帮不上忙**，要自己实现并在文档里写明。

### 13.4 敏感数据保护（落地清单）

1. **证件号/手机号加密**：照 `SYS_DB_CONNECTION.ConnectionString` 的做法（AES + `[JsonIgnore]`，见 `SysDbConnection.cs:37-41` 与 `DbConnectionCipher`），界面只显示脱敏值。
2. **病例正文**：字段级加密会摧毁全文检索与导出，建议“库/磁盘加密 + 严格权限 + 审计”，不要把正文做成密文列。
3. **审计**：底座的 `SYS_OPERATION_LOG` / `API_ACCESS_LOG` 只有在引用底座管道（路 A）时才自动记；独立后端要自己补“谁在什么时候看了哪个患者”。
4. **导出**：底座导入导出支持列级脱敏（见 `docs/网格查询行与导出脱敏.md`）；医案导出必须默认脱敏。

### 13.5 编号与字典

- 编号：`EMR_PATIENT`（患者编号）、`EMR_RX`（处方号）走 `POST /api/SysNumberRule/Generate`（同 §12.4）。
- 字典：剂型、给药途径、频次、性别、证件类型 → 用 `SYS_PARAM_TYPE` + `SYS_PARAM` 新增（枚举优先，`EnumDictionarySeeds`；无枚举才 `ExplicitDictionarySeeds`），**不要**在医案库里再建一套字典表。

### 13.6 一次建设、两处受益

| 能力 | WMS 用 | 医案用 | 备注 |
| --- | --- | --- | --- |
| 应用配置 + 菜单 + 票据 | ✅ | ✅ | 纯配置 |
| 文件服务 | ✅ | ✅ | 签收单/检查报告 |
| 流水号 | ✅ 单据号 | ✅ 处方号 | 规则分开 |
| 字典 | ✅ | ✅ | 枚举驱动 |
| 导入导出配置 | ✅ | ✅ | 患者批量导入 |

### 13.7 接入清单

| # | 动作 | 落点 | 改底座？ |
| --- | --- | --- | --- |
| 1 | 建应用 `emr` + 4 个页签（患者/病例/处方/药物） | 应用配置 + 菜单管理 | 否 |
| 2 | 建 `BIZ_DRUG`（选项 A） | 底座实体 + `incrementalEntity` + 菜单种子 + §11.2 拷贝清单 | **是** |
| 3 | 建 `EMR_*` 表 | 医案库（独立库/独立 schema） | 否 |
| 4 | 加密列 + 脱敏展示 | 医案代码 | 否 |
| 5 | 编号规则（患者/处方） | 流水号规则 | 否 |
| 6 | 自定义动作登记 | `JwtHandler.CustomActionPermissions` | **是**（若走底座管道） |
| 7 | 审计留痕 | 底座日志或自有审计表 | 视方案 |

### 13.8 WMS 与个人医案的差异对照

| 维度 | WMS | 个人医案 |
| --- | --- | --- |
| 界面接入 | iframe + 票据 | 同左 |
| 数据隔离 | **独立库（已定）** | 独立库（已定，同配方） |
| 基础数据 | 物料/仓库/储位（接口 + 本地镜像） | 药物（建议进底座主数据，接口 + 镜像） |
| 敏感字段 | 基本没有 | 证件号/手机号/病历正文 |
| 审计要求 | 单据流水即可 | 访问留痕 + 导出脱敏 |
| 自定义动作 | 过账/冲销/盘点确认 | 开方/作废/发药/打印 |
| 底座改动 | §11.2 拷贝清单（若未实现） | §11.2 + `BIZ_DRUG` + 自定义动作登记 |

---

## 附录 A：消费方最小配置模板

### A.1 独立库消费方（WMS / 医案，推荐形态）

```jsonc
{
  // 自己的库（不是 BaseCore 的库）；只是一条连接，ConfigId 用哪个都行，
  // BaseServiceT 取第一个连接，所以「第一条」就应该是业务库。
  "DBConfig": [
    { "Tenant": "WMS", "ConnectionString": "Host=db;Database=wms;Username=..;Password=..", "DbType": "PostgreSQL" }
  ],
  "DefaultCode": "WMS",

  // 必须与底座完全一致，否则每个请求都 401「授权已失效，请重新登录」
  "Redis": { "ConnectionString": "同底座", "LoginDb": 1 },

  // 必须与底座同一份 jwt.json（HS256 + FTApp）；换 RS256 才能只发公钥
  "JWTSettings": { "Algorithm": "HS256", "ValidIssuer": "FTApp", "ValidAudience": "FTApp" },

  "InitDB": false,                                  // 不要开：开了会往自有库建 SYS_*/BIZ_*（同库形态才用）
  "IdGenerator": { "WorkerId": 3 },                 // 多宿主部署时每台不同
  "Security": {
    "UsePermissionCodeCheck": true,                 // 复用 JwtHandler 就保持 true
    "UsePlatApiIsolation": true,
    "UseGlobalTenantFilter": true
  },

  // 以下为建议的新键（第 5 节），当前版本尚不存在
  "Modules": { "Schema": "None", "Seed": "None", "AuditNames": false, "Online": false, "Api": "None", "Ui": false }
}
```

> 独立库宿主**不要**调用 `builder.AddCustomInit()` / `app.AddCustomInit()`：前者会把 63 个底座控制器扫进来，后者会 `DBInit` 建表。按 §12.2.1 的清单自己注册（`AddRedis`、`AddJwt<JwtHandler>`、`DBAopInit`、`AddControllers`、`UseRouting→UseAuthentication→UseAuthorization`）。

### A.2 同库形态（仅留档，本项目不走）

```jsonc
{
  "DBConfig": [{ "Tenant": "MES", "ConnectionString": "Host=...;Database=basecore;...", "DbType": "PostgreSQL" }],
  "InitDB": false,
  "Security": { "PermissionCheckSkipControllers": ["Auth", "PlatAuth", "Captcha"] }
}
```

## 附录 B：引用清单

| 消费方想要 | 今天要引 | 拆包后要引 |
| --- | --- | --- |
| 实体基类 / 统一结果 / 工具类 | `BaseCore`（整包） | `BaseCore.Abstractions` |
| 通用 CRUD + 仓储 | `BaseCore` | `BaseCore.Data` |
| 登录鉴权 | `BaseCore` | `BaseCore.Auth` |
| 文件上传 | `BaseCore` | `BaseCore.File` |
| 后台界面 | `BaseCore` + `BaseCore.Admin` | 同 |
| 完整底座（现宿主） | `BaseCore` + `BaseCore.Admin` | `BaseCore`（元包，内部引用全部） |

---

### 附：本文引用的关键位置索引

| 主题 | 位置 |
| --- | --- |
| 宿主装配 | `BaseCore/BaseCore/Program.cs:18/24/28/51` |
| 管道与无条件建表 | `BaseCore.Core/Ex/WebApplicationExtensions.cs:28/33/38/40/49/51` |
| 装配与程序集扫描 | `BaseCore.Core/Ex/WebApplicationBuilderExtensions.cs:30-39/54-72/78-100/107/271/295` |
| 增量实体与开关边界 | `BaseCore.DBCore/BaseCore.DBCore.Domain/Method/DBInit.cs:45/213/335/341/352/357/360/374/2676` |
| 连接与租户过滤 | `BaseCore.DBCore/BaseCore.DBCore.Domain/Method/ConnInit.cs:31/44-66/96/104-124/130` |
| 配置读取 | `BaseCore.DBCore/BaseCore.DBCore.Domain/Comm/DBConfigHelper.cs:8` |
| 实体发现 | `BaseCore.DBCore/BaseCore.DBCore.Domain/Method/ModelAssemblyLoader.cs:9` |
| 建表扩展 | `BaseCore.DBCore/BaseCore.DBCore.Domain/Ex/SqlSugarExtensions.cs:23-35` |
| 认证 | `BaseCore.Core/Middle/JwtHandler.cs:96/155/164/170/175/181/447/487/571` |
| 会话缓存 | `BaseCore.Core/Service/Cache/LoginCacheService.cs:37-52/58/66-95/163-177/227-248` |
| Redis | `BaseCore.Redis/BaseCore.Redis.Domain/RedisCache/RedisService.cs:112-118` |
| 通用 CRUD | `BaseCore.DBCore/BaseCore.DBCore.Domain/Service/Base/BaseServiceT.cs:52-71/608-623/633-677/689/704` |
| 实体基类 | `BaseCore.DBCore/BaseCore.DBCore.Model/Base/BaseEntity.cs` |
| 配置键 | `BaseCore.Dependencies/Comm/AppSettingsConfigHelper.cs:16/21/38/43/58/78/104/119/125/130-131/137/143/150/160/185` |
| 基础设施 | `BaseCore.Dependencies/Extensions.cs:21-45/100-107/109-126` |
| JWT 密钥 | `BaseCore.Core/jwt.json`（`Algorithm=HS256`、`ExpiredTime=120`、`RfExpiredDay=7`、`ClockSkew=10`） |
| 打包 | `BaseCore/BaseCore.nuspec:26-56/63-87`、`BaseCore.Admin/BaseCore.Admin.nuspec` |
