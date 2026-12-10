using System.Drawing.Drawing2D;

namespace ChatFlow
{
    /// <summary>
    /// 聊天末尾的「工作中…」指示行：旋转弧线 + 文案，执行期间常驻在最后一条消息之后。
    /// 动画由独立 Timer 驱动，只重绘本行，不触发整表重排，避免流式输出时卡顿。
    /// </summary>
    internal sealed class ChatThinkingRow : Control
    {
        internal const int RowHeightDip = 40;
        private const string WorkingText = "工作中…";
        private const string ThrottledText = "限流中…";
        private static readonly Color ThrottleAccent = Color.FromArgb(0xD9, 0x7A, 0x1A);

        private readonly System.Windows.Forms.Timer spin = new() { Interval = 55 };
        private readonly Font font = new("Microsoft YaHei UI", 9F);
        private readonly ToolTip hint = new() { InitialDelay = 300, ReshowDelay = 100 };
        private string hintText = "";
        private bool throttled;
        private int angle;
        private int textWidth = -1;
        private string measuredLabel;
        private int measuredDpi;
        private GraphicsPath pillPath;
        private Rectangle pillPathRect;
        // 每帧画三个 GDI 对象是分配热点（F-3185bf7d）：按颜色缓存，颜色/线宽变了才重建
        private SolidBrush fillBrush;
        private Color fillBrushKey;
        private bool fillBrushThrottled;
        private Pen trackPen;
        private Pen arcPen;
        private Color penKey;
        private float penStroke;
        private bool busy = true;
        private Rectangle pillHit;
        private Rectangle actionHit;
        private bool actionVisible;
        private string actionText = "";
        private string progress = "";
        private readonly ToolTip actionTip = new() { InitialDelay = 400 };

        /// <summary>限流生效：文案换成「限流中…」、底色换成警示色，可点击弹出跳过菜单。</summary>
        public bool Throttled
        {
            get => throttled;
            set
            {
                if (throttled == value) return;
                throttled = value;
                Invalidate();
            }
        }

        /// <summary>本轮是否还在跑：空闲时不跑旋转节拍（只画静止的弧，不再 55ms 空转重绘）。</summary>
        public bool Busy
        {
            get => busy;
            set
            {
                if (busy == value) return;
                busy = value;
                SyncSpin();
            }
        }

        /// <summary>悬停提示（限流规则与当前剩余配额）。</summary>
        public string Hint
        {
            get => hintText;
            set
            {
                string next = value ?? "";
                if (string.Equals(hintText, next, StringComparison.Ordinal)) return;
                hintText = next;
                hint.SetToolTip(this, hintText);
            }
        }

        /// <summary>点击限流标签：宿主弹该状态对应的菜单（限流时是跳过限流）。</summary>
        public event EventHandler Clicked;

        /// <summary>超阈值时行右侧的「让他收尾」图标按钮被点。</summary>
        public event EventHandler ActionClicked;

        /// <summary>在胶囊上点右键：宿主弹「催促 / 让他收尾」（限流时再加跳过限流）。</summary>
        public event EventHandler MenuRequested;

        /// <summary>右侧收尾按钮是否显示（宿主按本轮步数判定；只在超阈值时出现）。</summary>
        public bool ActionVisible
        {
            get => actionVisible;
            set
            {
                if (actionVisible == value) return;
                actionVisible = value;
                // 悬停说明只在按钮真的画出来时挂上，否则整行空白处也会弹「让他收尾」
                actionTip.SetToolTip(this, value ? actionText : "");
                Invalidate();
            }
        }

        /// <summary>收尾按钮的悬停说明：按钮只画图标，文字进 tooltip。</summary>
        public string ActionText
        {
            get => actionText;
            set
            {
                string next = value ?? "";
                if (string.Equals(actionText, next, StringComparison.Ordinal)) return;
                actionText = next;
                actionTip.SetToolTip(this, actionVisible ? actionText : "");
            }
        }

        /// <summary>胶囊后面的进度后缀（「40 步 · 3 分钟」）：空 = 不显示。</summary>
        public string Progress
        {
            get => progress;
            set
            {
                string next = value ?? "";
                if (string.Equals(progress, next, StringComparison.Ordinal)) return;
                progress = next;
                measuredLabel = null;   // 文案变了：宽度缓存作废
                Invalidate();
            }
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);
            if (e.Button == MouseButtons.Right)
            {
                // 右键只在胶囊上有菜单：行右半边的空白不弹
                if (pillHit.Contains(e.Location)) MenuRequested?.Invoke(this, EventArgs.Empty);
                return;
            }
            if (e.Button != MouseButtons.Left) return;
            // 先判收尾按钮：漏了这一层，点按钮会顺手弹出跳过限流菜单
            if (actionVisible && actionHit.Contains(e.Location))
            {
                ActionClicked?.Invoke(this, EventArgs.Empty);
                return;
            }
            if (throttled && pillHit.Contains(e.Location)) Clicked?.Invoke(this, EventArgs.Empty);
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            Cursor = (actionVisible && actionHit.Contains(e.Location))
                || (throttled && pillHit.Contains(e.Location)) ? Cursors.Hand : Cursors.Default;
        }

        public ChatThinkingRow()
        {
            SetStyle(ControlStyles.AllPaintingInWmPaint
                | ControlStyles.OptimizedDoubleBuffer
                | ControlStyles.UserPaint, true);
            BackColor = Color.WhiteSmoke;
            TabStop = false;
            spin.Tick += (_, _) =>
            {
                angle = (angle + 30) % 360;
                Invalidate();
            };
        }

        private int S(float value) => Math.Max(1, (int)Math.Round(value * DeviceDpi / 96f));

