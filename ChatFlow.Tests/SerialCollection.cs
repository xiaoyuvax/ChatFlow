using Xunit;

namespace ChatFlow.Tests
{
    /// <summary>
    /// 控件级用例共享进程级静态 UI 状态（ChatTheme.Current、ChatTextStyler 样式、FCTB 渲染缓存）：
    /// 全量连跑时与其它并行的控件用例互相污染（实测 ChatToolFlashTests.FlashSlot_StaysInPlace_AfterToolFinishes
    /// 偶发读到前序用例残留的正文，单独跑通过；连跑时失败集合随机）。带此集合名的用例彼此串行，
    /// 且不与任何其它集合并行（同 OpenLoop.Service.Tests/SerialCollection.cs 的 chat-index 做法）。
    /// </summary>
    [CollectionDefinition("ThemeState", DisableParallelization = true)]
    public sealed class ThemeStateCollection
    {
    }
}
