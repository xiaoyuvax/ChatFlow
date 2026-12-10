using System.Drawing.Drawing2D;

namespace ChatFlow
{
    /// <summary>
    /// 点击工具行左侧 gutter 图标后弹出的浮层：显示该行的完整调用文本（自动换行，不截断、不出滚动条）。
    /// 宽度按内容自适应、封顶为 ChatFlow 控件宽度的 2/3；高度随行数增长，超过屏幕工作区才截断并标出剩余行数。
    /// 用 ToolStripDropDown 承载，点外面/Esc 自动收起。
    /// </summary>
    public partial class ChatFlowControl
    {
        private ToolStripDropDown toolDrop;

        /// <summary>在 gutter 图标附近弹出工具行全文；screenAt 为点击的屏幕坐标。</summary>
        internal void ShowToolPopup(string text, Point screenAt)
        {
            if (IsDisposed || string.IsNullOrEmpty(text)) return;
            HideJumpMenu();
            HideToolPopup();

            int maxW = Math.Max(1, ClientSize.Width * 2 / 3);
            var panel = new ToolLinePanel { Owner = this, BackColor = PopupBackColor };
            panel.SetText(text, maxW, chatFont);

            toolDrop = new ToolStripDropDown
            {
                Padding = Padding.Empty,
                Margin = Padding.Empty,
                AutoSize = false,
                // panel 自己画圆角边框：系统边框与矩形阴影会盖住圆角，都关掉
                DropShadowEnabled = false,
            };
            var host = new ToolStripControlHost(panel)
            {
                Padding = Padding.Empty,
                Margin = Padding.Empty,
                AutoSize = false,
                Size = panel.PopupSize,
            };
            toolDrop.Items.Add(host);
            toolDrop.Size = host.Size;
            // 与 panel 同一个圆角 Region：ToolStripDropDown 是独立窗口，只给 panel 设 Region 外面还是直角窗框
            int d = (int)Math.Round(panel.DeviceDpi / 96f);
            var r = panel.PopupSize;
            toolDrop.Region = new Region(ToolLinePanel.RoundRect(
                new Rectangle(0, 0, r.Width - 1, r.Height - 1), 6 * d));
            toolDrop.Closed += (_, _) => toolDrop = null;
            toolDrop.Show(screenAt);
        }

        /// <summary>收起工具行浮层（滚动、控件隐藏、切换主题时调用）。</summary>
        internal void HideToolPopup()
        {
            if (toolDrop == null) return;
            var drop = toolDrop;
            toolDrop = null;
            drop.Close();
            drop.Dispose();
        }

        /// <summary>
        /// 浮层里真正画文字的面板：按可用宽度手动折行，圆角底 + 细边框，跟随主题配色。
        /// 不用滚动条：宽度封顶 2/3，高度跟着行数走；只有超过屏幕工作区才截断并标出剩余行数。
        /// </summary>
        private sealed class ToolLinePanel : Control
        {
            private const int Pad = 12;
            private const int Inset = 3;
            private static readonly TextFormatFlags Flags =
                TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine;
            private string text = "";
            private Font font;
            private List<string> lines = [];
            private int lineH;

            internal ChatFlowControl Owner { get; set; }

            internal ToolLinePanel()
            {
                SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer
                    | ControlStyles.UserPaint, true);
                SetStyle(ControlStyles.Selectable, false);
                TabStop = false;
            }

            internal Size PopupSize { get; private set; }

            internal void SetText(string value, int maxWidth, Font displayFont)
            {
                text = value ?? "";
                font = displayFont ?? new Font("Microsoft YaHei UI", 9F);
                int d = (int)Math.Round(DeviceDpi / 96f);
                int pad = Pad * d;
                // 右侧留 3px 呼吸空间：测量与绘制的宽度取整会差 1px，不垫底末字符会贴边被裁一半
                int extra = 3 * d;
                int textW = Math.Max(1, maxWidth - pad * 2 - Inset * 2 - extra);
                lines = Wrap(text, font, textW);
                lineH = Math.Max(1, TextRenderer.MeasureText("Hg", font).Height + 2);
                int widest = 0;
                foreach (string line in lines)
                    widest = Math.Max(widest, TextRenderer.MeasureText(line, font,
                        new Size(textW, int.MaxValue), Flags).Width);
                int w = Math.Max(1, Math.Min(maxWidth,
                    Math.Max(80 * d, widest + pad * 2 + Inset * 2 + extra)));
                int chrome = pad * 2 + Inset * 2;
                int maxH = MaxHeight(lineH, chrome);
                int keep = lines.Count;
                if (maxH > 0 && lines.Count * lineH + chrome > maxH)
                {
                    // 不滚动也不静默截断：留一行写还剩多少行，其余到底为止
                    keep = Math.Max(1, (maxH - chrome) / lineH - 1);
                    if (keep < lines.Count)
                    {
                        int hidden = lines.Count - keep;
                        lines = lines.Take(keep).ToList();
                        lines.Add($"…（还有 {hidden} 行未显示）");
                    }
                }
                int h = lines.Count * lineH + chrome;
                PopupSize = new Size(w, h);
                Size = PopupSize;
                // panel 与宿主 toolDrop 用同一个圆角 Region：独立窗口的形状由 toolDrop 决定
                Region = new Region(RoundRect(new Rectangle(0, 0, w - 1, h - 1), 6 * d));
                Invalidate();
            }