        /// <summary>布局时调用：同步底色与动画状态，返回行高（像素）。</summary>
        public int Bind(int width)
        {
            // 整行底色跟随所属聊天区（ChatFlowControl 的实际背景 = Surface），
            // 不要用 ChatTheme.Back：灰蓝主题下 Back=Page 灰蓝，指示行整行铺灰蓝会成一条横条
            // （消息行是白底，胶囊底色由 OnPaint 自己画淡色）。
            BackColor = Parent?.BackColor ?? ChatTheme.Current?.Back ?? Color.WhiteSmoke;
            SyncSpin();
            Invalidate();
            return S(RowHeightDip);
        }

        private void SyncSpin()
        {
            if (Visible && busy)
            {
                if (!spin.Enabled) spin.Start();
            }
            else spin.Stop();
        }

        protected override void OnVisibleChanged(EventArgs e)
        {
            base.OnVisibleChanged(e);
            SyncSpin();
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Color accent = throttled ? ThrottleAccent : ChatTheme.Current?.Accent ?? Color.FromArgb(0x16, 0x77, 0xFF);
            Color fore = throttled ? ThrottleAccent : ChatTheme.Current?.ForeDim ?? Color.FromArgb(0x5F, 0x6E, 0x7E);
            string label = (throttled ? ThrottledText : WorkingText)
                + (progress.Length > 0 ? " · " + progress : "");
            var g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;

            int pad = S(10);
            int icon = S(14);
            int gap = S(8);
            // 文案只有「工作中…/限流中…」两种，尺寸不变：每帧 MeasureText 是白做
            if (measuredLabel != label || measuredDpi != DeviceDpi)
            {
                measuredLabel = label;
                measuredDpi = DeviceDpi;
                textWidth = TextRenderer.MeasureText(g, label, font, Size.Empty, TextFormatFlags.NoPadding).Width;
            }
            int pillHeight = S(28);
            int pillWidth = pad * 2 + icon + gap + textWidth;
            int left = S(12);
            int top = Math.Max(0, (Height - pillHeight) / 2);

            // 淡色胶囊底：让指示条在深浅主题上都不会“浮”在正文里；限流时换成警示色
            var pillRect = new Rectangle(left, top, pillWidth, pillHeight);
            pillHit = pillRect;
            if (pillPath == null || pillPathRect != pillRect)
            {
                pillPath?.Dispose();
                pillPath = Rounded(pillRect, pillHeight / 2);
                pillPathRect = pillRect;
            }
            g.FillPath(FillBrush(accent), pillPath);

            // 旋转弧线：浅色轨道 + 加粗高亮弧，弧端圆头
            int size = icon - S(2);
            int cx = left + pad + icon / 2;
            int cy = top + pillHeight / 2;
            var circle = new Rectangle(cx - size / 2, cy - size / 2, size, size);
            float stroke = Math.Max(1.5f, S(1.5f));
            var (track, arc) = Pens(accent, stroke);
            g.DrawEllipse(track, circle);
            g.DrawArc(arc, circle, angle, 110);

            TextRenderer.DrawText(g, label, font,
                new Rectangle(left + pad + icon + gap, top, textWidth + 2, pillHeight), fore,
                TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding);

            // 超阈值时右侧出「让他收尾」纯图标按钮：只画图标，文字进 tooltip
            if (actionVisible)
            {
                int hit = S(30);
                int drawn = S(22);
                actionHit = new Rectangle(Width - S(10) - hit, Math.Max(0, (Height - hit) / 2), hit, hit);
                ChatThinkingIcons.Draw(g, new RectangleF(
                    actionHit.X + (hit - drawn) / 2f, actionHit.Y + (hit - drawn) / 2f, drawn, drawn), true);
            }
            else actionHit = Rectangle.Empty;
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                spin.Stop();
                spin.Dispose();
                font.Dispose();
                hint.Dispose();
                actionTip.Dispose();
                pillPath?.Dispose();
                fillBrush?.Dispose();
                trackPen?.Dispose();
                arcPen?.Dispose();
            }
            base.Dispose(disposing);
        }

        private SolidBrush FillBrush(Color accent)
        {
            if (fillBrush != null && fillBrushKey == accent && fillBrushThrottled == throttled) return fillBrush;
            fillBrush?.Dispose();
            fillBrush = new SolidBrush(Color.FromArgb(throttled ? 40 : 16, accent));
            fillBrushKey = accent;
            fillBrushThrottled = throttled;
            return fillBrush;
        }

        private (Pen Track, Pen Arc) Pens(Color accent, float stroke)
        {
            if (trackPen != null && penKey == accent && penStroke == stroke) return (trackPen, arcPen);
            trackPen?.Dispose();
            arcPen?.Dispose();
            trackPen = new Pen(Color.FromArgb(48, accent), stroke);
            arcPen = new Pen(accent, stroke) { StartCap = LineCap.Round, EndCap = LineCap.Round };
            penKey = accent;
            penStroke = stroke;
            return (trackPen, arcPen);
        }

        private static GraphicsPath Rounded(Rectangle rect, int radius)
        {
            var path = new GraphicsPath();
            int d = Math.Max(1, Math.Min(radius * 2, Math.Min(rect.Width, rect.Height)));
            path.AddArc(rect.Left, rect.Top, d, d, 180, 90);
            path.AddArc(rect.Right - d, rect.Top, d, d, 270, 90);
            path.AddArc(rect.Right - d, rect.Bottom - d, d, d, 0, 90);
            path.AddArc(rect.Left, rect.Bottom - d, d, d, 90, 90);
            path.CloseFigure();
            return path;
        }
    }
}
