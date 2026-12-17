using Xunit;
using ChatFlow;
using WF = System.Windows.Forms;

namespace ChatFlow.Tests
{
    [Collection("ThemeState")]
    public class ChatMarkdownTests
    {
        [Theory]
        [InlineData("# 标题")]
        [InlineData("**粗体**")]
        [InlineData("```\ncode\n```")]
        [InlineData("- 第一项\n- 第二项")]
        [InlineData("> 引用")]
        [InlineData("| a | b |\n|---|---|\n| 1 | 2 |")]
        [InlineData("见 [文档](https://example.com)")]
        public void IsMarkdown_DetectsCommonSyntax(string text)
            => Assert.True(ChatMarkdown.IsMarkdown(text));

        /// <summary>markdown 散文块由 CDS.Markdown 的 MarkdownTextBox（RichTextBox）渲染，与 FCTB 的隐藏标记无关：
        /// 这条路径必须自己把源码标记去掉，否则聊天里会看到 ## / **。</summary>
        [StaFact]
        public void MarkdownProse_RendersWithoutSourceMarkers()
        {
            using var box = new CDS.Markdown.MarkdownTextBox();
            box.SetMarkdown("""
                ## 1. 迭代不依赖提交

                **粗体** 与 `code` 与 ~~删除~~ 与 [文档](https://example.com)

                > 引用

                - 第一项

                | a | b |
                |---|---|
                | 1 | 2 |
                """);
            string text = box.Text;
            foreach (string marker in new[] { "##", "**", "`", "~~", "](", ">", "---", "|" })
                Assert.DoesNotContain(marker, text);
            Assert.Contains("引用", text);
            Assert.Contains("文档", text);
        }

        [Theory]
        [InlineData("你好，世界。")]
        [InlineData("价格是 3 * 4 = 12")]
        [InlineData("C:\\temp\\a.txt")]
        [InlineData("1. 先做这个")]
        public void IsMarkdown_LeavesPlainTextAlone(string text)
            => Assert.False(ChatMarkdown.IsMarkdown(text));

        [StaFact]
        public void Bind_SwapsFctbForMarkdownBox_OnlyWhenCompletedMarkdown()
        {
            using var flow = new ChatFlowControl();
            using var row = new ChatMessageRow(flow);
            var font = new System.Drawing.Font("Consolas", 9.75F);
            using var host = new WF.Form();
            host.Controls.Add(row);
            host.Show();
            try
            {
                var markdownTurn = new ChatTurn
                {
                    User = new ChatMessage("user", "问题"),
                    Assistant = new ChatMessage("assistant", "## 标题\n\n- 第一项\n- 第二项"),
                };
                int measured = row.Bind(new ChatFlowItem(markdownTurn, ChatFlowItemKind.Assistant), font, 600);

                Assert.True(row.IsMarkdownRendered);
                Assert.False(row.BodyBox.Visible);
                Assert.True(row.MarkdownBox.Visible);
                Assert.True(measured > 0);

                var plainTurn = new ChatTurn
                {
                    User = new ChatMessage("user", "问题"),
                    Assistant = new ChatMessage("assistant", "普通纯文本回复"),
                };
                row.Bind(new ChatFlowItem(plainTurn, ChatFlowItemKind.Assistant), font, 600);

                Assert.False(row.IsMarkdownRendered);
                Assert.True(row.BodyBox.Visible);
                Assert.False(row.MarkdownBox.Visible);
            }
            finally
            {
                font.Dispose();
                host.Hide();
            }
        }

        [StaFact]
        public void Bind_MarkdownRow_IndentsBodyAndUsesBorderWrap()
        {
            using var flow = new ChatFlowControl();
            using var row = new ChatMessageRow(flow);
            var font = new System.Drawing.Font("Consolas", 9.75F);
            using var host = new WF.Form();
            host.Controls.Add(row);
            host.Show();
            try
            {
                var turn = new ChatTurn
                {
                    User = new ChatMessage("user", "问"),
                    Assistant = new ChatMessage("assistant", "## 标题\n\n- 一\n- 二"),
                };
                row.Width = 600;   // 与 Bind 传入的可用宽度一致（真实调用里由控件 SetBounds 保证）
                row.Height = 400;
                row.Bind(new ChatFlowItem(turn, ChatFlowItemKind.Assistant), font, 600);

                Assert.True(row.IsMarkdownRendered);
                int expectedLeft = (int)Math.Round(ChatMessageRow.FoldGutterWidth * row.DeviceDpi / 96f);
                int expectedTop = (int)Math.Round(26 * row.DeviceDpi / 96f);
                Assert.Equal(expectedLeft, row.MarkdownBox.Left);
                Assert.Equal(expectedTop, row.MarkdownBox.Top);
                Assert.True(row.MarkdownBox.Width > 0);
                Assert.True(row.MarkdownBox.Left + row.MarkdownBox.Width <= row.Width);

                Assert.NotNull(row.MarkdownWrap);
                Assert.True(row.MarkdownWrap.Visible);
                Assert.Equal(expectedLeft, row.MarkdownWrap.Width);
                Assert.Equal(flow.BackColor, row.MarkdownWrap.BackColor);
            }
            finally
            {
                font.Dispose();
                host.Hide();
            }
        }

