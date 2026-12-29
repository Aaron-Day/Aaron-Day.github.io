using System.Text.Json;
using Microsoft.Playwright;
using MovieLibrary.Web.A11y.Harness;
using Xunit.Abstractions;

namespace MovieLibrary.Web.A11y;

/// <summary>
/// Where focus goes on a record page after a press that destroys the control that was pressed: removing a
/// chip, and adding the title to a list from the panel.
/// </summary>
/// <remarks>
/// <b>This is the half bUnit cannot see.</b> bUnit answers <c>ElementReference.FocusAsync</c> with a
/// recorded call and re-parses the markup, so it can say which element was asked for but not that the
/// browser ended up there, nor that the paragraph focused after the last chip paints a ring.
/// <para>
/// The state is SEEDED into <c>localStorage</c> before boot, not made through the page: the make-and-add
/// press files the new list into the list it just made, so the title is in it and the panel has nothing
/// to offer, which would leave every Add row below with no button to press. Assertions use
/// <c>Expect(...).ToBeFocusedAsync()</c>, which retries, because Playwright's click returns before the
/// WebAssembly handler, the render and the focus move have finished.
/// </para>
/// <para>
/// <b>And the two rows that measure the reveal belong here rather than in a file of their own</b>, for
/// the reason Harness/Scripts.cs gives about one measurement written out twice: the seeding above is
/// what they need, and a second copy of it is how two readings of one state come to disagree. The
/// reveal's hardest state is this class's own subject anyway -- where ListChoices sends focus after a MOUSE
/// press, which is the one arrival that matches no keyboard heuristic.
/// </para>
/// </remarks>
[Collection(BrowserCollection.Name)]
public class ListChoicesFocusTests(BrowserGate gate, ITestOutputHelper output)
{
    /// <summary>Opens the film page with three lists, the film being in the ones named.</summary>
    private Task<PageSession> WithTitleInAsync(params string[] ids) =>
        WithTitleInAsync(coarsePointer: false, ids);

    /// <summary>
    /// The same, with the pointer the context should have. SEPARATE OVERLOAD AND NOT ONE METHOD, because
    /// `params` has to be last: a leading bool would stop `WithTitleInAsync("l1", "l2")` compiling at all
    /// four of the rows already written against it.
    /// </summary>
    private async Task<PageSession> WithTitleInAsync(bool coarsePointer, string[] ids)
    {
        var key = Catalog.FirstKey;
        var document = "{\"v\":1,\"lists\":[{\"id\":\"l1\",\"name\":\"Christmas\"},"
            + "{\"id\":\"l2\",\"name\":\"Rainy Sunday\"},{\"id\":\"l3\",\"name\":\"Rewatch\"}],"
            + "\"films\":{\"" + key + "\":{\"i\":1,\"lists\":[" + string.Join(",", ids.Select(i => "\"" + i + "\"")) + "]}}}";

        var session = await gate.OpenAsync(coarsePointer: coarsePointer);

        await session.Page.Context.AddInitScriptAsync(
            "if (!localStorage.getItem('movieLibrary.preferences.v1')) localStorage.setItem('movieLibrary.preferences.v1', "
            + JsonSerializer.Serialize(document) + ");");

        await session.GotoAsync(Site.FilmUrl);
        await session.SubjectAsync();

        return session;
    }

    private static ILocator Named(PageSession session, string name) =>
        session.Page.GetByRole(AriaRole.Button, new PageGetByRoleOptions { Name = name, Exact = true });

    private static Task OpenPanelAsync(PageSession session) => session.Page.Locator("button.list-add").ClickAsync();

    /// <summary>Moment 1: the remove button that takes the pressed one's place, not the disclosure.</summary>
    [BrowserFact]
    public async Task RemovingOneOfTwoChipsFocusesTheOtherChipsRemoveButton()
    {
        await using var session = await WithTitleInAsync("l1", "l2");

        await Named(session, "Remove from Christmas").ClickAsync();

        await Assertions.Expect(Named(session, "Remove from Rainy Sunday")).ToBeFocusedAsync();
        Assert.Equal(1, await session.Page.Locator("button.list-chip-remove").CountAsync());
    }

