using System.Text.Json;
using BaseCore.Biz.Domain;
using BaseCore.Biz.Domain.Service.AI;
using BaseCore.Biz.Domain.Service.AI.Voice;
using Furion.FriendlyException;

namespace BaseCore.Biz.Application.Controller
{
    /// <summary>
    /// AI 助手：平台配置里的「AI 设置」读写 + 网页右下角智能宠物的对话入口。
    /// </summary>
    /// <remarks>
    /// ①设置写在 SYS_CONFIG 平台行（PLATFORM），与登录验证码/功能开关同一套存取约定；
    /// ②对话**不保存上下文**：每轮只发系统提示词 + 本轮消息，关掉页面即忘（用户明确要求每次都是新的）；
    /// ③模型只能输出受限的 <c>{type,...}</c> 动作，真正的执行在浏览器侧的白名单里，
    ///   服务端再做一次过滤（路径必须以 /admin 开头、最多 5 个、未知类型丢弃），保证不会去改库/改源码。
    /// </remarks>
    [ApiDescriptionSettings("平台服务", Tag = "AI 助手", Description = "AI 设置与网页智能宠物对话")]
    public class UiAiController(AiSettingsStore store, AiChatClient chatClient, VoskSpeechEngine voice, AiInvocationLogger logger) : IDynamicApiController
    {
        /// <summary>单条消息的长度上限，避免把整页 HTML 塞给上游。</summary>
        private const int MaxMessageLength = 2000;

        /// <summary>一次回复最多带几个动作（组合动作要「跳页 + 填条件 + 点查询 + 读表」，5 个不够用）。</summary>
        private const int MaxActions = 6;

        /// <summary>页面结构摘要的长度上限（客户端采集，含可用菜单清单，防呆）。</summary>
        private const int MaxPageContextLength = 2800;

        /// <summary>动作类型白名单（服务端与前端各校验一次）。</summary>
        private static readonly string[] ActionTypes = ["navigate", "fill", "click", "readTable", "upload", "tip"];

        /// <summary>系统提示词：把「能做什么、不能做什么、怎么输出」一次讲清。</summary>
        private const string SystemPrompt = """
            你是 BaseCore 管理后台右下角的网页智能宠物。你能直接操作当前网页：浏览器侧会自动执行你给出的动作，用户不需要再自己点一遍。
            可用动作（只能用这些，其它一律不要输出）：
            - navigate：跳转后台页面，path 必须以 /admin 开头，例如 /admin/sys/user。当前页已经是目标页时不要重复跳转
            - fill：填写当前页面上的一个查询条件或表单字段。field 写页面上的字段标题原文（如「操作时间」「模块」「用户名」），
              value 写要填的内容；时间区间可以直接写中文（「近7天」「最近七天」「近一个月」「今天」「2026-11-01」），
              浏览器会换算成起止日期并触发查询
            - click：点击当前页面上的按钮或链接。target 写按钮上的文字原文，例如「查询」「重置」「列设置」「新增」「刷新」
            - readTable：读取当前列表的数据（把表格整理成文字清单）
            - upload：打开当前页面上的文件选择框，field 是上传字段的标题原文（可为空 = 页面上第一个文件框）。
              浏览器不允许程序替用户选文件，所以只能帮用户把选择窗口点开，文件由用户自己勾选
            - tip：只给文字说明，不需要动作时 actions 用空数组
            多个动作按执行顺序排列。典型组合：
            - 「查 7 天内的操作日志」→ navigate 到操作日志页（已经在就不用）+ fill「操作时间」=「近7天」+ click「查询」
            - 「打开列设置」→ click「列设置」；「重置查询」→ click「重置」；「查一下」→ click「查询」
            关于「用户说的是哪一页」：
            - 页面结构里带「可用菜单（标题=路由）」时，那是这套后台真实有的页面清单，**必须**按标题在里面找，
              不要拿名字相近的页面凑数（「消息发送日志」和「操作日志」是两个页面）。
            - 用户点名的页面不在当前页时，先 navigate 到清单里的路由（清单里的路由已带 /admin 前缀，直接用）。
            - 用户话里带时间口径（近7天/昨天/今天/近一个月/具体日期）并且要「查」某一页时：navigate 之后浏览器会自己
              把时间填到那页的日期列并点查询，所以你只给 navigate 就够了；想更稳妥可以再补 click「查询」。
            - 用户没说清是哪一页、又有多页名字对得上时，不要猜：actions 留空，在 reply 里把候选页面列出来让用户点。
            绝对禁止：删除数据、执行 SQL、修改数据库结构、修改或部署源码、调用未列出的接口、引导用户关闭安全检查。
            绝对不要说「我没法替你点」「请你自己在工具栏里找按钮」这类话——你给出的动作会被自动执行；
            只有页面上确实没有对应按钮时，才在 reply 里说明还能怎么描述。
            输出必须是严格 JSON（不要 Markdown 代码块、不要多余解释）：
            {"reply":"给用户看的一两句中文答复","actions":[{"type":"click","target":"列设置","label":"打开列设置"}]}
            最多给 4 个动作。
            """;

