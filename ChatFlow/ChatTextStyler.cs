using System.Text.RegularExpressions;
using FastColoredTextBoxNS;
using FastColoredTextBoxNS.Text;
using FastColoredTextBoxNS.Types;

namespace ChatFlow
{
    /// <summary>
    /// 聊天文本美化器：regex 驱动的实时样式 + 结构化折叠（基于 FCTB 的 SetStyle / FoldingMarkers）。
    /// 正文样式：**粗体**、*斜体*、`行内代码`、```代码块```（左边框，可折叠）、URL、本地文件路径、井号标题。
    /// 思考区样式：» 工具调用行（琥珀粗体）、→ 成功/失败（绿/红）、输出行（灰）、【附件】标题、🧠 标记。
    /// 折叠：``` 围栏成对折叠，长代码块默认收起（点击行左 ○ 标记展开）；【附件】/🧠/» 行到下一个空行折叠为块。
    /// 标记字符一律选用 Consolas 可渲染的字形（emoji 会显示成方框）。
    /// 只读渲染增强，不改变文本内容；每次赋文本后全量重算（流式重建安全）。
    /// </summary>
    public static class ChatTextStyler
    {
        // ============ 样式（按当前主题重建；FCTB 渲染期只读。Style 为抽象类，实际用 TextStyle） ============
        private static Style CodeBlockStyle, PathStyle, ToolCallStyle, ToolOkStyle, ToolFailStyle, ToolOutputStyle,
            AttachmentStyle, ReasoningMarkStyle, PromptBlockStyle, ResMarkStyle, FailureStyle, NoticeStyle,
            HighlightStyle, SessionLinkStyle, FindingLinkStyle;

        private static int _paletteStamp = int.MinValue;

        /// <summary>按当前主题（浅色 = 原硬编码配色）重建样式；调色板未变则跳过。主题切换时由 ChatFlowControl 调用。</summary>
        internal static void EnsureStyles()
        {
            var p = ChatTheme.Current;
            int stamp = p?.GetHashCode() ?? 0;
            if (_paletteStamp == stamp && ToolCallStyle != null) return;
            _paletteStamp = stamp;
            if (p == null)
            {
                CodeBlockStyle = new TextStyle(Brushes.Gray, null, FontStyle.Regular);
                PathStyle = new TextStyle(Brushes.Teal, null, FontStyle.Regular);
                ToolCallStyle = new TextStyle(Brushes.DarkGoldenrod, null, FontStyle.Bold);
                ToolOkStyle = new TextStyle(Brushes.SeaGreen, null, FontStyle.Bold);
                // 「失败」标记与失败轮前缀同色（深红）：工具行/状态行里两类失败一个口径
                ToolFailStyle = new TextStyle(new SolidBrush(FailureFore), null, FontStyle.Bold);
                ToolOutputStyle = new TextStyle(Brushes.Gray, null, FontStyle.Regular);
                AttachmentStyle = new TextStyle(Brushes.SteelBlue, null, FontStyle.Bold);
                ReasoningMarkStyle = new TextStyle(Brushes.Gray, null, FontStyle.Italic);
                // 提示词块：只换字色（不铺字符底色）——深青字在白底上对比充足（浅色主题）
                PromptBlockStyle = new TextStyle(new SolidBrush(Color.FromArgb(0x2F, 0x6F, 0x5F)), null, FontStyle.Regular);
                // 分辨率档位词（1K/2K/4K/8K…）：深青加粗字，提醒用户留意这类词（同样不加字符底色）
                ResMarkStyle = new TextStyle(new SolidBrush(Color.FromArgb(0x0E, 0x74, 0x90)), null, FontStyle.Bold);
                SessionLinkStyle = new TextStyle(new SolidBrush(Color.FromArgb(0x72, 0x2E, 0xD1)), null, FontStyle.Underline | FontStyle.Bold);
                FindingLinkStyle = new TextStyle(new SolidBrush(Color.FromArgb(0xA0, 0x4E, 0x00)), null, FontStyle.Underline);
            }
            else
            {
                Brush B(Color c) => new SolidBrush(c);
                CodeBlockStyle = new TextStyle(B(p.ForeDim), null, FontStyle.Regular);
                PathStyle = new TextStyle(B(Color.FromArgb(0x6F, 0xCF, 0xCF)), null, FontStyle.Regular);
                ToolCallStyle = new TextStyle(B(Color.FromArgb(0xE7, 0xC4, 0x6A)), null, FontStyle.Bold);
                ToolOkStyle = new TextStyle(B(Color.FromArgb(0x7F, 0xDB, 0x9A)), null, FontStyle.Bold);
                ToolFailStyle = new TextStyle(B(FailureFore), null, FontStyle.Bold);
                ToolOutputStyle = new TextStyle(B(p.ForeDim), null, FontStyle.Regular);
                AttachmentStyle = new TextStyle(B(p.Accent), null, FontStyle.Bold);
                ReasoningMarkStyle = new TextStyle(B(p.ForeDim), null, FontStyle.Italic);
                // 提示词块：深色底上改用低饱和薄荷字（#3A3E44 上对比 ≈7:1），同样不铺字符底色
                PromptBlockStyle = new TextStyle(B(Color.FromArgb(0x9C, 0xD8, 0xC4)), null, FontStyle.Regular);
                // 分辨率档位词：亮青加粗字（深色底上清晰，且不刺眼）
                ResMarkStyle = new TextStyle(B(Color.FromArgb(0x7F, 0xE3, 0xE3)), null, FontStyle.Bold);
                SessionLinkStyle = new TextStyle(B(Color.FromArgb(0xD3, 0xAD, 0xF7)), null, FontStyle.Underline | FontStyle.Bold);
                FindingLinkStyle = new TextStyle(B(Color.FromArgb(0xF5, 0xB9, 0x7A)), null, FontStyle.Underline);
            }
            // 失败轮正文前缀：深色主题下深红看不清，跟着主题提亮一档
            FailureStyle = new TextStyle(new SolidBrush(FailureFore), null, FontStyle.Bold);
            // 宿主声明（预算/上限、空正文/拦截、停止/中断、压缩进度）的首句：强调色加粗
            NoticeStyle = new TextStyle(new SolidBrush(NoticeFore), null, FontStyle.Bold);
            // 全文搜索跳转后的命中关键字：强调色淡底 + 加粗（与列表子行同一套观感）
            HighlightBack = Color.FromArgb(
                (int)Math.Round(255 - (255 - HighlightFore.R) * 0.30),
                (int)Math.Round(255 - (255 - HighlightFore.G) * 0.30),
                (int)Math.Round(255 - (255 - HighlightFore.B) * 0.30));
            HighlightStyle = new TextStyle(new SolidBrush(HighlightFore), new SolidBrush(HighlightBack), FontStyle.Bold);
        }

        /// <summary>命中关键字的字色：不跟主题还乱，沿用强调色。</summary>
        private static Color HighlightFore
            => ChatTheme.Current != null ? ChatTheme.Current.Accent : Color.FromArgb(0x00, 0x66, 0xCC);

