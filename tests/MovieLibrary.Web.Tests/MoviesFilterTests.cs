using System.Text.Json;
using Bunit;
using Bunit.TestDoubles;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.DependencyInjection;
using MovieLibrary.Web.Components;
using MovieLibrary.Web.Models;
using MovieLibrary.Web.Pages;
using MovieLibrary.Web.Services;

namespace MovieLibrary.Web.Tests;

/// <summary>
/// The movies page with its filters, in the real app at /movies, under the real router and layout. The pure
/// filtering is CatalogFilterTests, the address contract is QueryStateTests and the controls are
/// FacetPanelTests; this file is the WIRING: that a choice reaches the list, the address and the announcer, in
/// the right order and on the right clock, and that the address reaches the list the other way.
/// </summary>
/// <remarks>
/// Every test here steps the same fake clock the announcer runs on, so the filter debounce, the announce
/// debounce and the settle delay are one timeline: nothing sleeps and nothing waits "long enough".
/// </remarks>
public class MoviesFilterTests : BunitContext
{
    private const string FocusHelper = "movieLibrary.focusIfUnmoved";

    public MoviesFilterTests() => JSInterop.Mode = JSRuntimeMode.Loose;

    private sealed record Film(string T, int? Y = 1990, int[]? G = null, int I = 1, double Mc = 1,
                               string[]? Dir = null, int Rt = 100, string? Cert = null, bool? CertChecked = null);

    /// <summary>
    /// Eight films, alphabetical by construction so that a title-ordered grid reads Alpha to Hotel. They differ
    /// on every axis a facet can see: two unmatched (one id 0 each) and two uncertain, genres in several
    /// combinations, four decades and two with no year.
    /// </summary>
    private static readonly Film[] Eight =
    [
        new("Alpha", 1994, [18, 28], 11, Dir: ["Jane Campion"], Rt: 140),
        new("Bravo", 1999, [35], 12, Rt: 90),
        new("Charlie", 2003, [18], 13, Dir: ["Sofia Coppola"], Rt: 120),
        new("Delta", 1971, [28], 14, Mc: 0.55),
        new("Echo", null, [], 0, Mc: 0, Rt: 80),
        new("Foxtrot", 2008, [35, 18], 15, Mc: 0.55, Rt: 150),
        new("Golf", null, [], 0, Mc: 0, Rt: 110),
        new("Hotel", 1985, [28, 35], 16),
    ];

    private const string Meta =
        """{"genres":{"18":"Drama","28":"Action","35":"Comedy"},"movieCount":8,"attribution":"x","reviewQueue":[]}""";

    private static string Json(IEnumerable<Film> films) => JsonSerializer.Serialize(
        films.Select((f, n) => new
        {
            i = f.I, k = $"k{n}", t = f.T, y = f.Y, rt = f.Rt, g = f.G ?? [], ag = "Drama", vote = 0,
            dir = f.Dir ?? [], cast = Array.Empty<object>(), mc = f.Mc, cert = f.Cert, certChecked = f.CertChecked,
        }));

    /// <summary>Films 001 to N, zero-padded so that title order is numeric order.</summary>
    private static IEnumerable<Film> Bulk(int count) =>
        Enumerable.Range(1, count).Select(n => new Film($"Film {n:000}", 1990, [18], n));

    private sealed record Open(IRenderedComponent<MovieLibrary.Web.App> Cut, ManualTimeProvider Clock,
                               BunitNavigationManager Nav, StubCatalog Stub);

    /// <param name="marks">
    /// What this browser already holds, as the document a previous visit would have written. Set BEFORE the
    /// first render, because the page reads his stars and his lists before it filters anything -- seeding
    /// after the render would be a different test, about an edit arriving late.
    /// </param>
    /// <param name="cold">
    /// Serve movies.json after a yield, so the page renders once while it is still loading and announces
    /// the loading line. Every other test here is warm on purpose: a completed task means the page is
    /// Ready on its first render, which is the path a return visit to a cached catalog really takes.
    /// </param>
    private Open Render(IEnumerable<Film> films, string address = "/movies", string? meta = Meta,
                        string? marks = null, bool cold = false)
    {
        var (clock, stub) = this.AddAnnouncerAndCatalog(
            cold ? StubCatalog.JsonAfterYielding(Json(films)) : StubCatalog.Json(Json(films)));
        stub.Serves(StubCatalog.Meta, meta is null
            ? StubCatalog.Throws(new HttpRequestException("meta is down"))
            : StubCatalog.Json(meta));

        if (marks is not null) Services.GetRequiredService<FakePreferenceStorage>().Json = marks;

        var cut = this.RenderAppAt(address);
        return new Open(cut, clock, Services.GetRequiredService<BunitNavigationManager>(), stub);
    }

    private Announcer Spoken() => Services.GetRequiredService<Announcer>();

    private static string[] Titles(IRenderedComponent<MovieLibrary.Web.App> cut) =>
        cut.FindAll("ul.grid .tile-title").Select(t => t.TextContent.Trim()).ToArray();

    private static AngleSharp.Dom.IElement Box(IRenderedComponent<MovieLibrary.Web.App> cut, string legend) =>
        cut.FindAll("fieldset").Single(f => f.QuerySelector("legend")!.TextContent.Trim() == legend);

    private static void Tick(IRenderedComponent<MovieLibrary.Web.App> cut, string legend, string label, bool on) =>
        Box(cut, legend).QuerySelectorAll("label").Single(l => l.TextContent.Trim() == label)
            .QuerySelector("input")!.Change(on);

    private void Settle(Open open) => open.Clock.Advance(TimeSpan.FromHours(1));

    // ================================================================ what the page offers

    [Fact]
    public void TheReadyPageOffersTheFiltersBetweenTheStateAndTheCountAndShowsEveryFilm()
    {
        var open = Render(Eight);
        var root = MarkupRules.Parse(open.Cut.Markup);

        var order = root.QuerySelectorAll("h1, .catalog-state, search, p.count, nav.pager, ul.grid")
            .Select(e => e.LocalName + (e.ClassName is { Length: > 0 } c ? "." + c : ""));

        Assert.Equal(
            new[] { "h1", "div.catalog-state", "search.facets", "p.count", "nav.pager", "ul.grid", "nav.pager" },
            order);
        Assert.Equal(new[] { "Alpha", "Bravo", "Charlie", "Delta", "Echo", "Foxtrot", "Golf", "Hotel" }, Titles(open.Cut));
        Assert.Equal("The library holds 8 movies.", open.Cut.Find(".catalog-state p").TextContent.Trim());
    }

    [Theory]
    [InlineData(CatalogOutcome.Failed)]
    [InlineData(CatalogOutcome.NeverCompletes)]
    public void NeitherTheLoadingNorTheFailedStateOffersAnyFilter(CatalogOutcome outcome)
    {
        this.AddAnnouncer(outcome);
        var cut = this.RenderAppAt("/movies");

        Assert.Empty(cut.FindAll("search"));
        Assert.Empty(cut.FindAll("fieldset"));
        Assert.Empty(cut.FindAll("input"));
        Assert.Empty(cut.FindAll(".no-match"));
    }

    [Fact]
    public void AnEmptyLibraryOffersNoFilterAndNeverBlamesOne()
    {
        var open = Render([]);

        Assert.Equal("The library is empty.", open.Cut.Find(".catalog-state p").TextContent.Trim());
        Assert.Empty(open.Cut.FindAll("search"));
        Assert.Empty(open.Cut.FindAll(".no-match"));
        Assert.DoesNotContain("No movies match", open.Cut.Markup);

        Settle(open);
        Assert.Equal("The library is empty.", Spoken().StatusText);
    }

    /// <summary>
    /// A filtered address over a library that holds nothing: the page shows no filter, so it must not announce
    /// one. The visible sentence and the spoken one are the same sentence.
    /// </summary>
    [Fact]
    public void AnEmptyLibraryReachedByAFilteredAddressStillNeverBlamesAFilter()
    {
        var open = Render([], "/movies?q=x");

        Assert.Equal("The library is empty.", open.Cut.Find(".catalog-state p").TextContent.Trim());

        Settle(open);
        Assert.Equal("The library is empty.", Spoken().StatusText);
    }

    /// <remarks>R-C: a failed meta is an empty genre map, and the other facets still work.</remarks>
    [Fact]
    public void AFailedMetaCostsTheGenreFacetAndNothingElse()
    {
        var open = Render(Eight, meta: null);

        Assert.Equal(8, Titles(open.Cut).Length);
        Assert.DoesNotContain(open.Cut.FindAll("legend"), l => l.TextContent.Trim() == "Genre");
        Assert.Equal(new[] { "Match confidence", "Decade" },
                     open.Cut.FindAll("legend").Select(l => l.TextContent.Trim()));

        Tick(open.Cut, "Match confidence", "Not matched", true);
        Assert.Equal(new[] { "Echo", "Golf" }, Titles(open.Cut));
    }

    [Fact]
    public void TheDecadesOnOfferAreTheOnesFilmsAreInAndYearUnknownIsThere()
    {
        var open = Render(Eight);

        Assert.Equal(new[] { "2000s", "1990s", "1980s", "1970s", "Year unknown" },
                     Box(open.Cut, "Decade").QuerySelectorAll("label").Select(l => l.TextContent.Trim()));
    }

    // ================================================================ the facets, through the controls

    [Fact]
    public void EveryFacetStartsOnItsDefaultAndTheDefaultHidesNothing()
    {
        var open = Render(Eight);

        var radio = Box(open.Cut, "Match confidence").QuerySelectorAll("input").Single(r => r.HasAttribute("checked"));
        Assert.Equal("All titles", radio.ParentElement!.TextContent.Trim());
        Assert.Empty(open.Cut.FindAll("fieldset input[type=checkbox][checked]"));
        Assert.Equal(string.Empty, open.Cut.Find("#q").GetAttribute("value"));
        Assert.Equal("franchise", open.Cut.Find("#sort").GetAttribute("value"));
    }

