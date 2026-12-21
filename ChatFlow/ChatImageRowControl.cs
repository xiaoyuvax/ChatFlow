using System.Drawing.Drawing2D;

namespace ChatFlow
{
    /// <summary>点击图片行里的某张图后触发：回传整行图片、被点下标与图片所在屏幕矩形。</summary>
    public sealed class ChatImagePreviewEventArgs : EventArgs
    {
        public ChatImagePreviewEventArgs(ChatFlowItem item, ChatImageRow row, int index, Rectangle cellScreenBounds)
        {
            Item = item;
            Row = row;
            Index = index;
            CellScreenBounds = cellScreenBounds;
        }

        public ChatFlowItem Item { get; }
        public ChatImageRow Row { get; }
        public int Index { get; }
        public Rectangle CellScreenBounds { get; }
        public IReadOnlyList<string> Paths => Row?.Paths ?? [];
    }

    /// <summary>正文区的图片行：按行/列网格缩放排列缩略图，点击打开大图预览窗。</summary>
    public sealed class ChatImageRowControl : Control
    {
        private const int MinCellDip = 140;
        private const int MaxCellHeightDip = 200;
        private const int GapDip = 6;
        private const int InsetDip = 8;
        private const int CaptionDip = 20;

        private readonly List<Bitmap> _thumbs = [];
        private readonly List<Rectangle> _cells = [];
        private ChatImageRow _row;
        private int _cellW, _cellH, _gap, _inset, _top, _captionH, _cols, _rows;
        private int _boundWidth = -1, _boundDpi = -1, _measured;

        public event Action<int, Rectangle> ImageClicked;

        /// <summary>当前绑定的图片行（控件会被池化复用，点击时要读最新的这一份）。</summary>
        public ChatImageRow Row => _row;

        /// <summary>当前所属条目：控件池化复用后旧条目作废，点击时按这里的值回传。</summary>
        internal ChatFlowItem OwnerItem { get; set; }

        public ChatImageRowControl()
        {
            DoubleBuffered = true;
            SetStyle(ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw | ControlStyles.UserPaint, true);
            Cursor = Cursors.Hand;
        }

        private int S(int dip) => Math.Max(1, (int)Math.Round(dip * DeviceDpi / 96.0));

        /// <summary>按图片数量与可用宽度算出行列：模型给了行列就沿用（不足时补齐），否则按宽度自动排。</summary>
        public static (int Rows, int Cols) GridOf(ChatImageRow row, int width, float scale)
        {
            int count = Math.Max(1, row?.Paths?.Count ?? 0);
            int inset = (int)Math.Round(InsetDip * scale);
            int minCell = (int)Math.Round(MinCellDip * scale);
            int available = Math.Max(40, width - inset * 2);
            int maxCols = Math.Max(1, available / Math.Max(1, minCell));
            int cols = row?.Cols ?? 0, rows = row?.Rows ?? 0;
            if (cols > 0 && rows > 0)
            {
                cols = Math.Max(1, cols);
                rows = Math.Max(rows, (count + cols - 1) / cols);
                return (rows, cols);
            }
            if (cols > 0)
            {
                cols = Math.Max(1, cols);
                return ((count + cols - 1) / cols, cols);
            }
            if (rows > 0)
            {
                rows = Math.Max(1, rows);
                cols = (count + rows - 1) / rows;
                return (rows, cols);
            }
            cols = Math.Min(count, maxCols);
            return ((count + cols - 1) / cols, cols);
        }

        public static int MeasureHeight(ChatImageRow row, int width, int dpi)
        {
            int count = row?.Paths?.Count ?? 0;
            if (count == 0) return 0;
            float scale = dpi / 96f;
            int S(int dip) => Math.Max(1, (int)Math.Round(dip * scale));
            var (rows, cols) = GridOf(row, width, scale);
            int inset = S(InsetDip), gap = S(GapDip), top = S(GapDip);
            int available = Math.Max(40, width - inset * 2);
            int cellW = Math.Max(20, (available - gap * (cols - 1)) / cols);
            int cellH = Math.Min(cellW, S(MaxCellHeightDip));
            int caption = string.IsNullOrWhiteSpace(row?.Caption) ? 0 : S(CaptionDip);
            return top + caption + rows * cellH + Math.Max(0, rows - 1) * gap + S(GapDip) + S(4);
        }

