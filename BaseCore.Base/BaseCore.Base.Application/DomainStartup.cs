using BaseCore.Base.Application.Hosting;
using BaseCore.Base.Domain;
using Furion;
using Microsoft.Extensions.DependencyInjection;

public class DomainStartup : AppStartup
{
    public void ConfigureServices(IServiceCollection services)
    {
        // 在线会话清理：服务重启后没人打开「在线用户」页也能把早已过期的在线行置为下线。
        // 判定只看每行自己的界面会话（Redis），不依赖本进程的 SignalR 连接表，多实例部署同样生效。
        services.AddHostedService<UiOnlineSessionCleanup>();
    }
}