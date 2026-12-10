using System.Drawing.Drawing2D;

namespace ChatFlow
{
    /// <summary>
    /// 点击工具行左侧 gutter 图标后弹出的浮层：显示该行完整文本（自动换行，不截断）。
    /// 宽度封顶为 ChatFlow 控件宽度的 2/3；用 ToolStripDropDown 承载，点外面/Esc 自动收起。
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
        /// </summary>
        private sealed class ToolLinePanel : Control
        {
            private const int Pad = 10;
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
                int textW = Math.Max(1, maxWidth - pad * 2 - Inset * 2);
                lines = Wrap(text, font, textW);
                lineH = Math.Max(1, TextRenderer.MeasureText("Hg", font).Height + 2);
                int widest = 0;
                foreach (string line in lines)
                    widest = Math.Max(widest, TextRenderer.MeasureText(line, font,
                        new Size(textW, int.MaxValue), Flags).Width);
                int w = Math.Max(1, Math.Min(maxWidth, Math.Max(80 * d, widest + pad * 2 + Inset * 2)));
                int h = lines.Count * lineH + pad * 2 + Inset * 2;
                PopupSize = new Size(w, h);
                Size = PopupSize;
                Region = new Region(RoundRect(new Rectangle(0, 0, w - 1, h - 1), 6 * d));
                Invalidate();
            }

            private static List<string> Wrap(string value, Font f, int maxW)
            {
                var result = new List<string>();
                var size = new Size(maxW, int.MaxValue);
                foreach (string raw in value.Replace("\r\n", "\n").Split('\n'))
                {
                    if (raw.Length == 0) { result.Add(""); continue; }
                    string cur = "";
                    foreach (char c in raw)
                    {
                        string next = cur + c;
                        if (cur.Length > 0 && TextRenderer.MeasureText(next, f, size, Flags).Width > maxW)
                        {
                            result.Add(cur);
                            cur = c.ToString();
                        }
                        else cur = next;
                    }
                    result.Add(cur);
                }
                return result;
            }

            private static GraphicsPath RoundRect(Rectangle r, int radius)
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
