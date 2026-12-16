# BaseCore 基础框架

基于 **.NET 10 + [Furion](https://furion.net) + [SqlSugar](https://www.donet5.com/Home/Doc)** 的模块化多租户 SaaS 底座：
多租户为**逻辑隔离**（共用物理库 + `TenantId` 列 + 全局查询过滤器），开箱即用租户 / 权限 / 基础数据 / 文件 / 消息 / 打印 /
定时任务 / 日志，产出可再分发的 NuGet 包（框架包 + 后台界面包）。

- 平台与租户两级身份隔离（`Plat*` 接口只认平台令牌），默认 JWT **RS256** 非对称签名，`/.well-known/jwks.json` 下发公钥。
- 后台界面是 Blazor Server 的独立类库 `BaseCore.Admin`（RCL），可按需引用；不引用时就是一个纯接口服务。
- 一套代码支持 PostgreSQL / MySQL / SqlServer / Oracle / SQLite：CodeFirst 建表 + 启动期幂等自愈（加宽列、补列、菜单种子改名）。

## 功能一览

| 分组 | 能力 |
| --- | --- |
| 租户与权限 | 多租户、租户审核、菜单/按钮级权限码、角色授权、数据范围、在线会话与强制下线 |
| 基础数据 | 数据字典、组织结构、菜单、参数、流水号规则与流水号日志 |
| 消息中心 | 模板 / 订阅 / 渠道配置（站内信、企业微信、飞书、钉钉、短信、邮件）、outbox 可靠投递、死信与告警 |
| 打印中台 | 打印模板、打印任务、条码 / CPCL、打印日志，独立宿主 `PrintHost` |
| 定时任务 | 接口级调度（Cron + 服务地址 + 相对 URL + 授权），独立宿主 `BaseCore.JobHost`，支持进程内与子进程两种形态 |
| 文件服务 | 统一上传 / 下载 / 预览，本地磁盘或 MinIO，按租户隔离，可插拔存储后端 |
| 可观测 | 操作日志、接口访问日志、任务执行日志、消息发送日志，按天保留并可导出 |
| 数据交换 | Excel 导入配置（列映射 + 字典候选值）、导出、回导、泛型导出 |

## 解决方案结构

```
BaseCore/                    唯一可运行的 Web 宿主（Program.cs + appsettings.json）
BaseCore.Core/               横切关注点：JwtHandler、统一结果、过滤器、AOP、限流
BaseCore.Dependencies/       共享 SDK：Aspire/OTel、雪花 ID、日志、验证码、常量
BaseCore.DBCore/             数据核心：实体、DTO、基础服务、DBInit（建表 + 种子）
BaseCore.Base/               认证与流水号（Auth / PlatAuth / Captcha / ExtAppTicket …）
BaseCore.Biz/                管理面业务（平台管理 + 系统管理），约 60 个控制器
BaseCore.File/               文件服务模块
BaseCore.Redis/              Redis 封装：登录缓存、分布式锁、流水号
BaseCore.Messaging/          消息模块（Maomi.MQ / RabbitMQ，outbox + inbox）
BaseCore.Admin/              后台界面（Razor 类库 RCL）：/admin/**
BaseCore.JobHost/            独立调度宿主
BaseCore.PrintHost/          独立打印宿主
BaseCore.Tests/ SelfTest/ IntegrationTests/   三个测试入口
sql/schema/                  DDL 兜底脚本（启动期 SchemaMigrator 按 SHA256 比对）
docs/                        架构分析、操作手册
```

新增或搬迁模块时**四处装配要同时改**（Furion 扫描清单、宿主 `ProjectReference`、`BaseCore.nuspec`、`BaseCore.slnx`），
细节与踩坑都在 [`CLAUDE.md`](CLAUDE.md)。

## 快速开始

```bash
dotnet restore BaseCore.slnx
dotnet build BaseCore.slnx
dotnet run --project BaseCore/BaseCore.csproj     # https://localhost:30361 / http://localhost:30362
```

前置依赖：**PostgreSQL:5432** 与 **Redis:6379**。首次启动把 `Security:InitDB` 置 `true` 会自动建表并写种子数据；
演示账号开关是 `Security:InitDemoAccounts`。生产部署形态是直接运行 `BaseCore/bin/{Debug|Release}/net10.0/BaseCore.exe`
（`dotnet run` 是 Development，两者都必须能看到后台界面样式）。

接口在 `/api/{Controller}/{Action}`，后台界面在 **`/admin`**（租户区 `/admin/**`、平台区 `/admin/plat/**`）。

## 演示环境与账号

演示服务 http://127.0.0.1:5199 （发布目录 `Test/demo`，宿主日志 `host.out.log` / `host.err.log`）：

| 身份 | 入口 | 账号 | 密码 |
| --- | --- | --- | --- |
| 平台管理员 | `/admin/plat-login` | `platadmin` | `123456` |
| 租户管理员 | `/admin/login` | `tenantadmin`（或 `DEFAULTAdmin`），租户 `DEFAULT` | `123456` |

对应的接口登录是 `POST /api/PlatAuth/Login` 与 `POST /api/Auth/Login`（后者要传 `TenantId`）。
初始密码统一为 `123456`，口令只在测试阶段使用：正式部署请把 `InitDemoAccounts` 置 `false` 并轮换所有演示口令。

## 文档

| 文档 | 内容 |
| --- | --- |
| [`CLAUDE.md`](CLAUDE.md) | 脚手架开发约定：分层、权限码口径、菜单种子、消息/打印/任务/日志实现细节（开发者必读） |
| [项目分析](docs/BaseCore-项目分析-2026-11-15.md) | 架构评审与遗留问题清单 |
| [平台操作手册](docs/manual/平台操作手册.md) | 平台身份：租户、审核、基础数据、配置、日志、任务、消息（带截图） |
| [租户操作手册](docs/manual/租户操作手册.md) | 租户身份：用户、角色、菜单、字典、导入、文件、打印、消息（带截图） |
| [文件服务](BaseCore.File/readme.md) | 存储后端与接口说明 |

后台界面顶栏铃铛左边的**问号**直接打开对应身份的操作手册（HTML 版随界面包发布，`wwwroot/manual/*.html`，
改了 md 用 `node docs/manual/_tools/md2html.mjs` 重新生成）。

## 质量门禁

```bash
dotnet build BaseCore.slnx                          # 0 警告 0 错误
dotnet test BaseCore.Tests/BaseCore.Tests.csproj    # 22 项契约测试（不需要宿主）
dotnet run --project BaseCore.SelfTest              # 171 项源码级自检
dotnet test BaseCore.IntegrationTests/…             # 端到端冒烟（需本机 PostgreSQL + Redis，缺依赖自动 Skip）
```

## 接口与授权约定（摘要）

- **查询也走 POST**：查询条件放请求体里（`queryParams.filedParams`），不焊进路由段，不受 URL 长度限制；唯一例外是
  `FileController.Stream`（同时挂 `[HttpPost]`/`[HttpGet]`，因为 `SYS_FILE.Url` 存的就是 `/api/file/stream?fileKey=…`，
  浏览器 `<img src>` 只能发 GET）。Furion 的动词推导按方法名前缀（`Post*`/`Add*` → POST 等），本仓库查询方法统一以 `Post` 开头。
- 响应统一 `ApiRepData<T>`：`{ code, succeeded, data, message, timestamp }`。
- 权限码 = `snake(控制器名) + ":" + 动作`（`sys_user:list`），按钮编号 = 权限码把冒号换成下划线；**权限码必须由菜单按钮承载**。
- 平台接口（`Plat*Controller`）默认只允许带 `IsPlatformUser=true` 的令牌；第三方/脚本调用走 `X-Api-Token: bcak_…`，范围由签发的 `Scopes` 决定。
- 分页请求体：`{ pageIndex, pageSize, all, queryParams: { filedParams: [{ filedName, filedValue, conditionalType, isDesc }] } }`，
  `filedName` 走实体列白名单（禁止 `Password` / `Salt` / `IsDeleted`）。自检会扫描全部控制器强制以上约定。

## 打包

```bash
dotnet pack BaseCore.slnx -c Release    # 输出到 nuget/：框架包 + 界面包
```

构建不再自动打包；版本号写在 `Directory.Packages.props` 的 `VersionPrefix`。Furion / SqlSugar 已迁出为独立项目，
本仓库把 8 个 `.nupkg` 放在 `nuget-framework/`，`nuget.config` 用相对路径引用，本机与 CI 同源。