    [StaFact]
    public void Bind_MarkdownRow_UsesMonospaceFctbForCodeSegments()
    {
        using var flow = new ChatFlowControl();
        using var row = new ChatMessageRow(flow);
        var font = new System.Drawing.Font("Consolas", 9.75F);
        using var host = new WF.Form();
        host.Controls.Add(row);
        host.Show();
        try
        {
            var turn = new ChatTurn
            {
                User = new ChatMessage("user", "问"),
                Assistant = new ChatMessage("assistant", "说明如下\n\n```csharp\nint x = 1;\n```\n```json\n{\"a\":1}\n```\n完"),
            };
            row.Bind(new ChatFlowItem(turn, ChatFlowItemKind.Assistant), font, 600);

            Assert.True(row.IsMarkdownRendered);
            var boxes = row.CodeBoxes;
            Assert.Equal(2, boxes.Count);
            Assert.Equal(FastColoredTextBoxNS.Text.Language.CSharp, boxes[0].Language);
            Assert.Equal(FastColoredTextBoxNS.Text.Language.JSON, boxes[1].Language);
            Assert.Equal("Consolas", boxes[0].Font.FontFamily.Name);
            Assert.True(boxes[0].Visible);
            // 纵向堆叠且不重叠
            Assert.True(boxes[0].Top + boxes[0].Height <= boxes[1].Top + 1);
        }
        finally
        {
            font.Dispose();
            host.Hide();
        }
    }

    [StaFact]
    public void Bind_MarkdownRow_KeepsCodeBlockInPlace()
    {
        using var flow = new ChatFlowControl();
        using var row = new ChatMessageRow(flow);
        var font = new System.Drawing.Font("Consolas", 9.75F);
        using var host = new WF.Form();
        host.Controls.Add(row);
        host.Show();
        try
        {
            var turn = new ChatTurn
            {
                User = new ChatMessage("user", "问"),
                Assistant = new ChatMessage("assistant", "前文\n\n```csharp\nint x = 1;\n```\n\n后文"),
            };
            row.Bind(new ChatFlowItem(turn, ChatFlowItemKind.Assistant), font, 600);

            var code = Assert.Single(row.CodeBoxes);
            var prose = row.Controls.OfType<MarkdownRowTextBox>().OrderBy(c => c.Top).ToList();
            Assert.Equal(2, prose.Count);
            // 代码块留在原文位置：前文 → 代码 → 后文
            Assert.True(prose[0].Top + prose[0].Height <= code.Top + 1);
            Assert.True(code.Top + code.Height <= prose[1].Top + 1);
        }
        finally
        {
            font.Dispose();
            host.Hide();
        }
    }

    [Theory]
    [InlineData("```csharp\nint x;\n```", 1, "csharp")]
    [InlineData("说明\n```py\nx=1\n```\n尾", 1, "py")]
    [InlineData("~~~\nplain\n~~~", 1, "")]
    [InlineData("没有代码块", 0, null)]
    public void SplitSegments_SplitsFences(string text, int expectedCodeCount, string lang)
    {
        var segments = ChatMarkdown.SplitSegments(text);
        var codes = segments.Where(s => s.IsCode).ToList();
        Assert.Equal(expectedCodeCount, codes.Count);
        if (lang != null) Assert.Equal(lang, codes[0].Lang);
    }

    [StaFact]
    public void Bind_KeepsFctbWhileStreaming()
    {
        using var flow = new ChatFlowControl();
        using var row = new ChatMessageRow(flow);
        var font = new System.Drawing.Font("Consolas", 9.75F);
        using var host = new WF.Form();
        host.Controls.Add(row);
        host.Show();
        try
        {
            var turn = new ChatTurn
            {
                User = new ChatMessage("user", "问题"),
                Assistant = new ChatMessage("assistant", "**流式中的粗体**"),
                Streaming = true,
            };
            row.Bind(new ChatFlowItem(turn, ChatFlowItemKind.Assistant), font, 600);

            Assert.False(row.IsMarkdownRendered);
            Assert.True(row.BodyBox.Visible);
        }
        finally
        {
            font.Dispose();
            host.Hide();
        }
    }

    /// <summary>用户自己输入的内容永远不做 markdown 渲染：md 格式字符原样保留（不隐藏、不重塑成排版），
    /// 但围栏里的源码仍由 FCTB 按语言着色。</summary>
    [StaFact]
    public void Bind_UserMessage_KeepsRawMarkdownSyntax()
    {
        using var flow = new ChatFlowControl();
        using var row = new ChatMessageRow(flow);
        var font = new System.Drawing.Font("Consolas", 9.75F);
        using var host = new WF.Form();
        host.Controls.Add(row);
        host.Show();
        try
        {
            string raw = "## 标题\n\n**粗体** 与 `code`\n\n```csharp\nint x = 1;\n```";
            var turn = new ChatTurn
            {
                User = new ChatMessage("user", raw),
                Assistant = new ChatMessage("assistant", "答"),
            };
            row.Bind(new ChatFlowItem(turn, ChatFlowItemKind.User), font, 600);

            Assert.False(row.IsMarkdownRendered);
            Assert.True(row.BodyBox.Visible);
            Assert.Equal(raw, row.BodyBox.Text);
            Assert.Empty(row.CodeBoxes);
        }
        finally
        {
            font.Dispose();
            host.Hide();
        }
    }
}
}
