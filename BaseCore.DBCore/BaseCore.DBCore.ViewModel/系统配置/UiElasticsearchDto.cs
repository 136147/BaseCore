using System.Collections.Generic;

namespace BaseCore.DBCore.ViewModel
{
    /// <summary>
    /// Elasticsearch 连接/索引状态（平台配置页的 ES 卡片与运维自检接口共用）。
    /// 一律「不抛异常」：连不上、没启用都体现在 <see cref="Enabled"/> / <see cref="Connected"/> / <see cref="Message"/> 上，
    /// 部署机没装 ES 时页面照旧能打开，只是显示「未连接」。
    /// </summary>
    public sealed class UiEsStatusOut
    {
        /// <summary>配置里 <c>Elasticsearch:Enabled</c> 是否为 true</summary>
        public bool Enabled { get; set; }

        /// <summary>真的连上了（Ping 成功）</summary>
        public bool Connected { get; set; }

        /// <summary>当前使用的地址（配置值，含端口）</summary>
        public string Url { get; set; } = string.Empty;

        /// <summary>当前使用的索引名</summary>
        public string IndexName { get; set; } = string.Empty;

        /// <summary>集群版本号（连上时才有）</summary>
        public string? Version { get; set; }

        /// <summary>索引是否已存在</summary>
        public bool IndexExists { get; set; }

        /// <summary>索引里的文档数（索引不存在时为 0）</summary>
        public long DocumentCount { get; set; }

        /// <summary>本次探测耗时（毫秒），排查慢/超时用</summary>
        public long ElapsedMs { get; set; }

        /// <summary>给界面直接显示的一句话：连上了 / 没启用 / 连不上（附原因）</summary>
        public string Message { get; set; } = string.Empty;
    }

    /// <summary>
    /// ES 设置的回显：库里（SYS_CONFIG 平台行）为准，没配过的项回落到 appsettings 的备用值。
    /// 口令不回显明文，只回 <see cref="HasPassword"/>。
    /// </summary>
    public sealed class UiEsSettingsOut
    {
        public bool Enabled { get; set; }

        public string Url { get; set; } = string.Empty;

        public string IndexName { get; set; } = string.Empty;

        public string Username { get; set; } = string.Empty;

        /// <summary>口令是否已配置（界面据此显示「已配置，留空不修改」）</summary>
        public bool HasPassword { get; set; }

        public int TimeoutSeconds { get; set; }

        public int PageSize { get; set; }

        /// <summary>appsettings 里的备用地址（界面上作为占位提示，让人知道配置文件兜底了什么）</summary>
        public string FallbackUrl { get; set; } = string.Empty;

        /// <summary>appsettings 里的备用索引名</summary>
        public string FallbackIndexName { get; set; } = string.Empty;
    }

    /// <summary>ES 设置的提交：口令留空 = 不修改。</summary>
    public sealed class UiEsSettingsIn
    {
        public bool Enabled { get; set; }

        public string? Url { get; set; }

        public string? IndexName { get; set; }

        public string? Username { get; set; }

        public string? Password { get; set; }

        public int TimeoutSeconds { get; set; }

        public int PageSize { get; set; }
    }

    /// <summary>
    /// 检索入参：关键字 + 分页。关键字为空时按「最近写入」返回，方便确认索引里到底有没有数据。
    /// </summary>
    public sealed class UiEsSearchIn
    {
        public string? Keyword { get; set; }

        /// <summary>1 起（界面传页码，服务端换算 offset）</summary>
        public int Page { get; set; } = 1;

        /// <summary>每页条数；小于等于 0 时取配置 <c>Elasticsearch:DefaultPageSize</c></summary>
        public int Size { get; set; }
    }

    /// <summary>一条命中：主键 + 索引 + 得分 + 扁平化后的字符串字段（界面只做查看，不做编辑）。</summary>
    public sealed class UiEsDocumentOut
    {
        public string Id { get; set; } = string.Empty;

        public string Index { get; set; } = string.Empty;

        public double? Score { get; set; }

        public Dictionary<string, string?> Fields { get; set; } = new();
    }

    /// <summary>检索结果：失败也不抛，原因写在 Message 里（与 AI「拉取模型」同一套口径）。</summary>
    public sealed class UiEsSearchOut
    {
        public bool Succeeded { get; set; }

        /// <summary>命中总数（不是本页条数）</summary>
        public long Total { get; set; }

        public List<UiEsDocumentOut> Items { get; set; } = new();

        public string Message { get; set; } = string.Empty;

        public long ElapsedMs { get; set; }
    }
}
