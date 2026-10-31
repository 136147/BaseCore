# CLAUDE.md

本文件为 Claude Code (claude.ai/code) 在此仓库中工作时提供指导。

## 构建与运行命令

```bash
# 构建整个解决方案
dotnet build BaseCore.slnx

# Release 模式构建
dotnet build BaseCore.slnx -c Release

# 运行主 Web 应用（开发环境，在 BaseCore/ 目录下执行）
dotnet run --project BaseCore/BaseCore.csproj

# 打包 NuGet 包（输出到 nuget/ 目录）
dotnet pack BaseCore.slnx -c Release

# 添加 NuGet 包（集中包管理 — 版本号写在 Directory.Packages.props 中）
dotnet add <项目名>.csproj package <包名>
```

当前解决方案中没有测试项目，测试以手动方式进行。

## 架构概览

这是一个基于 **[Furion](https://furion.net)**（一套约定优于配置的国产 ASP.NET Core 框架）和 **[SqlSugar](https://www.donet5.com/Home/Doc)**（国产 ORM）构建的 **.NET 10.0** 模块化应用框架。它产出可再分发的 NuGet 包（版本 `1.0.0.9`），作为多租户 SaaS 应用的基础底座。

### 解决方案结构（分层 + 模块化）

```
BaseCore/                    # Web 宿主 — 入口点、appsettings、Program.cs
BaseCore.Core/               # 横切关注点：JWT 处理器、统一结果提供器、
                             #   限流配置、WebApplicationBuilder/WebApplication 扩展方法
BaseCore.Dependencies/       # 共享 SDK：Aspire 服务默认配置、OpenTelemetry、
                             #   配置读取助手、雪花 ID、日志、验证码
BaseCore.Base/               # 业务模块：认证、用户、角色、菜单、权限、
    .Application/            #   租户、组织、配置 — 控制器（DynamicApiController）
    .Domain/                 #   服务实现
    .Model/                  #   实体模型（轻量 POCO）
    .ViewModel/              #   API 请求/响应的 DTO
BaseCore.DBCore/             # 数据库核心：SqlSugar 实体、通用 CRUD 服务、
    .Domain/                 #   数据库初始化（CodeFirst）、连接管理、AOP 配置
    .Model/                  #   实体类（SysUser、SysRole、SysMenu 等）
    .ViewModel/              #   DTO 和查询对象
BaseCore.File/               # 文件管理模块（与 Base 相同的分层模式）
BaseCore.Redis/              # Redis 服务：缓存、分布式锁、发布订阅、流水号
Furion/                      # Furion 框架及其扩展包的本地源码（JWT、SqlSugar、Mapster、MongoDB）
SqlSugarCore/                # SqlSugar ORM 本地源码
nuget/                       # 已构建的 .nupkg / .snupkg 包
```

### 模块分层约定

每个业务模块（Base、File、Redis、DBCore）均遵循相同的 4 项目模式：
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
- 基于 Furion `JWTEncryption` 的 JWT 认证 — Token 在 Redis 中存储和校验（`LoginCacheService`）
- 自定义 `JwtHandler` 处理：OPTIONS 放行、Token 校验、通过 `JWTEncryption.AutoRefreshToken` 自动刷新、Redis 缓存同步、权限路径检查
- 多租户 + 多设备 — 登录缓存 Key = `LoginCache:{TenantId}:{UserId}:{DeviceType}`
- RefreshToken 带使用次数追踪；超过配置上限后强制重新登录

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
