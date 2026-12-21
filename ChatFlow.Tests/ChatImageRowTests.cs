using System.Drawing;
using System.Windows.Forms;
using Xunit;

namespace ChatFlow.Tests
{
    /// <summary>正文图片行：行列布局（模型指定 / 自动）与池化复用后的行绑定。</summary>
    [Collection("ThemeState")]
    public class ChatImageRowTests
    {
        private static ChatImageRow Row(int count, int rows = 0, int cols = 0, string caption = "")
        {
            var row = new ChatImageRow { Rows = rows, Cols = cols, Caption = caption };
            for (int i = 0; i < count; i++) row.Paths.Add("missing-" + i + ".png");
            return row;
        }

        [Fact]
        public void GridOf_AutoLayout_FitsWidth()
        {
            Assert.Equal((1, 4), ChatImageRowControl.GridOf(Row(4), 600, 1f));
            Assert.Equal((3, 4), ChatImageRowControl.GridOf(Row(12), 600, 1f));
            Assert.Equal((2, 2), ChatImageRowControl.GridOf(Row(4), 400, 1f));
            Assert.Equal((5, 1), ChatImageRowControl.GridOf(Row(5), 120, 1f));
        }

        [Fact]
        public void GridOf_ModelLayout_IsHonoredAndCompleted()
        {
            Assert.Equal((3, 3), ChatImageRowControl.GridOf(Row(7, cols: 3), 600, 1f));
            Assert.Equal((2, 3), ChatImageRowControl.GridOf(Row(5, rows: 2), 600, 1f));
            Assert.Equal((3, 4), ChatImageRowControl.GridOf(Row(9, rows: 2, cols: 4), 600, 1f));
        }

        [Fact]
        public void MeasureHeight_GrowsWithRowsAndCaption()
        {
            int one = ChatImageRowControl.MeasureHeight(Row(4), 600, 96);
            int three = ChatImageRowControl.MeasureHeight(Row(12), 600, 96);
            int caption = ChatImageRowControl.MeasureHeight(Row(4, caption: "说明"), 600, 96);
            Assert.True(one > 0);
            Assert.True(three > one);
            Assert.True(caption > one);
            Assert.Equal(0, ChatImageRowControl.MeasureHeight(Row(0), 600, 96));
        }

        [StaFact]
        public void Bind_SameRowAndWidth_ReusesThumbs_AndRebindsOnWidthChange()
        {
            string dir = Path.Combine(Path.GetTempPath(), "chatflow-img-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(dir);
            try
            {
                string file = Path.Combine(dir, "a.png");
                using (var bmp = new Bitmap(32, 32)) bmp.Save(file);
                var row = new ChatImageRow { Paths = { file } };

                using var control = new ChatImageRowControl();
                int h1 = control.Bind(row, 600);
                Assert.Equal(1, control.ThumbLoads);
                Assert.Equal(h1, control.Bind(row, 600));
                Assert.Equal(1, control.ThumbLoads);

                Assert.NotEqual(h1, control.Bind(row, 200));
                Assert.Equal(2, control.ThumbLoads);
            }
            finally
            {
                Directory.Delete(dir, recursive: true);
            }
        }

        [StaFact]
        public void Bind_UpdatesRowForPooledReuse()
        {
            using var control = new ChatImageRowControl();
            var first = Row(2);
            var second = Row(6, cols: 3);
            int h1 = control.Bind(first, 600);
            Assert.Same(first, control.Row);
            Assert.Equal(h1, ChatImageRowControl.MeasureHeight(first, 600, control.DeviceDpi));
            int h2 = control.Bind(second, 600);
            Assert.Same(second, control.Row);
            Assert.Equal(h2, ChatImageRowControl.MeasureHeight(second, 600, control.DeviceDpi));
        }
    }
}
