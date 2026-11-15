## BaseCore 基础框架

基于 Furion + SqlSugar 的 .NET 10 多租户 SaaS 基础框架（多租户为**逻辑隔离**：共用物理库 + `TenantId` 列 + 全局查询过滤器），产出可再分发的 NuGet 包。

### 快速开始

```bash
dotnet build BaseCore.slnx                      # 构建
dotnet run --project BaseCore/BaseCore.csproj   # 运行 Web 宿主（需 PostgreSQL + Redis）
dotnet run --project BaseCore.SelfTest/BaseCore.SelfTest.csproj   # 跑自检用例（退出码 0 = 全通过）
dotnet pack BaseCore.slnx -c Release            # 打包（输出到 nuget/，构建时不再自动打包）
```

首次部署若需要建表与种子数据，把 `appsettings.json` 的 `Security:InitDB` 置为 `true`（默认 `false`）。

宿主启动后：接口在 `/api/{Controller}/{Action}`，可选后台管理界面在 **`/admin`**（租户区 `/admin/**`、平台区 `/admin/plat/**`，
见下文「后台管理界面」）。界面是独立可选包 `BaseCore.Admin`，不引用它时 `Program.cs` 里删掉两行接线即可。

### 演示账号（测试阶段）

`appsettings.json` 的 `Security:InitDemoAccounts` 为 `true` 时，启动会幂等补齐以下账号（不覆盖已有密码）：

| 账号 | 密码 | 身份 | 登录接口 |
| --- | --- | --- | --- |
| `tenantadmin` | `Tenant@2026` | 租户用户（默认租户 `DEFAULT`，租户管理员） | `POST /api/Auth/Login`（需传 `TenantId: "DEFAULT"`） |
| `platadmin` | `Plat@2026` | 平台管理员 | `POST /api/PlatAuth/Login` |

生产环境请把 `InitDemoAccounts` 置为 `false`。

### 接口约定（重要）

- **一律 `POST`**：查询条件放在请求体里，不受 URL 长度限制，前端不需要记动词，也不会出现 405。
  唯一例外是 `FileController.Stream`（同时标 `[HttpPost]` 与 `[HttpGet]`）：`SYS_FILE.Url` 存的就是
  `/api/file/stream?fileKey=...`，而浏览器 `<img src>` / `<video src>` 只能发 GET。
- **参数一律用请求体类**：主键/集合/条件都包成 DTO（`IdRequest`、`IdsRequest`、`MstIdRequest`、`UpdsRequest<T>` 等），
  不把参数焊进路由段。允许的例外只有 `CancellationToken`、`IFormFile`、`FileController.Stream` 的 `fileKey`。
- 路由形态 `api/{Controller}/{Action}`（`DynamicApiControllerSettings` 开启 `KeepName` / `KeepVerb`，不强制小写，路由匹配不区分大小写）。
- 分页/查询请求体：`{ pageIndex, pageSize, all, queryParams: { filedParams: [{ filedName, filedValue, conditionalType, isDesc }] } }`；
  `filedName` 走实体列白名单（禁止 `Password` / `Salt` / `IsDeleted`），`tableAs` 一律 400。
- 自检项目 `BaseCore.SelfTest` 会扫描所有控制器强制以上约定（动词、参数类型、DTO 继承关系）。

### 授权约定

- 平台接口（`Plat*` 控制器）只接受平台身份令牌，租户令牌访问一律 403（`Security:UsePlatApiIsolation`）。
- 接口级权限码格式为 `控制器:动作`（如 `sys_user:list`、`sys_role:add`），与登录缓存中的权限集合比对；超级管理员放行（`Security:UsePermissionCodeCheck`）。
- 不参与权限码校验的控制器由 `Security:PermissionCheckSkipControllers` 指定（默认 `Auth`、`PlatAuth`、`Captcha`）。
- 会话有效性以 Redis 登录缓存为唯一权威来源（`LoginCache:{TenantId}:{UserId}:{DeviceType}`），在线表 `SYS_ONLINE`
  只用于在线统计与审计；鉴权管道**不再逐请求回查数据库**。
- **令牌类失败一律回 401**（`授权已失效，请重新登录` / `无效的Token，请重新登录` / `Token已过期，请重新登录`），
  不再用 `Oops.Oh`（那是 400/500 业务异常，界面客户端只看状态码决定“要不要弹窗跳登录页”，拿不到 401 就只会显示一行红字）。
  界面侧 `UiApiClient.IsTokenRejected` 同时兜 401 与“403/400/500 + 关键词”，命中即 `SessionEvents.Expired` → 弹窗 + 5 秒跳登录页。

### 验证码

零第三方依赖实现（`BaseCore.Dependencies/Comm/CaptchaGenerator.cs`：5x7 点阵字模 + 手写 PNG 编码），
缓存落在 Redis 独立库 `CaptchaDb = 2`，校验一次即销毁（防重放）：

| 接口 | 请求体 | 返回 |
| --- | --- | --- |
| `POST /api/Captcha/Get` | `{ width, height, codeLength }` | `{ captchaId, base64Image, expiresInSeconds }`（`base64Image` 可直接放 `<img src>`） |
| `POST /api/Captcha/Verify` | `{ captchaId, code }` | `true` / `false` |

配置项：`Redis:CaptchaDb`（默认 2）、`Redis:CaptchaExpirySeconds`（默认 120）、`Redis:CaptchaKeyPrefix`（默认 `Captcha:`）。
两个接口都是 `[AllowAnonymous]`，不参与权限码校验。

### 文件服务

`BaseCore.File` 提供统一的上传 / 下载 / 访问地址能力，存储后端可插拔：

- 内置 `Local`（本地磁盘，默认）与 `Minio`（S3 兼容），扩展阿里云 OSS、华为云 OBS 只需新增 `IFileStorageProvider` 实现并在 `FileStorageProviderResolver` 登记。
- **界面上的“存储方式”显示具体名称，不是数字**：`FileStorageProviderEnum` 的值是 `Unspecified=0 / Local=1 / Minio=2 / AliyunOss=3 / HuaweiObs=4`，
  每个值都带 `[Description]`（跟随服务端配置 / 本地磁盘 / MinIO 对象存储 / 阿里云 OSS / 华为云 OBS），字段元数据据此生成下拉候选，
  列表单元格也按候选翻译。页面规格里**不要再写** `0=Local,1=Minio` 这种与序号对不上的内联候选——那是“库里存 2、界面直接显示 2”的根因。
  另外 `UiController.FindEntityType` 现在会扫 `ModelAssemblyLoader.GetModelAssemblies()`（所有 `*.model.dll`），
  所以 `BaseCore.File.Model` 里的 `SysFile` 也能拿到枚举说明，不再只有 `BaseCore.DBCore.Model` 的实体才有候选。
- 元数据落 `SYS_FILE` 表，按租户隔离；上传流式计算 SHA256 并校验大小 / 扩展名；`IsPublic=false` 的文件匿名访问返回 401。
- 配置在 `appsettings.json` 的 `FileStorage` 段（`Provider`、`MaxSizeMB`、`AllowedExtensions`、`UrlExpireSeconds`、`Local`、`Minio`）。
- 接口（全部 POST，`FileController`）：`/api/File/Upload`（multipart）、`/api/File/Download`（`{ id }`）、
  `/api/File/Stream?fileKey=`（GET + POST）、`/api/File/List`、`/api/File/Get`（`{ id }`）、`/api/File/Del`（`{ ids }`）、`/api/File/GetUrl`。
- 本机自测 MinIO：

  ```powershell
  $env:MINIO_ROOT_USER='Admin'; $env:MINIO_ROOT_PASSWORD='Admin1234'
  F:\136147\Minio\minio.exe server D:\minio-data --address :9000
  # 切换后端：FileStorage:Provider=Minio（或上传时传 provider=Minio），Endpoint 指向 http://localhost:9000
  ```

### 打包规范（双包：框架包 + 界面包）

- **框架包** `BaseCore.<version>.nupkg`：`lib/net10.0/` 下放 **16 个**自有程序集（`BaseCore*.dll` + 同名 `.xml`）。
  - 这 16 个是各模块程序集：`BaseCore.Base/Core/DBCore/File/Redis` 各层 + `BaseCore.Dependencies`。
  - **不含宿主 `BaseCore.dll`**（`Microsoft.NET.Sdk.Web` 产物，带 `Main`，对下游无意义，且会把宿主配置项带进依赖方）。
  - `BaseCore.Redis.Application` 目前是空壳项目（没有控制器，也没有被任何项目引用），不会被复制到宿主输出目录，所以**不在包里**。
