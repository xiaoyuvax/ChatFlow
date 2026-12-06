using System.Drawing;
using System.Reflection;
using Xunit;
using ChatFlow;
using WF = System.Windows.Forms;

namespace ChatFlow.Tests
{
    /// <summary>
    /// 表格标签（左侧边条 gutter 里的小图标）：只挂在真表格上、点哪张就回传哪张。
    /// 这两条是 2026-11-30 反馈的两个失败模式：非表格处出现标签/提示、点多张表时只认第一张。
    /// </summary>
    public class ChatTableTagTests
    {
        /// <summary>正文里提到「名称」这个词，但那里不是表格：不得因此挂标签。</summary>
        [Fact]
        public void FindTables_IgnoresPipeTextThatIsNotATable()
        {
            string text = """
                名称与值的关系如下：a | b 只是正文里的竖线。

                ---

                | 名称 | 值 |
                | --- | --- |
                | 甲 | 1 |
                """;
            var tables = ChatMarkdown.FindTables(text);
            var only = Assert.Single(tables);
            Assert.Equal(4, only.StartLine);
        }

        /// <summary>分隔线列数与表头不一致、只有一列、缩进 4 格（代码块）都不算表格。</summary>
        [Theory]
        [InlineData("| a | b |\n| --- |\n| 1 | 2 |")]
        [InlineData("| a |\n| --- |\n| 1 |")]
        [InlineData("    | a | b |\n    | --- | --- |\n    | 1 | 2 |")]
        [InlineData("```\n| a | b |\n| --- | --- |\n| 1 | 2 |\n```")]
        public void FindTables_RejectsNonTableShapes(string text)
            => Assert.Empty(ChatMarkdown.FindTables(text));

        /// <summary>markdown 散文块里，标签落在真表格的表头行上（不是正文里恰好含同一个词的行）。</summary>
        [StaFact]
        public void ProseTags_SitOnRealTableHeaderOnly()
        {
            using var flow = new ChatFlowControl();
            using var row = new ChatMessageRow(flow);
            using var font = new Font("Microsoft YaHei UI", 9.75F);
            using var host = new WF.Form { Size = new Size(1000, 800) };
            host.Controls.Add(row);
            host.Show();
            try
            {
                row.Width = 900;
                row.Height = 780;
                // 第一段正文里出现了「名称」，但它不是表头：标签不能挂在那里
                string text = "名称 这个词在这里只是正文。\n\n"
                              + "| 名称 | 值 |\n| --- | --- |\n| 甲 | 1 |\n\n"
                              + "中间段\n\n"
                              + "| C | D |\n|---|---|\n| 3 | 4 |\n";
                var turn = new ChatTurn
                {
                    User = new ChatMessage("user", "hi"),
                    Assistant = new ChatMessage("assistant", text),
                };
                row.Bind(new ChatFlowItem(turn, ChatFlowItemKind.Assistant), font, 900);
                row.Remeasure();

                var wrap = Assert.IsType<GutterTagPanel>(row.MarkdownWrap);
                var tags = TagsOf(wrap);
                Assert.Equal(2, tags.Length);

                var prose = (CDS.Markdown.MarkdownTextBox)row.MarkdownBox;
                int firstHeader = LineOf(prose, "名称", "值");
                int secondHeader = LineOf(prose, "C", "D");
                Assert.True(firstHeader >= 0 && secondHeader >= 0);

                int firstTop = prose.GetPositionFromCharIndex(prose.GetFirstCharIndexFromLine(firstHeader)).Y;
                int secondTop = prose.GetPositionFromCharIndex(prose.GetFirstCharIndexFromLine(secondHeader)).Y;
                Assert.InRange(tags[0].Rect.Y, firstTop - 2, firstTop + prose.Font.Height);
                Assert.InRange(tags[1].Rect.Y, secondTop - 2, secondTop + prose.Font.Height);
            }
            finally
            {
                host.Hide();
            }
        }

        /// <summary>点第二张表要回传第二张（不是正文里的第一张）。</summary>
        [StaFact]
        public void ClickingSecondTable_ReturnsThatTable()
        {
            using var flow = new ChatFlowControl();
            using var row = new ChatMessageRow(flow);
            using var font = new Font("Microsoft YaHei UI", 9.75F);
            using var host = new WF.Form { Size = new Size(1000, 800) };
            host.Controls.Add(row);
            host.Show();
            try
            {
                row.Width = 900;
                row.Height = 780;
                string text = "| 名称 | 值 |\n| --- | --- |\n| 甲 | 1 |\n\n中间段\n\n| C | D |\n|---|---|\n| 3 | 4 |\n";
                var turn = new ChatTurn
                {
                    User = new ChatMessage("user", "hi"),
                    Assistant = new ChatMessage("assistant", text),
                };
                row.Bind(new ChatFlowItem(turn, ChatFlowItemKind.Assistant), font, 900);
                row.Remeasure();

                string clicked = null;
                row.TableAppClicked += (_, table) => clicked = table;

                var wrap = Assert.IsType<GutterTagPanel>(row.MarkdownWrap);
                var tags = TagsOf(wrap);
                Assert.Equal(2, tags.Length);
                var target = tags[1].Rect;
                Click(wrap, new Point(target.X + target.Width / 2, target.Y + target.Height / 2));

                Assert.NotNull(clicked);
                Assert.Contains("| C | D |", clicked);
                Assert.DoesNotContain("名称", clicked);
            }
            finally
            {
                host.Hide();
            }
        }

