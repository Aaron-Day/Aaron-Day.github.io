using System.Text.Json;
using Bunit;
using Bunit.TestDoubles;
using Microsoft.Extensions.DependencyInjection;
using MovieLibrary.Web.Components;
using MovieLibrary.Web.Models;
using MovieLibrary.Web.Pages;
using MovieLibrary.Web.Services;

namespace MovieLibrary.Web.Tests;

/// <summary>
/// The series wall with the owner's own two facets on it, in the real app at /tv, under the real router and
/// layout. The pure filtering is <c>CatalogFilterTests</c>, the address contract is <c>QueryStateTests</c>
/// and the controls are <c>FacetPanelTests</c>; this file is the WIRING -- that a press reaches the wall,
/// the address and the announcer, and that an address reaches the wall the other way.
/// </summary>
/// <remarks>
/// <b>Deliberately a near-copy of the films wall's own file, and that is the point.</b> SC 3.2.4 Consistent
/// Identification is a claim about two pages at once, so the contracts that make it true are asserted twice
/// -- once per wall -- rather than once over whichever component they happen to share today.
/// </remarks>
public class TvFilterTests : BunitContext
{
    private const string FocusHelper = "movieLibrary.focusIfUnmoved";

    public TvFilterTests() => JSInterop.Mode = JSRuntimeMode.Loose;

    /// <summary>
    /// The four series the shared fixture publishes, in the file's own order, which is NOT title order.
    /// Spelled here so a test can assert the order without reaching into the helper.
    /// </summary>
    private static readonly string[] FileOrder =
        ["The Bureau", "A Doubtful Series", "An Unlisted Series", "A Bare Series"];

    /// <summary>
    /// The Bureau starred, the Bureau and A Bare Series in the list. The keys are the SLUGS the build
    /// wrote, which is what the tiles and the series pages write marks under.
    /// </summary>
    private const string Marks =
        """
        {"v":1,"lists":[{"id":"L1","name":"Rewatch"}],"films":{},
         "series":{"the-bureau":{"i":2309,"fav":true,"lists":["L1"]},
                   "a-bare-series":{"i":881,"lists":["L1"]}}}
        """;

    /// <summary>One list and nothing marked, for the list's own empty state.</summary>
    private const string AnEmptyList =
        """{"v":1,"lists":[{"id":"L1","name":"Rewatch"}],"films":{},"series":{}}""";

    private sealed record Open(IRenderedComponent<MovieLibrary.Web.App> Cut, ManualTimeProvider Clock,
                               BunitNavigationManager Nav);

    /// <param name="cold">
    /// Serve the shows document after a yield, so the page renders once while it is still loading and
    /// announces the loading line. Everything else here is warm on purpose: a page that was Ready on its
    /// first render is the fast path a return visit really takes.
    /// </param>
    private Open Render(string address = "/tv", string? marks = null,
                        CatalogOutcome outcome = CatalogOutcome.Ready, string? shows = null,
                        bool cold = false)
    {
        var (clock, stub) = this.AddAnnouncerAndCatalog(StubCatalog.Json("[]"));
        stub.Serves(StubCatalog.Shows, (shows, cold) switch
        {
            (null, false) => AnnouncerTestExtensions.ShowsResponder(outcome),
            (null, true) => AnnouncerTestExtensions.ShowsAfterYielding(),
            (not null, false) => StubCatalog.Json(shows),
            (not null, true) => StubCatalog.JsonAfterYielding(shows),
        });

        if (marks is not null) Services.GetRequiredService<FakePreferenceStorage>().Json = marks;

        var cut = this.RenderAppAt(address);
        return new Open(cut, clock, Services.GetRequiredService<BunitNavigationManager>());
    }

    private Announcer Spoken() => Services.GetRequiredService<Announcer>();

    private string Status(Open open) => Spoken().StatusText;

    private void Settle(Open open) => open.Clock.Advance(TimeSpan.FromHours(1));

    private static string[] Titles(IRenderedComponent<MovieLibrary.Web.App> cut) =>
        cut.FindAll("ul.grid .tile-title").Select(t => t.TextContent.Trim()).ToArray();

    private static AngleSharp.Dom.IElement Star(IRenderedComponent<MovieLibrary.Web.App> cut) =>
        cut.Find("label.facet-fav input");

