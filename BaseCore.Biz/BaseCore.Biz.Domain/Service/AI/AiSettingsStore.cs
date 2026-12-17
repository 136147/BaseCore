using System;

namespace BaseCore.Biz.Domain
{
    /// <summary>
    /// AI 服务设置的运行时快照（来自 SYS_CONFIG 的平台行）。
    /// </summary>
    public sealed class AiSettings
    {
        /// <summary>总开关：关掉后右下角不再出现智能宠物，接口也拒绝调用上游。</summary>
        public bool Enabled { get; set; } = true;

        /// <summary>厂家标识，见 <see cref="AiProviders"/>。</summary>
        public string Provider { get; set; } = AiProviders.DeepSeek;

        /// <summary>OpenAI 兼容的接口根地址（不含 /chat/completions）。</summary>
        public string BaseUrl { get; set; } = string.Empty;

        /// <summary>模型标识。</summary>
        public string Model { get; set; } = string.Empty;

        /// <summary>接口密钥（只在服务端使用，界面回显一律打码）。</summary>
        public string ApiKey { get; set; } = string.Empty;

        /// <summary>温度：后台操作类问答不需要发散，默认 0.3。</summary>
        public decimal Temperature { get; set; } = 0.3m;

        /// <summary>
        /// 语音输入开关（离线 Vosk 识别）。模型已随程序发布，所以默认开；关掉后宠物面板里的麦克风变灰、点了没反应。
        /// </summary>
        public bool VoiceEnabled { get; set; }

        /// <summary>
        /// 离线语音模型目录：留空即用随程序发布的 <c>vosk-model-small-cn-0.22</c>（部署时与 BaseCore.dll 同级）；
        /// 只有要换模型（例如换大模型）时才需要填绝对路径，填了但不可用时也会回落到随程序发布的那份。
        /// </summary>
        public string VoiceModelPath { get; set; } = string.Empty;

        /// <summary>补齐厂家默认值后的设置（BaseUrl / Model 为空时回落到厂家默认）。</summary>
        public AiSettings WithDefaults()
        {
            var entry = AiProviders.Get(Provider);
            return new AiSettings
            {
                Enabled = Enabled,
                Provider = entry.Id,
                BaseUrl = string.IsNullOrWhiteSpace(BaseUrl) ? entry.BaseUrl : BaseUrl.Trim(),
                Model = string.IsNullOrWhiteSpace(Model) ? entry.Model : Model.Trim(),
                ApiKey = ApiKey?.Trim() ?? string.Empty,
                Temperature = Temperature < 0 ? 0 : Temperature > 2 ? 2 : Temperature,
                VoiceEnabled = VoiceEnabled,
                VoiceModelPath = (VoiceModelPath ?? string.Empty).Trim()
            };
        }

        /// <summary>能不能真正发起对话：开关开着、有地址、有模型、有密钥。</summary>
        public bool IsUsable => Enabled
            && !string.IsNullOrWhiteSpace(WithDefaults().BaseUrl)
            && !string.IsNullOrWhiteSpace(WithDefaults().Model)
            && !string.IsNullOrWhiteSpace(ApiKey);
    }

    /// <summary>
    /// 内置厂家目录：都是 OpenAI 兼容协议（<c>{BaseUrl}/chat/completions</c>），
    /// 所以一套请求代码就能覆盖全部；新增厂家只往 <see cref="All"/> 里加一条。
    /// </summary>
    public static class AiProviders
    {
        public const string DeepSeek = "deepseek";

        public sealed record Entry(string Id, string Label, string BaseUrl, string Model, string KeyHint);

        public static readonly IReadOnlyList<Entry> All = new List<Entry>
        {
            new(DeepSeek, "DeepSeek（深度求索）", "https://api.deepseek.com", "deepseek-flash", "sk-...（DeepSeek 开放平台创建）"),
            new("openai", "OpenAI", "https://api.openai.com/v1", "gpt-4o-mini", "sk-..."),
            new("moonshot", "月之暗面 Kimi", "https://api.moonshot.cn/v1", "moonshot-v1-8k", "sk-..."),
            new("zhipu", "智谱 GLM", "https://open.bigmodel.cn/api/paas/v4", "glm-4-flash", "密钥形如 xxxx.yyyy"),
            new("dashscope", "阿里云百炼（通义千问）", "https://dashscope.aliyuncs.com/compatible-mode/v1", "qwen-plus", "sk-..."),
            new("custom", "自定义（OpenAI 兼容）", string.Empty, string.Empty, "填写任意 OpenAI 兼容服务的密钥")
        };