        /// <summary>命中关键字的底色（强调色淡底）：浅色在白底上看得清，深色也不刺眼。</summary>
        internal static Color HighlightBack { get; private set; } = Color.Empty;

        /// <summary>宿主声明类正文（失败原因、护栏收尾、预算/上限、空正文/拦截、停止/中断、压缩进度）
        /// 的统一强调字色，与模型正文区分；改色只改这里（暂用原「执行失败：」后半段的字色）。</summary>
        public static Color NoticeFore
            => ChatTheme.Current is { } p ? p.ChatThinkingFore : Color.FromArgb(0x5F, 0x6E, 0x7E);

        /// <summary>护栏柔性收尾正文的前缀（与 OpenLoop.Core.Messages.ServerNotice.GuardStopped 同一口径）。</summary>
        private const string GuardPrefix = "（本轮提前收尾）";

        /// <summary>首句声明用强调色的宿主文案（均锚定在正文开头）：预算/上限、空正文/拦截、停止/中断、压缩进度。</summary>
        private static readonly Regex[] NoticeHeadRegexes =
        [
            // 「已达单次任务步数上限（120 步，已自动追加 1 次）。」
            new(@"^已达单次任务[^（\n]*（[^）\n]*）。?", RegexOptions.Compiled),
            // 壳侧空正文/拦截：「（模型没有返回正文。）」「（上游以内容策略拦截了本次回答，未返回正文。）」
            new(@"^（(?:模型没有返回正文|上游以内容策略拦截了本次回答|模型只返回了安全判定)[^）\n]*）", RegexOptions.Compiled),
            // Core 侧空正文/拦截：「模型这次没有返回正文。」「模型这次被安全策略拦下了（没有返回正文）。」
            new(@"^模型这次(?:没有返回正文|被安全策略拦下了)[^\n]*?(?:。|$)", RegexOptions.Compiled),
            // 停止/中断：「（已停止）」「（进程中断，这一轮没有跑完…）」「（本轮没有产出正文…）」
            new(@"^（(?:已停止|进程中断|本轮没有产出正文)[^）\n]*）", RegexOptions.Compiled),
            // 宿主行（压缩上下文）：整行都是壳写的声明（进度、失败、未压缩、已完成）
            new(@"^正在压缩上下文…（最长约 2 分钟）", RegexOptions.Compiled),
            new(@"^(?:压缩失败|未压缩|已压缩上下文)：[^\n]*", RegexOptions.Compiled),
        ];

        /// <summary>正文首句是否属于宿主声明类（<see cref="NoticeHeadRegexes"/>）。</summary>
        public static bool HasNoticeHead(string text)
            => !string.IsNullOrEmpty(text) && NoticeHeadRegexes.Any(r => r.IsMatch(text));

        /// <summary>护栏「柔性收尾」正文：整段用强调色，与模型正文区分。</summary>
        public static bool IsGuardStop(string text)
            => text != null && text.TrimStart().StartsWith(GuardPrefix, StringComparison.Ordinal);

        /// <summary>失败轮前缀字色（调色板给了就用调色板的，否则浅色主题用深红）。</summary>
        private static Color FailureFore
            => ChatTheme.Current is { } p && p.FailureFore != Color.Empty
                ? p.FailureFore
                : Color.FromArgb(0x8B, 0x00, 0x00);

        private static string _failurePrefix = "";

        /// <summary>宿主声明「这不是模型正文、是执行失败说明」的正文前缀（如「执行失败：」）：
        /// 前缀用深红加粗、整段用弱化字色。空 = 不识别（ChatFlow 不认识宿主文案）。</summary>
        public static string FailurePrefix
        {
            get => _failurePrefix;
            set
            {
                _failurePrefix = value ?? "";
                _failureRegex = null;
            }
        }

        private static Regex _failureRegex;

        private static Regex FailureStartRegex
            => _failureRegex ??= new Regex(@"^\s*" + Regex.Escape(_failurePrefix));

        /// <summary>正文是否以失败前缀开头（宿主拼的失败说明，不是模型回复）。</summary>
        public static bool IsFailure(string text)
            => _failurePrefix.Length > 0 && text != null
               && text.TrimStart().StartsWith(_failurePrefix, StringComparison.Ordinal);

        private static Style[] AllStyles =>
        [
            CodeBlockStyle, PathStyle,
            ToolCallStyle, ToolOkStyle, ToolFailStyle, ToolOutputStyle, AttachmentStyle, ReasoningMarkStyle,
            PromptBlockStyle, ResMarkStyle, FailureStyle, NoticeStyle, HighlightStyle, SessionLinkStyle, FindingLinkStyle
        ];

        // ============ 正则（^ 锚点配 Multiline：逐行生效） ============
        private static readonly Regex FenceRegex = new(@"^```.*$", RegexOptions.Compiled | RegexOptions.Multiline);
        // 起点不能用 \b：.NET 的 \w 含 CJK，「见https://x」两侧都是词字符，\b 不成立就漏识别。
        private static readonly Regex ToolCallRegex = new(@"^»\s*(#\d+\s+)?\S+\s*\(.*$", RegexOptions.Compiled | RegexOptions.Multiline);
        // 新格式「 >> Tool[args] · 348ms」/ 原生「 >> > Tool[args]」：只认这个形状，正文里的普通函数调用不会被当成工具行
        private static readonly Regex ToolLineRegex = new(
            @"^[ \t]*>>[ \t]+(?:>[ \t]+)?(?<name>[A-Za-z_][\w\-\.]*)\[.*$", RegexOptions.Compiled | RegexOptions.Multiline);
        // 旧版时间线格式「[工具] tool(args) · 348ms」（前缀已停用，只为历史会话保留着色）
        private static readonly Regex TimelineToolRegex = new(
            @"^\[工具\]\s+[A-Za-z_][\w\-\.]*(?=\()", RegexOptions.Compiled | RegexOptions.Multiline);
        private static readonly Regex ToolOkRegex = new(@"→\s*成功", RegexOptions.Compiled);
        private static readonly Regex ToolFailRegex = new(@"(?:→\s*失败|·\s*失败)", RegexOptions.Compiled);
        private static readonly Regex ToolOutputRegex = new(@"^\s+(输出|data|error)\s*:.*$", RegexOptions.Compiled | RegexOptions.Multiline);
        private static readonly Regex AttachmentHeaderRegex = new(@"^【附件\s+[^】]*】\r?$", RegexOptions.Compiled | RegexOptions.Multiline);
        private static readonly Regex ReasoningMarkRegex = new(@"^🧠\s*(?<text>.*)$", RegexOptions.Compiled | RegexOptions.Multiline);
        /// <summary>思考区可折叠块的首行：附件标题 / 🧠 思考标记 / » 旧格式工具轨迹行。
        /// 新格式工具行（&gt;&gt; Tool[...]）是自足的一行，后面没有缩进的输出块，不能当折叠起点
        /// ——否则它会把后面的正文一段吞进折叠区。</summary>
        private static readonly Regex FoldableStartRegex = new(@"^(【附件\s+[^】]*】|🧠|»)", RegexOptions.Compiled | RegexOptions.Multiline);

