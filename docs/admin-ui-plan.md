# BaseCore 后台管理界面（Blazor）可行性评估与实施方案

> 结论先说：**可行，而且这个项目本来就是按"要有后台界面"设计的**，缺的只是 UI 工程本身。
> 建议：**Blazor Web App（.NET 10，静态 SSR 登录页 + InteractiveServer 交互）直接内置在现有 `BaseCore` 宿主里**，
> 一套外壳承载「系统管理（租户）」与「平台管理（平台）」两个区域，按登录身份分流。
> MVP（登录 + 外壳 + 双区菜单 + 3 个样板页面）约 **9~11 人日**，完整后台约 **19~25 人日**。

---

## 一、可行性判断：现有资产已经铺好了 70%

| 能力 | 现状（证据） | 对 UI 的价值 |
| --- | --- | --- |
| 运行时 | 机器已装 `Microsoft.AspNetCore.App 10.0.3`（`dotnet --list-runtimes`），Blazor 在共享框架内 | 零新增运行时依赖 |
| UI 技术选型 | `Directory.Packages.props:29-34` 早已集中声明 `BootstrapBlazor 10.7.1` + `Chart 10.0.2` + `FontAwesome 10.0.1` + `Html2Pdf` + `TableExport` + `WinBox`，但**没有任何 csproj 引用** | 技术选型等于已定：BootstrapBlazor，只是没接线 |
| 菜单模型 | `BaseCore.DBCore/BaseCore.DBCore.Model/系统架构/菜单/SysMenu.cs`：`Code`/`Name`/`PermissionCode`/`Path`/`Icon`/`Type(菜单/页签/按钮)`/`IsCustom`/`IsVisible`/`OrderNo`；平台侧 `平台管理/PlatMenu.cs` 同构 | 动态菜单、图标、排序、层级全部现成 |
| 表格元数据 | `SYS_MENU_CONFIG`（`SysMenuConfig.cs`：`FieldName`/`DisplayName`/`FieldType`/`ColumnWidth`/`IsRequired`/`IsVisible`/`OrderNo`）+ `SYS_MENU_CONFIG_USER`（用户个性化列） | 列表页可以由元数据驱动，不用每页手写列 |
| 双身份 | `POST /api/Auth/Login`（租户）→ claims `MenuIds`；`POST /api/PlatAuth/Login`（平台）→ `PlatformMenuIds` + `IsPlatformUser=true`（`PlatAuthService.cs:200-216`） | 「按登录用户显示各自管理页面」的数据基础已有 |
| 接口级授权 | `BaseCore.Core/Middle/JwtHandler.cs`：权限码 `snake(控制器):动作`、`Plat*` 控制器隔离、`IsSuperAdmin` 直通 | 前端只要"隐藏无权限按钮"，权威判定仍在后端 |
| 路由蓝图 | `DBInit.cs` 种子菜单已经写好页面清单：`/home`、`/sys/user`、`/sys/role`、`/sys/menu`、`/sys/org`、`/sys/tenant`、`/sys/config`、`/sys/param`、`/sys/number-rule`、`/file`、`/log`；平台 `/plat/home`、`/plat/tenant`、`/plat/tenant-audit`、`/plat/admin`、`/plat/role`、`/plat/menu`、`/plat/config` | 页面清单不用重新设计 |
| 网络 | `https://api.nuget.org/v3/index.json` 与 `bootstrapblazor` 索引均 200，本机 NuGet 缓存暂无该包 | 可在线还原；离网构建需预热缓存 |

**硬约束（必须遵守，否则自检红）**：`BaseCore.SelfTest/Program.cs:558-564` 断言「全仓只有一个 `Microsoft.NET.Sdk.Web` 项目且必须是 `BaseCore.csproj`」。
→ UI 必须放进 `BaseCore` 宿主（或单独的 `Microsoft.NET.Sdk.Razor` 类库，它不算 Web SDK）。

---

## 二、必须先补的缺口（P0，否则 UI 无从下手）

1. **没有「我的菜单树」接口**
   `POST /api/SysMenu/List` 需要权限码 `sys_menu:list`（`JwtHandler.BuildPermissionCode` 把 `List` 映射成 `list`），普通角色拿不到，而登录只回 `MenuIds`（裸 ID 列表，没有名称/路径/图标/父子关系）。
   → 新增 `POST /api/SysMenu/MyMenus` 与 `POST /api/PlatMenu/MyMenus`：动作名**不要**以 `Get/List/Add/Upd/Del` 开头，`BuildPermissionCode` 会返回 `null`，从而不要求权限码（但仍要求登录 + 租户过滤），用 claim 里的 `MenuIds`/`PlatformMenuIds`（`TokenEnum.SplitStr = "|"` 拼接）过滤出 `Type != 按钮 && IsVisible` 的节点并组树。
