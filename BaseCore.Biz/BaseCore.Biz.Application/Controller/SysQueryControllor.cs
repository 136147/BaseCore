using Furion.DynamicApiController;

namespace BaseCore.Biz.Application.Controller
{
    /// <summary>
    /// 系统查询服务
    /// </summary>
    /// <remarks>
    /// S3-4：类名由 <c>SysQueryControllor</c> 更正为 <c>SysQueryController</c>；
    /// 旧路由 <c>/api/SysQueryControllor</c> 继续可用（两个 <see cref="RouteAttribute"/>）。
    /// 本控制器当前没有动作。
    /// </remarks>
    [ApiDescriptionSettings("系统查询", Tag = "系统查询", Description = "系统查询")]
    [Route("api/SysQuery")]
    [Route("api/SysQueryControllor")]
    public class SysQueryController : IDynamicApiController
    {



    }
}
