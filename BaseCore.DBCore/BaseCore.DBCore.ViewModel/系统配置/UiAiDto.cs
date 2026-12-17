using System.Collections.Generic;
using System.ComponentModel.DataAnnotations;

namespace BaseCore.DBCore.ViewModel
{
    /// <summary>
    /// AI 厂家下拉项：界面只认 Id（发给后端），Label 是显示名，BaseUrl/Model 是切厂家时的默认值。
    /// </summary>
    public sealed class UiAiProviderItem(string id, string label, string baseUrl, string model)
    {
        public string Id { get; set; } = id;

        public string Label { get; set; } = label;

        public string BaseUrl { get; set; } = baseUrl;

        public string Model { get; set; } = model;
    }

    /// <summary>
    /// 平台配置 · AI 设置的回显：密钥永远只回打码值。
    /// </summary>
    public sealed class UiAiSettingOut
    {
        public bool Enabled { get; set; } = true;

        public string Provider { get; set; } = "deepseek";

        public string BaseUrl { get; set; } = string.Empty;

        public string Model { get; set; } = string.Empty;

        /// <summary>打码后的密钥（••••••abcd），没有配就是空串。</summary>
        public string ApiKeyMasked { get; set; } = string.Empty;

        public bool HasApiKey { get; set; }

        public decimal Temperature { get; set; } = 0.3m;

        /// <summary>当前厂家的密钥提示（界面上灰色的那行小字）。</summary>
        public string KeyHint { get; set; } = string.Empty;

        public List<UiAiProviderItem> Providers { get; set; } = new();

        /// <summary>语音输入开关（离线识别，关掉后宠物面板不显示麦克风）。</summary>
        public bool VoiceEnabled { get; set; }

        /// <summary>离线语音模型目录（磁盘路径）。</summary>
        public string VoiceModelPath { get; set; } = string.Empty;

        /// <summary>模型目录当前是否可用（可用=能直接语音输入）。</summary>
        public bool VoiceAvailable { get; set; }

        /// <summary>语音模块的状态说明，直接显示在配置卡里。</summary>
        public string VoiceMessage { get; set; } = string.Empty;
    }

    /// <summary>
    /// 平台配置 · AI 设置的提交：密钥留空表示不修改。
    /// </summary>
    public sealed class UiAiSettingIn
    {
        public bool Enabled { get; set; } = true;

        [Required] public string? Provider { get; set; } = "deepseek";

        public string? BaseUrl { get; set; }

        [Required] public string? Model { get; set; }

        /// <summary>留空 = 不修改现有密钥。</summary>
        public string? ApiKey { get; set; }

        public decimal Temperature { get; set; } = 0.3m;

        /// <summary>语音输入开关。</summary>
        public bool VoiceEnabled { get; set; }

        /// <summary>离线语音模型目录；留空 = 不改（沿用已保存的目录）。</summary>
        public string? VoiceModelPath { get; set; }
    }

    /// <summary>
    /// 智能宠物初始化：是否开启、有没有配好密钥（不返回密钥本身）。
    /// </summary>
    public sealed class UiAiStatusOut
    {
        public bool Enabled { get; set; }

        public bool Ready { get; set; }

        public string Provider { get; set; } = string.Empty;

        public string ProviderLabel { get; set; } = string.Empty;

        public string Model { get; set; } = string.Empty;

        public string Message { get; set; } = string.Empty;
    }

    /// <summary>
    /// 一轮对话的输入：每次都是新的，服务端不保存历史。
    /// </summary>
    public sealed class UiAiChatIn
    {
        [Required] public string? Message { get; set; }

        /// <summary>当前页面路径（/admin/...），只用于给模型一点上下文，服务端不保存。</summary>
        public string? PagePath { get; set; }

        public string? PageTitle { get; set; }

        /// <summary>
        /// 当前页面的结构摘要（列表列名、可点的按钮、已有的查询条件），由浏览器侧 <c>bcPet.pageContext()</c> 采集。
        /// 只用来让模型精确选中「要填哪个字段、点哪个按钮」，服务端截断后原样塞进提示词，不落库、不校验内容。
        /// </summary>
        public string? PageContext { get; set; }
    }

    /// <summary>
    /// 一轮对话的输出：答复 + 白名单动作。
    /// </summary>
    public sealed class UiAiChatOut
    {
        public string Reply { get; set; } = string.Empty;

        public string ProviderLabel { get; set; } = string.Empty;

        public string Model { get; set; } = string.Empty;

        public List<UiAiActionOut> Actions { get; set; } = new();

        /// <summary>
        /// 这一轮调用落下的接口日志 Id（0 = 没记上）。界面显示成「日志 #…」，
        /// 用户拿它去「操作日志」按消息 ID 一查，就知道这次到底发没发出去、耗时多久。
        /// </summary>
        public decimal LogId { get; set; }
    }

    /// <summary>
    /// 模型给出的一个动作：navigate / fill / click / readTable / upload / tip。
    /// 这些动作由浏览器侧的白名单自动执行，用户不需要自己再点一遍。
    /// </summary>
    public sealed class UiAiActionOut
    {
        /// <summary>navigate / fill / click / readTable / upload / tip</summary>
        public string Type { get; set; } = "tip";

        public string? Path { get; set; }

        public string? Field { get; set; }

        public string? Value { get; set; }

        /// <summary>click：要点的按钮/链接上的文字原文（如「查询」「重置」「列设置」）。</summary>
        public string? Target { get; set; }

        public string? Label { get; set; }
    }

    /// <summary>
    /// 「测试连接」结果：失败时 Message 就是上游给出的原因。
    /// </summary>
    public sealed class UiAiTestOut
    {
        public bool Ok { get; set; }

        public string Message { get; set; } = string.Empty;

        public string? Reply { get; set; }
    }

    /// <summary>
    /// 离线语音识别入参：Audio 是浏览器录的 WAV 的 base64（16kHz 单声道 16bit）。
    /// </summary>
    public sealed class UiVoiceIn
    {
        [Required] public string? Audio { get; set; }
    }

    /// <summary>
    /// 离线语音识别结果：Text 是识别到的文字（可能为空 = 没听清）。
    /// </summary>
    public sealed class UiVoiceOut
    {
        public string Text { get; set; } = string.Empty;

        public string Message { get; set; } = string.Empty;

        /// <summary>这一轮听写落下的接口日志 Id（0 = 没记上）。</summary>
        public decimal LogId { get; set; }
    }

    /// <summary>
    /// 拉取模型列表的入参：带上界面上还没保存的厂家/地址/密钥（密钥留空 = 用已保存的）。
    /// </summary>
    public sealed class UiAiModelListIn
    {
        public string? Provider { get; set; }

        public string? BaseUrl { get; set; }

        public string? Model { get; set; }

        public string? ApiKey { get; set; }
    }

    /// <summary>
    /// 拉取模型列表的结果：Models 为空且 Message 有内容 = 没拉到（原因给界面显示）。
    /// </summary>
    public sealed class UiAiModelListOut
    {
        public List<string> Models { get; set; } = new();

        /// <summary>当前配置里的模型（界面上要保证它仍可选中，哪怕厂家已经不返回它）。</summary>
        public string Current { get; set; } = string.Empty;

        public string Message { get; set; } = string.Empty;
    }
}