2. **宿主完全没有 Razor/Blazor 管线**
   `BaseCore/Program.cs` 只有 `AddControllers()`/`MapControllers()`；无 `AddRazorComponents()`、`MapRazorComponents()`、`MapStaticAssets()`、无 `wwwroot`、无 `.razor` 文件。
3. **默认认证方案被 Furion 固定为 Bearer**
   `Furion/Furion.Extras.Authentication.JwtBearer/Extensions/JWTAuthorizationServiceCollectionExtensions.cs:98-105` 里 `DefaultAuthenticateScheme = DefaultChallengeScheme = JwtBearerDefaults.AuthenticationScheme`。
   直接把 `/admin` 交给这套方案，未登录访问页面会被 `JwtBearerEvents.OnChallenge` 写成 **401 JSON**，而不是跳登录页。
   → 必须加"按路径转发"的策略方案（见 4.3）。
4. 静态资源与 CORS：当前无 `UseStaticFiles`，`appsettings.json` 无 CORS 配置（只影响 WASM 方案）。
5. 菜单与实现漂移：种子菜单里的 `/family`（"家族"改名遗留）、`/message`（无对应控制器）在 UI 里会 404。
6. `SYS_FILE.Url` 之外，`FileController.Stream` 是唯一 GET 接口（浏览器 `<img src>` 需要），UI 里显示附件要用它。

---

## 三、承载模型选型：为什么是 Blazor Web App（Server 交互）

| 维度 | Blazor Web App（InteractiveServer）**推荐** | Blazor WebAssembly | 仅静态 SSR |
| --- | --- | --- | --- |
| 部署形态 | 就在现有 `BaseCore` 宿主里，单进程单端口 | 独立发布物，多一个静态站点 | 同 Server |
| CORS | 不需要（服务端调用） | 必须开 CORS + 预检 | 不需要 |
| JWT 位置 | **只在服务端 Redis 会话里**，浏览器只拿到 HttpOnly cookie | 落在浏览器存储，XSS 可窃取 | 服务端 |
| 交互能力（弹窗/分页/树/批量） | 完整 | 完整 | 不足 |
| 与「只有一个 Web 宿主」的硬约束 | 吻合 | 冲突 | 吻合 |
| 多实例扩展 | 需 SignalR backplane（项目已有 Redis，成本低） | 天然水平扩展 | 同左 |
| 首屏/包体 | 小 | BootstrapBlazor 的 WASM 包很大 | 最小 |

**代价与对策**：Server 模式有 circuit 状态（每用户内存 + 断线重连）。对策：`CircuitOptions.DisconnectedCircuitRetentionPeriod` 调优 + 连接中断提示；将来多实例时加 `AddStackExchangeRedis` 做 SignalR backplane（`BaseCore.Redis` 已有现成连接）。

---

## 四、方案设计

### 4.1 分层与目录（不新增 Web 项目）

```
BaseCore/                                  # 唯一 Web 宿主，新增 UI 全部在这里
  Components/
    App.razor  Routes.razor  _Imports.razor
    Layout/AdminLayout.razor  Layout/NavMenu.razor  Layout/PageTabs.razor
    Pages/Login.razor                      # 静态 SSR + 防伪令牌，无 circuit
    Pages/Home.razor  Pages/Error403.razor  Pages/NotFound.razor  Pages/Wip.razor
    Pages/Sys/*.razor                      # 系统管理（租户）
    Pages/Plat/*.razor                     # 平台管理
    Shared/Perm.razor                      # 按钮级权限包裹组件
    Shared/DynamicTable.razor              # 元数据驱动列表
    Shared/DynamicForm.razor               # 由 *SaveDto 反射生成编辑表单
  Ui/
    UiSessionStore.cs                      # Redis 会话（sid → JWT + 身份）
    UiAuthenticationStateProvider.cs       # 从 cookie 会话产出 ClaimsPrincipal
    BaseCoreApiClient.cs                   # 类型化 HttpClient：拆 ApiRepData<T>、集中处理 401/403
    TokenFromSessionHandler.cs             # DelegatingHandler：注入/回收 token
  wwwroot/                                 # bootstrap / fontawesome / blazor 脚本
```

> **2026 增补结论（以第九节为准）**：UI 不再放宿主内，而是独立成 `BaseCore.Admin`（`Microsoft.NET.Sdk.Razor`，`IsPackable=true`，走标准 SDK pack 自动带 `staticwebassets/` + build props），以**可选包**形式交给下游"装包 + 两行接线"即可用；框架包 `BaseCore` 内容与依赖组不变。理由见「八、对下游引用方的影响」（宿主程序集在包内，UI 编译进宿主会污染包并触发 Furion `GetTypes` 连坐）与「九、交付形态」。

### 4.2 令牌桥接（核心）

