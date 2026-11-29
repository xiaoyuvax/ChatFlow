using System.Collections;
using System.Diagnostics;
using System.Reflection;
using ChatFlow;
using Xunit;
using WF = System.Windows.Forms;

namespace ChatFlow.Tests
{
    /// <summary>拖动缩放的耗时探针：A = 旧行为（每像素给每行改宽度），B = 现在的 RepositionOnly（只挪 Top）。
    /// 数字写进临时目录，供人对比，不做断言（机器负载会让阈值不稳）。</summary>
    [Collection("ThemeState")]
    public class ZzResizeDragProbe
    {
        private static readonly string Log = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "chatflow-resize-drag.txt");

        private static string Body(int lines)
            => string.Concat(Enumerable.Repeat("这是一段用来撑高内容、让历史需要滚动的正文，含 **粗体** 与 `代码` 片段。\n", lines));

        private static ChatTurnBook Book(int turns)
        {
            var book = new ChatTurnBook();
            for (int i = 0; i < turns; i++)
                book.AddTurn(new ChatTurn
                {
                    User = new ChatMessage("user", "问题 " + i),
                    Assistant = new ChatMessage("assistant", Body(8)),
                    ReasoningText = string.Join("\n", Enumerable.Range(0, 40).Select(n => $"推理第 {n} 行，内容略长一些，用来模拟真实思维链的长度。")),
                    ToolCallLines = "→ read_file(path=a.txt)",
                    ThinkingExpanded = true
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
                System.Threading.Thread.Sleep(5);
            }
        }

        private static long Time(Action a)
        {
            var sw = Stopwatch.StartNew();
            a();
            return sw.ElapsedMilliseconds;
        }

        private static List<ChatMessageRow> VisibleRows(ChatFlowControl flow)
            => ((IDictionary)Field(flow, "realized")).Values.Cast<ChatMessageRow>().Where(r => r.Visible).ToList();

        [StaFact]
        public void Drag_Cost()
        {
            using var flow = new ChatFlowControl
            {
                Size = new System.Drawing.Size(2750, 1290),
                ChatFont = new System.Drawing.Font("Microsoft YaHei UI", 9F)
            };
            using var host = new WF.Form { Size = new System.Drawing.Size(2800, 1400) };
            host.Controls.Add(flow);
            host.Show();
            try
            {
                flow.Bind(Book(40));
                Pump(1500);
                flow.ScrollToEnd();
                Pump(1500);

                var rows = VisibleRows(flow);
                int w0 = flow.Width;

                // A：旧路径——每个像素给每行按新宽度 SetBounds（宽度变化 → OnSizeChanged → LayoutContent）
                long oldTotal = 0;
                for (int step = 0; step < 60; step++)
                {
                    int w = w0 + (step % 2 == 0 ? 2 : 0);
                    oldTotal += Time(() =>
                    {
                        foreach (var row in rows) row.SetBounds(0, row.Top, w, row.Height);
                    });
                }
                Pump(1200);

                // B：新路径——真实拖动（只改控件宽度，OnResize 里只挪 Top）。分开计布局与重画
                long setTotal = 0, paintTotal = 0;
                for (int step = 0; step < 60; step++)
                {
                    int w = w0 + (step % 2 == 0 ? 2 : 0);
                    setTotal += Time(() => { flow.Width = w; });
                    paintTotal += Time(() => WF.Application.DoEvents());
                }
                long newTotal = setTotal + paintTotal;

                // C：松手后的收尾（debounce 重排 + 逐行 markdown 补渲），以节拍器停下为准
                var pump = (WF.Timer)Field(flow, "markdownPump");
                long settle = Time(() =>
                {
                    long start = Environment.TickCount64;
                    bool started = false;
                    while (Environment.TickCount64 - start < 20000)
                    {
                        WF.Application.DoEvents();
                        System.Threading.Thread.Sleep(5);
                        if (pump.Enabled) started = true;
                        else if (started) break;
                    }
                });

                // D：松手后全量重估（清高度缓存 + 按会话所有条目重算前缀和）——决定要不要把它也分帧
                var clear = typeof(ChatFlowControl).GetMethod("ClearHeights", BindingFlags.Instance | BindingFlags.NonPublic);
                var usl = typeof(ChatFlowControl).GetMethod("UpdateScrollAndLayout", BindingFlags.Instance | BindingFlags.NonPublic);
                int itemCount = ((IList)Field(flow, "items")).Count;
                long estimate = Time(() =>
                {
                    clear.Invoke(flow, null);
                    usl.Invoke(flow, null);
                });
                Pump(800);

                System.IO.File.AppendAllText(Log,
                    $"rows={rows.Count} w={w0} old60={oldTotal}ms new60={newTotal}ms (layout={setTotal} paint={paintTotal}) settle={settle}ms items={itemCount} estimate={estimate}ms\n");
            }
            finally
            {
                host.Hide();
            }
        }
    }
}
