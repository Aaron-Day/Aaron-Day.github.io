using Microsoft.AspNetCore.Components;
using MovieLibrary.Web.Editor.Services;

namespace MovieLibrary.Web.Tests;

/// <summary>
/// What <see cref="EditorFocus"/> swallows, and the one exception it must swallow that interop never throws.
/// </summary>
public class EditorFocusTests
{
    /// <remarks>
    /// <b>The same rule as <see cref="PageFocusTests"/>, asserted again because this is a SECOND
    /// implementation and nothing but a test makes the two agree.</b> That class states the premise argument
    /// in full -- a default <see cref="ElementReference"/> has no context to find a runtime through, so
    /// <c>FocusAsync</c> throws <see cref="InvalidOperationException"/> synchronously, in C#, before any
    /// interop, which is why an interop-shaped filter misses it. What differs here is only where the escape
    /// surfaces: the editor's own host page reveals its error bar, which carries an assertive role, on a page
    /// that has just done what the visitor asked.
    /// <para>
    /// This test is why the editor's filter has four exceptions and not three. Every one of the four copies
    /// it replaced caught the interop-shaped three alone, so a reference whose <c>@ref</c> never bound
    /// escaped all four. That is not hypothetical here: <c>RecordForm.Slot(id)</c> CREATES a
    /// <c>RefSlot</c> on demand when the id is unknown, and a fresh one holds a default
    /// <see cref="ElementReference"/> -- so <c>FocusFirstProblemAsync</c>, which focuses
    /// <c>Slot(IdFor(slug)).Element</c> for whichever field reports a problem, hands this filter exactly
    /// that reference for a field the current render did not put on screen. The first assertion pins the
    /// premise, so
    /// a framework upgrade that stopped throwing fails HERE and names the reason, rather than leaving the
    /// second assertion passing for ever over a filter that no longer catches anything.
    /// </para>
    /// </remarks>
    [Fact]
    public async Task AReferenceThatNeverBoundIsSwallowedAndReportedAsNotMoved()
    {
        await Assert.ThrowsAsync<InvalidOperationException>(async () => await default(ElementReference).FocusAsync());

        Assert.False(await EditorFocus.Outright(default));
    }
}