```
浏览器 ──cookie `BaseCore.UI`（HttpOnly, sid）──> 宿主(SSR/Circuit)
                                                   │ sid → Redis: UiSession:{sid} = {Token, RfToken, IsPlatformUser, PermissionCodes, MenuIds, Profile}
                                                   │ TypedClient + DelegatingHandler
                                                   └── Authorization: Bearer {Token} ──> 本机 /api/*（同一管道：JwtHandler 权限码 + 租户过滤器）
```

- 会话存 Redis：新增 `UiDb = 6`（`RedisService`/`IRedisService` 已是抽象入口，子服务齐备），TTL 与 `JWTConfigHelper.RedisExpiredTime` 对齐，滑动续期。
- **无感续期**：API 侧 `JwtHandler` 走 Furion `JWTEncryption.AutoRefreshToken`，新 token 通过响应头 `access-token` / `x-access-token`（`TokenEnum.TokenHeader` / `RfTokenHeader`）回传；`TokenFromSessionHandler` 读到就写回 Redis 会话，cookie 不动、浏览器无感。
- **为什么 UI 不直接注入 `ISysUserService` 之类的服务**（同一进程看似能省一跳）：
  1. `BaseServiceT` 的租户范围依赖 `HttpContextHelper`（`App.HttpContext`），Blazor **交互式渲染阶段没有 HttpContext** → `TenantId` 为空 → 全局租户过滤器不拼条件 → **跨租户数据泄漏**；
  2. 权限码校验在 `JwtHandler`（HTTP 管道）里，服务层不校验 → 绕过授权。
  所以：**数据一律走 HTTP 过一遍 API 管道**，UI 只用同进程做两件事——反射 DTO 生成表单、读配置。

### 4.3 认证方案编排（顺序敏感，必须在 `AddJwt` 之后）

```csharp
const string UiScheme = "BaseCore.UI";

builder.Services.AddAuthentication(options =>
    {
        options.DefaultScheme = "BaseCore.Smart";
        options.DefaultAuthenticateScheme = "BaseCore.Smart";
        options.DefaultChallengeScheme = "BaseCore.Smart";
    })
    .AddPolicyScheme("BaseCore.Smart", "smart", o => o.ForwardDefaultSelector = ctx =>
        ctx.Request.Path.StartsWithSegments("/admin")
            ? UiScheme
            : JwtBearerDefaults.AuthenticationScheme)
    .AddCookie(UiScheme, o =>
    {
        o.Cookie.Name = "BaseCore.UI";
        o.Cookie.HttpOnly = true;
        o.Cookie.SameSite = SameSiteMode.Lax;
        o.LoginPath = "/admin/login";
        o.AccessDeniedPath = "/admin/403";
        o.ExpireTimeSpan = TimeSpan.FromMinutes(120);
        o.SlidingExpiration = true;
        o.Events.OnValidatePrincipal = async ctx => { /* Redis 会话不存在 → ctx.RejectPrincipal() + SignOutAsync */ };
    });
```

- 区域策略（普通命名策略走 `DefaultAuthorizationPolicyProvider`，Furion 的 `AppAuthorizationPolicyProvider` 只截获带 `AppAuthorizePrefix` 的策略名，见 `Furion/Furion/Authorization/Extensions/AuthorizationServiceCollectionExtensions.cs:47-67`）：
  - `PlatformUser`：`RequireClaim(TokenEnum.IsPlatformUser, "true")`
  - `TenantUser`：`RequireAssertion(u => !u.User.HasClaim(IsPlatformUser,"true") && !string.IsNullOrEmpty(TenantId))`
- 页面标注：`@attribute [Authorize(AuthenticationSchemes = "BaseCore.UI", Policy = "PlatformUser")]`；登录页 `[AllowAnonymous]`。
- 注意：Furion 的 `enableGlobalAuthorize: true` 只往 `MvcOptions.Filters` 加了 `AuthorizeFilter`（只作用于 MVC 控制器），**不覆盖 Razor 组件端点**，所以 UI 的 `[Authorize]` 必须逐个页面写。

### 4.4 统一外壳 + 双区域分流

- 路由：`/admin/login`；登录成功按身份跳 `/admin/sys/home`（租户）或 `/admin/plat/home`（平台）；`/admin` 自动重定向。
- 登录页两个标签：**「系统管理（租户）」** → `POST /api/Auth/Login`（`tenantId` 必填，`deviceType`、`timestamp` 见 `LoginDto`）；**「平台管理」** → `POST /api/PlatAuth/Login`。登录失败走 `ApiRepData.message` 文案。
- 外壳：顶栏（用户名 / 身份徽标「平台」或租户名 / 退出）+ 左侧 `NavMenu`（`MyMenus` 树 + FontAwesome 图标 + OrderNo 排序）+ 面包屑 + 多页签（对应 `SysMenuEnum.页签`）。
- **隔离**：区域由登录身份决定，cookie 里同时带 `IsPlatformUser`；越区访问直接 403 页。后端另有一道：平台 token 打 `Plat*` 才通（`JwtHandler` 平台隔离），租户 token 打 `Plat*` 恒 403。
- 按钮级：`<Perm Code="sys_user:add"><Button .../></Perm>`，数据来自会话里的 `PermissionCodes`，`IsSuperAdmin` 直通；**只做显示控制，权威校验仍在 API**。
- 菜单 ↔ 页面注册表：`menu.Path`（如 `/sys/user`）映射 Razor `@page "/admin/sys/user"`；未实现的菜单落到 `/admin/wip?path=...`，避免 404；`/family` 建议在种子数据里改名为 `/sys/tenant` 并在 UI 侧做一次重定向。