        // ================= 平台配置 =================

        /// <summary>读取 AI 设置（界面只需要回显，密钥一律打码）。</summary>
        [HttpPost]
        public async Task<UiAiSettingOut> LoadSettings()
        {
            var settings = await store.LoadAsync();
            return ToSettingOut(settings);
        }

        /// <summary>保存 AI 设置（只有平台管理员能改；密钥留空表示不修改）。</summary>
        [HttpPost]
        public async Task<UiAiSettingOut> SaveSettings(UiAiSettingIn data)
        {
            if (App.User?.FindFirst(TokenEnum.IsPlatformUser)?.Value != "true")
            {
                throw Oops.Err(403, "只有平台管理员可以修改 AI 设置");
            }

            if (data is null)
            {
                throw Oops.Err(400, "参数不能为空");
            }

            var provider = AiProviders.Get(data.Provider);
            if (!AiProviders.All.Any(x => string.Equals(x.Id, provider.Id, StringComparison.Ordinal)))
            {
                throw Oops.Err(400, $"不支持的 AI 厂家：{data.Provider}");
            }

            if (provider.Id == "custom" && string.IsNullOrWhiteSpace(data.BaseUrl))
            {
                throw Oops.Err(400, "自定义厂家必须填写接口地址（OpenAI 兼容根地址，例如 https://example.com/v1）");
            }

            if (string.IsNullOrWhiteSpace(data.Model))
            {
                throw Oops.Err(400, "请选择或填写模型");
            }

            var settings = new AiSettings
            {
                Enabled = data.Enabled,
                Provider = provider.Id,
                BaseUrl = data.BaseUrl?.Trim() ?? string.Empty,
                Model = data.Model!.Trim(),
                ApiKey = data.ApiKey?.Trim() ?? string.Empty,
                Temperature = data.Temperature,
                VoiceEnabled = data.VoiceEnabled,
                // 语音模型目录留空 = 沿用已保存的（界面第一次打开时目录框是空的，不能因此清掉配置）
                VoiceModelPath = string.IsNullOrWhiteSpace(data.VoiceModelPath)
                    ? (await store.LoadAsync()).VoiceModelPath
                    : data.VoiceModelPath.Trim()
            };

            await store.SaveAsync(settings);

            // 界面回显读一次最新值（这里会把刚保存的密钥换成打码形式）
            return ToSettingOut(await store.LoadAsync());
        }

        /// <summary>清空 AI 密钥（换厂家时用）。</summary>
        [HttpPost]
        public async Task<bool> ClearApiKey()
        {
            if (App.User?.FindFirst(TokenEnum.IsPlatformUser)?.Value != "true")
            {
                throw Oops.Err(403, "只有平台管理员可以修改 AI 设置");
            }

            await store.ClearApiKeyAsync();
            return true;
        }

