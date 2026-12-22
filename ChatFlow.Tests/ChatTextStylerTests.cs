using FastColoredTextBoxNS.Text;
using FastColoredTextBoxNS.Types;
using Xunit;
using ChatFlow;

namespace ChatFlow.Tests
{
    /// <summary>
    /// ChatTextStyler 的 STA UI 测试：真实 RowTextBox（FCTB）上验证 regex 样式与折叠标记。
    /// 锁定行为：markdown 强调/行内代码/URL/本地路径/标题着色、代码块围栏成对折叠（长块默认收起）、
    /// 思考区工具行/结果/输出/附件/🧠 样式、思考区块折叠到空行。
    /// 工具行现为「» #N tool(args) → 成功 · 420ms」（步号 + 耗时）。
    /// </summary>
    [Collection("ThemeState")]
    public class ChatTextStylerTests
    {
        private static RowTextBox NewBox()
            => new()
            {
                ReadOnly = true,
                ShowScrollBars = false,
                WordWrap = true,
                ShowLineNumbers = false,
            };

        [StaFact]
        public void Body_AppliesBoldItalicCodeUrlHeadingStyles()
        {
            using var box = NewBox();
            string text = "标题行如下：\n**重要加粗** 与 *轻斜体* 混排\n代码 `var x = 1;` 与链接 https://venice.ai/api\n# 一级标题";
            box.Text = text;
            ChatTextStyler.ApplyBody(box, text);

            var chars = box[1];
            string line2 = box.GetLineText(1);
            Assert.Contains("**", line2);
            Assert.True(HasStyle(chars, line2.IndexOf("**", StringComparison.Ordinal), box.SyntaxHighlighter.MdBoldStyle), "粗体样式未生效");
            // 行内代码
            var line = box[2];
            string line3 = box.GetLineText(2);
            Assert.True(HasStyle(line, line3.IndexOf("`var", StringComparison.Ordinal), box.SyntaxHighlighter.MdInlineCodeStyle), "行内代码样式未生效");
            // URL
            Assert.True(HasStyle(line, line3.IndexOf("https://", StringComparison.Ordinal), box.SyntaxHighlighter.MdLinkStyle), "链接样式未生效");
            // 标题
            Assert.True(HasStyle(box[3], 2, box.SyntaxHighlighter.MdH1Style), "标题样式未生效");
        }

        [StaFact]
        public void Body_MarkdownMarkers_AreHidden()
        {
            using var box = NewBox();
            string text = "## 标题 **加粗** 与 *斜体* 和 `code`";
            box.Text = text;
            ChatTextStyler.ApplyBody(box, text);

            string line = box.GetLineText(0);
            int heading = line.IndexOf("标题", StringComparison.Ordinal);
            int bold = line.IndexOf("**", StringComparison.Ordinal);
            int italic = line.IndexOf("*斜", StringComparison.Ordinal);
            int code = line.IndexOf('`');
            Assert.True(box.IsCharHidden(box[0], 0), "标题 # 未隐藏");
            Assert.True(box.IsCharHidden(box[0], bold), "粗体标记未隐藏");
            Assert.True(box.IsCharHidden(box[0], bold + 1), "粗体标记未隐藏");
            Assert.True(box.IsCharHidden(box[0], italic), "斜体标记未隐藏");
            Assert.True(box.IsCharHidden(box[0], code), "行内代码标记未隐藏");
            Assert.False(box.IsCharHidden(box[0], heading), "正文被误隐藏");
            Assert.Equal(text, box.Text); // 只影响显示，不改文本
        }

        [StaFact]
        public void Body_MarkdownMarkers_InCode_AreNotHidden()
        {
            using var box = NewBox();
            string text = "```\nint** p = q; // `not code`\n```\n与 `a**b`";
            box.Text = text;
            ChatTextStyler.ApplyBody(box, text);

            string fenceLine = box.GetLineText(1);
            Assert.False(box.IsCharHidden(box[1], fenceLine.IndexOf("**", StringComparison.Ordinal)), "围栏代码里的 ** 被隐藏了");
            Assert.False(box.IsCharHidden(box[1], fenceLine.IndexOf('`')), "围栏代码里的反引号被隐藏了");
            string inlineLine = box.GetLineText(3);
            Assert.False(box.IsCharHidden(box[3], inlineLine.IndexOf("**", StringComparison.Ordinal)), "行内代码里的 ** 被隐藏了");
            Assert.True(box.IsCharHidden(box[3], inlineLine.IndexOf('`')), "行内代码的定界反引号未隐藏");
        }

        [StaFact]
        public void Body_LocalPaths_GetPathStyle_UrlNotMistaken()
        {
            using var box = NewBox();
            string text = "结果文件：J:/My God/[NEW]/x.png 已保存\n另见 https://venice.ai/x";
            box.Text = text;
            ChatTextStyler.ApplyBody(box, text);

            string line0 = box.GetLineText(0);
            Assert.True(HasStyle(box[0], line0.IndexOf("J:/", StringComparison.Ordinal), box.SyntaxHighlighter.MdLinkStyle), "盘符路径未着色");
            // 路径内的空格不应截断着色（"My God"）
            Assert.True(HasStyle(box[0], line0.IndexOf("[NEW]", StringComparison.Ordinal), box.SyntaxHighlighter.MdLinkStyle), "路径中段未着色");
            // URL 里的 "s:/" 不能被误判成盘符路径
            string line1 = box.GetLineText(1);
            int urlAt = line1.IndexOf("https://", StringComparison.Ordinal);
            Assert.DoesNotContain(box.MarkdownLinks, l => l.Kind == MarkdownLinkKind.LocalFile && l.Line == 1);
            Assert.True(HasStyle(box[1], urlAt, box.SyntaxHighlighter.MdLinkStyle), "URL 链接样式未生效");
        }