### 4.5 元数据驱动的列表（复用已有设计意图）

- 列：`POST /api/SysMenu/GetMenuConfigItems {menuId}` → `SYS_MENU_CONFIG`；用户个性化：`GetMenuConfigItemsByUserId` / `SaveUserMenuConfigs`。
- 数据：`POST /api/{Controller}/List`，请求体 `{ pageIndex, pageSize, all, queryParams: { filedParams: [{ filedName, filedValue, conditionalType, isDesc }] } }`（`conditionalType` 传数字枚举，省略默认 `Like`；`filedName` 走白名单）。
- 增删改：`Add` / `Upd`（补丁语义）/ `Dels {ids}`；表单字段可由 `*SaveDto` 反射生成（进程内直接 `typeof(SysUserSaveDto)`），这也是"UI 放宿主里"的额外好处。
- 建议：**列表 + 搜索用通用组件**（`DynamicTable`），**编辑表单手写**（字段联动、校验、上传等特殊逻辑多），避免"通用表单"变成第二个低代码平台。

---

## 五、页面清单（按种子菜单）

| 区域 | 页面 | 路由 | 依赖接口 | 优先级 |
| --- | --- | --- | --- | --- |
| 公共 | 登录 | `/admin/login` | `Auth/Login`、`PlatAuth/Login` | P1 |
| 公共 | 首页仪表盘 | `/admin/{area}/home` | 统计接口（待补） | P2 |
| 系统 | 用户管理 | `/admin/sys/user` | `SysUser/*` | P1（样板） |
| 系统 | 角色管理（含分配权限/用户） | `/admin/sys/role` | `SysRole/*`、`SysRolePermission/*`、`SysRoleUser/*` | P1（样板） |
| 系统 | 菜单管理（树 + 按钮 + 列配置） | `/admin/sys/menu` | `SysMenu/*`、`SysMenuConfig/*` | P1（样板） |
| 系统 | 组织管理 | `/admin/sys/org` | `SysOrg/*` | P2 |
| 系统 | 租户信息 | `/admin/sys/tenant` | `SysTenant/*` | P2 |
| 系统 | 系统配置 / 参数 | `/admin/sys/config`、`/sys/param` | `SysConfig/*`、`SysParam(Type)/*` | P3 |
| 系统 | 流水号规则 | `/admin/sys/number-rule` | `SysNumberRule/*`（含分布式锁+事务用例） | P2 |
| 系统 | 文件管理 + 上传组件 | `/admin/sys/file` | `File/*`（含 `Stream` GET 直链） | P2 |
| 系统 | 在线用户 / 访问日志 | `/admin/sys/online`、`/sys/log` | `SysOnline`（无控制器，待补）、`ApiAccessLogService`（无控制器，待补） | P3 |
| 平台 | 平台首页 | `/admin/plat/home` | 跨租户统计（待补） | P3 |
| 平台 | 租户列表 / 租户审核 | `/admin/plat/tenant`、`/tenant-audit` | `PlatTenant/*` | P2 |
| 平台 | 管理员管理 | `/admin/plat/admin` | `PlatUser/*` | P2 |
| 平台 | 平台角色（含权限分配） | `/admin/plat/role` | `PlatRole/*`、`PlatRolePermission/*` | P2 |
| 平台 | 平台菜单 | `/admin/plat/menu` | `PlatMenu/*` | P3 |
| 平台 | 平台配置 | `/admin/plat/config` | `PlatConfig/*` | P3 |

---

## 六、分阶段实施与估时