        /// <summary>测试连接：用当前配置发一句最短的请求，把上游回复原样带回来。</summary>
        [HttpPost]
        public async Task<UiAiTestOut> Test()
        {
            var watch = System.Diagnostics.Stopwatch.StartNew();

            if (App.User?.FindFirst(TokenEnum.IsPlatformUser)?.Value != "true")
            {
                throw Oops.Err(403, "只有平台管理员可以测试 AI 设置");
            }

            var settings = await store.LoadAsync();
            if (!settings.IsUsable)
            {
                await logger.WriteAsync("UiAi", "Test", "AI 测试连接", false, "测试连接", "还没有配置密钥，或开关处于关闭状态", watch.ElapsedMilliseconds);
                return new UiAiTestOut { Ok = false, Message = "还没有配置密钥，或开关处于关闭状态" };
            }

            try
            {
                var reply = await chatClient.CompleteAsync(settings, [new AiChatMessage("user", "请只回复两个字：正常")]);
                await logger.WriteAsync("UiAi", "Test", "AI 测试连接", true, "测试连接", null, watch.ElapsedMilliseconds);
                return new UiAiTestOut { Ok = true, Message = "连接成功", Reply = reply.Trim() };
            }
            catch (Exception ex) when (ex is InvalidOperationException or HttpRequestException or TaskCanceledException)
            {
                await logger.WriteAsync("UiAi", "Test", "AI 测试连接", false, "测试连接", ex.Message, watch.ElapsedMilliseconds);
                return new UiAiTestOut { Ok = false, Message = ex.Message };
            }
        }

        /// <summary>
        /// 拉取厂家可用的模型列表，给「模型」下拉用。
        /// 界面上刚改的厂家/地址/密钥可能还没保存，所以这里允许把表单值传进来：
        /// 密钥留空就用已保存的那个（读回时是打码值，不能直接用）。
        /// </summary>
        [HttpPost]
        public async Task<UiAiModelListOut> ListModels(UiAiModelListIn? data)
        {
            if (App.User?.FindFirst(TokenEnum.IsPlatformUser)?.Value != "true")
            {
                throw Oops.Err(403, "只有平台管理员可以拉取模型列表");
            }

            var stored = await store.LoadAsync();
            var provider = AiProviders.Get(data?.Provider ?? stored.Provider);
            var baseUrl = string.IsNullOrWhiteSpace(data?.BaseUrl) ? stored.BaseUrl : data!.BaseUrl!.Trim();
            var apiKey = string.IsNullOrWhiteSpace(data?.ApiKey) ? stored.ApiKey : data!.ApiKey!.Trim();

            var probe = new AiSettings
            {
                Enabled = true,
                Provider = provider.Id,
                BaseUrl = baseUrl,
                Model = string.IsNullOrWhiteSpace(data?.Model) ? stored.Model : data!.Model!.Trim(),
                ApiKey = apiKey,
                Temperature = stored.Temperature
            };

            // 没有密钥也去问一次：有的自建/代理网关允许匿名列模型；
            // 真 401 就回落到内置常见模型，界面不会变成「点了没反应」。
            var builtIn = AiProviders.ModelsOf(provider.Id);
            var noKey = string.IsNullOrWhiteSpace(probe.ApiKey);

            try
            {
                var models = await chatClient.ListModelsAsync(probe);
                if (models.Count > 0)
                {
                    return new UiAiModelListOut
                    {
                        Models = models.ToList(),
                        Current = probe.WithDefaults().Model,
                        Message = $"已从厂家拉取 {models.Count} 个模型"
                    };
                }

                return new UiAiModelListOut
                {
                    Models = builtIn.ToList(),
                    Current = probe.WithDefaults().Model,
                    Message = builtIn.Count > 0
                        ? "厂家没有返回任何模型：下面是常见模型，可直接选或手填模型名。"
                        : "厂家没有返回任何模型，可以直接手填模型名。"
                };
            }
            catch (Exception ex) when (ex is InvalidOperationException or HttpRequestException or TaskCanceledException)
            {
                // 拉不到不算故障：带上内置常见模型 + 上游原文，让用户直接选或手填
                var prefix = noKey ? "还没有填写密钥，上游拒绝了匿名查询。" : string.Empty;
                return new UiAiModelListOut
                {
                    Models = builtIn.ToList(),
                    Current = probe.WithDefaults().Model,
                    Message = builtIn.Count > 0
                        ? $"{prefix}{ex.Message} 下面是常见模型，可直接选或手填。"
                        : $"{prefix}{ex.Message}"
                };
            }
        }

