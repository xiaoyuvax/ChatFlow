using System.Text.Json.Serialization;

namespace ChatFlow
{
    /// <summary>一条聊天消息（本库的最小形态：角色 + 纯文本 + 附件）。</summary>
    public class ChatMessage
    {
        public ChatMessage()
        {
        }

        public ChatMessage(string role, string text)
        {
            Role = role;
            Text = text;
        }

        public string Role { get; set; } = string.Empty;

        public string Text { get; set; } = string.Empty;

        /// <summary>本消息携带的附件（文件名→字节），历史查看用。</summary>
        public Dictionary<string, byte[]> Attachments { get; set; }
    }

    /// <summary>一轮运行期间插进来的宿主消息（后台回调等）：只用于显示，不进模型上下文（正文已在 transcript 里）。</summary>
    public sealed class ChatNote
    {
        public string Text { get; set; }
        public string Kind { get; set; }

        /// <summary>到达时这一轮已经开始的模型请求数（0 = 开轮就插进来、还没发过请求；null = 不知道，
        /// 例如旧记录与上下文压缩摘要）：界面据此把它插在对应那一步的分段之后，而不是堆在整轮答复末尾。</summary>
        public int? Step { get; set; }
    }

    /// <summary>正文区的一组图片行：支持多图网格预览，点击打开大图预览窗。</summary>
    public sealed class ChatImageRow
    {
        public List<string> Paths { get; set; } = [];

        /// <summary>模型指定的行数（0 = 自动布局）。</summary>
        public int Rows { get; set; }

        /// <summary>模型指定的列数（0 = 自动布局）。</summary>
        public int Cols { get; set; }

        public string Caption { get; set; } = "";

        /// <summary>到达时这一轮已经开始的模型请求数（null = 不知道，例如旧记录）：
        /// 界面据此把它插在对应那一步的分段之后，而不是堆在整轮答复末尾。</summary>
        public int? Step { get; set; }
    }

    /// <summary>
    /// 一次问答回话（用户消息 + 助手回复），配对选中/删除等操作以此为原子单位。
    /// 助手正文之外的辅助文本（推理过程、工具调用轨迹）进入 Thinking 区：
    /// UI 默认折叠仅显示正文，用户可展开查看细节。
    /// </summary>
    public class ChatTurn
    {
        /// <summary>用户发出的消息（可能为 null：流式回复期间尚未创建下一条用户消息）。</summary>
        [JsonIgnore]
        public ChatMessage User { get; set; }

        /// <summary>助手回复（可能为 null：回复尚未生成完成时）。</summary>
        [JsonIgnore]
        public ChatMessage Assistant { get; set; }

        /// <summary>思考区：推理文本。</summary>
        [JsonIgnore]
        public string ReasoningText { get; set; } = string.Empty;

        /// <summary>思考区：工具调用轨迹（每行一条）。</summary>
        [JsonIgnore]
        public string ToolTraceText { get; set; } = string.Empty;

        /// <summary>聊天区可见的工具调用行（每次调用一行，长参折叠）。</summary>
        [JsonIgnore]
        public string ToolCallLines { get; set; } = string.Empty;

        /// <summary>
        /// 与 <see cref="ToolCallLines"/> 逐条对应的完整调用文本（参数不省略）：点开 gutter 图标看原文用。
        /// 按序号对齐（不是按行），条数与 ToolCallLines 的行数不一致（旧数据、错位）时按没有处理。
        /// </summary>
        [JsonIgnore]
        public List<string> ToolDetails { get; set; } = [];

        /// <summary>
        /// 记一条工具行的完整调用文本（与 <see cref="ToolCallLines"/> 同步追加）。
        /// 只留最近 <see cref="MaxToolDetails"/> 条：明细要随每拍快照传给界面，几百步的轮次全量带会把轮询撑爆；
        /// 旧条数被裁掉时按末尾对齐匹配，`ToolDetailOf` 找不到就退回显示行（不张冠李戴）。
        /// </summary>
        public const int MaxToolDetails = 40;

