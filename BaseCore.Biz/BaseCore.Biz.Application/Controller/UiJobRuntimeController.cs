using System.Text;
using System.Text.Json;
using BaseCore.DBCore.ViewModel;
using BaseCore.Shared;
using Furion.FriendlyException;

namespace BaseCore.Biz.Application.Controller
{
    /// <summary>
    /// 定时任务运行时动作（「立即执行」「启用/停用」）
    /// </summary>
    /// <remarks>
    /// <para>
    /// 定时任务的「配置」在 SYS_JOB（由后台网格维护），真正的触发在独立调度服务 <c>BaseCore.JobHost</c>。
    /// 调度服务自己每 30 秒同步一次任务、每 3 秒认领一次手动触发，所以直接写库要等几秒才生效；
    /// 这里改成<b>优先调调度服务的运行时接口</b>，动作立刻生效，失败再回落到写库（几秒内由调度侧认领）。
    /// </para>
    /// <para>
    /// 令牌<b>直接转发调用方自己的</b> <c>Authorization</c> 头：调度服务用同一份 jwt.json 验签，
    /// 认下来的租户/用户就是当前操作人，任务日志因此能记到真实操作者。
    /// </para>
    /// <para>权限码：<c>UiJobRuntime.Run</c> → <c>sys_job:upd</c>、<c>UiJobRuntime.Toggle</c> → <c>sys_job:setstatus</c>（在 JwtHandler 里显式登记）。</para>
    /// </remarks>
    [ApiDescriptionSettings("系统服务", Tag = "定时任务运行时", Description = "立即执行/启停（优先转调调度服务）")]
    public class UiJobRuntimeController(ISysJobService ISysJobService) : IDynamicApiController
    {
        /// <summary>
        /// 共用客户端：只做短超时的内部调用，调度服务不可用时必须尽快回落，不能把界面卡住。
        /// </summary>
        private static readonly HttpClient HostClient = new() { Timeout = TimeSpan.FromSeconds(5) };

        /// <summary>
        /// 立即执行一次
        /// </summary>
        [HttpPost]
        public async Task<bool> Run(SysJobTriggerRequest data)
        {
            if (data is null || data.Id <= 0)
            {
                return false;
            }

            var invoked = await TryInvokeAsync("/api/jobs/run", new { id = data.Id });
            if (invoked is { } host)
            {
                // 调度服务明确拒绝时必须把原因抛给界面（如「任务正在执行中…」），
                // 只回 false 会被统一结果包装成「操作失败」，用户看不出为什么。
                if (!host.Ok)
                {
                    throw Oops.Oh(string.IsNullOrWhiteSpace(host.Message) ? "调度服务拒绝了本次「立即执行」请求。" : host.Message);
                }

                return true;
            }

            return await ISysJobService.TriggerAsync(data.Id);
        }

        /// <summary>
        /// 启用/停用
        /// </summary>
        [HttpPost]
        public async Task<bool> Toggle(SysJobSetStatusRequest data)
        {
            if (data is null || data.Id <= 0)
            {
                return false;
            }

            var invoked = await TryInvokeAsync("/api/jobs/toggle", new { id = data.Id, enabled = data.Enabled });
            if (invoked is { Ok: false } rejected)
            {
                throw Oops.Oh(string.IsNullOrWhiteSpace(rejected.Message) ? "调度服务拒绝了本次启停请求。" : rejected.Message);
            }

            return invoked?.Ok ?? await ISysJobService.SetStatusAsync(data.Id, data.Enabled);
        }

        /// <summary>调度服务运行时接口的返回（<c>Ok</c> 为 false 时 <c>Message</c> 是拒绝原因）。</summary>
        private readonly record struct HostInvokeResult(bool Ok, string Message);

        /// <summary>
        /// 调调度服务的运行时接口；<c>null</c> 表示「没调成，调用方应回落写库」。
        /// </summary>
        private static async Task<HostInvokeResult?> TryInvokeAsync(string path, object payload)
        {
            // 进程内调用调度服务的运行时接口：路径 = 对外基址（含固定段 /job）+ 服务内部路由。
            // PublicUrl 在 IIS 部署里是公网域名，走公网回环也行；BaseCore 与它同机时也可以把 PublicUrl 配内网地址。
            var baseUrl = SideHostPaths.PublicBase(
                App.Configuration,
                SideHostPaths.JobSection,
                SideHostPaths.Job,
                SideHostPaths.JobDefaultOrigin);
            if (string.IsNullOrWhiteSpace(baseUrl))
            {
                return null;
            }

            var authorization = App.HttpContext?.Request.Headers.Authorization.ToString();
            if (string.IsNullOrWhiteSpace(authorization))
            {
                return null;
            }

            try
            {
                using var request = new HttpRequestMessage(HttpMethod.Post, baseUrl.TrimEnd('/') + path);
                request.Headers.TryAddWithoutValidation("Authorization", authorization);
                request.Content = new StringContent(JsonSerializer.Serialize(payload), Encoding.UTF8, "application/json");

                using var response = await HostClient.SendAsync(request);
                if (!response.IsSuccessStatusCode)
                {
                    return null;
                }

                await using var stream = await response.Content.ReadAsStreamAsync();
                using var document = await JsonDocument.ParseAsync(stream);
                if (document.RootElement.ValueKind != JsonValueKind.Object
                    || !document.RootElement.TryGetProperty("ok", out var ok)
                    || ok.ValueKind is not (JsonValueKind.True or JsonValueKind.False))
                {
                    return null;
                }

                // 调度服务的拒绝原因（正在执行中/排队中…）要能透到界面，不能只认 ok
                var message = document.RootElement.TryGetProperty("message", out var messageElement)
                    && messageElement.ValueKind == JsonValueKind.String
                        ? messageElement.GetString() ?? string.Empty
                        : string.Empty;

                return new HostInvokeResult(ok.GetBoolean(), message);
            }
            catch
            {
                // 调度服务没起、地址不通、超时、返回不是 JSON：一律回落写库，界面不报错。
                return null;
            }
        }
    }
}
