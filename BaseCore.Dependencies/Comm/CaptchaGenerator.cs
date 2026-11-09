using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;

namespace BaseCore
{
    /// <summary>
    /// 图形验证码生成结果
    /// </summary>
    public sealed class CaptchaResult
    {
        /// <summary>
        /// 验证码文本（大写，已剔除 0/O/1/I 等易混淆字符）
        /// </summary>
        public string Code { get; set; } = string.Empty;

        /// <summary>
        /// 缓存标识；由 <c>CaptchaService</c> 生成时写入，直接调用生成器时为 null
        /// </summary>
        public string? CaptchaId { get; set; }

        /// <summary>
        /// PNG 图片字节
        /// </summary>
        public byte[] ImageBytes { get; set; } = Array.Empty<byte>();

        /// <summary>
        /// 可直接作为 &lt;img src&gt; 的 Data URL（"data:image/png;base64,..."）
        /// </summary>
        public string Base64Image => "data:image/png;base64," + Convert.ToBase64String(ImageBytes);

        /// <summary>
        /// 缓存有效期（秒）；直接调用生成器时为 0
        /// </summary>
        public int ExpiresInSeconds { get; set; }
    }

    /// <summary>
    /// 图形验证码生成器
    /// </summary>
    /// <remarks>
    /// 零第三方依赖实现：内置 5x7 点阵字模手绘字符，再手写 PNG 编码（IDAT 用
    /// <see cref="ZLibStream"/> 压缩）。这样既不引入 System.Drawing（跨平台不可用）
    /// 也不需要 SkiaSharp/ImageSharp 等 NuGet 包，离线环境可直接构建。
    /// 用法：<c>new CaptchaGenerator().Generate(200, 80, 4)</c>。
    /// </remarks>
    public sealed class CaptchaGenerator
    {
        /// <summary>
        /// 可用字符集：剔除 0/O/1/I 等易混淆字符
        /// </summary>
        public const string DefaultAlphabet = "ABCDEFGHJKLMNPQRSTUVWXYZ23456789";

        private const int GlyphWidth = 5;
        private const int GlyphHeight = 7;

        /// <summary>
        /// 默认单例（无状态，可复用）
        /// </summary>
        public static CaptchaGenerator Default { get; } = new CaptchaGenerator();

        /// <summary>
        /// 生成验证码文本 + 图片
        /// </summary>
        /// <param name="width">图片宽度（60~1000）</param>
        /// <param name="height">图片高度（30~400）</param>
        /// <param name="codeLength">字符个数（1~12）</param>
        /// <returns>验证码结果</returns>
        /// <exception cref="ArgumentOutOfRangeException">参数越界时抛出</exception>
        public CaptchaResult Generate(int width = 200, int height = 80, int codeLength = 4)
        {
            Validate(width, height, codeLength);

            var code = GenerateCode(codeLength);

            return new CaptchaResult
            {
                Code = code,
                ImageBytes = Render(code, width, height)
            };
        }

        /// <summary>
        /// 只生成验证码文本（不画图）
        /// </summary>
        /// <param name="codeLength">字符个数（1~12）</param>
        /// <returns>验证码文本</returns>
        /// <exception cref="ArgumentOutOfRangeException">长度越界时抛出</exception>
        public string GenerateCode(int codeLength)
        {
            if (codeLength < 1 || codeLength > 12)
            {
                throw new ArgumentOutOfRangeException(nameof(codeLength), "验证码长度必须在 1~12 之间");
            }

            var buffer = new char[codeLength];
            for (var i = 0; i < codeLength; i++)
            {
                buffer[i] = DefaultAlphabet[RandomNumberGenerator.GetInt32(DefaultAlphabet.Length)];
            }

            return new string(buffer);
        }