        /// <summary>追加一条完整调用文本（超出上限时丢最旧的）。</summary>
        public void AddToolDetail(string detail)
        {
            ToolDetails ??= [];
            ToolDetails.Add(detail ?? "");
            if (ToolDetails.Count > MaxToolDetails)
                ToolDetails.RemoveRange(0, ToolDetails.Count - MaxToolDetails);
        }

        /// <summary>某条显示行对应的完整调用文本；找不到（旧数据）返回 null，调用方退回显示行本身。
        /// 按「末尾对齐」找：明细可以比显示行短（超长轮次只留最近若干条，见 <see cref="AddToolDetail"/>），
        /// 但绝不张冠李戴——对不上就退回显示行。</summary>
        public string ToolDetailOf(string displayLine)
        {
            if (string.IsNullOrEmpty(displayLine) || string.IsNullOrEmpty(ToolCallLines)
                || ToolDetails == null || ToolDetails.Count == 0) return null;
            string[] calls = ToolCallLines.Replace("\r\n", "\n").Split('\n');
            string want = displayLine.TrimEnd('\r').Trim();
            int count = Math.Min(calls.Length, ToolDetails.Count);
            for (int k = 0; k < count; k++)
            {
                int ci = calls.Length - 1 - k, di = ToolDetails.Count - 1 - k;
                if (string.Equals(calls[ci].TrimEnd('\r').Trim(), want, StringComparison.Ordinal))
                    return string.IsNullOrEmpty(ToolDetails[di]) ? null : ToolDetails[di];
            }
            return null;
        }

        /// <summary>
        /// 思维片段与工具调用按发生顺序穿插后的文本（工具块形如 tool(args) · 1s）。
        /// 非空时聊天正文按这个顺序展示，思考区不再重复；旧数据为空则退回两段式。
        /// </summary>
        [JsonIgnore]
        public string TimelineText { get; set; } = string.Empty;

        /// <summary>
        /// 分段展示：按设置的分段方式切出的段，每段 =（起始步号、跨了几步、本段的思维与工具、本段正文）。
        /// 步号 0 = 不分步（按轮，旧行为）；空列表 = 更旧的记录（整轮一个折叠区）。
        /// </summary>
        [JsonIgnore]
        public List<(int Step, int StepSpan, string Thinking, string Answer)> Phases { get; } = [];

        /// <summary>宿主写入的 timeline.Version 快照：分段数据与 timeline 同步时跳过重建。</summary>
        [JsonIgnore]
        public int PhasesDirty { get; set; }

        /// <summary>
        /// 每段折叠区各自的展开状态（键 = Phases 下标）。整轮的 ThinkingExpanded 只服务不分段的旧数据，
        /// 分段后不能再共用一个值：用户展开第一段，不该把后面几段一起拉开。
        /// </summary>
        [JsonIgnore]
        public Dictionary<int, bool> PhaseExpanded { get; } = new();


        /// <summary>思考区汇总：已执行的工具调用步数。</summary>
        /// <summary>协作提示（agent 自动插入的仿用户消息）：界面折叠成一行标题、淡黄底区分。</summary>
        [JsonIgnore]
        public bool Notice { get; set; }

        /// <summary>自动提示的来源（collab / mention / puppet / other）：折叠头据此标来源，空 = 未分类。</summary>
        [JsonIgnore]
        public string NoticeKind { get; set; } = string.Empty;

        /// <summary>这一轮中途插进来的宿主消息（后台回调 / 同伴播报）：每条折成一行、淡黄底显示。</summary>
        [JsonIgnore]
        public List<ChatNote> Notes { get; set; } = [];

        /// <summary>真实任务评测（docs/DESIGN-HARNESS-EVOLUTION.md §6.3）：本轮合格且有终点快照 → gutter 显示马形图标；
        /// 按轮次实时算出，不进聊天历史。点击由宿主按 TurnIndex 打开浮窗。</summary>
        [JsonIgnore]
        public bool EvalEligible { get; set; }