    /// <remarks>
    /// The whole loop through the page: written, reported back by the router, adopted. An address that left
    /// Title out would be read as the movies wall's default and the select would snap back.
    /// </remarks>
    [Fact]
    public void ChoosingTitleOnTheFilmsWallStaysChosenAfterTheAddressComesBack()
    {
        var open = Render(Eight);

        open.Cut.Find("#sort").Change("title");
        Settle(open);

        Assert.Equal("movies?sort=title", open.Nav.ToBaseRelativePath(open.Nav.Uri));
        Assert.Equal("title", open.Cut.Find("#sort").GetAttribute("value"));

        open.Cut.Find("#sort").Change("franchise");
        Settle(open);

        Assert.Equal("movies", open.Nav.ToBaseRelativePath(open.Nav.Uri));
        Assert.Equal("franchise", open.Cut.Find("#sort").GetAttribute("value"));
    }

    [Theory]
    [InlineData("", "franchise", "movies")]
    [InlineData("&sort=title", "title", "movies?sort=title")]
    public void ClearAllFiltersKeepsTheFilmsWallsOwnDefault(string sort, string selected, string address)
    {
        var open = Render(Eight, "/movies?q=zzz" + sort);

        open.Cut.Find(".no-match button").Click();
        Settle(open);

        Assert.Equal(address, open.Nav.ToBaseRelativePath(open.Nav.Uri));
        Assert.Equal(selected, open.Cut.Find("#sort").GetAttribute("value"));
    }

    [Theory]
    [InlineData("Needs review", new[] { "Delta", "Foxtrot" })]
    [InlineData("Not matched", new[] { "Echo", "Golf" })]
    [InlineData("All titles", new[] { "Alpha", "Bravo", "Charlie", "Delta", "Echo", "Foxtrot", "Golf", "Hotel" })]
    public void ChoosingAConfidenceBandShowsExactlyThatBandAtOnce(string label, string[] expected)
    {
        var open = Render(Eight);
        Tick(open.Cut, "Match confidence", "Not matched", true);   // away from the default, so All has to come back

        Tick(open.Cut, "Match confidence", label, true);

        Assert.Equal(expected, Titles(open.Cut));
    }

    [Fact]
    public void GenresAreEitherOrAndNarrowEverythingElse()
    {
        var open = Render(Eight);

        Tick(open.Cut, "Genre", "Drama", true);
        Assert.Equal(new[] { "Alpha", "Charlie", "Foxtrot" }, Titles(open.Cut));

        Tick(open.Cut, "Genre", "Comedy", true);
        Assert.Equal(new[] { "Alpha", "Bravo", "Charlie", "Foxtrot", "Hotel" }, Titles(open.Cut));

        Tick(open.Cut, "Match confidence", "Needs review", true);
        Assert.Equal(new[] { "Foxtrot" }, Titles(open.Cut));

        Tick(open.Cut, "Genre", "Comedy", false);
        Tick(open.Cut, "Genre", "Drama", false);
        Tick(open.Cut, "Match confidence", "All titles", true);
        Assert.Equal(8, Titles(open.Cut).Length);
    }

    [Fact]
    public void DecadesAndTheYearUnknownBucketPartitionTheLibrary()
    {
        var open = Render(Eight);

        Tick(open.Cut, "Decade", "1990s", true);
        Assert.Equal(new[] { "Alpha", "Bravo" }, Titles(open.Cut));

        Tick(open.Cut, "Decade", "Year unknown", true);
        Assert.Equal(new[] { "Alpha", "Bravo", "Echo", "Golf" }, Titles(open.Cut));

        Tick(open.Cut, "Decade", "1990s", false);
        Assert.Equal(new[] { "Echo", "Golf" }, Titles(open.Cut));
    }

    [Fact]
    public void SortReordersAndFiltersNothing()
    {
        var open = Render(Eight);

        open.Cut.Find("#sort").Change("year");
        Assert.Equal(new[] { "Foxtrot", "Charlie", "Bravo", "Alpha", "Hotel", "Delta", "Echo", "Golf" }, Titles(open.Cut));

        open.Cut.Find("#sort").Change("runtime");
        Assert.Equal(new[] { "Foxtrot", "Alpha", "Charlie", "Golf", "Delta", "Hotel", "Bravo", "Echo" }, Titles(open.Cut));

        open.Cut.Find("#sort").Change("title");
        Assert.Equal(8, Titles(open.Cut).Length);
        Assert.Equal("Alpha", Titles(open.Cut)[0]);
    }

    // ================================================================ search, and the two debounces

    [Fact]
    public void TypingFiltersAfterTheFilterDebounceAndNotBefore()
    {
        var open = Render(Eight);

        open.Cut.Find("#q").Input("camp");   // Jane Campion directs Alpha
        open.Clock.Advance(TimeSpan.FromMilliseconds(Movies.FilterDebounceMs - 1));
        Assert.Equal(8, Titles(open.Cut).Length);

        open.Clock.Advance(TimeSpan.FromMilliseconds(1));
        open.Cut.WaitForAssertion(() => Assert.Equal(new[] { "Alpha" }, Titles(open.Cut)));
    }

    [Fact]
    public void EveryKeystrokeRestartsTheDebounceSoOnlyTheLastOneApplies()
    {
        var open = Render(Eight);

        open.Cut.Find("#q").Input("c");
        open.Clock.Advance(TimeSpan.FromMilliseconds(100));
        open.Cut.Find("#q").Input("ch");
        open.Clock.Advance(TimeSpan.FromMilliseconds(100));
        Assert.Equal(8, Titles(open.Cut).Length);   // 200ms after the first key, 100ms after the last

        open.Clock.Advance(TimeSpan.FromMilliseconds(50));
        open.Cut.WaitForAssertion(() => Assert.Equal(new[] { "Charlie", "Echo" }, Titles(open.Cut)));   // "ch"
    }

    [Fact]
    public void TheBoxShowsEveryKeystrokeImmediatelyWhateverHasBeenApplied()
    {
        var open = Render(Eight);

        open.Cut.Find("#q").Input("cha");
        open.Cut.Find("#q").Input("char");

        Assert.Equal("char", open.Cut.Find("#q").GetAttribute("value"));
        Assert.Equal(8, Titles(open.Cut).Length);
    }

    [Fact]
    public void ChangingAFacetCarriesTheTextAlreadyTypedWithIt()
    {
        var open = Render(Eight);

        open.Cut.Find("#q").Input(" ech ");                         // padded, as a trailing space often is
        Tick(open.Cut, "Match confidence", "Not matched", true);   // before the debounce has fired

        // Not matched alone is Echo and Golf: the typed text is what leaves Echo, trimmed on the way.
        Assert.Equal(new[] { "Echo" }, Titles(open.Cut));
        Assert.Equal(" ech ", open.Cut.Find("#q").GetAttribute("value"));   // the box keeps what was typed
    }

    [Fact]
    public void ASearchIsTrimmedBeforeItIsAppliedAndBeforeItIsWritten()
    {
        var open = Render(Eight);

        open.Cut.Find("#q").Input("  alp ");
        open.Clock.Advance(TimeSpan.FromMilliseconds(Movies.FilterDebounceMs));

        open.Cut.WaitForAssertion(() => Assert.Equal(new[] { "Alpha" }, Titles(open.Cut)));
        Assert.EndsWith("movies?q=alp", open.Nav.Uri);
    }

    [Fact]
    public void ASearchOfNothingButSpacesIsNoSearch()
    {
        var open = Render(Eight);

        open.Cut.Find("#q").Input("   ");
        open.Clock.Advance(TimeSpan.FromMilliseconds(Movies.FilterDebounceMs));

        open.Cut.WaitForAssertion(() => Assert.Equal(8, Titles(open.Cut).Length));
        Assert.DoesNotContain("q=", open.Nav.Uri);
    }

    // ================================================================ the address, written

    [Fact]
    public void AChoiceIsWrittenToTheAddressByReplacingTheHistoryEntry()
    {
        var open = Render(Eight);
        var before = open.Nav.History.Count;

        Tick(open.Cut, "Match confidence", "Not matched", true);

        Assert.Equal("movies?conf=unmatched", open.Nav.ToBaseRelativePath(open.Nav.Uri));
        Assert.Equal(before, open.Nav.History.Count);   // replaced in place: a push would have made it longer
        Assert.True(open.Nav.History.First().Options.ReplaceHistoryEntry);
    }

    [Fact]
    public void TypingIsWrittenOnceTheDebounceHasFiredAndAnEmptyBoxDropsTheParameter()
    {
        var open = Render(Eight);

        open.Cut.Find("#q").Input("alp");
        Assert.DoesNotContain("q=", open.Nav.Uri);
        open.Clock.Advance(TimeSpan.FromMilliseconds(Movies.FilterDebounceMs));
        open.Cut.WaitForAssertion(() => Assert.EndsWith("movies?q=alp", open.Nav.Uri));

        open.Cut.Find("#q").Input("");
        open.Clock.Advance(TimeSpan.FromMilliseconds(Movies.FilterDebounceMs));
        open.Cut.WaitForAssertion(() => Assert.Equal("movies", open.Nav.ToBaseRelativePath(open.Nav.Uri)));
        Assert.DoesNotContain("q=", open.Nav.Uri);
    }

    [Fact]
    public void EveryFacetAndTheSortHaveTheirOwnParameter()
    {
        var open = Render(Eight);

        Tick(open.Cut, "Genre", "Drama", true);
        Tick(open.Cut, "Decade", "1990s", true);
        Tick(open.Cut, "Decade", "Year unknown", true);
        Tick(open.Cut, "Match confidence", "Needs review", true);
        open.Cut.Find("#sort").Change("runtime");

        Assert.Equal("movies?genre=18&decade=1990&decade=unknown&conf=uncertain&sort=runtime",
                     open.Nav.ToBaseRelativePath(open.Nav.Uri));
    }

    [Fact]
    public void ClearingEveryChoiceLeavesTheBareAddress()
    {
        var open = Render(Eight);
        Tick(open.Cut, "Genre", "Drama", true);
        Tick(open.Cut, "Match confidence", "Not matched", true);

        Tick(open.Cut, "Genre", "Drama", false);
        Tick(open.Cut, "Match confidence", "All titles", true);

        Assert.Equal("movies", open.Nav.ToBaseRelativePath(open.Nav.Uri));
    }

