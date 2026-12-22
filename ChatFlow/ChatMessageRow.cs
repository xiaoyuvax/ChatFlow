using System.Drawing.Drawing2D;
using FastColoredTextBoxNS;
using FastColoredTextBoxNS.Text;
#if NET8_0_OR_GREATER
using CDS.Markdown;
#endif

namespace ChatFlow
{
    /// <summary>
    /// 单条聊天消息行：复选框 + 只读 FCTB（高度=内容高度，无滚动条，滚轮转发给父 ChatFlowControl）。
    /// 用户消息靠右、宽度封顶行宽一半（文字在盒内左对齐），助手消息贴左占满整行：
    /// 角色靠左右位置区分，行内不再显示「用户 / AI」标注。
    /// </summary>
    public class ChatMessageRow : Panel
    {
        public const int MessageTopPad = 24;   // 每条消息的顶部留白（原「角色标注」行高，标注已取消）
        public const int TextRightSpace = 8;   // 文本右侧留白
        private const int RowVPad = 8;         // 行上下留白
        internal const int ThinkingHeaderH = 18; // 思考区折叠头高度（浮动顶替条也用它对齐）
        internal const int FoldGutterWidth = 16; // FCTB 左侧折叠 gutter（FCTB 的 + 标记固定像素，DPI 高了会很小，得留宽些）
        private const int FoldMarkerSize = 8;   // 折叠 + 标记边长（DIP）；FCTB 默认 8 物理像素，250% 下点不中
        private const int ActionSize = 24;      // 右下角操作按钮边长
        private const int ActionGap = 4;        // 两个按钮间距
        /// <summary>markdown 模式下代码段的等宽字体（正文字体同字号）。</summary>
        internal static readonly string CodeFontFamily = "Consolas";
        private readonly CheckBox chk;
        private readonly Label lblThinking;     // 思考区折叠/展开头（无思考区时隐藏）
        private readonly RowTextBox txt;         // 正文
        private readonly RowTextBox txtThinking; // 思考区（可折叠，展开时显示在正文上方）
#if NET8_0_OR_GREATER
        // markdown 正文按原文顺序切成块：散文→MarkdownTextBox，围栏代码→等宽 FCTB（按语言高亮），纵向排列
        private readonly List<MarkdownBlock> _blocks = new();
#endif
        private bool markdownMode;
        private readonly ChatActionButton btnUndo;
        private readonly ChatActionButton btnCopy;
        private readonly System.Windows.Forms.Timer actionHide = new() { Interval = 150 };
        private readonly ChatFlowControl owner;

        private bool _binding;
        private int _contentWidth;               // 正文可用宽度（Bind 传入的宽度，避免复用行时用到旧 Width）
        // 上一次真正渲染进 FCTB 的输入（文本实例|字体|宽度|渲染方式）。相同就跳过重设文本与重算换行：
        // 每轮 RebuildItems 都会给所有可见行重新 Bind，不跳过的话 1 万字一行要重算 ~30ms。
        // 文本用引用/长度比较，不拼进 key——拼 key 每次节拍都要复制整段正文。
        private string _bodyText;
        private string _bodyStyleKey;
        private string _thinkingKey;
        // 思考区增量重算门：流式期间小增量不整段重排（见 Bind 内注释）
        private long _thinkingRerenderedAt;
        private int _thinkingRenderedLength;
        /// <summary>思考区两次整段重排之间的最小增量（字符）。</summary>
        internal const int ThinkingRerenderDelta = 4000;
        // 正文流式增量：上次真正写进 FCTB 的显示文本，以及样式全量重算的门（间隔/增量）
        private string _bodyRendered;
        private long _bodyRestyleAt;
        private int _bodyRestyleLength;
        private const int BodyRestyleIntervalMs = 400;
        private const int BodyRestyleDelta = 2000;
        private bool bodyShown;                  // 正文有文字才占行：没字时只剩角色栏/思考区，不留空白文本框
        private bool thinkingVisible;            // 当前条目是否有思考区
        private bool thinkingHeaderShown;        // 是否显示折叠头（后续分片不显示）
        private bool thinkingBoxShown;           // 是否显示思考区文本（不用 Control.Visible：行在池里时父级不可见会误判）
        private bool canUndo;
        private bool canCopy;
        private bool actionsShown;
        /// <summary>本条正文里检出的表格（Bind 时算一次）：表格标签与点击回传的表格原文都基于它。</summary>
        private List<ChatMarkdown.ChatTable> _tables = [];
        /// <summary>_tables 对应的正文实例：同一文本重新 Bind（换主题/改宽度）不重扫全文。</summary>
        private string _tablesSource;
        // markdown 判定与分段缓存：UseMarkdown 每次要整段分行 + SplitSegments 再整段分行，流式每 250ms
        // 一次 Bind、文本没变也会重判；同一正文在同一次 Bind 里判定与渲染还会拆两遍。这里按文本实例缓存
        // 判定结果与分段，命中就直接复用（表格沿用 _tablesSource 缓存，不重复造）。
        // 主题色/调色板不入键：换主题已由 bodyStyleKey 强制 bodyChanged，渲染路径会重排。
        private string _mdSource;                 // 判定所用的正文实例（IndentPromptBlocks 之后的显示文本）
        private bool _mdStreaming;                // 判定时的流式标志
        private bool _mdReady;                    // 判定时的 MarkdownReady（滚动暂停会翻转 useMarkdown）
        private bool _mdFailed;                   // 失败说明等强制纯文本的标记
        private bool _mdUser;                     // 判定时的用户/助手身份（用户消息永不渲 markdown）
        private bool _mdEnabled;
        private bool _mdUseMarkdown;
#if NET8_0_OR_GREATER
        private List<(bool IsCode, string Content, string Lang)> _mdSegments;
#endif

        /// <summary>表格标签的边长（DIP）：gutter 很窄，标签要小于它并给竖线留位置。</summary>
        internal const int TableTagSize = 12;

        /// <summary>标签可用的横向宽度：gutter 左侧到竖线（竖线在 Width-7）之间。</summary>
        internal static int TableTagArea(int gutterWidth) => Math.Max(6, gutterWidth - 9);

        /// <summary>表格标签的提示文案（只在标签矩形上弹）。</summary>
        private const string TableTagTip = "点击用 LoopApp 渲染表格";

        /// <summary>@会话标题 → 会话 id：宿主注入（会话标题只有宿主知道），查不到返回 null。</summary>
        private string ResolveMention(string title) => owner?.SessionMention?.Invoke(title);

        /// <summary>@会话标题 的点击与 id 链接同一路：目标是会话 id，沿用 Session 种类的悬停与跳转。</summary>
        private void AttachMentions(RowTextBox box) => box.MarkdownMentionResolver = ResolveMention;

        /// <summary>会话 id 链接悬停时查不到标题的兜底提示。</summary>
        private const string SessionLinkFallbackTip = "点击打开会话";

        /// <summary>findings 编号链接悬停时查不到详情的兜底提示。</summary>
        private const string FindingLinkFallbackTip = "点击打开记忆账本";

        /// <summary>会话 id / findings 编号 / URL / 文件路径链接悬停：宿主按目标查详情并显示在浮层里（查不到只显示兜底文案）。</summary>
        private void ShowSessionLinkTip(Control source, ChatTextStyler.ChatLinkKind kind, string target, Point screen)
        {
            string text = kind switch
            {
                ChatTextStyler.ChatLinkKind.Session => owner.SessionTitle?.Invoke(target) ?? "",
                ChatTextStyler.ChatLinkKind.Finding => owner.FindingTip?.Invoke(target) ?? "",
                // 路径/URL 没有宿主详情：直接把识别出的目标显示出来（markdown 散文块不给链接加下划线，
                // 看不出可点击范围到哪，悬停即可确认边界）
                _ => target,
            };
            if (string.IsNullOrEmpty(text)) return;
            if (string.IsNullOrWhiteSpace(text))
                text = kind == ChatTextStyler.ChatLinkKind.Finding ? FindingLinkFallbackTip : SessionLinkFallbackTip;
            tableTip.Show(text, source, source.PointToClient(screen), 3000);
        }

        /// <summary>思考区展开状态切换（由折叠头点击触发）。</summary>
        public event Action<ChatFlowItem> ThinkingToggled;

        /// <summary>勾选状态变化（参数为勾选后的状态），由容器联动整回话。</summary>
        public event Action<ChatFlowItem, bool> SelectionToggled;

        /// <summary>点击可点击链接（URL / 图像文件路径）后触发；由容器转交宿主。</summary>
        public event Action<ChatFlowItem, ChatTextStyler.ChatLinkKind, string> LinkClicked;

        /// <summary>点击 markdown 表格首行左侧 gutter 的「表格」标签后触发；宿主据此生成 LoopApp 展示该表格。</summary>
        public event Action<ChatFlowItem, string> TableAppClicked;

        /// <summary>点击本轮 gutter 马形图标（真实任务评测，§6.3）后触发。</summary>
        public event Action<ChatFlowItem> EvalTagClicked;

        /// <summary>点击工具行左侧 gutter 图标后触发；宿主在浮动框里展示该行完整内容（屏幕坐标用于定位）。</summary>
        public event Action<ChatFlowItem, string, Point> ToolRowClicked;

        /// <summary>某条显示行对应的完整调用文本（没有就退回显示行本身）。</summary>
        private string DetailOfItem(string displayLine)
            => Item?.Turn?.ToolDetailOf(displayLine) ?? displayLine;

        /// <summary>行内子控件取到焦点（用户点进正文/思考区/代码块）：行本身不取焦点，只能冒泡给容器。</summary>
        internal event EventHandler ChildFocused;

