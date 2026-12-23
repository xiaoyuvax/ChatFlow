using System.Drawing;
using System.Text.RegularExpressions;

namespace ChatFlow
{
    public static class ChatMarkdown
    {
        private static readonly Regex Heading = new(@"^\s{0,3}#{1,6}\s+\S", RegexOptions.Compiled);
        private static readonly Regex Fence = new(@"^\s*(```|~~~)", RegexOptions.Compiled);
        private static readonly Regex Quote = new(@"^\s{0,3}>\s?", RegexOptions.Compiled);
        private static readonly Regex TableSeparator = new(@"^\s*\|?\s*:?-{3,}:?\s*(\|\s*:?-{3,}:?\s*)+\|?\s*$", RegexOptions.Compiled);
        private static readonly Regex ThematicBreak = new(@"^\s{0,3}((\*\s*){3,}|(-\s*){3,}|(_\s*){3,})$", RegexOptions.Compiled);
        private static readonly Regex ListItem = new(@"^\s{0,3}([-*+]|\d{1,9}[.)])\s+\S", RegexOptions.Compiled);
        private static readonly Regex Inline = new(@"(?:\*\*[^*\n]+\*\*|__[^_\n]+__|`[^`\n]+`|~~[^~\n]+~~|!?\[[^\]\n]*\]\([^)\n]+\))", RegexOptions.Compiled);

        /// <summary>正文里的一个 markdown 表格：表头行号（0 起）、末行行号、原文（表头 + 分隔线 + 数据行，原样）。</summary>
        public readonly record struct ChatTable(int StartLine, int EndLine, string Text);

        /// <summary>表头各格的可搜索文本（去掉行内标记、去掉空单元格），用于在渲染后的散文里认出这张表；</summary>
        public static List<string> HeaderCells(string table)
        {
            var cells = new List<string>();
            if (string.IsNullOrEmpty(table)) return cells;
            string header = table.Replace("\r\n", "\n").Split('\n')[0];
            foreach (string cell in SplitCells(header))
            {
                string text = StripInline(cell);
                if (text.Length > 0) cells.Add(text);
            }
            return cells;
        }

        /// <summary>表头第一格的可搜索文本（去掉行内标记），用于在渲染后的散文里定位这张表；取不到返回 null。</summary>
        public static string FirstCellText(string table)
        {
            if (string.IsNullOrEmpty(table)) return null;
            string header = table.Replace("\r\n", "\n").Split('\n')[0];
            foreach (string cell in SplitCells(header))
            {
                string text = StripInline(cell);
                if (text.Length > 0) return text;
            }
            return null;
        }

        /// <summary>按未被转义、不在行内代码里的竖线切单元格。</summary>
        private static List<string> SplitCells(string line)
        {
            var cells = new List<string>();
            if (string.IsNullOrEmpty(line)) return cells;
            var sb = new System.Text.StringBuilder();
            bool inCode = false;
            for (int i = 0; i < line.Length; i++)
            {
                char c = line[i];
                if (c == '\\' && i + 1 < line.Length) { sb.Append(c).Append(line[i + 1]); i++; continue; }
                if (c == '`') inCode = !inCode;
                if (c == '|' && !inCode) { cells.Add(sb.ToString()); sb.Clear(); continue; }
                sb.Append(c);
            }
            cells.Add(sb.ToString());
            // 首尾竖线切出来的空单元格不算一格
            if (cells.Count > 0 && cells[0].Trim().Length == 0) cells.RemoveAt(0);
            if (cells.Count > 0 && cells[^1].Trim().Length == 0) cells.RemoveAt(cells.Count - 1);
            return cells;
        }

        /// <summary>去掉行内标记（链接/图片语法、强调、行内代码、删除线），留下渲染后会出现的文字。</summary>
        private static string StripInline(string cell)
        {
            if (string.IsNullOrEmpty(cell)) return "";
            string text = Regex.Replace(cell, @"!?\[([^\]\n]*)\]\([^)\n]*\)", "$1");
            text = Regex.Replace(text, @"[*_`~]", "");
            return text.Trim();
        }

        /// <summary>分隔线行的判据（与 FCTB 的 AlignMarkdownTables 同口径）：每格至少一个短横，可带对齐冒号。</summary>
        private static readonly Regex TableDelimiterRow = new(
            @"^[ \t]{0,3}\|?[ \t]*:?-+:?[ \t]*(?:\|[ \t]*:?-+:?[ \t]*)*\|?[ \t]*$", RegexOptions.Compiled);

