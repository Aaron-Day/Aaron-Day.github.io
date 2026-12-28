using AngleSharp.Dom;
using Bunit;
using Microsoft.AspNetCore.Components;
using MovieLibrary.Core.Games;
using MovieLibrary.Core.Models;
using MovieLibrary.Web.Editor;
using MovieLibrary.Web.Editor.Components;
using MovieLibrary.Web.Editor.Pages;
using MovieLibrary.Web.Editor.Store;

namespace MovieLibrary.Web.Tests;

/// <summary>
/// The games page: its states, its grant, and what a save actually writes.
/// </summary>
/// <remarks>
/// <b>The save is the half that cannot be checked by looking at the screen.</b> games.json IS what the site
/// fetches; there is no pipeline between the two and no build step that produces it. A save that wrote the
/// record store instead would look identical on this page, pass every rendered assertion and publish
/// nothing, so the path and the bytes are both asserted here against the serializer that owns them.
/// </remarks>
public sealed class GameEditorTests
{
    private sealed class Region : IStatusRegion
    {
        public List<string> Said { get; } = [];

        public List<string> Alerted { get; } = [];

        public void Status(string text) => Said.Add(text);

        public void Alert(string text) => Alerted.Add(text);
    }

    /// <summary>
    /// A source that serves board games and throws for everything else, on the argument every other stub in
    /// this suite is written on: a stub that answers "no films" lets a rule about films go green without
    /// ever reaching one, and this page asks for none.
    /// </summary>
    private sealed class Source(IReadOnlyList<GameRecord> games, CatalogState state = CatalogState.Ready)
        : ICatalogSource
    {
        public int Fetches { get; private set; }

        public Task<(CatalogState State, IReadOnlyList<GameRecord> Games)> GamesAsync()
        {
            Fetches++;
            return Task.FromResult((state, games));
        }

        public Task<(CatalogState State, IReadOnlyList<MovieRecord> Movies)> MoviesAsync() =>
            throw new NotSupportedException("This test source serves board games only.");

        public Task<(CatalogState State, CatalogMeta? Meta)> MetaAsync() =>
            throw new NotSupportedException("This test source serves board games only.");

        public Task<(CatalogState State, IReadOnlyList<ShowSummary> Shows)> ShowsAsync() =>
            throw new NotSupportedException("This test source serves board games only.");

        public Task<(CatalogState State, ShowRecord? Show)> ShowAsync(string slug) =>
            throw new NotSupportedException("This test source serves board games only.");
    }

    internal static GameRecord Game(string name, string handle) =>
        new(name, handle, "https://e.test/" + handle + ".jpg", 2017, 2, 4, [2, 3, 4], 30, 45, 8,
            null, 4.2, null, null, ["Tile Placement"], ["Abstract Strategy"], null, null);

    /// <summary>
    /// Three games in an order that is NOT alphabetical, which is the point: the collection's own order is
    /// the order the dead source listed it in, so nothing here may reorder it.
    /// </summary>
    private static readonly GameRecord[] Three =
    [
        Game("Wingspan", "wingspan"),
        Game("Azul", "azul"),
        Game("7 Wonders", "7-wonders"),
    ];

    private sealed class Page : IAsyncDisposable
    {
        public BunitContext Context { get; } = new();

        public Region Region { get; } = new();

        public Source Catalog { get; }

        public BunitJSModuleInterop Module { get; }

        public JSRuntimeInvocationHandler<bool> Writes { get; }

        public Page(
            IReadOnlyList<GameRecord>? games = null, CatalogState state = CatalogState.Ready,
            bool supported = true, string? folder = "MovieLibrary", string environment = "Development")
        {
            Module = EditorPage.ScriptFolder(Context, supported, folder);
            Writes = Module.Setup<bool>("writeAt", _ => true);
            Catalog = new Source(games ?? Three, state);

            EditorPage.Register(
                Context, EditorPage.Environment(environment), Catalog, Region, new ManualTimeProvider(),
                Context.JSInterop.JSRuntime);
        }

        public IRenderedComponent<GameEditor> Open(bool withForm = true)
        {
            var cut = Context.Render<GameEditor>();
            if (withForm) cut.WaitForState(() => cut.FindAll("div.game-form").Count == 1);
            return cut;
        }

