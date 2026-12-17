using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.Extensions.Logging;
using Vosk;

namespace BaseCore.Biz.Domain.Service.AI.Voice
{
    /// <summary>
    /// 离线语音识别（Vosk，Apache-2.0）。
    /// </summary>
    /// <remarks>
    /// 为什么用 Vosk 而不是浏览器自带的 Web Speech：后者的识别其实在云端（Azure/Google），
    /// 断网就废；这个模块的所有计算都在本机，音频不出服务器。
    /// 中文小模型（<c>vosk-model-small-cn-0.22</c>，约 65MB）从 2026-11-25 起随宿主一起发布：
    /// 它就落在程序目录下的同名文件夹里，所以默认不用填任何路径就能语音输入；
    /// 平台配置里的「语音模型目录」只在要换模型（例如换大模型）时才需要填，
    /// 填了但目录不可用时也会自动回落到随程序发布的那份（见 <see cref="ResolveModelPath"/>）。
    ///
    /// 输入格式：16kHz、单声道、16bit PCM；可以直接传带 WAV 头的字节（浏览器录的），
    /// 也可以传裸 PCM。采样率不是 16k 的音频要先转码（浏览器端已按 16k 采集）。
    /// </remarks>
    public sealed class VoskSpeechEngine(ILogger<VoskSpeechEngine> logger) : IDisposable
    {
        /// <summary>Vosk 中文模型要求的采样率</summary>
        public const float SampleRate = 16000f;

        /// <summary>随程序发布的模型目录名（发布目录里与 BaseCore.dll 同级）</summary>
        public const string BundledModelFolder = "vosk-model-small-cn-0.22";

        /// <summary>随程序发布的模型目录绝对路径</summary>
        public static string BundledModelPath => Path.Combine(AppContext.BaseDirectory, BundledModelFolder);

        /// <summary>模型目录里必须有的文件（Vosk 的模型布局）</summary>
        private static readonly string[] RequiredEntries = ["am", "conf", "graph"];

        private readonly object _gate = new();
        private Model? _model;
        private string? _loadedPath;

        /// <summary>
        /// 把「平台配置里填的目录」解析成真正要用的目录：配置有效就用配置，
        /// 否则回落到随程序发布的模型（配置留空 = 直接用随包模型）。
        /// 两者都不可用时原样返回配置值，好让 <see cref="Describe"/> 把具体哪里不对说清楚。
        /// </summary>
        public string ResolveModelPath(string? modelPath)
        {
            var configured = (modelPath ?? string.Empty).Trim();
            if (LooksLikeModel(configured))
            {
                return configured;
            }

            var bundled = BundledModelPath;
            if (LooksLikeModel(bundled))
            {
                return bundled;
            }

            return configured.Length > 0 ? configured : bundled;
        }

        /// <summary>模型目录是否可用（配置目录或随程序发布的目录，任一可用即 true）。</summary>
        public bool IsAvailable(string? modelPath) => LooksLikeModel(ResolveModelPath(modelPath));

        private static bool LooksLikeModel(string path)
            => path.Length > 0
               && Directory.Exists(path)
               && RequiredEntries.All(entry => Directory.Exists(Path.Combine(path, entry))
                                               || File.Exists(Path.Combine(path, entry)));

        /// <summary>模型目录的可用性说明，直接给界面显示。</summary>
        public string Describe(string? modelPath)
        {
            var configured = (modelPath ?? string.Empty).Trim();
            var resolved = ResolveModelPath(configured);
            if (LooksLikeModel(resolved))
            {
                return "模型就绪：" + resolved;
            }

            if (configured.Length > 0 && !Directory.Exists(configured))
            {
                return "模型目录不存在：" + configured + "（留空则用随程序发布的 " + BundledModelFolder + "，路径：" + BundledModelPath + "）";
            }

            if (configured.Length > 0)
            {
                return "目录里不像 Vosk 中文模型（应包含 am / conf / graph 子目录）：" + configured;
            }

            return "随程序发布的语音模型没找到：" + BundledModelPath
                   + "（重新发布一次，或在平台配置里填一个可用的模型目录）";
        }