        [StaFact]
        public void Body_ToolLine_IsNotStyledAsMarkdownBlockquote()
        {
            // 工具行（">> Tool[args]"）以 &gt;&gt; 开头会被 markdown 块引用识别（(? {0,3}>)+ 把 >> 当引号吞掉），
            // MarkdownBlockStyle 会整行铺灰底；工具行是执行提示不是 markdown 块，不能套引用样式。
            using var box = NewBox();
            string text = " >> Shell[command=git status --short]";
            box.Text = text;
            ChatTextStyler.ApplyBody(box, text);

            Assert.False(HasStyle(box[0], 2, box.SyntaxHighlighter.MdBlockquoteStyle), "工具行不该套用 markdown 块引用样式（会整行铺灰底）");

            using var quoteBox = NewBox();
            quoteBox.Text = "> 被引用的提示词";
            ChatTextStyler.ApplyBody(quoteBox, "> 被引用的提示词");
            Assert.True(HasStyle(quoteBox[0], 0, quoteBox.SyntaxHighlighter.MdBlockquoteStyle), "真正的引用块仍应套引用样式");
        }

        [StaFact]
        public void Body_CodeBlockFences_FormFoldingPairs()
        {
            using var box = NewBox();
            string text = "前文\n```python\nprint(1)\nprint(2)\n```\n后文";
            box.Text = text;
            ChatTextStyler.ApplyBody(box, text);

            Assert.True(ChatTextStyler.IsFoldStart(box, 1), "第 1 个 ``` 应为折叠开始");
            Assert.True(ChatTextStyler.IsFoldEnd(box, 4), "第 2 个 ``` 应为折叠结束");
            Assert.False(ChatTextStyler.IsFoldStart(box, 0));
            Assert.False(ChatTextStyler.IsFoldEnd(box, 5));
        }

        [StaFact]
        public void Body_LanguageBracketPrompt_NotCollapsedByDefault()
        {
            // 提示词语言括号段（[zh: … :zh]）即使被 ``` 围栏包住也默认展开：用户要一眼看全提示词
            using var box = NewBox();
            string text = "```[zh:\n人像摄影，主体@图1\n背面全身可见\n极简背景\n:zh]\n```";
            box.Text = text;
            ChatTextStyler.ApplyBody(box, text);

            Assert.True(ChatTextStyler.IsFoldStart(box, 0), "围栏仍留折叠标记（可手动收起）");
            Assert.Equal(VisibleState.Visible, box.GetVisibleState(0));
            Assert.Equal(VisibleState.Visible, box.GetVisibleState(2));
        }

        [StaFact]
        public void Body_BareLanguageBracket_FoldableButExpanded()
        {
            // 无围栏的 [zh: … :zh] 是方括号块：**允许手动折叠（有标记），但默认展开**
            using var box = NewBox();
            string text = "[zh:\n人像摄影\n全身可见\n:zh]";
            box.Text = text;
            ChatTextStyler.ApplyBody(box, text);

            Assert.True(ChatTextStyler.IsFoldStart(box, 0), "语言括号块应保留折叠标记（可手动收起）");
            Assert.Equal(VisibleState.Visible, box.GetVisibleState(0));
            Assert.Equal(VisibleState.Visible, box.GetVisibleState(1));
        }

        [StaFact]
        public void Body_LongCodeBlock_CollapsedByDefault()
        {
            // 够长的代码块默认收起（省空间）：起始 ``` 行变为隐藏块起点，内容行 Hidden
            using var box = NewBox();
            string text = "前文\n```json\n{\n  \"a\": 1,\n  \"b\": 2\n}\n```\n后文";
            box.Text = text;
            ChatTextStyler.ApplyBody(box, text);

            Assert.True(ChatTextStyler.IsFoldStart(box, 1));
            Assert.Equal(VisibleState.StartOfHiddenBlock, box.GetVisibleState(1));
            Assert.Equal(VisibleState.Hidden, box.GetVisibleState(2));
        }

        [StaFact]
        public void Body_ShortCodeBlock_NotCollapsed()
        {
            // 太短的块不默认折叠，但仍是可手动折叠的围栏对
            using var box = NewBox();
            string text = "前文\n```json\n{\"a\":1}\n```\n后文";
            box.Text = text;
            ChatTextStyler.ApplyBody(box, text);

            Assert.True(ChatTextStyler.IsFoldStart(box, 1));
            Assert.Equal(VisibleState.Visible, box.GetVisibleState(1));
            Assert.Equal(VisibleState.Visible, box.GetVisibleState(2));
        }

        [StaFact]
        public void Thinking_RawMultilineJsonOutput_CollapsedByDefault()
        {
            // 工具输出里的裸 JSON（无 ``` 围栏）也应默认折叠（此前只有围栏块会折）
            using var box = NewBox();
            string text = "» #2 puppet_registry() → 成功 · 14ms\n    输出: {\n      \"Total\": 3,\n      \"Instances\": [\n        {\"a\":1},\n        {\"b\":2}\n      ]\n    }";
            box.Text = text;
            ChatTextStyler.ApplyThinking(box, text);

            Assert.Equal(VisibleState.StartOfHiddenBlock, box.GetVisibleState(1));
            Assert.Equal(VisibleState.Hidden, box.GetVisibleState(2));
        }

        [StaFact]
        public void Thinking_ShortSingleLineJson_NotCollapsed()
        {
            using var box = NewBox();
            string text = "» #1 app_status() → 成功 · 2ms\n    输出: {\"Total\":3}";
            box.Text = text;
            ChatTextStyler.ApplyThinking(box, text);

            Assert.Equal(VisibleState.Visible, box.GetVisibleState(1));
        }

        [StaFact]
        public void Thinking_MarkdownBlocksAreFoldableButExpanded()
        {
            // 思维链里的 markdown 块（围栏代码、引用块）要能被折叠，但默认展开
            using var box = NewBox();
            string text = "先看仓库。\n\n```cs\nvar a = 1;\nvar b = 2;\n```\n\n> 引用一\n> 引用二\n> 引用三";
            box.Text = text;
            ChatTextStyler.ApplyThinking(box, text);

            Assert.True(ChatTextStyler.IsFoldStart(box, 2), "围栏代码块应可折叠");
            Assert.True(ChatTextStyler.IsFoldEnd(box, 5), "围栏代码块应有折叠终点");
            Assert.True(ChatTextStyler.IsFoldStart(box, 7), "引用块应可折叠");
            Assert.True(ChatTextStyler.IsFoldEnd(box, 9), "引用块应有折叠终点");
            Assert.Equal(VisibleState.Visible, box.GetVisibleState(3));
            Assert.Equal(VisibleState.Visible, box.GetVisibleState(8));
        }

