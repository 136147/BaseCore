using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;
using System.Text;

namespace BaseCore
{
    public class CaptchaResult
    {
        public string Code { get; set; }
        public string Base64Image { get; set; }
        public byte[] ImageBytes { get; set; }
    }

    public class CaptchaGenerator
    {
        private readonly Random _random = new Random();

        // 排除易混淆字符: 0,O,1,l,I等
        private const string CharSet = "23456789ABCDEFGHJKLMNPQRSTUVWXYZabcdefghijkmnpqrstuvwxyz";

        /// <summary>
        /// 生成验证码
        /// </summary>
        /// <param name="width">图片宽度</param>
        /// <param name="height">图片高度</param>
        /// <param name="codeLength">验证码长度</param>
        /// <returns></returns>
        public CaptchaResult Generate(int width = 200, int height = 80, int codeLength = 4)
        {
            // 1. 生成随机验证码文本
            string code = GenerateCode(codeLength);

            // 2. 创建图片
            using (Bitmap bitmap = new Bitmap(width, height, PixelFormat.Format32bppArgb))
            using (Graphics g = Graphics.FromImage(bitmap))
            {
                // 3. 生成杂乱背景
                DrawChaoticBackground(bitmap, g, width, height);

                // 4. 绘制干扰线
                DrawInterferenceLines(g, width, height);

                // 5. 绘制扭曲文字
                DrawDistortedText(g, code, width, height);

                // 6. 添加噪点
                AddNoise(bitmap, width, height);

                // 7. 输出
                byte[] imageBytes = BitmapToBytes(bitmap);
                string base64 = Convert.ToBase64String(imageBytes);

                return new CaptchaResult
                {
                    Code = code,
                    Base64Image = $"data:image/png;base64,{base64}",
                    ImageBytes = imageBytes
                };
            }
        }

        /// <summary>
        /// 生成随机验证码文本
        /// </summary>
        private string GenerateCode(int length)
        {
            StringBuilder sb = new StringBuilder();
            for (int i = 0; i < length; i++)
            {
                sb.Append(CharSet[_random.Next(CharSet.Length)]);
            }
            return sb.ToString();
        }

        /// <summary>
        /// 绘制杂乱背景（随机色块风格）
        /// </summary>
        private void DrawChaoticBackground(Bitmap bitmap, Graphics g, int width, int height)
        {
            // 方法1: 先填充一个随机的基础色
            Color baseColor = Color.FromArgb(
                _random.Next(200, 255),
                _random.Next(200, 255),
                _random.Next(200, 255)
            );
            g.Clear(baseColor);

            // 方法2: 添加随机彩色块（产生杂乱感）
            int blockCount = _random.Next(20, 40);
            for (int i = 0; i < blockCount; i++)
            {
                int blockX = _random.Next(width);
                int blockY = _random.Next(height);
                int blockW = _random.Next(10, 40);
                int blockH = _random.Next(10, 40);

                Color blockColor = Color.FromArgb(
                    _random.Next(180, 255),
                    _random.Next(180, 255),
                    _random.Next(180, 255)
                );

                using (Brush brush = new SolidBrush(blockColor))
                {
                    g.FillRectangle(brush, blockX, blockY, blockW, blockH);
                }
            }

            // 方法3: 渐变效果增加复杂度
            using (LinearGradientBrush gradient = new LinearGradientBrush(
                new Rectangle(0, 0, width, height),
                Color.FromArgb(50, Color.White),
                Color.FromArgb(50, Color.Black),
                LinearGradientMode.ForwardDiagonal))
            {
                g.FillRectangle(gradient, 0, 0, width, height);
            }
        }

