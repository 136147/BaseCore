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
# 监听地址来自 BaseCore/Properties/launchSettings.json：https://localhost:30361;http://localhost:30362
# 特意与 Test/demo 发布实例（http://127.0.0.1:5199;http://localhost:30352）错开，源码调试可与演示服务同时跑
dotnet run --project BaseCore/BaseCore.csproj

# 显式打包 NuGet 包（输出到 nuget/ 目录）
dotnet pack BaseCore.slnx -c Release

# 添加 NuGet 包（集中包管理 — 版本号写在 Directory.Packages.props 中）
dotnet add <项目名>.csproj package <包名>
```

当前解决方案有三个测试入口（前两个不需要宿主，第三个要本机 PostgreSQL + Redis）：

- **`BaseCore.Tests`（xUnit v3 + Microsoft.Testing.Platform）** — 不需要宿主/数据库的契约测试：
  `dotnet test BaseCore.Tests/BaseCore.Tests.csproj`，当前 **22 项**。覆盖 DTO 继承约定、控制器动词（含 Furion 约定兜底 POST）、
  菜单种子节点数、nuspec 不收宿主、`DbScope` 使用面、鉴权链路只读 Redis、
  **`BaseCore.Core` 不得反向引用业务模块**等；改这些约定后同步改断言。
  测试工程不要引 `Microsoft.NET.Test.Sdk`（它注入的 `Program.cs` 会与 xUnit v3/MTP 的入口点冲突，报 CS0017）。
- **`BaseCore.SelfTest`（控制台自检）** — 更宽的反射/源码扫描断言：`dotnet run --project BaseCore.SelfTest`，当前 **171 项**
  （含「接口权限码都有菜单按钮承载」「查询字段白名单」等源码级守卫）。
- **`BaseCore.IntegrationTests`（端到端冒烟，会自起宿主进程）** — `dotnet test BaseCore.IntegrationTests/BaseCore.IntegrationTests.csproj`，
  `HostFixture` 用 `dotnet run --no-build -c Debug --no-launch-profile --project BaseCore/BaseCore.csproj` 在 **30991** 端口起一套
  Development 宿主（`Security__LoginCaptcha=false`、`Messaging__Enabled=false`、`BaseCore__Schema__Seed=false`），
  轮询 `/health` 后跑真实 HTTP：平台登录 → 网格查询 → 导入模板/导出/回导 → 垃圾站软删恢复/永久删除，当前 **4 条**。
  探不到 PostgreSQL/Redis 时整组 `Assert.Skip`（CI 就那么跑）；端口上已有健康宿主时直接复用；
  `BASECORE_IT_BASEURL=<url>` 可直连一个已经在跑的实例。**不用 Testcontainers**（开发机 Docker 守护进程常常没起）。
  注意：全部 Skip 时 `dotnet test` 的退出码是 1，所以 `.github/workflows/ci.yml` 先用 `/dev/tcp` 探 5432/6379，
  缺依赖只打 notice 并 `exit 0`。

需要真实依赖的验证仍是手动的：本地启动 PostgreSQL + Redis 后运行宿主，再用 HTTP 请求验证。

> `dotnet run` 会把环境设为 **Development**；直接运行 `BaseCore/bin/{Debug|Release}/net10.0/BaseCore.exe`
> 则是 **Production**（用户实际部署形态）。两种方式都必须能看到后台界面样式，见「后台界面（`BaseCore.Admin`）与静态 Web 资源」。

## 交付流程（默认：不写自动化测试，发布测试服务由人工确认）

- **需求里没有明确写「要测试 / 要回归」时，不要写、也不要跑自动化测试或 UI 验证脚本**（CDP、verify-*.mjs、探针脚本等）。
  这类需求的交付方式固定为：改代码 → `dotnet build BaseCore.slnx` → 发布到测试服务（`Test/demo`，http://127.0.0.1:5199）并重启 → 由人工确认。
  不要为了“自证”去造测试数据，也不要在没有要求时做多轮回归。
- 只有需求里明确要求测试/回归时，才按「后台界面回归验收」等章节的约定执行，并在结束时清理本轮造出来的测试数据。
- 发布到 `Test/demo` 时**不要整份覆盖 `appsettings.json`**（演示目录有自己的配置），只覆盖程序与 `wwwroot` / `*.staticwebassets.endpoints.json`。
- **发布到 `Test/demo` 的固定顺序：先停宿主 → 再复制 → 最后启动（2026-11-20 起，别调换）**。
  宿主还在跑时 `BaseCore.exe` / `BaseCore.Admin.dll` 等文件被占用，而 `robocopy` 默认是 `_R:1000000 _W:30`
  （每个占用文件无限重试、每次等 30 秒），发布就会「卡住」——实测一次卡满 10 分钟工具超时都没退出，
  中间还白复制了 800 多个文件。三步走（仓库根目录）：

  ```powershell
  dotnet publish BaseCore/BaseCore.csproj -c Release -o Test\publish-tmp
  Get-Process -Name BaseCore -ErrorAction SilentlyContinue | Stop-Process -Force   # ① 先停
  robocopy Test\publish-tmp Test\demo /E /R:2 /W:2 `
      /XF appsettings.json appsettings.Development.json appsettings.json.bak jwt.json minio.json web.config `
          host.out.log host.err.log host.out.log.1 host.err.log.1 host.pid /XD Data                 # ② 再复制（务必带 /R:2 /W:2）
  .\Test\start-demo.ps1 -Restart                                                                   # ③ 最后起
  ```

  `robocopy` 退出码 0~7 都算成功（1=复制了文件、3=复制+补目录），`>7` 才是失败。复制前若仍报文件被占用，
  说明还有 `BaseCore*` 进程没退干净（`Get-Process -Name BaseCore`），等一两秒再复制。
  `start-demo.ps1` 偶尔会报「日志滚动失败」，那是上一次进程的 stdout 句柄还没释放，**不影响启动**：
  脚本会退到 `host.out.<时间戳>.log` / `host.err.<时间戳>.log`，按它输出里的路径看日志。
- **改了静态资源（手册 html、css、js、图片）必须重新 `dotnet publish` 再重启，只覆盖 `wwwroot` 里的原文件不生效**：
  .NET 10 的静态资源走 `MapStaticAssets`，`*.staticwebassets.endpoints.json` 在 **publish 时**就把每个资源钉成了
  「预压缩 `.br`/`.gz` 文件 + `Content-Length` + `ETag` + `Last-Modified`」，浏览器带 `Accept-Encoding: br/gzip`
  时服务端照旧返回 publish 时那份压缩副本（manifest 在进程启动时加载，所以还得重启）——2026-11-15 改操作手册
  的锚点滚动，第一次只复制了 `tenant.html`，页面上一个字都没变，就是这个坑。验证方法：`dotnet publish` 看
  `publish-tmp/wwwroot/...` 下 `.br`/`.gz` 的 `LastWriteTime` 与 manifest 里的 `ETag` 是否都变新了。
- **测试服务必须隐藏启动，桌面上不能留 CMD 窗口**：统一用 `Test/start-demo.ps1 -Restart`（内部先写 `demo/_start-hidden.cmd`
  做启动与日志重定向，再用 WMI `Win32_Process.Create` + `ShowWindow=0` 创建进程）。不要再用裸 `Start-Process`/`cmd /c` 起宿主：
  一来会弹出可见窗口，二来子进程挂在工具会话下，会话超时被杀时演示服务会被连带杀掉。
  监听地址固定 `http://127.0.0.1:5199;http://localhost:30352`，日志仍落 `demo/host.out.log` / `host.err.log`。
- **IIS 发布（站点 `BaseCore`，http://127.0.0.1:8888，物理路径 `F:\Out\BaseCore`，2026-11-21 起）**：
  主站挂站点根，JobHost / PrintHost / ReportHost 不再是独立端口，而是同一站点下的三个子应用
  `/job` → `F:\Out\BaseCore\Job`、`/print` → `...\Print`、`/report` → `...\Report`（各自独立、均 No Managed Code 的应用池
  `BaseCoreJob` / `BaseCorePrint` / `BaseCoreReport`；主应用池 `BaseCore` 也必须是 No Managed Code）。
  顺序同样是「先停 → 再复制 → 后启动」，但 IIS 的「停」是**停站点 + 停应用池**——只停站点时宿主仍活在 `w3wp` 里，
  dll 还是被占用，`robocopy` 会刷一屏 `ERROR 32 ... being used by another process`：

  ```powershell
  dotnet publish BaseCore/BaseCore.csproj -c Release -o Test\iis-publish-tmp   # 连带 Job/Print/Report 三个子目录
  & $env:windir\system32\inetsrv\appcmd.exe stop site "BaseCore"
  foreach ($p in 'BaseCore','BaseCoreJob','BaseCorePrint','BaseCoreReport') { & $env:windir\system32\inetsrv\appcmd.exe stop apppool $p }
  robocopy Test\iis-publish-tmp F:\Out\BaseCore /E /R:2 /W:2 `
      /XF appsettings.json appsettings.Development.json minio.json web.config `
          jobhost.appsettings.json printhost.appsettings.json reporthost.appsettings.json AInitDB.txt `
      /XD Data logs secrets
  foreach ($p in 'BaseCore','BaseCoreJob','BaseCorePrint','BaseCoreReport') { & $env:windir\system32\inetsrv\appcmd.exe start apppool $p }
  & $env:windir\system32\inetsrv\appcmd.exe start site "BaseCore"   # 起来后 GET /health 唤醒（约 30s）
  ```

  `/XF` 那一串是**部署侧专属配置**，仓库/暂存里的默认值必须排除：库名是 `BaseCoreShow`、
  `JobHost/PrintHost/ReportHost.PublicUrl` 指公网地址 `http://ywz136147.top/job|print|report`（2026-11-28 由 https 改成 http：
  该站点只在 8888 上提供 http，没有证书；此前 2026-11-23 域名由
  `1ab9ol176729.vicp.fun` 改过来；再此前 2026-11-21 由
  `http://127.0.0.1:8888/...` 改过来：后台菜单、`SYS_APP` 入口都用它拼地址，写 127.0.0.1 时公网用户点进去打不开）且 `Launch=false`、
  Redis 各库号 +10 与 5199 演示实例隔离、`WorkerId=2`、`Messaging.Enabled=false`（不抢演示实例的队列）、
  `FileStorage.Provider=Local`（应用池身份拉不起 MinIO：`systemprofile\.minio` 目录无权限）、`InitDB=true`（空库首启才需要）。
  三个子宿主的 `*host.appsettings.json` 里各有 `"PathBase": "/job"|"/print"|"/report"`，但 **IIS 的 in-process 宿主自己就会把子应用路径写进
  `PathBase`**（请求 `/print/design` 进来时 `PathBase=/print`、`Path=/design`）。所以宿主里只在「宿主没给 PathBase」时才按配置补一次
  （`!context.Request.PathBase.HasValue && context.Request.Path.StartsWithSegments(pathBase, out matched, out remaining)`），
  配置项保留给「反向代理只转发、不设 PathBase」的部署形态。**别写无条件 `app.UsePathBase(...)`**：`/print/print` 这种
  「路径正好等于前缀」的地址会被去掉第二层，`PathBase` 变成 `/print/print`，页面的 `<base href="/print/print/">` 让
  `print.css`/`print-shell.js` 全落到 `/print/print/...`（2026-11-21 就是这么把打印页弄坏的）。
- **反向代理下 `<base href>` 只写路径，不写 scheme/host（2026-11-21 修「设计器一开就弹退出登录」）**：隧道（frp 之类）终止 TLS 后回源是 http，
  而应用没配 `ForwardedHeaders`（`KnownProxies`/`KnownNetworks` 为空 = 不信任代理），于是 `NavigationManager.BaseUri` 的 scheme 是 `http`。
  把 `@Nav.BaseUri` 写进 `<base>` 后，https 页面上所有相对地址（`print.css`、`designer.js`、`ticket.js`、`_framework/blazor.web.js`）
  都被解析成 `http://` → 浏览器按**混合内容**直接拦掉（连请求都不发，IIS 日志里一条记录都没有）→ `print.css` 永不生效 →
  `app.css` 里 `.bc-modal-mask{display:flex}` 是「渲染即显示」，8 个遮罩摊成一屏近黑浮层，最上面那张「退出登录」确认框看着像逻辑 bug。
  正确写法（`BaseCore.PrintHost\Components\App.razor`）：`var pathBaseValue = HttpContextAccessor.HttpContext?.Request.PathBase.Value;`
  `var basePath = string.IsNullOrEmpty(pathBaseValue) ? "/" : pathBaseValue.TrimEnd('/') + "/";` → `<base href="@basePath" />`；
  再在页内内联 `.bc-modal-mask{display:none}` / `.bc-modal-mask.show{display:flex}` 兜底，遮罩默认隐藏不再依赖外部样式表。
  诊断口径：IIS 日志里相对资源**一条请求都没有**（不是 404）就是被混合内容拦了；`/_content/**` 反而正常——它写的是
  `http://127.0.0.1:8888`，localhost 属可信源，是混合内容的例外。
- **子应用地址必须带尾斜杠（2026-11-21 修「`/report` 界面没样式」）**：不带斜杠访问 `https://<域名>/report` 时 IIS 不补斜杠，
  `ReportHost` 的 `MapFallbackToFile("index.html")` 照发；而 `index.html` 里是相对引用（`reporthost.css`、`app.js`…），
  浏览器按「文档地址的上一级」解析成站点根的 `/reporthost.css` → 404，表现就是**整页没有样式、脚本也不执行**。
  三个宿主（`BaseCore.ReportHost`/`PrintHost`/`JobHost` 的 `Program.cs`，紧跟 PathBase 补丁之后）都加了一段中间件：
  `PathBase` 有值且 `Request.Path` 为空时 302 到 `PathBase + "/"`（相对 Location，天然是 https）。
  所以裸地址 302 是预期行为，验证子应用请用带斜杠的地址。
- **配置里的地址分两类，别一刀切成公网**：`JobHost:ApiBaseUrl`、`PrintHost:BaseCoreBaseUrl`、`ReportHost:BaseCoreBaseUrl`
  只服务**进程内** HTTP 调用（打印代理、报表反代、会话校验、任务触发），保持 `http://127.0.0.1:8888` 最快；
  `*Host:PublicUrl` 才是给 `SYS_APP` 拼菜单入口的对外地址（见下一条）。
- **发给浏览器的 BaseCore 地址一律现算，不许把配置原值丢给前端（2026-11-28 修「退出登录变成 127.0.0.1」）**：
  `*Host:BaseCoreBaseUrl` 写的是回环地址，原样塞进页面/接口 JSON，用户从域名或局域网地址进来时，
  点「退出登录」就会被送到 `http://127.0.0.1:8888`（他本来在 `https://<域名>/print`）。
  现在统一走 `shared/SideHostPaths.cs` 的
  `BrowserBase(string? configuredBaseUrl, string defaultOrigin, string? requestScheme, string? requestHost, string? requestPathBase)`：
  配置为空 → 默认 origin；配置是相对路径（`/`、`/admin`）→ 原样；配置 origin 与**当前请求 origin 相同** → 站内根路径（`""`）；
  配置是回环而请求不是且 `PathBase` 有值 → 站内根路径；其余（配置真指向另一个域名）→ 配置值。
  「站内根路径」= `PathBase` 去掉最后一段固定段（`/print` → `""`、`/app/print` → `"/app"`），拼出来就是相对地址，
  从哪个途径（域名 / 局域网 IP / 隧道 / 本机）进来就回哪个途径。
  调用点：`BaseCore.PrintHost/Web/PrintHostEndpoints.cs` 与 `BaseCore.JobHost/Web/JobHostEndpoints.cs` 的
  `LoadPage`（页面里的 `{{BASECORE_BASE_URL}}`）与 `Logout`（返回给前端 JS 的 `redirect`）；
  `BaseCore.ReportHost/Program.cs` 的 `/api/host-info`（`app.js` 用它拼登录/返回后台/退出）。
  **进程内调用仍用配置的绝对地址**（`ResolveBaseCoreUrl`、`ReportHostApiProxy`），两者不要混。已知边界：
  子服务没挂 `PathBase`（自己一个端口、也没有反代前缀）且配置写的是回环地址时无从推断站点根，只能退回配置值。
- **拆独立端口/独立域名对外时用 `*Host:BrowserBaseUrl` 兜底（2026-11-28 起）**：上面那条「已知边界」就是它要解决的场景——
  以后把 PrintHost / JobHost / ReportHost 拆出去单独对外（自己的端口、没有反代前缀）时，请求里读不出主应用站点，
  就在那个子宿主自己的配置里把浏览器要用的地址写死：`PrintHost/JobHost/ReportHost:BrowserBaseUrl`（留空 = 仍按请求现算）。
  实现是 `SideHostPaths.BrowserBase(...)` 的第 6 个可选参数 `explicitBrowserBaseUrl`，**非空直接原样返回**（不参与任何推断）；
  三个宿主各自从自己的配置读它（`PrintHostEndpoints`/`JobHostEndpoints` 的 `BrowserBaseCoreUrl`、`ReportHost/Program.cs` 的 `/api/host-info`），
  主宿主拉起子宿主时会从主配置的 `PrintHost:BrowserBaseUrl` / `ReportHost:BrowserBaseUrl` 透传命令行参数
  （`PrintHostLauncher.BuildArguments` / `ReportHostLauncher.BuildArguments`），所以两种部署都只改一处配置。
  **它只管「发给浏览器的地址」，不要拿它替 `BaseCoreBaseUrl`**（后者是进程内调用，写回环最快）。
  `BaseCore.PrintHost/Components/App.razor` 的 `contentBase`（跨站取 `_content/**` 样式）也认这个键：
  子应用下仍用站内根路径，独立端口时优先 `BrowserBaseUrl`、没配才退回 `BaseCoreBaseUrl`
- **平台「运维管理」的打印模板页复用租户侧的 `SysPrintTemplate` 控制器（2026-11-28 起，别新开 `PlatPrintTemplate`）**：
  `/admin/plat/ops/print`（`BaseCore.Admin/Components/Pages/Plat/Ops/Print.razor`）只在租户页 `Sys/Print.razor` 上加「归属」列与
  「按租户新增」下拉，数据面全部走同一个 `SysPrintTemplate` 接口——和 `Plat/File.razor` 复用 `File` 同一个理由：两套代码必然漂移。
  - 跨租户靠服务里已有的 `HttpContextHelper.PrintTenantId`（平台身份下为空 → 不加租户过滤）；「归属」列的值来自
    `SysPrintTemplateOutDto.TenantName`，由 `GetPageListAsync` 末尾的 `TenantScopeLabels.FillAsync(...)` 回填（不落库）。
  - 新增模板必须先选租户，所以控制器多一个 `Tenants()` 动作（`[HttpPost]` → `TenantScopeLabels.OptionsAsync(Db)`）；
    权限码在 `BaseCore.Biz.Domain/DomainStartup.cs` 登记成 `sys_print_template:list`，**不新增按钮**。
  - 菜单两处都要改：`DBSeedService.Menus.cs` 的 `EnsurePlatformPrintTemplateMenu`（页签 `plat_ops_print`、OrderNo 6、挂 `sys_print_template:*` 四个按钮，
    老库靠它补齐）与 `DBInit.InitPlatMenu()` 的 1036 种子（`CreatePlatButtons(1036, "sys_print_template", new[]{"查询","新增","修改","删除"})`）；
    内置角色：AUDITOR 只给 `:list`，OPERATOR 给四条。加页签后同步改 `SeedContractTests` 的平台节点数与 `SelfTest` 的计数断言。
- **报表/打印页「会话失效」的判定口径：先问一句自己的资料，别只看状态码（2026-11-28 修「过期令牌停在"请从后台列表重新打开"」）**：
  后台对「没带令牌」回 **401**（`未提供访问令牌`），对「令牌过期/伪造」走 Furion `AppAuthorizeHandler` 的 Forbid 回 **403**，
  而「有令牌但角色没这项权限」**也是 403**——所以页面不能把 403 一律当过期。
  正确做法（`BaseCore.ReportHost/wwwroot/app.js` 与 `screen/screen.js` 的 `sessionAlive()` / `toLoginOrThrow()`）：
  收到 401 直接判定失效；收到 403 先 `POST /api/UiProfile/Load`（带同一个 bearer）探一次，
  取不到（403/401）才清令牌并 `location.replace(登录地址)`，取得到就报「没有权限」；
  探针的网络异常按「还活着」处理，避免抖一下就把人踢去登录页。
  **登录地址一律用 `adminLoginUrl()`，并且 `baseCoreBaseUrl` 为空串是合法值**——`""` 表示「站内根路径」，
  拼出来正好是 `/admin/login?app=reporthost`（相对地址），别用 `if (base)` 把这种情况挡掉（旧代码就是这么把跳转弄没的）。
  同理 `screen.js` 的 `hasAdminBase()` 要看 `baseCoreBaseUrl` **或** `MOUNT_PATH` 任一有值。
  （独立端口时 `wwwroot` 里只有 `_framework`，没有 `_content`，样式必须从主应用取）。
- **子服务退出登录要带 `&plat=1`，否则平台管理员会落到租户登录页（2026-11-28 修）**：
  打印/报表/任务这几个服务点「退出登录」时，会先把统一会话删掉（`/api/PlatAuth/Logout` 或 `/api/Auth/Logout`），
  等浏览器导航到后台的 `GET /admin/logout` 时，Cookie 票据已经无效、主体是「未认证」——那里只能按默认送去 `/admin/login`，
  平台管理员于是看到租户登录界面（用户报的就是这个）。`LogoutCoreAsync` 早就留了 `?plat=1` 这个「区域提示」，
  **只在不认证时生效**，所以三个服务的退出链接都要按自己手里的令牌算出身份再带上：
  `PrintHostEndpoints.LogoutAsync`（`PrintHostJwtValidator.IsPlatformUser`）、`JobHostEndpoints.Logout`（`JobHostJwtValidator`）、
  `ReportHost/wwwroot/app.js` 的 `bindLogout()`（`RH.state.identity.isPlatformUser`，身份由 `loadIdentity()` 从 `/api/UiProfile/Load` 记下）。
  租户用户**不带**该参数。新增子服务退出入口照此办理，别指望后台自己能读出来。
- **`SYS_APP` 里三个子宿主的入口地址现在会跟着配置自动对齐**：`DBInit` 的 `SeedJobHostApp` / `SeedPrintHostApp` /
  `SeedReportHostApp` 仍按 `(Code, TenantId)` 判重后只 `Insertable`，但紧随其后有三条 `BackfillSideHostApp(db, code, baseUrl, homePath)`
  ——它们是**配置派生的系统行**，每次启动都把 `Url`/`HomePath` 对齐到 `SideHostPaths.PublicBase(...)` 与各自 HomePath
  （`jobhost→/jobs`、`printhost→/list`、`reporthost→/`）。改 `*Host:PublicUrl` 后重启即可生效，别再手工 `UPDATE sys_app`。
  **回填不会降级**：配置算出来的地址是本机回环（`127.0.0.1`/`localhost`/`::1`）而库里已经是对外域名时跳过该行——
  演示实例（5199）与 IIS 部署共用同一个库，否则两边启动会互相把对方写的地址刷掉。MinIO 那行相反，仍然以页面上的值为准。
- **重建库让新的演示账号密码生效**：`DBInit.Demo.cs` 里的 `DemoTenantUserPassword` / `DemoPlatAdminPassword` 只在
  「账号还不存在」时写入（`InitDemoAccounts` 幂等、不覆盖已有密码），改常量后现库不会变。要生效就重建空库：
  `DROP DATABASE "BaseCoreShow" WITH (FORCE);` + `CREATE DATABASE "BaseCoreShow" OWNER ywz;`，并删掉 `F:\Out\BaseCore\AInitDB.txt`
  （它是「输出目录」级标记，存在就会跳过全量建表/种子）。**大小写敏感的库名必须走 `psql -f 文件`**——
  PowerShell 5.1 会吞掉 `psql -c 'CREATE DATABASE "X"'` 里的双引号，建出全小写的库，应用随后报
  `3D000: database "X" does not exist`。当前演示账号：`tenantadmin` / `DEFAULTAdmin` / `platadmin` 密码都是 `123456`，
  `admin` / `guest` 是启动时随机生成、写在日志「内置账号初始密码（随机生成）」里的那串。