| 阶段 | 内容 | 验收 | 估时 |
| --- | --- | --- | --- |
| **P0 后端补齐** | `MyMenus`×2；`/family`→`/sys/tenant` 路径修正；可选 `POST /api/Auth/Me` | SelfTest 新增用例（动作名不触发权限码、菜单树只含菜单/页签、按身份取不同表） | 0.5~1 人日 |
| **P1 宿主接线** | 引用 `BootstrapBlazor 10.7.1`+`FontAwesome`；`AddRazorComponents().AddInteractiveServerComponents()`、`MapRazorComponents<App>()`、`MapStaticAssets()`；智能认证转发 + Cookie + Redis 会话 + HttpClient/Handler；登录页（静态 SSR + 防伪令牌） | 能登录，拿到 cookie，刷新不掉线 | 2~3 人日 |
| **P2 外壳与权限** | `AdminLayout`/`NavMenu`/面包屑/页签；`Perm` 组件；403/404/建设中页；区域策略 | 平台/租户两个身份登录后看到各自菜单，越区 403 | 2 人日 |
| **P3 样板页面** | 用户 / 角色 / 菜单 三页 + `DynamicTable` + 搜索 + 弹窗表单 + 批量删除 | CRUD 全链路通过，按钮按权限码隐藏，API 侧仍拦截无权限调用 | 4~5 人日 |
| **P4 平台区** | 租户列表/审核、管理员、平台角色、平台菜单、平台配置 | 平台侧功能可用；`Plat*` 隔离双向验证 | 3~4 人日 |
| **P5 系统区剩余** | 组织/租户/配置/参数/流水号/文件（上传组件）/在线/日志 | 种子菜单全部可达（无 404） | 6~8 人日 |
| **P6 收尾** | SelfTest 用例（页面注册表覆盖、认证方案不冲突、UI 不放行匿名页面清单）、E2E 扩展（cookie 登录 → 页面 200 → 越权 403 → 退出）、readme、pack 验证 | build 0 警告、SelfTest 全绿、E2E 全绿、包内容不变 | 1~2 人日 |

**MVP（P0~P3）≈ 9~11 人日；完整后台 ≈ 19~25 人日**（单人、含自测）。

---

## 七、风险与对策

| # | 风险 | 对策 |
| --- | --- | --- |
| 1 | 加了 Blazor 后 API 鉴权被"顺手"改坏（默认方案被 cookie 顶掉） | 按路径转发的 `AddPolicyScheme`；SelfTest 静态断言 `JwtHandler` 仍在 Bearer 链路上 + E2E 继续用 `Authorization: Bearer` 跑通全部 24 项 |
| 2 | 未登录访问 `/admin` 返回 401 JSON 而不是登录页 | Cookie 方案的 `LoginPath` 负责重定向；`/admin/login` 标 `[AllowAnonymous]`；自检断言登录页未被全局策略覆盖 |
| 3 | 交互式渲染下误用 `App.HttpContext` → 跨租户数据 | 架构上禁止 UI 调服务层（只走 HTTP）；SelfTest 扫描 `BaseCore/Components` 下不得出现 `App.GetService<ISys`/`ISqlSugarClient` |
| 4 | circuit 状态/断线重连/多实例 | `CircuitOptions` 调优；多实例用 Redis SignalR backplane（已有 Redis） |
| 5 | 菜单与页面漂移（`/message`、`/family`） | 页面注册表 + 自检断言"每个种子菜单 Path 必有页面或落到 WIP 页" |
| 6 | 通用表单变成低代码陷阱 | 列表通用、表单手写（见 4.5） |
| 7 | 单包聚合被影响 | UI 属宿主，不进 `BaseCore.nuspec`（`bin\$configuration$\net10.0\BaseCore*.dll` 通配只收程序集，仍是 17 个 dll）；pack 后复检包内容 |
| 7.1 | **包内宿主 dll 被 UI 污染，导致下游整包扫描失效** | 见第八节：Furion `GetTypes` 吞异常返回空集（`App.cs:713-724`）。对策：UI 拆独立 `BaseCore.UI`（B 方案），必要时把 `BaseCore.dll` 从 nuspec 剔除 |
| 8 | 离网构建（BootstrapBlazor 依赖） | **已核实本机离线可还原**：`F:\Nuget\Packages\bootstrapblazor` 有 10.0.0/10.5.0/10.6.3/10.6.4/10.7.1，该目录已是注册源 `Microsoft Visual Studio Offline Packages`；CI 走 nuget.org |
| 9 | 平台管理员跨租户视角 | 当前平台 token 不做租户过滤（`ConnInit` 对 `IsPlatformUser` 跳过过滤器）。建议 **v1 不做"切换租户视角"**，平台侧只用 `Plat*` 接口，避免误操作跨租户写数据 |

---

## 八、对下游引用方（消费 `BaseCore` 包的项目）的影响

### 8.1 先看清"包里有宿主"这个前提

`BaseCore/BaseCore.nuspec:43` 用通配收文件：`bin\$configuration$\net10.0\BaseCore*.dll` → **宿主程序集 `BaseCore.dll` 本身就在包里**（这也是"单包聚合 17 个 dll"里有 `BaseCore.dll` 的原因，`Program.cs / DomainStartup / appsettings` 都在它里面）。其它 16 个模块 dll 是纯类库。

下游引用这个包时，真正跑起来还依赖三件如今已存在的前置条件：

