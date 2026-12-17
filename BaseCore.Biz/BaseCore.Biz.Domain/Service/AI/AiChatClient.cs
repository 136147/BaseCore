using System;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;

namespace BaseCore.Biz.Domain
{
    /// <summary>一次对话里的一条消息（role = system / user / assistant）。</summary>
    public sealed record AiChatMessage(string Role, string Content);

    /// <summary>
    /// OpenAI 兼容协议的对话客户端：DeepSeek / Kimi / GLM / 百炼 / OpenAI 都是
    /// <c>POST {BaseUrl}/chat/completions</c> + Bearer 认证 + 同样的返回结构。
    /// </summary>
    /// <remarks>
    /// 刻意**不保存会话**：用户要求「每次对话都是新的」，所以服务端每轮只发
    /// 「system 提示词 + 本轮 user 消息」，不读历史、不落库，上下文不会越滚越大。
    /// </remarks>
    public sealed class AiChatClient(IHttpClientFactory httpClientFactory)
    {
        public const string HttpClientName = "basecore-ai";

        /// <summary>上游报错时截取的可读片段长度（够定位，不至于把整页 HTML 塞进弹窗）。</summary>
        private const int ErrorSnippetLength = 300;

        public async Task<string> CompleteAsync(AiSettings settings, IReadOnlyList<AiChatMessage> messages, CancellationToken cancellationToken = default)
        {
            var runtime = settings.WithDefaults();
            if (string.IsNullOrWhiteSpace(runtime.ApiKey))
            {
                throw new InvalidOperationException("还没有配置 AI 密钥，请到「平台配置」里填写后再试。");
            }

            var url = runtime.BaseUrl.TrimEnd('/') + "/chat/completions";
            var client = httpClientFactory.CreateClient(HttpClientName);

            using var request = new HttpRequestMessage(HttpMethod.Post, url);
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", runtime.ApiKey);
            request.Content = JsonContent.Create(new
            {
                model = runtime.Model,
                messages = messages.Select(x => new { role = x.Role, content = x.Content }).ToArray(),
                temperature = (double)runtime.Temperature,
                stream = false
            });

            using var response = await client.SendAsync(request, cancellationToken);
            var body = await response.Content.ReadAsStringAsync(cancellationToken);

            if (!response.IsSuccessStatusCode)
            {
                throw new InvalidOperationException($"AI 服务返回 {(int)response.StatusCode}：{Snippet(body)}");
            }

            try
            {
                using var document = JsonDocument.Parse(body);
                var content = document.RootElement
                    .GetProperty("choices")[0]
                    .GetProperty("message")
                    .GetProperty("content")
                    .GetString();

                if (string.IsNullOrWhiteSpace(content))
                {
                    throw new InvalidOperationException("AI 服务返回了空内容，请稍后重试。");
                }

                return content!;
            }
            catch (Exception ex) when (ex is KeyNotFoundException or IndexOutOfRangeException or JsonException)
            {
                throw new InvalidOperationException($"AI 服务返回格式无法解析：{Snippet(body)}");
            }
        }

        /// <summary>
        /// 拉取该厂家当前可用的模型列表（OpenAI 兼容的 <c>GET {BaseUrl}/models</c>）：
        /// DeepSeek / Kimi / GLM / 百炼 / OpenAI 都是这个返回结构（<c>data[].id</c>）。
        /// </summary>
        /// <remarks>
        /// 用来把「模型」从手填改成下拉：厂家会不断上下模型，写死候选迟早过期。
        /// **不要求先配密钥**：没有密钥也照样打这一枪（有的代理/自建网关允许匿名列模型），
        /// 真被 401 就由调用方回落到 <see cref="AiProviders.ModelsOf"/> 的内置常见模型，不进死胡同。
        /// </remarks>
        public async Task<IReadOnlyList<string>> ListModelsAsync(AiSettings settings, CancellationToken cancellationToken = default)
        {
            var runtime = settings.WithDefaults();
            if (string.IsNullOrWhiteSpace(runtime.BaseUrl))
            {
                throw new InvalidOperationException("还没有填写服务地址（BaseUrl），无法拉取模型列表。");
            }

            var url = runtime.BaseUrl.TrimEnd('/') + "/models";
            var client = httpClientFactory.CreateClient(HttpClientName);

            using var request = new HttpRequestMessage(HttpMethod.Get, url);
            if (!string.IsNullOrWhiteSpace(runtime.ApiKey))
            {
                request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", runtime.ApiKey);
            }

            using var response = await client.SendAsync(request, cancellationToken);
            var body = await response.Content.ReadAsStringAsync(cancellationToken);

            if (!response.IsSuccessStatusCode)
            {
                throw new InvalidOperationException($"AI 服务返回 {(int)response.StatusCode}：{Snippet(body)}");
            }

            try
            {
                using var document = JsonDocument.Parse(body);
                if (!document.RootElement.TryGetProperty("data", out var data) || data.ValueKind != JsonValueKind.Array)
                {
                    throw new InvalidOperationException($"AI 服务返回格式无法解析：{Snippet(body)}");
                }

                return data.EnumerateArray()
                    .Select(x => x.TryGetProperty("id", out var id) ? id.GetString() : null)
                    .Where(x => !string.IsNullOrWhiteSpace(x))
                    .Select(x => x!)
                    .Distinct(StringComparer.OrdinalIgnoreCase)
                    .OrderBy(x => x, StringComparer.OrdinalIgnoreCase)
                    .ToArray();
            }
            catch (Exception ex) when (ex is KeyNotFoundException or JsonException)
            {
                throw new InvalidOperationException($"AI 服务返回格式无法解析：{Snippet(body)}");
            }
        }

        private static string Snippet(string body)
        {
            if (string.IsNullOrWhiteSpace(body))
            {
                return "（空响应）";
            }

            var text = body.Trim();
            return text.Length <= ErrorSnippetLength ? text : text[..ErrorSnippetLength] + "…";
        }
    }
}