        /// <summary>提示词块行首的 markdown 引用号（模型常用 &gt; 逐行标注提示词）。</summary>
        private static readonly Regex BlockquoteLineRegex = new(@"^>\s?", RegexOptions.Compiled);

        /// <summary>
        /// 分辨率档位词：1K / 2K / 4K / 8K 之类（前后不接字母数字，避免 4Kindle 之类误伤）。
        /// 这类词极易被当成「分辨率参数」，聊天区高亮出来提醒用户留意。
        /// </summary>
        private static readonly Regex ResolutionWordRegex = new(
            @"(?<![A-Za-z0-9])\d{1,2}\s?[Kk](?![A-Za-z0-9])", RegexOptions.Compiled);

        /// <summary>负面提示词段头（正文里的提示词一部分：与正向一起变色）。</summary>
        private static readonly Regex NegativePromptLineRegex = new(
            @"^\s*(【负面提示词】|【负面提示词[:：]|【负面提示】|负面提示词[:：]|负面[:：]|negative[ _]?prompt[:：]?)",
            RegexOptions.Compiled | RegexOptions.IgnoreCase);

        // ============ 可点击链接（URL / 图像文件路径） ============

        /// <summary>可点击链接种类：URL 交由宿主外部处理，图像/文本文件路径交由宿主本地预览。</summary>
        public enum ChatLinkKind
        {
            Url,
            ImageFile,
            File,
            /// <summary>会话 id（A-xxxxxxxx / I-xxxxxxxx）：宿主按 id 打开对应会话。</summary>
            Session,
            /// <summary>findings 账本编号（F-/V-/S-/M-xxxxxxxx）：悬停显示详情，点击打开账本。</summary>
            Finding,
        }

        /// <summary>文本中的一个可点击链接（绝对字符区间 + 目标文本）。</summary>
        public readonly record struct ChatLink(int Start, int Length, ChatLinkKind Kind, string Target);

        /// <summary>收集文本中可点击的链接：URL + 本地文件路径（图像单独一类，其余交给宿主的文件预览）。
        /// <paramref name="resolveMention"/> 把 <c>@标题</c> 解析成会话 id（查不到返回 null）：只有宿主知道会话标题。</summary>
        public static List<ChatLink> CollectLinks(string text, Func<string, string> resolveMention = null)
        {
            var links = new List<ChatLink>();
            if (string.IsNullOrEmpty(text)) return links;
            string s = NormalizeNewlines(text);
            var lineStarts = new List<int> { 0 };
            for (int i = 0; i < s.Length; i++)
                if (s[i] == '\n') lineStarts.Add(i + 1);
            // 识别规则只有一份：FCTB 的 MarkdownLinkScanner。这里只把行内偏移换成绝对偏移并区分图像文件
            foreach (var link in MarkdownLinkScanner.Collect(s, resolveMention))
            {
                if (link.Line >= lineStarts.Count) continue;
                var kind = link.Kind switch
                {
                    MarkdownLinkKind.Url => ChatLinkKind.Url,
                    MarkdownLinkKind.Session => ChatLinkKind.Session,
                    MarkdownLinkKind.Finding => ChatLinkKind.Finding,
                    _ => ChatMedia.IsImage(link.Target) ? ChatLinkKind.ImageFile : ChatLinkKind.File,
                };
                // 聊天里只把「文件」当链接：无扩展名的目录路径多是命令参数，点开没有意义
                if (kind == ChatLinkKind.File && !HasExtension(link.Target)) continue;
                links.Add(new ChatLink(lineStarts[link.Line] + link.Start, link.Length, kind, link.Target));
            }
            return links;
        }

        // ============ 路径 / URL 的区间识别（高亮与点击共用同一套边界规则） ============

        /// <summary>路径末段带扩展名（含点且点不是最后一个字符）。</summary>
        private static bool HasExtension(string path)
        {
            int slash = Math.Max(path.LastIndexOf('/'), path.LastIndexOf('\\'));
            int dot = path.LastIndexOf('.');
            return dot > slash && dot < path.Length - 1;
        }

        /// <summary>文本区间：绝对字符偏移，按 FCTB 的「每行一个 \n」模型（\r\n 视为一个换行）。</summary>
        internal readonly record struct TextSpan(int Start, int Length);

        private static string NormalizeNewlines(string text)
            => text.IndexOf('\r') < 0 ? text : text.Replace("\r\n", "\n");

        /// <summary>一行是否是工具行（新格式 " >> Tool[args]" / 旧格式 "» tool(args)"）；gutter 图标与样式共用同一口径。</summary>
        internal static bool IsToolLineText(string line)
            => ToolLineRegex.IsMatch(line) || ToolCallRegex.IsMatch(line.TrimEnd('\r'));

        /// <summary>工具行里要染色的位置：工具名、左方括号、行尾右方括号。`&gt;&gt;` 前缀、参数与耗时保持正文色。</summary>
        private static List<TextSpan> CollectToolMarkSpans(string text)
        {
            var spans = new List<TextSpan>();
            if (string.IsNullOrEmpty(text)) return spans;
            string s = NormalizeNewlines(text);
            foreach (Match m in ToolLineRegex.Matches(s))
            {
                var name = m.Groups["name"];
                if (name.Success && name.Length > 0)
                    spans.Add(new TextSpan(name.Index, name.Length + 1));   // 工具名 + '['
                int close = m.Value.LastIndexOf(']');
                if (close >= 0) spans.Add(new TextSpan(m.Index + close, 1));
            }
            return spans;
        }

        /// <summary>把 FCTB 识别出的可点击区间（URL / 本地路径）刷成给定样式：识别规则只维护一处。</summary>
        private static void ApplyLinkStyle(RowTextBox box, Style style)
        {
            foreach (var link in box.MarkdownLinks)
            {
                if (link.Line < 0 || link.Line >= box.LinesCount) continue;
                int end = Math.Min(link.Start + link.Length, box[link.Line].Count);
                if (end > link.Start)
                    new TextSelectionRange(box, link.Start, link.Line, end, link.Line)
                        .SetStyle(link.Kind switch
                        {
                            MarkdownLinkKind.Session => SessionLinkStyle,
                            MarkdownLinkKind.Finding => FindingLinkStyle,
                            _ => style,
                        });
            }
        }

        /// <summary>按绝对字符偏移给区间刷样式（FCTB 的 SetStyle 只收 Regex，收缩后的区间得自己映射到 Place）。</summary>
        private static void ApplySpanStyles(RowTextBox box, Style style, List<TextSpan> spans)
        {
            if (spans == null || spans.Count == 0) return;
            int lines = box.LinesCount;
            if (lines == 0) return;
            int line = 0;
            int lineStart = 0;

            Place Map(int offset)
            {
                while (line < lines - 1 && offset > lineStart + box[line].Count)
                {
                    lineStart += box[line].Count + 1;
                    line++;
                }
                return new Place(Math.Clamp(offset - lineStart, 0, box[line].Count), line);
            }

            foreach (var span in spans)
            {
                var from = Map(span.Start);
                var to = Map(span.Start + span.Length);
                if (to.iLine < from.iLine || (to.iLine == from.iLine && to.iChar <= from.iChar)) continue;
                box.GetRange(from, to).SetStyle(style);
            }
        }