    // ================================================================ the address, read

    [Fact]
    public void TheAddressIsAFilterAnyoneCanBookmark()
    {
        var open = Render(Eight, "/movies?conf=unmatched");

        Assert.Equal(new[] { "Echo", "Golf" }, Titles(open.Cut));

        var radio = Box(open.Cut, "Match confidence").QuerySelectorAll("input").Single(r => r.HasAttribute("checked"));
        Assert.Equal("Not matched", radio.ParentElement!.TextContent.Trim());
    }

    [Fact]
    public void EveryParameterizReadOnArrivalAndReachesItsControl()
    {
        // r: Bravo, Charlie, Foxtrot (by title). Drama or Comedy keeps all three; the 1990s or 2000s keeps all
        // three; year order, newest first, is what tells the sort parameter was read.
        var open = Render(Eight, "/movies?q=r&genre=18&genre=35&decade=1990&decade=2000&sort=year");

        Assert.Equal(new[] { "Foxtrot", "Charlie", "Bravo" }, Titles(open.Cut));
        Assert.Equal("r", open.Cut.Find("#q").GetAttribute("value"));
        Assert.Equal(new[] { "Comedy", "Drama" }, Box(open.Cut, "Genre").QuerySelectorAll("input[checked]")
            .Select(c => c.ParentElement!.TextContent.Trim()).Order());
        Assert.Equal(new[] { "1990s", "2000s" }, Box(open.Cut, "Decade").QuerySelectorAll("input[checked]")
            .Select(c => c.ParentElement!.TextContent.Trim()).Order());
        Assert.Equal("year", open.Cut.FindAll("#sort option").Single(o => o.HasAttribute("selected")).GetAttribute("value"));
    }

    [Fact]
    public void AValueTheRouterCannotConvertIsJunkToIgnoreAndNeverAnUnhandledException()
    {
        var open = Render(Eight, "/movies?genre=abc&genre=&page=xyz&conf=bogus&sort=nope&decade=zz&decade=-1&q=%20");

        Assert.Equal(8, Titles(open.Cut).Length);
        Assert.DoesNotContain(open.Cut.FindAll("[role=alert]"), a => a.TextContent.Trim().Length > 0);
    }

    [Fact]
    public void ARepeatedScalarParameterizStillAFilterAndNotACrash()
    {
        var open = Render(Eight, "/movies?conf=unmatched&conf=uncertain&q=a&q=b&page=1&page=2&sort=year&sort=title");

        Assert.NotEmpty(Titles(open.Cut).Concat(open.Cut.FindAll(".no-match p").Select(p => p.TextContent)));
    }

    /// <remarks>
    /// A genre id the catalog's meta does not name has no control to untick it, and a filter nobody can see or
    /// remove must not be silently emptying the list.
    /// </remarks>
    [Fact]
    public void AGenreTheMetaDoesNotNameIsNotAppliedBecauseNobodyCouldUntickIt()
    {
        var open = Render(Eight, "/movies?genre=999");

        Assert.Equal(8, Titles(open.Cut).Length);
        Assert.Empty(open.Cut.FindAll(".no-match"));
    }

    [Fact]
    public void WithNoGenreNamesAGenreInTheAddressIsIgnoredAndTheOtherFacetsStillApply()
    {
        var open = Render(Eight, "/movies?genre=18&conf=uncertain", meta: null);

        Assert.Equal(new[] { "Delta", "Foxtrot" }, Titles(open.Cut));
    }

    [Fact]
    public void FollowingALinkToAnotherFilterFollowsItEvenWithTheBoxHalfTyped()
    {
        var open = Render(Eight);
        open.Cut.Find("#q").Input("abc");          // pending, not yet applied

        open.Nav.NavigateTo("/movies?conf=unmatched");

        open.Cut.WaitForAssertion(() => Assert.Equal(new[] { "Echo", "Golf" }, Titles(open.Cut)));
        Assert.Equal(string.Empty, open.Cut.Find("#q").GetAttribute("value"));

        // And the half-typed text did not survive to be applied a moment later.
        open.Clock.Advance(TimeSpan.FromSeconds(5));
        Assert.Equal("movies?conf=unmatched", open.Nav.ToBaseRelativePath(open.Nav.Uri));
    }

    /// <remarks>
    /// The page's own write comes back to it as an address. If it were adopted like a link, the box would
    /// snap back to the text it held a debounce ago and eat what was typed since. An address that says what
    /// the page last wrote -- whatever else it carries -- is that echo, and is left alone.
    /// </remarks>
    [Fact]
    public void TheEchoOfThePagesOwnWriteDoesNotOverwriteWhatIsBeingTyped()
    {
        var open = Render(Eight);
        open.Cut.Find("#q").Input("al");
        open.Clock.Advance(TimeSpan.FromMilliseconds(Movies.FilterDebounceMs));
        open.Cut.WaitForAssertion(() => Assert.EndsWith("movies?q=al", open.Nav.Uri));

        open.Cut.Find("#q").Input("alp");                         // typed since the write, not yet applied
        open.Nav.NavigateTo("/movies?q=al&utm_source=echo", replace: true);   // the same state, arriving late

        Assert.Equal("alp", open.Cut.Find("#q").GetAttribute("value"));
    }

    // ================================================================ the address arriving late

    /// <summary>
    /// Renders with a navigation manager that reports a navigation to the router only when told to, which is the
    /// order a browser gives: the page writes, a keystroke can be dispatched, and THEN the router says the
    /// address changed. See <see cref="DeferredNavigationManager"/>.
    /// </summary>
    private (Open Open, DeferredNavigationManager Nav) RenderWithALateEcho(IEnumerable<Film> films, string address = "/movies")
    {
        var late = new DeferredNavigationManager();
        Services.AddSingleton<NavigationManager>(late);

        var (clock, stub) = this.AddAnnouncerAndCatalog(StubCatalog.Json(Json(films)));
        stub.Serves(StubCatalog.Meta, StubCatalog.Json(Meta));

        var cut = this.RenderAppAt(address);
        late.BootFinished();

        return (new Open(cut, clock, Services.GetRequiredService<BunitNavigationManager>(), stub), late);
    }

    /// <remarks>
    /// The double's own contract, because every test beside it leans on it: a write moves the browser and not the
    /// manager. Blazor WebAssembly sets <c>Uri</c> when the location change is reported, so between the write and the
    /// report <c>Uri</c> is still the OLD address, and that is the half of the browser ordering the earlier version of
    /// the double got wrong by moving it at once.
    /// </remarks>
    [Fact]
    public async Task AWriteMovesTheBrowserAndNotTheManagersAddressUntilTheRouterIsTold()
    {
        var (open, late) = RenderWithALateEcho(Eight);

        open.Cut.Find("#q").Input("al");
        open.Clock.Advance(TimeSpan.FromMilliseconds(Movies.FilterDebounceMs));
        open.Cut.WaitForAssertion(() => Assert.EndsWith("movies?q=al", late.BrowserAddress));

        Assert.EndsWith("/movies", late.Uri);

        await open.Cut.InvokeAsync(late.Deliver);

        Assert.EndsWith("movies?q=al", late.Uri);
    }

    /// <remarks>
    /// THE INTERLEAVING THAT MAKES SEARCH UNUSABLE IF IT IS WRONG. The page writes q=al, the visitor types one
    /// more letter, and only then does the router report the address. If that report were adopted like a link
    /// the box would snap back to "al" and the letter would be gone -- on every pause in typing.
    /// </remarks>
    [Fact]
    public async Task AnEchoThatArrivesAfterMoreTypingDoesNotEatIt()
    {
        var (open, late) = RenderWithALateEcho(Eight);

        open.Cut.Find("#q").Input("al");
        open.Clock.Advance(TimeSpan.FromMilliseconds(Movies.FilterDebounceMs));
        open.Cut.WaitForAssertion(() => Assert.EndsWith("movies?q=al", late.BrowserAddress));

        open.Cut.Find("#q").Input("alp");      // typed after the write...
        await open.Cut.InvokeAsync(late.Deliver);   // ...and before the router reports it

        Assert.Equal("alp", open.Cut.Find("#q").GetAttribute("value"));

        open.Clock.Advance(TimeSpan.FromMilliseconds(Movies.FilterDebounceMs));
        open.Cut.WaitForAssertion(() => Assert.EndsWith("movies?q=alp", late.BrowserAddress));
        await open.Cut.InvokeAsync(late.Deliver);
        Assert.Equal(new[] { "Alpha" }, Titles(open.Cut));
        Assert.Equal("alp", open.Cut.Find("#q").GetAttribute("value"));
    }

    /// <remarks>
    /// R-J, with the router's report held back. With the echo delivered at once the address itself puts the page
    /// right, and a page that forgot to reset would be corrected by the very navigation it wrote. Here nothing has
    /// been reported yet, so the reset has to have happened in the page.
    /// </remarks>
    [Theory]
    [InlineData("filter")]
    [InlineData("sort")]
    public void AChangeReturnsToPageOneBeforeTheRouterHasReportedAnything(string change)
    {
        var (open, late) = RenderWithALateEcho(Bulk(130));
        Next(open.Cut);
        Assert.Equal("Page 2 of 3", PageLabel(open.Cut));

        if (change == "filter")
        {
            open.Cut.Find("#q").Input("Film 0");   // 99 films: two pages, so page 2 would still be in range
            open.Clock.Advance(TimeSpan.FromMilliseconds(Movies.FilterDebounceMs));
            open.Cut.WaitForAssertion(() => Assert.Equal("Page 1 of 2", PageLabel(open.Cut)));
        }
        else
        {
            open.Cut.Find("#sort").Change("year");
            Assert.Equal("Page 1 of 3", PageLabel(open.Cut));
        }

        Assert.DoesNotContain("page=", late.BrowserAddress);
    }