## 架构概览

这是一个基于 **[Furion](https://furion.net)**（一套约定优于配置的国产 ASP.NET Core 框架）和 **[SqlSugar](https://www.donet5.com/Home/Doc)**（国产 ORM）构建的 **.NET 10.0** 模块化应用框架。它产出可再分发的 NuGet 包（版本 `1.0.0.11`，见 `Directory.Packages.props` 的 `VersionPrefix`），作为多租户 SaaS 应用的基础底座。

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
BaseCore.Base/               # 业务模块外壳：认证与流水号（2026-11 起 Ui* 控制器已整体迁到 Biz.Application）
    .Application/            #   控制器：Auth/PlatAuth/Captcha/ExtAppTicket/ApiAccessLog（类库，不是宿主）
    .Domain/                 #   AuthService、PlatAuthService、SysAppService、SysNumberRule/LogService
    .Model/ .ViewModel/      #   目前仅 GlobalUsing（实体与 DTO 以 DBCore 为准）
BaseCore.Biz/                # 业务模块（管理面）：Biz.Domain + Biz.Application，都是类库、不是宿主
    .Domain/                 #   26 个服务：Service/Platform（PlatConfig/PlatMenu/PlatRole/PlatRoleUser/PlatRolePermission）
                             #   + Service/Sys（SysUser/SysTenant/SysRole/SysMenu/SysOrg/SysParam/SysApiToken/SysOnline…）
                             #   + DomainStartup 与 Core 契约的适配器（OnlineSessionGateway/ApiTokenAuthenticator）
    .Application/            #   59 个控制器：11 个 Plat*Controller + 26 个 Sys*Controller + 19 个 Ui*Controller + 3 个其余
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

### 依赖方向（2026-11 解耦后，改代码前先看这一节）

`Biz.Domain → Core → DBCore.Domain`，箭头表示「可以引用」。**`BaseCore.Core` 不再引用任何业务模块**
（`.csproj` 里只剩 `BaseCore.DBCore.Domain`），`BaseCore.Biz.Domain.csproj` 反向引用 `BaseCore.Core`。

- Core 需要的业务能力一律以**契约**形式放在 `BaseCore.DBCore\BaseCore.DBCore.Domain\Abstractions\`
  （`namespace BaseCore.DBCore.Domain`）：`ILoginPermissionCache`、`IOnlineSessionGateway`、`IApiTokenAuthenticator`。
  实现与注册都在 `BaseCore.Biz\BaseCore.Biz.Domain`（`Service/OnlineSessionGateway.cs`、`Service/ApiTokenAuthenticator.cs`、
  `Service/Cache/LoginPermissionCache.cs`），由该项目的 `DomainStartup : AppStartup` 注册。
- 为什么放 DBCore.Domain 而不新建 `BaseCore.Core/Abstractions`：Core 与 Biz 都已引用 DBCore.Domain，
  不用再新增一层引用；先例就是 `Service/Base/ILoginPermissionCache.cs`。
- 接口令牌的前缀/请求头常量只有一份：`BaseCore.Dependencies\Comm\ApiTokenContract.cs`（`Scheme = "bcak_"`、`Header = "X-Api-Token"`），
  `SysApiTokenService` 与 `JwtHandler` 都引它，别再写字面量。
- 守卫测试 `BaseCore.Tests\ArchitectureTests.cs` 的 `Core_does_not_reference_business_modules` 会拦住回退：
  一旦 `BaseCore.Core.csproj` 又出现 `BaseCore.Biz`，或 `JwtHandler.cs`/`LoginCacheService.cs` 里重新出现
  `SysApiTokenService`/`SysOnlineService`，测试直接红。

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

菜单编码列宽：`SYS_MENU.Code` / `PLAT_MENU.Code` 自 2026-11 起是 **`varchar(50)`**（实体 `SysMenu.cs` / `PlatMenu.cs` 的
`Length = 50`，常量 `DBInit.Menus.cs` 的 `MenuCodeMaxLength = 50`）。**老库靠自愈加宽**：`CodeFirst.InitTables` 只 ADD COLUMN、
不会改已有列类型，所以 `DBInit.cs` 启动时会调 `DBInit.Schema.cs` 的 `EnsureVarcharColumnLength(db, "sys_menu"/"plat_menu", "code", 50)`
（幂等、只加宽不收窄，SQLite 跳过，DDL 兜底脚本 `sql/schema/postgresql/0014_menu_code_varchar50.sql`）。

**按钮编号与权限码的唯一口径（2026-11 起，别再写短码别名）**：

- 权限码 = `snake(控制器名) + ":" + 动作`；**按钮编号 = 权限码把冒号换成下划线**（`sys_db_connection:list` → `sys_db_connection_list`），
  不再为绕开长度限制手写短编号（`dbconn_list` / `import_cfg_tpl` / `print_tpl_list` 这类一律作废）。
- 历史上因编号列只有 `varchar(20)` 而出现的别名权限码**已全部废止**：`sys_op_log`→`sys_operation_log`、
  `plat_op_log`→`plat_operation_log`、`plat_api_log`→`plat_api_access_log`、`sys_print_log`→`print_log`、
  `plat_file`→`file`、`plat_admin`→`plat_user`、`plat_online`/`sys_online`→`ui_online_user`、`plat_app`→`sys_app`、
  `plat_db_connection`/`plat_dbconn`→`sys_db_connection`。`JwtHandler.CustomActionPermissions` 里对应的
  短码映射**已删除**，只剩「一个接口多个菜单/无菜单」这类真需要的显式登记。
- 老库靠启动期幂等迁移改名：`DBInit.Schema.cs` 的 `MigrateMenuPermissionCodes`（表 `MenuCodeRenames`，
  只改按钮行的 `Code`/`PermissionCode`，页签 `Code` 不动——补齐逻辑按页签 Code 定位）+ `MergeDuplicatePermissionButtons`
  （改名后同租户同权限码的重复按钮合并：授权挂到规范编号那行，多余行软删）。角色授权按 `MenuId` 关联，改名不丢授权。
- 页面 `PermissionPrefix` 必须等于控制器名（`BaseCore.Admin/Components/Pages/**`），
  `EntityCrud` 不会回落到 `Controller=` 推导，写错就是按钮可见但接口 403。

**要按角色授权的接口，一律先落菜单按钮（2026-11-14 起，「隐藏按钮」）**：

判据只有一句：**这个接口需不需要按角色区分**。需要 → 必须有菜单按钮承载；不需要（公用/运维/外部令牌）→ 显式登记免校验。

- 两个开关的分工（2026-11-14 按用户口径纠正，别再混用）：**`IsEnabled` = 功能开关**——停用节点连同整棵子树失效
  （导航不下发、`GetPermissionCodesByIds` 不授予、接口 403，连超管也拦，兜底在 `ButtonVisibilityFilter`）；
  **`IsVisible` = 界面显示开关**——只决定前端画不画这个入口，不影响角色授权、也不影响接口调用
  （`GetHiddenPermissionCodesAsync` 收集它只是为了「不画入口」，`GetPermissionCodesByIds` 只看 `IsEnabled`）。
  所以「菜单里能勾、页面上不给入口」的按钮保持默认的 `IsVisible = true`、页面里不放入口即可（先例 `ui_recycle:purge`）；
  把 `IsVisible` 关掉只是把入口藏起来，权限码照样授得出去。
- 业务模块自己的动作码**不要再写进 `JwtHandler.CustomActionPermissions`**，改成模块装配时
  `PermissionMapRegistry.Register("控制器.动作", "权限码")`（先例：消息中心
  `BaseCore.Messaging.Domain/MessageCenter/Services/MessageCenterServiceCollectionExtensions.cs` 的 `RegisterPermissionCodes()`，
  它是 `public` 的，只为让 `BaseCore.SelfTest` 在没有宿主时也能跑一次登记）。Core 里那份字典只留跨模块公用动作
  （文件流、打印备选码、定时任务触发、登录页展示配置这类）。
- 种子位置：`BaseCore.DBCore/BaseCore.DBCore.Domain/Method/DBInit.Menus.cs` 的 `SystemPermissionSeeds` /
  `PlatformPermissionSeeds`（`EnsurePermissionMenus` 幂等补齐：按 `PermissionCode + TenantId` 查重、软删行复活、
  强制 `IsVisible = true` 与 `IsLogOperation = MenuLogRules.ShouldLog(码)`、缺父页签整条跳过）。
- **主子表的子控制器 / 树控件单独用的控制器，也在菜单里补按钮**（2026-11-14 起）：`SysParamType`（数据字典左树）与
  `SysImportConfigField`（导入配置明细）各补 `sys_param_type:*` / `sys_import_config_field:*` 四条
  （系统段进 `SystemPermissionSeeds`，平台段进 `PlatformPermissionSeeds`），平台内置角色的种子（`PlatRoleSeeds`）同时给这些码。
  这些接口是 `MasterDetailPanel`/`TreeDetailPanel` 在调的，**页面按钮显隐必须用那个控制器自己的前缀**
  （`TreeDetailPanel.TreePermissionPrefix` 按 `TreeController` 推导、`DetailPermissionPrefix` 写子控制器），
  否则「按钮看得见、点下去 403」或「给了权限却看不到按钮」。历史上这里曾用 `PermissionMapRegistry` 把子控制器映射到父页
  （`PermissionMaps.cs` 已删，用户要求改为落到菜单按钮），别再恢复映射。
- 已经补好的隐藏按钮：`ui_recycle:status|list|restore|purge|setenabled|export`（挂 `sys_config` 与 `plat_config`）、
  `ui_online_user:list|kick`（挂 `sys_online`、`plat_ops_online`）、`sys_import_config:export|import`、
  `plat_config:device_single_login`。页面按 `UiSession.PermissionCodes` / `HiddenPermissionCodes` 决定入口是否出现
  （见 `EntityCrud.State.cs` 的 `_canRecycle`、`TreeDetailPanel.ResolveRecycleAsync()`）。
- **装饰性的「状态 / 开关」接口要挂备选码，别只认自己那个精确码**：`UiRecycle/Status` 只返回「垃圾站开着没」，
  而入口是按 `ui_recycle:list` 显隐的 —— 角色勾了「查询」没勾「状态」时，网格首帧照样去问开关，弹出来的却是
  「未授权访问接口 ui_recycle:status，请联系管理员授权」（2026-11-14 TEST 账号在 `/admin/sys/print` 实测）。
  现在它登记成 `["UiRecycle.Status"] = ["ui_recycle:list", "ui_recycle:setenabled", "ui_recycle:status"]`（多码任一命中），
  自检「装饰性状态接口带备选权限码」会守着 `ui_recycle:list` / `ui_recycle:setenabled` 两个备选码不被删掉。
  新增同类接口（页面一进来就问一次的元数据）照这个写：**判定口径 = 能看见入口的码**，而不是再造一个「状态」按钮。
- `BaseCore.SelfTest` 的「接口权限码都有菜单按钮承载」会扫源码比对两边，漏承载即失败；
  页面外白名单只允许 `print_job:` / `print_barcode:list` / `print_log:add`（备选码 `sys_print_template:list`）、
  `open_message:`（接口令牌路径）、`mq_outbox:`（发件箱运维接口，没菜单页）。新增这类例外要在自检里写清理由。
- **按钮编号必须等于权限码把冒号换成下划线，老库的旧编号由种子自动归一**：同一个权限码在库里若是两行重复
  （历史手写编号 `ui_recycle` 与规范编号 `ui_recycle_status` 并存），角色授权树和界面入口都会互相带偏。
  `EnsurePermissionMenus` 的 `existed` 分支会调 `NormalizeLegacyPermissionButton`（系统）/`NormalizeLegacyPlatButton`
  （平台）：规范编号那行不存在就**原地改名**（保留 `Id`，角色授权继续有效）+ `IsVisible/IsEnabled = true` +
  `IsLogOperation = MenuLogRules.ShouldLog(码)`；已存在则把不可见的旧行软删（两条都可见时留给
  `DBInit.Schema` 的重复按钮合并）。所以**新增种子时把编号写规范**（`Prefix + "_" + Suffix`，或显式 `Code`），
  别依赖归一兜底。

**平台「基础数据」与平台内置角色的授权种子（2026-11-14 补齐，改这块先看这几条）**：

- 平台「基础数据」9 个页签（`plat_basedata_config|tenant_config|param|import|menu|role|number|app`、`plat_bd_org`）
  过去**一行按钮都没有**：页签由 `DBSeedService.EnsureBaseDataMenus` 建、按钮靠 `PlatformPermissionSeeds` 挂，
  而平台段种子原本只登记了租户管理 / 配置 / 日志 / 运维那几组 —— 结果非超管平台角色进基础数据页一律 403，
  「角色授权」弹窗里也勾不到 `sys_config:*` 之类的码。现在 `PlatformPermissionSeeds` 有这 9 个页签的按钮
  （`sys_config` 4 / `sys_tenant_config` 2 / `sys_param` 7 / `sys_import_config` 7 / `sys_menu` 8 / `sys_role` 4 /
  `sys_number_rule` 6 / `sys_org` 4）。
- **`plat_basedata_app` 与 `plat_config` 的 `ui_recycle:*` 有意不重复登记**：平台段按 `PermissionCode` 全局查重
  （`EnsurePlatformPermissionMenus` 不区分父页签），同一个码只能落在**一个**页签下 —— `sys_app:*` 留在
  `plat_sys → plat_app`、`ui_recycle:*` 留在 `plat_config`。页面按控制器口径取码，功能照样通。
- **顺序约束**：`EnsureBaseDataMenus` 必须跑在 `EnsurePermissionMenus` **之前**（在 `DBInit.cs` 的 `menuDb` 段里，
  紧跟 `EnsurePlatformFileMenu`）。平台段种子按「父页签 Code」挂按钮，父行不存在就整条跳过 —— 顺序反了新库
  首次启动就一份基础数据按钮都建不出来。
- 平台内置角色只有 3 个（`DBInit.InitPlatRole`：`SuperAdmin` 直通 / `AUDITOR` 审计员 / `OPERATOR` 运营人员），
  授权口径收口在 `DBSeedService.cs` 的 `PlatRoleSeeds`（`MenuCodes` 管左导航、`PermissionCodes` 管接口）：
  **审计员** = 全平台只读 + 租户审核（通过 / 驳回）；**运营人员** = 租户全生命周期 + 基础数据维护
  + 平台配置里的界面品牌 / 垃圾站运维 + 消息中心维护 + 运维读写（可踢人、可传文件）。
  两个角色都**不给** `plat_role|plat_menu|plat_user|plat_api_token`，也不给单点登录 / 登录验证码这类安全开关。
- 租户侧的访客（内置「普通用户 / 访客」角色）由 `EnsureAllTenantGuestPermissions` **逐租户**补只读：
  菜单作用域取自 `SYS_MENU.TenantId`，只给非按钮行 + `{前缀}:list`。以前只补默认租户，
  新开租户的访客登录进去侧边栏是空的。
- 平台角色的「能看到哪些页签」不再由建菜单的代码一把梭授给所有角色：`EnsurePlatformFileMenu` /
  `EnsurePlatformMessageCenterMenus` 只建行 + 给所有平台角色补**页签**，按钮按 `PlatRoleSeeds` 分角色下发。
  老库里已存在的多余授权不会被回收（那是用户数据），改口径请到「角色授权」里手工调整。

**菜单按钮「记录操作日志」规则：查询类按钮固定关闭（2026-11 起，改菜单相关代码照此办理）**：

按钮的 `IsLogOperation` 只对写操作有意义。权限码动作（`{编码}:{动作}` 的最后一段）属于查询类时**一律不记录操作日志**，
判定收口在 `BaseCore.DBCore.Method.MenuLogRules`（`QueryActions`：`list/query/get/detail/tree/page/count/stat/stats/search/options/view`，
用 `ShouldLog(权限码)` / `IsQueryPermission(权限码)`，不要再手写 `EndsWith(":list")`）。三处必须同一口径：

1. **菜单种子**：`DBInit.CreateButtons`、`CreatePlatButtons` 与 `DBInit.Menus` 的按钮补齐（系统/平台两套）；
2. **老库回填**：`DBInit.Schema.BackfillQueryButtonLogSwitch`——把按钮全量读出来在内存里按规则判定再按 Id 批量更新
   （后缀太多，SQL 写不出那么长的 OR）；一次性标记是 `SYS_CONFIG.Code = sys.menuLogBf`，值 `2` = 现行口径，见到旧值 `1` 会再回填一次并升到 `2`；
3. **菜单保存**：`SysMenuService.NormalizeAsync`（按钮分支）/ `PlatMenuService.NormalizeAppCodeAsync` 强制 `IsLogOperation = false`，
   所以界面上那个开关对查询按钮只是显示，勾上也存不进去（别改成「提交什么存什么」）。

注意这不是在改 `OperationLogFilter` 的白名单：查询动作本来就不在白名单里（成功不落日志），这条规则解决的是
「死开关误导 + 老数据不一致」。查询接口**抛异常**时过滤器仍会兜底记一条「调用失败」，不受这个开关影响。

`Strict` 下新增接口必须能落到权限码：动作名以前缀表（`Get/List/Add/Upd/Del…`）推导；**自定义动作名必须登记**——业务模块用
`PermissionMapRegistry.Register`（见上节「隐藏按钮」），Core 公用动作才写 `JwtHandler.CustomActionPermissions`
（或整类/单动作加进 `SelfServiceControllers`/`SelfServiceActions` 作为显式免校验，如 `UiGrid`/`UiDict` 与登录页展示配置）。`BaseCore.SelfTest` 的「接口权限码覆盖率」用例会扫描全部控制器动作，漏登记即失败。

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

#### 数字 / 布尔枚举列一律挂数据字典（列规格写 `dict:`）

**规矩：实体里凡是「数字枚举」或「布尔」列，列表页的列规格都必须写成 `字段|标题|select|||||dict:字典编码`。**
不允许再出现下面三种写法（它们分别对应三个线上问题）：

- 只写 `"isReadText|状态"` 这种「服务端拼文案」的列——`SysMessageOutDto.IsReadText` 一直没人赋值，页面上状态列就是**空白**；
- 直接写裸字段（`"channel|渠道"`）——列表里显示 `0`/`1`，用户看不懂；
- 在表单里内联 `0=无,1=Bearer 令牌,…`——字典加了取值页面看不到，改一处漏一处。

同一个 `dict:` 规格同时解决三件事，这三件是一套、不能只做一半：

1. **列表单元格**：`EntityCrud.Columns.cs` 的 `Cell(...)` 用字典把库里的原始值（`option.Key` = 字典 `Value`）映射成中文，格子不再出现数字；
2. **查询行下拉**：`EntityCrud.Filters.cs` 的 `FilterOptionsOf(...)` 对 `dict:` 列直接取同一份字典项，表头筛选下拉与列表显示天然一致；
3. **表单下拉**：`select` + `dict:` 的编辑弹窗也用字典项，新增/编辑时提交的仍是 `Value`（数字/`true`/`false`）。

配套的硬约定：

- **字典 `Value` 必须等于库里的原始取值**：int 枚举写 `"0"`/`"1"`，布尔列写 `"true"`/`"false"`（先例 `ENABLE_STATUS`、`READ_STATUS`、`PRINT_LOG_RESULT`）。写成 `"是"`/`"否"` 会让下拉选完筛不出数据。
- **有 C# 枚举的进 `EnumDictionarySeeds`**（编码 = 英文枚举名、值 = 数字、文案 = `[Description]`）；**没有枚举的 int/bool 常量进 `ExplicitDictionarySeeds`**（如 `SysJobAuthType`/`SysJobRuntimeStatus`/`SysJobStatus` 是 `static class` 里的 `const int`，编码写 `None`/`Bearer`/`Normal`/`Running`…）。动作码这类「库里存小写英文码」的列，编码仍是英文标识符、`Value` 写小写动作码（`PRINT_LOG_ACTION`）。
- **服务端列表必须 `.Where(search)`**（`SqlSugarExtensions` 的 `Where<T, TSearch>`）：表头查询行的条件、表头排序全靠它收口；漏了这一层，页面上的下拉选了也没有任何效果（`MessageInboxService`/`MessageLogService`/`PlatJobController.List` 就是漏掉后补上的）。
- **模糊框那条条件要先摘出来**：网格的快捷查询发的是 `filedParams` 里带 `IsKeyword` 标记的一条，它自己拼多列 OR；不摘掉的话会以原列名进去当单列条件，或者在联表页面被白名单校验直接 400。统一用 `BaseSearchExtensions.TakeKeywordParam(this BaseSearch)`，再让其余条件走 `.Where(search)`。
- **字典类型编码不超过 20 个字符**：`SYS_PARAM_TYPE.code` 是 `varchar(20)`，超长 INSERT 直接 `22001: value too long`，而且异常会把整轮种子带停——所以 `MESSAGE_SUBSCRIBER_TYPE` 这种写成了 `MSG_SUBSCRIBER_TYPE`。种子函数现在会先校验长度，超长就 `[降级]` 日志跳过（`MaxDictTypeCodeLength = 20`），别再靠数据库报错来发现。
- 新增这类列时**同时**改三处：枚举/常量、`DBSeedService.Dicts.cs` 的种子、页面列规格；然后重启宿主让 `EnsureAllTenantEnumDictionaries` 幂等补齐，最后确认 `sys_param_type` 里出现了新字典编码。

#### 表单里的字典下拉：项多的自动换成可搜索下拉（2026-11-19 起，别再用原生 `<select>` 装长字典）

**规则一句话：页面照旧只写 `dict:编码`，代码里不要为“好选”另起炉灶。** 表单里字典项数量超过
`EntityCrud.Form.cs` 的 `DictSearchThreshold`（当前 **10**）时，`EntityCrud.razor` 自动改用
`BaseCore.Admin\Components\Shared\DictSelect.razor`（可搜索下拉）；不超过阈值的仍用原生 `<select>`，
没有第二个开关要配。

- 为什么：原生 `<select>` 的候选项只能靠鼠标在长列表里找——中文名没法键盘定位、不展开看不到有哪些项、
  每行只能写一列（`升 L` / `毫升 ML` 这种只能二选一）。计量单位字典 25 项时用户的原话就是「好难用」。
- `DictSelect` 的交互（与 `SuggestInput` 同一套 `.bc-suggest` 样式）：点开面板（固定限高 + 内部滚动），
  按**中文文案或编码**包含匹配（输入 `千` 或 `kg` 都能筛到「千克」），每行左侧文案右侧编码；
  点选 / 回车选第一条 / Esc 收起 / 框内 × 清空；失焦丢弃筛选词并恢复选中项文案——**不接受自由文本**，
  值只能来自字典（提交的仍是字典 `Value`，不是文案）。
- **表头查询行的字典筛选仍用原生 `<select>`**（`EntityCrud.razor` 的 `bc-filter-row`）：列宽只有一格，
  浮层面板会盖住表格；而且 `data-column-filter-input` 上有回归脚本在按它定位。别顺手改成 DictSelect。
- **字典项顺序 = 种子顺序**：`UiDictController.LoadAsync` 按 `OrderBy(x => x.Id)`（雪花 = 插入顺序）返回，
  所以 `ExplicitDictionarySeeds` 里**把高频项排在前面**就是下拉里的顺序（先例 `UNIT`：个/台/套/箱/包/袋…，
  重量/体积/长度类排后面）。`SYS_PARAM` 没有排序字段，不要指望界面侧再排一次。
- 新加字典/枚举列，页面只改字段规格；想确认「常用项在前 + 能搜到」，重启宿主后在「新增」弹窗里点开该下拉即可。

#### 表单字段规格的第 10 段 `def:`（新增默认值）

`UiFieldCatalog.Parse` 现在按 `|` 拆 **10** 段（顺序别记错）：
`名称|标题|类型|options(1=正常,2=禁用)|必填|source|edit|dict:编码|show:字段=值1,值2|def:默认值`。
写满 10 段要 9 个竖线，例如 `unit|计量单位|select|||||dict:UNIT||def:PCS`（倒数第二段留空 = 无显示条件）。

- 含义：**只在「新增」时**把该值填进表单；编辑用库里的值、复制用源行的值、`FixedFilters` 预置的上级字段都不覆盖。
- 值必须是**提交值**（字典 `Value` / 枚举数字 / 布尔字面量），不能写中文文案：`def:PCS` 而不是 `def:个`、`def:0` 而不是 `def:未分级`。
- 应用时机在 `EntityCrud.Form.cs` 的 `OpenFormAsync` 里，放在「字典/来源候选取回之后」——反过来的话
  弹窗首帧 select 还没有 option，浏览器会把值清空、Blazor 之后不再回写。
- **坑（踩过两次）**：`EntityCrud.Columns.cs` 的 `Enrich(UiFieldDefinition)` 会按实体元数据**重建**字段定义并
  逐项拷贝。新增 `UiFieldDefinition` 属性时**必须在 `Enrich` 里显式带过去**，否则页面写了也不生效
  （`def:` 默认值和 `show:` 显示条件都因为漏拷而整段失效过）。`Enrich` 命中不了元数据时会原样返回，所以别靠“我这页没配元数据”蒙过去。

#### 来源下拉（`select|||控制器:值字段:文本字段`）的值字段决定提交类型

`EntityCrud` 提交表单时按字段类型还原 JSON（`UiFieldCatalog.ToJsonValue`）：`bool` → 布尔、`number` → 数字、
`select` → 数字或布尔或字符串。**来源下拉不会一律当数字**：值字段是 `id` 才按数字提交（雪花主键 → `decimal` 列，
如 `SysOrg:id:name`、`PlatMaterialCategory:id:name`），取 `code` / `name` 这类业务字段时按**字符串**提交
（`SourceValueFieldOf` 取第二段，缺省 `id`）。

- 这条是 2026-11-19 的线上故障收口的：公共数据四个页签的「所属行业」原来写成 `PlatMaterialIndustry:id:name`，
  提交的是行业主键（`872044985266245` 这种），`ToJsonValue` 把它数字化，后端 `string? IndustryCode` 绑不上，报
  `{"$.industryCode":["The JSON value could not be converted to System.String…"]}`；而且即使能绑上，落库的是 id，
  `PlatMaterialService` 的校验（`.Where(x => x.Code == data.IndustryCode)`，`PlatMaterialService.cs:241`）也查不到。
  现在三处都改成 `PlatMaterialIndustry:code:name`——**`IndustryCode` 列存的是行业 `Code`（保存时统一大写），不是主键**。
- 新增这类「字符串列 + 来源下拉」的字段，规格里写 `:code:name`（或 `:name:…`），别顺着主键习惯写 `:id:name`；
  业务编码可能整串都是数字（`"0012"`），走 `id` 分支会被数字化，症状就是上面的
  `The JSON value could not be converted to System.String`。

#### 流水号列（「列设置 → 编号规则」）什么时候取号

取号收口在 `BaseCore.Admin\Components\Shared\EntityCrud.Form.cs` 的 `FillAutoNumbersAsync(bool force)`，
只在两处调用，别在页面里另写取号逻辑（取号要消耗号码，重复调用会出现跳号）：

- `OpenFormAsync` 里 `row is null` → `force: false`：**新增**弹窗打开时给还空着的字段取号；
  编辑不取号（保留原值、不消耗号码），`FixedFilters` 预置的上级值也不会被覆盖。
- `SaveAsync` 里「交互关闭」**不勾选**且是新增 → `force: true`：保存成功后**再取一次号**，
  用户接着填下一条；不重新取的话框里还是刚保存掉的号码，再存一次就撞唯一索引。
  勾了「交互关闭」（弹窗自动关）就不需要——重开弹窗时会走上面那条。
- 只认 `Kind = text` 的列（列设置里也只允许给文本列绑规则），取号失败只 `Toast.Danger` 提示、不阻塞新增。

#### 列表里的外键列：显示名称，不显示主键（2026-11-19 起，联表 + `QueryColumns`）

**规矩：网格里凡是外键（分类、行业、租户、组织、用户…），不要把那串雪花主键摊给用户看。**
列规格改成显示名称的派生列，值由服务端联表带回来。先例是「公共数据 · 物料信息」的「分类」列：
原来写 `"categoryId|分类"`（列表里是 `872046535397445`），现在写 `"categoryName|分类"`。
表单不受影响——`EditFields` 里「所属分类」仍是 `PlatMaterialCategory:id:name`（提交主键给 `decimal CategoryId`）。

服务端（`PlatMaterialService.GetPageListAsync`，照这个写）：

- `.LeftJoin<PlatMaterialCategory>((m, c) => m.CategoryId == c.Id && c.IsDeleted == false)`：
  软删条件写进 Join 里，别写外层 `c.IsDeleted == false`，否则分类被软删会把整条物料连坐过滤掉。
- **Join 之后必须有一条恒成立的显式条件** `.Where((m, c) => !m.IsDeleted)`（语义与全局软删过滤器重复，但不能删）：
  SqlSugar 给联表查询拼全局过滤器时，外层一条显式条件都没有就会拼成
  `... ON (...) WHERENOT ( "m"."isdeleted"=true ) AND NOT ( "c"."isdeleted"=true )` —— `WHERE` 和 `NOT`
  之间少一个空格，PostgreSQL 直接 `42601: syntax error at or near "WHERENOT"`（接口 500，日志里能看到完整 SQL）。
  表头条件全是 `WhereIF`（可能一条都不命中），所以不能指望它们兜住。
- 投影**逐列写出**：SqlSugar 的两表 `Select((a,b) => new Dto{…})` 没有 `isIgnoreError` 重载（单表的
  `.Select(x => new Dto { Id = x.Id }, true)` 才有），漏写的列一律是默认值。`CreatedId`/`UpdatedId` 必须带上，
  否则 `FillAuditNamesAsync` 回填不出创建人/修改人；`CreatedUser`/`UpdatedUser`/`CreatedBy`/`UpdatedBy` 是
  `IsIgnore` 的内存属性，不能写进投影。
- DTO 上只加一个 `public string? CategoryName { get; set; }` 就够了，**不需要** `[SugarColumn(IsIgnore)]`：
  单表 `Select(..., true)` 只按真实列映射，多出来的属性不会进 SQL。

页面（`BaseCore.Admin\Components\Pages\Plat\PublicData\Material.razor`）：

- `Columns` 用派生列名；同时加 `QueryColumns="@QueryColumnMap"`，把列名翻成「别名.列名」：
  `"code=m.Code,name=m.Name,spec=m.Spec,industryCode=m.IndustryCode,categoryName=c.Name,unit=m.Unit,grade=m.Grade,isEnabled=m.IsEnabled,remark=m.Remark,createdTime=m.CreatedTime"`。
  **别名就是接口里 `Select((m, c) => …)` 的 lambda 参数名**，写错一个字母表头查询直接 400
  （`未声明的表别名：x（本接口声明：m/c）`）。
- 不配 `QueryColumns` 的后果：`code`/`name` 这类两张表都有的列不带别名，服务端报
  `字段 name 在联表查询里属于多张表（m/c），请用 tableAs 指明表别名`；`categoryName` 更是既不能筛也不能排。
- 表头筛选/排序发出去的是**翻译后的字段名 + 别名**（`EntityCrud.Columns.cs:149 QueryFieldOf`：列设置里手填的
  查询字段 > `QueryColumns` > 裸列名），所以页面列名和接口字段名不一致也没关系。
- 派生列不需要额外处理：`QueryColumns` 之外的 `custom` 类型会自动「仅显示 + 不可排序 + 无筛选入口」；
  这里用的是普通文本列 + `QueryColumns` 映射，排序/筛选天然可用。

验证口径（冒烟一次就够，不要造数据）：`POST /api/PlatMaterial/List` 的 ①裸请求 ②`sortField=Name` +
`sortTableAs=c` ③`filedParams=[{filedName:"Name", tableAs:"c", filedValue:"TEST", conditionalType:0}]` 都应 200，
且行里 `categoryName` 是名称；④故意发不带别名的 `filedName=Name` 应 400 并提示「属于多张表」。

### 公共数据 · 物料属性（EAV 取值）怎么落

物料是「一张跨行业主表 + 行业扩展字段」，四张表是一条链，**加行业不改表结构**：

`PLAT_MATERIAL_INDUSTRY`（行业包）→ `PLAT_MATERIAL_CATEGORY`（分类树，带 IndustryCode）→
`PLAT_MATERIAL`（物料：`IndustryCode` + `CategoryId` + `Unit` + `Grade`）→
`PLAT_MATERIAL_ATTR`（属性定义）+ `PLAT_MATERIAL_ATTR_VALUE`（取值，唯一索引 `(MaterialId, AttrId)`）。

- **「某物料该填哪些属性」的判定只有一份**：`BaseCore.Biz\BaseCore.Biz.Domain\Service\Platform\PlatMaterialAttrValueService.cs`
  的 `ApplicableAttrsAsync` —— 属性停用不显示；`IndustryCode` 为空串 = 所有行业通用，否则要等于物料的 `IndustryCode`；
  `CategoryId = 0` = 该行业全部物料，否则要等于物料的 `CategoryId`。界面**不许再算一遍**（两端各算一套，迟早在“空 vs 0”上走偏）。
- **入口是物料行的「属性」按钮，不是菜单页**：`EntityCrud` 的 `<RowActions Context="row">` 挂
  `BaseCore.Admin\Components\Shared\MaterialAttrValueEditor.razor`（按钮 + 弹窗，按 `DataType` 渲染
  text/number/date/bool(是/否，三态：留空 ≠ 否)/select(候选值)）。权限码 `plat_material_attr_value:load|save`
  由控制器名推导，按钮由 `DBSeedService.Menus.cs` 的 `EnsurePublicDataMenus` 挂在 `plat_pd_material` 页签下
  （主子表的子控制器也必须有菜单按钮，否则非超管勾不到码、页面上看不到入口）。
- **值按类型分列存，界面统一按字符串提交**：服务端 `ResolveValue` 按属性定义的 `DataType` 解析后只落一列
  （`ValueText`/`ValueNumber`/`ValueDate`/`ValueBool`），其余列置空；前端自己决定落哪一列的话，
  属性改类型后会留下半截在另一列的历史数据。候选值匹配大小写不敏感、入库统一成定义里的写法。
- **清空 = 软删那一行**（`IsDeleted = true`）：唯一索引 `(MaterialId, AttrId)` 不认 `IsDeleted`，硬删再插会撞索引；
  再次填写时读行要带 `IgnoreAllFilters()` 把软删行捞回来复活，否则 `23505`。
- 三处删除守卫（都是"先清下游再删"）：删物料要没有属性取值、删属性要没有被引用、删分类要下面没有物料；
  提示文案在 `PlatMaterialService.cs:160` / `PlatMaterialAttrService.cs:118` / `PlatMaterialCategoryService.cs:131`。
- **两个「单位」别混**：`PLAT_MATERIAL.UNIT` 是物料计量单位（字典 `UNIT`、大写短码 PCS/KG），
  `PLAT_MATERIAL_ATTR.UNIT` 是属性自用单位（自由文本，如 g / mm），只用于弹窗里的提示，不参与换算。
- `PLAT_MATERIAL` 的 `Brand` / `Barcode` 列**已从实体与界面移除、DDL 里保留不删**（删列丢历史数据，CodeFirst 也不收窄已有表）：
  品牌是「供应商-物料」关系的属性、条码一个物料可能多个（箱码/袋码/批号码），都属于关系表而不是主数据。
  `GRADE` 是后加列（`MaterialGradeEnum`：未分级/A/B/C，字典 `MATERIAL_GRADE`），老库靠
  `sql/schema/postgresql/0025_plat_material_grade.sql` 与 `DBInit.cs` 的 `EnsureIntColumnBackfilled(...,"plat_material","grade",0)` 自愈。

#### 属性取值弹窗的版式（2026-11-19 起：长内容一律多行，别再排成一列输入框）

属性是「一行一个扩展字段」，字段数量随行业增长（中医药这套有 17 个），所以**弹窗必须按内容长短分版式**，
不能所有字段都用「标签 + 单行输入框」竖着堆——功效主治、用法用量这类一段话在单行框里只能看见十几个字
（用户对这个弹窗的原话就是「字段内容长的用多行文本显示，美化下界面」）。

落地在 `BaseCore.Admin\Components\Shared\MaterialAttrValueEditor.razor` + `BaseCore.Admin\wwwroot\app.css` 的
`bc-attr-*` 一节，规则（新行业 / 新 EAV 编辑器照这个写）：

- **两列网格 + 长字段整行**：`.bc-attr-grid` 两列，短字段（药性、药味、归经、单位）并排；
  长字段加 `.bc-attr-field-wide` 横跨整行。窄屏（`max-width: 720px`）自动退成单列。
- **什么算长文本，判定只写一处**：`IsLongText(row)` —— 仅 `DataType = text` 时成立，命中任一条件即为长文本：
  ① 编码在 `LongTextCodes`（`tcm_origin/tcm_efficacy/tcm_usage/tcm_contra/tcm_processing/tcm_origin_place/tcm_storage/tcm_standard/tcm_first_record`）；
  ② 字段名含 `LongTextKeywords`（功效/主治/功能/用法/用量/注意/禁忌/炮制/贮藏/产地/基原/来源/描述/说明/备注/症状/组成/方解/出处）；
  ③ 值已经超过 40 字。**新行业属性不用改代码**：名字带上这些词就自动多行，或把编码加进 `LongTextCodes`。
- **多行框的参数**：`rows = Clamp(值长度 / 48 + 3, 3, 10)`（空值也给 3 行，让人知道这里能写一段）、
  `maxlength = 500`（`PLAT_MATERIAL_ATTR_VALUE.ValueText` 的长度）、字段下方显示 `已输入 / 500` 字数；
  CSS 里再加 `field-sizing: content`，支持的浏览器会随内容自动撑高（不支持的按 rows 显示，不会挤成一行）。
- **每个字段的标签行固定四件**：名称、`必填`（仅 `IsRequired`）、`多行` 标记（仅长文本）、属性编码（靠右、等宽小字）。
  编码是给排查用的：看到一个值不对劲，不用翻另一页就知道它对应哪个属性定义。
- **不要用复选框表达布尔属性**：`false` 和「没填过」必须能区分，布尔一律三态下拉（`（未填）` / `是` / `否`）。
- **空值 = 不记录该项**：占位文案写「（未填写）」，不要写「无」；保存时空串交给服务端软删那一行（见上一条）。
- **空态要说下一步**：属性定义一条都没有时，弹窗里写清「去『公共数据 · 物料属性』按行业/分类加属性定义」，
  不要只留一个空白弹窗。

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
  "Minio": { "Endpoint": "http://localhost:9000", "AccessKey": "", "SecretKey": "", "Bucket": "basecore", "UseSSL": false,
             "PublicBaseUrl": "/api/file/stream" }
}
```

- 元数据落在 `SYS_FILE`（CodeFirst 自动建表），按租户隔离；`IsPublic=false` 的文件匿名访问返回 401。
- 上传先落临时文件并流式计算 SHA256，超过 `MaxSizeMB` 立即中断；对象键为 `{bizType}/{yyyy}/{MM}/{dd}/{雪花Id}{扩展名}`。
- 本地存储的 `url` 指向 `/api/file/stream?fileKey=...`；MinIO 默认走预签名地址（上限 7 天），桶首次写入自动创建且保持私有。

#### MinIO 只有一个公网入口时（IIS 8888 + 隧道）：`PublicBaseUrl` 走站点自己的 stream

**结论：MinIO 不需要第二个端口、不需要 Nginx、也不要把 MinIO 挂成子应用。** 做法是让文件地址回到站点自己的
`/api/file/stream?fileKey=…`（`FileController.Stream` 经进程流式输出，`[AllowAnonymous]` + 非公开文件 401），
MinIO 只监听 `127.0.0.1:9000`、桶保持私有。

- **子路径挂载（`/minio/*`）走不通**，别试：MinIO 不支持子路径部署；S3 SigV4 的规范请求路径里带桶名，
  代理（IIS ARR / nginx）把 `/minio` 前缀剥掉后签名必错。要么独立主机名/端口，要么应用代理——就是上面这条。
- 配置：`FileStorage:Provider = "Minio"` + `Minio:PublicBaseUrl = "/api/file/stream"`。配了 `PublicBaseUrl` 时
  `MinioFileStorageProvider.GetUrlAsync` 直接返回 `{PublicBaseUrl}?fileKey=…`，不再生成预签名 URL；
  没配则回预签名，那种形态要求浏览器能直连 `Endpoint`。
- **地址「库优先、appsettings 兜底」**：后台「应用配置」里有一行 `code = minio`（`SysAppTypeEnum.External`，无菜单），
  它的 `Url` 就是 MinIO 地址；文件服务按 `MinioEndpointResolver` 读它（60 秒缓存），库里没有/停用/地址为空才回落
  `FileStorage:Minio:Endpoint`。所以在页面上改地址不用登服务器、不用重启，最多 60 秒生效。
- 种子在 `DBInit.SeedMinioApp`（`DBSeedService.MinioAppCode = "minio"`），**只插不更新**：行建出来以后以页面上的值为准，
  别改成每次启动用 appsettings 覆盖用户改过的地址。
- IIS 侧 MinIO 用**计划任务**起，不要用 `minio.json` 的自启（应用池身份是 `ApplicationPoolIdentity`，
  建不了 `C:\WINDOWS\system32\config\systemprofile\.minio`，会 `FATAL Unable to initialize the (deprecated) config directory`）：
  `F:\Out\MinIO\start-minio.cmd`（`MINIO_ROOT_USER=Admin` / `MINIO_ROOT_PASSWORD=Admin1234`，
  `minio.exe server D:\minio-data --address :9000`，日志 `logs\minio.out.log`），
  计划任务名 `BaseCore MinIO`（`AtStartup` + `SYSTEM` + `RunLevel Highest`），用 `Register-ScheduledTask` 注册
  （`schtasks /Create` 在 PowerShell 里带引号会报 `Mandatory option 'sc' is missing`）。
  部署侧 `minio.json` 的 `Enabled` 保持 false（`SkipWhenPortInUse=true` 也会跳过，但别指望它自愈）。
- 端到端自检口径：登录 → `POST /api/file/upload`（multipart `file`）→ 返回的 `url` 必须是 `/api/file/stream?fileKey=…`
  → 带令牌 GET 该地址拿回的字节 SHA256 与上传文件一致、匿名 GET 返回 401；对象应出现在 `D:\minio-data\<桶>\<fileKey>`。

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
- **`Enabled=false` 也要能启动**：`Messaging` 节默认关闭，此时只注册 `IOutboxPublisher` 的占位实现
  `DisabledOutboxPublisher`（`BaseCore.Messaging.Domain/Outbox/DisabledOutboxPublisher.cs`），
  读/维护类接口（消息模板、订阅、发件箱查询）照常可用，只有**真投递**才抛
  `消息队列未启用（Messaging:Enabled=false），无法投递消息到队列 {queue}`。2026-11 前这里是「直接 return」，
  导致没有 RabbitMQ 的部署一启动就 `Unable to resolve service for type 'IOutboxPublisher'`（消息中心的 CRUD 服务强依赖它）。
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

#### 多套部署共用同一个 RabbitMQ：队列名字空间（2026-11-22 起，加消息队列前必读）

- **问题**：队列名是 broker 上的全局资源。同一台机器/同一个 RabbitMQ 上跑两套 BaseCore 时，
  两边的 `basecore.log`、`basecore.message.dispatch` 等**是同一条队列**——消息会被对方抢走并各自 ACK，
  日志/站内信随机丢；两边 Qos、重试参数不一致时后启动的那个还会 `406 PRECONDITION_FAILED` 起不来。
- **隔离的决定性因素是队列名，不是交换机**：交换机只做路由，真正被"抢"的是队列的消费位点。
  所以 `MqNaming` 是**队列、交换机、路由键三样一起加**前缀，只改交换机名等于没隔离。
- **名字空间取值**：`Messaging:Namespace` → 顶层 `AppCode` → `Messaging:AppName`，依次回落；全空则不加前缀
  （与老部署的队列名完全一致）。生效形式 `{名字空间}.{原队列名}`，如 `BaseCoreDemo.basecore.log`。
- **租户不进名字空间**：一套部署服务全部租户，消费者本来就是共享的，租户已经在消息载荷的 `TenantId` 里；
  把租户编号塞进队列名只会让消费者按租户翻倍，不会多隔离出任何东西（用户 2026-11-22 提的
  「AppCode + 租户编号作交换机」中的租户维度按此不采纳，AppCode 维度已落地）。
- **消费者侧**（`BaseCore.Messaging.Application/MessagingServiceCollectionExtensions.cs`）：`AddBaseCoreMessaging`
  改成显式传类型过滤器 `new ITypeFilter[] { new ConsumerTypeFilter(ApplyNamespace), new EventBusTypeFilter() }`；
  拦截器统一改 `Queue` / `BindExchange` / `RoutingKey` / `DeadExchange` / `DeadRoutingKey`。
  **Maomi.MQ 2.3.0 的 `ConsumerInterceptor` 签名是 `(IConsumerOptions options, Type consumerType) => (bool Register, IConsumerOptions Options)`**
  （官方文档里的 `RegisterQueue` 返回类型是旧版写法，照抄会 CS0407），改完必须复制一份 `ConsumerOptions` 再返回。
- **发布侧必须同步翻译**（否则消息发到没有消费者那条队列 = 静默丢）：
  - `OutboxDispatcher` 投递时把 `row.Exchange` / routingKey 过 `MqNaming`——库里存的是**逻辑名**，
    所以历史发件箱行、模板配置都不用迁移；
  - `MqLogConsumer` / `MqJobLogConsumer` 的死信转投、`MessageDeadLetterPublisher` 的原始 channel
    （`routingKey = MqNaming.Name(queue)`）也都要过；
  - 以后新增直接调 `IMessagePublisher.PublishAsync(exchange, routingKey, …)` 的代码，
    **必须自己** `MqNaming.Exchange(...)` / `MqNaming.RoutingKey(...)`，没有全局拦截。
- **部署配置要写不同值**：演示实例 `Test/demo/appsettings.json` = `BaseCoreDemo`，
  IIS 部署 `F:\Out\BaseCore/appsettings.json` = `BaseCoreIIS`（两者共用同一个 RabbitMQ 与同一个库）。
  换值等于换了一整套队列，老队列里的未消费消息不会自动搬过去。
- **验证口径**：启动日志出现 `Start consuming queue [BaseCoreDemo.basecore.log]`；
  RabbitMQ 管理台（本机 `http://127.0.0.1:15672/api/queues`，账号 `YWZ/136147`）能看到
  `BaseCoreDemo.*` 共 19 条队列（7 渠道 × 死信 + 分发/日志/任务日志/演示）且每条 `consumers = 1`，
  交换机里有 `BaseCoreDemo.basecore.message`（direct）；未加前缀的老队列应保持 0 消息（历史残留，可让运维删）。

#### 消息中心的死信队列（2026-11-15 起：一渠道一条、每个死信队列一个 push `[Consumer]`）

- 队列名：`basecore.message.<渠道>.dlq`（`internal/wecom/feishu/dingtalk/sms/email`）+ 分发队列的 `basecore.message.dispatch.dlq`，
  常量与映射在 `MessageQueueNames.AllDeadLetters` / `DeadLetterOf(channel)`。旧的**单条** `basecore.message.dlq` 已废弃
  （还在 broker 上就是历史队列，可让运维删掉）：多条渠道的失败消息挤一条，分不清是谁的。
- **声明与消费都归 Maomi.MQ，`MessageDeadLetterPublisher` 只投递**：7 条死信队列各有
  `MessageDeadLetterConsumerBase` 的一个 `[Consumer]` 子类（`MessageCenter/Consumers/MessageDeadLetterConsumers.cs`），
  `AutoQueueDeclare = Maomi.MQ.AutoQueueDeclare.Enable` 显式写着，启动即按 Maomi 的固定口径声明
  （`ConsumerBaseService.InitQueueAsync`：`durable=true / exclusive=false / autoDelete=false`）+ `BasicQos(Qos=2)` 常驻消费。
  **publisher 不再 `QueueDeclare`**：两个声明者只要有一处参数不一致（哪怕 `arguments` 传 null 还是空表）就 406 `PRECONDITION_FAILED`。
  投递仍走默认交换机（`exchange=""`、`routingKey=队列名`），消息体是 `MessageDeadLetterPayload` 的 JSON（中文不转义）。
- **幂等（不要重复发告警邮件）**：处理成功后用 `MqInboxGuard.MarkCompletedAsync` 落一条 `SYS_MQ_INBOX`
  完成标记（`messageId` = 载荷内容 SHA256，64 字符正好进 `varchar(64)`；`consumer = "dlq:" + 队列名`），
  重投时 `IsCompletedAsync` 命中就 ACK。**这里刻意不用 `TryBeginAsync` 的「先抢占后处理」**：抢占行一旦写入，
  处理失败后的重投会被判成重复消息直接丢弃——那比重复告警更糟。
- **重试与不静默丢**：处理抛异常由 Maomi 重试（`FaildAsync` 里记 `retryCount/MaxRetry`），重试耗尽后
  `FallbackAsync` 明确 `ConsumerState.Ack` + `LogSaveHelper.LogSaveError`（带队列/租户/日志 ID/原因）。
  死信行在 `SYS_MESSAGE_LOG` 里仍是状态 4，界面可「重试」；**管控台上这些队列的深度不再代表积压**
  （消息几秒内被取走），查死信看日志表不看队列深度。
  > 2026-11-14～11-15 之间曾用 `MessageDeadLetterProcessor` 每 10 秒 `BasicGet` 轮询 7 条队列，已删除：
  > RabbitMQ 官方文档把 `basic.get` 轮询列为 "highly discouraged / extremely wasteful"（空队列空转、没有 prefetch 背压、
  > 一条慢 SMTP 会串行拖住整轮），且每个副本各起一份轮询时 ACK 前崩溃会重投 → 重复告警。
  > 当时「不挂 `[Consumer]`」的理由是让消息停在队列里给运维看 / 人工重投，代价就是这个；现在改为 push 后靠日志表留痕。
- 默认处理器 `MessageDeadLetterAdminAlertHandler`（`Channel = null` 表示兜底接所有渠道，含分发队列的 `Channel = -1`）：
  给**管理员邮箱**发告警邮件——`PLATFORM`（平台）发给「超级管理员」`PlatRole.IsSuperAdmin` 角色下所有有邮箱的账号，
  其它租户发给「租户管理员/管理员」角色下的账号，并附带该渠道配置里的 `AdminEmail`；去重、最多 `MaxAddresses = 10` 个收件人；
  邮件通道未启用/没有收件人只记一条 warning（不影响死信被 ACK）。
  渠道要特殊处理就继承 `MessageDeadLetterHandlerBase`、把 `Channel` 指向该渠道并注册，消费者按 `Channel` **优先用专属实现**、其余走兜底。
- 两处自动死信（分发消费者、渠道消费者基类的 `FallbackAsync`）投到各自的死信队列，**消费者自己不再发告警邮件**
  （以前 `MessageChannelConsumerBase.SendAdminAlertAsync` 在 Fallback 里发，改成统一处理器后已删除，否则会告警两次）。
- **「重试也不会成功」的前置条件失败不排队、不重试、不进死信**：渠道未启用（`渠道未启用或未配置：X`）、
  收件人没邮箱/手机号（`收件人未配置有效邮箱，已跳过发送`）在**派发时**就落一条「异常」日志行、不写 `SYS_OUTBOX`
  （`MessageDispatchService.DispatchAsync` 里 `channel is Email or Sms && ReceiverAddress 为空` 那一段）；
  `MessageChannelConsumerBase` 里还有一道同样的兜底，拦历史遗留的日志行（不计数、不抛异常）。
  否则给一个没填邮箱的账号发一条通知，就要白重试 3 次 → 进 `basecore.message.email.dlq` → 处理器再发一封管理员告警邮件，
  用户看到的「用户未配置有效邮箱 + 没看到重试 3 次/死信」就是这么来的（死信进队列后几秒内被死信消费者 ACK 掉，管控台上看不到）。
- **配置类失败不进死信的理由**：死信队列的语义是「重试多次仍失败、需要人工排查的消息停车场」（Dead Letter Channel 模式），
  收件人没邮箱/渠道没启用这类**永久性、重试不会变好**的失败不属于它——进去只会让死信变成噪音，还会连带触发管理员告警邮件。
  补偿方式是**给收件人本人补一条站内信**：`MessageDispatchService` 里 Email/Sms 因地址为空被跳过时，会给该用户写一条
  `Source = "sys.notify.addressMissing"` 的站内信（标题「请补充邮箱/手机号地址，否则收不到通知」），同一人 24 小时内只提醒一次
  （按 `ReceiverId + Source + CreatedTime` 去重），用户到「个人中心」补上地址即可。
- **死信只能由「连续发送失败、重试次数用尽」自动产生，不要再加人工入口**：2026-11-14 下线了「人工转死信」
  （`UiMessageLogController.DeadLetter` / `IMessageLogService.DeadLetterAsync` / `Sys/MessageLog.razor` 的按钮 / 
  `PermissionMapRegistry` 里的 `UiMessageLog.DeadLetter` 全部删除）。原因是它给行写 `LastError = "人工转入死信队列"`，
  告警邮件里就出现「失败原因：人工转入死信队列」这种非原生信息，排查时误导（用户实际就是这么被误导的）。
  需要重新触发就点「重试」（`UiMessageLog:Retry`，状态 3/4 都允许），重试耗尽后会自动进死信。
  库里历史遗留的状态 4 行保留不动，界面照常显示「死信」。
- `Messaging:Enabled=false` 时注册 `DisabledMessageDeadLetterPublisher`（只记警告）：消费者基类强依赖它，
  不注册「消息日志」页/消费者解析失败；此时也不注册处理器（队列都没建）。
- 界面：`Sys/MessageLog.razor` 只剩「重试」（状态 3/4 可见）。想验证死信通道就造一次真实失败：
  把渠道配置停掉或填错地址 → 发送 → 等重试用尽，对应渠道的 `.dlq` 会被 10 秒内的处理器取走，
  日志里出现 `[消息中心] 死信已告警：queue=… tenant=… channel=… logs=… → n/m 个管理员邮箱`
  （demo 的 `Test/demo/host.out.*.log` 是 GBK/ANSI 编码，`Select-String` 搜中文会漏，用 `dlq` / `queue=` / `tenant=` 这类 ASCII 关键字）。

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
- **JobHost 页面外观与打印服务共用同一个工作台外壳，不另写一套主题**：外壳（`:root` 的 `--print-*` 变量、
  页头 `.bc-print-head`（品牌 + 页签 `.bc-print-tabs`/`.bc-print-nav-item` + 右侧 `.bc-print-user`）、
  `.bc-print-main`、`.bc-print-page`/`.bc-print-card`/`.bc-print-toolbar`/`.bc-print-search`/`.bc-print-tools`/
  `.bc-print-pager`、嵌入时隐藏页头）**只有一份**，在 `BaseCore.Admin\wwwroot\workbench.css`；`/print` 与 `/jobs`
  的 `<head>` 按「bootstrap bundle → app.css → workbench.css →（打印再加自己的 print.css）」顺序跨站 `<link>`
  `{{BASECORE_BASE_URL}}/_content/BaseCore.Admin/workbench.css`（跨站样式表不受 CORS 限制，服务端是 200）。
  **改页头/卡片/工具条/分页的观感只改 workbench.css**，不要在页面里再写一份补丁；类名沿用 `.bc-print-*`，
  真要改名前先想清楚：`PrintLayout.razor`、`Print.razor`、`print.css`、`jobs.html` 四处都在用。
  `jobs.html` 自己的 `<style>` 只补 JobHost 特有骨架：`.bc-modal-mask`（app.css 里是「渲染即显示」，这里覆盖成
  `display:none` + `.show{display:flex}`）、`.bc-print-table` 改 `table-layout:auto` + `min-width:1180px`
  （14 列宽表，外壳给的 780px 下限不够）、`.bc-tag-ok/-bad/-none/-on/-off`（app.css 只有 `.bc-tag` 基类）、
  `#editorMask` 表单控件、日志弹窗 `#logsMask`、`.bc-job-banner`、`.bc-job-toast`。改页面时**只用 `edit`/`write`**：
  这个文件没进 git，用 PowerShell 批量替换一旦漏了 `-Encoding UTF8` 会把中文整份写坏，
  且没有历史可 `checkout`（只能从 `Test\_job_tmp\Pages\jobs.html` 这种已发布副本恢复）。
  页面结构与 `/print` 一一对应：`<body class="bc-job-host">` > `.bc-print-shell` > `.bc-print-head`（h1「定时任务」
  + 一颗 `is-active` 的 `.bc-print-nav-item`「任务列表」 + `.bc-print-user` 里的 `#meta` 与刷新/新增/退出）
  > `.bc-print-main` > `.bc-print-page` > `.bc-print-card.bc-print-list-card`（`.bc-print-toolbar bc-toolbar` 查询条、
  `.bc-table-wrap.bc-print-table-wrap`、`.bc-pager.bc-print-pager` 分页）。页面本身不出整页滚动条，
  滚动只发生在 `.bc-print-main` / `.bc-print-table-wrap`，`thead th` 吸顶。
  嵌在后台（`window.parent !== window`）时 bootstrap 给 `<html>` 打 `data-jobhost-embedded="1"`，
  workbench.css 用它把**整块页头隐藏**（`html[data-jobhost-embedded="1"] .bc-print-head{display:none}`，
  与打印服务同一口径）——外壳已经有面包屑和页签标题，iframe 里再出现「定时任务 / 租户：xxx 账号：xxx」是重复信息，
  退出登录也随之消失；刷新与新增改由查询条右侧的同功能按钮触发（`.bc-embed-only`，只在嵌入时
  `display:inline-flex`，点击直接转调页头那两颗按钮，逻辑只写一份）。
  **编辑弹窗只认「×」「取消」和保存成功三条关闭路径**：字段有 17 个，填到一半点遮罩空白或按 Esc 就清空太容易丢内容，
  所以 `#editorMask` 没有遮罩点击关闭、Esc 分支也只处理列设置与日志弹窗（`#editorCloseBtn` 是右上角的 ×）。
  **保存失败提示必须贴在弹窗顶部**：`#editorErr` 是 `.bc-modal-body` 的第一个子元素、`position:sticky;top:0`
  （空内容时不占位），保存失败时同时 `body.scrollTop = 0` + `toast(message, true)`——表单 17 个字段，
  提示写在底部时用户不往下滚根本看不到（编码重复就是这么被漏掉的）。
- 菜单：租户侧挂在「运维管理」（`sys_ops`：定时任务、任务执行日志 `/sys/job-log`、在线用户 `/sys/online`），
  平台侧挂在 `plat_ops`（`/plat/ops/job`、`/plat/ops/job-log`、`/plat/online`，数据库连接也挪到这里）。
  **平台侧的「在线用户」只有 `plat_ops_online` 一颗**：`EnsurePlatformOpsMenus` 会幂等下线两颗历史遗留页签
  ——「平台管理 → 在线用户」`plat_online`（与运维管理那颗同一个 `/plat/online` 页面，按钮与授权改挂到保留那颗）
  和「基础数据 → 在线用户」`plat_basedata_online`（模板租户 BASEDATA 视角，整棵删；页面
  `/admin/plat/basedata/online` 仍在，直接输地址可开）。侧边栏不要再出现两个同名「在线用户」。
  三处在线用户页面（`Sys/Online.razor`、`Plat/Online.razor`、`Plat/BaseData/Online.razor`）与
  `Shared/OnlineUsersView.razor` 的默认 `PermissionPrefix` 统一是控制器口径 **`ui_online_user`**
  （`ui_online_user:list` / `ui_online_user:kick`），不再分叉成 `sys_online` / `plat_online` 两套码。
  **平台侧的「数据库连接」同样只有 `plat_basedata_db` 一颗**（「运维管理 → 数据库连接」，
  `/plat/basedata/db-connection`）：`EnsurePlatformOpsMenus` 会幂等下线「平台管理 → 数据库连接」
  `plat_db_connection`（同一页签挂了两份，按钮节点 `sys_db_connection_list/add/upd/del/test` 与角色授权改挂到保留那颗）；
  `DBInit.Menus.cs` 的 `EnsurePlatDbConnectionMenu` 已删除，不要再给老库补建平台管理下的重复页签；
  页面 `/admin/plat/db-connection` 仍在（平台自己的连接清单），直接输地址可用。
  平台与租户共用 `SysDbConnection` 控制器，三处页面（`Plat/DbConnection.razor`、`Plat/BaseData/DbConnection.razor`、
  租户页 `Sys/DbConnection.razor`）的 `PermissionPrefix` 统一是控制器口径 **`sys_db_connection`**，
  「测试连接」是 `sys_db_connection:test`（不再有 `plat_db_connection` / `plat_dbconn_*` 这套别名）。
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
  页面有快捷查询条（编码/名称/请求地址 + 查询/重置）、右下分页（共 N 条、每页 10/15/30/100/200、默认 15、上一页/下一页）与
  「列设置」弹窗（勾选显示列，偏好存 localStorage `bc_jobhost_columns`，租户列只在平台身份下出现、操作列固定）。
  改动时不要只改表头：`cellFor(key, job)` 与 `ALL_COLUMNS` 一一对应，`render()` 只按 `effectiveColumns()` 出列。
- **复制任务（操作列的「复制」）**：不是服务端克隆行，而是以源任务为模板打开**新增**弹窗
  （`openEditor(job, true)` → `state.editingId = null`、`state.copyFromId = 源任务 id`），编码自动生成
  `源编码前 15 位 + '-' + 4 位随机`（≤20 字符）、名称加「-副本」，其余字段全量预填，用户改完再保存。
  令牌不能回填明文（列表接口只回 `******`）：复制时令牌框留空，`JobSaveRequest.CopyFromId` 让服务端在
  「新建 + 令牌为空/掩码」时沿用源任务库里的明文；`SaveAsync` 里源任务同样做租户归属校验（`无权复制其它租户的任务！`）。
  编码在租户内唯一（软删行也占索引），撞了就按服务端提示换一个。
- **内置管理面网格（`/admin/sys/job` 的 `Sys/Job.razor`）也有同一套复制**：操作列第一颗按钮 `data-job-copy`，
  `_canCopy = Permissions.CanAsync("sys_job","add")`，点击走 `EntityCrud.OpenCopyFormAsync(row, adjust)`
  （编码/名称按上面的规则生成、`authToken` 清空），服务端仍是 `SysJobService.AddCheckBefore` 里那段
  `CopyFromId` 归属校验 + 令牌回填。**两处实现必须保持同一规则**——通用约定见「后台界面」章的
  「列表行的「复制」约定」，新增页面照那份写，不要再造第三种复制方式。
- 权限码：租户 `sys_job:list|add|upd|del|setstatus`（`SetStatus` 显式登记）、`sys_job_log:list`；
  平台 `plat_job:list`、`plat_job_log:list`（都只读）。平台查询用 `DbScope.ForPlatform(...)`，不写 `ClearFilter()`。

### 打印服务（`BaseCore.PrintHost`）：`/print` 与 `/design` 是同一个工作台

- 两个页面共用 `Components/Layout/PrintLayout.razor` 外壳，页头正中是**工作台页签**（打印模板 / 模板设计器）：
  选中态由 layout 按当前路由算（打 `is-active` + `aria-current="page"`），样式只在 `wwwroot/print.css`
  的「工作台页签」小节（`.bc-print-tabs` / `.bc-print-nav-item.is-active`）。新增页面就加一颗页签；
  **不要**改回两颗一样灰的普通链接——之前没有选中态，用户从列表点进设计器看不出自己站在哪一页。
- 页头在嵌入场景（iframe / `?embed=1` / 带 `ticket=`）下整块隐藏（`html[data-printhost-embedded="1"]`），
  页签随之消失，那时靠设计器工具栏的「返回系统」与后台页签导航。
- 设计器保持独立页面，**不要**把它塞进列表页当内嵌面板：`designer.js`（≈126KB）在页面加载时自建画布、
  拖拽/缩放/撤销、草稿恢复并读 `?code=` 深链；要合就得另做懒加载启动，容易把编辑态打坏。
  「统一」统一的是外壳与页签，不是把两个页面合进一份 markup。

#### 分页与批量打印（`.rtpf` 已内置，别再另造一套）

- **分页是渲染内核的既有能力**：`wwwroot/rtpf-render.js` 的 `paginate(doc, data)` 只认第一个 `type = "table"` 元素，
  按 `floor((page.height - page.margin.bottom - table.y - headerHeight) / rowHeight)` 算每页行数，
  再为每页渲染一个 `div.rtpf-page`；`print.css` 的 `@media print` 给 `#printPrintRoot .rtpf-page` 打
  `break-after: page`（`:last-child` 除外），`doPrint()` 注入的 `@page { size:…mm; margin:0 }` 决定纸张。
  ⇒ 明细超出单页就该自动分页，**超过一页的内容不会被裁掉**；`pageinfo` 元素 `text = "total"` 出总页数、留空出页码。
- **array 参数（明细行）的默认值必须写成「JSON 数组的字符串」**：打印页参数弹窗用 `String(p.defaultValue)`
  回填文本框，写成数组会变成 `[object Object],…`；`rtpf-render.js` 的 `sampleData()` 对「字符串以 `[` 开头」会 `JSON.parse`，
  所以字符串形态在预览里同样有效。外部接口传参则直接给 JSON 数组（`params.items:[{…}]`）。
- **预览默认「适应宽度」，打印才是实际宽度**：整页缩放在 A4 上只有 ~55%，字看不清；`/print` 与 `/design`
  两处预览打开时都重置成 `width`（`state.previewZoomMode = 'width'`），「适应整页」留作按钮；
  打印出口不受缩放影响（见下一条），所以「预览放大」不会把 PDF 打歪。
- **预览自适应只按「一张纸」算，打印前必须清掉内联 zoom**：`print-page.js` 的 `applyPreviewZoom(mode, value)`
  支持 `width`（适应宽度，默认）/ `fit`（适应整页）/ `actual`（100%）/ `custom`（± 步进 0.1，范围 0.2–4），
  比例用 `min(availW/baseW, availH/baseH)` 之类**只按一张纸**算（多页靠 `.bc-print-preview-stage` 的
  `overflow:auto` 纵向滚动），**不要**再按 `baseH * pages.length` 算总高——3 页 A4 会算出 0.18、被 0.2 下限夹住，
  纸面缩成巴掌大、字全糊。工具条按钮是 `#printPreviewZoomOut|ZoomIn|ZoomText|ZoomFit|ZoomWidth|ZoomActual`。
  预览给 `.rtpf-page` 写的是内联 `style.zoom`，`doPrint()` 克隆进 `#printPrintRoot` 时必须把它清掉
  （`clone.style.zoom = ''` / `transform = ''`），`print.css` 的 `@media print` 里还有一道
  `zoom: 1 !important` 兜底；漏了就是「PDF 页数/纸张都对，但内容缩成一坨堆在左上角」。
- **设计器（`/design`）的预览弹窗是同一套口径**：`designer.js` 的 `applyPreviewZoom(mode, value)` 同上四种模式，
  工具条按钮是 `#designPreviewZoomFit|Width|Actual|ZoomIn|ZoomOut`，读数在 `#designPreviewZoomText`。
  **比例只按一张纸算**（早先多页是 `(availH - gap*(n-1))/n`，3 页 A4 得 0.18 被下限夹住 → 预览巴掌大），
  多页与放大后都靠 `.bc-print-preview-stage` 滚动；放大超宽时给 stage 加 `is-overflow-x`
  （`print.css` 里改成 `align-items:flex-start`，否则 flex 居中会把超宽纸面顶进负向溢出区，左半页滚不到）。
  每次打开预览都重置回 `width`；打印前 clone 仍会清掉内联 zoom。
- **二维码/条码图走 PrintHost 同源代理，且必须有可授权的备选码**：模板里的 `qrcode`/`barcode` 元素渲染成
  `<img src="/api/print/barcode?kind=&content=…">`（`rtpf-render.js` 的 `barcodeUrl`，`<img>` 发不出
  Authorization 头、也不能跨站取图），由 `PrintHostEndpoints.BarcodeAsync` 带会话令牌转 `POST /api/PrintBarcode/Svg`。
  `print_barcode:list` / `print_job:*` / `print_log:add` **没有任何菜单按钮承载**（sys_menu 里只有
  `sys_print_template:*` 与 `print_log:list`），只认它们的话普通角色（访客）全 403 —— 现象就是
  「设计器/预览里的二维码是一张破图」「点打印没反应」。所以 `JwtHandler.CustomActionPermissions` 里这几个动作
  都挂上备选码 `sys_print_template:list`（能看打印模板的人就能打），改权限码时别把备选码删掉。
- **内置分页测试模板**：`BaseCore.DBCore/.../Method/DBSeedService.Print.cs` 的 `EnsurePrintPagingDemoTemplate`
  给每个租户幂等种一条 `paging_demo`（A4 纵向、明细固定 **75 行**、行高 8mm → 3 页，页脚带页码/总页数），
  由 `DBInit.cs` 的种子块调用。它只写 `SYS_PRINT_TEMPLATE.Content`（`FileKey` 留空，PrintHost 取不到文件流就用正文），
  删掉/停用后下次启动会补回来，专供人工核对「打印 → 存 PDF 是否分页」。改行数时要连同表格起点/行高/页边距一起算。
- **批量打印**：`POST /api/PrintJob/InvokeBatch`（PrintHost 侧同款代理 `/api/print/invoke-batch`）接收
  `{ templates: [{ templateCode, params | dataSets: [{…}, {…}], copies }], copies, source, batchNo }`，
  **一个数据组落一条 `SYS_PRINT_TASK`**（`InvokeBatchAsync` 逐条复用 `InvokeAsync`，校验/幂等/审计只有一份实现），
  传了 `batchNo` 时任务编号为 `{batchNo}-0001`，重发同一批次号按编号幂等、不会重复出纸。
  打印服务页面照常轮询 `tasks/pending` 逐条认领——浏览器打印必须由人逐份确认，**不要**在服务端做「多份合并出纸」。
  权限码 `print_job:add`（登记在 `JwtHandler.CustomActionPermissions`）。

### 报表服务（`BaseCore.ReportHost`）：设计/数据源搬出主宿主，`/api/**` 反向代理回 BaseCore

报表的「列表 / 数据集 / 画布设计」现在有一个独立站点 `BaseCore.ReportHost`（默认 `http://127.0.0.1:5499`，
发布到 `<发布目录>\Report\`，`ReportHost:Launch=true` 时由 `ReportHostLaunchService` 随宿主拉起，日志落
`Report\host.out.log|host.err.log`）。为什么这么拆、边界在哪、怎么单独部署，见 `docs/报表服务拆分说明.md`。

- **它不验签、不连库、不持有任何密钥**：页面是 `wwwroot/` 里的静态 HTML/JS（`index.html` + `app.js` +
  `designer.js` + `reporthost.css`，无 Blazor、无构建），所有数据接口都走 `Web/ReportHostApiProxy.cs`
  原样转发到 `ReportHost:BaseCoreBaseUrl` 的**白名单前缀**（`/api/SysReport`、`/api/SysDbConnection`、`/api/UiDict`），
  `Authorization: Bearer` 逐头透传，鉴权/权限码/租户隔离仍由 BaseCore 判定。加白名单只改
  `ReportHostOptions.AllowedApiPrefixes`（默认值在 `ReportHostOptions.cs`），**不要**为了图省事放行全部 `/api/**`。
- **令牌只走 URL fragment**：后台「报表管理 → 设计」用 `JS.InvokeVoidAsync("open", …)` 新开
  `{ReportHost:PublicUrl}/design?code=…&embed=1#Token=<JWT>`（`ReportGrid.TryOpenReportHostDesignerAsync`，
  写法同打印服务的 `Sys/Print.razor`）——fragment 不进服务端日志、不发 Referer；`app.js` 的 `bootstrapToken()`
  把它挪进 `sessionStorage` 后立刻 `history.replaceState` 抹掉地址里的令牌。类 Excel（`layoutMode=3`）仍回落到
  后台自带设计页，打开失败也会回落，所以后台那条路径不能被删。
- **前端是原生 JS，不要为了「统一技术栈」改成 Blazor/Razor**：`designer.js` 用 pointer 事件做拖拽/四角缩放/
  网格吸附（`DEFAULT_CANVAS` 1000x600、grid 8），数据结构与 `BaseCore.Admin` 的 `ReportCanvasSpec` 完全一致
  （`{canvas:{…},components:[{id,type,x,y,w,h,z,props}]}`），保存走 `POST /api/SysReport/Upd`（整条报表 + `layoutMode=2`
  + `canvasDef` 字符串），预览走 `/api/SysReport/RunByCode`。**生成默认布局时不能读 `state.spec.canvas`**
  （那时 `state.spec` 还是 null），必须用模块级 `DEFAULT_CANVAS`——踩过 `Cannot read properties of null (reading 'canvas')`。
- **配置文件必须叫 `reporthost.appsettings.json`**（不能叫 `appsettings.json`：与宿主发布到同一目录会撞
  `NETSDK1152`），`Program.cs` 里 `AddJsonFile` → 环境文件 → `AddCommandLine(args)`，命令行**最后**加，
  否则 `Enabled=false` 会把拉起器传的 `--ReportHost:Enabled=true` 盖回去（同 JobHost/PrintHost 的坑）。
  `ReportHost:Enabled=false` 时进程打三行中文提示直接退出。
- **发布与装配**：`BaseCore.csproj` 的 `PublishReportHostIntoReportFolder`（`AfterTargets="Publish"`）把
  ReportHost 发到 `Report\`；`BaseCore.slnx` 里登记了工程；`BaseCore.Tests` 与 `BaseCore.SelfTest` 的
  「Web 宿主只有 N 个」断言已改成**四个**（BaseCore / JobHost / PrintHost / ReportHost），新增宿主时同步改。
- **演示环境**（`Test/demo/appsettings.json`）：`ReportHost:Launch=true`、`PublicUrl=http://127.0.0.1:5499`、
  `BaseCoreBaseUrl=http://127.0.0.1:5199`；`appsettings.json` 不随发布覆盖，改配置要手工同步到 demo。

#### 工作台三个视图（报表列表 / 数据集 / 报表设计）的能力边界

工作台上的操作**全部落到 BaseCore 现有接口**，前端不复制业务规则（校验仍在 `SysReportService`/`SysReportDatasetService`）：

- **报表列表**（`app.js` 的 `renderReports`）：关键字查询 + 分页（10/20/50/100），工具栏「新建报表（→ 四步向导）」
  「新建看板（→ 画布设计器）」，行内操作只剩 `设计/设计向导`、`运行`、`发布菜单`、`删除`（**不再有「编辑」「复制」**，
  编码/名称/列设置都在向导里改，`window.RH.confirm` 删前确认）；运行用 `window.open` 打开
  `{baseCore}/admin/report/view/{code}`（平台身份走 `/admin/plat/…`，`detectPlatform()` 只解 JWT 载荷决定前缀，
  真伪仍由 BaseCore 校验）。
- **发布菜单可自定义挂靠位置**（`openPublishDialog` → `POST /api/SysReport/MenuTargets` 取候选、再
  `POST /api/SysReport/Publish {id,parentMenuId,menuName,icon}`）：以前父菜单写死成「报表列表」那个**页签**，
  页签下面再挂页签会让后台导航打不开（`SysMenuEnum.Tab` 有子节点就不再是可打开页面）。现在
  `SysReportService.ResolveTenantParentAsync/ResolvePlatParentAsync` 的优先级是「显式 `parentMenuId`
  → `report_center`/`plat_report_center` 目录 → 旧页签 → 任意一级目录」，并校验父节点同租户、`Type != Button`。
- **数据集**：同样的增删改查 + **试运行**（`POST /api/SysReportDataset/Test`，按 `paramDef` 生成参数输入，
  结果最多渲染 50 行并显示总行数/耗时/截断）。「数据库连接」下拉候选来自 `POST /api/SysDbConnection/List`，
  类型 0/1 显示 SQL、类型 2 显示接口配置与凭据（凭据留空 = 沿用），外部库不选连接时前端先拦一次。
- **设计器**（`designer.js`）：组件库、图层、属性面板、pointer 拖拽 + 四角缩放 + 网格吸附、方向键微调（Shift ×4）、
  Delete、**撤销/重做（Ctrl+Z / Ctrl+Y，快照栈上限 60，连续输入 500ms 合并成一步）**、**复制组件（Ctrl+D）/ 复制粘贴
  （Ctrl+C/V）**、**八向对齐（左/水平居中/右/上/垂直居中/下/整行宽/整列高）**、**画布设置（宽高 + 网格，缩小后把越界组件拉回）**、
  **导入/导出画布 JSON**、**缩放（30%–200%，适应宽度；坐标计算要除以 `state.zoom`）**、预览数据、保存（Ctrl+S）。
- **保存不再无脑写 `layoutMode=2`**：报表原来是表格/图表/类 Excel 布局时先弹「保存画布」选择框
  （改成画布 / 只存 canvasDef 保留原布局），以前无条件写 2 会把用户在后台调好的布局静默覆盖。

#### 报表 vs 看板：两种东西、两个设计入口（2026-11-16 起）

用户口径：报表管理里其实只有两类东西——**报表**（跑 SQL 出明细/图表，可带参数查询、导出）和**看板**（自由画布编排、大屏）。
以前「布局方式」列 4 个选项（表格/图表/画布/类 Excel）让用户以为要选一种排版，实际上表格/图表/类 Excel 都只是**报表的呈现方式**：

- **字典文案即口径**：`ReportEnums.cs` 的 `ReportLayoutModeEnum` 的 `[Description]` 改成
  `报表（表格）`/`报表（图表）`/`看板（画布）`/`报表（类 Excel）`；字典 `REPORT_LAYOUT_MODE` 由
  `EnsureAllTenantEnumDictionaries` 重启后按 Description 校正存量项名字（`DBSeedService.Dicts.cs` 的 existed 分支会 UPDATE `Name`）。
- **入口分流**（`ReportGrid.DesignAsync` 与 ReportHost 列表同一口径）：`layoutMode` 0/1 → `{ReportHost}/wizard?code=…`
  （向导）；2 → `{ReportHost}/design?code=…`（画布设计器）；3 或 ReportHost 没启动 → 仍落到后台自带的
  `/admin/report/[plat/]sheet|design/{code}` 兜底页。
- **后台列表不再给「编辑」**：`AllowEdit/AllowCreate=false`，JSON 大表单只留作「详情」查看；新建报表/看板走工具栏两个按钮
  （`TryOpenReportHostPageAsync("/wizard?new=1")` 与 `"/?new=board"`，`app.js` 的 `boot()` 见到 `new=board` 自动弹「新建看板」）。

#### 四步向导 `wizard.js`（表格报表的新建/编辑就靠它）

`{ReportHost}/wizard?new=1`（新建）或 `?code=`（编辑），四步：**数据源 → 列设置 → 预览设计 → 发布菜单**。

- 第一步把「数据集 + SQL + 参数」放在一起：`ensureDatasetSaved()` 先落库（新建 `Add` 后回查 id；已有 `Upd`），
  再 `POST /api/SysReportDataset/Test` 跑一次（限 50 行）证明 SQL 可用，才允许下一步——**实测不过就别谈列设置**。
  ⚠️ 数据集以**编码**为唯一口径：只有 `state.dataset.code === 表单编码` 才 `Upd` 当前行，否则同编码切过去、
  没有才 `Add`；早期写「有 id 就 Upd」曾把 `demo_user_list` 的编码改掉。
- 第二步列设置写成 `ColumnDef`（字段/标题/宽度/对齐/格式/显示/快捷/时间范围/顺序）；日期列靠字段名
  `/(date|time|day)/i` 或首行值 `^\d{4}-\d{2}-\d{2}` 识别，勾「快捷」才给时间范围下拉。
  服务端 `SysReportService.ApplyColumnDefs` 在 `RunAsync` 的**两条返回路径**都套一次（标题/格式/隐藏/排序，
  SQL 后来新增的列追加在末尾，全隐藏时保留原列），导出与 PDF 因为都走 `RunByCode` 而自动一致。
- 报表名称/编码放**第二步顶部**（`rh-rp-name`/`rh-rp-code`）：第三步的 `saveReport()` 要用它们落库，
  放太后面会出现「点下一步就报『请填写报表名称』」。
- 第四步复用的就是列表的发布弹窗逻辑（`MenuTargets` + `Publish`），落库后 `onDone()` 回列表。

#### 组件库（`SYS_REPORT_COMPONENT`）：画布组件可复用

「布局方式太多」的解法不是再加布局，而是把**画布上的组件**沉淀成模板：

- 表 `SYS_REPORT_COMPONENT`（实体 `SysReportComponent`，服务 `SysReportComponentService`，控制器
  `SysReportComponentController`）字段：`Code`(≤20，同租户唯一)、`Name`、`ComponentType`(0 文本/1 表格/2 图表/
  3 参数/4 图片/5 分隔线)、`Props`(JSON，服务端校验必须是对象并回写紧凑文本)、`Width/Height`(默认尺寸)、`SortNo`、`Remark`。
  DDL `sql/schema/postgresql/0022_report_component.sql`，`DBInit.cs` 的 `incrementalEntity` 已登记。
- 设计器里选中组件 → 右侧「保存为组件」→ `POST /api/SysReportComponent/Add`（`props` 就是该组件的 `Props` JSON）；
  左侧组件库多出「我的组件」，点一下 `addComponentFromTemplate` 就落到画布（尺寸用模板的、`z` 取最上层）。
- 组件库视图（`/ #/components`）支持「在看板里使用」：选一块看板 → 跳
  `/design?code=<看板>&component=<组件编码>`，设计器 `mount` 时 `preselectComponent` 自动落组件并 toast。
- 权限码 `sys_report_component:list|add|upd|del` 已在 `DBInit.Menus.cs` 两套种子里挂到报表页签（自检会校验承载）。
- 新控制器必须同时补：`DomainStartup` 的 DI、菜单种子、`BaseCore.SelfTest` 权限码承载（这是 2026-11-16 新增模块时踩过的顺序）。

#### ReportHost 的两个坑（都踩过）

- **配置绑定对数组是追加**：`ReportHostOptions.AllowedApiPrefixes` 的初始值必须是空数组，默认白名单放在
  `DefaultApiPrefixes` 由 `EffectiveApiPrefixes()` 兜底——直接给属性初始值 + 配置文件里再写一份，会得到
  「同一前缀出现两次」的 `allowedApiPrefixes`（`/api/host-info` 一眼就能看出来）。
- **`RH.openModal` 是同步执行 `onMount` 的**：`var mask = openModal({onMount(root){…}})` 里 `onMount` 执行时
  `mask` 还没赋值，联动逻辑必须用形参 `root`，否则 `undefined.querySelector` 会被静默吞掉——表现是数据集表单
  三个类型区块全都可见（2026-11-16 就是 `syncWhen()` 用了 `mask`，改了 `root` 才正常）。
- `GET /api/host-info` 只下发 `baseCoreBaseUrl` 与 `allowedApiPrefixes`（literal 路由，优先于 `/api/{**path}` 通配），
  前端靠它拼「运行」链接；不要为这个再往配置文件里塞主机地址。

### 报表的查询参数与「自定义报表」（日期区间 = 参数对 + 范围预设）

- **一对日期参数就是「范围参数」**：`ReportParamDef` 的 `Name` 是开始日期、`EndName` 是结束日期（两端都要在数据集
  的 `ParamDef` / SQL 里出现），界面上渲染成「范围预设 + 开始 ~ 结束」而不是两个互不相关的日期框；
  数据集 SQL 用 `(@beginDate::date is null or createdtime >= @beginDate::date)` 这类「空值即不过滤」写法，
  这样「无」预设（清空两值）与正常查询共用一条 SQL。
- **范围预设只有一份实现**：`BaseCore.Admin/Infrastructure/UiDateRange.cs`（`none/today/last7/halfmonth/
  lastmonth/month/halfyear/year`，`Options` 是 `IReadOnlyList<KeyValuePair<string,string>>`，
  `Resolve(code, today, month)` 返回含首含尾的两端）。报表参数（`Report/View.razor` 的 `_paramRanges`/`_paramMonths`）
  与网格列设置的快捷查询（`EntityCrud` 的 `_quickRanges`/`_quickMonths`、列偏好 `QuickRange`）都用它，
  **不要**在页面里再写一套「近 7 天」的日期算术。默认值：`ParamDef.QuickRange` 优先，配了 `EndName` 就默认 `last7`。
- **「自定义报表」页就是带参数的报表清单**：`/admin/report/custom`（平台 `/admin/plat/report-custom`）复用
  `ReportGrid` 并传 `QueryOnly="true"`——隐藏收藏/设计、把「运行」改叫「查询」，点进去仍是
  `/admin/report/view/{Code}`（发布到菜单后从导航打开也是它），导出走既有 `ExportByCode`/`ExportPdfByCode`。
  菜单种子在 `DBSeedService.Report.cs` 的两套数组里（`sys_report_custom` / `plat_report_custom`，顺序 3）。
- **列设置的「快捷范围」**：日期列勾了「快捷」之后多一个下拉（默认「无」），选了多天预设会自动把该列
  `DateMode` 切成 `range`；查询条件仍按 `ConditionalType=17`（RangeDate）拼半开区间，口径只在
  `EntityCrud.Filters.cs` 的 `AppendQueryRowFilters` 一处。



两个独立服务（`BaseCore.PrintHost`、`BaseCore.JobHost`）都不自己维护账号体系：**未登录时把浏览器送去 BaseCore 的
登录页，登录完由 BaseCore 按「应用配置」签一张一次性票据 302 回该应用主页**，应用拿票据换到同一张令牌后再建自己的会话。

**关键约定：外部服务的页面里不写任何 IP/端口/主页路径，只带「应用编码」。** 地址与落点全部来自后台
「系统管理 → 应用配置」（`SYS_APP`）的 `Url`（origin）与 `HomePath`（主页路径）两列；换主机、换端口、换落点都只改应用配置。
链路（两个服务完全一致，差别只有应用编码）：

1. `Pages/login.html` 里立刻跑一段脚下脚本（`sso=none` / `local=1` 时不自跳，用于「签不出票据」的回跳与用户强制手输）：
   `location.replace('{BASECORE_BASE_URL}/admin/login?app=printhost|jobhost')`。
   两边都是本机回环名时脚本会把 BaseCore 主机名换成浏览器当前用的那个（Cookie 按主机名隔离）；
   在 iframe 里（`window.parent !== window`）不跳——那层登录态由后台承载页 `ExtApp.razor` 投递票据。
2. `GET /admin/login?app=<code>`（`BaseCoreAdminExtensions.cs` 区域守卫）：**已登录直接 302 到
   `prefix + "/sso/extapp/auto?code=<code>"`**；未登录但设备 Cookie 能自动续登，也 302 到同一个桥；
   否则渲染表单，把 `app` 渲染成隐藏域（`Login.razor` 的 `_appCode` / `_entryPath`——顶部「继续进入」也回该应用，
   不能回 `/admin/home`）。编码用 `NormalizeLoginAppCode` 校验（1–20 位小写字母数字/`_`/`-`）。
3. 登录 POST（`App.MapPost(prefix + "/api/login")`）读 `form["app"]` 与 `form["returnUrl"]`（`NormalizeLoginReturnPath`
   只认 `prefix + "/"` 开头的站内相对路径，拒绝 `//`、`/\`、带 scheme 的绝对地址与登录页自身），
   成功后 `homePath = returnUrl ?? (app is null ? null : prefix + "/sso/extapp/auto?code=" + app) ?? prefix + (isPlatformUser ? "/plat/home" : "/home")`；
   失败回登录页时也把 `&app=` 带上，别让人重填一遍编码。
   **登录端点原来固定只回 `/home`，`returnUrl` 完全没用——这就是「登录完进不了打印服务/任务调度主页」的根因。**
4. BaseCore `GET /admin/sso/extapp/auto?code=<code>`：`POST /api/ExtAppTicket/Create` 签票，票据带回
   `TargetOrigin` 与 `HomePath`（`ExtAppTicketController.ResolveAppAsync` 读 `SYS_APP` 算出）→ 302 到
   `票据.TargetOrigin + (显式 path ?? 票据.HomePath ?? "/") + "?ticket=…"`；签不出票据时**按 `code` 退到对应服务自己的
   `/login?sso=none`**（`ResolveSsoFallbackBase(config, appCode)`，不要再只读 `PrintHost:PublicUrl`）。
   守卫对 `/admin/sso/**` 会先换本机另一个主机名再试一次（`&alt=1` 防打转），仍失败才带去登录页。
5. 服务端收尾：`PrintHost` 的 `wwwroot/ticket.js` 与 `JobHost` 的 `Pages/jobs.html` 都要认 **`?ticket=`（查询串，桥 302 只能带 query）
   与 `#Ticket=`（后台承载页 iframe 用 hash）两种**，认到就 `POST /api/ExtAppTicket/Exchange`（浏览器直连 BaseCore，
   票据绑 `TargetOrigin`，服务端代理没有 `Origin` 会被拒；CORS 已由 `AddCorsAccessor()` 放行），再 `POST /api/session`
   建本服务 Cookie，最后 `history.replaceState` 把票据从地址上擦掉（票据只能兑换一次）。
6. `JobHost` 独立打开且 `/api/jobs` 返 401 时直接 `location.replace('/login')`（别只留一条「前往登录页」链接）：
   登录页会自己走上面的桥，用户不需要再输账号。

改这条链时三处必须一起看：登录端点的 `app` / `returnUrl` 处理、两个服务的 `login.html` 自跳脚本、两个服务的票据消费（query + hash）。
票据的 `TargetOrigin` 来自 `SYS_APP.Url`、落点来自 `SYS_APP.HomePath`（「应用配置」两列，种子见 `DBInit.EnsureSysAppSeed`，
老库由 `BackfillAppHomePath` 只补空值、`EnsureNullableVarcharColumn(db, "sys_app", "homepage", 300)` 自愈加列，
DDL 追加脚本 `sql/schema/postgresql/0012_sys_app_home_path.sql`，租户初始化复制在 `TenantInitService.Seed.cs` 的 `CopyApps`），
**站点端口/地址改了只改应用配置**，否则 `Exchange` 报 `票据与请求来源不匹配`。

### 后台界面（`BaseCore.Admin`）与静态 Web 资源

`BaseCore.Admin` 是 **Razor 类库（RCL，不是可运行宿主）**：页面在 `Components/`（`Layout`/`Pages`/`Shared`），
交互逻辑在 `Infrastructure/`（`UiApiClient` 走 HTTP 网关，界面层不直接引用 ORM/Domain），
前端资源在 `wwwroot/`（`app.css`、`grid.js`、`layout.js`、`login.js` 等），统一以 `_content/BaseCore.Admin/**` 引用。
宿主 `BaseCore/Program.cs` 用 `builder.Services.AddBaseCoreAdmin()` + `app.MapBaseCoreAdmin()` 把它挂到 `/admin/**`
（登录页 `/admin/login` 只给租户用户，平台管理员的隐藏入口是 `/admin/plat-login`；Cookie 认证后进入 `/admin/home`）。

**本地直接运行 build 产物时必须显式启用静态 Web 资源**：`BaseCore/Program.cs` 在 `builder.Build()` 之后有一段
`StaticWebAssetsLoader.UseStaticWebAssets(app.Environment, app.Configuration)`，仅当程序目录存在
`BaseCore.staticwebassets.runtime.json` 且环境不是 `Development` 时执行。**这段代码不能删**：

- 非 Development 环境直接跑 `bin/{Debug|Release}/net10.0/BaseCore.exe` 时，框架不会加载静态 Web 资源清单；
- 于是 `_content/**`（各 Razor 类库的 css/js）与 `_framework/blazor.web.js` 返回 **200 + `Content-Length: 0` + 无 `Content-Type`**；
- 现象就是「前端界面完全没样式（裸 HTML）」+「按钮点了没反应（Blazor 运行时没加载）」，
  启动日志里有 `StaticAssetsInvoker[17] ... Static Web Assets are not enabled` 告警可作证据；
- 不要用 `UseStaticFiles` 兜底、也不要把环境改成 Development 来“修复”——根因是清单未启用，
  资源仍应走 `MapStaticAssets()`（RCL 的 `_content/**` 只有它能正确映射）。

**「界面 → 框架 API」基地址由 `UiEndpointResolver` 解析，协议不能改**：Blazor 交互阶段没有 `HttpContext`，
客户端拿到的地址来自 ① `Ui:ApiBaseUrl` → ② Kestrel 监听地址 → ③ `http://127.0.0.1:5000` 兜底。
`launchSettings.json` 的 `applicationUrl` 是 `https://localhost:30361;http://localhost:30362`，两个端口**各跑各的协议**：
30361 只做 TLS 握手、30362 才是明文。所以取监听地址时**必须优先挑 http 那条**，`Normalize` 只换通配符主机
（`+`/`*`/`[::]`/`0.0.0.0` → http 用 `127.0.0.1`、https 用 `localhost`，证书按主机名签）**绝不改协议**。
历史实现取「第一个地址」并把 `https://` 就地改写成同端口的 `http://`，把明文请求发给了 TLS 端口，Kestrel 读到非
TLS 字节直接断连，表现是所有界面接口 502 + 日志里
`调用框架接口 http://localhost:30361/api/Ui/Profile 失败 ... HttpIOException: The response ended prematurely. (ResponseEnded)`
（看起来像后端崩了，实际是协议/端口错配；直接 `curl http://localhost:30361/...` 复现为 curl 52/53）。

**界面回归验收（改界面、动 wwwroot/App.razor/Program.cs 后必须做）**：

1. `dotnet build BaseCore.slnx` 后启动宿主；`dotnet run`（Development）与直接跑 `BaseCore.exe`（Production）都要过一遍。
2. 静态资源必须 **200 且非 0 字节、MIME 正确**，参考体积：
   `/_content/BaseCore.Admin/app.css`（≈68KB, `text/css`）、
   `/_content/BootstrapBlazor/css/bootstrap.blazor.bundle.min.css`（≈567KB, `text/css`）、
   `/_content/BootstrapBlazor.FontAwesome/css/font-awesome.min.css`（≈76KB, `text/css`）、
   `/_framework/blazor.web.js`（≈200KB, `text/javascript`）。
3. 目视检查 `/admin/login`、`/admin/plat-login` 与登录后的 `/admin/home`：登录页是深蓝渐变背景（细网格纹理 + 左上柔光）+ 白色圆角卡片 + 蓝色「登录」按钮，
   **不出现**说明文案、演示账号与身份单选；登录失败是页面内弹窗（`.bc-login-dialog-mask`）而不是内联红条；
   后台有深色侧边栏、顶部品牌/账号区、标签栏与内容卡片。无头浏览器可留证据：
   `msedge --headless=new --screenshot=login.png --window-size=1440,900 http://127.0.0.1:5199/admin/login`。
4. 新增 css/js 必须放 `wwwroot/`，并在 `App.razor` 里按现有顺序登记（依赖 Blazor 初始化的脚本要放在
   `_framework/blazor.web.js` 之后，`prerender: true` 的 SSR 阶段不需要它们）。

**会话与续登约定（`DeviceSessionResolver` + `/admin` 区域守卫）**：

- **两条登录地址按身份分流**：`/admin/login` 只给租户用户（对外唯一入口），
  `/admin/plat-login` 只给平台管理员（**不对公网挂入口**，只能直接输地址，或从登录卡右上角的切换链接过来）。
  身份由打开的地址决定，表单里不再有「登录身份」单选：`Login.razor` 的第二个 `@page` 用
  `Navigation.Uri` 的 `AbsolutePath` 以 `/plat-login` 结尾判定平台页，隐藏域 `mode` 固定成 `platform`/`tenant`；
  平台页不渲染租户字段、不拉租户列表/品牌配置（品牌走平台 `Brand.GetAsync()`）。
  改路由必须六处同步：守卫 `isLoginPage`、匿名清单（`prefix + "/plat-login"`）、
  未认证/死会话回跳（`/admin/plat**` → 平台登录页，否则租户登录页）、
  `LogoutCoreAsync` 落点（按 claim `IsPlatformUser` 选页）、`NormalizeLoginReturnPath`（拒绝把 `/plat-login` 当回跳目标）、
  `Login.razor` 的 `SwitchUrl`（右上角互跳，带 `switch=1` 跳过自动续登，并把 `app`/`returnUrl` 一起带过去）。
- **卡右上角身份切换必须整页导航（2026-11-28 修「点了切换，URL 变了、登录框一点没变」）**：
  两条登录地址是**同一个组件**（`Login.razor` 上挂两个 `@page`），走客户端路由/增强导航时 Blazor 会把组件实例复用下来，
  只更新参数、**不重跑 `OnInitialized`**，而身份 `_isPlatformPage`、租户下拉、验证码全是在 `OnInitialized` 里定的，
  于是地址换了、卡片还是旧身份。CDP 实测：点下去 `defaultPrevented=true`、window 标记还在、document 没换文档。
  所以那个 `<a>` 上必须带 `onclick="window.location.replace(this.href);return false;"`（`href` 只作无 JS 兜底），
  **只写 `data-enhance-nav="false"` 不够**。回归口径：点「平台管理登录」后 `window` 标记必须消失（真换文档）、
  无 `#tenantId` 下拉、`mode=platform`；点回去反过来。同类坑：任何「同组件多 `@page`」之间互跳的链接都照这个写。

- 后台登录态是两层：浏览器里加密的 Cookie（claim 含 `SessionId`）+ Redis 里的 `UiSession:{sid}`，**两层都必须有效**。
  只看 Cookie 会让「服务端会话已过期」的页面照样渲染出主框架，随后第一个接口 401 → 弹「登录状态已失效」。
- 守卫（`BaseCoreAdminExtensions.cs` 的 `App.Use(...)`）里，未认证的页面请求会先按设备 Cookie 尝试续登；
  续登成功必须做两件事：`SignInAsync` **重签 Cookie**，并把返回的 `ClaimsPrincipal` **赋给 `ctx.User`**。
  - 只重定向、不重签 → 「登录页显示当前设备已登录 → 点继续进入 → 被守卫弹回登录页」的死循环；
  - 只 SignIn、不赋 `ctx.User` → 本次预渲染仍按未认证执行（读不到会话 ID），同样会弹「登录状态已失效」。
- 已认证但 `UiSessionStore.ExistsAsync(sid) == false`（空闲过期 / 被踢 / Redis 重建）：先尝试换签（同设备换过账号很常见），
  失败才清 Cookie 回登录页——不要让它渲染出主框架。
- 登录端点与续登共用 `SignInSessionAsync` 组装 claim，不要在两处各写一份（少一个 claim 会让区域/权限判断走错分支）。
- **退出登录两个入口、一份实现**（`BaseCoreAdminExtensions.cs` 的本地函数 `LogoutCoreAsync`）：
  `POST /admin/api/logout`（后台界面自己调）与 `GET /admin/logout?app=<code>`（外部服务把浏览器送回来）。
  后者之所以必须是「浏览器导航回本站」：打印服务 / 任务调度是另一个源，跨站 POST 带不上这里的 Cookie
  （`SameSite=Lax`），只清应用自己的会话时后台会话还在，应用登录页的「应用编码直进」会立刻把人签回去，
  看起来像没退出。`/admin/logout` 已加进守卫的匿名清单（会话早就没了也要能清 Cookie），退完停在**本身份的登录页**
  （租户 `/admin/login?app=<code>`、平台 `/admin/plat-login`；登录页把 `app` 转存成隐藏域，重新登录后回到那个服务）。外部服务侧只负责
  `POST 自己/api/logout` 拿 `redirect`，再 `location.href` 跟过去，**不要**再跳本服务的 `/login?local=1`。
- **已登录还打开登录页 = 直接送走**：`GET /admin/login`（或 `/admin/plat-login`）且这台主机上的 Cookie 有效时，守卫在渲染表单前
  就 302——带 `app=` 走直进桥、带合法 `returnUrl=` 回那个页面、都没有回本身份的 `/admin/home`｜`/admin/plat/home`。
  以前只处理了「带 app」那一种，裸登录页会一直停在表单上（用户问过「为什么这个不能直接登录」）。
- **Cookie 按主机名隔离 → 登录页要换主机重试**：人在 `http://127.0.0.1:5199` 登录后，再打开
  `http://localhost:5199/admin/login`，这台主机上既没有登录 Cookie 也没有设备 Cookie，
  `DeviceSessionResolver` 第一道就返回 null，页面只会干显示表单（用户报的就是「明明登录着，这页不自动进」）。
  所以守卫在登录页续登失败后（无 `ResumeGuardCookie`、且不带 `alt=1`），只要
  `AlternateLoopbackHost` 有值就 302 到同一路径+查询串的另一个回环主机名并追加 `alt=1`
  （127.0.0.1 ⇄ localhost，端口不变；与 `/admin/sso/**` 那条换主机逻辑同一模式），到那边带着 Cookie
  就会被上一条直接送走。**两个方向都要生效**（谁没 Cookie 谁往对面跳），否则会出现「一边自动进、一边显示表单」。
  `alt=1` 已经换过一次就只显示表单，防来回打转；`switch=1` / `logout=1` 完全不参与这套自动逻辑。
- 续登成功后的落点用 `NormalizeLoginReturnPath(returnUrl, prefix) ?? resumed.HomePath`——以前固定
  `resumed.HomePath` 会把深链（`?returnUrl=/admin/home` 之类）丢掉。
- **登录页会话探活 `GET /admin/api/session-probe`**（匿名，`Cache-Control: no-store`）：回
  `{ authenticated, redirect }`，`redirect` 规则与登录 POST 完全一致（`returnUrl` 深链 → 应用编码直进桥 →
  对应区域首页）；Cookie 在但 Redis 会话没了算未登录（否则跳进去又被弹回来）。前端在
  `wwwroot/login-submit.js` 的 `startSessionProbe()` 每 3 秒问一次（5 分钟上限、切回标签页立即查一次），
  已登录就 `location.replace(redirect)`——这就是「等一会儿自己就进去了」。两个登录页共用这套探活，最终落点按身份走。
- `switch=1`（换账号）与 `logout=1`（刚退出）**必须跳过登录页的全部自动续登/直进逻辑**，
  `LogoutCoreAsync` 的落地地址因此是**本身份登录页 + `logout=1`**：租户 `/admin/login?app=<code>&logout=1`（无 app 时 `?logout=1`）、
  平台 `/admin/plat-login?logout=1`；
  少了它，退完立刻被设备续登或应用编码直进签回去，用户看到的就是「退不掉」。
- **401 / 强踢的落点必须是 `/admin/logout?expired=1`，不能是 `/admin/login`**：接口 401、SignalR 强踢都说明
  服务端会话已经不可用，但浏览器里的登录 Cookie 与设备 Cookie 往往还在（Redis 重启、会话被删、令牌过期都这样）。
  直接去登录页会被上一条「已登录还打开登录页 = 直接送走」送回后台，后台再 401，于是弹窗一秒一轮地重复。
  三处落点已统一：`Components/Layout/MainLayout.razor` 的 `GoLoginNow()`、`wwwroot/internal-socket.js` 的
  `LOGOUT_URL`、`Infrastructure/InternalSocket/InternalSocketNotifier.cs` 的 `forceLogout.redirect`。
  `expired=1` 让 `LogoutCoreAsync` 在清会话之外**把设备 Cookie 一起删掉**（`DropDeviceCookie()`），
  否则设备续登会立刻签出新会话，用户明明点的是「登录状态已失效」却又被送进后台。
- 回归检查：① 正常登录进 `/admin/home`；② 删掉 Redis 里的会话后刷新后台页 → 回登录页且**不弹窗**；
  ③ 设备会话在线、Cookie 已死 → 打开登录页能自动进后台（或点「继续」能进）；④ `/admin/login?switch=1`、`/admin/plat-login?switch=1` 必须显示表单；
  ⑤ 退出登录后能再次登录；⑥ 从打印服务 / 任务调度点「退出登录」→ 停在 `/admin/login?app=printhost|jobhost`，
  此时直接访问 `/admin/home` 必须被弹回登录页（统一会话真的退了）。
  ⑦ 在 `localhost:5199` 登录后打开 `127.0.0.1:5199/admin/login?app=printhost` → 302 到
  `localhost:5199/admin/login?app=printhost&alt=1` → 再 302 到 `/admin/sso/extapp/auto?code=printhost` → 最终落在 5399；
  ⑧ 登录页停在表单上不动时，在另一个标签页完成登录 → 本页 3 秒内自己跳进去；
  ⑨ 会话失效后点「立即登录」/ 等倒计时结束 → 只跳一次 `/admin/logout?expired=1`，落到
  `/admin/login?logout=1&expired=1` 的表单页，**不再被送回 `/admin/home`**（两个 Set-Cookie 都要过期）。
  ⑩ 直接输 `/admin/plat-login` 能打开平台登录页（没有租户输入框），登录后进 `/admin/plat/home`；
  租户登录页任何位置都不出现平台入口（没有链接、没有「身份」单选）；平台管理员登出停在 `/admin/plat-login`；
  ⑪ 登录失败（账号错、验证码错、带 `?error=` 刷新）只弹页面内弹窗，没有内联红条；「确定」/点遮罩/Esc 都能关。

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
- 操作列里把多颗按钮包进 `<div class="bc-row-actions">` 时，**不需要自己写间距**：`.bc-col-actions .btn + .btn`
  管不到本行末尾的框架按钮（详情/编辑/删除），所以 `app.css` 另有一条 `.bc-col-actions .bc-row-actions + .btn`
  补同样的 `margin-left: .25rem`。少了它，按钮组最后一颗会和「详情」贴在一起（打印模板页踩过）。
- **「详情」弹窗是通用只读视图（`EntityCrud.Form.cs` 的 `BuildDetailItems`）**：除了页面声明的列，还要把这一行
  JSON 里**没进表格的字段**一并摊出来（打印日志的 `params`、任务日志的 `requestParams`、操作日志的 `requestSummary`
  都只在这一层看得到），所以新页面不用为了「详情能看参数」再补列。
  - 顺序：`_allFields` 的声明顺序 → 行里多出来的字段（`key.EndsWith("Text")` 且基名已出现或文本重复就跳过）→
    审计四行（创建时间/创建人/修改人/修改时间）。`DetailSkipColumns` 里的内部列（`att*`/`num*`/`date*`/`salt`…）不摊。
  - 中文标题优先级：列标题 → `UiFieldCatalog.Titles` → 原键；新增日志字段时把中文名补进 `Titles`。
  - **字典列必须先预取再算行文本**：`Cell(...)` 只在 `_dictOptions` 命中时翻中文，否则详情里会出现 `preview`/`Manual`
    这种英文码。`OpenDetailAsync` 开头对所有 `dict:` 列 `await EnsureDictOptionsAsync(...)`，别省这一步。
  - 长文本判定是 `> 120 字符或含换行`：超出的走 `.bc-detail-long`（等宽字体、`max-height:220px` 内部滚动、
    右上角「复制」调 `window.bcDetail.copy`，见 `wwwroot/layout.js`）；弹窗体自身 `max-height:70vh` 整块滚动。
  - JSON 值会先 `PrettyJson` 还原（缩进 + 中文不转义），免得整段报文挤成一行看不清。

**主子表与行选中约定（`MasterDetailPanel` / `TreeDetailPanel` / `EntityCrud`，新增列表页必须照此办理）**：

- **主子表只套两个组件**：上下结构用 `Components/Shared/MasterDetailPanel.razor`（上半主表、下半明细，各 50%），
  左树右表用 `Components/Shared/TreeDetailPanel.razor`（菜单 / 组织 / 数据字典）。页面里**不要**再各写一套
  「两块 EntityCrud + 自己记选中」，也不要自己写 `SelectedRowKey`/`RowSelected` 的粘合逻辑——全仓只有这两个组件干这事。
  自定义新增/编辑弹窗时：`MasterAllowCreate`/`MasterAllowEdit=false` + `<MasterToolbar>`/`<MasterRowActions>` 放按钮，
  保存后换 `MasterRefreshKey` 刷主表、调 `RefreshDetail()` 刷子表。
- **选中行归 `EntityCrud` 自己记**：`_selectedRowKey`（组件内）+ 参数 `SelectedRowKey`（父组件回传），
  高亮判断只看 `EffectiveSelectedKey`（父传值优先，否则用自记的）。点行先写 `_selectedRowKey` 再 `PersistTabSelection()`，
  **不管有没有 `RowSelected` 回调都要写**——普通列表页也要高亮，主子表则靠这份记录在切页签回来时把父键交还给父组件。
- **切页签 = 页面组件销毁重建**（`MainLayout.razor` 的 `@Body` 没有 keep-alive），所以任何「选中行 / 当前树节点 /
  当前父键」都必须在首次渲染恢复时补回来，只有三条路，按需组合，**不要**再引入别的机制：
  1. 行数据恢复完调 `EntityCrud.RestoreSelectionAsync()`：命中上次选中行就 `RowSelected.InvokeAsync(hit)`
     （父组件据此重建 `_masterId`、子表按新 `RefreshKey` 重查）；接不上再按 `SelectFirstRowOnLoad` 选第一行；
     一行都没有则触发 `SelectionCleared`；
  2. 页签现场 `Infrastructure/UiGridTabCache.cs` 的 `UiGridTabState`（行 + 查询条件 + `SelectedRowKey`）；
  3. 面板级选中态 `SetViewState` / `TryGetViewState`，键用 `UiGridTabCache.BuildViewStateKey(route, name)`
     （`TreeDetailPanel` 的当前节点就这么存）；`NavTabBar` 关页签时 `RemoveByRoute` 会连它一起清。
- **新增任何「恢复列表数据」的路径，结尾都必须调 `RestoreSelectionAsync()`**。历史坑：唯一那处自动选中只写在
  `LoadAsync()` 尾部，而缓存恢复路径（`ApplyTabState` / `TryRestoreRowsAsync`）根本不经过 `LoadAsync`，
  于是「切页签回来主表选中消失、子表不刷新」——2026-11 修的就是这个，别再只在 `LoadAsync` 里写一份。
- **保存 / 删除后的选中规则**（`EntityCrud.Form.cs`）：
  - 编辑 → 刷新前先把 `_selectedRowKey = editedId`（`editedId` 要在清 `_editingId` 之前抓），刷新后自动选回被改的那行；
  - 新增 → 先清 `_selectedRowKey`，让恢复逻辑落到第 1 页第 1 行（主键倒序，新行在那儿）；
  - 删除命中选中行 → 清空选中，等 `RefreshKey` 变化后按新行重选；
  - 删掉的正是主表选中行 → `RestoreSelectionAsync` 里的 `SelectionCleared` 让 `MasterDetailPanel` 清掉父键，
    子表回到「先选一行」的空态，**不要**让明细继续挂在一个已经不存在的父级上。
- **选中样式只在 `app.css` 的「选中行」一节**：`.bc-table tbody tr.bc-row-selected > td{background:#dbeafe}` +
  首列主色竖条（inset box-shadow），并显式覆盖 hover 与 sticky 操作列（`:3586` 的 `td.bc-col-actions{background:#fff}`
  权重更高，不覆盖会在行尾留一块白）。**禁止**再把选中色写成 `#eff6ff` 那种与斑马纹(`#fcfdff`)/hover(`#f4f7fb`)
  几乎同色的浅色——用户的原话就是「选中不明显」。

**「一次保存多个值」的弹窗统一用「chips + 关键字过滤 + 复选列表」（新增类似功能照此办理）**：

- 场景：一条记录要挂多个值——消息模板绑多个按钮动作、一条模板的多个参数字段、消息订阅一次选多个用户/角色。
  固定交互是**已选 chips（可单个移除）+ 搜索框 + 可滚动的复选列表**，勾选即生效，不要再写「输入框 + 逐个点添加」。
- 复用 `wwwroot/app.css` 的这组类名，不要另造：`.bc-picker`（列方向容器）、`.bc-picker-search`、
  `.bc-picker-list`（默认 240px 高、内部滚动）/`.bc-picker-list-sm`（150px）、
  `.bc-picker-item`（`.is-picked` 高亮）、`.bc-picker-name`（省略号）、`.bc-picker-code`（灰色等宽）、
  `.bc-picker-empty`；配 `.bc-chips` / `.bc-chip` / `.bc-chip-remove`。
- **候选超过约 20 条时禁止在无过滤时只渲染前 N 条**：旧 `SuggestInput` 的 `MaxSuggestions` 默认 80，
  平台身份 150+ 个动作时后 70+ 条根本不渲染，用户会直接报「下拉数据不全」。列表靠自身滚动承载全量，
  搜索框只做 `Contains`（`StringComparison.OrdinalIgnoreCase`，名称和编码都匹配）。
- 字段多、列表长的弹窗**高度写死 `80vh`**（先例 `.bc-msg-template-modal`），头/脚固定，
  只有 `.bc-modal-body` 滚动，并加 `scrollbar-gutter: stable`：勾选再多也不会把「保存」挤出视野。
  不要只给 `max-height:88vh` 让弹窗随内容长高。
- 保存约定：**单值列存第一个值（兼容旧列/旧查询），多值整体存 JSON 数组文本**（先例：`SysMessageTemplate.ActionCode`
  + `ActionCodes`、`SysMessageSubscription` 同款），读侧统一在内存里按同一口径拆分匹配（`MessageActionCodes.Split/Join`），
  不要在 SQL 里对 JSON 文本做等值比较。多值的显示统一「主文案 + 灰色编码」两行（列表列、chips 都一样）。
- 字段候选要来自**已有配置**而不是手输：消息模板的「参数说明 / 跳转查询串」由 `POST /api/UiMessageTemplate/Fields`
  返回所选动作所属页面的列设置字段（`SYS_USER_GRID_PREF` 个人偏好 → `SYS_GRID_DEFAULT` 管理员默认，页面标识按
  动作权限码前缀/菜单编码/路径分段生成候选再大小写不敏感匹配；列来自 `ColumnsJson` 的 visible 列）。
  查询串统一生成 `field={field}`（前端跳转时替换实际值），**不要**复用网格查询行那套带操作符的条件。

**消息通知的占位符必须是「有值可渲染」，删除也要带实体快照**：

- 模板正文/标题里的 `{xxx}` 由 `MessageTemplateRenderer.Render` 用参数字典替换；**参数没给到就原样留在正文里**
  （只有 `LinkPath`/`LinkQuery` 会把没落地的 `{...}` 删掉）。所以消息里出现「用户{userCode}被删除了」这种文本，
  说明参数缺失，不是渲染失败。
- `BaseServiceT` 的 add/upd 钩子传实体（`{userCode}`/`{name}`/`{code}` 都能取到）；**删除以前传 `null`**，
  于是删除类通知只剩 `id`/`action`/`tenantId`/`service` 四个参数。现在 `DelByIdAsync` / `DelByIdsAsync` 在软删
  UPDATE 之前取实体快照再发通知（`DelByIdAsync` 以前根本不发 del 通知，也一并补上），
  `NotifyMessageActionCodeAsync` 收到 `data = null` 时再按主键 `IncludingDeleted()` 回查一次兜底。
  新写删除/状态流转逻辑别自己手搓参数，走这两个钩子。
- `FillEntityParameters` 会跳过 `password`/`secret`/`salt`/`token`/`privatekey`/`connectionstring`：参数字典进发件箱并落库，
  模板写 `{password}` 就等于把口令哈希发到站内信/邮件。
- 模板页的「参数说明」只是给人看的候选清单，**不参与渲染**；要新增可用的占位符得改调用方传参。
  详见 `BaseCore.Messaging/readme.md` 的「占位符能取到什么」。

**消息发送日志列表显示「模板编号 + 模板名称」，不是主题编码**（`Sys/MessageLog.razor`，租户/平台同一份）：

- 日志表只落 `TemplateId`；编号/名称在 `SYS_MESSAGE_TEMPLATE`（`Code`/`Name`）上。DTO 加 `TemplateCode` /
  `TemplateName`（不落库），`MessageLogService.ListAsync` 按这一页用到的 `TemplateId` 批量回查（`IgnoreAllFilters`：
  模板删了历史日志也要显示得出来），查不到时编号回落 `#<TemplateId>`、名称回落主题编码，不留空白。
- 这两列**不能直接进 `.Where(search)`**：标准管线只认实体可写列，表头查询行一填就报
  `400 不支持的查询字段：templateCode`。服务端先用 `TakeTemplateColumnFilters(...)` 把这两列的 `filedParams`
  与同名 `SortField` 摘掉，再把列条件翻成「模板 ID 集合」拼 IN（一个模板都没命中时直接回空页，别退化成整表）。
- 关键字框同样先按编号/名称回查模板 ID 再并进 OR（接收人 / 主题编码 / 错误信息照旧）。

**消息中心的写操作只能写「当前登录身份」的租户**（读取侧已按 `TenantId == payload.TenantId` 闭环，写侧原来没有）：

- 租户来源统一走 `MessageSubscriptionService` 的 `ScopeTenantForWrite()`（= `HttpContextHelper.DataTenantId`，
  平台管理员得到 `PLATFORM`、租户用户得到本租户）。**请求体里的 `TenantId` 一律不认**：
  `SysMessageSubscriptionSaveDto` 直接继承实体，`TenantId` 是能被客户端带进来的，认它等于让人自己挑租户写入。
- 按 Id 取行再写的动作（`UpdAsync` / `UpdsAsync` / `DelAsync` / `ToggleChannelAsync`）必须显式
  `EnsureOwnedScope(...)`：平台身份与后台任务下全局租户过滤器**不生效**，少了这一句就是「知道主键就能改别人家的订阅」。
  `DelAsync` 先按主键把 `TenantId` 取出来逐个校验，只删校验通过的那批。
- 模板只能绑「本租户私有 + 平台全局」：`ResolveTemplateAsync(templateId, scope)` 与下拉
  `TemplateOptionsAsync` 用同一套条件，否则 A 的订阅能绑 B 的私有模板，消息正文变成 B 的文案。
- 订阅人必须属于订阅所在租户：`EnsureSubscribersInScopeAsync` 在写入前校验（平台行 → `PLAT_ROLE` / `SYS_USER(PLATFORM|空)`；
  租户行 → `SYS_ROLE`（含内置空租户角色）/ 本租户 `SYS_USER`）。不校验的后果不是越权，而是
  「界面显示已订阅、分发时被 `SysUser.TenantId == tenantId` 静默丢掉」，排查半天。

**平台页看全租户数据时，列表必须带「归属」列 + 同名查询下拉**：消息中心的三张表（模板 / 订阅 / 发送日志）是
**同一份 `.razor` 挂两个路由**（`@page "/admin/sys/..."` + `@page "/admin/plat/..."`），平台身份下全局租户过滤器不生效，
列表天然是跨租户的 —— 界面上不标归属，用户只会看到一堆同名模板、同名订阅，分不清哪个是平台内置、哪个是某个租户的。
定时任务（`Plat/Ops/Job.razor`）与任务执行日志（`Plat/Ops/JobLog.razor`）同理：控制器里显式
`DbScope.ForPlatform`，别的租户一配任务就会冒出来。

- 平台页在列规格里插一列 `"tenantId|归属|select"`（插在第 0/1 位，租户页**不插**），页面用
  `UiTenantOptions.IsPlatformPage(Navigation)` 判断（`Navigation.Uri` 含 `/admin/plat/`，与区域守卫同一口径），
  下拉数据来自 `UiTenantOptions.LoadAsync(Api, endpoint)`：消息三页不传 endpoint（默认
  `POST /api/UiMessageTemplate/Tenants`），定时任务传 `"/api/PlatJob/Tenants"`、执行日志传 `"/api/PlatJobLog/Tenants"`
  （平台项排第一，随后是 `SYS_TENANT` 未删租户）。
- 该列在网格里**既要显示中文、又要能筛**：显示走 `CellTemplates["tenantId"]`（`.bc-tenant-badge` 色块 +
  `TenantOptions.Label(tenantName, tenantId)`；消息三页历史类名 `.bc-msg-tenant` 与它同一条 CSS），
  筛选走 `EntityCrud` 的 `FilterOptionSources["tenantId"]`。`FilterOptionSources` 的键就是实体真实列名，
  所以列名固定用 `tenantId`。
- 服务端必须回 `TenantName`：统一用 `BaseCore.DBCore.Domain/Comm/TenantScopeLabels`（`OptionsAsync` 出平台 + 未删租户、
  `NamesAsync` 回填「平台」/租户名/原编码、`Label(...)` 直接取展示文案），DTO 上加 `string? TenantName`，
  **不落库、不要求前端自己回查租户表**。可选值类型是 `BaseCore.DBCore.ViewModel/TenantOptionDto`（`Code`/`Name`/`IsPlatform`）。
  消息中心那份 `MessageTenantScope` 只是它的薄壳，新代码直接用 `TenantScopeLabels`。平台模板列表还要支持
  `SysMessageTemplateSearchDto.TenantCode` 精确过滤。
- 新增 `Tenants` 动作要同步两处：控制器 `[HttpPost] public Task<List<TenantOptionDto>> Tenants() => TenantScopeLabels.OptionsAsync(Db);`
  ＋ `BaseCore.Core/Middle/JwtHandler.cs` 的 `CustomActionPermissions` 里登记（`["PlatJob.Tenants"] = ["plat_job:list"]`、
  `["PlatJobLog.Tenants"] = ["plat_job_log:list"]`、`["UiMessageTemplate.Tenants"] = ["ui_message_template:list"]`）。
- `MasterDetailPanel` 要显示归属列时给 `MasterFilterOptionSources`（主表），不是 `DetailFilters`。
- 判平台身份**不要**在页面里注入 `AuthenticationStateProvider`：后台是 Cookie + 守卫按路由前缀分流，
  页面按 URI 判断最省事，也和 `BaseCoreAdminExtensions` 的区域划分一致。
- **不是所有平台页都需要归属列**（审计过一遍，别重复加）：平台操作日志（`PlatOperationLogController` 强制
  `isPlatform=true`）、接口访问日志（`IApiAccessLogService.GetPageListAsync` → `ApplyTenantScope(query, true)`）、
  接口令牌（`SysApiTokenService.GetPageListAsync` 同样按平台过滤）、在线用户（只查平台自身会话）、
  租户管理 / 租户审计（行本身就是租户）、平台基础数据（`BASEDATA` 模板租户视角）。这几页看到的就是平台自己的数据，
  加一列全是「平台」的归属只会添乱。

**弹窗里的网格统一用 `Components/Shared/ModalGrid.razor`（不要在弹窗里手写表格与分页）**：
- 弹窗里要显示**表格**时一律用 `<ModalGrid>`，不要每个弹窗自己写 `<table>` + 滚动容器 + 分页条：
  `Visible` / `Title` / `Subtitle` / `Loading` / `Total` / `PageIndex` / `PageSize` 加三个回调
  （`OnPageChange(ModalGridPageRequest)` / `OnRefresh` / `OnClose`），表头与行由 `<Header>`（`<th>` 列表）、
  `<Body>`（`<tr>` 列表）给。宽面板、定高、固定表头、内部滚动、每页条数（10/15/30/100/200，默认 15）、
  上一页/下一页/「共 N 条」、空与加载占位、右侧「关闭」都由组件负责。
- 样式集中在 `wwwroot/app.css` 的「弹窗专用网格」小节（`.bc-modal-grid*` / `.bc-grid-*`）：状态胶囊用
  `.bc-grid-state`（`is-ok` / `is-bad`）、长地址用 `.bc-grid-url`（等宽 + 省略号 + `title`）、
  展开详情用 `.bc-grid-detail-row` / `.bc-grid-detail` / `.bc-grid-code` / `.bc-grid-pre`。
  **禁止**在页面里另写 `<style>`、另造分页条或复制一套 `thead sticky` 样式。
- 行详情走「展开的次级行」：主行只放摘要（时间 / 结果 / 状态码 / 耗时 / 摘要信息），点行在 `<Body>` 里紧跟一条
  `<tr class="bc-grid-detail-row"><td colspan="N">…</td></tr>` 显示完整地址、参数原文、结果信息。
  `Body` 是自由 `RenderFragment`，组件不限制行层级，展开状态由页面自己的 `HashSet` 管。
- 为什么造「弹窗专用」：后台主网格（`EntityCrud`）带查询行、列设置、操作列与它自己的分页，
  弹窗里用不到；直接照抄它的 markup，等于每个弹窗都要重写一遍滚动/分页样式
  （「定时任务 → 执行日志」原来就是 560px 白卡里塞一张 8 列裸表：地址被挤成竖排单字、没有分页）。
- 数据侧配套：分页接口必须回 `TotalCount`（`PagedRes<T>` / `UiPagedResult<T>`），否则组件算不出总页数；
  展示用的「完整地址 / 参数原文」这类列要在**查询投影里选出来**（`SysJobLogController.List` 曾漏了
  `FullUrl` / `RequestParams`，界面上那两列永远是空的，排查时看不到真正打出去的地址）。

**列表行的「复制」约定（统一走模板化复制，不要各写一套）**：

- 带编辑弹窗的网格，复制一律走 `EntityCrud` 的模板机制，**不要**在页面里手写克隆弹窗，也不要用
  「把整行读出来再调 Add 接口」伪造复制：
  1. 页面持有 `@ref`：`<EntityCrud @ref="_crud" ... />`；
  2. 权限与新增同口径：`_canCopy = await Permissions.CanAsync("<权限前缀>", "add")`，没有 `add` 权限就不渲染复制按钮；
  3. 操作列按钮 `@onclick="() => CopyAsync(row)"`，里面 `await _crud.OpenCopyFormAsync(row, values => { … })`。
     adjust 回调**只改需要重新生成或必须留空的字段**：主键（编码按「源编码前 15 位 + '-' + 4 位随机」，并遵守该字段长度上限）、
     名称（加 `-副本` 后截断到上限）、掩码凭据（如 `values["authToken"] = null`，空由服务端继承）；
  4. 打开的是**新增**弹窗（`OpenCopyFormAsync` 内部 `_editingId = null`、`_copyFromId = 源行 Id`），用户改完点保存才落库。
- `EntityCrud` 内已经处理、新增复制入口时别绕开的三件事：
  - `_copyFromId` 只在非编辑分支进 payload（`payload["copyFromId"] = _copyFromId.Value`），`CloseForm()` 会清空；
  - 复制新增时把所有 `MultiValueProvider` 字段标进 `_multiTouched`，否则角色/权限这类关联会被当成「没动」不提交，复制出来关联是空的；
  - 保存时空值字段的提交流程见下面「清空输入框」那条（补丁语义，只有空串才真能清值）。
- 服务端把 `CopyFromId` 放在 SaveDto 上，在 `AddCheckBefore` **最前面**按「校验归属 → 继承掩码字段 → ValidateFields」处理
  （`BaseServiceT.AddRtIdAsync` 的顺序是 `AddCheckBefore → InitAdd → Insert`，改在 data 上就能带进实体）：
  - 归属：`.NotDel().WithTenant().Where(x => x.Id == data.CopyFromId).AnyAsync()`，失败给「复制来源任务不存在或无权访问！」这类明确提示；
  - 继承：列表/详情接口的凭据只回掩码，复制请求带空值或掩码时（`IsMaskedOrEmpty(...)`）从源行取明文回填；
    **回填必须早于 `ValidateFields`**——「授权方式不是无时凭据不能为空」这类校验会把继承前的空值当成错误。
- 复制出来的编码同样要唯一（源编码 + 随机后缀也会撞，软删行还占着唯一索引），撞了就把服务端原话提示给用户，别吞掉重试。

**「清空输入框 / 下拉选回默认项」要真能落库**（踩过的坑：流水号规则把「后缀」删空、用户管理把手机号邮箱删空、
数据范围选回「随角色(0)」，接口都返回成功，库里还是旧值）：

- 根因有两层，缺一层就还是不生效：
  1. 前端 `EntityCrud` 原来对空值字段一律不提交，`null` 在补丁更新里就是「不改」；
  2. 后端 `BaseServiceT.Upd/UpdAsync` 用 `.IgnoreColumns(ignoreAllNullColumns: true, ignoreAllDefaultValue: true)`，
     SqlSugar 判默认值时对字符串比 `ObjToString()`——`null` 与 `""` 都是 `""`，**空串同样被当默认值跳过**；
     `0`/`false` 又等于值类型的默认值，所以「把下拉选回 `0`」也写不进去（`DataScopeType.FollowRole = 0` 就栽在这）。
- 现在的口径（**统一在网格层，服务不要再逐个登记白名单**）：
  - 前端：`SaveAsync` 把「表单里真正进了 payload 的列名」拼成查询参数 `?__fields=a,b,c`（只有编辑时带；
    空值 `text`/`textarea` 默认提交空串，密码列自动例外，「留空 = 沿用原值」的字段用 `KeepEmptyFields` 登记，
    这类字段不进 payload 也就不进清单——典型 `Sys/Job.razor` 的 `authToken`）。
  - 后端：`BaseServiceT` 在主 UPDATE 之后按 `__fields` 再发一条 `UpdateColumns(这批列)`，值照 DTO 原样写，
    空串 / `0` / `false` 都会落库；系统列（`Id`/`TenantId`/`IsDeleted`/创建更新审计列/`Salt`/`Password`，
    `OrgId` 见 `PreserveOrgColumn`、`TenantId` 见 `AllowTenantColumnUpdate`）一律过滤，不允许由这条路径改写。
  - 不带 `__fields` 的调用方（其它 API、局部 `new XxxSaveDto{…}` 更新）**保持原来的补丁语义**，未传的列不会被误清；
    这也是没有全局关掉 `ignoreAllDefaultValue` 的原因。
  - 新增页面不用做任何事：表单里出现的字段本来就该整列写回；要「留空 = 不改」才登记 `KeepEmptyFields`。
- 只有「整份克隆、不需要改字段」的资源（如打印模板：正文/参数定义一起复制、另存文件）才走独立的服务端 `Copy` 接口
  （参考 `SysPrintTemplateService.CopyAsync`）：编码由服务端生成 `源编码 + '-' + 4 位随机` 并校验唯一（`IgnoreAllFilters` 覆盖软删行）、
  名称 `+ -副本` 截断到字段上限、平台身份必须用 `PrintTenant`/请求体 `tenantId` 收窄来源行，返回新编码后由页面 Toast 告知。
  权限码仍用 `<前缀>:add`，**不要为「复制」单独造权限码**。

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

### 平台自己的流水号规则与日志（`PlatNumberRule` / `PlatNumberLog`，2026-11-15 起）

平台管理端有自己的流水号规则与流水号日志，与租户侧是**两套数据、两套权限码**，别合并：

- 平台页面：`/admin/plat/number-rule`（`Plat/NumberRule.razor`，`Controller="PlatNumberRule"`、
  `PermissionPrefix="plat_number_rule"`）与 `/admin/plat/number-log`（`Plat/NumberLog.razor`，
  `Controller="PlatNumberLog"`、`PermissionPrefix="plat_number_log"`）。菜单：`plat_number_rule` 挂
  `plat_sys`（平台管理）、`plat_number_log` 挂 `plat_log`（日志管理）。
- **不要复用 `SysNumberRule` / `SysNumberLog` 控制器**：平台段种子按 `PermissionCode` 全局查重，同一权限码
  只能挂一个页签 —— 复用 `sys_number_rule:*` 就与「基础数据 → 流水号规则」（模板租户 BASEDATA 的出厂值，
  `Plat/BaseData/NumberRule.razor` 里 `Api.ActTenantId = "BASEDATA"`）抢授权，两者无法分开给角色。
- 数据归属靠租户作用域，控制器**不写任何租户条件**：平台令牌的 `TenantId = "PLATFORM"`
  （`PlatAuthService`），`BaseServiceT` 的 `WithTenant` 取 `HttpContextHelper.DataTenantId` 严格等值过滤，
  所以 `PlatNumberRule/*` 的 CRUD/Generate 天然只碰 `TenantId = PLATFORM` 的行；平台页**不要**发 `X-Act-Tenant`。
- 平台令牌取号要能命中规则：`EnsureApiTokenNumberRule`（`DBSeedService.Misc.cs`）的租户清单补了
  `BrandingScope.PlatformTenantCode`，否则 PLATFORM 没有 `SYS_API_TOKEN` 规则，
  `PlatApiTokenController.SuggestCode` 永远退回「tk + 日期 + 4 位随机」、平台流水号日志永远为空。
- 自定义动作名照旧要登记：`JwtHandler.CustomActionPermissions` 里
  `["PlatNumberRule.Preview"] = ["plat_number_rule:preview"]`、`["PlatNumberRule.Generate"] = ["plat_number_rule:generate"]`；
  操作日志模块名 `["PlatNumberRule"] = "平台流水号规则"`（`OperationLogFilter`）。`PlatNumberLog` 只读日志不登记。
- 老库补齐靠 `EnsurePlatformPermissionMenus` 里新增的 `EnsurePlatNumberRuleMenu` / `EnsurePlatNumberLogMenu`
  （幂等，前者必须在 `EnsurePlatformPermissionMenus` 的 `plat_sys` 页签判断之后跑、后者必须跑在
  `EnsurePlatLogGroupMenu` 之后）；**不要写进 `InitPlatMenu()`**——`SeedContractTests` 断言它只有
  3 目录 + 16 页签。新建库首次初始化同样由这两个 Ensure 函数建，所以新老库走同一条路径。

### 流水号规则的启用 / 停用（2026-11-15 起）

- 启停落在实体自带的 `IsEnabled`（`BaseEntity` 列，不用加表字段 / 自愈脚本）。两个页面都做了四件套：
  `isEnabled|启用状态|bool` 列 + 编辑弹窗开关 + 行内「停用 / 启用」按钮 + 规则停用时「生成」按钮置灰
  （`Sys/NumberRule.razor` 与 `Plat/NumberRule.razor`）。
- 接口：`SysNumberRuleController.SetStatus` / `PlatNumberRuleController.SetStatus` → `ISysNumberRuleService.SetStatusAsync(id, enabled)`，
  请求体是新加的 `SysNumberRuleSetStatusRequest`（`Id` + `Enabled`，与 `SysApiTokenSetStatusRequest` 同形）。
  权限码在 `JwtHandler.CustomActionPermissions` 里**复用修改码**（`sys_number_rule:upd` / `plat_number_rule:upd`），
  不另造 `setstatus` 按钮与种子 —— 能改规则的人就能启停。
- **取号侧必须显式判停用**：`GenerateAsync` 的规则查询已去掉 `.IsActived()`，命中后再判 `!rule.IsEnabled` 抛
  「流水号规则 X 已停用，请先在「流水号规则」里启用后再取号！」。若继续用 `IsActived()` 在 SQL 里过滤，停用规则会落到
  「规则不存在」，调用方会去查编码拼写（与上面「编码必须大写」那条踩坑同源）。
- 停用只停取号：`LastNumber` / `NowSeq` / 历史日志全部保留，重新启用后**接着原序号往下发**（实测 0002 → 0003）。
- 令牌「生成编码」对停用是容错的：`SysApiTokenController` / `PlatApiTokenController` 的 `TryGenerateByRuleAsync`
  整体 try/catch，规则停用或删除时自动退回随机码，不会挡住「申请令牌」。

### 在线用户（`UiOnlineUser`）与会话保活

- 「过期时间 / 剩余时长」读的是**界面会话 `UiSession:{sid}` 的 TTL**（滑动 120 分钟，不是登录缓存的 7 天）。
  `SYS_ONLINE.SESSIONID` 存的是 JWT 的 `LoginSessionId` 段，**拼不出** `UiSession:` 键——真正的 sid 在
  `UiDevice:{deviceId}` 哈希的 `data` 字段里。所以取值链路必须是
  `IUiOnlineSessionProbe.GetSessionExpireAtAsync(deviceId)` → `UiSessionStore.PeekDeviceSessionIdAsync` → `GetExpireAtAsync`；
  直接拿 `SYS_ONLINE.SESSIONID` 去 `EXISTS` 一定是 0，回落到登录缓存就显示成「7 天后过期」。
- 有设备指纹的行先认界面会话；设备索引取不到时**再回落到登录缓存**（`LoginCacheService.GetSessionExpireAt`）：
  界面会话真失效时登录缓存通常也没了，仍然显示「—」；而**手机 App / 外部接口客户端现在也会上报 `deviceid`**
  （设备单点登录要用），它们从来不写 `UiSession`/`UiDevice`，若在这里直接返回空，App 登录行的「过期时间 / 剩余时长」
  就永远是空的（2026-11-20 用户反馈）。这类行只有令牌生命周期，回落到登录缓存正好是它真实的过期时间。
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
  没有主网格的页面（`TreeDetailPanel`：菜单/机构/数据字典）用共享组件 `Components/Shared/RecycleBinPanel.razor`，
  与 `EntityCrud` 内置弹窗是两份实现、同一组 `/api/UiRecycle/*` 接口，列与文案必须保持一致（改一处就改两处）。
- **垃圾站弹窗的表格支持手动拖列宽**（用户要求过，别再写死列宽）：两处表格都带 `@ref`，
  渲染后调 `grid.js` 的 `bcGrid.initResizable(table, storageKey)`——
  它复用主网格那套手柄/百分比换算，但**不需要 .NET 回调**（弹窗列宽不参与「列设置」偏好），
  松手时直接存 `localStorage`（`bc:col-widths:recycle:<控制器>` / `bc:col-widths:recycle-bin:<实体>`）。
  页面里不写 `<colgroup>`，脚本会按当前渲染宽度补一份并把列宽换算成百分比；
  `app.css` 里 `.bc-recycle-list .bc-table.bc-col-resizable` 的那条 `width:auto` 是必要的：
  上面按 `:nth-child` 写死的 `th` 宽度会把 `<col>` 顶回去，表现是「拖动没有反应」。
  勾选列（`.bc-recycle-check`）刻意不给手柄。
- **「内容」列必须是人能看懂的文案，不能只有主键数字**：通用拼法只取
  `code`/`name`/`usercode`/`username`/`title`/`actioncode` 这些文字列（`List` 里的 `labelColumns`），
  **不要把 `subscriberid`/`mstid`/`templateid` 这类外键数字塞进去**——曾拼出「订阅人/角色 869618553028677 866370798604357」，
  用户反馈「内容都是数字，看不明白」。纯外键表走 `UiRecycleController.BuildFriendlyLabels(target, table)` 按实体分派换名，
  现覆盖三张：`SysMessageSubscriptionTarget` → 「订阅：用户新增修改 · 角色：租户管理员」、
  `SysMessageTemplateAction` → 「模板：用户删除 · 动作：sys_user:del」、
  `SysMessageSubscription` → 「订阅：用户新增修改 · 动作：sys_user:add」。
  关键字过滤与导出复用同一份文案（换名后能搜到中文），所以反查失败必须降级成 `订阅#ID` / `#ID`
  并 `LogSaveHelper.LogSaveError` 留 `[降级]` 行，不能让整张列表报错。
  反查父行/用户/角色一律用 `DbScope.AllScopes<T>()`（跨租户 + 含软删）：父行本身可能已被软删，用默认过滤器就查不到名字。
  **新增同类纯外键实体时在这里加分支**，不要往 `labelColumns` 里加 ID 列凑数。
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

## 三服务固定子路径（统一入口）与 AI 智能宠物（2026-11-22 起，改这两块先看这节）

### 一、打印 / 报表 / 定时任务一律带固定路径段

**规则：每个旁挂服务只占一个固定的路径段，页面地址 = 站点地址 + 固定段 + 服务内路由。**
独立端口、IIS 子应用、反向代理三种部署形态下**路径完全一致**，所以配一次地址到哪都能用：

| 服务 | 固定段 | 列表/首页 | 其它页面 |
| --- | --- | --- | --- |
| 打印服务 `BaseCore.PrintHost` | `/print` | `/print/list` | `/print/design` |
| 报表工作台 `BaseCore.ReportHost` | `/report` | `/report/`（SPA 内 `/report/reports`） | `/report/wizard`、`/report/design` |
| 定时任务 `BaseCore.JobHost` | `/job` | `/job/jobs` | — |

- 唯一来源：仓库根的 `shared/SideHostPaths.cs`（`namespace BaseCore.Shared`）。它不是独立工程，
  靠各 `.csproj` 的 `<Compile Include="..\shared\SideHostPaths.cs" Link="SideHostPaths.cs" />` 链接编译。
  **新增用到它的工程必须补这条 Link**（现在有：`BaseCore.Core`、`BaseCore.Admin`、`BaseCore.DBCore.Domain`、
  `BaseCore.Biz.Domain`、`BaseCore.Biz.Application`、三个宿主）。多个工程各编译一份会出现 CS0436
  「类型冲突」警告，**这是预期行为，不要为了消警告去删某个工程的 Link**。
- 宿主 `Program.cs` 只做三件事，顺序不能变：
  ①`var pathBase = SideHostPaths.ResolvePathBase(builder.Configuration, SideHostPaths.Print);`——配置里**没有**
  `PathBase` 键时取固定段，显式写 `""` 才表示根挂载；②宿主没给 PathBase 时把请求 `/` 302 到 `pathBase + "/"`；
  ③原来的「宿主没给 PathBase 且路径以前缀开头 → 补 PathBase」+「PathBase 有值且 Path 为空 → 302 补尾斜杠」。
  **别写无条件 `app.UsePathBase`**（见上一节 `app_custom_pathbase` 的教训）。
- `PrintHost` 的列表路由是 `@page "/list"`（原来 `/print`，会变成 `/print/print`）；`/print/print` 留了一条
  302 兼容路由给老书签。页面内链接用**相对地址**（`href="design"`、`href="list"`），靠 `App.razor` 的
  `<base href="{PathBase}/">` 解析，不要在页面里拼绝对路径。
- 地址配置分两类，**PublicUrl 只表示对外地址，绝不能当监听地址**：
  `*Host:Urls` 是 Kestrel 监听地址（只能是 `scheme://host:port`），`*Host:PublicUrl` 是浏览器看的地址
  （可含固定段，不写就由 `PublicBase` 补）。三个启动器的子进程参数走 `SideHostPaths.ListenUrls(...)`，
  取值顺序是 `section:Urls` → `PublicUrl` 的 origin。
- `SYS_APP` 的 `Url` 存的是**固定段基址**（如 `https://域名/print`），`HomePath` 存服务内路由（打印 `/list`、
  任务 `/jobs`、报表 `/`）。菜单的 `Path` 只写服务内路由（`/list`、`/design`、`/jobs`、`/reports`），
  承载页 `ExtApp.razor` 会用 `SYS_APP.Url + 菜单.Path + #Token=…` 拼完整地址。
  这三行是**配置派生的系统行**：`DBInit` 每次启动都会用 `BackfillSideHostApp` 按配置对齐 `Url + HomePath`
  （与 MinIO 那行「只插不更新、以页面为准」相反，别改混）。
- 后台 SSO 桥 `ResolveSsoFallbackBase` 也用 `PublicBase`；判断「应用地址是不是本站」用**配置原值**比较
  （`ResolveSsoConfiguredUrl` + `PathOf(...).Length == 0`）：地址带路径的本站地址（IIS 子应用）必须继续走
  `#Token=` 桥，不能当「内部前端」直接短路回后台首页。
- 报表 SPA（`BaseCore.ReportHost/wwwroot/app.js`）用 `APP_ROOT`（脚本自身地址）推 `APP_BASE`，view 判定一律
  先过 `currentRoute()` 剥掉 `APP_BASE`，跳转一律走 `pageUrl()`（会自动拼回 `APP_BASE`）。
  **新增页面/跳转别直接比较 `location.pathname`，也别手写 `location.origin + '/xxx'`**——那样一定丢固定段。
- `/api/**` 的绝对路径（`'/api/...'`）在报表 SPA 里是**刻意保留**的：独立端口时打到 ReportHost 的反向代理，
  IIS 子应用时打到站点根的 BaseCore，两边都通。别顺手改成相对路径。

### 二、AI 智能宠物（右下角机器人）

- 平台配置页（`/admin/plat/config`）的「AI 助手」卡写 `SYS_CONFIG` 平台行（`TenantId = "PLATFORM"`，
  键 `ai.enabled / ai.provider / ai.baseUrl / ai.model / ai.apiKey / ai.temperature`）；
  `SYS_CONFIG.Value` 只有 **100 字符**，保存前必须校验（地址与密钥都可能超长）。
- 存取收口在 `BaseCore.Biz.Domain/Service/AI/AiSettingsStore.cs`；调用上游收口在 `AiChatClient`
  （OpenAI 兼容 `POST {BaseUrl}/chat/completions`，`HttpClientName = "basecore-ai"`）；
  控制器是 `UiAiController`（`LoadSettings/SaveSettings/ClearApiKey/Test/Status/Ask`）。
- **每次对话都是新的**：服务端只发 `system + 本轮 user`，不保存历史、不缓存上下文（用户明确要求）。
- 模型只能输出 `{"reply": "...", "actions": [{"type": "navigate|fill|readTable|upload|tip", ...}]}`：
  服务端过滤一遍（navigate 必须 `/admin` 开头、无 `..`、最多 5 个），浏览器 `ai-pet.js` 再按白名单执行一次。
  **不要给宠物加「删除数据 / 执行 SQL / 改源码 / 调任意接口」的能力**。
- `upload` 只能「帮用户把选择框点开」，不能替用户选文件：`bcPet.beginUpload(field)` 先按字段标题找到页面上那个
  `input[type=file]`，用户点宠物输入框左边的 📎 自己挑文件后，`ai-pet.js` 用 `DataTransfer` 把 File 写进目标
  `input.files` 再派发 `input`/`change`（浏览器允许写 `.files`，但**不允许** `input.click()` 代选后赋值），
  真正上传仍由页面控件自己发起，AI 不读文件内容。找不到上传框时回一句提示，别硬塞。
- 前端由 `BaseCore.Admin/Components/Shared/AiPet.razor` + `wwwroot/ai-pet.js` + `MainLayout` 里的 `<AiPet />`
  组成；`ai-pet.js` 必须在 `App.razor` 里引入（在 `layout.js` 之后、`blazor.web.js` 之前）。
- 权限：`plat_config:ai`（平台配置卡的读写/测试/清空）；宠物对话 `UiAi.Status`/`UiAi.Ask` 在
  `JwtHandler.SelfServiceActions` 里免校验（否则普通租户用户用不了），改这块注意别人不会因此拿到平台写权限。
- **技能条（2026-11-22 起，没配密钥也要有用）**：面板顶部固定五个按钮
  `这一页能做什么 / 整理当前表格 / 查询近7天数据 / 去平台配置 / 怎么用我`（租户端没有「去平台配置」），前两个由 `bcPet.pageDigest()` / `bcPet.readTable()`
  在浏览器里直接读 DOM 完成（不发请求、不消耗令牌）：`pageDigest()` 会摘掉表头里的排序箭头 `⇅` 和
  筛选 `<select>` 的全部选项（否则列名会变成「全部待审核启用试用中…」），并跳过 `thead` 里的按钮。
  新增「本地技能」照这个套路加，别为了读页面去调后端接口。
  **「查询近7天数据」查的是当前页**：`RunSkillAsync` 先问 `bcPet.hasDateFilter()`，当前页有日期条件就走
  `BuildPagePlan("查询近7天数据")`（当前列表填近 7 天 + 点查询，不跳页）；当前页没有日期条件（首页/表单页）才退回
  `BuildPagePlan("查近7天操作日志")` 去操作日志页筛。**别再把它写死成「操作日志」**——用户要求的就是「当前这页近 7 天的数据」。
- **没配密钥时的两条兜底**：面板顶部显示 `.bc-pet-setup`（「去平台配置 · AI 助手」按钮）；用户直接发消息时
  `AiPet.SendAsync` 不再静默返回，而是回一段「怎么配密钥」的说明 + 一个 `navigate` 动作按钮。
  输入框与「发送」按钮**不再因为没密钥而 disabled**——否则用户会以为宠物坏了。
- **内置本地命令（2026-11-22 起，完全不经过大模型）**：`AiPet.razor` 里的 `LocalCommands` 是一张
  `(名称, 平台端路由, 租户端路由, 别名[])` 表，`SendAsync` 先做关键词匹配（**最长命中的别名优先**，
  「在线用户」不会被「用户」抢走），命中就直接 `Nav.NavigateTo` 并回一句「这就带你去…」。
  平台端认 `/admin/plat/**`、租户端认 `/admin/sys/**`（空串 = 这一端没有该页面，回一句说明）。
  加菜单命令只改这张表，不要在页面里另写跳转逻辑。
- **宠物只在接口失败时才隐藏**：`LoadStatusAsync` 不再因为 `ai.enabled=false` 把整块藏起来——平台关了 AI 也照样显示，
  面板里说明「平台已关闭 AI 对话」，本地命令/读页面/整理表格仍可用。用户明确要求「不配 Key 也要能用」。
- **两个必须记住的渲染/事件坑**：
  - 根节点写 `hidden="@(!_visible)"` 时，`OnAfterRenderAsync` 里改 `_visible` **不会自动重画**，DOM 会一直留 `hidden`
    （球位置摆好了但整块看不见）——改完字段要 `await InvokeAsync(StateHasChanged)`。
  - `pointerdown` 里**不能立刻 `setPointerCapture`**：一旦捕获，真实鼠标松手时 `click` 的目标会变成被捕获的
    `anchor` 本身，挂在里面的 `@onclick` 收不到（「点宠物没反应」）。要等拖动超过阈值再捕获；
    拖完松手浏览器还会补一个 `click`，用捕获阶段监听 + `suppressClick` 标志吞掉它。
- **不要再往 `SYS_CONFIG.Att1` / `Att2` 写说明文案**：`BaseModel` 里这两列是 **varchar(10)**，
  `AiSettingsStore` 早期把「已配置（界面只回显末 4 位）」塞进 `Att1`，保存直接
  `22001: value too long for type character varying(10)`（2026-11-22 用户报障）。说明文案放界面/`Name`，
  写库只写 `Value` / `Name`。
- **行操作按钮晚到时的列宽**：`grid.js` 的 `watchInlineModals` MutationObserver 回调里除了切 `.bc-cell-modal`，
  还要合帧调一次 `syncActionsWidth(table)`——租户页的 `TenantRenameActions/TenantIndustryActions/TenantStatusActions`
  都是异步问权限后才画按钮，父 `EntityCrud` 不会因此重渲染，不补测宽就会把「详情」后面的按钮裁成省略号。


#### 语音输入（离线，2026-11-22 起）

宠物的「说话」分两半，**都不联网**：识别在服务器上用本机 Vosk 中文模型做，朗读用浏览器
`speechSynthesis`（Windows 本地语音）。不要把录音发到云端，也不要引入云 ASR。

- **模型放部署机磁盘**：`vosk-model-small-cn-0.22`（约 42MB，`https://alphacephei.com/vosk/models/vosk-model-small-cn-0.22.zip`），
  解压后目录里必须有 `am` / `conf` / `graph` 三个子目录；本项目演示机放 `F:\AiModels\vosk-model-small-cn-0.22`。
  路径写进平台配置的「AI 助手 → 语音模型」（`SYS_CONFIG` 平台行 `ai.voiceModelPath`），开关是 `ai.voiceEnabled`。
  **模型目录不需要进 git、也不进 publish 目录**（几十 MB 二进制），换机器时单独拷。
- **后端**：`BaseCore.Biz.Domain/Service/AI/Voice/VoskSpeechEngine.cs`（`IsAvailable` / `Describe` / `Recognize`，
  `Model` 懒加载 + 进程内单例缓存，8192 字节分块 `AcceptWaveform`，`FinalResult` 取 `text`；
  `WavPcm.ToMono16Le` 去掉 RIFF 头，非 16k 采样由前端重采样）；
  `UiAiVoiceController`（`/api/UiAiVoice/Status`、`/Transcribe`），入参是 WAV 的 base64，
  上限 8MB（`MaxAudioBase64Length`，约 4 分钟）。两个动作登记在 `JwtHandler.SelfServiceActions`（与对话同口径）。
- **前端**：`ai-pet.js` 的 `startRecording`/`stopRecording(reason)`/`cancelRecording`（`getUserMedia` +
  `AudioContext({sampleRate:16000})` 直接按 16k 录，`ScriptProcessor` 收 Float32，接一个 **0 增益**的 gain 再到
  `destination`——不这么接浏览器不触发 `onaudioprocess`，直连 `destination` 又会把自己说的话外放；
  非 16k 时用**同步线性插值** `resampleLinear` 重采样，别再走 `OfflineAudioContext.startRendering()`：
  它的 Promise 在部分机器上永不 resolve，「点停止没反应」就是这么来的）与 `speak`/`stopSpeak`；
  `AiPet.razor` 里 🎤 只在 `/api/UiAiVoice/Status` 返回空 `Message` 时出现，录完自动识别并直接发送；
  🔊 是朗读开关（默认开），关掉会 `stopSpeak`。`http://` 非 localhost 页面浏览器不给麦克风权限，这时点了会回一句提示。
- **已知取舍**：Vosk small 模型中文准确率一般（安静环境短句可用），要更准就换
  `vosk-model-cn-0.22`（1.3GB）或 sherpa-onnx（SenseVoice/Paraformer，230MB~1GB，接入更重）。
  浏览器的 Web Speech API 识别走云端，**不满足离线要求**，只把它的 `speechSynthesis` 拿来朗读。
- **识别结果要归一化**（`VoskSpeechEngine.Normalize`）：Vosk 的中文结果按词用空格分开（「打开 租户 管理」），
  中文之间必须把空格去掉（英文/数字之间的空格保留），否则识别文本直接塞进输入框看起来像乱码。
- **听错一个字的兜底**（`AiPet.razor` 的 `SuggestLocalCommands`）：小模型会把「租户管理」听成「窗户管理」。
  这句来自语音（`_voicePending`）、且没命中本地命令时，按 `Levenshtein` 距离（去空白与「打开/去/带我去」等前缀后比较）
  找最近的两条 `LocalCommands`，距离 ≤2 就回一句「你是想打开「X」吗？」并给按钮；点按钮等于执行那条本地命令。
  只在语音短句（≤16 字）上做这个猜测，打字的长句仍然交给大模型。
- **下载模型别指望官网直连**：`alphacephei.com` 在本机实测 ~19KB/s（43MB 要半小时以上，`Invoke-WebRequest` 直接超时）；
  走 GitHub 镜像仓库 + `https://ghfast.top/` 代理能到 ~800KB/s（`https://ghfast.top/https://raw.githubusercontent.com/kercre123/vosk-models/main/vosk-model-small-cn-0.22.zip`）。
  多路 `curl -r` 分段并行在本机实测拿不到数据，别再试。
- **语音交互口径（2026-11-22 重做，改这块先看）**：桌面端最省事的是「点一下开始 → 说完自动结束」，
  再给一个能立刻收尾的 ⏹，不要指望用户卡着时机再点一次。`ai-pet.js` 的三个阈值是
  `SILENCE_MS = 1300`（说话后静音这么久算说完）、`MAX_RECORD_MS = 20000`（一直说的上限）、
  `EMPTY_TIMEOUT_MS = 8000`（一直没人说话就收掉麦克风），到点调 `notifyDotNet('OnRecorderAutoStop', 'silence'|'timeout')`
  回到 `AiPet.razor` 的 `[JSInvokable] OnRecorderAutoStop`，再走 `FinishRecordAsync(reason)`；
  用户点 ⏹ 走 `FinishRecordAsync("manual")`，Esc / 「取消」/ 关闭面板走 `CancelRecordAsync()`。
  `startRecording()`/`stopRecording(reason)` 都返回 **JSON 字符串**（`{ok,message}` / `{audio,ms,reason,message}`），
  C# 侧用 `ReadRecordResult` 解析——别改回 `bool`/裸 base64，错误提示就没地方放了。
- **录音状态要看得见**：`.bc-pet-listening` 状态条（波形 + 「正在听…说完会自动识别」+ 计时 `#bc-pet-timer` + 取消），
  波形高度由 JS 写的 CSS 变量 `--pet-level`（RMS 归一）驱动；不要再往对话流里塞「在听了」这类消息充数。
- **麦克风电平链路的两个必须**：`ScriptProcessor` 不接到 `destination` 浏览器就不触发 `onaudioprocess`，
  但直连会外放自己说话——接一个 `gain = 0` 的中间节点再到 `destination`；采样率尽量让
  `new AudioContext({ sampleRate: 16000 })` 原生给到（拿不到再退回默认率 + 同步线性插值）。

- **语音识别不依赖 AI Key（2026-11-22 用户明确问过）**：`/api/UiAiVoice/Status|Transcribe` 只看 `ai.voiceEnabled`
  与模型目录（`VoskSpeechEngine.IsAvailable`），从不读 `ai.apiKey`；没配 Key 时麦克风照旧可用，听出来的短句还会先命中
  本地命令表直接跳转，只有「对话 / 读页面给建议」才需要 Key。所以**不要用 `_status.Ready` 去禁用麦克风**：
  `AiPet.razor` 的 `_voiceOk` 只由 `/api/UiAiVoice/Status` 决定。
- **语音自动提交可撤回（「改一下」）**：`FinishRecordAsync` 在 `SendAsync()` 之前写 `_pendingExchange = ++_exchangeSeq`；
  `SendAsync` 里 `exchange = fromVoice ? _pendingExchange : 0`，把这一轮的「问」和「答」都标上 `ChatItem.Exchange`，
  并把 `_voiceExchange` 指向它 → 气泡下面出现 `.bc-pet-retract`「改一下」→ `RetractAsync(item)` 把原文放回输入框、
  `_messages.RemoveAll(m => m.Exchange == item.Exchange)`（问答一起撤）、`_voiceExchange = 0`、`bcPet.focus` 把光标放回末尾。
  手打的消息 `Exchange = 0` 不给按钮；命中本地命令那条也不标（已经跳走了，撤了没意义）。手打新消息时 `SendAsync`
  会把 `_voiceExchange` 清 0，避免旧轮次还挂着撤回入口。
- **🔊 是「朗读答复」**：只在 `_speakEnabled` 打开时 `SpeakAsync(result.Data.Reply)` 用浏览器 `speechSynthesis`
  （`lang='zh-CN'`、优先中文本地语音、rate 1.05）把 AI 回复念一遍——走系统已装语音，不联网、不花 token；关掉时
  `bcPet.stopSpeak()` 立刻停。只念 AI 回复，不念「听成：「…」」和本地命令提示，别加进去（会把面板变成话痨）。
#### 接口日志与电路自愈（2026-11-22 起，改宠物/语音先看）

- **管理端的 AI/语音调用不进「接口访问日志」**：`BaseCore.Core/Filter/InterfaceLog/ApiAccessLogFilter.cs` 只认
  `api_token` 那个 claim（对外 API 令牌），后台 JWT 调用直接 `await next()` 什么都不记。所以宠物自己记一份操作日志：
  `BaseCore.Biz/BaseCore.Biz.Domain/Service/AI/AiInvocationLogger.cs` 的 `WriteAsync(controller, action, actionName, success, summary, errorMessage, durationMs)`
  直接往 `SYS_OPERATION_LOG` 写一行（`Module`/`BizModule` = **`AI 助手`**，`Controller`/`Action` = `UiAi.Ask` / `UiAi.Test` / `UiAiVoice.Transcribe`，
  `RequestSummary` 放「问：…」「识别：…」「录音 N 字节」，`ErrorMessage` 截 500，成功 `StatusCode=200`、失败 `400`），
  返回的日志 Id 回填给前端（`UiAiChatOut.LogId` / `UiVoiceOut.LogId`），`AiPet.razor` 在气泡下面显示「接口日志 #…」
  （`ChatItem.Note` + `LogNote(logId)`，`app.css` 的 `.bc-pet-note`），用户到「操作日志」按消息 ID 查就行。
  **写日志本身失败只能打 `[AiLog] …` 警告并返回 0**，绝不能让日志把对话带崩。
- 这三个动作在 `JwtHandler.SelfServiceActions` 里免权限码校验，但日志照样记——claims 从 `App.HttpContext` 取，不需要额外授权。
- **`JSDisconnectedException` 不继承 `JSException`**（2026-11-22「用完一次语音再点麦克风全没反应」的根因）：
  `DisposeAsync` 里 `JS.InvokeVoidAsync("bcPet.destroy")` 在电路已断开时抛的是它，只 `catch (JSException)` 接不住 →
  Renderer 记一条 `Unhandled exception in circuit …` 并**把电路按错误关掉** → 之后所有按钮都点不动（浏览器控制台是
  `Connection disconnected with error 'Server returned an error on close…'`）。现在全文统一用
  `private static bool IsJsGone(Exception ex) => ex is JSDisconnectedException or JSException or InvalidOperationException or ObjectDisposedException;`，
  一律 `catch (Exception ex) when (IsJsGone(ex))`。**`[JSInvokable]` 回调（如 `OnRecorderAutoStop`）也要包 try/catch**——
  从 JS 主动回调进来的异常逃出去，同样会崩掉整个电路。
- **录音状态由 JS 先画，别只靠 Blazor 渲染**：`.bc-pet-listening` 常驻 DOM，显隐靠 `#bc-ai-pet` 上的 `is-recording`
  （`app.css`：`.bc-pet-listening{display:none}` + `.bc-pet.is-recording .bc-pet-listening{display:flex}`），
  `ai-pet.js` 的 `setRecordingUi(on)` 只加/去这个 class。电路刚断/正在重连时 Blazor 渲染根本不会执行，
  只写 `@if (_recording)` 用户点了就是「毫无反应」。
- **JS 不许改 Blazor 渲染出来的文字节点**（2026-11-22「用一次语音之后点什么都没反应」真正踩到的坑）：
  Blazor 的 DOM 补丁是照它自己的渲染树算位置的，外部把麦克风按钮里的 🎤 换成 ⏹、往 `#bc-pet-timer` 里写计时，
  下一次补丁就会抛 `SyntaxError: Failed to execute 'appendChild' on 'Node': Invalid or unexpected token`
  （栈在 `blazor.web.js` 的 `insertMarkup`），异常把电路带断、浏览器报
  `Connection disconnected with error 'Server returned an error on close…'`，之后点任何东西都没反应。
  正确写法（现在就是）：**按钮里两个图标都渲染出来**（`<span class="bc-pet-mic-idle">🎤</span>` +
   `<span class="bc-pet-mic-busy">⏹</span>`，谁显示交给 `.bc-pet.is-recording` 的 CSS）；
   **计时器不要再往页面写**（原来的 `#bc-pet-timer` 已经整段删掉，录音时长只留在 `stopRecording` 的返回值里）；
   JS 只动根节点 class、`--pet-level` 变量、`scrollTop` 这类**不在渲染树里的东西**。新增「JS 直接改界面」的交互照此办理。
- **电路单条消息上限 32 KB：JS 交互返回值也别想绕过**（2026-11-22「录完点停止没反应、再点也没反应」的真正根因）：
  Blazor Server 的组件集线器是 SignalR `ComponentHub`，`HubOptions.MaximumReceiveMessageSize` 默认 **32 KB**，
  它对 **JS→.NET 的返回值**同样生效。`bcPet.stopRecording` 原来把整段 WAV 的 base64 当返回值交回 C#，
  说几秒钟的话就是几十万字符（`MAX_RECORD_MS=20000` → 原始音频约 640 KB、base64 约 870 KB），超限后集线器
  **直接关连接**，浏览器控制台只有一句 `Error: Connection disconnected with error 'Error: Server returned an error on close: Connection closed with an error.'`，
  服务端日志一条原因都没有（Serilog 不吃标准 `Logging.LogLevel`，开 `Debug` 也看不到）。
  修法在 `BaseCore.Admin/Extensions/BaseCoreAdminExtensions.cs`：
  `Services.Configure<Microsoft.AspNetCore.SignalR.HubOptions>(o => o.MaximumReceiveMessageSize = 4 * 1024 * 1024);`（紧跟 `AddInteractiveServerComponents()`）。
  **以后再往 JS 交互里塞大对象（文件、图片、长 base64、大 JSON）先算一遍字节数**：超过这个上限就会以「电路莫名其妙断开」的形式出现，
  而且症状永远长得像 UI bug。诊断口径：控制台 `Server returned an error on close` + 服务端零日志 + 只在某个交互之后必现 = 先怀疑消息体大小。
- **`<HeadContent>` 里不许放 `<script>`**（2026-11-22 修）：交互式渲染时 head 片段是走 `insertMarkup` 塞进 DOM 的，
  里面带脚本会抛 `Uncaught SyntaxError: Failed to execute 'appendChild' on 'Node': Invalid or unexpected token`，
  同样会把电路带断。首帧主题这类事一律改成「服务端渲染 `data-*` 属性 + 静态脚本读属性」
  （`MainLayout.razor` 的 `data-bc-theme="@(UserSetting is null ? null : ThemeMode)"`、`LoginLayout.razor` 的 `data-bc-theme="light"`，
  由 `BaseCore.Admin/wwwroot/layout.js` 顶部的 `applyThemeFromDom()` 读出来调 `window.bcTheme.apply(mode)`，脚本缺失/异常都 try/catch 吞掉）。
  现在全仓 `*.razor` 里**一个内联 `<script>` 都没有**，别再往页面标记里加。