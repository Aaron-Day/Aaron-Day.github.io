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
/// <b>Deliberately a near-copy of the movies wall's own file, and that is the point.</b> SC 3.2.4 Consistent
/// Identification is a claim about two pages at once, so the contracts that make it true are asserted twice
/// -- once per wall -- rather than once over whichever component they happen to share today.
/// </remarks>
public class TvFilterTests : BunitContext
{
    private const string FocusHelper = "movieLibrary.focusIfUnmoved";

    public TvFilterTests() => JSInterop.Mode = JSRuntimeMode.Loose;

    /// <summary>
    /// The four series the shared fixture publishes, IN TITLE ORDER, which is what an unfiltered wall now
    /// shows. Spelled here so a test can assert the order without reaching into the helper.
    /// </summary>
    /// <remarks>
    /// <b>It used to be the document's own order, and the change is the owner's.</b> He ruled on
    /// 2026-12-01 that this wall sorts as the movies wall does, so the default is title order by the SORT
    /// title -- and the document happens to list these four in very nearly the reverse of it, which is
    /// why every assertion over the whole wall moved. None of these four carries a <c>srt</c>, so "The
    /// Bureau" files under T here; on the real catalog it files under B, which
    /// CatalogWriterTests.ShowsIndexCarriesTheSortTitleWhenThereIsOneAndOmitsItOtherwise is about.
    /// </remarks>
    private static readonly string[] TitleOrder =
        ["A Bare Series", "A Doubtful Series", "An Unlisted Series", "The Bureau"];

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

    /// <summary>A decade checkbox by the words beside it. The only disclosure on this wall is Decade.</summary>
    private static AngleSharp.Dom.IElement Decades(IRenderedComponent<MovieLibrary.Web.App> cut, string label) =>
        cut.FindAll("details fieldset label").Single(l => l.TextContent.Trim() == label)
           .QuerySelector("input")!;

    /// <summary>A confidence radio by the words beside it.</summary>
    private static AngleSharp.Dom.IElement Band(IRenderedComponent<MovieLibrary.Web.App> cut, string label) =>
        cut.FindAll("fieldset:not(details fieldset) label").Single(l => l.TextContent.Trim() == label)
           .QuerySelector("input")!;

