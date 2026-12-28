using Microsoft.Playwright;
using MovieLibrary.Web.A11y.Harness;
using Xunit.Abstractions;

namespace MovieLibrary.Web.A11y;

/// <summary>
/// The Content rating filter group in a real browser: opened, ticked from the address, and filtered.
/// </summary>
/// <remarks>
/// <para>
/// <b>WHY THIS CLASS EXISTS.</b> The group is a <c>details</c> element that is CLOSED by default, and every other
/// scan in this project visits a wall as a reader arrives, so axe, the target-size rule, the contrast rule and the
/// focus-ring walks could not see inside it. Genre and Decade share that gap and it predates the content-rating
/// work; this group is the one whose label text is unbounded and supplied by TMDB (the 35-character
/// <see cref="Catalog.LongToken"/> is in the films offer, because film 3 carries it), so it is the one that
/// needed a browser to look.
/// </para>
/// <para>
/// <b>WHAT IS COVERED:</b> the group opened by a click on its summary on both walls (axe, including target-size and
/// colour contrast over the opened group, the option names a reader is given, and the keyboard focus ring on a
/// checkbox inside it); the group arriving already open from <c>?cert=R</c> and <c>?cert=none</c> with the right box
/// ticked and a wall that holds exactly the titles that match. <b>WHAT IS NOT:</b> a ticked box reached by a click
/// (the address is what carries the state here, and a click is the same write), the two walls at the narrow
/// viewports with the group open, and the series wall with a ticked rating.
/// </para>
/// </remarks>
[Collection(BrowserCollection.Name)]
public class ContentRatingGroupTests(BrowserGate gate, ITestOutputHelper output)
{
    private const string None = "No content rating on TMDB";

    private static readonly string[] Applicable = ["skip-link", "listitem", "label", "target-size"];

    private static ILocator Group(PageSession session) =>
        session.Page.Locator("details.facet-group")
            .Filter(new LocatorFilterOptions { Has = session.Page.Locator("summary", new PageLocatorOptions { HasTextString = "Content rating" }) });

    private static ILocator Box(PageSession session, string name) =>
        session.Page.GetByRole(AriaRole.Checkbox, new PageGetByRoleOptions { Name = name, Exact = true });

    [BrowserTheory]
    [InlineData("/", "R", true)]
    [InlineData("/tv", "TV-MA", false)]
    public async Task TheGroupOpenedByAClickIsCleanAndNamesEveryOption(string wall, string token, bool films)
    {
        await using var session = await gate.OpenAsync();
        await session.GotoAsync(wall);
        await session.GridAsync();

        var group = Group(session);
        Assert.Equal(1, await group.CountAsync());
        Assert.Null(await group.GetAttributeAsync("open"));          // closed on arrival: the state no other scan can see into

        await group.Locator("summary").ClickAsync();
        Assert.NotNull(await group.GetAttributeAsync("open"));

        // The names a reader is given, found by role and name: an option whose label did not resolve finds nothing.
        Assert.Equal(1, await Box(session, token).CountAsync());
        Assert.Equal(1, await Box(session, None).CountAsync());
        if (films) Assert.Equal(1, await Box(session, Catalog.LongToken).CountAsync());   // the 35-character, off-scale option

        var scan = await AxeScan.OfAsync(session.Page, $"{wall}, Content rating group open", output);
        scan.MustBeClean(Applicable);
    }

    /// <remarks>
    /// The focus ring is read after REAL key presses (see FocusVisibleTests for why a script's <c>focus()</c> would
    /// not match <c>:focus-visible</c>): Tab from the summary lands on the first option's checkbox.
    /// </remarks>
    [BrowserTheory]
    [InlineData("/")]
    [InlineData("/tv")]
    public async Task AnOptionInTheOpenGroupPaintsAFocusRingWhenReachedByKeyboard(string wall)
    {
        await using var session = await gate.OpenAsync();
        await session.GotoAsync(wall);
        await session.GridAsync();

        var group = Group(session);
        await group.Locator("summary").FocusAsync();
        await session.Page.Keyboard.PressAsync("Enter");              // a details summary opens on Enter
        Assert.NotNull(await group.GetAttributeAsync("open"));

        await session.Page.Keyboard.PressAsync("Tab");

        var ring = await session.Page.EvaluateAsync<string[]>(Scripts.FocusRing);
        output.WriteLine($"{wall}: {string.Join(" | ", ring)}");

        Assert.StartsWith("input", ring[0], StringComparison.Ordinal);
        Assert.True(await session.Page.EvaluateAsync<bool>("() => document.activeElement.closest('details.facet-group') !== null && document.activeElement.type === 'checkbox'"),
            "Tab from the open group's summary did not land on one of its checkboxes: " + ring[0]);
        Assert.NotEqual("none", ring[1]);
        Assert.DoesNotContain(ring[3], Scripts.InvisibleRingColours);
        Assert.True(double.Parse(ring[2].Replace("px", ""), System.Globalization.CultureInfo.InvariantCulture) >= 2,
            $"{wall}: the focus ring on a rating checkbox is {ring[2]} wide.");
    }

    [BrowserTheory]
    [InlineData("/?cert=R", "R", false)]
    [InlineData("/?cert=none", None, true)]
    public async Task AFilmsWallAddressedAtARatingArrivesOpenTickedAndFiltered(string address, string ticked, bool none)
    {
        await using var session = await gate.OpenAsync();
        await session.GotoAsync(address);

        var matching = none ? Catalog.FilmsCheckedNone() : Catalog.FilmsRated("R");
        var expected = Math.Min(matching, Catalog.PageSize);
        Assert.True(expected > 0, "the fixture has no film in this state, so this test would scan an empty wall");
        await session.GridAsync(expected);

        Assert.NotNull(await Group(session).GetAttributeAsync("open"));      // open on arrival, because a box in it is ticked
        Assert.True(await Box(session, ticked).IsCheckedAsync());

        // The wall holds only what matches: every tile carries the fact, or (for the bucket) none carries one.
        var facts = await session.Page.Locator("ul.grid .tile-cert").CountAsync();
        if (none) Assert.Equal(0, facts);
        else
        {
            Assert.Equal(expected, facts);
            Assert.Equal(expected, await session.Page.Locator("ul.grid .tile-cert").Filter(new LocatorFilterOptions { HasTextString = "Rated R" }).CountAsync());
        }

        var scan = await AxeScan.OfAsync(session.Page, $"the movies wall at {address}", output);
        scan.MustBeClean(Applicable);
    }

    [BrowserTheory]
    [InlineData("/tv?cert=TV-MA", "TV-MA", false)]
    [InlineData("/tv?cert=none", None, true)]
    public async Task ASeriesWallAddressedAtARatingArrivesOpenTickedAndFiltered(string address, string ticked, bool none)
    {
        await using var session = await gate.OpenAsync();
        await session.GotoAsync(address);

        var matching = none ? Catalog.SeriesCheckedNone() : Catalog.SeriesRated("TV-MA");
        var expected = Math.Min(matching, Catalog.PageSize);
        Assert.True(expected > 0, "the fixture has no series in this state, so this test would scan an empty wall");
        await session.GridAsync(expected);

        Assert.NotNull(await Group(session).GetAttributeAsync("open"));
        Assert.True(await Box(session, ticked).IsCheckedAsync());

        var facts = await session.Page.Locator("ul.grid .tile-cert").CountAsync();
        Assert.Equal(none ? 0 : expected, facts);

        var scan = await AxeScan.OfAsync(session.Page, $"the series wall at {address}", output);
        scan.MustBeClean(Applicable);
    }
}