        [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
        public ChatFlowItem Item { get; internal set; }

        private readonly ToolTip tableTip = new();   // 表格标签的 tooltip（只在标签矩形上弹）

        /// <summary>DIP → 物理像素（静态版：给不依赖实例的子控件算标签尺寸）。</summary>
        internal static int DipStatic(int value, int dpi) => (int)Math.Round(value * dpi / 96f);

        private int Dip(int value) => DipStatic(value, DeviceDpi);

        /// <summary>正文可用宽度（已扣右侧留白）。Bind 时用传入宽度，之后跟随行宽。</summary>
        private int ContentWidth => _contentWidth > 0
            ? _contentWidth
            : Math.Max(Dip(20), Width - Dip(TextRightSpace));

        /// <summary>用户消息正文盒的宽度上限 = 行宽 / 该值。</summary>
        private const int UserBodyWidthRatio = 2;

        private int _bodyWidth;                  // 正文盒宽度（用户消息封顶行宽一半）
        private int _bodyLeft;                   // 正文盒左边界（用户消息靠右时 > 0）
        // 用户消息最宽一行的像素宽度：Bind 时按正文字体量一次，之后行宽变化只重算上限，不再碰字体
        //（宿主换 ChatFont 会销毁旧 Font，留着引用再测量就会抛）。
        private int _naturalWidth;

        /// <summary>
        /// 正文盒几何：助手消息贴左占满可用宽度；用户消息靠右，宽度取「最宽一行 + 内边距」，
        /// 但不超过行宽一半 —— 文字在盒内仍左对齐，角色靠左右位置区分。
        /// </summary>
        /// <param name="font">正文字体；null = 行宽变化后的重算，沿用 Bind 时量好的最宽行宽。</param>
        private void UpdateBodyGeometry(ChatFlowItem item, Font font, int rowWidth)
        {
            bool isUser = item != null && item.IsUser;
            if (font != null) _naturalWidth = isUser ? NaturalWidth(item.Text, font) : 0;
            _bodyWidth = BodyBoxWidth(isUser, _naturalWidth, rowWidth, DeviceDpi / 96f);
            _bodyLeft = isUser ? Math.Max(0, Math.Max(Dip(20), rowWidth - Dip(TextRightSpace)) - _bodyWidth) : 0;
        }

        /// <summary>
        /// 正文盒宽度的唯一出口：行内排版（<see cref="UpdateBodyGeometry"/>）与容器估算行数
        /// （ChatFlowControl.EstimateItem）共用，两处不会各算一套、算出不同换行。
        /// </summary>
        /// <param name="naturalWidth">用户消息最宽一行的像素宽度（<see cref="NaturalWidth"/>），助手消息忽略。</param>
        /// <param name="scale">DeviceDpi / 96。</param>
        internal static int BodyBoxWidth(bool isUser, int naturalWidth, int rowWidth, float scale)
        {
            int Dip(int value) => (int)Math.Round(value * scale);
            int fullWidth = Math.Max(Dip(20), rowWidth - Dip(TextRightSpace));
            if (!isUser) return fullWidth;
            int cap = Math.Max(Dip(80), rowWidth / UserBodyWidthRatio);
            int wanted = Math.Max(0, naturalWidth) + Dip(FoldGutterWidth) + Dip(TextRightSpace);
            return Math.Max(Dip(80), Math.Min(fullWidth, Math.Min(cap, wanted)));
        }

        /// <summary>文本按单行排版时最宽一行的像素宽度（用户消息据此收紧正文盒，短消息不会撑到半屏）。</summary>
        internal static int NaturalWidth(string text, Font font)
        {
            if (string.IsNullOrEmpty(text) || font == null) return 0;
            int widest = 0;
            foreach (string line in text.Replace("\r\n", "\n").Split('\n'))
            {
                if (line.Length == 0) continue;
                Size size = TextRenderer.MeasureText(line, font, new Size(int.MaxValue, int.MaxValue),
                    TextFormatFlags.NoPadding | TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix);
                widest = Math.Max(widest, size.Width);
            }
            return widest;
        }

        private static ChatPalette P => ChatTheme.Current;   // null = 浅色（沿用原配色）

        /// <summary>协作提示的底色（淡黄）。设成了透明表示不铺。</summary>
        private static Color? NoticeFill()
            => P != null && P.NoticeBack != Color.Empty ? P.NoticeBack : Color.FromArgb(0xFF, 0xFF, 0xE0);

        /// <summary>整行铺淡黄底：只有协作提示那一行；答复轮（含思考区）一律默认样式。</summary>
        internal static Color? NoticeRowBackColor(ChatFlowItem item)
            => item?.Notice == true ? NoticeFill() : null;

        /// <summary>宿主消息底色上的文字颜色：深底用亮黄字，浅底用深棕字。</summary>
        internal static Color NoticeTextColor(Color back)
            => back.GetBrightness() < 0.5f
                ? Color.FromArgb(0xFF, 0xF1, 0xB8)
                : Color.FromArgb(0x61, 0x4A, 0x00);

        public ChatMessageRow(ChatFlowControl owner)
        {
            this.owner = owner;
            BackColor = Color.Transparent;

            chk = new CheckBox
            {
                AutoSize = false,
                Size = new Size(Dip(20), Dip(20)),
                Location = new Point(Dip(2), Dip(2)),
                TabStop = false,
            };
            chk.CheckedChanged += (s, e) =>
            {
                if (!_binding)
                    SelectionToggled?.Invoke(Item, chk.Checked);
            };

            txt = new RowTextBox
            {
                ReadOnly = true,
                ShowScrollBars = false,
                WordWrap = true,
                ShowLineNumbers = false,
                TextAreaBorder = TextAreaBorderType.None,
                Paddings = new Padding(Dip(2)),
                LeftPadding = Dip(FoldGutterWidth), // 左侧 gutter：代码块折叠 + 标记需此宽度才可见可点
                DefaultMarkerSize = Dip(FoldMarkerSize),
                UseCJK = CJKMode.Hanzi,
                TextRenderingHint = System.Drawing.Text.TextRenderingHint.AntiAliasGridFit, // 消锯齿（双缓冲面下 ClearType 不可用）
                AllowProportionalFont = true, // 聊天区用比例字体（只读；Tab/列选择不可用）
            };
            txt.MouseWheelForwarded += (delta, ctrl) => owner.ForwardWheel(delta, ctrl);
            AttachMentions(txt);
            txt.FoldingToggled += () => owner.RequestRelayout(this);
            txt.LinkClicked += (kind, target) => LinkClicked?.Invoke(Item, kind, target);
            // 点击回传被点的那一张表（不是整条正文）：一条正文里有多张表时，宿主的 ExtractFirstTable
            // 会把第二张表也渲染成第一张。提示只跟着标签矩形走（TableTagHovered/Left），
            // 不给整个正文控件挂 tooltip——那样鼠标落在任何普通文字上都会弹「渲染表格」的浮层。
            txt.TableTagClicked += table => TableAppClicked?.Invoke(Item, table ?? Item?.Text);
            txt.TableTagHovered += p => tableTip.Show(TableTagTip, txt, txt.PointToClient(p), 3000);
            txt.TableTagLeft += () => tableTip.Hide(txt);
            txt.ToolTagHovered += p => tableTip.Show(ToolTagIcon.Tip, txt, txt.PointToClient(p), 3000);
            txt.ToolTagLeft += () => tableTip.Hide(txt);
            txt.ToolTagClicked += (line, at) => ToolRowClicked?.Invoke(Item, DetailOfItem(line), at);
            txt.EvalTagClicked += () => EvalTagClicked?.Invoke(Item);
            txt.LinkHovered += (kind, target, at) => ShowSessionLinkTip(txt, kind, target, at);
            txt.LinkLeft += () => tableTip.Hide(txt);

            lblThinking = new Label
            {
                AutoSize = false,
                Size = new Size(Dip(200), Dip(18)),
                Location = new Point(Dip(MessageTopPad), Dip(MessageTopPad + 2)),
                TextAlign = ContentAlignment.MiddleLeft,
                ForeColor = Color.Gray,
                Font = new Font("Microsoft YaHei UI", 7.5F),
                Cursor = Cursors.Hand,
                Visible = false,
                Text = "▶ 思考与工具过程",
            };
            lblThinking.Click += (s, e) => ThinkingToggled?.Invoke(Item);

            txtThinking = new RowTextBox
            {
                ReadOnly = true,
                ShowScrollBars = false,
                WordWrap = true,
                ShowLineNumbers = false,
                TextAreaBorder = TextAreaBorderType.None,
                Paddings = new Padding(Dip(2)),
                LeftPadding = Dip(FoldGutterWidth),
                DefaultMarkerSize = Dip(FoldMarkerSize),
                UseCJK = CJKMode.Hanzi,
                BackColor = owner.BackColor,
                Visible = false,
                TextRenderingHint = System.Drawing.Text.TextRenderingHint.AntiAliasGridFit, // 消锯齿（双缓冲面下 ClearType 不可用）
                AllowProportionalFont = true, // 思考区同正文：比例字体
            };
            txtThinking.MouseWheelForwarded += (delta, ctrl) => owner.ForwardWheel(delta, ctrl);
            AttachMentions(txtThinking);
            txtThinking.FoldingToggled += () => owner.RequestRelayout(this);
            txtThinking.LinkClicked += (kind, target) => LinkClicked?.Invoke(Item, kind, target);
            txtThinking.ToolTagHovered += p => tableTip.Show(ToolTagIcon.Tip, txtThinking, txtThinking.PointToClient(p), 3000);
            txtThinking.ToolTagLeft += () => tableTip.Hide(txtThinking);
            txtThinking.ToolTagClicked += (line, at) => ToolRowClicked?.Invoke(Item, DetailOfItem(line), at);
            txtThinking.LinkHovered += (kind, target, at) => ShowSessionLinkTip(txtThinking, kind, target, at);
            txtThinking.LinkLeft += () => tableTip.Hide(txtThinking);

            txt.ContextMenuRequested += p => owner.ShowChatMenu(Item, p);
            txtThinking.ContextMenuRequested += p => owner.ShowChatMenu(Item, p);

            btnUndo = new ChatActionButton(ChatActionKind.Undo) { Visible = false, TabStop = false, Cursor = Cursors.Hand };
            btnCopy = new ChatActionButton(ChatActionKind.Copy) { Visible = false, TabStop = false, Cursor = Cursors.Hand };
            btnUndo.Click += (_, _) => { HideActions(); owner.RequestUndo(Item); };
            btnCopy.Click += (_, _) => { HideActions(); owner.RequestCopy(Item); };
            actionHide.Tick += (_, _) =>
            {
                actionHide.Stop();
                if (!PointerOnActions()) HideActions();
            };
            HookActions(this);
            HookActions(txt);
            HookActions(txtThinking);
            HookActions(lblThinking);
            foreach (var button in new[] { btnUndo, btnCopy })
            {
                button.MouseEnter += (_, _) => { actionHide.Stop(); ShowActions(); };
                button.MouseLeave += (_, _) => ScheduleHideActions();
            }

            Controls.Add(chk);
            Controls.Add(lblThinking);
            Controls.Add(txtThinking);
            Controls.Add(txt);
            Controls.Add(btnUndo);
            Controls.Add(btnCopy);
        }

        /// <summary>主题/样式整体换过：丢掉文本渲染缓存，下一次 Bind 必须重新上色（文本本身没变时会被跳过）。</summary>
        internal void InvalidateBindCache()
        {
            _bodyText = null;
            _bodyStyleKey = null;
            _thinkingKey = null;
        }

        /// <summary>绑定数据（池化复用时调用）。返回该行实际需要的高度（含角色栏与留白）。
        /// 测量基于本行 FCTB 真实渲染（句柄已创建，WordWrap 生效）。</summary>
        public int Bind(ChatFlowItem item, Font font, int reservedWidth)
        {
            _binding = true;
            // 池化行换绑到另一条：思考区缓存必须作废，否则展开时可能沿用上一条的思维
            // （新文本比旧文本短不足 ThinkingRerenderDelta 时不会重排，旧内容原地可见）
            if (!ReferenceEquals(Item, item))
            {
                _thinkingKey = null;
                _thinkingRerenderedAt = 0;
            }
            _contentWidth = Math.Max(Dip(20), reservedWidth - Dip(TextRightSpace));
            UpdateBodyGeometry(item, font, reservedWidth);
            // 行表面与勾选框底色：主题切换只重绑（OnAppThemeChanged → Bind），不会重建控件，
            // 池化行上一次主题残留的底色（ChatTheme 对快照后新建的行无从还原）必须在这里重贴
            BackColor = Color.Transparent;
            chk.BackColor = owner.BackColor;
            txt.BackColor = owner.BackColor;
            txtThinking.BackColor = owner.BackColor;
            canUndo = owner.CanUndo && item.IsPairEnd;
            canCopy = owner.CanCopy && item.IsPairEnd;
            HideActions();
            btnUndo.BackColor = owner.BackColor;
            btnCopy.BackColor = owner.BackColor;
            Item = item;
            ContextMenuStrip = owner.ContextMenuStrip;
            chk.ContextMenuStrip = owner.ContextMenuStrip;
            txt.ContextMenuStrip = owner.ContextMenuStrip;
            // 失败说明（宿主拼的「执行失败：…」）不是模型正文：整段用弱化字色区分，前缀由样式染深红
            bool failed = !item.IsUser && ChatTextStyler.IsFailure(item.Text);
            // 整段用强调色的正文：失败说明、护栏收尾、流式状态行（首句染色由样式另行处理）
            bool accentBody = failed
                              || (!item.IsUser && ChatTextStyler.IsGuardStop(item.Text))
                              || item.IsStatusLine;
            // 提示词块整段缩进后再上样式（缩进只作用于显示文本，模型原文不动）
            string body = ChatTextStyler.IndentPromptBlocks(item.Text);
            // markdown 判定缓存：同一正文（含流式文本未变、主题重绑、滚动暂停恢复）不重跑
            // IsMarkdown/SplitSegments 的整段分行；文本实例变了才重新判定并拆一次段。
            // 失败说明不是模型正文：不走 markdown，按纯文本弱化显示（前缀另行染深红）。
            bool mdCacheHit = ReferenceEquals(_mdSource, body)
                              && _mdStreaming == item.Turn.Streaming
                              && _mdReady == owner.MarkdownReady
                              && _mdFailed == failed
                              && _mdUser == item.IsUser
                              && _mdEnabled == ChatMarkdown.Enabled;
            bool useMarkdown = false;
            if (!mdCacheHit)
            {
                _mdSource = body;
                _mdStreaming = item.Turn.Streaming;
                _mdReady = owner.MarkdownReady;
                _mdFailed = failed;
                _mdUser = item.IsUser;
                _mdEnabled = ChatMarkdown.Enabled;
#if NET8_0_OR_GREATER
                // 用户自己输入的内容永远按原文显示（markdown 字符原样保留），只有助手正文才渲染 markdown
                useMarkdown = _mdUseMarkdown = !failed && !item.IsUser && owner.MarkdownReady
                              && ChatMarkdown.UseMarkdown(item.Text, item.Turn.Streaming, out _mdSegments);
#else
                useMarkdown = _mdUseMarkdown = false;
#endif
            }
            else
            {
                useMarkdown = _mdUseMarkdown;
            }
            // 流式与收尾用不同的 key：长回复退回纯文本时，两段文本相同，只有收尾那一次才会
            // 补表格填充与隐藏标记（流式中源码还在变，不能改）
            // 调色板也进 key：主题切换时不在视口内、没被重绑的行，上屏时要按新配色重排——
            // RichTextBox 的字色/底色是渲染时烘进 RTF 的，不重排就留着上一个主题的底色（深色下一条白带）
            string bodyStyleKey = (P?.GetHashCode() ?? 0) + "|" + (useMarkdown ? "md|" : "txt|")
                                  + (item.Turn.Streaming ? "s|" : "d|")
                                  + font + "|" + _bodyWidth + "|" + _bodyLeft;
            bool bodyTextSame = ReferenceEquals(_bodyText, body)
                                || (_bodyText != null && body.Length == _bodyText.Length
                                    && string.Equals(_bodyText, body, StringComparison.Ordinal));
            bool bodyChanged = !bodyTextSame || bodyStyleKey != _bodyStyleKey;
            // 表格标签：正文里检出表格就在它表头行的左侧边条挂一个小标签（点击用 LoopApp 渲染这张表）。
            // 流式中不挂（正文还在变，表格可能半截）；markdown 与纯文本两条路径都挂——长回复退回 FCTB 时
            // 表格同样按表格排版（ApplyMarkdownBody 会对齐），标签与所见一致。
            bool tablesChanged = !ReferenceEquals(_tablesSource, item.Text);
            if (tablesChanged)
            {
                _tablesSource = item.Text;
                _tables = item.Turn.Streaming ? [] : ChatMarkdown.FindTables(item.Text);
            }
            if (useMarkdown)
            {
#if NET8_0_OR_GREATER
                if (bodyChanged) BindMarkdownSegments(item.Text, font, _bodyWidth, _mdSegments, accentBody, item.ForceCodeCollapsed);
#endif
            }
            else
            {
                if (bodyChanged)
                {
                    // 流式只追加时走增量：全量 Text 赋值 + 全文重新着色是 O(全文) × 十余次正则，
                    // 长回复每次节拍要 1 秒（见 chatflow-slow.log）。样式按间隔/增量阈值补算，
                    // 期间新追加的部分暂用默认色，下一次补算修正。
                    bool appended = item.Turn.Streaming && _bodyRendered != null
                                    && body.Length > _bodyRendered.Length
                                    && body.StartsWith(_bodyRendered, StringComparison.Ordinal);
                    var folds = ChatTextStyler.CaptureFolds(txt);
                    if (!SameFont(txt.Font, font)) txt.SetFontPreserveZoom(font);
                    if (appended)
                    {
                        txt.AppendText(body.Substring(_bodyRendered.Length));
                    }
                    else
                    {
                        txt.SetTextCaretEnd(body);
                    }
                    long now = Environment.TickCount64;
                    if (!appended
                        || now - _bodyRestyleAt >= BodyRestyleIntervalMs
                        || body.Length - _bodyRestyleLength >= BodyRestyleDelta)
                    {
                        ChatTextStyler.ApplyBody(txt, body, item.Turn.Streaming, folds, markdownStyling: !item.IsUser);
                        _bodyRestyleAt = now;
                        _bodyRestyleLength = body.Length;
                    }
                    // 光标放到最后（补算里的折叠恢复可能动过选区）
                    if (appended) txt.PlaceCaretEnd();
                    _bodyRendered = body;
                }
                if (tablesChanged) txt.SetTableTags(_tables.Select(t => (t.StartLine, t.Text)).ToList());
                txt.SetEvalTag(item.Turn?.EvalEligible == true);
                // 工具行 gutter 图标：按当前显示文本逐行识别（流式也在变，每次 bodyChanged 都重算）。
                if (bodyChanged)
                {
                    var toolLines = new List<int>();
                    string[] renderedLines = body.Replace("\r\n", "\n").Split('\n');
                    for (int i = 0; i < renderedLines.Length; i++)
                        if (ChatTextStyler.IsToolLineText(renderedLines[i])) toolLines.Add(i);
                    txt.SetToolTagLines(toolLines);
                }
            }
            _bodyText = body;
            _bodyStyleKey = bodyStyleKey;
            // 必须排在渲染之后：markdown 块是这一步才建出来的，先 ShowMarkdown 只会遍历到空列表
            ShowMarkdown(useMarkdown);
            // 每次绑到 markdown 都补一次重测：池化行复用时上一行的排版状态不算数，
            // 而 SetMarkdown 的换行往往晚于本次测量，行高停在偏小值就会把末尾正文裁掉。
            if (useMarkdown) owner.RequestRelayoutDeferred(this);
            bodyShown = !string.IsNullOrEmpty(item.Text) || item.ReserveBody;
            chk.Checked = item.Turn.Selected;
            // 勾选按整轮生效、由第一片代表：续片不单独出勾选框，免得只取消其中一段
            chk.Visible = _showSelection && !item.IsContinuation && !item.Notice;
            txt.BackColor = owner.BackColor;
            // FCTB 的左侧 gutter（LeftIndent 区）有自己的底色 IndentBackColor，默认 WhiteSmoke：
            // 不跟着聊天底色走就会在同一条正文左边留一条灰带，与散文块（GutterTagPanel 铺聊天底色）拼在一起
            // 变成「有的白有的灰」。统一成聊天底色，只留竖线。
            txt.IndentBackColor = owner.BackColor;
            txt.ForeColor = accentBody ? ChatTextStyler.NoticeFore
                : P != null ? P.ChatFore : Color.FromArgb(0x1B, 0x26, 0x33);
            txtThinking.ForeColor = P != null ? P.ChatThinkingFore : Color.FromArgb(0x5F, 0x6E, 0x7E);
            // 思考区底色与聊天背景一致，避免 FCTB 出现色块（gutter 同色，见上）。
            txtThinking.BackColor = owner.BackColor;
            txtThinking.IndentBackColor = owner.BackColor;
            lblThinking.BackColor = owner.BackColor;

            // 思考区：有内容才显示折叠头；执行中的「思考中…」由末尾的动画行统一提示。
            // 长思维链拆片后的后续分片没有折叠头，展开态下直接铺开。
            bool thinkingBoxWasShown = thinkingBoxShown;
            // 思考区全文一次取好：ThinkingText 每次访问都会重新拼接工具轨迹与推理全文，
            // 同一 Bind 里用局部变量，别再取第二遍。
            string thinkingText = item.ThinkingText;
            thinkingVisible = thinkingText != null;
            thinkingHeaderShown = thinkingVisible && !item.IsThinkingContinuation;
            thinkingBoxShown = thinkingVisible && (item.ThinkingExpanded || item.IsThinkingContinuation);
            lblThinking.Visible = thinkingHeaderShown;
            string thinkingHeader = item.ThinkingHeaderText;
            lblThinking.Text = item.ThinkingExpanded
                ? "▼ " + thinkingHeader + "（点击折叠）"
                : "▶ " + thinkingHeader + "（点击展开）";
            lblThinking.ForeColor = P != null ? P.ForeDim : Color.Gray;
            // 协作提示那一行整行铺淡黄底（含折叠头与展开后的全文），别在里面留一块白底；
            // 答复轮（含它的思考区）一律默认样式：宿主消息之后的思考不是「提示」本身。
            if (NoticeRowBackColor(item) is { } back)
            {
                Color fore = NoticeTextColor(back);
                lblThinking.ForeColor = fore;
                lblThinking.BackColor = back;
                txtThinking.ForeColor = fore;
                txtThinking.BackColor = back;
                txtThinking.IndentBackColor = back;
            }
            string thinkingKey = (P?.GetHashCode() ?? 0) + "|" + (thinkingBoxShown ? "1|" : "0|") + font + "|" + _contentWidth + "|" + (thinkingText ?? "");
            bool thinkingChanged = thinkingKey != _thinkingKey;
            // 流式期间思维链每 250ms 增量一次：整段 ApplyThinking + NeedRecalc(full) 是 O(全文) 的正则+FCTB 重排，
            // 长思维链（数万字）叠加节拍器会让 UI 线程长时间停摆。增量超过阈值才整段重算，小增量沿用上次排版。
            // 刚展开（上一次没显示）时必须重算：否则折叠期间的小增量会把旧文本当作全文铺出来。
            bool bigEnough = thinkingChanged
                && (_thinkingRerenderedAt <= 0 || !thinkingBoxWasShown
                    || Math.Abs((thinkingText ?? "").Length - _thinkingRenderedLength) >= ThinkingRerenderDelta);
            if (thinkingBoxShown && thinkingText != null && bigEnough)
            {
                // 改文本会重建所有行（折叠标记与可见状态一起丢），先记下用户手动折/展开的块，重渲染后还原
                var folds = ChatTextStyler.CaptureFolds(txtThinking);
                var thinkingFontNow = GetThinkingFont(font);
                if (!SameFont(txtThinking.Font, thinkingFontNow)) txtThinking.SetFontPreserveZoom(thinkingFontNow);
                txtThinking.SetTextCaretEnd(thinkingText);
                ChatTextStyler.ApplyThinking(txtThinking, thinkingText, folds, item.ForceCodeCollapsed);
                txtThinking.ContextMenuStrip = owner.ContextMenuStrip;
                _thinkingRerenderedAt = Environment.TickCount64;
                _thinkingRenderedLength = thinkingText.Length;
                var thinkingToolLines = new List<int>();
                string[] thinkingLines = thinkingText.Replace("\r\n", "\n").Split('\n');
                for (int i = 0; i < thinkingLines.Length; i++)
                    if (ChatTextStyler.IsToolLineText(thinkingLines[i])) thinkingToolLines.Add(i);
                txtThinking.SetToolTagLines(thinkingToolLines);
            }
            if (thinkingBoxShown) _thinkingKey = thinkingKey;
            else if (txtThinking.HasToolTags) txtThinking.SetToolTagLines(null);
            txtThinking.Visible = thinkingBoxShown;
            _binding = false;

            // 真实测量：本行在最终宽度下换行后的内容高度（文本没变就沿用上次排版，别重算）
            if (!markdownMode)
            {
                txt.Width = _bodyWidth;
                if (bodyChanged)
                {
                    _ = txt.Handle; // 强制创建句柄：FCTB 的 RecalcWordWrap 仅在 Created 时执行，否则换行被推迟
                    txt.NeedRecalc(true, true);
                }
            }
            if (thinkingBoxShown)
            {
                txtThinking.Width = _contentWidth;
                if (bigEnough)
                {
                    _ = txtThinking.Handle;
                    txtThinking.NeedRecalc(true, true);
                }
            }
            LayoutContent(); // 主动布局：复用行尺寸未变时 OnSizeChanged 不触发，靠这里刷新子控件位置
            return MeasureRow();
        }

        /// <summary>正文内容高度；没有文字时为 0（不渲染空白文本框）。</summary>
        private int BodyContentHeight()
            => !bodyShown ? 0
                : markdownMode
                    ? MarkdownContentHeight()
                    : txt.TextHeight + txt.Paddings.Vertical + Dip(4);

        /// <summary>本行是否带消息顶部留白：只有一轮的第一条（用户消息、助手首段）与上一轮分开；
        /// 同一轮正文之后的思维段、超长拆片紧接前一条，再给整块留白就是正文之间夹一条空行；
        /// 协作提示整轮（含答复轮）都不留白：提示行整行铺底色，答复轮紧接提示行。</summary>
        internal static bool HasTopPad(ChatFlowItem item)
            => item != null && !item.IsContinuation && item.Turn?.Notice != true && item.Phase <= 0;

        /// <summary>本行所需高度（含角色栏与留白）；布局测量唯一出口。</summary>
        private int MeasureRow()
        {
            int contentH = BodyContentHeight();
            if (thinkingHeaderShown)
            {
                contentH += Dip(ThinkingHeaderH); // 折叠头始终占高（折叠时也显示）
                if (thinkingBoxShown)
                    contentH += ThinkingBoxHeight();
            }
            else if (thinkingBoxShown)
            {
                // 后续分片没有折叠头，只有思考区
                contentH += ThinkingBoxHeight();
            }
            int topPad = HasTopPad(Item) ? Dip(MessageTopPad) : 0;
            return contentH + topPad + Dip(2) + Dip(RowVPad);
        }

        /// <summary>整行高度的安全上限（设备像素）：Win32 把子窗口位置钳在 ±32767，行再高就摆不到位、底部内容永远滚不到。</summary>
        private const int MaxRowHeightPx = 30_000;

        private int ThinkingNeedHeight()
            => txtThinking.TextHeight + txtThinking.Paddings.Vertical + Dip(4);

        /// <summary>展开后的思考区高度：先按内容原样撑开，只有「思考区 + 正文」会超过整行安全上限时才封顶并在盒内滚动。
        /// 不能按视口高度封顶——那样普通长度的思维链也会白白出现内部滚动条。</summary>
        private int ThinkingBoxHeight()
        {
            int body = BodyContentHeight();
            int room = Math.Max(Dip(120), MaxRowHeightPx - body - Dip(ThinkingHeaderH) - Dip(RowVPad) - Dip(MessageTopPad));
            return Math.Min(ThinkingNeedHeight(), room);
        }

#if NET8_0_OR_GREATER
        /// <summary>markdown 模式绑定：散文与围栏代码段按原文顺序各成一块，散文交给 MarkdownTextBox，
        /// 代码交给等宽 FCTB（按语言高亮）。块按索引池化复用，块类型变了才重建。
        /// <paramref name="segments"/> 由 Bind 里的判定缓存给出：判定与渲染共用一次 SplitSegments。</summary>
        private void BindMarkdownSegments(string text, Font font, int bodyWidth, List<(bool IsCode, string Content, string Lang)> segments,
            bool accentBody = false, bool collapseCode = false)
        {
            while (_blocks.Count > segments.Count) RemoveBlockAt(_blocks.Count - 1);
            for (int i = 0; i < segments.Count; i++)
            {
                bool isCode = segments[i].IsCode;
                if (i < _blocks.Count && _blocks[i].IsCode != isCode) RemoveBlockAt(i);
                if (i >= _blocks.Count) _blocks.Insert(i, isCode ? CreateCodeBlock() : CreateProseBlock());
            }

            for (int i = 0; i < segments.Count; i++)
            {
                var (isCode, content, lang) = segments[i];
                var block = _blocks[i];
                if (isCode)
                {
                    var box = block.Code;
                    box.BackColor = owner.BackColor;
                    box.IndentBackColor = owner.BackColor;   // gutter 与正文同色，只留竖线
                    string fontSpec = CodeFontFamily + "|" + font.Size + "|" + (int)font.Style;
                    if (block.CodeFontSpec != fontSpec)
                    {
                        block.CodeFontSpec = fontSpec;
                        box.Font = new Font(CodeFontFamily, font.Size, font.Style);
                    }
                    box.Width = Math.Max(Dip(20), bodyWidth);
                    _ = box.Handle; // 强制创建句柄：RecalcWordWrap 仅在 Created 时执行
                    var language = FastColoredTextBoxNS.Text.LanguageDetector.StringToLanguage(lang ?? "");
                    if (box.Language != language) box.Language = language; // setter 内部重建样式并整段重算
                    // 内容没变就不重设文本与换行：流式节拍下 markdown 块每 250ms 走一遍这里
                    if (!string.Equals(block.CodeContent, content, StringComparison.Ordinal))
                    {
                        block.CodeContent = content;
                        box.Text = content;
                        box.NeedRecalc(true, true);
                        // 冷加载历史：markdown 正文里的代码块也默认收起（正文块走 markdown 渲染，不经 ApplyBody 的折叠路径）
                        if (collapseCode
                            && content.Split('\n').Length > ChatTextStyler.MinCodeBlockContentLinesToCollapse)
                            ChatTextStyler.TryCollapse(box, 0);
                    }
                }
                else
                {
                    var prose = block.Prose;
                    prose.BackColor = owner.BackColor;
                    Color fore = accentBody ? ChatTextStyler.NoticeFore
                        : P != null ? P.ChatFore : Color.FromArgb(0x1B, 0x26, 0x33);
                    if (prose.ForeColor != fore) prose.ForeColor = fore;
                    string fontSpec = font.FontFamily.Name + "|" + font.Size + "|" + (int)font.Style;
                    if (block.ProseFontSpec != fontSpec)
                    {
                        block.ProseFontSpec = fontSpec;
                        prose.Font = new Font(font, font.Style);
                    }
                    prose.Width = Math.Max(Dip(20), bodyWidth - Dip(FoldGutterWidth));
                    _ = prose.Handle;
                    // 主题换了必须按新配色重排：RichTextBox 的逐字符字色/底色是渲染时烘进 RTF 的，
                    // 只改 ForeColor/BackColor 盖不住已烘进去的颜色（深色主题下会留一片浅色底）
                    int themeStamp = P?.GetHashCode() ?? 0;
                    if (block.ThemeStamp != themeStamp)
                    {
                        block.ThemeStamp = themeStamp;
                        block.ProseSource = null;
                    }
                    if (!string.Equals(block.ProseSource, content, StringComparison.Ordinal))
                    {
                        block.ProseSource = content;
                        prose.SetMarkdown(content);
                        ChatMarkdown.RecolorCodeChip(prose, owner.BackColor);
                    }
                    // 宿主声明的首句（预算/上限、空正文/拦截、停止/中断、压缩进度）：强调色加粗
                    if (i == 0) ChatTextStyler.ApplyNoticeHead(prose, text);
                }
            }
        }

        private MarkdownBlock CreateCodeBlock()
        {
            var box = new RowTextBox
            {
                ReadOnly = true,
                ShowScrollBars = false,
                WordWrap = true,
                ShowLineNumbers = false,
                TextAreaBorder = TextAreaBorderType.None,
                Paddings = new Padding(Dip(2)),
                LeftPadding = Dip(FoldGutterWidth),
                DefaultMarkerSize = Dip(FoldMarkerSize),
                UseCJK = CJKMode.Hanzi,
                TextRenderingHint = System.Drawing.Text.TextRenderingHint.AntiAliasGridFit,
                Visible = false,
                TabStop = false,
            };
            box.IndentBackColor = owner.BackColor;   // gutter 铺聊天底色（默认 WhiteSmoke 会在正文左侧留灰带）
            // 折叠/展开后必须重测本行高度：否则行高停在旧值，展开的内容被矮行裁住（看起来点不开）
            box.FoldingToggled += () => owner.RequestRelayout(this);
            box.MouseWheelForwarded += (delta, ctrl) => owner.ForwardWheel(delta, ctrl);
            HookActions(box);
            Controls.Add(box);
            return new MarkdownBlock { Code = box };
        }

        private MarkdownBlock CreateProseBlock()
        {
            var prose = new MarkdownRowTextBox
            {
                Visible = false,
                TabStop = false,
                BackColor = owner.BackColor,
            };
            prose.MouseWheelForwarded += (delta, ctrl) => owner.ForwardWheel(delta, ctrl);
            prose.SessionMention = ResolveMention;
            // 渲染完内容尺寸还会变（换行/图片），届时补一次重测：行高与滚动范围跟着走
            prose.ContentsResized += (_, _) => owner.RequestRelayoutDeferred(this);
            // markdown 散文块是独立控件，行级 LinkClicked 不会自己传上来（FCTB 分支靠 txt 的订阅）
            prose.LinkClicked += (kind, target) => LinkClicked?.Invoke(Item, kind, target);
            prose.LinkHovered += (kind, target, at) => ShowSessionLinkTip(prose, kind, target, at);
            prose.LinkLeft += () => tableTip.Hide(prose);
            prose.MouseUp += (_, e) =>
            {
                if (e.Button == MouseButtons.Right)
                    owner.ShowChatMenu(Item, prose.PointToScreen(e.Location));
            };
            HookActions(prose);

            //竖线：与 FCTB 的 LeftIndentLine 同位（LeftIndent-7，96DPI 像素）、同色（Silver）
            // 表格标签就画在这条边条里（gutter 常被用来放行号，标签占同一位置，不在文本区浮动）
            var wrap = new GutterTagPanel { BackColor = owner.BackColor };
            wrap.MouseUp += (_, e) =>
            {
                if (e.Button == MouseButtons.Right)
                    owner.ShowChatMenu(Item, wrap.PointToScreen(e.Location));
            };
            wrap.TagClicked += table => TableAppClicked?.Invoke(Item, table);

            Controls.Add(wrap);
            Controls.Add(prose);
            return new MarkdownBlock { Prose = prose, Wrap = wrap };
        }

#if NET8_0_OR_GREATER
        /// <summary>重算所有 markdown 散文块的表格标签（markdown 重排完成后由宿主调用；坐标系必须用当前排版）。</summary>
        internal void RefreshTableTags()
        {
            foreach (var block in _blocks)
                if (!block.IsCode && block.Wrap != null)
                    UpdateProseTableTags(block);
        }

        /// <summary>
        /// 散文块里的表格标签：块内每张表在渲染后的文本里找到它的表头行，把标签矩形算进左侧边条。
        /// 定位用表头第一格的可读文字（渲染后标记已被去掉），找不到就不挂——宁可不挂，也不挂到不是表格的地方。
        /// </summary>
        private void UpdateProseTableTags(MarkdownBlock block)
        {
            var panel = block.Wrap;
            if (panel == null) return;
            var tables = string.IsNullOrEmpty(block.ProseSource)
                ? []
                : ChatMarkdown.FindTables(block.ProseSource);
            if (tables.Count == 0)
            {
                panel.SetTags(null);
                return;
            }

            var prose = block.Prose;
            int area = TableTagArea(panel.Width);
            int size = Math.Min(Dip(TableTagSize), area);
            if (size < 6)
            {
                panel.SetTags(null);
                return;
            }

            var tags = new List<(Rectangle, string)>();
            int searchFrom = 0;
            foreach (var table in tables)
            {
                string anchor = ChatMarkdown.FirstCellText(table.Text);
                if (string.IsNullOrEmpty(anchor)) continue;
                var cells = ChatMarkdown.HeaderCells(table.Text);
                int line = FindRenderedTable(prose, anchor, cells, searchFrom);
                if (line < 0) continue;
                searchFrom = line + 1;
                // 不能用 GetFirstCharIndexFromLine：MarkdownTextBox 的 Lines 是逻辑行，而 RichTextBox 的
                // GetFirstCharIndexFromLine 按视觉折行计数，表头前有折行时会拿到完全不同的字符位置
                // （实测折行后返回 44，真实表头在 202），标签就贴到折行处而不是表头。按文本里的换行
                // 直接数出逻辑行的起始字符位置，再交给 GetPositionFromCharIndex 取 Y。
                int charIndex = LogicalLineStart(prose.Text, line);
                if (charIndex < 0) continue;
                int top = prose.GetPositionFromCharIndex(charIndex).Y;
                int height = Math.Min(size, Math.Max(6, prose.Font.Height));
                tags.Add((new Rectangle(Math.Max(1, (area - size) / 2), top + Math.Max(0, (height - size) / 2), size, size),
                    table.Text));
            }
            panel.SetTags(tags);
        }

        /// <summary>
        /// 逻辑行起始字符位置：从文本里的换行符直接数，返回第 <paramref name="line"/> 行第一个字符的索引。
        /// MarkdownTextBox 的 Lines 是逻辑行（\n 切分），而 RichTextBox.GetFirstCharIndexFromLine 按
        /// 视觉折行计数，两者在正文折行时不一致（表格标签错位的根因）。行号越界返回 -1。
        /// </summary>
        private static int LogicalLineStart(string text, int line)
        {
            if (text == null || line < 0) return -1;
            if (line == 0) return 0;
            int seen = 0;
            for (int i = 0; i < text.Length; i++)
            {
                if (text[i] != '\n') continue;
                if (++seen == line) return i + 1;
            }
            return -1;
        }

        /// <summary>
        /// 在渲染后的散文里认出某张表的表头行：从 <paramref name="startLine"/> 起找一行同时含该表表头各格文字的行，
        /// 且它的下一行是渲染后的分隔线（只剩空格与短横）。找不到返回 -1。
        /// 只按「第一格文字」找会把正文里恰好提到同一个词的地方当成表头（表格标签挂到不是表格的地方），
        /// 这里用「整行表头各格 + 下一行分隔线」两道判据，宁可少挂也不挂错。
        /// </summary>
        private static int FindRenderedTable(MarkdownRowTextBox prose, string anchor, List<string> cells, int startLine)
        {
            if (cells == null || cells.Count == 0) cells = [anchor];
            int count = prose.Lines.Length;
            for (int i = Math.Max(0, startLine); i < count; i++)
            {
                string line = prose.Lines[i];
                if (!line.Contains(anchor, StringComparison.Ordinal)) continue;
                bool all = true;
                foreach (string cell in cells)
                    if (!line.Contains(cell, StringComparison.Ordinal)) { all = false; break; }
                if (!all) continue;
                if (i + 1 < count && IsRenderedSeparator(prose.Lines[i + 1])) return i;
            }
            return -1;
        }

        /// <summary>渲染后的表格分隔线行：只剩空格、短横与竖线（原样保留时），或只剩空格与短横（对齐填充后）。</summary>
        private static bool IsRenderedSeparator(string line)
        {
            if (string.IsNullOrWhiteSpace(line)) return false;
            bool dash = false;
            foreach (char c in line)
            {
                if (c == '-') { dash = true; continue; }
                if (c == ' ' || c == '\t' || c == '|' || c == ':') continue;
                return false;
            }
            return dash;
        }
#endif

        private void RemoveBlockAt(int index)
        {
            var block = _blocks[index];
            _blocks.RemoveAt(index);
            Controls.Remove(block.Box);
            block.Box.Dispose();
            if (block.Wrap == null) return;
            Controls.Remove(block.Wrap);
            block.Wrap.Dispose();
        }
#endif

        private int MarkdownContentHeight()
        {
#if NET8_0_OR_GREATER
            int height = Dip(4);
            foreach (var block in _blocks)
            {
                if (!block.Box.Visible) continue;
                height += BlockHeight(block) + Dip(4);
            }
            return height;
#else
            return 0;
#endif
        }

#if NET8_0_OR_GREATER
        /// <summary>markdown 块的内容高度（含块内底部留白）。测量（MarkdownContentHeight）与布局（LayoutContent）
        /// 必须共用这一个出口：两处各算一遍时，布局按「块高 + 块间 4」堆叠、测量只加一次 4，
        /// 行高就短 4×(块数-1)，散文/代码交替的多块正文末尾会被裁掉一两行。</summary>
        private int BlockHeight(MarkdownBlock block)
            => Math.Max(Dip(10), block.IsCode
                ? block.Code.TextHeight + block.Code.Paddings.Vertical + Dip(4)
                : ProseHeight(block.Prose) + Dip(4));

        /// <summary>散文块的完整内容高度。CDS 的 GetPreferredContentHeight 按「最后一个字符的位置」量高，
        /// 而字符位置带控件当前滚动偏移：点进正文拿到焦点后它会先把选区挪到末尾，RichEdit 随之滚到底，
        /// 再量就少算一截，行高跟着收缩把正文裁成一行。这里补回滚动偏移并还原选区（视图跟着回到点击处）。</summary>
        private static int ProseHeight(MarkdownRowTextBox prose)
        {
            if (prose.TextLength == 0) return 0;
            int top = prose.GetPositionFromCharIndex(0).Y;
            int start = prose.SelectionStart, length = prose.SelectionLength;
            int height = prose.GetPreferredContentHeight();
            if (start != prose.SelectionStart || length != prose.SelectionLength)
            {
                prose.SelectionStart = start;
                prose.SelectionLength = length;
            }
            return top < 0 ? height - top : height;
        }
#endif

        private void ShowMarkdown(bool show)
        {
            markdownMode = show;
            txt.Visible = !show;
#if NET8_0_OR_GREATER
            foreach (var block in _blocks)
            {
                block.Box.Visible = show;
                if (block.Wrap != null) block.Wrap.Visible = show;
            }
#endif
        }

        public void ApplyFont(Font font)
        {
            if (!SameFont(txt.Font, font)) txt.SetFontPreserveZoom(font);
            if (txtThinking.Visible)
            {
                var thinking = GetThinkingFont(font);
                if (!SameFont(txtThinking.Font, thinking)) txtThinking.SetFontPreserveZoom(thinking);
            }
#if NET8_0_OR_GREATER
            foreach (var block in _blocks)
                if (block.IsCode)
                    block.Code.SetFontPreserveZoom(new Font(CodeFontFamily, font.Size, font.Style));
#endif
        }

        private Font thinkingFont;
        private string thinkingFontKey;

        /// <summary>思考区专用字体：比正文小一号、斜体，与正式答复明确区分。
        /// 按字体键缓存：Bind 每个节拍都会取，new Font 每次都是一个要等 GC 的 GDI 句柄。</summary>
        private Font GetThinkingFont(Font body)
        {
            string key = body.Name + "|" + body.Size.ToString("0.##") + "|" + body.Style;
            if (thinkingFont != null && thinkingFontKey == key) return thinkingFont;
            thinkingFont?.Dispose();
            thinkingFont = new Font(body.FontFamily, Math.Max(6f, body.Size - 1f), FontStyle.Italic);
            thinkingFontKey = key;
            return thinkingFont;
        }

        /// <summary>两个字体是否同款（族/字号/样式/单位/字符集）：同款就不必再给 FCTB 克隆一份。</summary>
        private static bool SameFont(Font a, Font b)
            => ReferenceEquals(a, b)
               || (a != null && b != null && a.Name == b.Name && a.Size == b.Size
                   && a.Style == b.Style && a.Unit == b.Unit && a.GdiCharSet == b.GdiCharSet);

        /// <summary>流式更新文本（不重置复选框/角色）。光标置末尾，无选区。</summary>
        public void UpdateText(string fullText)
        {
            _binding = true;
            ShowMarkdown(false);
            string body = ChatTextStyler.IndentPromptBlocks(fullText);
            var folds = ChatTextStyler.CaptureFolds(txt);
            txt.SetTextCaretEnd(body);
            ChatTextStyler.ApplyBody(txt, body, Item.Turn.Streaming, folds, markdownStyling: Item?.IsUser != true);
            // 绕过 Bind 直接改了文本：让下次 Bind 按全量重绑，别把这次的内容当成增量起点
            _bodyRendered = body;
            _bodyText = body;
            _bodyStyleKey = null;
            _mdSource = null;   // 正文已变：markdown 判定缓存作废，下次 Bind 重新判定
            _binding = false;
        }

        /// <summary>内部测试访问：正文/思考区 FCTB（供 STA 单测验证样式与折叠标记）。</summary>
        internal RowTextBox BodyBox => txt;
        internal RowTextBox ThinkingBox => txtThinking;
        internal bool IsMarkdownRendered => markdownMode;
#if NET8_0_OR_GREATER
        internal Control MarkdownBox => FirstProse?.Prose;
        internal Control MarkdownWrap => FirstProse?.Wrap;
        internal IReadOnlyList<RowTextBox> CodeBoxes => _blocks.Where(b => b.IsCode).Select(b => b.Code).ToList();
        private MarkdownBlock FirstProse => _blocks.FirstOrDefault(b => !b.IsCode);
#endif

        /// <summary>流式更新思考区文本（可见性/摘要/展开内容变化后主动重布局）。</summary>
        public void UpdateThinkingText(string thinkingText, bool expanded, bool streaming = false)
        {
            if (Item == null) return;
            bool visible = !string.IsNullOrEmpty(thinkingText);
            thinkingVisible = visible;
            thinkingHeaderShown = visible && !Item.IsThinkingContinuation;
            lblThinking.Visible = thinkingHeaderShown;
            if (!visible) { thinkingBoxShown = false; txtThinking.Visible = false; LayoutContent(); return; }
            lblThinking.Text = expanded
                ? "▼ " + Item.ThinkingHeaderText + "（点击折叠）"
                : "▶ " + Item.ThinkingHeaderText + "（点击展开）";
            lblThinking.ForeColor = P != null ? P.ForeDim : Color.Gray;
            thinkingBoxShown = visible && (expanded || Item.IsThinkingContinuation);
            txtThinking.Visible = thinkingBoxShown;
            if (thinkingBoxShown)
            {
                _binding = true;
                var folds = ChatTextStyler.CaptureFolds(txtThinking);
                txtThinking.SetTextCaretEnd(thinkingText);
                ChatTextStyler.ApplyThinking(txtThinking, thinkingText, folds, Item.ForceCodeCollapsed);
                _binding = false;
            }
            LayoutContent();
        }

        /// <summary>光标置于最后字符，清除选区（不改变文本）。</summary>
        public void PlaceCaretEnd()
        {
            if (!markdownMode) txt.PlaceCaretEnd();
        }

        /// <summary>在当前宽度/字体下重测本行高度（含角色栏与留白）。
        /// recalcCode=false 用于刚 Bind 完的补测：代码块那时已经重算过，再算一遍只是白烧时间。
        /// recalcBody=false 同理用于正文：Bind 末尾已 NeedRecalc，补测不必再全量重排一遍。</summary>
        public int Remeasure(bool recalcCode = true, bool recalcBody = true)
        {
            if (!markdownMode)
            {
                _ = txt.Handle;
                if (recalcBody) txt.NeedRecalc(true, true);
            }
#if NET8_0_OR_GREATER
            else if (recalcCode)
            {
                // 折叠/展开只改了行的可见状态，TextHeight 要等 FCTB 重算；不重算会量到旧高度
                foreach (var block in _blocks)
                {
                    if (!block.IsCode) continue;
                    var box = block.Code;
                    if (!box.Visible) continue;
                    _ = box.Handle;
                    box.NeedRecalc(true, true);
                }
            }
#endif
            if (txtThinking.Visible)
            {
                _ = txtThinking.Handle;
                txtThinking.NeedRecalc(true, true);
            }
            return MeasureRow();
        }

        /// <summary>展开的思考区当前是否带内部滚动条（诊断：内容超过整行安全上限时才会出现）。</summary>
        internal bool ThinkingScrolls => thinkingBoxShown && txtThinking.ShowScrollBars;

        /// <summary>诊断：正文文本框的分配高度与需求高度差值（正数=裁剪像素数，0=正常）。
        /// markdown 模式与「只有思考区」的行没有这个比较对象，直接算 0。</summary>
        public int GetClipping()
        {
            if (markdownMode) return 0;
            if (string.IsNullOrEmpty(txt.Text)) return 0;
            _ = txt.Handle;
            txt.NeedRecalc(true, true);
            int need = txt.TextHeight + txt.Paddings.Vertical + Dip(4);
            return Math.Max(0, need - txt.Height);
        }

        /// <summary>数据侧 Selected 变化后同步复选框。</summary>
        public void SyncCheckState()
        {
            if (Item == null) return;
            _binding = true;
            chk.Checked = Item.Turn.Selected;
            _binding = false;
        }

        private bool _showSelection;

        /// <summary>是否显示左侧勾选框（选择性保存等场景才开）。</summary>
        public bool ShowSelection
        {
            get => _showSelection;
            set
            {
                if (_showSelection == value) return;
                _showSelection = value;
                chk.Visible = value && Item?.IsContinuation != true;
            }
        }

        public string GetSelectedText()
        {
#if NET8_0_OR_GREATER
            if (markdownMode)
                return string.Join("\n", _blocks.Where(b => !b.IsCode)
                    .Select(b => b.Prose.SelectedText).Where(t => t.Length > 0));
#endif
            return txt.SelectedText;
        }

        /// <summary>
        /// 把正文里的关键字刷成命中样式（全文搜索跳转后用一次，不常驻）：正文走 FCTB 时按区间 SetStyle，
        /// markdown 渲染时给 RichTextBox 选区上底色再还原选区。文本一改（流式重建/重绑）样式自然消失，
        /// 正好符合「点进来这一次看到高亮」。
        /// </summary>
        public void HighlightQuery(string query)
        {
            if (string.IsNullOrEmpty(query)) return;
            foreach (var text in new[] { txt, txtThinking })
            {
                if (text == null || text.IsDisposed || text.TextLength == 0) continue;
                ChatTextStyler.HighlightSpans(text, query);
            }
#if NET8_0_OR_GREATER
            if (!markdownMode) return;
            foreach (var block in _blocks)
            {
                if (block.IsCode || block.Prose == null || block.Prose.IsDisposed) continue;
                ChatTextStyler.HighlightRich(block.Prose, query);
            }
#endif
        }

        /// <summary>用户正在这一行里选字：重绑会清掉选区，滚动降级/恢复时得跳过它。</summary>
        internal bool HasTextSelection => !markdownMode && txt.SelectionLength > 0;

        private void HookActions(Control control)
        {
            control.MouseEnter += (_, _) => owner.HoverRow(this);
            control.MouseMove += (_, _) => owner.HoverRow(this);
            control.MouseLeave += (_, _) => owner.LeaveRow(this);
        }

        internal void ShowActions()
        {
            if (actionsShown || (!canUndo && !canCopy)) return;
            actionHide.Stop();
            actionsShown = true;
            btnUndo.Visible = canUndo;
            btnCopy.Visible = canCopy;
            btnUndo.BringToFront();
            btnCopy.BringToFront();
        }

        internal void HideActions()
        {
            actionHide.Stop();
            actionsShown = false;
            btnUndo.Visible = false;
            btnCopy.Visible = false;
        }

        internal void ScheduleHideActions()
        {
            if (!actionsShown) return;
            actionHide.Stop();
            actionHide.Start();
        }

        private bool PointerOnActions()
        {
            Point point = PointToClient(Cursor.Position);
            return (btnUndo.Visible && btnUndo.Bounds.Contains(point))
                || (btnCopy.Visible && btnCopy.Bounds.Contains(point));
        }

        protected override void OnMouseUp(MouseEventArgs e)
        {
            base.OnMouseUp(e);
            if (e.Button == MouseButtons.Right) owner.ShowChatMenu(Item, PointToScreen(e.Location));
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                actionHide.Stop();
                actionHide.Dispose();
                tableTip.Dispose();
                thinkingFont?.Dispose();
                thinkingFont = null;
#if NET8_0_OR_GREATER
                foreach (var block in _blocks)
                {
                    block.Box.Dispose();
                    block.Wrap?.Dispose();
                }
                _blocks.Clear();
#endif
            }
            base.Dispose(disposing);
        }