        /// <summary>本轮在会话轮次里的下标（0 起；-1 = 未知）。宿主按它定位 case 的 sourceTurn。</summary>
        [JsonIgnore]
        public int EvalTurnIndex { get; set; } = -1;

        /// <summary>轮内宿主消息各自的展示条目（按正文缓存）：重建后点开的提示不又收回去，滚动锚点也还认得。</summary>
        [JsonIgnore]
        internal Dictionary<string, ChatTurn> NoteViews { get; } = new();

        /// <summary>这条不是真正的对话轮，而是一条轮内宿主消息的展示替身（后台回调等）：
        /// 不算轮次刻度、不进跳转菜单、不参与「一共几轮」。</summary>
        [JsonIgnore]
        internal bool IsNote { get; init; }

        /// <summary>轮内宿主消息替身所属的那一轮（滚动块按它把替身看成父轮的一部分）。</summary>
        [JsonIgnore]
        internal ChatTurn NoteOwner { get; set; }

        /// <summary>被用户的「立即」消息顶替（不是停止）：收尾时不补「（已停止）」之类占位文案。</summary>
        [JsonIgnore]
        public bool Superseded { get; set; }

        /// <summary>这一轮在远端快照里的序号（壳按锚点对齐后回填）：SuppressUi 回调轮的用户行为 null、
        /// 没有正文锚点，靠它跨帧保持身份，不会每帧被删掉重建（RemoteTurnAligner 对齐用）。</summary>
        [JsonIgnore]
        public int? RemoteIndex { get; set; }

        /// <summary>本轮已完成的工具调用数（列表/账本/评测的「工具步」口径）。</summary>
        [JsonIgnore]
        public int ToolStepCount { get; set; }

        /// <summary>本轮已开始的模型请求数（界面「一步」的口径，与折叠头「第 N 步」同源）。</summary>
        [JsonIgnore]
        public int ModelSteps { get; set; }

        /// <summary>思考区汇总：工具调用总耗时（毫秒）。</summary>
        [JsonIgnore]
        public long ToolTotalMs { get; set; }

        /// <summary>思考区折叠状态（数据侧持有；null=未交互，按有内容即折叠）。</summary>
        [JsonIgnore]
        public bool? ThinkingExpanded { get; set; }

        /// <summary>冷加载的历史轮次（本次启动前活跃的会话在打开时载入）：折叠区一律默认收起，降低历史渲染量。不落盘。</summary>
        [JsonIgnore]
        public bool ColdLoad { get; set; }

        /// <summary>流式进行中（true：正文为空时 UI 显示「思考中……」占位）。</summary>
        [JsonIgnore]
        public bool Streaming { get; set; }

        /// <summary>流式期间「正在调用某工具」的实时状态文本（多行 = 并行批次同时执行）。
        /// 由 <see cref="ToolStarted"/>/<see cref="ToolsFinished"/> 维护。</summary>
        [JsonIgnore]
        public string ToolStatusText { get; set; }

        /// <summary>工具闪现区内容（思维链尾部半行）：没有正文、也没有工具行时，
        /// 由 ChatFlowControl 按节拍算好写进来，正文 FCTB 直接显示它。
        /// 宿主不写这个字段；只在流式期间有意义，落盘时丢弃。</summary>
        [JsonIgnore]
        public string FlashText { get; set; }

        /// <summary>记录一个开始执行的工具行：并行批次同时显示，同一行不重复叠加。</summary>
        public void ToolStarted(string line)
        {
            if (string.IsNullOrEmpty(line)) return;
            ToolStatusText = string.IsNullOrEmpty(ToolStatusText) ? line
                : ToolStatusText.Contains(line) ? ToolStatusText
                : ToolStatusText + "\n" + line;
        }

        /// <summary>一批工具收尾：正文区的执行中提示整批清除，残留的思维链闪现一并让位给工具行。</summary>
        public void ToolsFinished()
        {
            ToolStatusText = null;
            FlashText = null;
        }

