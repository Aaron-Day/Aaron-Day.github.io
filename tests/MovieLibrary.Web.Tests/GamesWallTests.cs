using Bunit;
using Bunit.TestDoubles;
using Microsoft.Extensions.DependencyInjection;
using MovieLibrary.Web.Models;
using MovieLibrary.Web.Pages;
using MovieLibrary.Web.Services;

namespace MovieLibrary.Web.Tests;

/// <summary>
/// The board games wall, in the real app at <c>/games</c>, under the real router and layout. The pure
/// filtering is <c>GameFilterTests</c>, the address contract is <c>GameQueryStateTests</c> and the tile is
/// <c>GameTileTests</c>; this file is the WIRING -- that the wall says what it counts, that the sort
/// reaches the wall and the address, and that an address reaches the wall the other way.
/// </summary>
/// <remarks>
/// <b>Deliberately a near-copy of the other two walls' own files, and that is the point.</b> SC 3.2.4
/// Consistent Identification is a claim about three pages at once, so the contracts that make it true are
/// asserted once per wall rather than once over whichever component they happen to share today.
/// </remarks>
public class GamesWallTests : BunitContext
{
    private const string FocusHelper = "movieLibrary.focusIfUnmoved";

    public GamesWallTests() => JSInterop.Mode = JSRuntimeMode.Loose;

    /// <summary>The four games the shared fixture publishes, IN SORT-TITLE ORDER, which is this wall's default.</summary>
    /// <remarks>
    /// Spelled here so a test can assert the order without reaching into the helper. Two of the four carry a
    /// leading article and the fixture lists them in none of these orders, so a wall that printed the
    /// document's own order fails rather than passing by luck.
    /// </remarks>
    private static readonly string[] NameOrder =
        ["Azul", "Azul: An Add-On", "The Crew", "A Solo Game"];

    private sealed record Open(IRenderedComponent<MovieLibrary.Web.App> Cut, ManualTimeProvider Clock,
                               BunitNavigationManager Nav);

    /// <param name="stored">
    /// What this browser already holds, served to a read that answers synchronously, as a real one does.
    /// </param>
    /// <param name="responders">
    /// The games document's answers in turn, where a test needs a fetch it can hold or one that fails
    /// first. Everything else here is warm on purpose: a page that was Ready on its first render is the
    /// fast path a return visit really takes.
    /// </param>
    private Open Render(string address = "/games", CatalogOutcome outcome = CatalogOutcome.Ready,
                        string? games = null, string? stored = null,
                        Func<Task<HttpResponseMessage>>[]? responders = null)
    {
        var (clock, stub) = this.AddAnnouncerAndCatalog(StubCatalog.Json("[]"));
        stub.Serves(StubCatalog.Games, responders
            ?? [games is null ? AnnouncerTestExtensions.GamesResponder(outcome) : StubCatalog.Json(games)]);

        if (stored is not null)
        {
            Storage.InProcess = true;
            Storage.Json = stored;
        }

        var cut = this.RenderAppAt(address);
        return new Open(cut, clock, Services.GetRequiredService<BunitNavigationManager>());
    }

    private FakePreferenceStorage Storage => Services.GetRequiredService<FakePreferenceStorage>();

    private Announcer Spoken() => Services.GetRequiredService<Announcer>();

    private static void Settle(Open open) => open.Clock.Advance(TimeSpan.FromHours(1));

    private static string[] Names(IRenderedComponent<MovieLibrary.Web.App> cut) =>
        cut.FindAll("ul.grid .tile-title").Select(t => t.TextContent.Trim()).ToArray();

    private static string Relative(Open open) => open.Nav.ToBaseRelativePath(open.Nav.Uri);

    private static AngleSharp.Dom.IElement Sort(IRenderedComponent<MovieLibrary.Web.App> cut) =>
        cut.Find(".facet-sort select");