        [StaFact]
        public void Thinking_FencedCode_GetsLanguageSyntax_AndStaysExpanded()
        {
            // 思维链围栏内的代码按 info 语言着色（FCTB 内置高亮），并且默认展开、可手动折叠
            using var box = NewBox();
            string text = "先想一下。\n```cs\nvar a = 1;\n```";
            box.Text = text;
            ChatTextStyler.ApplyThinking(box, text);

            var keyword = box.SyntaxHighlighter.KeywordStyle;
            Assert.NotNull(keyword);
            Assert.True(HasStyle(box[2], 0, keyword), "围栏内的 C# 关键字未按语言着色");
            Assert.Equal(VisibleState.Visible, box.GetVisibleState(2));
            Assert.True(ChatTextStyler.IsFoldStart(box, 1), "围栏仍应可手动折叠");
        }

        [StaFact]
        public void Thinking_ToolLinesAndOutputAndAttachmentGetStyles()
        {
            using var box = NewBox();
            string text = "» image_edit(path=J:/x.png) → 失败\n    输出: 模型未返回\n【附件 ref.png】\n🧠 用户意图分析";
            box.Text = text;
            ChatTextStyler.ApplyThinking(box, text);

            Assert.True(HasStyle(box[0], 0, ChatTextStyler.ToolCallStyleField), "工具调用行样式未生效");
            string line0 = box.GetLineText(0);
            Assert.True(HasStyle(box[0], line0.IndexOf("失败", StringComparison.Ordinal), ChatTextStyler.ToolFailStyleField), "失败标记样式未生效");
            string line1 = box.GetLineText(1);
            Assert.True(HasStyle(box[1], line1.IndexOf("输出", StringComparison.Ordinal), ChatTextStyler.ToolOutputStyleField), "输出行样式未生效");
            Assert.True(HasStyle(box[2], 0, ChatTextStyler.AttachmentStyleField), "附件标题样式未生效");
            Assert.True(HasStyle(box[3], 0, ChatTextStyler.ReasoningMarkStyleField), "🧠 标记样式未生效");
        }

        [StaFact]
        public void Thinking_NativeToolMarker_KeepsNameStyled()
        {
            // 原生调用带 > 标记：标记本身不染色，工具名和方括号照旧
            using var box = NewBox();
            string text = " >> > Shell[command=dir] · 1.2s";
            box.Text = text;
            ChatTextStyler.ApplyThinking(box, text);

            Assert.True(HasStyle(box[0], text.IndexOf("Shell", StringComparison.Ordinal), ChatTextStyler.ToolCallStyleField),
                "> 前缀下的工具名未着色");
            Assert.True(HasStyle(box[0], text.IndexOf('[', StringComparison.Ordinal), ChatTextStyler.ToolCallStyleField));
            Assert.True(HasStyle(box[0], text.LastIndexOf(']'), ChatTextStyler.ToolCallStyleField));
            Assert.False(HasStyle(box[0], text.IndexOf("> Shell", StringComparison.Ordinal), ChatTextStyler.ToolCallStyleField),
                "> 标记不该染色");
        }

        [StaFact]
        public void Thinking_NewToolLine_DoesNotStartFoldBlock()
        {
            // 工具行后面紧跟正文时，不能被当成折叠区起点（会把后续正文吞进折叠块）
            using var box = NewBox();
            string text = " >> Shell[command=git push] · 5.2s\nPush succeeded. Now tag and release.\nWrite notes file.";
            box.Text = text;
            ChatTextStyler.ApplyThinking(box, text);

            Assert.False(ChatTextStyler.IsFoldStart(box, 0), "新格式工具行不该形成折叠区");
            Assert.False(ChatTextStyler.IsFoldStart(box, 1), "正文不该被拖进折叠区");
        }

        [StaFact]
        public void Thinking_ToolLineWithTruncatedQuotedArgs_DoesNotFoldFollowingProse()
        {
            // 工具行参数压平成一行时会被截断（…），常留半边引号；方括号扫描不能顺着它把后面的正文吞成折叠块
            using var box = NewBox();
            string text =
                " >> > Shell[command=powershell -NoProfile -Command \"Get-ChildItem -Path . -Filter appsettings*.json -Recurse -Depth 2 | Select-Objec…] · 1.1s\n" +
                "\n" +
                "The tool-call line apparently didn't get executed (no tool-result came back; instead my shell call ran).\n" +
                "So Puppet must be reached via HTTP from the shell: zcurl. Let's find the key name in appsettings.json.\n" +
                "\n" +
                " >> > Shell[command=powershell -NoProfile -Command \"$j=[IO.File]::ReadAllText('appsettings.json',[Text.Encoding]::UTF8) | ConvertFro…] · 808ms\n" +
                "继续正文";
            box.Text = text;
            ChatTextStyler.ApplyThinking(box, text);

            for (int i = 0; i < box.LinesCount; i++)
                Assert.False(ChatTextStyler.IsFoldStart(box, i), $"第 {i} 行不该成为折叠区起点");
            Assert.Equal(VisibleState.Visible, box.GetVisibleState(2));
        }