        /// <summary>正文里所有 markdown 表格（按出现顺序）。
        /// 判据比「本行含 |、下一行像分隔线」严：表头与分隔线都要含 |、列数相同、至少两列，且跳过围栏内的代码与缩进代码块——
        /// 否则散文里的竖线、setext 标题下的 ---、单行 --- 分隔符都会被当成表格（表格标签就挂到不是表格的地方去了）。</summary>
        public static List<ChatTable> FindTables(string text)
        {
            var tables = new List<ChatTable>();
            if (string.IsNullOrEmpty(text)) return tables;
            string[] lines = text.Replace("\r\n", "\n").Split('\n');
            bool inFence = false;
            for (int i = 0; i < lines.Length - 1; i++)
            {
                if (Fence.IsMatch(lines[i])) { inFence = !inFence; continue; }
                if (inFence) continue;
                if (!LooksLikeTableHeader(lines[i])) continue;
                string separator = lines[i + 1];
                if (separator.IndexOf('|') < 0 || !TableDelimiterRow.IsMatch(separator)) continue;
                int cells = CountCells(lines[i]);
                if (cells < 2 || cells != CountCells(separator)) continue;
                int end = i + 1;
                while (end + 1 < lines.Length && IsTableRow(lines[end + 1])) end++;
                tables.Add(new ChatTable(i, end, string.Join("\n", lines[i..(end + 1)])));
                i = end;
            }
            return tables;
        }

        /// <summary>正文里第一个 markdown 表格首行（表头）的行号（0 起）；没有表格返回 -1。</summary>
        public static int FirstTableLine(string text)
        {
            var tables = FindTables(text);
            return tables.Count > 0 ? tables[0].StartLine : -1;
        }

        /// <summary>提取正文里第一个 markdown 表格的原文；没有表格返回 null。</summary>
        public static string ExtractFirstTable(string text)
        {
            var tables = FindTables(text);
            return tables.Count > 0 ? tables[0].Text : null;
        }

        /// <summary>表头行：非空、含 |、缩进不足 4 格（4 格是代码块），且本身不是分隔线行。</summary>
        private static bool LooksLikeTableHeader(string line)
        {
            if (string.IsNullOrWhiteSpace(line) || line.IndexOf('|') < 0) return false;
            if (line.Length - line.TrimStart().Length > 3) return false;
            return !TableDelimiterRow.IsMatch(line);
        }

        /// <summary>已开表格的后续行：非空、含 |、缩进不足 4 格。</summary>
        private static bool IsTableRow(string line)
            => !string.IsNullOrWhiteSpace(line) && line.IndexOf('|') >= 0
               && line.Length - line.TrimStart().Length <= 3;

        /// <summary>一行的单元格数：数未被转义、不在行内代码里的竖线，去掉首尾竖线后 +1。</summary>
        private static int CountCells(string line)
        {
            int pipes = 0;
            bool inCode = false;
            for (int i = 0; i < line.Length; i++)
            {
                char c = line[i];
                if (c == '\\') { i++; continue; }
                if (c == '`') { inCode = !inCode; continue; }
                if (c == '|' && !inCode) pipes++;
            }
            string trimmed = line.Trim();
            int edges = 0;
            if (trimmed.StartsWith('|')) edges++;
            if (trimmed.Length > 1 && trimmed.EndsWith('|')) edges++;
            return Math.Max(0, pipes - edges + 1);
        }

        public static bool IsMarkdown(string text)
        {
            if (string.IsNullOrWhiteSpace(text)) return false;

            int listLines = 0;
            foreach (string line in text.Replace("\r\n", "\n").Split('\n'))
            {
                if (Fence.IsMatch(line) || Heading.IsMatch(line) || Quote.IsMatch(line)
                    || TableSeparator.IsMatch(line) || ThematicBreak.IsMatch(line))
                    return true;
                if (ListItem.IsMatch(line)) listLines++;
            }

            return listLines >= 2 || Inline.IsMatch(text);
        }

        private static readonly Regex FenceLine = new(@"^ {0,3}(?<fence>`{3,}|~{3,})[ \t]*(?<info>[^`]*)$", RegexOptions.Compiled);