            /// <summary>浮层高度上限：屏幕工作区的 85%（扣掉一点边距），量不到屏就用 0 = 不限。</summary>
            private int MaxHeight(int lineH, int chrome)
            {
                if (Owner == null || !Owner.IsHandleCreated) return 0;
                try
                {
                    Rectangle area = Screen.FromControl(Owner).WorkingArea;
                    if (area.Height <= 0) return 0;
                    return Math.Max(lineH * 4 + chrome, area.Height * 85 / 100);
                }
                catch (Exception)
                {
                    return 0;
                }
            }

            /// <summary>
            /// 断行优先挑「好位置」：空格、逗号、等号、分号、&amp;、|、括号、斜杠这类分隔符之后。
            /// 长 token（路径、URL）无处可断才硬切，避免一屏里到处是断在半截参数的行。
            /// </summary>
            private static readonly char[] BreakAfter =
                [' ', ',', '=', ';', '&', '|', '(', ')', '[', ']', '{', '}', '/', '\\', ':', '"'];

            private static List<string> Wrap(string value, Font f, int maxW)
            {
                var result = new List<string>();
                var size = new Size(maxW, int.MaxValue);
                foreach (string raw in value.Replace("\r\n", "\n").Split('\n'))
                {
                    // 制表符按 4 空格铺开：TextRenderer 单行测量会把 Tab 当空白，折行判断就失真
                    string line = raw.Replace("\t", "    ").TrimEnd();
                    if (line.Length == 0) { result.Add(""); continue; }
                    int start = 0;
                    while (start < line.Length)
                    {
                        int fit = FittingLength(line, start, f, size, maxW);
                        if (fit <= 0) fit = 1;
                        int end = start + fit;
                        // 找 fit 内最后一个「可断字符」，从那里断开（断点后紧跟的空白留给下一行开头裁剪）
                        int cut = end - 1;
                        while (cut > start && !BreakAfter.Contains(line[cut - 1])) cut--;
                        // 断点太靠前会产出「C:」这类两三个字符的碎行（路径里的 : \ / " 都是可断字符，
                        // 长路径 fit 很大时断点会一路退回开头）；断点不足本行一半宽度就放弃，
                        // 直接按宽度硬切，每行尽量用满可用宽度（折行只由宽度限制触发）。
                        int realEnd = cut > start && cut < end && cut - start >= (end - start) / 2 ? cut : end;
                        result.Add(line.Substring(start, realEnd - start));
                        start = realEnd;
                    }
                }
                return result;
            }

            /// <summary>从 start 起最多能吃多少字符还在 maxW 内（二分：逐字符累加测量是 O(n²)，长命令会卡几百毫秒）。</summary>
            private static int FittingLength(string text, int start, Font f, Size size, int maxW)
            {
                int lo = 1, hi = text.Length - start, best = 0;
                while (lo <= hi)
                {
                    int mid = (lo + hi) / 2;
                    if (TextRenderer.MeasureText(text.Substring(start, mid), f, size, Flags).Width <= maxW)
                    {
                        best = mid;
                        lo = mid + 1;
                    }
                    else hi = mid - 1;
                }
                return best;
            }

            /// <summary>圆角路径（供浮层面板与 toolDrop 窗口共享：两处必须同一个形状）。</summary>
            internal static GraphicsPath RoundRect(Rectangle r, int radius)
            {
                var path = new GraphicsPath();
                int d = Math.Min(radius * 2, Math.Min(r.Width, r.Height));
                path.AddArc(r.Left, r.Top, d, d, 180, 90);
                path.AddArc(r.Right - d, r.Top, d, d, 270, 90);
                path.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
                path.AddArc(r.Left, r.Bottom - d, d, d, 90, 90);
                path.CloseFigure();
                return path;
            }

            protected override void OnPaint(PaintEventArgs e)
            {
                base.OnPaint(e);
                var palette = ChatTheme.Current;
                Color fore = palette?.ChatFore ?? Color.FromArgb(0x1B, 0x26, 0x33);
                Color border = palette?.Border ?? Color.FromArgb(0xC8, 0xC8, 0xC8);
                int d = (int)Math.Round(DeviceDpi / 96f);
                int pad = Pad * d, inset = Inset * d;
                using (var pen = new Pen(border, Math.Max(1f, d)))
                    e.Graphics.DrawPath(pen, RoundRect(new Rectangle(0, 0, Width - 1, Height - 1), 6 * d));
                for (int i = 0; i < lines.Count; i++)
                    TextRenderer.DrawText(e.Graphics, lines[i], font,
                        new Rectangle(pad + inset, pad + inset + i * lineH, Width - pad * 2 - inset * 2, lineH),
                        fore, Flags | TextFormatFlags.Left | TextFormatFlags.Top);
            }
        }
    }
}