        /// <summary>
        /// 绘制干扰线
        /// </summary>
        private void DrawInterferenceLines(Graphics g, int width, int height)
        {
            int lineCount = _random.Next(3, 8);

            for (int i = 0; i < lineCount; i++)
            {
                Point p1 = new Point(_random.Next(width), _random.Next(height));
                Point p2 = new Point(_random.Next(width), _random.Next(height));

                Color lineColor = Color.FromArgb(
                    _random.Next(100, 200),
                    _random.Next(100, 200),
                    _random.Next(100, 200)
                );

                using (Pen pen = new Pen(lineColor, _random.Next(1, 3)))
                {
                    // 随机使用虚线或实线
                    if (_random.Next(2) == 0)
                    {
                        pen.DashStyle = DashStyle.Dash;
                    }
                    g.DrawLine(pen, p1, p2);
                }
            }
        }

        /// <summary>
        /// 绘制扭曲文字（每个字符位置、角度、大小随机）
        /// </summary>
        private void DrawDistortedText(Graphics g, string text, int width, int height)
        {
            int charWidth = width / text.Length;
            int startX = (width - (text.Length * charWidth)) / 2;

            for (int i = 0; i < text.Length; i++)
            {
                // 随机字体大小和样式
                int fontSize = _random.Next(28, 42);
                FontStyle style = FontStyle.Regular;
                if (_random.Next(2) == 0) style |= FontStyle.Bold;
                if (_random.Next(2) == 0) style |= FontStyle.Italic;

                using (Font font = new Font("Arial", fontSize, style))
                {
                    // 随机颜色（但需要足够深，与背景区分）
                    Color textColor = Color.FromArgb(
                        _random.Next(20, 120),
                        _random.Next(20, 120),
                        _random.Next(20, 120)
                    );

                    using (Brush brush = new SolidBrush(textColor))
                    {
                        // 每个字符的X位置
                        int x = startX + i * charWidth + _random.Next(-5, 5);
                        // Y位置随机偏移（产生波浪效果）
                        int y = _random.Next(height / 3, height * 2 / 3 - 10);

                        // 保存当前的变换状态
                        GraphicsState state = g.Save();

                        // 对每个字符应用旋转变换（扭曲效果）
                        g.TranslateTransform(x + charWidth / 2, y + fontSize / 3);
                        float angle = _random.Next(-25, 25);
                        g.RotateTransform(angle);

                        // 绘制字符
                        SizeF textSize = g.MeasureString(text[i].ToString(), font);
                        g.DrawString(text[i].ToString(), font, brush,
                            -textSize.Width / 2, -textSize.Height / 2);

                        // 恢复变换
                        g.Restore(state);
                    }
                }
            }
        }

        /// <summary>
        /// 添加噪点（像素级干扰）
        /// </summary>
        private void AddNoise(Bitmap bitmap, int width, int height)
        {
            int noiseCount = width * height / 30; // 约3%的像素是噪点

            for (int i = 0; i < noiseCount; i++)
            {
                int x = _random.Next(width);
                int y = _random.Next(height);

                Color noiseColor = Color.FromArgb(
                    _random.Next(256),
                    _random.Next(256),
                    _random.Next(256)
                );

                bitmap.SetPixel(x, y, noiseColor);
            }
        }

        /// <summary>
        /// Bitmap 转 byte数组
        /// </summary>
        private byte[] BitmapToBytes(Bitmap bitmap)
        {
            using (MemoryStream ms = new MemoryStream())
            {
                bitmap.Save(ms, ImageFormat.Png);
                return ms.ToArray();
            }
        }
    }

    //// 使用示例
    //class Program
    //{
    //    static void Main(string[] args)
    //    {
    //        CaptchaGenerator generator = new CaptchaGenerator();

    //        // 生成验证码
    //        CaptchaResult result = generator.Generate(width: 250, height: 90, codeLength: 4);

    //        Console.WriteLine($"验证码文本: {result.Code}");
    //        Console.WriteLine($"Base64图片长度: {result.Base64Image.Length} 字符");

    //        // 保存为文件（可选）
    //        string filePath = "captcha.png";
    //        File.WriteAllBytes(filePath, result.ImageBytes);
    //        Console.WriteLine($"图片已保存: {filePath}");

    //        // 如果是 Web 应用，直接返回 result.Base64Image 给前端即可
    //        // 后端需要将 result.Code 存入 Session/Redis，并设置过期时间
    //    }
    //}
}