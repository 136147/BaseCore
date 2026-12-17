using BaseCore.Biz.Domain;
using BaseCore.Biz.Domain.Service.AI;
using BaseCore.Biz.Domain.Service.AI.Voice;

namespace BaseCore.Biz.Application.Controller
{
    /// <summary>
    /// 智能宠物的离线语音输入：浏览器录音 → 后端用本地 Vosk 模型识别成文字 → 前端填进输入框。
    /// </summary>
    /// <remarks>
    /// ①**离线**：识别不走云端，模型目录由平台配置里的「语音模型目录」指定（部署侧放的磁盘路径）；
    /// ②只做「语音转文字」，不保存音频、不做声纹；音频只在这一层内存里过一次；
    /// ③没开语音、没配模型、模型不可用时全部返回可读提示，不抛 500（前端据此隐藏/禁用麦克风）；
    /// ④每次听写都落一条「AI 助手」接口日志（模块名见 <see cref="AiInvocationLogger.ModuleName"/>），
    ///   并把日志 Id 回给界面——用户说「不知道生效没有」时，看气泡下面的「日志 #…」即可。
    /// </remarks>
    [ApiDescriptionSettings("平台服务", Tag = "AI 语音", Description = "智能宠物的离线语音识别")]
    public class UiAiVoiceController(AiSettingsStore store, VoskSpeechEngine engine, AiInvocationLogger logger) : IDynamicApiController
    {
        /// <summary>一次录音的 base64 上限：16kHz 单声道 16bit 约 32KB/s，给到 8MB 足够 4 分钟。</summary>
        private const int MaxAudioBase64Length = 8 * 1024 * 1024;

        /// <summary>
        /// 语音输入是否可用（宠物面板据此决定是否显示麦克风按钮）。
        /// </summary>
        [HttpPost]
        public async Task<UiVoiceOut> Status()
        {
            var settings = await store.LoadAsync();

            if (!settings.VoiceEnabled)
            {
                return new UiVoiceOut { Message = "语音输入未开启" };
            }

            if (!engine.IsAvailable(settings.VoiceModelPath))
            {
                return new UiVoiceOut { Message = engine.Describe(settings.VoiceModelPath) };
            }

            return new UiVoiceOut { Text = string.Empty, Message = string.Empty };
        }

        /// <summary>
        /// 识别一段录音：<c>Audio</c> 是浏览器录的 WAV（16kHz 单声道 16bit）的 base64。
        /// </summary>
        [HttpPost]
        public async Task<UiVoiceOut> Transcribe(UiVoiceIn data)
        {
            var watch = System.Diagnostics.Stopwatch.StartNew();
            var settings = await store.LoadAsync();

            if (!settings.VoiceEnabled)
            {
                return await LoggedAsync(watch, string.Empty, 0, "语音输入未开启：请让平台管理员在「平台配置 → AI 助手 → 语音输入」里打开");
            }

            if (!engine.IsAvailable(settings.VoiceModelPath))
            {
                return await LoggedAsync(watch, string.Empty, 0, engine.Describe(settings.VoiceModelPath));
            }

            var audio = data?.Audio?.Trim();
            if (string.IsNullOrEmpty(audio))
            {
                return await LoggedAsync(watch, string.Empty, 0, "没有收到录音数据");
            }

            if (audio.Length > MaxAudioBase64Length)
            {
                return await LoggedAsync(watch, string.Empty, 0, "录音太长了，一次最多 4 分钟");
            }

            // dataURL 前缀（data:audio/wav;base64,）直接去掉，前端两种都允许传
            var comma = audio.IndexOf(',');
            if (comma >= 0)
            {
                audio = audio[(comma + 1)..];
            }

            byte[] payload;
            try
            {
                payload = Convert.FromBase64String(audio);
            }
            catch (FormatException)
            {
                return await LoggedAsync(watch, string.Empty, 0, "录音数据格式不对（需要 base64 编码的 WAV）");
            }

            try
            {
                // 识别是纯 CPU 计算（几十毫秒到几百毫秒），放到线程池上跑，别占住请求线程
                var text = await Task.Run(() => engine.Recognize(payload, settings.VoiceModelPath));
                return await LoggedAsync(watch, text, payload.Length, string.IsNullOrWhiteSpace(text) ? "没听清，再说一次试试" : string.Empty);
            }
            catch (InvalidOperationException ex)
            {
                return await LoggedAsync(watch, string.Empty, payload.Length, ex.Message);
            }
        }

        /// <summary>
        /// 统一收拾结果 + 落一条接口日志。
        /// 听写不依赖 AI 密钥，所以这里的「成功」只看识别是否给出文字，与 <c>ai.apiKey</c> 无关。
        /// </summary>
        private async Task<UiVoiceOut> LoggedAsync(System.Diagnostics.Stopwatch watch, string text, int audioBytes, string? message)
        {
            var success = string.IsNullOrEmpty(message);
            var summary = text.Length > 0
                ? $"识别：{text}"
                : audioBytes > 0 ? $"录音 {audioBytes} 字节" : null;

            var logId = await logger.WriteAsync("UiAiVoice", "Transcribe", "语音听写", success, summary, success ? null : message, watch.ElapsedMilliseconds);

            return new UiVoiceOut
            {
                Text = text,
                Message = message ?? string.Empty,
                LogId = logId
            };
        }
    }
}
