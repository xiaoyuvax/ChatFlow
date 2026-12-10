using System.Collections;
using System.Drawing;
using System.Reflection;
using System.Windows.Forms;
using Xunit;
using WF = System.Windows.Forms;

namespace ChatFlow.Tests
{
    /// <summary>
    /// 工具行 gutter 图标：识别工具行、点击后浮层显示完整行文本、浮层宽度封顶 ChatFlow 的 2/3。
    /// </summary>
    [Collection("ThemeState")]
    public class ChatToolLineGutterTests
    {
        private const string ToolLine = " >> ReadFile[path=D:\\PUB\\OpenLoop\\src\\openloop\\某个很深的文件.cs, recursive=False] · 348ms";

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

        private static ChatFlowControl Host(out Form host)
        {
            var flow = new ChatFlowControl
            {
                Size = new Size(900, 500),
                ChatFont = new Font("Microsoft YaHei UI", 9F),
            };
            host = new Form { Size = new Size(940, 560) };
            host.Controls.Add(flow);
            host.Show();
            flow.Dock = DockStyle.Fill;
            return flow;
        }

        private static IEnumerable<ChatMessageRow> RealizedRows(ChatFlowControl flow)
        {
            object dict = Field(flow, "realized");
            var values = (ICollection)dict.GetType().GetProperty("Values")!.GetValue(dict)!;
            foreach (ChatMessageRow row in values) yield return row;
        }

        private static RowTextBox BodyBox(ChatMessageRow row) => (RowTextBox)Field(row, "txt");

        private static string PopupText(ChatFlowControl flow)
        {
            var drop = (ToolStripDropDown)Field(flow, "toolDrop");
            var host = (ToolStripControlHost)drop.Items[0];
            return (string)Field(host.Control, "text");
        }

        [StaFact]
        public void ToolLine_GutterIcon_ClickOpensPopupWithFullLine()
        {
            var flow = Host(out var host);
            try
            {
                var book = new ChatTurnBook();
                book.AddTurn(new ChatTurn
                {
                    User = new ChatMessage("user", "读文件"),
                    Assistant = new ChatMessage("assistant", ToolLine),
                });

                flow.Bind(book);
                Pump(300);

                var row = RealizedRows(flow).First(r => r.Item is { IsUser: false });
                var box = BodyBox(row);

                var r = box.ToolTagBounds(0);
                Assert.True(r is { IsEmpty: false }, "工具行没有挂 gutter 图标");

                var at = new Point(r.Left + r.Width / 2, r.Top + r.Height / 2);
                var onDown = typeof(RowTextBox).GetMethod("OnMouseDown", BindingFlags.Instance | BindingFlags.NonPublic)!;
                onDown.Invoke(box, [new WF.MouseEventArgs(WF.MouseButtons.Left, 1, at.X, at.Y, 0)]);
                Pump(60);

                Assert.NotNull(Field(flow, "toolDrop"));
                Assert.Equal(ToolLine, PopupText(flow));
            }
            finally
            {
                host.Hide();
                host.Dispose();
            }
        }

        [StaFact]
        public void ToolPopup_Width_NeverExceedsTwoThirdsOfFlow()
        {
            var flow = Host(out var host);
            try
            {
                flow.Bind(new ChatTurnBook());
                Pump(120);
                string longLine = " >> Shell[command=" + new string('x', 500) + "]";
                flow.ShowToolPopup(longLine, flow.PointToScreen(new Point(100, 100)));
                Pump(60);

                var drop = (ToolStripDropDown)Field(flow, "toolDrop");
                Assert.NotNull(drop);
                int cap = flow.ClientSize.Width * 2 / 3;
                Assert.True(drop.Size.Width <= cap, $"浮层宽度 {drop.Size.Width} 超过 2/3 上限 {cap}");
                flow.HideToolPopup();
                Assert.Null(Field(flow, "toolDrop"));
            }
            finally
            {
                host.Hide();
                host.Dispose();
            }
        }
    }
}
