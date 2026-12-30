using System.Collections;
using System.Reflection;
using ChatFlow;
using Xunit;

namespace ChatFlow.Tests
{
    /// <summary>宿主说明块（技能展开 / TCF 启用提示）不再混在用户气泡里：正文只画用户自己写的那段。</summary>
    public class ChatHostPrefixTests
    {
        [Fact]
        public void UserItem_draws_only_user_body_when_host_prefix_set()
        {
            var turn = new ChatTurn
            {
                User = new ChatMessage("user", "[目标编辑面] 说明\n\n检查不必要的项目"),
                HostPrefix = "[目标编辑面] 说明"
            };
            var item = new ChatFlowItem(turn, ChatFlowItemKind.User);
            Assert.Equal("检查不必要的项目", item.Text);
            // 发给模型/落盘的仍是整条
            Assert.Equal("[目标编辑面] 说明\n\n检查不必要的项目", turn.UserText);
        }

        [Fact]
        public void UserItem_keeps_full_text_without_host_prefix()
        {
            var turn = new ChatTurn { User = new ChatMessage("user", "普通问题") };
            var item = new ChatFlowItem(turn, ChatFlowItemKind.User);
            Assert.Equal("普通问题", item.Text);
        }

        /// <summary>轮内宿主消息（上下文压缩）排在答复之后：摘要落在被压缩的内容下方，不夹在问题与答案之间。</summary>
        [StaFact]
        public void TurnNotes_render_after_the_answer()
        {
            var turn = new ChatTurn
            {
                User = new ChatMessage("user", "问"),
                Assistant = new ChatMessage("assistant", "答"),
                Notes = [new ChatNote { Kind = "compact", Text = "1,000 → 200 tokens\n\n摘要正文" }]
            };
            var book = new ChatTurnBook();
            book.AddTurn(turn);
            using var flow = new ChatFlowControl();

            flow.Bind(book);

            var items = ((IList)typeof(ChatFlowControl)
                .GetField("items", BindingFlags.Instance | BindingFlags.NonPublic)!
                .GetValue(flow)!).Cast<ChatFlowItem>().ToList();
            int answer = items.FindIndex(i => ReferenceEquals(i.Turn, turn) && i.Kind == ChatFlowItemKind.Assistant);
            int note = items.FindIndex(i => i.Notice && !ReferenceEquals(i.Turn, turn));
            Assert.True(answer >= 0, "没找到答复条目");
            Assert.True(note > answer, "压缩宿主消息没有排在答复之后");
            Assert.Equal("上下文压缩 · 1,000 → 200 tokens", items[note].ThinkingHeaderText);
            Assert.Contains("摘要正文", items[note].ThinkingText);
            Assert.Equal(string.Empty, items[note].Text);   // 正文区留空，摘要只在折叠区里
        }

        /// <summary>后台回调按「插入时已开始的模型请求数」插到那一步的分段之后，不堆在整轮答复末尾。</summary>
        [StaFact]
        public void TurnNotes_render_after_their_own_step()
        {
            var turn = new ChatTurn
            {
                User = new ChatMessage("user", "问"),
                Assistant = new ChatMessage("assistant", "答")
            };
            turn.Phases.Add((1, 1, "第 1 步思考", ""));
            turn.Phases.Add((2, 1, "第 2 步思考", ""));
            turn.Phases.Add((3, 1, "第 3 步思考", "答"));
            // 回调在第 2 步的请求已经发出、第 3 步还没开始时插入：应紧跟在第 2 步那一段之后
            turn.Notes = [new ChatNote { Kind = "background", Text = "【后台回调】build 已结束", Step = 2 }];
            var book = new ChatTurnBook();
            book.AddTurn(turn);
            using var flow = new ChatFlowControl();

            flow.Bind(book);

            var items = ((IList)typeof(ChatFlowControl)
                .GetField("items", BindingFlags.Instance | BindingFlags.NonPublic)!
                .GetValue(flow)!).Cast<ChatFlowItem>().ToList();
            int second = items.FindIndex(i => ReferenceEquals(i.Turn, turn) && i.Phase == 1);
            int third = items.FindIndex(i => ReferenceEquals(i.Turn, turn) && i.Phase == 2);
            int note = items.FindIndex(i => i.Notice && !ReferenceEquals(i.Turn, turn));
            Assert.True(second >= 0 && third >= 0 && note >= 0, "缺条目");
            Assert.True(note > second, "回调没有落在第 2 步分段之后");
            Assert.True(note < third, "回调被堆到了整轮末尾（应在第 3 步分段之前）");
        }

