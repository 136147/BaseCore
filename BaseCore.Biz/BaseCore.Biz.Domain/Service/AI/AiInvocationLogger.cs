using System.Security.Claims;
using BaseCore.Core.Logging.SystemLog;
using Microsoft.AspNetCore.Http;

namespace BaseCore.Biz.Domain.Service.AI;

/// <summary>
/// AI 宠物调用的接口日志。
///
/// 为什么不复用 ApiAccessLogFilter：那个过滤器只记「带 API 令牌」的第三方调用，
/// 管理端 JWT 调用（宠物、语音）直接放行不记，于是用户在界面上聊了半天、
/// 到「操作日志」里一条也翻不到，判断不了到底有没有生效。
///
/// 所以宠物这条链路上的几个接口（对话、测试连接、语音听写）自己补一条 SYS_OPERATION_LOG：
/// Module 固定「AI 助手」，Controller/Action 标明是哪个接口，RequestSummary 放用户说的话或识别出的文字，
/// ErrorMessage 放失败原因，DurationMs 是这一次的耗时。用户在「操作日志」里按模块筛「AI 助手」即可。
/// </summary>
public sealed class AiInvocationLogger(ISqlSugarClient db)
{
    /// <summary>「操作日志」页的模块名。改这里等于改筛选项，慎重。</summary>
    public const string ModuleName = "AI 助手";

    private const int MaxTextLength = 500;

    /// <summary>
    /// 落一条接口日志，返回日志 Id（界面可以显示「日志 #…」，查不到时返回 0）。
    /// 写日志失败绝不影响主流程：这里是尽力而为的旁路。
    /// </summary>
    public async Task<decimal> WriteAsync(
        string controller,
        string action,
        string actionName,
        bool success,
        string? summary,
        string? errorMessage,
        long durationMs,
        CancellationToken cancellationToken = default)
    {
        try
        {
            var httpContext = App.HttpContext;
            var user = httpContext?.User;

            var log = new SysOperationLog
            {
                // 主键自己生成：BaseEntity 的 Id 不是自增列，留默认值 0 第二条就撞主键
                Id = Yitter.IdGenerator.YitIdHelper.NextId(),
                OperatedTime = DateTime.Now,
                IsPlatform = string.Equals(user?.FindFirst(TokenEnum.IsPlatformUser)?.Value, "true", StringComparison.OrdinalIgnoreCase),
                Module = ModuleName,
                BizModule = ModuleName,
                Controller = controller,
                Action = action,
                ActionName = actionName,
                ApiPath = httpContext?.Request.Path.Value,
                HttpMethod = httpContext?.Request.Method,
                OperatorCode = user?.FindFirst(ClaimTypes.Name)?.Value,
                OperatorName = user?.FindFirst(ClaimTypes.Name)?.Value,
                ClientIp = httpContext?.Connection.RemoteIpAddress?.MapToIPv4().ToString(),
                IsSuccess = success,
                StatusCode = success ? 200 : 400,
                DurationMs = durationMs,
                ErrorMessage = Truncate(errorMessage),
                RequestSummary = Truncate(summary),
                TenantId = user?.FindFirst(TokenEnum.TenantId)?.Value,
                IsEnabled = true,
                IsDeleted = false
            };

            if (decimal.TryParse(user?.FindFirst(ClaimTypes.NameIdentifier)?.Value, out var operatorId))
            {
                log.CreatedId = operatorId;
            }

            // 与操作日志过滤器同一条写入通道：默认直写库，消息模块开启时走队列异步落库
            var writer = ServiceResolver.Get<ISystemLogWriter>();
            if (writer is null)
            {
                await db.Insertable(log).ExecuteCommandAsync(cancellationToken);
            }
            else
            {
                await writer.WriteOperationLogAsync(log, cancellationToken);
            }

            return log.Id;
        }
        catch (Exception ex)
        {
            Console.WriteLine($"[AiLog] 写接口日志失败：{ex.Message}");
            return 0;
        }
    }

    private static string? Truncate(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return null;
        }

        var text = value.Trim();
        return text.Length <= MaxTextLength ? text : text[..MaxTextLength];
    }
}