- **界面包** `BaseCore.Admin.<version>.nupkg`（可选）：Razor 类库（`Microsoft.NET.Sdk.Razor`），包含
  - `lib/net10.0/BaseCore.Admin.dll` + xml；
  - `staticwebassets/app.css` 与 `build/ + buildTransitive/ + buildMultiTargeting/` 下的 StaticWebAssets props —— 下游引用后会被 SDK 自动挂成 `_content/BaseCore.Admin/**` 端点，**不需要手工拷贝任何静态文件**；
  - 包依赖：`BaseCore`（同版本）+ `BootstrapBlazor 10.7.1` + `BootstrapBlazor.FontAwesome 10.0.1`。
- 其余 `BaseCore.*` 模块项目全部 `IsPackable=false`；Furion 系列与 SqlSugar 作为**包依赖**由使用方还原（依赖清单写死在 nuspec 中；模块 csproj 里的 PackageReference 已汇总进 `BaseCore.nuspec`）。
- 出包走自定义 nuspec（`BaseCore/BaseCore.nuspec`、`BaseCore.Admin/BaseCore.Admin.nuspec`）：SDK 自动生成的依赖清单会为每个 `ProjectReference` 写一条包依赖，而子项目已不出包；
  且 `BaseCore.csproj` 里不能加 `PackageReference Include="Furion"`（源码项目与包同名程序集会互相顶掉，报 `CS0246`）。
- `IncludeSymbols=false`（nuspec 模式下开符号包会报 `NU5005`），因此本仓不产出 `.snupkg`。
- 构建不再自动打包（`GeneratePackageOnBuild=false`），需要包时显式执行 `dotnet pack BaseCore.slnx -c Release`。
- 打包会因“输入太新”跳过 `GenerateNuspec`：改 nuspec/csproj 后先删掉旧的 `.nupkg` 再 pack。

### 后台管理界面（可选包 `BaseCore.Admin`）

宿主接线只有两行（`Program.cs`）：

```csharp
builder.Services.AddBaseCoreAdmin();   // 注册会话、HttpClient、认证方案、Razor 组件
app.MapBaseCoreAdmin();                // 挂 /admin 页面、登录登出端点、静态资源与区域守卫
```

- 两套管理区：租户区 `/admin/**`（首页、用户、角色、菜单、组织、租户、系统配置、数据字典、流水号、文件、日志），
  平台区 `/admin/plat/**`（首页、租户列表、租户审核、管理员、平台角色、平台菜单、平台配置）。
  由登录身份决定进哪个区，越区访问跳 `/admin/denied`。
- 令牌不出服务端：浏览器只拿 HttpOnly Cookie（`BaseCore.Admin.Session`），真实 JWT 存 Redis 的 `UiSession:{sid}`，
  由 `TokenFromSession` 逻辑在服务端注入 `Authorization: Bearer`，响应头里的新 token 会自动回写实现无感续期。
- 界面**不直接注入** `ISys*Service`/`ISqlSugarClient`：框架的租户过滤依赖 `App.HttpContext`，交互式渲染阶段没有 HttpContext，
  直接查库会跨租户泄漏；所有数据都走一次 HTTP API（`/api/{Controller}/{Action}`），鉴权与租户过滤回到原管道里做。
- 页面级授权用中间件（`MapBaseCoreAdmin` 内的区域守卫），不是组件上的 `[Authorize]`：Razor 组件不允许指定认证方案，
  且 Furion 的授权处理器会在组件策略求值时参与统一响应。
### 后台界面功能与业务规则

界面是「通用 CRUD 面板 + 每页一段字段声明」的形态：`Components/Shared/EntityCrud.razor` 负责搜索、翻页、
新增/编辑弹窗、两段式删除确认与行内操作按钮，各页面（`Components/Pages/Sys/*.razor`、`Pages/Plat/*.razor`）
只声明 `Fields` / `FormFields` / `LabelSpecs` 三组字符串规格。

- 左侧菜单可折叠：父节点点击即收起/展开（`NavMenuState` 记“被收起”的节点，跨页面导航保持）。
- 字段规格 `名称|标题|类型|选项|必填|来源`，例如：
  - `roleIds|角色|multiselect|||SysRole:id:name` —— 多选框，候选项来自 `POST /api/SysRole/List`（值字段:文本字段）。
  - `mstId|上级菜单|select|||SysMenu:id:name` —— 下拉框，候选项同样来自接口。
  - `status|状态|select|1=正常,2=禁用|required` —— 静态选项 + 必填。
- 未动过的多选字段不提交（后端把 `null` 当“不改关联”，空数组才是“清空关联”）；保存/删除失败会把按钮解锁并显示后端消息。
- **登录页两种模式**：租户模式可用下拉选租户（`POST /api/Ui/Tenants` 拉启用/试用中的租户，`Ui:AllowTenantSwitch=false` 时退回手填编码）；
  平台模式不出现租户输入框。
- **字段类型由实体元数据决定**：`POST /api/Ui/Fields`（body `{"entity":"SysUser"}`）反射实体列 → 枚举列渲染成下拉（选项来自枚举 + `ColumnDescription`）、
  `bool` 列渲染成启用/禁用开关、必填与 `maxLength` 跟随 `SugarColumn`。页面规格里没写类型的列自动套用元数据，写了就以页面为准。
- **图标字段**：规格写 `icon|图标|icon`（`Sys/Menu.razor`、`Plat/Menu.razor` 的 `Columns` 与 `EditFields` 里各一处）。
  列表里渲染成真正的字体图标（`<i class="fa-solid fa-house">`，`td.bc-col-icon`），编辑弹窗里是「图标选择器」：
  点预览块（`.bc-icon-trigger`，显示当前字形 + 类名 + `▾`）弹出**绝对定位浮层** `.bc-icon-popup`
  （`position: absolute`，不占表单流、不挤开下面的字段，点选后自动收起），浮层里是图标网格；同时保留一个
  下拉框用于兼容库里存着的自定义 class。候选来自 `Infrastructure/UiIconCatalog.cs`（约 52 个常用图标 + 中文说明，
  如「首页 / 主页」「仪表盘 / 看板」），库里已有的自定义 class 会以 `自定义：<class>` 追加进候选，避免编辑老数据被冲掉；
  只写短名（`fa-house`）时自动补 `fa-solid ` 前缀，留空则用 `fa-solid fa-folder`。
- **表格能力**：点表头排序（`↑`/`↓`/`⇅`）、拖表头右边缘调列宽（`wwwroot/grid.js` 的 `window.bcGrid`）、
  「列设置」以**弹窗**形式（`.bc-column-modal`）逐列设置：是否显示、**列显示名称**、顺序（↑ ↓）、**宽度 px**（留空=自动，40~800）。
  这些偏好都按「用户 + 控制器」持久化到 `SYS_USER_GRID_PREF`（`UserId`/`PageKey`/`ColumnsJson`/`SortField`/`SortDesc`/`PageSize`，
  由 `POST /api/UiGrid/Pref`、`POST /api/UiGrid/SavePref` 读写），换浏览器/重登仍在。
  列名存进 `ColumnsJson` 里每条偏好的 `Title`（`UiColumnPreference.Title`，空=用页面声明的默认标题，`EntityCrud.TitleOf`）。
  全量列清单来自组件参数 `Fields`（`EntityCrud._fieldCatalog`），**不随显隐收缩**——
  否则隐藏一列之后它就从弹窗里消失、再也勾不回来（早期实现的 BUG，已修）。
  旧库升级时这张表由 `DBInit` 的增量建表自动创建（`CodeFirst.InitTables(typeof(SysUserGridPref))`），
  后续新增的 `PageSize` 列也由 CodeFirst 增量补上——因此该列声明成**可空** `int?`：
  否则 PostgreSQL 执行 `ADD COLUMN ... int4 NOT NULL` 时，存量行没有值会直接报 `23502: column "pagesize" contains null values`。
- **枚举筛选**：工具栏按实体字段的枚举自动出现下拉（`EntityCrud.FilterFields()`，数据源是 `POST /api/Ui/Fields` 返回的 `Options`，如用户状态的「未审核 / 正常 / 禁用 / 锁定」），
  选中即按等值条件重查（`conditionalType = 0`），「清除筛选」一键还原；内联候选值（规格第 4 段的 `0=正常,1=禁用`）同样进下拉。