        [StaFact]
        public void Thinking_NewToolLine_StylesOnlyNameAndBrackets()
        {
            using var box = NewBox();
            string text = " >> Shell[command=git status --short] · 1.2s";
            box.Text = text;
            ChatTextStyler.ApplyThinking(box, text);

            var chars = box[0];
            int name = text.IndexOf("Shell", StringComparison.Ordinal);
            int open = text.IndexOf('[', StringComparison.Ordinal);
            int close = text.LastIndexOf(']');
            for (int i = name; i <= open; i++)
                Assert.True(HasStyle(chars, i, ChatTextStyler.ToolCallStyleField), $"第 {i} 个字符没染色：{text[i]}");
            Assert.True(HasStyle(chars, close, ChatTextStyler.ToolCallStyleField), "右方括号没染色");
            // 前缀、参数、耗时保持正文色
            Assert.False(HasStyle(chars, 1, ChatTextStyler.ToolCallStyleField), ">> 前缀不该染色");
            Assert.False(HasStyle(chars, open + 1, ChatTextStyler.ToolCallStyleField), "参数不该染色");
            Assert.False(HasStyle(chars, close + 1, ChatTextStyler.ToolCallStyleField), "耗时不染色");
        }

        [StaFact]
        public void Thinking_PlainFunctionCall_IsNotStyledAsTool()
        {
            // 正文里的普通函数调用不能当工具行：此前整行被当成工具调用染色
            using var box = NewBox();
            string text = "Application.SetHighDpiMode(HighDpiMode.SystemAware);";
            box.Text = text;
            ChatTextStyler.ApplyThinking(box, text);

            Assert.False(HasStyle(box[0], 0, ChatTextStyler.ToolCallStyleField), "普通函数调用被误判成工具行");
        }

        [StaFact]
        public void Thinking_BlocksFoldUntilBlankLine()
        {
            using var box = NewBox();
            string text = "» tool_a(x=1) → 成功\n    输出: 数据行一\n    输出: 数据行二\n\n» tool_b(y=2) → 成功\n    输出: 独立块";
            box.Text = text;
            ChatTextStyler.ApplyThinking(box, text);

            Assert.True(ChatTextStyler.IsFoldStart(box, 0), "第一个工具块应折叠");
            Assert.True(ChatTextStyler.IsFoldEnd(box, 2), "块应折叠到空行前");
            Assert.False(ChatTextStyler.IsFoldStart(box, 3), "空行不是折叠开始");
            Assert.True(ChatTextStyler.IsFoldStart(box, 4), "空行后的第二个工具块独立折叠");
        }

        [StaFact]
        public void Restyle_ClearsOldStyles_NoDoubleApplication()
        {
            using var box = NewBox();
            string text = "纯文本一行";
            box.Text = text;
            ChatTextStyler.ApplyBody(box, text);
            ChatTextStyler.ApplyBody(box, text); // 二次应用：先清后加，不叠样式

            var chars = box[0];
            for (int i = 0; i < chars.Count; i++)
            {
                var c = chars[i];
                int styleCount = c.Styles?.Count(s => s != null) ?? 0;
                Assert.True(styleCount <= 1, $"字符 {i} 样式叠加（{styleCount} 个）");
            }
        }

        [StaFact]
        public void Thinking_NumberedToolLine_WithDuration_StillStyled()
        {
            // 新格式：» #3 tool(args) → 成功 · 420ms（步号 + 耗时不能破坏工具行样式与折叠锚点）
            using var box = NewBox();
            string text = "» #3 image_edit(path=J:/x.png) → 成功 · 420ms\n    输出: 已写入记录";
            box.Text = text;
            ChatTextStyler.ApplyThinking(box, text);

            Assert.True(HasStyle(box[0], 0, ChatTextStyler.ToolCallStyleField), "带步号的工具行样式未生效");
            string line0 = box.GetLineText(0);
            Assert.True(HasStyle(box[0], line0.IndexOf("成功", StringComparison.Ordinal), ChatTextStyler.ToolOkStyleField), "成功标记样式未生效");
            Assert.True(ChatTextStyler.IsFoldStart(box, 0), "带步号的工具块应可作为折叠首行");
        }

        [StaFact]
        public void Thinking_TimelineToolLine_GetsToolStyle()
        {
            // 时间线工具行（RunTimeline.Render）：形如 ` >> Tool[args] · 1ms`
            using var box = NewBox();
            string text = "先看仓库。\n\n >> ReadFile[offset=1, path=src/A.cs] · 1ms";
            box.Text = text;
            ChatTextStyler.ApplyThinking(box, text);

            string line = " >> ReadFile[offset=1, path=src/A.cs] · 1ms";
            Assert.True(HasStyle(box[2], line.IndexOf("ReadFile", StringComparison.Ordinal), ChatTextStyler.ToolCallStyleField),
                "时间线工具行的工具名未着色");
        }

        [StaFact]
        public void Body_FailurePrefix_GetsDarkRedMarkOnly()
        {
            string old = ChatTextStyler.FailurePrefix;
            ChatTextStyler.FailurePrefix = "执行失败：";
            try
            {
                using var box = NewBox();
                string text = "执行失败：provider.free-limit：Free usage limit reached.";
                box.Text = text;
                ChatTextStyler.ApplyBody(box, text);

                Assert.True(ChatTextStyler.IsFailure(text));
                Assert.True(HasStyle(box[0], 0, ChatTextStyler.FailureStyleField), "失败前缀未染深红");
                Assert.False(HasStyle(box[0], text.IndexOf("provider", StringComparison.Ordinal),
                    ChatTextStyler.FailureStyleField), "失败原因不该跟前缀一起染");
            }
            finally
            {
                ChatTextStyler.FailurePrefix = old;
            }
        }

        [StaFact]
        public void Body_HostNoticeHead_GetsAccentBoldOnly()
        {
            (string Text, string Tail, string HeadEnd)[] cases =
            [
                ("已达单次任务步数上限（120 步，已自动追加 1 次）。已执行的步骤：", "已执行的步骤", "。"),
                ("（已停止）", null, null),
                ("（进程中断，这一轮没有跑完，下面是中断前已经产出的内容）\n\n正文", null, null),
                ("正在压缩上下文…（最长约 2 分钟）", null, null),
                ("压缩失败：超时", null, "超时"),
                ("模型这次没有返回正文。直接说「继续」会接着做。", "直接说", "。"),
            ];
            foreach (var (text, tail, headEnd) in cases)
            {
                using var box = NewBox();
                box.Text = text;
                ChatTextStyler.ApplyBody(box, text);
                Assert.True(HasStyle(box[0], 0, ChatTextStyler.NoticeStyleField), "首句声明未用强调色加粗：" + text);
                if (tail != null)
                    Assert.False(HasStyle(box[0], text.IndexOf(tail, StringComparison.Ordinal),
                        ChatTextStyler.NoticeStyleField), "声明之后的明细不该跟着染色：" + text);
                if (headEnd != null)
                    Assert.True(HasStyle(box[0], text.IndexOf(headEnd, StringComparison.Ordinal),
                        ChatTextStyler.NoticeStyleField), "首句声明的结尾没被染色：" + text);
            }
        }

