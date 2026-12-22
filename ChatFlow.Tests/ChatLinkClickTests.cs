using System.Reflection;
using FastColoredTextBoxNS;
using Xunit;
using ChatFlow;
using WF = System.Windows.Forms;

namespace ChatFlow.Tests
{
    /// <summary>
    /// 聊天区可点击链接（URL / 图像文件路径）STA 单测：
    /// 命中测试映射（PointToPosition → MarkdownLinks）与行→容器事件转发。
    /// 合成点击：把链接字符偏移经 PositionToPoint 转成坐标，反射调用 RowTextBox.OnMouseDown（protected）。
    /// </summary>
    [Collection("ThemeState")]
    public class ChatLinkClickTests
    {
        private const string BodyText = "看图 J:/MY GOD/铁蛋.png 与页面 https://example.com/doc 即可";

        [StaFact]
        public void Row_LeftClickOnSessionId_RaisesLinkClicked()
        {
            using var ownerFlow = new ChatFlowControl();
            using var row = new ChatMessageRow(ownerFlow);
            var host = new Form { Size = new Size(900, 400) };
            host.Controls.Add(row);
            host.Show();
            try
            {
                var turn = new ChatTurn
                {
                    User = new ChatMessage("user", "结果"),
                    Assistant = new ChatMessage("assistant", "已交给 I-1a2b3c4d 处理"),
                };
                row.Bind(new ChatFlowItem(turn, ChatFlowItemKind.Assistant), new Font("Consolas", 9.75F), 800);
                var box = GetField<RowTextBox>(row, "txt");

                (string kind, string target) fired = default;
                row.LinkClicked += (_, kind, target) => fired = (kind.ToString(), target);

                int at = box.Text.IndexOf("I-1a2b3c4d", StringComparison.Ordinal) + 3;
                Assert.True(at >= 3, $"正文里找不到会话 id：{box.Text}");
                ClickAt(box, box.PositionToPoint(at));

                Assert.Equal("Session", fired.kind);
                Assert.Equal("I-1a2b3c4d", fired.target);
            }
            finally
            {
                host.Hide();
                host.Dispose();
            }
        }

        [StaFact]
        public void Row_LeftClickOnImagePath_RaisesLinkClicked()
        {
            using var ownerFlow = new ChatFlowControl();
            using var row = new ChatMessageRow(ownerFlow);
            var host = new Form { Size = new Size(900, 400) };
            host.Controls.Add(row);
            host.Show();
            try
            {
                row.Bind(new ChatFlowItem(MakeTurn(), ChatFlowItemKind.Assistant), new Font("Consolas", 9.75F), 800);
                var box = GetField<RowTextBox>(row, "txt");

                (string kind, string target) fired = default;
                row.LinkClicked += (_, kind, target) => fired = (kind.ToString(), target);

                int at = BodyText.IndexOf("J:/MY GOD/铁蛋.png", StringComparison.Ordinal) + 3;
                ClickAt(box, box.PositionToPoint(at));

                Assert.Equal("ImageFile", fired.kind);
                Assert.Equal("J:/MY GOD/铁蛋.png", fired.target);
            }
            finally
            {
                host.Hide();
                host.Dispose();
            }
        }

        [StaFact]
        public void Row_LeftClickOnUrl_RaisesLinkClicked()
        {
            using var ownerFlow = new ChatFlowControl();
            using var row = new ChatMessageRow(ownerFlow);
            var host = new Form { Size = new Size(900, 400) };
            host.Controls.Add(row);
            host.Show();
            try
            {
                row.Bind(new ChatFlowItem(MakeTurn(), ChatFlowItemKind.Assistant), new Font("Consolas", 9.75F), 800);
                var box = GetField<RowTextBox>(row, "txt");

                (string kind, string target) fired = default;
                row.LinkClicked += (_, kind, target) => fired = (kind.ToString(), target);

                int at = BodyText.IndexOf("https://example.com/doc", StringComparison.Ordinal) + 5;
                ClickAt(box, box.PositionToPoint(at));

                Assert.Equal("Url", fired.kind);
                Assert.Equal("https://example.com/doc", fired.target);
            }
            finally
            {
                host.Hide();
                host.Dispose();
            }
        }