        /// <summary>
        /// 分段渲染（散文段 + 代码段各自成块）只在段数少时启用：块按「先全部散文、再全部代码」堆叠，
        /// 段一多（Agent 长轨迹：几十个工具结果交替着代码块）阅读顺序就乱了，且控件的测量/布局开销大。
        /// 超过这个段数改走单文本框，保证顺序与滚动正确。要达到「任意段数都按原序穿插」，需改成每段一个散文块。
        /// </summary>
        public const int MaxSegments = 8;

        /// <summary>
        /// 超过这个长度的正文不再走 markdown：SetMarkdown 实测 0.38ms/字且随长度超线性
        /// （2 千字 0.8 秒、6 千字 6.5 秒、1.2 万字 21 秒），纯文本 FCTB + 正则样式 1.2 万字只要 8ms。
        /// 长回复按带样式的纯文本渲染（代码块仍会着色/可折叠），短回复才用 markdown。
        /// 阈值定在 3000：1500 会让大多数完整回复都退回 FCTB（markdown 视觉丢失），再往上则渲染耗时开始明显拖慢首绘。
        /// 宿主可经 <see cref="ChatFlowControl.MarkdownMaxChars"/> 覆盖。
        /// </summary>
        internal static int MaxChars { get; set; } = 3000;

        public static bool Enabled { get; set; } = true;

        /// <summary>UseMarkdown 判定次数（仅测试断言缓存命中用；生产只读）。</summary>
        internal static long DecisionCount;

        /// <summary>工具行（执行中提示 " >> Tool[args]" / 旧格式 "» tool(args)"）。</summary>
        private static readonly Regex ToolFlashLine = new(@"^[ \t]*(?:»|>>[ \t])", RegexOptions.Compiled);

        /// <summary>整段正文只有工具行：这是「正在调用什么」的提示，不是正文。
        /// 必须留在 FCTB 里按工具行染色——" >> " 会被 markdown 当块引用吞掉，排成灰底引用块且工具名不着色。</summary>
        public static bool IsToolFlash(string text)
        {
            if (string.IsNullOrWhiteSpace(text)) return false;
            bool any = false;
            foreach (string line in text.Replace("\r\n", "\n").Split('\n'))
            {
                if (string.IsNullOrWhiteSpace(line)) continue;
                if (!ToolFlashLine.IsMatch(line)) return false;
                any = true;
            }
            return any;
        }

        /// <summary>这一段正文该走 markdown 渲染还是带样式的纯文本（流式中/工具行提示/过长/段太多都退回纯文本）。</summary>
        public static bool UseMarkdown(string text, bool streaming)
            => UseMarkdown(text, streaming, out _);

        /// <summary>同上，但把分段结果一并算出：Bind 里判定与渲染共用一次 SplitSegments，避免同一正文拆两遍。</summary>
        public static bool UseMarkdown(string text, bool streaming, out List<(bool IsCode, string Content, string Lang)> segments)
        {
            DecisionCount++;
            segments = null;
            if (!Enabled || streaming || string.IsNullOrEmpty(text) || text.Length > MaxChars) return false;
            if (IsToolFlash(text)) return false;
            if (!IsMarkdown(text)) return false;
            segments = SplitSegments(text);
            return segments.Count <= MaxSegments;
        }

        /// <summary>把 markdown 文本切成「散文段 / 围栏代码段」：散文交 MarkdownTextBox，代码段交 FCTB 按语言渲染。
        /// 围栏行本身不进入任何段（只作分隔）；未闭合围栏的剩余部分按代码处理（流式半截安全）。</summary>
        public static List<(bool IsCode, string Content, string Lang)> SplitSegments(string text)
        {
            var segments = new List<(bool IsCode, string Content, string Lang)>();
            var sb = new System.Text.StringBuilder();
            bool inCode = false;
            string lang = null;
            char fenceChar = '\0';
            int fenceLen = 0;

            void Flush()
            {
                if (sb.Length == 0) return;
                string content = sb.ToString().TrimEnd('\n');
                if (content.Length > 0) segments.Add((inCode, content, lang));
                sb.Clear();
            }

            foreach (string raw in text.Replace("\r\n", "\n").Split('\n'))
            {
                Match m = FenceLine.Match(raw);
                if (!inCode)
                {
                    if (m.Success)
                    {
                        Flush();
                        inCode = true;
                        fenceChar = m.Groups["fence"].Value[0];
                        fenceLen = m.Groups["fence"].Value.Length;
                        lang = m.Groups["info"].Value.Trim();
                        continue;
                    }
                }
                else if (m.Success && m.Groups["fence"].Value[0] == fenceChar
                         && m.Groups["fence"].Value.Length >= fenceLen
                         && m.Groups["info"].Value.Trim().Length == 0)
                {
                    Flush();
                    inCode = false;
                    lang = null;
                    continue;
                }
                sb.Append(raw).Append('\n');
            }
            Flush();
            return segments;
        }

#if NET8_0_OR_GREATER
        /// <summary>
        /// CDS.Markdown 把行内代码/缩进代码的底写死成浅灰 (240,240,240)，深色页面下每个字符都坐在
        /// 一块刺眼的浅色底上。渲染完把 RTF 颜色表里这一项换成调色板的控件底色；浅色页面不动。
        /// shortcut: 改的是库硬编码的颜色表项，库换配色时这里自动不命中（无害）；库放开代码底色属性后改用它。
        /// </summary>
        public static void RecolorCodeChip(CDS.Markdown.MarkdownTextBox box, Color pageBack)
        {
            if (box == null) return;
            string rtf = box.Rtf;
            string replaced = RecolorRtf(rtf, pageBack);
            if (!ReferenceEquals(replaced, rtf)) box.Rtf = replaced;
        }