        /// <summary>
        /// 内置的常见模型名：厂家目录（<c>GET /models</c>）在没配密钥时一律 401，
        /// 所以下拉里至少要有一份「离线可选项」——用户不填密钥也能先把模型选上。
        /// 真实的可用清单仍以前端「重新拉取」为准（密钥填好后能拉到厂家当前的全部模型）。
        /// </summary>
        public static readonly IReadOnlyDictionary<string, IReadOnlyList<string>> BuiltInModels =
            new Dictionary<string, IReadOnlyList<string>>(StringComparer.OrdinalIgnoreCase)
            {
                [DeepSeek] = new[] { "deepseek-flash", "deepseek-chat", "deepseek-reasoner" },
                ["openai"] = new[] { "gpt-4o-mini", "gpt-4o", "gpt-4.1-mini", "gpt-4.1", "o3-mini" },
                ["moonshot"] = new[] { "moonshot-v1-8k", "moonshot-v1-32k", "moonshot-v1-128k", "kimi-k2-0905-preview" },
                ["zhipu"] = new[] { "glm-4-flash", "glm-4-air", "glm-4-plus", "glm-4v-flash" },
                ["dashscope"] = new[] { "qwen-plus", "qwen-turbo", "qwen-max", "qwen-long", "qwen-vl-plus" }
            };

        /// <summary>取某厂家的内置常见模型；自定义厂家没有内置项（连 BaseUrl 都是空的）。</summary>
        public static IReadOnlyList<string> ModelsOf(string? id)
        {
            return BuiltInModels.TryGetValue(Get(id).Id, out var models) ? models : Array.Empty<string>();
        }

        public static Entry Get(string? id)
        {
            if (!string.IsNullOrWhiteSpace(id))
            {
                var hit = All.FirstOrDefault(x => string.Equals(x.Id, id.Trim(), StringComparison.OrdinalIgnoreCase));
                if (hit is not null)
                {
                    return hit;
                }
            }

            return All[0];
        }
    }

    /// <summary>
    /// AI 设置的存取：平台级单行配置写在 SYS_CONFIG 的平台行（TenantId = PLATFORM），
    /// 复用登录验证码 / 功能开关的同一套约定，演示库没开 InitDB 也能用（不新增表）。
    /// </summary>
    /// <remarks>
    /// 为什么不是 appsettings：用户要求在「平台配置」页面里改 Key、选厂家和模型，改配置文件要重启；
    /// 为什么不是新表：本仓库演示库/线上库都不开 InitDB（CodeFirst 不会补表），
    /// 新表在存量库里不存在会直接 500，SYS_CONFIG 是既有表且已有平台行范式。
    /// 注意 SYS_CONFIG 的列宽：Code/Name 各 20、Value 100，密钥超过 100 字符会写不进去，保存时显式报错。
    /// </remarks>
    public sealed class AiSettingsStore(ISqlSugarClient db)
    {
        /// <summary>平台行的租户编码占位值（与 UiLoginSettingController.PlatformScope 同一口径）。</summary>
        public const string PlatformScope = "PLATFORM";

        public const string EnabledCode = "ai.enabled";
        public const string ProviderCode = "ai.provider";
        public const string BaseUrlCode = "ai.baseUrl";
        public const string ModelCode = "ai.model";
        public const string ApiKeyCode = "ai.apiKey";
        public const string TemperatureCode = "ai.temperature";
        public const string VoiceEnabledCode = "ai.voiceEnabled";
        public const string VoiceModelPathCode = "ai.voiceModelPath";

        /// <summary>SYS_CONFIG.Value 的列宽，超了直接拒绝，别等数据库报 22001。</summary>
        public const int MaxValueLength = 100;