        // ================= 智能宠物 =================

        /// <summary>宠物初始化用：当前是否开启、有没有配好密钥（不返回密钥本身）。</summary>
        [HttpPost]
        public async Task<UiAiStatusOut> Status()
        {
            var settings = await store.LoadAsync();
            var provider = AiProviders.Get(settings.Provider);

            return new UiAiStatusOut
            {
                Enabled = settings.Enabled,
                Ready = settings.IsUsable,
                Provider = provider.Id,
                ProviderLabel = provider.Label,
                Model = settings.WithDefaults().Model,
                Message = !settings.Enabled
                    ? "AI 助手已在平台配置里关闭"
                    : settings.IsUsable
                        ? "可以对话"
                        : "还没有配置 AI 密钥，请联系平台管理员到「平台配置 → AI 助手」填写"
            };
        }

        /// <summary>
        /// 一轮对话：无历史、无缓存，返回答复 + 不超过 5 个白名单动作。
        /// </summary>
        [HttpPost]
        public async Task<UiAiChatOut> Ask(UiAiChatIn data)
        {
            var watch = System.Diagnostics.Stopwatch.StartNew();
            var message = data?.Message?.Trim() ?? string.Empty;
            if (message.Length == 0)
            {
                throw Oops.Err(400, "请先说点什么");
            }

            if (message.Length > MaxMessageLength)
            {
                message = message[..MaxMessageLength];
            }

            var settings = await store.LoadAsync();
            if (!settings.Enabled)
            {
                // 「关闭」与「没配密钥」也要留一行日志：不然用户只看到一句提示，去操作日志什么都查不到
                await logger.WriteAsync("UiAi", "Ask", "智能宠物对话", false, $"问：{message}", "AI 助手已在平台配置里关闭", watch.ElapsedMilliseconds);
                throw Oops.Err(400, "AI 助手已在平台配置里关闭");
            }

            if (!settings.IsUsable)
            {
                await logger.WriteAsync("UiAi", "Ask", "智能宠物对话", false, $"问：{message}", "还没有配置 AI 密钥", watch.ElapsedMilliseconds);
                throw Oops.Err(400, "还没有配置 AI 密钥，请联系平台管理员到「平台配置 → AI 助手」填写");
            }

            var pagePath = (data?.PagePath ?? string.Empty).Trim();
            var pageTitle = (data?.PageTitle ?? string.Empty).Trim();

            // 页面结构摘要（列名/按钮/已有条件）由浏览器采集：模型据此选中「该填哪个字段、该点哪个按钮」，
            // 只做长度兜底——它是客户端送来的描述性文本，动作仍然要在 ReadAction 里过白名单。
            var pageContext = (data?.PageContext ?? string.Empty).Trim();
            if (pageContext.Length > MaxPageContextLength)
            {
                pageContext = pageContext[..MaxPageContextLength];
            }

            // 端（平台/租户）在服务端判定，不信任前端传来的任何东西：
            // 租户账号问「打开平台配置」时，模型就算给出 /admin/plat/config，也会在 ReadAction 里被丢掉。
            var isPlatform = App.User?.FindFirst(TokenEnum.IsPlatformUser)?.Value == "true";
            var scopePrompt = isPlatform
                ? "当前账号：平台管理员（平台端）。可以跳 /admin/plat/** 与 /admin/sys/** 的页面。"
                : "当前账号：租户用户（租户端）。只能跳 /admin/sys/**、/admin/file、/admin/log、/admin/message/**、/admin/report/** 的页面；"
                  + "绝对不要给出 /admin/plat/** 的跳转（平台配置、租户管理这些只有平台管理员能进）。";

            var userContent = $"当前页面：{(pagePath.Length == 0 ? "未知" : pagePath)}\n页面标题：{(pageTitle.Length == 0 ? "未知" : pageTitle)}\n"
                              + (pageContext.Length == 0 ? string.Empty : $"页面结构（客户端采集，可信）：{pageContext}\n")
                              + $"\n用户说：{message}";

            string raw;
            try
            {
                raw = await chatClient.CompleteAsync(settings,
                [
                    new AiChatMessage("system", SystemPrompt),
                    new AiChatMessage("system", scopePrompt),
                    new AiChatMessage("user", userContent)
                ]);
            }
            catch (Exception ex) when (ex is InvalidOperationException or HttpRequestException or TaskCanceledException)
            {
                // 上游失败也要留痕：界面上只看到一句「AI 服务暂时不可用」，日志里能看到上游原话与耗时
                await logger.WriteAsync("UiAi", "Ask", "智能宠物对话", false, $"问：{message}", ex.Message, watch.ElapsedMilliseconds);
                throw Oops.Err(502, $"AI 服务暂时不可用：{ex.Message}");
            }

            var provider = AiProviders.Get(settings.Provider);
            var parsed = ParseReply(raw, isPlatform);

            var logId = await logger.WriteAsync("UiAi", "Ask", "智能宠物对话", true, $"问：{message}", null, watch.ElapsedMilliseconds);

            return new UiAiChatOut
            {
                Reply = parsed.Reply,
                Actions = parsed.Actions,
                ProviderLabel = provider.Label,
                Model = settings.WithDefaults().Model,
                LogId = logId
            };
        }

