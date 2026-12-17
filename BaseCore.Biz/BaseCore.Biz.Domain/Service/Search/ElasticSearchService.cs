using System.Diagnostics;
using System.Text.Json;
using BaseCore.DBCore.ViewModel;
using Elastic.Clients.Elasticsearch;
using Elastic.Clients.Elasticsearch.QueryDsl;
using Elastic.Transport;

namespace BaseCore.Biz.Domain.Service.Search;

/// <summary>
/// Elasticsearch 服务契约：索引管理、单条写入/删除、检索、连通性自检。
/// </summary>
/// <remarks>
/// 为什么单独抽一层：ES 只该通过这一个入口被业务使用 —— 平台配置页的状态卡片、运维自检接口，
/// 以及以后接上来的「操作日志 / 接口日志 / 物料全文检索」都调同一套方法，
/// 免得每个功能各自 new 一个 <see cref="ElasticsearchClient"/>、各自处理超时与认证。
/// **所有方法都不抛异常**：连不上、没启用、索引不存在都体现在返回值里，调用方（界面）照旧能渲染。
/// </remarks>
public interface IElasticSearchService
{
    /// <summary>连接 + 索引状态（配置未启用时直接返回 Enabled=false，不去连端口）</summary>
    Task<UiEsStatusOut> GetStatusAsync(CancellationToken ct = default);

    /// <summary>只测连通性（Ping），用于「测试连接」按钮</summary>
    Task<bool> TestAsync(CancellationToken ct = default);

    /// <summary>索引不存在就建（幂等），返回建完后的状态</summary>
    Task<UiEsStatusOut> EnsureIndexAsync(CancellationToken ct = default);

    /// <summary>检索：关键字为空时按最近写入返回（用来确认索引里有没有数据）</summary>
    Task<UiEsSearchOut> SearchAsync(UiEsSearchIn? input, CancellationToken ct = default);

    /// <summary>写入/覆盖一条文档（Id 相同即覆盖）</summary>
    Task<bool> IndexAsync(string id, IReadOnlyDictionary<string, object?> document, CancellationToken ct = default);

    /// <summary>按 Id 删除一条文档</summary>
    Task<bool> DeleteAsync(string id, CancellationToken ct = default);
}

/// <summary>
/// 基于官方客户端 <c>Elastic.Clients.Elasticsearch</c>（8.17.3）的实现。
/// </summary>
/// <remarks>
/// 设置每次调用都从 <see cref="ElasticsearchSettingsStore"/> 现取（SYS_CONFIG 的平台行，appsettings 只兜底），
/// 所以在「平台配置 · Elasticsearch」里改完开关/地址保存后**立刻生效，不用重启宿主**；
/// 客户端仍按「地址 + 认证 + 超时」这些签名复用单例（它内部持有连接池，按请求 new 会一直泄漏连接），
/// 签名一变才重建。
/// </remarks>
public sealed class ElasticSearchService(ElasticsearchSettingsStore store) : IElasticSearchService
{
    private static readonly JsonSerializerOptions FlatJsonOptions = new() { WriteIndented = false };
    private static readonly object Gate = new();

    private static ElasticsearchClient? _client;
    private static string? _clientSignature;

    /// <summary>按当前设置取客户端：签名没变就复用。</summary>
    private static ElasticsearchClient ClientOf(ElasticsearchSettings settings)
    {
        var signature = settings.Signature;
        lock (Gate)
        {
            if (_client is null || !string.Equals(_clientSignature, signature, StringComparison.Ordinal))
            {
                _client = Create(settings);
                _clientSignature = signature;
            }

            return _client;
        }
    }

    private static ElasticsearchClient Create(ElasticsearchSettings settings)
    {
        var url = settings.Url.TrimEnd('/');
        var clientSettings = new ElasticsearchClientSettings(new Uri(url))
            .DefaultIndex(settings.IndexName)
            .RequestTimeout(TimeSpan.FromSeconds(settings.TimeoutSeconds));

        if (!string.IsNullOrWhiteSpace(settings.Username))
        {
            clientSettings = clientSettings.Authentication(
                new BasicAuthentication(settings.Username, settings.Password ?? string.Empty));
        }

        return new ElasticsearchClient(clientSettings);
    }

