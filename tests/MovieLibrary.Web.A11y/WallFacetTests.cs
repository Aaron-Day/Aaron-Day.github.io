using Microsoft.Playwright;
using MovieLibrary.Web.A11y.Harness;
using Xunit.Abstractions;

namespace MovieLibrary.Web.A11y;

/// <summary>
/// The owner's own two facets on the two walls, in a real browser.
/// </summary>
/// <remarks>
/// <b>What this adds to the bUnit suite, which pins every sentence and every write already.</b> Three
/// things only a browser has: <c>ElementReference.FocusAsync</c>, which bUnit answers with a no-op, so the
/// move onto the sentence a filter leaves is unobserved there; the ADDRESS, which has to survive a real
/// reload for a filtered wall to be a thing he can link to; and axe, over a state that exists only after
/// a press -- a wall with no tiles on it, a panel above it, and a paragraph holding focus.
/// <para>
/// The list is MADE THROUGH THE LISTS PAGE rather than seeded into storage, as the gate's lists tests do:
/// the picker appears only where this browser holds a list, so the write path has to run in the browser it
/// ships in for the control to exist at all.
/// </para>
/// </remarks>
[Collection(BrowserCollection.Name)]
public class WallFacetTests(BrowserGate gate, ITestOutputHelper output)
{
    private const string Made = "Rewatch";

    /// <summary>The sentence a wall shows when Favorites only is the only thing narrowing it.</summary>
    private const string NoFavorites = "You have not marked any favorites yet.";

    /// <summary>And when one list is.</summary>
    private const string EmptyList = "This list has nothing in it yet.";

    private static ILocator Star(PageSession session) =>
        session.Page.GetByRole(AriaRole.Checkbox, new PageGetByRoleOptions { Name = "Favorites only" });

    private static ILocator Picker(PageSession session) =>
        session.Page.GetByRole(AriaRole.Combobox, new PageGetByRoleOptions { Name = "List" });

    /// <summary>Opens the lists page, makes one list, and leaves the session on whichever wall is asked for.</summary>
    private async Task<PageSession> WithOneListAsync(string wall)
    {
        var session = await gate.OpenAsync();

        await session.GotoAsync("/lists");
        await session.BootedAsync();

        await session.Page.Locator("#new-list-name").FillAsync(Made);
        await session.Page.GetByRole(AriaRole.Button, new PageGetByRoleOptions { Name = "Make this list" })
            .ClickAsync();

        // The row is the evidence the write reached this browser's own storage.
        await session.Page.Locator("ul.list-rows > li").First.WaitForAsync();

        await session.GotoAsync(wall);
        await Picker(session).WaitForAsync();

        return session;
    }

    /// <remarks>
    /// <b>ARRIVING at a wall the filter leaves empty, which is the state the focus move is really for.</b>
    /// FocusOnNavigate has put focus on the h1, which <c>PageFocus.IfUnmoved</c> counts as the page's own
    /// rather than the reader's, so it moves on to the sentence -- and because a paragraph is read aloud as
    /// it takes focus THAT MOVE IS THE ANNOUNCEMENT: the polite region is left empty rather than saying
    /// the same words a second time.
    /// <para>
    /// <b>MEASURED, and the reason this test arrives rather than clicking the checkbox:</b> a click leaves
    /// focus ON the checkbox, which is the reader's own and which the helper therefore refuses to take --
    /// "left focus at input [] instead of on the sentence", which is the rule working. A browser cannot
    /// reach the lost-focus case by pressing the facet at all: the pager is the only control the filter
    /// removes from under a reader, and arriving is the state with the same shape. The twin where the
    /// helper declines and the sentence is SPOKEN instead is a bUnit test, because only a test double can
    /// make the helper answer no.
    /// </para>
    /// <para>
    /// And the sentence is the one that is true of this state. "No movies match these filters." would send
    /// him to untick the only thing he did.
    /// </para>
    /// </remarks>
    [BrowserFact]
    public async Task ArrivingAtFavoritesOnlyOnAnUnstarredLibraryTakesFocusToItsOwnSentenceAndIsClean()
    {
        await using var session = await gate.OpenAsync();
        await session.GotoAsync("/?fav=only");
        await session.BootedAsync();

        var sentence = session.Page.Locator(".no-match p");
        await sentence.WaitForAsync();

        Assert.Equal(NoFavorites, (await sentence.InnerTextAsync()).Trim());
        Assert.Equal(0, await session.Page.Locator("ul.grid").CountAsync());
        Assert.True(await Star(session).IsCheckedAsync());   // a facet in force shows in its own control

        var holdsFocus = await session.Page.EvaluateAsync<bool>(
            "() => document.activeElement === document.querySelector(\".no-match p\")");

        Assert.True(holdsFocus,
            "Arriving at a wall the filter leaves empty left focus at "
            + await session.FocusedDescriptionAsync() + " instead of on the sentence. The grid and the "
            + "pager are not rendered at all in this state, so focus is still on the h1 the router put it "
            + "on and the reader is told nothing about why the wall is bare.");

        // The region stays EMPTY: the paragraph focus landed on is read as it takes focus, and sending
        // the same words to #status-announcer would say them twice.
        Assert.Equal(string.Empty, (await session.Page.Locator("#status-announcer").InnerTextAsync()).Trim());

        // The rules this state has to have had a subject for: the panel's own controls still carry their
        // names and their targets with the wall gone, and the one button left is "Clear all filters".
        var scan = await AxeScan.OfAsync(session.Page, "the movies wall, Favorites only and nothing to show", output);
        scan.MustBeClean(["button-name", "label", "target-size", "listitem"]);
    }