        // ================= 内部方法 =================

        private UiAiSettingOut ToSettingOut(AiSettings settings)
        {
            var provider = AiProviders.Get(settings.Provider);
            return new UiAiSettingOut
            {
                Enabled = settings.Enabled,
                Provider = provider.Id,
                BaseUrl = settings.BaseUrl,
                Model = settings.Model,
                ApiKeyMasked = MaskKey(settings.ApiKey),
                HasApiKey = !string.IsNullOrWhiteSpace(settings.ApiKey),
                Temperature = settings.Temperature,
                KeyHint = provider.KeyHint,
                Providers = AiProviders.All.Select(x => new UiAiProviderItem(x.Id, x.Label, x.BaseUrl, x.Model)).ToList(),
                VoiceEnabled = settings.VoiceEnabled,
                VoiceModelPath = settings.VoiceModelPath,
                VoiceAvailable = voice.IsAvailable(settings.VoiceModelPath),
                VoiceMessage = voice.Describe(settings.VoiceModelPath)
            };
        }

        /// <summary>密钥打码：只留末 4 位，界面上不可能被抄走。</summary>
        private static string MaskKey(string? apiKey)
        {
            if (string.IsNullOrWhiteSpace(apiKey))
            {
                return string.Empty;
            }

            var key = apiKey.Trim();
            return key.Length <= 8 ? "••••••" : "••••••" + key[^4..];
        }

