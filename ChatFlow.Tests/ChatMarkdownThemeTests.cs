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
        public void RenderRtfAsync_matches_sync_set_markdown_output()
        {
            const string md = "# 标题\n\n**粗体** 与 `code` 行内\n\n```cs\nvar x = 1;\n```\n\n- 一\n- 二";
            using var box = new CDS.Markdown.MarkdownTextBox { Font = new Font("Microsoft YaHei UI", 9F) };
            box.SetMarkdown(md);
            string sync = ChatMarkdown.RecolorRtf(box.Rtf, Color.FromArgb(31, 31, 31));

            // 不用 await：StaFact 的 STA 线程上 await 续体依赖同步上下文泵，测试里会卡住；
            // 后台线程不碰 UI 线程，Wait 是安全的。
            var task = ChatMarkdown.RenderRtfAsync(md, box.Font, box.ForeColor, box.BackColor, Color.FromArgb(31, 31, 31));
            Assert.True(task.Wait(TimeSpan.FromSeconds(10)), "后台渲染超时");
            string bg = task.Result;

            Assert.Equal(sync, bg);
            Assert.Contains("标题", box.Text);
        }

        [Fact]
        public void RecolorRtf_is_noop_on_light_page_or_without_code_chip()
        {
            const string rtf = @"{\rtf1\red240\green240\blue240 x}";
            Assert.Same(rtf, ChatMarkdown.RecolorRtf(rtf, Color.White));
            const string plain = @"{\rtf1\red1\green2\blue3 x}";
            Assert.Same(plain, ChatMarkdown.RecolorRtf(plain, Color.FromArgb(31, 31, 31)));
        }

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