        /// <summary>最近一条已完成的工具行（整轮累计里最后一行非空文本）；没有返回 null。
        /// 正文区在没有正文时的兜底显示：思维链尾部闪现还没算出来（或工具行刚变化）时显示它。</summary>
        [JsonIgnore]
        public string LastToolLine
        {
            get
            {
                string lines = ToolCallLines;
                if (string.IsNullOrEmpty(lines)) return null;
                int end = lines.Length;
                while (end > 0)
                {
                    int start = lines.LastIndexOf('\n', end - 1) + 1;
                    string line = lines[start..end].Trim();
                    if (line.Length > 0) return line;
                    end = start - 1;
                }
                return null;
            }
        }

        /// <summary>是否有思考区内容（决定折叠头是否显示）。</summary>
        [JsonIgnore]
        public bool HasThinking => !string.IsNullOrEmpty(ReasoningText) || !string.IsNullOrEmpty(ToolTraceText);

        /// <summary>正文区的图片行（按步锚点穿插在分段之间，无步锚点时排在助手正文之后）。</summary>
        [JsonIgnore]
        public List<ChatImageRow> ImageRows { get; set; } = [];

        /// <summary>本回话用户消息携带的附件（文件名→字节）。</summary>
        [JsonIgnore]
        public Dictionary<string, byte[]> Attachments { get; set; }

        /// <summary>UI 勾选状态；勾选任一条会置位整个回话。</summary>
        [JsonIgnore]
        public bool Selected
        {
            get => _selected;
            set
            {
                if (_selected == value) return;
                _selected = value;
            }
        }
        private bool _selected;

        [JsonIgnore]
        public string UserText
        {
            get => User?.Text ?? string.Empty;
            set { if (User != null) User.Text = value; }
        }

        /// <summary>宿主拼在用户消息前面的说明块（技能展开、TCF 启用提示）：界面按宿主消息样式单独显示；
        /// 文本本身仍整条作为这一轮的用户消息，只是正文区只画用户自己写的部分。
        /// 不用调用方逐个赋值：<see cref="HostPrefixOf"/> 在首次读取时按正文首行标记自己算一次
        /// （壳的装配路径有三条，漏一条就会把整块提示画进用户气泡、把自己那句话挤到看不见）。</summary>
        [JsonIgnore]
        public string HostPrefix
        {
            get
            {
                if (_hostPrefixResolved) return _hostPrefix;
                _hostPrefixResolved = true;
                return _hostPrefix = HostPrefixOf(UserText);
            }
            set
            {
                _hostPrefix = value ?? string.Empty;
                _hostPrefixResolved = true;
            }
        }
        private string _hostPrefix = string.Empty;
        private bool _hostPrefixResolved;

        /// <summary>宿主说明块的首行标记：与 OpenLoop.Core.Agent.HostPrompt.Leads 同一口径
        /// （ChatFlow 不引用 Core，两边各自保留一份；改标记时一起改）。</summary>
        private static readonly string[] HostLeads = ["[目标编辑面] ", "使用技能「"];

        /// <summary>
        /// 按首行标记切出宿主说明块（首个空行之前）；没有标记、或切完没有用户正文时返回空串。
        /// shortcut: 以首个空行作为说明块与正文的分界，说明块内部加空行会切错。
        /// </summary>
        private static string HostPrefixOf(string text)
        {
            if (string.IsNullOrEmpty(text)) return string.Empty;
            if (!Array.Exists(HostLeads, lead => text.StartsWith(lead, StringComparison.Ordinal)))
                return string.Empty;
            int at = 0;
            while (at < text.Length)
            {
                string rest = text[at..];
                if (!Array.Exists(HostLeads, lead => rest.StartsWith(lead, StringComparison.Ordinal))) break;
                int sep = BlankLineEnd(rest);
                if (sep < 0) break;
                at += sep;
            }
            if (at == 0) return string.Empty;
            string body = text[at..].TrimStart('\r', '\n');
            // 只剩宿主说明、没有用户正文：不切，免得留下一个空的用户气泡
            return body.Length == 0 ? string.Empty : text[..at].TrimEnd('\r', '\n');
        }