    [Fact]
    public void EveryTileCarriesAStarNamedForItsGame()
    {
        var open = Render(games: Bulk(3));

        Assert.Equal(
            ["Favorite, Game 001, 2001", "Favorite, Game 002, 2002", "Favorite, Game 003, 2003"],
            open.Cut.FindAll("ul.grid .tile-fav").Select(b => b.TextContent.Trim()));
    }

    /// <remarks>The handle and the kind: saved anywhere else, a reload would not find it pressed.</remarks>
    [Fact]
    public void AStarIsSavedAmongTheGamesUnderTheHandle()
    {
        var open = Render(games: Bulk(2));

        open.Cut.Find("ul.grid .tile-fav").Click();

        using var saved = System.Text.Json.JsonDocument.Parse(Storage.Json!);
        var games = saved.RootElement.GetProperty("games");

        Assert.Equal("game-001", Assert.Single(games.EnumerateObject()).Name);
        Assert.Equal(0, games.GetProperty("game-001").GetProperty("i").GetInt32());
        Assert.True(games.GetProperty("game-001").GetProperty("fav").GetBoolean());
        Assert.Empty(saved.RootElement.GetProperty("series").EnumerateObject());
    }

    [Fact]
    public void ASavedStarAndScoreAreOnTheTileFromTheStart()
    {
        var open = Render(
            games: Bulk(2), stored: @"{""v"":1,""games"":{""game-002"":{""fav"":true,""rate"":8}}}");

        Assert.Equal(
            ["false", "true"], open.Cut.FindAll("ul.grid .tile-fav").Select(b => b.GetAttribute("aria-pressed")));
        Assert.Equal("Your 8/10", Assert.Single(open.Cut.FindAll("ul.grid .tile-own-rating")).TextContent);
        Assert.Single(open.Cut.FindAll("ul.grid .tile-community-rating"));
    }

    [Fact]
    public void ARefusedStarSaysSo()
    {
        var open = Render(games: Bulk(1));
        Storage.Refuse = true;

        open.Cut.Find("ul.grid .tile-fav").Click();

        Assert.Contains(
            MovieLibrary.Web.Components.FavoriteButton.CouldNotSave,
            open.Cut.FindAll(".games-state p").Select(p => p.TextContent.Trim()));
        Assert.Equal("false", open.Cut.Find("ul.grid .tile-fav").GetAttribute("aria-pressed"));
    }

    /// <summary>Game 001 to N as a games.json, so a wall with a pager on it can exist.</summary>
    private static string Bulk(int count) => System.Text.Json.JsonSerializer.Serialize(
        Enumerable.Range(1, count).Select(n => new
        {
            Name = $"Game {n:000}", Handle = $"game-{n:000}", ImageUrl = "https://e.test/g.jpg",
            YearPublished = 2000 + n, MinPlayers = 2, MaxPlayers = 4, PlayerCounts = new[] { 2, 3, 4 },
            MinPlaytime = 30, MaxPlaytime = 45, MinAge = 8, Description = (string?)null,
            AverageRating = 3.0, AverageLearningComplexity = (double?)null,
            AverageStrategyComplexity = (double?)null, Mechanics = new[] { "Tile Placement" },
            Categories = Array.Empty<string>(), RulesUrl = (string?)null, OfficialUrl = (string?)null,
            ExpandsHandle = (string?)null,
        }));

    /// <summary>The count sentence at the head of the grid, which is the one the reader can SEE.</summary>
    private static string Counted(IRenderedComponent<MovieLibrary.Web.App> cut) =>
        cut.Find("p.count").TextContent.Trim();

    // ================================================================ what the page offers