    /// <summary>
    /// The pager ABOVE the tiles, which is the one every press in this file uses. There are two of them
    /// now; that the one below does the same thing is PosterGridTests' claim, over the component that
    /// renders both from one fragment.
    /// </summary>
    private const string AbovePager = "nav[aria-label='Pagination, above the titles']";

    private static void Next(IRenderedComponent<MovieLibrary.Web.App> cut) =>
        cut.FindAll(AbovePager + " button").Single(b => b.TextContent.Trim() == "Next").Click();

    private static string PageLabel(IRenderedComponent<MovieLibrary.Web.App> cut) =>
        cut.Find(AbovePager + " span").TextContent.Trim();

    private static AngleSharp.Dom.IElement Picker(IRenderedComponent<MovieLibrary.Web.App> cut) =>
        cut.Find("#page-size");

    private static string Relative(Open open) => open.Nav.ToBaseRelativePath(open.Nav.Uri);

    /// <summary>Series 001 to N as a shows.json, so a wall with a pager on it can exist.</summary>
    private static string Bulk(int count) => JsonSerializer.Serialize(
        Enumerable.Range(1, count).Select(n => new
        {
            i = n, t = $"Series {n:000}", slug = $"series-{n:000}", p = (string?)null, firstYear = 2001,
            ag = "Drama", seasonCount = 1, ownedEpisodes = 1, totalEpisodes = 1, mc = 1.0,
        }));

    // ================================================================ what the page offers

    /// <remarks>
    /// The reading order: the heading, the one-sentence state, the FILTERS, then the count, the pager and
    /// the tiles. The panel sits above the wall rather than beside it, which is the ruling the page records:
    /// two controls read better over the thing they filter than as a column of two beside sixty tiles.
    /// </remarks>
    [Fact]
    public void TheReadyPageOffersTheFiltersBetweenTheStateAndTheCount()
    {
        var open = Render(marks: Marks);
        var root = MarkupRules.Parse(open.Cut.Markup);

        var order = root.QuerySelectorAll("h1, .tv-state, search, p.count, nav.pager, ul.grid")
            .Select(e => e.LocalName + (e.ClassName is { Length: > 0 } c ? "." + c : ""));

        Assert.Equal(
            new[] { "h1", "div.tv-state", "search.facets", "p.count", "nav.pager", "ul.grid", "nav.pager" },
            order);
        Assert.Equal(FileOrder, Titles(open.Cut));
    }

    /// <remarks>
    /// <b>His two and no more.</b> shows.json carries no director to search and no confidence a tile
    /// shows, and this wall has ruled out a sort -- so the panel here is one checkbox and one picker, and
    /// a control that did nothing would be worse than none.
    /// </remarks>
    [Fact]
    public void ThePanelHereIsHisTwoFacetsAndNoneOfTheCatalogues()
    {
        var open = Render(marks: Marks);

        Assert.NotNull(Star(open.Cut));
        Assert.NotNull(open.Cut.Find("#list"));
        Assert.Empty(open.Cut.FindAll("#q"));
        Assert.Empty(open.Cut.FindAll("#sort"));
        Assert.Empty(open.Cut.FindAll("input[type=radio]"));
        Assert.Empty(open.Cut.FindAll("details"));
    }

    [Fact]
    public void TheStarIsThereWithNothingSavedAndTheListPickerIsNot()
    {
        var open = Render();

        Assert.NotNull(Star(open.Cut));
        Assert.Empty(open.Cut.FindAll("#list"));
    }

    [Theory]
    [InlineData(CatalogOutcome.Failed)]
    [InlineData(CatalogOutcome.NeverCompletes)]
    public void NeitherTheLoadingNorTheFailedStateOffersAnyFilter(CatalogOutcome outcome)
    {
        var open = Render(marks: Marks, outcome: outcome);

        Assert.Empty(open.Cut.FindAll("search.facets"));
        Assert.Empty(open.Cut.FindAll(".no-match"));
    }

    /// <remarks>
    /// Nothing to filter, and the sentence above has already said the library holds no series: a panel here
    /// would be two controls that can only ever leave the wall as empty as it is.
    /// </remarks>
    [Fact]
    public void AnEmptyLibraryOffersNoFilterAndSaysSoInsteadOfBlamingThem()
    {
        var open = Render(marks: Marks, shows: "[]");

        Assert.Empty(open.Cut.FindAll("search.facets"));
        Assert.Empty(open.Cut.FindAll(".no-match"));
        Assert.Equal(Tv.EmptyLibrary, open.Cut.Find(".tv-state p").TextContent.Trim());
    }

