using System.Drawing;
using Xunit;
using WF = System.Windows.Forms;

namespace ChatFlow.Tests
{
    /// <summary>深色主题下 markdown 散文块的字色/底色：RichTextBox 把颜色烘进 RTF，
    /// 主题切换必须重排，行内代码的浅灰底也要换成主题底色（反馈：「字体带浅色背景」）。</summary>
    [Collection("ThemeState")]
    public class ChatMarkdownThemeTests
    {
        [StaFact]
        public void DarkTheme_RepaintsProseAndCodeChip()
        {
            using var flow = new ChatFlowControl();
            using var row = new ChatMessageRow(flow);
            var font = new Font("Consolas", 9.75F);
            using var host = new WF.Form();
            host.Controls.Add(row);
            host.Show();
            try
            {
                var turn = new ChatTurn
                {
                    User = new ChatMessage("user", "问"),
                    Assistant = new ChatMessage("assistant", "行内 `code` 与 **粗体**"),
                };
                row.Width = 600;
                row.Height = 300;
                row.Bind(new ChatFlowItem(turn, ChatFlowItemKind.Assistant), font, 600);
                var prose = (CDS.Markdown.MarkdownTextBox)row.MarkdownBox;
                Assert.Contains(@"\red240\green240\blue240", prose.Rtf);   // 浅色：库自带的代码底色原样保留

                ChatTheme.Set(TestPalette.Dark);
                row.InvalidateBindCache();   // 与 OnAppThemeChanged 同一路径
                row.Bind(new ChatFlowItem(turn, ChatFlowItemKind.Assistant), font, 600);

                Assert.DoesNotContain(@"\red240\green240\blue240", prose.Rtf);   // 浅灰代码底已换掉
                Assert.Contains(@"\red45\green45\blue45", prose.Rtf);            // 换成调色板的控件底色
                Assert.Contains(@"\red32\green32\blue32", prose.Rtf);            // 正文底色也按深色重排
            }
            finally
            {
                ChatTheme.Set(null);
                font.Dispose();
                host.Hide();
            }
        }
    }
}