        /// <summary>
        /// 把 box 里的关键字刷成命中样式（FCTB 路径）：按绝对字符偏移映射成区间再 SetStyle。
        /// 只刷、不选：不抢焦点，也不改用户选区。
        /// </summary>
        internal static void HighlightSpans(RowTextBox box, string query)
        {
            if (box == null || box.IsDisposed || string.IsNullOrEmpty(query)) return;
            EnsureStyles();
            try
            {
                int lines = box.LinesCount;
                if (lines == 0) return;
                string text = box.Text;
                int index = 0;
                while ((index = text.IndexOf(query, index, StringComparison.OrdinalIgnoreCase)) >= 0)
                {
                    // 每次命中都从头映射：Map 的游标是单调推进的局部状态，跨命中复用会算错行号
                    var from = PlaceOf(box, lines, index);
                    var to = PlaceOf(box, lines, index + query.Length);
                    if (to.iLine > from.iLine || (to.iLine == from.iLine && to.iChar > from.iChar))
                        box.GetRange(from, to).SetStyle(HighlightStyle);
                    index += query.Length;
                }
            }
            catch
            {
                // 命中高亮失败不影响内容显示
            }
        }

        /// <summary>绝对字符偏移 → FCTB 的 Place（逐个命中单独算，别跨命中共享游标）。</summary>
        private static Place PlaceOf(RowTextBox box, int lines, int offset)
        {
            int line = 0, lineStart = 0;
            while (line < lines - 1 && offset > lineStart + box[line].Count)
            {
                lineStart += box[line].Count + 1;
                line++;
            }
            return new Place(Math.Clamp(offset - lineStart, 0, box[line].Count), line);
        }

        /// <summary>把 RichTextBox（markdown 正文块）里的关键字铺底色：逐次选区间上样式，最后还原原选区。</summary>
        internal static void HighlightRich(RichTextBox box, string query)
        {
            if (box == null || box.IsDisposed || string.IsNullOrEmpty(query)) return;
            EnsureStyles();
            try
            {
                int start = box.SelectionStart, length = box.SelectionLength;
                string text = box.Text;
                int index = 0;
                while ((index = text.IndexOf(query, index, StringComparison.OrdinalIgnoreCase)) >= 0)
                {
                    box.Select(index, query.Length);
                    box.SelectionColor = HighlightFore;
                    box.SelectionBackColor = HighlightBack;
                    box.SelectionFont = new Font(box.Font, FontStyle.Bold);
                    index += query.Length;
                }
                box.Select(start, length);
            }
            catch
            {
                // 同上：样式失败不影响内容
            }
        }

        /// <summary>命中测试：返回覆盖给定绝对字符偏移的链接；无则 null（越界偏移安全）。</summary>
        public static ChatLink? LinkAt(List<ChatLink> links, int index)
        {
            if (links == null || links.Count == 0 || index < 0) return null;
            foreach (var l in links)
                if (index >= l.Start && index < l.Start + l.Length) return l;
            return null;
        }

        /// <summary>单测开关：替身 FCTB 无真实渲染管线时跳过 ClearStyle（默认执行，保证流式重建不叠样式）。</summary>
        internal static bool ResetStyles = true;

        // ============ 入口 ============
        /// <summary>正文消息样式。text 为 null/空时仅清空旧样式。</summary>
        /// <param name="markdownStyling">false = 用户自己输入的原文：不做 markdown 着色、不隐藏源码标记、
        /// 不改写表格，代码围栏照旧按语言高亮（用户要求原样看到自己写的 md 字符）。</param>
        public static void ApplyBody(RowTextBox box, string text, bool streaming = false, FoldSnapshot keepFolds = null,
            bool markdownStyling = true)
        {
            EnsureStyles();
            if (box == null || box.IsDisposed) return;
            try
            {
                box.ClearFoldingMarkers();
                var range = box.Range;
                if (ResetStyles) range.ClearStyle(AllStyles);
                if (string.IsNullOrEmpty(text)) return;

                // 提示词块底带先铺（作为底色层），其余样式再叠上去：块内路径/行内代码仍能看清
                ApplyPromptBlockStyle(box, text);
                // 分辨率档位词（8K/4K…）：先标出来提醒留意，路径/链接等更具体的样式仍可覆盖它
                range.SetStyle(ResMarkStyle, ResolutionWordRegex);
                if (markdownStyling)
                {
                    // markdown 着色、源码标记隐藏、URL/路径识别、表格对齐：全部由 FCTB 承担
                    box.ApplyMarkdownBody(alignTables: !streaming);
                    // 工具行（">> Tool[args]"）以 &gt;&gt; 开头会被 markdown 块引用识别（(? {0,3}>)+ 把 >> 当引号吞掉），
                    // MarkdownBlockStyle 会整行铺灰底；工具行是执行提示不是 markdown 块，清掉块级样式。
                    ClearToolLineBlockStyles(box, text);
                }
                else
                {
                    // 原文不做 markdown 处理，但围栏里的源码仍要按语言着色
                    ApplyFencedCodeSyntax(box, text);
                }
                // 工具行按工具样式染色（与思考区同一套规则：工具名与方括号着色，前缀/参数/耗时保持正文色）
                range.SetStyle(ToolCallStyle, ToolCallRegex);
                ApplySpanStyles(box, ToolCallStyle, CollectToolMarkSpans(text));
                range.SetStyle(CodeBlockStyle, FenceRegex);
                ApplyCodeBlockFolding(box, text);
                ApplyBraceBlockFolding(box, text); // 无围栏的多行 JSON（正文里也可能出现）
                RestoreFolds(box, keepFolds);      // 用户手动折/展开过的块保持原状
                // 失败说明（宿主拼的「执行失败：…」）：前缀深红加粗，其余字色由行控件弱化
                if (IsFailure(text)) range.SetStyle(FailureStyle, FailureStartRegex);
                // 宿主声明（预算/上限、空正文/拦截、停止/中断、压缩进度）的首句：强调色加粗
                foreach (var regex in NoticeHeadRegexes) range.SetStyle(NoticeStyle, regex);
            }
            catch
            {
                // 样式失败不影响文本内容显示
            }
        }

        /// <summary>工具行（&gt;&gt; Tool[…]）是执行提示而非 markdown 块：块引用识别会把 &gt;&gt; 当引号吞掉、
        /// MarkdownBlockStyle 于是整行铺灰底。这里清掉工具行上的块级样式，只留工具行自身的着色。</summary>
        private static void ClearToolLineBlockStyles(RowTextBox box, string text)
        {
            if (string.IsNullOrEmpty(text)) return;
            var highlighter = box.SyntaxHighlighter;
            var blockquote = highlighter?.MdBlockquoteStyle;
            if (blockquote == null) return;
            string[] lines = text.Replace("\r\n", "\n").Split('\n');
            for (int i = 0; i < lines.Length; i++)
            {
                if (!ToolLineRegex.IsMatch(lines[i])) continue;
                new TextSelectionRange(box, 0, i, lines[i].Length, i).ClearStyle(blockquote);
            }
        }