    [Fact]
    public async Task ThePagersEchoDoesNotEatTheTextEitherAndAFilterEchoDoesNotMovePages()
    {
        var (open, late) = RenderWithALateEcho(Bulk(130));

        Next(open.Cut);                         // writes page=2
        open.Cut.Find("#q").Input("Film 0");    // typed before the echo, not yet applied
        await open.Cut.InvokeAsync(late.Deliver);

        Assert.Equal("Film 0", open.Cut.Find("#q").GetAttribute("value"));
        Assert.Equal("Page 2 of 3", PageLabel(open.Cut));
    }

    [Fact]
    public void AnAddressChangeOverAnEmptyLibraryDoesNotSpeakAboutAFilter()
    {
        var open = Render([]);
        Settle(open);

        open.Nav.NavigateTo("/movies?q=x");
        Settle(open);

        Assert.Equal("The library is empty.", Spoken().StatusText);
    }

    // ================================================================ the page number

    /// <summary>
    /// The pager ABOVE the tiles, which is the one every press in this file uses. There are two of them
    /// now; that the one below does the same thing is PosterGridTests' claim, over the component that
    /// renders both from one fragment.
    /// </summary>
    private const string AbovePager = "nav[aria-label='Pagination, above the movies']";

    private static string PageLabel(IRenderedComponent<MovieLibrary.Web.App> cut) =>
        cut.Find(AbovePager + " span").TextContent.Trim();

    private static void Next(IRenderedComponent<MovieLibrary.Web.App> cut) =>
        cut.FindAll(AbovePager + " button").Single(b => b.TextContent.Trim() == "Next").Click();

    [Fact]
    public void PagingIsWrittenToTheAddress()
    {
        var open = Render(Bulk(130));

        Next(open.Cut);

        Assert.Equal("movies?page=2", open.Nav.ToBaseRelativePath(open.Nav.Uri));
        Assert.Equal("Page 2 of 3", PageLabel(open.Cut));
    }

    /// <remarks>
    /// R-H. The grid builds its announcement from the number it raised, so a page that clamped or overrode it
    /// would have the grid say a page the visitor is not on. Every page the grid raises is adopted as given, to the
    /// last, and the sentence it speaks is about the page that is on screen.
    /// </remarks>
    [Fact]
    public void EveryPageTheGridRaisesIsAdoptedAsGivenAndTheSentenceDescribesThePageOnScreen()
    {
        var open = Render(Bulk(130));

        Next(open.Cut);
        Next(open.Cut);

        Assert.Equal("Page 3 of 3", PageLabel(open.Cut));
        Assert.Equal("movies?page=3", open.Nav.ToBaseRelativePath(open.Nav.Uri));
        Assert.Equal("Film 121", Titles(open.Cut)[0]);

        Settle(open);
        open.Cut.WaitForAssertion(() =>
            Assert.Equal("Page 3 of 3. Showing 121 to 130 of 130 movies.", Status(open)));
    }

    [Fact]
    public void APageInTheAddressIsReadOnArrival()
    {
        var open = Render(Bulk(130), "/movies?page=3");

        Assert.Equal("Page 3 of 3", PageLabel(open.Cut));
        Assert.Equal(10, Titles(open.Cut).Length);
    }

    /// <remarks>R-J. Filtering to ten films while on page 2 must not leave page=2 in the address.</remarks>
    [Fact]
    public void ChangingAFilterReturnsToTheFirstPageAndDropsThePageFromTheAddress()
    {
        var open = Render(Bulk(130));
        Next(open.Cut);
        Assert.Equal("Page 2 of 3", PageLabel(open.Cut));

        open.Cut.Find("#q").Input("Film 12");
        open.Clock.Advance(TimeSpan.FromMilliseconds(Movies.FilterDebounceMs));

        open.Cut.WaitForAssertion(() => Assert.Equal(10, Titles(open.Cut).Length));
        Assert.Equal("Showing 1–10 of 10 movies.", open.Cut.Find("p.count").TextContent.Trim());
        Assert.DoesNotContain("page=", open.Nav.Uri);
    }

    /// <remarks>The caller's ruling: sort is not a filter, but re-sorting on page 2 must not show a different 60 films unannounced.</remarks>
    [Fact]
    public void ChangingTheSortAlsoReturnsToTheFirstPage()
    {
        var open = Render(Bulk(130));
        Next(open.Cut);

        open.Cut.Find("#sort").Change("runtime");

        Assert.Equal("Page 1 of 3", PageLabel(open.Cut));
        Assert.DoesNotContain("page=", open.Nav.Uri);
        Assert.Contains("sort=runtime", open.Nav.Uri);
    }

    /// <remarks>
    /// R-J, the other side: the grid heals a page that is out of range, silently, and raises the clamped number.
    /// The page adopts it and writes it, so a deep link to page 99 ends with the address saying page 3.
    /// </remarks>
    [Fact]
    public void ADeepLinkPastTheLastPageIsHealedAndTheAddressSaysSo()
    {
        var open = Render(Bulk(130), "/movies?page=99");

        open.Cut.WaitForAssertion(() => Assert.Equal("Page 3 of 3", PageLabel(open.Cut)));
        Assert.Equal("movies?page=3", open.Nav.ToBaseRelativePath(open.Nav.Uri));

        // Silent: the only thing ever said is the opening count, never a page the visitor did not ask for.
        Settle(open);
        Assert.Equal("The library holds 130 movies.", Spoken().StatusText);
    }

    // ================================================================ how many to a page

    private static AngleSharp.Dom.IElement Picker(IRenderedComponent<MovieLibrary.Web.App> cut) =>
        cut.Find("#page-size");

    private static string Relative(Open open) => open.Nav.ToBaseRelativePath(open.Nav.Uri);

    /// <remarks>
    /// The wall offers the picker because the PAGE owns the size: it reads it from the address and writes
    /// it back. PosterGridTests owns what the control is; this is that this wall has one at all.
    /// </remarks>
    [Fact]
    public void TheWallOffersThePicker()
    {
        var open = Render(Bulk(130));

        Assert.Equal("60", Picker(open.Cut).GetAttribute("value"));
        Assert.Equal("Movies per page", open.Cut.Find("label[for=page-size]").TextContent.Trim());
    }

    /// <remarks>
    /// A size he chose on his phone arrives in the link he sends himself, which is the whole reason it is
    /// in the address rather than in a field.
    /// </remarks>
    [Fact]
    public void ASizeInTheAddressIsReadOnArrival()
    {
        var open = Render(Bulk(130), "/movies?size=20");

        Assert.Equal(20, Titles(open.Cut).Length);
        Assert.Equal("Page 1 of 7", PageLabel(open.Cut));
        Assert.Equal("20", Picker(open.Cut).GetAttribute("value"));
    }

    /// <remarks>
    /// A size nothing offers shows the default, and the picker shows the default with it: a control
    /// reading 7 over a wall paged at 60 would deny what is on screen. The address keeps the junk until
    /// the next write, exactly as a junk <c>conf</c> or <c>genre</c> does.
    /// </remarks>
    [Fact]
    public void AnUnofferedSizeInTheAddressShowsTheDefault()
    {
        var open = Render(Bulk(130), "/movies?size=7");

        Assert.Equal(60, Titles(open.Cut).Length);
        Assert.Equal("60", Picker(open.Cut).GetAttribute("value"));
    }

    /// <remarks>
    /// <b>The place is kept and the pair is written once.</b> Page 2 at sixty starts at film 61, and so
    /// does page 4 at twenty -- so the reader is still looking at the title he was looking at. The address
    /// carries both numbers, which is one navigation: two would leave the new size at the old page on the
    /// history stack, and the wall would adopt that in between.
    /// </remarks>
    [Fact]
    public void ChoosingASizeWritesBothNumbersAndKeepsThePlace()
    {
        var open = Render(Bulk(130));
        Next(open.Cut);
        Assert.Equal("Film 061", Titles(open.Cut)[0]);

        Picker(open.Cut).Change("20");

        Assert.Equal("movies?page=4&size=20", Relative(open));
        Assert.Equal("Film 061", Titles(open.Cut)[0]);
        Assert.Equal(20, Titles(open.Cut).Length);
    }

    /// <remarks>
    /// Narrowing the list is not a change of mind about how much of it to show at once, so a filter change
    /// keeps the size -- and still returns to page 1, which is the other half of the same write.
    /// </remarks>
    [Fact]
    public void AFilterChangeKeepsTheSizeAndStillReturnsToPageOne()
    {
        var open = Render(Bulk(130), "/movies?size=20&page=4");

        open.Cut.Find("#q").Input("Film 1");
        open.Clock.Advance(TimeSpan.FromMilliseconds(Movies.FilterDebounceMs));

        open.Cut.WaitForAssertion(() => Assert.Equal(20, Titles(open.Cut).Length));

        // The size keeps the place it already had in the address: GetUriWithQueryParameters rewrites a
        // parameter where it stands and only appends the ones that were not there.
        Assert.Equal("movies?size=20&q=Film%201", Relative(open));
    }

    /// <remarks>
    /// <b>An address differing ONLY in its size is adopted</b>, which is the case the size being part of
    /// the canonical signature exists for: without it this address compares equal to what the page last
    /// wrote, reads as the page's own echo, and the wall stays at sixty while the address says twenty.
    /// </remarks>
    [Fact]
    public void AnAddressThatChangesOnlyTheSizeIsAdoptedRatherThanReadAsAnEcho()
    {
        var open = Render(Bulk(130));
        Assert.Equal(60, Titles(open.Cut).Length);

        open.Nav.NavigateTo("/movies?size=20");

        open.Cut.WaitForAssertion(() => Assert.Equal(20, Titles(open.Cut).Length));
        Assert.Equal("20", Picker(open.Cut).GetAttribute("value"));
    }

    // ================================================================ saying how many

    private string Status(Open open) => open.Cut.Find("#status-announcer").TextContent;

    /// <summary>Lets the opening count be delivered, so what is read afterwards is the filter's own.</summary>
    private void Opened(Open open)
    {
        Settle(open);
        open.Cut.WaitForAssertion(() => Assert.Equal("The library holds 8 movies.", Status(open)));
    }