        [Fact]
        public void HostNoticeKinds_AreRecognized()
        {
            string[] texts =
            [
                "（模型没有返回正文。）",
                "（上游以内容策略拦截了本次回答，未返回正文。）",
                "（模型只返回了安全判定，没有正文；已自动重试仍为空。）",
                "模型这次被安全策略拦下了（没有返回正文）。换个说法再试。",
                "（已停止）",
                "（进程中断，这一轮没有跑完，下面是中断前已经产出的内容）",
                "（本轮没有产出正文，已执行 3 步；说「继续」会接着做。）",
                "正在压缩上下文…（最长约 2 分钟）",
                "压缩失败：超时",
                "未压缩：没有可压缩的上下文。",
                "已压缩上下文：1,000 → 300 tokens",
                "（本轮提前收尾）模型这次在思考阶段跑偏，已就地收住。",
            ];
            foreach (string text in texts)
                Assert.True(ChatTextStyler.HasNoticeHead(text) || ChatTextStyler.IsGuardStop(text),
                    "未识别为宿主声明：" + text);
            Assert.True(ChatTextStyler.IsGuardStop(texts[^1]));
            Assert.False(ChatTextStyler.HasNoticeHead("这是一条正常的模型回复，提到（已停止）字样但不在开头。"));
            Assert.False(ChatTextStyler.HasNoticeHead("已停止服务后再重试。"));
        }

        [StaFact]
        public void MarkdownNoticeHead_GetsAccentBold()
        {
            using var box = new MarkdownRowTextBox();
            box.Font = new System.Drawing.Font("Microsoft YaHei UI", 10f);
            string text = "（已停止）";
            box.SetMarkdown(text);
            ChatTextStyler.ApplyNoticeHead(box, text);

            box.Select(0, text.Length);
            Assert.Equal(ChatTextStyler.NoticeFore, box.SelectionColor);
            Assert.True(box.SelectionFont?.Bold == true, "markdown 正文首句未加粗");
        }

        private static bool HasStyle(Line line, int charIndex, Style style)
        {
            if (charIndex < 0 || line == null || charIndex >= line.Count) return false;
            var styles = line[charIndex].Styles;
            return styles != null && styles.Contains(style);
        }

        // ============ 可点击链接（URL / 图像文件路径） ============

        [Fact]
        public void CollectLinks_SessionId_IsSessionLink()
        {
            var links = ChatTextStyler.CollectLinks("已投递给 I-1a2b3c4d，来源 A-deadbeef；顺手看看 I-1a2b3c4de 不是 id");
            Assert.Equal(2, links.Count);
            Assert.Equal(ChatTextStyler.ChatLinkKind.Session, links[0].Kind);
            Assert.Equal("I-1a2b3c4d", links[0].Target);
            Assert.Equal(ChatTextStyler.ChatLinkKind.Session, links[1].Kind);
            Assert.Equal("A-deadbeef", links[1].Target);
        }

        [Fact]
        public void CollectLinks_FindingId_IsFindingLink()
        {
            var links = ChatTextStyler.CollectLinks("已记录 F-1a2b3c4d，另见 V-2b3c4d5e、S-3c4d5e6f、M-4d5e6f70；F-1a2b3c4de 不算");
            Assert.Equal(4, links.Count);
            Assert.All(links, l => Assert.Equal(ChatTextStyler.ChatLinkKind.Finding, l.Kind));
            Assert.Equal(["F-1a2b3c4d", "V-2b3c4d5e", "S-3c4d5e6f", "M-4d5e6f70"], links.Select(l => l.Target).ToArray());
        }

        [Fact]
        public void CollectLinks_FindingId_InsideCodeFence_IsNotLink()
        {
            var links = ChatTextStyler.CollectLinks("```\nF-1a2b3c4d\n```");
            Assert.Empty(links);
        }

        [Fact]
        public void CollectLinks_SessionId_InsideCodeFence_IsNotLink()
        {
            var links = ChatTextStyler.CollectLinks("```\nI-1a2b3c4d\n```");
            Assert.Empty(links);
        }

        [Fact]
        public void CollectLinks_MentionOfSessionTitle_IsSessionLink()
        {
            var links = ChatTextStyler.CollectLinks("见 @修复登录跳转 的会话，再问 @修复登录",
                t => t == "修复登录跳转" ? "A-1a2b3c4d" : t == "修复登录" ? "I-deadbeef" : null);
            Assert.Equal(2, links.Count);
            Assert.All(links, l => Assert.Equal(ChatTextStyler.ChatLinkKind.Session, l.Kind));
            Assert.Equal("A-1a2b3c4d", links[0].Target);   // 最长命中优先
            Assert.Equal("修复登录跳转".Length + 1, links[0].Length);
            Assert.Equal("I-deadbeef", links[1].Target);
        }

        [Fact]
        public void CollectLinks_UnresolvedMentionOrEmail_IsNotLink()
        {
            // 邮箱里的 @ 不算提及：即使解析器碰巧认得 "@" 后的文字；认不出的标题也不算
            var links = ChatTextStyler.CollectLinks("写信给 me@修复登录.com，并问 @不存在的会话",
                t => t == "修复登录.com" ? "A-1a2b3c4d" : null);
            Assert.Empty(links);
        }

        [Fact]
        public void CollectLinks_MentionInsideCodeFence_IsNotLink()
        {
            var links = ChatTextStyler.CollectLinks("```\n@修复登录\n```", t => "A-1a2b3c4d");
            Assert.Empty(links);
        }

