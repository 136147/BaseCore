using BaseCore.JobHost;
using BaseCore.JobHost.Web;
using BaseCore.Shared;

// 独立运行的 JobHost：同一个进程里既有「Quartz 调度」，也有「登录 + 任务管理页面 + JSON API」。
// 配置固定读 jobhost.appsettings.json（不能叫 appsettings.json：会和 BaseCore 的发布目录撞名）。
var builder = WebApplication.CreateBuilder(new WebApplicationOptions
{
    Args = args,
    ContentRootPath = AppContext.BaseDirectory
});

builder.Configuration
    .AddJsonFile("jobhost.appsettings.json", optional: true, reloadOnChange: false)
    .AddJsonFile($"jobhost.appsettings.{builder.Environment.EnvironmentName}.json", optional: true, reloadOnChange: false);

// 命令行参数必须最后加：由 BaseCore 拉起时（JobHost:Launch=true）是用参数覆盖配置的
// （--JobHost:Enabled=true、--JobHost:ConnectionString=…），先加会被上面的 json 文件盖回去。
if (args.Length > 0)
{
    builder.Configuration.AddCommandLine(args);
}

var options = builder.Configuration.GetSection(JobHostOptions.SectionName).Get<JobHostOptions>()
              ?? new JobHostOptions();

if (!options.Enabled)
{
    Console.WriteLine("BaseCore.JobHost 未启用：JobHost:Enabled=false，进程直接退出。");
    Console.WriteLine("如需独立运行，请在 jobhost.appsettings.json 里设置 JobHost:Enabled=true（或用环境变量 JobHost__Enabled=true）。");
    Console.WriteLine("如需由 BaseCore 进程内托管调度器，请让 BaseCore 的 JobHost:AutoStart=true。");
    return;
}

var urls = options.SplitUrls();
if (urls.Length > 0)
{
    builder.WebHost.UseUrls(urls);
}

// 调度器 + 数据访问（与 BaseCore 进程内复用的是同一套注册，不含任何 HTTP 端点）
builder.Services.AddBaseCoreJobHost(builder.Configuration);

// 独立运行才需要：加密 Cookie、令牌校验、登录代理
builder.Services.AddJobHostWeb(builder.Configuration);

var app = builder.Build();


// 挂在 IIS 站点的子应用下（如 http://host:8888/job）时，请求路径会带着 /job 前缀进来，必须用 PathBase 抹掉，
// 否则 /job/health 之类全部 404。IIS 的 ASP.NET Core 模块不会自动下发 PathBase（别再指望 PATH_BASE 环境变量），
// 所以在配置里显式写死一段：`"PathBase": "/job"`；直接跑根站点时留空，行为与以前完全一致。
// 注意：IIS 的 in-process 宿主自己就会把子应用路径写成 PathBase（请求 /job/health 进来时 PathBase=/job、Path=/health），
// 所以这里只在「宿主没给 PathBase」时才按配置补一次；无条件 UsePathBase 会把「路径正好等于前缀」的地址（/job/job）
// 再去掉一层，PathBase 变成 /job/job、页面里的相对地址全落到错的地方。
// 统一入口（2026-11-22 起）：定时服务的固定路径段是 /job，没配 PathBase 就用它；显式写 "" 才根挂载。
var pathBase = SideHostPaths.ResolvePathBase(builder.Configuration, SideHostPaths.Job);
if (pathBase.Length > 0)
{
    app.Use((context, next) =>
    {
        // 直接访问原监听根（http://127.0.0.1:5299/）时跳到固定段，保证页面地址永远带 /job。
        // 只有「宿主没给 PathBase」才跳：IIS 子应用下 /job/ 进来时 PathBase 已是 /job，再跳会死循环。
        if (!context.Request.PathBase.HasValue && context.Request.Path.Value == "/")
        {
            context.Response.Redirect(pathBase + "/" + context.Request.QueryString, permanent: false);
            return Task.CompletedTask;
        }

        if (!context.Request.PathBase.HasValue
            && context.Request.Path.StartsWithSegments(pathBase, out var matched, out var remaining))
        {
            context.Request.PathBase = matched;
            context.Request.Path = remaining;
        }

        return next();
    });
}
// 子应用根路径（/report、/print、/job 不带尾斜杠）先补一次尾斜杠：页面里的相对引用（reporthost.css、
// app.js、api/…）按「文档地址的最后一级目录」解析，/report 会把它们解析成站点根的 /reporthost.css →
// 404，表现就是界面完全没样式、脚本也不执行；补成 /report/ 后所有相对引用都落在子应用下。
app.Use(async (context, next) =>
{
    if (context.Request.PathBase.HasValue && string.IsNullOrEmpty(context.Request.Path.Value))
    {
        context.Response.Redirect(context.Request.PathBase + "/" + context.Request.QueryString, permanent: false);
        return;
    }

    await next();
});

// 显式 UseRouting 必须放在「补 PathBase」之后：最小宿主默认把自动 UseRouting 插到管道最前面，
// 那样带 /job 前缀的请求会先匹配失败。显式调用后框架不再自动插，端点才按抹掉前缀的 Path 匹配。
app.UseRouting();

// 令牌来源：/jobs?token=  →  Authorization: Bearer  →  加密 Cookie
app.UseMiddleware<JobHostAuthMiddleware>();

app.MapJobHostEndpoints();

var logger = app.Services.GetRequiredService<ILoggerFactory>().CreateLogger("BaseCore.JobHost");
logger.LogInformation(
    "BaseCore.JobHost 已启动，监听：{Urls}；数据库：{DbType} {ConnectionString}；BaseCore 站点：{BaseCoreBaseUrl}",
    urls.Length == 0 ? "(由环境决定)" : string.Join(", ", urls),
    options.DbType,
    MaskConnectionString(options.ConnectionString),
    options.BaseCoreBaseUrl);

await app.RunAsync();

static string MaskConnectionString(string? connectionString)
{
    var text = connectionString ?? string.Empty;
    var index = text.IndexOf("Password=", StringComparison.OrdinalIgnoreCase);
    if (index < 0)
    {
        return text;
    }

    var end = text.IndexOf(';', index);
    return end < 0
        ? text[..index] + "Password=***"
        : text[..index] + "Password=***" + text[end..];
}
