using System.Net;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using BaseCore.DBCore.ViewModel;
using Furion;

namespace BaseCore.Biz.Domain;

/// <summary>
/// HTTP 数据集执行器：按 JSON 配置请求远程接口，并把返回映射成「列 + 行」
/// </summary>
/// <remarks>
/// <para>安全边界（服务端强制，前端配置改不掉）：</para>
/// <list type="bullet">
/// <item>只允许 http / https，默认禁止私网、回环、链路本地地址（SSRF 防护；<c>Report:AllowPrivateNetwork=true</c> 才放开）；</item>
/// <item>不跟随重定向（避免 302 跳到内网）；</item>
/// <item>限制响应大小、超时与行数；</item>
/// <item>认证密钥从 <see cref="SysReportDataset.ApiSecret"/> 解密后只在请求头里使用，不回传前端、不落日志。</item>
/// </list>
/// </remarks>
internal static class ReportHttpExecutor
{
    private static readonly JsonSerializerOptions JsonOptions = new() { PropertyNameCaseInsensitive = true };

    private static readonly Regex Placeholder = new(@"\{\{\s*([A-Za-z_][A-Za-z0-9_]*)\s*\}\}", RegexOptions.Compiled);

    private static readonly HttpClient Http = CreateHttpClient();

    /// <summary>
    /// 执行 HTTP 数据集
    /// </summary>
    public static async Task<(List<ReportColumnOutDto> Columns, List<List<object?>> Rows, bool Truncated)> ExecuteAsync(
        SysReportDataset dataset,
        Dictionary<string, string?> values,
        int timeoutSeconds,
        int rowLimit,
        CancellationToken cancellationToken)
    {
        var config = ParseConfig(dataset.ApiConfig);
        if (string.IsNullOrWhiteSpace(config.Url))
        {
            throw new InvalidOperationException("HTTP 数据集的请求地址为空。");
        }

        var url = ReplacePlaceholders(config.Url, values, escape: true);
        if (!Uri.TryCreate(url, UriKind.Absolute, out var uri))
        {
            throw new InvalidOperationException($"HTTP 数集地址不合法：{url}");
        }

        if (!await IsAllowedAsync(uri, cancellationToken))
        {
            throw new InvalidOperationException("HTTP 数据集只允许访问公网 http/https 地址（已阻止内网、回环地址）。");
        }

        var method = (config.Method ?? "GET").Trim().ToUpperInvariant();
        using var request = new HttpRequestMessage(new HttpMethod(method), uri);
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(TimeSpan.FromSeconds(Math.Clamp(timeoutSeconds, 1, 600)));

        foreach (var header in config.Headers)
        {
            if (!string.IsNullOrWhiteSpace(header.Key))
            {
                request.Headers.TryAddWithoutValidation(header.Key.Trim(), ReplacePlaceholders(header.Value ?? string.Empty, values, escape: false));
            }
        }

        ApplyAuth(request, config, dataset);

        if (method != "GET" && method != "HEAD" && !string.IsNullOrWhiteSpace(config.Body))
        {
            var body = ReplacePlaceholders(config.Body, values, escape: false);
            request.Content = new StringContent(body, Encoding.UTF8, "application/json");
        }

        using var response = await Http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, timeout.Token);
        if (!response.IsSuccessStatusCode)
        {
            throw new InvalidOperationException($"HTTP 数据集返回 {(int)response.StatusCode} {response.ReasonPhrase}。");
        }

        var maxBytes = Math.Clamp(config.MaxResponseBytes <= 0 ? 5 * 1024 * 1024 : config.MaxResponseBytes, 1024, 50 * 1024 * 1024);
        var payload = await ReadLimitedAsync(response, maxBytes, timeout.Token);

        using var document = JsonDocument.Parse(payload);
        var node = Navigate(document.RootElement, config.DataPath);
        if (node is null || node.Value.ValueKind != JsonValueKind.Array)
        {
            throw new InvalidOperationException($"HTTP 数据集返回的 JSON 在「{config.DataPath ?? "根节点"}」处不是数组。");
        }

        var elements = node.Value.EnumerateArray().ToList();
        var columns = BuildColumns(config, elements);
        var rows = new List<List<object?>>(elements.Count);

        foreach (var element in elements)
        {
            if (rows.Count > rowLimit)
            {
                break;
            }

            var row = new List<object?>(columns.Count);
            foreach (var column in columns)
            {
                var source = config.Fields.FirstOrDefault(x => string.Equals(x.Target, column.Field, StringComparison.OrdinalIgnoreCase))?.Source ?? column.Field;
                var value = element.ValueKind == JsonValueKind.Object
                    ? Navigate(element, source)
                    : element.ValueKind == JsonValueKind.Array && int.TryParse(source, out var index) && index < element.GetArrayLength()
                        ? element[index]
                        : null;

                row.Add(value is null ? null : ToClr(value.Value));
            }

            rows.Add(row);
        }