    // ================================================================ a press reaches the wall

    [Fact]
    public void TickingFavouritesOnlyNarrowsTheWallAndWritesTheAddress()
    {
        var open = Render(marks: Marks);

        Star(open.Cut).Change(true);

        open.Cut.WaitForAssertion(() => Assert.Equal(new[] { "The Bureau" }, Titles(open.Cut)));
        Assert.Equal("tv?fav=only", Relative(open));
    }

    /// <remarks>
    /// And THE FILE'S ORDER SURVIVES IT: the two that pass come back in the order shows.json put them in,
    /// which here is The Bureau before A Bare Series -- the reverse of title order and of the order the
    /// document lists them in.
    /// </remarks>
    [Fact]
    public void ChoosingAListNarrowsTheWallAndKeepsTheFilesOrder()
    {
        var open = Render(marks: Marks);

        open.Cut.Find("#list").Change("L1");

        open.Cut.WaitForAssertion(() =>
            Assert.Equal(new[] { "The Bureau", "A Bare Series" }, Titles(open.Cut)));
        Assert.Equal("tv?list=L1", Relative(open));
    }

    [Fact]
    public void BothFacetsTogetherNarrowToWhatIsBoth()
    {
        var open = Render("/tv?fav=only&list=L1", marks: Marks);

        Assert.Equal(new[] { "The Bureau" }, Titles(open.Cut));
    }

    // ================================================================ an address reaches the wall

    [Fact]
    public void AnAddressAskingForFavouritesArrivesFilteredWithTheBoxTicked()
    {
        var open = Render("/tv?fav=only", marks: Marks);

        Assert.Equal(new[] { "The Bureau" }, Titles(open.Cut));
        Assert.True(((AngleSharp.Html.Dom.IHtmlInputElement)Star(open.Cut)).IsChecked);
    }

    [Fact]
    public void AnAddressAskingForAListArrivesFilteredWithThatListChosen()
    {
        var open = Render("/tv?list=L1", marks: Marks);

        Assert.Equal(new[] { "The Bureau", "A Bare Series" }, Titles(open.Cut));
        Assert.Equal("L1", open.Cut.Find("#list").GetAttribute("value"));
    }

    [Fact]
    public void AListThisBrowserDoesNotHoldIsNotAppliedBecauseNobodyCouldUnchooseIt()
    {
        var open = Render("/tv?list=L9");

        Assert.Equal(FileOrder, Titles(open.Cut));
        Assert.Empty(open.Cut.FindAll(".no-match"));
    }

    /// <remarks>
    /// <b>The films wall's own parameters mean nothing here and are REMOVED by the next write.</b> A link
    /// copied across, or a hand-typed guess, asks for facets this wall has no control for -- and a filter
    /// the reader can neither see nor untick must not narrow the list. The removal is the second half:
    /// leaving <c>?genre=18</c> in the address of a wall that ignores it is an address that lies.
    /// </remarks>
    [Fact]
    public void TheFilmsWallsParametersAreIgnoredHereAndSweptOutByTheNextWrite()
    {
        var open = Render("/tv?q=bureau&conf=unmatched&genre=18&decade=1990&sort=year", marks: Marks);

        Assert.Equal(FileOrder, Titles(open.Cut));

        Star(open.Cut).Change(true);

        open.Cut.WaitForAssertion(() => Assert.Equal("tv?fav=only", Relative(open)));
    }

    [Fact]
    public void AValueTheRouterCannotConvertIsJunkToIgnoreAndNeverAnUnhandledException()
    {
        var open = Render("/tv?fav=1&list=&page=xyz");

        Assert.Equal(FileOrder, Titles(open.Cut));
        Assert.DoesNotContain(open.Cut.FindAll("[role=alert]"), a => a.TextContent.Trim().Length > 0);
    }

    // ================================================================ how many to a page

    /// <remarks>
    /// <b>SC 3.2.4 Consistent Identification, asserted on this wall as well as on the films wall</b>, which
    /// is what this file is for: the same control, the same name, the same address parameter. A reader who
    /// learns the picker on one wall has learnt it on both.
    /// </remarks>
    [Fact]
    public void TheWallOffersThePicker()
    {
        var open = Render(shows: Bulk(70));

        Assert.Equal("60", Picker(open.Cut).GetAttribute("value"));
        Assert.Equal("Titles per page", open.Cut.Find("label[for=page-size]").TextContent.Trim());
    }

