using BaseCore.Biz.Domain.Service.Search;
using BaseCore.DBCore.ViewModel;
using Furion.FriendlyException;

namespace BaseCore.Biz.Application.Controller
{
    /// <summary>
    /// Elasticsearch 运维接口：连接/索引状态、连通性自检、建立索引、关键字检索。
    /// </summary>
    /// <remarks>
    /// ①只给平台管理员用（平台配置页的 ES 卡片），控制器里再校一次平台身份，不靠「页面上没入口」兜底；
    /// ②所有动作都**不抛异常**：没启用、没装 ES、索引不存在都当作正常结果返回，页面照旧能渲染（与 AI「拉取模型」同一套口径）；
    /// ③权限码按控制器名推导：<c>ui_elasticsearch:settings|save|status|test|ensure_index|search</c>，
    ///   按钮由 <c>DBSeedService.Menus.cs</c> 的 <c>PlatformPermissionSeeds</c> 挂在「平台配置」页签下；
    /// ④设置存 <c>SYS_CONFIG</c> 平台行（<c>es.enabled</c>/<c>es.url</c>/…），appsettings 只是没有配过时的备用值，
    ///   所以在页面上保存后**立刻生效**，不需要重启宿主。
    /// </remarks>
    [ApiDescriptionSettings("平台服务", Tag = "Elasticsearch", Description = "Elasticsearch 设置、状态、索引与检索")]
    public class UiElasticsearchController(IElasticSearchService es, ElasticsearchSettingsStore store) : IDynamicApiController
    {
        /// <summary>读取 ES 设置（库里为准，没配过的项回落到 appsettings 备用值；口令只回「是否已配置」）。</summary>
        public async Task<UiEsSettingsOut> LoadSettings()
        {
            EnsurePlatformUser();

            var settings = await store.LoadAsync();
            return new UiEsSettingsOut
            {
                Enabled = settings.Enabled,
                Url = settings.Url,
                IndexName = settings.IndexName,
                Username = settings.Username,
                HasPassword = ElasticsearchSettingsStore.HasPassword(settings),
                TimeoutSeconds = settings.TimeoutSeconds,
                PageSize = settings.PageSize,
                FallbackUrl = AppSettingsConfigHelper.EsUrl,
                FallbackIndexName = AppSettingsConfigHelper.EsIndexName
            };
        }

        /// <summary>保存 ES 设置（口令留空 = 不修改），保存后立即生效。</summary>
        [HttpPost]
        public async Task<UiEsSettingsOut> SaveSettings(UiEsSettingsIn? data)
        {
            EnsurePlatformUser();

            if (data is null)
            {
                throw Oops.Err(400, "没有收到要保存的 Elasticsearch 设置");
            }

            var url = (data.Url ?? string.Empty).Trim();
            if (!string.IsNullOrWhiteSpace(url))
            {
                if (!Uri.TryCreate(url, UriKind.Absolute, out var uri)
                    || (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps))
                {
                    throw Oops.Err(400, "Elasticsearch 地址要以 http:// 或 https:// 开头，例如 http://127.0.0.1:9200");
                }
            }

            await store.SaveAsync(new ElasticsearchSettings
            {
                Enabled = data.Enabled,
                Url = url,
                IndexName = (data.IndexName ?? string.Empty).Trim(),
                Username = (data.Username ?? string.Empty).Trim(),
                Password = (data.Password ?? string.Empty).Trim(),
                TimeoutSeconds = data.TimeoutSeconds,
                PageSize = data.PageSize
            });

            return await LoadSettings();
        }

        /// <summary>连接与索引状态（配置未启用时 Enabled=false，不去连端口）。</summary>
        /// <remarks>
        /// 用 POST 不用 GET：后台界面走的是 <c>UiApiClient.PostAsync</c>（只实现了 POST 通道），
        /// 与 UiAiController 的 LoadSettings 同一口径；动作名推导不出 list/upd 之类的约定动词。
        /// </remarks>
        public async Task<UiEsStatusOut> Status()
        {
            EnsurePlatformUser();
            return await es.GetStatusAsync();
        }

        /// <summary>只测连通性（Ping），用于卡片上的「测试连接」。</summary>
        [HttpPost]
        public async Task<UiEsStatusOut> Test()
        {
            EnsurePlatformUser();

            var status = await es.GetStatusAsync();
            var ok = await es.TestAsync();
            status.Connected = ok;
            status.Message = ok
                ? $"连接正常（{status.Url}，ES {status.Version ?? "版本未知"}）。"
                : $"连不上 {status.Url}：{status.Message}";
            return status;
        }

        /// <summary>索引不存在就建（幂等），建完返回最新状态。</summary>
        [HttpPost]
        public async Task<UiEsStatusOut> EnsureIndex()
        {
            EnsurePlatformUser();
            return await es.EnsureIndexAsync();
        }

        /// <summary>关键字检索（空关键字 = 按最近写入返回，用来确认索引里有没有数据）。</summary>
        [HttpPost]
        public async Task<UiEsSearchOut> Search(UiEsSearchIn? data)
        {
            EnsurePlatformUser();
            return await es.SearchAsync(data);
        }

        /// <summary>平台管理员校验：ES 卡片只在平台配置页出现，接口也不能被租户身份调用。</summary>
        private static void EnsurePlatformUser()
        {
            if (App.User?.FindFirst(TokenEnum.IsPlatformUser)?.Value != "true")
            {
                throw Oops.Err(403, "只有平台管理员可以使用 Elasticsearch 接口");
            }
        }
    }
}