    /// <remarks>
    /// <b>A filtered wall has to be a thing he can link to and reload onto</b>, which is the whole reason
    /// the facet is in the address rather than in a field. bUnit cannot see this: its navigation manager is
    /// a test double and nothing is ever re-fetched.
    /// </remarks>
    [BrowserFact]
    public async Task AFilteredWallComesBackFilteredAfterARealReload()
    {
        await using var session = await gate.OpenAsync();
        await session.GotoAsync("/tv");
        await session.Page.Locator("ul.grid > li").First.WaitForAsync();

        await Star(session).CheckAsync();
        await session.Page.Locator(".no-match p").WaitForAsync();

        Assert.Contains("fav=only", session.Page.Url, StringComparison.Ordinal);

        await session.Page.ReloadAsync();
        await session.BootedAsync();

        // Filtered again, from the address alone, and the control SHOWS it: a facet in force whose own
        // control reads unticked is a wall the reader cannot widen.
        await session.Page.Locator(".no-match p").WaitForAsync();
        Assert.True(await Star(session).IsCheckedAsync());
    }

    /// <remarks>
    /// <b>SC 3.2.4 Consistent Identification is a claim about two pages at once</b>, so it is asserted
    /// across both walls in one test: the same control, found by the same role and the same name, on
    /// <c>/</c> and on <c>/tv</c>. Found BY ROLE AND NAME rather than by selector, because that is the
    /// assertion -- <c>GetByRole</c> finds nothing if the name does not resolve, however right the markup
    /// looks.
    /// </remarks>
    [BrowserTheory]
    [InlineData("/")]
    [InlineData("/tv")]
    public async Task TheListPickerIsTheSameControlOnBothWallsAndTheStateIsClean(string wall)
    {
        await using var session = await WithOneListAsync(wall);

        // "Any list" first and named, never an empty option, which reads as a list with no name.
        Assert.Equal(new[] { "Any list", Made }, await Picker(session).Locator("option").AllInnerTextsAsync());
        Assert.False(await Star(session).IsCheckedAsync());   // and the star is beside it, on both walls

        await Picker(session).SelectOptionAsync(new SelectOptionValue { Label = Made });

        var sentence = session.Page.Locator(".no-match p");
        await sentence.WaitForAsync();
        Assert.Equal(EmptyList, (await sentence.InnerTextAsync()).Trim());
        Assert.Contains("list=", session.Page.Url, StringComparison.Ordinal);

        // target-size over a select and a wrapped checkbox side by side, and label over both: the select
        // is the one control in this panel reached by a visible label[for], so a broken id would show up
        // here as a control with no name rather than as a layout that looks right.
        var scan = await AxeScan.OfAsync(session.Page, $"{wall}, one list chosen and nothing in it", output);
        scan.MustBeClean(["button-name", "label", "target-size", "listitem", "select-name"]);
    }

    /// <remarks>
    /// The button is removed by the very change it makes, so focus would fall to the body, and
    /// <c>ElementReference.FocusAsync</c> is a no-op in bUnit -- the move is unobserved anywhere but here.
    /// <para>
    /// <b>ASSERTED ACROSS BOTH WALLS IN ONE TEST, which is SC 3.2.4 Consistent Identification again</b>:
    /// the same press on either wall has to land on the same control, found by the same selector. It read
    /// "...OnTheSeriesWallPutsFocusOnTheCheckbox" while the series wall had no search box and
    /// <c>FacetPanel.FocusFirstAsync</c> had to fall back to the Favorites checkbox there; the owner asked
    /// on 2026-12-01 that the two panels stop differing, so that wall has a search box now and the
    /// fallback is gone. If a panel ever loses its search box again, this fails on that wall alone and
    /// names it.
    /// </para>
    /// </remarks>
    [BrowserTheory]
    [InlineData("/")]
    [InlineData("/tv")]
    public async Task ClearAllFiltersPutsFocusOnTheSearchBoxOnEitherWall(string wall)
    {
        await using var session = await gate.OpenAsync();
        await session.GotoAsync($"{wall}?fav=only");
        await session.BootedAsync();

        await session.Page.GetByRole(AriaRole.Button, new PageGetByRoleOptions { Name = "Clear all filters" })
            .ClickAsync();

        await session.Page.Locator("ul.grid > li").First.WaitForAsync();

        var holdsFocus = await session.Page.EvaluateAsync<bool>(
            "() => document.activeElement === document.querySelector(\"#q\")");

        Assert.True(holdsFocus,
            $"Clearing the filters on {wall} left focus at " + await session.FocusedDescriptionAsync()
            + " instead of on the search box, which is the panel's first control. The button that was "
            + "pressed is removed by the press, so there is nothing for focus to stay on.");

        Assert.False(await Star(session).IsCheckedAsync());
    }
}