        [StaFact]
        public void Row_LeftClickOnPlainText_DoesNotRaise()
        {
            using var ownerFlow = new ChatFlowControl();
            using var row = new ChatMessageRow(ownerFlow);
            var host = new Form { Size = new Size(900, 400) };
            host.Controls.Add(row);
            host.Show();
            try
            {
                row.Bind(new ChatFlowItem(MakeTurn(), ChatFlowItemKind.Assistant), new Font("Consolas", 9.75F), 800);
                var box = GetField<RowTextBox>(row, "txt");

                int fired = 0;
                row.LinkClicked += (_, _, _) => fired++;

                ClickAt(box, box.PositionToPoint(0)); // "看图" 位于普通文本
                Assert.Equal(0, fired);
            }
            finally
            {
                host.Hide();
                host.Dispose();
            }
        }

        [StaFact]
        public void Flow_RealizedRowClick_ForwardsToControl()
        {
            // 容器级：行池实例化 → 事件接线 → LinkClicked 出控件
            using var flow = new ChatFlowControl();
            var book = new ChatTurnBook();
            book.AddTurn(MakeTurn());
            flow.Bind(book);
            var host = new Form { Size = new Size(900, 400) };
            host.Controls.Add(flow);
            host.Show();
            try
            {
                flow.CreateControl();      // 建句柄
                flow.ClientSize = new Size(880, 380);
                flow.ScrollToEnd();

                string target = null;
                flow.LinkClicked += (_, e) => target = e.Target;

                var realized = flow.GetType()
                    .GetField("realized", BindingFlags.NonPublic | BindingFlags.Instance)!
                    .GetValue(flow) as System.Collections.IDictionary;
                Assert.NotEmpty(realized.Keys);
                // 取真正含链接的那一行（用户行无链接，点它不触发）
                var row = realized.Values.Cast<ChatMessageRow>()
                    .FirstOrDefault(r => GetField<RowTextBox>(r, "txt").MarkdownLinks.Count > 0);
                Assert.NotNull(row);
                var box = GetField<RowTextBox>(row, "txt");

                int at = BodyText.IndexOf("J:/MY GOD/铁蛋.png", StringComparison.Ordinal) + 3;
                ClickAt(box, box.PositionToPoint(at));

                Assert.Equal("J:/MY GOD/铁蛋.png", target);
            }
            finally
            {
                host.Hide();
                host.Dispose();
            }
        }

        /// <summary>
        /// Markdown 渲染分支（MarkdownTextBox 关掉了 DetectUrls）：URL / 图片路径仍要可点，
        /// 命中测试按纯文本偏移（GetCharIndexFromPosition）与 MarkdownLinks 对齐。
        /// </summary>
        [StaFact]
        public void MarkdownBox_ClickOnFindingId_RaisesLinkClicked()
        {
            using var md = new MarkdownRowTextBox();
            var host = new Form { Size = new Size(900, 400) };
            host.Controls.Add(md);
            host.Show();
            try
            {
                md.SetMarkdown("已记录 F-1a2b3c4d，详情见下文：\n\n- 补充一行长度\n- 确保走 markdown 渲染分支");
                (string kind, string target) fired = default;
                md.LinkClicked += (kind, target) => fired = (kind.ToString(), target);

                int at = md.Text.IndexOf("F-1a2b3c4d", StringComparison.Ordinal);
                Assert.True(at >= 0, $"Markdown 渲染后的纯文本里找不到编号：{md.Text}");
                ClickAt(md, md.GetPositionFromCharIndex(at + 3));

                Assert.Equal("Finding", fired.kind);
                Assert.Equal("F-1a2b3c4d", fired.target);
            }
            finally
            {
                host.Hide();
                host.Dispose();
            }
        }

