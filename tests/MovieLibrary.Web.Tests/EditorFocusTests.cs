using Microsoft.AspNetCore.Components;
using Microsoft.JSInterop;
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
    /// escaped all four. The shape that would do it is in the editor already: <c>RecordForm.Slot(id)</c>
    /// CREATES a <c>RefSlot</c> on demand when the id is unknown, a fresh one holds a default
    /// <see cref="ElementReference"/>, and <c>FocusFirstProblemAsync</c> hands
    /// <c>Slot(IdFor(slug)).Element</c> straight to the filter for whichever field reports a problem --
    /// iterating <c>Groups</c> and <c>Draft.Extras</c> and not the rendered tree. <b>What is verified is
    /// that mechanism, not a reachable state that reaches it:</b> nobody has shown a render in which
    /// <c>ProblemFor</c> is non-null while that field's input is absent, and the <c>!Editable</c> branch
    /// that renders fields as prose is the candidate nobody has traced. Recorded at that strength on
    /// purpose -- the filter is the right shape for a path the code allows, which is a different and weaker
    /// claim than a bug nobody has triggered. The first assertion pins the premise, so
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

    [Fact]
    public async Task TheWiderGuardPassesTheBaseKeepersAndTheExtrasAndDoesNotMutateKeepers()
    {
        var before = EditorFocus.Keepers.ToArray();
        var js = new Recorder(answer: true);

        Assert.True(await EditorFocus.IfUnmovedFrom(js, default, ".record-lookup-control"));

        Assert.Equal("movieLibrary.focusIfUnmoved", js.Identifier);
        Assert.Equal(new[] { "#main-content", "#app h1", ".record-lookup-control" }, (string[])js.Args![1]!);
        Assert.Equal(before, EditorFocus.Keepers);   // the shared array is untouched
    }

    /// <remarks>
    /// Records the one interop call a test makes and answers with a fixed value. Shaped like
    /// <c>PreferenceFileTests.RefusingRuntime</c>: both overloads delegate to the cancellable one, and the
    /// arguments are kept so a test can assert on what the browser was actually sent.
    /// </remarks>
    private sealed class Recorder(bool answer) : IJSRuntime
    {
        public string? Identifier { get; private set; }

        public object?[]? Args { get; private set; }

        public ValueTask<TValue> InvokeAsync<TValue>(string identifier, object?[]? args) =>
            InvokeAsync<TValue>(identifier, CancellationToken.None, args);

        public ValueTask<TValue> InvokeAsync<TValue>(
            string identifier, CancellationToken cancellationToken, object?[]? args)
        {
            Identifier = identifier;
            Args = args;

            return new ValueTask<TValue>((TValue)(object)answer);
        }
    }
}