        protected override void OnControlAdded(ControlEventArgs e)
        {
            base.OnControlAdded(e);
            e.Control.Enter += (_, _) => ChildFocused?.Invoke(this, EventArgs.Empty);
        }

        protected override void OnSizeChanged(EventArgs e)
        {
            base.OnSizeChanged(e);
            // 行宽变了：正文可用宽度随之更新，子控件与高度测量必须用同一个宽度
            if (Width > 0)
            {
                _contentWidth = Math.Max(Dip(20), Width - Dip(TextRightSpace));
                UpdateBodyGeometry(Item, null, Width);   // 行宽变了：用户正文盒的半宽上限跟着变
            }
            LayoutContent();
        }

        /// <summary>子控件布局：折叠头 →（展开时）思考区 → 正文，正文永远在最下且 z 序最顶。
        /// 必须显式调用（Bind / 尺寸变化 / 思考区可见性切换），不能依赖 OnSizeChanged。</summary>
        protected override void OnPaint(PaintEventArgs e)
        {
            // 协作提示那一行整行铺淡黄底（圆角内缩一点，别顶到相邻消息）。这一行没有顶部留白，
            // 底色从行顶开始铺，否则内容顶到色块外面；答复轮不铺底色。
            if (NoticeRowBackColor(Item) is { } back)
            {
                int inset = Dip(MessageTopPad) / 2;
                FillNotice(e.Graphics, new Rectangle(inset, 0,
                    Math.Max(1, Width - inset * 2), Math.Max(1, Height - inset / 2)), back);
            }
            base.OnPaint(e);
        }