        [StaFact]
        public void Row_LeftClickOnFindingId_RaisesLinkClicked()
        {
            using var ownerFlow = new ChatFlowControl();
            using var row = new ChatMessageRow(ownerFlow);
            var host = new Form { Size = new Size(900, 400) };
            host.Controls.Add(row);
            host.Show();
            try
            {
                var turn = new ChatTurn
                {
                    User = new ChatMessage("user", "记录结果"),
                    Assistant = new ChatMessage("assistant", "已记录 F-1a2b3c4d 到记忆账本"),
                };
                row.Bind(new ChatFlowItem(turn, ChatFlowItemKind.Assistant), new Font("Consolas", 9.75F), 800);
                var box = GetField<RowTextBox>(row, "txt");

                (string kind, string target) fired = default;
                row.LinkClicked += (_, kind, target) => fired = (kind.ToString(), target);

                int at = box.Text.IndexOf("F-1a2b3c4d", StringComparison.Ordinal) + 3;
                Assert.True(at >= 3, $"正文里找不到编号：{box.Text}");
                ClickAt(box, box.PositionToPoint(at));

                Assert.Equal("Finding", fired.kind);
                Assert.Equal("F-1a2b3c4d", fired.target);
            }
            finally
            {
                host.Hide();
                host.Dispose();
            }
        }

        [StaFact]
        public void Row_LeftClickOnMention_RaisesSessionLinkClicked()
        {
            using var ownerFlow = new ChatFlowControl
            {
                SessionMention = t => t == "修复登录跳转" ? "A-1a2b3c4d" : null,
            };
            using var row = new ChatMessageRow(ownerFlow);
            var host = new Form { Size = new Size(900, 400) };
            host.Controls.Add(row);
            host.Show();
            try
            {
                var turn = new ChatTurn
                {
                    User = new ChatMessage("user", "谁在做"),
                    Assistant = new ChatMessage("assistant", "见 @修复登录跳转 的会话"),
                };
                row.Bind(new ChatFlowItem(turn, ChatFlowItemKind.Assistant), new Font("Consolas", 9.75F), 800);
                var box = GetField<RowTextBox>(row, "txt");

                (string kind, string target) fired = default;
                row.LinkClicked += (_, kind, target) => fired = (kind.ToString(), target);

                int at = box.Text.IndexOf("修复登录跳转", StringComparison.Ordinal) + 3;
                Assert.True(at >= 3, $"正文里找不到提及：{box.Text}");
                ClickAt(box, box.PositionToPoint(at));

                Assert.Equal("Session", fired.kind);
                Assert.Equal("A-1a2b3c4d", fired.target);
            }
            finally
            {
                host.Hide();
                host.Dispose();
            }
        }

        [StaFact]
        public void MarkdownBox_ClickOnMention_RaisesLinkClicked()
        {
            using var md = new MarkdownRowTextBox
            {
                SessionMention = t => t == "修复登录跳转" ? "A-1a2b3c4d" : null,
            };
            var host = new Form { Size = new Size(900, 400) };
            host.Controls.Add(md);
            host.Show();
            try
            {
                md.SetMarkdown("见 @修复登录跳转 的会话\n\n- 补充一行长度\n- 确保走 markdown 渲染分支");
                (string kind, string target) fired = default;
                md.LinkClicked += (kind, target) => fired = (kind.ToString(), target);

                int at = md.Text.IndexOf("修复登录跳转", StringComparison.Ordinal);
                Assert.True(at >= 0, $"Markdown 渲染后的纯文本里找不到提及：{md.Text}");
                ClickAt(md, md.GetPositionFromCharIndex(at + 3));

                Assert.Equal("Session", fired.kind);
                Assert.Equal("A-1a2b3c4d", fired.target);
            }
            finally
            {
                host.Hide();
                host.Dispose();
            }
        }

