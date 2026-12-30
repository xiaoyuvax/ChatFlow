using FastColoredTextBoxNS;

namespace ChatFlow
{
    /// <summary>
    /// 聊天对话虚拟化流式视图。
    /// 内部按“条”（一条用户消息或一条助手消息）维护高度缓存与位置前缀和，
    /// 仅实例化可见区域附近一屏缓冲内的行控件，滚动时把离屏行控件移到滚动方向复用。
    /// 数据源：ChatTurnBook（每项 ChatTurn 含 User/Assistant 两条消息与 Selected 状态）。
    /// </summary>
    public partial class ChatFlowControl : Control
    {
        /// <summary>行高缓存（含上下间距），按 ChatFlowItem 顺序排列。</summary>
        private readonly List<ChatFlowItem> items = [];
        private readonly Dictionary<ChatFlowItem, ChatMessageRow> realized = [];
        private readonly Dictionary<ChatFlowItem, ChatCardRow> cardRows = [];
        private readonly List<ChatSurvey> surveys = [];
        private readonly List<ChatLink> links = [];
        private readonly Dictionary<ChatFlowItem, ChatLinkRow> linkRows = [];
        private readonly Dictionary<ChatFlowItem, ChatThinkingRow> thinkingRows = [];
        private readonly Dictionary<ChatFlowItem, ChatImageRowControl> pictureRows = [];
        private string expandedSurveyId;
        private readonly Dictionary<ChatFlowItem, int> heightCache = [];
        /// <summary>上次重建时各条目的正文快照：下次重建据此判断旧高度还能不能沿用（内容变了的条目必须重估）。</summary>
        private Dictionary<(ChatTurn, ChatFlowItemKind, int, bool, int), (string Text, string Thinking, bool Expanded)> heightTexts = [];

        /// <summary>已经用真实渲染量过高度的条目：校准时只重测估算出来的行。</summary>
        private readonly HashSet<ChatFlowItem> measuredItems = [];

        private readonly List<ChatMessageRow> rowPool = [];
        /// <summary>离屏浮层（调查卡 / 链接行 / 「工作中…」指示行）的控件池。
        /// 它们原先离屏只是 Hide() 留在控件树里：每次重建都换一批 ChatFlowItem 对象，旧控件再也对不上号，
        /// 于是一个流式回合每刷新一次就永久漏一个窗口句柄。跑十几小时后 USER 句柄耗尽，
        /// CreateHandle 全线失败（Win32 1158「创建窗口句柄时出错」），界面连锁崩溃、进程退出。</summary>
        private readonly List<ChatCardRow> cardPool = [];
        private readonly List<ChatLinkRow> linkPool = [];
        private readonly List<ChatThinkingRow> thinkingPool = [];
        private readonly List<ChatImageRowControl> picturePool = [];
        /// <summary>当前显示操作按钮的行（悬停中的问答对末尾行；鼠标在用户行上也归到它）。</summary>
        private ChatMessageRow actionRow;
        private readonly VScrollBar vbar = new();
        /// <summary>底部居中的「跳到末尾」浮动按钮（不在末尾时显示）。</summary>
        private readonly JumpButton jumpToEndButton;
        /// <summary>右上角的「回到顶部」浮动按钮（滚离顶部时显示）。</summary>
        private readonly JumpButton jumpToTopButton;
        /// <summary>顶部浮动的「思考与工具过程」折叠头替身：原折叠头被滚出可见区时顶替它，点一下即折叠。</summary>
        private readonly StickyThinkingBar stickyThinking = new();
        /// <summary>当前顶替的是哪一块（点击折叠用）。</summary>
        private ChatFlowItem stickyTarget;
        /// <summary>顶部浮动的首行宿主消息替身：会话第一条是宿主消息、被滚出可见区时顶替它。思维区替身优先。</summary>
        private readonly StickyHostBar stickyHost = new();
        /// <summary>当前顶替的首行宿主消息。</summary>
        private ChatFlowItem stickyHostTarget;
        /// <summary>用户点了替身条右侧的取消按钮：本次滚离顶部期间不再冻结，滚回顶部后复位。</summary>
        private bool stickyHostDismissed;
        /// <summary>内部改滚动值中：此时的 ValueChanged 不算「用户拖动」，不改变「跟随末尾」状态。</summary>
        private bool settingScrollInternally;

        private Font chatFont = new("Microsoft YaHei UI", 9F);
        private bool autoScrollToEnd = true;

        /// <summary>隐藏原生滚动条（窄模式）：宽度归 0 —— 看不见也点不到，但「内容超一屏」的判定照旧，
        /// 滚轮、跟随末尾、跳到末尾/顶部仍走原来那套。</summary>
        private bool scrollBarHidden;
        /// <summary>隐藏前的滚动条宽度（首次隐藏时记下，恢复时还原，含 DPI 缩放后的值）。</summary>
        private int scrollBarWidth;

        /// <summary>限流状态：末尾「工作中…」指示行据此换成「限流中…」（换底色、带悬停提示）。</summary>
        private bool throttleActive;
        private string throttleHint = "";

        /// <summary>本轮步数超阈值：在「工作中…」行右侧画「让他收尾」按钮（宿主按步数判定）。</summary>
        private bool thinkingAction;
        private string thinkingActionText = "";
        private string thinkingProgress = "";

        /// <summary>页面不在前台：只收数据，不做布局、行绑定与 markdown 重排。</summary>
        private bool suspendRendering;
        private bool renderDirty;
        /// <summary>后台期间只有流式正文增量（无轮次/分段增减）：恢复时走局部更新，不必整表重建。</summary>
        private bool streamingDirty;

        /// <summary>本次浏览里用户点开/收起过的折叠区（轮 + 分段）；没点过的历史行向上回溯时默认折叠。</summary>
        private readonly HashSet<(ChatTurn Turn, int Phase)> thinkingTouched = [];

        private int totalHeight;
        private int[] prefixSum = [];
        private readonly Dictionary<ChatFlowItem, int> itemIndex = [];

        /// <summary>正文走 markdown 渲染的字符上限（默认 3000，超过改用带样式的纯文本）；宿主按设置覆盖，非正数回落默认。</summary>
        /// <summary>宿主窗口用 WS_EX_COMPOSITED 整窗离屏合成时，本控件再开自身双缓冲会「双重合成」可能导致文字闪烁。
        /// 置 true 则构造时不设 OptimizedDoubleBuffer/AllPaintingInWmPaint，单缓冲交给整窗合成。默认 false，不影响其它宿主。
        /// 用临时测试工程对比开/关差异：true 时单缓冲（WS_EX_COMPOSITED 合成），false 时自身双缓冲。</summary>
        public static bool DisableOwnDoubleBuffer;

        public static int MarkdownMaxChars
        {
            get => ChatMarkdown.MaxChars;
            set => ChatMarkdown.MaxChars = value > 0 ? value : 3000;
        }

        public static bool MarkdownEnabled
        {
            get => ChatMarkdown.Enabled;
            set
            {
                if (ChatMarkdown.Enabled == value) return;
                ChatMarkdown.Enabled = value;
                MarkdownModeChanged?.Invoke();
            }
        }

        private static event Action MarkdownModeChanged;

        private void OnMarkdownModeChanged()
        {
            if (IsDisposed) return;
            markdownPump.Stop();
            markdownDelay.Stop();
            lastUpgraded = null;
            if (items.Count == 0) return;
            ClearHeights();
            RebuildItems();
        }

        /// <summary>选中回话数量变化时触发（用于外部刷新命令可用状态等）。</summary>
        public event EventHandler SelectionChanged;

        /// <summary>用户手动拖动滚动条或滚轮滚动时触发。</summary>
        public event EventHandler UserScrolled;

        /// <summary>点击正文/思考区里的可点击链接（URL、图像文件路径）后触发；宿主决定打开方式。</summary>
        public event EventHandler<ChatLinkClickedEventArgs> LinkClicked;

        /// <summary>点击 markdown 表格首行左侧 gutter 的标签：宿主据此对该表格生成 LoopApp 展示。</summary>
        public event EventHandler<ChatTableAppClickedEventArgs> TableAppClicked;

        /// <summary>真实任务评测（§6.3）：点击轮次 gutter 的马形图标后触发；宿主按轮次打开浮窗。</summary>
        public event EventHandler<ChatEvalTagClickedEventArgs> EvalTagClicked;

        /// <summary>点击正文区图片行里的图片：宿主打开预览窗。</summary>
        public event EventHandler<ChatImagePreviewEventArgs> ImagePreviewRequested;

        /// <summary>请求撤回一个问答对（宿主负责删除回话并撤销文件修改）。</summary>
        public event EventHandler<ChatFlowActionEventArgs> UndoRequested;

        /// <summary>请求复制一个问答对（宿主负责写入剪贴板）。</summary>
        public event EventHandler<ChatFlowActionEventArgs> CopyRequested;

        internal bool CanUndo => UndoRequested != null;
        internal bool CanCopy => CopyRequested != null;