    /// <summary>
    /// Moment 2: the last chip, by KEYBOARD, so the paragraph it lands on must paint a ring. The paragraph is
    /// not a tab stop, so the walk in FocusVisibleTests never reaches it.
    /// </summary>
    [BrowserFact]
    public async Task RemovingTheLastChipFocusesTheNotInAnyListParagraphAndItPaintsARing()
    {
        await using var session = await WithTitleInAsync("l1");

        await Named(session, "Remove from Christmas").FocusAsync();
        await session.Page.Keyboard.PressAsync("Enter");

        await Assertions.Expect(session.Page.Locator("p.list-chips-none")).ToBeFocusedAsync();

        var ring = await session.Page.EvaluateAsync<string[]>(Scripts.FocusRing);
        output.WriteLine(string.Join(" | ", ring));

        // THREE LEGS AND NOT TWO. ring[3] is outlineColor, and without it `outline: 3px solid transparent`
        // keeps this row green while drawing nothing -- the same fully transparent ring FocusVisibleTests
        // treats as invisible, read through the one list both tests now share. This paragraph is not a tab
        // stop, so this row is its ONLY ring coverage in the gate: a leg missing here is not caught anywhere.
        Assert.True(
            ring[1] != "none" && ring[2] != "0px" && !Scripts.InvisibleRingColours.Contains(ring[3]),
            "The paragraph focused after the last chip was removed paints no visible outline: "
            + string.Join(" | ", ring)
            + ". It is not a tab stop, so no other test in the gate would notice.");
    }

    /// <summary>Moment 4: the add button standing where the pressed one stood, with the panel still open.</summary>
    [BrowserFact]
    public async Task AddingWithOtherListsLeftFocusesTheNextAddButtonAndKeepsThePanelOpen()
    {
        await using var session = await WithTitleInAsync("l1");
        await OpenPanelAsync(session);

        await Named(session, "Add to Rainy Sunday").ClickAsync();

        await Assertions.Expect(Named(session, "Add to Rewatch")).ToBeFocusedAsync();
        Assert.Equal("true", await session.Page.Locator("button.list-add").GetAttributeAsync("aria-expanded"));
    }

    /// <summary>Moment 4, second half: nothing left to add, so the name box, the one thing left to do.</summary>
    [BrowserFact]
    public async Task AddingTheLastAddableListFocusesTheNameBox()
    {
        await using var session = await WithTitleInAsync("l1", "l2");
        await OpenPanelAsync(session);

        await Named(session, "Add to Rewatch").ClickAsync();

        await Assertions.Expect(session.Page.Locator("input.list-name")).ToBeFocusedAsync();
        Assert.Equal("true", await session.Page.Locator("button.list-add").GetAttributeAsync("aria-expanded"));
    }

    // Local rather than in Scripts.cs: one property of one element, one caller class.
    private static Task<string> Opacity(ILocator l) =>
        l.EvaluateAsync<string>("e => getComputedStyle(e).opacity");