        /// <summary>自动压缩摘要带步锚点：插在压缩那一步的分段之后、下一步思考链的折叠头之前；无步号（手动 /compact）仍排整轮末尾。</summary>
        [StaFact]
        public void Compaction_note_anchors_to_its_step_and_step_less_stays_after_the_answer()
        {
            var turn = new ChatTurn
            {
                User = new ChatMessage("user", "问"),
                Assistant = new ChatMessage("assistant", "答")
            };
            turn.Phases.Add((1, 1, "第 1 步思考", "答"));
            turn.Phases.Add((2, 1, "第 2 步思考", ""));
            turn.Notes =
            [
                new ChatNote { Kind = "compact", Text = "1,000 → 200 tokens", Step = 1 },
                new ChatNote { Kind = "compact", Text = "手动压缩" }
            ];
            var book = new ChatTurnBook();
            book.AddTurn(turn);
            using var flow = new ChatFlowControl();

            flow.Bind(book);

            var items = ((IList)typeof(ChatFlowControl)
                .GetField("items", BindingFlags.Instance | BindingFlags.NonPublic)!
                .GetValue(flow)!).Cast<ChatFlowItem>().ToList();
            int first = items.FindIndex(i => ReferenceEquals(i.Turn, turn) && i.Phase == 0);
            int second = items.FindIndex(i => ReferenceEquals(i.Turn, turn) && i.Phase == 1);
            int stepped = items.FindIndex(i => i.Notice && i.ThinkingText == "1,000 → 200 tokens");
            int manual = items.FindIndex(i => i.Notice && i.ThinkingText == "手动压缩");
            Assert.True(first >= 0 && second >= 0 && stepped >= 0 && manual >= 0, "缺条目");
            Assert.True(stepped > first && stepped < second, "带步号的压缩摘要应插在第 1 步分段之后、第 2 步思考之前");
            Assert.True(manual > second, "无步号的压缩摘要应排在整轮答复之后");
        }

        /// <summary>图片行按各自步锚点落到对应分段之后；无步号 / 旧记录排在整轮末尾。</summary>
        [StaFact]
        public void ImageRow_anchors_to_its_step_and_splits_thinking()
        {
            var turn = new ChatTurn
            {
                User = new ChatMessage("user", "问"),
                Assistant = new ChatMessage("assistant", "答")
            };
            turn.Phases.Add((1, 0, "第 1 步思考", ""));
            turn.Phases.Add((2, 0, "第 2 步思考", "答"));
            turn.ImageRows =
            [
                new ChatImageRow { Paths = ["a.png"], Step = 1 },
                new ChatImageRow { Paths = ["b.png"] }
            ];
            var book = new ChatTurnBook();
            book.AddTurn(turn);
            using var flow = new ChatFlowControl();

            flow.Bind(book);

            var items = ((IList)typeof(ChatFlowControl)
                .GetField("items", BindingFlags.Instance | BindingFlags.NonPublic)!
                .GetValue(flow)!).Cast<ChatFlowItem>().ToList();
            int first = items.FindIndex(i => ReferenceEquals(i.Turn, turn) && i.Phase == 0);
            int second = items.FindIndex(i => ReferenceEquals(i.Turn, turn) && i.Phase == 1);
            int anchored = items.FindIndex(i => i.Kind == ChatFlowItemKind.Picture && i.ImageRow?.Paths?.Contains("a.png") == true);
            int loose = items.FindIndex(i => i.Kind == ChatFlowItemKind.Picture && i.ImageRow?.Paths?.Contains("b.png") == true);
            Assert.True(first >= 0 && second >= 0 && anchored >= 0 && loose >= 0, "缺条目");
            Assert.True(anchored > first && anchored < second, "带步号的图片行应插在第 1 步分段之后、第 2 步思考之前");
            Assert.True(loose > second, "无步号的图片行应排在整轮答复之后");
        }

        /// <summary>按轮显示（StepSpan=0）的分段也带锚点 Step：宿主消息按步落到对应段后，且折叠头不标「第 N 步」。</summary>
        [StaFact]
        public void RoundPhasesWithStepAnchor_place_note_after_its_step_without_step_label()
        {
            var turn = new ChatTurn
            {
                User = new ChatMessage("user", "问"),
                Assistant = new ChatMessage("assistant", "答")
            };
            // 按轮切三段，各带锚点步号但 StepSpan=0
            turn.Phases.Add((1, 0, "思考一", "段一"));
            turn.Phases.Add((2, 0, "思考二", "段二"));
            turn.Phases.Add((3, 0, "思考三", "段三"));
            // 回调在第 2 步之后插入
            turn.Notes = [new ChatNote { Kind = "background", Text = "【后台回调】build 已结束", Step = 2 }];
            var book = new ChatTurnBook();
            book.AddTurn(turn);
            using var flow = new ChatFlowControl();

            flow.Bind(book);

            var items = ((IList)typeof(ChatFlowControl)
                .GetField("items", BindingFlags.Instance | BindingFlags.NonPublic)!
                .GetValue(flow)!).Cast<ChatFlowItem>().ToList();
            int second = items.FindIndex(i => ReferenceEquals(i.Turn, turn) && i.Kind == ChatFlowItemKind.Assistant && i.Phase == 1);
            int third = items.FindIndex(i => ReferenceEquals(i.Turn, turn) && i.Kind == ChatFlowItemKind.Assistant && i.Phase == 2);
            int note = items.FindIndex(i => i.Notice && !ReferenceEquals(i.Turn, turn));
            Assert.True(second >= 0 && third >= 0 && note >= 0, "缺条目");
            Assert.True(note > second && note < third, "按轮分段下回调应落在第 2 段之后、第 3 段之前");

            // 按轮观感不变：折叠头不出现「第 N 步」
            var header = items[second].ThinkingHeaderText;
            Assert.DoesNotContain("第 2 步", header);
        }
    }
}