    /// <remarks>
    /// The two numbers, as literals. Every other test here builds its timeline FROM these constants -- and a
    /// constant is inlined into the assembly that reads it, so a test that steps "AnnounceDebounceMs - 1" follows
    /// the constant wherever it is changed to and cannot notice. The brief's figures are the contract: filter at
    /// about 150 ms so the grid feels immediate, announce at about 750 ms so a screen reader user hears the count
    /// once and not a stream of interruptions per keystroke. The gap between them is the point.
    /// </remarks>
    [Fact]
    public void TheTwoDebouncesAreTheBriefsFiguresAndTheGapBetweenThemIsWideEnoughToMatter()
    {
        Assert.Equal(150, Movies.FilterDebounceMs);
        Assert.Equal(750, Movies.AnnounceDebounceMs);
        Assert.True(Movies.AnnounceDebounceMs - Movies.FilterDebounceMs >= 5 * Announcer.SettleDelay.TotalMilliseconds);
    }

    /// <summary>
    /// Moves the clock in small steps, letting the page process whatever each step fired before the next. A timer
    /// callback hands its work to the renderer's dispatcher, so one big Advance would fire a callback and return
    /// before it had run -- and a clock that has already jumped past an announcement's settle delay would never
    /// see it armed. A test of "not yet" needs the page to have done everything it was going to do by then.
    /// </summary>
    private static async Task Step(Open open, int milliseconds)
    {
        for (var elapsed = 0; elapsed < milliseconds; elapsed += 10)
        {
            open.Clock.Advance(TimeSpan.FromMilliseconds(Math.Min(10, milliseconds - elapsed)));
            await open.Cut.InvokeAsync(() => { });
        }
    }

    [Fact]
    public async Task TheCountIsAnnouncedOnTheLongerDebounceAndNotBefore()
    {
        var open = Render(Eight);
        Opened(open);

        Tick(open.Cut, "Match confidence", "Needs review", true);

        // Filtered at once, then silent until the announce debounce AND the settle delay behind it have passed...
        Assert.Equal(new[] { "Delta", "Foxtrot" }, Titles(open.Cut));
        await Step(open, Movies.AnnounceDebounceMs - 1);
        Assert.Equal("The library holds 8 movies.", Spoken().StatusText);

        // ...then one polite statement.
        await Step(open, 1 + (int)Announcer.SettleDelay.TotalMilliseconds);
        open.Cut.WaitForAssertion(() => Assert.Equal("2 movies match.", Status(open)));
    }

    [Fact]
    public void ATypingBurstIsOneAnnouncementAboutTheFinalCount()
    {
        var open = Render(Eight);
        Opened(open);
        var said = new List<string>();
        Spoken().Changed += () => said.Add(Spoken().StatusText);

        foreach (var typed in new[] { "c", "ch", "cha", "char" })
        {
            open.Cut.Find("#q").Input(typed);
            open.Clock.Advance(TimeSpan.FromMilliseconds(100));
        }

        Settle(open);

        open.Cut.WaitForAssertion(() => Assert.Equal("1 movie matches.", Status(open)));
        Assert.Single(said, s => s.Length > 0);
    }

    /// <remarks>
    /// The announce debounce RESTARTS on every change, which a burst of keystrokes cannot show -- the 150 ms filter
    /// debounce has already folded those into one change by the time anything is announced. Two facets ticked
    /// 300 ms apart are two changes inside one announce window: the first count (3) must never be spoken, the
    /// second (5) must be spoken once, and not at 750 ms after the first change but 750 ms after the last.
    /// </remarks>
    [Fact]
    public async Task TwoChangesInQuickSuccessionAreOneAnnouncementAboutTheLastCountAndTheClockRestarts()
    {
        var open = Render(Eight);
        Opened(open);
        var said = new List<string>();
        Spoken().Changed += () => said.Add(Spoken().StatusText);

        Tick(open.Cut, "Genre", "Drama", true);                        // 3 films
        await Step(open, 300);
        Tick(open.Cut, "Genre", "Comedy", true);                       // 5 films

        // 750 ms after the FIRST change, and plenty for its settle delay: still the opening sentence.
        await Step(open, Movies.AnnounceDebounceMs - 300 + (int)Announcer.SettleDelay.TotalMilliseconds + 10);
        Assert.Equal("The library holds 8 movies.", Spoken().StatusText);

        await Step(open, 300);
        open.Cut.WaitForAssertion(() => Assert.Equal("5 movies match.", Status(open)));
        Assert.Single(said, s => s.Length > 0);
        Assert.DoesNotContain(said, s => s.StartsWith("3 titles", StringComparison.Ordinal));
    }

    [Theory]
    [InlineData("a", "4 movies match.")]
    [InlineData("alpha", "1 movie matches.")]
    [InlineData("zzz", "No movies match these filters.")]
    public void SingularPluralAndZeroEachHaveTheirOwnForm(string query, string expected)
    {
        var open = Render(Eight);
        Opened(open);

        open.Cut.Find("#q").Input(query);
        Settle(open);

        open.Cut.WaitForAssertion(() => Assert.Equal(expected, Status(open)));
    }

    /// <remarks>
    /// R-G. The grid announces its own page changes through the same region. A filter that also said "Page 1 of
    /// 3" would be two statements racing for one region, and the visitor would hear one of them, unpredictably.
    /// </remarks>
    [Fact]
    public void AFilterChangeAnnouncesTheCountAndNeverAPage()
    {
        var open = Render(Bulk(130));
        Next(open.Cut);
        Settle(open);
        Assert.StartsWith("Page 2 of 3.", Status(open));

        var said = new List<string>();
        Spoken().Changed += () => said.Add(Spoken().StatusText);

        open.Cut.Find("#q").Input("Film 1");
        Settle(open);

        open.Cut.WaitForAssertion(() => Assert.Equal("31 movies match.", Status(open)));
        Assert.DoesNotContain(said, s => s.Contains("Page", StringComparison.Ordinal));
    }

    /// <remarks>
    /// R-G from the OTHER direction, the order the test above does not cover. A change to the list arms the 750 ms
    /// count; a pager press inside that window puts the grid's sentence into the same region. Early in the window
    /// the visitor hears the page and then, a moment later, a count for something they did not just do. In the last
    /// settle delay of it the count arrives while the page sentence is still waiting, supersedes it, and the press
    /// is never spoken at all. The count is already on screen in the grid's head and the press is the visitor's
    /// latest act, so the press wins: its sentence is the only thing said, at either end of the window.
    /// Every film matches "Film", so the list changes without losing its second page. The two figures are
    /// literals on purpose (the window is 750 ms, pinned above): 300 is early, and 700 is the last 50 ms of it,
    /// inside the 100 ms settle delay the page sentence is still waiting out.
    /// </remarks>
    [Theory]
    [InlineData(300)]
    [InlineData(700)]
    public async Task APagerPressInsideTheCountWindowOfATypedFilterIsTheOnlyThingSaid(int pressedAfter)
    {
        var open = Render(Bulk(130));

        await AssertThePressIsTheOnlyThingSaid(open, pressedAfter, async () =>
        {
            open.Cut.Find("#q").Input("Film");
            await Step(open, Movies.FilterDebounceMs);               // applied now: the count window opens here
        });
    }

    /// <remarks>
    /// The same window opened the other way, by an address followed. This is the route that proves the guard on a
    /// correction is put away again: if it were left up after the render that carried the address's page, the
    /// press would be treated as one more correction and the count would eat it.
    /// </remarks>
    [Theory]
    [InlineData(300)]
    [InlineData(700)]
    public async Task APagerPressInsideTheCountWindowOfAFollowedLinkIsTheOnlyThingSaid(int pressedAfter)
    {
        var open = Render(Bulk(130));

        await AssertThePressIsTheOnlyThingSaid(open, pressedAfter, () =>
        {
            open.Nav.NavigateTo("/movies?q=Film");
            return Task.CompletedTask;
        });
    }

    private async Task AssertThePressIsTheOnlyThingSaid(Open open, int pressedAfter, Func<Task> changeTheList)
    {
        Settle(open);                                                // the opening sentence is out of the way
        var said = new List<string>();
        Spoken().Changed += () => said.Add(Spoken().StatusText);

        await changeTheList();
        Assert.Equal("Page 1 of 3", PageLabel(open.Cut));

        await Step(open, pressedAfter);
        Next(open.Cut);
        await Step(open, 1000);

        open.Cut.WaitForAssertion(() =>
            Assert.Equal("Page 2 of 3. Showing 61 to 120 of 130 movies.", Status(open)));
        Assert.DoesNotContain(said, s => s.Contains("movies match", StringComparison.Ordinal));
        Assert.Single(said, s => s.Length > 0);
    }

    /// <remarks>
    /// The other half of the fix above, and why it cannot simply stop the count on every PageChanged: the grid
    /// raises it to correct a page that is out of range as well as for a press, and a correction says nothing. A
    /// link followed over a live page that narrows the list AND names a page past its end arms the count and then
    /// has the grid correct the page in the same render. If that correction stopped the count, the visitor would
    /// be told nothing about a list that just changed under them.
    /// </remarks>
    [Fact]
    public void ALinkThatNarrowsTheListAndNamesAPagePastItsEndStillSpeaksTheCount()
    {
        var open = Render(Bulk(130));
        Settle(open);

        open.Nav.NavigateTo("/movies?q=Film%201&page=99");
        Settle(open);

        open.Cut.WaitForAssertion(() => Assert.Equal("31 movies match.", Status(open)));
        Assert.Equal(31, Titles(open.Cut).Length);
    }

    /// <remarks>R-L, and one number in one block of text: the same grouping as the grid's head under it.</remarks>
    [Theory]
    [InlineData("en-US", "1,456 movies match.", "Showing 1–60 of 1,456 movies.")]
    [InlineData("de-DE", "1.456 movies match.", "Showing 1–60 of 1.456 movies.")]
    public void TheCountFollowsTheBrowsersCultureLikeTheGridHeadBeneathIt(string culture, string spoken, string head)
    {
        using var scope = new CultureScope(culture);
        var open = Render(Bulk(1456));
        Settle(open);

        open.Cut.Find("#q").Input("Film");
        Settle(open);

        open.Cut.WaitForAssertion(() => Assert.Equal(spoken, Status(open)));
        Assert.Equal(head, open.Cut.Find("p.count").TextContent.Trim());
    }