        public async Task<AiSettings> LoadAsync()
        {
            var rows = await db.Queryable<SysConfig>()
                .ForPlatform()
                .Where(x => !x.IsDeleted && x.TenantId == PlatformScope)
                .Where(x => x.Code == EnabledCode || x.Code == ProviderCode || x.Code == BaseUrlCode
                            || x.Code == ModelCode || x.Code == ApiKeyCode || x.Code == TemperatureCode
                            || x.Code == VoiceEnabledCode || x.Code == VoiceModelPathCode)
                .ToListAsync();

            string? ValueOf(string code) => rows.FirstOrDefault(x => x.Code == code)?.Value;

            var settings = new AiSettings
            {
                Enabled = !bool.TryParse(ValueOf(EnabledCode), out var enabled) || enabled,
                Provider = string.IsNullOrWhiteSpace(ValueOf(ProviderCode)) ? AiProviders.DeepSeek : ValueOf(ProviderCode)!,
                BaseUrl = ValueOf(BaseUrlCode) ?? string.Empty,
                Model = ValueOf(ModelCode) ?? string.Empty,
                ApiKey = ValueOf(ApiKeyCode) ?? string.Empty,
                Temperature = decimal.TryParse(ValueOf(TemperatureCode), out var temperature) ? temperature : 0.3m,
                // 语音模型随程序发布了（2026-11-25），所以没存过这行时默认就是开：
                // 只有平台配置里明确关掉（存成 false）才不启用，避免新部署还得先去勾一下才有麦克风
                VoiceEnabled = !bool.TryParse(ValueOf(VoiceEnabledCode), out var voiceEnabled) || voiceEnabled,
                VoiceModelPath = ValueOf(VoiceModelPathCode) ?? string.Empty
            };

            return settings.WithDefaults();
        }

        public async Task SaveAsync(AiSettings settings)
        {
            settings = settings.WithDefaults();

            await UpsertAsync(EnabledCode, "AI 助手开关", settings.Enabled ? "true" : "false");
            await UpsertAsync(ProviderCode, "AI 厂家", settings.Provider);
            await UpsertAsync(BaseUrlCode, "AI 接口地址", settings.BaseUrl);
            await UpsertAsync(ModelCode, "AI 模型", settings.Model);

            // 密钥留空 = 不修改（界面上永远只回显打码值，不能因为"没填"把真 Key 覆盖掉）
            if (!string.IsNullOrWhiteSpace(settings.ApiKey))
            {
                if (settings.ApiKey.Length > MaxValueLength)
                {
                    throw new InvalidOperationException($"密钥长度 {settings.ApiKey.Length} 超过配置表上限 {MaxValueLength} 字符，请换用更短的密钥或改用自定义短密钥。");
                }

                await UpsertAsync(ApiKeyCode, "AI 密钥", settings.ApiKey);
            }

            await UpsertAsync(TemperatureCode, "AI 温度", settings.Temperature.ToString("0.##"));
            await UpsertAsync(VoiceEnabledCode, "语音输入开关", settings.VoiceEnabled ? "true" : "false");
            await UpsertAsync(VoiceModelPathCode, "语音模型目录", settings.VoiceModelPath);
        }

        /// <summary>清空密钥（换厂家时用）。</summary>
        public async Task ClearApiKeyAsync()
        {
            await UpsertAsync(ApiKeyCode, "AI 密钥", string.Empty);
        }

        /// <summary>
        /// 写一行平台配置。**不要写 Att1/Att2**：`BaseModel` 里这两列是 varchar(10)，
        /// 早期版本把「已配置（界面只回显末 4 位）」这类说明塞进 Att1，保存时直接
        /// `22001: value too long for type character varying(10)`（2026-11-22 用户报障）。
        /// 配置项的含义靠 Name 表达就够了，说明文案留在界面里。
        /// </summary>
        private async Task UpsertAsync(string code, string name, string value)
        {
            if (value.Length > MaxValueLength)
            {
                throw new InvalidOperationException($"配置项 {code} 的值超过 {MaxValueLength} 字符，无法保存。");
            }

            var row = await db.Queryable<SysConfig>()
                .ForPlatform()
                .Where(x => !x.IsDeleted && x.TenantId == PlatformScope && x.Code == code)
                .FirstAsync();

            var now = DateTime.Now;
            var userId = HttpContextHelper.UserId;

            if (row is null)
            {
                await db.Insertable(new SysConfig
                {
                    Id = Yitter.IdGenerator.YitIdHelper.NextId(),
                    Code = code,
                    Name = name,
                    Value = value,
                    TenantId = PlatformScope,
                    OrgId = 1,
                    IsDeleted = false,
                    IsEnabled = true,
                    CreatedId = userId > 0 ? userId : 1,
                    CreatedTime = now
                }).ExecuteCommandAsync();
                return;
            }

            row.Value = value;
            row.Name = name;
            row.IsDeleted = false;
            row.UpdatedId = userId;
            row.UpdatedTime = now;
            await db.Updateable(row)
                .UpdateColumns(x => new { x.Value, x.Name, x.IsDeleted, x.UpdatedId, x.UpdatedTime })
                .ExecuteCommandAsync();
        }
    }
}