    [Fact]
    public void ASizeInTheAddressIsReadOnArrival()
    {
        var open = Render("/tv?size=20", shows: Bulk(70));

        Assert.Equal(20, Titles(open.Cut).Length);
        Assert.Equal("Page 1 of 4", PageLabel(open.Cut));
        Assert.Equal("20", Picker(open.Cut).GetAttribute("value"));
    }

    /// <remarks>
    /// Page 2 at sixty starts at series 61, and so does page 4 at twenty: the title the reader was looking
    /// at is still on screen. One write, carrying both numbers. See the films wall for why.
    /// </remarks>
    [Fact]
    public void ChoosingASizeWritesBothNumbersAndKeepsThePlace()
    {
        var open = Render(shows: Bulk(70));
        Next(open.Cut);
        Assert.Equal("Series 061", Titles(open.Cut)[0]);

        Picker(open.Cut).Change("20");

        Assert.Equal("tv?page=4&size=20", Relative(open));
        Assert.Equal("Series 061", Titles(open.Cut)[0]);
        Assert.Equal("Page 4 of 4", PageLabel(open.Cut));
        Assert.Equal(10, Titles(open.Cut).Length);   // the tail of a 70-series wall, not a full page
    }

    /// <remarks>Narrowing the wall is not a change of mind about how much of it to show at once.</remarks>
    [Fact]
    public void AFacetChangeKeepsTheSize()
    {
        var open = Render("/tv?size=20", marks: Marks, shows: Bulk(70));

        Star(open.Cut).Change(true);

        Assert.Equal("tv?size=20&fav=only", Relative(open));
    }

    // ================================================================ which sentence an empty wall says

    [Fact]
    public void FavouritesOnlyOverALibraryWithNoStarSaysSoRatherThanBlamingTheFilters()
    {
        JSInterop.Setup<bool>(FocusHelper, _ => true).SetResult(false);
        var open = Render();

        Star(open.Cut).Change(true);
        Settle(open);

        open.Cut.WaitForAssertion(() =>
            Assert.Equal(FilterText.NoFavourites, open.Cut.Find(".no-match p").TextContent.Trim()));
        Assert.Equal(FilterText.NoFavourites, Status(open));
        Assert.Empty(open.Cut.FindAll("ul.grid"));
        Assert.Empty(open.Cut.FindAll("p.count"));
        Assert.NotNull(open.Cut.Find("search.facets"));   // the panel stays: he has to be able to widen it
    }

    /// <summary>
    /// Arriving at a filter that leaves the wall bare takes the loading line back out of the polite region.
    /// </summary>
    /// <remarks>
    /// <b>MEASURED IN THE BROWSER GATE, which is where this was found:</b> arriving at <c>/?fav=only</c> on
    /// an unstarred library left <c>#status-announcer</c> saying "Loading films" -- a page that had finished
    /// loading, beside a sentence saying he has no favourites, with a region still claiming it was loading.
    /// <para>
    /// This is the ONE Ready path that puts nothing in the region's place: everywhere else the count
    /// supersedes the loading line, and here the count is deliberately not spoken because focus has landed
    /// on the paragraph and a paragraph is read aloud as it takes focus. The Failed arm has always cleared
    /// it for exactly this reason; the Ready arm now does too.
    /// </para>
    /// <para>
    /// <c>cold: true</c> is what makes this test able to fail: with a completed fetch the page is Ready on
    /// its first render, never announces the loading line at all, and an assertion about taking it back
    /// passes over a region that was never armed. The focus helper is made to ANSWER TRUE, because the move
    /// happening is the precondition -- a reader whose own focus is elsewhere hears the count instead, which
    /// replaces the line on its own.
    /// </para>
    /// </remarks>
    [Fact]
    public void ArrivingAtAFilterThatLeavesNothingTakesBackTheLoadingLine()
    {
        JSInterop.Setup<bool>(FocusHelper, _ => true).SetResult(true);

        var open = Render("/tv?fav=only", cold: true);

        open.Cut.WaitForAssertion(() =>
            Assert.Equal(FilterText.NoFavourites, open.Cut.Find(".no-match p").TextContent.Trim()));

        Settle(open);
        open.Cut.WaitForAssertion(() => Assert.Equal(string.Empty, Status(open)));
    }