    /// <remarks>
    /// With a pointer that can hover, the x is painted only while the chip is under it or while the button
    /// has focus -- the owner's choice, and the heart's pattern with one deliberate difference, which is
    /// the fourth assertion here. opacity and never visibility: the control stays focusable and in the
    /// accessibility tree at rest, which is what keeps a keyboard reader able to reach something a mouse
    /// user cannot see yet, and the BOX is the same in both states, which is what keeps the reveal from
    /// reflowing the chip's text under the pointer that asked for it.
    /// </remarks>
    [BrowserFact]
    public async Task WithAMouseTheRemoveControlIsPaintedOnHoverAndOnFocus()
    {
        await using var session = await WithTitleInAsync("l1");

        var remove = session.Page.Locator("button.list-chip-remove").First;

        Assert.Equal("0", await Opacity(remove));

        var resting = await remove.BoundingBoxAsync();

        // THE CHIP REVEALS IT, so the hover goes on the NAME and not on the item: the item's centre lands
        // inside the name today only because "Christmas" is wider than half the button, and a one-word
        // list would put it inside the button -- where this assertion would pass for a rule keyed off
        // .list-chip-remove:hover, which is the rule it exists to tell apart.
        await session.Page.Locator("ul.list-chips > li span.list-chip-name").First.HoverAsync();
        Assert.Equal("1", await Opacity(remove));

        // AND ONLY PAINT MOVED. The reveal owes the chip its layout back: a width, a margin or a padding
        // would reflow the name and move the row out from under the pointer, and .list-chip-remove's own
        // comment promises the hit box is unchanged at rest.
        var revealed = await remove.BoundingBoxAsync();

        Assert.Equal(resting!.Width, revealed!.Width, 1);
        Assert.Equal(resting.Height, revealed.Height, 1);
        Assert.True(resting.Width >= 44 && resting.Height >= 44,
            $"The remove control is {resting.Width}x{resting.Height} at rest, under the 44x44 --touch asks "
            + "for: the hide gave back the hit box as well as the glyph.");

        // A REAL MOUSE PRESS, AND IT IS WHAT MAKES THE FOCUS ASSERTION BELOW DISCRIMINATE AT ALL. This was
        // MEASURED and not reasoned: with only a hover and a Mouse.MoveAsync ahead of it, a scripted
        // FocusAsync STILL matches :focus-visible in Blink -- a pointer MOVE does not set the modality --
        // and this row passed unchanged when the stylesheet was flipped to :focus-visible, which means it
        // was not testing the choice its own name rests on. A PRESS does set it. The target is the name
        // span, which is inert, so this presses the mouse without activating anything.
        await session.Page.Locator("ul.list-chips > li span.list-chip-name").First.ClickAsync();

        // THE POINTER LEAVES, AND IT IS MEASURED AND NOT ASSUMED. 0,0 is the shell's top-left corner, far
        // from the poster column -- but a focus move can scroll, so the assertion is what proves the chip
        // is no longer hovered. Without it the focus assertion below could be passing on the hover rule.
        await session.Page.Mouse.MoveAsync(0, 0);
        Assert.Equal("0", await Opacity(remove));

        // FOCUS AFTER A MOUSE PRESS, WHICH IS LISTCHOICES' OWN MOUSE PATH AND IS WHY THIS ROW WANTS :focus.
        // The last interaction was a pointer press, so this scripted arrival matches no :focus-visible
        // heuristic -- exactly the state a removal leaves when the component sends focus to a NEIGHBOURING
        // chip's remove button. Under :focus-visible the reader would be left on a control painting
        // nothing, with no ring either, because opacity composites the outline with the element. Flipping
        // the stylesheet to :focus-visible fails this row, and that is what says so.
        await remove.FocusAsync();
        Assert.Equal("1", await Opacity(remove));

        // AND THE KEYBOARD ARRIVAL, which is the other route and the one SC 2.1.1 turns on. Asserted by
        // name, because a round trip that landed somewhere else would otherwise report as an opacity
        // failure and send the next reader to the stylesheet.
        await session.Page.Keyboard.PressAsync("Shift+Tab");
        await session.Page.Keyboard.PressAsync("Tab");

        await Assertions.Expect(remove).ToBeFocusedAsync();
        Assert.Equal("1", await Opacity(remove));
    }

    /// <remarks>
    /// And a finger gets it back, which is not the question above: a machine with both a mouse and a
    /// touchscreen matches hover: hover, so that block hides a control no tap can reveal. The CONTEXT is
    /// this row's real subject and is asserted rather than assumed -- a context reporting hover: none is a
    /// phone, the hide never applies there, and every assertion below would pass with the
    /// @media (any-pointer: coarse) block deleted.
    /// </remarks>
    [BrowserFact]
    public async Task WithAFingerTheRemoveControlIsPaintedAtRest()
    {
        await using var session = await WithTitleInAsync(coarsePointer: true, ["l1"]);

        var media = await session.Page.EvaluateAsync<bool[]>(Scripts.PointerFacts);

        Assert.True(media[0],
            "This context does not match (hover: hover), so the hide under test never applies and this row "
            + "cannot see the coarse-pointer restore at all: it would pass with that block deleted. The "
            + "subject is a touchscreen LAPTOP, not a phone. Neither HasTouch nor IsMobile can give that "
            + "machine -- both report hover: none -- which is how this assertion comes to be true for "
            + "nothing. See BrowserGate.CoarseBrowserAsync.");

        Assert.True(media[1],
            "This context does not match (any-pointer: coarse), so the restore is not in force. The "
            + "pointer features come from a launch flag read once at startup, not from a context option "
            + "or CDP media emulation, neither of which can set them. See "
            + "BrowserGate.CoarseBrowserAsync.");

        var remove = session.Page.Locator("button.list-chip-remove").First;

        Assert.Equal("1", await Opacity(remove));

        var box = await remove.BoundingBoxAsync();

        Assert.True(
            box!.Width >= 44 && box.Height >= 44,
            $"The remove control is {box.Width}x{box.Height}, under the 44x44 --touch asks for.");
    }
}