        /// <summary>Every path that crossed the boundary as a write, in order.</summary>
        public List<string> Paths => Module.Invocations
            .Where(i => i.Identifier == "writeAt")
            .Select(i => (string)i.Arguments[0]!)
            .ToList();

        /// <summary>Every text that crossed the boundary as a write, in order.</summary>
        public List<string> Written => Module.Invocations
            .Where(i => i.Identifier == "writeAt")
            .Select(i => (string)i.Arguments[1]!)
            .ToList();

        public List<JSRuntimeInvocation> Focuses => Context.JSInterop.Invocations
            .Where(i => i.Identifier.EndsWith("focus", StringComparison.Ordinal))
            .ToList();

        public ValueTask DisposeAsync() => Context.DisposeAsync();
    }

    /// <summary>Fills the form in with a game the collection does not hold.</summary>
    private static void TypeAGame(IRenderedComponent<GameEditor> cut, string handle = "cascadia")
    {
        cut.Find("input#game-name").Input("Cascadia");
        cut.Find("input#game-handle").Input(handle);
        cut.Find("input#game-min-players").Input("1");
        cut.Find("input#game-max-players").Input("4");
    }

    // ---- The states ----

    [Fact]
    public async Task OutsideDevelopmentThePageSaysSoAndRendersNoForm()
    {
        await using var page = new Page(environment: "Production");

        var cut = page.Open(withForm: false);

        Assert.Equal(GameEditor.NotLocalSentence, cut.Find(".catalog-state p").TextContent.Trim());
        Assert.Empty(cut.FindAll("div.game-form"));

        // And it never asks: a page that is not local fetches nothing.
        Assert.Equal(0, page.Catalog.Fetches);
    }

    [Fact]
    public async Task TheHeadingIsThereInEveryEnvironmentAndIsFocusable()
    {
        foreach (var environment in new[] { "Development", "Production" })
        {
            await using var page = new Page(environment: environment);

            var cut = page.Open(withForm: environment == "Development");
            var headings = cut.FindAll("h1");

            // App.razor's FocusOnNavigate selector is "#app h1", and FocusAsync() does not add tabindex
            // itself: it fails silently on an element that cannot take focus.
            Assert.Single(headings);
            Assert.Equal(GameEditor.Heading, headings[0].TextContent.Trim());
            Assert.Equal("-1", headings[0].GetAttribute("tabindex"));
        }
    }

    [Fact]
    public async Task TheRouteIsTheOneAddressAndTheAnnouncersEntryIsTheHeadingCharacterForCharacter()
    {
        await using var page = new Page();

        var routes = typeof(GameEditor).GetCustomAttributes(typeof(RouteAttribute), false)
            .Cast<RouteAttribute>().Select(r => r.Template).ToList();

        Assert.Equal(["/editor/games"], routes);

        // The announcer's own table is private, so the equality is asserted by arriving at the route in
        // RouteAnnouncerTests. This half pins the string the table has to carry.
        Assert.Equal("Game editor", GameEditor.Heading);
    }

    [Fact]
    public async Task AFetchThatDidNotProduceACatalogueStopsThePageAndOffersARetry()
    {
        await using var page = new Page(state: CatalogState.Failed);

        var cut = page.Open(withForm: false);

        cut.WaitForAssertion(() =>
            Assert.Equal(GameEditor.GamesFailedSentence, cut.Find(".catalog-state p").TextContent.Trim()));

        // NO FORM IN THIS STATE, and that is the load-bearing half: a save over a collection that is not
        // here would replace the file with one record.
        Assert.Empty(cut.FindAll("div.game-form"));
        Assert.Single(cut.FindAll("button.try-again"));

        cut.Find("button.try-again").Click();
        cut.WaitForAssertion(() => Assert.Equal(2, page.Catalog.Fetches));
    }

    [Fact]
    public async Task TheReadyStateCountsTheGamesAndRendersTheForm()
    {
        await using var page = new Page();

        var cut = page.Open();

        Assert.Equal(GameEditor.ReadySentence(3), cut.Find(".catalog-state p").TextContent.Trim());
        Assert.Empty(cut.FindAll("button.try-again"));
        Assert.Equal(18, cut.FindAll("div.game-field").Count);
    }