        /// <summary>把一块区域画成协作提示的淡黄圆角色块。</summary>
        private void FillNotice(Graphics g, Rectangle box, Color back)
        {
            if (box.Width <= 0 || box.Height <= 0) return;
            using var path = new System.Drawing.Drawing2D.GraphicsPath();
            int d = Math.Max(1, Math.Min(Dip(8) * 2, Math.Min(box.Width, box.Height)));
            path.AddArc(box.Left, box.Top, d, d, 180, 90);
            path.AddArc(box.Right - d, box.Top, d, d, 270, 90);
            path.AddArc(box.Right - d, box.Bottom - d, d, d, 0, 90);
            path.AddArc(box.Left, box.Bottom - d, d, d, 90, 90);
            path.CloseFigure();
            using var fill = new SolidBrush(back);
            g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
            g.FillPath(fill, path);
        }

        private void LayoutContent()
        {
            chk.SetBounds(Dip(2), Dip(2), Dip(20), Dip(20));

            int y = (HasTopPad(Item) ? Dip(MessageTopPad) : 0) + Dip(2);
            int contentW = ContentWidth;
            if (thinkingHeaderShown)
            {
                lblThinking.SetBounds(Dip(MessageTopPad), y, Math.Max(Dip(100), contentW - Dip(MessageTopPad)), Dip(ThinkingHeaderH));
                y += Dip(ThinkingHeaderH);
            }
            if (thinkingBoxShown)
            {
                // 先按最终宽度换行再量高度：宽度不同时 TextHeight 会变，高度算在小宽度上会把正文挤出本行
                if (txtThinking.Width != contentW)
                {
                    txtThinking.Width = contentW;
                    _ = txtThinking.Handle;
                    txtThinking.NeedRecalc(true, true);
                }
                int th = ThinkingBoxHeight();
                // 判断依据是「内容比可用空间高」，而不是当前 TextHeight（滚动条会占宽、改变换行，
                // 用当前 TextHeight 反推会出现「一旦出现就再也关不掉」的粘滞滚动条）。
                bool scrolls = ThinkingNeedHeight() > th;
                if (txtThinking.ShowScrollBars != scrolls) txtThinking.ShowScrollBars = scrolls;
                txtThinking.ScrollSelf = scrolls;
                txtThinking.SetBounds(0, y, contentW, th);
                y += th + Dip(4);
            }
            // 正文盒：助手占满整行贴左；用户靠右、宽度封顶行宽一半（见 UpdateBodyGeometry）
            int bodyW = Math.Max(Dip(20), Math.Min(contentW, _bodyWidth > 0 ? _bodyWidth : contentW));
            int bodyX = Math.Max(0, Math.Min(_bodyLeft, contentW - bodyW));
            int bodyH = bodyShown ? Math.Max(Dip(20), Height - y - Dip(RowVPad) / 2) : 0;
            // 正文宽变了必须按新宽度重排再量：与思考区/代码块同一条判据，否则 FCTB 的 WordWrap
            // 停在旧（更宽）行宽，行高按旧宽度少算，超出行高的文字被整段裁掉
            if (txt.Width != bodyW)
            {
                txt.Width = bodyW;
                _ = txt.Handle;
                txt.NeedRecalc(true, true);
            }
            txt.SetBounds(bodyX, y, bodyW, bodyH);
#if NET8_0_OR_GREATER
            // markdown 模式下各块（散文 / 代码）按原文顺序纵向堆叠，各自高度=内容高度
            if (markdownMode)
            {
                int stackY = y;
                int proseW = Math.Max(Dip(20), bodyW - Dip(FoldGutterWidth));
                foreach (var block in _blocks)
                {
                    if (!block.Box.Visible) continue;
                    int h;
                    if (block.IsCode)
                    {
                        // 先按最终宽度换行再量高：宽度变了还按旧宽度量，行高会少算、正文被裁
                        if (block.Code.Width != bodyW)
                        {
                            block.Code.Width = bodyW;
                            _ = block.Code.Handle;
                            block.Code.NeedRecalc(true, true);
                        }
                        h = BlockHeight(block);
                        block.Code.SetBounds(bodyX, stackY, bodyW, h);
                    }
                    else
                    {
                        // 宽度变了必须按新宽度重排再量：RichEdit 要等下一次重绘才换行，直接量到的是
                        // 旧宽度的行数（偏少），盒高跟着变矮，正文被裁成最后一行/局部。
                        if (block.Prose.Width != proseW)
                        {
                            block.Prose.Width = proseW;
                            if (!string.IsNullOrEmpty(block.ProseSource))
                            {
                                block.Prose.SetMarkdown(block.ProseSource);
                                ChatMarkdown.RecolorCodeChip(block.Prose, owner.BackColor);
                            }
                        }
                        h = BlockHeight(block);
                        block.Wrap.SetBounds(bodyX, stackY, Dip(FoldGutterWidth), h);
                        block.Prose.SetBounds(bodyX + Dip(FoldGutterWidth), stackY, proseW, h);
                        block.Wrap.BringToFront();
                        // 表格标签：散文块里的表头行在左侧边条上挂小标签（位置按渲染后的行 y 算）
                        UpdateProseTableTags(block);
                    }
                    block.Box.BringToFront();
                    stackY += h + Dip(4);
                }
            }
#endif

            int size = Dip(ActionSize);
            int gap = Dip(ActionGap);
            int count = (canUndo ? 1 : 0) + (canCopy ? 1 : 0);
            int total = count * size + (count > 1 ? gap : 0);
            // 用户消息的正文靠右：按钮挪到正文盒左侧的空白处，免得压住文字
            int bx = Math.Max(0, Item?.IsUser == true ? bodyX - total - gap : contentW - total);
            int by = Math.Max(0, Height - Dip(RowVPad) - size - Dip(2));
            if (canUndo)
            {
                btnUndo.SetBounds(bx, by, size, size);
                bx += size + gap;
            }
            if (canCopy) btnCopy.SetBounds(bx, by, size, size);
            btnUndo.BackColor = owner.BackColor;
            btnCopy.BackColor = owner.BackColor;

            if (!markdownMode) txt.BringToFront();
            btnUndo.BringToFront();
            btnCopy.BringToFront();
        }

#if NET8_0_OR_GREATER
        /// <summary>markdown 正文中的一个块：散文（MarkdownTextBox + 左侧竖线壳）或围栏代码段（等宽 FCTB）。</summary>
        private sealed class MarkdownBlock
        {
            public RowTextBox Code;
            public MarkdownRowTextBox Prose;
            public GutterTagPanel Wrap;
            /// <summary>散文段的 markdown 原文：宽度变了要按新宽度重排（见 LayoutContent）。</summary>
            public string ProseSource;
            /// <summary>已应用的字体规格（family|size|style）：相同就不再赋 Font（赋字体都会全量重排）。</summary>
            public string CodeFontSpec;
            public string ProseFontSpec;
            /// <summary>代码块已渲染的原文：内容没变就不重算换行。</summary>
            public string CodeContent;
            /// <summary>散文段渲染时的主题标识：主题变了要按新配色重排（RichTextBox 的颜色烘在 RTF 里）。</summary>
            public int ThemeStamp;
            public bool IsCode => Code != null;
            public Control Box => (Control)Code ?? Prose;
        }
#endif
    }

