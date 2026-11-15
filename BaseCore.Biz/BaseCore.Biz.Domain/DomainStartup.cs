using BaseCore.DBCore.Domain;
using BaseCore.DBCore.Domain;
using Furion;
using Microsoft.Extensions.DependencyInjection;

namespace BaseCore.Biz.Domain;

/// <summary>
/// Biz（管理面）模块的装配入口。
/// </summary>
/// <remarks>
/// 2026-11 解耦：<see cref="ILoginPermissionCache"/> 的默认实现 <see cref="LoginPermissionCache"/>
/// 原来放在 <c>BaseCore.Core</c>，因为「只有 Core 拿得到 LoginCacheService」；但它要读的
/// 角色/菜单/授权服务全在 Biz.Domain，继续留在 Core 就形成 <c>Core → Biz.Domain</c> 反向依赖
/// （Core 是横切层，不该知道业务模块）。现在实现搬到 Biz.Domain，由本启动器显式注册：
/// 接口仍留在 DBCore.Domain，Core 只依赖接口，宿主装配时两边的类型都能解析到。
/// </remarks>
public class DomainStartup : AppStartup
{
    /// <summary>
    /// 注册角色授权变更后的登录会话权限码刷新器（契约见 <see cref="ILoginPermissionCache"/>）。
    /// </summary>
    public void ConfigureServices(IServiceCollection services)
    {
        services.AddScoped<ILoginPermissionCache, LoginPermissionCache>();
        // 在线会话写入口：Core 的登录缓存只认 IOnlineSessionGateway（见该接口注释），实现在本模块。
        services.AddScoped<IOnlineSessionGateway, OnlineSessionGateway>();

        // 接口令牌校验：JwtHandler 只认 IApiTokenAuthenticator（见该接口注释），实现同样在本模块。
        services.AddScoped<IApiTokenAuthenticator, ApiTokenAuthenticator>();
    }
}