| # | 前置条件 | 出处 |
| --- | --- | --- |
| 1 | 把 `nuget/` 目录注册成源，**并写进 `packageSourceMapping`** | 否则源被静默忽略，restore 解析到全局缓存旧版 |
| 2 | `AppSettings:SupportPackageNamePrefixs: ["BaseCore"]` | `BaseCore/appsettings.json:161-165` 已有注释样板；不配则 Furion 不扫描包内程序集 |
| 3 | 自备 `appsettings.json` + `jwt.json`（包里 `Pack=false`，不带配置文件） | `BaseCore.csproj` 的 `Content Update ... Pack="false"` |

### 8.2 机制：Furion 扫描"吞异常"，一个坏程序集会连坐整包

- 扫描源（`Furion/Furion/App/App.cs:578-591`）：`DependencyContext.Default.RuntimeLibraries` 只取 `Type == "project"` 的、或包名以 `Furion` 开头 / 命中 `SupportPackageNamePrefixs` 的 `package`。**`BaseCore` 作为 package 必须靠第 2 条前置条件才会被扫。**
- 取类型（`Furion/Furion/App/App.cs:713-724`）：

```csharp
private static IEnumerable<Type> GetTypes(Assembly ass)
{
    var types = Array.Empty<Type>();
    try { types = ass.GetTypes(); }
    catch { Console.WriteLine($"Error load `{ass.FullName}` assembly."); }   // 只打一行控制台
    return types.Where(...);
}
```

**只要某个程序集的类型枚举抛一次（`ReflectionTypeLoadException` / `FileNotFoundException`），该程序集的所有类型会被整体丢弃，且只有一行 `Error load ... assembly.` 日志。** 对下游的表现就是：升级包之后控制器全 404、服务全解析失败，而构建是绿的。

### 8.3 所以"UI 放宿主里"对下游意味着什么

| # | 后果 | 说明 |
| --- | --- | --- |
| 1 | **包内 `BaseCore.dll` 被污染** | Razor 组件编译进宿主程序集后，它会带上对 `BootstrapBlazor.*`（**非**共享框架、且 `BaseCore.nuspec` 不可能声明它）的引用。消费者 restore 拿不到这些 dll → 一旦扫描触及这些类型，按 8.2 就是整个 `BaseCore` 程序集被跳过 |
| 2 | **静态资源根本进不了包** | nuspec 只收 `BaseCore*.dll/xml`，`wwwroot` 不打包 → 下游"有 UI 代码、没有 CSS/JS" = 价值 0、风险为正 |
| 3 | **认证默认方案可能被顶掉** | 若把 §4.3 的 `BaseCore.Smart` policy scheme 写进 `AddCustomInit()`，会覆盖 `AddJwt` 钉死的 Bearer 默认方案（`JWTAuthorizationServiceCollectionExtensions.cs:98-105`）→ 破坏下游既有 API 鉴权 |
| 4 | **依赖不声明 → 永远缺 dll** | `dotnet pack` 走自定义 nuspec，`PackageReference` 上的 BootstrapBlazor **不会**变成包依赖，也不会被 `BaseCore*.dll` 收进 `lib/` |

结论：**UI 放宿主会让"引用包的下游项目"承担真实风险，而他们什么也得不到。**

### 8.4 三种落地方式对比

| 方案 | UI 位置 | 包内容变化 | 下游影响 | 结论 |
| --- | --- | --- | --- | --- |
| **A** | `BaseCore/Components`（宿主内） | `BaseCore.dll` 变大、带 Blazor/BootstrapBlazor 引用、仍无静态资源 | 有（8.3 第 1/3 条） | 只有同时"把宿主 dll 从包内剔除"才安全 |
| **B（推荐）** | 新建 `BaseCore.UI`（`Microsoft.NET.Sdk.Razor`，`IsPackable=false`），宿主 `Program.cs` 一行接线 | **零变化**：仍 17 个 dll，`BaseCore.dll` 与依赖组一字不改 | **零影响** | 本仓库自己用 UI，下游完全无感 |
| **C（产品化）** | 同 B，但把 `BaseCore.UI` 做成**可打包 RCL**，另出可选包 `BaseCore.Admin`（内含 `_content/BaseCore.Admin/**` 静态资源 + `build/*.props`） | 框架包 `BaseCore` **不动**（单包聚合不变），只是多一个可选包 | 下游只在**主动装** `BaseCore.Admin` 时受影响，且只需两句接线 | 想给下游也提供界面时走这条 |

B 的关键细节：接线扩展方法（`AddBaseCoreAdmin()` / `MapBaseCoreAdmin(prefix)`）**放在 `BaseCore.UI` 项目里**，宿主 `Program.cs` 只留一行调用；这样 `BaseCore.dll` 的公开表面几乎不变，扫描风险降到最低。路由前缀、cookie 名、Redis 库号、策略名全部做成 `UiOptions` 可配。