    /// <summary>真实任务评测的马形 gutter 图标（§6.3）：只画线条、透明底，与表格/工具图标同一风格。</summary>
    internal static class EvalTagIcon
    {
        internal const string Tip = "点击用真实任务评测这个候选（马形）";

        internal static void Draw(Graphics g, Rectangle r)
        {
            if (r.Width < 8 || r.Height < 8) return;
            bool dark = ChatTheme.Current != null && ChatTheme.Current.Back.GetBrightness() < 0.5f;
            var ink = dark ? Color.FromArgb(0xC9, 0xA4, 0x6E) : Color.FromArgb(0x8A, 0x62, 0x3A);
            var old = g.SmoothingMode;
            g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
            int w = Math.Max(1, r.Height / 9);
            using var pen = new Pen(ink, w);
            // 简笔马：鬃毛背线 + 头颈 + 躯干 + 前腿
            var pts = new PointF[]
            {
                new(r.X + r.Width * 0.18f, r.Y + r.Height * 0.30f),
                new(r.X + r.Width * 0.42f, r.Y + r.Height * 0.16f),
                new(r.X + r.Width * 0.56f, r.Y + r.Height * 0.20f),
                new(r.X + r.Width * 0.74f, r.Y + r.Height * 0.46f),
                new(r.X + r.Width * 0.68f, r.Y + r.Height * 0.84f)
            };
            g.DrawLines(pen, pts);
            g.DrawLine(pen, r.X + r.Width * 0.74f, r.Y + r.Height * 0.46f, r.X + r.Width * 0.92f, r.Y + r.Height * 0.62f);
            g.DrawLine(pen, r.X + r.Width * 0.42f, r.Y + r.Height * 0.16f, r.X + r.Width * 0.36f, r.Y + r.Height * 0.06f);
            g.SmoothingMode = old;
        }
    }