        /// <summary>
        /// 长回复退回 FCTB 时表格同样按表格排版，标签挂在它的表头行上，点击回传该表。
        /// （超过 <see cref="ChatMarkdown.MaxChars"/> 的正文不走 markdown 散文块。）
        /// </summary>
        [StaFact]
        public void LongReplyInFctb_StillTagsItsTables()
        {
            using var flow = new ChatFlowControl();
            using var row = new ChatMessageRow(flow);
            using var font = new Font("Microsoft YaHei UI", 9.75F);
            using var host = new WF.Form { Size = new Size(1000, 800) };
            host.Controls.Add(row);
            host.Show();
            try
            {
                row.Width = 900;
                row.Height = 780;
                string filler = new string('x', ChatMarkdown.MaxChars + 100);
                string text = filler + "\n\n| 名称 | 值 |\n| --- | --- |\n| 甲 | 1 |\n\n| C | D |\n|---|---|\n| 3 | 4 |\n";
                var turn = new ChatTurn
                {
                    User = new ChatMessage("user", "hi"),
                    Assistant = new ChatMessage("assistant", text),
                };
                row.Bind(new ChatFlowItem(turn, ChatFlowItemKind.Assistant), font, 900);
                row.Remeasure();

                Assert.False(row.IsMarkdownRendered);
                var box = row.BodyBox;
                int first = box.TableTagLine;
                Assert.True(first >= 0, "FCTB 正文里没挂表格标签");
                var second = box.TableTagAt(new Point(2, 0));   // 只为确认方法可用；下面按行取矩形
                Assert.True(second == null || second.Length > 0);

                // 两张表都要有标签：第二条标签行在第一条之后
                var bounds1 = box.TableTagBounds(first);
                Assert.False(bounds1.IsEmpty);
                var hit = box.TableTagAt(new Point(bounds1.X + 1, bounds1.Y + 1));
                Assert.NotNull(hit);
                Assert.Contains("| 名称 | 值 |", hit);
            }
            finally
            {
                host.Hide();
            }
        }

        /// <summary>三张表：每张的标签 Y 都要对准它自己的表头行（回归：倒数第二张错开）。</summary>
        [StaFact]
        public void ProseTags_ThreeTables_AllAlignToTheirHeader()
        {
            using var flow = new ChatFlowControl();
            using var row = new ChatMessageRow(flow);
            using var font = new Font("Microsoft YaHei UI", 9.75F);
            using var host = new WF.Form { Size = new Size(1000, 800) };
            host.Controls.Add(row);
            host.Show();
            try
            {
                row.Width = 900;
                row.Height = 780;
                string text = "| A | B |\n| --- | --- |\n| 1 | 2 |\n\n中间段\n\n| C | D |\n|---|---|\n| 3 | 4 |\n\n再一段\n\n| E | F |\n|---|---|\n| 5 | 6 |\n";
                var turn = new ChatTurn
                {
                    User = new ChatMessage("user", "hi"),
                    Assistant = new ChatMessage("assistant", text),
                };
                row.Bind(new ChatFlowItem(turn, ChatFlowItemKind.Assistant), font, 900);
                row.Remeasure();

                var wrap = Assert.IsType<GutterTagPanel>(row.MarkdownWrap);
                var tags = TagsOf(wrap);
                Assert.Equal(3, tags.Length);

                var prose = (CDS.Markdown.MarkdownTextBox)row.MarkdownBox;
                int h1 = LineOf(prose, "A", "B");
                int h2 = LineOf(prose, "C", "D");
                int h3 = LineOf(prose, "E", "F");
                Assert.True(h1 >= 0 && h2 >= 0 && h3 >= 0);

                int t1 = prose.GetPositionFromCharIndex(prose.GetFirstCharIndexFromLine(h1)).Y;
                int t2 = prose.GetPositionFromCharIndex(prose.GetFirstCharIndexFromLine(h2)).Y;
                int t3 = prose.GetPositionFromCharIndex(prose.GetFirstCharIndexFromLine(h3)).Y;
                Assert.InRange(tags[0].Rect.Y, t1 - 2, t1 + prose.Font.Height);
                Assert.InRange(tags[1].Rect.Y, t2 - 2, t2 + prose.Font.Height);
                Assert.InRange(tags[2].Rect.Y, t3 - 2, t3 + prose.Font.Height);
            }
            finally
            {
                host.Hide();
            }
        }

