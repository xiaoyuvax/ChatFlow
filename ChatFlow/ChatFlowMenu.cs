using System.Drawing.Drawing2D;

namespace ChatFlow
{
    /// <summary>轻量 Antd 风格右键菜单（不依赖 AntdUI）：白底圆角、浅色悬停块。</summary>
    internal static class ChatFlowMenu
    {
        public static void Show(ChatFlowControl owner, ChatFlowItem item, Point screen)
        {
            if (owner == null || item == null) return;

            string selected = owner.RowOf(item)?.GetSelectedText();
            bool hasSelection = !string.IsNullOrEmpty(selected);
            var actions = owner.SelectionActions ?? [];

            var palette = ChatTheme.Current;
            Color back = palette?.Control ?? Color.White;
            Color fore = palette?.Fore ?? Color.FromArgb(0x1F, 0x1F, 0x1F);
            Color hover = palette?.MenuHover ?? Color.FromArgb(0xF0, 0xF2, 0xF5);
            Color border = palette?.Border ?? Color.FromArgb(0xE8, 0xE8, 0xE8);
            int pad = Dip(owner, 6);
            int radius = Dip(owner, 8);
            var renderer = new MenuRenderer(back, fore, hover, border, Dip(owner, 6));
            void Round(ToolStripDropDown strip) => strip.Opened += (_, _) => strip.Region = new Region(RoundedRect(strip.ClientRectangle, radius));

            var menu = new ContextMenuStrip
            {
                ShowImageMargin = false,
                ShowCheckMargin = false,
                BackColor = back,
                ForeColor = fore,
                Font = new Font("Segoe UI", 9F),
                Padding = new Padding(pad),
                Renderer = renderer
            };
            Round(menu);
            // 分组：编辑（撤回）｜复制｜视图（选择/折叠）｜操作（勾选后批量）
            if (owner.CanUndo) menu.Items.Add(Item("撤回", () => owner.RequestUndo(item)));
            if (owner.CanUndo) menu.Items.Add(new ToolStripSeparator());
            if (owner.CanCopy) menu.Items.Add(Item("复制本条对话", () => owner.RequestCopy(item)));
            menu.Items.Add(Item("复制选择文本", () => CopyText(selected), hasSelection));
            menu.Items.Add(new ToolStripSeparator());
            // 「选择」不只是开勾选框：已打开时给出关闭入口，免得勾着却找不到退出口
            menu.Items.Add(Item(owner.ShowSelection ? "取消选择" : "选择", owner.ToggleSelectionMode));
            // 长会话里展开的过程块要一屏一屏往下翻：给一个一次收完的入口（没有展开块时置灰）
            menu.Items.Add(Item("折叠所有思维链区域", owner.CollapseAllThinking, owner.HasExpandedThinking));
            // 「操作」只在有勾选项时出现：勾选动作没有目标时列出来只会让人误点
            if (actions.Count > 0 && owner.HasCheckedTurns)
            {
                menu.Items.Add(new ToolStripSeparator());
                var root = new ToolStripMenuItem("操作") { AutoSize = true, Padding = new Padding(12, 7, 22, 7) };
                root.DropDown.Renderer = renderer;
                root.DropDown.BackColor = back;
                root.DropDown.Font = menu.Font;
                Round(root.DropDown);
                foreach (var action in actions)
                    root.DropDownItems.Add(Item(action.Text, () => owner.RaiseSelectionAction(action.Key)));
                menu.Items.Add(root);
            }

            menu.Closed += (_, _) =>
            {
                //Closed 在菜单关闭流程中间同步触发：这里立即 Dispose 会让 WinForms 的
                //ModalMenuFilter 继续访问已销毁的句柄（ObjectDisposedException 直接崩进程），故延后一轮消息循环。
                if (owner.IsDisposed || !owner.IsHandleCreated) { menu.Dispose(); return; }
                owner.BeginInvoke((Action)(() => menu.Dispose()));
            };
            menu.Show(screen);
        }

        private static void CopyText(string text)
        {
            if (string.IsNullOrEmpty(text)) return;
            try { Clipboard.SetText(text); }
            catch { /* 剪贴板被占用：保持菜单关闭，不打断阅读 */ }
        }

        private static ToolStripMenuItem Item(string text, Action click, bool enabled = true)
        {
            var item = new ToolStripMenuItem(text)
            {
                AutoSize = true,
                Enabled = enabled,
                Padding = new Padding(12, 7, 22, 7)
            };
            item.Click += (_, _) => click();
            return item;
        }

        private static int Dip(Control c, int value) => (int)Math.Round(value * c.DeviceDpi / 96f);

        private static GraphicsPath RoundedRect(Rectangle rect, int radius)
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

        private sealed class MenuRenderer : ToolStripRenderer
        {
            private readonly Color back;
            private readonly Color fore;
            private readonly Color hover;
            private readonly Color border;
            private readonly int radius;

            public MenuRenderer(Color back, Color fore, Color hover, Color border, int radius)
            {
                this.back = back;
                this.fore = fore;
                this.hover = hover;
                this.border = border;
                this.radius = radius;
            }

            protected override void OnRenderToolStripBackground(ToolStripRenderEventArgs e)
                => e.Graphics.Clear(back);

            protected override void OnRenderToolStripBorder(ToolStripRenderEventArgs e)
            {
                using var pen = new Pen(border);
                e.Graphics.DrawRectangle(pen, 0, 0, e.ToolStrip.Width - 1, e.ToolStrip.Height - 1);
            }

            protected override void OnRenderMenuItemBackground(ToolStripItemRenderEventArgs e)
            {
                if (!e.Item.Selected || !e.Item.Enabled) return;
                var rect = new Rectangle(3, 1, e.Item.Width - 6, e.Item.Height - 2);
                e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
                using var path = RoundedRect(rect, radius);
                using var brush = new SolidBrush(hover);
                e.Graphics.FillPath(brush, path);
            }

            protected override void OnRenderItemText(ToolStripItemTextRenderEventArgs e)
            {
                e.TextColor = e.Item.Enabled ? fore : Color.Gray;
                base.OnRenderItemText(e);
            }
        }
    }
}