        /// <summary>思考区样式（工具调用/结果/输出行、附件标题、🧠 标记 + 结构化折叠）。text 为 null/空时仅清空。</summary>
        public static void ApplyThinking(RowTextBox box, string text, FoldSnapshot keepFolds = null,
            bool collapseCodeBlocks = false)
        {
            EnsureStyles();
            if (box == null || box.IsDisposed) return;
            try
            {
                box.ClearFoldingMarkers();
                var range = box.Range;
                if (ResetStyles) range.ClearStyle(AllStyles);
                if (string.IsNullOrEmpty(text)) return;

                range.SetStyle(ToolCallStyle, ToolCallRegex);
                range.SetStyle(ToolCallStyle, TimelineToolRegex);
                range.SetStyle(ToolOkStyle, ToolOkRegex);
                range.SetStyle(ToolFailStyle, ToolFailRegex);
                range.SetStyle(ToolOutputStyle, ToolOutputRegex);
                range.SetStyle(AttachmentStyle, AttachmentHeaderRegex);
                range.SetStyle(ReasoningMarkStyle, ReasoningMarkRegex);
                // 最后上路径：让灰底输出行里的本地路径也醒目
                ApplyLinkStyle(box, PathStyle);
                // 工具行只有「名字」「[」「]」染色，其余（>>、参数、耗时）保持正文色
                ApplySpanStyles(box, ToolCallStyle, CollectToolMarkSpans(text));
                range.SetStyle(CodeBlockStyle, FenceRegex);
                ApplyFencedCodeSyntax(box, text);
                ApplyBlockFolding(box, text);
                // 思维链里也会出现 markdown 结构：围栏代码块、引用块留折叠标记，但一律默认展开
                ApplyCodeBlockFolding(box, text, collapseByDefault: false);
                ApplyBlockquoteFolding(box, text);
                ApplyBraceBlockFolding(box, text); // 工具输出里的裸 JSON 默认折叠（省空间）
                if (collapseCodeBlocks) CollapseAllMarkedFences(box, text);   // 冷加载历史：长代码块再收一层（由行项决定，不用全局静态）
                RestoreFolds(box, keepFolds);   // 用户手动折/展开过的块保持原状（重渲染不改变折叠状态）
            }
            catch
            {
                // 样式失败不影响文本内容显示
            }
        }

        /// <summary>markdown 正文块里的宿主声明首句：强调色加粗。
        /// 只在渲染文本开头与原文一致时动（markdown 会改写标记，错位宁可不动）。</summary>
        internal static void ApplyNoticeHead(RichTextBox box, string source)
        {
            if (box == null || string.IsNullOrEmpty(source)) return;
            foreach (var regex in NoticeHeadRegexes)
            {
                var match = regex.Match(source);
                if (!match.Success) continue;
                int length = match.Length;
                if (box.TextLength < length
                    || !string.Equals(box.Text.Substring(0, length), match.Value, StringComparison.Ordinal))
                    return;
                int selStart = box.SelectionStart, selLength = box.SelectionLength;
                box.Select(0, length);
                box.SelectionColor = NoticeFore;
                box.SelectionFont = NoticeBoldFont(box.Font);
                box.Select(selStart, selLength);
                return;
            }
        }

        private static Font _noticeFont;
        private static string _noticeFontKey;

        /// <summary>加粗字体缓存（RichTextBox 的 SelectionFont 需要可复用实例，避免每次渲染都新建 Font）。</summary>
        private static Font NoticeBoldFont(Font font)
        {
            string key = font.Name + "|" + font.SizeInPoints.ToString("0.##", System.Globalization.CultureInfo.InvariantCulture)
                         + "|" + font.Style;
            if (_noticeFont != null && _noticeFontKey == key) return _noticeFont;
            _noticeFont?.Dispose();
            _noticeFont = new Font(font, FontStyle.Bold);
            _noticeFontKey = key;
            return _noticeFont;
        }

        /// <summary>对任意 RowTextBox 应用自定义规则集（外部扩展点；先清全部聊天样式）。</summary>
        public static void ApplyCustom(RowTextBox box, params (Regex pattern, Style style)[] rules)
        {
            EnsureStyles();
            if (box == null || box.IsDisposed || rules == null) return;
            try
            {
                var range = box.Range;
                if (ResetStyles) range.ClearStyle(AllStyles);
                foreach (var (pattern, style) in rules)
                    range.SetStyle(style, pattern);
            }
            catch { /* 忽略样式异常 */ }
        }

        // ============ 折叠 ============

        /// <summary>代码块默认折叠的最小内容行数：太短的块不折（折了只剩一行没意义）。</summary>
        public const int MinCodeBlockContentLinesToCollapse = 3;

        /// <summary>思考区围栏内容按 info 语言用 FCTB 内置高亮着色（围栏行底色已由 FenceRegex 铺）。
        /// 默认展开：折叠标记由 ApplyCodeBlockFolding 统一加，这里不收起。</summary>
        private static void ApplyFencedCodeSyntax(RowTextBox box, string text)
        {
            var matches = FenceRegex.Matches(text);
            var lineIndex = new LineIndex(text);
            for (int i = 0; i + 1 < matches.Count; i += 2)
            {
                int startLine = lineIndex.LineOf(matches[i].Index);
                int endLine = lineIndex.LineOf(matches[i + 1].Index);
                if (startLine + 1 >= endLine || endLine >= box.LinesCount) continue;
                string info = matches[i].Value.Trim('`', '~', ' ', '\t');
                var language = LanguageDetector.StringToLanguage(info);
                // Markdown 高亮器面向整篇文档（会清折叠标记、改控件级状态），不做围栏内嵌套
                if (language == Language.Custom || language == Language.Markdown) continue;
                var highlighter = box.SyntaxHighlighter;
                if (highlighter == null) continue;
                try
                {
                    highlighter.InitStyleSchema(language);   // 每种语言的样式槽不同，逐个 fence 重建
                    highlighter.HighlightSyntax(language,
                        box.GetRange(new Place(0, startLine + 1), new Place(box[endLine - 1].Count, endLine - 1)));
                }
                catch { /* 高亮失败不影响文本显示 */ }
            }
        }

