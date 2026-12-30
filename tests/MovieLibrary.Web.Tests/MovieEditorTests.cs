using Bunit;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.WebAssembly.Hosting;
using Microsoft.Extensions.DependencyInjection;
using MovieLibrary.Core.Models;
using MovieLibrary.Core.Store;
using MovieLibrary.Web.Editor;
using MovieLibrary.Web.Editor.Components;
using MovieLibrary.Web.Editor.Pages;
using MovieLibrary.Web.Editor.Services;
using MovieLibrary.Web.Editor.Store;

namespace MovieLibrary.Web.Tests;

/// <summary>
/// The page's states: what it says when the catalog fails, when no store was read, when the reader refuses
/// the file and when a correction belongs to nothing -- all in one container that is never swapped.
/// </summary>
public sealed class MovieEditorTests
{
    /// <summary>A source whose first answer can be held, so the page can be read in the middle of a load.</summary>
    private sealed class HeldSource : ICatalogSource
    {
        public Task<(CatalogState State, IReadOnlyList<MovieLibrary.Core.Models.ShowSummary> Shows)> ShowsAsync() =>
            throw new NotSupportedException("This test source serves films only.");

        public Task<(CatalogState State, MovieLibrary.Core.Models.ShowRecord? Show)> ShowAsync(string slug) =>
            throw new NotSupportedException("This test source serves films only.");

        public Task<(CatalogState State, IReadOnlyList<GameRecord> Games)> GamesAsync() =>
            throw new NotSupportedException("This test source serves films only.");

        public CatalogState State { get; set; } = CatalogState.Ready;
        public IReadOnlyList<MovieRecord> Movies { get; set; } = [];
        public TaskCompletionSource? Hold { get; set; }

        public async Task<(CatalogState State, IReadOnlyList<MovieRecord> Movies)> MoviesAsync()
        {
            if (Hold is { } h) await h.Task;
            return (State, Movies);
        }

        public Task<(CatalogState State, CatalogMeta? Meta)> MetaAsync() => Task.FromResult((State, (CatalogMeta?)null));
    }

    private static (BunitContext Context, HeldSource Source) Page(string? storeText, string? folder = "MovieLibrary")
    {
        var context = new BunitContext();
        EditorPage.ScriptFolder(context, folder: folder, storeText: storeText);

        // The real clock, deliberately: these tests let the worklist's timers run.
        var source = new HeldSource();
        EditorPage.Register(
            context, EditorPage.Environment(), source, new EditorShellTests.SilentRegion(), TimeProvider.System);
        return (context, source);
    }

    private static string StoreOf(params FilmEntry[] films) =>
        RecordStoreReader.Write(RecordStore.Empty with { Films = films });

    private static readonly MovieRecord Uncertain = EditorCatalogTests.Film(807, "Se7en", 127, 0.5, "David Fincher");

