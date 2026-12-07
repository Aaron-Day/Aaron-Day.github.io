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
/// </remarks>
[Collection(BrowserCollection.Name)]
public class ListChoicesFocusTests(BrowserGate gate, ITestOutputHelper output)
{
    /// <summary>Opens the film page with three lists, the film being in the ones named.</summary>
    private async Task<PageSession> WithTitleInAsync(params string[] ids)
    {
        var key = Catalog.FirstKey;
        var document = "{\"v\":1,\"lists\":[{\"id\":\"l1\",\"name\":\"Christmas\"},"
            + "{\"id\":\"l2\",\"name\":\"Rainy Sunday\"},{\"id\":\"l3\",\"name\":\"Rewatch\"}],"
            + "\"films\":{\"" + key + "\":{\"i\":1,\"lists\":[" + string.Join(",", ids.Select(i => "\"" + i + "\"")) + "]}}}";

        var session = await gate.OpenAsync();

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
}
