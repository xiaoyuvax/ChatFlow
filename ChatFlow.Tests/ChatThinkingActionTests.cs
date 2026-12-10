using System.Drawing;
using System.Reflection;
using Xunit;
using ChatFlow;
using WF = System.Windows.Forms;

namespace ChatFlow.Tests
{
    /// <summary>
    /// 「工作中…」指示行右侧的「让他收尾」按钮与胶囊右键菜单：点按钮不能被当成点限流标签
    /// （否则会顺手弹出「跳过限流 5/10/30 分钟」），图标也要按请求尺寸出图。
    /// </summary>
    public class ChatThinkingActionTests
    {
        [StaFact]
        public void ActionButton_Click_RaisesActionOnly_NotThrottleMenu()
        {
            using var row = new ChatThinkingRow { Width = 600, Height = 60 };
            using var host = new Form();
            host.Controls.Add(row);
            host.Show();
            try
            {
                row.ActionVisible = true;
                row.Throttled = true;
                Paint(row);

                var action = Field<Rectangle>(row, "actionHit");
                var pill = Field<Rectangle>(row, "pillHit");
                Assert.False(action.IsEmpty, "超阈值时必须算出卖收尾按钮的点击区");
                Assert.False(pill.IsEmpty);

                int actionHits = 0, throttleHits = 0, menuHits = 0;
                row.ActionClicked += (_, _) => actionHits++;
                row.Clicked += (_, _) => throttleHits++;
                row.MenuRequested += (_, _) => menuHits++;

                Click(row, action.X + action.Width / 2, action.Y + action.Height / 2);
                Assert.Equal(1, actionHits);
                Assert.Equal(0, throttleHits);
                Assert.Equal(0, menuHits);

                Click(row, pill.X + pill.Width / 2, pill.Y + pill.Height / 2);
                Assert.Equal(1, throttleHits);
            }
            finally
            {
                host.Hide();
            }
        }

        [Fact]
        public void Icons_RenderAtRequestedSize()
        {
            using var done = ChatThinkingIcons.Render(true, 16);
            using var hurry = ChatThinkingIcons.Render(false, 16);
            Assert.Equal(16, done.Width);
            Assert.Equal(16, done.Height);
            Assert.Equal(16, hurry.Width);

            using var bmp = new Bitmap(done);
            Assert.True(bmp.GetPixel(8, 8).A > 0, "图标中心应是机器人头部，不能全透明");
        }

        private static void Paint(ChatThinkingRow row)
        {
            using var bmp = new Bitmap(Math.Max(1, row.Width), Math.Max(1, row.Height));
            using var g = Graphics.FromImage(bmp);
            Method(row, "OnPaint").Invoke(row,
                [new WF.PaintEventArgs(g, new Rectangle(0, 0, row.Width, row.Height))]);
        }

        private static void Click(ChatThinkingRow row, int x, int y)
            => Method(row, "OnMouseDown").Invoke(row,
                [new WF.MouseEventArgs(WF.MouseButtons.Left, 1, x, y, 0)]);

        private static MethodInfo Method(ChatThinkingRow row, string name)
            => row.GetType().GetMethod(name, BindingFlags.NonPublic | BindingFlags.Instance)
               ?? throw new InvalidOperationException($"方法 {name} 不存在");

        private static T Field<T>(ChatThinkingRow row, string name) where T : struct
            => (T)(row.GetType().GetField(name, BindingFlags.NonPublic | BindingFlags.Instance)?.GetValue(row)
                   ?? throw new InvalidOperationException($"字段 {name} 不存在"));
    }
}