    /// <remarks>
    /// The reading order: the heading, the one-sentence state, the PANEL, then the count, the pager and the
    /// tiles, as on the other two walls.
    /// </remarks>
    [Fact]
    public void TheReadyPageOffersThePanelBetweenTheStateAndTheCount()
    {
        var open = Render();
        var root = MarkupRules.Parse(open.Cut.Markup);

        var order = root.QuerySelectorAll("h1, .games-state, search.facets, p.count, nav.pager, ul.grid")
            .Select(e => e.LocalName + (e.ClassName is { Length: > 0 } c ? "." + c : ""));

        Assert.Equal(
            new[] { "h1", "div.games-state", "search.facets", "p.count", "nav.pager", "ul.grid", "nav.pager" },
            order);
    }

    /// <summary>
    /// THE WALL SAYS WHAT IT COUNTS, in all four places the noun reaches: the count sentence, the size
    /// picker's label and both pagination landmarks.
    /// </summary>
    /// <remarks>
    /// The noun parameter shipped with the grid and nothing passed it until this wall did, so every one of
    /// these four would have read "titles" under a heading that says Games. The singular is checked
    /// separately below, because the plural alone is satisfied by a grid that never inflects.
    /// </remarks>
    [Fact]
    public void TheWallCountsGamesAndNotTitles()
    {
        var open = Render();

        Assert.Equal("Showing 1\u20134 of 4 games.", Counted(open.Cut));
        Assert.Equal("Games per page", open.Cut.Find("label[for=page-size]").TextContent.Trim());
        Assert.NotNull(open.Cut.Find("nav[aria-label='Pagination, above the games']"));
        Assert.NotNull(open.Cut.Find("nav[aria-label='Pagination, below the games']"));
    }

    /// <remarks>
    /// "1 game" and not "1 games", which is the whole reason the grid takes the noun in both numbers. The
    /// address is what narrows the wall to one.
    /// </remarks>
    [Fact]
    public void TheCountInflectsItsNounAtOne()
    {
        var open = Render("/games?players=1");

        Assert.Equal("Showing 1\u20131 of 1 game.", Counted(open.Cut));
        Assert.Equal(["A Solo Game"], Names(open.Cut));
    }

    [Fact]
    public void TheWallOpensInNameOrder()
    {
        var open = Render();

        Assert.Equal(NameOrder, Names(open.Cut));
    }

    // ================================================================ the sort

    /// <summary>
    /// The four orders this wall offers, by the words on them, in the order they are offered, with Name
    /// selected on arrival.
    /// </summary>
    /// <remarks>
    /// <b>EVERY OPTION READS NOUN-THEN-DIRECTION</b>, as both other walls' do (SC 3.2.4 Consistent
    /// Identification). "Community rating" and not "Rating": the films wall's "Rating, highest first" ranks
    /// his own score falling back to TMDB's vote, which is a different quantity, and one word standing for
    /// two quantities across three walls is the inconsistency that criterion is about.
    /// </remarks>
    [Fact]
    public void TheSortOffersThisWallsOwnOrdersAndOpensOnName()
    {
        var open = Render();
        var options = open.Cut.FindAll(".facet-sort option");

        Assert.Equal(
            new[]
            {
                "Name", "Community rating, highest first", "Playtime, longest first",
                "Year published, newest first",
            },
            options.Select(o => o.TextContent.Trim()));

        Assert.Equal("Sort by", open.Cut.Find(".facet-sort label").TextContent.Trim());
        Assert.Equal("name", Sort(open.Cut).GetAttribute("value"));
    }

    /// <summary>A re-sort reaches the wall and the address.</summary>
    [Fact]
    public void ChoosingAnOrderReordersTheWallAndWritesTheAddress()
    {
        var open = Render();

        Sort(open.Cut).Change("community");

        // The Crew carries no rating at all, so it goes last whichever way the rated three fall: a game
        // with no community score cannot be ranked by one.
        Assert.Equal(["Azul: An Add-On", "Azul", "A Solo Game", "The Crew"], Names(open.Cut));
        Assert.Equal("games?sort=community", Relative(open));
    }