        /// <summary>
        /// 把验证码文本渲染为 PNG 字节
        /// </summary>
        /// <param name="code">验证码文本</param>
        /// <param name="width">图片宽度</param>
        /// <param name="height">图片高度</param>
        /// <returns>PNG 字节</returns>
        public byte[] Render(string code, int width = 200, int height = 80)
        {
            if (string.IsNullOrWhiteSpace(code))
            {
                throw new ArgumentException("验证码不能为空", nameof(code));
            }

            Validate(width, height, code.Length);

            //RGB 三通道像素缓冲
            var pixels = new byte[width * height * 3];
            var random = Random.Shared;

            //浅色背景 + 轻噪点，避免纯白背景被简单二值化识别
            for (var y = 0; y < height; y++)
            {
                for (var x = 0; x < width; x++)
                {
                    var index = (y * width + x) * 3;
                    pixels[index] = (byte)random.Next(228, 256);
                    pixels[index + 1] = (byte)random.Next(228, 256);
                    pixels[index + 2] = (byte)random.Next(232, 256);
                }
            }

            //按图片尺寸计算每个字模像素的放大倍数
            var scale = Math.Max(2, Math.Min(
                (height - 8) / GlyphHeight,
                (width - 8) / (code.Length * (GlyphWidth + 1))));
            var charWidth = GlyphWidth * scale;
            var gap = scale;
            var totalWidth = code.Length * charWidth + (code.Length - 1) * gap;
            var startX = Math.Max(1, (width - totalWidth) / 2);
            var startY = Math.Max(1, (height - GlyphHeight * scale) / 2);

            for (var i = 0; i < code.Length; i++)
            {
                if (!Font.TryGetValue(code[i], out var glyph))
                {
                    continue;
                }

                //每个字符随机深浅与上下抖动，防止字模直接对齐
                var color = ((byte)random.Next(0, 90), (byte)random.Next(0, 90), (byte)random.Next(0, 90));
                var offsetY = random.Next(-scale + 1, scale);
                var offsetX = startX + i * (charWidth + gap);

                for (var gy = 0; gy < GlyphHeight; gy++)
                {
                    for (var gx = 0; gx < GlyphWidth; gx++)
                    {
                        if (glyph[gy][gx] != '#')
                        {
                            continue;
                        }

                        FillRect(pixels, width, height, offsetX + gx * scale, startY + gy * scale + offsetY, scale, scale, color);
                    }
                }
            }

            //干扰点
            var dots = Math.Max(24, width * height / 160);
            for (var i = 0; i < dots; i++)
            {
                SetPixel(pixels, width, height, random.Next(width), random.Next(height),
                    (byte)random.Next(120, 210), (byte)random.Next(120, 210), (byte)random.Next(120, 210));
            }

            //干扰线
            for (var i = 0; i < 3; i++)
            {
                DrawLine(pixels, width, height,
                    random.Next(width), random.Next(height),
                    random.Next(width), random.Next(height),
                    (byte)random.Next(60, 170), (byte)random.Next(60, 170), (byte)random.Next(60, 170));
            }

            return EncodePng(pixels, width, height);
        }

        #region 绘制

        private static void FillRect(byte[] pixels, int width, int height, int x0, int y0, int w, int h, (byte R, byte G, byte B) color)
        {
            for (var y = y0; y < y0 + h; y++)
            {
                for (var x = x0; x < x0 + w; x++)
                {
                    SetPixel(pixels, width, height, x, y, color.R, color.G, color.B);
                }
            }
        }

        private static void SetPixel(byte[] pixels, int width, int height, int x, int y, byte r, byte g, byte b)
        {
            if (x < 0 || y < 0 || x >= width || y >= height)
            {
                return;
            }

            var index = (y * width + x) * 3;
            pixels[index] = r;
            pixels[index + 1] = g;
            pixels[index + 2] = b;
        }

        private static void DrawLine(byte[] pixels, int width, int height, int x0, int y0, int x1, int y1, byte r, byte g, byte b)
        {
            var dx = Math.Abs(x1 - x0);
            var dy = Math.Abs(y1 - y0);
            var sx = x0 < x1 ? 1 : -1;
            var sy = y0 < y1 ? 1 : -1;
            var err = dx - dy;

            while (true)
            {
                SetPixel(pixels, width, height, x0, y0, r, g, b);
                if (x0 == x1 && y0 == y1)
                {
                    break;
                }

                var e2 = 2 * err;
                if (e2 > -dy)
                {
                    err -= dy;
                    x0 += sx;
                }

                if (e2 < dx)
                {
                    err += dx;
                    y0 += sy;
                }
            }
        }

