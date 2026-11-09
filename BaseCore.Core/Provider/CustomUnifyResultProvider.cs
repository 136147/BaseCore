using BaseCore.Core.Model;
using Furion;
using Furion.DataValidation;
using Furion.FriendlyException;
using Furion.UnifyResult;
using LogHelper;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Text;

namespace BaseCore.Core.Provider
{
    /// <summary>
    /// 自定义统一风格管理
    /// </summary>
    [UnifyModel(typeof(ApiRepData<>))]
    public class CustomUnifyResultProvider : IUnifyResultProvider
    {
        /// <summary>
        /// JWT 授权异常返回值
        /// </summary>
        /// <param name="context"></param>
        /// <param name="metadata"></param>
        /// <returns></returns>
        public IActionResult OnAuthorizeException(DefaultHttpContext context, ExceptionMetadata metadata) // Furion 4.9.3+ 支持
        {
            var result = new JsonResult(ApiResponse(metadata.StatusCode, data: metadata.Data, errors: metadata.Errors)
                , UnifyContext.GetSerializerSettings(context));

            // 让 HTTP 状态码与响应体里的 code 保持一致（默认 JsonResult 恒返回 200，会让 401/403 变成“假成功”）
            if (metadata.StatusCode >= StatusCodes.Status400BadRequest)
            {
                result.StatusCode = metadata.StatusCode;
            }

            return result;
        }

        /// <summary>
        /// 异常返回值
        /// </summary>
        /// <param name="context"></param>
        /// <param name="metadata"></param>
        /// <returns></returns>
        public IActionResult OnException(ExceptionContext context, ExceptionMetadata metadata)
        {
            // 业务异常（BusinessException）是「预期内的失败」：按约定返回 HTTP 200 + 业务码，
            // 不写错误日志（否则告警规则会被正常的业务拒绝刷屏），前端据 bizCode 精准分支。
            if (context.Exception is BusinessException business)
            {
                return new JsonResult(ApiResponse(StatusCodes.Status200OK, false, data: business.Payload, errors: business.Message, bizCode: business.BizCode)
                    , UnifyContext.GetSerializerSettings(context))
                {
                    StatusCode = StatusCodes.Status200OK
                };
            }

            // 记录日志
            LogSaveHelper.LogSaveError(context.Exception, metadata.Errors.ToStringN());

            var result = new JsonResult(ApiResponse(metadata.StatusCode, data: metadata.Data, errors: metadata.Errors)
                , UnifyContext.GetSerializerSettings(context)); // 当前行仅限 Furion 4.6.6+ 使用

            // 同上：业务异常里指定的 401/403/404 等状态码要真正落到 HTTP 状态行
            if (metadata.StatusCode >= StatusCodes.Status400BadRequest)
            {
                result.StatusCode = metadata.StatusCode;
            }

            return result;
        }

        /// <summary>
        /// 成功返回值
        /// </summary>
        /// <param name="context"></param>
        /// <param name="data"></param>
        /// <returns></returns>
        public IActionResult OnSucceeded(ActionExecutedContext context, object data)
        {
            return new JsonResult(ApiResponse(StatusCodes.Status200OK, true, data)
                , UnifyContext.GetSerializerSettings(context)); // 当前行仅限 Furion 4.6.6+ 使用
        }

        /// <summary>
        /// 验证失败返回值
        /// </summary>
        /// <param name="context"></param>
        /// <param name="metadata"></param>
        /// <returns></returns>
        public IActionResult OnValidateFailed(ActionExecutingContext context, ValidationMetadata metadata)
        {
            var statusCode = metadata.StatusCode ?? StatusCodes.Status400BadRequest;

            var result = new JsonResult(ApiResponse(statusCode, data: metadata.Data, errors: metadata.ValidationResult) // 如果需要只显示第一条错误，修改为：errors: metadata.FirstErrorMessage
                , UnifyContext.GetSerializerSettings(context)); // 当前行仅限 Furion 4.6.6+ 使用

            if (statusCode >= StatusCodes.Status400BadRequest)
            {
                result.StatusCode = statusCode;
            }

            return result;
        }

        /// <summary>
        /// 特定状态码返回值
        /// </summary>
        /// <param name="context"></param>
        /// <param name="statusCode"></param>
        /// <param name="unifyResultSettings"></param>
        /// <returns></returns>
        public async Task OnResponseStatusCodes(HttpContext context, int statusCode, UnifyResultSettingsOptions unifyResultSettings)
        {
            // 设置响应状态码
            UnifyContext.SetResponseStatusCodes(context, statusCode, unifyResultSettings);

            // 默认情况下，并未设置 HTTP 状态码，所以返回为 200，如需设置可通过以下代码：
            // context.Response.StatusCode = statusCode;

            switch (statusCode)
            {
                // 处理 401 状态码
                case StatusCodes.Status401Unauthorized:
                    await context.Response.WriteAsJsonAsync(ApiResponse(statusCode, errors: "401 Unauthorized")
                        , App.GetOptions<JsonOptions>()?.JsonSerializerOptions);
                    break;
                // 处理 403 状态码
                case StatusCodes.Status403Forbidden:
                    await context.Response.WriteAsJsonAsync(ApiResponse(statusCode, errors: "403 Forbidden")
                        , App.GetOptions<JsonOptions>()?.JsonSerializerOptions);
                    break;
                default: break;
            }
        }

        /// <summary>
        /// 返回 RESTful 风格结果集
        /// </summary>
        /// <param name="statusCode"></param>
        /// <param name="succeeded"></param>
        /// <param name="data"></param>
        /// <param name="errors"></param>
        /// <returns></returns>
        public static ApiRepData<object> ApiResponse(int statusCode, bool succeeded = default, object? data = default, object? errors = default, string? bizCode = null)
        {
            return new ApiRepData<object>
            {
                Code = statusCode,
                Succeeded = succeeded,
                Data = data,
                Message = errors,
                Extras = UnifyContext.Take(),
                Timestamp = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(),
                BizCode = bizCode,
                // 让前端报错时能直接贴出一个可 grep 的链路号；未启用 OTel 时退回 HttpContext.TraceIdentifier
                TraceId = Activity.Current?.Id
            };
        }
    }
}