    [Fact]
    public void ReSortingChangesTheOrderAndSaysNothingBecauseTheCountIsTheSame()
    {
        var open = Render(Eight);
        Opened(open);

        open.Cut.Find("#sort").Change("year");
        Settle(open);

        Assert.Equal("The library holds 8 movies.", Status(open));
    }

    [Theory]
    [InlineData("/movies?sort=year")]
    [InlineData("/movies?page=2&sort=runtime")]
    [InlineData("/movies?utm_source=mail")]
    public void FollowingALinkThatLeavesTheSelectionAloneSaysNothing(string link)
    {
        var open = Render(Eight);
        Opened(open);

        open.Nav.NavigateTo(link);
        Settle(open);

        Assert.Equal("The library holds 8 movies.", Spoken().StatusText);
    }

    [Fact]
    public void AnAddressThatArrivesWithAFilterSaysTheFilteredCountAndNotTheLibrarysTotal()
    {
        var open = Render(Eight, "/movies?conf=unmatched");
        Settle(open);

        Assert.Equal("2 movies match.", Status(open));
        Assert.Equal("The library holds 8 movies.", open.Cut.Find(".catalog-state p").TextContent.Trim());
    }

    [Fact]
    public void FollowingALinkAnnouncesTheNewCount()
    {
        var open = Render(Eight);
        Opened(open);

        open.Nav.NavigateTo("/movies?conf=uncertain");
        Settle(open);

        open.Cut.WaitForAssertion(() => Assert.Equal("2 movies match.", Status(open)));
    }

    /// <remarks>R7: whoever writes a standing statement clears it. A count still waiting out its debounce must not land on the next page.</remarks>
    [Fact]
    public async Task LeavingThePageWithACountPendingSpeaksNothingAtAll()
    {
        var open = Render(Eight);
        Opened(open);

        Tick(open.Cut, "Match confidence", "Needs review", true);   // arms the 750ms announcement
        await DisposeComponentsAsync();
        Settle(open);

        Assert.Equal(string.Empty, Spoken().StatusText);
    }

    [Fact]
    public async Task LeavingThePageWithATypedFilterPendingNeitherFiltersNorWritesTheAddress()
    {
        var open = Render(Eight);
        var uri = open.Nav.Uri;

        open.Cut.Find("#q").Input("alp");
        await DisposeComponentsAsync();
        open.Clock.Advance(TimeSpan.FromSeconds(5));

        Assert.Equal(uri, open.Nav.Uri);
    }

    // ================================================================ zero results

    private static void Type(Open open, string text)
    {
        open.Cut.Find("#q").Input(text);
        open.Clock.Advance(TimeSpan.FromMilliseconds(Movies.FilterDebounceMs));
    }

    [Fact]
    public void FilteringToNothingIsATextAndAButtonNotAnEmptyGrid()
    {
        var open = Render(Eight);

        Type(open, "zzz");

        open.Cut.WaitForAssertion(() => Assert.Equal("No movies match these filters.",
                                                     open.Cut.Find(".no-match p").TextContent.Trim()));
        Assert.Empty(open.Cut.FindAll("ul.grid"));
        Assert.Empty(open.Cut.FindAll("nav.pager"));
        Assert.Empty(open.Cut.FindAll("p.count"));
        Assert.Equal("Clear all filters", open.Cut.Find(".no-match button").TextContent.Trim());
        Assert.NotNull(open.Cut.Find("search"));   // the panel stays: the visitor has to be able to widen the search
    }

    /// <remarks>R-I: the focus call lands on an element that cannot take focus unless it carries the attribute.</remarks>
    [Fact]
    public void TheNoMatchParagraphCanTakeFocus()
    {
        var open = Render(Eight);
        Type(open, "zzz");

        open.Cut.WaitForAssertion(() => Assert.Equal("-1", open.Cut.Find(".no-match p").GetAttribute("tabindex")));
    }

    [Fact]
    public void TheNoMatchSentenceIsTheOneConstantSeenAndSpoken()
    {
        var open = Render(Eight);
        Type(open, "zzz");

        open.Cut.WaitForAssertion(() => Assert.Equal(Movies.NoMatch, open.Cut.Find(".no-match p").TextContent.Trim()));
        Assert.Equal(Movies.NoMatch, Movies.CountSentence(0, FilterState.Default));
    }

    /// <remarks>
    /// R-I and R9. The pager is removed with the grid, so a pager button that held focus takes it with it. When
    /// the focus helper says nobody has moved focus (what a removed button leaves behind), it lands on the
    /// paragraph, and that move IS the announcement (R3): the same words are not also sent to the region.
    /// </remarks>
    [Fact]
    public void WhenFocusWasLostWithThePagerItMovesToTheParagraphAndTheSentenceIsNotSpokenTwice()
    {
        JSInterop.Setup<bool>(FocusHelper, _ => true).SetResult(true);
        var open = Render(Eight);
        Opened(open);

        Type(open, "zzz");
        open.Cut.WaitForAssertion(() => Assert.Single(open.Cut.FindAll(".no-match p")));
        Settle(open);

        var call = JSInterop.Invocations[FocusHelper].Last();
        Assert.Equal(new[] { "#main-content", "#app h1" }, call.Arguments[1]);

        // The region is EMPTY: the grid cleared the opening count on its way out (R7), and the paragraph focus
        // landed on is read as it takes focus, so the same words are not sent to the region as well (R3). The
        // twin of this test, where the helper refuses, is the one that proves the sentence is spoken when
        // nothing else will speak it.
        Assert.Equal(string.Empty, Status(open));
    }

    /// <remarks>
    /// And when it did NOT move -- a visitor typing in the search box still holds focus there -- the sentence is
    /// spoken instead. Stealing focus from a field mid-word is worse than the thing it would fix.
    /// </remarks>
    [Fact]
    public void WhenTheVisitorIsStillTypingFocusStaysPutAndTheSentenceIsSpokenInstead()
    {
        JSInterop.Setup<bool>(FocusHelper, _ => true).SetResult(false);
        var open = Render(Eight);
        Opened(open);

        Type(open, "zzz");
        Settle(open);

        open.Cut.WaitForAssertion(() => Assert.Equal(Movies.NoMatch, Status(open)));
    }

    /// <remarks>
    /// An address that arrives at nothing. FocusOnNavigate has put focus on the h1, which the helper counts as
    /// "the page's own", so it moves on to the paragraph -- and the sentence is then read as it takes focus, and
    /// is not also announced. Where the helper refuses, the announcement is all there is, so it is spoken.
    /// </remarks>
    [Theory]
    [InlineData(true, "")]
    [InlineData(false, "No movies match these filters.")]
    public void AnAddressThatArrivesAtNothingIsSaidOnceWhicheverWayFocusWent(bool helperMoves, string spoken)
    {
        JSInterop.Setup<bool>(FocusHelper, _ => true).SetResult(helperMoves);

        var open = Render(Eight, "/movies?q=zzz");
        Settle(open);

        open.Cut.WaitForAssertion(() => Assert.Equal(spoken, Status(open)));
        Assert.Single(JSInterop.Invocations[FocusHelper]);
    }

    /// <remarks>
    /// The focus call is interop, so the page is suspended at an await while it is in flight, and a render can
    /// arrive in that window. That render's after-render pass must neither ask for focus a second time nor make
    /// the opening announcement the first pass is still deciding about: it would say the sentence that the focus
    /// move, completing a moment later, is about to say as well.
    /// </remarks>
    [Fact]
    public async Task ARenderWhileTheFocusCallIsInFlightNeitherAsksTwiceNorSpeaksTwice()
    {
        var pending = JSInterop.Setup<bool>(FocusHelper, _ => true);
        var open = Render(Eight, "/movies?q=zzz");
        Assert.Single(JSInterop.Invocations[FocusHelper]);          // asked once, and not answered

        open.Cut.Find("#q").Input("zzz");                            // renders the page again, filter unchanged
        Settle(open);
        Assert.Single(JSInterop.Invocations[FocusHelper]);

        pending.SetResult(true);                                     // the move completes
        await open.Cut.InvokeAsync(() => { });
        Settle(open);

        Assert.Single(JSInterop.Invocations[FocusHelper]);
        open.Cut.WaitForAssertion(() => Assert.Equal(string.Empty, Status(open)));
    }

    [Fact]
    public void FocusIsOnlyAskedForOncePerRunOfZeroResultsNotOnEveryKeystrokeWhileItLasts()
    {
        var open = Render(Eight);

        Type(open, "zzz");
        open.Cut.WaitForAssertion(() => Assert.Single(open.Cut.FindAll(".no-match p")));
        Type(open, "zzzz");
        Type(open, "zzzzz");
        open.Cut.WaitForAssertion(() => Assert.Contains("q=zzzzz", open.Nav.Uri));

        Assert.Single(JSInterop.Invocations[FocusHelper]);

        Type(open, "alpha");   // results again...
        open.Cut.WaitForAssertion(() => Assert.Empty(open.Cut.FindAll(".no-match")));
        Type(open, "nope");    // ...and nothing again: a new run
        open.Cut.WaitForAssertion(() => Assert.Single(open.Cut.FindAll(".no-match p")));

        Assert.Equal(2, JSInterop.Invocations[FocusHelper].Count);
    }

    [Fact]
    public void ClearAllFiltersRestoresEverythingKeepsTheSortAndPutsFocusInTheSearchBox()
    {
        var open = Render(Eight, "/movies?q=zzz&conf=unmatched&sort=year");
        Assert.Single(open.Cut.FindAll(".no-match"));

        open.Cut.Find(".no-match button").Click();

        Assert.Equal(8, Titles(open.Cut).Length);
        Assert.Equal("Foxtrot", Titles(open.Cut)[0]);   // still newest first: sort is not a filter
        Assert.Equal(string.Empty, open.Cut.Find("#q").GetAttribute("value"));
        Assert.Equal("movies?sort=year", open.Nav.ToBaseRelativePath(open.Nav.Uri));
        JSInterop.VerifyFocusAsyncInvoke();
    }