        var truncated = rows.Count > rowLimit;
        if (truncated)
        {
            rows.RemoveRange(rowLimit, rows.Count - rowLimit);
        }

        MarkNumeric(columns, rows);
        return (columns, rows, truncated);
    }

    /// <summary>
    /// 解析配置：坏 JSON 直接抛给调用方，让界面看到明确原因
    /// </summary>
    private static ReportHttpConfig ParseConfig(string? json)
    {
        if (string.IsNullOrWhiteSpace(json))
        {
            throw new InvalidOperationException("HTTP 数据集的配置为空。");
        }

        try
        {
            return JsonSerializer.Deserialize<ReportHttpConfig>(json, JsonOptions)
                   ?? throw new InvalidOperationException("HTTP 数据集配置无法解析。");
        }
        catch (JsonException ex)
        {
            throw new InvalidOperationException("HTTP 数据集配置不是合法 JSON：" + ex.Message);
        }
    }

    /// <summary>
    /// 创建不自动重定向的客户端
    /// </summary>
    private static HttpClient CreateHttpClient()
    {
        var handler = new SocketsHttpHandler
        {
            AllowAutoRedirect = false,
            AutomaticDecompression = DecompressionMethods.All,
            ConnectTimeout = TimeSpan.FromSeconds(15)
        };

        return new HttpClient(handler)
        {
            Timeout = Timeout.InfiniteTimeSpan
        };
    }

    /// <summary>
    /// SSRF 防护：按最终解析出的 IP 判断，域名解析到内网同样拦。
    /// 订阅推送（<see cref="ReportSubscriptionPush"/>）沿用同一口径。
    /// </summary>
    internal static async Task<bool> IsAllowedAsync(Uri uri, CancellationToken cancellationToken)
    {
        if (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps)
        {
            return false;
        }

        if (App.GetConfig<bool>("Report:AllowPrivateNetwork", false))
        {
            return true;
        }

        IPAddress[] addresses;
        try
        {
            addresses = IPAddress.TryParse(uri.DnsSafeHost, out var literal)
                ? [literal]
                : await Dns.GetHostAddressesAsync(uri.DnsSafeHost, cancellationToken);
        }
        catch (Exception)
        {
            return false;
        }

        return addresses.Length > 0 && addresses.All(IsPublicAddress);
    }

    /// <summary>
    /// 是否公网地址（非回环 / 私网 / 链路本地 / 保留段）
    /// </summary>
    private static bool IsPublicAddress(IPAddress address)
    {
        if (IPAddress.IsLoopback(address) || address.Equals(IPAddress.Any) || address.Equals(IPAddress.IPv6Any))
        {
            return false;
        }

        if (address.AddressFamily == System.Net.Sockets.AddressFamily.InterNetworkV6)
        {
            if (address.IsIPv6LinkLocal || address.IsIPv6SiteLocal || address.IsIPv6UniqueLocal)
            {
                return false;
            }

            if (address.IsIPv4MappedToIPv6)
            {
                address = address.MapToIPv4();
            }
            else
            {
                return true;
            }
        }

        var bytes = address.GetAddressBytes();
        return !(bytes[0] == 0
                 || bytes[0] == 10
                 || bytes[0] == 127
                 || (bytes[0] == 169 && bytes[1] == 254)
                 || (bytes[0] == 172 && bytes[1] >= 16 && bytes[1] <= 31)
                 || (bytes[0] == 192 && bytes[1] == 168)
                 || (bytes[0] == 100 && bytes[1] >= 64 && bytes[1] <= 127)
                 || bytes[0] >= 224);
    }

    /// <summary>
    /// 应用认证头
    /// </summary>
    private static void ApplyAuth(HttpRequestMessage request, ReportHttpConfig config, SysReportDataset dataset)
    {
        if (config.AuthType == (int)ReportApiAuthTypeEnum.None)
        {
            return;
        }

        var secret = DbConnectionCipher.TryDecrypt(dataset.ApiSecret);
        if (string.IsNullOrWhiteSpace(secret))
        {
            throw new InvalidOperationException("HTTP 数据集配置了认证，但没有可用的认证密钥。");
        }

        switch (config.AuthType)
        {
            case (int)ReportApiAuthTypeEnum.Bearer:
                request.Headers.TryAddWithoutValidation("Authorization", "Bearer " + secret);
                break;
            case (int)ReportApiAuthTypeEnum.Basic:
                request.Headers.TryAddWithoutValidation("Authorization", "Basic " + Convert.ToBase64String(Encoding.UTF8.GetBytes(secret)));
                break;
            case (int)ReportApiAuthTypeEnum.Header:
                var headerName = string.IsNullOrWhiteSpace(config.AuthHeaderName) ? "X-Api-Key" : config.AuthHeaderName.Trim();
                request.Headers.TryAddWithoutValidation(headerName, secret);
                break;
        }
    }

    /// <summary>
    /// 读取响应体（硬上限，超限直接失败）
    /// </summary>
    private static async Task<byte[]> ReadLimitedAsync(HttpResponseMessage response, int maxBytes, CancellationToken cancellationToken)
    {
        await using var stream = await response.Content.ReadAsStreamAsync(cancellationToken);
        using var buffer = new MemoryStream();
        var chunk = new byte[81920];
        long total = 0;

        while (true)
        {
            var read = await stream.ReadAsync(chunk.AsMemory(0, chunk.Length), cancellationToken);
            if (read <= 0)
            {
                break;
            }

            total += read;
            if (total > maxBytes)
            {
                throw new InvalidOperationException("HTTP 数据集响应体过大（超过配置上限）。");
            }

            buffer.Write(chunk, 0, read);
        }

        return buffer.ToArray();
    }

    /// <summary>
    /// 按配置或返回对象的键构造列
    /// </summary>
    private static List<ReportColumnOutDto> BuildColumns(ReportHttpConfig config, List<JsonElement> elements)
    {
        if (config.Fields.Count > 0)
        {
            return config.Fields
                .Where(x => !string.IsNullOrWhiteSpace(x.Target))
                .Select(x => new ReportColumnOutDto { Field = x.Target, Label = string.IsNullOrWhiteSpace(x.Label) ? x.Target : x.Label })
                .ToList();
        }

        var first = elements.FirstOrDefault(x => x.ValueKind == JsonValueKind.Object);
        var columns = new List<ReportColumnOutDto>();
        if (first.ValueKind != JsonValueKind.Object)
        {
            columns.Add(new ReportColumnOutDto { Field = "value", Label = "值" });
            return columns;
        }

        foreach (var property in first.EnumerateObject())
        {
            columns.Add(new ReportColumnOutDto { Field = property.Name, Label = property.Name });
        }

        return columns;
    }

    /// <summary>
    /// 数值列标记（任一行是数字且没有出现非数字就认为数值列）
    /// </summary>
    private static void MarkNumeric(List<ReportColumnOutDto> columns, List<List<object?>> rows)
    {
        for (var i = 0; i < columns.Count; i++)
        {
            var values = rows.Select(r => r[i]).Where(v => v is not null).ToList();
            columns[i].IsNumeric = values.Count > 0 && values.All(v => v is long or decimal or double or int);
        }
    }

    /// <summary>
    /// JSON 取值转 CLR 值
    /// </summary>
    private static object? ToClr(JsonElement element)
    {
        return element.ValueKind switch
        {
            JsonValueKind.String => element.GetString(),
            JsonValueKind.Number => element.TryGetInt64(out var longValue) ? longValue : element.GetDecimal(),
            JsonValueKind.True => true,
            JsonValueKind.False => false,
            JsonValueKind.Null => null,
            _ => element.GetRawText()
        };
    }

    /// <summary>
    /// 按点号路径取子节点
    /// </summary>
    private static JsonElement? Navigate(JsonElement root, string? path)
    {
        if (string.IsNullOrWhiteSpace(path))
        {
            return root;
        }

        var current = root;
        foreach (var segment in path.Split('.', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            if (current.ValueKind == JsonValueKind.Array && int.TryParse(segment, out var index))
            {
                if (index < 0 || index >= current.GetArrayLength())
                {
                    return null;
                }

                current = current[index];
                continue;
            }

            if (current.ValueKind != JsonValueKind.Object || !current.TryGetProperty(segment, out var next))
            {
                return null;
            }

            current = next;
        }

        return current;
    }

    /// <summary>
    /// 替换 {{参数}} 占位符（URL 做转义，正文/请求头保留原文由配置自己保证格式）
    /// </summary>
    private static string ReplacePlaceholders(string template, Dictionary<string, string?> values, bool escape)
    {
        return Placeholder.Replace(template, match =>
        {
            var name = match.Groups[1].Value;
            if (!values.TryGetValue(name, out var value))
            {
                return string.Empty;
            }

            return escape ? Uri.EscapeDataString(value ?? string.Empty) : value ?? string.Empty;
        });
    }
}