- **表格高度与列宽上限**：单表页面的网格不再写死高度，而是**吃满内容区剩余高度**——
  `.bc-content` 是 flex 列容器，`.bc-page` 与 `.bc-table-wrap` 各自 `flex: 1 1 auto`（`min-height: 220px` 兜底），
  于是行数少时分页贴在内容区底部、行数多时网格内部滚动，屏幕变高也不会在网格下面留一大片空白。
  表头 `position: sticky` 常驻；分页器右侧有「每页 10 / 15 / 30 / 100 / 200 条」下拉（`EntityCrud.AllowPageSize`，默认开启，默认 15 条），
  选择结果存进 `PageSize` 列。需要自定义高度时给 `EntityCrud` 传 `TableHeight`（主子表内部传 `"100%"`）。
  单元格内容默认**自动宽度上限 500px**（`.bc-cell` 的 `max-width`，超出省略号、悬停看全文）：
  `table-layout: auto` 下列宽会跟着最长的行内容无限变宽，所以截断放在单元格内层；
  在「列设置」里手工填了宽度（最大 800px）就把内层 `max-width` 改成该列宽（`EntityCrud.CellMaxStyle`），
  因此**手动设置可以超过 500px**，自动分配才限制在 500px。
  拖列宽时同时写 `<col style="width">`（偏好来源，刷新后据此还原）和表头 `min-width`：表格是 auto 布局，
  只改 `<col>` 的宽度浏览器不会采纳（实测设 186px 仍按 94px 渲染），`th` 的 `min-width` 才真正约束渲染宽度。
- **网格排版**：表格字号 `.84rem`（约 13.4px，比正文小一档）、`line-height: 1.45`；表头 `padding: .55rem .7rem`、
  单元格 `padding: .45rem .7rem`（行高实测 39px），淡斑马纹 + 悬停高亮，末行去掉下边框；
  操作列按钮统一压到 `.78rem` / `.16rem .5rem`，不让按钮把行高撑起来；分页器字号与表格一致。
  「详情」弹窗是只读的（见下条），弹窗内不出现任何输入控件。
- **操作列「详情」**：每个网格的操作列都有「详情」按钮（`EntityCrud` 内置，无需页面配置），
  点开是只读弹窗，显示 `创建时间 / 创建人 / 修改人 / 修改时间`（时间统一格式化成 `yyyy-MM-dd HH:mm:ss`）。
  审计字段有两种存法：直接存名字（`createdBy`/`updatedBy`，多数实体是空串）或只存主键（`createdId`/`updatedId`）——
  **列表接口现在直接带回名称**：`BaseServiceT.GetPageListAsync` 分页后调 `FillAuditNamesAsync`，
  按 `CreatedId/UpdatedId` 批量查一次 `SYS_USER`（`ClearFilter` 只按主键精确取昵称，不返回其它字段），
  通过 `IAuditUserName.SetAuditNames` 回填到 `BaseModel.CreatedBy/UpdatedBy`；ID 为 0 或查不到就是空串，
  界面上不会再把主键当人名显示（前端仍保留 `POST /api/SysUser/Names` 作为兜底翻译与小缓存）。
- **用户管理「修改密码」**：用户管理、平台管理员两个页面的行操作里都有「修改密码」（`Components/Shared/ChangePasswordButton.razor`，
  弹窗输入新密码 + 确认，两次不一致/不足 6 位当场拦住），**只对平台管理员或租户管理员生效**：
  - 界面层按会话身份（`UiSession.IsPlatformUser` / `UiSession.IsSuperAdmin`）决定是否渲染按钮；
  - 服务层 `POST /api/SysUser/ChangePassword`（`SysUserService.ChangePasswordAsync`）再判一次：
    JWT 里**没有**“是否超管”的 claim（`TokenEnum` 只有 `IsPlatformUser`），超管身份只能按用户-角色关联现查
    （`IsTenantAdminAsync` 查 `SysRole.IsSuperAdmin`，与 `SysMenuService` 的做法一致）；
    目标用户必须在当前租户范围内（严格过滤），租户管理员不得改平台/超管账号的密码；只更新密码与 `UpdatedId/UpdatedTime` 三列。
    实测：普通租户用户调该接口返回 `403 只有平台管理员或租户管理员可以修改用户密码`，管理员改完新密码可登录、旧密码失效。
- **操作后列表自动刷新**：新增/编辑/删除成功后 `EntityCrud` 自己重拉列表；行内操作按钮改的是别的数据，
  所以页面用 `RefreshKey` 触发重拉（值一变就整页重新查询），树形页面再用 `AfterChanged` 让左侧树同步：
  - 租户审核 / 租户管理（`Plat/TenantAudit.razor`、`Plat/Tenant.razor`）：审核通过、禁用后按钮显隐与状态列立刻更新；
  - 流水号（`Sys/NumberRule.razor`）：「生成」后「最后号码 / 当前序号」两列立刻更新；
  - 菜单 / 平台菜单（`MenuTreePanel`）：新增、改名、删除后左侧树立刻刷新。
- **登录态续期**：界面调接口时除了 `Authorization: Bearer <accessToken>`，还会带上
  `X-Authorization: Bearer <refreshToken>`（Furion `JWTEncryption.AutoRefreshToken` 只认这个头）。
  续期成功时新令牌从响应头 `access-token` / `x-access-token` 回写到会话；401，或 403 且消息命中
  「令牌无效 / Token已过期 / 授权已失效」这类关键词时，会话立即失效并回登录页
  （普通的 403「禁止访问」是权限不足，不会把人踢下线）。
  注意**并发续期**：一个页面会同时发出多个请求，而刷新令牌是一次性的（Furion `JWTEncryption.Exchange`
  会把用过的刷新令牌加入黑名单），访问令牌一过期只有抢到的那个请求能换到新令牌。所以客户端拿到
  “令牌无效”时不会立刻清会话，而是先重读会话、用别的请求换到的新令牌重试一次（同一会话用一把
  `SemaphoreSlim` 串行重试），只有重试仍然失败才真的回登录页——否则用户会莫名被踢下线。
- **界面错误消息一律中文**：`AddControllers().AddJsonOptions(...)`、手写 401/403 响应、以及
  Furion 统一结果（`CustomUnifyResultProvider`）都用 `JavaScriptEncoder.Create(UnicodeRanges.All)` 序列化，
  所以接口报错不会再出现 `\u4EE4\u724C...` 这种转义（英文双引号仍会被转成 `\u0022`，属正常）。
  客户端解析也改成先解信封（`UiApiResult<JsonElement?>`）再转 `T`：泛型 `T? Data` 在 `T=bool` 时不是可空的，
  遇到 `"data":null` 会抛 `JsonException`，界面就会显示“接口返回非预期格式”。
- **品牌（名称 / Logo / 页脚 / 主色）存在独立表 `SYS_BRANDING` 里，可在界面里改**：一行 = 一套完整品牌，
  `Scope` 区分平台（0）/ 租户（1），平台行的 `TenantId` 固定写 `PLATFORM`、租户行写租户编码。
  平台端在「平台配置」页顶部的「界面品牌」面板维护（`POST /api/UiBranding/Load`、`POST /api/UiBranding/Save`，
  仅平台管理员），租户端在「租户配置」页维护（`POST /api/UiBranding/LoadTenant`、`POST /api/UiBranding/SaveTenant`，
  读当前租户）。**「平台配置」页现在只剩品牌面板，原来那张 `PLAT_CONFIG` 键值网格已经整块删掉**——
  品牌既然进了 `SYS_BRANDING`，留着键值网格只会让人以为品牌还在表里。保存后 `POST /api/Ui/Profile` 立即返回新值，登录页标题、侧栏品牌、浏览器 `<title>`、页脚全部跟着变；
  外壳（`Components/Layout/MainLayout.razor` 的 `LoadBrandAsync()`）**按登录身份取行**：租户身份走
  `UiBrandProvider.GetForTenantAsync(Session.TenantId)` 读本租户行，平台身份读平台行——只读平台行会让租户管理员改完自己的配置后侧栏还显示平台名称。
  回落规则：平台侧未配置回落 `appsettings` 的 `Ui:*`；**租户侧未配置只回落 `appsettings` 的默认值，不再沿用平台配置**。
  旧版本散落在 `SYS_PLAT_CONFIG` / `SYS_CONFIG` 里的 `ui.title` 等四行键值，启动时由 `DBInit.MigrateBranding`
  一次性合成一行迁入本表并删掉旧键值行（幂等：表里已有数据就跳过）；手工建表脚本见 `sql/20261102_sys_branding.sql`。
- **菜单管理 / 平台菜单是左右结构**：`Components/Shared/TreeDetailPanel.razor` 是通用「左树 + 右列表」组件
  （菜单、组织、数据字典共用），左边是带图标、可折叠的树（菜单页用 `TreeExcludeField="type"` 把按钮挡在树外），
  选中父节点后右边列表只显示它的直接下级（`EntityCrud.FixedFilters` 固定 `mstId`）；新增/编辑的「上级」是下拉框，
  候选项只列菜单/页签（来源规格写成 `SysMenu:id:name:type!=2`，即 `类型 != 按钮`）。`AllowTreeEdit="true"` 时
  树头会多出「新建 / 编辑 / 删除」——数据字典的**字典类型**就是靠它在树侧维护（右侧面板只管字典项）。
