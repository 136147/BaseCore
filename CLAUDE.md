# CLAUDE.md

本文件为 Claude Code (claude.ai/code) 在此仓库中工作时提供指导。

## 构建与运行命令

```bash
# 还原（Furion/SqlSugar 来自本地迁出仓库的包源，见「框架源码（Furion / SqlSugar）」）
dotnet restore BaseCore.slnx

# 构建整个解决方案（构建不再自动打包，见「打包规范」）
dotnet build BaseCore.slnx

# Release 模式构建
dotnet build BaseCore.slnx -c Release

# 运行主 Web 应用（解决方案里唯一可运行的宿主；需要本地 PostgreSQL:5432 + Redis:6379）
dotnet run --project BaseCore/BaseCore.csproj

# 显式打包 NuGet 包（输出到 nuget/ 目录）
dotnet pack BaseCore.slnx -c Release

# 添加 NuGet 包（集中包管理 — 版本号写在 Directory.Packages.props 中）
dotnet add <项目名>.csproj package <包名>
```

当前解决方案有两个测试入口：

- **`BaseCore.Tests`（xUnit v3 + Microsoft.Testing.Platform）** — 不需要宿主/数据库的契约测试：
  `dotnet test BaseCore.Tests/BaseCore.Tests.csproj`。覆盖 DTO 继承约定、控制器动词（含 Furion 约定兜底 POST）、
  菜单种子节点数、nuspec 不收宿主、`DbScope` 使用面、鉴权链路只读 Redis 等；改这些约定后同步改断言。
  测试工程不要引 `Microsoft.NET.Test.Sdk`（它注入的 `Program.cs` 会与 xUnit v3/MTP 的入口点冲突，报 CS0017）。
- **`BaseCore.SelfTest`（控制台自检）** — 更宽的反射/源码扫描断言：`dotnet run --project BaseCore.SelfTest`，当前 163 项。

需要真实依赖的验证仍是手动的：本地启动 PostgreSQL + Redis 后运行宿主，再用 HTTP 请求验证。

> `dotnet run` 会把环境设为 **Development**；直接运行 `BaseCore/bin/{Debug|Release}/net10.0/BaseCore.exe`
> 则是 **Production**（用户实际部署形态）。两种方式都必须能看到后台界面样式，见「后台界面（`BaseCore.Admin`）与静态 Web 资源」。

## 交付流程（默认：不写自动化测试，发布测试服务由人工确认）

- **需求里没有明确写「要测试 / 要回归」时，不要写、也不要跑自动化测试或 UI 验证脚本**（CDP、verify-*.mjs、探针脚本等）。
  这类需求的交付方式固定为：改代码 → `dotnet build BaseCore.slnx` → 发布到测试服务（`Test/demo`，http://127.0.0.1:5199）并重启 → 由人工确认。
  不要为了“自证”去造测试数据，也不要在没有要求时做多轮回归。
- 只有需求里明确要求测试/回归时，才按「后台界面回归验收」等章节的约定执行，并在结束时清理本轮造出来的测试数据。
- 发布到 `Test/demo` 时**不要整份覆盖 `appsettings.json`**（演示目录有自己的配置），只覆盖程序与 `wwwroot` / `*.staticwebassets.endpoints.json`。
- **测试服务必须隐藏启动，桌面上不能留 CMD 窗口**：统一用 `Test/start-demo.ps1 -Restart`（内部先写 `demo/_start-hidden.cmd`
  做启动与日志重定向，再用 WMI `Win32_Process.Create` + `ShowWindow=0` 创建进程）。不要再用裸 `Start-Process`/`cmd /c` 起宿主：
  一来会弹出可见窗口，二来子进程挂在工具会话下，会话超时被杀时演示服务会被连带杀掉。
  监听地址固定 `http://127.0.0.1:5199;http://localhost:30352`，日志仍落 `demo/host.out.log` / `host.err.log`。

## 架构概览

