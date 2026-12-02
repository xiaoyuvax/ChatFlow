using ChatFlow;
using Xunit;

namespace ChatFlow.Tests
{
    /// <summary>
    /// 宿主说明块（技能展开 / TCF 启用提示）不得落进用户气泡：切分在 ChatTurn 自己身上兜底，
    /// 不依赖三条装配路径（ChatStore / SessionView / RemoteSessionView）逐个赋值。
    /// </summary>
    public class ChatHostPrefixFallbackTests
    {
        private const string Directive =
            "[目标编辑面] 用户正看着左栏「logo.svg」面板，本会话的唯一编辑目标是这个文件：\r\n" +
            "路径：D:\\PUB\\OpenLoop\\src\\openloop\\.openloop\\tmp\\tcf-test\\logo.svg\r\n" +
            "sessionId=loop-af2edf92；行号 1-based 闭区间；面板缓冲 25 行 / 1089 字符。\r\n" +
            "动作（Puppet 工具 target=self、instance=MainForm、action=invoke；第一个参数都传 sessionId）：\r\n" +
            "- TargetAppend（sessionId, text）：在目标面板末尾按原样追加 text；只改内存\r\n" +
            "改动只进内存并实时显示；写盘只由用户点保存按钮触发。";

        private const string Body = "on the target，所有的指令应该就是针对当前打开的 target的";

        [Fact]
        public void UnsetHostPrefix_IsDerivedFromLeadingMarker()
        {
            var turn = new ChatTurn { User = new ChatMessage("user", Directive + "\n\n" + Body) };

            Assert.Equal(Directive, turn.HostPrefix);
            Assert.Equal(Body, turn.UserBody);
        }

        [Fact]
        public void ExplicitHostPrefix_IsKept()
        {
            var turn = new ChatTurn
            {
                User = new ChatMessage("user", Directive + "\n\n" + Body),
                HostPrefix = Directive
            };

            Assert.Equal(Directive, turn.HostPrefix);
            Assert.Equal(Body, turn.UserBody);
        }

        [Fact]
        public void SkillExpansion_IsAlsoSplit()
        {
            string skill = "使用技能「ponytail」：最小改动";
            var turn = new ChatTurn { User = new ChatMessage("user", skill + "\n\n把这段重构一下") };

            Assert.Equal(skill, turn.HostPrefix);
            Assert.Equal("把这段重构一下", turn.UserBody);
        }

        [Fact]
        public void PlainMessage_HasNoHostPrefix()
        {
            var turn = new ChatTurn { User = new ChatMessage("user", "普通问题\n\n第二段") };

            Assert.Equal(string.Empty, turn.HostPrefix);
            Assert.Equal("普通问题\n\n第二段", turn.UserBody);
        }

        [Fact]
        public void HostOnlyMessage_IsNotSplit()
        {
            // 只剩宿主说明、没有用户正文：不切，免得留下一个空的用户气泡
            var turn = new ChatTurn { User = new ChatMessage("user", Directive) };

            Assert.Equal(string.Empty, turn.HostPrefix);
            Assert.Equal(Directive, turn.UserBody);
        }

        [Fact]
        public void BodylessDirective_WithBlankLineAtEnd_IsNotSplit()
        {
            var turn = new ChatTurn { User = new ChatMessage("user", Directive + "\n\n") };

            Assert.Equal(string.Empty, turn.HostPrefix);
        }
    }
}
