using System.Drawing.Drawing2D;

namespace ChatFlow
{
    /// <summary>
    /// 「让他收尾 / 催促」图标：机器人头像（单根天线 + 方头 + 双眼 + 方形大嘴）+ 右上角白底徽章
    /// （收尾 = 红环叉，催促 = 橙叹号）。行内自绘与壳侧右键菜单共用这一份几何：
    /// ChatFlow 不引 AntdUI，菜单图片也从这里出，避免两处各画一遍必然走形。
    /// </summary>
    public static class ChatThinkingIcons
    {
        private const float Unit = 24f;
        private static readonly Color Bot = Color.FromArgb(0x16, 0x77, 0xFF);
        private static readonly Color DoneMark = Color.FromArgb(0xE5, 0x48, 0x4D);
        private static readonly Color HurryMark = Color.FromArgb(0xC2, 0x41, 0x0C);

        /// <summary>出一张位图给 ContextMenuStrip 用（调用方负责 Dispose）。</summary>
        public static Image Render(bool done, int size)
        {
            int px = Math.Max(8, size);
            var bmp = new Bitmap(px, px);
            using (var g = Graphics.FromImage(bmp))
            {
                g.SmoothingMode = SmoothingMode.AntiAlias;
                g.Clear(Color.Transparent);
                Draw(g, new RectangleF(0, 0, px, px), done);
            }
            return bmp;
        }

        /// <summary>在给定方框里按 24 网格等比绘制。</summary>
        public static void Draw(Graphics g, RectangleF box, bool done)
        {
            float scale = box.Width / Unit;
            if (scale <= 0) return;

            GraphicsState state = g.Save();
            try
            {
                g.TranslateTransform(box.X, box.Y);
                g.ScaleTransform(scale, scale);

                using (var bot = new SolidBrush(Bot))
                using (var white = new SolidBrush(Color.White))
                using (var mouthLine = new SolidBrush(Color.FromArgb(46, 0, 0, 0)))
                {
                    // 天线：单根，居中对准头部水平中心
                    g.FillRectangle(bot, 9.4f, 3.8f, 1.4f, 4.6f);
                    g.FillEllipse(bot, 10.1f - 1.35f, 2.9f - 1.35f, 2.7f, 2.7f);
                    // 头
                    using (var head = Rounded(2.6f, 8.0f, 15.0f, 12.6f, 4.0f)) g.FillPath(bot, head);
                    // 眼睛
                    g.FillEllipse(white, 7.0f - 1.3f, 12.2f - 1.3f, 2.6f, 2.6f);
                    g.FillEllipse(white, 13.2f - 1.3f, 12.2f - 1.3f, 2.6f, 2.6f);
                    // 方形大嘴
                    using (var mouth = Rounded(6.4f, 14.4f, 7.4f, 4.6f, 1.3f)) g.FillPath(white, mouth);
                    // 嘴内三条竖线：小尺寸会糊成灰片，只在大图标里画
                    if (box.Width >= 20)
                    {
                        g.FillRectangle(mouthLine, 8.0f, 14.4f, 0.8f, 4.6f);
                        g.FillRectangle(mouthLine, 9.6f, 14.4f, 0.8f, 4.6f);
                        g.FillRectangle(mouthLine, 11.2f, 14.4f, 0.8f, 4.6f);
                    }

                    // 右上角白底徽章
                    const float bx = 19.4f, by = 5.6f;
                    g.FillEllipse(white, bx - 4.8f, by - 4.8f, 9.6f, 9.6f);
                    if (done)
                    {
                        using var pen = new Pen(DoneMark, 1.7f) { StartCap = LineCap.Round, EndCap = LineCap.Round };
                        g.DrawEllipse(pen, bx - 3.5f, by - 3.5f, 7.0f, 7.0f);
                        g.DrawLine(pen, 17.1f, 7.9f, 21.7f, 3.3f);
                    }
                    else
                    {
                        using var mark = new SolidBrush(HurryMark);
                        using (var bar = Rounded(18.5f, 2.9f, 1.8f, 3.3f, 0.9f)) g.FillPath(mark, bar);
                        g.FillEllipse(mark, bx - 1.0f, 7.9f - 1.0f, 2.0f, 2.0f);
                    }
                }
            }
            finally
            {
                g.Restore(state);
            }
        }

        private static GraphicsPath Rounded(float x, float y, float w, float h, float radius)
        {
            var path = new GraphicsPath();
            float d = Math.Max(0.2f, Math.Min(radius * 2f, Math.Min(w, h)));
            path.AddArc(x, y, d, d, 180, 90);
            path.AddArc(x + w - d, y, d, d, 270, 90);
            path.AddArc(x + w - d, y + h - d, d, d, 0, 90);
            path.AddArc(x, y + h - d, d, d, 90, 90);
            path.CloseFigure();
            return path;
        }
    }
}