- **角色的显示与回填**：平台「管理员管理」点「角色」按名称显示已分配角色（`POST /api/PlatUser/GetRoles` + 角色名映射），
  编辑弹窗的角色多选会预先勾上已分配项（`MultiValueProvider`，租户侧走 `POST /api/SysUser/GetRoles`）。
- **动态查询的条件值按列类型绑定**：`BaseSearchExtensions.ToConditionalModels(search, typeof(TQuery))` 会把请求体里的
  字符串值转成列的真实类型（`CSharpTypeName`）再绑定参数。没有这一步时数字列会拼成 `numeric = text`，
  PostgreSQL 直接报 `42883`，界面只能看到“暂无数据”。同时模糊查询只对文本列生效，对数字/日期列的 `LIKE` 会被忽略。

各实体的增删改规则（服务层钩子实现，界面直接复用）：

| 实体 | 规则 |
| --- | --- |
| 用户 | 账号与初始密码必填；密码 PBKDF2 加盐哈希后落库（界面新增的用户可直接登录）；账号/用户名/邮箱/手机号只对**非空**值查重；自动写角色关联（`SYS_ROLE_USER`，平台管理员写 `SYS_PLAT_ROLE_USER`）与租户关联（`SYS_TENANT_USER`）；禁止删除当前登录用户与内置超级管理员；平台用户固定 `TenantId=PLATFORM` |
| 系统配置 / 平台配置 | 编码必填且唯一；若同编码的行曾被软删除，因为唯一索引已改成“只约束未删除行”（见下方“软删与唯一索引”），可以直接新增同编码 |
| 角色 | 内置角色按**编码**判定（租户侧 `IsSys`、平台侧 `SUPERADMIN/AUDITOR/OPERATOR`，比较时**忽略大小写**——种子编码是大小写混合的 `SuperAdmin`，按大小写敏感比较会漏判、能建出重复编码）：平台内置角色禁改编码禁删（改名称时编码大小写保持库里原值，不会漂移成全大写），租户内置角色允许改名称/描述（用于纠正历史乱码名称），内置标记与角色类型始终以库里为准；名称同租户唯一；已被用户引用时禁止删除 |
| 用户（租户侧） | 由租户管理员新增/修改的用户强制归属本租户（`TenantId` 取自登录身份、`UserType` 固定租户用户），非平台身份改不出来 |
| 组织 | 自动计算 `OrgLevel`/`OrgPath`；禁止把上级指向自己或自己的后代；有下级组织或有用户时禁止删除；界面是**左右结构**（左树=组织架构，右侧只列当前组织的直接下级，新增时上级自动带成当前选中节点） |
| 菜单 | 编码必填唯一、上级必须存在；目录/页签不写权限码，按钮缺权限码时自动补 `{code}:list`；有子菜单时禁止删除 |
| 流水号规则 | 编码转大写且唯一、位数 1~12、`DateFormat`（界面「日期段格式」）**留空 = 号码里不带日期**，不再按重置周期自动补默认格式（每日/每月/每年重置只负责让序号按周期归零，不带日期时跨周期号码会重复，要带日期就显式填 `yyyyMMdd` 或在前后缀里写日期占位符）；已生成过流水号后禁止修改编码。**前缀/后缀支持 .NET 日期占位符**：`{格式}` 按生成时刻用 `DateTime.ToString(格式, InvariantCulture)` 替换，占位符里写几个格式字符就输出几位（如 `{yyyyMMdd}` → `20261101`、`{yyyyMMddHHmm}` → `202611011430`、`{yyyyHHmm}` → `20261430`（14:30）/ `20262317`（23:17）、`{yyMMdd}` → `261101`、`{yyyy年MM月}` → `2026年11月`），常用字符：`yyyy` 四位年、`yy` 两位年、`MM` 月、`dd` 日、`HH` 24 小时制时、`mm` 分、`ss` 秒；格式写错或空占位符在保存前就被拦下（`{前缀}里的日期占位符 {xxx} 不是合法的 .NET 日期格式！`）；前后缀里已经有日期占位符时，中间的 `DateFormat` 日期段自动让位（否则同一个日期会出现两遍）；`POST /api/SysNumberRule/Preview` 可先看示例号码，不占用 Redis 序号 |
| 流水号并发（`POST /api/SysNumberRule/Generate`） | 双层保护：接口层 `[DlsTranLock(..., Tran = true, Wait = true, WaitMilliseconds = 100)]` 让同一规则的并发调用**排队**（最多 50×100ms≈5 秒，真等不到才回 409「流水号正在生成中，请稍后再试」），服务层再挂一次 `DlsTranLock` + Redis 原子 `INCRBY`。Redis 计数键 `number:seq:{tenant}:{code}:{datePart}`。两个真实踩过的坑：①`ResetTypeEnum.None` 的 TTL 是 0，而 **Redis `EXPIRE key 0` 等于立刻删键**，早期 Lua 会因此每条请求都从 1 开始（号码重复），现在 Lua 只在 `ttl > 0` 且 `TTL < 0` 时补设过期；②接口层锁不开 `Wait` 时并发会立刻 409（20 并发只成功 3 个）。实测 20 并发：20 个号码全成功、唯一且连续不跳号 |
| 租户 | 平台端负责新增/审核/禁用/删除；启用自动补一年到期时间，试用补 30 天试用期，禁用/过期/注销必须填原因；只有编码为 `PLATFORM` 的自身租户禁止删除（注意不能拿 `TenantId == "PLATFORM"` 判断，平台新建的租户 `TenantId` 就是 `PLATFORM`）；租户下还有用户时禁止删除；租户侧「租户管理」只维护本租户资料（不可新增/删除） |
| 租户审核页（`/admin/plat/tenant-audit`）与租户管理页（`/admin/plat/tenant`） | 按状态决定按钮：「审核通过」只在**待审核**（status=0）行出现，已启用的行不再显示（Plat/Tenant.razor 的 RowActions 也加了同样的 StatusOf(row) == TenantPending 判断）；「禁用」在**已禁用**行隐藏；禁用走页内弹窗且**原因必填**（前端先拦，后端 `UpdCheckBeforeAsync` 也要求 `StatusReason`，否则报 `更新前检查失败！,禁用/过期/注销租户必须填写原因！`） |
| 租户列表 / 平台用户 | 平台管理员列表只列 `TenantId=PLATFORM` 的用户；租户侧用户列表由 `SysUserController.List` 传 `withTenant:true` 走**严格租户过滤**（空 `TenantId` 的全局行=平台账号不会出现），`SysUserService.GetPageListAsync` 对非平台身份再加一道 `UserType != PlatformAdmin && != SuperAdmin` 兜底——否则租户管理员能看到 `admin/guest/platadmin` |
| 数据字典 | 左右结构：左树=字典类型（`SYS_PARAM_TYPE`，可在树头「新建/编辑/删除」维护），右侧只列当前类型下的字典项（`SYS_PARAM` 按 `mstId` 过滤），新增时「所属类型」自动带成当前选中类型 |
| 日志（`API_ACCESS_LOG`） | 表结构与实体字段对齐由 `DBInit` 的增量块补齐（`CodeFirst.InitTables(typeof(ApiAccessLog))`）；老库可手工执行 `F:\136147\BaseCore\sql\20261101_api_access_log.sql`。缺 `method/path/statuscode/durationms/clientip/usercode` 时列表直接报 `42703: column "method" does not exist` |
| 界面品牌（平台 / 租户） | 独立表 `SYS_BRANDING`，一行一套品牌：`Scope` 0=平台 / 1=租户，`TenantId` 平台行 `PLATFORM`、租户行写租户编码。平台侧 `POST /api/UiBranding/Load|Save`（仅平台管理员），租户侧 `POST /api/UiBranding/LoadTenant|SaveTenant`（取当前租户）。列：`title`(100)、`logo`(500)、`footer`(200)、`primarycolor`(50)，超长截断。平台侧未配置的项回落 `appsettings` 的 `Ui:*`；**租户侧未配置的项只回落 `appsettings` 默认值，不再沿用平台配置**。`POST /api/Ui/Profile`（可选 body `{tenantId}`）供登录页按租户取品牌，返回 `FromTenant/TenantCode` |

**界面结构规则（新增页面必须照此实现）**

- **主子表 = 上下结构**：用 `Components/Shared/MasterDetailPanel.razor`，上半主表、下半子表，各占当前区域高度的 50%
  （`.bc-master-detail` 用 `grid-template-rows:1fr 1fr`）。点主表某一行 → 子表按 `DetailParentField`（默认 `mstId`）等值过滤并自动重查；
  子表**没有搜索框**（`AllowSearch="false"`，范围已由选中的主表行限定），但**保留分页**；未选中主表行时子表不查数据，
  只显示“在上半部分选中一行后，这里显示它的明细。”。
