using BaseCore.ReportHost;
using BaseCore.ReportHost.Web;
using Microsoft.Extensions.Configuration;

// 报表服务宿主：静态工作台（wwwroot）+ /api/* 反向代理到 BaseCore。
// 与 PrintHost / JobHost 相同：配置文件名不能叫 appsettings.json（发布到子目录时与宿主撞 NETSDK1152）。

var contentRoot = AppContext.BaseDirectory;
var builder = WebApplication.CreateBuilder(new WebApplicationOptions
{
    Args = args,
    ContentRootPath = contentRoot,
    WebRootPath = Path.Combine(contentRoot, "wwwroot")
});

// 配置源顺序即优先级：默认源 → reporthost.appsettings*.json → 环境变量 → 命令行（最后加，避免被 json 盖回）。
builder.Configuration
    .AddJsonFile("reporthost.appsettings.json", optional: true, reloadOnChange: false)
    .AddJsonFile($"reporthost.appsettings.{builder.Environment.EnvironmentName}.json", optional: true, reloadOnChange: false)
    .AddEnvironmentVariables();

if (args.Length > 0)
{
    builder.Configuration.AddCommandLine(args);
}

var options = builder.Configuration.GetSection(ReportHostOptions.SectionName).Get<ReportHostOptions>()
              ?? new ReportHostOptions();

if (!options.Enabled)
{
    Console.WriteLine("报表服务未启用（ReportHost:Enabled=false）。");
    Console.WriteLine("随宿主运行请设置 ReportHost:Launch=true；独立运行请用 --ReportHost:Enabled=true 启动。");
    Console.WriteLine("页面地址形如：http://127.0.0.1:5499/");
    return;
}

builder.WebHost.UseUrls(options.SplitUrls());

builder.Services.AddSingleton(options);
builder.Services.AddHttpClient(ReportHostApiProxy.ClientName, client =>
{
    client.Timeout = TimeSpan.FromSeconds(Math.Clamp(options.TimeoutSeconds, 5, 600));
});

// 报表数据量可能很大（导出 Excel/PDF 是全量），不要用默认的 30MB Kestrel 限制卡住导出。
builder.WebHost.ConfigureKestrel(server =>
{
    server.Limits.MaxRequestBodySize = 64L * 1024 * 1024;
    server.Limits.MaxResponseBufferSize = 64L * 1024 * 1024;
});

var app = builder.Build();

// 静态工作台：index.html / app.js / designer.js / reporthost.css 都在 wwwroot。
app.UseDefaultFiles();
app.UseStaticFiles(new StaticFileOptions
{
    OnPrepareResponse = context =>
    {
        // 与打印服务一致：脚本与样式不缓存，改完刷新就生效（页面本身也不长缓存）。
        if (context.File.Name.EndsWith(".js", StringComparison.OrdinalIgnoreCase)
            || context.File.Name.EndsWith(".css", StringComparison.OrdinalIgnoreCase))
        {
            context.Context.Response.Headers.CacheControl = "no-cache, no-store, must-revalidate";
        }
    }
});

app.MapGet("/health", () => Results.Ok(new { status = "ok", service = "report" }));

// 大屏页 /screen（含 /screen/）：静态默认文件（UseDefaultFiles）只对站点根目录生效，
// 子目录的默认文档不会被改写，请求会落到下面的 SPA 兜底 → 打开的是工作台首页，所以这里显式转到 screen/index.html。
// 只注册一条 "/screen"：路由对尾斜杠不敏感，它同时匹配 /screen 与 /screen/；
// 若再写一条 "/screen/" 会因两条模板同时命中而报 AmbiguousMatchException；
// 也**不能**写成 "/screen/{**rest}"——一旦匹配到端点，静态文件中间件就会跳过，/screen/index.html 与 screen.js 都会被这条路由吃掉。
app.MapGet("/screen", (HttpContext context) => Results.Redirect("/screen/index.html" + context.Request.QueryString));

// 分享链接：固定地址 /s/{token}（报表管理 / 工作台的「分享」生成），匿名可看。
// 令牌不落在服务端日志里也更短——它本身就是可撤销的凭据，所以放在路径而不是查询串；
// 转到 /screen/index.html?share={token}，由 screen.js 换成 POST /api/ReportShare/Run 取数（不带 Authorization）。
app.MapGet("/s/{token}", (string token) =>
    Results.Redirect("/screen/index.html?share=" + Uri.EscapeDataString(token)));


// 前端要知道 BaseCore 站点地址才能拼「运行」链接（跨端口/跨机器时不能靠猜）：
// 这里只下发后端已配置的地址，不含任何密钥；路由比 /api/{**path} 更具体，不会被代理吃掉。
app.MapGet("/api/host-info", (ReportHostOptions host) => Results.Ok(new
{
    service = "report",
    baseCoreBaseUrl = host.BaseCoreBaseUrl,
    allowedApiPrefixes = host.EffectiveApiPrefixes()
}));

// /api/** 一律转发：鉴权、权限码、租户隔离都在 BaseCore，本服务只做白名单转发 + Authorization 透传。
app.MapMethods("/api/{**path}", ReportHostApiProxy.Methods, ReportHostApiProxy.HandleAsync);

// /design 这类前端路由落到同一个 SPA（index.html 自己按 pathname 判断进设计器）。
app.MapFallbackToFile("index.html");

app.Logger.LogInformation(
    "[ReportHost] 报表服务已启动：{Urls}（BaseCore：{BaseCore}）",
    string.Join(";", options.SplitUrls()),
    options.BaseCoreBaseUrl);

app.Run();