    [Fact]
    public async Task ThePageRendersNoSectionNoLiveRegionAndOneHeading()
    {
        await using var page = new Page();

        var root = MarkupRules.Parse(page.Open().Markup);

        // A named section is a region landmark this project's accessibility gate fails on.
        Assert.Empty(root.QuerySelectorAll("section"));
        Assert.Empty(root.QuerySelectorAll("[aria-live]"));
        Assert.Empty(root.QuerySelectorAll("[role=\"status\"], [role=\"alert\"]"));

        Assert.Empty(MarkupRules.ExactlyOneTopLevelHeading(root));
        Assert.Empty(MarkupRules.TopLevelHeadingIsExplicitlyFocusable(root));
        Assert.Empty(MarkupRules.HeadingLevelsNeverSkipALevel(root));
        Assert.Empty(MarkupRules.EveryIdReferenceResolves(root));
        Assert.Empty(MarkupRules.EveryInteractiveElementHasAnAccessibleName(root));
        Assert.Empty(MarkupRules.NoElementHasAPositiveTabIndex(root));
    }

    // ---- The save ----

    [Fact]
    public async Task ASaveWritesTheFileTheSiteFetchesAndNotTheRecordStore()
    {
        await using var page = new Page();

        var cut = page.Open();
        TypeAGame(cut);
        page.Writes.SetResult(true);

        cut.Find("button.game-save").Click();

        cut.WaitForAssertion(() => Assert.Single(page.Paths));

        // The served file, at the path inside the granted repository folder. Nothing else is written: the
        // record store is a different file with a different reader and publishing it would publish nothing.
        Assert.Equal("src/MovieLibrary.Web/wwwroot/data/games.json", page.Paths[0]);
        Assert.Equal(GameEditor.GamesPath, page.Paths[0]);
        Assert.DoesNotContain(page.Module.Invocations, i => i.Identifier is "writeText" or "writePayload");
    }

    [Fact]
    public async Task TheTextThatReachesTheWriteIsExactlyWhatTheSerializerProducesAndTheRecordOrderIsKept()
    {
        // THE REVIEWER'S RULE, and it has two halves. The BYTES, because a second set of serializer options
        // anywhere would camel-case this file: JsonSerializerDefaults.Web camel-cases on write and matches
        // case-insensitively on read, so the file would load back correctly and pass every other test here
        // while quietly undoing the owner's recorded decision to publish keys he can read in a diff. And the
        // ORDER, because the collection's order is the dead source's own and nothing on this page knows the
        // rule behind it: the names are not sorted, so filing a new record "by name" would mean choosing a
        // new order for the whole collection in the middle of adding one record to it.
        await using var page = new Page();

        var cut = page.Open();
        TypeAGame(cut);
        page.Writes.SetResult(true);

        cut.Find("button.game-save").Click();

        cut.WaitForAssertion(() => Assert.Single(page.Written));

        var text = page.Written[0];
        var expected = GamesFile.Serialize(
            [.. Three, new GameRecord("Cascadia", "cascadia", "", null, 1, 4, [1, 2, 3, 4], null, null, null,
                null, null, null, null, [], [], null, null)]);

        Assert.Equal(expected, text);

        // And the same claim read back off the bytes, so a failure says WHICH half went wrong.
        var written = System.Text.Json.JsonSerializer.Deserialize<GameRecord[]>(text)!;
        Assert.Equal(["wingspan", "azul", "7-wonders", "cascadia"], written.Select(g => g.Handle));
        Assert.Contains("\"Handle\": \"cascadia\"", text, StringComparison.Ordinal);
        Assert.DoesNotContain("\"handle\":", text, StringComparison.Ordinal);
    }

    [Fact]
    public async Task ASaveThatWorkedNamesWhatWasAddedTheFileTheFolderAndTheWayBack()
    {
        await using var page = new Page();

        var cut = page.Open();
        TypeAGame(cut);
        page.Writes.SetResult(true);

        cut.Find("button.game-save").Click();

        cut.WaitForAssertion(() => Assert.NotEqual("", cut.Find("p.game-outcome").TextContent));

        var said = cut.Find("p.game-outcome").TextContent;
        Assert.Equal(GameEditor.Added("Cascadia", "MovieLibrary", 4), said);
        Assert.Contains("Cascadia", said, StringComparison.Ordinal);
        Assert.Contains(GameEditor.GamesPath, said, StringComparison.Ordinal);
        Assert.Contains("MovieLibrary", said, StringComparison.Ordinal);
        Assert.Contains(".bak", said, StringComparison.Ordinal);

        // The count on the page moves with the file, and the form is empty and ready for the next game.
        Assert.Equal(GameEditor.ReadySentence(4), cut.Find(".catalog-state p").TextContent.Trim());
        Assert.Equal("", cut.Find("input#game-name").GetAttribute("value"));
        Assert.Equal("", cut.Find("input#game-handle").GetAttribute("value"));
    }