### 8.5 下游影响面清单（无论 A/B/C）

| 类别 | 项 | 是否变化 |
| --- | --- | --- |
| 包契约 | 包 ID / 版本线 / 依赖组 / `frameworkReference Microsoft.AspNetCore.App` | **不变** |
| 包内容 | 17 个 dll（B 方案下 BaseCore.dll 也不变） | 不变（A 方案会变） |
| API 契约 | 全部 POST + 请求体类 + `api/{Controller}/{Action}` | **不变**（UI 只调既有接口 + 新增 `MyMenus`） |
| 配置 | 新增 `Ui` 段（全部有默认值，可缺省） | 仅启用 UI 时需要 |
| Redis | 新增 `UiDb = 6` 键空间（`UiSession:{sid}`） | 仅启用 UI 时需要 |
| HTTP 管道 | `/admin` 路由前缀、`_blazor` 端点、antiforgery cookie、DataProtection 键 | 仅启用 UI 时需要；**多实例必须共享 DataProtection 键** |
| 认证 | 默认方案仍是 Bearer；`BaseCore.Smart` 只在调用 `AddBaseCoreAdmin()` 后注册 | **不变**（前提：不写进 `AddCustomInit()`） |

---

## 九、交付形态：让"引用 BaseCore 的项目"直接拿到后台界面

目标（用户口径）：下游项目 **引用包 + 两行接线** 就能用后台管理系统，不需要自己写界面。

### 9.1 可行性已验证：Blazor UI 可以整包交付

参照本机 `F:\Nuget\Packages\bootstrapblazor\10.7.1` 的真实包结构（**这就是"含界面的 NuGet 包"的标准形态**）：

```
lib/net10.0/BootstrapBlazor.dll
staticwebassets/{css,js,lib,components,modules}/**      ← CSS/JS/静态资源
build/BootstrapBlazor.props
build/Microsoft.AspNetCore.StaticWebAssets.props        ← 让引用方的 SDK 认领包内静态资源
build/Microsoft.AspNetCore.StaticWebAssetEndpoints.props
buildTransitive/BootstrapBlazor.props
```

结论：**Razor 类库（RCL）打成标准 NuGet 包时，组件 dll + 静态资源 + build props 会自动进包**，引用方的 SDK 自动把 `staticwebassets/` 挂成 `_content/{PackageId}/**` 端点 → 下游**不需要拷贝任何 CSS/JS**。`BootstrapBlazor 10.7.1` 本机离线可用（在已注册源 `F:\Nuget\Packages` 里，版本齐 10.0.0/10.5.0/10.6.3/10.6.4/10.7.1），CI 里换成 nuget.org 即可。

### 9.2 三种交付形态

| 形态 | 组成 | 下游要写的代码 | 优点 | 代价 |
| --- | --- | --- | --- | --- |
| **A 单包内含 UI** | `BaseCore` 一个包里同时有 16 个模块 dll + `BaseCore.Admin.dll` + `staticwebassets/**` | 2 行 | 只装一个包；"单包聚合"字面成立 | 自定义 nuspec 要**手写**静态资源清单 + 那三个 StaticWebAssets props（易漂移）；所有消费者被迫拉 BootstrapBlazor 依赖；宿主 dll 污染问题（第八节）仍在 |
| **B 双包（推荐）** | `BaseCore`（框架，**语义完全不变**）+ `BaseCore.Admin`（标准 SDK pack 的 RCL，自动带 lib/staticwebassets/build props/依赖） | 2 行 + 装第二个包 | 干净：不背刺现有消费者；UI 包依赖 BootstrapBlazor，框架包依赖组不动；**框架单包聚合原则不受破坏** | 需要发布/维护两个包 |
| **C 独立站点** | `BaseCore.Admin` 做成可执行站点（或容器），通过 HTTP 连任意 BaseCore 后端 | 0 行（只部署） | 真正零接线；一套界面可管多个后端系统（多租户 SaaS 运维台） | 多一个部署单元；需要独立域名/鉴权跨域处理 |

**推荐 B**，并把 C 作为"以后想用一个控制台管 N 套系统"的可选演进（B 的 RCL 可以再加一个薄 Host 项目直接变成 C，不用重写）。

### 9.3 B 形态下下游的完整体验

```csharp
// Program.cs（下游）
builder.AddCustomInit();          // 既有：Furion + JwtHandler + SqlSugar + Redis
builder.AddBaseCoreAdmin();       // 新增：只做 UI 侧注册（cookie 方案 / Smart 策略 / Blazor 服务 / BootstrapBlazor 本地化）
var app = builder.Build();
app.AddCustomInit();              // 既有
app.MapBaseCoreAdmin("/admin");   // 新增：MapRazorComponents<AdminRoot>() + MapStaticAssets() + 静态资源端点 + 登录页重定向
app.Run();
```