    /// <summary>
    /// The container is one node through loading, failed and ready, and the proof is the focus call: the page
    /// moves focus to it when a problem is reported, and Blazor gives every NEW element a new reference id, so the
    /// same id on two calls either side of a retry means the node was patched and not replaced. (Comparing
    /// objects or attributes proves nothing here: bUnit re-parses the markup on every render.)
    /// </summary>
    [Fact]
    public async Task TheStateContainerIsTheSameNodeAcrossLoadingFailedAndReady()
    {
        var (context, source) = Page(storeText: null);
        await using var _ = context;
        source.Hold = new TaskCompletionSource();
        source.State = CatalogState.Failed;

        var cut = EditorPage.Render(context);
        Assert.Equal(MovieEditor.LoadingSentence, cut.Find(".catalog-state p").TextContent.Trim());

        source.Hold.SetResult();
        cut.WaitForState(() => cut.Find(".catalog-state p").TextContent.Contains("could not be loaded"));
        Assert.Equal(MovieEditor.CatalogFailedSentence, cut.Find(".catalog-state p").TextContent.Trim());

        source.State = CatalogState.Ready;
        source.Movies = [Uncertain];
        cut.Find("button.try-again").Click();
        cut.WaitForState(() => cut.FindAll("ul.worklist").Count == 1);
        Assert.Equal(MovieEditor.NoStoreReadWithFolder("MovieLibrary"),
                     cut.Find(".catalog-state p").TextContent.Trim());

        var focuses = context.JSInterop.Invocations
            .Where(i => i.Identifier == "movieLibrary.focusIfUnmoved")
            .Select(i => ((ElementReference)i.Arguments[0]!).Id)
            .ToList();

        Assert.Equal(2, focuses.Count);
        Assert.Equal(focuses[0], focuses[1]);
        Assert.Equal("-1", cut.Find(".catalog-state").GetAttribute("tabindex"));

        // Argument 1 is the keeper list, and it has to BE EditorFocus.Keepers rather than merely look like
        // it. The cross-assembly pin compares EditorFocus.Keepers with PageFocus.Keepers by value, so a
        // literal spelled the same way would satisfy that pin and still drift from it the day a keeper is
        // added -- this page would then refuse a move that every other page allows, with nothing on screen
        // saying which was the odd one.
        // IDENTITY HERE, VALUE ON THE WEB SIDE, and the difference is deliberate rather than an oversight to
        // be tidied. The four web assertions (FilmDetailTests, MoviesFilterTests, TvFilterTests,
        // MoviesStateTests) all compare argument 1 with the literal pair, which is what PageFocus's own
        // remark means by "the assertions live with the callers": they pin the VALUE that reaches interop.
        // Between the two forms the editor is covered twice over -- identity to the call here, value through
        // the pin chain -- so neither side wants converting to the other.
        Assert.All(
            context.JSInterop.Invocations.Where(i => i.Identifier == "movieLibrary.focusIfUnmoved"),
            i => Assert.Same(EditorFocus.Keepers, i.Arguments[1]));
    }

    [Fact]
    public async Task AFailedFetchOffersTheRetryAndShowsNoWorklistThatCouldReadAsNothingToDo()
    {
        var (context, source) = Page(StoreOf());
        await using var _ = context;
        source.State = CatalogState.Failed;

        var cut = EditorPage.Render(context);
        cut.WaitForState(() => cut.FindAll("button.try-again").Count == 1);

        Assert.Empty(cut.FindAll("ul.worklist"));
        Assert.Empty(cut.FindAll("search"));
    }

    /// <summary>
    /// The arm that fixes the defect: no folder granted, so the page names the control that CAN grant one and
    /// says to come back. Every session starts here -- a stored handle is not a stored grant, so status()
    /// answers null until permission is re-granted -- and the sentence this replaced told the owner to "try
    /// again once the repository folder is available" beside a button that could never make it so.
    /// </summary>
    [Fact]
    public async Task WithNoFolderGrantedThePageNamesTheControlThatCanGrantOneInsteadOfTheRetry()
    {
        var (context, source) = Page(storeText: null, folder: null);
        await using var _ = context;
        source.Movies = [Uncertain];

        var cut = EditorPage.Render(context);
        cut.WaitForState(() => cut.FindAll("ul.worklist").Count == 1);

        var sentence = cut.Find(".catalog-state p").TextContent.Trim();

        Assert.Equal(MovieEditor.NoStoreReadNoFolderSentence, sentence, StringComparer.Ordinal);

        // IT NAMES THE FORM'S OWN BUTTON, verbatim, and the name is read off that button rather than retyped:
        // the string lives in two files and this is what notices them drifting apart.
        cut.Find("button.worklist-row").Click();
        var granter = cut.Find("fluent-button.record-folder");
        Assert.Contains(granter.TextContent.Trim(), sentence, StringComparison.Ordinal);

        // The retry still renders -- the API is there, so a grant can still happen -- but it is no longer the
        // whole instruction.
        Assert.Single(cut.FindAll("button.try-again"));
    }