    /// <summary>
    /// A RE-SORT IS NOT WORTH A COUNT. Nothing is removed, the number does not change, and the select
    /// announces its own new value -- so a count sentence after one would speak over the reader's control to
    /// report something that did not happen.
    /// </summary>
    [Fact]
    public void ChoosingAnOrderAnnouncesNoCount()
    {
        var open = Render();
        Settle(open);

        Sort(open.Cut).Change("playtime");
        Settle(open);

        Assert.Equal("The library holds 4 games.", Spoken().StatusText);
    }

    // ================================================================ the count it announces

    /// <summary>
    /// <b>THE WALL CANNOT ANNOUNCE A COUNT THAT DISAGREES WITH WHAT IT SHOWS.</b> The spoken number and the
    /// number at the head of the grid are read out of the rendered page here, parsed, and compared --
    /// neither is written into this test as a literal, so the two can only agree by coming from one list.
    /// </summary>
    /// <remarks>
    /// <b>The address carries a filter on purpose.</b> Over the unfiltered wall the library's total and the
    /// shown count are the same number, so a page that announced the whole library would pass this and every
    /// reader would be told the truth by accident. With <c>?players=1</c> the two are 1 and 4.
    /// <para>
    /// This is the flat view, where a tile is a game. <c>GroupedGamesTests</c> covers the view where the
    /// sentence states two numbers.
    /// </para>
    /// </remarks>
    [Fact]
    public void TheAnnouncedCountIsTheCountOnTheWall()
    {
        var open = Render("/games?players=1");
        Settle(open);

        var spoken = Numbers(Spoken().StatusText);
        var seen = Numbers(Counted(open.Cut));

        // "N games match." says one number; "Showing A-B of N games." says three. Asserted so that a
        // sentence that stopped carrying a number cannot make the comparison below vacuous.
        Assert.Single(spoken);
        Assert.Equal(3, seen.Length);

        Assert.Equal(spoken[0], seen[^1]);
        Assert.Equal(Names(open.Cut).Length, spoken[0]);   // and it is what the wall actually holds
    }

    /// <summary>Every run of digits in a sentence, in order, so a count can be compared without its words.</summary>
    private static int[] Numbers(string sentence) =>
        System.Text.RegularExpressions.Regex.Matches(sentence, @"\d+")
            .Select(m => int.Parse(m.Value, System.Globalization.CultureInfo.InvariantCulture)).ToArray();

    /// <summary>Following a link into a filtered wall announces what the wall holds, not what the library does.</summary>
    [Fact]
    public void AFilteredArrivalAnnouncesTheFilteredCount()
    {
        var open = Render("/games?mechanic=Tile%20Placement");
        Settle(open);

        Assert.Equal("2 games match.", Spoken().StatusText);
        Assert.Equal(["Azul", "Azul: An Add-On"], Names(open.Cut));
    }

    /// <summary>
    /// A link followed AFTER arriving announces the new count, on the debounced timer rather than as an
    /// opening sentence -- and that count is the wall's too.
    /// </summary>
    /// <remarks>
    /// <b>This is the only path through <c>AnnounceCount</c>, which is why it is tested separately from the
    /// arrival above.</b> A filtered arrival is answered by the opening sentence, because the address is
    /// adopted before the catalogue is Ready and no timer can be armed over a library that has not loaded;
    /// the timer path needs a SECOND address, after the page has already spoken once. Without this test the
    /// debounced sentence would be reachable only by a reader and by nothing in the suite.
    /// </remarks>
    [Fact]
    public void FollowingAFilteredLinkAfterArrivingAnnouncesTheNewCount()
    {
        var open = Render();
        Settle(open);
        Assert.Equal("The library holds 4 games.", Spoken().StatusText);

        open.Nav.NavigateTo("games?players=1");
        Settle(open);

        Assert.Equal("1 game matches.", Spoken().StatusText);
        Assert.Equal(["A Solo Game"], Names(open.Cut));
    }

    // ================================================================ the address

