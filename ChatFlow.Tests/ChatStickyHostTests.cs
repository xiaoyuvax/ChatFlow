using System.Drawing;
using Xunit;

namespace ChatFlow.Tests
{
    /// <summary>首行宿主消息的顶部冻结：滚离顶部后钉住单行，点它回顶部展开，右侧按钮取消本次冻结。</summary>
    [Collection("ThemeState")]
    public class ChatStickyHostTests
    {
        [StaFact]
        public void FirstHostNotice_SticksWhileScrolled_ExpandsAndCanBeDismissed()
        {
            using var flow = new ChatFlowControl();
            var book = new ChatTurnBook();
            book.AddTurn(new ChatTurn
            {
                User = new ChatMessage("user", "[宿主提示] 会话首行是宿主消息"),
                Notice = true,
                NoticeKind = "host"
            });
            string body = string.Join("\n\n",
                Enumerable.Range(0, 120).Select(i => $"第 {i} 段正文，用于把聊天内容撑到需要滚动的高度。"));
            book.AddTurn(new ChatTurn
            {
                User = new ChatMessage("user", "写一段长内容"),
                Assistant = new ChatMessage("assistant", body)
            });

            var host = new Form { Size = new Size(900, 500) };
            host.Controls.Add(flow);
            flow.Dock = DockStyle.Fill;
            host.Show();
            try
            {
                flow.Bind(book);
                flow.ScrollToEnd();

                Assert.True(flow.StickyHostShown, "首行宿主消息滚出视口后必须冻结在顶部");
                Assert.StartsWith("▶", flow.StickyHostText);

                flow.ActivateStickyHost();
                Assert.False(flow.StickyHostShown, "点替身条后应回会话顶部，原折叠头可见，替身让位");
                flow.ScrollToEnd();
                Assert.True(flow.StickyHostShown);
                Assert.StartsWith("▼", flow.StickyHostText);

                flow.DismissStickyHost();
                Assert.False(flow.StickyHostShown, "右侧取消按钮应摘掉本次冻结");
                flow.ScrollToEnd();
                Assert.False(flow.StickyHostShown, "取消后继续滚动不得重新冻结");

                flow.ScrollToTop();
                flow.ScrollToEnd();
                Assert.True(flow.StickyHostShown, "滚回顶部后冻结复位，再次下滚应重新冻结");
            }
            finally
            {
                host.Hide();
                host.Dispose();
            }
        }
    }
}