    /// <summary>
    /// A retry that SUCCEEDS removes the button the owner was standing on, and must therefore move focus
    /// outright. Nothing scheduled the unmoved helper on this path, so without the move focus lands on the body
    /// and the next Tab restarts above the skip link.
    /// </summary>
    /// <remarks>
    /// This branch was unreachable until the store could read on a retry, which is why it shipped unproven:
    /// NeedsAttention is true for every Store other than Read, so every other retry takes the other path.
    /// </remarks>
    [Fact]
    public async Task ARetryThatSucceedsMovesFocusOutrightBecauseTheButtonItWasOnIsGone()
    {
        var entry = new FilmEntry
        {
            IdentityKey = RecordLink.IdentityKeyOf(Uncertain),
            Records = [new RecordOverride(TmdbId: 807, Runtime: Uncertain.Rt)],
        };

        var (context, source) = Page(
            storeText: RecordStoreReader.Write(RecordStore.Empty with { Films = [entry] }));
        await using var _ = context;
        context.JSInterop.SetupVoid("Blazor._internal.domWrapper.focus", _ => true).SetVoidResult();

        // Fail first, so there is a retry to press at all.
        source.State = CatalogState.Failed;
        var cut = EditorPage.Render(context);
        cut.WaitForState(() => cut.Find(".catalog-state p").TextContent.Contains("could not be loaded"));

        source.State = CatalogState.Ready;
        source.Movies = [Uncertain];
        cut.Find("button.try-again").Click();
        cut.WaitForState(() => cut.FindAll("ul.worklist").Count == 1);

        // Landed healthy: the store read, so the retry is gone and nothing needs attention.
        Assert.Equal($"The library holds 1 records.", cut.Find(".catalog-state p").TextContent.Trim());
        Assert.Empty(cut.FindAll("button.try-again"));

        // THE LAST focus call, and not merely some call: focusIfUnmoved legitimately ran on the FIRST render,
        // where the catalog had failed and the retry button was still there to stand on. What this asserts is
        // that the RETRY's move was the outright one -- the control that had focus no longer exists, so there is
        // nothing to ask the unmoved helper about.
        var focusCalls = context.JSInterop.Invocations
            .Select(i => i.Identifier)
            .Where(id => id is "Blazor._internal.domWrapper.focus" or "movieLibrary.focusIfUnmoved")
            .ToList();

        Assert.Equal("Blazor._internal.domWrapper.focus", focusCalls[^1], StringComparer.Ordinal);
        Assert.Equal("movieLibrary.focusIfUnmoved", focusCalls[0], StringComparer.Ordinal);
    }

