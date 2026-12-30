using AngleSharp.Dom;
using Bunit;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.JSInterop;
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

    /// <summary>
    /// One record with every member populated, including the three shapes a load-and-save round trip can
    /// lose: a rating whose decimal expansion repeats, a description carrying CRLF line endings, and lists
    /// whose order is not alphabetical. All three are measured shapes of the real collection.
    /// </summary>
    private static readonly GameRecord Sintra = new(
        "Azul: Stained Glass of Sintra", "azul-stained-glass-of-sintra",
        "https://e.test/azul-sintra.jpg", 2018, 2, 4, [2, 3, 4], 30, 45, 8,
        "A line.\r\nAnother line.", 1.6666666666666665, 2.5, 4.25,
        ["Pattern Building", "Tile Placement"], ["Abstract Strategy", "Puzzle"],
        "https://e.test/rules.pdf", "https://e.test/official", "azul");

    /// <summary>
    /// Five games in an order that is NOT alphabetical, with the detailed record in the MIDDLE and a base
    /// game pointed at by it: a replace that moved a record or appended one shows up in both.
    /// </summary>
    private static readonly GameRecord[] Five =
    [
        Game("Wingspan", "wingspan"),
        Sintra,
        Game("Azul", "azul"),
        Game("Zombie Dice", "zombie-dice"),
        Game("7 Wonders", "7-wonders"),
    ];

    /// <summary>Chooses a game in the chooser and presses the control that loads it into the form.</summary>
    private static void OpenForCorrection(IRenderedComponent<GameEditor> cut, string handle)
    {
        cut.Find($"select#{GameEditor.ChoiceId}").Change(handle);
        cut.Find("button.game-open").Click();
    }

    /// <summary>Fills the form in with a game the collection does not hold.</summary>
    private static void TypeAGame(IRenderedComponent<GameEditor> cut, string handle = "cascadia")
    {
        cut.Find("input#game-name").Input("Cascadia");
        cut.Find("input#game-handle").Input(handle);
        cut.Find("input#game-min-players").Input("1");
        cut.Find("input#game-max-players").Input("4");
    }

    /// <summary>
    /// A page left while the move to its save report is still out raises nothing when that move then fails: the
    /// region is one service for the whole app, so the alert would interrupt whichever page is showing by then.
    /// </summary>
    /// <remarks>
    /// The case where he stays is the control. It releases the same held move the same way, so it shows that the
    /// page has run on to its alert by the time the region is read; without it a quiet region could mean only
    /// that the page had not resumed yet.
    /// </remarks>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AFailedFocusMoveIsRaisedOnlyOnAPageHeHasNotLeft(bool leaves)
    {
        await using var page = new Page();
        page.Writes.SetResult(false);
        var focus = new EditorSaveTests.HeldFocus(page.Context.JSInterop.JSRuntime);
        page.Context.Services.AddSingleton<IJSRuntime>(focus);
        var cut = page.Open();

        // Armed once the form is up, so the report's move is the only one held.
        var move = focus.Held = new();

        TypeAGame(cut);
        cut.Find("button.game-save").Click();
        Assert.Equal(1, focus.Waiting);
        Assert.Empty(page.Region.Alerted);

        if (leaves) await page.Context.DisposeComponentsAsync();

        // Failed on the renderer's own context, so the page has run to its end before this returns.
        await page.Context.Renderer.Dispatcher.InvokeAsync(
            () => move.SetException(new JSException("the element has gone")));

        Assert.Equal(leaves ? 0 : 1, page.Region.Alerted.Count);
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

    // ---- The edit path ----

    [Fact]
    public async Task TheChooserOffersEveryGameByNameWithTheAddOptionFirstAndIsReachedByItsOwnLabel()
    {
        await using var page = new Page(Five);

        var cut = page.Open();
        var options = cut.FindAll($"select#{GameEditor.ChoiceId} option").ToList();

        // One per game plus the first option, which is a SENTENCE and never a blank: arriving at the page is
        // arriving at "add", so that is the ordinary answer and has to read as one.
        Assert.Equal(Five.Length + 1, options.Count);
        Assert.Equal(GameEditor.AddInstead, options[0].TextContent);
        Assert.Equal("", options[0].GetAttribute("value"));

        // By name, case ignored, which is the order the base-game list on the same page is in: one game is
        // never in two places in two orders.
        Assert.Equal(
            ["7 Wonders (7-wonders)", "Azul (azul)", "Azul: Stained Glass of Sintra (azul-stained-glass-of-sintra)",
             "Wingspan (wingspan)", "Zombie Dice (zombie-dice)"],
            options.Skip(1).Select(o => o.TextContent));

        // Keyboard alone, and it announces its own state: a native select is one tab stop, speaks its
        // selected option with no author markup, and the sentence that says what the button does is in the
        // description of both controls.
        var select = cut.Find($"select#{GameEditor.ChoiceId}");
        Assert.Equal(GameEditor.ChoiceLabel,
            cut.Find($"label[for=\"{GameEditor.ChoiceId}\"]").TextContent.Trim());
        Assert.Null(select.GetAttribute("tabindex"));
        Assert.Equal(
            select.GetAttribute("aria-describedby"),
            cut.Find("button.game-open").GetAttribute("aria-describedby"));

        // THE LITERAL, and not only the constant. The accessibility gate's editor scan cannot reference this
        // Debug-only assembly and types its selectors instead, so a renamed id would stop matching there and
        // show up as a 45-second timeout rather than as a failure that names the rename.
        Assert.Equal("game-choice", GameEditor.ChoiceId);
        Assert.Single(cut.FindAll("button.game-open"));

        var root = MarkupRules.Parse(cut.Markup);
        Assert.Empty(MarkupRules.EveryIdReferenceResolves(root));
        Assert.Empty(MarkupRules.EveryInteractiveElementHasAnAccessibleName(root));
        Assert.Empty(MarkupRules.NoElementHasAPositiveTabIndex(root));
        Assert.Empty(MarkupRules.NoFocusableWidgetIsNestedInsideAnother(root));
    }

    [Fact]
    public async Task ChoosingAGameLoadsNothingUntilThePressAndThenFillsTheFormAndSaysWhatIsOpen()
    {
        await using var page = new Page(Five);

        var cut = page.Open();
        var state = cut.Find(".catalog-state").GetAttribute("blazor:elementreference");

        // A closed select raises change on every arrow key, so the change alone must not load: 308 arrow
        // presses would otherwise walk the form through 308 records and discard anything typed on the way.
        cut.Find($"select#{GameEditor.ChoiceId}").Change(Sintra.Handle);
        Assert.Equal("", cut.Find("input#game-name").GetAttribute("value"));
        Assert.Equal(GameEditor.ReadySentence(5), cut.Find(".catalog-state p").TextContent.Trim());
        Assert.Equal(GameEditor.OpenName(Sintra.Name), cut.Find("button.game-open").TextContent.Trim());

        var before = page.Focuses.Count;
        cut.Find("button.game-open").Click();

        // The record's own values, in the same eighteen boxes.
        Assert.Equal(Sintra.Name, cut.Find("input#game-name").GetAttribute("value"));
        Assert.Equal(Sintra.Handle, cut.Find("input#game-handle").GetAttribute("value"));
        Assert.Equal("2018", cut.Find("input#game-year").GetAttribute("value"));
        Assert.Equal("1.6666666666666665", cut.Find("input#game-rating").GetAttribute("value"));
        Assert.Equal("Pattern Building\nTile Placement", cut.Find("textarea#game-mechanics").GetAttribute("value"));

        // Read off the option that carries `selected`, because a select has no value ATTRIBUTE: the value is
        // a DOM property, and an assertion on the attribute compares null with null and passes over anything.
        Assert.Equal("azul", cut.Find("select#game-expands option[selected]").GetAttribute("value"));

        // The page's own state sentence IS the report, and the arrival on the container holding it is how it
        // is delivered. Nothing is announced on top of it.
        cut.WaitForAssertion(() => Assert.Equal(
            GameEditor.CorrectingSentence(Sintra.Name, Sintra.Handle, 5),
            cut.Find(".catalog-state p").TextContent.Trim()));

        var moved = Assert.Single(page.Focuses.Skip(before));
        Assert.Equal(state, ((ElementReference)moved.Arguments[0]!).Id);
        Assert.False(string.IsNullOrEmpty(state), "The state container captured no reference, so this "
            + "compares two empty strings and would pass with no move at all.");
        Assert.Empty(page.Region.Alerted);

        // And the save control says which of two actions a press performs.
        Assert.Equal(GameForm.SaveCorrectionName(Sintra.Name), cut.Find("button.game-save").TextContent.Trim());
    }

    [Fact]
    public async Task ARoundTripThatChangesNothingWritesTheFileBackByteForByte()
    {
        // THE RULE THIS WHOLE PATH STANDS ON. The owner's most likely use is setting the base game on a
        // record that has everything else right, so opening a game and changing one field must not disturb
        // the other eighteen. This is that claim with the "one field" left out: open, save, and the bytes
        // that reach the file are the bytes that were in it.
        await using var page = new Page(Five);

        var cut = page.Open();
        page.Writes.SetResult(true);

        OpenForCorrection(cut, Sintra.Handle);
        cut.Find("button.game-save").Click();

        cut.WaitForAssertion(() => Assert.Single(page.Written));

        Assert.Equal(GamesFile.Serialize(Five), page.Written[0]);
        Assert.Equal(GameEditor.GamesPath, page.Paths[0]);
    }

    [Fact]
    public async Task CorrectingOneFieldReplacesThatRecordInPlaceAndLeavesEveryOtherOneAlone()
    {
        await using var page = new Page(Five);

        var cut = page.Open();
        page.Writes.SetResult(true);

        // The owner's most likely use: a record that has everything else right gets its base game set.
        OpenForCorrection(cut, "wingspan");
        cut.Find("select#game-expands").Change("azul");
        cut.Find("button.game-save").Click();

        cut.WaitForAssertion(() => Assert.Single(page.Written));

        var expected = Five.ToArray();
        expected[0] = Five[0] with { ExpandsHandle = "azul" };

        Assert.Equal(GamesFile.Serialize(expected), page.Written[0]);

        // And the same claim read back off the bytes, so a failure says WHICH half went wrong: appended
        // rather than replaced shows as six records, and moved shows in the order.
        var written = System.Text.Json.JsonSerializer.Deserialize<GameRecord[]>(page.Written[0])!;
        Assert.Equal(5, written.Length);
        Assert.Equal(
            ["wingspan", "azul-stained-glass-of-sintra", "azul", "zombie-dice", "7-wonders"],
            written.Select(g => g.Handle));
        Assert.Equal("azul", written[0].ExpandsHandle);
        Assert.Single(written, g => g.Handle == "wingspan");
    }

    [Fact]
    public async Task ASaveThatCorrectedARecordNamesThePositionTheCountAndTheWayBack()
    {
        await using var page = new Page(Five);

        var cut = page.Open();
        page.Writes.SetResult(true);

        OpenForCorrection(cut, Sintra.Handle);
        cut.Find("button.game-save").Click();

        cut.WaitForAssertion(() => Assert.NotEqual("", cut.Find("p.game-outcome").TextContent));

        var said = cut.Find("p.game-outcome").TextContent;
        Assert.Equal(GameEditor.Corrected(Sintra.Name, "MovieLibrary", 5), said);
        Assert.Contains(GameEditor.GamesPath, said, StringComparison.Ordinal);
        Assert.Contains(".bak", said, StringComparison.Ordinal);

        // The count did not move and the form is NOT emptied: the next thing after correcting a game is
        // usually checking the correction, which is the opposite of what adding one wants.
        Assert.Equal(
            GameEditor.CorrectingSentence(Sintra.Name, Sintra.Handle, 5),
            cut.Find(".catalog-state p").TextContent.Trim());
        Assert.Equal(Sintra.Name, cut.Find("input#game-name").GetAttribute("value"));

        // A second press writes the same record over itself, byte for byte, rather than adding one.
        cut.Find("button.game-save").Click();
        cut.WaitForAssertion(() => Assert.Equal(2, page.Written.Count));
        Assert.Equal(page.Written[0], page.Written[1]);
    }

    [Fact]
    public async Task AHandleThatChangedIsReportedWithBothPictureFilesAndEveryLinkLeftDangling()
    {
        await using var page = new Page(Five);

        var cut = page.Open();
        page.Writes.SetResult(true);

        // "azul" is the base game of the Sintra record, so renaming it leaves one link pointing at nothing.
        OpenForCorrection(cut, "azul");
        cut.Find("input#game-handle").Input("azul-1");
        cut.Find("button.game-save").Click();

        cut.WaitForAssertion(() => Assert.Single(page.Written));

        var expected = Five.ToArray();
        expected[2] = Five[2] with { Handle = "azul-1" };
        Assert.Equal(GamesFile.Serialize(expected), page.Written[0]);

        // A save rewrites one record. It renames no file and re-points no link, so the outcome has to name
        // both pictures by a path the owner can open and count what is now dangling.
        var said = cut.Find("p.game-outcome").TextContent;
        Assert.Contains(GameDraft.TileImage("azul"), said, StringComparison.Ordinal);
        Assert.Contains(GameDraft.FullImage("azul"), said, StringComparison.Ordinal);
        Assert.Contains("azul-1.webp", said, StringComparison.Ordinal);
        Assert.Contains("One other game still names \"azul\"", said, StringComparison.Ordinal);

        // And the form re-opens on the NEW handle, so a second correction replaces the same record again
        // rather than being refused for a record that no longer exists.
        Assert.Equal("azul-1", cut.Find("input#game-handle").GetAttribute("value"));
        cut.Find("button.game-save").Click();
        cut.WaitForAssertion(() => Assert.Equal(2, page.Written.Count));
        Assert.Equal(page.Written[0], page.Written[1]);
    }

    [Fact]
    public async Task AHandleTakenByAnotherGameIsStillRefusedWhileAGamesOwnHandleIsNot()
    {
        await using var page = new Page(Five);

        var cut = page.Open();
        page.Writes.SetResult(true);

        OpenForCorrection(cut, "wingspan");

        // Its own handle is not taken by another game, so a correction that leaves it alone goes through.
        Assert.Empty(cut.FindAll("p#game-handle-error"));

        cut.Find("input#game-handle").Input("azul");
        cut.Find("button.game-save").Click();

        cut.WaitForAssertion(() =>
            Assert.Contains("already belongs to another game", cut.Find("p#game-handle-error").TextContent,
                StringComparison.Ordinal));
        Assert.Empty(page.Written);
    }

    [Fact]
    public async Task EmptyingTheFormGoesBackToAddingAndAppendsAgain()
    {
        await using var page = new Page(Five);

        var cut = page.Open();
        page.Writes.SetResult(true);

        OpenForCorrection(cut, Sintra.Handle);
        Assert.Equal(Sintra.Name, cut.Find("input#game-name").GetAttribute("value"));

        OpenForCorrection(cut, "");

        Assert.Equal("", cut.Find("input#game-name").GetAttribute("value"));
        Assert.Equal(GameEditor.EmptyFormName, cut.Find("button.game-open").TextContent.Trim());
        Assert.Equal(GameForm.SaveName, cut.Find("button.game-save").TextContent.Trim());
        cut.WaitForAssertion(() =>
            Assert.Equal(GameEditor.ReadySentence(5), cut.Find(".catalog-state p").TextContent.Trim()));

        TypeAGame(cut);
        cut.Find("button.game-save").Click();

        cut.WaitForAssertion(() => Assert.Single(page.Written));

        var written = System.Text.Json.JsonSerializer.Deserialize<GameRecord[]>(page.Written[0])!;
        Assert.Equal(6, written.Length);
        Assert.Equal("cascadia", written[^1].Handle);
    }

    [Fact]
    public async Task TheBaseGameListDropsTheRecordInTheFormUnderBothOfItsHandles()
    {
        await using var page = new Page(Five);

        var cut = page.Open();
        OpenForCorrection(cut, "azul");

        // A game cannot expand itself, so its own handle is not offered.
        Assert.DoesNotContain("azul",
            cut.FindAll("select#game-expands option").Select(o => o.GetAttribute("value")));

        cut.Find("input#game-handle").Input("azul-1");

        // And neither handle is offered once they differ: the old one is about to stop existing, so a link
        // written to it would resolve to nothing the instant it was saved.
        var offered = cut.FindAll("select#game-expands option").Select(o => o.GetAttribute("value")).ToList();
        Assert.DoesNotContain("azul", offered);
        Assert.DoesNotContain("azul-1", offered);
        Assert.Contains("wingspan", offered);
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
            GameEditor.CorrectingSentence("Azul", "azul", 308),
            GameEditor.Corrected("Azul", "MovieLibrary", 308),
            GameEditor.Renamed("azul", "azul-1", 0),
            GameEditor.Renamed("azul", "azul-1", 1),
            GameEditor.Renamed("azul", "azul-1", 7),
            GameEditor.Gone("Azul", "azul"),
            GameEditor.ChoiceHint,
            GameEditor.AddInstead,
            GameEditor.OpenName("Azul"),
            GameEditor.EmptyFormName,
            GameForm.NoApiSentence,
            GameForm.NoFolderSentence,
            GameForm.RenewableFolderSentence("MovieLibrary"),
            GameForm.SaveCorrectionName("Azul"),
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