`BaseCore.Admin` 包里内置：登录页（租户 + 平台双入口）、外壳（侧边菜单/页签/面包屑）、21 个种子菜单对应的页面、`DynamicTable`（读 `SYS_MENU_CONFIG`）、`DynamicForm`（按 `*SaveDto`）、`<Perm>` 按钮级权限、`UiSessionStore`（Redis）+ `TokenFromSessionHandler`（无感续期）。下游零 UI 代码。

### 9.4 "零开发"还缺的后端增量（必须随框架包发版）

| # | 增量 | 位置 | 必要性 |
| --- | --- | --- | --- |
| 1 | `POST /api/SysMenu/MyMenus`、`POST /api/PlatMenu/MyMenus`（按 claim 里的 MenuIds 返回树，动作名不落权限码映射） | `BaseCore.Base/…/SysMenuController.cs`、`PlatMenuController.cs` | 硬性：没有它 UI 拼不出菜单（`List` 要 `sys_menu:list` 权限） |
| 2 | `POST /api/SysConfig/GetUiProfile`（标题/logo/主题色/是否显示租户切换等） | `SysConfigController.cs` | 可选但强烈建议，让"下游换品牌"不用改包 |
| 3 | `Ui` 配置段（`RoutePrefix`、`CookieName`、`UiDb`、`SessionIdleMinutes`、`Title`、`Logo`） | `appsettings.json` + `AppSettingsConfigHelper` | 硬性：下游要能配 |
| 4 | 版本号 → `1.0.0.11`（含上述端点） | `Directory.Packages.props` | 硬性：包版本要前进 |
| 5 | 种子菜单补齐（`/message`、`/family` 遗留项要么给页面要么从种子移除） | `DBInit.cs` | 影响体验：否则 UI 有链接没页面 |

### 9.5 工作量（口径改为"交付即用"）

| 阶段 | 内容 | 人日 |
| --- | --- | --- |
| P0 | 后端增量（9.4 的 1/3/4/5）+ SelfTest 用例 | 1.5~2 |
| P1 | `BaseCore.Admin` RCL 骨架 + 宿主接线 + pack/publish 脚本 + 下游样例工程 | 3~4 |
| P2 | 登录/会话桥接/认证编排/双区域分流（含 401/403 语义） | 3~4 |
| P3 | 外壳 + 菜单树 + DynamicTable + DynamicForm + `<Perm>` | 4~5 |
| P4 | 21 个种子页面铺满（Sys 14 / Plat 7，实际页面 ~19） | 8~10 |
| P5 | 验证：SelfTest 新用例 + 文件服务 E2E 回归 + **第二宿主样例工程跑通（引用包、零 UI 代码）** + pack 后包内容复检 | 2~3 |
| **合计** | | **21.5~28 人日** |

> 若只做 MVP（登录 + 外壳 + 3 页）≈ 9~11 人日，但那样下游拿到的仍是"半成品"，不符合本次口径。**"下游直接用" = 必须 P4 铺满。**

### 9.6 结论

- 可行，且**不需要下游引入 Blazor 依赖或写 UI 代码**（依赖由 `BaseCore.Admin` 包带走）。
- 唯一硬约束：下游宿主是 Web 宿主（有 `FrameworkReference Microsoft.AspNetCore.App` + `UseRouting/UseEndpoints`），这一点他们用 BaseCore 就已经满足。
- 与"单包聚合"不冲突：框架包仍是单包；UI 是**可选的第二个包**（用户若要字面上一个包，走形态 A，代价见 9.2）。

---

## 十、需要你拍板的 6 个点

1. **交付形态**：B 双包（`BaseCore` 不动 + `BaseCore.Admin` 可选包，**推荐**）/ A 单包内含 UI / C 独立站点？——决定后面 P1 怎么落。
2. **交互模型**：Server（推荐）还是 WASM？——WASM 需要 CORS + token 进浏览器 + 独立部署；Server 下 token 不出服务端。
3. **代码位置**：本仓库内新建 `BaseCore.Admin/`（`Microsoft.NET.Sdk.Razor`，**推荐**，`IsPackable=true` 走标准 SDK pack）——与第八节结论一致。
4. **列表/表单策略**：`DynamicTable` + `DynamicForm`（按 `*SaveDto` 反射，推荐）还是全元数据驱动？
5. **页面范围**：一次铺满 21 个种子菜单（**推荐，只有铺满才算"下游直接用"**）还是先 MVP？
6. **宿主 dll**：是否把 `BaseCore.dll` 从 `BaseCore.nuspec` 的 `files` 里剔除（宿主 dll 对下游无用、带 `Main`；剔除后包内为 16 个模块 dll，同时消除第八节的扫描连坐风险）？