    [Fact]
    public async Task AddingTheSameGameTwiceIsRefusedByItsOwnHandleRatherThanWrittenTwice()
    {
        await using var page = new Page();

        var cut = page.Open();
        TypeAGame(cut);
        page.Writes.SetResult(true);
        cut.Find("button.game-save").Click();
        cut.WaitForAssertion(() => Assert.Single(page.Written));

        // Typed again, by hand, exactly as a second press after a slip would type it.
        TypeAGame(cut);
        cut.Find("button.game-save").Click();

        cut.WaitForAssertion(() =>
            Assert.Contains("already belongs to another game", cut.Find("p#game-handle-error").TextContent,
                StringComparison.Ordinal));
        Assert.Single(page.Written);
    }

    [Fact]
    public async Task ARefusedSaveWritesNothingSaysNothingInTheOutcomeAndLandsOnTheFirstWrongField()
    {
        await using var page = new Page();

        var cut = page.Open();

        // Captured on the render that CREATED the input: a reference capture is applied once, on that
        // render, so the id has to be read before anything re-renders the box.
        var name = cut.Find("input#game-name").GetAttribute("blazor:elementreference");

        cut.Find("input#game-handle").Input("cascadia");   // a handle and no name
        var before = page.Focuses.Count;

        cut.Find("button.game-save").Click();

        // Nothing is written: a partial write of this file is the collection.
        Assert.Empty(page.Written);

        // The error is under the box it belongs to and in that box's own description. NO SUMMARY, and no
        // sentence in the outcome container: the arrival IS the report.
        cut.WaitForAssertion(() => Assert.NotEmpty(cut.FindAll("p#game-name-error")));
        Assert.Equal("", cut.Find("p.game-outcome").TextContent);
        Assert.Equal("true", cut.Find("input#game-name").GetAttribute("aria-invalid"));

        var moved = Assert.Single(page.Focuses.Skip(before));
        Assert.Equal(name, ((ElementReference)moved.Arguments[0]!).Id);
        Assert.False(string.IsNullOrEmpty(name), "The name box captured no reference, so this compares two "
            + "empty strings and would pass with no move at all.");
    }

    [Fact]
    public async Task ARefusedSaveTakesDownWhatAnEarlierSaveSaidRatherThanLeavingItStandingOverTheErrors()
    {
        await using var page = new Page();

        var cut = page.Open();
        TypeAGame(cut);
        page.Writes.SetResult(true);
        cut.Find("button.game-save").Click();
        cut.WaitForAssertion(() => Assert.NotEqual("", cut.Find("p.game-outcome").TextContent));

        cut.Find("input#game-handle").Input("second-game");   // still no name, because the form was emptied
        cut.Find("button.game-save").Click();

        cut.WaitForAssertion(() => Assert.Equal("", cut.Find("p.game-outcome").TextContent));
    }

    [Fact]
    public async Task ASaveWithNoFolderGrantedWritesNothingAndSaysWhichControlToPressFirst()
    {
        await using var page = new Page(folder: null);

        var cut = page.Open();
        TypeAGame(cut);

        cut.Find("button.game-save").Click();

        cut.WaitForAssertion(() =>
            Assert.Equal(GameEditor.NoFolderToSaveToSentence, cut.Find("p.game-outcome").TextContent));
        Assert.Empty(page.Written);
    }