    /// <summary>
    /// <b>A SHARED GAMES LINK CANNOT LOSE A FILTER ON THE NEXT WRITE.</b> Two filters arrive in the address,
    /// the reader changes the sort, a control with nothing to do with either, and both are still there afterwards -- on the wall
    /// and in the address.
    /// </summary>
    /// <remarks>
    /// The next write spells every games key it knows and writes a default as absent, so a filter the page
    /// did not adopt is not merely unused: it is DELETED by the first thing the reader does. That makes the
    /// sort press, which has nothing to do with either filter, the event that would silently widen the wall.
    /// </remarks>
    [Fact]
    public void AFilterFromTheAddressSurvivesTheNextWrite()
    {
        var open = Render("/games?players=3&age=9-12");
        Assert.Equal(["The Crew"], Names(open.Cut));

        Sort(open.Cut).Change("published");

        Assert.Equal(["The Crew"], Names(open.Cut));

        var written = Relative(open);
        Assert.Contains("players=3", written, StringComparison.Ordinal);
        Assert.Contains("age=9-12", written, StringComparison.Ordinal);
        Assert.Contains("sort=published", written, StringComparison.Ordinal);
    }

    /// <summary>A page press carries the filters too, which is <c>WritePaging</c> leaving the rest alone.</summary>
    /// <remarks>
    /// The smallest page size the picker offers is 20, so a wall with a second page to press for needs more
    /// games than the shared fixture holds -- hence the bulk document. Every one of them carries Tile
    /// Placement, so the mechanic in the address narrows nothing and the pager is still there to press; what
    /// is being measured is whether the key survives the press, not what it selects.
    /// </remarks>
    [Fact]
    public void APagePressKeepsTheFiltersInTheAddress()
    {
        var open = Render("/games?mechanic=Tile%20Placement&size=20", games: Bulk(25));

        open.Cut.FindAll("nav[aria-label='Pagination, above the games'] button")
            .Single(b => b.TextContent.Trim() == "Next").Click();

        var written = Relative(open);
        Assert.Contains("mechanic=Tile", written, StringComparison.Ordinal);
        Assert.Contains("page=2", written, StringComparison.Ordinal);
        Assert.Equal(5, Names(open.Cut).Length);
    }

    // ================================================================ the states that are not Ready

    /// <summary>
    /// AN EMPTY LIBRARY CLAIMS NO COUNT, and offers no order to put nothing in. The sentence is its own,
    /// because "No games match these filters." would be false: no filter is involved and nothing is hidden.
    /// </summary>
    [Fact]
    public void AnEmptyLibraryNamesItselfAndCountsNothing()
    {
        var open = Render(games: "[]");
        Settle(open);

        Assert.Equal(Games.EmptyLibrary, open.Cut.Find(".games-state p").TextContent.Trim());
        Assert.Empty(open.Cut.FindAll("p.count"));
        Assert.Empty(open.Cut.FindAll("search"));
        Assert.Empty(open.Cut.FindAll("ul.grid"));
        Assert.Equal(Games.EmptyLibrary, Spoken().StatusText);
    }

    /// <remarks>
    /// The words themselves, spelled here. The tests that render these two sentences take their expectation
    /// from the page's own constants, so a reworded or broken sentence passes every one of them.
    /// </remarks>
    [Fact]
    public void TheEmptyAndLoadingSentencesSayWhatTheyShould()
    {
        Assert.Equal("The library holds no games.", Games.EmptyLibrary);
        Assert.Equal("Loading games", Games.LoadingSpoken);
    }

