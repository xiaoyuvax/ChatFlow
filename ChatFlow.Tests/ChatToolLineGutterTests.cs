using System.Collections;
using System.Drawing;
using System.Reflection;
using System.Windows.Forms;
using Xunit;
using WF = System.Windows.Forms;

namespace ChatFlow.Tests
{
    /// <summary>
    /// 工具行 gutter 图标：识别工具行、点击后浮层显示完整行文本、浮层宽度封顶 ChatFlow 的 80%。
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

        private static Size PopupSize(ChatFlowControl flow)
        {
            var drop = (ToolStripDropDown)Field(flow, "toolDrop");
            Assert.NotNull(drop);
            return drop.Size;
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
        public void ToolPopup_Width_NeverExceedsFourFifthsOfFlow()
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
                int cap = flow.ClientSize.Width * 4 / 5;
                Assert.True(drop.Size.Width <= cap, $"浮层宽度 {drop.Size.Width} 超过 80% 上限 {cap}");
                flow.HideToolPopup();
                Assert.Null(Field(flow, "toolDrop"));
            }
            finally
            {
                host.Hide();
                host.Dispose();
            }
        }

        /// <summary>点开图标要看的是原始调用（长参数不省略）：正文那行被压成「共 N 字符」，
        /// 浮层必须给出完整参数，否则这个功能等于没有。</summary>
        [StaFact]
        public void ToolLine_ClickShowsUnelidedArgs()
        {
            var flow = Host(out var host);
            try
            {
                string command = "python -X utf8 -c \"print('" + new string('y', 300) + "')\" --flag value";
                string display = $" >> Shell[command={command[..20]}…{command[^20..]}（共 {command.Length} 字符）] · 120ms";
                var book = new ChatTurnBook();
                var turn = new ChatTurn
                {
                    User = new ChatMessage("user", "跑命令"),
                    // 显示行被省略（与 Core 的 SummarizeArgs 同形）
                    Assistant = new ChatMessage("assistant", display),
                    ToolCallLines = display,
                };
                turn.AddToolDetail($" >> Shell[command: {command}] · 120ms");

                book.AddTurn(turn);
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

                string shown = PopupText(flow);
                Assert.Contains(command, shown);
                Assert.DoesNotContain("（共", shown);
                flow.HideToolPopup();
            }
            finally
            {
                host.Hide();
                host.Dispose();
            }
        }

        /// <summary>明细只留最近若干条：被裁掉的旧行必须退回显示行，不能张冠李戴。</summary>
        [StaFact]
        public void ToolDetails_TrimmedOldLines_FallBackToDisplayLine()
        {
            var turn = new ChatTurn();
            for (int i = 0; i < ChatTurn.MaxToolDetails + 5; i++)
            {
                string line = $" >> Step[{i}]";
                turn.ToolCallLines = i == 0 ? line : turn.ToolCallLines + "\n" + line;
                turn.AddToolDetail($" >> Step[full args {i}]");
            }

            Assert.Equal(ChatTurn.MaxToolDetails, turn.ToolDetails.Count);
            // 最近一条对得上
            Assert.Equal($" >> Step[full args {ChatTurn.MaxToolDetails + 4}]",
                turn.ToolDetailOf($" >> Step[{ChatTurn.MaxToolDetails + 4}]"));
            // 被裁掉的早期行：没有明细，退回显示行
            Assert.Null(turn.ToolDetailOf(" >> Step[0]"));
        }

        /// <summary>浮层按内容自适应：短文本不撑满 80%，长文本折成多行（高度随之增长）。</summary>
        [StaFact]
        public void ToolPopup_Size_FollowsText()
        {
            var flow = Host(out var host);
            try
            {
                flow.Bind(new ChatTurnBook());
                Pump(120);

                flow.ShowToolPopup(" >> Read[path: a.cs]", flow.PointToScreen(new Point(100, 100)));
                Pump(60);
                Size small = PopupSize(flow);
                flow.HideToolPopup();

                string longLine = " >> Shell[" + new string('z', 400) + "]";
                flow.ShowToolPopup(longLine, flow.PointToScreen(new Point(100, 100)));
                Pump(60);
                Size big = PopupSize(flow);
                flow.HideToolPopup();

                Assert.True(small.Width < flow.ClientSize.Width * 4 / 5,
                    $"短文本浮层宽度 {small.Width} 不该顶到 80% 上限");
                Assert.True(big.Width > small.Width, "长文本浮层该更宽");
                Assert.True(big.Height > small.Height, "折行后浮层该更高");
            }
            finally
            {
                host.Hide();
                host.Dispose();
            }
        }

        /// <summary>折行只由显示宽度决定：分隔符（空格、逗号、等号）不算断点，每行都吃满可用宽度。</summary>
        [Fact]
        public void Wrap_BreaksOnlyByWidth_NotAtSeparators()
        {
            var method = typeof(ChatFlowControl).GetNestedType("ToolLinePanel", BindingFlags.NonPublic)!
                .GetMethod("Wrap", BindingFlags.Static | BindingFlags.NonPublic)!;
            var font = new Font("Consolas", 9F);
            int maxW = 140;

            // 文本里有大量空格可断，但折行必须按宽度贪心：每行（除末行）宽度应接近上限，不会在第一个空格就断
            string text = "aaaa bbbb cccc dddd eeee ffff gggg hhhh";
            var a = (List<string>)method.Invoke(null, [text, font, maxW])!;
            Assert.True(a.Count > 1);
            Assert.Equal(text, string.Concat(a));
            const TextFormatFlags MeasureFlags =
                TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine;
            for (int i = 0; i < a.Count - 1; i++)
            {
                int next = TextRenderer.MeasureText(a[i] + a[i + 1][..1], font,
                    new Size(int.MaxValue, int.MaxValue), MeasureFlags).Width;
                Assert.True(next > maxW,
                    $"第 {i + 1} 行「{a[i]}」后还能再放一个字符（宽 {next}px ≤ {maxW}px），未吃满宽度就提前折行了");
            }

            // 纯长 token（无任何分隔符）同样按宽度折
            var b = (List<string>)method.Invoke(null, ["a".PadRight(300, 'x'), font, maxW])!;
            Assert.True(b.Count > 1);
            Assert.All(b, line => Assert.Contains("x", line));
        }

        /// <summary>文本自带的换行符（\r\n、\r、\n 及 Unicode 软换行 U+2028/U+2029/U+0085）仍按换行处理，不被宽度折行规则吞掉。</summary>
        [Fact]
        public void Wrap_KeepsOriginalLineBreaks()
        {
            var method = typeof(ChatFlowControl).GetNestedType("ToolLinePanel", BindingFlags.NonPublic)!
                .GetMethod("Wrap", BindingFlags.Static | BindingFlags.NonPublic)!;
            var font = new Font("Consolas", 9F);
            int maxW = 400;

            var lf = (List<string>)method.Invoke(null, ["line1\nline2\nline3", font, maxW])!;
            Assert.Equal(["line1", "line2", "line3"], lf);

            var crlf = (List<string>)method.Invoke(null, ["a\r\nb\r\nc", font, maxW])!;
            Assert.Equal(["a", "b", "c"], crlf);

            var cr = (List<string>)method.Invoke(null, ["x\ry", font, maxW])!;
            Assert.Equal(["x", "y"], cr);

            var unicode = (List<string>)method.Invoke(null, ["p\u2028q\u2029r\u0085s\u000Bv\u000Cw", font, maxW])!;
            Assert.Equal(["p", "q", "r", "s", "v", "w"], unicode);
        }

        /// <summary>长路径里分隔符密集（C:\ 这种）时也必须每行用满宽度，不允许 2~3 个字符的碎行。</summary>
        [Fact]
        public void Wrap_LongPath_FillsWidthWithoutTinyFragments()
        {
            var method = typeof(ChatFlowControl).GetNestedType("ToolLinePanel", BindingFlags.NonPublic)!
                .GetMethod("Wrap", BindingFlags.Static | BindingFlags.NonPublic)!;
            var font = new Font("Consolas", 9F);
            int maxW = 140;

            string path = "C:\\Users\\Xiaoyu\\AppData\\Roaming\\OpenLoop\\chats\\一个很长的会话文件.json";
            var lines = (List<string>)method.Invoke(null, [path, font, maxW])!;

            Assert.True(lines.Count > 1, "路径超宽应折成多行");
            for (int i = 0; i < lines.Count - 1; i++)
            {
                int w = TextRenderer.MeasureText(lines[i], font).Width;
                Assert.True(w > maxW * 8 / 10,
                    $"第 {i + 1} 行只有 {lines[i].Length} 字符（宽 {w}px），未吃满宽度：{lines[i]}");
            }
        }
    }
}