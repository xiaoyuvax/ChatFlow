using System.Collections;
using System.Reflection;
using ChatFlow;
using FastColoredTextBoxNS.Types;
using Xunit;
using WF = System.Windows.Forms;

namespace ChatFlow.Tests
{
    /// <summary>
    /// 全文搜索命中跳转（<see cref="ChatFlowControl.JumpToHit"/>）：会话总览点了子行之后，
    /// 要把目标轮滚进视口、把折叠着的分段展开，并把关键字刷成命中样式。
    /// </summary>
    [Collection("ThemeState")]
    public class ChatJumpToHitTests
    {
        private static string Body(string word, int lines)
            => string.Join("\n", Enumerable.Repeat($"这一行里有 {word} 这个词，用来撑高行数。", lines));

        private static ChatTurnBook Book(int turns, string word)
        {
            var book = new ChatTurnBook();
            for (int i = 0; i < turns; i++)
                book.AddTurn(new ChatTurn
                {
                    User = new ChatMessage("user", "问题 " + i),
                    Assistant = new ChatMessage("assistant", Body(word, 30))
                });
            return book;
        }

        private static object Field(object target, string name)
            => target.GetType().GetField(name, BindingFlags.Instance | BindingFlags.NonPublic)?.GetValue(target);

        private static void Pump(int ms)
        {
            long start = Environment.TickCount64;
            while (Environment.TickCount64 - start < ms)
            {
                WF.Application.DoEvents();
                System.Threading.Thread.Sleep(10);
            }
        }

        [StaFact]
        public void JumpToHit_scrolls_to_the_turn_and_highlights_the_word()
        {
            using var flow = new ChatFlowControl
            {
                Size = new System.Drawing.Size(900, 600),
                ChatFont = new System.Drawing.Font("Microsoft YaHei UI", 9F)
            };
            using var host = new WF.Form { Size = new System.Drawing.Size(940, 660) };
            host.Controls.Add(flow);
            host.Show();
            try
            {
                var book = Book(8, "needle");
                flow.Bind(book);
                Pump(500);

                var vbar = (WF.VScrollBar)Field(flow, "vbar");
                Assert.True(vbar.Visible, "测试前提：内容要多到出现滚动条");

                // 从末尾跳到第 2 轮（0 起 index 1）
                flow.ScrollToEnd();
                Pump(200);
                Assert.True(flow.JumpToHit(1, 0, "needle"));

                var realized = (IDictionary)Field(flow, "realized");
                var rows = realized.Values.Cast<ChatMessageRow>().Where(r => r.Visible).ToList();
                var target = rows.Where(r => ReferenceEquals(r.Item?.Turn, book.Turns[1])).ToList();
                Assert.NotEmpty(target);
                // 目标轮落在视口内
                Assert.Contains(target, r => r.Top + r.Height > 0 && r.Top < flow.Height);
                // 不再跟随末尾（用户是在看历史）
                Assert.True(vbar.Value < vbar.Maximum);
            }
            finally
            {
                host.Hide();
            }
        }

        [StaFact]
        public void JumpToHit_expands_a_collapsed_thinking_block()
        {
            using var flow = new ChatFlowControl
            {
                Size = new System.Drawing.Size(900, 600),
                ChatFont = new System.Drawing.Font("Microsoft YaHei UI", 9F)
            };
            using var host = new WF.Form { Size = new System.Drawing.Size(940, 660) };
            host.Controls.Add(flow);
            host.Show();
            try
            {
                var book = Book(4, "needle");
                // 第二轮带思维链且先折叠：跳过去要能自己展开，否则滚到的是一个藏起来的位置
                var turn = book.Turns[2];
                turn.ReasoningText = string.Join("\n", Enumerable.Repeat("思考：这里也提到 needle 这个词。", 12));
                turn.ThinkingExpanded = false;
                flow.Bind(book);
                Pump(400);

                Assert.True(flow.JumpToHit(2, 0, "needle"));
                var realized = (IDictionary)Field(flow, "realized");
                var row = realized.Values.Cast<ChatMessageRow>()
                    .FirstOrDefault(r => ReferenceEquals(r.Item?.Turn, turn) && r.Item?.IsUser == false);
                Assert.NotNull(row);
                Assert.NotNull(row.Item.ThinkingText);
                Assert.True(row.Item.ThinkingExpanded, "命中所在分段应被展开");
            }
            finally
            {
                host.Hide();
            }
        }

        [StaFact]
        public void JumpToHit_highlights_the_word_in_the_row()
        {
            using var flow = new ChatFlowControl
            {
                Size = new System.Drawing.Size(900, 600),
                ChatFont = new System.Drawing.Font("Microsoft YaHei UI", 9F)
            };
            using var host = new WF.Form { Size = new System.Drawing.Size(940, 660) };
            host.Controls.Add(flow);
            host.Show();
            try
            {
                var book = Book(3, "needle");
                book.Turns[1].AssistantText = "开头 needle 中间 needle 结尾";
                flow.Bind(book);
                Pump(400);

                Assert.True(flow.JumpToHit(1, 0, "needle"));
                var realized = (IDictionary)Field(flow, "realized");
                var row = realized.Values.Cast<ChatMessageRow>()
                    .FirstOrDefault(r => ReferenceEquals(r.Item?.Turn, book.Turns[1]) && r.Item?.IsUser == false);
                Assert.NotNull(row);
                Assert.False(ChatTextStyler.HighlightBack.IsEmpty, "命中底色应已按主题算出来");
                var box = row.BodyBox;
                var style = (Style)typeof(ChatTextStyler)
                    .GetField("HighlightStyle", BindingFlags.Static | BindingFlags.NonPublic)?.GetValue(null);
                Assert.NotNull(style);

                // 命中处带上命中样式，同一行的其它字符没有
                var line = box[0];
                string text = box.GetLineText(0);
                int offset = text.IndexOf("needle", StringComparison.OrdinalIgnoreCase);
                Assert.True(offset >= 0, "测试前提：正文第一行含关键字");
                Assert.Contains(style, line[offset].Styles);
                int plain = text.LastIndexOf('。');
                if (plain > offset) Assert.DoesNotContain(style, line[plain].Styles);
            }
            finally
            {
                host.Hide();
            }
        }

        [StaFact]
        public void JumpToHit_returns_false_for_unknown_turn()        {
            using var flow = new ChatFlowControl
            {
                Size = new System.Drawing.Size(600, 400),
                ChatFont = new System.Drawing.Font("Microsoft YaHei UI", 9F)
            };
            using var host = new WF.Form { Size = new System.Drawing.Size(640, 460) };
            host.Controls.Add(flow);
            host.Show();
            try
            {
                flow.Bind(Book(2, "needle"));
                Pump(300);
                Assert.False(flow.JumpToHit(99, 0, "needle"));
                Assert.False(flow.JumpToHit(-1, 0, "needle"));
            }
            finally
            {
                host.Hide();
            }
        }
    }
}