    /// <summary>
    /// Filtering to nothing is TEXT with a way back, never an empty grid: the grid's whole head is gated on
    /// having games, so the pager a reader may be standing in goes with it.
    /// </summary>
    [Fact]
    public void AnAddressThatMatchesNothingSaysSoAndOffersAWayBack()
    {
        // The move happening is the precondition for the region being empty: a reader whose own focus is
        // elsewhere is told by the region instead, which the next test is about.
        JSInterop.Setup<bool>(FocusHelper, _ => true).SetResult(true);

        var open = Render("/games?q=zzz");
        Settle(open);

        Assert.Equal(Games.NoMatch, open.Cut.Find(".no-match p").TextContent.Trim());
        Assert.Empty(open.Cut.FindAll("ul.grid"));

        // AND THE REGION IS EMPTY rather than still saying the loading line or a count: the paragraph focus
        // lands on is read as it takes focus, so announcing the same words would be one event said twice.
        Assert.Equal(string.Empty, Spoken().StatusText);

        open.Cut.Find(".no-match button").Click();

        Assert.Equal(NameOrder, Names(open.Cut));
        Assert.Equal("games", Relative(open));
    }

    /// <summary>
    /// Where focus had NOT been lost with the grid the sentence goes to the region instead, which is the
    /// other half of the pair above: one event is reported once, by whichever channel is available.
    /// </summary>
    [Fact]
    public void AReaderWhoKeptTheirPlaceIsToldTheCountInstead()
    {
        JSInterop.Setup<bool>(FocusHelper, _ => true).SetResult(false);

        var open = Render("/games?q=zzz");
        Settle(open);

        Assert.Equal(Games.NoMatch, Spoken().StatusText);
    }

    /// <remarks>R-I: the focus call lands on an element that cannot take focus unless it carries the attribute.</remarks>
    [Fact]
    public void TheNoMatchParagraphAndTheHeadingCanTakeFocus()
    {
        var open = Render("/games?q=zzz");

        Assert.Equal("-1", open.Cut.Find(".no-match p").GetAttribute("tabindex"));
        Assert.Equal("-1", open.Cut.Find("main h1").GetAttribute("tabindex"));
    }

    /// <summary>Clearing the filters KEEPS THE ORDER: the button says filters, and the sort is not one.</summary>
    [Fact]
    public void ClearingTheFiltersKeepsTheOrder()
    {
        var open = Render("/games?q=zzz&sort=playtime");

        open.Cut.Find(".no-match button").Click();

        Assert.Equal("playtime", Sort(open.Cut).GetAttribute("value"));
        Assert.Equal("games?sort=playtime", Relative(open));
    }

    /// <summary>A failed fetch says so once, in the words on screen, and keeps a way to retry.</summary>
    [Fact]
    public void AFailedFetchSaysSoAndOffersARetry()
    {
        var open = Render(outcome: CatalogOutcome.Failed);
        Settle(open);

        Assert.Equal(Games.CouldNotLoad, open.Cut.Find(".games-state p").TextContent.Trim());
        Assert.Equal("Try again", open.Cut.Find(".games-state button").TextContent.Trim());
        Assert.Empty(open.Cut.FindAll("ul.grid"));
        Assert.Empty(open.Cut.FindAll("p.count"));
    }

    /// <summary>
    /// A COLD load announces the loading line and then takes it back, because the Ready arm says the
    /// library's own sentence over it. A page that was Ready on its first render never arms the region at
    /// all, so the fetch is held until the loading line has been heard.
    /// </summary>
    [Fact]
    public void AColdLoadSaysItIsLoadingAndThenSaysWhatArrived()
    {
        var fetch = new StubCatalog.Gate();
        var open = Render(responders: [fetch.Holding(AnnouncerTestExtensions.GamesResponder(CatalogOutcome.Ready))]);
        Settle(open);

        Assert.Equal(Games.LoadingSpoken, Spoken().StatusText);

        fetch.Open();

        open.Cut.WaitForAssertion(() => Assert.Equal(NameOrder, Names(open.Cut)));

        // Settled inside the wait: the tiles are in the markup before the after-render pass has spoken.
        open.Cut.WaitForAssertion(() =>
        {
            Settle(open);
            Assert.Equal("The library holds 4 games.", Spoken().StatusText);
        });
    }

