## Core 核心扩展 ##

动作方法名
以 Post/Add/Create/Insert/Submit/Change 开头，则添加 [HttpPost] 特性。
以 GetAll/GetList/Get/Find/Fetch/Query 开头，则添加 [HttpGet] 特性。
以 Put/Update 开头，则添加 [HttpPut] 特性。
以 Delete/Remove/Clear 开头，则添加 [HttpDelete] 特性。
以 Patch 开头，则添加 [HttpPatch] 特性
支持自定义配置
如果不在上面约定中，则默认添加 [HttpPost] 特性。支持自定义配置

## 包内容 ##

`lib/net10.0` 下是全部模块程序集（BaseCore.Base/Biz/Core/DBCore/Dependencies/File/Messaging/Redis，
以及 `BaseCore.JobHost.dll`）；宿主 `BaseCore.dll` 刻意不进包，所以本包只能被「宿主工程」引用。

三个可独立部署的服务随包分发在 `content\Job|Print|Report`，并附 `build\BaseCore.targets`：
引用本包后，`dotnet build` / `dotnet publish` 会自动把它们复制到输出目录的 `Job\`、`Print\`、`Report\`
（与外层 `BaseCore` 宿主自己 publish 出来的目录形态一致，启动器按 `<程序目录>\Job\BaseCore.JobHost.exe`
这种相对路径找可执行文件）。只需要框架、不需要这三个服务时：

```xml
<PropertyGroup>
  <BaseCoreCopySideHosts>false</BaseCoreCopySideHosts>
</PropertyGroup>
```

或命令行 `dotnet build -p:BaseCoreCopySideHosts=false`。

## 使三个独立服务随宿主启动 ##

前提：**必须引用 BaseCore.Admin**（后台界面 `_content/BaseCore.Admin/**` 的静态资源在那里），
否则三个服务的页面能打开、样式与脚本 404。

```csharp
using BaseCore.Core.Ex;
using BaseCore.JobHost;
using BaseCore.PrintHost;
using BaseCore.ReportHost;

var builder = WebApplication.CreateBuilder(args);
builder.AddCustomInit();                 // 必须先于下面的注册

// 定时任务：Launch=拉起独立进程（带 /jobs 运维界面），AutoStart=进程内调度（不额外监听端口），二选一
if (builder.Configuration.GetValue<bool>("JobHost:Launch"))
{
    builder.Services.AddBaseCoreJobHostLauncher(builder.Configuration);
}
else if (builder.Configuration.GetValue<bool>("JobHost:AutoStart"))
{
    builder.Services.AddBaseCoreJobHost(builder.Configuration);
}

if (builder.Configuration.GetValue<bool>("PrintHost:Launch"))
{
    builder.Services.AddBaseCorePrintHostLauncher(builder.Configuration);
}

if (builder.Configuration.GetValue<bool>("ReportHost:Launch"))
{
    builder.Services.AddBaseCoreReportHostLauncher(builder.Configuration);
}

var app = builder.Build();
app.AddCustomInit();
app.Run();
```

`appsettings.json`：

```jsonc
{
  "JobHost": {
    "Launch": true,
    "LaunchFolder": "Job",
    "PublicUrl": "http://127.0.0.1:5299",   // 子进程监听地址，也写进 iframe 的应用地址
    "ApiBaseUrl": "http://localhost:5301",  // 定时任务里「相对 URL」按这个拼
    "BaseCoreBaseUrl": "http://localhost:5301", // 调度服务登录页代理回宿主的地址
    "ConnectionString": "Server=localhost;Database=YourDb;User Id=…;Password=…;",
    "DbType": "PostgreSQL",
    "JwtFile": "..\\jwt.json"               // 见下：验签配置必须与本宿主一致
  },
  "PrintHost": {
    "Launch": true,
    "PublicUrl": "http://127.0.0.1:5399",
    "BaseCoreBaseUrl": "http://localhost:5301",
    "JwtFile": "..\\jwt.json"
  },
  "ReportHost": {
    "Launch": true,
    "PublicUrl": "http://127.0.0.1:5499",
    "BaseCoreBaseUrl": "http://localhost:5301"
  }
}
```

要点：

- **`JwtFile` 必须指向宿主自己的 `jwt.json`**。包内附带的是 BaseCore 仓库那份（RS256 公钥），
  消费方通常用自己的对称密钥或自己的密钥对；不跟着改，三个服务页面会用「访问令牌无效（签名或格式不正确）」
  拒绝宿主签发的令牌。相对路径按子进程的程序目录解析，`..\jwt.json` 就是宿主的 `jwt.json`。
- `JobHost:ConnectionString` 留空时回退宿主的 `ConnectionStrings:Default`；路径地址只认
  `PublicUrl`（子进程用 `--Urls=` 覆盖包内默认的 5299/5399/5499）。
- 三个子进程由启动器托管：宿主退出时 `Kill(entireProcessTree: true)` 一并结束；
  输出重定向到 `<程序目录>\Job|Print|Report\host.out.log` / `host.err.log`。
- `ReportHost` 只做反向代理 + 静态界面，`/api/*` 走白名单（默认 `/api/SysReport`、`/api/SysReportShare`、
  `/api/ReportShare`、`/api/SysDbConnection`、`/api/UiDict`、`/api/UiProfile`、`/api/auth/logout`），
  其余接口直接 404。

## 同一台服务器上跑多个应用时的 Redis 隔离 ##

同一个 Redis 上如果有多个引用本包的应用，**必须**给每个应用配置不同的 `AppCode`：

```jsonc
{
  "AppCode": "PMCase"   // 也可写 "BaseCore": { "AppCode": "PMCase" }
}
```

配置后会话（`LoginCache:`）、设备索引（`UiDevice:`/`UiSession:`）、菜单与权限缓存、流水号（`number:seq:`）、
分布式锁、防重提交、渠道令牌、限流计数、站内 Socket 频道统一带上 `PMCase:` 前缀。

不配的后果（真实会发生的症状）：两个应用用同一个租户同一个账号登录时互相顶号（后登录的把先登录的踢下线）、
两个应用抢同一个流水号号段、一个应用的重试提交挡住另一个应用、限流配额被另一个应用吃掉。
排查时看启动日志那一行 `[BaseCore] Redis 应用命名空间：…`。

- 前缀只用字母数字与 `-_`，最长 32；**改动等于换一套键**：旧键不再可见，用户需要重新登录一次。
- 留空 = 与旧版行为一致（不隔离），适合单应用独占 Redis 的部署。
- 该隔离只作用于应用自带的服务（三个独立宿主直接读库、不读写 Redis，不受影响）。