        /// <summary>代码块围栏成对折叠：``` 行交替配对（开始/结束）。
        /// 内容行数 ≥ 阈值的块默认收起（省空间），点击左侧 ○ 标记展开；<paramref name="collapseByDefault"/> 为 false 时只留标记。
        /// <b>例外：含提示词语言括号（[zh:…:zh] / [en:…:en]）的块默认展开</b>——那是要一眼看全的提示词正文。</summary>
        private static void ApplyCodeBlockFolding(RowTextBox box, string text, bool collapseByDefault = true)
        {
            var matches = FenceRegex.Matches(text);
            var lineIndex = new LineIndex(text);
            for (int i = 0; i + 1 < matches.Count; i += 2)
            {
                int startLine = lineIndex.LineOf(matches[i].Index);
                int endLine = lineIndex.LineOf(matches[i + 1].Index);
                // 起点已被别的块占用（嵌套）：不再叠一层标记，避免折叠区间互相吞
                if (startLine < box.LinesCount && !string.IsNullOrEmpty(box[startLine].FoldingStartMarker)) continue;
                MarkFold(box, startLine, endLine);
                if (!collapseByDefault) continue;
                string span = text[matches[i].Index..(matches[i + 1].Index + matches[i + 1].Length)];
                if (HasLanguageBracket(span)) continue;   // 提示词括号段：留折叠标记但不自动收起
                if (endLine - startLine - 1 >= MinCodeBlockContentLinesToCollapse)
                    TryCollapse(box, startLine);
            }
        }

        /// <summary>连续 &gt; 引用块：留可手动折叠的标记，默认展开。</summary>
        private static void ApplyBlockquoteFolding(RowTextBox box, string text)
        {
            foreach (var (start, end) in FindBlockquoteSpans(text))
                if (start < box.LinesCount && string.IsNullOrEmpty(box[start].FoldingStartMarker))
                    MarkFold(box, start, end);
        }

        /// <summary>文本是否含提示词语言括号（[zh: … :zh] / [en: … :en]）——这类块默认展开不折叠。</summary>
        internal static bool HasLanguageBracket(string text)
            => !string.IsNullOrEmpty(text)
               && (text.Contains("[zh:", StringComparison.OrdinalIgnoreCase)
                   || text.Contains(":zh]", StringComparison.OrdinalIgnoreCase)
                   || text.Contains("[en:", StringComparison.OrdinalIgnoreCase)
                   || text.Contains(":en]", StringComparison.OrdinalIgnoreCase));

        /// <summary>把已标记的围栏代码块逐个收起（冷加载历史用：思维区里通常不折叠围栏，历史里补收长块）。</summary>
        private static void CollapseAllMarkedFences(RowTextBox box, string text)
        {
            var matches = FenceRegex.Matches(text);
            var lineIndex = new LineIndex(text);
            for (int i = 0; i + 1 < matches.Count; i += 2)
            {
                int startLine = lineIndex.LineOf(matches[i].Index);
                int endLine = lineIndex.LineOf(matches[i + 1].Index);
                if (startLine >= box.LinesCount || endLine >= box.LinesCount) continue;
                if (string.IsNullOrEmpty(box[startLine].FoldingStartMarker)) continue;
                if (endLine - startLine - 1 >= MinCodeBlockContentLinesToCollapse)
                    TryCollapse(box, startLine);
            }
        }

        // ============ 提示词块：一眼看出「这段是提示词」，但不刺眼 ============

        /// <summary>
        /// 提示词块样式：语言括号块（[zh: … :zh] / [en: … :en]）整段铺柔和底带 + 不刺眼的同色系字；
        /// 没有括号对时退化为「连续行首 &gt; 引用行」块（模型常用 &gt; 逐行标注提示词），同样铺底带。
        /// 只用样式（不改文本），并留可手动折叠的标记（默认展开）。
        /// </summary>
        private static void ApplyPromptBlockStyle(RowTextBox box, string text)
        {
            foreach (var (start, end) in FindPromptBracketSpans(text))
            {
                StyleLines(box, start, end, PromptBlockStyle);
                if (start < box.LinesCount && string.IsNullOrEmpty(box[start].FoldingStartMarker))
                    MarkFold(box, start, end);   // 语言括号块：留可手动折叠的标记（默认展开）
            }
            // 无括号的单语言提示词块（连续 > 引用行）：只上色 + 缩进，不做折叠（没有括号对，折叠没有意义）
            foreach (var (start, end) in FindBlockquoteSpans(text))
                StyleLines(box, start, end, PromptBlockStyle);
            // 负面提示词段：属于提示词内容的一部分，与正向一起变色
            foreach (var (start, end) in FindNegativePromptSpans(text))
                StyleLines(box, start, end, PromptBlockStyle);
        }

        /// <summary>提示词块整体缩进的空格串（纯展示用，不改模型原文）。</summary>
        private const string PromptBlockIndent = "    ";

        /// <summary>
        /// 把提示词块（<c>[zh: … :zh]</c> / <c>[en: … :en]</c>，或连续 <c>&gt;</c> 引用行块）**整段缩进**后返回，
        /// 供聊天区展示——缩进是「这段是提示词」的醒目信号（无括号对时替代折叠）。
        /// 只影响显示文本；ChatTurn 里的模型原文不变，复制该行时会带上这段缩进。
        /// </summary>
        public static string IndentPromptBlocks(string text)
        {
            if (string.IsNullOrEmpty(text)) return text;
            // 一次分行，三个区间查找共用：原先各自 Split 一遍，一次绑定 4 遍全文分行
            string[] lines = text.Replace("\r\n", "\n").Split('\n');
            var spans = FindPromptBracketSpans(lines);
            spans.AddRange(FindBlockquoteSpans(lines));
            spans.AddRange(FindNegativePromptSpans(lines));
            if (spans.Count == 0) return text;

            foreach (var (start, end) in spans)
                for (int i = Math.Max(0, start); i <= Math.Min(end, lines.Length - 1); i++)
                    if (lines[i].Length > 0 && !lines[i].StartsWith(PromptBlockIndent, StringComparison.Ordinal))
                        lines[i] = PromptBlockIndent + lines[i];
            return string.Join("\n", lines);
        }

        /// <summary>提示词语言括号块的行区间（含括号行；**必须成对闭合**，未闭合的不算——流式半截/工具参数里的片段不该整段染色）。</summary>
        private static List<(int start, int end)> FindPromptBracketSpans(string text)
            => FindPromptBracketSpans(string.IsNullOrEmpty(text) ? Array.Empty<string>() : text.Split('\n'));

        private static List<(int start, int end)> FindPromptBracketSpans(string[] lines)
        {
            var spans = new List<(int, int)>();
            int start = -1;
            for (int i = 0; i < lines.Length; i++)
            {
                string t = lines[i];
                if (start < 0)
                {
                    // 工具轨迹/工具参数行（» #2 show_text(title=…, text=[zh: …）里的 [zh: 只是参数片段，
                    // 不是会话里的提示词正文，不得据此把后面整块染色
                    if (IsToolTraceOrArgsLine(t)) continue;
                    if (t.Contains("[zh:", StringComparison.OrdinalIgnoreCase)
                        || t.Contains("[en:", StringComparison.OrdinalIgnoreCase))
                        start = i;
                }
                else if (t.Contains(":zh]", StringComparison.OrdinalIgnoreCase)
                         || t.Contains(":en]", StringComparison.OrdinalIgnoreCase))
                {
                    spans.Add((start, i));
                    start = -1;
                }
            }
            // 未闭合（流式半截）不染色：等闭合后再说
            return spans;
        }