    /// <summary>
    /// A retry that succeeds brings the wall back and takes focus to the heading, because the button the
    /// reader was standing on has gone with the failed state.
    /// </summary>
    [Fact]
    public async Task ASuccessfulRetryShowsTheWallAndTakesFocusToTheHeading()
    {
        var open = Render(responders:
        [
            AnnouncerTestExtensions.GamesResponder(CatalogOutcome.Failed),
            AnnouncerTestExtensions.GamesResponder(CatalogOutcome.Ready),
        ]);

        await open.Cut.Find(".games-state button").ClickAsync(new Microsoft.AspNetCore.Components.Web.MouseEventArgs());
        Settle(open);

        Assert.Equal(NameOrder, Names(open.Cut));
        Assert.Empty(open.Cut.FindAll(".games-state button"));
        Assert.Equal("The library holds 4 games.", Spoken().StatusText);

        var focus = JSInterop.VerifyFocusAsyncInvoke();
        // The markup carries no id for a captured element, so the page's own reference is read.
        var heading = (Microsoft.AspNetCore.Components.ElementReference)typeof(Games)
            .GetField("heading", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!
            .GetValue(open.Cut.FindComponent<Games>().Instance)!;
        Assert.Equal(
            heading.Id,
            ((Microsoft.AspNetCore.Components.ElementReference)focus.Arguments[0]!).Id);
    }

    // ================================================================ the page size

    /// <summary>
    /// A new size keeps the game that was first on screen on screen, goes into the address with the page,
    /// and is remembered.
    /// </summary>
    [Fact]
    public void ChoosingASizeKeepsTheReadersPlaceAndRemembersIt()
    {
        var open = Render("/games?size=20&page=3", games: Bulk(100));
        Assert.Equal("Game 041", Names(open.Cut)[0]);

        open.Cut.Find("#page-size").Change("40");

        Assert.Equal(40, Names(open.Cut).Length);
        Assert.Equal("Game 041", Names(open.Cut)[0]);
        Assert.Equal("games?size=40&page=2", Relative(open));
        Assert.Contains("\"size\":40", Storage.Json, StringComparison.Ordinal);
    }

    /// <summary>
    /// The remembered size is read before the first render, which is <c>LoadNow</c>. The address is read
    /// only when it changes, so a size that arrived later would never reach the wall.
    /// </summary>
    [Fact]
    public void TheWallOpensOnTheRememberedSize()
    {
        var open = Render(games: Bulk(25), stored: """{"v":1,"size":20}""");

        Assert.Equal("20", open.Cut.Find("#page-size").GetAttribute("value"));
        Assert.Equal(20, Names(open.Cut).Length);
    }

    /// <summary>A browser that refuses the save keeps the chosen size on screen and says what was lost.</summary>
    [Fact]
    public void ARefusedSaveSaysSoInBothChannels()
    {
        var open = Render(games: Bulk(25));
        Storage.Refuse = true;

        open.Cut.Find("#page-size").Change("20");
        Settle(open);

        Assert.Equal(20, Names(open.Cut).Length);
        Assert.Contains(
            MovieLibrary.Web.Components.FavoriteButton.CouldNotSave,
            open.Cut.FindAll(".games-state p").Select(p => p.TextContent.Trim()));
        Assert.Equal(MovieLibrary.Web.Components.FavoriteButton.CouldNotSave, Spoken().AlertText);
    }

    // ================================================================ a name the collection has lost

    /// <summary>
    /// A mechanic no game carries does not narrow the wall, since nothing on screen could untick it. It
    /// stays in the address through the next write.
    /// </summary>
    [Fact]
    public void AMechanicNoGameCarriesNarrowsNothingAndStaysInTheAddress()
    {
        var open = Render("/games?mechanic=Renamed%20Away");

        Assert.Equal(NameOrder, Names(open.Cut));

        Sort(open.Cut).Change("published");

        Assert.Equal(4, Names(open.Cut).Length);
        Assert.Contains("mechanic=Renamed", Relative(open), StringComparison.Ordinal);
    }
}
