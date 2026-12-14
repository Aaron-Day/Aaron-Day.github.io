using Microsoft.AspNetCore.Components;
using MovieLibrary.Web.Services;

namespace MovieLibrary.Web.Tests;

/// <summary>What <see cref="PageFocus"/> swallows, and the one exception it must swallow that interop never throws.</summary>
public class PageFocusTests
{
    /// <remarks>
    /// <b>The thrown exception is produced by the framework, not faked.</b> <c>ElementReference.FocusAsync</c>
    /// on a DEFAULT reference -- one whose <c>@ref</c> never bound because the element was not rendered --
    /// throws <see cref="InvalidOperationException"/> synchronously, in C#, before any interop. That does not
    /// depend on a renderer or on bUnit's answer to <c>FocusAsync</c> (which is a no-op): the reference has
    /// no context to find a runtime through. The first assertion pins that premise, so if a framework
    /// upgrade stops throwing it, this fails there and names the reason instead of passing for ever on the
    /// second. Without <c>InvalidOperationException</c> in <c>Move</c>'s filter, the second assertion sees
    /// the exception escape -- which in the page is <c>#blazor-error-ui</c>.
    /// </remarks>
    [Fact]
    public async Task AReferenceThatNeverBoundIsSwallowedAndReportedAsNotMoved()
    {
        await Assert.ThrowsAsync<InvalidOperationException>(async () => await default(ElementReference).FocusAsync());

        Assert.False(await PageFocus.Outright(default));
    }
}
