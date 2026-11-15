using BaseCore.PrintHost;
using BaseCore.PrintHost.Web;
using Microsoft.AspNetCore.Hosting.StaticWebAssets;

// 独立运行的 PrintHost：一个「薄 UI 宿主」——页面与交互在这里，模板/任务/文件数据都在 BaseCore。
// 配置固定读 printhost.appsettings.json（不能叫 appsettings.json：会和 BaseCore 的发布目录撞名）。
var builder = WebApplication.CreateBuilder(new WebApplicationOptions
{
    Args = args,
    ContentRootPath = AppContext.BaseDirectory
});

builder.Configuration
    .AddJsonFile("printhost.appsettings.json", optional: true, reloadOnChange: false)
    .AddJsonFile($"printhost.appsettings.{builder.Environment.EnvironmentName}.json", optional: true, reloadOnChange: false);

// 命令行参数必须最后加：由 BaseCore 拉起时（PrintHost:Launch=true）是用参数覆盖配置的
// （--PrintHost:Enabled=true、--PrintHost:BaseCoreBaseUrl=…），先加会被上面的 json 文件盖回去。
if (args.Length > 0)
{
    builder.Configuration.AddCommandLine(args);
}

var options = builder.Configuration.GetSection(PrintHostOptions.SectionName).Get<PrintHostOptions>()
              ?? new PrintHostOptions();

if (!options.Enabled)
{
    Console.WriteLine("BaseCore.PrintHost 未启用：PrintHost:Enabled=false，进程直接退出。");
    Console.WriteLine("如需独立运行，请在 printhost.appsettings.json 里设置 PrintHost:Enabled=true（或用环境变量 PrintHost__Enabled=true）。");
    Console.WriteLine("如需随 BaseCore 一起启动，请让 BaseCore 的 PrintHost:Launch=true。");
    return;
}

var urls = options.SplitUrls();
if (urls.Length > 0)
{
    builder.WebHost.UseUrls(urls);
}

// 内核：配置 + 访问 BaseCore 的 HttpClient + 代理
builder.Services.AddBaseCorePrintHost(builder.Configuration);

// Web 侧：加密 Cookie、令牌校验、Blazor 组件服务（/print、/design 两页由 Razor 组件渲染）
builder.Services.AddPrintHostWeb(builder.Configuration);

builder.Services.AddAntiforgery();

var app = builder.Build();

// 直接跑 bin 目录（非 Development）时框架不会自动加载静态 Web 资源清单：`_content/**` 会返回「200 + 空响应」。
// 清单在程序目录时显式启用一次；publish 输出（wwwroot 已合并）没有清单，行为不变。
var staticWebAssetsManifest = Path.Combine(AppContext.BaseDirectory, "BaseCore.PrintHost.staticwebassets.runtime.json");
if (!app.Environment.IsDevelopment() && File.Exists(staticWebAssetsManifest))
{
    StaticWebAssetsLoader.UseStaticWebAssets(app.Environment, app.Configuration);
}

// 令牌来源：/print?token=  →  Authorization: Bearer  →  加密 Cookie
app.UseMiddleware<PrintHostAuthMiddleware>();

// wwwroot 下的 print.css / rtpf-render.js / designer.js 等。
// 前端资源是「覆盖同名文件」式更新的，而默认响应只有 ETag/Last-Modified、没有 Cache-Control，浏览器会按启发式
// 缓存直接吃旧副本——现象就是「代码明明改了，页面还是老行为」（改 rtpf-render.js 后预览里的 {{参数名}} 仍不替换
// 就被误判过一次，最后发现是浏览器缓存）。这几个文件都很小，统一要求每次带校验回源（命中就 304，代价可忽略）。
app.UseStaticFiles(new StaticFileOptions
{
    OnPrepareResponse = ctx =>
    {
        var name = ctx.File.Name;
        if (name.EndsWith(".js", StringComparison.OrdinalIgnoreCase)
            || name.EndsWith(".css", StringComparison.OrdinalIgnoreCase))
        {
            ctx.Context.Response.Headers.CacheControl = "no-cache";
        }
    }
});

app.UseAuthentication();
app.UseAuthorization();

app.UseAntiforgery();

// 路由注册顺序（先具体、后组件，两条不重叠）：
// 1) 页面与 API：/（登录页）、/login、/health 与所有 /api/**
app.MapPrintHostEndpoints();

// 2) Blazor 组件页：/print（Components/Pages/Print.razor）与 /design（Components/Pages/Design.razor）。
//    本宿主只有这一套 Razor 组件应用——后台管理面（BaseCore.Admin 的 /admin/**）已整体移除，
//    所以 /_blazor/* 只注册一次，不会再有 AmbiguousMatchException。
app.MapRazorComponents<BaseCore.PrintHost.Components.App>()
    .AddInteractiveServerRenderMode();

var logger = app.Services.GetRequiredService<ILoggerFactory>().CreateLogger("BaseCore.PrintHost");
logger.LogInformation(
    "BaseCore.PrintHost 已启动，监听：{Urls}；BaseCore 站点：{BaseCoreBaseUrl}；待打印轮询间隔：{PollSeconds}s",
    urls.Length == 0 ? "(由环境决定)" : string.Join(", ", urls),
    options.BaseCoreBaseUrl,
    options.PollSeconds);

await app.RunAsync();