        [Fact]
        public void CollectLinks_ImagePath_IsImageFile_WithFullTarget()
        {
            var links = ChatTextStyler.CollectLinks("结果文件：J:/My God/[NEW]/x.png 已保存");
            var link = Assert.Single(links);
            Assert.Equal(ChatTextStyler.ChatLinkKind.ImageFile, link.Kind);
            Assert.Equal("J:/My God/[NEW]/x.png", link.Target);
        }

        [Fact]
        public void CollectLinks_BackslashPath_WithSpace_KeptWhole()
        {
            var links = ChatTextStyler.CollectLinks(@"原型在 C:\My God\铁蛋.png 里");
            var link = Assert.Single(links);
            Assert.Equal(ChatTextStyler.ChatLinkKind.ImageFile, link.Kind);
            Assert.Equal(@"C:\My God\铁蛋.png", link.Target);
        }

        [Fact]
        public void CollectLinks_FilePathEndsAtFileName_ProseWithVersionAfterItExcluded()
        {
            // 用户反馈现场：文件路径后跟「 — FileVersion 1.0.61.0」，后半段不是路径的一部分
            var link = Assert.Single(ChatTextStyler.CollectLinks(
                @"已发布产物：J:\MY GOD\VeniceMan.exe — FileVersion 1.0.61.0，写入时间 2026-12-22。"));
            Assert.Equal(ChatTextStyler.ChatLinkKind.File, link.Kind);
            Assert.Equal(@"J:\MY GOD\VeniceMan.exe", link.Target);
        }

        [Fact]
        public void CollectLinks_TwoPathsSeparatedBySpace_KeptWhole()
        {
            var links = ChatTextStyler.CollectLinks(@"对比 C:\a\x.exe C:\b\y.txt 两个产物");
            Assert.Equal(2, links.Count);
            Assert.Equal(@"C:\a\x.exe", links[0].Target);
            Assert.Equal(@"C:\b\y.txt", links[1].Target);
        }

        [Fact]
        public void CollectLinks_NonImagePath_IsFileLink()
        {
            var link = Assert.Single(ChatTextStyler.CollectLinks("配置文件 J:/story/x.json 已更新"));
            Assert.Equal(ChatTextStyler.ChatLinkKind.File, link.Kind);
            Assert.Equal("J:/story/x.json", link.Target);
        }

        [Fact]
        public void CollectLinks_CjkFileName_And_CjkImmediatelyAfterPath_StillDetected()
        {
            // 中文紧跟路径时不能整句吞掉（这是 CJK 路径可点击的关键回归）
            var links = ChatTextStyler.CollectLinks("原型 J:/MY GOD/铁蛋.png已保存，另见 J:/人物包/铁蛋_1.1.png 原型图");
            Assert.Equal(2, links.Count);
            Assert.Equal("J:/MY GOD/铁蛋.png", links[0].Target);
            Assert.Equal("J:/人物包/铁蛋_1.1.png", links[1].Target);
        }

        [Fact]
        public void CollectLinks_BuildError_ParenNotPartOfPath()
        {
            // 截图里的形态：路径后紧跟 (行,列): 报错位置——左括号不能算进路径（')' 本就已终止）
            var link = Assert.Single(ChatTextStyler.CollectLinks(
                @"FAIL build C:\Users\me\repos\OpenLoop\src\OpenLoop.A\OpenLoop.A.csproj(11,14): error MSB4025"));
            Assert.Equal(ChatTextStyler.ChatLinkKind.File, link.Kind);
            Assert.Equal(@"C:\Users\me\repos\OpenLoop\src\OpenLoop.A\OpenLoop.A.csproj", link.Target);
        }

        [Fact]
        public void CollectLinks_ParenFolderFollowedBySeparator_KeptWhole()
        {
            // ")" 后紧跟分隔符 = 括号是真实目录的一部分（Program Files (x86)\…），不得在 "(" 处断开
            var link = Assert.Single(ChatTextStyler.CollectLinks(@"已安装到 C:\Program Files (x86)\app\x.exe 里"));
            Assert.Equal(ChatTextStyler.ChatLinkKind.File, link.Kind);
            Assert.Equal(@"C:\Program Files (x86)\app\x.exe", link.Target);
        }

        [Fact]
        public void CollectLinks_Url_WinsOverImageExtension()
        {
            // URL 一律按 Url 处理（含图片 URL），不得被路径规则切碎
            var links = ChatTextStyler.CollectLinks("封面 https://venice.ai/x/cover.png 可看");
            var link = Assert.Single(links);
            Assert.Equal(ChatTextStyler.ChatLinkKind.Url, link.Kind);
            Assert.Equal("https://venice.ai/x/cover.png", link.Target);
        }

        [Fact]
        public void CollectLinks_Url_MarkdownBoldMarkersNotPartOfUrl()
        {
            // **http://127.0.0.1:5080** 尾部的 ** 是粗体标记，不能算进 URL（否则点击目标带上星号直接打不开）
            var link = Assert.Single(ChatTextStyler.CollectLinks("服务在 **http://127.0.0.1:5080** 上跑"));
            Assert.Equal(ChatTextStyler.ChatLinkKind.Url, link.Kind);
            Assert.Equal("http://127.0.0.1:5080", link.Target);
        }

        [Fact]
        public void CollectLinks_Url_TruncatedInToolLine_NotLinkified()
        {
            // 工具行把过长参数截成「前缀…」，半截地址点开必然失败，不能再标成链接
            var links = ChatTextStyler.CollectLinks(
                " >> Shell[command=zcurl GET http://127.0.0.1:9191/agent/get?name=ImageFileManFor…] · 1.1s");
            Assert.Empty(links);
        }

        [Fact]
        public void CollectLinks_Url_ToolLineClosingBracketNotPartOfUrl()
        {
            // 工具行的 [参数] 收尾方括号不是 URL 的一部分，否则点开带 ] 的地址打不开
            var link = Assert.Single(ChatTextStyler.CollectLinks(
                " >> Shell[command=zcurl GET http://127.0.0.1:9090/agent/registry] · 5ms"));
            Assert.Equal("http://127.0.0.1:9090/agent/registry", link.Target);
        }