    /// <summary>表格标签的图标：左侧边条（gutter）里的小表格，点击后宿主用 LoopApp 渲染该表。
    /// 与工具行图标一样用透明背景、只画线条：gutter 里不该出现成片的实色块。</summary>
    internal static class TableTagIcon
    {
        /// <summary>在给定矩形里画一个表格图标：外框 + 表头分隔线 + 一条列分隔线。
        /// 不给填充色——深色实块在小尺寸下更像噪声，线条在小图标里反而更清楚。</summary>
        internal static void Draw(Graphics g, Rectangle r)
        {
            if (r.Width < 6 || r.Height < 6) return;
            bool dark = ChatTheme.Current != null && ChatTheme.Current.Back.GetBrightness() < 0.5f;
            var fill = dark ? Color.FromArgb(0x7A, 0xA8, 0xD8) : Color.FromArgb(0x4A, 0x6E, 0x96);
            var old = g.SmoothingMode;
            g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
            int w = Math.Max(1, r.Height / 8);
            using var pen = new Pen(fill, w);
            var frame = new Rectangle(r.X + w / 2, r.Y + w / 2, r.Width - w, r.Height - w);
            g.DrawRectangle(pen, frame);
            int hdr = r.Y + r.Height * 2 / 5;
            g.DrawLine(pen, r.X + w / 2, hdr, r.Right - w / 2, hdr);
            g.DrawLine(pen, r.X + r.Width / 2, hdr, r.X + r.Width / 2, r.Bottom - w / 2);
            g.SmoothingMode = old;
        }
    }

    /// <summary>工具行标签的图标：gutter 里的小扳手，点击后在浮层里看完整工具行。
    /// 透明背景、只画线条：gutter 很窄，整块反白底在长会话里会连成一条刺眼的杂色带。</summary>
    internal static class ToolTagIcon
    {
        internal const string Tip = "点击查看完整工具行";

        internal static void Draw(Graphics g, Rectangle r)
        {
            if (r.Width < 6 || r.Height < 6) return;
            bool dark = ChatTheme.Current != null && ChatTheme.Current.Back.GetBrightness() < 0.5f;
            // 透明底：只留线条，颜色取主题强调色的低饱和版本（深浅主题各一档）
            var ink = dark ? Color.FromArgb(0x9A, 0xB8, 0x8E) : Color.FromArgb(0x6E, 0x8A, 0x74);
            var old = g.SmoothingMode;
            g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
            int cx = r.X + r.Width / 2, cy = r.Y + r.Height / 2;
            int rad = Math.Max(2, Math.Min(r.Width, r.Height) / 4);
            using var pen = new Pen(ink, Math.Max(1f, r.Height / 9f));
            g.DrawEllipse(pen, cx - rad, cy - rad, rad * 2, rad * 2);
            g.DrawLine(pen, cx + rad - 1, cy + rad - 1, r.Right - 1, r.Bottom - 1);
            g.SmoothingMode = old;
        }
    }

    /// <summary>
    /// 左侧边条（gutter）里的表格标签面板：markdown 散文块左侧那条 16 DIP 的竖线壳。
    /// 表格标签只画在这里（不在文本区浮动），提示也只在标签矩形上出现。
    /// </summary>
    internal sealed class GutterTagPanel : Panel
    {
        private (Rectangle Rect, string Table)[] tags = [];
        private bool hover;
        private readonly ToolTip tip = new();

        public event Action<string> TagClicked;
        public event Action TagLeft;

        public GutterTagPanel()
        {
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint
                | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
            TabStop = false;
            Visible = false;
        }

        /// <summary>当前挂着的标签（客户区矩形 + 该表格原文）。</summary>
        public void SetTags(IReadOnlyList<(Rectangle Rect, string Table)> next)
        {
            var list = next == null ? [] : next.Where(t => !t.Rect.IsEmpty).ToArray();
            if (list.Length == tags.Length && list.SequenceEqual(tags)) return;
            tags = list;
            if (tags.Length == 0 && hover) { hover = false; tip.Hide(this); }
            Invalidate();
        }

        private string HitTag(Point p)
        {
            foreach (var tag in tags)
                if (tag.Rect.Contains(p)) return tag.Table;
            return null;
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);
            using var pen = new Pen(Color.Silver);
            int lx = Width - 7;   // 与 FCTB 的 LeftIndentLine 同位、同色
            if (lx > 0) e.Graphics.DrawLine(pen, lx, 0, lx, Height - 1);
            foreach (var tag in tags) TableTagIcon.Draw(e.Graphics, tag.Rect);
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            bool on = HitTag(e.Location) != null;
            if (on && !hover)
            {
                hover = true;
                Cursor = Cursors.Hand;
                tip.Show("点击用 LoopApp 渲染表格", this, e.X + 12, e.Y + 12, 3000);
            }
            else if (!on && hover)
            {
                hover = false;
                Cursor = Cursors.Default;
                tip.Hide(this);
                TagLeft?.Invoke();
            }
        }