- **单表 = 占满内容区剩余高度**：`.bc-content` 是 flex 列容器，`.bc-page` 与 `.bc-table-wrap` 各自 `flex: 1 1 auto`
  （`min-height: 220px` 兜底），于是网格吃掉除页头/工具栏/分页之外的全部高度：行数少时分页贴底、行数多时网格内部滚动，
  既不撑出界面，也不在网格下面留大片空白；表头 `position: sticky` 常驻。
  需要自定义高度时给 `EntityCrud` 传 `TableHeight`（如主子表内部传 `"100%"`）。
- **根部是 `.bc-card` 的列表页必须带 `.bc-grid-card`**：`.bc-content` 只给 `.bc-page` / `.bc-tree-manage` / `.bc-master-detail`
  这几类**直接子节点**分配剩余高度，普通 `.bc-card` 的高度由内容决定，把网格塞进普通卡片里就会出现「分页条紧贴数据行、
  网格下面一大片空白」。所以凡是根节点写成 `<div class="bc-card">`、里面自带工具栏 + `.bc-table-wrap` + `.bc-pager` 的页面，
  卡片必须同时带 `bc-grid-card`（`<div class="bc-card bc-grid-card">`），由 `app.css` 的
  `.bc-content > .bc-card.bc-grid-card{flex:1 1 auto;min-height:0}` 把它接进同一条 flex 链。反例：2026-11-06 之前的「在线用户」页
  （`Components/Shared/OnlineUsersView.razor`，被 `Plat/Online.razor`、`Sys/Online.razor`、`Plat/BaseData/Online.razor` 三处复用）
  就是普通 `.bc-card`，因而网格没贴底。只放一段表单/说明、不放网格的卡片**不要**加 `bc-grid-card`。
- **列宽上限**：单元格内容默认自动截断在 **500px**（`.bc-cell` 的 `max-width` + 省略号，`title` 悬停看全文）；
  在「列设置」里手工填了宽度（40~800px）就以该宽度为准，**手动可以超过 500px**（`EntityCrud.CellMaxStyle`）。
- **内容区页签**：`Components/Layout/NavTabBar.razor` + `Infrastructure/UiTabService.cs`。布局订阅
  `NavigationManager.LocationChanged` 收集访问过的路由成页签，支持切换、关闭单个、关闭其他、关闭全部；
  首页页签不可关闭且默认就在。页签是**界面状态**（Scoped，随电路存活），刷新页面后只保留首页。
- **主色**：`SYS_BRANDING.primarycolor` 通过布局注入 CSS 变量 `--bc-primary` / `--bs-primary`（含 `-rgb` 变体）实时生效，
  平台配置页与租户配置页都用 `<input type="color">` + 手动输入框 + 色块/按钮预览；非法值（非 7 位 `#RRGGBB`）回落默认蓝 `#0d6efd`。
- **图标字段**：`Kind == "icon"` 的字段在表单里是“大号预览 + 类名 + 选择图标”面板（`UiIconCatalog.All` 网格，
  点一下就回填并收起），同时保留下拉框以兼容库里已有的自定义类名；列表单元格只渲染字形。
- **页面说明一律收成感叹号浮层**：`Description` 不要再直接铺成标题下的 `<p>`。`EntityCrud` 标题区已改用
  `Components/Shared/InfoHint.razor`（`<InfoHint Text="@Description" />`：1.15rem 圆形「!」按钮 + 点开才显示的
  `.bc-info-pop` 浮层，测试用 `data-info-toggle` / `data-info-pop` 定位），手写页面 `Plat/Config.razor`、
  `Sys/TenantConfig.razor`、`Sys/File.razor` 同样换成了 `InfoHint`。标题统一包在 `.bc-page-titles`（单行、不换行），
  以前流水号那种长说明会把标题栏右侧按钮挤到第二行，现在不会了。
- **左侧导航刷新**：导航树是登录时按 `/api/PlatMenu/MyMenus`（或 `SysMenu/MyMenus`）拉到服务端会话里的缓存。
  为了“删掉/改名/新增的菜单刷新页面就能看到”，布局每次初始化都会重拉一次并回写会话；
  菜单类页面（`SysMenu` / `PlatMenu`）在树或列表里增删改成功后还会通过 `UiSessionEvents.MenusChanged` 广播，
  布局收到后立刻重拉，**不用退出重登**。
- **登录态失效**：`UiApiClient` 在重试后仍被判定令牌无效时，除了清本电路的会话缓存，还会通过
  `Infrastructure/UiSessionEvents.cs` 广播一次“已失效”。布局收到后弹窗提示 + 5 秒倒计时，倒计时结束
  `forceLoad` 跳登录页（避免并发请求各弹一层窗）。登录页用 `wwwroot/login.js` 把上次选的 **模式 + 租户** 存进
  `localStorage`（键 `bc.login.last`），下次进来直接回填。
- **内部 Socket（SignalR）**：`Infrastructure/InternalSocket/` 四个文件 —— `InternalSocketHub`（`[Authorize]`，映射在
  `/admin/hub/internal`，读取 Cookie 身份里的 `TenantId`/`UserId`，缺失即断开）、`InternalSocketRegistry`（进程内在线登记，
  多实例部署时换成 Redis 广播）、`InternalSocketNotifier`（`KickUserAsync`/`BroadcastAsync`/`SendToUserAsync`）、
  `InternalSocketMessage`。前端 `wwwroot/signalr.min.js`（@microsoft/signalr 8.0.7）+ `wwwroot/internal-socket.js`
  （`window.bcSocket`，自动重连 `[0,2000,5000,10000]`），布局首帧后连接。区域守卫对 `/admin/hub` 豁免“平台区/租户区”比对
  （仍要求已认证），否则平台管理员访问会被判越区跳 `/admin/denied`。
- **单点登录（可开关）**：租户级开关存 `SYS_CONFIG` 的 `sys.singleLogin`（`UiTenantSettingController` 的
  `Load`/`Save`，`Load` 无行时会自动补一行 `value=false`，所以在「系统配置」网格里也能直接看到/编辑）。
  开启后，同一租户账号在新设备登录成功时，登录端点用 `InternalSocketNotifier.KickUserAsync` 给旧连接推
  `forceLogout`，旧页面弹「登录状态已失效 / 账号已在其它设备登录」并 5 秒后跳登录页。界面在「租户配置 → 功能开关」维护。
  注意：同 IP 再次登录会命中 `LoginSessionHelper.TryReuseSessionAsync` 直接复用旧令牌（不会挤号），
  验证“旧令牌失效”要先清 Redis 登录缓存库（`SELECT 1` + `FLUSHDB`，见 `Test/ui-cdp-m10078.mjs`）。
- **登录验证码**：框架侧 `POST /api/Captcha/Get` 出图（4 位点阵 PNG，明文存 Redis **db2** 的 `Captcha:<id>`，
  120 秒过期、校验一次即失效），`POST /api/Captcha/Verify` 校验。**校验点放在界面登录端点**
  `/admin/api/login`：`/api/Auth/Login`、`/api/PlatAuth/Login` 是程序调用的内部接口、没有浏览器可展示验证码，
  所以不加必填校验（否则所有脚本化登录与既有 12 套 CDP/API 回归全挂）。登录页 `Login.razor` 渲染验证码图
  （`data-captcha-image`）+ 输入框（`name="captcha"`）+ 隐藏域 `name="captchaId"`，点图或「换一张」重新取图；
  缺验证码 → `/admin/login?error=验证码不能为空，请重新输入。`，校验不过 → `…?error=验证码错误或已过期，请重新输入。`
- **登录验证码开关（「系统配置」页）**：开关存 `SYS_CONFIG` 的 `sys.loginCaptcha`（`UiLoginSettingController` 的
  `Load`/`Save`，界面在 `/admin/sys/config` 顶部「登录安全」卡片，checkbox 功能开关样式，含「重新读取」与
  “当前沿用平台配置”提示）。解析顺序：**本作用域行 → 平台行（`tenantid='PLATFORM'`）→ `Security:LoginCaptcha`
  → 默认开启**；租户自己的行只影响该租户的登录页。登录端点读开关走匿名接口 `POST /api/UiLoginSetting/Resolve`
  （`{ "tenantCode": "DEFAULT" }`，平台登录传 null），因为 `BaseCore.Admin` **不引用 `BaseCore.Base.Application`**
  （只引用 `BaseCore.DBCore.ViewModel`），直接调 `UiLoginSettingController.IsCaptchaEnabledAsync` 会 `CS0234`。
  改完下一次登录即生效，不用重启；`sys.loginCaptcha` 行被删掉就回到 appsettings 默认值。