        [StaFact]
        public void MarkdownBox_ClickOnSessionId_RaisesLinkClicked()
        {
            using var md = new MarkdownRowTextBox();
            var host = new Form { Size = new Size(900, 400) };
            host.Controls.Add(md);
            host.Show();
            try
            {
                md.SetMarkdown("已交给 **I-1a2b3c4d** 处理，结果如下：\n\n- 第一条若干文字补充长度\n- 第二条确保走 markdown 渲染分支");
                (string kind, string target) fired = default;
                md.LinkClicked += (kind, target) => fired = (kind.ToString(), target);

                int at = md.Text.IndexOf("I-1a2b3c4d", StringComparison.Ordinal);
                Assert.True(at >= 0, $"Markdown 渲染后的纯文本里找不到会话 id：{md.Text}");
                ClickAt(md, md.GetPositionFromCharIndex(at + 3));

                Assert.Equal("Session", fired.kind);
                Assert.Equal("I-1a2b3c4d", fired.target);
            }
            finally
            {
                host.Hide();
                host.Dispose();
            }
        }

        [StaFact]
        public void MarkdownBox_ClickOnImagePath_RaisesLinkClicked()
        {
            using var md = new MarkdownRowTextBox();
            var host = new Form { Size = new Size(900, 400) };
            host.Controls.Add(md);
            host.Show();
            try
            {
                md.SetMarkdown("看图 " + BodyText);

                (string kind, string target) fired = default;
                md.LinkClicked += (kind, target) => fired = (kind.ToString(), target);

                int at = md.Text.IndexOf("J:/MY GOD/铁蛋.png", StringComparison.Ordinal) + 3;
                Assert.True(at > 2, $"Markdown 渲染后的纯文本里找不到图片路径：{md.Text}");
                ClickAt(md, md.GetPositionFromCharIndex(at));

                Assert.Equal("ImageFile", fired.kind);
                Assert.Equal("J:/MY GOD/铁蛋.png", fired.target);
            }
            finally
            {
                host.Hide();
                host.Dispose();
            }
        }

        /// <summary>
        /// markdown 分支的行级转发：散文块是独立控件，点 URL 要经 row.LinkClicked 传出去。
        /// 漏接订阅时宿主收不到事件，用户点了没任何反应（FCTB 分支靠 txt 的订阅，散文块曾经漏了）。
        /// </summary>
        [StaFact]
        public void MarkdownRow_ClickOnUrl_ForwardsToRow()
        {
            using var ownerFlow = new ChatFlowControl();
            using var row = new ChatMessageRow(ownerFlow);
            var host = new Form { Size = new Size(900, 400) };
            host.Controls.Add(row);
            host.Show();
            try
            {
                var turn = new ChatTurn
                {
                    User = new ChatMessage("user", "起服务"),
                    Assistant = new ChatMessage("assistant", "服务在 **https://example.com/doc** 上跑"),
                };
                row.Bind(new ChatFlowItem(turn, ChatFlowItemKind.Assistant), new Font("Consolas", 9.75F), 800);
                Assert.True(row.IsMarkdownRendered);

                var prose = row.Controls.OfType<MarkdownRowTextBox>().First();
                (string kind, string target) fired = default;
                row.LinkClicked += (_, kind, target) => fired = (kind.ToString(), target);

                int at = prose.Text.IndexOf("https://example.com/doc", StringComparison.Ordinal);
                Assert.True(at >= 0, $"Markdown 渲染后的纯文本里找不到 URL：{prose.Text}");
                ClickAt(prose, prose.GetPositionFromCharIndex(at + 5));

                Assert.Equal("Url", fired.kind);
                Assert.Equal("https://example.com/doc", fired.target);
            }
            finally
            {
                host.Hide();
                host.Dispose();
            }
        }