        /// <summary>首个空行（两个连续换行）之后的偏移；没有返回 -1。CRLF/LF 都认。</summary>
        private static int BlankLineEnd(string text)
        {
            for (int i = 0; i < text.Length;)
            {
                int len = BreakLength(text, i);
                if (len == 0) { i++; continue; }
                int next = i + len;
                if (BreakLength(text, next) > 0) return next + BreakLength(text, next);
                i = next;
            }
            return -1;
        }

        private static int BreakLength(string text, int i)
            => i >= text.Length ? 0
                : text[i] == '\r' ? (i + 1 < text.Length && text[i + 1] == '\n' ? 2 : 1)
                : text[i] == '\n' ? 1
                : 0;

        /// <summary>用户自己写的那段（去掉宿主说明块）；正文与「最宽行」都按它算。</summary>
        [JsonIgnore]
        public string UserBody
            => HostPrefix.Length > 0 && UserText.StartsWith(HostPrefix, StringComparison.Ordinal)
                ? UserText[HostPrefix.Length..].TrimStart('\r', '\n')
                : UserText;

        /// <summary>宿主说明块单独显示时用的那一轮（缓存：重建条目后展开/收起状态还在）。</summary>
        [JsonIgnore]
        public ChatTurn HostView { get; set; }

        [JsonIgnore]
        public string AssistantText
        {
            get => Assistant?.Text ?? string.Empty;
            set { if (Assistant != null) Assistant.Text = value; }
        }
    }

    /// <summary>
    /// 聊天数据集（含 system 消息与回话序列）。是 ChatFlowControl 的直接数据源。
    /// </summary>
    public class ChatTurnBook
    {
        private readonly List<ChatTurn> turns = [];

        /// <summary>回话增删/文本变化时触发（控件全量刷新自身）。</summary>
        public event EventHandler TurnChanged;

        public SystemMessageWrapper SystemMessage { get; set; }

        public IReadOnlyList<ChatTurn> Turns => turns;

        public void RaiseChanged() => TurnChanged?.Invoke(this, EventArgs.Empty);

        public void RaiseTextChanged() => TurnChanged?.Invoke(this, EventArgs.Empty);

        public void Clear()
        {
            turns.Clear();
            SystemMessage = null;
            RaiseChanged();
        }

        public void AddTurn(ChatTurn turn)
        {
            turns.Add(turn);
            RaiseChanged();
        }

        /// <summary>把轮插到指定位置（远端快照按锚点对齐后中间缺轮时补建；尾部插入等同 AddTurn）。</summary>
        public void InsertTurn(int index, ChatTurn turn)
        {
            turns.Insert(Math.Clamp(index, 0, turns.Count), turn);
            RaiseChanged();
        }

        /// <summary>轮在本体里的下标（引用相等）；不在则 -1。</summary>
        public int IndexOf(ChatTurn turn)
            => turn == null ? -1 : turns.FindIndex(t => ReferenceEquals(t, turn));

        public void RemoveTurns(HashSet<ChatTurn> set)
        {
            turns.RemoveAll(t => set.Contains(t));
            RaiseChanged();
        }

        public void ReplaceAll(IEnumerable<ChatTurn> newTurns, ChatMessage systemMessage)
        {
            turns.Clear();
            turns.AddRange(newTurns);
            SystemMessage = systemMessage != null ? new SystemMessageWrapper(systemMessage) : null;
            RaiseChanged();
        }
    }

    /// <summary>System 消息包装（不属于任何回话）。</summary>
    public class SystemMessageWrapper
    {
        public SystemMessageWrapper(ChatMessage message) => Message = message;

        public ChatMessage Message { get; set; }

        public string Text => Message?.Text ?? string.Empty;
    }
}