        protected override void OnMouseLeave(EventArgs e)
        {
            base.OnMouseLeave(e);
            if (!hover) return;
            hover = false;
            Cursor = Cursors.Default;
            tip.Hide(this);
            TagLeft?.Invoke();
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);
            if (e.Button != MouseButtons.Left) return;
            if (HitTag(e.Location) is { } table) TagClicked?.Invoke(table);
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing) tip.Dispose();
            base.Dispose(disposing);
        }
    }

    /// <FCTB 子类：滚轮全部转发父容器，禁止行内滚动/缩放。</summary>
    public class RowTextBox : FastColoredTextBox
    {
        public event Action<int, bool> MouseWheelForwarded;

        /// <summary>左侧折叠 gutter 内点击后触发（FCTB 已内部完成展开/收起，父容器据此重测行高）。</summary>
        public event Action FoldingToggled;

        /// <summary>点击可点击链接（URL / 本地文件路径）后触发；宿主决定怎么处理。</summary>
        public event Action<ChatTextStyler.ChatLinkKind, string> LinkClicked;

        /// <summary>点击表格标签（左侧 gutter 里画的小标签）后触发；参数是该标签对应的表格 markdown 原文。</summary>
        public event Action<string> TableTagClicked;

        /// <summary>真实任务评测（§6.3）：本轮合格时 gutter 显示马形图标，点击后宿主打开浮窗。</summary>
        public event Action EvalTagClicked;

        private bool evalTag;

        /// <summary>把马形图标挂到本行（左上角 gutter）。</summary>
        public void SetEvalTag(bool on)
        {
            if (evalTag == on) return;
            evalTag = on;
            Invalidate();
        }

        internal Rectangle EvalTagBounds()
        {
            if (!evalTag || LinesCount == 0) return Rectangle.Empty;
            int area = ChatMessageRow.TableTagArea(LeftIndent);
            int size = Math.Min(ChatMessageRow.DipStatic(ChatMessageRow.TableTagSize, DeviceDpi), Math.Min(area, CharHeight));
            if (size < 6) return Rectangle.Empty;
            return new Rectangle(Math.Max(1, (area - size) / 2), 2, size, size);
        }

        /// <summary>挂了表格标签的位置：行号 + 该行的表格原文（一张表一个，都挂在表头行）。</summary>
        private (int Line, string Table)[] tableTags = [];

        /// <summary>把表格标签画到这些行上（空 = 全部清掉）。</summary>
        public void SetTableTags(IReadOnlyList<(int Line, string Table)> tags)
        {
            var next = tags == null ? [] : tags.Where(t => t.Line >= 0).Distinct().ToArray();
            if (next.Length == tableTags.Length && next.SequenceEqual(tableTags)) return;
            tableTags = next;
            Invalidate();
        }

        /// <summary>单张表的旧入口。</summary>
        public void SetTableTag(int iLine, string table = null) => SetTableTags(iLine < 0 ? null : [(iLine, table)]);

        /// <summary>挂了工具行图标的行号：gutter 里画小图标，点击后在宿主浮层里看完整工具行。</summary>
        private HashSet<int> toolTagLines = [];

        /// <summary>当前是否挂着工具行图标（行隐藏/复用时清掉用）。</summary>
        internal bool HasToolTags => toolTagLines.Count > 0;

        /// <summary>把工具行图标挂到这些行上（空 = 全部清掉）。</summary>
        internal void SetToolTagLines(IReadOnlyList<int> lines)
        {
            var next = lines == null ? [] : lines.Where(l => l >= 0).ToHashSet();
            if (toolTagLines.SetEquals(next)) return;
            toolTagLines = next;
            Invalidate();
        }

        /// <summary>工具行图标在 gutter 里的矩形（客户区坐标）；该行没有图标返回空矩形。
        /// 放在竖线左侧、与表格标签同一块区域，避开 FCTB 折叠标记所在的竖线上。</summary>
        internal Rectangle ToolTagBounds(int iLine)
        {
            if (!toolTagLines.Contains(iLine) || iLine >= LinesCount) return Rectangle.Empty;
            int area = ChatMessageRow.TableTagArea(LeftIndent);
            int size = Math.Min(ChatMessageRow.DipStatic(ChatMessageRow.TableTagSize, DeviceDpi), Math.Min(area, CharHeight));
            if (size < 6) return Rectangle.Empty;
            int y = PlaceToPoint(new FastColoredTextBoxNS.Types.Place(0, iLine)).Y + Math.Max(0, (CharHeight - size) / 2);
            return new Rectangle(Math.Max(1, (area - size) / 2), y, size, size);
        }

        /// <summary>命中的工具行图标行号；没命中返回 -1（只认图标矩形，不认整条 gutter）。</summary>
        internal int ToolTagAt(Point p)
        {
            foreach (int line in toolTagLines)
                if (ToolTagBounds(line) is { IsEmpty: false } r && r.Contains(p)) return line;
            return -1;
        }

        /// <summary>命中图标所在行的完整原文（含截断前的摘要）；没命中返回 null。</summary>
        private string ToolTagTextAt(Point p)
        {
            int line = ToolTagAt(p);
            if (line < 0 || line >= LinesCount) return null;
            string text = this[line].Text;
            return string.IsNullOrEmpty(text) ? null : text;
        }

        /// <summary>点击 gutter 里的工具行图标后触发；参数是该行的完整工具行文本与点击的屏幕坐标。</summary>
        public event Action<string, Point> ToolTagClicked;

        /// <summary>兼容旧只读属性：第一个标签所在行，没有则 -1。</summary>
        public int TableTagLine => tableTags.Length > 0 ? tableTags[0].Line : -1;

        /// <summary>gutter 里标签的矩形（客户区坐标）；该行没有标签返回空矩形。</summary>
        internal Rectangle TableTagBounds(int iLine)
        {
            if (Array.FindIndex(tableTags, t => t.Line == iLine) < 0 || iLine >= LinesCount) return Rectangle.Empty;
            int area = ChatMessageRow.TableTagArea(LeftIndent);
            int size = Math.Min(ChatMessageRow.DipStatic(ChatMessageRow.TableTagSize, DeviceDpi), Math.Min(area, CharHeight));
            if (size < 6) return Rectangle.Empty;
            int y = PlaceToPoint(new FastColoredTextBoxNS.Types.Place(0, iLine)).Y + Math.Max(0, (CharHeight - size) / 2);
            return new Rectangle(Math.Max(1, (area - size) / 2), y, size, size);
        }

        /// <summary>命中的标签对应的表格原文；没命中返回 null（只认标签矩形，不认整条 gutter）。</summary>
        internal string TableTagAt(Point p)
        {
            foreach (var tag in tableTags)
                if (TableTagBounds(tag.Line) is { IsEmpty: false } r && r.Contains(p)) return tag.Table;
            return null;
        }

        /// <summary>右键请求菜单（参数为屏幕坐标）。</summary>
        public event Action<Point> ContextMenuRequested;

        /// <summary>鼠标悬停在表格标签上时触发（参数：屏幕坐标）；宿主据此显示提示。</summary>
        public event Action<Point> TableTagHovered;

        /// <summary>鼠标离开表格标签时触发（宿主收起提示）。</summary>
        public event Action TableTagLeft;

        /// <summary>鼠标悬停在工具行图标上时触发（参数：屏幕坐标）。</summary>
        public event Action<Point> ToolTagHovered;

        /// <summary>鼠标离开工具行图标时触发。</summary>
        public event Action ToolTagLeft;

        /// <summary>鼠标悬停在会话 id 链接上时触发（Kind=Session，参数：目标 id、屏幕坐标）；宿主据此显示标题提示。</summary>
        public event Action<ChatTextStyler.ChatLinkKind, string, Point> LinkHovered;

        /// <summary>鼠标离开会话 id 链接时触发。</summary>
        public event Action LinkLeft;

        /// <summary>true：滚轮滚动本控件自身（内容封顶时用）；false：转发给聊天容器。</summary>
        public bool ScrollSelf { get; set; }

        public RowTextBox()
        {
            // 链接识别、点击命中与手型光标都由 FCTB 负责（MarkdownLinks / MarkdownLinkClicked）
            MarkdownLinksEnabled = true;
            MarkdownLinkClicked += (_, e) => LinkClicked?.Invoke(KindOf(e.Link), e.Link.Target);
            // 按当前聊天主题给初始底色（深色主题=ChatTheme.Back，浅色/未设=WhiteSmoke）。FCTB 基类构造把 BackColor/IndentBackColor
            // 设成 White/WhiteSmoke；若等到 Bind 才改深色，新建的 FCTB 行在 Bind 之前会被画一帧白底 → 「FCTB 出来时闪一下」。
            var themeBack = ChatTheme.Current?.Back ?? Color.WhiteSmoke;
            BackColor = themeBack;
            IndentBackColor = themeBack;
        }

        /// <summary>FCTB 的链接种类 → 聊天层的种类（图像文件单独一类，宿主据此预览而不是当文本打开）。</summary>
        private static ChatTextStyler.ChatLinkKind KindOf(MarkdownLink link)
            => link.Kind switch
            {
                MarkdownLinkKind.Url => ChatTextStyler.ChatLinkKind.Url,
                MarkdownLinkKind.Session => ChatTextStyler.ChatLinkKind.Session,
                MarkdownLinkKind.Finding => ChatTextStyler.ChatLinkKind.Finding,
                _ => ChatMedia.IsImage(link.Target) ? ChatTextStyler.ChatLinkKind.ImageFile
                    : ChatTextStyler.ChatLinkKind.File,
            };

        protected override void OnMouseWheel(MouseEventArgs e)
        {
            if (ScrollSelf)
            {
                base.OnMouseWheel(e);   // 内容封顶：滚轮滚动本控件自身
                return;
            }
            if (e is HandledMouseEventArgs hme) hme.Handled = true;
            MouseWheelForwarded?.Invoke(e.Delta, ModifierKeys == Keys.Control);
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e); // FCTB 在这里处理折叠标记的展开/收起与链接点击
            if (e.Button == MouseButtons.Left && EvalTagBounds() is { IsEmpty: false } er && er.Contains(e.Location))
            {
                EvalTagClicked?.Invoke();
                return;
            }
            if (e.Button == MouseButtons.Left && ToolTagAt(e.Location) is var toolLine && toolLine >= 0)
            {
                string text = this[toolLine].Text;
                if (!string.IsNullOrEmpty(text)) ToolTagClicked?.Invoke(text, PointToScreen(e.Location));
                return;
            }
            if (e.Button == MouseButtons.Left && TableTagAt(e.Location) is { } table)
            {
                TableTagClicked?.Invoke(table);
                return;
            }
            if (e.Button == MouseButtons.Left && e.X < LeftIndent)
                FoldingToggled?.Invoke();
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            // 提示只挂在标签矩形上：gutter 其余位置与正文都不出提示
            bool onTool = ToolTagAt(e.Location) >= 0;
            bool onTable = !onTool && TableTagAt(e.Location) != null;
            if (onTool == toolHover && onTable == tagHover) { UpdateSessionLinkHover(e.Location); return; }
            if (tagHover && !onTable) TableTagLeft?.Invoke();
            if (toolHover && !onTool) ToolTagLeft?.Invoke();
            tagHover = onTable;
            toolHover = onTool;
            Cursor = onTable || onTool ? Cursors.Hand : Cursors.IBeam;
            if (onTable) TableTagHovered?.Invoke(PointToScreen(e.Location));
            else if (onTool) ToolTagHovered?.Invoke(PointToScreen(e.Location));
            UpdateSessionLinkHover(e.Location);
        }

        private MarkdownLink? sessionHoverLink;

        /// <summary>悬停在可提示链接（会话 id / findings 编号）上时通知宿主显示提示；移开时通知收起。</summary>
        private void UpdateSessionLinkHover(Point at)
        {
            if (!MarkdownLinksEnabled) return;
            MarkdownLink? hit = null;
            var links = MarkdownLinks;
            if (links.Count > 0)
            {
                var place = PointToPlace(at);
                foreach (var link in links)
                    if (place.iLine == link.Line && place.iChar >= link.Start && place.iChar < link.Start + link.Length)
                    {
                        hit = link;
                        break;
                    }
            }
            if (Nullable.Equals(hit, sessionHoverLink)) return;
            sessionHoverLink = hit;
            if (hit != null) LinkHovered?.Invoke(KindOf(hit.Value), hit.Value.Target, PointToScreen(at));
            else LinkLeft?.Invoke();
        }

        protected override void OnMouseLeave(EventArgs e)
        {
            base.OnMouseLeave(e);
            if (tagHover) { tagHover = false; TableTagLeft?.Invoke(); }
            if (toolHover) { toolHover = false; ToolTagLeft?.Invoke(); }
            if (sessionHoverLink != null) { sessionHoverLink = null; LinkLeft?.Invoke(); }
        }

        private bool tagHover;
        private bool toolHover;

        protected override void OnPaintLine(PaintLineEventArgs e)
        {
            base.OnPaintLine(e);
            // 马形 eval 图标优先（仅首行）
            if (e.LineIndex == 0 && EvalTagBounds() is { IsEmpty: false } ev)
            {
                EvalTagIcon.Draw(e.Graphics, ev);
                return;
            }
            // 表头行/工具行的左侧 gutter 画一个小标签：表头点开表格，工具行点开完整内容浮层。
            // 画在 OnPaintLine（每行回调，行 y 坐标现成），命中走对应 *TagAt 的同一矩形。
            if (ToolTagBounds(e.LineIndex) is not { IsEmpty: false } tr)
            {
                if (TableTagBounds(e.LineIndex) is not { IsEmpty: false } r) return;
                TableTagIcon.Draw(e.Graphics, r);
                return;
            }
            ToolTagIcon.Draw(e.Graphics, tr);
        }

        protected override void OnMouseUp(MouseEventArgs e)
        {
            base.OnMouseUp(e);
            if (e.Button == MouseButtons.Right)
                ContextMenuRequested?.Invoke(PointToScreen(e.Location));
        }

        /// <summary>应用外部字体（克隆，避免共享实例被 FCTB 释放）。字体没变时直接返回：
        /// FCTB 的 Font setter 每次都会 Clone 并重算全部字符宽度与换行，流式路径每节拍都会走到这里。</summary>
        public void SetFontPreserveZoom(Font font)
        {
            if (font == null) return;
            var cur = Font;
            if (cur != null && cur.Style == font.Style
                && cur.FontFamily.Name == font.FontFamily.Name
                && Math.Abs(cur.Size - font.Size) < 0.01f)
                return;
            Font = new Font(font, font.Style);
        }

        /// <summary>赋文本并把光标收到末尾（供流式填充与滚动定位）。
        /// 注：FCTB 的 Text setter 现已自行收拢选区（Vax-FCTB ≥2.19 起，见 FctbSelectionTests），
        /// 这里的 PlaceCaretEnd 是**另有用处**：同值赋文本时 setter 会提前 return，靠它把光标仍落到末尾。</summary>
        public void SetTextCaretEnd(string text)
        {
            Text = text ?? string.Empty;
            PlaceCaretEnd();
        }

        /// <summary>光标置于最后字符，清除选区（不改变文本）。</summary>
        public void PlaceCaretEnd()
        {
            GoEnd();
            // GoEnd 只移动 Start；把 End 收到 Start 才是「光标在末尾且无选区」。
            // 反过来（Start = End）在选区未收拢时会退回到旧 End，光标留在原处。
            Selection.End = Selection.Start;
        }
    }