        /// <summary>右键「操作」子菜单的候选动作（作用于已勾选的对话）；为空则不显示该子菜单。</summary>
        [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
        public IReadOnlyList<ChatSelectionAction> SelectionActions { get; set; } = [];

        /// <summary>宿主注入：按会话 id（A-xxxxxxxx / I-xxxxxxxx）查会话标题，供会话 id 链接悬停提示用；查不到返回 null/空。</summary>
        [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
        public Func<string, string> SessionTitle { get; set; }

        /// <summary>宿主注入：把 <c>@会话标题</c> 解析成会话 id，聊天正文里的 @标题 才是可点链接；
        /// 查不到（邮箱、不存在的会话）就不渲染成链接。会话标题只有宿主知道。</summary>
        [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
        public Func<string, string> SessionMention { get; set; }

        /// <summary>右键菜单切换「选择」模式后触发（宿主据此同步工具栏开关）。</summary>
        public event EventHandler SelectionModeChanged;

        /// <summary>右键「操作」里点了某一项后触发（按 Key 派发，语义由宿主决定）。</summary>
        public event EventHandler<ChatSelectionActionEventArgs> SelectionActionRequested;

        internal bool HasCheckedTurns => DataSource?.Turns.Any(t => t.Selected) == true;

        internal ChatMessageRow RowOf(ChatFlowItem item)
            => item != null && realized.TryGetValue(item, out var row) ? row : null;

        /// <summary>指针进入某行：显示它所在问答对末尾行的操作按钮（同一对的任意一行悬停都算）。
        /// 末尾行可能不在已实例化范围（长回答滚到中段），此时什么也不显示。</summary>
        internal void HoverRow(ChatMessageRow row)
        {
            var turn = row.Item?.Turn;
            if (turn == null) return;
            if (actionRow?.Item != null && ReferenceEquals(actionRow.Item.Turn, turn))
            {
                actionRow.ShowActions();
                return;
            }
            actionRow?.HideActions();
            actionRow = null;
            foreach (var (item, candidate) in realized)
            {
                if (item.IsPairEnd && ReferenceEquals(item.Turn, turn))
                {
                    actionRow = candidate;
                    break;
                }
            }
            actionRow?.ShowActions();
        }

        /// <summary>指针离开某行：同一问答对的操作按钮延时收起（留出挪到按钮上的时间）。</summary>
        internal void LeaveRow(ChatMessageRow row)
        {
            if (actionRow?.Item == null || !ReferenceEquals(actionRow.Item.Turn, row.Item?.Turn)) return;
            actionRow.ScheduleHideActions();
        }

        internal void ToggleSelectionMode()
        {
            ShowSelection = !ShowSelection;
            if (!ShowSelection) SelectTurns(_ => false);
            SelectionModeChanged?.Invoke(this, EventArgs.Empty);
        }

        internal void RaiseSelectionAction(string key)
        {
            if (!string.IsNullOrEmpty(key)) SelectionActionRequested?.Invoke(this, new ChatSelectionActionEventArgs(key));
        }

        internal void RequestUndo(ChatFlowItem item)
        {
            if (item != null) UndoRequested?.Invoke(this, new ChatFlowActionEventArgs(item.Turn));
        }

        internal void RequestCopy(ChatFlowItem item)
        {
            if (item != null) CopyRequested?.Invoke(this, new ChatFlowActionEventArgs(item.Turn));
        }

        internal void ShowChatMenu(ChatFlowItem item, Point screen) => ChatFlowMenu.Show(this, item, screen);

        /// <summary>调查卡提交（answers 为 key→value）。宿主负责持久化并回写 State/AnswerSummary。</summary>
        public event EventHandler<ChatSurveyEventArgs> SurveySubmitted;

        /// <summary>调查卡被跳过：收起，保留待答。</summary>
        public event EventHandler<ChatSurveyEventArgs> SurveySkipped;

        /// <summary>调查卡展开/收起（只有最近一条会保持展开）。</summary>
        public event EventHandler<ChatSurveyToggledEventArgs> SurveyToggled;

        /// <summary>设置嵌入对话流的调查卡；AnchorTurnIndex 决定插在哪一轮之后（-1 = 末尾）。</summary>
        public void SetSurveys(IEnumerable<ChatSurvey> value)
        {
            surveys.Clear();
            if (value != null) surveys.AddRange(value);
            if (heightCache.Count > 0) ClearHeights();
            RebuildItems();
        }

        public IReadOnlyList<ChatSurvey> Surveys => surveys;

        /// <summary>点了限流标签（只在限流中触发）：宿主弹「跳过限流 5/10/30 分钟」菜单。</summary>
        public event EventHandler ThinkingClicked;

        /// <summary>点了指示行右侧的「让他收尾」按钮。</summary>
        public event EventHandler ThinkingActionClicked;

        /// <summary>在「工作中…」胶囊上点右键：宿主弹催促/收尾菜单（限流时另加跳过限流）。</summary>
        public event EventHandler ThinkingMenuRequested;

        /// <summary>超阈值时在「工作中…」行右侧显示收尾按钮；false 收回。</summary>
        public void SetThinkingAction(bool visible)
        {
            if (thinkingAction == visible) return;
            thinkingAction = visible;
            foreach (var row in thinkingRows.Values) row.ActionVisible = visible;
        }

        /// <summary>收尾按钮的悬停说明（按钮只画图标，文字进 tooltip）。</summary>
        public void SetThinkingActionText(string text)
        {
            string next = text ?? "";
            if (string.Equals(thinkingActionText, next, StringComparison.Ordinal)) return;
            thinkingActionText = next;
            foreach (var row in thinkingRows.Values) row.ActionText = next;
        }

        /// <summary>「工作中…」胶囊后面的进度（「40 步 · 3 分钟」）；空 = 不显示。</summary>
        public void SetThinkingProgress(string text)
        {
            string next = text ?? "";
            if (string.Equals(thinkingProgress, next, StringComparison.Ordinal)) return;
            thinkingProgress = next;
            foreach (var row in thinkingRows.Values) row.Progress = next;
        }

        /// <summary>限流状态：把末尾「工作中…」指示行换成「限流中…」（换底色、带悬停提示），false 恢复。</summary>
        public void SetThinkingThrottle(bool active, string hint)
        {
            string next = hint ?? "";
            if (throttleActive == active && string.Equals(throttleHint, next, StringComparison.Ordinal)) return;
            throttleActive = active;
            throttleHint = next;
            foreach (var row in thinkingRows.Values)
            {
                row.Throttled = active;
                row.Hint = next;
            }
        }

        /// <summary>设置可点击导航条目（图标 + 标题）。</summary>
        public void SetLinks(IEnumerable<ChatLink> value)
        {
            links.Clear();
            if (value != null) links.AddRange(value);
            RebuildItems();
        }

        public event EventHandler<ChatLinkEventArgs> LinkActivated;

        private void OnCardSubmitted(ChatSurvey survey, Dictionary<string, string> answers)
        {
            survey.State = "answered";
            survey.AnswerSummary = answers.Count == 0
                ? "已提交"
                : string.Join(" · ", answers.Select(kv => kv.Value)).Trim();
            expandedSurveyId = null;
            SurveySubmitted?.Invoke(this, new ChatSurveyEventArgs(survey, answers));
            RebuildItems();
        }

        private void OnCardSkipped(ChatSurvey survey)
        {
            if (expandedSurveyId == survey.Id) expandedSurveyId = null;
            SurveySkipped?.Invoke(this, new ChatSurveyEventArgs(survey, null));
            RebuildItems();
        }

        private void OnCardToggled(ChatSurvey survey, bool expanded)
        {
            expandedSurveyId = expanded ? survey.Id : null;
            if (cardRows.Count > 0) { ClearHeights(); RequestRelayoutOfCards(); }
            SurveyToggled?.Invoke(this, new ChatSurveyToggledEventArgs(survey, expanded));
        }

        private void RequestRelayoutOfCards()
        {
            foreach (var item in items.Where(i => i.Kind == ChatFlowItemKind.Card).ToList())
                heightCache.Remove(item);
            RebuildSums();
            UpdateScrollbar();
            Relayout();
        }

        /// <summary>对话数据集；设置后控件全权负责展现与勾选操作。</summary>
        public ChatTurnBook DataSource { get; private set; }

        private bool showSelection;

        /// <summary>是否显示消息左侧勾选框；默认关闭，选择性保存时再开。</summary>
        [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
        public bool ShowSelection
        {
            get => showSelection;
            set
            {
                if (showSelection == value) return;
                showSelection = value;
                foreach (var row in realized.Values) row.ShowSelection = value;
            }
        }

        /// <summary>聊天正文字体；缩放时统一修改此属性。</summary>
        [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
        public Font ChatFont
        {
            get => chatFont;
            set
            {
                if (value == null) return;
                if (chatFont != null && !ReferenceEquals(chatFont, value))
                    chatFont.Dispose();
                chatFont = (Font)value.Clone();
                ClearHeights();
                foreach (var row in realized.Values.ToArray())
                    ReleaseRow(row);
                UpdateScrollAndLayout();
            }
        }

        /// <summary>是否自动跟随滚动到最新内容（用户向上翻阅时暂停，滚回底部后恢复）。</summary>
        [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
        /// <summary>空列表时的占位提示。</summary>
        public string PlaceholderText { get; set; } = "暂无对话";

        public bool AutoScrollToEnd
        {
            get => autoScrollToEnd;
            set
            {
                autoScrollToEnd = value;
                if (value) ScrollToEnd();
            }
        }

        /// <summary>
        /// 隐藏原生滚动条（窄模式用）：把滚动条宽度收成 0，透出聊天区底色，鼠标也点不到。
        /// 只改「画不画得出来」，不改 <see cref="vbar.Visible"/> 承载的「内容超一屏」语义：
        /// 滚轮滚动、跟随末尾、跳到末尾/顶部、刻度磁吸的判定全部照旧。
        /// </summary>
        [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
        public bool ScrollBarHidden
        {
            get => scrollBarHidden;
            set
            {
                if (scrollBarHidden == value) return;
                scrollBarHidden = value;
                ApplyScrollBarHidden();
            }
        }

        private void ApplyScrollBarHidden()
        {
            if (IsDisposed) return;
            if (scrollBarHidden)
            {
                if (scrollBarWidth <= 0)
                    scrollBarWidth = vbar.Width > 0 ? vbar.Width : SystemInformation.VerticalScrollBarWidth;
                vbar.Enabled = false;
                vbar.Dock = DockStyle.None;   // 停靠着的控件改宽度会被布局改回去
                vbar.Bounds = new Rectangle(0, 0, 0, 0);
            }
            else
            {
                vbar.Enabled = true;
                vbar.Dock = DockStyle.Right;
                if (scrollBarWidth > 0) vbar.Width = scrollBarWidth;
            }
            // 行宽变了（换行、高度全变）：按新宽度重新测一遍
            ClearHeights();
            foreach (var row in realized.Values.ToArray()) ReleaseRow(row);
            UpdateScrollAndLayout();
            UpdateJumpToEndButton();
            UpdateJumpToTopButton();
            Invalidate();
        }

        /// <summary>暂停渲染：会话页切走时只保留数据更新，不做布局、行绑定与 markdown 重排。
        /// 恢复时先回到底部，再按最新数据整表重建（流式输出随之继续）。</summary>
        [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
        public bool SuspendRendering
        {
            get => suspendRendering;
            set
            {
                if (suspendRendering == value) return;
                suspendRendering = value;
                if (value)
                {
                    // 页面切走：闪现节拍器跟着停，别在后台空转
                    flashPulse.Stop();
                    return;
                }
                // 暂停期间的尺寸变化不必再走一遍 debounce：下面 RebuildItems 直接按当前宽度重测
                resizeDebounce?.Stop();
                autoScrollToEnd = true;
                // 暂停期间攒下的整表重建/重排一次跑完：同样先纯文本出帧、markdown 延迟补齐，
                // 否则切回标签页/展开侧栏的第一帧要等全屏 markdown 渲染完才出现。
                PauseMarkdown();
                if (renderDirty)
                {
                    renderDirty = false;
                    streamingDirty = false;
                    RebuildItems();
                }
                else if (streamingDirty)
                {
                    // 后台只攒了正文增量（无轮次/分段增减）：就地更新末轮，不整表重建。
                    streamingDirty = false;
                    var last = DataSource?.Turns.LastOrDefault();
                    if (last != null) UpdateStreamingMessage(last, last.AssistantText, force: true);
                    else ScrollToEnd();
                }
                else ScrollToEnd();
                // 暂停期间停掉的节拍器：流式回合还在跑就重新起表（否则切回来尾部半行不跟着走）
                if (DataSource?.Turns.LastOrDefault()?.Streaming == true && !flashPulse.Enabled)
                    flashPulse.Start();
            }
        }

        public ChatFlowControl()
        {
            var styles = ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint;
            if (!DisableOwnDoubleBuffer) styles |= ControlStyles.OptimizedDoubleBuffer;   // 开/关自身双缓冲，供 WS_EX_COMPOSITED 场景实验
            SetStyle(styles, true);
            // 不要 ResizeRedraw：它让每个像素的 resize 都把整个聊天区重画一遍，
            // 2750x1290 的双缓冲位图就是 35MB/帧，拖动直接卡死。露出/收起的那一条由系统自己失效重画。
            BackColor = ChatTheme.Current?.Back ?? Color.WhiteSmoke;
            vbar.Dock = DockStyle.Right;
            vbar.ValueChanged += vbar_ValueChanged;
            Controls.Add(vbar);

            // 「跳到末尾」浮动按钮：用户手动滚离末尾时出现（底部居中），点了回末尾并恢复自动跟随
            jumpToEndButton = new JumpButton { Visible = false };
            jumpToEndButton.Click += (_, _) => JumpToEnd();
            Controls.Add(jumpToEndButton);
            jumpTip.SetToolTip(jumpToEndButton, "跳到末尾（回到最新内容并恢复自动跟随）；悬停可跳到后面任意一轮的开头");

            // 右上角浮动的「回到顶部」按钮：滚离顶部时出现，点了回到第一条
            jumpToTopButton = new JumpButton(up: true) { Visible = false };
            jumpToTopButton.Click += (_, _) => ScrollToTop();
            Controls.Add(jumpToTopButton);
            jumpTip.SetToolTip(jumpToTopButton, "回到顶部；悬停可跳到前面任意一轮的开头");

            // 顶部浮动的折叠头替身：长过程滚到看不见原折叠头时，用它就地折叠
            stickyThinking.Click += (_, _) => CollapseStickyThinking();
            Controls.Add(stickyThinking);

            // 首行宿主消息替身：第一条被滚出可见区后仍钉在顶部，点它回顶部展开/收起
            stickyHost.ActivateClicked += (_, _) => ActivateStickyHost();
            stickyHost.DismissClicked += (_, _) => DismissStickyHost();
            Controls.Add(stickyHost);
            jumpTip.SetToolTip(stickyHost, "点击展开/收起首行宿主消息；右侧 × 取消本次顶部冻结");

            // 拖动滚动条时的轮次刻度与预览浮窗（实现在 ChatFlowControl.ScrollTicks.cs）
            InitializeScrollTicks();
            // 两个浮动按钮的悬停菜单：列出该方向上的每一轮，点一行跳到那一轮开头
            InitializeJumpMenu();

            // 工具闪现区节拍器：只在流式回合跑（UpdateStreamingMessage 见到流式就起、收尾就停），
            // 免得每个聊天控件都挂一个空转计时器；宿主可用 FlashInterval 调速
            flashPulse.Tick += (_, _) => PulseFlash();
            markdownDelay.Tick += (_, _) =>
            {
                markdownDelay.Stop();
                if (MarkdownReady || IsDisposed) return;
                MarkdownReady = true;
                // 一屏行一次全补成 markdown 就是松手后那几秒白屏：交给节拍器每拍补一行，
                // 正文逐步出现，期间仍能滚动/输入（滚动走 PauseMarkdown，直接打断）。
                markdownPump.Start();
            };
            markdownPump.Tick += (_, _) => UpgradeMarkdownRows();

            ChatTheme.Changed += OnAppThemeChanged;
            MarkdownModeChanged += OnMarkdownModeChanged;
        }

        private readonly ToolTip jumpTip = new();

        /// <summary>
        /// 浮层统一底色：优先用主题的 MenuBack（与正文底色分开），否则按明暗方向推一档——
        /// 浅色主题（palette==null，正文近白）把浮层压暗成浅灰，深色主题把浮层提亮，
        /// 保证浮层与正文底色肉眼可辨（浅色下只提亮 0.08 时 245→246，几乎同色，边界不清）。
        /// 滚动概要浮窗与「跳到顶部/末尾」悬停菜单共用，避免各自配色与正文混淆。
        /// </summary>
        private Color PopupBackColor
        {
            get
            {
                var palette = ChatTheme.Current;
                if (palette != null && !palette.MenuBack.IsEmpty) return palette.MenuBack;
                return palette == null ? Darken(BackColor, 0.10) : Brighten(BackColor, 0.10);
            }
        }

        private static Color Brighten(Color color, double amount)
        {
            static int Lift(int c, double a) => (int)Math.Round(c + (255 - c) * a);
            return Color.FromArgb(Lift(color.R, amount), Lift(color.G, amount), Lift(color.B, amount));
        }

        private static Color Darken(Color color, double amount)
        {
            static int Sink(int c, double a) => (int)Math.Round(c * (1 - a));
            return Color.FromArgb(Sink(color.R, amount), Sink(color.G, amount), Sink(color.B, amount));
        }

        /// <summary>是否处于内容末尾（滚动条不可见=内容不足一屏，也算末尾）。</summary>
        private bool IsAtEnd => !vbar.Visible || vbar.Value >= MaxScrollValue;

        /// <summary>当前是否已在内容末尾（滚动跟随/「跳到末尾」按钮的判定条件）。</summary>
        public bool AtEnd => IsAtEnd;

        /// <summary>程序内部改滚动值：不算「用户拖动」，不改变自动跟随状态。
        /// 必须按 MaxValue 上限钳制：控件尚未布局时（高度≈0）LargeChange 只有下限 10，
        /// 直接写 totalHeight-viewH 会越过 ScrollBar 允许的最大值并抛 ArgumentOutOfRangeException。</summary>
        private void SetScrollValueInternal(int value)
        {
            settingScrollInternally = true;
            try { vbar.Value = Math.Clamp(value, vbar.Minimum, Math.Max(vbar.Minimum, vbar.Maximum - vbar.LargeChange + 1)); }
            finally { settingScrollInternally = false; }
        }

        /// <summary>滚动值变化：非程序设置（用户拖滚动条/滚轮）时按是否在末尾决定自动跟随；并刷新浮动按钮。</summary>
        private void vbar_ValueChanged(object sender, EventArgs e)
        {
            if (updatingBar) return;   // UpdateScrollbar 内部改范围触发的回调：不重排、不改跟随状态
            if (!settingScrollInternally)
            {
                autoScrollToEnd = IsAtEnd;
                HideJumpMenu();   // 用户自己滚了：挂着的菜单不再对应当前位置
                HideToolPopup();
                // 滑块靠近某轮刻线时贴上去；贴住后由递归进来的这次回调负责重排，这里直接交回
                if (ApplyScrollMagnet()) return;
                PauseMarkdown();   // 用户正在翻历史：先按纯文本排，停稳后再补 markdown
            }
            Relayout();
            UpdateJumpToEndButton();
            UpdateScrollDragVisuals();
        }

        /// <summary>「跳到末尾」：恢复自动跟随、按真实渲染重测一遍可见行高，再滚到底。</summary>
        private void JumpToEnd()
        {
            HideJumpMenu();
            RemeasureLayout();   // 末尾正文常留着「量在渲染完成前」的偏小高度，滚到底前补一次
            ScrollToEnd();
            UpdateJumpToEndButton();
        }

        /// <summary>按当前滚动位置显隐并定位浮动按钮（用户滚离末尾、跟随已暂停时才显示）。
        /// 不能按「当前不在末尾」判：流式正文每拍都在长，跟随滚到底之后的几毫秒里也「不在末尾」，
        /// 按钮会一闪一闪地出现；而按钮一旦出现就意味着「用户正在读，别再滚」，所以只认跟随状态。</summary>
        private void UpdateJumpToEndButton()
        {
            if (jumpToEndButton == null || IsDisposed) return;
            bool show = vbar.Visible && !autoScrollToEnd;
            if (jumpToEndButton.Visible != show) jumpToEndButton.Visible = show;
            if (show) LayoutJumpToEndButton();
        }

        /// <summary>浮动按钮定位：内容区水平居中、距底 10px；置顶避免被虚拟化行盖住。</summary>
        private void LayoutJumpToEndButton()
        {
            if (jumpToEndButton == null || !jumpToEndButton.Visible) return;
            int contentW = Math.Max(1, ClientSize.Width - (vbar.Visible ? vbar.Width : 0));
            int x = Math.Max(0, (contentW - jumpToEndButton.Width) / 2);
            int y = Math.Max(0, ClientSize.Height - jumpToEndButton.Height - 10);
            jumpToEndButton.Location = new Point(x, y);
            jumpToEndButton.BringToFront();
            if (jumpMenu.Visible) LayoutJumpMenu();   // 按钮挪了，挂着的菜单跟着挪
        }

        /// <summary>按当前滚动位置显隐并定位「回到顶部」按钮（滚离顶部才显示）。</summary>
        private void UpdateJumpToTopButton()
        {
            if (jumpToTopButton == null || IsDisposed) return;
            bool show = vbar.Visible && vbar.Value > vbar.Minimum;
            if (jumpToTopButton.Visible != show) jumpToTopButton.Visible = show;
            if (show) LayoutJumpToTopButton();
        }

        /// <summary>「回到顶部」定位：右上角，躲开顶部的折叠头替身条。</summary>
        private void LayoutJumpToTopButton()
        {
            if (jumpToTopButton == null || !jumpToTopButton.Visible) return;
            int contentW = Math.Max(1, ClientSize.Width - (vbar.Visible ? vbar.Width : 0));
            int x = Math.Max(0, contentW - jumpToTopButton.Width - Dip(10));
            int y = Dip(4);
            if (stickyThinking != null && stickyThinking.Visible) y = stickyThinking.Bottom + Dip(4);
            else if (stickyHost != null && stickyHost.Visible) y = stickyHost.Bottom + Dip(4);
            jumpToTopButton.Location = new Point(x, y);
            jumpToTopButton.BringToFront();
            if (jumpMenu.Visible) LayoutJumpMenu();   // 按钮挪了（替身条让位），挂着的菜单跟着挪
        }

        private int Dip(int value) => (int)Math.Round(value * DeviceDpi / 96.0);

        /// <summary>顶部折叠头替身：找出「折叠头已滚出视口、但这一块还盖着视口顶部」的最后一个展开块。
        /// 多个块叠着滚过去时取最靠下的那个 —— 用户正看的就是它。</summary>
        private ChatFlowItem FindStickyTarget(int viewTop)
        {
            ChatFlowItem target = null;
            if (prefixSum.Length < items.Count + 1) return null;
            for (int i = 0; i < items.Count; i++)
            {
                var item = items[i];
                if (item.Kind != ChatFlowItemKind.Assistant) continue;
                if (item.ThinkingText == null || item.IsThinkingContinuation || !item.ThinkingExpanded) continue;
                int headerY = prefixSum[i] + Dip((ChatMessageRow.HasTopPad(item) ? ChatMessageRow.MessageTopPad : 0) + 2);
                // 长过程会被拆成多片（只有第一片有折叠头）：块的底部要算到同一轮的最后一片
                int last = i;
                while (last + 1 < items.Count && ReferenceEquals(BlockTurnOf(items[last + 1]), BlockTurnOf(item))) last++;
                if (headerY >= viewTop || prefixSum[last + 1] <= viewTop) continue;
                target = item;
            }
            return target;
        }

        /// <summary>按当前滚动位置显隐并定位顶部替身条：文案、字体、水平位置、行高都与原折叠头一致。</summary>
        private void UpdateStickyThinking()
        {
            if (stickyThinking == null || IsDisposed) return;
            int viewTop = vbar.Visible ? vbar.Value : 0;
            stickyTarget = FindStickyTarget(viewTop);
            if (stickyTarget == null)
            {
                if (stickyThinking.Visible) stickyThinking.Visible = false;
            }
            else
            {
                stickyThinking.Text = "▼ " + stickyTarget.ThinkingHeaderText + "（点击折叠）";
                stickyThinking.ForeColor = ChatTheme.Current?.ForeDim ?? Color.Gray;
                stickyThinking.BackColor = BackColor;   // 不透明：盖住下面的正文
                int contentW = Math.Max(1, ClientSize.Width - (vbar.Visible ? vbar.Width : 0));
                // 整行铺满（左侧不留缝），文字仍与行内折叠头的 x 对齐
                stickyThinking.TextIndent = Dip(ChatMessageRow.MessageTopPad);
                stickyThinking.Bounds = new Rectangle(0, 0, contentW, Dip(ChatMessageRow.ThinkingHeaderH));
                if (!stickyThinking.Visible) stickyThinking.Visible = true;
                stickyThinking.Invalidate();
                stickyThinking.BringToFront();
            }
            UpdateStickyHost(viewTop);
            UpdateJumpToTopButton();   // 顶部按钮让开替身条
        }

        /// <summary>首行宿主消息替身：第一条被滚出视口后仍钉在顶部；有思维区替身时让位。</summary>
        private void UpdateStickyHost(int viewTop)
        {
            if (stickyHost == null || IsDisposed) return;
            var item = items.Count > 0 && items[0].Notice ? items[0] : null;
            int headerY = Dip(2);   // 宿主提示行没有顶部留白，折叠头从行顶 +2 起步
            if (viewTop <= headerY) stickyHostDismissed = false;
            bool show = item != null && stickyTarget == null && !stickyHostDismissed
                && vbar.Visible && viewTop > headerY;
            if (!show)
            {
                stickyHostTarget = null;
                if (stickyHost.Visible) stickyHost.Visible = false;
                return;
            }

            stickyHostTarget = item;
            bool expanded = item.ThinkingExpanded;
            stickyHost.Text = (expanded ? "▼ " : "▶ ") + item.ThinkingHeaderText
                + (expanded ? "（点击折叠）" : "（点击展开）");
            if (ChatMessageRow.NoticeRowBackColor(item) is { } back)
            {
                stickyHost.BackColor = back;
                stickyHost.ForeColor = ChatMessageRow.NoticeTextColor(back);
            }
            else
            {
                stickyHost.BackColor = BackColor;
                stickyHost.ForeColor = ChatTheme.Current?.ForeDim ?? Color.Gray;
            }
            int contentW = Math.Max(1, ClientSize.Width - (vbar.Visible ? vbar.Width : 0));
            stickyHost.TextIndent = Dip(ChatMessageRow.MessageTopPad);
            stickyHost.Bounds = new Rectangle(0, 0, contentW, Dip(ChatMessageRow.ThinkingHeaderH));
            if (!stickyHost.Visible) stickyHost.Visible = true;
            stickyHost.Invalidate();
            stickyHost.BringToFront();
        }

        /// <summary>点首行替身条：回会话顶部并展开/收起那条宿主消息。</summary>
        internal void ActivateStickyHost()
        {
            var item = stickyHostTarget;
            if (item?.Turn == null) return;
            autoScrollToEnd = false;
            item.ToggleThinking();
            DataSource?.RaiseChanged();   // → RebuildItems：按新展开状态重排
            if (vbar.Visible) SetScrollValueInternal(vbar.Minimum);
            Relayout();
            UpdateJumpToEndButton();
            UpdateJumpToTopButton();
        }

        /// <summary>点首行替身条右侧的取消按钮：本次滚离顶部期间不再冻结（滚回顶部后复位）。</summary>
        internal void DismissStickyHost()
        {
            stickyHostDismissed = true;
            stickyHostTarget = null;
            if (stickyHost.Visible) stickyHost.Visible = false;
            UpdateJumpToTopButton();
        }

        /// <summary>点替身条：折叠该块，并把视口滚回原折叠头处（折叠头贴住顶部），替身随即隐藏。</summary>
        private void CollapseStickyThinking()
        {
            var item = stickyTarget;
            if (item?.Turn == null) return;
            // 只收起点中的这一段：分段之后整轮共用一个开关会连累别的折叠区
            thinkingTouched.Add((item.Turn, item.Phase));
            if (item.ThinkingExpanded) item.ToggleThinking();
            autoScrollToEnd = false;
            DataSource?.RaiseChanged();   // → RebuildItems：行高与条目全量重建
            int idx = item != null ? items.IndexOf(item) : -1;
            if (idx >= 0 && vbar.Visible)
                SetScrollValueInternal(Math.Min(prefixSum[idx], MaxScrollValue));
            Relayout();
            UpdateJumpToEndButton();
            UpdateStickyThinking();
        }

        /// <summary>主题切换：底色换调色板、按新调色板重建聊天样式并重绑所有已实现行（行内配色/正文样式都在 Bind 里）。</summary>
        private void OnAppThemeChanged()
        {
            BackColor = ChatTheme.Current?.Back ?? Color.WhiteSmoke;
            ChatTextStyler.EnsureStyles();
            foreach (var row in realized.Values)
            {
                row.InvalidateBindCache();   // 颜色来自样式：文本没变也要重上一次
                row.Bind(row.Item, chatFont, RowTextWidth);
            }
            Relayout();
            jumpToEndButton?.Invalidate();
            jumpToTopButton?.Invalidate();
            stickyThinking?.Invalidate();
            stickyHost?.Invalidate();
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing) ChatTheme.Changed -= OnAppThemeChanged;
            if (disposing) MarkdownModeChanged -= OnMarkdownModeChanged;
            if (disposing) HideToolPopup();
            if (disposing) { markdownDelay.Dispose(); markdownPump.Dispose(); }
            if (disposing) scrollDragIdle.Dispose();
            if (disposing) flashPulse.Dispose();
            if (disposing) jumpHoverPoll.Dispose();   // 悬停菜单的轮询：控件销毁就停
            base.Dispose(disposing);
        }

        /// <summary>WS_EX_COMPOSITED：把子行控件合成到离屏缓冲再整块贴出，
        /// 消除虚拟化行“释放/复用/移动”时子控件重绘造成的闪烁（含影响其它窗体的刷新风暴）。
        /// 2026-12-19 实测：去掉后行复用抖动回归（虚拟化行搬移时子控件逐帧重绘），必须保留。</summary>
        protected override CreateParams CreateParams
        {
            get
            {
                var cp = base.CreateParams;
                cp.ExStyle |= 0x02000000; // WS_EX_COMPOSITED
                return cp;
            }
        }

        #region 数据绑定

        /// <summary>绑定数据集并全量刷新（勾选状态在 ChatTurn 对象上，天然保留）。</summary>
        public void Bind(ChatTurnBook book)
        {
            if (DataSource != null)
                DataSource.TurnChanged -= OnTurnChanged;
            DataSource = book;
            stickyHostDismissed = false;
            if (DataSource != null)
                DataSource.TurnChanged += OnTurnChanged;
            RebuildItems();
        }

        private void OnTurnChanged(object sender, EventArgs e) => RebuildItems();

        /// <summary>单条消息渲染上限（字符）：超过即按行边界拆片。
        /// 依据：Win32 子窗口定位在约 ±32767 像素处被钳制，一条几十万像素高的行会永久挡住末尾内容。</summary>
        internal const int MaxItemChars = 10_000;

        internal static List<string> SplitLongText(string text)
        {
            var parts = new List<string>();
            if (string.IsNullOrEmpty(text)) { parts.Add(""); return parts; }

            // 行首位置 + 该行是否在 ``` 围栏内。只在这些位置断开，分片里的围栏才能自己配平；
            // 否则下一片会从代码块中间开始，围栏错位后被当成新的代码块，正文被染色/多出折叠区。
            var lineStarts = new List<(int Pos, bool Inside)>();
            bool inFence = false;
            for (int i = 0; i < text.Length; i++)
            {
                if (i == 0 || text[i - 1] == '\n')
                {
                    lineStarts.Add((i, inFence));
                    if (i + 2 < text.Length && text[i] == '`' && text[i + 1] == '`' && text[i + 2] == '`')
                        inFence = !inFence;
                }
            }

            int start = 0;
            string carry = "";   // 上一片在围栏内硬断时补的闭合围栏；这一片开头要重新打开
            while (start < text.Length)
            {
                int budget = MaxItemChars - carry.Length;
                if (text.Length - start <= budget)
                {
                    parts.Add(carry + text[start..]);
                    break;
                }

                int limit = start + budget;
                int split = SafeSplitBefore(lineStarts, start, limit);
                if (split > start + budget / 2)
                {
                    parts.Add(carry + text[start..split]);
                    carry = "";
                    start = split;
                    continue;
                }

                // 整窗都在同一个围栏里（超长代码块）：就地断，末尾补闭合、下一片开头补开局，
                // 两片各自是合法代码块；否则后半段的围栏配对会整体错位。
                int nl = text.LastIndexOf('\n', limit - 1, budget);
                int cut = nl > start + budget / 2 ? nl + 1 : limit;
                bool inside = InsideFence(lineStarts, cut);
                parts.Add(carry + text[start..cut] + (inside ? (cut > 0 && text[cut - 1] == '\n' ? "```\n" : "\n```\n") : ""));
                carry = inside ? "```\n" : "";
                start = cut;
            }
            return parts;
        }

        /// <summary>窗口内最后一个「围栏外」的行首位置；没有返回 -1。</summary>
        private static int SafeSplitBefore(List<(int Pos, bool Inside)> lineStarts, int start, int limit)
        {
            int lo = 0, hi = lineStarts.Count - 1, best = -1;
            while (lo <= hi)
            {
                int mid = (lo + hi) / 2;
                if (lineStarts[mid].Pos <= limit) { best = mid; lo = mid + 1; }
                else hi = mid - 1;
            }
            for (int i = best; i >= 0; i--)
            {
                if (lineStarts[i].Pos <= start) break;
                if (!lineStarts[i].Inside) return lineStarts[i].Pos;
            }
            return -1;
        }

        private static bool InsideFence(List<(int Pos, bool Inside)> lineStarts, int offset)
        {
            int lo = 0, hi = lineStarts.Count - 1, best = 0;
            while (lo <= hi)
            {
                int mid = (lo + hi) / 2;
                if (lineStarts[mid].Pos <= offset) { best = mid; lo = mid + 1; }
                else hi = mid - 1;
            }
            return lineStarts.Count > 0 && lineStarts[best].Inside;
        }

        /// <summary>加一条助手条（phase=-1 表示不分段，按整轮显示）。返回实际加进去的最后一片；
        /// 流式空占位返回 null（不加条目，位置留给末尾指示行）。</summary>
        private ChatFlowItem AddAssistantPiece(ChatTurn turn, int phase)
        {
            var message = new ChatFlowItem(turn, ChatFlowItemKind.Assistant) { Phase = phase };
            string answer = message.Text;
            string thinking = message.ThinkingText;
            // 正文与思考区都没有：不占位（流式中把位置留给末尾指示行；已收尾的空轮次如被「立即」
            // 消息顶替的，也不该留一条空白助手条）
            if (answer.Length == 0 && thinking == null)
                return null;

            if (thinking != null && thinking.Length > MaxItemChars && message.ThinkingExpanded)
            {
                // 展开的长思维链按行拆片：单片仍远低于整行高度上限（Win32 把控件位置钳在 ±32767），
                // 这样展开后不需要内部滚动条。后续分片不再显示折叠头，答复挂在最后一片。
                // 流式期间同样要切：不切的话一条会涨成几万像素高，整行定位触发 ±32767 钳位，
                // 重排校正再也收敛不了（界面表现为卡死）。
                var parts = SplitLongText(thinking);
                ChatFlowItem last = null;
                for (int i = 0; i < parts.Count; i++)
                {
                    ChatFlowItem piece = i == 0
                        ? message
                        : new ChatFlowItem(turn, ChatFlowItemKind.Assistant)
                        {
                            IsContinuation = true,
                            IsThinkingContinuation = true,
                            Phase = phase
                        };
                    piece.ThinkingOverride = parts[i];
                    piece.TextOverride = i == parts.Count - 1 ? answer : "";
                    items.Add(piece);
                    last = piece;
                }
                return last;
            }

            if (answer.Length > MaxItemChars)
            {
                // 单条太高会撞 Win32 的 32767 像素定位上限（控件 Y 被钳到 -32768），
                // 表现为滚到底也看不到末尾内容；按行边界拆成多片，每片都远低于上限。
                // 流式期间也要切，理由同上（一行涨太高会让重排校正循环收敛不了）。
                var parts = SplitLongText(answer);
                ChatFlowItem last = null;
                for (int p = 0; p < parts.Count; p++)
                {
                    ChatFlowItem piece = p == 0
                        ? message
                        : new ChatFlowItem(turn, ChatFlowItemKind.Assistant) { IsContinuation = true, Phase = phase };
                    piece.TextOverride = parts[p];
                    items.Add(piece);
                    last = piece;
                }
                return last;
            }

            items.Add(message);
            return message;
        }

        /// <summary>宿主说明块单独成一条（复用协作提示的折叠与淡黄底）：不挂在真实轮次上，
        /// 选中/撤回/回滚不会把它当成用户发过的话。</summary>
        private static ChatTurn HostTurn(ChatTurn turn) => new()
        {
            User = new ChatMessage("user", turn.HostPrefix),
            Notice = true,
            NoticeKind = "host",
            ThinkingExpanded = turn.ThinkingExpanded
        };

        /// <summary>轮内的宿主消息（后台回调）单独成一条，样式与宿主提示一致。</summary>
        internal static ChatTurn NoteTurn(ChatTurn turn, ChatNote note)
        {
            // 缓存那一轮：重建后点开的回调不会又收回去（与 HostTurn 同一口径）
            string key = note.Text ?? "";
            if (turn.NoteViews.TryGetValue(key, out var view)) return view;
            return turn.NoteViews[key] = new ChatTurn
            {
                User = new ChatMessage("user", key),
                Notice = true,
                NoticeKind = string.IsNullOrWhiteSpace(note.Kind) ? "background" : note.Kind,
                IsNote = true,
                NoteOwner = turn
            };
        }

        /// <summary>每条宿主消息 / 图片行该排在哪个分段之后：-1 = 整轮末尾（无步号 / 旧记录），-2 = 所有分段之前（开轮就插进来的），
        /// 其余 = 该分段下标。判据是插入时这一轮已经开始的模型请求数 <see cref="ChatNote.Step"/>：
        /// 排在「起点不晚于它的最后那一段」之后（那一刻已经有内容的分段都算在它前面）。</summary>
        internal static int[] NoteAnchors(ChatTurn turn)
        {
            var notes = turn?.Notes;
            if (notes == null || notes.Count == 0) return [];
            var phases = turn?.Phases ?? [];
            return notes.Select(n => PhaseAnchorOf(phases, n?.Step)).ToArray();
        }

        /// <summary>图片行按各自步锚点落到对应分段之后；无步号 / 旧记录排在整轮末尾。</summary>
        internal static int[] ImageRowAnchors(ChatTurn turn)
        {
            var rows = turn?.ImageRows;
            if (rows == null || rows.Count == 0) return [];
            var phases = turn?.Phases ?? [];
            return rows.Select(r => PhaseAnchorOf(phases, r?.Step)).ToArray();
        }

        private static int PhaseAnchorOf(IReadOnlyList<(int Step, int StepSpan, string Thinking, string Answer)> phases, int? step)
        {
            // 至少有一个分段带真实步号才按步锚定：旧记录/纯推理轮全为 0，只能放整轮末尾。
            // 按轮分段现在也携带锚点步号（StepSpan=0 仅表示界面不标步号），因此同样能命中这里。
            bool hasAnchor = false;
            for (int p = 0; p < phases.Count; p++)
                if (phases[p].Step > 0) { hasAnchor = true; break; }
            // 带步锚点的内容落在对应步之后；只有没有步号或旧记录才放整轮末尾
            if (step is not { } s || !hasAnchor) return -1;
            int phaseIdx = -2;   // 第 0 步（还没发过请求）就插进来的：排在最前面
            for (int p = 0; p < phases.Count; p++)
            {
                int start = phases[p].Step;
                if (start <= 0 || start > s) break;
                phaseIdx = p;
            }
            return phaseIdx;
        }

        private void RebuildItems()
        {
            if (suspendRendering) { renderDirty = true; return; }
            // 重建会换掉全部条目对象并清空高度缓存：先记住视口顶部是哪一轮，重建后钉回去。
            // 否则用户往上翻历史时，任何一次刷新（流式增量、宿主整表刷新）都会按估算重排，
            // 把眼前的正文弹到别处（用户侧表现：一拖滚动条就弹回某一行、开头文字选不住）。
            var anchor = !autoScrollToEnd ? CaptureTurnAnchor() : null;
            var carried = CarryHeights();
            items.Clear();
            ClearHeights();
            InvalidateScrollTicks();
            if (DataSource != null)
            {
                int index = 0;
                foreach (var turn in DataSource.Turns)
                {
                    ChatFlowItem lastMessage = null;
                    if (turn.User != null)
                    {
                        // 宿主说明块单独成一条：复用协作提示的折叠与淡黄底，正文只留用户自己写的那段
                        if (!string.IsNullOrEmpty(turn.HostPrefix))
                        {
                            // 缓存那一轮：重建后点开的说明块不会又收回去
                            if (turn.HostView == null
                                || !string.Equals(turn.HostView.UserText, turn.HostPrefix, StringComparison.Ordinal))
                                turn.HostView = HostTurn(turn);
                            items.Add(new ChatFlowItem(turn.HostView, ChatFlowItemKind.User));
                        }
                        lastMessage = new ChatFlowItem(turn, ChatFlowItemKind.User);
                        items.Add(lastMessage);
                    }
                    // 流式回合：正文/思考一有内容才出助手条；两者都没有时不占位，把位置留给末尾指示行
                    if (turn.Assistant != null || turn.Streaming)
                    {
                        // 有分段就一段一条：正文之后的新思维因此落到新的折叠区、排在正文下面；旧数据退回整轮一条
                        if (turn.Phases.Count > 0)
                        {
                            // 轮内宿主消息（后台回调）按插入时的步号插在对应分段之后：新步不断在上面产生，
                            // 回调全堆到整轮末尾会与发生顺序错位（用户不知它插在哪一步）。
                            int[] anchors = NoteAnchors(turn);
                            var notes = turn.Notes ?? [];
                            int[] pictureAnchors = ImageRowAnchors(turn);
                            var pictures = turn.ImageRows ?? [];
                            // 开轮时（还一步都没走）就插进来的宿主消息/图片行排在第一段之前
                            for (int n = 0; n < notes.Count; n++)
                                if (anchors[n] == -2)
                                    items.Add(new ChatFlowItem(NoteTurn(turn, notes[n]), ChatFlowItemKind.User));
                            for (int r = 0; r < pictures.Count; r++)
                                if (pictureAnchors[r] == -2 && pictures[r]?.Paths?.Count > 0)
                                    items.Add(new ChatFlowItem(turn, ChatFlowItemKind.Picture) { ImageRow = pictures[r] });
                            ChatFlowItem last = null;
                            for (int p = 0; p < turn.Phases.Count; p++)
                            {
                                last = AddAssistantPiece(turn, p) ?? last;
                                for (int n = 0; n < notes.Count; n++)
                                    if (anchors[n] == p)
                                        items.Add(new ChatFlowItem(NoteTurn(turn, notes[n]), ChatFlowItemKind.User));
                                for (int r = 0; r < pictures.Count; r++)
                                    if (pictureAnchors[r] == p && pictures[r]?.Paths?.Count > 0)
                                    {
                                        var picture = new ChatFlowItem(turn, ChatFlowItemKind.Picture) { ImageRow = pictures[r] };
                                        items.Add(picture);
                                        last = picture;
                                    }
                            }
                            if (last != null) lastMessage = last;
                        }
                        else lastMessage = AddAssistantPiece(turn, -1) ?? lastMessage;
                    }
                    // 旧数据/无步锚点的图片行仍排在整轮答复之后
                    if (turn.ImageRows != null)
                    {
                        int[] pictureAnchors = turn.Phases.Count > 0 ? ImageRowAnchors(turn) : null;
                        for (int r = 0; r < turn.ImageRows.Count; r++)
                        {
                            var imageRow = turn.ImageRows[r];
                            if ((pictureAnchors == null || pictureAnchors[r] == -1)
                                && imageRow?.Paths != null && imageRow.Paths.Count > 0)
                            {
                                var picture = new ChatFlowItem(turn, ChatFlowItemKind.Picture) { ImageRow = imageRow };
                                items.Add(picture);
                                lastMessage = picture;
                            }
                        }
                    }
                    if (lastMessage != null) lastMessage.IsPairEnd = true;
                    // 没有步锚点的宿主消息（上下文压缩摘要 / 旧记录 / 按轮分段）仍放在整轮答复之后：
                    // 压缩摘要要落在被压缩的内容下方
                    {
                        int[] anchors = turn.Phases.Count > 0 ? NoteAnchors(turn) : null;
                        var notes = turn.Notes ?? [];
                        for (int n = 0; n < notes.Count; n++)
                            if (anchors == null || anchors[n] == -1)
                                items.Add(new ChatFlowItem(NoteTurn(turn, notes[n]), ChatFlowItemKind.User));
                    }

                    foreach (var survey in surveys.Where(s => s.AnchorTurnIndex == index))
                        items.Add(new ChatFlowItem(turn, ChatFlowItemKind.Card) { Survey = survey });
                    foreach (var link in links.Where(l => l.AnchorTurnIndex == index))
                        items.Add(new ChatFlowItem(turn, ChatFlowItemKind.Link) { Link = link });
                    index++;
                }
                foreach (var survey in surveys.Where(s => s.AnchorTurnIndex < 0 || s.AnchorTurnIndex >= index))
                    items.Add(new ChatFlowItem(DataSource.Turns.LastOrDefault(), ChatFlowItemKind.Card) { Survey = survey });
                foreach (var link in links.Where(l => l.AnchorTurnIndex < 0 || l.AnchorTurnIndex >= index))
                    items.Add(new ChatFlowItem(DataSource.Turns.LastOrDefault(), ChatFlowItemKind.Link) { Link = link });

                // 执行进行中：末尾常驻「工作中…」指示行（正文已出字也保留，后台等待时用户仍能看到状态）；执行结束移除
                var streamingTurn = DataSource.Turns.LastOrDefault();
                if (streamingTurn?.Streaming == true)
                    items.Add(new ChatFlowItem(streamingTurn, ChatFlowItemKind.Thinking));
            }

            var keys = ItemKeys(items);
            ApplyCarriedHeights(carried, keys);
            UpdateScrollAndLayout();
            CaptureHeightTexts(keys);
            if (anchor is { } a) RestoreTurnAnchor(a);
            if (autoScrollToEnd) ScrollToEnd();
        }

        /// <summary>
        /// 结构重建时沿用未变化条目的行高：大会话每来一条新消息（宿主提示、协作汇报）都会整表重建，
        /// 若把全部高度作废，<see cref="EstimateItem"/> 会逐字符重估全部历史正文的行数——
        /// 实测一次 1s 以上，正好卡住用户正在打字的输入框。
        /// 只搬「上次重建以来正文、思考区、展开态都没变」的条目；流式那一轮正文还在长，必须重估。
        /// </summary>
        private Dictionary<(ChatTurn, ChatFlowItemKind, int, bool, int), (int Height, bool Measured)>
            CarryHeights()
        {
            var carried = new Dictionary<(ChatTurn, ChatFlowItemKind, int, bool, int), (int Height, bool Measured)>(items.Count);
            var keys = ItemKeys(items);
            for (int i = 0; i < items.Count; i++)
            {
                var item = items[i];
                if (item.Turn == null || item.Turn.Streaming) continue;
                if (!heightCache.TryGetValue(item, out int height) || height <= 0) continue;
                if (!heightTexts.TryGetValue(keys[i], out var prev)) continue;
                // 内容或展开态变了，旧高度不再成立：留给估算按新内容重算
                if (!string.Equals(prev.Text, item.Text, StringComparison.Ordinal)
                    || !string.Equals(prev.Thinking, item.ThinkingText, StringComparison.Ordinal)
                    || prev.Expanded != item.ThinkingExpanded) continue;
                carried[keys[i]] = (height, measuredItems.Contains(item));
            }
            return carried;
        }

        /// <summary>条目的跨重建身份：同一轮、同一种条目、同一分段与续片序号（长正文拆出的多个续片序号不同）。</summary>
        private static List<(ChatTurn, ChatFlowItemKind, int, bool, int)> ItemKeys(List<ChatFlowItem> list)
        {
            var seen = new Dictionary<(ChatTurn, ChatFlowItemKind, int, bool), int>();
            var keys = new List<(ChatTurn, ChatFlowItemKind, int, bool, int)>(list.Count);
            foreach (var item in list)
            {
                var k = (item.Turn, item.Kind, item.Phase, item.IsContinuation);
                int ordinal = seen.TryGetValue(k, out int n) ? n : 0;
                seen[k] = ordinal + 1;
                keys.Add((item.Turn, item.Kind, item.Phase, item.IsContinuation, ordinal));
            }
            return keys;
        }

        private void ApplyCarriedHeights(
            Dictionary<(ChatTurn, ChatFlowItemKind, int, bool, int), (int Height, bool Measured)> carried,
            List<(ChatTurn, ChatFlowItemKind, int, bool, int)> keys)
        {
            if (carried.Count == 0) return;
            for (int i = 0; i < items.Count; i++)
            {
                if (!carried.TryGetValue(keys[i], out var old)) continue;
                heightCache[items[i]] = old.Height;
                if (old.Measured) measuredItems.Add(items[i]);
            }
        }

        private void CaptureHeightTexts(List<(ChatTurn, ChatFlowItemKind, int, bool, int)> keys)
        {
            var next = new Dictionary<(ChatTurn, ChatFlowItemKind, int, bool, int), (string Text, string Thinking, bool Expanded)>(items.Count);
            for (int i = 0; i < items.Count; i++)
            {
                var item = items[i];
                if (item.Turn == null || item.Turn.Streaming) continue;
                next[keys[i]] = (item.Text, item.ThinkingText, item.ThinkingExpanded);
            }
            heightTexts = next;
        }

        /// <summary>视口顶部所在的轮，以及轮顶到视口顶的像素偏移。
        /// 必须按整轮算：长回答会被切成多个分片，只按单片算、还原时又会落到第一片上，
        /// 视口就被拽回这一轮的开头。偏移必须是像素而不是比例：比例会随这一轮变高
        /// （流式正文一直在长）不断变大，用户停在末尾上方阅读时文字会被一路推着滚。</summary>
        private (ChatTurn Turn, int Offset)? CaptureTurnAnchor()
        {
            if (!vbar.Visible || items.Count == 0 || prefixSum.Length < items.Count + 1) return null;
            int idx = Math.Min(FindFirstIndexAt(vbar.Value), items.Count - 1);
            if (idx < 0) return null;
            var turn = BlockTurnOf(items[idx]);
            if (turn == null) return null;

            int start = TurnBlockStart(idx);
            return (turn, Math.Max(0, vbar.Value - prefixSum[start]));
        }

        private void RestoreTurnAnchor((ChatTurn Turn, int Offset) anchor)
        {
            int idx = items.FindIndex(i => ReferenceEquals(BlockTurnOf(i), anchor.Turn));
            if (idx < 0)
            {
                Relayout();
                return;
            }
            int start = TurnBlockStart(idx);
            int end = TurnBlockEnd(start);
            // 偏移落在轮内：这一轮变矮（折叠/估算收紧）时不出轮，也不越过末尾
            int target = Math.Min(prefixSum[end + 1], prefixSum[start] + anchor.Offset);
            SetScrollValueInternal(Math.Min(MaxScrollValue, target));
            Relayout();
        }

        /// <summary>同一轮的条目是连续的（用户行 / 正文各分片 / 卡片 / 链接），取整段的范围。
        /// 轮内宿主消息条目的 Turn 是替身，按它的 <see cref="ChatTurn.NoteOwner"/> 归到父轮。</summary>
        private int TurnBlockStart(int idx)
        {
            var turn = BlockTurnOf(items[idx]);
            while (idx > 0 && ReferenceEquals(BlockTurnOf(items[idx - 1]), turn)) idx--;
            return idx;
        }

        private int TurnBlockEnd(int idx)
        {
            var turn = BlockTurnOf(items[idx]);
            while (idx + 1 < items.Count && ReferenceEquals(BlockTurnOf(items[idx + 1]), turn)) idx++;
            return idx;
        }

        /// <summary>同一轮的条目属于哪一轮的块：轮内宿主消息替身归到父轮，其余就是它自己那一轮。</summary>
        private static ChatTurn BlockTurnOf(ChatFlowItem item)
        {
            var turn = item?.Turn;
            return turn != null && turn.IsNote && turn.NoteOwner != null ? turn.NoteOwner : turn;
        }

        /// <summary>流式期间把超长拆片的末片按最新文本重切（更新 TextOverride/ThinkingOverride）。
        /// 返回 true = 拆片数变了（新文本跨过预算），需要整表重建；false = 片数没变，末片已就地更新。
        /// 与 <see cref="AddAssistantPiece"/> 同一套拆片判据：思维链超长且展开先拆思维链，否则正文超长拆正文。</summary>
        private bool RefreshContinuationTail(ChatTurn turn, ChatFlowItem last)
        {
            // 用无 override 的新建条目取最新展示文本（Text/ThinkingText getter 与 AddAssistantPiece 同一来源）
            var probe = new ChatFlowItem(turn, ChatFlowItemKind.Assistant) { Phase = last.Phase };
            string answer = probe.Text;
            string thinking = probe.ThinkingText;
            if (thinking != null && thinking.Length > MaxItemChars && probe.ThinkingExpanded)
            {
                var parts = SplitLongText(thinking);
                int pieces = CountPieces(turn, last.Phase);
                if (parts.Count != pieces) return true;   // 新文本跨过预算 → 整表重建重新切分
                last.ThinkingOverride = parts[^1];
                last.TextOverride = answer;               // 末片正文 = 最新答复（AddAssistantPiece 同语义）
                return false;
            }
            if (answer.Length > MaxItemChars)
            {
                var parts = SplitLongText(answer);
                int pieces = CountPieces(turn, last.Phase);
                if (parts.Count != pieces) return true;
                last.TextOverride = parts[^1];
                return false;
            }
            // 不再超长（流式只增不减，正常不发生；兜底整表重建走 AddAssistantPiece 的完整判定）
            return true;
        }

        /// <summary>某一轮某一分段当前实例化的助手分片数（首片 + 续片）。</summary>
        private int CountPieces(ChatTurn turn, int phase)
            => items.Count(i => ReferenceEquals(i.Turn, turn) && i.Kind == ChatFlowItemKind.Assistant && i.Phase == phase);

        #endregion 数据绑定

        #region 工具闪现区

        /// <summary>闪现节拍下限（毫秒）：再快只是白刷界面。</summary>
        public const int FlashMinInterval = 300;

        /// <summary>闪现节拍上限（毫秒）：再慢就起不到「还在干活」的提示作用。</summary>
        public const int FlashMaxInterval = 5000;

        /// <summary>账本里没给数值时的闪现节拍（毫秒）。</summary>
        public const int DefaultFlashInterval = 1000;

        /// <summary>尾部测量上限（字符）：半行远用不到这么多，只为压住排版测量开销。</summary>
        private const int FlashTailMaxChars = 240;

        /// <summary>工具行落定后的独占拍数：这段时间正文留给工具行，之后才轮到思维链尾部接管。
        /// 两个节拍（默认 500ms 一拍即 1s）——工具行刚跑完就被思维链顶掉，用户根本看不清。</summary>
        public const int FlashToolHoldPulses = 2;

        /// <summary>闪现节拍器：流式回合期间运行，回合结束即停（不空转）。</summary>
        private readonly System.Windows.Forms.Timer flashPulse = new() { Interval = DefaultFlashInterval };

        /// <summary>工具行独占窗口的判定依据：哪一轮、哪一行、什么时候第一次看到它。</summary>
        private ChatTurn flashToolTurn;
        private string flashToolLine;
        private long flashToolAt;

        /// <summary>流式更新慢于这个毫秒数就写一条日志：卡顿定位靠实测，不靠猜。</summary>
        private const int SlowUpdateMs = 1000;

        /// <summary>慢更新留痕：ChatFlow 不依赖宿主日志设施，直接追加到 logs/chatflow-slow.log。</summary>
        private static void AppLogSlow(string message)
        {
            try
            {
                // ChatFlow 是共享库不引用宿主：数据目录从环境变量取（宿主已设置），取不到退回 %APPDATA%\OpenLoop
                string dataRoot = Environment.GetEnvironmentVariable("OPENLOOP_DATA_ROOT");
                if (string.IsNullOrWhiteSpace(dataRoot))
                    dataRoot = System.IO.Path.Combine(
                        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "OpenLoop");
                string dir = System.IO.Path.Combine(dataRoot, "logs");
                System.IO.Directory.CreateDirectory(dir);
                System.IO.File.AppendAllText(System.IO.Path.Combine(dir, "chatflow-slow.log"),
                    $"{DateTime.Now:yyyy-MM-dd HH:mm:ss.fff} {message}\r\n");
            }
            catch { }
        }

        /// <summary>工具闪现区节拍（毫秒，钳在 300–5000）：没有正文、也没有工具行（执行中 / 本回合最近一条）时，
        /// 每隔这么久把思维链尾部半行刷进正文 FCTB，让用户看到模型还在干活。
        /// 数值由宿主按账本 limit.flash_interval 注入（可演化）。</summary>
        [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
        public int FlashInterval
        {
            get => flashPulse.Interval;
            set => flashPulse.Interval = Math.Clamp(value, FlashMinInterval, FlashMaxInterval);
        }

        /// <summary>一拍：判断该不该闪现、闪什么；内容变了才重绑那一行（相邻两拍 ≥300ms，一次排版开销可忽略）。</summary>
        internal void PulseFlash()
        {
            if (IsDisposed || suspendRendering || DataSource == null) { flashPulse.Stop(); return; }
            var turn = DataSource.Turns.LastOrDefault();
            if (turn == null) { flashPulse.Stop(); return; }
            // 正文已出字、或已有工具行（执行中 / 本回合最近的已完成行）：让位给正文/工具行；
            // 思维链尾部只是「没有别的东西可看」时的替代，不能盖掉工具行（用户反馈：思维链文本淹没工具行）。
            // 工具行刚变化时给它两个节拍的独占窗口：跑完立刻被思维链顶掉等于没显示；
            // 窗口过后仍是纯思考，才让思维链尾部接管，下一条工具行一到立刻夺回。
            // 思考区展开着也别闪（用户正在读，正文再刷一份尾部只是重复）；收起后自然恢复。
            // 回合已结束（停止/失败/正常收尾）也不再闪，顺手把残留的闪现存掉。
            string toolLine = turn.LastToolLine;
            if (!ReferenceEquals(turn, flashToolTurn) || !string.Equals(toolLine, flashToolLine, StringComparison.Ordinal))
            {
                flashToolTurn = turn;
                flashToolLine = toolLine;
                flashToolAt = Environment.TickCount64;
                // 新工具行一到立刻夺回正文：残留的思维链闪现（Text 里优先于工具行）不能盖住它
                if (toolLine != null) turn.FlashText = null;
            }
            bool toolHolds = toolLine != null
                             && Environment.TickCount64 - flashToolAt < (long)FlashInterval * FlashToolHoldPulses;
            string flash = turn.Streaming && string.IsNullOrEmpty(turn.AssistantText)
                                                 && string.IsNullOrEmpty(turn.ToolStatusText)
                                                 && !toolHolds
                                                 && !LatestThinkingExpanded(turn)
                ? TailHalfLine(turn.ReasoningText, chatFont, RowTextWidth / 2)
                : null;
            // 内容没变就不动界面：节拍只负责「有新东西才换一行」，同一行不反复重排
            if (string.Equals(flash, turn.FlashText, StringComparison.Ordinal))
            {
                if (!turn.Streaming) flashPulse.Stop();   // 回合已收尾：没有下一拍了，收表
                return;
            }
            turn.FlashText = flash;
            UpdateStreamingMessage(turn, null, force: true);
            if (!turn.Streaming) flashPulse.Stop();
        }

        /// <summary>最新回合的思考区是否展开（含分段）：展开着就不再往正文闪尾部半行。</summary>
        private bool LatestThinkingExpanded(ChatTurn turn)
            => items.Any(i => ReferenceEquals(i.Turn, turn)
                              && i.Kind == ChatFlowItemKind.Assistant
                              && i.ThinkingText != null
                              && i.ThinkingExpanded);

        /// <summary>思维链尾部半行：取最后一行非空文本，按真实排版宽度从尾部截（前面加省略号）；没有内容返回 null。</summary>
        internal static string TailHalfLine(string text, Font font, int maxWidth)
        {
            if (string.IsNullOrEmpty(text) || font == null || maxWidth <= 0) return null;
            int end = text.Length;
            while (end > 0)
            {
                int start = text.LastIndexOf('\n', end - 1) + 1;
                string line = text[start..end].Trim();
                end = start - 1;              // 这一行是空的：往上再看一行
                if (line.Length > 0) return TruncateTail(line, font, maxWidth);
            }
            return null;
        }

        /// <summary>从尾部截到宽度以内（二分 + 真实排版宽度）；截过加省略号（省略号宽度也算在里面），代理对不劈开。</summary>
        private static string TruncateTail(string line, Font font, int maxWidth)
        {
            if (WidthOf(line, font) <= maxWidth) return line;
            const string ellipsis = "…";
            int budget = maxWidth - WidthOf(ellipsis, font);
            if (budget <= 0) return null;
            int hi = Math.Min(line.Length, FlashTailMaxChars), lo = 1;
            while (lo < hi)
            {
                int mid = (lo + hi + 1) / 2;
                if (WidthOf(line[^mid..], font) <= budget) lo = mid;
                else hi = mid - 1;
            }
            int from = line.Length - lo;
            // 代理对不劈开：截点落在低位代理上就往前挪一个
            if (from > 0 && from < line.Length && char.IsLowSurrogate(line[from])) from++;
            return ellipsis + line[from..];
        }

        private static int WidthOf(string text, Font font)
            => TextRenderer.MeasureText(text, font, new Size(int.MaxValue, int.MaxValue),
                TextFormatFlags.NoPadding | TextFormatFlags.SingleLine).Width;

        #endregion 工具闪现区

        #region 布局 / 虚拟化

        private int RowTextWidth
            => Math.Max(40, ClientSize.Width - (vbar.Visible ? vbar.Width : 0) - ChatMessageRow.TextRightSpace);

        /// <summary>估算条目高度（未实例化时的预估，实例化后按真实渲染校正）。
        /// 估算结果也写入缓存：宽度/字体/结构变化时会清空，因此可安全记忆，
        /// 避免每次 RebuildSums 对所有长文本重复逐字符遍历（流式卡顿主因）。</summary>
        private bool IsLatestPending(ChatSurvey survey)
        {
            if (survey == null) return false;
            for (int i = surveys.Count - 1; i >= 0; i--)
            {
                if (surveys[i].State == "answered") continue;
                return surveys[i].Id == survey.Id;
            }
            return false;
        }

        private int EstimateItem(ChatFlowItem item)
        {
            if (item.Kind == ChatFlowItemKind.Thinking)
            {
                int thinkingH = (int)Math.Round(ChatThinkingRow.RowHeightDip * DeviceDpi / 96.0);
                heightCache[item] = thinkingH;
                return thinkingH;
            }
            if (item.Kind == ChatFlowItemKind.Link)
            {
                if (heightCache.TryGetValue(item, out int linkH)) return linkH;
                linkH = (int)Math.Round(30 * DeviceDpi / 96.0);
                heightCache[item] = linkH;
                return linkH;
            }
            if (item.Kind == ChatFlowItemKind.Card)
            {
                if (heightCache.TryGetValue(item, out int cardH)) return cardH;
                cardH = 64 + 26 * (item.Survey?.Fields.Count ?? 0);
                heightCache[item] = cardH;
                return cardH;
            }
            if (item.Kind == ChatFlowItemKind.Picture)
            {
                if (heightCache.TryGetValue(item, out int picH)) return picH;
                picH = ChatImageRowControl.MeasureHeight(item.ImageRow, RowTextWidth, DeviceDpi);
                heightCache[item] = picH;
                return picH;
            }
            if (heightCache.TryGetValue(item, out int h)) return h;
            // 粗估：按字符宽度与文本长度推算行数（CJK 宽字符按 2 计），仅用于定位可见范围；
            // 真实高度在行实例化（Bind 返回测量值）后写入缓存。
            // 估算偏太多会让「实测 ↔ 估算」切换时整屏跳位，所以字符宽/行高都要按 DPI 缩放，
            // 且换行符只切行、不再额外加一行（否则长段落按换行数翻倍，估算会比实测大一倍）。
            float scale = DeviceDpi / 96f;
            // 用户消息的正文盒按实际盒宽（封顶行宽一半、短消息收紧，与行内排版同一套算法）估算行数
            int boxWidth = ChatMessageRow.BodyBoxWidth(item.IsUser,
                item.IsUser ? ChatMessageRow.NaturalWidth(item.Text, chatFont) : 0, RowTextWidth, scale);
            int usable = Math.Max(40, item.IsUser ? boxWidth - 8 : RowTextWidth - 8);
            int charW = Math.Max(6, (int)Math.Round(chatFont.Size * 0.62f * scale));
            int perLine = Math.Max(10, usable / charW);
            int lineH = Math.Max(12, (int)Math.Round((chatFont.Size * 1.55f + 6) * scale));
            int lines = CountLines(item.Text, perLine);
            // 折叠思考区只显示一行摘要；展开时计入思考区文本
            if (item.ThinkingText != null)
                lines += item.ThinkingExpanded ? CountLines(item.ThinkingText, perLine) : 1;
            h = lines * lineH + 2 + 8 + (ChatMessageRow.HasTopPad(item) ? ChatMessageRow.MessageTopPad : 0) + 10;
            heightCache[item] = h;   // 记忆估算（宽度/字体/结构变化时缓存已清）
            return h;
        }

        /// <summary>按每行可容纳的单位数（半角=1，CJK=2）数行数；换行符只切行、不额外加行。</summary>
        private static int CountLines(string text, int perLine)
        {
            if (string.IsNullOrEmpty(text)) return 1;
            int lines = 1, units = 0;
            foreach (char c in text)
            {
                if (c == '\n')
                {
                    lines++;
                    units = 0;
                    continue;
                }
                units += c > 127 ? 2 : 1;
                if (units <= perLine) continue;
                lines++;
                units -= perLine;
            }
            return lines;
        }

        /// <summary>高度缓存失效（宽度/字体/结构/主题变化）：估算值与实测量一起作废。</summary>
        private void ClearHeights()
        {
            heightCache.Clear();
            measuredItems.Clear();
        }

        // markdown 块渲染极慢（CDS.Markdown 实测约 0.3ms/字符，一段 400 字要 130ms），
        // 快速拖动时每进入视口一行就卡一次。所以滚动期间按纯文本渲染（FCTB 只要几毫秒），
        // 停稳 180ms 后再把可见行补成 markdown。
        private readonly System.Windows.Forms.Timer markdownDelay = new() { Interval = 180 };

        /// <summary>现在是否允许把行渲成 markdown（滚动停稳后才允许）。</summary>
        internal bool MarkdownReady { get; private set; } = true;

        private void PauseMarkdown()
        {
            MarkdownReady = false;
            markdownPump.Stop();   // 正在逐行补渲染也要停：滚动时补一行就是一次卡顿
            markdownDelay.Stop();
            markdownDelay.Start();
        }

        /// <summary>markdown 补渲节拍器：每拍只补一行（单行散文块实测可到上百毫秒）。</summary>
        private readonly System.Windows.Forms.Timer markdownPump = new() { Interval = 16 };

        /// <summary>上一拍补过的行：还是纯文本就跳过，别在同一行上死循环。</summary>
        private ChatMessageRow lastUpgraded;

        /// <summary>把一行可见行补成 markdown，然后继续下一拍；没有待补的行就停。
        /// 一次全补会让松手后整屏卡住几秒，这里改成逐行，用户看到正文一段段出现。</summary>
        private void UpgradeMarkdownRows()
        {
            if (IsDisposed || suspendRendering || items.Count == 0) { markdownPump.Stop(); return; }
            // 只把已经实例化的行重升成 markdown，且高度按实测回填：整份高度缓存作废会让
            // 所有行在「估算 ↔ 实测」之间来回跳，滚动位置跟着被弹到别处。
            var anchor = CaptureAnchor();
            int width = vbar.Visible ? Width - vbar.Width : Width;
            bool changed = false, pending = false;
            foreach (var (item, row) in realized.ToArray())
            {
                // 只有「用户正在这段里选字」才不动：重绑会清掉选区。
                // 鼠标只是停在行上不算（曾经按 row.Bounds.Contains(cursor) 跳过，结果被跳过的那行
                // 永远不会再有下一次升级窗口，鼠标恰好压在聊天区时切回来一直是纯文本）。
                if (row.IsMarkdownRendered || row.HasTextSelection || item.IsUser) continue;
                if (!ChatMarkdown.UseMarkdown(item.Text, item.Turn.Streaming)) continue;
                // 上一拍补过它却还是纯文本（这行渲不成 markdown）：跳过，否则同一行每 16ms 重绑一次，
                // 节拍器永远停不下来，界面一直卡。
                if (row == lastUpgraded) continue;
                lastUpgraded = row;
                pending = true;
                int measured = row.Bind(item, chatFont, width);
                measuredItems.Add(item);
                if (measured > 0 && (!heightCache.TryGetValue(item, out int cached) || measured != cached))
                {
                    heightCache[item] = measured;
                    changed = true;
                }
                break;
            }
            if (!pending) { markdownPump.Stop(); return; }
            if (changed)
            {
                // 只有可见行的高度变了：把视口顶部的条目钉住，别让用户眼前的正文被顶走
                RebuildSums();
                UpdateScrollbar();
                RestoreAnchor(anchor);
            }
            Relayout();
            markdownPump.Start();
        }

        private void UpdateScrollAndLayout()
        {
            int count = items.Count;
            prefixSum = new int[count + 1];
            itemIndex.Clear();
            totalHeight = 0;
            for (int i = 0; i < count; i++)
            {
                prefixSum[i] = totalHeight;
                itemIndex[items[i]] = i;
                totalHeight += EstimateItem(items[i]);
            }
            prefixSum[count] = totalHeight;

            UpdateScrollbar();
            Relayout();
        }

        private void UpdateScrollbar()
        {
            // 防重入：下面把 LargeChange 改小/改大时原生控件会钳制当前位置并触发 ValueChanged，
            // 那条链会同步跑一遍重排、把 totalHeight 改掉；若继续用进函数时算出的 maxScroll 设
            // Maximum，滚动上限就永远比真实末尾小一截（表现为"追不上流式输出、跳到末尾无效"）。
            if (updatingBar) return;
            updatingBar = true;
            try
            {
                UpdateScrollbarCore();
            }
            finally
            {
                updatingBar = false;
            }
        }

        private bool updatingBar;

        private void UpdateScrollbarCore()
        {
            int visibleH = Math.Max(1, ClientSize.Height);
            bool needBar = totalHeight > visibleH;
            if (vbar.Visible != needBar)
                vbar.Visible = needBar;
            if (!needBar) return;
            int maxScroll = Math.Max(0, totalHeight - visibleH);
            vbar.Minimum = 0;
            // WinForms 语义：可滚动上限 = Maximum - LargeChange + 1，故 Maximum 须按 LargeChange 抬高，
            // 使可滚动上限恰好 = maxScroll（内容末尾），否则末尾会多出可下拉的空白。
            // 顺序不能反：LargeChange 的读取值会被「当前」Maximum 钳住（getter = min(stored, Maximum-Minimum+1)），
            // 先设 LargeChange 再抬 Maximum 会拿到上一次的偏小值，滚动上限就短一截 —— 末尾正文永远滚不到。
            int lc = Math.Max(10, visibleH / 2);
            vbar.Maximum = Math.Min(Math.Max(totalHeight - 1, 1), maxScroll + lc - 1);
            vbar.LargeChange = lc;
            vbar.SmallChange = 16;
            if (autoScrollToEnd)
                SetScrollValueInternal(maxScroll);
            else
                SetScrollValueInternal(Math.Min(vbar.Value, maxScroll));
        }

        /// <summary>摆放一行（设置 bounds）——仅在 bounds 真的有变化时才调 SetBounds。
        /// WinForms 的 SetBounds 即便值不变也会触发控件 Invalidate：FCTB（自绘富文本）重绘即闪，
        /// 表现为「新增一行出现时上方所有 FCTB 行都闪一下」（Relayout 每次重排都对可见行 SetBounds）。
        /// 位置/大小没变就跳过，避免无谓重绘。</summary>
        private static void PlaceRow(Control row, int x, int y, int width, int height)
        {
            var target = new Rectangle(x, y, width, height);
            if (row.Bounds != target) row.SetBounds(x, y, width, height);
        }

        /// <summary>把可见窗口 ± 一屏缓冲范围内的条目实例化，其余回收。
        /// 行高以真实渲染测量为准（Bind 返回测量值），与估算不符时校正缓存并重排直至收敛。</summary>
        private void Relayout()
        {
            if (suspendRendering) { renderDirty = true; return; }
            // 重入保护：滚动条 Value 变更会同步触发本方法（UpdateScrollbar 设值期间），
            // 重入时直接返回——外层校正循环会按新滚动值重排
            if (inLayout) return;
            inLayout = true;
            try
            {
                RelayoutCore();
            }
            finally
            {
                inLayout = false;
            }
            UpdateJumpToEndButton();   // 内容/视口变化后同步浮动按钮显隐与位置
            if (jumpMenu.Visible) LayoutJumpMenu();   // 新实例化的行会盖住浮层：跟着重摆并拉回最上层
            UpdateStickyThinking();    // 折叠头被滚出可见区时，在顶部顶替它
            if (scrollDragging) UpdateScrollDragVisuals();   // 拖动中新实例化的行会盖住刻度/浮窗，拉回最上层
        }

        /// <summary>行内 markdown 渲染完成（RichTextBox 内容尺寸变化）后补一次重测：
        /// Bind 当刻量到的高度可能还没算进渲染后的换行/图片，滚动范围会短一截，
        /// 表现为拖到底仍有正文被裁。合并成一次，且高度没变就不重排。</summary>
        internal void RequestRelayoutDeferred(ChatMessageRow row)
        {
            if (row?.Item == null || !IsHandleCreated || !relayoutPending.Add(row)) return;
            BeginInvoke(new Action(() =>
            {
                relayoutPending.Remove(row);
                var item = row.Item;
                if (IsDisposed || suspendRendering || item == null) return;
                int height = row.Remeasure(recalcCode: false, recalcBody: false);
#if NET8_0_OR_GREATER
                // 表格标签依赖渲染后的行坐标：markdown 重排完成后即使行高没变，
                // 标签位置也必须按当前排版重算（滚动降级 FCTB→markdown 升级时，同步 LayoutContent
                // 算到的是旧坐标，ContentsResized 是异步的；高度没变就跳过会把标签留在错位处）。
                row.RefreshTableTags();
#endif
                if (heightCache.TryGetValue(item, out int cached) && height == cached) return;
                RequestRelayout(row);
            }));
        }

        private readonly HashSet<ChatMessageRow> relayoutPending = [];

        /// <summary>行内折叠（代码块展开/收起）后：重测该行高度并重排，行高随折叠收缩/展开。</summary>
        internal void RequestRelayout(ChatMessageRow row)
        {
            if (suspendRendering) { renderDirty = true; return; }
            var anchor = CaptureAnchor();
            if (row?.Item != null)
            {
                heightCache[row.Item] = row.Remeasure();
                measuredItems.Add(row.Item);
            }
            RebuildSums();
            UpdateScrollbar();
            RestoreAnchor(anchor);
            Relayout();
        }

        private bool inLayout;

        /// <summary>视口顶部所在的条目与条目内偏移：高度变化后据此恢复位置，不把用户眼前的正文顶走。</summary>
        private (int Anchor, int Offset) CaptureAnchor()
        {
            if (!vbar.Visible || items.Count == 0) return (0, 0);
            int top = vbar.Value;
            int anchor = Math.Min(FindFirstIndexAt(top), items.Count - 1);
            return (anchor, top - prefixSum[anchor]);
        }

        private void RestoreAnchor((int Anchor, int Offset) anchor)
        {
            if (autoScrollToEnd || items.Count == 0) return;
            int index = Math.Min(anchor.Anchor, items.Count - 1);
            SetScrollValueInternal(Math.Min(MaxScrollValue, prefixSum[index] + anchor.Offset));
        }

        /// <summary>上一次排版的正文行宽：滚动条显隐会改它，变了就得重测全部行高。</summary>
        private int lastLayoutWidth = -1;

        private void RelayoutCore()
        {
            if (items.Count == 0)
            {
                foreach (var row in realized.Values.ToArray()) ReleaseRow(row);
                PoolAllOverlays();
                Invalidate();
                return;
            }
            if (!Visible) laidOutHidden = true;

            // 视口顶部的条目先记下来：行高从估算变实测（或反过来）会让前缀和整体变化，
            // 不把它钉住的话，用户拖到某个位置会被弹到别处（正是「滚到正文开头就弹回」）。
            var anchor = CaptureAnchor();

            // 滚动条显隐会改变行宽（宽度 → 换行 → 高度）：旧高度全部作废。
            // 不作废就会按旧宽度少算末尾高度，滚动条到底了仍有一截正文看不到。
            int layoutWidth = vbar.Visible ? Width - vbar.Width : Width;
            if (layoutWidth != lastLayoutWidth)
            {
                lastLayoutWidth = layoutWidth;
                ClearHeights();
                // 宽度变了必须按新宽度重新绑定：只清高度再量的话，markdown 散文块仍按旧宽度排版
                //（RichEdit 要等下一次重绘才换行），量出的高度只有几分之一，行高收缩后正文只剩最后一行。
                foreach (var row in realized.Values.ToArray()) ReleaseRow(row);
                RebuildSums();
                UpdateScrollbar();
            }

            bool corrected;
            bool anyCorrection = false;
            int guard = 0;
            do
            {
                corrected = false;
                guard++;

                int viewTop = vbar.Visible ? vbar.Value : 0;
                int viewH = Math.Max(1, ClientSize.Height);
                // 只留一小圈余量：markdown 行每条要几十毫秒渲染，多预算半屏等于每次滚动多渲两行（快速拖动卡顿主因）。
                // 但也不能贴边回收：行一被回收，里面的选区就没了（用户选好正文再轻滚一下就白选）。
                int buffer = Math.Max(Dip(40), viewH / 4);

                int first = Math.Max(0, FindFirstIndexAt(viewTop - buffer));
                int last = Math.Min(items.Count - 1, FindFirstIndexAt(viewTop + viewH + buffer));

                foreach (var (item, row) in realized.ToArray())
                {
                    if (!itemIndex.TryGetValue(item, out int idx)) { ReleaseRow(row); continue; }
                    if (idx < first || idx > last) ReleaseRow(row);
                }
                foreach (var (item, lrow) in linkRows.ToArray())
                {
                    if (!itemIndex.TryGetValue(item, out int lidx) || lidx < first || lidx > last)
                    {
                        linkRows.Remove(item);
                        RecycleOverlay(lrow, linkPool);
                    }
                }
                foreach (var (item, card) in cardRows.ToArray())
                {
                    if (!itemIndex.TryGetValue(item, out int idx) || idx < first || idx > last)
                    {
                        cardRows.Remove(item);
                        RecycleOverlay(card, cardPool);
                    }
                }
                foreach (var (item, thinking) in thinkingRows.ToArray())
                {
                    if (!itemIndex.TryGetValue(item, out int idx) || idx < first || idx > last)
                    {
                        thinkingRows.Remove(item);
                        RecycleOverlay(thinking, thinkingPool);
                    }
                }
                foreach (var (item, picture) in pictureRows.ToArray())
                {
                    if (!itemIndex.TryGetValue(item, out int idx) || idx < first || idx > last)
                    {
                        pictureRows.Remove(item);
                        RecycleOverlay(picture, picturePool);
                    }
                }

                int y = prefixSum[first];
                int rowWidth = vbar.Visible ? Width - vbar.Width : Width;
                for (int i = first; i <= last; i++)
                {
                    var item = items[i];
                    int cached = prefixSum[i + 1] - prefixSum[i];
                    if (item.Kind == ChatFlowItemKind.Link)
                    {
                        if (!linkRows.TryGetValue(item, out var linkRow))
                        {
                            linkRow = TakePooled(linkPool);
                            if (linkRow == null)
                            {
                                linkRow = new ChatLinkRow();
                                linkRow.Activated += l => LinkActivated?.Invoke(this, new ChatLinkEventArgs(l));
                                Controls.Add(linkRow);
                            }
                            linkRows[item] = linkRow;
                        }
                        int linkHeight = linkRow.Bind(item.Link, chatFont, rowWidth);
                        if (linkHeight != cached)
                        {
                            heightCache[item] = linkHeight;
                            measuredItems.Add(item);
                            corrected = true;
                        }
                        int linkInset = (int)Math.Round(12 * DeviceDpi / 96.0);
                        linkRow.SetBounds(linkInset, y - viewTop, Math.Max(40, rowWidth - linkInset * 2), prefixSum[i + 1] - prefixSum[i]);
                        linkRow.BringToFront();
                        y = prefixSum[i + 1];
                        continue;
                    }
                    if (item.Kind == ChatFlowItemKind.Card)
                    {
                        bool expandedCard = item.Survey != null
                            && item.Survey.State != "answered"
                            && (expandedSurveyId == item.Survey.Id
                                || expandedSurveyId == null && IsLatestPending(item.Survey));
                        if (!cardRows.TryGetValue(item, out var card))
                        {
                            card = TakePooled(cardPool);
                            if (card == null)
                            {
                                card = new ChatCardRow { Visible = true };
                                card.Submitted += OnCardSubmitted;
                                card.Skipped += OnCardSkipped;
                                card.Toggled += OnCardToggled;
                                Controls.Add(card);
                            }
                            cardRows[item] = card;
                        }
                        int measuredCard = card.Bind(item.Survey, chatFont, rowWidth, expandedCard);
                        if (measuredCard != cached)
                        {
                            heightCache[item] = measuredCard;
                            measuredItems.Add(item);
                            corrected = true;
                        }
                        int inset = (int)Math.Round(12 * DeviceDpi / 96.0);
                        card.SetBounds(inset, y - viewTop, Math.Max(40, rowWidth - inset * 2), prefixSum[i + 1] - prefixSum[i]);
                        card.BringToFront();
                        y = prefixSum[i + 1];
                        continue;
                    }
                    if (item.Kind == ChatFlowItemKind.Picture)
                    {
                        if (!pictureRows.TryGetValue(item, out var picture))
                        {
                            picture = TakePooled(picturePool);
                            if (picture == null)
                            {
                                picture = new ChatImageRowControl { Visible = true };
                                // 控件会被池化复用：点击时按控件当前的 OwnerItem/Row 回传，
                                // 不能捕获创建时那个 item（复用后它属于别的轮，预览会显示旧图）。
                                picture.ImageClicked += (index, bounds) =>
                                    ImagePreviewRequested?.Invoke(this,
                                        new ChatImagePreviewEventArgs(picture.OwnerItem, picture.Row, index, bounds));
                                Controls.Add(picture);
                            }
                            pictureRows[item] = picture;
                        }
                        picture.OwnerItem = item;
                        int measuredPicture = picture.Bind(item.ImageRow, rowWidth);
                        if (measuredPicture != cached)
                        {
                            heightCache[item] = measuredPicture;
                            measuredItems.Add(item);
                            corrected = true;
                        }
                        picture.SetBounds(0, y - viewTop, rowWidth, prefixSum[i + 1] - prefixSum[i]);
                        picture.BringToFront();
                        y = prefixSum[i + 1];
                        continue;
                    }
                    if (item.Kind == ChatFlowItemKind.Thinking)
                    {
                        if (!thinkingRows.TryGetValue(item, out var thinking))
                        {
                            thinking = TakePooled(thinkingPool);
                            if (thinking == null)
                            {
                                thinking = new ChatThinkingRow { Visible = true };
                                thinking.Clicked += (_, e) => ThinkingClicked?.Invoke(this, e);
                                thinking.ActionClicked += (_, e) => ThinkingActionClicked?.Invoke(this, e);
                                thinking.MenuRequested += (_, e) => ThinkingMenuRequested?.Invoke(this, e);
                                Controls.Add(thinking);
                            }
                            thinkingRows[item] = thinking;
                        }
                        thinking.Throttled = throttleActive;
                        thinking.Hint = throttleHint;
                        thinking.ActionVisible = thinkingAction;
                        thinking.ActionText = thinkingActionText;
                        thinking.Progress = thinkingProgress;
                        // 只有本回合还在流式时才跑旋转节拍；收尾后停表，避免空闲行 55ms 空转重绘（F-3185bf7d）
                        thinking.Busy = item.Turn?.Streaming == true;
                        int measuredThinking = thinking.Bind(rowWidth);
                        if (measuredThinking != cached)
                        {
                            heightCache[item] = measuredThinking;
                            measuredItems.Add(item);
                            corrected = true;
                        }
                        int thinkingInset = (int)Math.Round(12 * DeviceDpi / 96.0);
                        thinking.SetBounds(thinkingInset, y - viewTop,
                            Math.Max(40, rowWidth - thinkingInset * 2), prefixSum[i + 1] - prefixSum[i]);
                        thinking.BringToFront();
                        y = prefixSum[i + 1];
                        continue;
                    }
                    if (!realized.TryGetValue(item, out var row))
                    {
                        // 向上回溯历史时新填出来的行默认收起思考区：展开的长过程整屏都要排版，
                        // 用户本次浏览里点过的折叠区保留自己的选择。
                        if (item.Kind == ChatFlowItemKind.Assistant && !autoScrollToEnd
                            && !thinkingTouched.Contains((item.Turn, item.Phase)))
                            item.ForceThinkingCollapsed = true;
                        if (ColdLoadMode)
                        {
                            // 冷加载历史：还没点开过的折叠区一律收起（与向上回溯同一口径，但不限方向）
                            if (item.Kind == ChatFlowItemKind.Assistant
                                && !thinkingTouched.Contains((item.Turn, item.Phase)))
                                item.ForceThinkingCollapsed = true;
                        }
                        item.ForceCodeCollapsed = ColdLoadMode;
                        row = AcquireRow();
                        int measured = row.Bind(item, chatFont, rowWidth);
                        measuredItems.Add(item);   // 真实渲染量过了，后续校正不必再重测
                        realized[item] = row;
                        row.SelectionToggled += Row_SelectionToggled;
                        row.ThinkingToggled += Row_ThinkingToggled;
                        row.LinkClicked += Row_LinkClicked;
            row.TableAppClicked += Row_TableAppClicked;
            row.ToolRowClicked += Row_ToolRowClicked;
            row.EvalTagClicked += Row_EvalTagClicked;
                        row.ShowSelection = showSelection;
                        if (measured != cached)
                        {
                            heightCache[item] = measured;
                            corrected = true;
                        }
                    }
                    else if (!measuredItems.Contains(item))
                    {
                        // 高度被作废过（宽度/结构变化）就补测：只测还没用真实渲染量过的行。
                        // 放在第一轮而不是只在校正轮：否则这一屏的行永远停在粗估高度，底部正文被裁。
                        // 宽度变了必须先按新宽度重排再量，否则量到的是旧宽度的换行高度。
                        if (row.Width != rowWidth) row.Width = rowWidth;
                        int measured = row.Remeasure();
                        measuredItems.Add(item);
                        if (measured != cached)
                        {
                            heightCache[item] = measured;
                            corrected = true;
                        }
                    }
                    PlaceRow(row, 0, y - viewTop, rowWidth, prefixSum[i + 1] - prefixSum[i]);
                    y = prefixSum[i + 1];
                }

                if (corrected)
                {
                    anyCorrection = true;
                    if (guard < 6)
                    {
                        // 高度校正后前缀和/滚动范围失效，重建后进入下一轮定位
                        RebuildSums();
                        UpdateScrollbar();
                    }
                }
            } while (corrected && guard < 6);

            if (anyCorrection)
            {
                // 先按实测后的高度把视口顶部钉回原处，再按最终前缀和摆行位置。
                // 否则行停在旧偏移上，滚动条已按新高度到底，正文却还差一截（末尾截断），
                // 或者整屏被顶到别处（用户拖动时看到的「弹回」）。
                RestoreAnchor(anchor);
                int viewTop = vbar.Visible ? vbar.Value : 0;
                int finalWidth = vbar.Visible ? Width - vbar.Width : Width;
                foreach (var (item, row) in realized.ToArray())
                {
                    if (!itemIndex.TryGetValue(item, out int idx)) continue;
                    PlaceRow(row, 0, prefixSum[idx] - viewTop, finalWidth, prefixSum[idx + 1] - prefixSum[idx]);
                }
            }
        }

        /// <summary>条目清空时把全部浮层收进池：只 Hide 不回收会永久占用窗口句柄。</summary>
        private void PoolAllOverlays()
        {
            foreach (var (item, row) in linkRows.ToArray()) { linkRows.Remove(item); RecycleOverlay(row, linkPool); }
            foreach (var (item, row) in cardRows.ToArray()) { cardRows.Remove(item); RecycleOverlay(row, cardPool); }
            foreach (var (item, row) in thinkingRows.ToArray()) { thinkingRows.Remove(item); RecycleOverlay(row, thinkingPool); }
            foreach (var (item, row) in pictureRows.ToArray()) { pictureRows.Remove(item); RecycleOverlay(row, picturePool); }
        }

        /// <summary>离屏浮层：藏起来并放回控件池，下次需要时复用同一个控件（不新建、不 Dispose）。</summary>
        private static void RecycleOverlay<T>(T control, List<T> pool) where T : Control
        {
            if (control == null) return;
            control.Visible = false;
            if (!pool.Contains(control)) pool.Add(control);
        }

        /// <summary>从控件池取一个复用（池空返回 null）：取出的控件仍挂在控件树上，只把可见性打开。</summary>
        private static T TakePooled<T>(List<T> pool) where T : Control
        {
            if (pool.Count == 0) return null;
            var control = pool[^1];
            pool.RemoveAt(pool.Count - 1);
            control.Visible = true;
            return control;
        }

        /// <summary>按 heightCache（已测量项）+ 估算（未测量项）重建前缀和。</summary>
        private void RebuildSums()
        {
            int count = items.Count;
            prefixSum = new int[count + 1];
            itemIndex.Clear();
            totalHeight = 0;
            for (int i = 0; i < count; i++)
            {
                prefixSum[i] = totalHeight;
                itemIndex[items[i]] = i;
                totalHeight += EstimateItem(items[i]);
            }
            prefixSum[count] = totalHeight;
            InvalidateScrollTicks();
        }

        /// <summary>二分查找：返回 y 坐标所在条目的索引。</summary>
        private int FindFirstIndexAt(int y)
        {
            if (y <= 0) return 0;
            if (y >= totalHeight) return items.Count;
            int lo = 0, hi = items.Count; // 找第一个 prefixSum[i+1] > y
            while (lo < hi)
            {
                int mid = (lo + hi) / 2;
                if (prefixSum[mid + 1] > y) hi = mid; else lo = mid + 1;
            }
            return lo;
        }

        private ChatMessageRow AcquireRow()
        {
            if (rowPool.Count > 0)
            {
                var row = rowPool[^1];
                rowPool.RemoveAt(rowPool.Count - 1);
                row.Visible = true;
                return row;
            }
            var newRow = new ChatMessageRow(this);
            newRow.ChildFocused += OnRowFocused;
            Controls.Add(newRow);
            return newRow;
        }

        private void ReleaseRow(ChatMessageRow row)
        {
            if (ReferenceEquals(actionRow, row)) actionRow = null;
            // 回收的行会被下一条复用：记着它「补过还是纯文本」会让复用它那条永远不升级
            if (ReferenceEquals(lastUpgraded, row)) lastUpgraded = null;
            if (realized.Remove(row.Item))
                row.SelectionToggled -= Row_SelectionToggled;
            row.ThinkingToggled -= Row_ThinkingToggled;
            row.LinkClicked -= Row_LinkClicked;
            row.TableAppClicked -= Row_TableAppClicked;
            row.ToolRowClicked -= Row_ToolRowClicked;
            row.EvalTagClicked -= Row_EvalTagClicked;
            row.Item = null;
            row.Visible = false;
            rowPool.Add(row);
        }

        private void Row_LinkClicked(ChatFlowItem item, ChatTextStyler.ChatLinkKind kind, string target)
            => LinkClicked?.Invoke(this, new ChatLinkClickedEventArgs(item, kind, target));

        private void Row_TableAppClicked(ChatFlowItem item, string text)
            => TableAppClicked?.Invoke(this, new ChatTableAppClickedEventArgs(item, text));

        private void Row_ToolRowClicked(ChatFlowItem item, string text, Point screenAt)
            => ShowToolPopup(text, screenAt);

        private void Row_EvalTagClicked(ChatFlowItem item)
            => EvalTagClicked?.Invoke(this, new ChatEvalTagClickedEventArgs(item));

        private void Row_ThinkingToggled(ChatFlowItem item)
        {
            if (item.Turn != null) thinkingTouched.Add((item.Turn, item.Phase));
            // 点折叠头展开时内容向下长：末尾一屏若处于跟随状态，UpdateScrollbarCore 会把视口
            // 推到新末尾、把刚点的折叠头顶到屏幕顶部。退出跟随让 RebuildItems 钉住当前视口顶部，
            // 所有折叠头（含最底部那一个）统一「向下展开、不动滚动条」。
            autoScrollToEnd = false;
            item.ToggleThinking();
            DataSource?.RaiseChanged(); // → TurnChanged → RebuildItems 全量重排
        }

        #endregion 布局 / 虚拟化

        #region 公共操作

        /// <summary>屏幕坐标命中测试：返回所在条目（用于上下文菜单定位）。</summary>
        public ChatFlowItem HitTest(Point screenPoint)
        {
            var p = PointToClient(screenPoint);
            int y = p.Y + (vbar.Visible ? vbar.Value : 0);
            int idx = FindFirstIndexAt(y);
            if (idx >= 0 && idx < items.Count && y < prefixSum[idx + 1])
                return items[idx];
            return null;
        }

        /// <summary>命中条目所在行 FCTB 的选中文本（行未实例化时返回空）。</summary>
        public string GetRowSelectedText(ChatFlowItem item)
            => realized.TryGetValue(item, out var row) ? row.GetSelectedText() : string.Empty;

        /// <summary>
        /// 把某一轮某一步的命中关键字刷成高亮样式（全文搜索跳转用）。行还没实例化时什么都不做：
        /// 命中只在用户点进来的这一次看，滚动落地后调一次即可，不常驻、不参与重排。
        /// </summary>
        public void Highlight(ChatFlowItem item, string query)
        {
            if (item == null || string.IsNullOrWhiteSpace(query)) return;
            string q = query.Trim();
            if (!realized.TryGetValue(item, out var row)) return;
            row.HighlightQuery(q);
        }

        /// <summary>当前允许的最大滚动位置（内容底对齐视口底）。</summary>
        private int MaxScrollValue => Math.Max(0, totalHeight - Math.Max(1, ClientSize.Height));

        /// <summary>滚动到底部（跟随最新对话）：到底即恢复自动跟随，「跳到末尾」按钮随之隐藏。</summary>
        public void ScrollToEnd()
        {
            autoScrollToEnd = true;
            if (!vbar.Visible)
            {
                Relayout();
                return;
            }
            SetScrollValueInternal(Math.Min(MaxScrollValue, vbar.Value));
            int target = MaxScrollValue;
            if (vbar.Value < target)
                SetScrollValueInternal(target);
            else
                Relayout();
            UpdateJumpToEndButton();
            UpdateJumpToTopButton();
        }

        /// <summary>回到顶部：暂停自动跟随（用户在看历史），滚到第一条。</summary>
        public void ScrollToTop()
        {
            HideJumpMenu();
            autoScrollToEnd = false;
            if (!vbar.Visible)
            {
                Relayout();
                return;
            }
            SetScrollValueInternal(vbar.Minimum);
            Relayout();
            UpdateJumpToEndButton();
            UpdateJumpToTopButton();
        }

        /// <summary>按真实渲染重测一遍可见行高并重排（跟随末尾时重排后仍停在末尾）。
        /// 末尾正文的高度常在 markdown/隐藏态还没排完时就被量走，缓存留着偏小的值，
        /// 表现是滚到底最后几行仍被裁；会话停止后用户点进聊天区或点「跳到末尾」时补这一刀。</summary>
        public void RemeasureLayout()
        {
            if (suspendRendering) { renderDirty = true; return; }
            if (items.Count == 0 || inLayout) return;
            ClearHeights();
            UpdateScrollAndLayout();
        }

        /// <summary>行内控件取到焦点：停在末尾且没有流式输出，说明用户正在看最新正文，补一次重测。</summary>
        private void OnRowFocused(object sender, EventArgs e)
        {
            if (!autoScrollToEnd) return;
            if (DataSource?.Turns.LastOrDefault()?.Streaming == true) return;
            // 只在还有未经真实渲染实测的行时才补测：RemeasureLayout 会清空全部高度缓存并重排整屏，
            // 已经实测过再每点一次都重测，表现为「焦点切换时 chatflow 抖一下」。没有未实测行就跳过。
            bool anyUnmeasured = false;
            for (int i = items.Count - 1; i >= 0; i--)
            {
                if (!measuredItems.Contains(items[i])) { anyUnmeasured = true; break; }
            }
            if (anyUnmeasured) RemeasureLayout();
        }

        /// <summary>滚动到指定回话（顶部对齐可见）。</summary>
        /// <summary>滚动到指定调查卡。</summary>
        public void ScrollToSurvey(string surveyId)
        {
            if (string.IsNullOrEmpty(surveyId)) return;
            var item = items.FirstOrDefault(i => i.Survey?.Id == surveyId);
            int idx = item != null ? items.IndexOf(item) : -1;
            if (idx < 0) return;
            if (!vbar.Visible) { Relayout(); return; }
            SetScrollValueInternal(Math.Min(prefixSum[idx], MaxScrollValue));
            Relayout();
            UpdateJumpToEndButton();
        }
        /// <summary>把这一轮最后一段正文的开头贴到视口顶部：长正文正常收尾时让用户从头读，
        /// 而不是停在末尾（流式期间跟随到底，收尾后回一次头）。正文不足一屏时按 MaxScrollValue 钳制，
        /// 自然落在末尾；跟随状态转为手动，浮动按钮换成「跳到末尾」。</summary>
        public void ScrollToAnswerStart(ChatTurn turn)
        {
            if (turn == null) return;
            var pieces = items.Where(i => i.Turn == turn && i.Kind == ChatFlowItemKind.Assistant).ToList();
            if (pieces.Count == 0) return;
            int phase = pieces[^1].Phase;   // 最后一段 = 最终答复；前面的段是中途说明
            int idx = items.IndexOf(pieces.First(p => p.Phase == phase));
            if (idx < 0) return;
            if (!vbar.Visible) { Relayout(); return; }
            autoScrollToEnd = false;
            SetScrollValueInternal(Math.Min(prefixSum[idx], MaxScrollValue));
            Relayout();   // 可见行重测后前面几行的高度可能变，按新值再对齐一次
            SetScrollValueInternal(Math.Min(prefixSum[idx], MaxScrollValue));
            UpdateJumpToEndButton();
            UpdateJumpToTopButton();
        }

        public void ScrollToTurn(int turnIndex)
        {
            if (DataSource == null || turnIndex < 0) return;
            var turn = DataSource.Turns[turnIndex];
            var item = items.FirstOrDefault(i => i.Turn == turn);
            int idx = item != null ? items.IndexOf(item) : -1;
            if (idx < 0) return;
            if (!vbar.Visible)
            {
                Relayout();
                return;
            }
            SetScrollValueInternal(Math.Min(prefixSum[idx], MaxScrollValue));
            Relayout();
            UpdateJumpToEndButton();
        }

        /// <summary>
        /// 跳到某一轮某一步的命中位置并高亮关键字（全文搜索结果点进会话时用）：
        /// 目标分段若折叠就展开，滚到该分段顶部，并在正文/思考区里把关键字刷成强调样式。
        /// <paramref name="step"/> 0 = 用户消息或回复（不成步）；<paramref name="query"/> 空 = 只定位不高亮。
        /// 返回是否真的定位到了（会话里没有这一轮/没有命中时 false，调用方保留原位置）。
        /// </summary>
        public bool JumpToHit(int turnIndex, int step, string query)
        {
            if (DataSource == null || turnIndex < 0 || turnIndex >= DataSource.Turns.Count) return false;
            var turn = DataSource.Turns[turnIndex];
            if (turn == null) return false;

            // 有分段就按步找对应那一段（步号落在 [Step, Step+Span) 里）；没有分段/步号为 0 用整轮
            int phase = -1;
            if (turn.Phases.Count > 0 && step > 0)
            {
                for (int p = 0; p < turn.Phases.Count; p++)
                {
                    var (start, span, _, _) = turn.Phases[p];
                    if (start <= 0) continue;
                    if (step >= start && (span <= 0 || step < start + span)) { phase = p; break; }
                }
            }

            var target = items.FirstOrDefault(i => ReferenceEquals(i.Turn, turn)
                                                    && i.Kind == ChatFlowItemKind.Assistant
                                                    && i.Phase == phase)
                         ?? items.FirstOrDefault(i => ReferenceEquals(i.Turn, turn));
            if (target == null) return false;

            // 折叠着的分段先展开：否则滚到的是一个藏起来的位置，用户看不到命中
            if (target.Kind == ChatFlowItemKind.Assistant && target.ThinkingText != null && !target.ThinkingExpanded)
                target.ToggleThinking();

            int idx = items.IndexOf(target);
            if (idx < 0) return false;
            autoScrollToEnd = false;
            if (vbar.Visible) SetScrollValueInternal(Math.Min(prefixSum[idx], MaxScrollValue));
            Relayout();
            if (vbar.Visible) SetScrollValueInternal(Math.Min(prefixSum[idx], MaxScrollValue));
            UpdateJumpToEndButton();
            UpdateJumpToTopButton();

            // 滚动落地后行才实例化：把高亮排到布局之后
            Highlight(target, query);
            return true;
        }

        /// <summary>流式更新节流：高频调用合并为最多每 250ms 一次全量重建（RebuildItems 路径
        /// 经 STA 测试验证布局正确；逐 token 局部 patch 在行池复用场景有陈旧状态问题）。</summary>
        private DateTime lastStreamingRebuild = DateTime.MinValue;

        /// <summary>流式输出时更新最后一条助手消息（正文 + 思考区一起刷新）。
        /// fullText 非空时写回 turn.AssistantText（宿主只在收尾时自己写）；同一行已实例化就地重绑，未实例化则什么都不做，
        /// 避免每 250ms 整表重建把用户往上翻的位置弹走。force=true 跳过节流（阶段切换）。</summary>
        public void UpdateStreamingMessage(ChatTurn turn, string fullText, bool force = false)
        {
            var sw = System.Diagnostics.Stopwatch.StartNew();
            try
            {
            // 宿主（Loop / 旁路）只在收尾时写 turn.AssistantText，流式正文只交给这里：
            // 不落到数据上的话助手条目一直不存在，下面 item == null 的分支会每 250ms 整表重建一次
            // （用户侧：正文不显示、一拖滚动条就弹回、选区被清掉）。
            if (fullText != null) turn.AssistantText = fullText;

            // 页面不在前台：数据照常更新（切回来要看到最新），渲染等恢复后再做。
            // 纯正文增量只标 streamingDirty：恢复时走就地更新，不必整表重建（后台会话多的卡顿主源）。
            if (suspendRendering) { streamingDirty = true; return; }

            // 流式回合起来就把闪现节拍器叫醒（收尾时它自己停）
            if (turn.Streaming && !flashPulse.Enabled) flashPulse.Start();

            // 长正文会被拆成多个分片：只有最后一片在视口底部，取第一片时它早已滚出屏幕，等于每拍都整表重建
            var item = items.LastOrDefault(i => i.Turn == turn && i.Kind == ChatFlowItemKind.Assistant);
            // 分段变了（正文之后又出思维 → 多一段）：条目对不上就整表重建，让新折叠区挂到正文下面
            int wantedPhase = turn.Phases.Count - 1;   // 没有分段时是 -1
            if (item != null && item.Phase != wantedPhase)
            {
                RebuildItems();
                item = items.LastOrDefault(i => i.Turn == turn && i.Kind == ChatFlowItemKind.Assistant);
                if (item == null) return;
            }
            if (item == null)
            {
                RebuildItems();
                item = items.LastOrDefault(i => i.Turn == turn && i.Kind == ChatFlowItemKind.Assistant);
                if (item == null) return;
            }
            // 超长思维链/正文拆片后，末片存的是拆分那一刻的快照：就地重绑只会把旧文本再画一遍，
            // 界面停在拆片处、要折叠再展开才更新。需要让末片按新文本重新切分。
            // 片数没变时直接重切末片（只更新末片的 Text/ThinkingOverride，就地重绑），
            // 片数变了（新文本跨过拆片预算）才整表重建——长思维链下每拍全量重建实测 165ms
            // （ZzStreamingProbe），是流式卡顿的主源。
            if (item.IsContinuation)
            {
                if (RefreshContinuationTail(turn, item))
                {
                    RebuildItems();
                    item = items.LastOrDefault(i => i.Turn == turn && i.Kind == ChatFlowItemKind.Assistant);
                    if (item == null) return;
                }
            }

            // 「工作中…」指示行与当前最后一轮的流式状态保持一致：流式期间常驻末尾，执行结束才整表重建把它删掉
            bool indicatorPresent = items.Any(i => i.Turn == turn && i.Kind == ChatFlowItemKind.Thinking);
            bool indicatorExpected = turn.Streaming && ReferenceEquals(turn, DataSource?.Turns.LastOrDefault());
            if (indicatorPresent != indicatorExpected)
            {
                RebuildItems();
                return;
            }

            if (!force && (DateTime.UtcNow - lastStreamingRebuild).TotalMilliseconds < 250)
                return; // 节流窗口内跳过：数据侧已是最新，下次触发会带上全部增量
            lastStreamingRebuild = DateTime.UtcNow;

            // 已实例化该行 → 就地重绑（更新文本+重测该行高度），避免整表重建导致所有行对象反复释放/创建（闪烁）
            if (realized.TryGetValue(item, out var row))
            {
                int rowWidth = vbar.Visible ? Width - vbar.Width : Width;
                int measured = row.Bind(item, chatFont, rowWidth);
                if (measured > 0) heightCache[item] = measured;
                measuredItems.Add(item);
                RebuildSums();
                UpdateScrollbar();
                Relayout();
            }
            // 行未实例化 = 用户已经往上翻、流式行在视口外：数据侧是最新的，滚回来时 Bind 自然带上全文。
            // 这里绝不能整表重建——那会清空高度缓存、换掉全部条目，把用户眼前的正文每 250ms 弹走一次。

            if (autoScrollToEnd)
            {
                ScrollToEnd();
                // 末尾指示行不是正文行：取最后一条正文分片来落光标
                var last = items.LastOrDefault(i => i.Kind == ChatFlowItemKind.Assistant);
                if (last != null && realized.TryGetValue(last, out var r2))
                    r2.PlaceCaretEnd();
            }
            else Relayout();
            }
            finally
            {
                sw.Stop();
                if (sw.ElapsedMilliseconds >= SlowUpdateMs) AppLogSlow($"UpdateStreamingMessage force={force} {sw.ElapsedMilliseconds} ms");
            }
        }

        /// <summary>
        /// 滚动到最后一条会话：末尾条目完整可见，光标位于最后字符。
        /// <b>默认尊重用户的滚动位置</b>：用户手动拖过滚动条/滚轮离开末尾（autoScrollToEnd=false）时直接返回，
        /// 不再把视图拽回底部（否则流式期间的每次更新都会「抢回」滚动条）。force=true 时才无条件滚到底。
        /// </summary>
        public void EnsureLastTurnVisible(bool force = false)
        {
            if (items.Count == 0) return;
            if (!force && !autoScrollToEnd) return;
            // 先按当前缓存滚动到底（近似定位，行可能因校正变高）
            ScrollToEnd();
            // 实例化末尾条目并校正高度后可能超出视口，再滚一次并置光标
            // 末尾可能是「工作中…」指示行（非正文），光标要落在最后一条正文分片上
            var lastItem = items.LastOrDefault(i => i.Kind == ChatFlowItemKind.Assistant) ?? items[^1];
            Relayout();
            if (realized.TryGetValue(lastItem, out var row))
            {
                row.PlaceCaretEnd();
                ScrollToEnd();
            }
        }

        /// <summary>选中满足条件的回话。</summary>
        public void SelectTurns(Func<ChatTurn, bool> predicate)
        {
            if (DataSource == null) return;
            foreach (var turn in DataSource.Turns)
                turn.Selected = predicate(turn);
            SyncRowCheckStates();
            SelectionChanged?.Invoke(this, EventArgs.Empty);
        }

        /// <summary>同步所有已实例化行的复选框显示（数据侧 Selected 变化后调用）。</summary>
        public void SyncRowCheckStates()
        {
            foreach (var row in realized.Values)
                row.SyncCheckState();
        }

        /// <summary>取得回话在数据集中的索引。</summary>
        public int IndexOfTurn(ChatTurn turn) => DataSource?.Turns.ToList().IndexOf(turn) ?? -1;

        /// <summary>是否还有展开着的思维链区域（右键「折叠所有」的可用条件）。</summary>
        internal bool HasExpandedThinking
            => items.Any(i => i.Kind == ChatFlowItemKind.Assistant && i.ThinkingText != null && i.ThinkingExpanded);

        /// <summary>冷加载历史（打开灰图标的历史会话）时由宿主打开：折叠区与代码块一律默认收起，降低历史渲染量。
        /// 只影响还没建出来的行；会话活跃（发消息/切回运行）后宿主关掉它，新内容照常按默认策略展开。</summary>
        public bool ColdLoadMode { get; set; }

        /// <summary>折叠所有思维链区域（含分段）：逐段记成用户收起，再整表重排。</summary>
        internal void CollapseAllThinking()
        {
            bool changed = false;
            foreach (var item in items)
            {
                if (item.Kind != ChatFlowItemKind.Assistant || item.ThinkingText == null || !item.ThinkingExpanded) continue;
                if (item.Turn != null) thinkingTouched.Add((item.Turn, item.Phase));
                item.ToggleThinking();
                changed = true;
            }
            if (changed) DataSource?.RaiseChanged();
        }

        /// <summary>诊断信息：每行 FCTB 需求高度 vs 实际分配高度（差值&gt;2 表示文本被裁剪）。</summary>
        public string GetLayoutDiagnostics()
        {
            var sb = new System.Text.StringBuilder();
            sb.Append($"items={items.Count} realized={realized.Count} pool={rowPool.Count} totalH={totalHeight} view={ClientSize.Height} vbar={(vbar.Visible ? vbar.Value.ToString() : "-")}");
            foreach (var (item, row) in realized)
            {
                if (!row.Visible) continue;
                itemIndex.TryGetValue(item, out int idx);
                int clipped = row.GetClipping();
                sb.Append($" | [{idx}]{(item.IsUser ? "U" : "A")} y={row.Top} h={row.Height} clip={(clipped == 0 ? "OK" : clipped.ToString())} md={(row.IsMarkdownRendered ? "1" : "0")} think={(row.ThinkingScrolls ? "scroll" : "ok")}");
            }
            return sb.ToString();
        }

        /// <summary>诊断：顶部首行宿主消息替身是否显示（单测/宿主观察用）。</summary>
        internal bool StickyHostShown => stickyHost.Visible;

        /// <summary>诊断：首行替身条当前文案。</summary>
        internal string StickyHostText => stickyHost.Text;

        #endregion 公共操作

        #region 事件处理

        private void Row_SelectionToggled(ChatFlowItem item, bool checkedState)
        {
            // 勾选任一条 → 整个回话（问+答）联动选中；不完整回话只选已有条目
            item.Turn.Selected = checkedState;
            SyncRowCheckStates();
            SelectionChanged?.Invoke(this, EventArgs.Empty);
        }

        /// <summary>子行 FCTB 转发来的滚轮事件统一处理（避免行内滚动/缩放）。</summary>
        internal void ForwardWheel(int delta, bool ctrl)
        {
            if (ctrl)
            {
                float next = delta > 0 ? chatFont.Size + 1 : Math.Max(6, chatFont.Size - 1);
                if (Math.Abs(next - chatFont.Size) > 0.01f)
                    ChatFont = new Font(chatFont.FontFamily, next, chatFont.Style);
            }
            else if (vbar.Visible)
            {
                int lines = delta > 0 ? -vbar.SmallChange * 3 : vbar.SmallChange * 3;
                int target = Math.Max(vbar.Minimum, Math.Min(MaxScrollValue, vbar.Value + lines));
                // 先定跟随状态再滚：重排（ValueChanged 里触发）会按它决定是否贴底
                // 滚到底部恢复自动跟随；**向上滚（或任何离开末尾的动作）立即暂停自动跟随**
                autoScrollToEnd = target >= MaxScrollValue;
                PauseMarkdown();   // 滚轮翻历史：同用户拖动，先按纯文本排
                SetScrollValueInternal(target);
                // 重排与浮动按钮由 vbar_ValueChanged 完成；这里再调一次等于每格滚轮重排两遍
                UserScrolled?.Invoke(this, EventArgs.Empty);
            }
        }

        protected override void OnMouseWheel(MouseEventArgs e)
        {
            base.OnMouseWheel(e);
            ForwardWheel(e.Delta, ModifierKeys == Keys.Control);
            if (e is HandledMouseEventArgs hme) hme.Handled = true;
        }

        /// <summary>上一次的客户区尺寸：resize 时只按「新露出的那一条带」补画，不整屏重画。</summary>
        private Size lastClientSize;
        private bool lastClientSizeKnown;

        /// <summary>
        /// 尺寸变大时把新露出的条带立刻按底色补上一遍。
        /// WS_EX_COMPOSITED 下这条带在合成缓冲里是未初始化像素（深色主题接近黑、浅色主题是一块脏色），
        /// 要等整块重绘完成才会被盖住——拖动窗口边缘时就能看到一条闪过的异色。
        /// 不能拿 CreateGraphics 直接写窗口 DC：那样绕过合成缓冲，缓冲里仍是未初始化像素（黑方块）。
        /// 这里只标脏新露出的窄带并同步走一次 WM_PAINT，按条带面积绘制，与不设 ResizeRedraw 的初衷一致。
        /// </summary>
        private void FillExposedOnGrow(int fromW, int fromH)
        {
            var size = ClientSize;
            if (size.Width <= 0 || size.Height <= 0) return;
            if (size.Width <= fromW && size.Height <= fromH) return;
            if (!IsHandleCreated || !Visible) return;
            if (size.Width > fromW)
            {
                int x = Math.Min(fromW, size.Width);
                Invalidate(new Rectangle(x, 0, size.Width - x, size.Height));
            }
            if (size.Height > fromH)
            {
                int y = Math.Min(fromH, size.Height);
                Invalidate(new Rectangle(0, y, size.Width, size.Height - y));
            }
            Update();
        }

        protected override void OnResize(EventArgs e)
        {
            base.OnResize(e);
            // 先补露出的条带（下面几个早退分支都发生在「已经变大」之后，补画不能跟着一起被跳过）
            if (lastClientSizeKnown) FillExposedOnGrow(lastClientSize.Width, lastClientSize.Height);
            lastClientSize = ClientSize;
            lastClientSizeKnown = true;
            if (inLayout) return;
            // 宿主把渲染挂着（平铺视图正在改方块布局）：宽度一会儿还会变，现在按旧宽度重测一遍纯属白做。
            // 恢复时 SuspendRendering=false 会整表重建 + ClearHeights，按最终宽度重测。
            if (suspendRendering) { renderDirty = true; return; }
            // 宽度变化会改变换行 → 旧高度全部失效。释放已实例化行强制按新宽度重新 Bind 测量，
            // 否则残留旧高度/仅用估算，宽高不匹配会在底部留下大片空白（要向上滚才看得到文字）。
            // 拖动窗口边缘时 OnResize 每像素一次，每次都全量释放+重排会让拖动本身卡顿；
            // 拖动期间只把脏标记记下来，松手（resize 结束）后一次重排。
            if (resizeDebounce == null)
            {
                resizeDebounce = new System.Windows.Forms.Timer { Interval = 140 };
                resizeDebounce.Tick += (_, _) =>
                {
                    resizeDebounce.Stop();
                    if (IsDisposed || inLayout) return;
                    // 宿主正把渲染挂着（平铺视图改方块布局）：恢复时按最终宽度整表重建，这里别白测一遍
                    if (suspendRendering) { renderDirty = true; return; }
                    // 宽度变了要重测一屏行：markdown 散文块 0.3ms/字符、代码块 FCTB 整段重算，
                    // 逐行渲染就是「打开等待秒级」的主因。先按纯文本出帧（每行几毫秒），
                    // 180ms 后 UpgradeMarkdownRows 只把可见行补成 markdown。
                    PauseMarkdown();
                    ClearHeights();
                    foreach (var row in realized.Values.ToArray())
                        ReleaseRow(row);
                    UpdateScrollAndLayout();
                    LayoutJumpToEndButton();
                    LayoutJumpToTopButton();
                };
            }
            resizeDebounce.Stop();
            resizeDebounce.Start();
            // 拖动过程中什么都不动：宽度一变就重排会触发每行正文整段重算换行（一屏 5 行 = 170ms/像素），
            // 行位置又只取决于前缀和与滚动值（拖动时都不变）。宽度与高度留到松手后的 debounce 一次重排。
        }

        /// <summary>resize 结束后的重排节流：拖动期间不逐像素全量重排（每次全释放行+重测一屏 markdown）。</summary>
        private System.Windows.Forms.Timer resizeDebounce;

        /// <summary>隐藏时排过版：隐藏状态下 RichEdit 不排版，markdown 散文块量到的只有几十像素，
        /// 后台标签页里收尾的正文就按这个偏小高度落盘，切回来不重测就只剩开头一段、滚到底也看不到末尾。</summary>
        private bool laidOutHidden;

        protected override void OnVisibleChanged(EventArgs e)
        {
            base.OnVisibleChanged(e);
            if (!Visible) HideToolPopup();
            if (!Visible || !laidOutHidden) return;
            laidOutHidden = false;
            RemeasureLayout();
        }

        /// <summary>
        /// 顶部的「思考与工具过程」折叠头替身：原折叠头被滚出可见区后在这里顶替它，
        /// 文案/字体/横向位置/行高都与行内折叠头一致，点一下即折叠那一块。
        /// </summary>
        private sealed class StickyThinkingBar : Control
        {
            private readonly Font headerFont = new("Microsoft YaHei UI", 7.5F);

            /// <summary>文字左侧内缩（像素）：与行内折叠头的 x 对齐，底色仍铺满整行。</summary>
            public int TextIndent { get; set; }

            public StickyThinkingBar()
            {
                SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer
                    | ControlStyles.UserPaint, true);
                Font = headerFont;   // 与行内折叠头同字体
                Cursor = Cursors.Hand;
                TabStop = false;
                Visible = false;
            }

            /// <summary>滚轮转发给宿主（替身条悬在正文之上，滚轮仍应滚动聊天区）。</summary>
            protected override void OnMouseWheel(MouseEventArgs e)
            {
                (Parent as ChatFlowControl)?.ForwardWheel(e.Delta, ModifierKeys == Keys.Control);
                if (e is HandledMouseEventArgs hme) hme.Handled = true;
            }

            protected override void OnPaint(PaintEventArgs e)
            {
                using (var back = new SolidBrush(BackColor))
                    e.Graphics.FillRectangle(back, ClientRectangle);
                int indent = Math.Min(TextIndent, Math.Max(0, Width - 10));
                var rect = new Rectangle(indent, 0, Math.Max(10, Width - indent), Height);
                TextRenderer.DrawText(e.Graphics, Text, headerFont, rect, ForeColor,
                    TextFormatFlags.Left | TextFormatFlags.VerticalCenter
                    | TextFormatFlags.SingleLine | TextFormatFlags.NoPadding | TextFormatFlags.EndEllipsis);
            }

            protected override void Dispose(bool disposing)
            {
                if (disposing) headerFont.Dispose();
                base.Dispose(disposing);
            }
        }

        /// <summary>
        /// 顶部的首行宿主消息替身：会话第一条宿主提示被滚出可见区后在这里顶替它。
        /// 文字左侧与行内折叠头对齐、整行铺淡黄底；右侧留一个取消按钮，点空白处回顶部展开/收起。
        /// </summary>
        private sealed class StickyHostBar : Control
        {
            private readonly Font headerFont = new("Microsoft YaHei UI", 7.5F);

            /// <summary>文字左侧内缩（像素）：与行内折叠头的 x 对齐，底色仍铺满整行。</summary>
            public int TextIndent { get; set; }

            public event EventHandler ActivateClicked;
            public event EventHandler DismissClicked;

            public StickyHostBar()
            {
                SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer
                    | ControlStyles.UserPaint, true);
                Font = headerFont;   // 与行内折叠头同字体
                Cursor = Cursors.Hand;
                TabStop = false;
                Visible = false;
            }

            private int S(int value) => (int)Math.Round(value * DeviceDpi / 96.0);

            private Rectangle CloseBounds => new(Math.Max(0, Width - S(26)), 0, S(26), Height);

            /// <summary>滚轮转发给宿主（替身条悬在正文之上，滚轮仍应滚动聊天区）。</summary>
            protected override void OnMouseWheel(MouseEventArgs e)
            {
                (Parent as ChatFlowControl)?.ForwardWheel(e.Delta, ModifierKeys == Keys.Control);
                if (e is HandledMouseEventArgs hme) hme.Handled = true;
            }

            protected override void OnMouseUp(MouseEventArgs e)
            {
                base.OnMouseUp(e);
                if (e.Button != MouseButtons.Left) return;
                if (CloseBounds.Contains(e.Location)) DismissClicked?.Invoke(this, EventArgs.Empty);
                else ActivateClicked?.Invoke(this, EventArgs.Empty);
            }

            protected override void OnPaint(PaintEventArgs e)
            {
                using (var back = new SolidBrush(BackColor))
                    e.Graphics.FillRectangle(back, ClientRectangle);
                int indent = Math.Min(TextIndent, Math.Max(0, Width - 10));
                int textW = Math.Max(10, Width - indent - CloseBounds.Width);
                var rect = new Rectangle(indent, 0, textW, Height);
                TextRenderer.DrawText(e.Graphics, Text, headerFont, rect, ForeColor,
                    TextFormatFlags.Left | TextFormatFlags.VerticalCenter
                    | TextFormatFlags.SingleLine | TextFormatFlags.NoPadding | TextFormatFlags.EndEllipsis);

                // 右侧取消图标：小叉，点它只摘掉本次顶部冻结
                var close = CloseBounds;
                int cx = close.Left + close.Width / 2, cy = close.Top + close.Height / 2, r = S(4);
                using var pen = new Pen(ForeColor, Math.Max(1f, S(1)));
                pen.StartCap = System.Drawing.Drawing2D.LineCap.Round;
                pen.EndCap = System.Drawing.Drawing2D.LineCap.Round;
                e.Graphics.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
                e.Graphics.DrawLine(pen, cx - r, cy - r, cx + r, cy + r);
                e.Graphics.DrawLine(pen, cx - r, cy + r, cx + r, cy - r);
            }

            protected override void Dispose(bool disposing)
            {
                if (disposing) headerFont.Dispose();
                base.Dispose(disposing);
            }
        }

        /// <summary>
        /// 「跳到末尾 / 回到顶部」浮动按钮：圆形底 + 上下箭头（方向由 up 决定）。
        /// 用圆形 Region 裁掉方形边角 —— 深/浅底上都不会出现难看的透明方块边；配色取当前调色板。
        /// </summary>
        private sealed class JumpButton : Control
        {
            private bool hover;
            private readonly bool up;

            public JumpButton(bool up = false)
            {
                this.up = up;
                SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer
                    | ControlStyles.UserPaint | ControlStyles.SupportsTransparentBackColor, true);
                Size = new Size(36, 36);
                Cursor = Cursors.Hand;
                TabStop = false;
                BackColor = Color.Transparent;
                ApplyRegion();
            }

            private int S(int value) => (int)Math.Round(value * DeviceDpi / 96f);

            /// <summary>裁剪椭圆与绘制椭圆同心、直径一致；绘制内缩纹理由描边定义剪影，
            /// Region 不额外外扩（外扩会露出方框角），描边内缩让 AA 渐变完整落在裁剪区里。</summary>
            private void ApplyRegion() => Region = new Region(CirclePath(new Rectangle(0, 0, Width - 1, Height - 1)));

            protected override void OnHandleCreated(EventArgs e)
            {
                base.OnHandleCreated(e);
                Size = new Size(S(36), S(36));
                ApplyRegion();
            }

            protected override void OnSizeChanged(EventArgs e)
            {
                base.OnSizeChanged(e);
                ApplyRegion();
            }

            /// <summary>圆形路径：按控件矩形内切圆取 r 外扩 inflate 像素（GDI 硬裁剪无抗锯齿）。</summary>
            private static System.Drawing.Drawing2D.GraphicsPath CirclePath(Rectangle r, int inflate = 0)
            {
                var path = new System.Drawing.Drawing2D.GraphicsPath();
                path.AddEllipse(r.X - inflate, r.Y - inflate, r.Width + inflate * 2, r.Height + inflate * 2);
                return path;
            }

            protected override void OnMouseEnter(EventArgs e) { hover = true; Invalidate(); base.OnMouseEnter(e); }
            protected override void OnMouseLeave(EventArgs e) { hover = false; Invalidate(); base.OnMouseLeave(e); }

            /// <summary>滚轮转发给宿主（按钮悬浮在内容之上，滚轮仍应滚动聊天区）。</summary>
            protected override void OnMouseWheel(MouseEventArgs e)
            {
                (Parent as ChatFlowControl)?.ForwardWheel(e.Delta, ModifierKeys == Keys.Control);
                if (e is HandledMouseEventArgs hme) hme.Handled = true;
            }

            protected override void OnPaint(PaintEventArgs e)
            {
                var p = ChatTheme.Current;
                Color fill = p == null ? (hover ? Color.Gainsboro : Color.WhiteSmoke)
                                       : (hover ? p.MenuHover : p.Control);
                Color border = p?.Border ?? Color.Gray;
                var g = e.Graphics;
                g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
                // 描边以内缩 stroke 的路径为中心线，剪影与裁剪圆留出 1px 缓冲：
                // Region 无抗锯齿，直接贴着描边裁会切掉边缘渐变像素产生阶梯；留一圈缓冲让 AA 尾完整保留。
                float stroke = Math.Max(1f, S(1));
                float inset = Math.Max(1f, stroke);
                using (var br = new SolidBrush(fill)) g.FillEllipse(br, inset, inset, Width - inset * 2, Height - inset * 2);
                using (var pen = new Pen(border, stroke)) g.DrawEllipse(pen, inset + stroke / 2, inset + stroke / 2,
                    Width - (inset + stroke / 2) * 2, Height - (inset + stroke / 2) * 2);

                float cx = Width / 2f, cy = Height / 2f;
                using (var pen = new Pen(p?.Fore ?? Color.DimGray, Math.Max(1f, S(2) * 0.8f)))
                {
                    pen.StartCap = System.Drawing.Drawing2D.LineCap.Round;
                    pen.EndCap = System.Drawing.Drawing2D.LineCap.Round;
                    float dy = up ? S(3) : -S(3);
                    g.DrawLines(pen, new[]
                    {
                        new PointF(cx - S(4), cy + dy),
                        new PointF(cx, cy - dy),
                        new PointF(cx + S(4), cy + dy)
                    });
                }
            }
        }

        /// <summary>
        /// 滚动条的真实交互会向父窗口发 WM_VSCROLL：SB_ENDSCROLL(=8) 是松手/操作结束的唯一可靠信号，
        /// 其余（拖滑块、点箭头、点轨道、键盘）都算「正在操作」。
        /// 程序内设 vbar.Value 不发这条消息，因此宿主的 ScrollToEnd/ScrollToTurn 不会亮刻度、也不会被磁吸。
        /// </summary>
        protected override void WndProc(ref Message m)
        {
            if (m.Msg == 0x0115 && m.LParam == vbar.Handle)   // WM_VSCROLL
            {
                int code = (int)((long)m.WParam & 0xFFFF);
                if (code == 8) EndScrollDrag();   // SB_ENDSCROLL：松手/操作结束
                else BeginScrollDrag(fromMouse: true);
            }
            base.WndProc(ref m);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);
            if (items.Count == 0)
            {
                using var br = new SolidBrush(Color.DimGray);
                string tip = PlaceholderText;
                var sz = e.Graphics.MeasureString(tip, chatFont);
                e.Graphics.DrawString(tip, chatFont, br, (ClientSize.Width - sz.Width) / 2, 10);
            }
        }

        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            // 记下初始尺寸：否则「第一次尺寸变化就是变大」时 FillExposedOnGrow 没得比，
            // WS_EX_COMPOSITED 的离屏缓冲里那条新带保持未初始化像素（浅色主题下是黑的）。
            lastClientSize = ClientSize;
            lastClientSizeKnown = true;
            ClearHeights();
            UpdateScrollAndLayout();
        }

        #endregion 事件处理
    }

    /// <summary>一条可显示的聊天消息（回话的一部分：用户/助手）。</summary>
    public enum ChatFlowItemKind
    {
        User,
        Assistant,
        Card,
        Link,
        /// <summary>末尾的「思考中…」动画行（仅执行进行中出现，不承载消息内容）。</summary>
        Thinking,
        /// <summary>正文区的图片行（网格缩略图）。</summary>
        Picture,
    }

    /// <summary>聊天区内可点击链接被点击的事件参数（条目 + 种类 + 目标文本）。</summary>
        public sealed class ChatSurveyEventArgs : EventArgs
    {
        public ChatSurveyEventArgs(ChatSurvey survey, Dictionary<string, string> answers)
        {
            Survey = survey;
            Answers = answers;
        }

        public ChatSurvey Survey { get; }
        public Dictionary<string, string> Answers { get; }
    }

    /// <summary>聊天区操作（撤回/复制）事件参数：目标问答对。</summary>
    public sealed class ChatFlowActionEventArgs : EventArgs
    {
        public ChatFlowActionEventArgs(ChatTurn turn) => Turn = turn;

        public ChatTurn Turn { get; }
    }

    /// <summary>右键「操作」子菜单的一项：Key 由宿主定义并派发，Text 直接显示。</summary>
    public sealed record ChatSelectionAction(string Key, string Text);

    public sealed class ChatSelectionActionEventArgs : EventArgs
    {
        public ChatSelectionActionEventArgs(string key) => Key = key;

        public string Key { get; }
    }

    public sealed class ChatSurveyToggledEventArgs : EventArgs
    {
        public ChatSurveyToggledEventArgs(ChatSurvey survey, bool expanded)
        {
            Survey = survey;
            Expanded = expanded;
        }

        public ChatSurvey Survey { get; }
        public bool Expanded { get; }
    }
public sealed class ChatLinkClickedEventArgs : EventArgs
    {
        public ChatLinkClickedEventArgs(ChatFlowItem item, ChatTextStyler.ChatLinkKind kind, string target)
        {
            Item = item;
            Kind = kind;
            Target = target;
        }

        /// <summary>被点击链接所在的条目（行已回收时为 null 的兜底不会发生：点击必然发生在已实例化行上）。</summary>
        public ChatFlowItem Item { get; }

        public ChatTextStyler.ChatLinkKind Kind { get; }

        /// <summary>URL 文本或本地文件路径（与聊天区内显示的文本一致）。</summary>
        public string Target { get; }
    }

    /// <summary>点击 markdown 表格标签：携带所在条目与被点的那张表的 markdown 原文（宿主据此生成 LoopApp）。</summary>
    public sealed class ChatTableAppClickedEventArgs : EventArgs
    {
        public ChatTableAppClickedEventArgs(ChatFlowItem item, string text)
        {
            Item = item;
            Text = text;
        }

        public ChatFlowItem Item { get; }

        /// <summary>被点击的那张表的 markdown 原文（一条正文里有多张表时只回传被点的那张）。</summary>
        public string Text { get; }
    }

    /// <summary>点击轮次 gutter 的马形图标（真实任务评测，§6.3）后触发；宿主按 Item.Turn 打开浮窗。</summary>
    public sealed class ChatEvalTagClickedEventArgs : EventArgs
    {
        public ChatEvalTagClickedEventArgs(ChatFlowItem item) => Item = item;

        public ChatFlowItem Item { get; }
    }

    /// <summary>一条可显示的聊天消息（回话的一半：用户或助手）。</summary>
    public class ChatFlowItem    {
        public ChatFlowItem(ChatTurn turn, ChatFlowItemKind kind)
        {
            Turn = turn;
            Kind = kind;
        }

        public ChatTurn Turn { get; }
        public ChatFlowItemKind Kind { get; }
        /// <summary>分段序号（-1 = 不分段，按整轮显示）。</summary>
        internal int Phase { get; init; } = -1;
        internal bool IsPairEnd { get; set; }
        /// <summary>超长正文被拆片后的分片文本；null = 按 Turn 生成。</summary>
        internal string TextOverride { get; set; }
        /// <summary>超长思维链被拆片后的分片文本；null = 按 Turn 生成。</summary>
        private string thinkingJoined, thinkingTrace, thinkingCalls, thinkingReasoning;
        internal string ThinkingOverride { get; set; }
        /// <summary>思维链的后续分片：不再重复折叠头，展开时直接铺开。</summary>
        internal bool IsThinkingContinuation { get; set; }
        /// <summary>超长正文的后续分片：不重复显示思考区折叠头。</summary>
        internal bool IsContinuation { get; set; }
        public ChatSurvey Survey { get; init; }
        public ChatLink Link { get; init; }
        public ChatImageRow ImageRow { get; init; }
        public bool IsUser => Kind == ChatFlowItemKind.User;

        /// <summary>协作提示（agent 自动插入的仿用户消息）：只留一行标题，全文折叠在思考区里，界面用淡黄底区分。</summary>
        public bool Notice => IsUser && Turn?.Notice == true;   // only the user row: assistant items of the same turn keep normal colors

        /// <summary>自动提示的来源标签（协作提示 / 私信 / Puppet 动作…）；未分类时退回「协作提示」。</summary>
        public string NoticeLabel => NoticeKindText(Turn?.NoticeKind);

        /// <summary>正文位置正在显示流式状态行（等待模型响应/重试/命令仍在执行…）：整行用强调色，与正文区分。
        /// 执行中的工具行（&gt;&gt; 开头）不算状态行，保持工具行自己的配色。</summary>
        internal bool IsStatusLine
            => !IsUser && Turn != null && Turn.Streaming && Text.Length > 0
               && Text == Turn.ToolStatusText
               && !Text.TrimStart().StartsWith(">>", StringComparison.Ordinal);

        /// <summary>展示文本：助手条目在正文前附上可见的工具调用行（每次调用一行），示意 Agent 发起了工具/助理调用。
        /// 流式期间**不堆积已完成工具行**（历史 bug：正文底部堆到 11 行，与思考区轨迹重复）——正文为空时
        /// 先显示正在执行的工具行（<see cref="ChatTurn.ToolStatusText"/>，并行批次多行齐显、整批清除），
        /// 其次思维链尾部闪现（工具行独占窗口过后才有），两者都没有才退到本回合最近的工具行
        /// （<see cref="ChatTurn.LastToolLine"/>）；执行结束后一次性前置完整工具行。
        /// 思维区展开时正文只填模型输出的正文，不再闪现工具行或思维链尾部（信息已在思维区里看得到）。</summary>
        public string Text
        {
            get
            {
                if (Kind == ChatFlowItemKind.Thinking || Kind == ChatFlowItemKind.Picture) return string.Empty;
                if (TextOverride != null) return TextOverride;
                // 协作提示没有正文：正文区留空，只显示折叠头那行标题，详情点开再看
                if (IsUser && Notice) return string.Empty;
                if (Phase >= 0)
                {
                    string phaseAnswer = Phase < Turn.Phases.Count ? Turn.Phases[Phase].Answer : string.Empty;
                    // 末段正文还没出字时，思维区折叠着就显示工具行（执行中的行优先，其次思维链尾部闪现），
                    // 两者都没有才退到本回合最近的工具行；思维区展开时只等模型输出正文
                    if (phaseAnswer.Length == 0 && Turn.Streaming && Phase == Turn.Phases.Count - 1
                        && !ThinkingExpanded)
                        return Turn.ToolStatusText ?? Turn.FlashText ?? Turn.LastToolLine ?? string.Empty;
                    return phaseAnswer;
                }
                if (IsUser) return Turn.UserBody;
                if (Turn.Streaming)
                    return !string.IsNullOrEmpty(Turn.AssistantText) ? Turn.AssistantText
                        : ThinkingExpanded ? string.Empty
                        : Turn.ToolStatusText ?? Turn.FlashText ?? Turn.LastToolLine ?? string.Empty;
                // 正文只放答复；思维链与工具轨迹进思考区（FCTB，默认折叠）
                return Turn.AssistantText;
            }
        }

        /// <summary>正文为空、但工具行已经闪过的流式回合：正文 FCTB 保留一行高度不回落，
        /// 下一次工具行直接复用同一块，末尾内容不会随闪现反复上下跳。</summary>
        internal bool ReserveBody
            => Kind == ChatFlowItemKind.Assistant && Turn.Streaming
               && (Phase < 0 || Phase == Turn.Phases.Count - 1)
               && !ThinkingExpanded
               && Text.Length == 0
               && (Turn.ToolStatusText != null || Turn.ToolStepCount > 0 || Turn.FlashText != null);

        /// <summary>思考区内容（仅助手条目有；用户条目返回 null）。有时间线时整段原样进 FCTB，不做 markdown 渲染。</summary>
        public string ThinkingText
        {
            get
            {
                if (IsUser && Notice) return Turn.UserText;   // 协作提示：全文进折叠区
                if (IsUser || Kind == ChatFlowItemKind.Thinking || Kind == ChatFlowItemKind.Picture) return null;
                if (ThinkingOverride != null) return ThinkingOverride;
                if (IsContinuation) return null;
                if (Phase >= 0)
                {
                    string thinking = Phase < Turn.Phases.Count ? Turn.Phases[Phase].Thinking : null;
                    return string.IsNullOrEmpty(thinking) ? null : thinking;
                }
                if (!string.IsNullOrEmpty(Turn.TimelineText)) return Turn.TimelineText;
                // 拼接结果按三段源字符串缓存：同一 Bind 里 ThinkingText 被取多次，
                // 每次都 new List + Join 一遍思维链全文（数万字）纯属白做。
                string trace = Turn.ToolTraceText, calls = Turn.ToolCallLines, reasoning = Turn.ReasoningText;
                if (!ReferenceEquals(trace, thinkingTrace) || !ReferenceEquals(calls, thinkingCalls)
                    || !ReferenceEquals(reasoning, thinkingReasoning))
                {
                    thinkingTrace = trace;
                    thinkingCalls = calls;
                    thinkingReasoning = reasoning;
                    var parts = new List<string>(3);
                    if (!string.IsNullOrEmpty(trace)) parts.Add(trace);
                    else if (!string.IsNullOrEmpty(calls)) parts.Add(calls);
                    if (!string.IsNullOrEmpty(reasoning)) parts.Add(reasoning);
                    thinkingJoined = parts.Count == 0 ? null : string.Join("\n", parts);
                }
                return thinkingJoined;
            }
        }

        /// <summary>思考区折叠头文本：固定标题 + 本次任务汇总（步数与总耗时）。
        /// 纯推理回话没有工具步骤 → 退回旧行为：附上思考首行摘要，展开前也能看到内容开头。
        /// 按步分段的每一段同样附本段首行：只标「第 N 步」看不出这一段在干什么。</summary>
        public string ThinkingHeaderText
        {
            get
            {
                const string title = "思考与工具过程";
                if (IsUser && Notice) return NoticeTitle(Turn.UserText);
                if (IsUser) return title;
                // 按步分段（StepSpan>0）：每段标出它覆盖的步（一次模型请求一步）；合并过的段标范围。
                // 按轮分段现在也带锚点 Step，但 StepSpan=0，仍按旧行为不标步号，观感不变。
                if (Phase >= 0 && Phase < Turn.Phases.Count && Turn.Phases[Phase].Step > 0
                    && Turn.Phases[Phase].StepSpan > 0)
                {
                    var segment = Turn.Phases[Phase];
                    int last = segment.Step + Math.Max(1, segment.StepSpan) - 1;
                    string stepLabel = last > segment.Step ? $"第 {segment.Step}–{last} 步" : $"第 {segment.Step} 步";
                    string stepPreview = FirstLine(ThinkingText);
                    return stepPreview == null ? $"{title} · {stepLabel}" : $"{title} · {stepLabel} · {stepPreview}";
                }
                if (Phase > 0)
                {
                    // 后续分段不再沿用整轮步数统计：只标它自己的首行摘要
                    string phasePreview = FirstLine(ThinkingText);
                    return phasePreview == null ? title : $"{title} · {phasePreview}";
                }
                // 与「工作中…」胶囊、按步分段的「第 N 步」同口径：模型请求数；旧数据没有该字段才退回工具步
                int modelSteps = Turn.ModelSteps > 0 ? Turn.ModelSteps : Turn.ToolStepCount;
                string stats = modelSteps > 0 ? $" · {modelSteps} 模型步" : "";
                if (Turn.ToolTotalMs > 0) stats += $" · {FormatDuration(Turn.ToolTotalMs)}";
                if (stats.Length > 0) return title + stats;
                string preview = FirstLine(ThinkingText);
                return preview == null ? title : $"{title} · {preview}";
            }
        }

        /// <summary>协作提示的标题：来源标签 + 正文首行（过长截断），全文在折叠区里。</summary>
        private string NoticeTitle(string text)
        {
            string label = NoticeLabel;
            if (FirstLine(text) is not { } line) return label;
            // 安全回顾：统计清单很长（宿主原文），标题只留标签；结论行很短（「未发现可疑问题」/「2 条：…」），
            // 折在标题上一眼就能看完，详情在问题账本「安全审查」栏。
            if (string.Equals(Turn?.NoticeKind, "security", StringComparison.OrdinalIgnoreCase)
                && line.Length > 40)
                return label;
            return label.Length == 0 ? line : label + " · " + line;
        }

        /// <summary>自动提示的来源标签：宿主只给 key，文案在这里统一。</summary>
        internal static string NoticeKindText(string kind) => (kind ?? "").Trim().ToLowerInvariant() switch
        {
            "mention" => "会话私信",
            "puppet" => "Puppet 动作",
            // 壳自己塞进来的开场指令（如「让Agent辅助我配置」）：不是用户敲的
            "host" => "宿主提示",
            // 安全回顾：那一轮模型不产出正文，结论（有无可疑问题、几条）就折在这行标题上
            "security" => "安全回顾",
            // 上下文压缩（手动 /compact 与自动压缩）：摘要折在标题下
            "compact" => "上下文压缩",
            // 轮内回调的正文首行自带【后台回调】标签，标题直接用首行
            "background" => "",
            // 用户反馈（/complain、/debug）正文自带 [用户反馈] 标签，标题直接用首行
            "feedback" => "",
            _ => "协作提示"
        };

        /// <summary>首行摘要（≤60 字符）；无内容返回 null。</summary>
        private static string FirstLine(string text)
        {
            if (string.IsNullOrWhiteSpace(text)) return null;
            // 不整段 Split：按步分段后每段都要取一次，几万字的思维链 Split 出全部行纯属白做
            int cut = text.IndexOf('\n');
            string first = (cut < 0 ? text : text[..cut]).Trim();
            if (first.Length == 0) return null;
            return first.Length <= 60 ? first : first[..60] + "…";
        }

        /// <summary>耗时展示：毫秒 / 秒（1 位小数）。</summary>
        private static string FormatDuration(long ms)
            => ms < 1000 ? $"{ms}ms" : $"{ms / 1000.0:0.0}s";

        /// <summary>本次浏览里被强制折叠（向上回溯时新填出的历史行）：只影响显示，不改数据侧记录。</summary>
        internal bool ForceThinkingCollapsed { get; set; }

        /// <summary>冷加载历史时正文里的围栏代码块也默认收起（按行项记，不用全局静态：避免跨会话/跨标签串味）。</summary>
        internal bool ForceCodeCollapsed { get; set; }

        /// <summary>思考区是否展开（数据侧持有，跨重建保留；null=未交互按时间线有无决定：
        /// 有时间线（思维与工具交替）默认展开，否则看不到交错过程；纯推理仍折叠）。</summary>
        public bool ThinkingExpanded
            => !ForceThinkingCollapsed && (IsUser && Notice
                ? Turn.PhaseExpanded.TryGetValue(NoticePhaseKey, out bool shown) && shown   // 协作提示那一行默认收起，点开过才展开
                : Phase >= 0
                ? (Turn.PhaseExpanded.TryGetValue(Phase, out bool expanded) ? expanded : DefaultThinkingExpanded)
                : Turn.ThinkingExpanded ?? DefaultThinkingExpanded);

        /// <summary>协作提示那一行的折叠状态存进 PhaseExpanded 的专用键：不能借用分段下标（-1 是整轮不分段的条目，
        /// 整轮的 ThinkingExpanded 又是回答折叠区的默认值，共用一个开关会让点开提示连带展开整轮思考区）。</summary>
        private const int NoticePhaseKey = int.MinValue;

        /// <summary>没交互过的默认值：冷加载的历史轮次一律收起（降低打开历史时的渲染量）；
        /// 否则宿主的设置优先；没设时有时间线（思维与工具交替）就展开，纯推理仍折叠。</summary>
        private bool DefaultThinkingExpanded
            => Turn.ColdLoad ? false
            : Turn.ThinkingExpanded ?? !string.IsNullOrEmpty(Turn.TimelineText);

        /// <summary>切换思考区展开状态（重排由调用方触发）。</summary>
        public void ToggleThinking()
        {
            // 先按用户看到的当前状态取反，再撤掉浏览期的强制折叠
            bool expand = !ThinkingExpanded;
            ForceThinkingCollapsed = false;
            // 每个折叠区各记各的：分段共用一个开关会让后面几段跟着一起开合
            if (IsUser && Notice) Turn.PhaseExpanded[NoticePhaseKey] = expand;
            else if (Phase >= 0) Turn.PhaseExpanded[Phase] = expand;
            else Turn.ThinkingExpanded = expand;
        }
    }
}
