## BaseCore 基础框架

基于 Furion + SqlSugar 的 .NET 10 多租户 SaaS 基础框架，产出可再分发的 NuGet 包。

### 快速开始

```bash
dotnet build BaseCore.slnx              # 构建
dotnet run --project BaseCore/BaseCore.csproj   # 运行 Web 宿主（需 PostgreSQL + Redis）
dotnet pack BaseCore.slnx -c Release    # 打包（输出到 nuget/，构建时不再自动打包）
```

首次部署若需要建表与种子数据，把 `appsettings.json` 的 `InitDB` 置为 `true`（默认 `false`）。

### 演示账号（测试阶段）

`appsettings.json` 的 `Security:InitDemoAccounts` 为 `true` 时，启动会幂等补齐以下账号（不覆盖已有密码）：

| 账号 | 密码 | 身份 | 登录接口 |
| --- | --- | --- | --- |
| `tenantadmin` | `Tenant@2026` | 家族用户（默认家族 DEFAULT，家族管理员） | `POST /api/auth/login`（需传 `tenantId: "DEFAULT"`） |
| `platadmin` | `Plat@2026` | 平台管理员 | `POST /api/platAuth/login` |

生产环境请把 `InitDemoAccounts` 置为 `false`。

### 授权约定

- 平台接口（`Plat*` 控制器）只接受平台身份令牌，家族令牌访问一律 403（`Security:UsePlatApiIsolation`）。
- 接口级权限码格式为 `控制器:动作`（如 `sys_user:list`、`sys_role:add`），与登录缓存中的权限集合比对；超级管理员放行（`Security:UsePermissionCodeCheck`）。
- 不参与权限码校验的控制器由 `Security:PermissionCheckSkipControllers` 指定（默认 `Auth`、`PlatAuth`）。

### 文件服务

`BaseCore.File` 提供统一的上传 / 下载 / 访问地址能力，存储后端可插拔：

- 内置 `Local`（本地磁盘，默认）与 `Minio`（S3 兼容），扩展阿里云 OSS、华为云 OBS 只需新增 `IFileStorageProvider` 实现并在 `FileStorageProviderResolver` 登记。
- 元数据落 `SYS_FILE` 表，按租户隔离；上传流式计算 SHA256 并校验大小/扩展名。
- 配置在 `appsettings.json` 的 `FileStorage` 段（`Provider`、`MaxSizeMB`、`AllowedExtensions`、`UrlExpireSeconds`、`Local`、`Minio`）。
- 接口见 `BaseCore.File/readme.md`：`/api/File/Upload`、`Download/{id}`、`Stream?fileKey=`、`List`、`Get/{id}`、`Del`、`GetUrl/{id}`。

### 打包规范

- `BaseCore` 包只输出自身程序集（`lib/net10.0/BaseCore.dll`），依赖通过 NuGet 依赖元数据传递，不把第三方 DLL 塞进 `lib`。
- 各模块按 `Model / ViewModel / Domain / Application` 分层，`Application` 层是类库（控制器 + AppStartup），只有 `BaseCore` 是可运行宿主。
- 构建不再自动打包（`GeneratePackageOnBuild=false`），需要包时显式执行 `dotnet pack`。

### Core 核心扩展（Furion 动态 API 路由约定）

动作方法名
以 Post/Add/Create/Insert/Submit/Change 开头，则添加 [HttpPost] 特性。
以 GetAll/GetList/Get/Find/Fetch/Query 开头，则添加 [HttpGet] 特性。
以 Put/Update 开头，则添加 [HttpPut] 特性。
以 Delete/Remove/Clear 开头，则添加 [HttpDelete] 特性。
以 Patch 开头，则添加 [HttpPatch] 特性
支持自定义配置
如果不在上面约定中，则默认添加 [HttpPost] 特性。支持自定义配置
