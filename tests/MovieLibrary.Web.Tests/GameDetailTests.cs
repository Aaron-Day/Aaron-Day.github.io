using Bunit;
using Microsoft.Extensions.DependencyInjection;
using MovieLibrary.Web.Models;
using MovieLibrary.Web.Pages;
using MovieLibrary.Web.Services;

namespace MovieLibrary.Web.Tests;

/// <summary>
/// A board game's own page: its four states, what it renders about a game, and what it says.
/// <para>
/// FOUR STATES AND NOT THREE, as the film page has: Loading, Ready with a game, Ready with NO game, and
/// Failed. The third is a wrong ADDRESS rather than a fetch that failed, so it offers no Try again.
/// </para>
/// <para>
/// Rendered through <c>App</c>, like the rest of this suite: the live regions, the landmarks and the nav all
/// live in MainLayout, and the announcer's text can only be read where that layout is mounted.
/// </para>
/// <para>
/// THE CATALOGUE HERE IS A FIXTURE AND NEVER THE OWNER'S OWN. Four games come from
/// <c>AnnouncerTestExtensions</c>, and the shapes that collection does not hold -- a player count with no
/// ceiling, a dangling base game, a cycle -- are scripted per test. Nothing below reads
/// <c>wwwroot/data/games.json</c>; <c>RepositoryFileTests.NoTestReadsTheOwnersOwnCatalog</c> forbids it, and
/// the figures quoted in the comments were measured at authoring time and are prose, not assertions.
/// </para>
/// </summary>
public class GameDetailTests : BunitContext
{
    /// <summary>A handle that is a real shape and is in no catalog, so the lookup legitimately finds nothing.</summary>
    private const string MissingHandle = "no-such-game";

    private const string AzulAddress = "/games/azul";

    public GameDetailTests() => JSInterop.Mode = JSRuntimeMode.Loose;

    private IRenderedComponent<MovieLibrary.Web.App> RenderGame(
        string address = AzulAddress, CatalogOutcome outcome = CatalogOutcome.Ready)
    {
        this.AddAnnouncer(outcome);
        return this.RenderAppAt(address);
    }

    /// <summary>Renders the page over a games document of this test's own, with everything else Ready.</summary>
    private IRenderedComponent<MovieLibrary.Web.App> RenderGames(string handle, string gamesJson)
    {
        var (_, stub) = this.AddAnnouncerAndCatalog(StubCatalog.Json("[]"));
        stub.Serves(StubCatalog.Games, StubCatalog.Json(gamesJson));

        return this.RenderAppAt("/games/" + handle);
    }

    private static string Heading(IRenderedComponent<MovieLibrary.Web.App> cut) =>
        cut.Find("main h1").TextContent.Trim();

    private static string Sentence(IRenderedComponent<MovieLibrary.Web.App> cut) =>
        cut.Find(".game-state p").TextContent.Trim();

    private static string Text(IRenderedComponent<MovieLibrary.Web.App> cut) => cut.Find("main").TextContent;

