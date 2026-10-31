# CLAUDE.md

本文件为 Claude Code (claude.ai/code) 在此仓库中工作时提供指导。

## 构建与运行命令

```bash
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

当前解决方案中没有测试项目，测试以手动方式进行：本地启动 PostgreSQL + Redis 后运行宿主，再用 HTTP 请求验证。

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
BaseCore.DBCore/             # 数据核心：实体、DTO、业务服务都集中在这里
    .Model/                  #   实体类（SysUser/SysRole/SysMenu/SysTenant…），
                             #   含中文子目录「系统架构」「平台管理」「表格配置」
    .ViewModel/              #   实体 DTO、搜索过滤对象、输出类型
    .Domain/                 #   业务服务 Service/Sys、Service/Platform、Service/Base，
                             #   DBInit（CodeFirst 与种子数据）、ConnInit（连接/AOP/查询过滤器）、
                             #   工具类（PasswordHelper、HttpContextHelper、UserContextService）
BaseCore.Base/               # 业务模块外壳：认证与流水号
    .Application/            #   控制器：23 个 *Controller（类库，不是宿主）
    .Domain/                 #   AuthService、PlatAuthService、SysNumberRule/LogService
    .Model/ .ViewModel/      #   目前仅 GlobalUsing（实体与 DTO 以 DBCore 为准）
BaseCore.File/               # 文件服务模块：上传/下载/访问地址，存储后端可插拔
                             #   .Domain/Storage 提供方（Local、Minio，可扩展 OSS/OBS）、
                             #   .Domain/Service/FileService、.Application/FileController
                             #   详见 BaseCore.File/readme.md
BaseCore.Redis/              # Redis 服务：RedisService、分布式锁、登录缓存、流水号
Furion/                      # Furion 框架及扩展包源码（JWT、SqlSugar、Mapster、MongoDB）
SqlSugarCore/                # SqlSugar ORM 源码（含各数据库驱动项目）
nuget/                       # 打包输出（.nupkg / .snupkg，已加入 .gitignore）
```

### 模块分层约定

实际现状：业务代码集中在 `BaseCore.DBCore`——实体在 `.Model`、DTO 在 `.ViewModel`、
服务在 `.Domain/Service/{Sys,Platform}`（接口与实现同文件）；`BaseCore.Base` 只保留
认证与流水号相关服务，其 `.Model`/`.ViewModel` 目前只有 `GlobalUsing.cs`；
`BaseCore.File` 是唯一按 4 项目模式完整实现的独立业务模块（文件服务，见下节）。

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
- 自定义 `JwtHandler` 处理：OPTIONS 放行、Token 校验、`JWTEncryption.AutoRefreshToken` 无感刷新、Redis 缓存同步、**接口级授权**（平台接口隔离 + 权限码比对）
- 多租户 + 多设备 — 登录缓存 Key = `LoginCache:{TenantId}:{UserId}:{DeviceType}`；缓存 Key、在线表、Token claim 三处必须用同一个 `DeviceType`，`NormalizeDeviceType()` 会把未定义值 `0` 归一为 `Web`
- RefreshToken 带使用次数追踪；超过 `UserTokenRfTime` 后强制重新登录

**安全与授权配置（appsettings `Security` 段）**：

| 键 | 默认 | 作用 |
| --- | --- | --- |
| `UsePermissionCodeCheck` | `true` | 按权限码校验接口，`IsSuperAdmin` 直接放行 |
| `UsePlatApiIsolation` | `true` | `Plat*Controller` 仅允许带 `IsPlatformUser=true` claim 的令牌访问 |
| `PermissionCheckSkipControllers` | `["Auth","PlatAuth"]` | 跳过权限码校验的控制器 |
| `UseGlobalTenantFilter` | `true` | 全局租户过滤器（`ITenantInfo`）；平台身份与后台任务不过滤 |
| `InitDB` | `false` | 启动时 CodeFirst 建表并写入种子数据 |
| `InitDemoAccounts` | `false` | 写入演示账号（见下方「演示账号」） |
| `InitAdminPassword` | 空 | 种子管理员密码；为空则随机生成并写入日志 |
| `KnownProxies` / `KnownNetworks` | 空 | 反向代理信任列表；**为空表示不信任任何代理**，部署在 Nginx 等之后必须配置 |

权限码约定：`snake(控制器名) + ":" + 动作`，动作为 `list`/`add`/`upd`/`del`，例如 `sys_user:list`。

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

### 打包规范

`BaseCore` 是聚合包：只输出自身程序集，依赖通过 nuspec 元数据声明，由 NuGet 解析。

- 包内含 `lib/net10.0/BaseCore.dll` + xml 文档 + runtimeconfig + readme，约 **0.3MB**
- **不要**再把依赖 dll 复制进 `lib/`（历史做法会导致包内出现重复程序集、体积 20MB+、使用方版本冲突）
- `appsettings.json` / `appsettings.Development.json` 标为 `Pack="false"`，避免覆盖使用方配置
- `ProjectReference` **不要**加 `PrivateAssets="All"`，否则依赖不会传递到消费方
- `Directory.Packages.props` 里 `GeneratePackageOnBuild=false`：构建不产出包，需显式 `dotnet pack`
- 各模块 `.Application` 是类库；只有 `BaseCore` 是 `Microsoft.NET.Sdk.Web` 宿主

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
