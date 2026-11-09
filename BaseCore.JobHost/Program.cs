using BaseCore.JobHost;
using BaseCore.JobHost.Web;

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