        /// <summary>行内代码是 markdown 的格式边界：代码片段里的路径/URL 收边到片段末尾，后面的散文不进目标。</summary>
        [StaFact]
        public void MarkdownBox_LinkInsideInlineCode_ClampedToCodeChip()
        {
            using var md = new MarkdownRowTextBox();
            var host = new Form { Size = new Size(900, 400) };
            host.Controls.Add(md);
            host.Show();
            try
            {
                md.SetMarkdown("已生成 `C:\\a\\b.exe` v1.0 文件，另有说明文字凑够 markdown 渲染。\n\n- 第一条若干文字补充长度\n- 第二条确保走 markdown 渲染分支");
                (string kind, string target) fired = default;
                md.LinkClicked += (k, t) => fired = (k.ToString(), t);

                int at = md.Text.IndexOf("C:\\a\\b.exe", StringComparison.Ordinal);
                Assert.True(at >= 0, $"Markdown 渲染后的纯文本里找不到路径：{md.Text}");
                ClickAt(md, md.GetPositionFromCharIndex(at + 3));

                Assert.Equal("File", fired.kind);
                Assert.Equal("C:\\a\\b.exe", fired.target);
            }
            finally
            {
                host.Hide();
                host.Dispose();
            }
        }

        /// <summary>markdown 散文块不给链接加下划线：URL / 路径悬停要出提示（宿主把识别出的目标显示出来）。</summary>
        [StaFact]
        public void MarkdownBox_HoverOnUrl_RaisesLinkHoveredWithTarget()
        {
            using var md = new MarkdownRowTextBox();
            var host = new Form { Size = new Size(900, 400) };
            host.Controls.Add(md);
            host.Show();
            try
            {
                md.SetMarkdown("页面在 https://example.com/doc 上，另有说明文字凑够 markdown 渲染。\n\n- 第一条若干文字补充长度\n- 第二条确保走 markdown 渲染分支");
                (string kind, string target) hovered = default;
                int left = 0;
                md.LinkHovered += (k, t, _) => hovered = (k.ToString(), t);
                md.LinkLeft += () => left++;

                int at = md.Text.IndexOf("https://example.com/doc", StringComparison.Ordinal);
                Assert.True(at >= 0, $"Markdown 渲染后的纯文本里找不到 URL：{md.Text}");
                var pt = md.GetPositionFromCharIndex(at + 5);
                var onMove = typeof(MarkdownRowTextBox).GetMethod("OnMouseMove", BindingFlags.NonPublic | BindingFlags.Instance)!;
                onMove.Invoke(md, [new WF.MouseEventArgs(WF.MouseButtons.None, 0, pt.X, pt.Y, 0)]);

                Assert.Equal("Url", hovered.kind);
                Assert.Equal("https://example.com/doc", hovered.target);
                Assert.Equal(0, left);
            }
            finally
            {
                host.Hide();
                host.Dispose();
            }
        }

        private static void ClickAt(MarkdownRowTextBox box, Point at)
        {
            var onClick = typeof(MarkdownRowTextBox).GetMethod(
                "OnMouseDown", BindingFlags.NonPublic | BindingFlags.Instance)!;
            onClick.Invoke(box, [new WF.MouseEventArgs(WF.MouseButtons.Left, 1, at.X, at.Y, 0)]);
        }

        private static ChatTurn MakeTurn() => new()
        {
            User = new ChatMessage("user", "图在哪"),
            Assistant = new ChatMessage("assistant", BodyText),
        };

        private static void ClickAt(RowTextBox box, Point at)
        {
            var onClick = typeof(RowTextBox).GetMethod(
                "OnMouseDown", BindingFlags.NonPublic | BindingFlags.Instance)!;
            var args = new WF.MouseEventArgs(WF.MouseButtons.Left, 1, at.X, at.Y, 0);
            onClick.Invoke(box, [args]);
        }

        private static T GetField<T>(object instance, string name) where T : class
            => instance.GetType().GetField(name, BindingFlags.NonPublic | BindingFlags.Instance)?.GetValue(instance) as T
               ?? throw new InvalidOperationException($"字段 {name} 不存在或类型不符");
    }
}
