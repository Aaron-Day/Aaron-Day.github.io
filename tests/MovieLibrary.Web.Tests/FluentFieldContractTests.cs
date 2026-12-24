using Bunit;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.FluentUI.AspNetCore.Components;

namespace MovieLibrary.Web.Tests;

/// <summary>
/// What <see cref="FluentField"/> does to a caller's <c>aria-describedby</c>, pinned because the record
/// form hand-builds a four-id list in a strict order -- the state sentence first, the error last and only
/// while it exists -- and <c>RecordFormTests</c> pins <c>ids[0]</c> to the state id. If a Fluent upgrade
/// ever started setting the attribute itself that list would collapse in silence, and nothing else in this
/// suite looks at it from the library's side.
/// <para>
/// MEASURED IN 5.1.0, in bUnit and again in real Edge on <c>/editor</c> with both of Fluent's sheets live:
/// the CALLER'S attribute wins, untouched, and the hint is left unreferenced. Fluent emits no
/// <c>aria-describedby</c> at render and its <c>lib.module.js</c> adds none at runtime. So Phase 2 may wrap
/// these inputs in a <c>FluentField</c> -- but the hint it renders as <c>&lt;fluent-text slot="message"&gt;</c>
/// is given no id at all, so a hint passed as <c>Message</c> is invisible to a screen reader unless the
/// caller gives it an id and appends that id to the list itself.
/// </para>
/// </summary>
public sealed class FluentFieldContractTests
{
    private static BunitContext Context()
    {
        var context = new BunitContext();
        context.JSInterop.Mode = JSRuntimeMode.Loose;
        context.Services.AddFluentUIComponents();
        return context;
    }

    /// <summary>
    /// One field, one hint, one caller-supplied list of three ids. The three come back in their order and
    /// no fourth appears, which is the whole question: a merge would add the hint's id, and a Fluent win
    /// would replace the list.
    /// </summary>
    [Fact]
    public void TheCallersDescribedBySurvivesAFluentFieldAndTheHintIsNotAddedToIt()
    {
        using var context = Context();

        var cut = context.Render<FluentField>(p => p
            .Add(f => f.Label, "Runtime")
            .Add(f => f.Message, "Minutes, whole number")
            .AddChildContent("<input type=\"text\" id=\"runtime\" aria-describedby=\"a b c\" />"));

        Assert.Equal("a b c", cut.Find("input").GetAttribute("aria-describedby"));

        // And nowhere else either: one attribute in the whole render, on the element the caller put it on.
        Assert.Equal("input", Assert.Single(cut.FindAll("[aria-describedby]")).LocalName);
    }

    /// <summary>
    /// The other half of the same answer, and the part that costs Phase 2 work: the hint has no id, so
    /// there is nothing for a describedby list to name. A caller that wants the hint announced has to
    /// render it itself, or give it an id and append that id.
    /// </summary>
    [Fact]
    public void TheHintFluentRendersCarriesNoIdSoNothingCanReferenceIt()
    {
        using var context = Context();

        var cut = context.Render<FluentField>(p => p
            .Add(f => f.Label, "Runtime")
            .Add(f => f.Message, "Minutes, whole number")
            .AddChildContent("<input type=\"text\" id=\"runtime\" />"));

        var hint = cut.Find("fluent-text[slot=message]");

        Assert.Equal("Minutes, whole number", hint.TextContent);
        Assert.False(hint.HasAttribute("id"));
    }

    /// <summary>
    /// The trap next door, found while answering the question above and worth one assertion of its own.
    /// <c>ForId</c> is written onto the wrapper div Fluent puts round the child content, so giving it the
    /// id the wrapped input already has produces TWO elements with that id -- and <c>label[for]</c> then
    /// resolves to the div, which is not a labelable element, leaving the input with no accessible name.
    /// Measured in Edge: <c>label.control</c> is null with a matching ForId and the input without it.
    /// </summary>
    [Fact]
    public void ForIdLandsOnTheWrapperSoItMustNotRepeatTheWrappedInputsOwnId()
    {
        using var context = Context();

        var cut = context.Render<FluentField>(p => p
            .Add(f => f.Label, "Runtime")
            .Add(f => f.ForId, "runtime")
            .AddChildContent("<input type=\"text\" id=\"runtime\" />"));

        Assert.Equal(2, cut.FindAll("#runtime").Count);
        Assert.Equal("div", cut.FindAll("#runtime")[0].LocalName);
    }
}