    public async Task<UiEsStatusOut> GetStatusAsync(CancellationToken ct = default)
    {
        var settings = await store.LoadAsync();
        var status = BuildStatus(settings);
        if (!status.Enabled)
        {
            status.Message = "Elasticsearch 未启用（到「平台配置 · Elasticsearch」打开开关并保存）。";
            return status;
        }

        var watch = Stopwatch.StartNew();
        try
        {
            var client = ClientOf(settings);
            var info = await client.InfoAsync(ct);
            if (!info.IsValidResponse)
            {
                status.Message = Describe(info.ApiCallDetails);
                return status;
            }

            status.Connected = true;
            status.Version = info.Version?.Number;

            var exists = await client.Indices.ExistsAsync(status.IndexName, ct);
            status.IndexExists = exists.Exists;
            if (status.IndexExists)
            {
                var count = await client.CountAsync<object>(c => c.Indices(status.IndexName), ct);
                if (count.IsValidResponse)
                {
                    status.DocumentCount = count.Count;
                }
            }

            status.Message = status.IndexExists
                ? $"已连接 {status.Url}（ES {status.Version}），索引 {status.IndexName} 有 {status.DocumentCount} 条文档。"
                : $"已连接 {status.Url}（ES {status.Version}），索引 {status.IndexName} 还不存在，点「建立索引」创建。";
        }
        catch (Exception ex)
        {
            status.Message = "连接 Elasticsearch 失败：" + ex.Message;
        }
        finally
        {
            watch.Stop();
            status.ElapsedMs = watch.ElapsedMilliseconds;
        }

        return status;
    }

    public async Task<bool> TestAsync(CancellationToken ct = default)
    {
        var settings = await store.LoadAsync();
        if (!settings.Enabled)
        {
            return false;
        }

        try
        {
            var response = await ClientOf(settings).PingAsync(ct);
            return response.IsValidResponse;
        }
        catch
        {
            return false;
        }
    }

    public async Task<UiEsStatusOut> EnsureIndexAsync(CancellationToken ct = default)
    {
        var settings = await store.LoadAsync();
        var status = BuildStatus(settings);
        if (!status.Enabled)
        {
            status.Message = "Elasticsearch 未启用（到「平台配置 · Elasticsearch」打开开关并保存），不能建索引。";
            return status;
        }

        try
        {
            var client = ClientOf(settings);
            var exists = await client.Indices.ExistsAsync(status.IndexName, ct);
            if (exists.Exists)
            {
                var current = await GetStatusAsync(ct);
                current.Message = $"索引 {status.IndexName} 已存在，没有重复创建。";
                return current;
            }

            var created = await client.Indices.CreateAsync(status.IndexName, ct);
            if (!created.IsValidResponse)
            {
                status.Message = Describe(created.ApiCallDetails);
                return status;
            }

            var after = await GetStatusAsync(ct);
            after.Message = $"索引 {status.IndexName} 已创建。";
            return after;
        }
        catch (Exception ex)
        {
            status.Message = "建立索引失败：" + ex.Message;
            return status;
        }
    }