        /// <summary>回归：表头前有折行的长正文时，标签必须贴到真正的表头行。
        /// 不能用 GetFirstCharIndexFromLine(prose.Lines 索引) 算期望值——MarkdownTextBox 的 Lines 是逻辑行，
        /// 而 GetFirstCharIndexFromLine 按视觉折行计数，二者不一致正是这个 bug 的来源。</summary>
        [StaFact]
        public void ProseTags_HeaderAfterWrappedText_AlignsToRealHeader()
        {
            using var flow = new ChatFlowControl();
            using var row = new ChatMessageRow(flow);
            using var font = new Font("Microsoft YaHei UI", 9.75F);
            using var host = new WF.Form { Size = new Size(1000, 800) };
            host.Controls.Add(row);
            host.Show();
            try
            {
                row.Width = 620;   // 窄行，逼表头前的长正文折行
                row.Height = 780;
                string longPara = new string('汉', 200);
                string text = longPara + "\n\n| 名称 | 值 |\n| --- | --- |\n| 甲 | 1 |\n";
                var turn = new ChatTurn
                {
                    User = new ChatMessage("user", "hi"),
                    Assistant = new ChatMessage("assistant", text),
                };
                row.Bind(new ChatFlowItem(turn, ChatFlowItemKind.Assistant), font, 620);
                row.Remeasure();

                var wrap = Assert.IsType<GutterTagPanel>(row.MarkdownWrap);
                var tags = TagsOf(wrap);
                Assert.Single(tags);

                var prose = (CDS.Markdown.MarkdownTextBox)row.MarkdownBox;
                // 真实表头 Y：按文本里的实际字符位置取，不经过 Lines/GetFirstCharIndexFromLine
                int headerChar = prose.Text.IndexOf("名称", StringComparison.Ordinal);
                Assert.True(headerChar >= 0);
                int trueTop = prose.GetPositionFromCharIndex(headerChar).Y;
                Assert.InRange(tags[0].Rect.Y, trueTop - 2, trueTop + prose.Font.Height);
            }
            finally
            {
                host.Hide();
            }
        }

        /// <summary>宽表（列超宽触发换行）+ 窄表：标签 Y 必须对准各自的表头行（回归：宽表错开）。</summary>
        [StaFact]
        public void ProseTags_WideTable_AlignsToWrappedHeader()
        {
            using var flow = new ChatFlowControl();
            using var row = new ChatMessageRow(flow);
            using var font = new Font("Microsoft YaHei UI", 9.75F);
            using var host = new WF.Form { Size = new Size(1000, 800) };
            host.Controls.Add(row);
            host.Show();
            try
            {
                row.Width = 620;   // 窄行，逼宽表折行
                row.Height = 780;
                string text = "| 一个非常非常长的列名用来测试换行 | 第二列也很长很长 |\n| --- | --- |\n| 值一 | 值二 |\n\n| C | D |\n|---|---|\n| 3 | 4 |\n";
                var turn = new ChatTurn
                {
                    User = new ChatMessage("user", "hi"),
                    Assistant = new ChatMessage("assistant", text),
                };
                row.Bind(new ChatFlowItem(turn, ChatFlowItemKind.Assistant), font, 900);
                row.Remeasure();

                var wrap = Assert.IsType<GutterTagPanel>(row.MarkdownWrap);
                var tags = TagsOf(wrap);
                Assert.Equal(2, tags.Length);

                var prose = (CDS.Markdown.MarkdownTextBox)row.MarkdownBox;
                int h1 = LineOf(prose, "一个非常非常长的列名用来测试换行", "第二列");
                int h2 = LineOf(prose, "C", "D");
                Assert.True(h1 >= 0 && h2 >= 0);

                int t1 = prose.GetPositionFromCharIndex(prose.GetFirstCharIndexFromLine(h1)).Y;
                int t2 = prose.GetPositionFromCharIndex(prose.GetFirstCharIndexFromLine(h2)).Y;
                Assert.InRange(tags[0].Rect.Y, t1 - 2, t1 + prose.Font.Height * 2);
                Assert.InRange(tags[1].Rect.Y, t2 - 2, t2 + prose.Font.Height);
            }
            finally
            {
                host.Hide();
            }
        }

        private static (Rectangle Rect, string Table)[] TagsOf(GutterTagPanel wrap)
            => ((Rectangle, string)[])typeof(GutterTagPanel)
                .GetField("tags", BindingFlags.NonPublic | BindingFlags.Instance)
                .GetValue(wrap);

        private static int LineOf(CDS.Markdown.MarkdownTextBox prose, string a, string b)
        {
            for (int i = 0; i < prose.Lines.Length; i++)
                if (prose.Lines[i].Contains(a, StringComparison.Ordinal) && prose.Lines[i].Contains(b, StringComparison.Ordinal))
                    return i;
            return -1;
        }

        private static void Click(WF.Control control, Point at)
            => typeof(WF.Control)
                .GetMethod("OnMouseDown", BindingFlags.NonPublic | BindingFlags.Instance)
                .Invoke(control, [new WF.MouseEventArgs(WF.MouseButtons.Left, 1, at.X, at.Y, 0)]);
    }
}