这是一个基于 **[Furion](https://furion.net)**（一套约定优于配置的国产 ASP.NET Core 框架）和 **[SqlSugar](https://www.donet5.com/Home/Doc)**（国产 ORM）构建的 **.NET 10.0** 模块化应用框架。它产出可再分发的 NuGet 包（版本 `1.0.0.9`），作为多租户 SaaS 应用的基础底座。

### 解决方案结构（分层 + 模块化）

```
BaseCore/                    # 唯一可运行的 Web 宿主 — Program.cs、appsettings.json
BaseCore.Core/               # 横切关注点：JwtHandler（认证 + 接口级授权）、统一结果、
    Ex/                      #   WebApplicationBuilder/WebApplication 扩展方法、JSON/限流
    Filter/                  #   DlsTranLock（Redis 分布式锁 + 事务）等过滤器
    Proxy/                   #   DlsTranProxy（AOP 代理）
BaseCore.Dependencies/       # 共享 SDK：Aspire/OpenTelemetry 默认配置、配置读取助手、
                             #   雪花 ID、日志（LogSaveHelper）、验证码、枚举与常量
BaseCore.DBCore/             # 数据核心：实体、DTO、基础服务都集中在这里
    .Model/                  #   实体类（SysUser/SysRole/SysMenu/SysTenant…），
                             #   含中文子目录「系统架构」「平台管理」「表格配置」
    .ViewModel/              #   实体 DTO、搜索过滤对象、输出类型
    .Domain/                 #   基础服务 Service/Base（系统管理与平台管理面都已迁到 BaseCore.Biz），
                             #   DBInit（CodeFirst 与种子数据）、ConnInit（连接/AOP/查询过滤器）、
                             #   工具类（PasswordHelper、HttpContextHelper、UserContextService）
BaseCore.Base/               # 业务模块外壳：认证与流水号
    .Application/            #   控制器：Auth/PlatAuth/Captcha/ExtAppTicket/Ui*（类库，不是宿主）
    .Domain/                 #   AuthService、PlatAuthService、SysAppService、SysNumberRule/LogService
    .Model/ .ViewModel/      #   目前仅 GlobalUsing（实体与 DTO 以 DBCore 为准）
BaseCore.Biz/                # 业务模块（管理面）：Biz.Domain + Biz.Application，都是类库、不是宿主
    .Domain/                 #   26 个服务：Service/Platform（PlatConfig/PlatMenu/PlatRole/PlatRoleUser/PlatRolePermission）
                             #   + Service/Sys（SysUser/SysTenant/SysRole/SysMenu/SysOrg/SysParam/SysApiToken/SysOnline…）
    .Application/            #   32 个控制器：9 个 Plat*Controller + 23 个 Sys*Controller
                             #   （PlatAuthController 属认证，仍在 BaseCore.Base）
BaseCore.File/               # 文件服务模块：上传/下载/访问地址，存储后端可插拔
                             #   .Domain/Storage 提供方（Local、Minio，可扩展 OSS/OBS）、
                             #   .Domain/Service/FileService、.Application/FileController
                             #   详见 BaseCore.File/readme.md
BaseCore.Redis/              # Redis 服务：RedisService、分布式锁、登录缓存、流水号
BaseCore.Messaging/          # 消息模块（不是宿主）：Biz 模式的两个类库
    .Domain/                 #   MessagingOptions、Outbox（OutboxPublisher/OutboxDispatcher）、
                             #   Inbox（MqInboxGuard）、Consumers（MqDemoConsumer）、MqOutboxService
    .Application/            #   MqOutboxController（/api/MqOutbox/*）+ AddBaseCoreMessaging()
BaseCore.Admin/              # 后台界面（Razor 类库 RCL，不是宿主）：/admin/** 页面、组件、wwwroot 资源
nuget/                       # 打包输出（.nupkg / .snupkg，已加入 .gitignore）
nuget.config                 # 包源：nuget.org + 本地迁出分支源（Furion / SqlSugar，见下节）
```

> **Furion / SqlSugar 源码已不在本仓库**（2026-11 迁出）。它们现在在独立项目
> `F:\136147\Furion.SqlSugar`（GitHub `136147/Furion.SqlSugar`，私有），版本固定 **`10.1.1.1`**，
> 包产物在其 `nupkgs/`。本仓库把其中 **8 个 `.nupkg`（约 2.3MB）直接放在 `nuget-framework/`**，
> 根目录 `nuget.config` 用**相对路径**引用它（`furion-sqlsugar-local`），所以本机与 CI 同源、不依赖 F: 绝对路径。
> 升级框架版本时：新 nupkg 复制进 `nuget-framework/` → 改 `Directory.Packages.props` 版本号 → `dotnet restore`。
> 详见下方「框架源码（Furion / SqlSugar）」章节。

### 模块分层约定

实际现状：数据核心在 `BaseCore.DBCore`——实体在 `.Model`、DTO 在 `.ViewModel`、
基础服务在 `.Domain/Service/Base`（接口与实现同文件；系统管理与平台管理面的服务已整体迁到
`BaseCore.Biz.Domain`）；`BaseCore.Base` 只保留认证与流水号相关服务
（`AuthService`/`PlatAuthService`/`SysAppService`/`SysNumberRule*`/日志），其
`.Model`/`.ViewModel` 目前只有 `GlobalUsing.cs`；系统管理面（21 个 `Sys*Service` + 23 个 `Sys*Controller`）
与平台管理面（`PlatConfig/PlatMenu/PlatRole/PlatRoleUser/PlatRolePermission` + 9 个 `Plat*Controller`）
都在 `BaseCore.Biz`；
`BaseCore.File` 是按 4 项目模式完整实现的独立业务模块（文件服务，见下节）。

**新增/搬迁模块项目时，四处装配必须同时改**（漏一处就是「接口全 404 / 服务解析失败」）：
① `BaseCore.Core/Ex/WebApplicationBuilderExtensions.cs` 的 `PackageModuleAssemblies`（Furion 扫描清单）；
② 宿主 `BaseCore/BaseCore.csproj` 的 `ProjectReference`（保证 dll 进输出目录）；
③ `BaseCore/BaseCore.nuspec` 的 `files`（`BaseCore.<模块>*.dll/.xml`，聚合包才会带上）；
④ `BaseCore.slnx`。搬控制器时**类名不要改**——权限码与路由都由类名推导，改名等于改权限码。

新增模块请按同一 4 项目模式补齐，其中 **`.Application` 是类库而不是可运行宿主**
（`Sdk="Microsoft.NET.Sdk"` + `FrameworkReference Microsoft.AspNetCore.App`，
不包含 `Program.cs`；整个解决方案只有 `BaseCore` 一个 Web 宿主）：
- **`.Model`** — 数据库实体 / POCO
- **`.ViewModel`** — DTO、搜索过滤对象、输出类型
- **`.Domain`** — 服务接口 + 实现、领域逻辑、工具类
- **`.Application`** — 控制器（Furion DynamicApiController），引用 `.Domain`

### 核心架构模式

**Furion 框架**：项目深度集成 Furion，使用以下关键特性：
- `AppStartup` — 各模块通过 `DomainStartup : AppStartup` 类注册服务
- `IDynamicApiController` — 控制器实现此标记接口，Furion 自动将其暴露为 REST 端点
- **HTTP 动词自动映射** — 控制器方法名决定 HTTP 动词：`Post*/Add*/Create*/Submit*` → POST，`Get*/Find*/Fetch*/Query*` → GET，`Put*/Update*` → PUT，`Delete*/Remove*` → DELETE，未匹配到任何规则时默认添加 `[HttpPost]`
- `IUnifyResultProvider` — 自定义 `CustomUnifyResultProvider` 将所有 API 响应包装为 `ApiRepData<T>` 格式（`{ code, succeeded, data, message, timestamp }`）
- `AppAuthorizeHandler` — `BaseCore.Core/Middle/` 中的自定义 `JwtHandler` 处理 JWT 验证 + 基于 Redis 的自动刷新

**数据库（SqlSugar）**：
- CodeFirst 通过 `DBInit.InitDBTable()` 实现 — 当 appsettings 中 `InitDB: true` 时自动从实体类创建数据库表
- 多数据库支持（默认 PostgreSQL，也支持 MySQL、SqlServer、Oracle、SQLite 等）
- AOP 钩子在 `ConnInit.DBAopInit()` 中注册 — SQL 日志、错误日志、软删除过滤（`IsDeleted`）
- `BaseServiceT<T>` 和 `BaseModelService<T>` 提供泛型 CRUD 基类
- `SqlSugarUnitOfWork` 实现 `IUnitOfWork` 用于事务管理
- `ModelAssemblyLoader` 动态发现实体程序集

**认证与授权**：
- 基于 Furion `JWTEncryption` 的 JWT 认证 — 参数来自 `BaseCore.Core/jwt.json`（构建时复制到输出目录，启动时由 `AddJwtSettingsFile` 装载；文件缺失会退回 Furion 内置默认值并在控制台告警）
- **默认 RS256 非对称签名**：`jwt.json` 的 `IssuerSigningKey` 填**公钥 PEM**（内联，`\n` 转义），私钥放在部署机的 `secrets/jwt-private.pem`（`IssuerSigningPrivateKeyFile`，**已在 `.gitignore`，不进仓库**），启动时由 `ApplyJwtKeyFiles` 读入并覆盖 `JWTSettings:IssuerSigningPrivateKey`；非对称算法下缺私钥/公钥不是 PEM 会**启动即抛**（不静默退回对称，否则签出的令牌自己验不过）。`/.well-known/jwks.json` 下发公钥（含 `kid`），下游服务按 JWKS 验签。
  - 发布/部署时必须把 `secrets/jwt-private.pem` 拷到程序目录（`Test/demo/secrets/`；JobHost 目录用 `jwt.json` 里的公钥验签，不需要私钥）。
  - 从 HS256 切 RS256 或轮换密钥后，**所有已签发令牌立即失效**（含界面 Cookie 会话），需重新登录。
  - 换密钥：`.\scripts\jwt-keygen.ps1`（默认写 `secrets/`，`-Force` 才覆盖）→ 输出里的单行 JSON 替换 `jwt.json` 的 `IssuerSigningKey`、`Kid` 改新值、旧公钥追加进 `RsaPublicKeys` 过渡 → 旧令牌过期后再删。**BaseCore 与 JobHost 两份 `jwt.json` 都要改**（JobHost 靠它验签），然后重启（`jwt.json` 不热加载）。
  - `RsaPublicKeys` 里的旧公钥按**内容**派生 `kid`（`k-<sha256 前 16 位>`），不能套用当前 `Kid`——否则多把公钥同 `kid`，JWKS 的 `GroupBy(kid)` 会丢掉旧公钥、轮换窗口内旧令牌全挂。
  - JobHost 侧设了 `TryAllIssuerSigningKeys = true`：令牌头没有 `kid`，轮换窗口内必须让所有登记的公钥都参与验签。
- 自定义 `JwtHandler` 处理：OPTIONS 放行、Token 校验、`JWTEncryption.AutoRefreshToken` 无感刷新、Redis 缓存同步、**接口级授权**（平台接口隔离 + 权限码比对）
- 多租户 + 多设备 — 登录缓存 Key = `LoginCache:{TenantId}:{UserId}:{DeviceType}`；缓存 Key、在线表、Token claim 三处必须用同一个 `DeviceType`，`NormalizeDeviceType()` 会把未定义值 `0` 归一为 `Web`
- RefreshToken 带使用次数追踪；超过 `UserTokenRfTime` 后强制重新登录

**安全与授权配置（appsettings `Security` 段）**：

| 键 | 默认 | 作用 |
| --- | --- | --- |
| `UsePermissionCodeCheck` | `true` | 按权限码校验接口，`IsSuperAdmin` 直接放行 |
| `PermissionMode` | `Strict` | 权限码模式：`Lenient`（推导不出码的动作不校验）/ `Shadow`（只记录不拦截）/ `Strict`（fail-closed，回落 `控制器:蛇形动作`）。启动日志会打印当前模式；`BaseCoreRuntime` 每次请求实时读配置，改 `appsettings.json` 后**热生效不用重启**——线上漏扫到第三方动作时临时改 `Shadow` 收一轮日志（`[权限码未登记]`）再切回 |
| `UsePlatApiIsolation` | `true` | `Plat*Controller` 仅允许带 `IsPlatformUser=true` claim 的令牌访问 |
| `PermissionCheckSkipControllers` | `["Auth","PlatAuth"]` | 跳过权限码校验的控制器 |
| `UseGlobalTenantFilter` | `true` | 全局租户过滤器（`ITenantInfo`）；平台身份与后台任务不过滤 |
| `InitDB` | `false` | 启动时 CodeFirst 建表并写入种子数据 |
| `InitDemoAccounts` | `false` | 写入演示账号（见下方「演示账号」） |
| `InitAdminPassword` | 空 | 种子管理员密码；为空则随机生成并写入日志 |
| `KnownProxies` / `KnownNetworks` | 空 | 反向代理信任列表；**为空表示不信任任何代理**，部署在 Nginx 等之后必须配置 |

权限码约定：`snake(控制器名) + ":" + 动作`，动作为 `list`/`add`/`upd`/`del`，例如 `sys_user:list`。

`Strict` 下新增接口必须能落到权限码：动作名以前缀表（`Get/List/Add/Upd/Del…`）推导；**自定义动作名必须登记到 `JwtHandler.CustomActionPermissions`**（或整类/单动作加进 `SelfServiceControllers`/`SelfServiceActions` 作为显式免校验，如 `UiGrid`/`UiDict` 与登录页展示配置）。`BaseCore.SelfTest` 的「接口权限码覆盖率」用例会扫描全部控制器动作，漏登记即失败。

**Redis（`BaseCore.Redis`）**：
- `RedisService` — 全面封装的 Redis 操作类（String、Hash、List、Set、SortedSet、分布式锁、发布订阅、批量、事务）
- 按业务分离数据库：LoginDb=1、CaptchaDb=2、DlsDb=3、SequenceDb=4、UserDb=5
- `LoginCacheService` 继承 `RedisService` — 登录会话管理（含 TTL）
- `DistributedLockService`、`SequenceService`、`UserCacheService` 处理专项操作
- Redis 连接注册为单例 `IConnectionMultiplexer`

**配置管理**：
- 通过 `Directory.Packages.props` 实现集中包管理（所有 NuGet 版本统一声明于此）
- `AppSettingsConfigHelper` — `appsettings.json` 所有配置的类型化访问器（Redis、JWT、ES、Neo4j 等）
- `DBConfigHelper` — 数据库连接字符串数组（支持多租户独立数据库）
- `JWTConfigHelper` — JWT 过期时间/时长设置

**基础设施**：
- Aspire 服务默认配置：健康检查（`/health`、`/alive`）、OpenTelemetry、服务发现、HTTP 弹性策略
- `AspNetCoreRateLimit` + Redis 存储实现 IP 限流
- `Yitter.IdGenerator`（雪花算法）用于分布式 ID 生成
- `Mapster` 用于对象映射（通过 Furion.Extras.ObjectMapper.Mapster 配置）
- `Serilog` 用于结构化日志
- 基于文件的日志（`LogSaveHelper`）— 异步队列写入 `Data/` 目录
- BootstrapBlazor 用于 Blazor UI 组件（在 Directory.Packages.props 中引用）

### 数据字典（`SysParam`）编码约定

字典项是「编码 `Code` / 显示名 `Name` / 值 `Value`」三件套，三者的分工不能混：

- **`Code` 必须是英文标识符 = 枚举成员名**（如 `USER_STATUS` 的 `WaitAudit`、`TENANT_STATUS` 的 `Enabled`、`DATA_SCOPE` 的 `FollowRole`），**不允许数字、不允许中文**。
- **枚举成员名一律用英文**（`PascalCase`），中文文案放进成员的 `[Description("…")]`；`SysTenantEnum`/`SysMenuEnum`/`DataScopeType`/`SysMenuOpenModeEnum`/`SysAppTypeEnum`/`ImportTypeEnum` 已按此约定改完，新增枚举照此办理。
- **`Value` 保留数值**（如 `0`、`4`），因为前端下拉提交的是 `Value`，而业务表里存的是 `int` 枚举列；把 `Value` 改成名称会让反序列化失败。
- **`Name` 是界面文案**，来自枚举成员的 `[Description]`，没有 `Description` 时走 `DBSeedService.LabelFallbacks`。

种子在 `BaseCore.DBCore/BaseCore.DBCore.Domain/Method/DBSeedService.cs`：

- `EnumDictionarySeeds`（`:223`）— 由枚举直接生成字典的（含 `IMPORT_TYPE` ← `ImportTypeEnum`、`DATA_SCOPE` ← `DataScopeType`）。
- `ExplicitDictionarySeeds`（`:270`）— **确实没有枚举**的才写在这里（目前仅 `LOG_ACTION` ← `LogActionEnum` 走 `LabelValuedItems` 生成「编码=英文名、值=中文动作」）。

改字典的正确姿势是**改代码再重启**，不要直接改库：

1. 新增/调整枚举（放 `BaseCore.DBCore/BaseCore.DBCore.Model/Enum/`，**英文成员名 + 中文 `[Description]`**）。
2. 把 `(模块, 模块名, 枚举类型, 字典类型编码, 字典名)` 加进 `EnumDictionarySeeds`，没有枚举才用 `ExplicitDictionarySeeds`。
3. 重启宿主：`DBInit.cs:234-243` 每次启动都会调 `EnsureAllTenantEnumDictionaries`，对**所有租户**（平台 + 模板 + 默认 + `SYS_TENANT` + 已建字典的租户）幂等补齐，并把老的**数字编码或中文编码**就地 `UPDATE` 成英文枚举名（`migratedItems++`，主键与 `Value` 不动），同值的重复行会被硬删。
4. 复核：`select t.code, p.code, p.name, p.value from sys_param p join sys_param_type t on t.id = p.mstid where p.isdeleted = false and p.code !~ '^[A-Za-z][A-Za-z0-9_]*$'` —— **必须为空**（有结果就是还有中文/数字编码没改）；`(tenantid, mstid, lower(code))` 不允许重复。
5. 前端一律用 `dict:TYPECODE` 取字典（`UiDictController` 下发 `label=Name`、`value=Value`），不要在页面里硬编码选项或数字。

### 文件服务（`FileStorage` 段）

`BaseCore.File` 提供统一上传/下载/访问地址能力，存储后端可插拔（`IFileStorageProvider`）：
内置 `Local`（本地磁盘，默认）与 `Minio`（S3 兼容），扩展阿里云 OSS / 华为云 OBS 只需新增
实现类并在 `FileStorageProviderResolver` 登记枚举。接口详见 `BaseCore.File/readme.md`。

```jsonc
"FileStorage": {
  "Provider": "Local",        // Local / Minio
  "MaxSizeMB": 50,
  "AllowedExtensions": [],    // 空 = 不限制
  "UrlExpireSeconds": 3600,   // 预签名有效期（云存储）
  "Local": { "RootPath": "Data/Files", "PublicBaseUrl": "/api/file/stream" },
  "Minio": { "Endpoint": "http://localhost:9000", "AccessKey": "", "SecretKey": "", "Bucket": "basecore", "UseSSL": false }
}
```

- 元数据落在 `SYS_FILE`（CodeFirst 自动建表），按租户隔离；`IsPublic=false` 的文件匿名访问返回 401。
- 上传先落临时文件并流式计算 SHA256，超过 `MaxSizeMB` 立即中断；对象键为 `{bizType}/{yyyy}/{MM}/{dd}/{雪花Id}{扩展名}`。
- 本地存储的 `url` 指向 `/api/file/stream?fileKey=...`；MinIO 走预签名地址（上限 7 天），桶首次写入自动创建且保持私有。

### 消息模块（RabbitMQ / outbox / inbox）

`BaseCore.Messaging` 提供「本地事务 + 可靠投递 + 消费幂等」的最小闭环，传输层只用 [Maomi.MQ](https://docs.whuanle.cn/zh/maomi_mq)，
不引官方 `Maomi.MQ.Transaction`（它绑定 ADO.NET provider 与 `mq_publisher` 表结构，与本仓 `SYS_*` + `TenantId` + CodeFirst 约定不契合）。

- 依赖：`Directory.Packages.props` 里 `Maomi.MQ.RabbitMQ 2.3.0`（**不要引聚合包 `Maomi.MQ`**，它停在 2.1.0，会把 `Maomi.MQ.Core` 拉低）。
- 配置（`appsettings.json` 的 `Messaging` 节，绑定到 `MessagingOptions`）：`Enabled`（默认 false，关掉时完全不注册 RabbitMQ）、
  `AppName`、`WorkId`、`HostName`/`Port`/`UserName`/`Password`/`VirtualHost`、`AutoQueueDeclare`、
  `Dispatcher{IntervalSeconds,BatchSize,MaxRetry,BaseDelaySeconds,MaxDelaySeconds}`、`Demo{SimulateWorkMilliseconds}`。
- 启用：宿主 `Program.cs` 里 `builder.AddBaseCoreMessaging();`（扩展方法挂在 `WebApplicationBuilder` 上，
  不是 `IServiceCollection`）。它做四件事：绑配置、`AddMaomiMQ`（扫 `MqDemoConsumer` 所在程序集的 `[Consumer]`）、
  注册 `IOutboxPublisher`/`MqInboxGuard`/`IMqOutboxService`/`OutboxDispatcher`、登记权限码
  `mq_outbox:list|retry|del|add`（**自定义动作必须登记，否则 fail-open 完全不校验**）。
- 发件箱（`SYS_OUTBOX`）：业务代码调 `IOutboxPublisher.EnqueueAsync(queue, message)`，只写一行 `Status=0` 的记录，
  **与业务写库同一本地事务**（不要在这里直接发 RabbitMQ）。`OutboxDispatcher`（`BackgroundService`）每
  `IntervalSeconds` 扫一批，用「带 `Status=0` 条件的 UPDATE」抢占成 `Status=1` 再投递，成功后 `Status=2`；
  失败按 `BaseDelaySeconds * 2^(n-1)`（上限 `MaxDelaySeconds`）退避，超过 `MaxRetry` 置 `Status=3` 等人工重试。
- 收件箱（`SYS_MQ_INBOX`）：消费者第一步 `MqInboxGuard.TryBeginAsync(consumer, messageId, tenantId)`，
  返回 false 就直接 return（重复消息）；成功后 `CompleteAsync`。唯一索引是 `(tenantid, consumer, messageid)`，
  **`tenantid` 存空串而不是 NULL**（PostgreSQL 唯一索引把 NULL 视为互不相等，留 NULL 幂等会失效）。
- 新写消费者：`[Consumer("queue", Qos = 1, RetryFaildRequeue = true)] class X : IConsumer<T>`，
  实现 `ExecuteAsync` / `FaildAsync` / `FallbackAsync`（返回 `ConsumerState.Ack`），文件里补 `using Maomi.MQ.Attributes;`。
- 新写实体要进两处：`BaseCore.DBCore/.../Method/DBInit.cs` 的 `incrementalEntity` 数组（否则老库不建表），
  以及 `sql/schema/postgresql/` 下对应脚本（目前 `0002_outbox_inbox.sql`）。
- 运维接口 `/api/MqOutbox/*`：`Stats`（各状态计数）、`List`、`Retry`（`Status=3`/卡住的行复位；
  指定 Id 时允许重投已发送行，靠 inbox 唯一索引挡重复）、`EnqueueDemo`、`Purge`（硬删发件箱 + 对应收件箱行，测试清理用）。
- 坑：`ISugarQueryable` 连续 `.Where` 会**叠加**条件（同一变量复用会导致计数恒 0），每个状态要单独起查询；
  `.Select` 投影到 DTO 时 `decimal Id` 偶发丢失，先 `ToListAsync()` 再内存投影更稳；
  `BaseEntity.Id` 是雪花主键且**无自增**，手写 `Insertable` 必须自己赋值 `YitIdHelper.NextId()`。

### 系统日志队列与保留期（`basecore.log` / `basecore.log.dlq`）

操作日志（`SYS_OPERATION_LOG`）与接口访问日志（`API_ACCESS_LOG`）**不再在过滤器里直接 INSERT**：
`OperationLogFilter` / `ApiAccessLogFilter` 只调 `ISystemLogWriter`，默认实现是 `DirectDbLogWriter`（直写），
装配 `AddBaseCoreMessaging()` 时被替换为 `MqLogWriter`（写 `SYS_OUTBOX` → `basecore.log` 队列）。

- 队列名常量在 `BaseCore.Messaging.Domain/Contracts/LogMessage.cs`：`LogQueueNames.Log = "basecore.log"`、
  `DeadLetter = "basecore.log.dlq"`、`DeadLetterExchange = ""`（默认交换机）、`DeadLetterRoutingKey = DeadLetter`。
  **改队列名前先确认没有历史消息**：队列参数（Qos/durable）首次声明即固定。
- 一条队列承载两种日志，信封 `LogMessage { Kind ("op"/"api"), Operation, Access, EnqueuedTime, TraceId }`，
  直接装实体而不是另写 DTO（字段演进不会漂移）；日志 Id 生产端已生成，`X-Op-Log-Id` 响应头不受异步化影响。
- 死信**不用 broker 的 `x-dead-letter-exchange`**：`MqLogConsumer.FallbackAsync` 重试耗尽后显式把
  `LogDeadLetterMessage` 转投到 `basecore.log.dlq`；`MqLogDeadLetterConsumer` 只把整条 JSON 写进
  `Data/logs`（`[死信]` 前缀），**不重试落库**——进死信的前提就是库写不进去。
- 保底链：入队失败 → `DirectDbLogWriter` 直写 → 再失败 → `LogSaveHelper.LogSaveError` 落文件。
  `Messaging:Enabled=false` 时根本不注册 RabbitMQ，日志自动退回直写，不需要改过滤器。
- 保留期：配置码 `sys.logRetention`（`SYS_CONFIG`，`code` 列 varchar(20)，值是天数，默认 **180**，范围 1–3650），
  读侧 `RuntimeSettingHelper.ResolveLogRetentionDays(db, tenantCode)`（本租户行 → `PLATFORM` 行 → 180，30 秒缓存）；
  平台默认行由 `DBSeedService.EnsurePlatformLogRetentionConfig(db)` 幂等补（命中软删行是复活而不是再插，否则撞 23505）。
  清理由 `LogRetentionCleaner`（`BaseCore.Core/Logging/SystemLog/`，配置节 `BaseCore:Logging:Retention`）执行：
  每 `IntervalHours` 一轮、启动先等 `StartupDelaySeconds`，按租户取保留天数后**分批**删（`BatchSize`/`MaxBatchesPerRun`），
  租户清单 = 所有未删 `SYS_TENANT.Code` + `PLATFORM` + 无租户归属行。
- 界面：「租户配置」与「平台配置」各挂一个 `<LogRetentionCard>`，读写 `POST /api/UiLogRetention/Load|Save`；
  输入留空或 0 = 删掉本作用域行（硬删，软删会占住 `(Code,TenantId)` 唯一索引）。`Save` 的权限码在
  `JwtHandler.CustomActionPermissions` 里登记为 `sys_config:upd` / `plat_config:brand`（`Load`/`Save` 不在动词约定里）。

### 定时任务（`SYS_JOB` / `BaseCore.JobHost` / 运维管理）

租户级「接口级调度」：任务只描述「Cron + URL + 方法 + 参数 + 授权」，真正触发在独立的 Quartz 宿主。

- 表：`SYS_JOB`（配置，唯一索引 `(code, tenantid)`）与 `SYS_JOB_LOG`（每次执行一行）；实体在
  `BaseCore.DBCore.Model/系统架构/定时任务/`，DTO 在 `.ViewModel/定时任务/SysJobDto.cs`
  （**`SysJobOutDto : SysJob`、`SysJobLogOutDto : SysJobLog`**，契约测试要求 OutDto 继承同名实体）。
  两张表已进 `DBInit.cs` 的 `incrementalEntity`；DDL 兜底脚本 `sql/schema/postgresql/0003_job.sql`、`0004_job_auth.sql`。
- 字段：`Core`（归属业务核心，纯标注）、`JobGroup`、`Cron`（Quartz 表达式）、
  `BaseUrl`（**服务地址**：完整 `http(s)://主机:端口` 前缀，可带路径；调外部系统时填它，留空 = 用调度服务的
  `JobHost:ApiBaseUrl`）、`Url`（相对路径按「服务地址」拼，服务地址为空才按 `JobHost:ApiBaseUrl`；
  也可直接写绝对地址）、`HttpMethod`（GET/POST/PUT/DELETE 四选一下拉）、`Params`（POST 当 JSON 体、GET 当查询串）、
  `Headers`（JSON 对象）、`TimeoutSeconds`(1–600)、`RetryCount`(0–10)、`AuthType`/`AuthToken`/`AuthHeaderName`、
  `LastRunTime`/`NextRunTime`/`LastStatus`/`LastMessage`/`RunCount`、
  `RuntimeStatus`(0 正常/1 执行中)/`RunningSince`/`RunNowTime`。**地址拼装只在一处**：
  `JobHttpInvoker.ResolveUrl(url, jobBaseUrl)`（绝对地址原样；否则 `jobBaseUrl` → `JobHost:ApiBaseUrl` → 硬编码 5199）。
  两张表的 `BaseUrl` 列是后加的，DDL 脚本 `0006_job_baseurl.sql`，自愈靠
  `DBInit.Schema.cs` 的 `EnsureNullableVarcharColumn(jobRuntimeDb, "sys_job", "baseurl", 300)`。
- **手动触发（「立即执行」）走数据库，不发 HTTP 给调度服务**：后台只 `POST /api/SysJob/Trigger` 把 `RUNNOWTIME`
  写成当前时间；JobHost 的 `ManualTriggerService` 每 `JobHost:ManualPollSeconds`(默认 3 秒) 认领（带
  `WHERE id=? AND runnowtime=<取到的值>` 条件 UPDATE 置空，影响行数 >0 才算认领），所以独立部署、
  `AutoStart` 进程内、多实例三种形态都不会重复执行。日志里的 `TriggerType = Manual`。
- **允许并发**：`HttpJob` 上**没有** `[DisallowConcurrentExecution]`——慢任务不能把后续触发拖成串行；
  并发上限由 `JobHost:MaxConcurrency`（线程池）控制。misfire 用 `WithMisfireHandlingInstructionFireAndProceed()`
  （补跑一次，服务重启/卡顿期间的触发不丢；`CronScheduleBuilder` 上没有 `...FireNow`，写了编译不过）。
- **运行状态**：`JobRunner.RunAsync` 进入前置 `RuntimeStatus=1` + `RunningSince=now`，`finally` 置回 0/null；
  JobHost 启动时 `JobStore.ResetRunningAsync` 把残留的 1 复位（进程被强杀时来不及复位）。列表列「状态」显示
  「正常 / 执行中」，执行中时「立即执行」按钮禁用。
- **执行日志必须能复盘**：`SYS_JOB_LOG` 除 `Url`（配置值，常是相对路径）外还有
  `FullUrl`（`varchar(500)`，真正打出去的完整地址，含 `http(s)://主机:端口` 与查询串）与
  `RequestParams`（`text`，GET 是查询串、其余方法是请求体原文）。这两列**只由调度侧回填**：
  `JobHttpInvoker.BuildRequest(job, out fullUrl, out requestParams)` 在拼地址/取查询串时把实际值带出来，
  经 `JobInvocationResult` → `JobRunner` → `JobReportClient`（POST `UiJobReport/Report`）或直写兜底落库；
  BaseCore 侧配置文件里没有拼好的最终地址，回填配置值没有排查意义。日志里 `Url` 是相对路径时，
  看 `FullUrl` 才知道打到了哪台主机。三个展示位置都要带上这两列：JobHost `/jobs` 的执行日志弹窗、
  后台 `Sys/JobLog.razor`、`Plat/Ops/JobLog.razor`。
- **iframe 里不能用 `window.confirm`/`alert`/`prompt`**：后台承载页 `ExtApp.razor` 的 iframe
  `sandbox` 只给了 `allow-scripts allow-same-origin allow-forms allow-popups allow-downloads`，**没有
  `allow-modals`**，浏览器会静默忽略 `confirm()` 并返回 `false`——表现就是「点删除按钮一点反应都没有」。
  `jobs.html` 里统一用自写的 `bcConfirm(text, okText)`（`#confirmMask`，返回 `Promise<boolean>`，
  调用处写 `await bcConfirm(...)`），它响应「确定 / 取消 / 点遮罩 / Esc」；编辑弹窗仍然只认「× / 取消 /
  保存成功」三条关闭路径，别把它的遮罩点击和 Esc 加回来。
- **新加的列必须自己补**：演示/生产常见 `"InitDB": false`，这时 `DBInit.cs` 的 `CodeFirst.InitTables` 不执行，
  实体后加的列不会自动出现（`runtimestatus` 靠 `EnsureIntColumn`、`runningsince`/`runnowtime` 靠
  `EnsureNullableDateTimeColumns`、`sys_job_log.fullurl` 靠 `EnsureNullableVarcharColumn`、
  `sys_job_log.requestparams` 靠 `EnsureNullableTextColumn` 才能补上，否则一 SELECT 就 42703）。
  加列时同时改：实体、`DBInit.cs` 自愈块、
  `sql/schema/postgresql/` 里新增脚本（**不改历史脚本**，SchemaMigrator 比对 SHA256；本次是 `0007_job_log_request.sql`）、
  JobHost 的 `Data/JobEntities.cs` POCO。
  > `.gitignore` 有一条 `Data/`（运行时日志/上传目录），会连带忽略 `BaseCore.JobHost/Data/` 这个**源码目录**；
  > 已用 `!BaseCore.JobHost/Data/` 开例外。新增其它名为 `Data` 的源码目录时同样要开例外，否则本机编译正常、
  > 干净检出（Linux CI）报 `CS0234/CS0246`。
- 授权：`SysJobAuthType`（0 无 / 1 Bearer / 2 自定义请求头 / 3 Basic）。令牌**不由平台统一发**：租户管理员在
  「系统管理 → 接口令牌」自己签发，范围勾「定时任务 · 全部业务接口」（即 `Scopes` 含 `job:*`），再把明文填进任务配置。
  `SysJobService` 会校验授权组合，列表/详情接口的 `AuthToken` 一律回掩码 `******`，编辑时留空或回掩码 = 沿用库里原值
  （`UpdCheckBeforeAsync` 里回查）。`JobTokenDto`/`PlatJobTokenController`/`/admin/plat/basedata/job-token` **已下线**。
- `job:*` 范围：`SysApiTokenService.JobScope = "job:*"`，`IsPathAllowed` 直接放行；`JwtHandler` 用
  `HasJobScope(info.Scopes)` 跳过平台隔离的双向校验（但 IP 白名单、到期、启用状态、租户隔离照旧）。
  `UiJobReport.*` 的权限码映射只是给登录态人工调试兜底（调度令牌根本不走权限码校验）。
- `BaseCore.JobHost`：**独立可部署的前后端**（`Microsoft.NET.Sdk.Web`，默认 `http://127.0.0.1:5299`），
  直连同一个 PostgreSQL（`JobHost:ConnectionString`），Quartz 直读 `SYS_JOB` 建触发器、执行后直接写
  `SYS_JOB`/`SYS_JOB_LOG`；页面 `/jobs` 支持 `/jobs?token=<JWT>` 与后台承载页（`ExtApp`）票据两种进入方式。
  同一套实现可按 `JobHost:AutoStart=true` 在 BaseCore 进程内启动（`builder.Services.AddBaseCoreJobHost(builder.Configuration)`，
  `Program.cs` 在 `AddBaseCoreMessaging()` 之后），进程内时**不监听端口**。
  配置文件叫 **`jobhost.appsettings.json`**（不能叫 `appsettings.json`：和 BaseCore 发布目录撞 NETSDK1152），
  `JobHost:Enabled=false` 时进程打三行中文提示直接退出。
- **随宿主一起启动（单机部署推荐）**：`dotnet publish BaseCore` 时 csproj 的
  `PublishJobHostIntoJobFolder`（`AfterTargets="Publish"` 调 `MSBuild` 目标）会把 JobHost 发布到
  `<发布目录>\Job\`，所以只需拷贝一个目录；宿主配置 `JobHost:Launch=true` 时
  `JobHostLaunchService`（`BaseCore.JobHost/JobHostLaunchService.cs`，`IHostedService`）会拉起
  `Job\BaseCore.JobHost.exe`（`CreateNoWindow` + 输出重定向到 `Job\host.out.log`/`host.err.log`），
  宿主退出时 `Kill(entireProcessTree: true)` 一并结束。
  **参数覆盖**：拉起时用命令行传 `--JobHost:Enabled=true --JobHost:Urls=<PublicUrl> --JobHost:ApiBaseUrl=…
  --JobHost:Token=… --JobHost:TenantId=… --JobHost:ConnectionString=… --JobHost:DbType=…`，所以
  `Job\jobhost.appsettings.json` 保持默认 `Enabled=false` 也能跑（不必每次发布后手改配置）。**JobHost 的
  `Program.cs` 必须在 AddJsonFile 之后手动 `AddCommandLine(args)`**：配置源后加的生效，漏了会被 json 里的
  `Enabled=false` 盖回去，进程启动即退出。
  `JobHost:AutoStart`（进程内）与 `JobHost:Launch`（拉起子进程）二选一，别同时开。`/`（登录页）用租户编码 + 账号 + 密码代理调
  BaseCore 的 `POST /api/auth/login`（字段 `{ tenantId, account, password, deviceType, timestamp }`），
  验签后写加密 Cookie `bc_jobhost_token`；票据兑换必须由浏览器直连 `POST /api/ExtAppTicket/Exchange`
  （票据绑 `TargetOrigin`，服务端代理没有 `Origin` 会被拒），所以菜单所属应用地址要和 JobHost 站点一致。
  **鉴权中间件只强制 `/api/**`，页面（`/`、`/jobs`、`/login.html` 等）一律放行**：嵌入 iframe 时登录态来自
  前端自证（`location.hash` 的 `#Ticket=` 或父页面 `postMessage({type:'bc-extapp-ticket'})`；子页先发
  `bc-extapp-ready` 再等票据）。页面若也回 401 HTML，iframe 里那段 JS 根本没机会跑，票据永远换不掉——
  表现就是页面上只剩「缺少访问令牌：请先登录，或在页面地址上带 ?token= 参数」。`/api/jobs` 这类接口仍然必须 401，
  `jobs.html` 在嵌入场景下把 401 显示成「正在获取后台登录授权…」，非嵌入才给「前往登录页」链接。
- **JobHost 页面外观直接复用后台样式，不另写一套主题**：`jobs.html` 的 `<head>` 里只有两条跨站
  `<link>`（`{{BASECORE_BASE_URL}}/_content/BootstrapBlazor/css/bootstrap.blazor.bundle.min.css` 与
  `{{BASECORE_BASE_URL}}/_content/BaseCore.Admin/app.css`，跨站样式表不受 CORS 限制，服务端是 200），
  页面自己的 `<style>` 只补 JobHost 特有骨架：`.bc-modal-mask`（app.css 里是「渲染即显示」，这里覆盖成
  `display:none` + `.show{display:flex}`）、`.bc-table-wrap .bc-table` 改 `table-layout:auto` + `min-width:1180px`
  （后台网格是 fixed 布局，列多会挤爆）、`.bc-tag-ok/-bad/-none/-on/-off`（app.css 只有 `.bc-tag` 基类）、
  `#editorMask` 表单控件、`.bc-job-banner`、`.bc-job-toast`。改页面时**只用 `edit`/`write`**：
  这个文件没进 git，用 PowerShell 批量替换一旦漏了 `-Encoding UTF8` 会把中文整份写坏，
  且没有历史可 `checkout`（只能从 `Test\_job_tmp\Pages\jobs.html` 这种已发布副本恢复）。
  嵌在后台（`window.parent !== window`）时 bootstrap 给 `<html>` 打 `data-jobhost-embedded="1"`，
  CSS 用它隐藏「退出登录」以及**整块页头**（`html[data-jobhost-embedded="1"] .bc-page-head{display:none}`）——
  外壳已经有面包屑和页签标题，iframe 里再出现「定时任务 / 租户：xxx 账号：xxx」是重复信息；
  刷新与新增改由查询条右侧的同功能按钮触发（`.bc-embed-only`，只在嵌入时 `display:inline-flex`，
  点击直接转调页头那两颗按钮，逻辑只写一份）。
  **整页定高一屏**：`html,body{height:100%}` + body 改 `display:flex;flex-direction:column;overflow:hidden`，
  `.bc-card` 用 `flex:1 1 auto;min-height:0;padding:0`，查询条/分页 `flex:0 0 auto`，只有 `.bc-table-wrap`
  `flex:1 1 auto;min-height:0;overflow:auto` 滚，`thead th` 吸顶——和后台网格一样是「定高 + 内部滚动」，
  页面本身不出整页滚动条。表格 `min-width:1080px`（14 列），iframe 很窄时允许横向滚动。
  **编辑弹窗只认「×」「取消」和保存成功三条关闭路径**：字段有 17 个，填到一半点遮罩空白或按 Esc 就清空太容易丢内容，
  所以 `#editorMask` 没有遮罩点击关闭、Esc 分支也只处理列设置与日志弹窗（`#editorCloseBtn` 是右上角的 ×）。
  **保存失败提示必须贴在弹窗顶部**：`#editorErr` 是 `.bc-modal-body` 的第一个子元素、`position:sticky;top:0`
  （空内容时不占位），保存失败时同时 `body.scrollTop = 0` + `toast(message, true)`——表单 17 个字段，
  提示写在底部时用户不往下滚根本看不到（编码重复就是这么被漏掉的）。
- 菜单：租户侧挂在「运维管理」（`sys_ops`：定时任务、任务执行日志 `/sys/job-log`、在线用户 `/sys/online`），
  平台侧挂在 `plat_ops`（`/plat/ops/job`、`/plat/ops/job-log`、`/plat/online`，数据库连接也挪到这里）。
  **「定时任务」两个菜单（`sys_job` / `plat_ops_job`）的 `Path` 是 `/jobs`、`AppCode` 是 `jobhost`** ——
  点进去由 `NavMenu.HrefOf` 转成 `/admin/extapp/<code>` 承载页，iframe 打开 JobHost 自带界面；
  内置页面 `/admin/sys/job`、`/admin/plat/ops/job` 仍在（直接输地址可用）。JobHost 应用行由
  `DBInit.EnsureSysAppSeed` 里的 `SeedJobHostApp` 按租户（含 PLATFORM）幂等种进 `SYS_APP`，地址取
  `JobHost:PublicUrl`（默认 `http://127.0.0.1:5299`），改端口时**两边一起改**（应用地址参与票据 `TargetOrigin` 校验）。
  种子在 `DBInit.cs` 的 `InitSysMenu()`/`InitPlatMenu()`：系统 **22 = 4 目录 + 18 页签**、平台 **17 = 3 目录 + 14 页签**；
  老库由 `DBInit.Menus.cs` 的 `EnsureSysOpsMenu` 与 `DBSeedService.EnsurePlatformOpsMenus` 幂等补齐
  （建分组、把 `sys_job` 挪进 `sys_ops`、补两个页签、把 `plat_basedata_db` 改挂 `plat_ops`、清掉已下线的 job-token 页签及授权）。
  改这两处必须同步 `BaseCore.Tests/SeedContractTests.cs`、`BaseCore.SelfTest/Program.cs`（合计 39 个节点）。
- **执行日志也走队列**（`basecore.job.log` / `basecore.job.log.dlq`）：JobHost 不再直写 `SYS_JOB_LOG`，
  而是执行完 `POST {BaseCoreBaseUrl}/api/UiJobReport/Report`（`Data/JobReportClient.cs`，头带
  `X-Api-Token` + `Authorization: Bearer` + `X-Act-Tenant`，令牌取 `JobHost:Token`，租户「系统管理 → 接口令牌」
  签 `job:*`）；BaseCore 侧 `UiJobReportController.Report` 只**直写** `SYS_JOB` 汇总行（界面要立刻看到最近结果），
  明细行交给 `IJobLogWriter`：默认 `DirectDbJobLogWriter`，装配消息模块后换成 `MqJobLogWriter`
  （`SYS_OUTBOX` → `basecore.job.log` → `MqJobLogConsumer` 插 `SYS_JOB_LOG`，死信 `basecore.job.log.dlq`
  由 `MqJobLogDeadLetterConsumer` 整条落 `Data/logs` 的 `[死信]` 行）。**单列一条队列**是因为任务日志按任务维度高频写入，
  独立限流/扩容，单个任务疯跑不会压住 `basecore.log` 的操作日志消费。`JobHost:Token` 为空或 BaseCore 不可达时，
  `JobStore.RecordAsync` 自动回落到「直写 `SYS_JOB` + `INSERT SYS_JOB_LOG`」，单机不配令牌也不会丢日志。
  新增消费者时注意：`JobLogDeadLetterMessage` 的消费者**必须实现 `FaildAsync`**（Maomi 的 `IConsumer<T>` 三个方法都要），
  `ConnInit.GetDbNew()` 在 `namespace BaseCore.DBCore.Method`，Core/Messaging 里要显式 `using`。
- **JobHost 列表要跟后台网格一样**：`GET /api/jobs?keyword=&pageIndex=&pageSize=`（`JobStore.QueryAsync` 返回
  `JobQueryResult{Items,Total,PageIndex,PageSize}`，关键字同时匹配 code/name/url，`pageSize` 夹在 1–200）；
  页面有快捷查询条（编码/名称/请求地址 + 查询/重置）、右下分页（共 N 条、每页 10/20/50/100、上一页/下一页）与
  「列设置」弹窗（勾选显示列，偏好存 localStorage `bc_jobhost_columns`，租户列只在平台身份下出现、操作列固定）。
  改动时不要只改表头：`cellFor(key, job)` 与 `ALL_COLUMNS` 一一对应，`render()` 只按 `effectiveColumns()` 出列。
- **复制任务（操作列的「复制」）**：不是服务端克隆行，而是以源任务为模板打开**新增**弹窗
  （`openEditor(job, true)` → `state.editingId = null`、`state.copyFromId = 源任务 id`），编码自动生成
  `源编码前 15 位 + '-' + 4 位随机`（≤20 字符）、名称加「-副本」，其余字段全量预填，用户改完再保存。
  令牌不能回填明文（列表接口只回 `******`）：复制时令牌框留空，`JobSaveRequest.CopyFromId` 让服务端在
  「新建 + 令牌为空/掩码」时沿用源任务库里的明文；`SaveAsync` 里源任务同样做租户归属校验（`无权复制其它租户的任务！`）。
  编码在租户内唯一（软删行也占索引），撞了就按服务端提示换一个。
- 权限码：租户 `sys_job:list|add|upd|del|setstatus`（`SetStatus` 显式登记）、`sys_job_log:list`；
  平台 `plat_job:list`、`plat_job_log:list`（都只读）。平台查询用 `DbScope.ForPlatform(...)`，不写 `ClearFilter()`。

### 后台界面（`BaseCore.Admin`）与静态 Web 资源

`BaseCore.Admin` 是 **Razor 类库（RCL，不是可运行宿主）**：页面在 `Components/`（`Layout`/`Pages`/`Shared`），
交互逻辑在 `Infrastructure/`（`UiApiClient` 走 HTTP 网关，界面层不直接引用 ORM/Domain），
前端资源在 `wwwroot/`（`app.css`、`grid.js`、`layout.js`、`login.js` 等），统一以 `_content/BaseCore.Admin/**` 引用。
宿主 `BaseCore/Program.cs` 用 `builder.Services.AddBaseCoreAdmin()` + `app.MapBaseCoreAdmin()` 把它挂到 `/admin/**`
（登录页 `/admin/login`，Cookie 认证后进入 `/admin/home`）。

**本地直接运行 build 产物时必须显式启用静态 Web 资源**：`BaseCore/Program.cs` 在 `builder.Build()` 之后有一段
`StaticWebAssetsLoader.UseStaticWebAssets(app.Environment, app.Configuration)`，仅当程序目录存在
`BaseCore.staticwebassets.runtime.json` 且环境不是 `Development` 时执行。**这段代码不能删**：

- 非 Development 环境直接跑 `bin/{Debug|Release}/net10.0/BaseCore.exe` 时，框架不会加载静态 Web 资源清单；
- 于是 `_content/**`（各 Razor 类库的 css/js）与 `_framework/blazor.web.js` 返回 **200 + `Content-Length: 0` + 无 `Content-Type`**；
- 现象就是「前端界面完全没样式（裸 HTML）」+「按钮点了没反应（Blazor 运行时没加载）」，
  启动日志里有 `StaticAssetsInvoker[17] ... Static Web Assets are not enabled` 告警可作证据；
- 不要用 `UseStaticFiles` 兜底、也不要把环境改成 Development 来“修复”——根因是清单未启用，
  资源仍应走 `MapStaticAssets()`（RCL 的 `_content/**` 只有它能正确映射）。

**界面回归验收（改界面、动 wwwroot/App.razor/Program.cs 后必须做）**：

1. `dotnet build BaseCore.slnx` 后启动宿主；`dotnet run`（Development）与直接跑 `BaseCore.exe`（Production）都要过一遍。
2. 静态资源必须 **200 且非 0 字节、MIME 正确**，参考体积：
   `/_content/BaseCore.Admin/app.css`（≈68KB, `text/css`）、
   `/_content/BootstrapBlazor/css/bootstrap.blazor.bundle.min.css`（≈567KB, `text/css`）、
   `/_content/BootstrapBlazor.FontAwesome/css/font-awesome.min.css`（≈76KB, `text/css`）、
   `/_framework/blazor.web.js`（≈200KB, `text/javascript`）。
3. 目视检查 `/admin/login` 与登录后的 `/admin/home`：登录页有渐变背景 + 白卡片 + 蓝色「登录」按钮；
   后台有深色侧边栏、顶部品牌/账号区、标签栏与内容卡片。无头浏览器可留证据：
   `msedge --headless=new --screenshot=login.png --window-size=1440,900 http://127.0.0.1:5199/admin/login`。
4. 新增 css/js 必须放 `wwwroot/`，并在 `App.razor` 里按现有顺序登记（依赖 Blazor 初始化的脚本要放在
   `_framework/blazor.web.js` 之后，`prerender: true` 的 SSR 阶段不需要它们）。

**会话与续登约定（`DeviceSessionResolver` + `/admin` 区域守卫）**：

- 后台登录态是两层：浏览器里加密的 Cookie（claim 含 `SessionId`）+ Redis 里的 `UiSession:{sid}`，**两层都必须有效**。
  只看 Cookie 会让「服务端会话已过期」的页面照样渲染出主框架，随后第一个接口 401 → 弹「登录状态已失效」。
- 守卫（`BaseCoreAdminExtensions.cs` 的 `App.Use(...)`）里，未认证的页面请求会先按设备 Cookie 尝试续登；
  续登成功必须做两件事：`SignInAsync` **重签 Cookie**，并把返回的 `ClaimsPrincipal` **赋给 `ctx.User`**。
  - 只重定向、不重签 → 「登录页显示当前设备已登录 → 点继续进入 → 被守卫弹回登录页」的死循环；
  - 只 SignIn、不赋 `ctx.User` → 本次预渲染仍按未认证执行（读不到会话 ID），同样会弹「登录状态已失效」。
- 已认证但 `UiSessionStore.ExistsAsync(sid) == false`（空闲过期 / 被踢 / Redis 重建）：先尝试换签（同设备换过账号很常见），
  失败才清 Cookie 回登录页——不要让它渲染出主框架。
- 登录端点与续登共用 `SignInSessionAsync` 组装 claim，不要在两处各写一份（少一个 claim 会让区域/权限判断走错分支）。
- 回归检查：① 正常登录进 `/admin/home`；② 删掉 Redis 里的会话后刷新后台页 → 回登录页且**不弹窗**；
  ③ 设备会话在线、Cookie 已死 → 打开登录页能自动进后台（或点「继续进入」能进）；④ `/admin/login?switch=1` 必须显示表单；
  ⑤ 退出登录后能再次登录。

**行内弹窗与操作列约定（`EntityCrud` 的 `RowActions` / `wwwroot/grid.js` / `app.css`）**：

- 网格「操作」列宽度**按实际按钮算**：`grid.js` 的 `measureActionsWidth()` 量表头 + 前 8 行按钮外框，
  clamp 到 96~520px，再经 `normalizeWidths(table, target)` 写成百分比。别把宽度写死回 190，
  也别在 `init` 末尾再调一次无参 `normalizeWidths()` —— 那会把操作列当普通列摊平，宽度重新与按钮数量脱钩。
- 从操作列按钮弹出的弹窗（`TenantStatusActions` 的禁用/驳回/有效期）**渲染在 `td.bc-col-actions` 内部**，
  该单元格是 `position:sticky; z-index:2` 的层叠上下文：`position:fixed` 的遮罩会被困在这一层，
  表头 `th`（`z-index:5`）和其它 sticky 单元格画到遮罩上面，观感就是「遮罩只盖住半张表、表头和按钮亮着」。
  `app.css` 用 `td.bc-col-actions:has(> .bc-modal-mask) { z-index: 2000 }` 抬层，`grid.js` 的
  `watchInlineModals()` 用 `MutationObserver` 切 `.bc-cell-modal` 给老内核兜底 —— 新增行内弹窗沿用这套，不要另写遮罩。
- 一行里放 textarea、或输入框下面还挂说明文字时，行要用 `.bc-form-row-top`（顶端对齐）：
  默认 `align-items:center` 会让标签飘在行高中间，与输入框第一行差大半个行高。

**查询控件的框内清除按钮（`Components/Shared/ClearableField.razor` + `app.css` 的 `.bc-clearable*`）**：

- 表头查询行与网格上方快捷查询条的控件**统一套 `<ClearableField>`**：× 绝对定位画在输入框内部右端
  （`.bc-clearable > .form-control { padding-right: 1.35rem }` 给它让位），不再另起一格。
  老做法 `.bc-filter-wrap` + 框外 `.bc-filter-clear`（× 自己占一列宽，列一窄输入框就被挤成一小截）已删除；
  旧类名/属性保留：× 上仍挂 `data-column-filter-clear="字段名"`（`Test/verify-grid-columns-ui.mjs` 依赖），
  `ButtonClass="bc-filter-clear"` 也还在。
- `HasValue` 为 false 时 × **真的挂 `disabled`**（再叠 `.bc-clearable-x:disabled` 的透明 + `pointer-events:none`），
  不只靠透明度：回归脚本按 `clear.disabled` 断言「有没有条件」，键盘 Tab 也不该落上去。
  不用 `@if` 条件渲染，否则打字/清空时控件宽度会跳。
- `HasValue` 的取值要看**条件存在哪个字典**：表头下拉的值走 `SetColumnFilterAsync` → `_columnFilters`，
  所以那边用 `HasColumnFilter(name)`（一并看 `_columnFilters` / `_columnFilterTo` / `_enumFilters`）；
  快捷查询条的下拉走 `OnEnumFilterChangedAsync` → `_enumFilters`，用它自己的 `FilterValueOf(name)`。
  曾经表头下拉误用 `FilterValueOf`，选完值 × 不出现（两处同名字段还会互相“借”状态，看着像通过）。
- 下拉框**切掉原生箭头自绘一个**（`.bc-clearable-select > select.form-control { appearance:none; background-image: url("data:image/svg+xml,…") }`）：
  原生箭头各浏览器位置不一（无头 Edge 干脆不画），× 就摆不准；自绘后箭头固定在 `right: .42rem`，× 在它左边。
- 日期框把原生日历指示器**铺满整框并透明**（`::-webkit-calendar-picker-indicator { position:absolute; inset:0; opacity:0 }`），
  点框内任意位置都能开日历，×（`z-index:2`）盖在上面只负责清空 —— 点击实测能弹原生日历面板；
  注意原生弹层**只出现在整页截图里**，`Page.captureScreenshot` 带 `clip` 时截不到，别据此判定「点不开」。

**弹窗动效（淡入淡出）**：

- 淡入是纯 CSS：`.bc-modal-mask` 跑 `bc-mask-in`（0.16s 透明度），`.bc-modal` 跑 `bc-panel-in`
  （0.2s，上浮 8px + 轻微缩放）。新增弹窗只要挂 `.bc-modal-mask` / `.bc-modal` 这两个类就自动有动效，
  **不要**再写 `transition`／`animation` 覆盖它，也别把时长调大到 300ms 以上（网格里开关很频繁）。
- 淡出靠 `wwwroot/layout.js` 的 `window.bcModalFx`：Blazor 关弹窗是直接把节点从 DOM 摘掉的，CSS 没有
  「还在、但要不透明度降为 0」的阶段，所以用 `MutationObserver` 在被移除的那一刻克隆一份挂到 `body`
  上跑 `bc-mask-out` / `bc-panel-out`，动画结束（≈0.23s）自动删除。克隆体是 `pointer-events:none` 的
  纯装饰，不在 Blazor 节点树里，组件状态不受影响；挂 `body` 而不是原位置，才能盖住整个视口。
- 全站弹窗共用 `body > .bc-modal-ghost` 这一套，**不要**给单个弹窗加「正在关闭」状态去手写退场——
  十几处关闭路径各写一遍，容易漏。系统开了「减少动态效果」（`prefers-reduced-motion`）时动画自动关闭。

**左侧菜单框架（收缩轨 / 移动抽屉 / 独立滚动）**：

- 侧栏结构固定三件，从上到下：`.bc-brand`（`flex:0 0 auto`，不滚）+ `.bc-sidebar-nav`（**唯一滚动容器**：
  `flex:1 1 auto; min-height:0; overflow-y:auto`）+ 菜单本身。**`min-height:0` 是这套结构的关键**：
  flex 子项的默认 `min-height:auto` 会让内容把容器顶大，`overflow-y:auto` 就永远不生效——菜单超出一屏
  被 `.bc-admin`（`height:100vh; overflow:hidden`）直接裁掉，这正是「侧栏没有滚动条」的历史根因。
  新加顶部区块时放进 `.bc-brand` 同级的固定区，不要塞进 `.bc-sidebar-nav`，否则它跟着菜单一起滚走。
- 收起/展开状态**不放在 Blazor 组件字段里**，而是 `<html data-bc-sidebar="collapsed">`（移动端另有
  `html[data-bc-sidebar-open="1"]`）。原因有二：布局是 `prerender:true`，服务端首帧拿不到用户上次选择，
  用组件字段会「先画 232px 再跳到 64px」闪一下；`<html>` 在 Blazor 渲染树之外，切页签/品牌刷新重渲染都抹不掉它。
- 持久化键 `bc.sidebar.collapsed`（`'1'`/`'0'`，localStorage）。首帧防闪烁靠 `App.razor` 的 `<head>` 内联脚本
  （body 解析前读一次 localStorage 打上属性，失败按展开渲染）；交互在 `wwwroot/layout.js` 的 `window.bcSidebar`
  （`isCollapsed`/`toggle`/`expand`/`collapse`/`sync`）。**别把这段逻辑搬进组件 `OnAfterRender`**，那就回到闪一下的老路。
- 断点只有一个：`(max-width: 900px)` = 抽屉（`position:fixed` + `.bc-sidebar-mask` 遮罩，Esc / 点遮罩 / 点菜单链接收起），
  `>900px` = 桌面轨（232px ⇄ 64px 图标轨）。窄屏一律清掉 `data-bc-sidebar` 属性并按抽屉渲染，不记忆收起态。
- 开关入口：桌面 = **品牌区整块**（`.bc-brand`，`data-bc-sidebar-toggle` + `role="button"`，点图标/名称/右侧箭头都能切）
  + 品牌行右端的箭头 `.bc-brand-toggle`（与平台名称同一水平面，64px 收起轨里隐藏，那时点图标即可展开）；
  窄屏 = 顶栏那个 `.bc-sidebar-toggle-mobile`（>`900px` 隐藏，因为那时品牌区在屏外，抽屉需要一个常驻入口）。
  所有入口共用 `data-bc-sidebar-toggle`，点击走 `document` 委托；`div[role=button]` 的 Enter/Space 在 keydown 里补，
  **别在品牌区上再挂 `@onclick`**——那会多一次 Blazor 往返，而且和委托重复触发。
- 收起态的名字提示是 `body > .bc-rail-tip`（`position:fixed`，JS 按 `getBoundingClientRect` 贴右侧 +10px），
  **不要用原生 `title`**：`.bc-sidebar-nav` 是滚动容器，向右溢出的浮层会被裁掉，而且样式没法定制。
  文案来自菜单节点的 `data-bc-tip`，事件走 `document` 委托（菜单由 Blazor 渲染，切页会重建节点）。
- 收起态点「有子节点的一级模块」= 先展开整条侧栏 + 打开该组（`NavMenuState.Expand`），不是 hover 飞出的二级面板；
  理由同上——飞出面板会被滚动容器裁切。`NavMenu.ToggleGroupAsync` 靠 `bcSidebar.isCollapsed()` 判断要不要先展开。
- 收起态隐藏 `.bc-brand-text` / `.bc-menu-text` / `.bc-menu-caret` / `.bc-submenu`（DOM 不删，只靠 CSS 隐藏），
  激活项用 `box-shadow: inset 3px 0 0` 代替展开态的 `border-left`，这样图标不会因为去掉左竖条而错位。
- **点右边页签时左侧菜单要跟着定位**：`MainLayout.OnLocationChanged` 里调 `RevealMenuInSidebar()` ——
  在菜单树里找出当前路由的祖先链，逐个 `NavMenuState.Expand(key)`（分组子菜单是 `@if (!IsCollapsed(item))` 才渲染的，
  收起的分组里根本没有高亮节点），然后置 `_revealMenuPending`，等下一帧 `OnAfterRenderAsync` 再调
  `bcSidebar.revealActive()`（`layout.js`）把 `.bc-menu-active` 在 `.bc-sidebar-nav` 内滚到可视区。
  不要改成在 `OnLocationChanged` 里直接调 JS：那会儿分组还没渲染出来，`querySelector` 是空的。

**发布形态下改静态资源的坑（务必记住）**：`BaseCore.staticwebassets.endpoints.json` 是**发布时生成**的，
里面把每个资源的 `Content-Length` / `ETag` / `Last-Modified` 写死，`MapStaticAssets()` 按清单回包。
所以「把新 app.css 拷进已发布目录」是无效的——HTTP 仍返回旧长度（表现为样式没变、甚至被截断）。
改动 `wwwroot/**` 后必须 `dotnet publish -c Release -o 临时目录`，再整份拷 `wwwroot\**` + `*.staticwebassets.endpoints.json`
+ 对应模块的 `*.dll/pdb/xml`。演示目录 `Test/demo/` 还有自己的一份 `appsettings.json`（与仓库不同），**整体 publish 覆盖会毁掉演示配置**。

### 接口令牌（`SysApiToken` / `PlatApiToken`）与授权范围

接口令牌是给外部系统调 `/api/**` 用的长期凭据（明文 `bcak_...` 只在签发时显示一次，库里只存 SHA-256）：

- **租户令牌**：`SysApiTokenController`（`/api/SysApiToken/*`）+ 页面 `/admin/sys/api-token`，只能授权租户业务接口。
- **平台令牌**：`PlatApiTokenController`（`/api/PlatApiToken/*`）+ 页面 `/admin/plat/api-token`，
  落在 `TenantId = "PLATFORM"`，**只能授权 `Plat*` 开头的平台接口**。
- 两套共用 `SysApiTokenService`：模式由 `IsPlatformScopeMode`（`HttpContextHelper.TenantId == BrandingScope.PlatformTenantCode`）判定，
  `GetAvailableApisAsync()` 按模式只列本区接口，`ValidateFields(..., platformScope)` 在保存时就拒掉跨区范围
  （「平台令牌只能授权 Plat* 开头的平台接口」），调用期再由 `JwtHandler` 拦一次
  （`平台 API Token 只能访问平台管理接口`，403；租户身份访问 `Plat*` 也是 403）。
- 平台页面的租户隔离靠服务层 `WithTenant`（平台身份不加库级租户过滤，见 `ConnInit` 的过滤器条件），
  新增平台控制器时**必须**沿用 `BaseServiceT` 的默认租户参数，不要自己写 `ClearFilter()` 查询。
- 平台菜单/权限：`PlatformPermissionSeeds` 里登记 `plat_api_token:list|add|upd|del|regenerate`，
  老库由 `EnsurePlatApiTokenMenu()`（照 `EnsurePlatAppMenu` 模式）按权限码幂等补页签与按钮，
  新库由 `InitPlatMenu()` 的 1027 页签 + `CreatePlatButtons(1027, "plat_api_token", ...)` 播种。
  平台超管自动拥有全部菜单，所以补完菜单行即可见，不需要再授权。

**授权范围选择器（`Plat/ApiToken.razor`、`Sys/ApiToken.razor`）的交互约定**：

- 一个搜索框 + 下拉结果：`@onfocus` 自动展开，输入即过滤，点一条即授权（下拉项带 `is-selected` 勾）。
- **搜索框里按回车 = 把当前输入整段当作一个范围加进已选**（`AddKeywordScope`），这样 `*`、`/api/File/List`
  这类清单里没有的写法也能用；合法性用 `ScopePattern` 校验（与后端 `SysApiTokenService.ScopeRegex` 完全一致），
  不合法只提示、不写入，别等到点「申请」才报错。
- 已选条目是 `.bc-scope-chip`，点一下移除；「全部加入」= 当前筛选结果整体授权。
- 不要再改回左右穿梭两栏（旧的 `.bc-scope-grid` / `.bc-scope-pane` 样式已删）：接口清单几十条，两栏又长又挤。

### 流水号规则（`SysNumberRule`）编码约定

- 规则编码一律 **大写**：页面保存时由 `SysNumberRuleService.Normalize` 做 `Trim().ToUpperInvariant()`。
  种子或脚本**直接写库时必须自己大写**——`EnsureApiTokenNumberRule` 曾写成小写 `sys_api_token`，
  而调用方（令牌页「生成编码」）发的是大写 `SYS_API_TOKEN`，于是报「流水号规则 SYS_API_TOKEN 不存在！」。
- `GenerateAsync` 取号对编码**大小写不敏感**（内存 `OrdinalIgnoreCase` 匹配），Redis 序号键用**库里那条规则的原始编码**，
  否则同一个规则会按大小写劈成两个号段。
- 内部规则编码常量集中在调用方：`SysApiTokenController.CodeRuleCode` 与 `PlatApiTokenController.CodeRuleCode` 均为 `SYS_API_TOKEN`。
- `/api/Ui/Fields` 默认把「数据库非空 + 字符串」一律标必填；允许空串的列要加进 `UiController.EmptyAllowedFieldNames`
  （现有 Prefix/Suffix/DateFormat/Description/Remark/Note/Memo/LastNumber），否则前端会出现「后缀 *」这种假必填。

### 在线用户（`UiOnlineUser`）与会话保活

- 「过期时间 / 剩余时长」读的是**界面会话 `UiSession:{sid}` 的 TTL**（滑动 120 分钟，不是登录缓存的 7 天）。
  `SYS_ONLINE.SESSIONID` 存的是 JWT 的 `LoginSessionId` 段，**拼不出** `UiSession:` 键——真正的 sid 在
  `UiDevice:{deviceId}` 哈希的 `data` 字段里。所以取值链路必须是
  `IUiOnlineSessionProbe.GetSessionExpireAtAsync(deviceId)` → `UiSessionStore.PeekDeviceSessionIdAsync` → `GetExpireAtAsync`；
  直接拿 `SYS_ONLINE.SESSIONID` 去 `EXISTS` 一定是 0，回落到登录缓存就显示成「7 天后过期」。
- 有设备指纹的行**只认界面会话**：取不到就返回空（界面显示「—」），不要回落到 7 天登录缓存；
  只有**没有设备指纹的接口登录**（`deviceid` 为空，走 token 调用）才回落到 `LoginCacheService.GetSessionExpireAt`。
- 保活**不新增 HTTP 心跳接口**：`InternalSocketHub.Ping()` 由 `wwwroot/internal-socket.js` 每 60 秒调用一次
  （仅标签页可见、且 5 分钟内有过鼠标/键盘/滚动交互时），作用是 `UiSessionStore.TouchAsync` 续滑动 TTL + 标记连接活跃。
  空闲语义保留：真的没人操作时不再发 Ping，会话照常过期。
- Cookie 票据另有一条自愈：`BaseCoreAdminExtensions` 的区域守卫在**已认证**分支调用
  `RenewSessionCookieIfNeededAsync`，票据剩余不足 `SessionIdleMinutes/2` 时用当前会话重签一次 Cookie，
  否则「一直在用、但票据从不重签」会导致票龄到点后被判未认证弹回登录页。
- 「最后活跃」与「最后心跳」是**同一件事**：`SysOnlineService.UpdLastActiveAsync` 同时写
  `LastActiveTime` 与 `LastHeartbeat`（同一时刻）；`LastHeartbeat` 已加进 `UiController.HiddenFieldNames`，
  不再出现在列设置/表单里——两列都放出来会出现两个对不上的「最后时间」。

### 垃圾站（软删除恢复，`UiRecycle`）

- 开关落在 `SYS_CONFIG` 的 `sys.recycle`（**≤20 字符**，编码列是 `varchar(20)`），读侧走
  `RuntimeSettingHelper.ResolveRecycleBinEnabled(db, tenantCode)`：本租户行 → `PLATFORM` 行 → 关；改开关后要 `Invalidate()` 让缓存失效。
- 接口在 `BaseCore.Base\BaseCore.Base.Application\Controller\UiRecycleController.cs`：
  `Status` / `List` / `Restore` / `Purge` / `SetEnabled`，权限码 `ui_recycle:status|list|restore|purge|setenabled`。
  **这五个动作名都不在「控制器:动词」约定表里**（`BuildPermissionCode` 只认 list/add/upd/del），
  所以必须在 `JwtHandler.CustomActionPermissions` 里显式登记，否则接口**完全不校验** ——
  任何登录用户直接 `POST /api/UiRecycle/Purge` 就能物理删数据。这几个码没有菜单承载（入口跟着每个网格页走，
  不适合按页面授权），实际只有超管能通过；界面侧 `EntityCrud` 用 `_canRecycle = session.IsSuperAdmin` 同一口径，
  非超管既看不到「垃圾站」按钮、也不会去问开关（`LoadRecycleStatusAsync` 直接返回）。
  实体名到表的解析复用 `ModelAssemblyLoader.GetModelAssemblies()` + `Db.EntityMaintenance.GetEntityInfo` +
  `Db.DbMaintenance`，**要求实体有 id/tenantid/isdeleted 三列**；查询与恢复都自己加 `isdeleted = true/false` 与租户条件，
  不要依赖全局软删过滤器。
- 界面在 `EntityCrud` 的 `AllowRecycle` 参数（默认 `true`）：开关打开时「刷新」右侧出现「垃圾站」按钮，
  弹窗复选行 → 恢复 → 自动重载列表。纯前端表格型页面（如在线用户）要显式传 `AllowRecycle="false"`。
- 恢复只把 `isdeleted` 翻回 `false`，**不会**带回关联数据；软删行仍占用唯一索引，重名新增会撞 `23505`——
  这也是「恢复」比「重新建一条」更靠谱的原因。
- 开关入口是 `RecycleBinSwitch` 组件（读写 `/api/UiRecycle/Status`、`SetEnabled`），在**租户配置 → 功能开关**与
  **平台配置 → 功能开关**各挂一格；系统配置页 `/admin/sys/config` 只留键值网格，不再放开关卡片。
- `List` / `Restore` 走**纯 ORM、零 SQL 文本**（`UiRecycleController`）：`Db.QueryableByObject(Type)` + `Where(List<IConditionalModel>)`
  + `OrderBy(List<OrderByModel>)` + `Take(n)` + `ToDataTable()` 查已软删行，`Db.UpdateableByObject(实体实例)` +
  `WhereColumns(主键, 租户)` + `UpdateColumns(软删列)` 恢复。三个必须记住的坑：
  1. **查已软删行要先摘全局过滤器**：`ConnInit` 的 `AddTableFilter<IDeleded>` 只作用于 `Queryable`，会补 `ISDELETED = false`，
     所以用 `Db.QueryFilter.ClearAndBackup<IDeleded>()` → 查询 → `finally` 里 `Db.QueryFilter.Restore()`
     （`ISqlSugarClient` 是 Scoped，过滤器状态只在本次请求内被改动）。
  2. **别用 `FormattableString` 动态条件**（`Where("it", FormattableStringFactory.Create(...))`）：它依赖
     `StaticConfig.DynamicExpressionParserType`，本项目没引 `Dynamic.Core` 包，运行时会抛
     「请在程序启动时赋值: StaticConfig.DynamicExpressionParserType = typeof(DynamicExpressionParser)」。
     用 `ConditionalModel { FieldName = 列名, ConditionalType = Equal, FieldValue = "true", CSharpTypeName = nameof(Boolean) }`。
  3. **别用 `UpdateableByObject(Type).SetColumns(...).Where(...)`**：那条链路的动态表达式要求参数类型与实体属性完全一致
     （界面传 decimal、主键是 long 就 0 行且不报错，曾导致「恢复点了没反应」）。用「造实体实例 + `WhereColumns` / `UpdateColumns`」。

### 已下线的业务主数据（基础数据 / 基础建模 / 条码管理，勿再加回）

这一批不是底座业务，**代码与种子已整体删除**（2026-11）：实体 `BaseCore.DBCore.Model/业务主数据/**` 与 `Base/BizBase.cs`、
枚举 `BizBasicEnum/BizModelEnum/BizBarcodeEnum`、DTO `.ViewModel/业务主数据/**`、服务 `Domain/Service/Biz/**`、
控制器 `Biz*Controller`、页面 `BaseCore.Admin/Components/Pages/Biz/**`、`Shared/BizMasterDataPage.razor`、
`Infrastructure/BizMasterDataCatalog.cs` 都不在了；`DBSeedService` 里的 `EnsureBizMenus` / `EnsureBizImportConfigs` 同样删除。

- 平台「基础数据」菜单保留，但只剩模板维护页：系统配置、租户配置、数据字典、导入配置、租户菜单、租户角色、
  流水号规则、组织管理（`plat_bd_org`）；运维类页面（定时任务、任务执行日志、在线用户、数据库连接）已挪到
  独立的「运维管理」分组（`plat_ops` / `sys_ops`，见「定时任务」一节）。
- 老库残留由 `DBSeedService.RemoveBizMasterData(db)` 在每次启动时硬删（幂等）：租户侧 `biz_basic`/`biz_model`/`biz_barcode`
  三个分组及其子孙页签/按钮 + 角色/用户授权、平台 14 个 `plat_bd_*` 镜像页签 + 平台授权、14 张业务表的导入导出配置。
  `BIZ_*` 数据表**不自动删**（历史数据由部署方自行处置）。
- 导入配置种子只剩组织管理（`EnsureOrgImportConfig`），系统管理下的「导入配置」页签由 `EnsureImportConfigMenu` 补种，
  两者都仍必须排在 `TenantInitService.EnsureTenantAdminMenus` 之前（否则存量租户超管补不到授权）。

### 多数据库方言约定（自定义 SQL）

- **默认走 ORM**：`Queryable<T>` / `Updateable<T>` / 实体读取，SqlSugar 负责引号、布尔、分页、参数前缀。
- 必须写裸 SQL 时（跨表、元数据驱动、导入导出），标识符一律经 `Quote()`（MySQL 反引号 / SQL Server 方括号 / 其余双引号），
  布尔值经 `BoolLiteral()`（PostgreSQL 用 `true/false`，其余用 `1/0`），参数前缀经 `ParamPrefix()`（Oracle `:`，其余 `@`），
  分页用 `LimitClause()`（Oracle `FETCH FIRST n ROWS ONLY`、SQL Server 用 `SelectTopPrefix()` 的 `TOP`、其余 `LIMIT n`）。
  `UiDataTransferController` 与 `DBInit` 里都有这一组助手，新代码照抄，别各写一份。
- **别在 SQL 里用方言函数**：`now()` 只有 PG/MySQL 有（SQL Server 是 `GETDATE()`，Oracle 是 `SYSDATE`），
  写库时间用 ORM 赋值 `DateTime.Now`；`coalesce(...)` 是标准 SQL，可以放心用。
- `DBInit` 里那批补列/建索引的 DDL（`ADD COLUMN IF NOT EXISTS`、`ALTER COLUMN ... DROP NOT NULL`）是 PostgreSQL 专用，
  开头都有 `if (DbType != PostgreSQL) return;` 守卫 —— 换库时它们**静默跳过**，老库升级要靠对应的建表脚本补。
- 数值列判定别看 `int/decimal` 这些名字：Oracle 是 `NUMBER`、SQL Server 有 `money`，`ToColumnValue` 里已把
  `number`/`float`/`money` 一起认。

### 列设置（网格列偏好）与日期时间显示格式

列设置弹窗在 `EntityCrud.razor` 的 `.bc-column-modal` 里，偏好按「用户 + 页面」存在 `SYS_USER_GRID_PREF.ColumnsJson`
（`List<UiColumnPreference>`，读写走 `POST /api/UiGrid/Pref`、`POST /api/UiGrid/SavePref`，`PrefKey = PageKey ?? Controller`）。

- 表头 `.bc-column-head` 与每行 `.bc-column-row` **共用同一套** `grid-template-columns`
  （`2rem minmax(0, 1fr) 8.2rem 4.6rem 10.4rem 6.4rem auto`：显示 / 列名 / 时间格式 / 类型 / 查询 / 宽度 / 排序）。
  给面板加一列时三处要一起改：表头、行 markup、这条 `grid-template-columns`（外加 `.bc-column-modal` 的 `max-width`），
  否则列会整体错位。
- **只有 `kind=datetime` 的列**渲染格式输入框（`data-column-date-format`）和右侧的 `!`（`data-column-date-help`）；
  其它类型留一个空 `<span class="bc-column-date-format">` 占位保持对齐。用户填的值存进 `UiColumnPreference.DateFormat`，
  为空表示用默认 `UiFieldCatalog.DefaultDateTimeFormat = "yyyy-MM-dd HH:mm:ss"`；渲染统一走
  `UiFieldCatalog.Format(field, value, dateFormat)`，别在页面里自己 `ToString`。
- **格式校验的坑**：`DateTime.ToString("qqq/@@@")` **不会抛 `FormatException`**——不认识的字符会被原样输出，
  所以只用 try/catch 会把垃圾串存进偏好、整列显示成 `qqq/@@@`。必须再要求「至少一个时间占位符」
  （正则 `(y+|M+|d+|H+|h+|m+|s+|f+|t+)`）+ 用固定示例时刻（2026-11-06 21:17:35）试格式化 + 输出里必须含数字；
  `UiFieldCatalog.Format` 里再兜一层：自定义格式的输出不含数字就退回默认格式。老偏好里已有的垃圾格式靠这层兜底。
- 只到日的列（原值长度 ≤ 10）仍然按 `yyyy-MM-dd` 显示，不要被默认的秒级格式带上 `00:00:00`。
- 列设置底部「添加列」按钮要 `.bc-column-manual-row .btn { flex: 0 0 auto; white-space: nowrap }`，
  否则会被左边的字段下拉挤成两行（用户报过这个）。

### 租户配置初始化（模板租户 = `BASEDATA`）

- 新租户的配置不是写死的，而是 `TenantInitService.Initialize(db, code, operatorId)` 里
  `CopyConfigs(db, TenantInitService.TemplateTenantCode, code, operatorId)` 从**模板租户 `BASEDATA`** 整份拷过去的；
  模板里没有的行，新租户就永远拿不到 —— 所以出厂值必须先补齐在模板里。
- 出厂值集中在 `BaseCore.DBCore/BaseCore.DBCore.Domain/Method/DBSeedService.cs` 的 `TemplateConfigSeeds`：
  `sys.defaultPassword=123456`、`sys.jwtTimeout=120`、`sys.loginCaptcha=true`、`sys.singleLogin=false`、`sys.recycle=false`；
  由 `EnsureTemplateConfigs(db)` 幂等补齐（只插缺失的 Code，**不覆盖**已有值），`DBInit` 每次启动调用一次。
- `CopyConfigs` 只跳过 `sys.loginCaptcha`（登录验证码属于平台安全策略，租户跟平台取值，单独在租户页改也行）；
  `sys.defaultPassword` / `sys.jwtTimeout` 会整份拷给新租户 —— 想重新跟随平台，把输入框清空保存即可。
  新增一个「每租户一项」的配置时按这个顺序做：①常量/默认值；②补进 `TemplateConfigSeeds`；③决定 `CopyConfigs` 是否跳过；④页面接线。
- `sys_config` 的 `code` / `name` 都是 `varchar(20)`、`value` 是 `varchar(100)`，配置编码别写超长。
- 平台基础数据页（`/admin/plat/basedata/config`）维护的就是模板租户的配置与流水号规则 —— 改这里等于改所有新租户的出厂值。
- 平台侧维护模板的**品牌 / 安全设置 / 功能开关**走「基础数据 → 租户配置」（`/admin/plat/basedata/tenant-config`）：
  它和租户自己的 `/admin/sys/tenant-config` 是**同一个页面**（`@page` 两条路由），靠 `NavigationManager.Uri` 判断
  是否模板作用域，成立就设 `Api.ActTenantId = "BASEDATA"` + 独占的 `ActTenantOwner`，`DisposeAsync` 里按归属清空
  （基础数据页之间跳转时旧页面在新页面之后释放，无条件清空会让列表变空）。别再复制一份页面出来。
- 平台菜单里的基础数据页签在 `DBSeedService.BaseDataMenus`（`plat_basedata_*`，各 Tab 带 `OrderNo`）：
  `EnsureBaseDataMenus` 除按 Code 幂等补齐/恢复外，还会**校正 Path 与 OrderNo**，所以新增页签只需改数组、重启即可，
  老库不用手工 `update`。系统配置页（`/admin/plat/basedata/config`）只留键值网格，安全设置卡已删——统一在租户配置（模板作用域）里改。

### 配置页布局约定（租户配置 / 平台配置 / 系统配置）

- 租户配置（`/admin/sys/tenant-config`）与平台配置（`/admin/plat/config`）统一三段式：**界面品牌 → 安全设置 → 功能开关**。
  品牌与安全设置是输入项，功能开关是布尔项，不要混排。
- 「功能开关」只用**一张卡** + `.bc-switch-grid` 紧凑网格（`repeat(auto-fit, minmax(18rem, 1fr))`），
  每个开关一个 `.bc-switch-item`（浅底圆角、一行放下）；**说明文字一律收进 `InfoHint`（感叹号）**，
  不要再用 `p.bc-muted` 铺长描述 —— 开关一多就会把卡片撑得很长（用户提过）。
- 垃圾站开关复用 `RecycleBinSwitch` 组件（`data-recycle-switch` + 作用域胶囊），租户页与平台页共用一份实现，别各写一个。
- 系统配置（`/admin/sys/config`）只留键值网格（`SysConfig`）；安全设置已移到租户配置，平台侧在平台配置页。
- **说明浮层（`InfoHint`）的边界**：长段落自动换行 + `max-height: min(55vh, 26rem)` 内部纵向滚动，
  靠右/靠下时由 `layout.js` 的 `bcInfo.place(el)` 翻边（右移不下就贴右、下移不下就翻到上方），
  `InfoHint.OnAfterRenderAsync` 在浮层渲染后调用它，CSS 侧对应 `.bc-info-pop-left` / `.bc-info-pop-top`。
  之前没有限高也没有翻边，垃圾站那种长说明会在页面里挤出横向滚动条、下沿被视口裁掉（用户报过），
  新增长说明照这套走，**不要**再给单个浮层写 `width/overflow` 覆盖。

### 打包规范

`BaseCore` 是聚合包：只输出自身程序集，依赖通过 nuspec 元数据声明，由 NuGet 解析。

- 包内含 `lib/net10.0/BaseCore.dll` + xml 文档 + runtimeconfig + readme，约 **0.3MB**
- **不要**再把依赖 dll 复制进 `lib/`（历史做法会导致包内出现重复程序集、体积 20MB+、使用方版本冲突）
- `appsettings.json` / `appsettings.Development.json` 标为 `Pack="false"`，避免覆盖使用方配置
- `ProjectReference` **不要**加 `PrivateAssets="All"`，否则依赖不会传递到消费方
- `Directory.Packages.props` 里 `GeneratePackageOnBuild=false`：构建不产出包，需显式 `dotnet pack`
- 各模块 `.Application` 是类库；只有 `BaseCore` 是 `Microsoft.NET.Sdk.Web` 宿主

### 框架源码（Furion / SqlSugar）

2026-11 起，Furion 与 SqlSugar 的源码**不再放在本仓库**，改为独立项目 + 本地 NuGet 包引用；
**包产物本身已 vendored 进本仓库**（`nuget-framework/`），本机与 CI 走同一个相对路径源：

- 源码仓库位置：`F:\136147\Furion.SqlSugar`（GitHub `136147/Furion.SqlSugar`，私有），内含 `Furion/` 7 个项目
  与 `SqlSugarCore/` 19 个项目；README 明确「迁出分支、本地改过、慎用」。
- 版本：统一固定 **`10.1.1.1`**（`Directory.Build.props` / `Furion/Directory.Build.props` / `SqlSugarCore/SqlSugar/SqlSugar.csproj`），
  与上游 `5.0.0.2` / `5.1.4.211` 刻意区分；改源码后**递增最后一段**（`10.1.1.2` …）。
- 包：`dotnet pack .\Furion.SqlSugar.slnx -c Release --no-build` → 迁出仓库 `nupkgs/` 下 8 个包
  （`Furion`、`Furion.Extras.Authentication.JwtBearer`、`.DatabaseAccessor.MongoDB`、`.DatabaseAccessor.SqlSugar`、
  `.DependencyModel.CodeAnalysis`、`.ObjectMapper.Mapster`、`SqlSugar`），每个约 0.3MB、合计约 2.3MB。
- **本仓库自己的副本**：`nuget-framework/`（8 个 `.nupkg`，`*.nupkg` 被忽略但这里有 `!nuget-framework/*.nupkg` 例外，**要跟着改一起提交**）；
  根目录 `nuget.config` 的本地源是**相对路径** `furion-sqlsugar-local = nuget-framework`，所以 CI（linux）也能还原，不依赖 F: 盘。
- `BaseCore.Dependencies.csproj` 用 `PackageReference`；`Directory.Packages.props` 版本 `10.1.1.1`；
  `BaseCore.nuspec` 的 `<dependencies>` 同步为 `10.1.1.1`。
- **本机全局 NuGet.Config 启用了 `packageSourceMapping`**：本仓库 `nuget.config` 里本地源必须**逐个写包 ID**
  （`Furion`、`Furion.Extras.*`、`SqlSugar`），**不能写 `SqlSugar*`**——`SqlSugarCore` / `SqlSugarCore.Dm` /
  `SqlSugarCore.Kdbndp` 来自 nuget.org，前缀通配会把它们一并钉到本地源，冷缓存下直接
  `NU1101: 找不到包 SqlSugarCore.Dm`（CI 首轮就是这么挂的）。
- 升级流程（`scripts/update-framework-packages.ps1` 覆盖 2–4 步）：迁出仓库改源码 → 递增版本 → `dotnet pack` →
  `.\scripts\update-framework-packages.ps1 -Version 10.1.1.2`（校验版本与包 ID 集合 → 替换 `nuget-framework/` →
  改 `Directory.Packages.props` → 清旧版本缓存 → `dotnet restore`）→ 一起提交 `nuget-framework/` 与 `Directory.Packages.props`。

### 演示账号

`Security:InitDemoAccounts=true` 时由 `DBInit.InitDemoAccounts()` 幂等创建（已存在则不覆盖密码）：

| 账号 | 密码 | 身份 | 登录接口 |
| --- | --- | --- | --- |
| `tenantadmin` | `Tenant@2026` | 默认租户（`DEFAULT`）超级管理员 | `POST /api/auth/login`，需带 `tenantId: "DEFAULT"` |
| `platadmin` | `Plat@2026` | 平台管理员 | `POST /api/platAuth/login` |

请求体还需 `deviceType`（`1=Web`、`2=Ios`、`3=Android`、`4=Pc`）与 `timestamp`（毫秒）。

### 领域模型

系统建模了一个多租户 SaaS 平台，包含：
- **租户**（`SysTenant`）— 隔离的客户组织，支持可选独立数据库
- **组织**（`SysOrg`）— 租户内的层级组织架构
- **用户**（`SysUser`）— 租户用户，含状态生命周期（WaitAudit → Normal / Disabled / Locked）
- **角色**（`SysRole`）— 基于角色的访问控制；含 `IsSuperAdmin` 标记
- **菜单**（`SysMenu`）— 层级菜单树（菜单/页签/按钮 三种类型）
- **权限**（`SysRolePermission`、`SysUserPermission`）— 菜单-操作权限
- **平台管理**（`PlatRole`、`PlatMenu`、`PlatConfig`）— 跨租户管理后台
- 配套功能：流水号规则、数据字典、表格配置、API 访问日志、在线统计