    [Fact]
    public async Task AWriteThatFailedIsReportedInTheScriptsOwnWordsAndSaysNothingWasChanged()
    {
        await using var page = new Page();

        var cut = page.Open();
        TypeAGame(cut);
        page.Writes.SetResult(false);

        cut.Find("button.game-save").Click();

        cut.WaitForAssertion(() => Assert.NotEqual("", cut.Find("p.game-outcome").TextContent));

        var said = cut.Find("p.game-outcome").TextContent;

        // LocalDirectory's own sentence, which names the three causes a failed write has and what to do
        // about each. A sentence of mine would have to guess which it was. It is worded for the games
        // catalogue and deliberately says nothing about TMDB or a build: for games there is neither.
        Assert.Contains(GameEditor.GamesPath, said, StringComparison.Ordinal);
        Assert.Contains("was not written and is unchanged", said, StringComparison.Ordinal);
        Assert.DoesNotContain("TMDB", said, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("build", said, StringComparison.OrdinalIgnoreCase);

        // And the page still holds what was typed, so a retry is a retry and not a re-type.
        Assert.Equal("Cascadia", cut.Find("input#game-name").GetAttribute("value"));
    }

    [Fact]
    public async Task EveryOutcomeIsReportedByMovingFocusToTheOneStableContainer()
    {
        await using var page = new Page();

        var cut = page.Open();
        TypeAGame(cut);
        page.Writes.SetResult(true);
        var before = page.Focuses.Count;

        cut.Find("button.game-save").Click();

        cut.WaitForAssertion(() => Assert.NotEmpty(page.Focuses.Skip(before)));

        // bUnit's loose runtime answers the focus call, so the move HAPPENED and the assertive arm must not
        // have been raised: raising both speaks one sentence twice, once as the contents of what focus
        // landed on and again when the region interrupts with the same words.
        Assert.Empty(page.Region.Alerted);
        Assert.Empty(page.Region.Said);
    }

    [Fact]
    public async Task ChoosingAFolderLandsBackOnTheButtonThatOpenedThePromptAndAnnouncesNothing()
    {
        await using var page = new Page(folder: null);

        var cut = page.Open();
        page.Module.Setup<string?>("grant").SetResult("MovieLibrary");
        var before = page.Focuses.Count;

        cut.Find("button.game-folder").Click();

        cut.WaitForAssertion(() =>
            Assert.Equal("Saving to: MovieLibrary", cut.Find("p.game-grant").TextContent));

        // A54: the button's own description IS the granted state, so the arrival states it and states it
        // once. Nothing is announced.
        var moved = Assert.Single(page.Focuses.Skip(before));
        Assert.Equal("", cut.Find("p.game-outcome").TextContent);
        Assert.Empty(page.Region.Alerted);
    }

    [Fact]
    public async Task AFolderPromptThatWasRefusedSaysSoAndLeavesTheSaveUnavailable()
    {
        await using var page = new Page(folder: null);

        var cut = page.Open();
        page.Module.Setup<string?>("grant").SetResult((string?)null);

        cut.Find("button.game-folder").Click();

        cut.WaitForAssertion(() =>
            Assert.Equal(GameEditor.NoFolderChosenSentence, cut.Find("p.game-outcome").TextContent));
        Assert.Equal("true", cut.Find("button.game-save").GetAttribute("aria-disabled"));
    }

    // ---- The words ----

    [Fact]
    public async Task EverySentenceThisPageShowsSaysWhatToDoAndNoneOfThemUsesTheWordInvalid()
    {
        await using var page = new Page();
        _ = page.Open();

        var sentences = new[]
        {
            GameEditor.NotLocalSentence,
            GameEditor.GamesFailedSentence,
            GameEditor.ReadySentence(308),
            GameEditor.Added("Azul", "MovieLibrary", 309),
            GameEditor.NoFolderToSaveToSentence,
            GameEditor.NoFolderChosenSentence,
            GameEditor.RenewalRefusedSentence,
            GameForm.NoApiSentence,
            GameForm.NoFolderSentence,
            GameForm.RenewableFolderSentence("MovieLibrary"),
        };

        foreach (var sentence in sentences)
        {
            Assert.DoesNotContain("invalid", sentence, StringComparison.OrdinalIgnoreCase);

            // No em dash anywhere in text the app renders: it is read aloud as "em dash" by some screen
            // readers and swallowed by others.
            Assert.DoesNotContain('\u2014', sentence);
        }

        // The ONE path any of them names is the file the site fetches, which is a path the owner can open.
        foreach (var sentence in sentences.Where(s => s.Contains(".json", StringComparison.Ordinal)))
            Assert.Contains(GameEditor.GamesPath, sentence, StringComparison.Ordinal);
    }
}