    public async Task<UiEsSearchOut> SearchAsync(UiEsSearchIn? input, CancellationToken ct = default)
    {
        var settings = await store.LoadAsync();
        var result = new UiEsSearchOut();
        if (!settings.Enabled)
        {
            result.Message = "Elasticsearch 未启用（到「平台配置 · Elasticsearch」打开开关并保存）。";
            return result;
        }

        var keyword = input?.Keyword?.Trim() ?? string.Empty;
        var size = input is { Size: > 0 } ? Math.Min(input.Size, 200) : settings.PageSize;
        var page = input is { Page: > 0 } ? input.Page : 1;
        var from = (page - 1) * size;

        var watch = Stopwatch.StartNew();
        try
        {
            var indexName = settings.IndexName;
            var response = await ClientOf(settings).SearchAsync<Dictionary<string, JsonElement>>(s =>
            {
                s.Indices(indexName)
                    .From(from)
                    .Size(size);

                if (string.IsNullOrWhiteSpace(keyword))
                {
                    s.Query(q => q.MatchAll(_ => { }));
                }
                else
                {
                    s.Query(q => q.QueryString(qs => qs.Query(keyword).DefaultOperator(Operator.And)));
                }
            }, ct);

            if (!response.IsValidResponse)
            {
                result.Message = Describe(response.ApiCallDetails);
                return result;
            }

            result.Succeeded = true;
            result.Total = response.Total;
            foreach (var hit in response.Hits)
            {
                result.Items.Add(new UiEsDocumentOut
                {
                    Id = hit.Id ?? string.Empty,
                    Index = hit.Index ?? indexName,
                    Score = hit.Score,
                    Fields = Flatten(hit.Source)
                });
            }

            result.Message = result.Total == 0
                ? (string.IsNullOrWhiteSpace(keyword) ? "索引里还没有文档。" : $"没有命中「{keyword}」的文档。")
                : $"命中 {result.Total} 条，本页 {result.Items.Count} 条。";
        }
        catch (Exception ex)
        {
            result.Message = "检索失败：" + ex.Message;
        }
        finally
        {
            watch.Stop();
            result.ElapsedMs = watch.ElapsedMilliseconds;
        }

        return result;
    }

    public async Task<bool> IndexAsync(string id, IReadOnlyDictionary<string, object?> document, CancellationToken ct = default)
    {
        var settings = await store.LoadAsync();
        if (!settings.Enabled || string.IsNullOrWhiteSpace(id))
        {
            return false;
        }

        try
        {
            var response = await ClientOf(settings).IndexAsync(document, i => i.Index(settings.IndexName).Id(id), ct);
            return response.IsValidResponse;
        }
        catch
        {
            return false;
        }
    }

    public async Task<bool> DeleteAsync(string id, CancellationToken ct = default)
    {
        var settings = await store.LoadAsync();
        if (!settings.Enabled || string.IsNullOrWhiteSpace(id))
        {
            return false;
        }

        try
        {
            var response = await ClientOf(settings).DeleteAsync(id, d => d.Index(settings.IndexName), ct);
            return response.IsValidResponse;
        }
        catch
        {
            return false;
        }
    }

    private static UiEsStatusOut BuildStatus(ElasticsearchSettings settings) => new()
    {
        Enabled = settings.Enabled,
        Url = settings.Url,
        IndexName = settings.IndexName
    };

    /// <summary>把客户端响应里的错误信息压成一句话：界面和日志都只需要这一句</summary>
    private static string Describe(ApiCallDetails? details)
    {
        if (details is null)
        {
            return "Elasticsearch 请求失败（没有拿到响应详情）。";
        }

        var original = details.OriginalException?.Message;
        if (!string.IsNullOrWhiteSpace(original))
        {
            return "连接 Elasticsearch 失败：" + original;
        }

        var debug = details.DebugInformation;
        if (!string.IsNullOrWhiteSpace(debug))
        {
            return "Elasticsearch 返回异常：" + debug.Trim();
        }

        return $"Elasticsearch 返回 HTTP {(int)details.HttpStatusCode}。";
    }

    /// <summary>把文档字段摊平成「字段名 → 字符串」，只给界面查看：嵌套对象/数组保留 JSON，超长截断。</summary>
    private static Dictionary<string, string?> Flatten(Dictionary<string, JsonElement>? source)
    {
        var fields = new Dictionary<string, string?>(StringComparer.OrdinalIgnoreCase);
        if (source is null)
        {
            return fields;
        }

        foreach (var (key, value) in source)
        {
            fields[key] = value.ValueKind switch
            {
                JsonValueKind.String => value.GetString(),
                JsonValueKind.Null or JsonValueKind.Undefined => null,
                JsonValueKind.True => "true",
                JsonValueKind.False => "false",
                JsonValueKind.Number => value.GetRawText(),
                _ => Truncate(value.GetRawText())
            };
        }

        return fields;
    }

    private static string Truncate(string text)
    {
        const int max = 300;
        if (text.Length <= max)
        {
            return text;
        }

        try
        {
            _ = JsonSerializer.Serialize(text, FlatJsonOptions);
        }
        catch
        {
            // 只是截断，序列化失败不影响返回
        }

        return text[..max] + "…";
    }
}