        /// <summary>深色主题的代码底色：优先调色板 Control，否则内置深灰。</summary>
        private static Color CodeChipColor()
            => ChatTheme.Current?.Control is { } c && c.GetBrightness() < 0.5f
                ? c
                : Color.FromArgb(0x2B, 0x2B, 0x2B);

        /// <summary>纯函数：浅灰代码底 → 主题代码底（浅色页面/没有该颜色表项原样返回；未命中返回同一引用）。</summary>
        public static string RecolorRtf(string rtf, Color pageBack)
        {
            if (string.IsNullOrEmpty(rtf) || pageBack.GetBrightness() >= 0.5f) return rtf;
            const string builtin = @"\red240\green240\blue240";
            if (rtf.IndexOf(builtin, StringComparison.Ordinal) < 0) return rtf;
            Color chip = CodeChipColor();
            return rtf.Replace(builtin, @"\red" + chip.R + @"\green" + chip.G + @"\blue" + chip.B);
        }

        /// <summary>
        /// 后台 STA 线程预渲染 markdown 并一次产出最终 RTF（SetMarkdown 与深色代码底替换合并为一次）：
        /// 实测 9532 字符的 README，UI 线程 SetMarkdown ≈0.96s，后台产 RTF 后 UI 线程只赋 <c>box.Rtf</c> 13–23ms。
        /// UI 线程只保留赋值；渲染失败/取消时 Task 抛异常，调用方退回 UI 线程同步渲染。
        /// </summary>
        public static Task<string> RenderRtfAsync(string markdown, Font font, Color foreColor, Color backColor,
            Color pageBack, CancellationToken ct = default)
        {
            string text = markdown ?? "";
            // 字体在 UI 线程取好，后台线程自己重建一份（不跨线程共用 GDI 对象）
            string family = font?.FontFamily.Name ?? SystemFonts.DefaultFont.FontFamily.Name;
            float size = font?.SizeInPoints ?? SystemFonts.DefaultFont.SizeInPoints;
            FontStyle style = font?.Style ?? FontStyle.Regular;

            var tcs = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
            var thread = new Thread(() =>
            {
                try
                {
            using var box = new CDS.Markdown.MarkdownTextBox
                    {
                        TabStop = false,
                        Font = new Font(family, size, style),
                        ForeColor = foreColor,
                        BackColor = backColor,
                    };
                    // 控件未建句柄时 Rtf/ForeColor 仍是控件属性，只在 STA 线程内使用（不跨线程碰 GDI）
                    box.SetMarkdown(text);
                    string rtf = RecolorRtf(box.Rtf, pageBack);
                    tcs.TrySetResult(rtf);
                }
                catch (Exception ex)
                {
                    tcs.TrySetException(ex);
                }
            })
            {
                IsBackground = true,
                Name = "OpenLoop.MarkdownRender",
            };
            thread.SetApartmentState(ApartmentState.STA);
            CancellationTokenRegistration reg = default;
            if (ct.CanBeCanceled) reg = ct.Register(() => tcs.TrySetCanceled(ct));
            if (reg != default) _ = tcs.Task.ContinueWith(_ => reg.Dispose(), TaskScheduler.Default);
            thread.Start();
            return tcs.Task;
        }
#endif
    }
}
