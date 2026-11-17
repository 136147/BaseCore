using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Hosting.StaticWebAssets;
using System.Security.Claims;
using BaseCore.Admin.Extensions;
using BaseCore.Files.Application.Extensions;
using BaseCore.JobHost;
using BaseCore.Messaging;
using BaseCore.PrintHost;
using BaseCore.ReportHost;

var builder = WebApplication.CreateBuilder(args);

// Add service defaults & Aspire client integrations.
builder.AddServiceDefaults();

// Add services to the container.
builder.Services.AddProblemDetails();

// Learn more about configuring OpenAPI at https://aka.ms/aspnet/openapi
builder.Services.AddOpenApi();

builder.AddCustomInit();

// MinIO 随站点启动：读取站点根目录的 minio.json（不存在或 Enabled=false 时跳过），
// 站点启动时拉起 minio.exe，站点停止时一并结束（StopWithSite=true 时）。
// 说明：本项目走 WebApplicationBuilder + Furion 的 builder.Inject()（IWebHostBuilder 重载），
// 那条路径不会自动登记 IHostedService，所以由模块扩展方法显式 AddHostedService。
builder.Services.AddFileStorageModule();

// 后台界面（可选包 BaseCore.Admin）：BootstrapBlazor + Cookie 认证 + 会话桥。
// 不接入时删掉这一行与下面的 MapBaseCoreAdmin() 即可，框架 API 不受影响。
builder.Services.AddBaseCoreAdmin();

// 消息模块（可选包 BaseCore.Messaging）：事务性发件箱（SYS_OUTBOX）+ 消费幂等屏障（SYS_MQ_INBOX）+ Maomi.MQ(RabbitMQ)。
// 配置节 Messaging:Enabled=false（默认）时什么都不注册，没装 RabbitMQ 的环境照样能启动。
builder.AddBaseCoreMessaging();

// 定时任务调度（可选）：两种随宿主启动的方式，二选一（默认都关）。
//   JobHost:AutoStart=true → 把 Quartz 调度服务挂在宿主进程内跑（不监听端口，最省资源）；
//   JobHost:Launch=true    → 拉起程序目录下 Job\BaseCore.JobHost.exe（带独立界面，单机部署最省心）。
if (builder.Configuration.GetValue<bool>($"{BaseCore.JobHost.JobHostOptions.SectionName}:AutoStart"))
{
    builder.Services.AddBaseCoreJobHost(builder.Configuration);
    Console.WriteLine("[BaseCore] 定时任务调度已在进程内启用（JobHost:AutoStart=true）。");
}

if (builder.Configuration.GetValue<bool>($"{BaseCore.JobHost.JobHostOptions.SectionName}:Launch"))
{
    builder.Services.AddBaseCoreJobHostLauncher(builder.Configuration);
    Console.WriteLine("[BaseCore] 随宿主启动独立调度服务（JobHost:Launch=true，目录 Job\\）。");
}

// 打印服务（可选）：与定时任务无关，可同时开启。
//   PrintHost:Launch=true     → 拉起程序目录下 Print\BaseCore.PrintHost.exe（独立网页打印界面，单机部署推荐）
//   PrintHost:AutoStart=true  → 与 Launch 同义（打印宿主是独立进程，没有进程内模式，这里只是让配置更宽容）
if (builder.Configuration.GetValue<bool>($"{BaseCore.PrintHost.PrintHostOptions.SectionName}:Launch") ||
    builder.Configuration.GetValue<bool>($"{BaseCore.PrintHost.PrintHostOptions.SectionName}:AutoStart"))
{
    builder.Services.AddBaseCorePrintHostLauncher(builder.Configuration);
    Console.WriteLine("[BaseCore] 打印服务已随宿主启动（PrintHost:Launch=true，目录 Print\\）。");
}

// 报表服务（可选）：报表设计/数据源/列表独立成 BaseCore.ReportHost（静态工作台 + /api 反向代理到本宿主）。
//   ReportHost:Launch=true → 拉起程序目录下 Report\BaseCore.ReportHost.exe（PublicUrl 默认 http://127.0.0.1:5499）
if (builder.Configuration.GetValue<bool>($"{BaseCore.ReportHost.ReportHostOptions.SectionName}:Launch") ||
    builder.Configuration.GetValue<bool>($"{BaseCore.ReportHost.ReportHostOptions.SectionName}:AutoStart"))
{
    builder.Services.AddBaseCoreReportHostLauncher(builder.Configuration);
    Console.WriteLine("[BaseCore] 报表服务已随宿主启动（ReportHost:Launch=true，目录 Report\\）。");
}

var app = builder.Build().UseDefaultServiceProvider();  // Furion 4.9.4.9+ 支持

// 静态 Web 资源：直接运行 `dotnet build` 的产物（未 publish、且 ASPNETCORE_ENVIRONMENT 不是 Development）时，
// 框架不会自动加载静态 Web 资源清单。此时 `_content/**`（Razor 类库的 css/js）与 `_framework/**`
// （blazor.web.js）会返回「200 + 空响应且没有 Content-Type」：浏览器拿不到样式，界面是一堆裸 HTML；
// 也拿不到 Blazor 运行时，所有 @onclick 按钮点了都没反应。表现为「前端界面没样式」。
// 清单就放在程序目录时这里显式启用一次；publish 输出（wwwroot 已合并）没有清单，行为不变。
var staticWebAssetsManifest = Path.Combine(AppContext.BaseDirectory, "BaseCore.staticwebassets.runtime.json");
if (!app.Environment.IsDevelopment() && File.Exists(staticWebAssetsManifest))
{
    StaticWebAssetsLoader.UseStaticWebAssets(app.Environment, app.Configuration);
}

// Configure the HTTP request pipeline.
//app.UseExceptionHandler();

if (app.Environment.IsDevelopment())
{
    app.MapOpenApi();
}

app.AddCustomInit();

// 挂载后台界面：/admin/**（登录页、18 个管理页面、登录/登出端点）
app.MapBaseCoreAdmin();

app.MapGet("/", () => Results.Redirect("/admin"));

// 接口文档页的地址由 Furion 的 SpecificationDocumentSettings:RoutePrefix 决定（默认 "api"，
// 见 appsettings 的 SpecificationDocumentSettings 段），所以真实入口是 /api/index.html。
// 大家习惯敲的是 /swagger/index.html，这里补个别名，免得以为文档没开（json 端点本来就在
// /swagger/{分组}/swagger.json，不受影响）。
app.MapGet("/swagger", () => Results.Redirect("/api/index.html"));
app.MapGet("/swagger/index.html", () => Results.Redirect("/api/index.html"));

app.MapDefaultEndpoints();

app.Run();