        /// <summary>
        /// 识别一段音频。CPU 密集，调用方应在后台线程上跑（这里直接同步实现，外层用 Task.Run）。
        /// </summary>
        public string Recognize(byte[] payload, string? modelPath, CancellationToken cancellationToken = default)
        {
            if (payload is null || payload.Length == 0)
            {
                return string.Empty;
            }

            var model = EnsureModel(modelPath);
            var pcm = WavPcm.ToMono16Le(payload);

            using var recognizer = new VoskRecognizer(model, SampleRate);
            recognizer.SetMaxAlternatives(0);
            recognizer.SetWords(false);

            const int chunkSize = 8192;
            var chunk = new byte[chunkSize];
            for (var offset = 0; offset < pcm.Length; offset += chunkSize)
            {
                cancellationToken.ThrowIfCancellationRequested();
                var length = Math.Min(chunkSize, pcm.Length - offset);
                Buffer.BlockCopy(pcm, offset, chunk, 0, length);
                recognizer.AcceptWaveform(chunk, length);
            }

            var json = recognizer.FinalResult();
            return ExtractText(json);
        }

        private Model EnsureModel(string? modelPath)
        {
            // 配置目录可能换机器后就没了：这里同样先解析一次，能用随程序发布的模型就不该报错
            var path = ResolveModelPath(modelPath);
            if (!LooksLikeModel(path))
            {
                throw new InvalidOperationException(Describe(modelPath));
            }

            lock (_gate)
            {
                if (_model is not null && string.Equals(_loadedPath, path, StringComparison.OrdinalIgnoreCase))
                {
                    return _model;
                }

                _model?.Dispose();
                _model = null;
                _loadedPath = null;

                logger.LogInformation("[BaseCore] 正在加载离线语音模型：{Path}", path);
                _model = new Model(path);
                _loadedPath = path;
                logger.LogInformation("[BaseCore] 离线语音模型加载完成：{Path}", path);
                return _model;
            }
        }

        private static string ExtractText(string json)
        {
            if (string.IsNullOrWhiteSpace(json))
            {
                return string.Empty;
            }

            try
            {
                using var document = JsonDocument.Parse(json);
                if (document.RootElement.TryGetProperty("text", out var text) && text.ValueKind == JsonValueKind.String)
                {
                    return Normalize(text.GetString());
                }
            }
            catch (JsonException)
            {
                // 解析失败就当没听清，不把 JSON 抛给界面
            }

            return string.Empty;
        }

        /// <summary>
        /// Vosk 中文结果按词用空格分开（「打开 租户 管理」），中文之间不该留空格；
        /// 英文/数字之间的空格要保留（「打开 3 号 窗口」）。顺带收掉连续空格。
        /// </summary>
        private static string Normalize(string? raw)
        {
            var value = (raw ?? string.Empty).Trim();
            if (value.Length == 0)
            {
                return string.Empty;
            }

            value = Regex.Replace(value, @"([\u4e00-\u9fff])\s+([\u4e00-\u9fff])", "$1$2");
            // 一遍替换只能吃掉相邻两字之间的空格，多字连续时循环到稳定
            while (Regex.IsMatch(value, @"([\u4e00-\u9fff])\s+([\u4e00-\u9fff])"))
            {
                value = Regex.Replace(value, @"([\u4e00-\u9fff])\s+([\u4e00-\u9fff])", "$1$2");
            }

            return Regex.Replace(value, @"\s{2,}", " ");
        }

        public void Dispose()
        {
            lock (_gate)
            {
                _model?.Dispose();
                _model = null;
                _loadedPath = null;
            }
        }
    }

    /// <summary>
    /// 浏览器录的 WAV 头解析：找到 data 块，把它后面的 PCM 交给 Vosk。
    /// </summary>
    internal static class WavPcm
    {
        /// <summary>
        /// 返回 16bit 小端 PCM 字节。带 RIFF 头就跳过头部各块；不带就直接当作裸 PCM。
        /// </summary>
        public static byte[] ToMono16Le(byte[] payload)
        {
            if (payload.Length < 12
                || payload[0] != (byte)'R'
                || payload[1] != (byte)'I'
                || payload[2] != (byte)'F'
                || payload[3] != (byte)'F')
            {
                return payload;
            }

            var offset = 12;
            while (offset + 8 <= payload.Length)
            {
                var id = Encoding.ASCII.GetString(payload, offset, 4);
                var size = BitConverter.ToInt32(payload, offset + 4);
                var body = offset + 8;

                if (id == "data")
                {
                    var length = size > 0 ? Math.Min(size, payload.Length - body) : payload.Length - body;
                    var pcm = new byte[length];
                    Buffer.BlockCopy(payload, body, pcm, 0, length);
                    return pcm;
                }

                if (size <= 0)
                {
                    break;
                }

                offset = body + size + (size % 2);
            }

            // 没有 data 块（或头部不完整）：把前 44 字节当头部丢掉，剩下当 PCM 试试
            var skip = Math.Min(44, payload.Length);
            var rest = new byte[payload.Length - skip];
            Buffer.BlockCopy(payload, skip, rest, 0, rest.Length);
            return rest;
        }
    }
}