        /// <summary>是否工具轨迹行（» 开头）或工具调用/参数行（tool-call:、show_text(…、args=…）。</summary>
        private static bool IsToolTraceOrArgsLine(string line)
        {
            string t = (line ?? string.Empty).TrimStart();
            if (t.StartsWith('»')) return true;
            return t.StartsWith("tool-call:", StringComparison.OrdinalIgnoreCase)
                   || t.StartsWith("tool-result:", StringComparison.OrdinalIgnoreCase)
                   || t.Contains("tool-call: {", StringComparison.OrdinalIgnoreCase)
                   || t.Contains("show_text(", StringComparison.OrdinalIgnoreCase);
        }

        /// <summary>
        /// 从一段文本里提取「提示词正文」（成对的 [zh:…:zh] / [en:…:en] 块 + 负面提示词段），
        /// 供工具/宿主把会话回答里的提示词原样拿出来（模型只需写一次，不必再抄进参数）。
        /// 无提示词块返回空串。
        /// </summary>
        public static string ExtractPromptText(string text)
        {
            if (string.IsNullOrEmpty(text)) return string.Empty;
            var spans = FindPromptBracketSpans(text);
            spans.AddRange(FindNegativePromptSpans(text));
            if (spans.Count == 0) return string.Empty;

            string[] lines = text.Replace("\r\n", "\n").Split('\n');
            var picked = new SortedSet<int>();
            foreach (var (start, end) in spans)
                for (int i = Math.Max(0, start); i <= Math.Min(end, lines.Length - 1); i++)
                    picked.Add(i);
            return string.Join("\n", picked.Select(i => lines[i])).Trim();
        }

        /// <summary>连续「&gt; 引用行」块的行区间（≥3 行才视为提示词块，避免误伤普通引用）。</summary>
        private static List<(int start, int end)> FindBlockquoteSpans(string text)
            => FindBlockquoteSpans(string.IsNullOrEmpty(text) ? Array.Empty<string>() : text.Split('\n'));

        private static List<(int start, int end)> FindBlockquoteSpans(string[] lines)
        {
            var spans = new List<(int, int)>();
            int start = -1;
            for (int i = 0; i <= lines.Length; i++)
            {
                bool isQuote = i < lines.Length && BlockquoteLineRegex.IsMatch(lines[i].TrimEnd('\r'));
                if (isQuote)
                {
                    if (start < 0) start = i;
                    continue;
                }
                if (start >= 0)
                {
                    if (i - start >= 3) spans.Add((start, i - 1));
                    start = -1;
                }
            }
            return spans;
        }

        /// <summary>负面提示词段的行区间：段头行起、到空行或下一个标记/标题为止（与正向提示词一起变色/缩进）。</summary>
        private static List<(int start, int end)> FindNegativePromptSpans(string text)
            => FindNegativePromptSpans(string.IsNullOrEmpty(text) ? Array.Empty<string>() : text.Split('\n'));

        private static List<(int start, int end)> FindNegativePromptSpans(string[] lines)
        {
            var spans = new List<(int, int)>();
            for (int i = 0; i < lines.Length; i++)
            {
                if (!NegativePromptLineRegex.IsMatch(lines[i].TrimEnd('\r'))) continue;
                int end = i;
                for (int j = i + 1; j < lines.Length; j++)
                {
                    string t = lines[j].TrimEnd('\r').Trim();
                    if (t.Length == 0) break;                 // 空行 = 段结束
                    if (t.StartsWith('【') || t.StartsWith('#')) break;
                    end = j;
                }
                spans.Add((i, end));
                i = end;
            }
            return spans;
        }

        /// <summary>整行范围 [startLine, endLine] 上样式（行号越界/不同步时静默跳过）。</summary>
        private static void StyleLines(RowTextBox box, int startLine, int endLine, Style style)
        {
            if (startLine < 0 || endLine < startLine || startLine >= box.LinesCount) return;
            endLine = Math.Min(endLine, box.LinesCount - 1);
            try
            {
                box.GetRange(new Place(0, startLine), new Place(box[endLine].Count, endLine)).SetStyle(style);
            }
            catch { /* 行号与文本不同步：忽略 */ }
        }

        /// <summary>fenced 代码块的成对行号区间（``` 交替配对；未闭合的尾围栏忽略）。</summary>
        private static List<(int start, int end)> FindFenceSpans(string text)
        {
            var spans = new List<(int, int)>();
            var matches = FenceRegex.Matches(text);
            var lineIndex = new LineIndex(text);
            for (int i = 0; i + 1 < matches.Count; i += 2)
                spans.Add((lineIndex.LineOf(matches[i].Index), lineIndex.LineOf(matches[i + 1].Index)));
            return spans;
        }

        /// <summary>默认收起指定起始行的折叠块（无标记/行号越界时静默跳过，不影响文本显示）。</summary>
        internal static void TryCollapse(RowTextBox box, int startLine)
        {
            try
            {
                if (startLine >= 0 && startLine < box.LinesCount
                    && !string.IsNullOrEmpty(box[startLine].FoldingStartMarker))
                    box.CollapseFoldingBlock(startLine);
            }
            catch { /* 折叠失败不影响文本显示 */ }
        }

        /// <summary>重渲染前的折叠状态快照：折叠起始行（序号 + 行文本）→ 是否被收起。
        /// 重渲染（SetText 会重建全部行、丢失标记与可见状态）后据此把用户手动折/展开的块还原回去。</summary>
        public sealed class FoldSnapshot
        {
            internal readonly Dictionary<string, bool> States = new(StringComparer.Ordinal);

            public bool IsEmpty => States.Count == 0;
        }

        /// <summary>记录当前所有折叠起始行的收起/展开状态。必须在改文本之前调用（改文本会丢标记与可见状态）。</summary>
        public static FoldSnapshot CaptureFolds(RowTextBox box)
        {
            var snapshot = new FoldSnapshot();
            if (box == null || box.IsDisposed) return snapshot;
            try
            {
                int ordinal = 0;
                for (int i = 0; i < box.LinesCount; i++)
                {
                    if (string.IsNullOrEmpty(box[i].FoldingStartMarker)) continue;
                    snapshot.States[FoldKey(ordinal++, box.GetLineText(i))] =
                        box.GetVisibleState(i) == VisibleState.StartOfHiddenBlock;
                }
            }
            catch { /* 快照失败退化为默认折叠行为 */ }
            return snapshot;
        }

        /// <summary>把快照里的收起/展开状态重新施加到刚重渲染的控件上（键不匹配的新块保持默认行为）。</summary>
        private static void RestoreFolds(RowTextBox box, FoldSnapshot snapshot)
        {
            if (snapshot == null || snapshot.IsEmpty) return;
            try
            {
                int ordinal = 0;
                for (int i = 0; i < box.LinesCount; i++)
                {
                    if (string.IsNullOrEmpty(box[i].FoldingStartMarker)) continue;
                    if (!snapshot.States.TryGetValue(FoldKey(ordinal++, box.GetLineText(i)), out bool folded)) continue;
                    if (folded)
                    {
                        if (box.GetVisibleState(i) == VisibleState.Visible) TryCollapse(box, i);
                    }
                    else if (box.GetVisibleState(i) != VisibleState.Visible)
                    {
                        box.ExpandFoldedBlock(i);
                    }
                }
            }
            catch { /* 还原失败不影响文本显示 */ }
        }