#if NET8_0_OR_GREATER
    internal sealed class MarkdownRowTextBox : MarkdownTextBox
    {
        private const int WM_CONTEXTMENU = 0x007B;
        private const int WM_MOUSEWHEEL = 0x020A;

        public event Action<int, bool> MouseWheelForwarded;

        /// <summary>点击可点击链接（URL / 本地文件路径）后触发；宿主决定怎么处理。
        /// new：MarkdownTextBox 自己关掉了 DetectUrls，继承的 RichTextBox.LinkClicked 永不触发，这里整条接过来。</summary>
        public new event Action<ChatTextStyler.ChatLinkKind, string> LinkClicked;

        private List<ChatTextStyler.ChatLink> linkSpans;
        private readonly Cursor plainCursor;
        private Font linkFont;
        private bool linkStyleDirty;

        public MarkdownRowTextBox()
        {
            plainCursor = Cursor ?? Cursors.Default;
            // MarkdownTextBox 渲染完再把 URL / 图片路径标成超链接外观（它自己关掉了 DetectUrls）。
            // 只置脏、绘制前统一应用一次：SetMarkdown 内部可能连发多次 TextChanged，逐次重设链接是白做。
            TextChanged += (_, _) => { linkSpans = null; linkStyleDirty = true; };
        }

        /// <summary>鼠标悬停在会话 id 链接上时触发（参数：Kind=Session、目标 id、屏幕坐标）。</summary>
        public event Action<ChatTextStyler.ChatLinkKind, string, Point> LinkHovered;

        /// <summary>鼠标离开会话 id 链接时触发。</summary>
        public event Action LinkLeft;

        private string sessionHoverTarget;

        protected override void OnPaint(PaintEventArgs e)
        {
            if (linkStyleDirty)
            {
                linkStyleDirty = false;
                ApplyLinkStyle();
            }
            base.OnPaint(e);
        }

        /// <summary>当前渲染文本中的可点击链接（按纯文本偏移，与 GetCharIndexFromPosition 同坐标系）。
        /// markdown 渲染把行内代码的格式符去掉了，只剩代码底色可作边界：链接起始落在代码底上时
        /// 收边到代码片段末尾，后面的散文不算进目标（「`C:\a\b.exe` v1.0」不该点出带 v1.0 的路径）。</summary>
        private List<ChatTextStyler.ChatLink> LinkSpans
        {
            get
            {
                if (linkSpans != null) return linkSpans;
                var links = ClampToInlineCode(LooksLikeLink(Text) ? ChatTextStyler.CollectLinks(Text, SessionMention) : []);
                // 句柄还没建时拿不到字符底色，结果不缓存（等真正命中测试/上色时再算）
                if (IsHandleCreated) linkSpans = links;
                return links;
            }
        }

        private List<ChatTextStyler.ChatLink> ClampToInlineCode(List<ChatTextStyler.ChatLink> links)
        {
            if (links.Count == 0 || TextLength == 0 || !IsHandleCreated) return links;
            int selStart = SelectionStart, selLength = SelectionLength;
            try
            {
                var result = new List<ChatTextStyler.ChatLink>(links.Count);
                foreach (var link in links)
                {
                    int len = link.Length;
                    string target = link.Target;
                    if (link.Start >= 0 && link.Start < TextLength && len > 0 && IsCodeChipChar(link.Start))
                    {
                        int runEnd = link.Start;
                        int limit = Math.Min(TextLength, link.Start + len);
                        while (runEnd < limit && IsCodeChipChar(runEnd)) runEnd++;
                        if (runEnd > link.Start && runEnd < link.Start + len)
                        {
                            len = runEnd - link.Start;
                            if (target != null && target.Length >= len) target = target.Substring(0, len);
                        }
                    }
                    result.Add(link with { Length = len, Target = target });
                }
                return result;
            }
            finally
            {
                Select(selStart, selLength);
            }
        }

        private bool IsCodeChipChar(int index)
        {
            Select(index, 1);
            return SelectionBackColor.ToArgb() != BackColor.ToArgb();
        }

        /// <summary>@会话标题 → 会话 id（查不到返回 null）：会话标题只有宿主知道，换了解析器要重新扫链接。</summary>
        public Func<string, string> SessionMention
        {
            get => sessionMention;
            set
            {
                if (ReferenceEquals(sessionMention, value)) return;
                sessionMention = value;
                linkSpans = null;
                linkStyleDirty = true;
            }
        }

        private Func<string, string> sessionMention;

        /// <summary>文本里有没有链接形状的粗判据：CollectLinks 要物化全文再逐行扫描，
        /// 没有链接的正文（绝大多数）直接跳过。</summary>
        private static bool LooksLikeLink(string text)
            => text != null
               && (text.IndexOf("://", StringComparison.Ordinal) >= 0
                   || text.IndexOf(":/", StringComparison.Ordinal) >= 0
                   || text.IndexOf(":\\", StringComparison.Ordinal) >= 0
                   || text.IndexOf("\\\\", StringComparison.Ordinal) >= 0
                   || text.IndexOf('@') >= 0
                   || text.IndexOf("A-", StringComparison.Ordinal) >= 0
                   || text.IndexOf("I-", StringComparison.Ordinal) >= 0
                   || text.IndexOf("F-", StringComparison.Ordinal) >= 0
                   || text.IndexOf("V-", StringComparison.Ordinal) >= 0
                   || text.IndexOf("S-", StringComparison.Ordinal) >= 0
                   || text.IndexOf("M-", StringComparison.Ordinal) >= 0);

        private void ApplyLinkStyle()
        {
            var links = LinkSpans;
            if (links.Count == 0) return;
            Color accent = ChatTheme.Current != null ? ChatTheme.Current.Accent : Color.FromArgb(0x00, 0x66, 0xCC);
            Color sessionAccent = ChatTheme.Current != null
                ? Color.FromArgb(0xD3, 0xAD, 0xF7)
                : Color.FromArgb(0x72, 0x2E, 0xD1);
            Color findingAccent = ChatTheme.Current != null
                ? Color.FromArgb(0xF5, 0xB9, 0x7A)
                : Color.FromArgb(0xA0, 0x4E, 0x00);
            linkFont ??= new Font(Font, Font.Style | FontStyle.Underline);
            sessionLinkFont ??= new Font(Font, Font.Style | FontStyle.Underline | FontStyle.Bold);
            int selStart = SelectionStart, selLength = SelectionLength;
            foreach (var link in links)
            {
                if (link.Start < 0 || link.Start + link.Length > TextLength) continue;
                Select(link.Start, link.Length);
                SelectionColor = link.Kind switch
                {
                    ChatTextStyler.ChatLinkKind.Session => sessionAccent,
                    ChatTextStyler.ChatLinkKind.Finding => findingAccent,
                    _ => accent,
                };
                SelectionFont = link.Kind == ChatTextStyler.ChatLinkKind.Session ? sessionLinkFont : linkFont;
            }
            Select(selStart, selLength);
        }

        private Font sessionLinkFont;

        /// <summary>CDS.Markdown 把行内代码/缩进代码的底写死成浅灰 (240,240,240)，深色主题下是一块
        /// 刺眼的浅色底。渲染完把 RTF 颜色表里这一项换成与主题一致的代码底色（浅色主题不用换）。</summary>
        public void FixCodeChipColor() => ChatMarkdown.RecolorCodeChip(this, BackColor);


        protected override void OnFontChanged(EventArgs e)
        {
            linkFont?.Dispose();
            linkFont = null;
            sessionLinkFont?.Dispose();
            sessionLinkFont = null;
            base.OnFontChanged(e);
            // 字体换了链接字体要重建并重新上色（原先只清字体，链接停在旧样式）
            linkStyleDirty = true;
        }

        private int lastMouseChar = -1;

        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            // 同一字符内移动不重复扫描：PointToPlace/链接查找都是按字符线性累加
            int charIndex = GetCharIndexFromPosition(e.Location);
            if (charIndex == lastMouseChar) return;
            lastMouseChar = charIndex;
            var link = ChatTextStyler.LinkAt(LinkSpans, charIndex);
            bool overLink = link != null;
            if ((Cursor == Cursors.Hand) != overLink)
                Cursor = overLink ? Cursors.Hand : plainCursor;
            // 所有链接都出提示（URL / 路径显示识别出的目标，会话/findings 由宿主查详情）
            string target = link != null ? link.Value.Kind + "|" + link.Value.Target : null;
            if (target == sessionHoverTarget) return;
            sessionHoverTarget = target;
            if (link != null) LinkHovered?.Invoke(link.Value.Kind, link.Value.Target, PointToScreen(e.Location));
            else LinkLeft?.Invoke();
        }

        protected override void OnMouseLeave(EventArgs e)
        {
            base.OnMouseLeave(e);
            if (sessionHoverTarget != null) { sessionHoverTarget = null; LinkLeft?.Invoke(); }
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);
            if (e.Button != MouseButtons.Left) return;
            var link = ChatTextStyler.LinkAt(LinkSpans, GetCharIndexFromPosition(e.Location));
            if (link != null) LinkClicked?.Invoke(link.Value.Kind, link.Value.Target);
        }

        protected override void WndProc(ref Message m)
        {
            if (m.Msg == WM_CONTEXTMENU) return;
            if (m.Msg == WM_MOUSEWHEEL)
            {
                int delta = (short)((long)m.WParam >> 16);
                MouseWheelForwarded?.Invoke(delta, ModifierKeys == Keys.Control);
                return;
            }
            base.WndProc(ref m);
        }
    }
#endif

    internal enum ChatActionKind
    {
        Undo,
        Copy
    }

    /// <summary>Antd 风格的右下角圆形悬停操作按钮（只画图标）。</summary>
    internal sealed class ChatActionButton : Control
    {
        private bool hover;

        public ChatActionButton(ChatActionKind kind)
        {
            Kind = kind;
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint
                | ControlStyles.OptimizedDoubleBuffer, true);
            Size = new Size(24, 24);
            Cursor = Cursors.Hand;
            TabStop = false;
        }

        public ChatActionKind Kind { get; }

        protected override void OnMouseEnter(EventArgs e)
        {
            hover = true;
            Invalidate();
            base.OnMouseEnter(e);
        }

        protected override void OnMouseLeave(EventArgs e)
        {
            hover = false;
            Invalidate();
            base.OnMouseLeave(e);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var palette = ChatTheme.Current;
            Color icon = palette?.ForeDim ?? Color.FromArgb(0x5F, 0x6E, 0x7E);
            Color hoverBack = palette?.MenuHover ?? Color.FromArgb(0xF0, 0xF2, 0xF5);
            e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
            if (hover)
            {
                using var path = RoundedRect(new Rectangle(1, 1, Width - 3, Height - 3), 4);
                using var brush = new SolidBrush(hoverBack);
                e.Graphics.FillPath(brush, path);
            }
            DrawIcon(e.Graphics, icon);
        }

        private void DrawIcon(Graphics g, Color color)
        {
            // 按钮边长按 DPI 放大（Dip(24)），图标几何也跟着放大：硬编码像素在高 DPI 下会缩成按钮的 1/6
            float k = DeviceDpi / 96f;
            float cx = Width / 2f;
            float cy = Height / 2f;
            using var pen = new Pen(color, 1.6f * k);
            if (Kind == ChatActionKind.Copy)
            {
                g.DrawRectangle(pen, cx - 6 * k, cy - 7 * k, 8 * k, 10 * k);
                g.DrawRectangle(pen, cx - 2 * k, cy - 3 * k, 8 * k, 10 * k);
                return;
            }

            // 缺口在左上，箭头长在圆弧端头上（旧版三角形浮在圆环内部，看着像箭头在中间）。
            // 260° 是 GDI+ 的起点角（0=三点钟方向、顺时针为正），箭头逆着扫向缺口。
            const float startDeg = 260f;
            g.DrawArc(pen, cx - 6 * k, cy - 6 * k, 12 * k, 12 * k, startDeg, 300);

            double rad = startDeg * Math.PI / 180.0;
            float sin = (float)Math.Sin(rad), cos = (float)Math.Cos(rad);
            float px = cx + 6f * k * cos, py = cy + 6f * k * sin;
            float ux = sin, uy = -cos;   // 端点切线：指向缺口（角度递减方向）
            float nx = -uy, ny = ux;     // 箭头底边的法线
            using var brush = new SolidBrush(color);
            g.FillPolygon(brush,
            [
                new PointF(px + ux * 2.3f * k, py + uy * 2.3f * k),
                new PointF(px - ux * 0.45f * k + nx * 1.7f * k, py - uy * 0.45f * k + ny * 1.7f * k),
                new PointF(px - ux * 0.45f * k - nx * 1.7f * k, py - uy * 0.45f * k - ny * 1.7f * k)
            ]);
        }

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
    }
}