    [Fact]
    public void ClearAllFiltersAnnouncesTheNewCount()
    {
        var open = Render(Eight, "/movies?q=zzz");
        Settle(open);

        open.Cut.Find(".no-match button").Click();
        Settle(open);

        open.Cut.WaitForAssertion(() => Assert.Equal("8 movies match.", Status(open)));
    }

    // ================================================================ what a filter must not disturb

    [Fact]
    public void QueryOnlyNavigationsNeverReFireTheFocusMoveThatFollowsARouteChange()
    {
        var open = Render(Eight);
        const string FocusOnNavigate = "Blazor._internal.domWrapper.focusBySelector";
        var before = JSInterop.Invocations[FocusOnNavigate].Count;
        Assert.True(before >= 1, "FocusOnNavigate never fired on arrival, so this test would prove nothing.");

        Tick(open.Cut, "Match confidence", "Not matched", true);
        Type(open, "echo");
        open.Cut.WaitForAssertion(() => Assert.Contains("q=echo", open.Nav.Uri));

        Assert.Equal(before, JSInterop.Invocations[FocusOnNavigate].Count);
        Assert.Equal(string.Empty, open.Cut.Find("#route-announcer").TextContent);
    }

    [Fact]
    public void ThereIsStillExactlyOneHeadingAndItsTitleIsInTheFirstRender()
    {
        this.AddAnnouncer(CatalogOutcome.NeverCompletes);
        var cut = this.RenderAppAt("/movies?conf=unmatched&q=x");

        Assert.Equal("Movies", cut.Find("h1").TextContent.Trim());
        Assert.Single(cut.FindAll("h1"));
    }

    // ================================================================ leaving the page, and coming back from a failure

    /// <remarks>
    /// Both debounce timers go with the page. The clock counts only the timers that can still fire, and once the
    /// page has cleared its own region and the announcer has dropped what it was holding, nothing should be left.
    /// </remarks>
    [Fact]
    public async Task LeavingThePageLeavesNoTimerBehind()
    {
        var open = Render(Eight);
        Opened(open);

        open.Cut.Find("#q").Input("alp");                                   // arms the filter debounce
        Tick(open.Cut, "Match confidence", "Needs review", true);      // arms the announce debounce
        Assert.True(open.Clock.ArmedTimers >= 2, "the two debounces were never armed, so this proves nothing");

        await DisposeComponentsAsync();

        Assert.Equal(0, open.Clock.ArmedTimers);
    }

    /// <remarks>
    /// A timer that had already queued its callback when the page went cannot be stopped by disposing the timer.
    /// The callback then runs against a page that has been left, and without its guard it would write the address a
    /// second after the visitor navigated somewhere else -- and navigate them back.
    /// </remarks>
    [Fact]
    public async Task ACallbackAlreadyQueuedWhenThePageWentWritesAndSpeaksNothing()
    {
        var open = Render(Eight);
        Opened(open);
        var page = open.Cut.FindComponent<Movies>().Instance;

        open.Cut.Find("#q").Input("alp");
        var before = open.Nav.Uri;
        await DisposeComponentsAsync();

        await Task.Run(page.ApplyTypedQuery);
        page.AnnounceCount();
        Settle(open);

        Assert.Equal(before, open.Nav.Uri);
        Assert.Equal(string.Empty, Spoken().StatusText);
    }

    [Fact]
    public void TheFiltersWorkAfterARetrySucceeds()
    {
        var (clock, stub) = this.AddAnnouncerAndCatalog(
            StubCatalog.Throws(new HttpRequestException("down")), StubCatalog.Json(Json(Eight)));
        stub.Serves(StubCatalog.Meta, StubCatalog.Json(Meta));
        var cut = this.RenderAppAt("/movies");
        Assert.Empty(cut.FindAll("search"));

        cut.Find("button.try-again").Click();

        Assert.Equal(8, Titles(cut).Length);
        Assert.Equal(new[] { "Action", "Comedy", "Drama" },
                     Box(cut, "Genre").QuerySelectorAll("label").Select(l => l.TextContent.Trim()));

        Tick(cut, "Match confidence", "Not matched", true);
        Assert.Equal(new[] { "Echo", "Golf" }, Titles(cut));
    }

    // ================================================================ the owner's own two facets

    /// <summary>
    /// Alpha and Charlie starred, Charlie and Hotel in the list, and three scores. The keys are
    /// <see cref="Json"/>'s -- k0 for Alpha, k2 for Charlie, k7 for Hotel -- which is the published key the
    /// tiles and the record pages write marks under.
    /// </summary>
    private const string Marks =
        """
        {"v":1,"lists":[{"id":"L1","name":"Rewatch"}],
         "films":{"k0":{"i":11,"fav":true,"rate":9},
                  "k2":{"i":13,"fav":true,"rate":4,"lists":["L1"]},
                  "k7":{"i":16,"rate":10,"lists":["L1"]}},
         "series":{}}
        """;

    /// <summary>A document with one list in it and nothing marked, for the list's own empty state.</summary>
    private const string AnEmptyList =
        """{"v":1,"lists":[{"id":"L1","name":"Rewatch"}],"films":{},"series":{}}""";

    private static AngleSharp.Dom.IElement Star(IRenderedComponent<MovieLibrary.Web.App> cut) =>
        cut.Find("label.facet-fav input");

    /// <remarks>
    /// A pair rather than one test with two renders: this class registers its services per instance, so a
    /// second <see cref="Render"/> call in one test would be a second catalog over the first one's
    /// registrations. The star is in both, which is the half that matters: the control he came for is on
    /// the wall from the first visit, before he has made a list or starred anything.
    /// </remarks>
    [Fact]
    public void ThePanelOffersTheStarWithNothingSavedAndNoListPicker()
    {
        var open = Render(Eight);

        Assert.NotNull(Star(open.Cut));
        Assert.Empty(open.Cut.FindAll("#list"));
    }

    [Fact]
    public void ThePanelOffersTheListPickerOnceHeHasMadeOne()
    {
        var open = Render(Eight, marks: Marks);

        Assert.NotNull(Star(open.Cut));
        Assert.Equal(new[] { "Any list", "Rewatch" },
                     open.Cut.FindAll("#list option").Select(o => o.TextContent.Trim()));
    }

    [Fact]
    public void TickingFavoritesOnlyNarrowsTheWallAndWritesTheAddress()
    {
        var open = Render(Eight, marks: Marks);

        Star(open.Cut).Change(true);

        open.Cut.WaitForAssertion(() => Assert.Equal(new[] { "Alpha", "Charlie" }, Titles(open.Cut)));
        Assert.Equal("movies?fav=only", open.Nav.ToBaseRelativePath(open.Nav.Uri));
    }

    [Fact]
    public void ChoosingAListNarrowsTheWallAndWritesTheAddress()
    {
        var open = Render(Eight, marks: Marks);

        open.Cut.Find("#list").Change("L1");

        open.Cut.WaitForAssertion(() => Assert.Equal(new[] { "Charlie", "Hotel" }, Titles(open.Cut)));
        Assert.Equal("movies?list=L1", open.Nav.ToBaseRelativePath(open.Nav.Uri));
    }

    /// <remarks>
    /// The address is the state, so a link into a starred wall arrives starred -- and the control SHOWS it,
    /// because a filter in force with its own control unticked is a wall the reader cannot widen.
    /// </remarks>
    [Fact]
    public void AnAddressAskingForFavoritesArrivesFilteredWithTheBoxTicked()
    {
        var open = Render(Eight, "/movies?fav=only", marks: Marks);

        Assert.Equal(new[] { "Alpha", "Charlie" }, Titles(open.Cut));
        Assert.True(((AngleSharp.Html.Dom.IHtmlInputElement)Star(open.Cut)).IsChecked);
    }

    [Fact]
    public void AnAddressAskingForAListArrivesFilteredWithThatListChosen()
    {
        var open = Render(Eight, "/movies?list=L1", marks: Marks);

        Assert.Equal(new[] { "Charlie", "Hotel" }, Titles(open.Cut));
        Assert.Equal("L1", open.Cut.Find("#list").GetAttribute("value"));
    }

    /// <remarks>
    /// <b>A list this browser does not hold is dropped rather than left to match nothing.</b> The id in an
    /// address travels -- he sends himself a link, or deletes the list -- and a filter that empties the
    /// wall with no control offering to undo it is a wall that looks broken. The picker is not drawn at
    /// all here, because this browser has no list to put in it.
    /// </remarks>
    [Fact]
    public void AListThisBrowserDoesNotHoldIsNotAppliedBecauseNobodyCouldUnchooseIt()
    {
        var open = Render(Eight, "/movies?list=L9");

        Assert.Equal(8, Titles(open.Cut).Length);
        Assert.Empty(open.Cut.FindAll(".no-match"));
        Assert.Empty(open.Cut.FindAll("#list"));
    }

    /// <remarks>And one he DOES hold, under an id he does not: the picker is there and falls back to "Any list".</remarks>
    [Fact]
    public void AnUnknownListIdLeavesThePickerOnAnyList()
    {
        var open = Render(Eight, "/movies?list=L9", marks: Marks);

        Assert.Equal(8, Titles(open.Cut).Length);
        Assert.Equal(FacetPanel.AnyListValue, open.Cut.Find("#list").GetAttribute("value"));
    }

    /// <remarks>
    /// The rating order over his scores: Hotel 10, Alpha 9, Charlie 4, and then the five he has not scored,
    /// which carry no vote in this fixture either, in title order. Nought is not in this fixture --
    /// CatalogFilterTests owns that case and the vote's part in the order -- and
    /// what this one is about is that the PAGE reads the store at all, which an order computed from the
    /// record alone would have passed without.
    /// </remarks>
    [Fact]
    public void SortingByRatingPutsHisScoredFirstAndTheUnratedInTitleOrder()
    {
        var open = Render(Eight, marks: Marks);

        open.Cut.Find("#sort").Change("rating");

        open.Cut.WaitForAssertion(() => Assert.Equal(
            new[] { "Hotel", "Alpha", "Charlie", "Bravo", "Delta", "Echo", "Foxtrot", "Golf" },
            Titles(open.Cut)));
        Assert.Equal("movies?sort=rating", open.Nav.ToBaseRelativePath(open.Nav.Uri));
    }