        public int Bind(ChatImageRow row, int width)
        {
            // 滚动每变一次值就整屏重排一次，Bind 会被反复调用：行与宽度都没变就沿用上次的缩略图与高度，
            // 否则每一帧都重新解码一遍磁盘上的原图（拖动卡顿的主因）。
            if (ReferenceEquals(_row, row) && _boundWidth == width && _boundDpi == DeviceDpi)
                return _measured;
            _row = row;
            _boundWidth = width;
            _boundDpi = DeviceDpi;
            DisposeThumbs();
            _cells.Clear();
            if (row?.Paths == null || row.Paths.Count == 0)
            {
                _rows = _cols = 0;
                _measured = 0;
                return 0;
            }
            _inset = S(InsetDip);
            _gap = S(GapDip);
            _top = S(GapDip);
            _captionH = string.IsNullOrWhiteSpace(row.Caption) ? 0 : S(CaptionDip);
            var (rows, cols) = GridOf(row, width, DeviceDpi / 96f);
            _rows = rows;
            _cols = cols;
            int available = Math.Max(40, width - _inset * 2);
            _cellW = Math.Max(20, (available - _gap * (cols - 1)) / cols);
            _cellH = Math.Min(_cellW, S(MaxCellHeightDip));

            int y = _top + _captionH;
            for (int i = 0; i < row.Paths.Count; i++)
            {
                int r = i / cols, c = i % cols;
                _cells.Add(new Rectangle(_inset + c * (_cellW + _gap), y + r * (_cellH + _gap), _cellW, _cellH));
                _thumbs.Add(LoadThumb(row.Paths[i], _cellW, _cellH));
            }
            _measured = MeasureHeight(row, width, DeviceDpi);
            return _measured;
        }

        /// <summary>本控件从磁盘解码缩略图的次数（重绑复用是否生效的观测点）。</summary>
        internal int ThumbLoads { get; private set; }

        private Bitmap LoadThumb(string path, int cellW, int cellH)
        {
            try
            {
                if (string.IsNullOrWhiteSpace(path) || !File.Exists(path)) return null;
                ThumbLoads++;
                using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
                using var source = Image.FromStream(stream, useEmbeddedColorManagement: false, validateImageData: false);
                var size = Fit(source.Width, source.Height, Math.Max(1, cellW), Math.Max(1, cellH));
                var thumb = new Bitmap(Math.Max(1, size.Width), Math.Max(1, size.Height));
                using var g = Graphics.FromImage(thumb);
                g.InterpolationMode = InterpolationMode.HighQualityBicubic;
                g.SmoothingMode = SmoothingMode.AntiAlias;
                g.DrawImage(source, new Rectangle(0, 0, thumb.Width, thumb.Height));
                return thumb;
            }
            catch
            {
                return null;
            }
        }

        private static Size Fit(int w, int h, int boxW, int boxH)
        {
            if (w <= 0 || h <= 0) return new Size(1, 1);
            float ratio = Math.Min((float)boxW / w, (float)boxH / h);
            return new Size(Math.Max(1, (int)Math.Round(w * ratio)), Math.Max(1, (int)Math.Round(h * ratio)));
        }

        private void DisposeThumbs()
        {
            foreach (var thumb in _thumbs) thumb?.Dispose();
            _thumbs.Clear();
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing) DisposeThumbs();
            base.Dispose(disposing);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            Color back = ChatTheme.Current?.Control ?? Color.FromArgb(245, 245, 245);
            Color fore = ChatTheme.Current?.ForeDim ?? Color.FromArgb(110, 110, 110);
            if (!string.IsNullOrWhiteSpace(_row?.Caption))
            {
                using var f = new Font("Microsoft YaHei UI", 8.5F);
                TextRenderer.DrawText(g, _row.Caption, f,
                    new Rectangle(_inset, _top, Math.Max(10, Width - _inset * 2), _captionH), fore,
                    TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
            }
            for (int i = 0; i < _cells.Count; i++)
            {
                var cell = _cells[i];
                using (var fill = new SolidBrush(back)) g.FillRectangle(fill, cell);
                var thumb = i < _thumbs.Count ? _thumbs[i] : null;
                if (thumb != null)
                {
                    int x = cell.X + (cell.Width - thumb.Width) / 2;
                    int y = cell.Y + (cell.Height - thumb.Height) / 2;
                    g.DrawImage(thumb, x, y, thumb.Width, thumb.Height);
                }
            }
            base.OnPaint(e);
        }

        protected override void OnMouseWheel(MouseEventArgs e)
        {
            if (Parent is ChatFlowControl flow)
            {
                flow.ForwardWheel(e.Delta, ModifierKeys == Keys.Control);
                return;
            }
            base.OnMouseWheel(e);
        }

        protected override void OnMouseUp(MouseEventArgs e)
        {
            base.OnMouseUp(e);
            if (e.Button != MouseButtons.Left) return;
            for (int i = 0; i < _cells.Count; i++)
            {
                if (!_cells[i].Contains(e.Location)) continue;
                Rectangle screen = RectangleToScreen(_cells[i]);
                ImageClicked?.Invoke(i, screen);
                break;
            }
        }
    }
}