        [Fact]
        public void CollectLinks_Url_Ipv6Bracket_Kept()
        {
            var link = Assert.Single(ChatTextStyler.CollectLinks("本机 http://[::1]:5080/x 可看"));
            Assert.Equal("http://[::1]:5080/x", link.Target);
        }

        [Fact]
        public void CollectLinks_Url_GluedAfterCjk_StillDetected()
        {
            // 中文后不带空格直接跟网址（「见https://x」）也要能点：.NET 的 \b 在这里不成立
            var link = Assert.Single(ChatTextStyler.CollectLinks("见https://venice.ai/doc。"));
            Assert.Equal("https://venice.ai/doc", link.Target);
        }

        [Fact]
        public void CollectLinks_Url_PlaceholderWithoutHost_NotLinkified()
        {
            // 文档/提示里的占位符（https://...）不是地址
            Assert.Empty(ChatTextStyler.CollectLinks("见 https://... 与 https:// 说明"));
        }

        [Fact]
        public void CollectLinks_ExtensionlessToolPath_DoesNotBacktrackExponentially()
        {
            // 回归：ListDir(path=C:/Users/.../OpenLoop) 这类无扩展名长路径曾让 CollectLinks 回溯爆炸（UI 卡死数分钟）
            var sw = System.Diagnostics.Stopwatch.StartNew();
            var links = ChatTextStyler.CollectLinks("[工具] ListDir(path=C:/Users/Xiaoyu/source/repos/OpenLoop) · 5ms");
            sw.Stop();

            Assert.Empty(links);
            Assert.True(sw.ElapsedMilliseconds < 5000, $"CollectLinks 耗时 {sw.ElapsedMilliseconds}ms");
        }

        [Fact]
        public void CollectLinks_PathFollowedByCommand_StopsAtTheSpace()
        {
            // 末尾空格不属于路径：尾巴是命令行而不是路径
            var link = Assert.Single(ChatTextStyler.CollectLinks(
                @"运行 C:\Users\Xiaoyu\source\repos\ChatFlow\app.json status --short 结束"));
            Assert.Equal(@"C:\Users\Xiaoyu\source\repos\ChatFlow\app.json", link.Target);
        }

        [Fact]
        public void CollectLinks_QuotedPath_WithSpace_KeptWhole()
        {
            var link = Assert.Single(ChatTextStyler.CollectLinks("\"C:\\Users\\me\\My Docs\\x.txt\" 已生成"));
            Assert.Equal(@"C:\Users\me\My Docs\x.txt", link.Target);
        }

        [Fact]
        public void CollectLinks_ParenthesizedPath_WithSpace_KeptWhole()
        {
            var link = Assert.Single(ChatTextStyler.CollectLinks("见 (C:\\Users\\me\\My Docs\\x.txt) 说明"));
            Assert.Equal(@"C:\Users\me\My Docs\x.txt", link.Target);
        }

        [Fact]
        public void CollectLinks_Url_StopsAtIllegalChars_AndDropsTrailingPunctuation()
        {
            var links = ChatTextStyler.CollectLinks("见 https://venice.ai/x，另见 https://venice.ai/y.");
            Assert.Equal(2, links.Count);
            Assert.Equal("https://venice.ai/x", links[0].Target);
            Assert.Equal("https://venice.ai/y", links[1].Target);
        }

        [StaFact]
        public void Body_PathFollowedByCommand_DoesNotStyleTheCommand()
        {
            using var box = NewBox();
            string text = @"运行 C:\Users\Xiaoyu\source\repos\ChatFlow status --short 结束";
            box.Text = text;
            ChatTextStyler.ApplyBody(box, text);

            var line = box[0];
            string lineText = box.GetLineText(0);
            Assert.True(HasStyle(line, lineText.IndexOf("ChatFlow", StringComparison.Ordinal), box.SyntaxHighlighter.MdLinkStyle),
                "路径本体未着色");
            Assert.False(HasStyle(line, lineText.IndexOf("status", StringComparison.Ordinal), box.SyntaxHighlighter.MdLinkStyle),
                "尾部命令被误判为路径");
            Assert.False(HasStyle(line, lineText.IndexOf("--short", StringComparison.Ordinal), box.SyntaxHighlighter.MdLinkStyle),
                "尾部参数被误判为路径");
        }

        [StaFact]
        public void Body_FencedPathWithSpace_IsStyledWithoutTheFence()
        {
            using var box = NewBox();
            string text = "见 \"C:\\Users\\me\\My Docs\" 里";
            box.Text = text;
            ChatTextStyler.ApplyBody(box, text);

            var line = box[0];
            string lineText = box.GetLineText(0);
            Assert.True(HasStyle(line, lineText.IndexOf("My Docs", StringComparison.Ordinal), box.SyntaxHighlighter.MdLinkStyle),
                "围栏内带空格的路径未着色");
            Assert.False(HasStyle(line, lineText.IndexOf('"'), box.SyntaxHighlighter.MdLinkStyle), "引号不应算作路径");
        }

        [Fact]
        public void CollectLinks_Mixed_SortedByStartOffset()
        {
            string text = "图 J:/a.png 与页 https://venice.ai/doc";
            var links = ChatTextStyler.CollectLinks(text);

            Assert.Equal(2, links.Count);
            Assert.Equal(ChatTextStyler.ChatLinkKind.ImageFile, links[0].Kind);
            Assert.Equal(ChatTextStyler.ChatLinkKind.Url, links[1].Kind);
            Assert.True(links[0].Start < links[1].Start);
            Assert.Equal("J:/a.png", text.Substring(links[0].Start, links[0].Length));
            Assert.Equal("https://venice.ai/doc", text.Substring(links[1].Start, links[1].Length));
        }