    [Fact]
    public async Task WhenNoStoreWasReadItSaysSoOffersTheRetryAndMakesNoStrongerClaim()
    {
        var (context, source) = Page(storeText: null);
        await using var _ = context;
        source.Movies = [Uncertain];

        var cut = EditorPage.Render(context);
        cut.WaitForState(() => cut.FindAll("ul.worklist").Count == 1);

        var sentence = cut.Find(".catalog-state p").TextContent;

        // THE FOLDER-GRANTED ARM: this harness answers "MovieLibrary" to status, so the retry can actually
        // succeed and the retry is the whole instruction. The no-folder arm names the form's own grant button
        // instead, because there the retry is a loop.
        Assert.Equal(MovieEditor.NoStoreReadWithFolder("MovieLibrary"), sentence.Trim());
        Assert.Single(cut.FindAll("button.try-again"));

        // The script answers null for "absent" and for "unreadable" alike, so the page may say what was not
        // read and must not say there is no store.
        foreach (var claim in new[] { "no store yet", "does not exist", "not there", "missing", "no record store exists" })
            Assert.DoesNotContain(claim, sentence, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task AStoreTheReaderRefusesIsReportedWithItsOwnMessageAndNothingIsListed()
    {
        var (context, source) = Page("{ not json");
        await using var _ = context;
        source.Movies = [Uncertain];
        var expected = Assert.Throws<RecordStoreException>(() => RecordStoreReader.Read("{ not json", RecordStoreReader.DefaultFileName));

        var cut = EditorPage.Render(context);
        cut.WaitForState(() => cut.Find(".catalog-state p").TextContent.Contains(expected.Message));

        Assert.Empty(cut.FindAll("ul.worklist"));
        Assert.Single(cut.FindAll("button.try-again"));
    }

    /// <summary>
    /// The count is of hidden records that have NO ROW (hidden and unbound), not of every hidden record in the
    /// file, so the sentence may not say they are "in" the file: with two such records and one hidden record that
    /// still has a row it said 2 where the file holds 3.
    /// </summary>
    [Fact]
    public void TheHiddenCountSentenceClaimsOnlyWhatItCounts()
    {
        Assert.Equal("1 movie record is hidden and no longer published.", MovieEditor.HiddenCountSentence(1));
        Assert.Equal("2 movie records are hidden and no longer published.", MovieEditor.HiddenCountSentence(2));
        Assert.DoesNotContain(RecordStoreReader.DefaultFileName, MovieEditor.HiddenCountSentence(2), StringComparison.Ordinal);
    }

    [Fact]
    public async Task ACorrectionThatBelongsToNothingIsNamedByCountAndKeyAndNotLostInSilence()
    {
        var stray = new FilmEntry { IdentityKey = new string('c', 40), Records = [new RecordOverride(TmdbId: 999, Runtime: 100)] };
        var (context, source) = Page(StoreOf(stray));
        await using var _ = context;
        source.Movies = [Uncertain];

        var cut = EditorPage.Render(context);
        cut.WaitForState(() => cut.FindAll("ul.worklist").Count == 1);

        var sentence = cut.Find(".catalog-state p").TextContent;
        Assert.Contains("1 correction", sentence, StringComparison.Ordinal);

        // Spoken as the hidden section speaks its keys: eight characters, not forty.
        Assert.Contains("key starting cccccccc", sentence, StringComparison.Ordinal);
        Assert.DoesNotContain(stray.IdentityKey, sentence, StringComparison.Ordinal);
    }

    [Fact]
    public async Task UnplaceableCorrectionsWhoseKeysShareEightCharactersAreNamedByTheSameLongerPrefix()
    {
        var first = new FilmEntry { IdentityKey = "0f2a9c8b" + new string('1', 32), Records = [new RecordOverride(TmdbId: 999, Runtime: 100)] };
        var second = new FilmEntry { IdentityKey = "0f2a9c8b" + "1" + new string('2', 31), Records = [new RecordOverride(TmdbId: 998, Runtime: 100)] };
        var (context, source) = Page(StoreOf(first, second));
        await using var _ = context;
        source.Movies = [Uncertain];

        var cut = EditorPage.Render(context);
        cut.WaitForState(() => cut.FindAll("ul.worklist").Count == 1);

        var sentence = cut.Find(".catalog-state p").TextContent;
        Assert.Contains("key starting 0f2a9c8b11, key starting 0f2a9c8b12", sentence, StringComparison.Ordinal);
    }

    /// <summary>
    /// The prefix is unique among EVERY entry of the store, as its documentation says, and the series are
    /// entries: a series key that agrees with a film key on eight characters lengthens the film's prefix.
    /// </summary>
    [Fact]
    public async Task ASeriesKeyThatSharesEightCharactersWithAFilmKeyLengthensThePrefix()
    {
        var filmKey = "0f2a9c8b" + new string('1', 32);
        var seriesKey = "0f2a9c8b" + new string('2', 32);
        var text = RecordStoreReader.Write(RecordStore.Empty with
        {
            Films = [HiddenEntry(filmKey, "One")],
            Series = [new SeriesEntry { IdentityKey = seriesKey, Record = new RecordOverride(TmdbId: 1396) }],
        });
        var (context, source) = Page(text);
        await using var _ = context;
        source.Movies = [Uncertain];

        var cut = EditorPage.Render(context);
        cut.WaitForState(() => cut.FindAll("div.hidden-records li").Count == 1);

        // They agree on eight characters and differ on the ninth.
        Assert.Equal(["One, key starting 0f2a9c8b1"], cut.FindAll("div.hidden-records li").Select(li => li.TextContent).ToList());
    }

    [Fact]
    public async Task TheStateContainerHoldsProseAndAButtonAndNothingThatSpeaksOnItsOwn()
    {
        var (context, source) = Page(storeText: null);
        await using var _ = context;
        source.Movies = [Uncertain];

        var cut = EditorPage.Render(context);
        cut.WaitForState(() => cut.FindAll("ul.worklist").Count == 1);

        var container = cut.Find(".catalog-state");
        Assert.Equal(["p", "button"], container.Children.Select(c => c.LocalName).ToArray());
        Assert.Empty(container.QuerySelectorAll("[role], [aria-live]"));
        Assert.False(container.HasAttribute("role"));
        Assert.False(container.HasAttribute("aria-live"));
    }

    /// <summary>
    /// The one question this screen cannot answer with a control is answered on it, in a disclosure that
    /// starts closed and is there in the states with no rows too.
    /// </summary>
    /// <remarks>
    /// <b>He went looking for a control to turn a film into a series and there was none to find</b>, which
    /// is not a thing the editor can offer: the distinction is which tab of the sheet the row is on, and this
    /// page reads the published films. An answer he cannot find is the same as no answer, so the summary is
    /// the QUESTION rather than the subject, and the two paragraphs say where the distinction lives and what
    /// moving a row costs.
    /// <para>
    /// Closed, with no ARIA of its own: nothing on the page changes when it opens, so a details element is
    /// the whole of it. Open by default would put two paragraphs over 285 rows on every visit.
    /// </para>
    /// </remarks>
    [Fact]
    public async Task TheQuestionWithNoControlIsAnsweredInAClosedDisclosureInEveryState()
    {
        var (context, source) = Page(storeText: null);
        await using var _ = context;
        source.Movies = [Uncertain];

        var cut = EditorPage.Render(context);
        cut.WaitForState(() => cut.FindAll("ul.worklist").Count == 1);

        var help = Assert.Single(cut.FindAll("details.editor-help"));
        Assert.False(help.HasAttribute("open"));
        Assert.Equal(MovieEditor.HelpSummary, help.QuerySelector("summary")!.TextContent.Trim());

        var said = help.QuerySelectorAll("p").Select(e => e.TextContent.Trim()).ToList();
        Assert.Equal([MovieEditor.FilmOrSeriesIsTheSheetsTab, MovieEditor.MovingARowBetweenTabs], said);

        // It names both tabs, because "the other tab" is not a thing he can click on in a spreadsheet.
        Assert.Contains("Movies", MovieEditor.FilmOrSeriesIsTheSheetsTab, StringComparison.Ordinal);
        Assert.Contains("Shows", MovieEditor.FilmOrSeriesIsTheSheetsTab, StringComparison.Ordinal);

        // AND THE CORRECTION TO IT IS PINNED, which nothing did: both literals above survived the edit that
        // added a sentence about episodes to this paragraph, so the claim could be reworded into anything
        // that still said "Movies" and "Shows".
        var tabs = MovieEditor.FilmOrSeriesIsTheSheetsTab;

        // THE CONSEQUENCE HANGS OFF THE CLAUSE THAT ENTAILS IT. The list reading movies.json is why a series
        // row on the Movies tab shows up in it as a movie; the TV editor reading the series files does not
        // entail that at all, so a clause about it between the two leaves the "so" hanging off the wrong
        // one. The TV editor is found by its own heading, which is what tells it apart from the sheet's tabs.
        var moviesJson = tabs.IndexOf("movies.json", StringComparison.Ordinal);
        var consequence = tabs.IndexOf("appears in that list as a movie", StringComparison.Ordinal);
        var tvEditor = tabs.IndexOf(TvEditor.Heading, StringComparison.Ordinal);

        Assert.True(moviesJson >= 0 && consequence >= 0 && tvEditor >= 0,
            "The movies-only paragraph must name movies.json, the consequence it entails and the TV editor. "
            + $"Found them at {moviesJson}, {consequence} and {tvEditor} in: {tabs}");
        Assert.True(moviesJson < consequence && consequence < tvEditor,
            "The consequence must follow the movies.json clause and the TV editor must come last, or the "
            + "\"so\" hangs off a clause that does not entail what follows it. Found them at "
            + $"{moviesJson}, {consequence} and {tvEditor} in: {tabs}");

        // AND NEITHER PARAGRAPH SAYS ANYTHING SPATIAL. The rule is DetailsNotWritten's: a reader arriving by
        // focus has no "above" and no "below". It holds for both paragraphs because both are read the same
        // way, and the second one said "lists it above" while only the first was held to this.
        foreach (var paragraph in new[] { tabs, MovieEditor.MovingARowBetweenTabs })
        foreach (var spatial in new[] { "below", "above", "here as a movie" })
            Assert.DoesNotContain(spatial, paragraph, StringComparison.OrdinalIgnoreCase);

        // And it says the correction does not travel with the row, which is the part found the hard way.
        Assert.Contains("stops matching", MovieEditor.MovingARowBetweenTabs, StringComparison.Ordinal);

        // AND THAT ONLY ONE DIRECTION LETS IT BE MADE AGAIN. No editor page has a form for a series' own
        // fields, so a promise covering both directions sends him to do something that cannot be done.
        Assert.Contains("Moved from Shows to Movies, the row comes back as a movie, whose own fields can be "
            + "corrected again", MovieEditor.MovingARowBetweenTabs, StringComparison.Ordinal);
        Assert.Contains("Moved from Movies to Shows, it comes back as a series, and the correction cannot be "
            + "made again", MovieEditor.MovingARowBetweenTabs, StringComparison.Ordinal);

        // THE STATE WITH NO ROWS AT ALL still has it: "where is the control" is a question that state does
        // not answer either, and the worklist it would otherwise hang under is not rendered.
        var (second, empty) = Page(storeText: null);
        await using var __ = second;
        empty.State = CatalogState.Failed;

        var failed = EditorPage.Render(second);
        failed.WaitForState(() => failed.Find(".catalog-state p").TextContent.Contains("could not be loaded"));
        Assert.Empty(failed.FindAll("ul.worklist"));
        Assert.Single(failed.FindAll("details.editor-help"));
    }

    // ---- The hidden-records section ----

    private static FilmEntry HiddenEntry(string key, string title = "") => new()
    {
        IdentityKey = key,
        Sheet = new SheetEcho(Title: title),
        Records = [new RecordOverride(TmdbId: 999, Runtime: 100, Hidden: true)],
    };

    /// <summary>
    /// Names the store file from the constant and not a literal, says the instruction ONCE for the section,
    /// and makes the section a div with its own h2 that is a sibling of the worklist's h2, never a region.
    /// </summary>
    [Fact]
    public async Task HiddenRecordsGetOneSectionWithItsOwnHeadingBesideTheWorklistsHeading()
    {
        var (context, source) = Page(StoreOf(HiddenEntry(new string('c', 40), "Hollow Moon"), HiddenEntry(new string('d', 40), "Other")));
        await using var _ = context;
        source.Movies = [Uncertain];

        var cut = EditorPage.Render(context);
        cut.WaitForState(() => cut.FindAll("ul.worklist").Count == 1);

        var section = cut.Find("div.hidden-records");
        Assert.Empty(cut.FindAll("section"));
        Assert.Equal(MovieEditor.HiddenHeading, section.QuerySelector("h2")!.TextContent);
        Assert.Equal(MovieEditor.HiddenCountSentence(2), section.QuerySelectorAll("p")[0].TextContent);
        Assert.Equal(2, section.QuerySelectorAll("p").Length);
        Assert.Contains(RecordStoreReader.DefaultFileName, section.QuerySelectorAll("p")[1].TextContent, StringComparison.Ordinal);
        Assert.Equal("list", section.QuerySelector("ul")!.GetAttribute("role"));
        Assert.Equal(2, section.QuerySelectorAll("li").Length);
        Assert.StartsWith("Hollow Moon", section.QuerySelectorAll("li")[0].TextContent, StringComparison.Ordinal);

        // TWO h2s, both children of the h1's parent, in the page's own order: the hidden section, then the
        // worklist. This is where that order is pinned.
        var headings = cut.FindAll("h2").Select(h => h.TextContent).ToList();
        Assert.Equal([MovieEditor.HiddenHeading, MovieEditor.WorklistHeading], headings);
        Assert.Single(cut.FindAll("h1"));
        var worklistHeading = cut.FindAll("h2").Single(h => h.TextContent == MovieEditor.WorklistHeading);
        Assert.Same(cut.Find("h1").ParentElement, section.ParentElement);
        Assert.Same(cut.Find("h1").ParentElement, worklistHeading.ParentElement);
    }

    [Fact]
    public async Task AHiddenRecordWithAnEmptySheetEchoIsListedByItsIdentityKeyAndNotAsAnEmptyItem()
    {
        var key = new string('c', 40);
        var (context, source) = Page(StoreOf(HiddenEntry(key)));
        await using var _ = context;
        source.Movies = [Uncertain];

        var cut = EditorPage.Render(context);
        cut.WaitForState(() => cut.FindAll("ul.worklist").Count == 1);

        Assert.Equal($"key starting {key[..8]}", Assert.Single(cut.FindAll("div.hidden-records li")).TextContent);
    }

    [Fact]
    public async Task WithNothingHiddenThereIsNoSectionAndNoHeadingForIt()
    {
        var (context, source) = Page(StoreOf());
        await using var _ = context;
        source.Movies = [Uncertain];

        var cut = EditorPage.Render(context);
        cut.WaitForState(() => cut.FindAll("ul.worklist").Count == 1);

        Assert.Empty(cut.FindAll(".hidden-records"));
        Assert.DoesNotContain(MovieEditor.HiddenHeading, cut.FindAll("h2").Select(h => h.TextContent));
    }

    /// <summary>
    /// THE FOCUS STEAL. A hidden record with no published row must not count toward NeedsAttention: if it did,
    /// the page would move focus to the state container on every load. Counted from the interop log: the focus
    /// helper is called only when a problem is being reported.
    /// </summary>
    [Fact]
    public async Task AHiddenUnpublishedRecordDoesNotMoveFocusOnLoad()
    {
        var (context, source) = Page(StoreOf(HiddenEntry(new string('c', 40), "Hollow Moon")));
        await using var _ = context;
        source.Movies = [Uncertain];

        var cut = EditorPage.Render(context);
        cut.WaitForState(() => cut.FindAll("ul.worklist").Count == 1);
        cut.WaitForState(() => cut.FindAll(".hidden-records").Count == 1);

        Assert.DoesNotContain(context.JSInterop.Invocations, i => i.Identifier == "movieLibrary.focusIfUnmoved");
    }

    /// <summary>
    /// A record hidden since the last build still has a row. It is in the worklist with its badge and must NOT
    /// also be in the section, whose own copy says there is no row to open and no control on this page.
    /// </summary>
    [Fact]
    public async Task AHiddenRecordThatStillHasARowIsInTheWorklistAndNotInTheHiddenSection()
    {
        var bound = new FilmEntry
        {
            IdentityKey = new string('e', 40),
            Records = [new RecordOverride(TmdbId: 807, Runtime: 127, PublishedKey: Uncertain.K, Hidden: true)],
        };
        var (context, source) = Page(StoreOf(bound));
        await using var _ = context;
        source.Movies = [Uncertain];

        var cut = EditorPage.Render(context);
        cut.WaitForState(() => cut.FindAll("ul.worklist").Count == 1);

        Assert.Empty(cut.FindAll(".hidden-records"));
        Assert.Contains(
            Worklist.HiddenBadge, cut.FindAll("ul.worklist .worklist-badge").Select(b => b.TextContent));
    }

    /// <summary>
    /// Two keys sharing their first eight characters: each is named by a prefix long enough to tell them
    /// apart, and the lengthening is the shortest that does.
    /// </summary>
    [Fact]
    public async Task HiddenRecordsWhoseKeysShareEightCharactersGetALongerUniquePrefix()
    {
        var first = "0f2a9c8b" + new string('1', 32);
        var second = "0f2a9c8b" + "1" + new string('2', 31);
        var (context, source) = Page(StoreOf(HiddenEntry(first, "One"), HiddenEntry(second, "Two")));
        await using var _ = context;
        source.Movies = [Uncertain];

        var cut = EditorPage.Render(context);
        cut.WaitForState(() => cut.FindAll("div.hidden-records li").Count == 2);

        // They agree on nine characters and differ on the tenth, so ten is the shortest unique length.
        Assert.Equal(
            ["One, key starting 0f2a9c8b11", "Two, key starting 0f2a9c8b12"],
            cut.FindAll("div.hidden-records li").Select(li => li.TextContent).ToList());
    }
}