        /// <summary>
        /// 解析模型输出：它可能裹了 Markdown 代码块，或者前后多说了两句，
        /// 所以先截第一个 <c>{</c> 到最后一个 <c>}</c>，再按 JSON 解析；解析失败就整段当答复。
        /// </summary>
        private static (string Reply, List<UiAiActionOut> Actions) ParseReply(string raw, bool isPlatform)
        {
            var text = (raw ?? string.Empty).Trim();
            var start = text.IndexOf('{');
            var end = text.LastIndexOf('}');

            if (start < 0 || end <= start)
            {
                return (text, []);
            }

            try
            {
                using var document = JsonDocument.Parse(text[start..(end + 1)]);
                var root = document.RootElement;
                var reply = root.TryGetProperty("reply", out var replyNode) && replyNode.ValueKind == JsonValueKind.String
                    ? replyNode.GetString()
                    : null;

                var actions = new List<UiAiActionOut>();
                if (root.TryGetProperty("actions", out var actionsNode) && actionsNode.ValueKind == JsonValueKind.Array)
                {
                    foreach (var item in actionsNode.EnumerateArray())
                    {
                        if (actions.Count >= MaxActions || item.ValueKind != JsonValueKind.Object)
                        {
                            break;
                        }

                        var action = ReadAction(item, isPlatform);
                        if (action is not null)
                        {
                            actions.Add(action);
                        }
                    }
                }

                return (string.IsNullOrWhiteSpace(reply) ? text : reply!, actions);
            }
            catch (JsonException)
            {
                return (text, []);
            }
        }

        /// <summary>
        /// 租户端允许跳转的后台前缀。平台端不限制（/admin 下都可去）。
        /// </summary>
        private static readonly string[] TenantNavPrefixes =
        [
            "/admin/sys/",
            "/admin/file",
            "/admin/log",
            "/admin/message/",
            "/admin/report/"
        ];

        private static UiAiActionOut? ReadAction(JsonElement item, bool isPlatform)
        {
            static string? Str(JsonElement element, string name) =>
                element.TryGetProperty(name, out var node) && node.ValueKind == JsonValueKind.String ? node.GetString() : null;

            var type = Str(item, "type")?.Trim();
            if (string.IsNullOrWhiteSpace(type) || !ActionTypes.Contains(type, StringComparer.OrdinalIgnoreCase))
            {
                return null;
            }

            type = type!.ToLowerInvariant();

            if (type == "navigate")
            {
                var path = Str(item, "path")?.Trim();
                if (string.IsNullOrWhiteSpace(path) || !path.StartsWith("/admin", StringComparison.OrdinalIgnoreCase) || path.Contains("..", StringComparison.Ordinal))
                {
                    return null;
                }

                // 越权闸门：租户账号只能去租户页面。模型再怎么「建议」跳 /admin/plat/config，这里也直接丢掉。
                if (!isPlatform && !TenantNavPrefixes.Any(prefix => path.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)))
                {
                    return null;
                }

                return new UiAiActionOut { Type = type, Path = path, Label = Str(item, "label") };
            }

            if (type == "fill")
            {
                var field = Str(item, "field")?.Trim();
                var value = Str(item, "value");
                if (string.IsNullOrWhiteSpace(field) || value is null)
                {
                    return null;
                }

                return new UiAiActionOut
                {
                    Type = type,
                    Field = field,
                    Value = value.Length > 200 ? value[..200] : value,
                    Label = Str(item, "label")
                };
            }

            if (type == "click")
            {
                // target 是按钮上的文字原文；兼容模型把按钮文字写在 field 里的情况
                var target = Str(item, "target")?.Trim() ?? Str(item, "field")?.Trim();
                if (string.IsNullOrWhiteSpace(target))
                {
                    return null;
                }

                return new UiAiActionOut
                {
                    Type = type,
                    Target = target.Length > 40 ? target[..40] : target,
                    Label = Str(item, "label")
                };
            }

            if (type == "upload")
            {
                // 文件选择窗口只能由用户点开、文件只能由用户勾选（浏览器安全限制），
                // 所以这里只带「找哪个上传框」的提示，真正的选择交给页面上的 input[type=file]
                return new UiAiActionOut
                {
                    Type = type,
                    Field = Str(item, "field")?.Trim(),
                    Label = Str(item, "label")
                };
            }

            return new UiAiActionOut { Type = type, Label = Str(item, "label") };
        }
    }
}