- **令牌续期（前后端各一层）**：访问令牌 10 分钟（`jwt.json` 的 `ExpiredTime`）。①界面侧 `UiApiClient`
  在会话 `ExpiresAtUtc` 距过期不足 2 分钟时先调 `POST /api/Auth/Renew`（`AuthService.Renew`：刷新令牌与访问令牌
  `f`/`e`/`s+l→k` 配对校验 → 换新 `jti` 重签 → 写回登录缓存 → **旧刷新令牌写入 `BLACKLIST_REFRESH_TOKEN:` 黑名单**，
  与 Furion `Exchange` 同一把键，所以旧令牌只能续一次）；②框架侧 `JwtHandler` 在 `AutoRefreshToken` 成功后
  **先 await 写登录缓存、再鉴权**（原来用 Furion 的 `onRefreshing` 同步回调异步写缓存，会和随后
  `PipelineAsync` 的 `cacheData.Token` 比对撞成偶发 401「无效的Token」）。`appsettings.json` 的
  `Redis:UserTokenRfTime` 由 10 改成 240（10 分钟一次、240 次 ≈ 40 小时；原来 10 次 ≈ 100 分钟必被强制下线，
  表现得就像“令牌不会自动刷新”）。
  **“很快令牌失效”的根因与修法（m12659）**：界面的每个 Blazor 电路/预渲染作用域各有一份 `UiSession` 内存副本，
  旧实现 `UiSessionAccessor.GetAsync()` 命中内存就直接返回，于是某个电路拿着「已被别的电路用掉的刷新令牌 +
  已过期的访问令牌」去续期 → `Renew` 401「刷新令牌已失效」→ 请求仍带过期访问令牌 → `AutoRefreshToken` 也失败
  （刷新令牌已在黑名单）→ 403「令牌无效，请登录后访问」→ 界面弹「登录状态已失效」。三处修法：①`UiApiClient`
  一律用 `UiSessionAccessor.GetFreshAsync()` 从存储读会话（不吃电路内陈旧副本，注意 `GetSessionIdAsync()` 必须
  把解析到的 id 缓存在字段里——`PersistentComponentState.TryTakeFromJson` 是“取一次就没了”）；②`AuthService.Renew`
  只有在**访问令牌已过期 + 刷新令牌在黑名单**时才拒（访问令牌还有效时多电路各拿一份副本是正常现象）；
  ③`JwtHandler.PipelineAsync` 判令牌无效时**不再 `DelLoginCache()`**（删缓存会把刷新那条路一起废掉，且任何人拿
  过期/伪造令牌来请求就能清掉别人的会话）。
- **导入导出（MiniExcel）**：基础表 `SYS_IMPORT_CONFIG`（实体名、工作表名、主/子表、判重字段、是否允许更新、
  子表挂靠字段与匹配列标题）+ `SYS_IMPORT_CONFIG_FIELD`（Excel 列标题 → 实体字段 + 必填 + 默认值），
  配置页 `/admin/sys/import-config`（`MasterDetailPanel` 上下结构）。接口在 `UiDataTransferController`：
  `Configs`/`Export`/`Template`/`Import`（**全部 POST**——自检不允许除 Stream 外声明 GET 动作，浏览器走
  `/admin/**` 代理）。模板/导出的文件名取 `ImportConfigRequest.Title`（页面把当前页标题当 `title` 传进来，
  例如「用户管理模板.xlsx」「数据字典-20261101143000.xlsx」），不传才退回配置名、再退回配置编码
  （见 `FileBaseName`），不要再回到“用表名/实体名当文件名”。**主子表永远在同一个文件里**：主表一个 sheet、
  子表一个 sheet（`ParentKeyTitle` 列挂父），页面传的是子表配置编码时会自动上溯到父主表配置
  （`EntityCrud.NormalizeTransferCode`：`Type=1` → 找 `Type=0 && Entity == ParentEntity` 的那条），所以字典项
  网格的「导出/模板」拿到的就是「字典类型 + 字典项」两页，而不是一张子表。
  **枚举列**由 `SYS_IMPORT_CONFIG_FIELD.Options` 声明（形如 `0=待审核,1=正常,2=禁用,3=锁定`，分隔符支持
  `, ， ; ；`、`=`/`:`）：导入时 Excel 里填中文名或枚举名都会换回存储值（`TryMapOption`），导出时值再翻回
  中文名（`LabelOfOption`）；`DefaultValue` 同样可以直接写中文名（如 `正常`）。主子表导入按
  `ParentKeyTitle` 列把子表行挂到主表；先整体校验再进事务，任一行出错全部回滚。三个容易踩的点：
  ①`Db.DbMaintenance.GetColumnInfosByTableName` 的 `DbColumnInfo.PropertyType` 是 **null**，列类型要靠
  `DataType` 反推（见 `ResolveClrType`），否则数字列被当文本给空串，PG 直接 `42804: column "usertype" is of type
  integer but expression is of type text`；②库上有默认值的 NOT NULL 列**不要写**，交给数据库（`sys_user.usertype` 是
  `DEFAULT 0`）；③导入 `SYS_USER` 必须补 `SYS_TENANT_USER` 关联，否则登录报“账户 X 无权限访问租户 默认”
  （界面新增用户走 `SysUserService.SaveTenantLinksAsync`，导入是自己拼 SQL，得自己补 `EnsureTenantUserLinksAsync`）。
  Excel 里的明文密码落库前用 `PasswordHelper.HashPassword` 哈希；`sys_user.status` 建议在配置里给默认值 `1`，
  否则导入账号登录提示“正在审核中”。**浏览器侧必须走代理端点** `/admin/api/transfer/{export|template|import}`：
  浏览器 Cookie 身份只对 `/admin/**` 生效，`/api/**` 只认 Bearer 令牌，直接 navigate/fetch `/api/...` 一律 401
  （代理端点用 `UiApiClient.DownloadAsync`/`PostFormAsync` 带会话令牌转发）。
- **导入导出入口（三处，别只加在一处）**：①任意网格页面只要实体在「导入配置」里有一条 `Type=0` 的主表配置，
  工具栏就自动出现「模板 / 导出 / 导入」（`EntityCrud.ResolveTransferCodeAsync` 按 `Entity` 名匹配，
  页面也可以显式给 `TransferCode`）；②「导入配置」页每条**主表**配置行上有「下载模板」（子表配置不给，
  它的工作表是跟主表模板一起产出的，单独下载只会得到一张没人能导入的表）；③数据字典页用 `TreeDetailPanel`，
  右侧字典项走 `TransferCode="sys_param_item"`、树上的字典类型走 `TreeTransferCode="sys_param"`，
  树的三个按钮单独占一行（`.bc-tree-transfer`）——树栏只有 300px，塞进标题行会把「新建/编辑/删除/刷新」挤换行。
- **租户资料页（`/admin/sys/tenant`）只能改联系方式**：菜单名与标题都是「租户资料」，编辑字段只留
  联系人/联系电话/联系邮箱/备注；租户编码、名称、状态、到期时间、数据库类型/连接串、独立域名、区域编码
  属于“开通信息”，只在平台端 `/admin/plat/tenant` 维护。服务层 `SysTenantService.UpdCheckBeforeAsync` 还有
  一道守卫：非平台身份（`App.User.HasClaim(TokenEnum.IsPlatformUser, "true")` 为假）改动上述字段直接报错
  （如「租户状态只能由平台管理员修改！」），否则待审核租户的管理员能把 `status` 从 0 改成 1，等于自己审核通过。
- **主子表页面默认选中第一行**：`MasterDetailPanel` 默认 `SelectFirstRowOnLoad=true`，主表首次加载成功后由
  `EntityCrud` 自动把第一行通过 `RowSelected` 抛上来（`_autoSelectedOnce` 只触发一次，尊重用户后续手动选择），
  于是刷新页面就能直接看到子表数据，不用先点一下主表。需要“不自动选”时给面板传 `SelectFirstRowOnLoad="false"`。
- **登录失败不整页刷新**：登录表单由 `wwwroot/login-submit.js` 接管（`window.bcLoginSubmit`）——拦截 submit 之后
  用 `fetch` 带 `X-Requested-With: fetch` 提交，服务端据此返回 JSON（失败 `{succeeded:false,message}`、成功
  `{succeeded:true,redirect}`；没有这个头就走原来的 302 重定向，保证脚本/表单模式仍可用）。失败时把消息写进
  页内 `[data-login-error-ajax]`，再调 `/admin/api/captcha` 换一张验证码、清空并聚焦验证码输入框；账号/密码
  保持用户输入的值——不会再整页刷新把输入全清掉（详情见 `.dsh` 规则之外的实现：`Login.razor` 的
  `data-login-form`/`data-login-error-ajax`/`data-captcha-image`）。