    /// <summary>
    /// The pager ABOVE the tiles, which is the one every press in this file uses. There are two of them
    /// now; that the one below does the same thing is PosterGridTests' claim, over the component that
    /// renders both from one fragment.
    /// </summary>
    private const string AbovePager = "nav[aria-label='Pagination, above the series']";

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
        Assert.Equal(TitleOrder, Titles(open.Cut));
    }

    /// <remarks>
    /// <b>The movies wall's controls less the genre group, with this wall's own words and sort options.</b>
    /// This used to be his two facets alone; the owner ruled on 2026-12-01 that the search, the match
    /// confidence, the decade and the sort belong here too. Genre does not, and shows.json is the reason
    /// rather than a choice: a <c>ShowSummary</c> carries one aggregate genre STRING, not the id list the
    /// checkboxes match on, so this page passes no genres and the panel draws no group. The search label,
    /// the runtime option and the rating option are worded for this wall, and the franchise order is not
    /// offered on it. FacetPanelTests owns the component's half of this; what is asserted here is that THIS
    /// PAGE hands it what it needs.
    /// </remarks>
    [Fact]
    public void ThePanelHereHasNoGenreGroupAndItsOwnWordsAndSortOptions()
    {
        var open = Render(marks: Marks);

        Assert.NotNull(Star(open.Cut));
        Assert.NotNull(open.Cut.Find("#list"));
        Assert.NotNull(open.Cut.Find("#q"));
        Assert.NotNull(open.Cut.Find("#sort"));
        Assert.Equal(3, open.Cut.FindAll("input[type=radio][name=conf]").Count);

        // The decade disclosure and the content rating one, and NOT a genre one: three of these four series
        // have a first year and one has none, so there is a 2010s, a 1990s, a 2000s and a Year unknown to
        // offer; one is certified and one is checked and carries none, so there is a rating and the
        // "No content rating on TMDB" bucket to offer. The shared fixture gained those two in the final fix wave.
        Assert.Equal(
            new[] { "Decade", "Content rating" },
            open.Cut.FindAll("details > summary").Select(e => e.TextContent.Trim()).ToArray());

        // AND THE WORDS THIS WALL CHANGES: the search label, and the sort options it passes its own
        // words for or does not offer at all.
        Assert.Equal("Search series", open.Cut.Find("label[for=q]").TextContent.Trim());
        Assert.Equal(
            ["Title", "Year, newest first", "Episodes, most first", "Your rating, highest first"],
            open.Cut.FindAll("#sort option").Select(o => o.TextContent.Trim()));
    }

    /// <remarks>
    /// An address copied from the movies wall, or typed. This wall offers no franchise order, so the select
    /// must go on naming the order the wall is in rather than showing nothing.
    /// </remarks>
    [Fact]
    public void AFranchiseSortInTheAddressLeavesThisWallInTitleOrderAndTheSelectSayingSo()
    {
        var open = Render(marks: Marks, address: "/tv?sort=franchise");

        Assert.Equal("title", open.Cut.Find("#sort").GetAttribute("value"));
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
    public void TickingFavoritesOnlyNarrowsTheWallAndWritesTheAddress()
    {
        var open = Render(marks: Marks);

        Star(open.Cut).Change(true);

        open.Cut.WaitForAssertion(() => Assert.Equal(new[] { "The Bureau" }, Titles(open.Cut)));
        Assert.Equal("tv?fav=only", Relative(open));
    }

    /// <remarks>
    /// And THE ORDER SURVIVES THE FACET: the two that pass come back sorted, not in the order the
    /// document happens to list them in -- which here is The Bureau before A Bare Series, the reverse.
    /// </remarks>
    [Fact]
    public void ChoosingAListNarrowsTheWallAndSortsWhatIsLeft()
    {
        var open = Render(marks: Marks);

        open.Cut.Find("#list").Change("L1");

        open.Cut.WaitForAssertion(() =>
            Assert.Equal(new[] { "A Bare Series", "The Bureau" }, Titles(open.Cut)));
        Assert.Equal("tv?list=L1", Relative(open));
    }

    [Fact]
    public void BothFacetsTogetherNarrowToWhatIsBoth()
    {
        var open = Render("/tv?fav=only&list=L1", marks: Marks);

        Assert.Equal(new[] { "The Bureau" }, Titles(open.Cut));
    }

    // =============================================== the catalog's facets, which this wall gained

    /// <remarks>
    /// <b>THE BOX HAS TO HOLD WHAT WAS PUT IN IT, which is what this is really about.</b> The decades the
    /// panel offers are handed to it by the page, and <c>FilterState.Within</c> keeps only what it is
    /// told exists -- so a page that passed an empty list here would strip the ticked decade on the very
    /// next parameter set: the wall would never narrow and the checkbox would come back unticked, with
    /// nothing to say why (SC 4.1.2 Name, Role, Value). The second assertion is the one that catches it.
    /// </remarks>
    [Fact]
    public void TickingADecadeNarrowsTheWallAndTheBoxStaysTicked()
    {
        var open = Render(marks: Marks);

        Decades(open.Cut, "1990s").Change(true);

        open.Cut.WaitForAssertion(() =>
            Assert.Equal(new[] { "A Doubtful Series" }, Titles(open.Cut)));
        Assert.Equal("tv?decade=1990", Relative(open));
        Assert.True(((AngleSharp.Html.Dom.IHtmlInputElement)Decades(open.Cut, "1990s")).IsChecked);
    }

    /// <remarks>
    /// The one series with no first year at all is in no decade, so it has a bucket of its own -- without
    /// it that series would drop out of the UI while still counting in the total above.
    /// </remarks>
    [Fact]
    public void TheSeriesWithNoFirstYearIsOnlyUnderYearUnknown()
    {
        var open = Render(marks: Marks);

        Decades(open.Cut, "Year unknown").Change(true);

        open.Cut.WaitForAssertion(() =>
            Assert.Equal(new[] { "An Unlisted Series" }, Titles(open.Cut)));
    }

    /// <remarks>
    /// The band words are <c>ConfidenceBand.BadgeFor</c>'s, which is the same call the tile's own badge
    /// makes -- so the filter and the mark on the tile cannot come to be two names for one band.
    /// </remarks>
    [Theory]
    [InlineData("Needs review", "A Doubtful Series")]
    [InlineData("Not matched", "An Unlisted Series")]
    public void ChoosingAConfidenceBandShowsExactlyThatBand(string label, string expected)
    {
        var open = Render(marks: Marks);

        Band(open.Cut, label).Change(true);

        open.Cut.WaitForAssertion(() => Assert.Equal(new[] { expected }, Titles(open.Cut)));
    }

    /// <remarks>
    /// <b>The title and nothing else.</b> The movies wall searches a director's name too; shows.json
    /// carries none, which is why the label on this wall reads "Search series" and not the movies wall's
    /// words. The debounce is the movies wall's, from the same pair of constants.
    /// </remarks>
    [Fact]
    public void TypingNarrowsTheWallAfterTheFilterDebounceAndNotBefore()
    {
        var open = Render(marks: Marks);

        open.Cut.Find("#q").Input("doubtful");
        open.Clock.Advance(TimeSpan.FromMilliseconds(Tv.FilterDebounceMs - 1));
        Assert.Equal(TitleOrder, Titles(open.Cut));

        open.Clock.Advance(TimeSpan.FromMilliseconds(1));
        open.Cut.WaitForAssertion(() =>
            Assert.Equal(new[] { "A Doubtful Series" }, Titles(open.Cut)));
        Assert.Equal("tv?q=doubtful", Relative(open));
    }

    /// <remarks>
    /// <b>ONE SENTENCE, AFTER THE TYPING STOPS, and the gap is the whole point.</b> The announcer's own
    /// settle delay is 100ms, which is SHORTER than the filter debounce -- so a page that spoke on every
    /// applied keystroke would interrupt the reader once per letter. The count is therefore owed to a
    /// second timer at <c>Tv.AnnounceDebounceMs</c>, and nothing is said until it fires.
    /// </remarks>
    [Fact]
    public void TheCountIsSpokenOnceTheTypingHasSettledAndNotPerKeystroke()
    {
        var open = Render(marks: Marks);

        foreach (var text in new[] { "d", "do", "dou", "doub" })
        {
            open.Cut.Find("#q").Input(text);
            open.Clock.Advance(TimeSpan.FromMilliseconds(Tv.FilterDebounceMs + 50));
        }

        // Four letters in, four filters applied, and NOTHING said: every one of those restarted the
        // announce timer, which has not yet run its course.
        Assert.Equal("", Status(open));

        Settle(open);
        Assert.Equal("1 series matches.", Status(open));
    }

    [Fact]
    public void TheSortReordersTheWallAndWritesTheAddress()
    {
        var open = Render(marks: Marks);

        open.Cut.Find("#sort").Change("year");
        open.Cut.WaitForAssertion(() => Assert.Equal(
            new[] { "The Bureau", "A Bare Series", "A Doubtful Series", "An Unlisted Series" },
            Titles(open.Cut)));
        Assert.Equal("tv?sort=year", Relative(open));

        // THE SLOT THE MOVIES WALL CALLS Runtime, which on a series is its total episode count: 9, 5, 3, 0.
        // The ADDRESS TOKEN is the movies wall's, deliberately -- it names the slot, not the unit.
        open.Cut.Find("#sort").Change("runtime");
        open.Cut.WaitForAssertion(() => Assert.Equal(
            new[] { "The Bureau", "A Doubtful Series", "An Unlisted Series", "A Bare Series" },
            Titles(open.Cut)));
        Assert.Equal("tv?sort=runtime", Relative(open));
    }

    /// <remarks>
    /// Title is this wall's own default, so it is what a bare address shows and the one choice the address
    /// leaves out. Choosing it again after another order has to come back to a bare <c>tv</c>.
    /// </remarks>
    [Fact]
    public void TitleIsTheSeriesWallsDefaultSoTheAddressNeverSpellsIt()
    {
        var open = Render(marks: Marks);

        Assert.Equal("title", open.Cut.Find("#sort").GetAttribute("value"));
        Assert.Equal("tv", Relative(open));

        open.Cut.Find("#sort").Change("year");
        Settle(open);
        Assert.Equal("tv?sort=year", Relative(open));

        open.Cut.Find("#sort").Change("title");
        Settle(open);
        Assert.Equal("tv", Relative(open));
        Assert.Equal("title", open.Cut.Find("#sort").GetAttribute("value"));
    }

    /// <remarks>
    /// <b>A RE-SORT REMOVES NOTHING, so there is nothing to report.</b> The select announces its own new
    /// value as the reader changes it, and "4 series match." a settle delay later would speak over that
    /// to state a number which did not change. The movies wall has always had this guard; this wall gained
    /// it with the control. <c>Selection</c> is what tells a re-sort from a narrowing.
    /// </remarks>
    [Fact]
    public void AReSortSaysNothingBecauseTheSelectHasAlreadySpokenAndNothingWasRemoved()
    {
        var open = Render(marks: Marks);

        open.Cut.Find("#sort").Change("year");
        Settle(open);

        Assert.Equal("", Status(open));
        Assert.Equal(4, Titles(open.Cut).Length);
    }

    /// <remarks>
    /// <b>"Clear all filters" CLEARS FILTERS, and the order is not one.</b> <c>FilterState.IsFiltering</c>
    /// deliberately does not count the sort, the button says "filters", and the movies wall's own handler
    /// carries the order through -- so two identically-named buttons doing different amounts on two
    /// otherwise-identical walls would be SC 3.2.4 Consistent Identification failing where a reader would
    /// certainly meet it. The box is emptied with the rest, or focus would return to a search box still
    /// showing words that are no longer filtering anything.
    /// </remarks>
    [Fact]
    public async Task ClearAllFiltersKeepsTheOrderAndEmptiesTheBox()
    {
        var open = Render("/tv?sort=year&q=nothingmatchesthis", marks: Marks);

        open.Cut.WaitForAssertion(() => Assert.Single(open.Cut.FindAll(".no-match button")));
        await open.Cut.Find(".no-match button").ClickAsync();

        open.Cut.WaitForAssertion(() => Assert.Equal("tv?sort=year", Relative(open)));
        Assert.Equal("year", open.Cut.Find("#sort").GetAttribute("value"));
        Assert.Equal("", open.Cut.Find("#q").GetAttribute("value"));
        Assert.Equal(
            new[] { "The Bureau", "A Bare Series", "A Doubtful Series", "An Unlisted Series" },
            Titles(open.Cut));
    }

    // ================================================================ an address reaches the wall

    [Fact]
    public void AnAddressAskingForFavoritesArrivesFilteredWithTheBoxTicked()
    {
        var open = Render("/tv?fav=only", marks: Marks);

        Assert.Equal(new[] { "The Bureau" }, Titles(open.Cut));
        Assert.True(((AngleSharp.Html.Dom.IHtmlInputElement)Star(open.Cut)).IsChecked);
    }

    [Fact]
    public void AnAddressAskingForAListArrivesFilteredWithThatListChosen()
    {
        var open = Render("/tv?list=L1", marks: Marks);

        Assert.Equal(new[] { "A Bare Series", "The Bureau" }, Titles(open.Cut));
        Assert.Equal("L1", open.Cut.Find("#list").GetAttribute("value"));
    }

    [Fact]
    public void AListThisBrowserDoesNotHoldIsNotAppliedBecauseNobodyCouldUnchooseIt()
    {
        var open = Render("/tv?list=L9");

        Assert.Equal(TitleOrder, Titles(open.Cut));
        Assert.Empty(open.Cut.FindAll(".no-match"));
    }

    /// <remarks>
    /// <b><c>genre</c> IS THE ONLY PARAMETER THIS WALL STILL IGNORES, and it is REMOVED by the next
    /// write.</b> A link copied off the movies wall asks for a facet this wall has no control for, and a
    /// filter the reader can neither see nor untick must not narrow the list. The removal is the second
    /// half: leaving <c>?genre=18</c> in the address of a wall that ignores it is an address that lies.
    /// <para>
    /// Everything else in that link is HONOURED now, which is the other half of the claim: the search,
    /// the band, the decade and the sort all arrive, and the address that comes back out carries them.
    /// A Doubtful Series is the one series that answers all four: its title holds "doubtful", it began in
    /// 1998, and its match score of 0.55 against a TMDB id of 444 puts it in the Uncertain band.
    /// </para>
    /// </remarks>
    [Fact]
    public void OnlyTheGenreIsIgnoredHereAndItIsSweptOutByTheNextWrite()
    {
        var open = Render("/tv?q=doubtful&conf=uncertain&genre=18&decade=1990&sort=year", marks: Marks);

        Assert.Equal(new[] { "A Doubtful Series" }, Titles(open.Cut));

        Star(open.Cut).Change(true);

        open.Cut.WaitForAssertion(() => Assert.DoesNotContain("genre", Relative(open)));
        Assert.Contains("q=doubtful", Relative(open));
        Assert.Contains("conf=uncertain", Relative(open));
        Assert.Contains("decade=1990", Relative(open));
        Assert.Contains("sort=year", Relative(open));
        Assert.Contains("fav=only", Relative(open));
    }

    [Fact]
    public void AValueTheRouterCannotConvertIsJunkToIgnoreAndNeverAnUnhandledException()
    {
        var open = Render("/tv?fav=1&list=&page=xyz");

        Assert.Equal(TitleOrder, Titles(open.Cut));
        Assert.DoesNotContain(open.Cut.FindAll("[role=alert]"), a => a.TextContent.Trim().Length > 0);
    }

    // ================================================================ how many to a page

    /// <remarks>
    /// <b>SC 3.2.4 Consistent Identification, asserted on this wall as well as on the movies wall</b>, which
    /// is what this file is for: the same control, the same name, the same address parameter. A reader who
    /// learns the picker on one wall has learned it on both.
    /// </remarks>
    [Fact]
    public void TheWallOffersThePicker()
    {
        var open = Render(shows: Bulk(70));

        Assert.Equal("60", Picker(open.Cut).GetAttribute("value"));
        Assert.Equal("Series per page", open.Cut.Find("label[for=page-size]").TextContent.Trim());
    }

    /// <remarks>
    /// The wall names what it holds in the three places beside the picker: the count sentence and both
    /// landmarks. A grid left on its default would say "titles" here.
    /// </remarks>
    [Fact]
    public void TheGridCountsSeriesAndNamesBothPagersForThem()
    {
        var open = Render(shows: Bulk(70));

        Assert.Equal("Showing 1–60 of 70 series.", open.Cut.Find("p.count").TextContent.Trim());
        Assert.Equal(
            ["Pagination, above the series", "Pagination, below the series"],
            open.Cut.FindAll("nav.pager").Select(n => n.GetAttribute("aria-label")));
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
    /// at is still on screen. One write, carrying both numbers. See the movies wall for why.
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
    public void FavoritesOnlyOverALibraryWithNoStarSaysSoRatherThanBlamingTheFilters()
    {
        JSInterop.Setup<bool>(FocusHelper, _ => true).SetResult(false);
        var open = Render();

        Star(open.Cut).Change(true);
        Settle(open);

        open.Cut.WaitForAssertion(() =>
            Assert.Equal(FilterText.NoFavorites, open.Cut.Find(".no-match p").TextContent.Trim()));
        Assert.Equal(FilterText.NoFavorites, Status(open));
        Assert.Empty(open.Cut.FindAll("ul.grid"));
        Assert.Empty(open.Cut.FindAll("p.count"));
        Assert.NotNull(open.Cut.Find("search.facets"));   // the panel stays: he has to be able to widen it
    }

    /// <summary>
    /// Arriving at a filter that leaves the wall bare takes the loading line back out of the polite region.
    /// </summary>
    /// <remarks>
    /// <b>MEASURED IN THE BROWSER GATE, which is where this was found:</b> arriving at <c>/?fav=only</c> on
    /// an unstarred library left <c>#status-announcer</c> saying "Loading movies" -- a page that had finished
    /// loading, beside a sentence saying he has no favorites, with a region still claiming it was loading.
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
            Assert.Equal(FilterText.NoFavorites, open.Cut.Find(".no-match p").TextContent.Trim()));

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
    /// panel's first control, which is the search box, on this wall as on the movies wall.
    /// </remarks>
    [Fact]
    public async Task ClearAllFiltersClearsEveryFacetAndTakesFocusToTheSearchBox()
    {
        var open = Render("/tv?fav=only&list=L1", marks: AnEmptyList);
        var box = open.Cut.Find("#q").GetAttribute("blazor:elementreference");

        open.Cut.WaitForAssertion(() => Assert.Single(open.Cut.FindAll(".no-match button")));
        await open.Cut.Find(".no-match button").ClickAsync();

        open.Cut.WaitForAssertion(() => Assert.Equal(TitleOrder, Titles(open.Cut)));
        Assert.Equal("tv", Relative(open));
        Assert.False(((AngleSharp.Html.Dom.IHtmlInputElement)Star(open.Cut)).IsChecked);

        var focus = JSInterop.VerifyFocusAsyncInvoke();
        Assert.Equal(box, ((Microsoft.AspNetCore.Components.ElementReference)focus.Arguments[0]!).Id);
    }

    /// <summary>
    /// A cold load arms the polite region with the loading line, and the Ready state has to replace it.
    /// Otherwise "Loading series" stays in the region beside a wall that has loaded.
    /// </summary>
    [Theory]
    [InlineData("/tv", "The library holds 4 series.")]
    [InlineData("/tv?q=Bureau", "1 series matches.")]
    public void AColdLoadReplacesTheLoadingLineWithWhatArrived(string address, string expected)
    {
        var open = Render(address, cold: true);

        open.Cut.WaitForAssertion(() =>
        {
            Settle(open);
            Assert.Equal(expected, Status(open));
        });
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
    /// Nothing is said on arriving at a wall that is Ready on its first render, filtered or not:
    /// RouteAnnouncer says "TV" and the count is visible text above the wall, so a status message would be a
    /// second utterance about an arrival the reader has already been told about. A count is owed where a
    /// facet changed under him, or where the page had said it was loading and has to say what arrived.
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
        Assert.Equal(FilterText.NoFavorites, Tv.CountSentence(0, FilterState.Default with { FavoritesOnly = true }));
        Assert.Equal(FilterText.EmptyList, Tv.CountSentence(0, FilterState.Default with { ListId = "L1" }));
        Assert.Equal(FilterText.NoMatch("series"), Tv.CountSentence(0, FilterState.Default));
    }

    /// <remarks>
    /// <b>The page the reader is on is in the address now, as it is on the movies wall.</b> This route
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
        Assert.Equal(TitleOrder, Titles(open.Cut));

        open.Nav.NavigateTo("/tv?list=L1");
        Settle(open);

        open.Cut.WaitForAssertion(() =>
            Assert.Equal(new[] { "A Bare Series", "The Bureau" }, Titles(open.Cut)));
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

        open.Cut.WaitForAssertion(() => Assert.Equal(TitleOrder, Titles(open.Cut)));
        Assert.False(((AngleSharp.Html.Dom.IHtmlInputElement)Star(open.Cut)).IsChecked);
    }

    // ================================================================ content ratings in the address

    private const string RatedShows =
        """
        [{"i":1,"t":"Dark","slug":"dark","firstYear":2017,"ag":"x","seasonCount":1,"ownedEpisodes":1,"totalEpisodes":1,"mc":1.0,"cert":"TV-MA"},
         {"i":2,"t":"Bluey","slug":"bluey","firstYear":2018,"ag":"x","seasonCount":1,"ownedEpisodes":1,"totalEpisodes":1,"mc":1.0,"cert":"TV-Y"},
         {"i":3,"t":"Bare","slug":"bare","firstYear":2019,"ag":"x","seasonCount":1,"ownedEpisodes":1,"totalEpisodes":1,"mc":1.0,"certChecked":true},
         {"i":4,"t":"Unseen","slug":"unseen","firstYear":2020,"ag":"x","seasonCount":1,"ownedEpisodes":1,"totalEpisodes":1,"mc":1.0}]
        """;

    /// <remarks>
    /// PG-13 is a films rating and this wall holds none: dropped rather than emptying the wall, with the
    /// TV-MA row beside it showing the positive case still narrows. One render per case.
    /// </remarks>
    [Theory]
    [InlineData("/tv?cert=TV-MA", "Dark")]
    [InlineData("/tv?cert=none", "Bare")]
    [InlineData("/tv", "Bare,Bluey,Dark,Unseen")]
    [InlineData("/tv?cert=PG-13", "Bare,Bluey,Dark,Unseen")]
    [InlineData("/tv?cert=PG-13&cert=TV-MA", "Dark")]
    public void ACertParameterIsReadOnArrivalAndNarrowsTheSeriesWall(string address, string expected) =>
        Assert.Equal(expected.Split(','), Titles(Render(address, shows: RatedShows).Cut));

    private static AngleSharp.Dom.IElement RatingGroup(IRenderedComponent<MovieLibrary.Web.App> cut) =>
        cut.FindAll("details.facet-group")
           .Single(d => d.QuerySelector("summary")!.TextContent.Contains("Content rating"));

    /// <remarks>
    /// The series wall's own vocabulary, in the TV scale order, with the bucket last; no film rating and
    /// no genre. A page that handed the panel the movies list, or nothing, fails here.
    /// </remarks>
    [Fact]
    public void TheSeriesWallOffersItsOwnRatingsAndTheAbsentBucket() =>
        Assert.Equal(["TV-Y", "TV-MA", "No content rating on TMDB"],
                     RatingGroup(Render(shows: RatedShows).Cut).QuerySelectorAll("label")
                         .Select(l => l.TextContent.Trim()).ToArray());

    [Fact]
    public void TickingARatingNarrowsTheSeriesWallAndWritesTheAddress()
    {
        var open = Render(shows: RatedShows);

        RatingGroup(open.Cut).QuerySelectorAll("input[type=checkbox]")[1].Change(true);
        Settle(open);

        open.Cut.WaitForAssertion(() => Assert.Equal(new[] { "Dark" }, Titles(open.Cut)));
        Assert.EndsWith("tv?cert=TV-MA", open.Nav.Uri);
    }

    [Fact]
    public void ARatingAddressOpensTheGroupOnTheSeriesWall()
    {
        var open = Render("/tv?cert=none", shows: RatedShows);

        Assert.True(RatingGroup(open.Cut).HasAttribute("open"));
    }
}