    [Fact]
    public void AListWithNothingInItSaysSoRatherThanBlamingTheFilters()
    {
        JSInterop.Setup<bool>(FocusHelper, _ => true).SetResult(false);
        var open = Render(marks: AnEmptyList);

        open.Cut.Find("#list").Change("L1");
        Settle(open);

        open.Cut.WaitForAssertion(() =>
            Assert.Equal(FilterText.EmptyList, open.Cut.Find(".no-match p").TextContent.Trim()));
        Assert.Equal(FilterText.EmptyList, Status(open));
    }

    /// <remarks>R-I: the focus call lands on an element that cannot take focus unless it carries the attribute.</remarks>
    [Fact]
    public void TheNoMatchParagraphCanTakeFocus()
    {
        var open = Render();
        Star(open.Cut).Change(true);

        open.Cut.WaitForAssertion(() => Assert.Equal("-1", open.Cut.Find(".no-match p").GetAttribute("tabindex")));
    }

    /// <remarks>
    /// The grid and its pager are removed with the tiles, so a reader standing in them is on a removed
    /// node -- which browsers resolve to the body, from where the next Tab restarts above the skip link.
    /// When the helper says nobody has moved focus, it lands on the paragraph, and THAT MOVE IS THE
    /// ANNOUNCEMENT: a paragraph is read aloud as it takes focus, so the same words are not also sent to
    /// the region.
    /// </remarks>
    [Fact]
    public void WhenFocusWasLostWithTheGridItMovesToTheParagraphAndTheSentenceIsNotSpokenTwice()
    {
        JSInterop.Setup<bool>(FocusHelper, _ => true).SetResult(true);
        var open = Render();

        Star(open.Cut).Change(true);
        open.Cut.WaitForAssertion(() => Assert.Single(open.Cut.FindAll(".no-match p")));
        Settle(open);

        var call = JSInterop.Invocations[FocusHelper].Last();
        Assert.Equal(new[] { "#main-content", "#app h1" }, call.Arguments[1]);
        Assert.Equal(string.Empty, Status(open));
    }

    /// <remarks>Once per run of zero results: a second render must not take focus again.</remarks>
    [Fact]
    public void TheFocusMoveHappensOncePerRunOfZeroResults()
    {
        JSInterop.Setup<bool>(FocusHelper, _ => true).SetResult(true);
        var open = Render(marks: AnEmptyList);

        Star(open.Cut).Change(true);
        open.Cut.WaitForAssertion(() => Assert.Single(open.Cut.FindAll(".no-match p")));
        open.Cut.Find("#list").Change("L1");   // still nothing, and still the same run
        Settle(open);

        Assert.Single(JSInterop.Invocations[FocusHelper]);
    }

    // ================================================================ clearing, counting and paging

    /// <remarks>
    /// The button is removed by the very change it makes, so focus would fall to the body: it goes to the
    /// panel's first control, which on this wall is the checkbox rather than a search box.
    /// </remarks>
    [Fact]
    public async Task ClearAllFiltersClearsBothFacetsAndTakesFocusToTheCheckbox()
    {
        var open = Render("/tv?fav=only&list=L1", marks: AnEmptyList);
        var box = Star(open.Cut).GetAttribute("blazor:elementreference");

        open.Cut.WaitForAssertion(() => Assert.Single(open.Cut.FindAll(".no-match button")));
        await open.Cut.Find(".no-match button").ClickAsync();

        open.Cut.WaitForAssertion(() => Assert.Equal(FileOrder, Titles(open.Cut)));
        Assert.Equal("tv", Relative(open));
        Assert.False(((AngleSharp.Html.Dom.IHtmlInputElement)Star(open.Cut)).IsChecked);

        var focus = JSInterop.VerifyFocusAsyncInvoke();
        Assert.Equal(box, ((Microsoft.AspNetCore.Components.ElementReference)focus.Arguments[0]!).Id);
    }

    /// <remarks>
    /// <b>A count is spoken because a facet changed what is on the wall with nothing else to say so</b>,
    /// which is the case SC 4.1.3 Status Messages is about. "series" is its own plural, so the only form
    /// to get right is the singular VERB.
    /// </remarks>
    [Fact]
    public void TickingAFacetSpeaksHowManySeriesAreLeft()
    {
        var open = Render(marks: Marks);

        open.Cut.Find("#list").Change("L1");
        Settle(open);

        open.Cut.WaitForAssertion(() => Assert.Equal("2 series match.", Status(open)));
    }