        [Fact]
        public void LinkAt_CoversInterior_ButNotEdges()
        {
            string text = "看图 J:/a.png 结束";
            var links = ChatTextStyler.CollectLinks(text);
            int at = text.IndexOf("J:/", StringComparison.Ordinal);

            Assert.Equal("J:/a.png", ChatTextStyler.LinkAt(links, at)?.Target);
            Assert.Equal("J:/a.png", ChatTextStyler.LinkAt(links, at + 4)?.Target);
            Assert.Null(ChatTextStyler.LinkAt(links, at - 1));
            Assert.Null(ChatTextStyler.LinkAt(links, at + "J:/a.png".Length));
            Assert.Null(ChatTextStyler.LinkAt(links, -1));   // FCTB 越界点（PointToPosition 返回 -1）
            Assert.Null(ChatTextStyler.LinkAt(null, 3));
        }
        [StaFact]
        public void Body_PopulatesMarkdownLinks_OnRealBox()
        {
            using var box = NewBox();
            string text = "结果图：J:/My God/x.png 已保存；见 https://venice.ai/doc";
            box.Text = text;
            ChatTextStyler.ApplyBody(box, text);

            var links = box.MarkdownLinks;
            Assert.Equal(2, links.Count);
            var (img, url) = (links[0], links[1]);
            Assert.Equal(MarkdownLinkKind.LocalFile, img.Kind);
            Assert.Equal("J:/My God/x.png", text.Substring(img.Start, img.Length));
            Assert.Equal(MarkdownLinkKind.Url, url.Kind);
            Assert.Equal("https://venice.ai/doc", text.Substring(url.Start, url.Length));
        }

        [Fact]
        public void ExtractPromptText_NegativeInsideBracketBlock_AppearsOnce()
        {
            string text = "[zh: 1girl, solo\n负面提示词：lowres, bad hands\n:zh]";

            Assert.Equal(text, ChatTextStyler.ExtractPromptText(text));
        }

        [Fact]
        public void ExtractPromptText_NegativeAfterBracketBlock_IsIncludedOnce()
        {
            string text = "[zh: 1girl, solo\n:zh]\n负面提示词：lowres, bad hands";

            Assert.Equal(text, ChatTextStyler.ExtractPromptText(text));
        }

        [StaFact]
        public void Thinking_ManualFoldSurvivesRerender()
        {
            // 思维区重渲染（流式增量到阈值 / 重新展开）会重设文本，必须保住用户手动折叠的块
            using var box = NewBox();
            string text = "先想一下。\n\n```cs\nvar a = 1;\nvar b = 2;\nvar c = 3;\n```\n\n再看结论";
            box.Text = text;
            ChatTextStyler.ApplyThinking(box, text);
            Assert.True(ChatTextStyler.IsFoldStart(box, 2), "围栏代码块应可折叠");
            Assert.Equal(VisibleState.Visible, box.GetVisibleState(2));

            box.CollapseFoldingBlock(2);   // 用户手动折叠
            Assert.Equal(VisibleState.StartOfHiddenBlock, box.GetVisibleState(2));

            var folds = ChatTextStyler.CaptureFolds(box);
            string grown = text + "\n\n继续想……";
            box.Text = grown;              // 改文本：标记与可见状态一起丢
            ChatTextStyler.ApplyThinking(box, grown, folds);

            Assert.Equal(VisibleState.StartOfHiddenBlock, box.GetVisibleState(2));
            Assert.Equal(VisibleState.Hidden, box.GetVisibleState(3));
        }

        [StaFact]
        public void Body_ManualExpandSurvivesRerender()
        {
            // 默认收起的块被用户手动展开后，重渲染不能再收回去
            using var box = NewBox();
            string text = "前文\n```json\n{\n  \"a\": 1,\n  \"b\": 2\n}\n```\n后文";
            box.Text = text;
            ChatTextStyler.ApplyBody(box, text);
            Assert.Equal(VisibleState.StartOfHiddenBlock, box.GetVisibleState(1));

            box.ExpandFoldedBlock(1);      // 用户手动展开
            Assert.Equal(VisibleState.Visible, box.GetVisibleState(1));

            var folds = ChatTextStyler.CaptureFolds(box);
            string grown = text + "\n补一句";
            box.Text = grown;
            ChatTextStyler.ApplyBody(box, grown, false, folds);

            Assert.Equal(VisibleState.Visible, box.GetVisibleState(1));
            Assert.Equal(VisibleState.Visible, box.GetVisibleState(2));
        }

        /// <summary>崩溃回归：冷加载 markdown 代码块路径裸调 CollapseFoldingBlock(0)，在无折叠标记时
        /// 抛 ArgumentOutOfRangeException(iLine)，把 WinForms UI 线程炸掉（11-29/11-30 多次「未处理界面异常」）。
        /// 修复后改走守卫式 TryCollapse：无标记/行号越界一律静默跳过，不抛异常、不影响文本显示。</summary>
        [StaFact]
        public void TryCollapse_NoMarker_DoesNotThrow()
        {
            // 无折叠标记的普通代码文本：TryCollapse 必须静默跳过
            using var box = NewBox();
            box.Text = "line1\nline2\nline3\nline4\nline5\nline6";
            var ex = Record.Exception(() => ChatTextStyler.TryCollapse(box, 0));
            Assert.Null(ex);
            Assert.Equal(VisibleState.Visible, box.GetVisibleState(0));

            // 行号越界同样静默
            var ex2 = Record.Exception(() => ChatTextStyler.TryCollapse(box, 999));
            Assert.Null(ex2);

            // 有标记时正常收起（行为保持）
            using var fenced = NewBox();
            string text = "前文\n```json\n{\n  \"a\": 1,\n  \"b\": 2\n}\n```\n后文";
            fenced.Text = text;
            ChatTextStyler.ApplyBody(fenced, text);
            Assert.Equal(VisibleState.StartOfHiddenBlock, fenced.GetVisibleState(1));
            var ex3 = Record.Exception(() => ChatTextStyler.TryCollapse(fenced, 1));
            Assert.Null(ex3);
            Assert.Equal(VisibleState.StartOfHiddenBlock, fenced.GetVisibleState(1));
        }
    }
}
