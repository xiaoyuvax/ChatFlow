using System.Reflection;
using FastColoredTextBoxNS;
using FastColoredTextBoxNS.Types;
using Xunit;
using ChatFlow;

namespace ChatFlow.Tests
{
    /// <summary>流式增量绑定：文本只追加时走 AppendText，全文与光标保持正确；非前缀变化回退全量重绑。</summary>
    [Collection("ThemeState")]
    public class ChatStreamingIncrementalTests
    {
        [StaFact]
        public void StreamingAppend_KeepsFullTextAndCaretAtEnd()
        {
            using var flow = new ChatFlowControl();
            using var row = new ChatMessageRow(flow);
            var host = new Form { Size = new Size(900, 400) };
            host.Controls.Add(row);
            host.Show();
            try
            {
                var turn = new ChatTurn
                {
                    Streaming = true,
                    User = new ChatMessage("user", "问题"),
                    Assistant = new ChatMessage("assistant", "第一段"),
                };
                var item = new ChatFlowItem(turn, ChatFlowItemKind.Assistant);
                row.Bind(item, new Font("Consolas", 9.75F), 800);
                var box = GetField<RowTextBox>(row, "txt");

                turn.Assistant.Text = "第一段\n第二段";
                row.Bind(item, new Font("Consolas", 9.75F), 800);

                Assert.Equal("第一段\n第二段", box.Text);
                // 追加后行数与光标位置：光标落在全文末尾、无选区
                Assert.Equal(2, box.LinesCount);
                Assert.Equal(new Place(3, 1), box.Selection.Start);
                Assert.Equal(box.Selection.Start, box.Selection.End);
            }
            finally
            {
                host.Hide();
                host.Dispose();
            }
        }

        [StaFact]
        public void StreamingReplace_FallsBackToFullRebind()
        {
            using var flow = new ChatFlowControl();
            using var row = new ChatMessageRow(flow);
            var host = new Form { Size = new Size(900, 400) };
            host.Controls.Add(row);
            host.Show();
            try
            {
                var turn = new ChatTurn
                {
                    Streaming = true,
                    User = new ChatMessage("user", "问题"),
                    Assistant = new ChatMessage("assistant", "旧的正文"),
                };
                var item = new ChatFlowItem(turn, ChatFlowItemKind.Assistant);
                row.Bind(item, new Font("Consolas", 9.75F), 800);
                var box = GetField<RowTextBox>(row, "txt");

                turn.Assistant.Text = "完全换掉的内容";
                row.Bind(item, new Font("Consolas", 9.75F), 800);

                Assert.Equal("完全换掉的内容", box.Text);
            }
            finally
            {
                host.Hide();
                host.Dispose();
            }
        }

        private static T GetField<T>(object instance, string name) where T : class
            => instance.GetType().GetField(name, BindingFlags.NonPublic | BindingFlags.Instance)?.GetValue(instance) as T
               ?? throw new InvalidOperationException($"字段 {name} 不存在或类型不符");
    }
}