        #endregion

        #region PNG 编码

        private static readonly byte[] PngSignature = { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A };

        private static readonly uint[] CrcTable = BuildCrcTable();

        /// <summary>
        /// 把 RGB 像素编码为 PNG（8bit / TrueColor，无交错）
        /// </summary>
        private static byte[] EncodePng(byte[] pixels, int width, int height)
        {
            var stride = width * 3;
            var raw = new byte[(stride + 1) * height];

            //每行前置一个过滤器字节（0 = None）
            for (var y = 0; y < height; y++)
            {
                raw[y * (stride + 1)] = 0;
                Buffer.BlockCopy(pixels, y * stride, raw, y * (stride + 1) + 1, stride);
            }

            byte[] compressed;
            using (var buffer = new MemoryStream())
            {
                using (var zlib = new ZLibStream(buffer, CompressionLevel.Optimal, leaveOpen: true))
                {
                    zlib.Write(raw, 0, raw.Length);
                }

                compressed = buffer.ToArray();
            }

            using var png = new MemoryStream();
            png.Write(PngSignature, 0, PngSignature.Length);

            var header = new byte[13];
            WriteInt32(header, 0, width);
            WriteInt32(header, 4, height);
            header[8] = 8;   //位深
            header[9] = 2;   //颜色类型：TrueColor
            header[10] = 0;  //压缩方法
            header[11] = 0;  //过滤方法
            header[12] = 0;  //扫描方式

            WriteChunk(png, "IHDR", header);
            WriteChunk(png, "IDAT", compressed);
            WriteChunk(png, "IEND", Array.Empty<byte>());

            return png.ToArray();
        }

        private static void WriteChunk(Stream stream, string type, byte[] data)
        {
            var typeBytes = Encoding.ASCII.GetBytes(type);
            var length = new byte[4];
            WriteInt32(length, 0, data.Length);
            stream.Write(length, 0, 4);
            stream.Write(typeBytes, 0, 4);
            stream.Write(data, 0, data.Length);

            var crcInput = new byte[typeBytes.Length + data.Length];
            Buffer.BlockCopy(typeBytes, 0, crcInput, 0, typeBytes.Length);
            Buffer.BlockCopy(data, 0, crcInput, typeBytes.Length, data.Length);

            var crc = new byte[4];
            WriteInt32(crc, 0, unchecked((int)ComputeCrc32(crcInput)));
            stream.Write(crc, 0, 4);
        }

        private static void WriteInt32(byte[] target, int offset, int value)
        {
            target[offset] = (byte)(value >> 24);
            target[offset + 1] = (byte)(value >> 16);
            target[offset + 2] = (byte)(value >> 8);
            target[offset + 3] = (byte)value;
        }

        private static uint ComputeCrc32(ReadOnlySpan<byte> data)
        {
            var crc = 0xFFFFFFFFu;
            foreach (var b in data)
            {
                crc = CrcTable[(crc ^ b) & 0xFF] ^ (crc >> 8);
            }

            return crc ^ 0xFFFFFFFFu;
        }

        private static uint[] BuildCrcTable()
        {
            var table = new uint[256];
            for (uint i = 0; i < 256; i++)
            {
                var value = i;
                for (var bit = 0; bit < 8; bit++)
                {
                    value = (value & 1) != 0 ? 0xEDB88320u ^ (value >> 1) : value >> 1;
                }

                table[i] = value;
            }

            return table;
        }

        #endregion

        #region 参数校验与字模

        private static void Validate(int width, int height, int codeLength)
        {
            if (width < 60 || width > 1000)
            {
                throw new ArgumentOutOfRangeException(nameof(width), "图片宽度必须在 60~1000 之间");
            }

            if (height < 30 || height > 400)
            {
                throw new ArgumentOutOfRangeException(nameof(height), "图片高度必须在 30~400 之间");
            }

            if (codeLength < 1 || codeLength > 12)
            {
                throw new ArgumentOutOfRangeException(nameof(codeLength), "验证码长度必须在 1~12 之间");
            }
        }