- **导入导出按钮可以按配置关闭**：`SYS_IMPORT_CONFIG.ShowButtons`（可空 bool，界面「显示导入导出按钮」列，
  null 视为显示）。页面匹配到配置后由 `EntityCrud.ApplyTransferVisibility` 决定 `EffectiveTransferCode`
  是否为空：主表看自己的配置，**子表也看自己的配置**（所以「字典类型」那条可以关掉，字典项网格照常给）。
  `TreeDetailPanel` 的树头那排按钮走 `ResolveTreeTransferAsync()` 单独查一次配置（`ShowTreeTransfer`），
  否则“关了按钮树头还在”会被当成没生效。演示数据里 `sys_param` 关、`sys_user`/`sys_param_item` 开。
- **导入结果提示与刷新**：`EntityCrud.ImportAsync` 的顺序是「先 `LoadAsync()` 重拉列表、再写 `_notice`」，
  而且 **`LoadAsync()` 成功分支里不要再清 `_notice`**（早期那句 `_notice = null;` 会把刚写好的导入提示立刻抹掉，
  表现就是“接口成功、界面没反应”）。`TreeDetailPanel.ImportTreeAsync` 导入成功后除了重拉树，还要用
  `_gridRefreshKey` 让右侧网格一起重拉。文件里**只有表头没有数据行**时后端返回 `succeeded=true、masterRows=0`，
  前端必须显式报「导入失败：文件里没有数据行（只有表头？请在表头下面填数据后再导入）。」——否则用户以为导入成功。
- **断线重连提示中文化**：`wwwroot/reconnect-zh.js`（`App.razor` 在 `_framework/blazor.web.js` 之后引入）。
  关键点：blazor.web.js 的重连浮层是 `host.attachShadow({mode:'open'})` 建的，英文文案（`Rejoining the server...`、
  `Rejoin failed... trying again in 25 seconds`、`Failed to rejoin.`、`Retry`/`Resume`）全在 **shadow root** 里，
  所以 ①`document.getElementById('components-reconnect-modal').textContent` **永远是空串**，读文案必须读
  `host.shadowRoot.textContent`；②在 light DOM 上加 CSS（想给 `#components-reconnect-modal` 加遮罩、或加
  `.bc-visible` 之类的类）**不可能生效**，框架自己的样式表就注入在 shadow root 里。脚本做法：`MutationObserver`
  盯 `document.body` 发现宿主 → 对 `host.shadowRoot` 再挂一个 `MutationObserver`（框架每秒改写倒计时也跟着翻），
  用 `TreeWalker(SHOW_TEXT)` 就地替换文本节点，倒计时文案用正则 `Rejoin failed... trying again in (\d+) seconds?`。

- **本机登录限流**：`appsettings.json` 的 `IpRateLimiting.GeneralRules` 对 `post:/api/auth/login` 限 10 次/分钟。
  连着跑全部 UI 套件时同一个 IP 会打到 `429 访问过于频繁`，脚本里要对 429 退避重试（`ui-cdp-m09784.mjs` 已加），
  否则会被误判成“登录失败/产品缺陷”。

**DTO 命名约定（`BaseCore.SelfTest` 会强制检查）**：只有“实体的读模型”才用 `*OutDto`，且**必须继承同名实体**
（这样实体加列自动进入契约，不用改 DTO）；查询条件用 `*SearchDto`、新增/修改用 `*SaveDto`。不是实体的返回模型
（如流水号预览 `NumberPreviewResult`、请求体 `NumberPreviewRequest`）**不要**起 `*OutDto` 名字，否则自检失败。

**软删与唯一索引**：`SYS_CONFIG`/`SYS_NUMBER_RULE`/`SYS_TENANT` 的 `code` 唯一索引必须建成**部分唯一索引**
（`... WHERE isdeleted = false`）。CodeFirst 默认建的是普通唯一索引，软删的行照样占着索引值，
于是“删掉一条再新增同编码”会直接撞 `23505 duplicate key`，而界面的查重（`NotDel`）又查不到冲突。
`DBInit.InitDBTable()` 启动时会调用 `EnsureSoftDeleteUniqueIndexes` 幂等修正（仅 PostgreSQL）；
老库也可执行 `F:\136147\BaseCore\sql\20261102_soft_delete_unique_index.sql`。

验证脚本统一放在 `F:\136147\BaseCore\Test\`（2026-11-03 从 `F:\136147` 根目录整体迁入 159 个脚本/日志，根目录只留非测试文件；
脚本之间用 `./ui-cdp.mjs` 相对导入，`node <脚本>` 在 `Test` 目录下直接跑即可；`ui-cdp-pages.mjs` 结尾会调 `sweepTestRows()` 按 `cdp` 前缀把自己造的行删干净（中途失败也不留残留——软删行仍占唯一索引，下次跑会撞 `23505`））。Windows PowerShell 5.1 / Node 直接跑，宿主先起在 `http://127.0.0.1:5199`：

**每次改动验证完必须清测试数据（R9，硬性）**：测试菜单（`SYS_MENU`/`PLAT_MENU`）、测试角色/用户/租户、字典类型与项、
流水号规则、测试配置行（`SYS_CONFIG` 的 `cdp*`/`ui.*`）、`SYS_USER_GRID_PREF`、测试时造的文件都要删掉；
**软删不算删干净**（软删行仍占唯一索引，下次新增同编码会撞 `23505`），必须硬删；清理后要查询复核并把计数写进汇报
（基线：平台菜单 30、系统菜单 46、用户 5、租户 2；系统菜单比早期多 1，是 2026-11-03 新增的「导入配置」功能菜单，
属产品数据不要删）。脚本自身负责清理：fixtures 开头重建、结尾删除；改了真实数据要还原。
回归既有 12 套 UI 脚本时宿主需要 `Security__LoginCaptcha=false`（这些脚本用表单直接 submit、拿不到验证码图）；
`ui-cdp-m10481.mjs` 与 `m10481-api-check.ps1` 会自己从 Redis db2 取码，验证码开启时也能跑。