    /// <summary>
    /// One section's prose with its whitespace collapsed to single spaces, for an assertion about a
    /// SENTENCE.
    /// </summary>
    /// <remarks>
    /// <b>Not tidying, and found by a failure rather than foreseen.</b> The provenance paragraphs are laid
    /// out over three source lines each, so their text nodes carry the newline and the indentation with
    /// them: a substring assertion written as the sentence reads cannot match the DOM, while one written
    /// around the line break would pass only until the paragraph was re-wrapped -- a reflow that carries no
    /// meaning at all. Collapsing is what lets the assertion quote the sentence.
    /// </remarks>
    private static string Prose(IRenderedComponent<MovieLibrary.Web.App> cut, string heading) =>
        string.Join(" ", Section(cut, heading).TextContent
            .Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));

    private static string Byline(IRenderedComponent<MovieLibrary.Web.App> cut) =>
        string.Join(" | ", cut.Find("p.game-byline").QuerySelectorAll("span").Select(s => s.TextContent.Trim()));

    /// <summary>A dl's pairs as term-and-value, in document order.</summary>
    private static List<(string Term, string Value)> Facts(IRenderedComponent<MovieLibrary.Web.App> cut) =>
        [.. cut.FindAll("dl.facts").SelectMany(dl => dl.QuerySelectorAll("div"))
            .Select(row => (row.QuerySelector("dt")!.TextContent.Trim(),
                            row.QuerySelector("dd")!.TextContent.Trim()))];

    private static AngleSharp.Dom.IElement Section(IRenderedComponent<MovieLibrary.Web.App> cut, string heading) =>
        cut.FindAll(".page-section")
            .Single(s => s.QuerySelector("h2")?.TextContent.Trim() == heading);

    private static List<string> SectionHeadings(IRenderedComponent<MovieLibrary.Web.App> cut) =>
        [.. cut.FindAll(".page-section h2").Select(h => h.TextContent.Trim())];

    // ============================================================ what the page announces on arrival

    /// <summary>
    /// A GAME PAGE MUST NOT ANNOUNCE "Page not found", AND WITHOUT THE ROUTE ANNOUNCER'S "games/" ARM IT DOES.
    /// </summary>
    /// <remarks>
    /// <c>RouteAnnouncer.PageNameFor</c> matches a path against a table and falls through to "Page not found"
    /// for anything it does not name. "games" is an EXACT arm -- the wall -- and "games/azul" matches no
    /// exact arm, so until a prefix arm was added every single game page told a screen reader it did not
    /// exist while rendering perfectly.
    /// <para>
    /// <b>EMPTY AND NOT A NAME.</b> The address carries a handle and the heading carries the game's own
    /// text, and a handle is lower-cased and hyphenated, so there is nothing to read back off the path. The
    /// page announces itself from its own Ready arm instead -- the next test -- and a name written here
    /// would be the wall's name standing over a game that is still loading.
    /// </para>
    /// <para>
    /// <b>IT NAVIGATES, AND IT HAS TO: ASSERTING ON AN ARRIVAL WOULD PROVE NOTHING AT ALL.</b>
    /// <c>RouteAnnouncer</c> is silent on the FIRST load, because the browser announces that itself, so a
    /// test that rendered the app straight at a game's address would read an empty region whether the arm
    /// exists or not -- and it did: the first draft of this test passed with the arm deleted. The clock is
    /// advanced because the name is written from a timer callback, which is what orders it after the
    /// router's render and the focus move.
    /// </para>
    /// <para>
    /// <b>MUTATION PROOF.</b> Deleting the <c>games/</c> arm from <c>RouteAnnouncer.razor</c> makes the
    /// region read "Page not found" and fails this by name. The reflective
    /// <c>RouteAnnouncerTests.EveryRouteTheSiteServesIsAnnouncedByTheNameItsOwnHeadingGives</c> fails with
    /// it, and this one is kept beside it because that one proves the rule for a TEMPLATE while this one
    /// drives a real handle that resolves to a real game -- and the second case drives one that resolves to
    /// nothing, where "Page not found" would read as true and is still the wrong channel: the router serves
    /// this address, the page exists, and what is missing is a game.
    /// </para>
    /// </remarks>
    [Theory]
    [InlineData(AzulAddress)]
    [InlineData("/games/" + MissingHandle)]
    public void AGamePageNeverAnnouncesItselfAsThePageThatWasNotFound(string address)
    {
        var clock = this.AddAnnouncer();
        var cut = this.RenderAppAt("/games");
        var announcer = Services.GetRequiredService<Announcer>();

        Services.GetRequiredService<Microsoft.AspNetCore.Components.NavigationManager>().NavigateTo(address);
        clock.Advance(TimeSpan.FromHours(1));

        cut.WaitForAssertion(() => Assert.Equal(string.Empty, cut.Find("#route-announcer").TextContent));
        Assert.Equal(string.Empty, announcer.RouteText);
        Assert.DoesNotContain("Page not found", Text(cut), StringComparison.Ordinal);
    }

    /// <remarks>
    /// The heading and the title are in the first render and outside every state branch, for the two reasons
    /// the film page records: <c>FocusOnNavigate</c> fires once after the first render and never retries, and
    /// the browser gate's boot signal is "#app main#main-content h1".
    /// </remarks>
    [Theory]
    [InlineData(CatalogOutcome.NeverCompletes, GameDetail.LoadingVisible)]
    [InlineData(CatalogOutcome.Failed, GameDetail.UnavailableHeading)]
    [InlineData(CatalogOutcome.Ready, "Azul")]
    public void TheHeadingIsInTheFirstRenderAndSaysWhatThisStateKnows(CatalogOutcome outcome, string expected)
    {
        var cut = RenderGame(outcome: outcome);

        cut.WaitForAssertion(() => Assert.Equal(expected, Heading(cut)));
        Assert.Equal("-1", cut.Find("main h1").GetAttribute("tabindex"));
    }

    /// <remarks>
    /// A handle with no game behind it is a wrong ADDRESS and says so, and offers NO Try again: no number of
    /// retries will resolve it. A failed fetch knows nothing about whether the game exists, which is why its
    /// heading does not claim the game is missing.
    /// </remarks>
    [Fact]
    public void AnAddressNoGameAnswersSaysSoAndOffersNoRetry()
    {
        var cut = RenderGame("/games/" + MissingHandle);

        cut.WaitForAssertion(() => Assert.Equal(GameDetail.NotFoundHeading, Heading(cut)));
        Assert.Equal(GameDetail.NoSuchGame, Sentence(cut));
        Assert.Empty(cut.FindAll("button.try-again"));
        Assert.Empty(cut.FindAll(".game-art"));
    }

    /// <remarks>A failed fetch says so and DOES offer the retry, because a retry can help.</remarks>
    [Fact]
    public void AFailedFetchSaysSoAndOffersTheRetry()
    {
        var cut = RenderGame(outcome: CatalogOutcome.Failed);

        cut.WaitForAssertion(() => Assert.Equal(GameDetail.UnavailableHeading, Heading(cut)));
        Assert.Equal(GameDetail.CouldNotLoad, Sentence(cut));
        Assert.Single(cut.FindAll("button.try-again"));
    }

    // ============================================================ the player count, and the 99

    /// <summary>
    /// 99 IS A STAND-IN FOR A CEILING THE SOURCE DID NOT RECORD AND MUST NOT REACH THE SCREEN.
    /// </summary>
    /// <remarks>
    /// Three of the published 308 carry <c>MaxPlayers</c> 99, and the field is a sentinel rather than a
    /// number: the source recorded no largest player count and the scrape wrote 99 for it.
    /// <c>GameText.Players</c> is where the rule lives -- it reads the published LIST, and a largest count
    /// above <c>LargestCeilingPrinted</c> prints "N or more players" rather than a number it cannot stand
    /// behind. The page says the rest in words, which a caption has no room for.
    /// <para>
    /// <b>THE FEWEST IS READ FROM THE LIST AND IS NOT A LITERAL 2.</b> The published record <c>set</c> plays
    /// from 1, so a hard-coded "2 or more players" would be false about it. This fixture's fewest is 1 for
    /// that reason.
    /// </para>
    /// <para>
    /// <b>MUTATION PROOF.</b> Changing the page's byline to read <c>MaxPlayers</c> -- the field the tile's
    /// own caption was first written against -- puts "99" on the screen and fails the second assertion.
    /// Raising <c>GameText.LargestCeilingPrinted</c> above 99 does the same. Removing the provenance
    /// sentence fails the third.
    /// </para>
    /// </remarks>
    [Fact]
    public void AGameWithNoRecordedCeilingNeverShowsTheStandInAndSaysThereIsNone()
    {
        var cut = RenderGames("open-table", Unbounded);

        cut.WaitForAssertion(() => Assert.Equal("An Open Table", Heading(cut)));

        Assert.Contains("1 or more players", Byline(cut), StringComparison.Ordinal);
        Assert.DoesNotContain("99", Text(cut), StringComparison.Ordinal);
        Assert.Contains(
            "The source recorded no largest number of players for this game, so the count above says only "
            + "the fewest it plays at.",
            Prose(cut, "Where these numbers came from"),
            StringComparison.Ordinal);
    }

    /// <remarks>
    /// AND THE SENTENCE IS NOT PRINTED WHERE THERE IS NO COUNT FOR IT TO BE ABOUT. <c>GameText.Players</c>
    /// answers null for a list that is gapped or whose fewest count is itself above the cut, and a page that
    /// said "the count above says only the fewest it plays at" with no count above it would be stating
    /// something false. Only a hand-edited file reaches that shape, which is why the guard is written
    /// against the field rather than against the data.
    /// </remarks>
    [Fact]
    public void TheNoCeilingSentenceIsAbsentWhereAGappedListRenderedNoPlayerCount() =>
        NoPlayerCountAndNoSentenceAboutOne(GappedAboveTheCut);

    /// <remarks>The other route to null: an unbroken list whose FEWEST count is itself above the cut.</remarks>
    [Fact]
    public void TheNoCeilingSentenceIsAbsentWhereEveryCountIsAboveTheOneThatCanBePrinted() =>
        NoPlayerCountAndNoSentenceAboutOne(WhollyAboveTheCut);

    private void NoPlayerCountAndNoSentenceAboutOne(string gamesJson)
    {
        var cut = RenderGames("gapped", gamesJson);

        cut.WaitForAssertion(() => Assert.Equal("A Gapped Count", Heading(cut)));

        Assert.Empty(cut.FindAll("p.game-byline .game-players"));
        Assert.DoesNotContain("99", Text(cut), StringComparison.Ordinal);
        Assert.DoesNotContain(
            "no largest number of players",
            Prose(cut, "Where these numbers came from"),
            StringComparison.Ordinal);
    }

    // ============================================================ a hand-typed ExpandsHandle

    /// <summary>
    /// A DANGLING, SELF-REFERENCING OR CYCLIC BASE GAME MUST NOT CRASH THE PAGE OR LOOP IT.
    /// </summary>
    /// <remarks>
    /// <c>ExpandsHandle</c> is typed by hand in the editor, so it can name nothing, name the record itself,
    /// or take part in a circle. The published collection reaches none of the three -- 77 records name a base
    /// game, every one resolves, none names itself and no chain is longer than one hop -- which is exactly
    /// why these guards are written against the FIELD and not against the data.
    /// <para>
    /// <b>ONE HOP AND NEVER A WALK is what makes a cycle survivable.</b> The page asks one question in each
    /// direction -- which record has this handle, and which records name this handle -- so there is no chain
    /// to follow and nothing to loop. Two records naming each other show each as the other's expansion,
    /// which is what the data says.
    /// </para>
    /// <para>
    /// <b>MUTATION PROOF.</b> Dropping the self-handle exclusion from <c>BaseGame</c> makes the first case
    /// render "Expands Itself" linking to its own page and fails it; dropping it from <c>Expansions</c> lists
    /// the game under its own Expansions heading and fails the same case. Replacing either with a walk up or
    /// down the chain hangs the cyclic case, which fails on the test's timeout rather than on an assertion --
    /// so the cyclic case is also asserted POSITIVELY, on each record naming the other, rather than only on
    /// the page not hanging.
    /// </para>
    /// </remarks>
    [Fact]
    public void ADanglingBaseGameNamesNothingAndRendersNothing()
    {
        var cut = RenderGames("dangling", Dangling);

        cut.WaitForAssertion(() => Assert.Equal("A Dangling Expansion", Heading(cut)));

        Assert.Empty(cut.FindAll("p.game-expands"));
        Assert.DoesNotContain("Expands", Text(cut), StringComparison.Ordinal);
        Assert.DoesNotContain("Expansions", SectionHeadings(cut));
        Assert.DoesNotContain("nowhere-at-all", Text(cut), StringComparison.Ordinal);
    }

    [Fact]
    public void AGameThatNamesItselfAsItsOwnBaseGameSaysNothingAboutIt()
    {
        var cut = RenderGames("itself", SelfReferencing);

        cut.WaitForAssertion(() => Assert.Equal("Itself", Heading(cut)));

        Assert.Empty(cut.FindAll("p.game-expands"));
        Assert.DoesNotContain("Expansions", SectionHeadings(cut));
    }

    [Theory]
    [InlineData("one", "One", "Two")]
    [InlineData("two", "Two", "One")]
    public void TwoGamesNamingEachOtherEachShowTheOtherOnceAndNeitherLoops(
        string handle, string heading, string other)
    {
        var cut = RenderGames(handle, Cyclic);

        cut.WaitForAssertion(() => Assert.Equal(heading, Heading(cut)));

        Assert.Equal(GameText.Expands(other), cut.Find("p.game-expands").TextContent.Trim());
        Assert.Equal("games/" + other.ToLowerInvariant(), cut.Find("p.game-expands a").GetAttribute("href"));
        Assert.Equal([other], Expansions(cut));
    }

    private static List<string> Expansions(IRenderedComponent<MovieLibrary.Web.App> cut) =>
        [.. cut.FindAll("ul.game-expansions li a").Select(a => a.TextContent.Trim())];

    /// <remarks>
    /// THE WHOLE COLLECTION'S EXPANSIONS AND NEVER THE WALL'S FILTERED GROUP. A reader who arrived from a
    /// wall narrowed to two-player games must not be told a game has one expansion when it has two: the
    /// wall's grouped view nests only what passed its filter, and says "matching" for that reason, while a
    /// page about one game owes the reader all of them.
    /// </remarks>
    [Fact]
    public void TheExpansionsListedAreEveryOneTheCollectionHolds()
    {
        var cut = RenderGames("azul", TwoExpansionsForAzul);

        cut.WaitForAssertion(() => Assert.Equal("Azul", Heading(cut)));

        Assert.Equal(["Azul: An Add-On", "Azul: Another Add-On"], Expansions(cut));
        Assert.Equal(
            ["games/azul-an-add-on", "games/azul-another-add-on"],
            cut.FindAll("ul.game-expansions li a").Select(a => a.GetAttribute("href")));
    }

    /// <remarks>
    /// AND THE PAGE SAYS THE RECORD IS AN EXPANSION ITSELF, which nothing it is given carries:
    /// <c>TileView.ForGame</c> names a base game only on the GROUPED wall and only where the filter left that
    /// game out, so a reader arriving from an ordinary tile has been told nothing at all about it. The phrase
    /// comes from <c>GameText.Expands</c>, so this page and the grouped wall's tile agree character for
    /// character (SC 3.2.4 Consistent Identification), and the whole phrase is the link, so its purpose is
    /// determinable from its own text (SC 2.4.4).
    /// </remarks>
    [Fact]
    public void AnExpansionSaysWhatItExpandsAndLinksToIt()
    {
        var cut = RenderGame("/games/azul-an-add-on");

        cut.WaitForAssertion(() => Assert.Equal("Azul: An Add-On", Heading(cut)));

        var line = cut.Find("p.game-expands");
        Assert.Equal(GameText.Expands("Azul"), line.TextContent.Trim());
        Assert.Equal("games/azul", line.QuerySelector("a")!.GetAttribute("href"));
    }

    // ============================================================ the complexity rows

    /// <summary>
    /// AN ABSENT FACT RENDERS NOTHING: NO PLACEHOLDER, NO "Unknown", NO EMPTY ROW.
    /// </summary>
    /// <remarks>
    /// Both complexity scores are present on exactly the same 110 of the published 308, so 198 games show
    /// neither row, and that silence is the true statement: nobody scored them. The scale is the one they
    /// were collected on and is NOT the community rating's -- both are stored 1 to 5, and only the rating is
    /// doubled for display.
    /// <para>
    /// <b>MUTATION PROOF, IN BOTH DIRECTIONS, WHICH IS WHY THIS IS A THEORY OVER TWO GAMES.</b> Dropping the
    /// null guard from <c>GameText.Complexity</c> renders "0.0 out of 5" rows on the unscored game and fails
    /// its case. Dropping the rows from the page renders nothing on the scored game and fails the other. A
    /// test over only the unscored game would pass over a page that had stopped rendering complexity at all.
    /// </para>
    /// </remarks>
    [Theory]
    [InlineData("/games/azul", "1.5 out of 5", "2.5 out of 5")]
    [InlineData("/games/a-solo-game", null, null)]
    public void ComplexityIsARowWhenItWasScoredAndNoRowAtAllWhenItWasNot(
        string address, string? learning, string? strategy)
    {
        var cut = RenderGame(address);

        cut.WaitForAssertion(() => Assert.NotEmpty(cut.FindAll(".game-art")));

        var facts = Facts(cut);
        var learningRows = facts.Where(f => f.Term == "Learning complexity").ToList();
        var strategyRows = facts.Where(f => f.Term == "Strategy complexity").ToList();

        if (learning is null)
        {
            Assert.Empty(learningRows);
            Assert.Empty(strategyRows);
            Assert.DoesNotContain("out of 5", Text(cut), StringComparison.Ordinal);
            Assert.DoesNotContain("Unknown", Text(cut), StringComparison.Ordinal);
        }
        else
        {
            Assert.Equal(learning, Assert.Single(learningRows).Value);
            Assert.Equal(strategy, Assert.Single(strategyRows).Value);
        }
    }

    // ============================================================ the community rating

    /// <summary>
    /// THE STORED RATING IS DOUBLED ONCE AND ONLY ONCE.
    /// </summary>
    /// <remarks>
    /// The community rating is stored 1 to 5 on 290 of the published 308 and is shown out of ten.
    /// <c>GameFilter.OutOfTen</c> is the single place that rescale happens; <c>GameText.CommunityRating</c>
    /// formats what it returns and multiplies nothing. Azul's 4.1 is 8.2/10, which is the one arithmetic a
    /// second rescale would change: 16.4 cannot be mistaken for a correct figure, and nor can 4.1.
    /// <para>
    /// <b>HIS OWN SCORE IS NOT THIS NUMBER.</b> <c>TitlePreference</c> is 0 to 10 and is the owner's; the
    /// stars below the box are where it lives. The games TILE substitutes one for the other because a 112px
    /// caption has room for one, and that is a width decision rather than a statement about which number the
    /// page shows.
    /// </para>
    /// <para>
    /// <b>MUTATION PROOF.</b> Doubling again in the page or in <c>GameText.CommunityRating</c> renders
    /// "Community 16.4/10" and fails this; removing the doubling from <c>GameFilter.OutOfTen</c> renders
    /// "Community 4.1/10" and fails it too. Removing the provenance sentence fails the last assertion, which
    /// is the only place on the site that can say the number was collected out of five.
    /// </para>
    /// </remarks>
    [Fact]
    public void TheCommunityRatingIsShownOutOfTenAndIsRescaledExactlyOnce()
    {
        var cut = RenderGame();

        cut.WaitForAssertion(() => Assert.Equal("Azul", Heading(cut)));

        Assert.Equal("Community 8.2/10", cut.Find("p.game-byline .game-community-rating").TextContent.Trim());
        Assert.DoesNotContain("16.4", Text(cut), StringComparison.Ordinal);
        Assert.Contains(
            "They gave it out of five and this page shows it out of ten, so the number here is twice the "
            + "one the source recorded.",
            Prose(cut, "Where these numbers came from"),
            StringComparison.Ordinal);
    }

    /// <remarks>
    /// An unrated game shows no community fact at all rather than "Community 0.0/10", which is the shape 18
    /// of the published 308 have, and the provenance clause about the rescale goes with it: an explanation of
    /// a number the page did not print is a page saying something false.
    /// </remarks>
    [Fact]
    public void AnUnratedGameShowsNoCommunityFactAndNoSentenceAboutOne()
    {
        var cut = RenderGame("/games/the-crew");

        cut.WaitForAssertion(() => Assert.Equal("The Crew", Heading(cut)));

        Assert.Empty(cut.FindAll("p.game-byline .game-community-rating"));
        Assert.DoesNotContain("Community", Text(cut), StringComparison.Ordinal);
        Assert.DoesNotContain(
            "out of five",
            Prose(cut, "Where these numbers came from"),
            StringComparison.Ordinal);
    }

    // ============================================================ the byline and the facts

    /// <remarks>
    /// THE WHOLE PLAYTIME RANGE, which is the one place the page deliberately says more than the tile:
    /// <c>GameText.Playtime</c> shows the longest alone because a 112px column has room for one number.
    /// </remarks>
    [Fact]
    public void TheBylineCarriesTheYearThePlayersTheWholePlaytimeRangeAndTheRating()
    {
        var cut = RenderGame();

        cut.WaitForAssertion(() => Assert.Equal("Azul", Heading(cut)));

        Assert.Equal("2017 | 2 to 4 players | 30 to 45 minutes | Community 8.2/10", Byline(cut));
    }

    /// <remarks>
    /// THE TERMS ARE THE FACET PANEL'S OWN WORDS where the panel offers the same quantity, because a filter
    /// and a fact list naming one quantity two ways is SC 3.2.4 Consistent Identification failing between two
    /// things a reader meets one click apart. The order is the page's and is asserted, so a row cannot move
    /// without this being read again.
    /// </remarks>
    [Fact]
    public void TheFactListIsTheRowsThisGameHasInTheOrderThePageGivesThem()
    {
        var cut = RenderGame();

        cut.WaitForAssertion(() => Assert.Equal("Azul", Heading(cut)));

        Assert.Equal(
            [("Minimum age", "8 and over"),
             ("Learning complexity", "1.5 out of 5"),
             ("Strategy complexity", "2.5 out of 5"),
             ("Mechanics", "Tile Placement, Set Collection"),
             ("Categories", "Abstract")],
            Facts(cut));
    }

    /// <remarks>
    /// A GAME WITH NOTHING TO LIST DRAWS NO Details HEADING, and the published collection has a subject for
    /// it rather than a hypothetical one: one record carries no player counts, no playtime, no age, no
    /// complexity, no rating, no mechanic, no category and neither link. A heading over an empty list is the
    /// placeholder this page does not print.
    /// </remarks>
    [Fact]
    public void AGameWithNoFactsToListDrawsNoDetailsSection()
    {
        var cut = RenderGame("/games/a-solo-game");

        cut.WaitForAssertion(() => Assert.Equal("A Solo Game", Heading(cut)));

        Assert.NotEmpty(cut.FindAll(".game-art"));
        Assert.Empty(cut.FindAll("dl.facts"));
        Assert.DoesNotContain("Details", SectionHeadings(cut));
        Assert.DoesNotContain("Description", SectionHeadings(cut));
        Assert.DoesNotContain("Read more", SectionHeadings(cut));
    }

    // ============================================================ the tags

    /// <remarks>
    /// THE TAGS ARE LINKS THAT FILTER THE WALL, and that is what makes the long tail reachable at all: the
    /// panel lists the common mechanics and categories and files the rest behind a tail disclosure, so for
    /// most of the 116 mechanics and 76 categories a game's own page is where a reader meets the name AND the
    /// only place it can be acted on. The key comes from <c>QueryState</c> and is never typed here, so one
    /// name serves the panel, this page and the wall's reader; the value is escaped, which a mechanic such as
    /// "Action / Movement Programming" needs.
    /// </remarks>
    [Fact]
    public void EveryMechanicAndCategoryIsALinkToTheWallNarrowedByIt()
    {
        var cut = RenderGame();

        cut.WaitForAssertion(() => Assert.Equal("Azul", Heading(cut)));

        Assert.Equal(
            ["games?" + QueryState.MechanicKey + "=Tile%20Placement",
             "games?" + QueryState.MechanicKey + "=Set%20Collection",
             "games?" + QueryState.CategoryKey + "=Abstract"],
            cut.FindAll("dl.facts a.game-tag").Select(a => a.GetAttribute("href")));
    }

    /// <summary>
    /// THE "Expansion" CATEGORY IS TEXT AND NEVER A LINK, AND IT IS NOT HIDDEN EITHER.
    /// </summary>
    /// <remarks>
    /// <c>QueryState.ReadGames</c> strips that value out of an incoming address and the panel never offers
    /// it, so a link carrying it would narrow nothing and land on an unfiltered wall -- a control that
    /// promises a filter and delivers none. The word still appears, because 67 of the published records carry
    /// it and dropping it would hide a published fact.
    /// </remarks>
    [Fact]
    public void TheExpansionCategoryIsShownAsPlainTextRatherThanAsALinkThatFiltersNothing()
    {
        var cut = RenderGame("/games/azul-an-add-on");

        cut.WaitForAssertion(() => Assert.Equal("Azul: An Add-On", Heading(cut)));

        var categories = Facts(cut).Single(f => f.Term == "Categories");
        Assert.Equal(GameFilter.ExpansionCategory, categories.Value);
        Assert.Equal(
            GameFilter.ExpansionCategory,
            cut.Find("dl.facts span.game-tag-plain").TextContent.Trim());
        Assert.DoesNotContain(
            GameFilter.ExpansionCategory,
            cut.FindAll("dl.facts a.game-tag").Select(a => a.TextContent.Trim()));
    }

    // ============================================================ the description, the art and the controls

    /// <remarks>
    /// The description is the scrape's own markup through <c>GameProse</c>, and the container is a
    /// <c>div</c>: the collection holds 569 paragraph elements, and a <c>p</c> wrapper round them is invalid
    /// markup the browser auto-closes, which breaks the visual order and the reading order together.
    /// </remarks>
    [Fact]
    public void TheDescriptionIsRenderedAsMarkupInsideADiv()
    {
        var cut = RenderGame();

        cut.WaitForAssertion(() => Assert.Equal("Azul", Heading(cut)));

        var body = Section(cut, "Description").QuerySelector("div.game-description")!;
        Assert.Equal("DIV", body.TagName);
        Assert.Equal("<p>Place the tiles.</p>", body.InnerHtml);
    }

    /// <remarks>
    /// The LARGE copy of the box, named by the handle as both files are, and <c>alt=""</c> because the game's
    /// name is the <c>h1</c> immediately above: a description here would be the game named twice. The
    /// dimensions reserve a square before the file arrives; the stylesheet fits any shape inside it.
    /// </remarks>
    [Fact]
    public void TheBoxArtIsTheLargeCopyAndIsDecorative()
    {
        var cut = RenderGame();

        cut.WaitForAssertion(() => Assert.Equal("Azul", Heading(cut)));

        var img = cut.Find(".game-box-frame img.game-box");
        Assert.Equal("img/games/full/azul.webp", img.GetAttribute("src"));
        Assert.Equal(string.Empty, img.GetAttribute("alt"));
        Assert.Equal("1200", img.GetAttribute("width"));
        Assert.Equal("1200", img.GetAttribute("height"));
    }

    /// <summary>
    /// The owner's own controls, keyed as a GAME: the handle, and TMDB id 0 passed explicitly.
    /// </summary>
    /// <remarks>
    /// <b>AND NO ListChoices, WHICH IS SCOPE RATHER THAN AN OMISSION.</b>
    /// <c>PreferenceStore.CountInPublished</c> takes film keys and series keys and says in its own remarks
    /// that no page puts a game in a list; a control here with no games key set in that method would make the
    /// lists page's row counts understate every list a game was added to, silently. The two go in together or
    /// neither does, so the absence is asserted rather than left to be noticed.
    /// </remarks>
    [Fact]
    public void TheOwnersColumnCarriesTheHeartAndTheStarsAndNoListControl()
    {
        var cut = RenderGame();

        cut.WaitForAssertion(() => Assert.Equal("Azul", Heading(cut)));

        var frame = cut.Find(".game-box-frame");
        Assert.Equal("Your library", frame.QuerySelector("h2.visually-hidden")!.TextContent.Trim());
        Assert.NotNull(frame.QuerySelector("button.tile-fav"));
        Assert.NotNull(frame.QuerySelector(".rating-options"));
        Assert.Empty(cut.FindAll(".list-chips"));
    }

    /// <remarks>
    /// Each outward link names its destination AND the game it belongs to, so its purpose is determinable
    /// from the link alone rather than from a term beside it -- which is why these are not rows of the fact
    /// list, where a <c>dt</c> reading "Rulebook" over a <c>dd</c> link reading "Rulebook" would say the word
    /// twice to a screen reader. No <c>target</c> and no <c>title</c>.
    /// </remarks>
    [Fact]
    public void TheOutwardLinksNameTheirDestinationAndTheGame()
    {
        var cut = RenderGames("linked", WithBothLinks);

        cut.WaitForAssertion(() => Assert.Equal("A Linked Game", Heading(cut)));

        var links = Section(cut, "Read more").QuerySelectorAll("a");
        Assert.Equal(
            ["The rulebook for A Linked Game", "The official page for A Linked Game"],
            links.Select(a => a.TextContent.Trim()));
        Assert.Equal(
            ["https://e.test/rules.pdf", "https://e.test/official"],
            links.Select(a => a.GetAttribute("href")));
        Assert.All(links, a => Assert.Null(a.GetAttribute("target")));
        Assert.All(links, a => Assert.Null(a.GetAttribute("title")));
    }

    /// <remarks>
    /// The snapshot clause is on EVERY game's page, because it is true of every figure above it and this is
    /// the only place on the site with room to say it: a caption has none, and the wall is read across sixty
    /// records at once where this is read about one.
    /// </remarks>
    [Theory]
    [InlineData("/games/azul")]
    [InlineData("/games/a-solo-game")]
    public void EveryGamePageSaysWhereItsNumbersCameFrom(string address)
    {
        var cut = RenderGame(address);

        cut.WaitForAssertion(() => Assert.NotEmpty(cut.FindAll(".game-art")));

        Assert.Contains(
            "Everything above was taken from a board game site in 2023, in one pass. That site has since "
            + "closed",
            Prose(cut, "Where these numbers came from"),
            StringComparison.Ordinal);
    }

    // ============================================================ the scripted catalogues

    /// <summary>
    /// A record whose largest player count is the scrape's stand-in, and whose fewest is 1.
    /// </summary>
    /// <remarks>
    /// <b>THE LIST IS CONTIGUOUS FROM 1 TO 99, AND THAT IS THE MEASURED SHAPE RATHER THAN A CONVENIENCE.</b>
    /// The editor derives <c>PlayerCounts</c> from the two bounds, so a record whose largest is 99 carries
    /// every count up to it: measured on 2026-12-28, <c>set</c> holds 99 entries from 1 and the other two
    /// hold 98 from 2, all three unbroken. <c>GameText.Players</c> prints "N or more players" only for an
    /// UNBROKEN list, so a fixture that wrote [1..8, 99] would answer null and this test would pass over a
    /// page that never printed the phrase at all -- which is exactly what the first draft of it did.
    /// <para>
    /// <b>The fewest is 1 and not 2</b>, because <c>set</c>'s is, and a page that hard-coded 2 would be
    /// false about the one published record this rule exists for.
    /// </para>
    /// </remarks>
    private static string Unbounded =>
        """
        [{"Name":"An Open Table","Handle":"open-table","ImageUrl":"https://e.test/o.jpg","YearPublished":2016,
          "MinPlayers":1,"MaxPlayers":99,"PlayerCounts":[@COUNTS@],"MinPlaytime":10,
          "MaxPlaytime":10,"MinAge":8,"Description":null,"AverageRating":null,
          "AverageLearningComplexity":null,"AverageStrategyComplexity":null,"Mechanics":[],"Categories":[],
          "RulesUrl":null,"OfficialUrl":null,"ExpandsHandle":null}]
        """.Replace("@COUNTS@", Counts(1, 99), StringComparison.Ordinal);

    /// <summary>
    /// A list with a GAP, wholly above the printed ceiling, which <c>GameText.Players</c> answers null for.
    /// </summary>
    private const string GappedAboveTheCut =
        """
        [{"Name":"A Gapped Count","Handle":"gapped","ImageUrl":"https://e.test/g.jpg","YearPublished":2016,
          "MinPlayers":40,"MaxPlayers":99,"PlayerCounts":[40,99],"MinPlaytime":null,"MaxPlaytime":null,
          "MinAge":null,"Description":null,"AverageRating":null,"AverageLearningComplexity":null,
          "AverageStrategyComplexity":null,"Mechanics":[],"Categories":[],"RulesUrl":null,"OfficialUrl":null,
          "ExpandsHandle":null}]
        """;

    /// <summary>
    /// An UNBROKEN list whose fewest count is itself above the printed ceiling, which
    /// <c>GameText.Players</c> also answers null for -- by the other of its two routes to null, which is why
    /// both shapes are in front of the page.
    /// </summary>
    /// <remarks>Only a hand-edited file reaches either; the editor derives the list from the bounds.</remarks>
    private static string WhollyAboveTheCut =>
        """
        [{"Name":"A Gapped Count","Handle":"gapped","ImageUrl":"https://e.test/g.jpg","YearPublished":2016,
          "MinPlayers":31,"MaxPlayers":99,"PlayerCounts":[@COUNTS@],"MinPlaytime":null,"MaxPlaytime":null,
          "MinAge":null,"Description":null,"AverageRating":null,"AverageLearningComplexity":null,
          "AverageStrategyComplexity":null,"Mechanics":[],"Categories":[],"RulesUrl":null,"OfficialUrl":null,
          "ExpandsHandle":null}]
        """.Replace("@COUNTS@", Counts(31, 99), StringComparison.Ordinal);

    /// <summary>An unbroken run of counts, as the editor writes one.</summary>
    private static string Counts(int fewest, int most) =>
        string.Join(",", Enumerable.Range(fewest, most - fewest + 1));

    /// <summary>A base game that is in no catalogue, which the editor accepts because the field is typed.</summary>
    private const string Dangling =
        """
        [{"Name":"A Dangling Expansion","Handle":"dangling","ImageUrl":"https://e.test/d.jpg",
          "YearPublished":2016,"MinPlayers":2,"MaxPlayers":4,"PlayerCounts":[2,3,4],"MinPlaytime":null,
          "MaxPlaytime":null,"MinAge":null,"Description":null,"AverageRating":null,
          "AverageLearningComplexity":null,"AverageStrategyComplexity":null,"Mechanics":[],"Categories":[],
          "RulesUrl":null,"OfficialUrl":null,"ExpandsHandle":"nowhere-at-all"}]
        """;

    private const string SelfReferencing =
        """
        [{"Name":"Itself","Handle":"itself","ImageUrl":"https://e.test/i.jpg","YearPublished":2016,
          "MinPlayers":2,"MaxPlayers":4,"PlayerCounts":[2,3,4],"MinPlaytime":null,"MaxPlaytime":null,
          "MinAge":null,"Description":null,"AverageRating":null,"AverageLearningComplexity":null,
          "AverageStrategyComplexity":null,"Mechanics":[],"Categories":[],"RulesUrl":null,"OfficialUrl":null,
          "ExpandsHandle":"itself"}]
        """;

    /// <summary>Two records each naming the other, which no walk up or down the chain survives.</summary>
    private const string Cyclic =
        """
        [{"Name":"One","Handle":"one","ImageUrl":"https://e.test/1.jpg","YearPublished":2016,
          "MinPlayers":2,"MaxPlayers":4,"PlayerCounts":[2,3,4],"MinPlaytime":null,"MaxPlaytime":null,
          "MinAge":null,"Description":null,"AverageRating":null,"AverageLearningComplexity":null,
          "AverageStrategyComplexity":null,"Mechanics":[],"Categories":[],"RulesUrl":null,"OfficialUrl":null,
          "ExpandsHandle":"two"},
         {"Name":"Two","Handle":"two","ImageUrl":"https://e.test/2.jpg","YearPublished":2016,
          "MinPlayers":2,"MaxPlayers":4,"PlayerCounts":[2,3,4],"MinPlaytime":null,"MaxPlaytime":null,
          "MinAge":null,"Description":null,"AverageRating":null,"AverageLearningComplexity":null,
          "AverageStrategyComplexity":null,"Mechanics":[],"Categories":[],"RulesUrl":null,"OfficialUrl":null,
          "ExpandsHandle":"one"}]
        """;

    private const string TwoExpansionsForAzul =
        """
        [{"Name":"Azul","Handle":"azul","ImageUrl":"https://e.test/a.jpg","YearPublished":2017,
          "MinPlayers":2,"MaxPlayers":4,"PlayerCounts":[2,3,4],"MinPlaytime":30,"MaxPlaytime":45,"MinAge":8,
          "Description":null,"AverageRating":null,"AverageLearningComplexity":null,
          "AverageStrategyComplexity":null,"Mechanics":[],"Categories":[],"RulesUrl":null,"OfficialUrl":null,
          "ExpandsHandle":null},
         {"Name":"Azul: An Add-On","Handle":"azul-an-add-on","ImageUrl":"https://e.test/b.jpg",
          "YearPublished":2018,"MinPlayers":null,"MaxPlayers":null,"PlayerCounts":[],"MinPlaytime":null,
          "MaxPlaytime":null,"MinAge":null,"Description":null,"AverageRating":null,
          "AverageLearningComplexity":null,"AverageStrategyComplexity":null,"Mechanics":[],
          "Categories":["Expansion"],"RulesUrl":null,"OfficialUrl":null,"ExpandsHandle":"azul"},
         {"Name":"Azul: Another Add-On","Handle":"azul-another-add-on","ImageUrl":"https://e.test/c.jpg",
          "YearPublished":2019,"MinPlayers":null,"MaxPlayers":null,"PlayerCounts":[],"MinPlaytime":null,
          "MaxPlaytime":null,"MinAge":null,"Description":null,"AverageRating":null,
          "AverageLearningComplexity":null,"AverageStrategyComplexity":null,"Mechanics":[],
          "Categories":["Expansion"],"RulesUrl":null,"OfficialUrl":null,"ExpandsHandle":"azul"}]
        """;

    private const string WithBothLinks =
        """
        [{"Name":"A Linked Game","Handle":"linked","ImageUrl":"https://e.test/l.jpg","YearPublished":2016,
          "MinPlayers":2,"MaxPlayers":4,"PlayerCounts":[2,3,4],"MinPlaytime":null,"MaxPlaytime":null,
          "MinAge":null,"Description":null,"AverageRating":null,"AverageLearningComplexity":null,
          "AverageStrategyComplexity":null,"Mechanics":[],"Categories":[],
          "RulesUrl":"https://e.test/rules.pdf","OfficialUrl":"https://e.test/official",
          "ExpandsHandle":null}]
        """;
}
