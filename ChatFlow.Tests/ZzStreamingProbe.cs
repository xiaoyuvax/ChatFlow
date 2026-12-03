using System.Collections;
using System.Diagnostics;
using System.Reflection;
using ChatFlow;
using Xunit;
using WF = System.Windows.Forms;

namespace ChatFlow.Tests
{
    /// <summary>流式长思维链每拍成本探针：模拟免费模型数万字思维链 + 长正文，测 UpdateStreamingMessage
    /// 每拍耗时（F-0b84662d 实测 1.0-1.55s 的来源定位）。数字写临时文件，不做断言（机器负载影响）。</summary>
    [Collection("ThemeState")]
    public class ZzStreamingProbe
    {
        private static readonly string Log = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "chatflow-streaming-probe.txt");

        private static object Field(object target, string name)
            => target.GetType().GetField(name, BindingFlags.Instance | BindingFlags.NonPublic)?.GetValue(target);

        private static List<ChatFlowItem> Items(ChatFlowControl flow)
            => ((IList)Field(flow, "items")).Cast<ChatFlowItem>().ToList();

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

        [StaFact]
        public void StreamingLongThinking_BeatCost()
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
                var book = new ChatTurnBook();
                var turn = new ChatTurn
                {
                    User = new ChatMessage("user", "问题"),
                    Assistant = new ChatMessage("assistant", ""),
                    Streaming = true,
                    ThinkingExpanded = true
                };
                book.AddTurn(turn);
                flow.Bind(book);
                Pump(1200);

                // 超长思维链（免费模型常态 3~6 万字）拆成多片后流式：每拍 UpdateStreamingMessage
                string thinking = new string('思', 60_000);
                turn.Phases.Add((0, 0, thinking, ""));
                flow.UpdateStreamingMessage(turn, "", force: true);
                Pump(1200);
                int itemCount = Items(flow).Count;

                // 连续 20 拍小增量（模拟流式追加）：测每拍耗时（节流 250ms 内不跑，force 跳过）
                // 前几拍拆片数在涨（RebuildItems），片数稳定后走就地重绑：两段分开计
                var rebuildTimes = new List<long>();
                var rebindTimes = new List<long>();
                int stablePieces = 0;
                for (int i = 0; i < 24; i++)
                {
                    turn.Phases[0] = (0, 0, turn.Phases[0].Thinking + new string('思', 400), "");
                    int piecesBefore = Items(flow).Count;
                    long ms = Time(() => flow.UpdateStreamingMessage(turn, "", force: true));
                    int piecesAfter = Items(flow).Count;
                    if (piecesAfter != piecesBefore) rebuildTimes.Add(ms);
                    else { rebindTimes.Add(ms); stablePieces = piecesAfter; }
                    Pump(8);
                }
                rebuildTimes.Sort();
                rebindTimes.Sort();
                long rp50 = rebuildTimes.Count > 0 ? rebuildTimes[rebuildTimes.Count / 2] : -1;
                long rp90 = rebuildTimes.Count > 0 ? rebuildTimes[(int)(rebuildTimes.Count * 0.9)] : -1;
                long bp50 = rebindTimes.Count > 0 ? rebindTimes[rebindTimes.Count / 2] : -1;
                long bp90 = rebindTimes.Count > 0 ? rebindTimes[(int)(rebindTimes.Count * 0.9)] : -1;

                // 正文也超长：正文流式每拍
                string body = new string('文', 40_000);
                turn.Assistant.Text = body;
                turn.Phases.Clear();
                flow.UpdateStreamingMessage(turn, body, force: true);
                Pump(1200);
                var bodyTimes = new List<long>();
                for (int i = 0; i < 20; i++)
                {
                    body += new string('文', 400);
                    long ms = Time(() => flow.UpdateStreamingMessage(turn, body, force: true));
                    bodyTimes.Add(ms);
                    Pump(8);
                }
                bodyTimes.Sort();
                long bpBody50 = bodyTimes[bodyTimes.Count / 2];
                long bpBody90 = bodyTimes[(int)(bodyTimes.Count * 0.9)];

                System.IO.File.AppendAllText(Log,
                    $"{System.DateTime.Now:HH:mm:ss} items={itemCount} thinking: rebuild p50={rp50}ms p90={rp90}ms " +
                    $"rebind p50={bp50}ms p90={bp90}ms pieces={stablePieces} " +
                    $"body20: p50={bpBody50}ms p90={bpBody90}ms\n");
            }
            finally
            {
                host.Hide();
            }
        }
    }
}