| 脚本 | 内容 | 结果 |
| --- | --- | --- |
| `F:\136147\BaseCore\Test\ui-cdp-pages.mjs` | 12 个业务页的新增/编辑/删除（无头 Edge + CDP）；组织/字典/菜单按左右结构断言 | 35/35 |
| `F:\136147\BaseCore\Test\ui-cdp-newfeat.mjs` | 登录两模式、字段元数据（开关）、排序、列设置弹窗显隐/宽度持久化、列宽拖拽持久化 | 21/21 |
| `F:\136147\BaseCore\Test\ui-cdp-m06579.mjs` | 组织/字典左右结构（字典类型在树头新建）、日志页无 42703、租户用户列表隔离、租户配置读写与登录页品牌 | 23/23 |
| `F:\136147\BaseCore\Test\ui-cdp-m06448.mjs` | 左侧菜单字号/图标对齐、列设置弹窗与宽度 px 持久化、枚举字段筛选 | 20/20 |
| `F:\136147\BaseCore\Test\ui-cdp-brand-tree.mjs` | 品牌配置即时生效（含主色选择器）、角色名称显示与回填、菜单左右树与上级下拉 | 32/32 |
| `F:\136147\BaseCore\Test\ui-cdp-m04693.mjs` | 租户审核按钮按状态显隐、禁用原因必填、网格占满剩余高度与 sticky 表头、分页条数下拉与持久化、消息无 `\uXXXX` 转义 | 14/14 |
| `F:\136147\BaseCore\Test\ui-cdp-m06130.mjs` | 菜单图标列渲染与图标选择器回填、品牌保存后外壳即时生效、「立即刷新界面」整页重载、行内「生成」后列表自动刷新 | 24/24 |
| `F:\136147\BaseCore\Test\ui-cdp-m07365.mjs` | 内容区页签（切换/关闭/关闭全部/首页固定不可关）、主色选择器与按钮预览、流水号 `{yyyyMMdd}`/`{HHmm}` 占位符预览、租户配置默认值、菜单图标面板、登录失效弹窗 + 5 秒跳转 + 登录页记住上次选项 | 32/32 |
| `F:\136147\BaseCore\Test\ui-cdp-m08619.mjs` | 网格占满内容区剩余高度且分页贴底、删掉菜单后左侧导航立即/刷新后都不再显示、单元格自动宽度上限 500px 且手动 620px 生效；前置菜单/配置行由脚本自己写库准备并删除 | 15/15 |
| `F:\136147\BaseCore\Test\ui-cdp-m07979.mjs` | 平台配置页只剩品牌面板、图标选择改成绝对定位浮层（不挤开表单）并可选、租户管理「审核通过」仅待审核行显示、详情弹窗显示创建人/修改人名称（ID=0 显示空）、列表接口直接带回人名；待审核租户由脚本自己写库准备并删除 | 18/18 |
| `F:\136147\BaseCore\Test\ui-cdp-m08914.mjs` | 流水号 `{yyyyHHmm}` 只展开 8 位、20 并发生成号码唯一连续、左树头四个按钮不换行、列设置取消显示后行仍可勾回、列显示名称可改并持久化 | 18/18 |
| `F:\136147\BaseCore\Test\ui-cdp-m09239.mjs` | 网格字号/行距/内边距/操作列按钮/分页器字号、操作列只读「详情」弹窗（四项审计字段）、管理员「修改密码」可用而普通用户接口 403 且界面无按钮、改密后新密码可登录旧密码失效 | 31/31 |
| `F:\136147\BaseCore\Test\ui-cdp-m09784.mjs` | 测试脚本已归档到 `Test`、页面说明收成感叹号浮层（点开/收起、标题栏按钮不换行）、租户登录后外壳用租户品牌行、文件管理「存储方式」显示具体名称（含实体元数据候选） | 15/15 |
| `F:\136147\BaseCore\Test\ui-cdp-m10078.mjs` | R9 规则存在；租户开关接口读写；内部 Socket 建链与 `Echo` 双向回包、匿名访问 Hub 401；令牌失效（清登录缓存库后旧令牌）返回 401 中文消息 → 界面弹窗 → 6 秒回登录页；单点登录踢旧连接（Socket 推送 + 回登录页）；租户配置页开关勾选/取消并持久化 | 24/24 |
| `F:\136147\BaseCore\Test\ui-cdp-m10481.mjs` | 登录页验证码图/输入框/隐藏域、换一张换 id、错码被拒、从 Redis db2 读码后正确登录；用户页「导出」「导入」按钮、`/admin/api/transfer/export` 代理下载 xlsx、Cookie 身份经 `/admin/api/transfer/import` 上传导入并自清测试账号；导入配置页三张配置、左侧菜单入口；续期接口与旧刷新令牌一次性 | 22/22 |
| `F:\136147\BaseCore\Test\m10481-api-check.ps1` | 导入导出与令牌/验证码的接口级回归（PowerShell，须存 UTF-8 with BOM）：配置列表、导出 5308 B、模板 6464 B、导入新增/更新、导入账号能登录、主子表 1+2 且挂到父类型、续期 + 旧刷新令牌 401、验证码四种分支、结尾自清导入数据 | 19/19 |
| `F:\136147\BaseCore\Test\ui-cdp-m11962.mjs` | 导入配置页「类型」列显示主表/子表、子表配置不给「下载模板」、用户页工具栏「模板」、`/admin/api/transfer/template` 真下到 xlsx（含主子表两页）、字典页右侧与树头都有 模板/导出/导入、左侧菜单与页面标题是「租户资料」、租户编辑弹窗只剩联系人/电话/邮箱/备注 | 18/18 |
| `F:\136147\BaseCore\Test\ui-cdp-m12351.mjs` | 模板文件名是「用户管理模板.xlsx」而非表名、数据字典模板/导出都是「字典类型+字典项」两页、枚举列导入时中文名换存储值（正常→1、禁用→2）导出时再翻回中文、导入配置页刷新即默认选中主表首行并带出子表、登录密码错误后仍停在登录页（页内报错 + 只换验证码 + 账号保留） | 19/19 |
| `F:\136147\BaseCore\Test\ui-cdp-m12659.mjs` | 「系统配置」页有「登录安全」开关卡片且是 checkbox 功能开关、默认解析为开启、取消勾选后本作用域解析为关闭且不带验证码就能登录、再打开后不带验证码被拒并提示验证码；访问令牌仍有效时**重复续期不再被误判为失效**；登录页验证码图与 `captchaId` 仍在；Cookie 会话能走 `/admin/api/transfer/template` 代理下 xlsx。结尾自动删除 `sys.loginCaptcha` 测试行 | 19/19 |
| `F:\136147\BaseCore\Test\ui-cdp-m13104.mjs` | 断线重连提示是中文（杀宿主后读 `#components-reconnect-modal` 的 **shadowRoot**）；点组件「导入」按钮走真实 `ImportAsync`：只有表头的空文件给出「没有数据行」提示、带数据文件导入后界面上有成功提示且列表自动刷出新行；数据字典类型树不显示导入导出按钮而字典项网格仍显示；导入配置网格有「显示导入导出按钮」列。结尾删掉 `IMPU%` 测试用户 | 16/16 |
| `F:\136147\ui-cleanup-testdata.ps1` | 清理探针/CDP 留下的 `cdp*/probe*` 测试数据（须存成 UTF-8 with BOM） | 按需 |
| `dotnet run --project BaseCore.SelfTest` | 框架静态与约定回归 | 137/137 |

**注意**：`dotnet build` 前要先 `Get-Process -Name BaseCore | Stop-Process -Force`，否则运行中的宿主会锁住
`BaseCore.Admin.dll`（报 `MSB3027/MSB3021`）。

**改源码的编码禁忌（踩过一次，差点丢文件）**：**绝对不要**用 PowerShell 的 `Get-Content`/`Set-Content`
（或 `-replace | Set-Content`）批改含中文的 `.cs`/`.razor`。Windows PowerShell 5.1 的 `Get-Content` 按 **ANSI
（CP936）** 解码 UTF-8 文件、再按 UTF-8 写回，中文因此变乱码；更糟的是 5 个未定义的 ANSI 字节
（`0x81/0x8D/0x8F/0x90/0x9D`）会被替换成 `?`，直接**打断字符串字面量**（`CS1003/CS1010/CS1026`，报「常量中有换行符」），
信息不可逆丢失。要批改就用 `edit`/`write` 工具，或 .NET API：`[IO.File]::ReadAllText($p)` +
`[IO.File]::WriteAllText($p, $t, [Text.UTF8Encoding]::new($false))`（.NET 默认按 UTF-8 读写，安全）。
另外 `[IO.File]` 的当前目录不跟随 PowerShell 的 `cd`，传**绝对路径**。

### 下游接入须知（重要）

1. **必须**在宿主 `appsettings.json` 里写上动态 API 路由约定，否则接口地址会和本文档/界面不一致：

   ```jsonc
   "DynamicApiControllerSettings": { "KeepName": true, "KeepVerb": true, "LowercaseRoute": false }
   ```

2. Furion 是按“库名”扫描程序集的，而 `BaseCore` 是一个**聚合包**（一个包 16 个程序集），
   所以 `AppSettings:SupportPackageNamePrefixs` 里**不要写 `BaseCore`** —— Furion 会去 `Assembly.Load("BaseCore")`
   并抛 `FileNotFoundException`（包内没有同名程序集）。
   框架的 `AddCustomInit()` 已把这些模块程序集自动写进 `AppSettings:ExternalAssemblies`，下游无需手工列举。
   引用界面包时可以写 `"SupportPackageNamePrefixs": [ "BaseCore.Admin" ]`（该包内含同名程序集）。
3. 本机 NuGet 全局包目录是 `F:\Nuget\Packages`：改了包内容后要删掉
   `F:\Nuget\Packages\basecore\<version>`（以及 `basecore.admin\<version>`）再 `dotnet restore --force`，
   否则还原到的还是旧包（表现为 `deps.json` 里没有新依赖）。
4. 消费方必须把 `nuget/` 目录注册成源，并且**同时写进 `packageSourceMapping`**，否则源会被静默忽略，restore 只用全局缓存里的旧版本（`NU1603`）。5. 引用界面包 `BaseCore.Admin` 的宿主**必须**在 csproj 里加 `<RequiresAspNetWebAssets>true</RequiresAspNetWebAssets>`：
   界面全在类库里，宿主通常没有 `.razor`，Web SDK 就不会把 `Microsoft.AspNetCore.App.Internal.Assets` 拉进来，
   表现为 `/_framework/blazor.web.js` 404、页面停在静态 SSR（外壳正常但按钮点了没反应）。
   这个属性影响 restore 的包解析，放在包自带的 props/targets 里不生效，必须写进宿主 csproj。

### 持续集成

`.github/workflows/ci.yml`：Linux runner 上 `restore → build → SelfTest → pack`。
用 Linux 跑是刻意的——它同时守住“路径大小写”这类只在大小写敏感文件系统上暴露的问题。

### 分层与模块

- `Model / ViewModel / Domain / Application` 四层；`Application` 是类库（控制器），只有 `BaseCore` 是可运行宿主。
- 数据核心在 `BaseCore.DBCore`（实体、DTO、业务服务、`DBInit` CodeFirst、`ConnInit` 连接与过滤器）。
- 横切在 `BaseCore.Core`（JWT 鉴权处理器、统一响应、限流、分布式锁过滤器），基础设施在 `BaseCore.Dependencies`
  （配置读取、雪花 ID、日志、验证码生成器），缓存与 Redis 在 `BaseCore.Redis`。
- 界面在 `BaseCore.Admin`（Razor 类库 + BootstrapBlazor），不引用任何框架程序集，只引用 `BaseCore.DBCore.ViewModel` 的 DTO。