    [Fact]
    public void OneSeriesMatchingTakesTheSingularVerb()
    {
        var open = Render(marks: Marks);

        Star(open.Cut).Change(true);
        Settle(open);

        open.Cut.WaitForAssertion(() => Assert.Equal("1 series matches.", Status(open)));
    }

    /// <remarks>
    /// Nothing is said on arrival, filtered or not: RouteAnnouncer says "TV" and the count is visible text
    /// above the wall, so a status message would be a second utterance about an arrival the reader has
    /// already been told about. A count is owed only where a facet changed under him.
    /// </remarks>
    [Fact]
    public void ArrivingAtAFilteredAddressSaysNothing()
    {
        var open = Render("/tv?fav=only", marks: Marks);
        Settle(open);

        Assert.Equal(string.Empty, Status(open));
    }

    [Fact]
    public void TheSpokenZeroIsTheSameStringAsTheParagraphForEachOfHisFacets()
    {
        Assert.Equal(FilterText.NoFavourites, Tv.CountSentence(0, FilterState.Default with { FavouritesOnly = true }));
        Assert.Equal(FilterText.EmptyList, Tv.CountSentence(0, FilterState.Default with { ListId = "L1" }));
        Assert.Equal(FilterText.NoMatch, Tv.CountSentence(0, FilterState.Default));
    }

    /// <remarks>
    /// <b>The page the reader is on is in the address now, as it is on the films wall.</b> This route
    /// gained query state with his facets, and a page of series he can link to or reload onto is the rest
    /// of that: without it, a reader on page 2 who refreshed was silently returned to page 1.
    /// </remarks>
    [Fact]
    public void ThePagerWritesThePageIntoTheAddress()
    {
        var open = Render(shows: Bulk(70));

        Next(open.Cut);

        open.Cut.WaitForAssertion(() => Assert.Equal("tv?page=2", Relative(open)));
        Assert.Equal("Series 061", Titles(open.Cut)[0]);
    }

    [Fact]
    public void AnAddressAskingForAPageArrivesOnIt()
    {
        var open = Render("/tv?page=2", shows: Bulk(70));

        Assert.Equal("Series 061", Titles(open.Cut)[0]);
    }

    /// <remarks>
    /// A facet sends him back to page 1, because a filter that left him on page 3 would show a different
    /// sixty series with nothing saying why -- and the stale page must not stay in the address either.
    /// </remarks>
    [Fact]
    public void AFacetReturnsToTheFirstPageAndTakesTheStalePageOutOfTheAddress()
    {
        var open = Render("/tv?page=2", marks: Marks, shows: Bulk(70));

        Star(open.Cut).Change(true);

        open.Cut.WaitForAssertion(() => Assert.Equal("tv?fav=only", Relative(open)));
        Assert.Empty(Titles(open.Cut));   // none of the bulk series is starred
    }
    /// <remarks>
    /// <b>The Back button, and a link into a filtered wall from a page that is already open.</b> The router
    /// calls back with the address for every navigation, so the page has to tell a real change from the
    /// echo of its own write -- and a real one wins outright: the wall is refiltered and a count is owed,
    /// because WHICH series are shown has changed with nothing else on the page to say so.
    /// </remarks>
    [Fact]
    public void AnAddressArrivingAfterTheWallIsReadyRefiltersItAndSpeaksTheCount()
    {
        var open = Render(marks: Marks);
        Assert.Equal(FileOrder, Titles(open.Cut));

        open.Nav.NavigateTo("/tv?list=L1");
        Settle(open);

        open.Cut.WaitForAssertion(() =>
            Assert.Equal(new[] { "The Bureau", "A Bare Series" }, Titles(open.Cut)));
        Assert.Equal("2 series match.", Status(open));
    }

    /// <remarks>
    /// And BACK again, to the bare address: the facet is gone, the whole file is on the wall, and the
    /// checkbox shows it. A page that adopted only the narrowing direction would have left him filtered.
    /// </remarks>
    [Fact]
    public void NavigatingBackToTheBareAddressWidensTheWallAgain()
    {
        var open = Render("/tv?fav=only", marks: Marks);
        Assert.Equal(new[] { "The Bureau" }, Titles(open.Cut));

        open.Nav.NavigateTo("/tv");

        open.Cut.WaitForAssertion(() => Assert.Equal(FileOrder, Titles(open.Cut)));
        Assert.False(((AngleSharp.Html.Dom.IHtmlInputElement)Star(open.Cut)).IsChecked);
    }
}