        /// <summary>折叠状态快照的键：折叠起始行序号 + 行文本（尾随空白无关）。</summary>
        private static string FoldKey(int ordinal, string line) => ordinal + "|" + (line ?? string.Empty).TrimEnd();

        /// <summary>无围栏多行 JSON 块默认折叠的最小跨度（行数）：太短的不折。</summary>
        internal const int MinBraceBlockSpanToCollapse = 3;

        /// <summary>
        /// 折叠无围栏的多行 JSON/花括号块（典型：思考区工具输出的裸 JSON，没有 ``` 围栏）。
        /// 用括号深度扫描定位跨行块（忽略字符串内的括号），跳过已被围栏折叠覆盖的起始行。
        /// </summary>
        private static void ApplyBraceBlockFolding(RowTextBox box, string text)
        {
            var fences = FindFenceSpans(text);
            foreach (var (start, end, blockStart, blockEnd) in FindMultilineBraceBlocks(text))
            {
                // 提示词语言括号 [zh: … :zh]：**保留可折叠标记（允许手动收起），但默认展开**
                bool isPromptBracket = HasLanguageBracket(text[blockStart..(blockEnd + 1)]);
                if (!isPromptBracket && end - start < MinBraceBlockSpanToCollapse) continue;
                // 围栏内的 JSON 交给围栏折叠（避免同一段两套标记互相改可见状态）
                if (fences.Any(f => start >= f.start && end <= f.end)) continue;
                if (start < box.LinesCount && !string.IsNullOrEmpty(box[start].FoldingStartMarker)) continue;
                MarkFold(box, start, end);
                if (isPromptBracket) continue;   // 默认展开
                TryCollapse(box, start);
            }
        }

        /// <summary>括号深度扫描：返回跨多行的 { } / [ ] 块（起始/结束行号 + 起止字符下标，字符串内的括号不计）。
        /// 工具行（&gt;&gt; Tool[…] / » tool(…)）整行跳过：参数是压平截断后的摘要，常留半边引号，
        /// 继续扫下去会把后面的正文当成跨行括号块（FCTB 里表现为凭空多出的折叠区）。</summary>
        private static List<(int startLine, int endLine, int startIndex, int endIndex)> FindMultilineBraceBlocks(string text)
        {
            var blocks = new List<(int, int, int, int)>();
            string[] lines = text.Split('\n');
            var isToolLine = new bool[lines.Length];
            for (int i = 0; i < lines.Length; i++)
                isToolLine[i] = IsToolLineText(lines[i]);

            int line = 0, depth = 0, startLine = -1, startIndex = -1;
            bool inStr = false, esc = false;
            for (int i = 0; i < text.Length; i++)
            {
                char c = text[i];
                if (c == '\n')
                {
                    line++;
                    // 工具行的引号状态不外溢到下一行
                    if (line < isToolLine.Length && isToolLine[line]) { inStr = false; esc = false; }
                    continue;
                }
                if (line < isToolLine.Length && isToolLine[line]) continue;
                if (inStr)
                {
                    if (esc) esc = false;
                    else if (c == '\\') esc = true;
                    else if (c == '"') inStr = false;
                    continue;
                }
                if (c == '"') { inStr = true; continue; }
                if (c == '{' || c == '[')
                {
                    if (depth == 0) { startLine = line; startIndex = i; }
                    depth++;
                }
                else if ((c == '}' || c == ']') && depth > 0)
                {
                    depth--;
                    if (depth == 0 && startLine >= 0)
                    {
                        if (line > startLine) blocks.Add((startLine, line, startIndex, i));
                        startLine = -1;
                        startIndex = -1;
                    }
                }
            }
            return blocks;
        }

        /// <summary>思考区块折叠：【附件】/🧠/» 行到下一个空行为一块（空行不折叠，保持分区间距）。</summary>
        private static void ApplyBlockFolding(RowTextBox box, string text)
        {
            string[] lines = text.Split('\n');
            for (int i = 0; i < lines.Length; i++)
            {
                string trimmed = lines[i].TrimEnd('\r');
                if (!FoldableStartRegex.IsMatch(trimmed)) continue;
                int end = i + 1;
                while (end < lines.Length && !string.IsNullOrWhiteSpace(lines[end].TrimEnd('\r'))) end++;
                MarkFold(box, i, end - 1);
                i = end - 1;
            }
        }

        /// <summary>标记折叠对：行号写入 FoldingStartMarker/EndMarker（非空即配对，FindEndOfFoldingBlock Strategy1 兼容）。</summary>
        private static void MarkFold(RowTextBox box, int startLine, int endLine)
        {
            if (endLine <= startLine) return;                       // 单行块不折叠
            if (startLine >= box.LinesCount || endLine >= box.LinesCount) return;
            box[startLine].FoldingStartMarker = "chat-fold";
            box[endLine].FoldingEndMarker = "chat-fold";
        }

        /// <summary>字符偏移 → 行号：一次建表（换行位置），多次查询走二分。
        /// 围栏/括号配对会对同一段文本查很多次，逐次线性扫描是 O(n·块数)。</summary>
        private sealed class LineIndex
        {
            private readonly List<int> newlines = new();

            public LineIndex(string text)
            {
                if (text == null) return;
                for (int i = 0; i < text.Length; i++)
                    if (text[i] == '\n') newlines.Add(i);
            }

            public int LineOf(int charIndex)
            {
                if (charIndex <= 0 || newlines.Count == 0) return 0;
                int lo = 0, hi = newlines.Count;
                while (lo < hi)
                {
                    int mid = (lo + hi) >> 1;
                    if (newlines[mid] < charIndex) lo = mid + 1; else hi = mid;
                }
                return lo;
            }
        }

        // ============ 测试辅助 ============

        /// <summary>测试访问：关键样式实例（随主题重建，始终指向当前实例）。</summary>
        internal static Style PathStyleField => PathStyle;
        internal static Style ToolCallStyleField => ToolCallStyle;
        internal static Style ToolOkStyleField => ToolOkStyle;
        internal static Style ToolFailStyleField => ToolFailStyle;
        internal static Style ToolOutputStyleField => ToolOutputStyle;
        internal static Style AttachmentStyleField => AttachmentStyle;
        internal static Style ReasoningMarkStyleField => ReasoningMarkStyle;
        internal static Style FailureStyleField => FailureStyle;
        internal static Style NoticeStyleField => NoticeStyle;

        internal static bool IsFoldStart(FastColoredTextBox box, int lineIndex)
            => lineIndex < box.LinesCount && !string.IsNullOrEmpty(box[lineIndex].FoldingStartMarker);

        internal static bool IsFoldEnd(FastColoredTextBox box, int lineIndex)
            => lineIndex < box.LinesCount && !string.IsNullOrEmpty(box[lineIndex].FoldingEndMarker);
    }
}