    // ================================================================ which sentence an empty wall says

    /// <summary>
    /// Arriving at a filter that leaves the wall bare takes the loading line back out of the polite region.
    /// </summary>
    /// <remarks>
    /// <b>MEASURED IN THE BROWSER GATE, which is where this was found:</b> arriving at <c>/?fav=only</c> on
    /// an unstarred library left <c>#status-announcer</c> saying "Loading movies" -- a page that had finished
    /// loading, beside a sentence saying he has no favorites, with a region still claiming it was loading.
    /// <para>
    /// This is the ONE Ready path that puts nothing in the region's place: everywhere else the opening
    /// sentence or the count supersedes the loading line, and here neither is spoken, because focus has
    /// landed on the paragraph and a paragraph is read aloud as it takes focus. The Failed arm has always
    /// cleared it for exactly this reason; the Ready arm now does too.
    /// </para>
    /// <para>
    /// <c>cold: true</c> is what makes this test able to fail: with a completed fetch the page is Ready on
    /// its first render, never announces the loading line at all, and an assertion about taking it back
    /// passes over a region that was never armed. The focus helper is made to ANSWER TRUE, because the move
    /// happening is the precondition -- a reader whose own focus is elsewhere hears the count instead, which
    /// replaces the line on its own, and that is the test above.
    /// </para>
    /// </remarks>
    [Fact]
    public void ArrivingAtAFilterThatLeavesNothingTakesBackTheLoadingLine()
    {
        JSInterop.Setup<bool>(FocusHelper, _ => true).SetResult(true);

        var open = Render(Eight, "/movies?fav=only", cold: true);

        open.Cut.WaitForAssertion(() =>
            Assert.Equal(FilterText.NoFavorites, open.Cut.Find(".no-match p").TextContent.Trim()));

        Settle(open);
        open.Cut.WaitForAssertion(() => Assert.Equal(string.Empty, Status(open)));
    }

    /// <remarks>
    /// <b>Not "No movies match these filters.", because he has not mis-filtered.</b> A library he has
    /// starred nothing in has nothing to find, and the general sentence would send him to untick the only
    /// thing he did. Seen and spoken are the same string, from <c>FilterText</c>.
    /// </remarks>
    [Fact]
    public void FavoritesOnlyOverALibraryWithNoStarSaysSoRatherThanBlamingTheFilters()
    {
        JSInterop.Setup<bool>(FocusHelper, _ => true).SetResult(false);
        var open = Render(Eight);
        Opened(open);

        Star(open.Cut).Change(true);
        Settle(open);

        open.Cut.WaitForAssertion(() =>
            Assert.Equal(FilterText.NoFavorites, open.Cut.Find(".no-match p").TextContent.Trim()));
        Assert.Equal(FilterText.NoFavorites, Status(open));
        Assert.Empty(open.Cut.FindAll("ul.grid"));
    }

    [Fact]
    public void AListWithNothingInItSaysSoRatherThanBlamingTheFilters()
    {
        JSInterop.Setup<bool>(FocusHelper, _ => true).SetResult(false);
        var open = Render(Eight, marks: AnEmptyList);
        Opened(open);

        open.Cut.Find("#list").Change("L1");
        Settle(open);

        open.Cut.WaitForAssertion(() =>
            Assert.Equal(FilterText.EmptyList, open.Cut.Find(".no-match p").TextContent.Trim()));
        Assert.Equal(FilterText.EmptyList, Status(open));
    }

    /// <remarks>
    /// <b>And with a catalog facet also on it IS the general sentence</b>: zero results under a search
    /// does not mean he has no favorites, it means nothing starred matches the rest of what he asked for.
    /// The pair of this and the contract above is what says the choice is made on the state rather than on
    /// whichever control was touched last.
    /// </remarks>
    [Fact]
    public void FavoritesOnlyWithASearchOnIsTheGeneralSentence()
    {
        var open = Render(Eight, "/movies?fav=only", marks: Marks);

        Type(open, "zzz");

        open.Cut.WaitForAssertion(() => Assert.Equal(FilterText.NoMatch("movies"), open.Cut.Find(".no-match p").TextContent.Trim()));
    }

    /// <remarks>
    /// The sentence a filtered wall speaks is the one it shows, and the page's own <c>CountSentence</c> is
    /// where the two meet: a page that built the spoken zero from its own literal would be two answers to
    /// one question, which is exactly the drift <c>FilterText</c> exists to stop.
    /// </remarks>
    [Fact]
    public void TheSpokenZeroIsTheSameStringAsTheParagraphForEachOfHisFacets()
    {
        Assert.Equal(FilterText.NoFavorites,
                     Movies.CountSentence(0, FilterState.Default with { FavoritesOnly = true }));
        Assert.Equal(FilterText.EmptyList,
                     Movies.CountSentence(0, FilterState.Default with { ListId = "L1" }));
        Assert.Equal(FilterText.NoMatch("movies"), Movies.CountSentence(0, FilterState.Default));
    }

    /// <remarks>
    /// "Clear all filters" clears HIS two as well as the catalog's, and leaves the address bare. A button
    /// named "all" that left the wall starred would be the one control a reader trusts to get him out.
    /// </remarks>
    [Fact]
    public void ClearAllFiltersClearsHisTwoFacetsToo()
    {
        var open = Render(Eight, "/movies?fav=only&list=L1&q=zzz", marks: Marks);

        open.Cut.WaitForAssertion(() => Assert.Single(open.Cut.FindAll(".no-match button")));
        open.Cut.Find(".no-match button").Click();

        open.Cut.WaitForAssertion(() => Assert.Equal(8, Titles(open.Cut).Length));
        Assert.Equal("movies", open.Nav.ToBaseRelativePath(open.Nav.Uri));
        Assert.False(((AngleSharp.Html.Dom.IHtmlInputElement)Star(open.Cut)).IsChecked);
        Assert.Equal(FacetPanel.AnyListValue, open.Cut.Find("#list").GetAttribute("value"));
    }

    /// <remarks>
    /// A count is spoken when a facet of his changes what is on the wall, exactly as one is for a search:
    /// the reader has pressed a checkbox and nothing else on the page says how many are left.
    /// </remarks>
    [Fact]
    public void TickingHisFacetSpeaksTheCountThatIsLeft()
    {
        var open = Render(Eight, marks: Marks);
        Opened(open);

        Star(open.Cut).Change(true);
        Settle(open);

        open.Cut.WaitForAssertion(() => Assert.Equal("2 movies match.", Status(open)));
    }

    // ================================================================ content ratings in the address

    private static readonly Film[] Rated =
    [
        new("Alpha", Cert: "R"),
        new("Bravo", Cert: "G"),
        new("Charlie", CertChecked: true),
        new("Delta"),
    ];

    /// <remarks>
    /// These cases arrive by address and read the result off the grid; the panel's own boxes are
    /// exercised in FacetPanelTests and again at the foot of this file. The unchecked Delta is hidden by
    /// every rating the address asks for, and shown by none. The last two rows are rows for a rating no
    /// film holds (TV-MA is a series rating): dropped, so the wall is not emptied,
    /// and the positive case beside it (R) still narrows. One render per case: a context renders once.
    /// </remarks>
    [Theory]
    [InlineData("/movies?cert=R", "Alpha")]
    [InlineData("/movies?cert=R&cert=G", "Alpha,Bravo")]
    [InlineData("/movies?cert=none", "Charlie")]
    [InlineData("/movies", "Alpha,Bravo,Charlie,Delta")]
    [InlineData("/movies?cert=TV-MA", "Alpha,Bravo,Charlie,Delta")]
    [InlineData("/movies?cert=TV-MA&cert=R", "Alpha")]
    public void ACertParameterIsReadOnArrivalAndNarrowsTheWall(string address, string expected) =>
        Assert.Equal(expected.Split(','), Titles(Render(Rated, address).Cut));

    private static string[] RatingLabels(IRenderedComponent<MovieLibrary.Web.App> cut) =>
        cut.FindAll("details.facet-group")
           .Single(d => d.QuerySelector("summary")!.TextContent.Contains("Content rating"))
           .QuerySelectorAll("label").Select(l => l.TextContent.Trim()).ToArray();

    /// <remarks>
    /// The page hands the panel its own vocabulary and its bucket flag: the options in scale order and the
    /// bucket last. Delta, never checked, contributes to neither.
    /// </remarks>
    [Fact]
    public void TheFilmsWallOffersItsOwnRatingsAndTheAbsentBucket() =>
        Assert.Equal(["G", "R", "No content rating on TMDB"], RatingLabels(Render(Rated).Cut));

    /// <remarks>Ticking a rating reaches the address and narrows the wall; ticking the bucket does the same.</remarks>
    [Fact]
    public void TickingARatingNarrowsTheFilmsWallAndWritesTheAddress()
    {
        var open = Render(Rated);
        var boxes = open.Cut.FindAll("details.facet-group")
                        .Single(d => d.QuerySelector("summary")!.TextContent.Contains("Content rating"))
                        .QuerySelectorAll("input[type=checkbox]");

        boxes[1].Change(true);
        Settle(open);

        open.Cut.WaitForAssertion(() => Assert.Equal(["Alpha"], Titles(open.Cut)));
        Assert.EndsWith("movies?cert=R", open.Nav.Uri);
    }

    [Fact]
    public void ARatingAddressOpensTheGroupOnTheFilmsWall()
    {
        var open = Render(Rated, "/movies?cert=none");

        Assert.True(open.Cut.FindAll("details.facet-group")
                        .Single(d => d.QuerySelector("summary")!.TextContent.Contains("Content rating"))
                        .HasAttribute("open"));
    }
}