        /// <summary>
        /// 5x7 点阵字模（只包含 <see cref="DefaultAlphabet"/> 用到的字符）
        /// </summary>
        private static readonly Dictionary<char, string[]> Font = new()
        {
            ['A'] = new[] { ".###.", "#...#", "#...#", "#####", "#...#", "#...#", "#...#" },
            ['B'] = new[] { "####.", "#...#", "#...#", "####.", "#...#", "#...#", "####." },
            ['C'] = new[] { ".###.", "#...#", "#....", "#....", "#....", "#...#", ".###." },
            ['D'] = new[] { "####.", "#...#", "#...#", "#...#", "#...#", "#...#", "####." },
            ['E'] = new[] { "#####", "#....", "#....", "####.", "#....", "#....", "#####" },
            ['F'] = new[] { "#####", "#....", "#....", "####.", "#....", "#....", "#...." },
            ['G'] = new[] { ".###.", "#...#", "#....", "#.###", "#...#", "#...#", ".###." },
            ['H'] = new[] { "#...#", "#...#", "#...#", "#####", "#...#", "#...#", "#...#" },
            ['J'] = new[] { "..###", "...#.", "...#.", "...#.", "...#.", "#..#.", ".##.." },
            ['K'] = new[] { "#...#", "#..#.", "#.#..", "##...", "#.#..", "#..#.", "#...#" },
            ['L'] = new[] { "#....", "#....", "#....", "#....", "#....", "#....", "#####" },
            ['M'] = new[] { "#...#", "##.##", "#.#.#", "#...#", "#...#", "#...#", "#...#" },
            ['N'] = new[] { "#...#", "##..#", "#.#.#", "#..##", "#...#", "#...#", "#...#" },
            ['P'] = new[] { "####.", "#...#", "#...#", "####.", "#....", "#....", "#...." },
            ['Q'] = new[] { ".###.", "#...#", "#...#", "#...#", "#.#.#", "#..#.", ".##.#" },
            ['R'] = new[] { "####.", "#...#", "#...#", "####.", "#.#..", "#..#.", "#...#" },
            ['S'] = new[] { ".####", "#....", "#....", ".###.", "....#", "....#", "####." },
            ['T'] = new[] { "#####", "..#..", "..#..", "..#..", "..#..", "..#..", "..#.." },
            ['U'] = new[] { "#...#", "#...#", "#...#", "#...#", "#...#", "#...#", ".###." },
            ['V'] = new[] { "#...#", "#...#", "#...#", "#...#", "#...#", ".#.#.", "..#.." },
            ['W'] = new[] { "#...#", "#...#", "#...#", "#.#.#", "#.#.#", "##.##", "#...#" },
            ['X'] = new[] { "#...#", "#...#", ".#.#.", "..#..", ".#.#.", "#...#", "#...#" },
            ['Y'] = new[] { "#...#", "#...#", ".#.#.", "..#..", "..#..", "..#..", "..#.." },
            ['Z'] = new[] { "#####", "....#", "...#.", "..#..", ".#...", "#....", "#####" },
            ['2'] = new[] { ".###.", "#...#", "....#", "...#.", "..#..", ".#...", "#####" },
            ['3'] = new[] { ".###.", "#...#", "....#", ".###.", "....#", "#...#", ".###." },
            ['4'] = new[] { "...#.", "..##.", ".#.#.", "#..#.", "#####", "...#.", "...#." },
            ['5'] = new[] { "#####", "#....", "####.", "....#", "....#", "#...#", ".###." },
            ['6'] = new[] { "..##.", ".#...", "#....", "####.", "#...#", "#...#", ".###." },
            ['7'] = new[] { "#####", "....#", "...#.", "..#..", "..#..", "..#..", "..#.." },
            ['8'] = new[] { ".###.", "#...#", "#...#", ".###.", "#...#", "#...#", ".###." },
            ['9'] = new[] { ".###.", "#...#", "#...#", ".####", "....#", "...#.", ".##.." }
        };

        #endregion
    }
}
