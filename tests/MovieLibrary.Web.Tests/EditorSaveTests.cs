using System.Net;
using System.Text.Json;
using AngleSharp.Dom;
using Bunit;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.AspNetCore.Components.WebAssembly.Hosting;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.JSInterop;
using MovieLibrary.Core.Caching;
using MovieLibrary.Core.Matching;
using MovieLibrary.Core.Models;
using MovieLibrary.Core.Store;
using MovieLibrary.Web.Editor;
using MovieLibrary.Web.Editor.Components;
using MovieLibrary.Web.Editor.Pages;
using MovieLibrary.Web.Editor.Store;
using MovieLibrary.Web.Editor.Tmdb;

namespace MovieLibrary.Web.Tests;

/// <summary>
/// The save, end to end: the page rendered over a stub catalog and a scripted module, so every write that
/// crosses the boundary is observable and every one that should not happen can be proved not to have.
/// </summary>
public sealed class EditorSaveTests
{
    private sealed class Source(IReadOnlyList<MovieRecord> movies, bool fixtures) : ICatalogSource
    {
        public Task<(CatalogState State, IReadOnlyList<MovieLibrary.Core.Models.ShowSummary> Shows)> ShowsAsync() =>
            throw new NotSupportedException("This test source serves films only.");

        public Task<(CatalogState State, MovieLibrary.Core.Models.ShowRecord? Show)> ShowAsync(string slug) =>
            throw new NotSupportedException("This test source serves films only.");

        public Task<(CatalogState State, IReadOnlyList<GameRecord> Games)> GamesAsync() =>
            throw new NotSupportedException("This test source serves films only.");

        /// <summary>Set to hold the films' answer open until the test completes it.</summary>
        public TaskCompletionSource<(CatalogState, IReadOnlyList<MovieRecord>)>? Held { get; set; }

        public Task<(CatalogState State, IReadOnlyList<MovieRecord> Movies)> MoviesAsync() =>
            Held?.Task ?? Task.FromResult((CatalogState.Ready, movies));

        public Task<(CatalogState State, CatalogMeta? Meta)> MetaAsync() =>
            Task.FromResult((CatalogState.Ready, (CatalogMeta?)(CatalogMeta.Empty with { Fixtures = fixtures })));
    }

    /// <summary>Holds a focus move open until the test completes it, and passes every other call on.</summary>
    internal sealed class HeldFocus(IJSRuntime inner) : IJSRuntime
    {
        public TaskCompletionSource? Held { get; set; }

        /// <summary>How many moves have been held.</summary>
        public int Waiting { get; private set; }

        public ValueTask<TValue> InvokeAsync<TValue>(string identifier, object?[]? args) =>
            Held is { } held && identifier == "Blazor._internal.domWrapper.focus"
                ? Wait<TValue>(held)
                : inner.InvokeAsync<TValue>(identifier, args);

        public ValueTask<TValue> InvokeAsync<TValue>(
            string identifier, CancellationToken cancellationToken, object?[]? args) =>
            InvokeAsync<TValue>(identifier, args);

        private async ValueTask<TValue> Wait<TValue>(TaskCompletionSource held)
        {
            Waiting++;
            await held.Task;
            return default!;
        }
    }

    private sealed class Region : IStatusRegion
    {
        public List<string> Said { get; } = [];

        public List<string> Alerted { get; } = [];

        public void Status(string text) => Said.Add(text);

        public void Alert(string text) => Alerted.Add(text);
    }

    internal static MovieRecord Fight => EditorCatalogTests.Film(550, "Fight Club", 139, 0.5, "David Fincher");

    private const string FightKey = "550-139";

    private static string StoreOf(params FilmEntry[] films) =>
        RecordStoreReader.Write(RecordStore.Empty with { Films = films });

    /// <summary>One page, its module and the region it may not write to, with everything scripted up front.</summary>
    private sealed class Page : IAsyncDisposable
    {
        public BunitContext Context { get; } = new();

        public Region Region { get; } = new();

        public ManualTimeProvider Clock { get; } = new();

        public BunitJSModuleInterop Module { get; }

        public JSRuntimeInvocationHandler<bool> Writes { get; }

        public Page(
            string? store = null, bool supported = true, string? folder = "MovieLibrary",
            IReadOnlyList<MovieRecord>? movies = null, bool fixtures = false, IJSRuntime? runtime = null,
            bool lookup = false, HttpMessageHandler? handler = null)
        {
            Module = EditorPage.ScriptFolder(Context, supported, folder, store);
            Module.SetupVoid("download", _ => true).SetVoidResult();
            Writes = Module.Setup<bool>("writeText", _ => true);

            // The project's own clock, not the wall clock: nothing here arms the worklist's 150 ms filter
            // or its 750 ms announcement, and a test that later touched the search field would be timing
            // dependent the day it did.
            EditorPage.Register(
                Context, EditorPage.Environment(), new Source(movies ?? [Fight], fixtures), Region, Clock,
                runtime ?? Context.JSInterop.JSRuntime);

            // The lookup's two answers, a search and then that film's details, from a canned handler. The
            // registrations replace the container's own, so no request leaves the process.
            if (lookup)
            {
                var tokens = new TokenHolder();
                tokens.Accept(Bearer);
                Context.Services.AddScoped(_ => tokens);
                Context.Services.AddScoped(_ => new EditorTmdbClient(tokens, handler ?? new Canned()));
            }

            PayloadWrites = Module.Setup<bool>("writePayload", _ => true);
        }

        public JSRuntimeInvocationHandler<bool> PayloadWrites { get; }

        /// <summary>Every path that crossed the boundary as a payload write, in order.</summary>
        public List<string> PayloadPaths => Module.Invocations
            .Where(i => i.Identifier == "writePayload")
            .Select(i => (string)i.Arguments[0]!)
            .ToList();

        public List<string> PayloadTexts => Module.Invocations
            .Where(i => i.Identifier == "writePayload")
            .Select(i => (string)i.Arguments[1]!)
            .ToList();

        public IRenderedComponent<MovieEditor> Open(string key = FightKey)
        {
            var cut = EditorPage.Render(Context);
            cut.WaitForState(() => cut.FindAll("ul.worklist").Count == 1);
            Toggle(cut, key).Click();
            return cut;
        }

        public static IElement Toggle(IRenderedComponent<MovieEditor> cut, string key) =>
            cut.FindAll("button.worklist-row").Single(b => b.GetAttribute("aria-controls") == $"row-{key}-fields");

        /// <summary>Every text that crossed the boundary as a write, in order.</summary>
        public List<string> Written => Module.Invocations
            .Where(i => i.Identifier == "writeText")
            .Select(i => (string)i.Arguments[1]!)
            .ToList();

        public List<string> Names => Module.Invocations
            .Where(i => i.Identifier == "writeText")
            .Select(i => (string)i.Arguments[0]!)
            .ToList();

        public int Downloads => Module.Invocations.Count(i => i.Identifier == "download");

        public List<JSRuntimeInvocation> Focuses => Context.JSInterop.Invocations
            .Where(i => i.Identifier.EndsWith("focus", StringComparison.Ordinal))
            .ToList();

        public ValueTask DisposeAsync() => Context.DisposeAsync();
    }

    /// <summary>
    /// The Match decision control: one of "alone" or "own-id", or "use-807" for a candidate the file offers.
    /// </summary>
    /// <remarks>
    /// <b>IT USED TO STAND IN FOR A Tick HELPER, which has gone with the boxes it ticked.</b> Every other
    /// field is corrected by typing into it now -- <see cref="Fill"/> is the whole of it -- and this control
    /// remains because the match is a decision about the record rather than a value in a box: two checkboxes
    /// sharing their first word and meaning opposite things is the defect it exists to make unrepresentable,
    /// and collapsing it into one checkbox would put half of that defect back.
    /// </remarks>
    private static void Decide(IRenderedComponent<MovieEditor> cut, string option, string key = FightKey) =>
        cut.Find($"[id='row-{key}-match-{option}']").Change(true);

    /// <summary>
    /// A store holding a hand-written shortlist for Fight Club, which is the only way a record has one.
    /// </summary>
    /// <remarks>
    /// The form has had no control that writes candidates since 2026-12-24 -- the owner does not keep
    /// shortlists and said so -- so every test about what a shortlist does to a save has to start from a
    /// file somebody wrote by hand. That is not a contrivance: <c>RecordStore</c> contemplates hand-written
    /// entries, the format still accepts the member, and <c>RecordDraft.Build</c> writes the list straight
    /// back (C1), so this is the state those saves are made in.
    /// </remarks>
    private static string ShortlistedFightClub(bool hidden = false) =>
        RecordStoreReader.Write(RecordStore.Empty with
        {
            Films =
            [
                new FilmEntry
                {
                    IdentityKey = new string('f', 40),
                    Records = [new RecordOverride(
                        Candidates: [807, 808], Runtime: 139, PublishedKey: FightKey, Hidden: hidden)],
                },
            ],
        });

    /// <summary>Types into one of the form's boxes, the way the browser does.</summary>
    /// <remarks>
    /// <c>textimmediate</c> and not <c>input</c>: the form's boxes are <c>FluentTextInput</c> with
    /// <c>Immediate="true"</c>, which raises its own event per keystroke and binds no <c>oninput</c> at all,
    /// so bUnit's <c>Input()</c> throws rather than failing an assertion. RecordFormTests.Type says the same
    /// at the component's own level.
    /// </remarks>
    private static void Fill(IRenderedComponent<MovieEditor> cut, string slug, string text, string key = FightKey) =>
        cut.Find($"[id='row-{key}-{slug}']")
            .TriggerEvent("ontextimmediate", new Microsoft.AspNetCore.Components.ChangeEventArgs { Value = text });

    private static void Press(IRenderedComponent<MovieEditor> cut) => cut.Find("fluent-button.record-save").Click();

    private static RecordStore Parse(string text) => RecordStoreReader.Read(text, RecordStoreReader.DefaultFileName);

    private static string Outcome(IRenderedComponent<MovieEditor> cut) => cut.Find("p.record-state").TextContent;

    [Fact]
    public async Task SavingANewOverrideWritesTheStoreOnceAndTheReaderAcceptsIt()
    {
        await using var page = new Page();
        page.Writes.SetResult(true);
        var cut = page.Open();

        Decide(cut, "own-id");
        Fill(cut, "tmdb-id", "807");
        Press(cut);

        Assert.Equal([RecordStoreReader.DefaultFileName], page.Names);
        var film = Assert.Single(Parse(Assert.Single(page.Written)).Films);
        Assert.Equal(807, Assert.Single(film.Records).TmdbId);

        // THE SUCCESS SENTENCE, pinned. A58's reversibility and M8's three states are said BEFORE the press,
        // in the paragraph the Save control is described by, where TheBackupPromiseIsOnlyMadeWhenAStoreWasRead
        // asserts them; this sentence makes no backup claim of its own, because the claim is true in only two
        // of those three states and a sentence repeating it per save would be wrong in the third. What it owes
        // him is the file, the folder and what the next build will do with what it holds.
        var said = Outcome(cut);
        Assert.StartsWith("Saved.", said, StringComparison.Ordinal);
        Assert.Contains(RecordStoreReader.DefaultFileName, said, StringComparison.Ordinal);
        Assert.Contains("MovieLibrary", said, StringComparison.Ordinal);
        Assert.Contains("the next build will apply it", said, StringComparison.Ordinal);
        Assert.DoesNotContain(".bak", said, StringComparison.Ordinal);
    }

    /// <summary>
    /// The echo is what a human reads to find the entry in the file, and the runtime is what the next build
    /// re-derives the record's key from: a record with neither is a correction nobody can trace and the
    /// pipeline cannot place.
    /// </summary>
    [Fact]
    public async Task TheWrittenEntryCarriesTheRowsIdentityKeyAndAnExplicitRuntime()
    {
        await using var page = new Page();
        page.Writes.SetResult(true);
        var cut = page.Open();

        Decide(cut, "own-id");
        Fill(cut, "tmdb-id", "807");
        Press(cut);

        var film = Assert.Single(Parse(Assert.Single(page.Written)).Films);
        Assert.Equal(RecordLink.IdentityKeyOf(Fight), film.IdentityKey);
        Assert.Equal(139, Assert.Single(film.Records).Runtime);
        Assert.Equal("Fight Club", film.Sheet.Title);
        Assert.Equal("David Fincher", film.Sheet.Directors);
        Assert.Equal("2:19:00", film.Sheet.Runtime);
    }

    [Fact]
    public async Task SavingTheSameRecordTwiceLeavesOneEntry()
    {
        await using var page = new Page();
        page.Writes.SetResult(true);
        var cut = page.Open();

        Decide(cut, "own-id");
        Fill(cut, "tmdb-id", "807");
        Press(cut);
        Fill(cut, "tmdb-id", "550");
        Press(cut);

        Assert.Equal(2, page.Written.Count);
        var film = Assert.Single(Parse(page.Written[^1]).Films);
        Assert.Equal(550, Assert.Single(film.Records).TmdbId);
    }

    private static MovieRecord Seven => EditorCatalogTests.Film(807, "Se7en", 127, 0.5, "David Fincher");

    private const string SevenKey = "807-127";

    /// <summary>One Apple row that publishes two films, which is what a position exists for.</summary>
    private static FilmEntry Expanded() => new()
    {
        IdentityKey = new string('a', 40),
        Sheet = new SheetEcho("Fight Club / Se7en", "2:19:00", "David Fincher"),
        Note = "Bundle: the sheet row holds both films.",
        Records = [new RecordOverride(TmdbId: 550, Runtime: 139), new RecordOverride(TmdbId: 807, Runtime: 127)],
    };

    [Fact]
    public async Task SavingOneRecordOfAnExpandedEntryLeavesItsSiblingsIntact()
    {
        await using var page = new Page(StoreOf(Expanded()), movies: [Fight, Seven]);
        page.Writes.SetResult(true);
        var cut = page.Open(SevenKey);

        Fill(cut, "year", "1995", key: SevenKey);
        Press(cut);

        var film = Assert.Single(Parse(Assert.Single(page.Written)).Films);
        Assert.Equal(2, film.Records.Count);
        Assert.Equal(new RecordOverride(TmdbId: 550, Runtime: 139), film.Records[0]);
        Assert.Equal(807, film.Records[1].TmdbId);
        Assert.Equal(1995, film.Records[1].Year);
    }

    [Fact]
    public async Task ANoteTheOwnerWroteByHandSurvivesASave()
    {
        await using var page = new Page(StoreOf(Expanded()), movies: [Fight, Seven]);
        page.Writes.SetResult(true);
        var cut = page.Open(SevenKey);

        Fill(cut, "year", "1995", key: SevenKey);
        Press(cut);

        var film = Assert.Single(Parse(Assert.Single(page.Written)).Films);
        Assert.Equal(Expanded().Note, film.Note);
        Assert.Equal(Expanded().Sheet, film.Sheet);
    }

    /// <summary>
    /// An entry that overrides nothing is a line in a committed file that says nothing, and the reader refuses
    /// one anyway. The runtime is excluded from the judgment because the save always writes it (M3), so an
    /// entry that is only a runtime is still an entry that corrects nothing.
    /// </summary>
    [Fact]
    public async Task ClearingEveryOverrideRemovesTheEntryRatherThanWritingAnEmptyOne()
    {
        var entry = new FilmEntry
        {
            IdentityKey = new string('b', 40),

            // The record must PUBLISH this row's key or it binds to no row at all: a matched record's key is
            // its id and its runtime, so 807 here would be an entry for a film the catalog does not hold.
            Records = [new RecordOverride(TmdbId: 550, Runtime: 139)],
        };
        await using var page = new Page(StoreOf(entry));
        page.Writes.SetResult(true);
        var cut = page.Open();

        // ONE press does both halves. A value left in a field whose override is clear is a field error by
        // design, not a silent drop, so the save would refuse if the choice left the text behind -- which is
        // why the decision control clears it, and is asserted here rather than worked around with a Fill.
        Decide(cut, "alone");

        Assert.Equal("", cut.Find($"[id='row-{FightKey}-tmdb-id']").GetAttribute("value"));
        Press(cut);

        Assert.Empty(Parse(Assert.Single(page.Written)).Films);
    }

    /// <summary>
    /// A43: the first invalid field takes focus and there is no error summary at the top.
    /// </summary>
    /// <remarks>
    /// This used to end "its own error text is in its described-by list, so landing on it says the name, the
    /// value and the problem in one arrival". That stopped being true when the box became a
    /// <c>FluentTextInput</c>: <c>aria-describedby</c> came off it with the owner's agreement, so an arrival
    /// says the field's name and its value and nothing at all about the problem. What the move still buys is
    /// POSITION -- focus lands on the field the save refused, with that field's own message rendered directly
    /// under it -- and position is what the body asserts.
    /// </remarks>
    [Fact]
    public async Task ASaveWithAFieldErrorWritesNothingAndFocusesTheFirstInvalidField()
    {
        await using var page = new Page();
        page.Writes.SetResult(true);
        var cut = page.Open();

        // Captured on the render that CREATED the input: a reference capture is applied once, on that render.
        var year = cut.Find($"[id='row-{FightKey}-year']").GetAttribute("blazor:elementreference");
        var before = page.Focuses.Count;

        Fill(cut, "year", "1500");
        Press(cut);

        Assert.Empty(page.Written);
        var moved = Assert.Single(page.Focuses.Skip(before));
        Assert.Equal(year, ((ElementReference)moved.Arguments[0]!).Id);

        // A43 has no summary at the top, so the only error on the page is the one in the field's own
        // container. Asserted structurally: a class name nothing renders cannot fail, so it proved nothing
        // about the requirement it was standing in for.
        //
        // IT WAS ALSO REACHED THROUGH THE INPUT'S OWN DESCRIPTION AND IS NOT ANY MORE. The box is a
        // FluentTextInput, whose real input sits behind a shadow boundary that a page-level id reference
        // cannot cross, so aria-describedby came off it with the owner's agreement; what is left is where
        // the message RENDERS, and this now asserts that strictly -- the error is the field's own container,
        // and the box's container is that same container, so a message that moved anywhere else fails here.
        var errorId = $"row-{FightKey}-year-error";
        var field = cut.Find($"[id='row-{FightKey}-year']");
        var error = Assert.Single(cut.FindAll("p.record-field-error"));
        Assert.Equal(errorId, error.Id);
        Assert.False(field.HasAttribute("aria-describedby"));
        Assert.Same(field.Closest("div.record-field"), error.Closest("div.record-field"));

        // AND aria-invalid IS NOT THERE EITHER, which this asserted the presence of until 2026-12-24. It was
        // inert for the same reason the described-by was -- a roleless host in front of a shadow input, and
        // no such property on the 5.1.0 element -- so it said nothing about the refused save. Its absence is
        // pinned here so that a save path cannot quietly put it back.
        Assert.False(field.HasAttribute("aria-invalid"));
    }

    [Fact]
    public async Task WithoutTheApiTheSaveDownloadsInsteadAndTheControlSaidSoBeforehand()
    {
        await using var page = new Page(supported: false, folder: null);
        var cut = page.Open();

        // BEFORE the click: a promise made after the action has already been broken.
        var save = cut.Find("fluent-button.record-save");
        Assert.Equal(RecordForm.DownloadName, save.TextContent.Trim());
        Assert.Contains($"row-{FightKey}-grant", save.GetAttribute("aria-describedby"), StringComparison.Ordinal);
        Assert.Equal(RecordForm.DownloadMechanismSentence, cut.Find($"[id='row-{FightKey}-grant']").TextContent);
        Assert.Equal(RecordForm.DownloadNoBackupSentence, cut.Find($"[id='row-{FightKey}-backup']").TextContent);

        Decide(cut, "own-id");
        Fill(cut, "tmdb-id", "807");
        cut.Find("fluent-button.record-save").Click();

        Assert.Equal(1, page.Downloads);
        Assert.Empty(page.Written);

        // The sentence claims only what is true of this route: a file handed to the browser, nothing written
        // where the next build reads, and the one thing he has to do about it. No backup claim -- that is
        // stated before the press, in the paragraph the Save control is described by, and asserted there.
        Assert.Contains("downloads", Outcome(cut), StringComparison.OrdinalIgnoreCase);
        Assert.Contains("Nothing was written to the repository folder", Outcome(cut), StringComparison.Ordinal);
        Assert.Contains("move the downloaded file into the repository", Outcome(cut), StringComparison.Ordinal);
        Assert.DoesNotContain(".bak", Outcome(cut), StringComparison.Ordinal);
        Assert.DoesNotContain("Saved", Outcome(cut), StringComparison.Ordinal);
    }

    /// <summary>
    /// C3. The download route is the only save a browser without the folder API has, and a failed import left
    /// it a button that did nothing, reported nothing and announced nothing.
    /// </summary>
    [Fact]
    public async Task WithNoScriptAtAllTheDownloadIsReportedAndNotSilent()
    {
        await using var page = new Page(runtime: new LocalDirectoryTests.FailingImportRuntime());
        var cut = page.Open();

        Decide(cut, "own-id");
        Fill(cut, "tmdb-id", "807");
        cut.Find("fluent-button.record-save").Click();

        Assert.Contains("was not downloaded", Outcome(cut), StringComparison.Ordinal);
        Assert.Contains("could not be loaded", Outcome(cut), StringComparison.Ordinal);
        Assert.Empty(page.Region.Said);
    }

    /// <summary>
    /// D5 and A57. The refusal is a LOAD state, so it belongs to the page's own container above the list, and
    /// the open row offers nothing to press. The callback is then invoked directly, past the form's own guard,
    /// because a save that is only unreachable through the markup is one refactor away from reachable.
    /// </summary>
    [Fact]
    public async Task AFixtureCatalogIsRefusedBeforeAnythingIsWritten()
    {
        await using var page = new Page(fixtures: true);
        page.Writes.SetResult(true);
        var cut = page.Open();

        Assert.Contains(MovieEditor.SyntheticSentence, cut.Find("div.catalog-state").TextContent, StringComparison.Ordinal);
        Assert.Empty(cut.FindAll(".record-form input"));
        Assert.Empty(cut.FindAll("fluent-button.record-save"));

        var form = cut.FindComponent<RecordForm>();
        await cut.InvokeAsync(() => form.Instance.Save.InvokeAsync());

        Assert.Empty(page.Written);
    }

    /// <summary>
    /// A45 and A49. The focus move IS the report, so the sentence is spoken once as the contents of what focus
    /// landed on; giving the polite region the same words speaks it twice, a settle delay apart.
    /// </summary>
    [Fact]
    public async Task AFailedWriteIsReportedOnceAndNotTwice()
    {
        await using var page = new Page();
        page.Writes.SetResult(false);
        var cut = page.Open();

        var state = cut.Find("p.record-state").GetAttribute("blazor:elementreference");
        var before = page.Focuses.Count;

        Decide(cut, "own-id");
        Fill(cut, "tmdb-id", "807");
        Press(cut);

        Assert.Contains("was not written and is unchanged", Outcome(cut), StringComparison.Ordinal);
        Assert.Equal(state, ((ElementReference)Assert.Single(page.Focuses.Skip(before)).Arguments[0]!).Id);
        Assert.Empty(page.Region.Said);
        Assert.Empty(page.Region.Alerted);
    }

    /// <summary>
    /// A45's assertive fallback, which is unreachable and unproven without this: a refused focus move would
    /// otherwise leave a screen reader user hearing nothing at all about a save that did not happen.
    /// </summary>
    [Fact]
    public async Task AFailureWhoseFocusMoveDidNotHappenIsRaisedAssertivelyInstead()
    {
        await using var page = new Page();
        page.Writes.SetResult(false);
        page.Context.JSInterop
            .SetupVoid("Blazor._internal.domWrapper.focus", _ => true)
            .SetException(new JSException("the element has gone"));
        var cut = page.Open();

        Decide(cut, "own-id");
        Fill(cut, "tmdb-id", "807");
        Press(cut);

        Assert.Contains("was not written and is unchanged", Assert.Single(page.Region.Alerted), StringComparison.Ordinal);
        Assert.Empty(page.Region.Said);
    }

    /// <summary>
    /// A page left while the move to its save report is still out raises nothing when that move then fails: the
    /// region is one service for the whole app, so the alert would interrupt whichever page is showing by then.
    /// </summary>
    /// <remarks>
    /// The case where he stays is the control. It releases the same held move the same way, so it shows that the
    /// page has run on to its alert by the time the region is read; without it a quiet region could mean only
    /// that the page had not resumed yet. That is what happened when the move was held through bUnit's own
    /// interop handler, which resumes the page later, so it is held in a runtime of the test's own instead.
    /// </remarks>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AFailedFocusMoveIsRaisedOnlyOnAPageHeHasNotLeft(bool leaves)
    {
        await using var page = new Page();
        page.Writes.SetResult(false);
        var focus = new HeldFocus(page.Context.JSInterop.JSRuntime);
        page.Context.Services.AddSingleton<IJSRuntime>(focus);
        var cut = page.Open();

        // Armed once the row is open, so the report's move is the only one held.
        var move = focus.Held = new();

        Decide(cut, "own-id");
        Fill(cut, "tmdb-id", "807");
        Press(cut);
        Assert.Equal(1, focus.Waiting);
        Assert.Empty(page.Region.Alerted);

        if (leaves) await page.Context.DisposeComponentsAsync();

        // Failed on the renderer's own context, so the page has run to its end before this returns.
        await page.Context.Renderer.Dispatcher.InvokeAsync(
            () => move.SetException(new JSException("the element has gone")));

        Assert.Equal(leaves ? 0 : 1, page.Region.Alerted.Count);
    }

    /// <summary>
    /// D3 and m5. The reader's own sentence names the entry, the record and the rule; one of mine would be a
    /// summary of a check I did not write. The framing clause in front of it is required, because
    /// ToValidatedJson passes "the record store about to be saved" as the thing being read and the message
    /// would otherwise be spoken starting mid-sentence.
    /// </summary>
    [Fact]
    public async Task AStoreTheReaderRejectsIsReportedInTheReadersOwnWordsAndNothingIsWritten()
    {
        var refused = Expanded() with
        {
            Records = [new RecordOverride(TmdbId: 550, Runtime: 139), new RecordOverride(TmdbId: 550, Runtime: 139)],
        };
        var expected = Assert.Throws<RecordStoreException>(
            () => StoreDraft.From(RecordStore.Empty with { Films = [refused] }).ToValidatedJson());

        await using var page = new Page(StoreOf(Expanded()), movies: [Fight, Seven]);
        page.Writes.SetResult(true);
        var cut = page.Open(SevenKey);

        // The second record is edited into a copy of the first: same id, same runtime, so both publish one key
        // and the next build would drop one of the two films silently.
        Fill(cut, "tmdb-id", "550", key: SevenKey);
        Fill(cut, "runtime", "139", key: SevenKey);
        cut.Find("fluent-button.record-save").Click();

        Assert.Empty(page.Written);
        Assert.Contains(expected.Message, cut.Find("p.record-state").TextContent, StringComparison.Ordinal);
        Assert.NotEqual(expected.Message, cut.Find("p.record-state").TextContent);
    }

    /// <summary>
    /// M14. The script copies the CURRENT file to .bak on every write, so a second press would make the second
    /// save's backup the first save's output and A58's one-step promise would silently become a state he never
    /// had. The control keeps its place in the DOM: disabling the focused element blurs it.
    /// </summary>
    [Fact]
    public async Task ASecondPressWhileTheFirstSaveIsInFlightWritesNothing()
    {
        await using var page = new Page();
        var cut = page.Open();

        Decide(cut, "own-id");
        Fill(cut, "tmdb-id", "807");
        var before = page.Focuses.Count;

        var first = cut.Find("fluent-button.record-save").ClickAsync(new MouseEventArgs());

        Assert.Equal("true", cut.Find("fluent-button.record-save").GetAttribute("aria-disabled"));
        Assert.Null(cut.Find("fluent-button.record-save").GetAttribute("disabled"));

        var second = cut.Find("fluent-button.record-save").ClickAsync(new MouseEventArgs());

        // Deliberately NOT awaited: a handler that ignored the click has already returned, while one that
        // started a second save would be sitting on the unresolved write -- so the broken version fails here
        // in milliseconds instead of hanging the suite on a task nothing will complete.
        Assert.True(second.IsCompleted,
            "The second press started a save of its own. The script copies the current file to .bak on every "
            + "write, so the second save's backup would be the first save's output.");
        Assert.Single(page.Written);
        Assert.Equal(before, page.Focuses.Count);
        Assert.Equal("", Outcome(cut));

        page.Writes.SetResult(true);
        await first;
        await second;

        Assert.Single(page.Written);
    }

    /// <summary>
    /// M8. The script writes the backup only when the existing file was READ, so on a fresh clone the first
    /// save creates the file and there is no previous version at all. A58's promise is state-dependent, and a
    /// promise of a .bak that was never written is worse than no promise: he would stop keeping his own copy.
    /// </summary>
    [Fact]
    public async Task TheBackupPromiseIsOnlyMadeWhenAStoreWasRead()
    {
        await using (var read = new Page(StoreOf()))
        {
            var cut = read.Open();
            Assert.Equal(RecordForm.BackupPromise, cut.Find($"[id='row-{FightKey}-backup']").TextContent);
        }

        await using (var fresh = new Page(store: null))
        {
            var cut = fresh.Open();
            var said = cut.Find($"[id='row-{FightKey}-backup']").TextContent;
            Assert.Equal(RecordForm.NoBackupYetSentence, said);
            Assert.DoesNotContain(".bak", said, StringComparison.Ordinal);
        }

        await using (var downloads = new Page(StoreOf(), supported: false, folder: null))
        {
            var cut = downloads.Open();
            var said = cut.Find($"[id='row-{FightKey}-backup']").TextContent;
            Assert.Equal(RecordForm.DownloadNoBackupSentence, said);
            Assert.DoesNotContain(".bak", said, StringComparison.Ordinal);
        }
    }

    /// <summary>
    /// C5. The row keeps its place in the filtered list: a row that vanished on save would move 284 others
    /// under a hand already on the next one, and the panel focus had nowhere to go. What changes is the badge
    /// and the counts, both of which are the editor's own knowledge until the next build.
    /// </summary>
    [Fact]
    public async Task ASavedRecordRebadgesItsRowInPlaceAndTheCountDrops()
    {
        await using var page = new Page(movies: [Fight, Seven]);
        page.Writes.SetResult(true);
        var cut = page.Open();

        Assert.StartsWith("2 records need attention", cut.Find("p.worklist-counts").TextContent, StringComparison.Ordinal);

        Decide(cut, "own-id");
        Fill(cut, "tmdb-id", "807");
        Press(cut);

        var row = Page.Toggle(cut, FightKey);
        Assert.Equal(Worklist.CorrectedBadge, row.QuerySelector(".worklist-badge")!.TextContent);
        Assert.StartsWith("1 record", cut.Find("p.worklist-counts").TextContent, StringComparison.Ordinal);
    }

    /// <summary>
    /// The other half of C5: a record whose correction is a shortlist and nothing else has decided no match,
    /// so the row still needs a decision and still says which band it is in.
    /// </summary>
    /// <remarks>
    /// Reached from a hand-written entry since 2026-12-24 -- see <see cref="ShortlistedFightClub"/> -- and
    /// the save that re-writes it is a bare Save, which is the save C1 is about: it mentions the shortlist
    /// nowhere and must not drop it.
    /// </remarks>
    [Fact]
    public async Task ASaveThatRecordsCandidatesOnlyKeepsTheOriginalBadge()
    {
        await using var page = new Page(ShortlistedFightClub(), movies: [Fight, Seven]);
        page.Writes.SetResult(true);
        var cut = page.Open();

        // A CORRECTION SOMEWHERE ELSE ON THE FORM, because the save has to actually write: identical bytes
        // are not written at all, deliberately, so a bare Save here would report "nothing changed" and this
        // test would be reading the wrong sentence. The shortlist travels through untouched (C1), which is
        // what keeps the record undecided and the badge where it was.
        Fill(cut, "display-title", "Se7en");
        Press(cut);

        Assert.Equal(
            ConfidenceBand.BadgeFor(Confidence.Uncertain),
            Page.Toggle(cut, FightKey).QuerySelector(".worklist-badge")!.TextContent);
        Assert.StartsWith("2 records need attention", cut.Find("p.worklist-counts").TextContent, StringComparison.Ordinal);

        // Nothing is hidden, and this sentence is his account of what his press did: it must not say otherwise.
        // The clause about not being counted belongs to a record that IS hidden, and was once spliced in here
        // unconditionally.
        Assert.DoesNotContain("hidden", Outcome(cut), StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("not counted", Outcome(cut), StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// Every write records the key the PREVIOUS build published for this record, taken from the row's own
    /// <c>MovieRecord.K</c>. It is the one member of a correction that is evidence rather than a decision, and
    /// it is what lets the binding find this record again once this very save has moved the key it derives.
    /// </summary>
    [Fact]
    public async Task ASaveRecordsTheKeyTheBuildPublishedForTheRecord()
    {
        await using var page = new Page(movies: [Fight, Seven]);
        page.Writes.SetResult(true);
        var cut = page.Open();
        Decide(cut, "own-id");
        Fill(cut, "tmdb-id", "807");
        Press(cut);

        var written = Assert.Single(page.Written);

        // The row's published key, and NOT "807-139", which is what this save makes the record derive.
        Assert.Contains("\"publishedKey\": \"" + FightKey + "\"", written, StringComparison.Ordinal);
        Assert.DoesNotContain("\"publishedKey\": \"807-139\"", written, StringComparison.Ordinal);
    }

    /// <summary>
    /// The recorded key is REFRESHED on a later write, so it keeps naming what the build most recently
    /// published rather than the key that was current when the entry was first written.
    /// </summary>
    [Fact]
    public async Task ASecondSaveRefreshesTheRecordedKeyToWhatIsPublishedNow()
    {
        // The entry's recorded key is stale: it names a key no published record has any more.
        var entry = new FilmEntry
        {
            IdentityKey = RecordLink.IdentityKeyOf(Fight),
            Records = [new RecordOverride(TmdbId: 550, Runtime: 139, PublishedKey: "550-999")],
        };

        await using var page = new Page(RecordStoreReader.Write(RecordStore.Empty with { Films = [entry] }),
                                        movies: [Fight, Seven]);
        page.Writes.SetResult(true);
        var cut = page.Open();

        // A real change, so this save writes and the refresh costs nothing it has not already spent.
        Fill(cut, "year", "1999");
        Press(cut);

        var written = Assert.Single(page.Written);

        Assert.Contains("\"publishedKey\": \"" + FightKey + "\"", written, StringComparison.Ordinal);
        Assert.DoesNotContain("550-999", written, StringComparison.Ordinal);
    }

    /// <summary>
    /// The sentence half of C5, and the defect the owner found on his first real save: he ticked the
    /// candidates box instead of the id box, the save reported "the next build will apply it", and he
    /// repeated that back as his account of what he had done. A candidates-only save applies NOTHING -- the
    /// pipeline asserts no id for it and makes no search, and that arm comes before the cache, so a record
    /// matched today publishes with no id at all afterwards.
    /// <para>
    /// Keyed on the candidates and never on a missing id: a runtime-only or title-only correction asserts no
    /// id either and the build DOES apply those, so the id is the wrong question. That is also why
    /// AnIdCorrectionOnABundleRecordNothingCanBindIsFiledWhereTheNextBuildWillNotLook still reads the
    /// unchanged sentence -- it asserts an id.
    /// </para>
    /// </summary>
    [Fact]
    public async Task ASaveThatRecordsCandidatesOnlyDoesNotPromiseTheNextBuildWillApplyIt()
    {
        await using var page = new Page(ShortlistedFightClub(), movies: [Fight, Seven]);
        page.Writes.SetResult(true);
        var cut = page.Open();

        // The shortlist is in the FILE and the correction is made elsewhere on the form: no control writes
        // candidates any more, and a save of identical bytes is not written at all.
        Fill(cut, "display-title", "Se7en");
        Press(cut);

        var said = Outcome(cut);

        Assert.StartsWith("Saved.", said, StringComparison.Ordinal);
        Assert.DoesNotContain("the next build will apply it", said, StringComparison.Ordinal);
        Assert.Contains("807, 808", said, StringComparison.Ordinal);
        Assert.Contains(FieldDraft.MatchLegend, said, StringComparison.Ordinal);
        Assert.Contains(FieldDraft.DecideMatchById, said, StringComparison.Ordinal);

        // THE COST COMES FROM THE CONSTANT, which is what n5's "the same words" claim asserted in a comment
        // and nothing measured: the two strings had already drifted to "and will not search" against "and it
        // will not search". The option that carried the other copy went on 2026-12-24, so this constant has
        // one reader -- and asserting the sentence FROM it is what keeps a reword out of a literal here.
        Assert.Contains(FieldDraft.NoMatchPublished, said, StringComparison.Ordinal);

        // It tells him to go and press something that EXISTS, which is the whole reason the labels are
        // constants: the three this sentence used to quote were removed or renamed by the decision control,
        // and the option that kept a shortlist has since gone too. Both controls it names are rendered.
        Assert.DoesNotContain("Override", said, StringComparison.Ordinal);
        Assert.Contains("will not search", said, StringComparison.Ordinal);
        Assert.NotNull(cut.Find($"[id='row-{FightKey}-match-own-id']"));
        Assert.NotNull(cut.Find($"[id='row-{FightKey}-match-use-807']"));
    }

    /// <summary>
    /// M11. The worklist closes the open row on every debounced query change, so a draft held inside the form
    /// would be destroyed 150 ms after one character reached the search box. It also discharges A31's
    /// "pre-fill, never re-ask" for the unsaved case.
    /// </summary>
    [Fact]
    public async Task EditsSurviveTheRowBeingClosedAndReopened()
    {
        await using var page = new Page();
        var cut = page.Open();

        Decide(cut, "own-id");
        Fill(cut, "tmdb-id", "807");
        cut.Find("button.worklist-close").Click();
        Page.Toggle(cut, FightKey).Click();

        Assert.Equal("807", cut.Find($"[id='row-{FightKey}-tmdb-id']").GetAttribute("value"));
        Assert.NotNull(cut.Find($"[id='row-{FightKey}-match-own-id']").GetAttribute("checked"));
    }

    /// <summary>
    /// A58. The script copies the current file to .bak on every write, so a save that writes the same bytes
    /// spends the one step back he has and gives nothing for it. Pressing Save on a record he has not touched
    /// is the ordinary way to reach that.
    /// </summary>
    [Fact]
    public async Task PressingSaveWithNoCorrectionsAtAllWritesNothingRatherThanRotatingTheBackup()
    {
        await using var page = new Page(StoreOf());
        page.Writes.SetResult(true);
        var cut = page.Open();

        Press(cut);

        Assert.Empty(page.Written);
        Assert.Equal(MovieEditor.NothingToSaveSentence, Outcome(cut));
    }

    /// <summary>
    /// A52 to A54 and M9. The prompt is a button activation, the granted state is visible text that is also
    /// the button's own description, and focus returns to the button whichever way the prompt ended -- so the
    /// state is spoken on arrival with no live region anywhere.
    /// </summary>
    [Fact]
    public async Task ChoosingAFolderMakesTheSaveAvailableAndSaysWhereItWillWrite()
    {
        await using var page = new Page(store: null, folder: null);
        page.Module.Setup<string?>("grant").SetResult("MovieLibrary");
        var cut = page.Open();

        var button = cut.Find("fluent-button.record-folder").GetAttribute("blazor:elementreference");
        Assert.Equal("true", cut.Find("fluent-button.record-save").GetAttribute("aria-disabled"));
        Assert.Equal(RecordForm.NoFolderSentence, cut.Find($"[id='row-{FightKey}-grant']").TextContent);

        cut.Find("fluent-button.record-folder").Click();

        Assert.Null(cut.Find("fluent-button.record-save").GetAttribute("aria-disabled"));
        Assert.Equal("Saving to: MovieLibrary", cut.Find($"[id='row-{FightKey}-grant']").TextContent);
        Assert.Contains(
            $"row-{FightKey}-grant",
            cut.Find("fluent-button.record-folder").GetAttribute("aria-describedby")!,
            StringComparison.Ordinal);
        Assert.Equal(button, ((ElementReference)page.Focuses[^1].Arguments[0]!).Id);
    }

    /// <summary>
    /// A54's failure mode, named in the requirement: a dismissed prompt that says nothing leaves the page
    /// looking unchanged, and he cannot tell whether it worked.
    /// </summary>
    [Fact]
    public async Task AFolderPickerTheOwnerDismissedIsSaidInTextAndChangesNothing()
    {
        await using var page = new Page(store: null, folder: null);
        page.Module.Setup<string?>("grant").SetResult((string?)null);
        var cut = page.Open();

        var button = cut.Find("fluent-button.record-folder").GetAttribute("blazor:elementreference");

        cut.Find("fluent-button.record-folder").Click();

        Assert.Equal(MovieEditor.NoFolderChosenSentence, Outcome(cut));
        Assert.Equal("true", cut.Find("fluent-button.record-save").GetAttribute("aria-disabled"));
        Assert.Equal(RecordForm.NoFolderSentence, cut.Find($"[id='row-{FightKey}-grant']").TextContent);
        Assert.NotEmpty(cut.FindAll("fluent-button.record-folder"));
        Assert.Equal(button, ((ElementReference)page.Focuses[^1].Arguments[0]!).Id);
    }

    /// <summary>A record the pipeline matched to nothing, whose published key is the hash of its row's key.</summary>
    private static MovieRecord Unplaced => EditorCatalogTests.Film(0, "Fight Club", 139, 0.1, "David Fincher");

    /// <summary>
    /// A runtime he typed is a correction, and a save that judges it "no correction at all" either tells him
    /// he made none or deletes the one the file already held -- and calls the deletion a success.
    /// </summary>
    /// <remarks>
    /// A runtime-only override is first class: RecordStoreReader.RequireUsableRecord accepts it, and
    /// MoviePipeline.ResolveAsync reads over?.Runtime for the card's runtime AND for the published key. The
    /// runtime the save writes for him is the one M3 excludes from the judgment; this one he typed.
    /// </remarks>
    [Fact]
    public async Task ARuntimeTheOwnerTypedIsWrittenAndNeverReadAsNoCorrectionAtAll()
    {
        await using (var fresh = new Page())
        {
            fresh.Writes.SetResult(true);
            var cut = fresh.Open();

            Fill(cut, "runtime", "119");
            Press(cut);

            var film = Assert.Single(Parse(Assert.Single(fresh.Written)).Films);
            Assert.Equal(119, Assert.Single(film.Records).Runtime);
            Assert.NotEqual(MovieEditor.NothingToSaveSentence, Outcome(cut));
        }

        // The worse half: an entry the file already holds, whose one correction is a runtime of its own -- 119
        // against the 139 the catalog publishes. Judged empty, it is REMOVED, so the runtime he is typing now
        // and the one he saved last week go together, and the page calls it a success.
        var held = new FilmEntry
        {
            IdentityKey = RecordLink.IdentityKeyOf(Unplaced),
            Sheet = new SheetEcho("Fight Club", "2:19:00", "David Fincher"),
            Note = "The disc runs shorter than the Apple entry.",
            Records = [new RecordOverride(Runtime: 119)],
        };

        await using (var holding = new Page(StoreOf(held), movies: [Unplaced]))
        {
            holding.Writes.SetResult(true);
            var cut = holding.Open(Unplaced.K);

            // Reopening shows what was saved (A31), and only because 119 is not what the save would have
            // written for him: the box is ticked for a runtime he chose and clear for one he did not.
            // The VALUE is the whole of it now: a box holding 119 IS the override, so there is no second
            // control whose checked state could disagree with it. It was a box and a value until 2026-12-24.
            Assert.Equal("119", cut.Find($"[id='row-{Unplaced.K}-runtime']").GetAttribute("value"));
            Assert.Empty(cut.FindAll($"[id='row-{Unplaced.K}-runtime-override']"));

            Fill(cut, "runtime", "120", key: Unplaced.K);
            Press(cut);

            var film = Assert.Single(Parse(Assert.Single(holding.Written)).Films);
            Assert.Equal(120, Assert.Single(film.Records).Runtime);
            Assert.Equal(held.Note, film.Note);
        }
    }

    /// <summary>A correction already in the file, bound to the published record by the key it will publish.</summary>
    private static FilmEntry Standing() => new()
    {
        IdentityKey = RecordLink.IdentityKeyOf(Fight),
        Sheet = new SheetEcho("Fight Club", "2:19:00", "David Fincher"),
        Note = "Checked against the disc.",
        Records = [new RecordOverride(TmdbId: 550, Runtime: 139)],
    };

    /// <summary>
    /// A58, for the case the empty-store test cannot reach. StoreDraft.With allocates a new draft, a new list
    /// and a new entry every time, so a reference check calls an unchanged store a change: identical JSON is
    /// written, the script copies the current file to .bak, and the one step back becomes the state he was
    /// already in -- his previous save can no longer be undone. The comparison is on the bytes.
    /// </summary>
    [Fact]
    public async Task PressingSaveOnACorrectionHeHasNotTouchedWritesNothingRatherThanRotatingTheBackup()
    {
        await using var page = new Page(StoreOf(Standing()));
        page.Writes.SetResult(true);
        var cut = page.Open();

        // Pre-filled, so this really is the state the file is in and not an empty form over a full store.
        Assert.Equal("550", cut.Find($"[id='row-{FightKey}-tmdb-id']").GetAttribute("value"));

        Press(cut);

        Assert.Empty(page.Written);
        Assert.Equal(MovieEditor.NothingToSaveSentence, Outcome(cut));
        Assert.Contains("already says exactly", Outcome(cut), StringComparison.Ordinal);
        Assert.DoesNotContain(".bak", Outcome(cut), StringComparison.Ordinal);
    }

    // ============================================================ the franchise, through the real save

    /// <summary>A franchise already in the file, which is the only way one gets there: TMDB supplies none.</summary>
    private static FilmEntry Franchised() => new()
    {
        IdentityKey = RecordLink.IdentityKeyOf(Fight),
        Sheet = new SheetEcho("Fight Club", "2:19:00", "David Fincher"),
        Note = "The franchise was typed by hand.",
        Records = [new RecordOverride(TmdbId: 550, Runtime: 139, Franchise: "Halloweentown")],
    };

    /// <summary>
    /// THE REPORTED DEFECT, END TO END AND THROUGH THE REAL PAGE. Every other franchise test calls
    /// <c>draft.Build(139, null)</c> directly; this one takes a store that ALREADY holds a franchise,
    /// corrects a DIFFERENT field, presses Save and reads the written bytes back. What lies between the
    /// draft and the file -- the page's SavedIn, the record splice, the byte comparison and the writer --
    /// is touched by no unit test of <c>Build</c>.
    /// </summary>
    /// <remarks>
    /// Today the splice replaces the record wholesale, so the franchise rides through on whatever
    /// <c>Build</c> put in it. A field-by-field copy would reintroduce the exact defect this commit closed,
    /// and until this row existed nothing between the two would have noticed.
    /// </remarks>
    [Fact]
    public async Task CorrectingSomeOtherFieldLeavesAFranchiseTheFileAlreadyHeld()
    {
        await using var page = new Page(StoreOf(Franchised()));
        page.Writes.SetResult(true);
        var cut = page.Open();

        // Pre-filled from the file, so this really is a save OVER a franchise and not an empty box that
        // happens to write one.
        Assert.Equal("Halloweentown", cut.Find($"[id='row-{FightKey}-franchise']").GetAttribute("value"));

        // A DIFFERENT FIELD, which is the whole of the report: the save that stripped the franchise was a
        // save that never touched it.
        Fill(cut, "year", "1999");
        Press(cut);

        var written = Assert.Single(page.Written);
        var record = Assert.Single(Assert.Single(Parse(written).Films).Records);
        Assert.Equal(1999, record.Year);
        Assert.Equal("Halloweentown", record.Franchise);

        // AND IN THE BYTES, not only in what the reader reconstructs from them: this file is committed and
        // read in a diff, and the round trip itself is pinned at Core level.
        Assert.Contains("\"franchise\": \"Halloweentown\"", written, StringComparison.Ordinal);
    }

    /// <summary>
    /// The removal arm, end to end. A franchise is the whole of this correction, so the entry has to be
    /// WRITTEN and not removed: while <c>Build</c> omitted the member such a draft built to all-nulls,
    /// compared equal to an empty record, and the page deleted the entry -- note, echo and all -- and
    /// reported a successful save.
    /// </summary>
    [Fact]
    public async Task AFranchiseOnItsOwnIsWrittenRatherThanTakenForAnEmptyEntry()
    {
        await using var page = new Page();
        page.Writes.SetResult(true);
        var cut = page.Open();

        Fill(cut, "franchise", "Halloweentown");
        Press(cut);

        var written = Assert.Single(page.Written);

        // THE FILM IS THERE AT ALL, which is the half that was deleted; then the franchise it was deleted
        // for. An empty Films list is what this save used to produce while calling itself a success.
        var film = Assert.Single(Parse(written).Films);
        Assert.Equal("Halloweentown", Assert.Single(film.Records).Franchise);
        Assert.Contains("\"franchise\": \"Halloweentown\"", written, StringComparison.Ordinal);
    }

    /// <summary>
    /// A47 and the announcer's own API note: delivered text never expires, and the region is a scoped singleton
    /// behind a layout that survives navigation, so whoever puts a statement up takes it down when it stops
    /// being true -- which the first failure does the moment he presses Save again.
    /// </summary>
    /// <remarks>
    /// <b>The mechanism this summary used to give was wrong, and it is written down because it is the kind of
    /// claim that gets copied.</b> It said that without the clear the same failure twice would be spoken once,
    /// because an identical sentence written over itself reaches the DOM as no change at all. Announcer.Publish
    /// empties the region before EVERY delivery and MainLayout re-arms the settle delay on the render that
    /// carries that clear, so a repeat goes text -> empty -> text and is announced either way. The clear is
    /// still right, and this is still a pin on it: the page owes A47 the take-down, and raising it from the
    /// HANDLER rather than beside the next statement in OnAfterRenderAsync is what keeps the two as separate
    /// observable mutations instead of one frame's worth.
    /// </remarks>
    [Fact]
    public async Task TheRetryTakesDownTheFailureItReplacesAndRaisesItAgain()
    {
        await using var page = new Page();
        page.Writes.SetResult(false);
        page.Context.JSInterop
            .SetupVoid("Blazor._internal.domWrapper.focus", _ => true)
            .SetException(new JSException("the element has gone"));
        var cut = page.Open();

        Decide(cut, "own-id");
        Fill(cut, "tmdb-id", "807");
        Press(cut);
        Press(cut);

        Assert.Contains("was not written and is unchanged", page.Region.Alerted[0], StringComparison.Ordinal);
        Assert.Equal("", page.Region.Alerted[1]);
        Assert.Contains("was not written and is unchanged", page.Region.Alerted[2], StringComparison.Ordinal);
        Assert.Empty(page.Region.Said);
    }

    /// <summary>
    /// The other half of A47. Worklist clears its own polite statement on dispose and this page cleared
    /// nothing, so a handled save failure was readable in browse mode on the Movies page for the rest of the
    /// session -- and a retry that succeeded left it standing beside the success.
    /// </summary>
    [Fact]
    public async Task AFailureNobodyClearedDoesNotOutliveThePage()
    {
        var page = new Page();
        page.Writes.SetResult(false);
        page.Context.JSInterop
            .SetupVoid("Blazor._internal.domWrapper.focus", _ => true)
            .SetException(new JSException("the element has gone"));
        var cut = page.Open();

        Decide(cut, "own-id");
        Fill(cut, "tmdb-id", "807");
        Press(cut);

        Assert.Contains("was not written", Assert.Single(page.Region.Alerted), StringComparison.Ordinal);

        await page.DisposeAsync();

        Assert.Equal("", page.Region.Alerted[^1]);
    }

    /// <summary>
    /// A45 and A57. The prompt did not end -- it never opened -- so there is no arrival on the folder button to
    /// state the failure, and the grant paragraph beside it still says what it said before. Routed through the
    /// save's own reporting path instead: the outcome container takes focus, and the assertive channel speaks
    /// only where that move did not happen. The message is the script's own; one of mine would be a guess.
    /// </summary>
    [Fact]
    public async Task AGrantTheScriptCouldNotEvenAskForIsReportedWhereTheSaveReports()
    {
        await using var page = new Page(store: null, folder: null);
        page.Module.Setup<string?>("grant").SetException(new JSException("the picker is gone"));
        var cut = page.Open();

        var state = cut.Find("p.record-state").GetAttribute("blazor:elementreference");
        var before = page.Focuses.Count;

        cut.Find("fluent-button.record-folder").Click();

        Assert.Contains("the picker is gone", Outcome(cut), StringComparison.Ordinal);
        Assert.Equal(state, ((ElementReference)Assert.Single(page.Focuses.Skip(before)).Arguments[0]!).Id);
        Assert.Equal("true", cut.Find("fluent-button.record-save").GetAttribute("aria-disabled"));
    }

    /// <summary>
    /// A31 and SC 3.3.7, across a reload. EditorCatalog keys entries on the key the NEXT build will publish,
    /// and the moment a correction asserts or changes a TMDB id that key stops matching movies.json -- which is
    /// the previous build's output and does not move. So the lookup missed, the badge went, the row went back
    /// into the count, and reopening the saved record showed a blank form: exactly the records the requirement
    /// was written about. The row's own identity key is the way back, and the hit is its own proof.
    /// </summary>
    [Fact]
    public async Task ACorrectedRecordKeepsItsBadgeAndItsPreFillAcrossAFreshLoad()
    {
        var corrected = new FilmEntry
        {
            IdentityKey = RecordLink.IdentityKeyOf(Fight),
            Sheet = new SheetEcho("Fight Club", "2:19:00", "David Fincher"),
            Records = [new RecordOverride(TmdbId: 807, Runtime: 139)],
        };

        await using var page = new Page(StoreOf(corrected), movies: [Fight, Seven]);
        var cut = page.Open();

        Assert.Equal(
            Worklist.CorrectedBadge,
            Page.Toggle(cut, FightKey).QuerySelector(".worklist-badge")!.TextContent);
        Assert.StartsWith("1 record", cut.Find("p.worklist-counts").TextContent, StringComparison.Ordinal);

        // Pre-filled from what was saved, and never re-asked for.
        Assert.Equal("807", cut.Find($"[id='row-{FightKey}-tmdb-id']").GetAttribute("value"));
        Assert.NotNull(cut.Find($"[id='row-{FightKey}-match-own-id']").GetAttribute("checked"));

        // And the correction is not named as matching no published record, because it matches this one.
        Assert.DoesNotContain(
            corrected.IdentityKey, cut.Find("div.catalog-state").TextContent, StringComparison.Ordinal);
    }

    /// <summary>
    /// What retiring the bundle pass costs on the SAVE side, pinned rather than left to be found. The entry's
    /// second record states its own display title and its own runtime, which is the shape
    /// record-store.example.json documents for a bundle, so the published film recomputes a key of its own and
    /// not the Apple row's: pass 1 misses because the owner's id correction moved the key that record
    /// publishes, pass 2 cannot recompute an Apple row's key from a per-film record, and nothing else tries.
    /// The row is therefore unbound, no entry is filed under the key it computes for itself -- so Place's guard
    /// does not fire -- and the correction is written as a NEW entry under that key, which is not the sheet
    /// row's. The next build will not look there.
    /// </summary>
    /// <remarks>
    /// <b>Nothing is destroyed, which is the half worth keeping</b>: the bundle entry, its note, its sibling
    /// and its stale record all survive untouched. What is lost is the new correction, and the page says the
    /// next build will apply it -- the dishonest half, asserted here so that it cannot be shipped unnoticed
    /// twice. The cure is not another heuristic over published fields: it is the store carrying the key each
    /// record was last published under, which makes pass 1 exact and this row bound. That is a file-format
    /// addition (an optional member on RecordOverride, which RecordStore.CurrentVersion exists to allow) and
    /// the first Phase 2b item; until it lands, this test is the record of the hole.
    /// </remarks>
    [Fact]
    public async Task AnIdCorrectionOnABundleRecordNothingCanBindIsFiledWhereTheNextBuildWillNotLook()
    {
        // THE SHAPE record-store.example.json DOCUMENTS FOR A BUNDLE: every record states its own display
        // title, because the Apple row's title describes none of the films in it, and the pipeline publishes
        // that title in place of the row's. The second record's id has moved since the build, so its published
        // key no longer finds it.
        var moved = Expanded() with
        {
            Records =
            [
                new RecordOverride(TmdbId: 550, Runtime: 139, Titles: new TitleSet("Fight Club", null)),
                new RecordOverride(TmdbId: 808, Runtime: 127, Titles: new TitleSet("Se7en", null)),
            ],
        };

        await using var page = new Page(StoreOf(moved), movies: [Fight, Seven]);
        page.Writes.SetResult(true);
        var cut = page.Open(SevenKey);

        // Unbound: there is nothing to pre-fill from, so the form opens as if this were a first correction.
        Assert.Equal("", cut.Find($"[id='row-{SevenKey}-tmdb-id']").GetAttribute("value"));

        Decide(cut, "own-id", key: SevenKey);
        Fill(cut, "tmdb-id", "809", key: SevenKey);
        Press(cut);

        var written = Parse(Assert.Single(page.Written));
        Assert.Equal(2, written.Films.Count);

        // The bundle is untouched, note and sibling and stale record alike.
        var bundle = written.Films.Single(f => f.IdentityKey == moved.IdentityKey);
        Assert.Equal(moved.Records, bundle.Records);
        Assert.Equal(moved.Note, bundle.Note);
        Assert.Equal(moved.Sheet, bundle.Sheet);

        // And the correction is filed under the row's own recomputed key, which no sheet row of this bundle
        // computes -- so it is inert at the next build, and the owner is told the opposite.
        var filed = written.Films.Single(f => f.IdentityKey == RecordLink.IdentityKeyOf(Seven));
        Assert.Equal(809, Assert.Single(filed.Records).TmdbId);
        Assert.Contains("the next build will apply it", Outcome(cut), StringComparison.Ordinal);
    }

    /// <summary>
    /// m10's neighbour, and the shortlist half of A31: a shortlist the file holds is offered back as radios
    /// from the record that was WRITTEN, not from the one the page last read, because the offered list was
    /// captured once when the draft was built.
    /// </summary>
    /// <remarks>
    /// <b>THE SHORTLIST IS NOW ALWAYS ONE THE FILE ALREADY HELD, which is what this test had to be rebuilt
    /// around.</b> It used to type candidates into the form and press Save; no control does that since
    /// 2026-12-24, so the save being made here is a bare one over a hand-written entry -- the save C1 is
    /// about. What it still has to prove is the same thing: after a save the draft is rebuilt from the
    /// record that was written, so the shortcuts survive the rebuild rather than vanishing until a reload.
    /// If Build dropped the list, this is where it would show -- the radios would be there before the press
    /// and gone after it.
    /// <para>The decision control itself is always there -- it is how the match is decided at all -- so what
    /// this asserts is the per-candidate SHORTCUTS, which are the part A31 is about. Asserting the fieldset's
    /// absence, as this did while the whole control was gated on an already-saved shortlist, would now pass
    /// for the wrong reason.</para>
    /// </remarks>
    [Fact]
    public async Task CandidatesHeJustSavedAreOfferedAsValuesWithoutWaitingForAReload()
    {
        await using var page = new Page(ShortlistedFightClub(), movies: [Fight, Seven]);
        page.Writes.SetResult(true);
        var cut = page.Open();

        Assert.Single(cut.FindAll("fieldset.record-chooser"));
        Assert.Equal(2, cut.FindAll($"[id^='row-{FightKey}-match-use-']").Count);

        // A real change, so the save writes: identical bytes are deliberately not written, and a bare Save
        // over this record produces exactly those -- which is itself the C1 round trip, asserted on the
        // bytes in FieldDraftTests rather than here.
        Fill(cut, "display-title", "Se7en");
        Press(cut);

        Assert.Equal(2, cut.FindAll($"[id^='row-{FightKey}-match-use-']").Count);
        Assert.NotNull(cut.Find($"[id='row-{FightKey}-match-use-807']"));
        Assert.NotNull(cut.Find($"[id='row-{FightKey}-match-use-808']"));

        // C3: the group still has a radio checked, and it is the one that leaves the match to the build.
        Assert.NotNull(cut.Find($"[id='row-{FightKey}-match-alone']").GetAttribute("checked"));
        Assert.Equal([807, 808], Assert.Single(Assert.Single(Parse(Assert.Single(page.Written)).Films).Records).Candidates!);
    }

    /// <summary>
    /// Try again re-reads the file, which is the one instruction the refused-store and no-store sentences give
    /// him, so the form must show what was just read: a draft built against the previous read would pre-fill
    /// the old file's values over the new file's entry, including the values he has just fixed by hand.
    /// </summary>
    [Fact]
    public async Task AnExplicitReReadDoesNotLeaveThePreFillsOfTheFileBefore()
    {
        await using var page = new Page(store: null);
        var cut = page.Open();

        Decide(cut, "own-id");
        Fill(cut, "tmdb-id", "807");

        cut.Find("button.try-again").Click();
        Page.Toggle(cut, FightKey).Click();

        Assert.Equal("", cut.Find($"[id='row-{FightKey}-tmdb-id']").GetAttribute("value"));
        Assert.NotNull(cut.Find($"[id='row-{FightKey}-match-alone']").GetAttribute("checked"));
        Assert.Null(cut.Find($"[id='row-{FightKey}-match-own-id']").GetAttribute("checked"));
    }

    /// <summary>
    /// Abstaining upstream does not make the save safe, and this is the write hazard on its own. The bundle's
    /// two records both carry the Apple row's own runtime and both of their ids have moved since the build, so
    /// pass 1 misses both, pass 2 abstains because two slots are free, and pass 3 abstains because each record
    /// fits both films. Both rows are then unbound -- a blank form and no badge -- and an unbound row still
    /// carries a key and a position: the key it recomputes for ITSELF, which for a record published at the
    /// row's own runtime is the entry's own key, and position 1. So a save on either row replaced
    /// Records[0] of a bundle it was never bound to, and the page promised the next build would apply it.
    /// </summary>
    [Fact]
    public async Task ASaveOnARowNothingBoundToTheEntryUnderItsKeyWritesNothingAndSaysWhat()
    {
        const string row = "Fight Club / Se7en";
        var first = EditorCatalogTests.Film(701, row, 139, 0.5, "David Fincher");
        var second = EditorCatalogTests.Film(702, row, 139, 0.5, "David Fincher");

        var bundle = new FilmEntry
        {
            IdentityKey = RecordLink.IdentityKeyOf(first),
            Sheet = new SheetEcho(row, "2:19:00", "David Fincher"),
            Note = "Bundle: the sheet row holds both films.",
            Records = [new RecordOverride(TmdbId: 901, Runtime: 139), new RecordOverride(TmdbId: 902, Runtime: 139)],
        };

        // The construction: BOTH published records recompute the entry's own key, because the runtime each
        // record asserts is the Apple row's own and the pipeline publishes the row's title and directors.
        Assert.Equal(bundle.IdentityKey, RecordLink.IdentityKeyOf(second));

        await using var page = new Page(StoreOf(bundle), movies: [first, second]);
        page.Writes.SetResult(true);
        var cut = page.Open(first.K);

        // Unbound, so there is nothing to pre-fill from and no badge: exactly the state in which the old save
        // looked like a first correction of a fresh row.
        Assert.Equal("", cut.Find($"[id='row-{first.K}-tmdb-id']").GetAttribute("value"));

        Decide(cut, "own-id", key: first.K);
        Fill(cut, "tmdb-id", "550", key: first.K);
        Press(cut);

        Assert.Empty(page.Written);

        // Named, and with something he can do about it: a correction that cannot be represented is reported,
        // never guessed at.
        var said = Outcome(cut);
        Assert.Contains(bundle.IdentityKey, said, StringComparison.Ordinal);
        Assert.Contains(RecordStoreReader.DefaultFileName, said, StringComparison.Ordinal);
        Assert.DoesNotContain("Saved", said, StringComparison.Ordinal);
    }

    /// <summary>
    /// m2. Under StoreReading.NotRead the comparison this save makes is against an EMPTY in-memory store and
    /// not against the file: the script answers null both for a file that is not there and for one it could
    /// not read, and cannot tell them apart. So "the record store already says exactly what this save would
    /// have written" is the stronger claim this page's own no-store sentence refuses to make, and "the version
    /// before your last save is untouched" asserts a version that may not exist at all.
    /// </summary>
    [Fact]
    public async Task NothingToSaveClaimsNothingAboutAFileNobodyRead()
    {
        await using (var fresh = new Page(store: null))
        {
            fresh.Writes.SetResult(true);
            var cut = fresh.Open();

            Press(cut);

            Assert.Empty(fresh.Written);
            var said = Outcome(cut);
            Assert.Equal(MovieEditor.NothingToSaveUnreadSentence, said);
            Assert.DoesNotContain("already says", said, StringComparison.Ordinal);
            Assert.DoesNotContain("previous version", said, StringComparison.Ordinal);
            Assert.DoesNotContain(".bak", said, StringComparison.Ordinal);
            Assert.Contains("not the file, which was not read", said, StringComparison.Ordinal);
            Assert.DoesNotContain("no corrections", said, StringComparison.OrdinalIgnoreCase);
        }

        // And the stronger sentence still belongs to the one state that earns it.
        await using (var read = new Page(StoreOf()))
        {
            read.Writes.SetResult(true);
            var cut = read.Open();

            Press(cut);

            Assert.Equal(MovieEditor.NothingToSaveSentence, Outcome(cut));
        }
    }

    /// <summary>
    /// m7, and the third half of A47. Closing the row takes the outcome off the SCREEN, which is why the page
    /// clears it there -- but a sentence raised assertively is not on the screen at all: it stands in a region
    /// that outlives the row, the page and the navigation, so closing the row left "the file was not written"
    /// readable in browse mode with nothing on screen to match it. Whoever puts a statement up takes it down.
    /// </summary>
    [Fact]
    public async Task ClosingTheRowTakesDownTheSentenceThisPageRaisedAssertively()
    {
        await using var page = new Page();
        page.Writes.SetResult(false);
        page.Context.JSInterop
            .SetupVoid("Blazor._internal.domWrapper.focus", _ => true)
            .SetException(new JSException("the element has gone"));
        var cut = page.Open();

        Decide(cut, "own-id");
        Fill(cut, "tmdb-id", "807");
        Press(cut);

        Assert.Contains("was not written", Assert.Single(page.Region.Alerted), StringComparison.Ordinal);

        cut.Find("button.worklist-close").Click();

        Assert.Equal("", page.Region.Alerted[^1]);

        // And nothing is written to a region this page now holds nothing in: reopening the row has no standing
        // statement to take down.
        var raised = page.Region.Alerted.Count;
        Page.Toggle(cut, FightKey).Click();

        Assert.Equal(raised, page.Region.Alerted.Count);
    }

    /// <summary>
    /// The guard in Place must stay the FIRST thing the method does, and nothing in the suite failed when it
    /// was moved below the removal arm. This is the construction that makes the ordering load-bearing: one
    /// single-record entry, the row whose published key still finds it bound by pass 1, and a SECOND published
    /// record of a row that hashes to the same identity key -- the same film bought twice, the second copy
    /// published unmatched because the last build's conflict rule rejected it for an id it did not speak for.
    /// That row carries the entry's key and position 1, pass 2 finds no free slot, and its form opens blank.
    /// With the guard below the removal arm a bare Save on it reaches draft.Without(key) and DELETES the
    /// entry outright, note and all, reporting a removal success.
    /// </summary>
    [Fact]
    public async Task ABareSaveOnARowNothingBoundIsRefusedRatherThanRemovingTheEntryUnderItsKey()
    {
        var rejected = EditorCatalogTests.Film(0, "Fight Club", 139, 0, "David Fincher");
        var key = RecordLink.IdentityKeyOf(Fight);

        // The construction: both rows compute the same key for themselves, and only one of them publishes the
        // key the entry's single record will publish.
        Assert.Equal(key, RecordLink.IdentityKeyOf(rejected));

        var held = new FilmEntry
        {
            IdentityKey = key,
            Sheet = new SheetEcho("Fight Club", "2:19:00", "David Fincher"),
            Note = "The second copy is the extended cut.",
            Records = [new RecordOverride(TmdbId: 550, Runtime: 139)],
        };

        await using var page = new Page(StoreOf(held), movies: [Fight, rejected]);
        page.Writes.SetResult(true);
        var cut = page.Open(rejected.K);

        // Bound to nothing, so there is nothing to pre-fill and nothing this save can place.
        Assert.Equal("", cut.Find($"[id='row-{rejected.K}-tmdb-id']").GetAttribute("value"));

        Press(cut);

        Assert.Empty(page.Written);
        Assert.Equal(MovieEditor.NotRepresentableSentence(key, expanded: false), Outcome(cut));

        // And the correction it would have deleted is still there, which the other row still shows.
        cut.Find("button.worklist-close").Click();
        Page.Toggle(cut, FightKey).Click();
        Assert.Equal("550", cut.Find($"[id='row-{FightKey}-tmdb-id']").GetAttribute("value"));
    }

    /// <summary>
    /// I2. The unread sentence was false in a state a fresh clone reaches in two presses. Nothing in a
    /// successful save changes EditorState.Store -- Rebadge returns the draft and the rows -- so after one
    /// successful write on a clone whose store file does not exist yet, a second press still reports the
    /// unread outcome: "this record has no corrections to write" (they are in the draft the comparison was
    /// made against) and "no record store was read to compare it against ... try again once the repository
    /// folder is available to this page" (the folder plainly works, a write to it has just succeeded).
    /// </summary>
    [Fact]
    public async Task TheUnreadNothingToSaveSentenceDoesNotDenyTheCorrectionsOrTheFolderThatJustWorked()
    {
        await using var page = new Page(store: null);
        page.Writes.SetResult(true);
        var cut = page.Open();

        Decide(cut, "own-id");
        Fill(cut, "tmdb-id", "807");
        Press(cut);

        Assert.StartsWith("Saved.", Outcome(cut), StringComparison.Ordinal);

        Press(cut);

        var said = Outcome(cut);
        Assert.Single(page.Written);
        Assert.Equal(MovieEditor.NothingToSaveUnreadSentence, said);

        // What it may not claim: that there is nothing to write, that the folder is unavailable, or anything
        // at all about a previous version of a file this page has not read.
        Assert.DoesNotContain("no corrections", said, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("repository folder is available", said, StringComparison.Ordinal);
        Assert.DoesNotContain("previous version", said, StringComparison.Ordinal);
        Assert.DoesNotContain(".bak", said, StringComparison.Ordinal);

        // What it says instead: what the comparison was actually against.
        Assert.Contains("this page", said, StringComparison.Ordinal);
        Assert.NotEqual(MovieEditor.NothingToSaveSentence, said);
    }

    /// <summary>
    /// I4. A runtime-only correction, one build later. MoviePipeline publishes over?.Runtime ?? sheetRuntime
    /// and Apply never touches Rt, so after a build the catalog's own Rt IS the owner's corrected runtime --
    /// and both halves of the M3 judgment then read his correction as the value the save supplies for him: the
    /// box opens clear, the record is judged to override nothing, and a bare Save DELETES the entry and says
    /// the next build will publish the record as the sheet has it. The discriminator is the entry's own echo,
    /// which EchoOf wrote once from the then-published minutes and which Place never rewrites.
    /// </summary>
    [Fact]
    public async Task ARuntimeOnlyCorrectionSurvivesABareSaveAfterTheBuildHasPublishedIt()
    {
        // The row as the NEXT build publishes it: 119 minutes, which is the correction itself.
        var rebuilt = EditorCatalogTests.Film(550, "Fight Club", 119, 0.5, "David Fincher");
        var held = new FilmEntry
        {
            // Hashed when the row published 139, which is what the echo beside it still says.
            IdentityKey = RecordLink.IdentityKeyOf(Fight),
            Sheet = new SheetEcho("Fight Club", "2:19:00", "David Fincher"),
            Note = "The disc runs shorter than the Apple entry.",
            Records = [new RecordOverride(TmdbId: 550, Runtime: 119)],
        };

        await using var page = new Page(StoreOf(held), movies: [rebuilt]);
        page.Writes.SetResult(true);
        var cut = page.Open(rebuilt.K);

        // Reopening shows the correction he made, not a clear box (A31).
        // The VALUE is the whole of it now, as the sibling test above records: a box holding 119 IS the
        // override, and the box it used to be asserted beside is gone.
        Assert.Equal("119", cut.Find($"[id='row-{rebuilt.K}-runtime']").GetAttribute("value"));
        Assert.Empty(cut.FindAll($"[id='row-{rebuilt.K}-runtime-override']"));

        Press(cut);

        // Nothing to write, because the file already says it -- and emphatically not a removal.
        Assert.Empty(page.Written);
        Assert.Equal(MovieEditor.NothingToSaveSentence, Outcome(cut));

        // The step shorter: leaving the match to the build must not take the runtime with it.
        Decide(cut, "alone", key: rebuilt.K);
        Press(cut);

        var film = Assert.Single(Parse(Assert.Single(page.Written)).Films);
        var record = Assert.Single(film.Records);
        Assert.Null(record.TmdbId);
        Assert.Equal(119, record.Runtime);
        Assert.Equal(held.Note, film.Note);
    }

    // ============================================================ the remembered folder

    private static string FolderName(IRenderedComponent<MovieEditor> cut) =>
        cut.Find("fluent-button.record-folder").TextContent.Trim();

    private static string Grant(IRenderedComponent<MovieEditor> cut, string key = FightKey) =>
        cut.Find($"[id='row-{key}-grant']").TextContent;

    /// <summary>
    /// A folder this browser remembers is RENEWED rather than picked again, and the control says which of the
    /// two it will do.
    /// </summary>
    /// <remarks>
    /// <b>This is the state every session after the first starts in.</b> A browser keeps the directory handle
    /// and not the permission, so the load's query-only status() answers null while the handle is still
    /// there. Walking the picker back to the same folder was the only way back, every time.
    /// </remarks>
    [Fact]
    public async Task AFolderThisBrowserRemembersIsRenewedRatherThanPickedAgain()
    {
        await using var page = new Page(store: null, folder: null);
        page.Module.Setup<string?>("remembered").SetResult("MovieLibrary");
        page.Module.Setup<string?>("reconfirm").SetResult("MovieLibrary");
        var cut = page.Open();

        Assert.Equal(RecordForm.RenewFolderName("MovieLibrary"), FolderName(cut));
        Assert.Equal(RecordForm.RenewableFolderSentence("MovieLibrary"), Grant(cut));
        Assert.Equal("true", cut.Find("fluent-button.record-save").GetAttribute("aria-disabled"));

        // And the page's own sentence sends him to that control by the name it is actually wearing.
        Assert.Equal(MovieEditor.NoStoreReadRenewable("MovieLibrary"), cut.Find("div.catalog-state p").TextContent);

        cut.Find("fluent-button.record-folder").Click();

        // The renewal was asked for and the picker was NOT opened: one browser prompt over a folder he has
        // already chosen, and no file dialog to walk.
        Assert.Contains(page.Module.Invocations, i => i.Identifier == "reconfirm");
        Assert.DoesNotContain(page.Module.Invocations, i => i.Identifier == "grant");

        Assert.Equal("Saving to: MovieLibrary", Grant(cut));
        Assert.Null(cut.Find("fluent-button.record-save").GetAttribute("aria-disabled"));

        // The offer is spent, so the control is the picker's again -- which is the name the refusal message
        // for a lapsed permission points at.
        Assert.Equal(RecordForm.ChooseFolderName, FolderName(cut));
    }

    /// <summary>
    /// A renewal the browser refuses withdraws the offer, says so, and leaves the picker named on the
    /// control.
    /// </summary>
    /// <remarks>
    /// A54's failure mode for this half: a prompt he dismissed that says nothing leaves the page looking
    /// unchanged. The sentence may not say "press it again" either, because by the time it is read the
    /// control has changed its own name.
    /// </remarks>
    [Fact]
    public async Task ARefusedRenewalSaysSoAndLeavesThePickerNamedOnTheControl()
    {
        await using var page = new Page(store: null, folder: null);
        page.Module.Setup<string?>("remembered").SetResult("MovieLibrary");
        page.Module.Setup<string?>("reconfirm").SetResult(null);
        var cut = page.Open();

        cut.Find("fluent-button.record-folder").Click();

        Assert.Equal(MovieEditor.RenewalRefusedSentence, Outcome(cut));
        Assert.Equal(RecordForm.ChooseFolderName, FolderName(cut));
        Assert.Equal(RecordForm.NoFolderSentence, Grant(cut));
        Assert.Equal("true", cut.Find("fluent-button.record-save").GetAttribute("aria-disabled"));
    }

    /// <summary>
    /// Nothing is remembered: the control is the picker's, and the page's sentence names that one.
    /// </summary>
    [Fact]
    public async Task WithNothingRememberedTheControlIsThePickersAndTheSentenceNamesIt()
    {
        await using var page = new Page(store: null, folder: null);
        var cut = page.Open();

        Assert.Equal(RecordForm.ChooseFolderName, FolderName(cut));
        Assert.Equal(RecordForm.NoFolderSentence, Grant(cut));
        Assert.Equal(
            MovieEditor.NoStoreReadNoFolderSentence, cut.Find("div.catalog-state p").TextContent);
    }

    /// <summary>
    /// The grant READS the store it was granted for, so the corrections already in the file appear in the
    /// form he is standing in without a second press.
    /// </summary>
    /// <remarks>
    /// <b>This is the one he asked for.</b> Every session starts in <c>StoreReading.NotRead</c>, so a row
    /// opened before the folder is granted builds its draft from no entry at all: the saved id, title and
    /// year are not in it, and correcting one field meant typing the others back in. The read was the Try
    /// again control's, two presses away and at the top of a page he had scrolled down from.
    /// <para>
    /// The row stays OPEN across the read, which is what makes the values arrive where he is looking: the
    /// form is keyed on the published record's key and the catalog behind it did not change.
    /// </para>
    /// </remarks>
    [Fact]
    public async Task TheGrantReadsTheStoreItWasGrantedForAndTheValuesArriveInTheOpenForm()
    {
        var corrected = new FilmEntry
        {
            IdentityKey = RecordLink.IdentityKeyOf(Fight),
            Sheet = new SheetEcho("Fight Club", "2:19:00", "David Fincher"),
            Records = [new RecordOverride(TmdbId: 807, Runtime: 139)],
        };

        await using var page = new Page(store: null, folder: null, runtime: new Lapsed(StoreOf(corrected)));
        var cut = page.Open();

        // Nothing was read, so the form shows no correction at all: this is the state he was typing around.
        Assert.Equal("", cut.Find($"[id='row-{FightKey}-tmdb-id']").GetAttribute("value"));
        Assert.NotNull(cut.Find($"[id='row-{FightKey}-match-alone']").GetAttribute("checked"));
        Assert.Null(cut.Find($"[id='row-{FightKey}-match-own-id']").GetAttribute("checked"));

        cut.Find("fluent-button.record-folder").Click();

        // One press, and the saved id is in the box with the id decision checked.
        cut.WaitForAssertion(() =>
            Assert.Equal("807", cut.Find($"[id='row-{FightKey}-tmdb-id']").GetAttribute("value")));

        Assert.NotNull(cut.Find($"[id='row-{FightKey}-match-own-id']").GetAttribute("checked"));
        Assert.Equal("Saving to: MovieLibrary", Grant(cut));
        Assert.Null(cut.Find("fluent-button.record-save").GetAttribute("aria-disabled"));

        // The store was read, so the page's sentence is the library's own again rather than a warning.
        Assert.DoesNotContain(
            "No record store was read", cut.Find("div.catalog-state p").TextContent, StringComparison.Ordinal);
    }

    /// <summary>
    /// A draft he has typed into is NOT rebuilt by the read, because rebuilding it would throw the typing
    /// away.
    /// </summary>
    /// <remarks>
    /// The read replaces every draft with one built from the file, which is the point of it where nothing has
    /// been touched and a silent loss where something has: what he typed is on this screen and nowhere else.
    /// Try again charges a deliberate press for exactly that trade and says so; a folder grant may not make
    /// it on his behalf. The file's values are then one press away, by the control that has always been for
    /// it.
    /// </remarks>
    [Fact]
    public async Task AGrantDoesNotRebuildADraftHeHasTypedInto()
    {
        var corrected = new FilmEntry
        {
            IdentityKey = RecordLink.IdentityKeyOf(Fight),
            Records = [new RecordOverride(TmdbId: 807, Runtime: 139)],
        };

        await using var page = new Page(store: null, folder: null, runtime: new Lapsed(StoreOf(corrected)));
        var cut = page.Open();

        Fill(cut, "display-title", "Fight Club (1999)");

        cut.Find("fluent-button.record-folder").Click();

        // His own words, kept.
        Assert.Equal("Fight Club (1999)", cut.Find($"[id='row-{FightKey}-display-title']").GetAttribute("value"));

        // And the file's id is NOT in the box, because reading it in would have taken them.
        Assert.Equal("", cut.Find($"[id='row-{FightKey}-tmdb-id']").GetAttribute("value"));

        // The folder is granted all the same, so the save he was heading for is available.
        Assert.Equal("Saving to: MovieLibrary", Grant(cut));
        Assert.Null(cut.Find("fluent-button.record-save").GetAttribute("aria-disabled"));
    }

    /// <summary>
    /// And the grant SURVIVES the read, whatever the next status() says.
    /// </summary>
    /// <remarks>
    /// The read asks the browser for the folder again. Anything that answers null there would undo the grant
    /// the press had just produced -- disabling the save control, re-offering the renewal, and leaving the
    /// values it had just read on a page that says it cannot write.
    /// </remarks>
    [Fact]
    public async Task AStatusThatDoesNotKeepUpWithTheGrantDoesNotUndoIt()
    {
        var corrected = new FilmEntry
        {
            IdentityKey = RecordLink.IdentityKeyOf(Fight),
            Records = [new RecordOverride(TmdbId: 807, Runtime: 139)],
        };

        await using var page = new Page(
            store: null, folder: null, runtime: new Lapsed(StoreOf(corrected), keepsUp: false));

        var cut = page.Open();
        cut.Find("fluent-button.record-folder").Click();

        cut.WaitForAssertion(() =>
            Assert.Equal("807", cut.Find($"[id='row-{FightKey}-tmdb-id']").GetAttribute("value")));

        Assert.Equal("Saving to: MovieLibrary", Grant(cut));
        Assert.Equal(RecordForm.ChooseFolderName, FolderName(cut));
        Assert.Null(cut.Find("fluent-button.record-save").GetAttribute("aria-disabled"));
    }

    /// <summary>
    /// A runtime standing in for the whole module protocol, because ONE call has to answer differently after
    /// the grant: readText is null while no permission stands and the file's text once one does, which is
    /// exactly what the first press of a session changes and what a one-result handler cannot express.
    /// </summary>
    /// <param name="keepsUp">
    /// Whether status() reports the folder after the renewal. False is the browser that grants and then
    /// answers no folder on the next query -- a real shape, since the page re-reads through status() and a
    /// permission can lapse between two calls.
    /// </param>
    private sealed class Lapsed(string text, bool keepsUp = true) : IJSRuntime, IJSObjectReference
    {
        private bool granted;

        public List<string> Calls { get; } = [];

        public ValueTask<TValue> InvokeAsync<TValue>(string identifier, object?[]? args)
        {
            Calls.Add(identifier);

            object? answer = identifier switch
            {
                "import" => this,
                "supported" => true,

                // The handle is kept and the permission is not, which is every session after the first.
                "status" => granted && keepsUp ? "MovieLibrary" : null,
                "remembered" => "MovieLibrary",
                "reconfirm" => Renew(),
                "readText" => granted ? text : null,
                "writeText" => true,
                _ => null,
            };

            return new ValueTask<TValue>(answer is TValue value ? value : default!);
        }

        public ValueTask<TValue> InvokeAsync<TValue>(
            string identifier, CancellationToken cancellationToken, object?[]? args) =>
            InvokeAsync<TValue>(identifier, args);

        public ValueTask DisposeAsync() => ValueTask.CompletedTask;

        public void Lapse() => granted = false;

        private string Renew()
        {
            granted = true;
            return "MovieLibrary";
        }
    }

    // ============================================================ a change of page

    /// <summary>
    /// A context registered through the product's own <c>AddMovieEditor</c>, because what these tests hold is
    /// a lifetime: <see cref="EditorPage.Register"/> states its own, so a test built on it would still pass
    /// after the product's changed.
    /// </summary>
    private static BunitContext Session(
        IJSRuntime? runtime = null, string? store = null, ICatalogSource? source = null)
    {
        var context = new BunitContext();
        EditorPage.ScriptFolder(context, storeText: store);
        context.Services.AddSingleton(EditorPage.Environment());
        context.Services.AddSingleton<TimeProvider>(new ManualTimeProvider());
        context.Services.AddMovieEditor<EditorShellTests.EmptySource, EditorShellTests.SilentRegion>();
        context.Services.AddSingleton<ICatalogSource>(source ?? new Source([Fight], fixtures: false));
        if (runtime is not null) context.Services.AddScoped(_ => new LocalDirectory(runtime));
        return context;
    }

    private static IRenderedComponent<MovieEditor> OpenIn(BunitContext context)
    {
        var cut = EditorPage.Render(context);
        cut.WaitForState(() => cut.FindAll("ul.worklist").Count == 1);
        Page.Toggle(cut, FightKey).Click();
        return cut;
    }

    /// <summary>Destroys the page, shows the TV page, destroys that and opens the films again.</summary>
    private static async Task<IRenderedComponent<MovieEditor>> LeaveAndReturn(BunitContext context)
    {
        await context.DisposeComponentsAsync();
        context.Render<TvEditor>();
        await context.DisposeComponentsAsync();
        return OpenIn(context);
    }

    private static string? Box(IRenderedComponent<MovieEditor> cut, string slug) =>
        cut.Find($"[id='row-{FightKey}-{slug}']").GetAttribute("value");

    private static FilmEntry SavedId => new()
    {
        IdentityKey = RecordLink.IdentityKeyOf(Fight),
        Sheet = new SheetEcho("Fight Club", "2:19:00", "David Fincher"),
        Records = [new RecordOverride(TmdbId: 807, Runtime: 139)],
    };

    /// <summary>
    /// The store holds a record for the row, so the return reads it again and has to find it unchanged: a
    /// comparison that called every re-read a change would pass with no entry in the file and fail here.
    /// </summary>
    [Fact]
    public async Task TypingSurvivesALeaveAndReturnBecauseTheDraftsOutliveThePage()
    {
        await using var context = Session(store: StoreOf(SavedId));
        var cut = OpenIn(context);
        Fill(cut, "runtime", "141");

        cut = await LeaveAndReturn(context);

        Assert.Equal("141", Box(cut, "runtime"));
    }

    /// <summary>
    /// A folder granted on another page lets the return read a file the first visit could not. A draft built
    /// from no file, left in place, would show a blank form over the saved id and a save would remove it.
    /// </summary>
    [Fact]
    public async Task AReturnThatReadsARecordTheDraftWasNotBuiltFromShowsTheRecord()
    {
        var folder = new Lapsed(StoreOf(SavedId));
        await using var context = Session(folder);
        var cut = OpenIn(context);
        Fill(cut, "display-title", "Fight Club (1999)");

        await context.Services.GetRequiredService<LocalDirectory>().ReconfirmAsync();
        cut = await LeaveAndReturn(context);

        Assert.Equal("807", Box(cut, "tmdb-id"));
        Assert.Equal("", Box(cut, "display-title"));
    }

    /// <summary>A return that reads nothing has nothing to hold the drafts against, so they stay.</summary>
    [Fact]
    public async Task AReturnThatCanNoLongerReadTheStoreKeepsTheTyping()
    {
        var folder = new Lapsed(StoreOf(SavedId));
        await using var context = Session(folder);
        await context.Services.GetRequiredService<LocalDirectory>().ReconfirmAsync();
        var cut = OpenIn(context);
        Fill(cut, "display-title", "Fight Club (1999)");

        folder.Lapse();
        cut = await LeaveAndReturn(context);

        Assert.Equal("Fight Club (1999)", Box(cut, "display-title"));
    }

    private static string Paragraph(IRenderedComponent<MovieEditor> cut) =>
        cut.Find(".catalog-state p").TextContent.Trim();

    private static int FocusMoves(BunitContext context) =>
        context.JSInterop.Invocations.Count(i => i.Identifier == "movieLibrary.focusIfUnmoved");

    /// <summary>
    /// The sentence is a literal here so that a change of wording is a decision. The focus move is asserted
    /// with it, because a store that was read is otherwise no reason to move, and text nothing moves to is
    /// not heard.
    /// </summary>
    [Fact]
    public async Task AReturnThatDropsTypingSaysSo()
    {
        var folder = new Lapsed(StoreOf(SavedId));
        await using var context = Session(folder);
        var cut = OpenIn(context);
        Fill(cut, "display-title", "Fight Club (1999)");

        await context.Services.GetRequiredService<LocalDirectory>().ReconfirmAsync();
        var moves = FocusMoves(context);
        cut = await LeaveAndReturn(context);

        Assert.Equal(
            "Your typing for at least one movie was not kept, because the record store now says something "
            + "different for it. Check that movie's record and type the change again. The library holds 1 records.",
            Paragraph(cut));
        Assert.Equal(moves + 1, FocusMoves(context));
    }

    /// <summary>The ordinary return: typing held over a record that reads as it did, so nothing to say.</summary>
    [Fact]
    public async Task AReturnThatDropsNothingSaysNothingAboutTyping()
    {
        await using var context = Session(store: StoreOf(SavedId));
        var cut = OpenIn(context);
        Fill(cut, "runtime", "141");
        var moves = FocusMoves(context);

        cut = await LeaveAndReturn(context);

        Assert.Equal("141", Box(cut, "runtime"));
        Assert.Equal("The library holds 1 records.", Paragraph(cut));
        Assert.Equal(moves, FocusMoves(context));
    }

    /// <summary>A row only opened holds a draft too, and dropping that one loses nothing of his.</summary>
    [Fact]
    public async Task AReturnThatDropsAnUntypedDraftSaysNothingAboutTyping()
    {
        var folder = new Lapsed(StoreOf(SavedId));
        await using var context = Session(folder);
        OpenIn(context);

        await context.Services.GetRequiredService<LocalDirectory>().ReconfirmAsync();
        var cut = await LeaveAndReturn(context);

        Assert.Equal("807", Box(cut, "tmdb-id"));
        Assert.Equal("The library holds 1 records.", Paragraph(cut));
    }

    /// <summary>
    /// A page left while its load is still out must leave the drafts alone, because the sentence that reports
    /// a dropped draft would render nowhere.
    /// </summary>
    /// <remarks>
    /// Observed through the next visit: it can say typing was dropped only if the draft was still held when it
    /// arrived. The page that was left offers nothing to look at, since it has no markup once disposed and this
    /// sentence is never sent to the status region, so a quiet region would pass with or without the guard.
    /// </remarks>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task APageLeftWhileStillLoadingDropsNoTypingSoTheNextVisitCanSayItDid(bool leaves)
    {
        var folder = new Lapsed(StoreOf(SavedId));
        var source = new Source([Fight], fixtures: false);
        await using var context = Session(folder, source: source);
        var cut = OpenIn(context);
        Fill(cut, "display-title", "Fight Club (1999)");
        await context.Services.GetRequiredService<LocalDirectory>().ReconfirmAsync();
        await context.DisposeComponentsAsync();

        var held = source.Held = new();
        var left = EditorPage.Render(context);
        Assert.Equal(MovieEditor.LoadingSentence, Paragraph(left));
        if (leaves) await context.DisposeComponentsAsync();

        // Completed on the renderer's own context, so the left page's load has run to its end before this
        // returns and the next visit cannot overtake it.
        await context.Renderer.Dispatcher.InvokeAsync(() => held.SetResult((CatalogState.Ready, [Fight])));
        source.Held = null;

        // The control, and it waits for nothing: a page still there has dropped the draft by now, so the one
        // that was left had its chance to as well.
        cut = leaves ? OpenIn(context) : left;

        Assert.StartsWith(MovieEditor.TypingDroppedSentence, Paragraph(cut), StringComparison.Ordinal);
    }

    // ============================================================ a save he did not wait for

    /// <summary>A folder whose store reads back what was written to it, with either write held open.</summary>
    private sealed class Disk : IJSRuntime, IJSObjectReference
    {
        public string Store { get; set; } = StoreOf();

        /// <summary>The call to hold, "writeText" or "writePayload", or null.</summary>
        public string? Hold { get; set; }

        public TaskCompletionSource Release { get; private set; } = new();

        public bool StoreFails { get; set; }

        public bool PayloadFails { get; set; }

        public bool Supported { get; set; } = true;

        /// <summary>The folder is there and the file cannot be read.</summary>
        public bool Unreadable { get; set; }

        /// <summary>The folder is remembered and its permission is not held.</summary>
        public bool Lapsed { get; set; }

        public ValueTask<TValue> InvokeAsync<TValue>(string identifier, object?[]? args) =>
            identifier == Hold ? Held<TValue>(identifier, args) : new(Answer<TValue>(identifier, args));

        public ValueTask<TValue> InvokeAsync<TValue>(
            string identifier, CancellationToken cancellationToken, object?[]? args) =>
            InvokeAsync<TValue>(identifier, args);

        public ValueTask DisposeAsync() => ValueTask.CompletedTask;

        private async ValueTask<TValue> Held<TValue>(string identifier, object?[]? args)
        {
            Hold = null;
            await Release.Task;
            Release = new();
            return Answer<TValue>(identifier, args);
        }

        private TValue Answer<TValue>(string identifier, object?[]? args)
        {
            if (identifier == "writeText" && !StoreFails) Store = (string)args![1]!;
            if (identifier == "reconfirm") Lapsed = false;

            object? answer = identifier switch
            {
                "import" => this,
                "supported" => Supported,
                "status" => Supported && !Lapsed ? "MovieLibrary" : null,
                "remembered" or "reconfirm" => Supported ? "MovieLibrary" : null,
                "readText" => Supported && !Unreadable && !Lapsed ? Store : null,
                "writeText" => !StoreFails,
                "writePayload" => !PayloadFails,
                _ => null,
            };

            return answer is TValue value ? value : default!;
        }
    }

    /// <summary>The product's own lifetimes over <paramref name="disk"/>, with a lookup that answers.</summary>
    private static BunitContext SessionOn(Disk disk, ICatalogSource? source = null)
    {
        var context = Session(disk, source: source);
        var tokens = new TokenHolder();
        tokens.Accept(Bearer);
        context.Services.AddScoped(_ => tokens);
        context.Services.AddScoped(_ => new EditorTmdbClient(tokens, new Canned()));
        return context;
    }

    /// <summary>Opens the row, looks up film 550 and presses Save.</summary>
    private static IRenderedComponent<MovieEditor> SaveFightClub(BunitContext context)
    {
        var cut = OpenIn(context);
        Decide(cut, "own-id");
        Fill(cut, "tmdb-id", "550");
        ChooseFightClub(cut);
        Press(cut);
        return cut;
    }

    /// <summary>Completed on the renderer's own context, so the save has run to its end before this returns.</summary>
    private static Task Finish(BunitContext context, Disk disk) =>
        context.Renderer.Dispatcher.InvokeAsync(() => disk.Release.SetResult());

    private static string SavedReport =>
        MovieEditor.Written(RecordStoreReader.DefaultFileName, "MovieLibrary", removed: false, saved: null);

    private const string Holds = "The library holds 1 records.";

    private const string FightName = "Fight Club (1995)";

    [Theory]
    [InlineData("writeText")]
    [InlineData("writePayload")]
    public async Task ASaveHeDidNotWaitForIsReportedSavedOnceAndNotAsLostTyping(string held)
    {
        var disk = new Disk { Hold = held };
        await using var context = SessionOn(disk);
        SaveFightClub(context);
        await context.DisposeComponentsAsync();
        await Finish(context, disk);
        var moves = FocusMoves(context);

        var cut = OpenIn(context);

        Assert.Equal($"{SavedReport}{MovieEditor.DetailsWritten(550)} {Holds}", Paragraph(cut));
        Assert.Equal(moves + 1, FocusMoves(context));
        Assert.Equal("550", Box(cut, "tmdb-id"));

        cut = await LeaveAndReturn(context);

        Assert.Equal(Holds, Paragraph(cut));
    }

    /// <summary>The control: the same save waited for is reported by the row, and the next visit says nothing.</summary>
    [Fact]
    public async Task ASaveHeWaitedForIsNotReportedAgainOnTheNextVisit()
    {
        var disk = new Disk { Hold = "writeText" };
        await using var context = SessionOn(disk);
        var cut = SaveFightClub(context);
        await Finish(context, disk);
        cut.WaitForAssertion(() => Assert.StartsWith(SavedReport, Outcome(cut), StringComparison.Ordinal));

        cut = await LeaveAndReturn(context);

        Assert.Equal(Holds, Paragraph(cut));
    }

    [Fact]
    public async Task ARecordChangedAfterHisSaveStillSaysTypingWasDropped()
    {
        var disk = new Disk { Hold = "writeText" };
        await using var context = SessionOn(disk);
        SaveFightClub(context);
        await context.DisposeComponentsAsync();
        await Finish(context, disk);
        disk.Store = StoreOf(SavedId);

        var cut = OpenIn(context);

        Assert.Equal($"{MovieEditor.TypingDroppedSentence} {Holds}", Paragraph(cut));
        Assert.Equal("807", Box(cut, "tmdb-id"));
    }

    /// <summary>The save kept what was there at the press. What he typed after it is gone, and is said to be.</summary>
    [Fact]
    public async Task TypingAfterThePressIsStillSaidToBeDropped()
    {
        var disk = new Disk { Hold = "writeText" };
        await using var context = SessionOn(disk);
        var saving = SaveFightClub(context);
        Fill(saving, "display-title", "Fight Club (1999)");
        await context.DisposeComponentsAsync();
        await Finish(context, disk);

        var cut = OpenIn(context);

        Assert.Equal(
            $"{SavedReport}{MovieEditor.DetailsWritten(550)} {MovieEditor.TypingDroppedSentence} {Holds}",
            Paragraph(cut));
    }

    [Theory]
    [InlineData("writeText")]
    [InlineData("writePayload")]
    public async Task APayloadThatFailedAfterHeLeftIsSaidWithoutOfferingARetry(string held)
    {
        var disk = new Disk { Hold = held, PayloadFails = true };
        await using var context = SessionOn(disk);
        SaveFightClub(context);
        await context.DisposeComponentsAsync();
        await Finish(context, disk);

        var cut = OpenIn(context);

        Assert.Equal($"{SavedReport} {MovieEditor.LeftDetailsLost(FightName, 550)} {Holds}", Paragraph(cut));

        cut = await LeaveAndReturn(context);

        Assert.Equal(Holds, Paragraph(cut));
    }

    /// <summary>
    /// The store has landed and the payload is still out, so the page he comes back to reads the save's own
    /// change before the save has finished.
    /// </summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AReturnWhileThePayloadIsStillOutSaysSavedAndNotLostTyping(bool payloadFails)
    {
        var disk = new Disk { Hold = "writePayload", PayloadFails = payloadFails };
        await using var context = SessionOn(disk);
        SaveFightClub(context);
        await context.DisposeComponentsAsync();

        var cut = OpenIn(context);

        Assert.Equal($"{SavedReport} {Holds}", Paragraph(cut));

        await context.DisposeComponentsAsync();
        await Finish(context, disk);
        cut = OpenIn(context);

        Assert.Equal(
            payloadFails ? $"{MovieEditor.LeftDetailsLost(FightName, 550)} {Holds}" : Holds, Paragraph(cut));
    }

    /// <summary>The page is still there and reads the file again while its own payload is out.</summary>
    [Fact]
    public async Task TryAgainDuringHisOwnSaveDoesNotReportThatSave()
    {
        var disk = new Disk { Hold = "writePayload", Unreadable = true };
        await using var context = SessionOn(disk);
        var cut = SaveFightClub(context);
        disk.Unreadable = false;

        cut.Find("button.try-again").Click();

        cut.WaitForAssertion(() => Assert.Equal(Holds, Paragraph(cut)));
        await Finish(context, disk);
    }

    /// <summary>The verdict no longer holds and is not said. The failure does, and is.</summary>
    [Fact]
    public async Task APayloadFailureIsSaidThoughTheRecordChangedAgainBeforeHeCameBack()
    {
        var disk = new Disk { Hold = "writeText", PayloadFails = true };
        await using var context = SessionOn(disk);
        SaveFightClub(context);
        await context.DisposeComponentsAsync();
        await Finish(context, disk);
        disk.Store = StoreOf(SavedId);

        var cut = OpenIn(context);

        Assert.Equal(
            $"{MovieEditor.LeftDetailsLost(FightName, 550)} {MovieEditor.TypingDroppedSentence} {Holds}",
            Paragraph(cut));
    }

    [Fact]
    public async Task ASaveAfterTypingWasDroppedTakesThatSentenceDown()
    {
        var folder = new Lapsed(StoreOf(SavedId));
        await using var context = Session(folder);
        var cut = OpenIn(context);
        Fill(cut, "display-title", "Fight Club (1999)");
        await context.Services.GetRequiredService<LocalDirectory>().ReconfirmAsync();
        cut = await LeaveAndReturn(context);
        Assert.StartsWith(MovieEditor.TypingDroppedSentence, Paragraph(cut), StringComparison.Ordinal);

        Fill(cut, "display-title", "Fight Club (1999)");
        Press(cut);

        cut.WaitForAssertion(() => Assert.Equal(Holds, Paragraph(cut)));
    }

    // ---- a film beside the one saved ----

    private const string HoldsTwo = "The library holds 2 records.";

    /// <summary>
    /// Se7en is given the same choice Fight Club was saved with and the file then states it the same way, so
    /// only the key tells his save of one from a change to the other.
    /// </summary>
    [Fact]
    public async Task HisSaveOfOneMovieDoesNotAccountForTheTypingOnAnother()
    {
        var disk = new Disk { Hold = "writeText" };
        await using var context = SessionOn(disk, new Source([Fight, Seven], fixtures: false));
        var cut = SaveFightClub(context);
        Page.Toggle(cut, SevenKey).Click();
        Decide(cut, "own-id", SevenKey);
        Fill(cut, "tmdb-id", "550", SevenKey);
        await context.DisposeComponentsAsync();
        await Finish(context, disk);
        disk.Store = RecordStoreReader.Write(RecordStoreReader.Read(disk.Store, RecordStoreReader.DefaultFileName)
            is var written
                ? written with
                {
                    Films =
                    [
                        .. written.Films,
                        new FilmEntry
                        {
                            IdentityKey = RecordLink.IdentityKeyOf(Seven),
                            Sheet = new SheetEcho("Se7en", "2:07:00", "David Fincher"),
                            Records = [new RecordOverride(TmdbId: 550, Runtime: 127)],
                        },
                    ],
                }
                : written);

        cut = OpenIn(context);

        Assert.Equal(
            $"{SavedReport}{MovieEditor.DetailsWritten(550)} {MovieEditor.TypingDroppedSentence} {HoldsTwo}",
            Paragraph(cut));
    }

    /// <summary>Se7en reads nothing like the save, which is no reason to doubt what was saved to Fight Club.</summary>
    [Fact]
    public async Task HisSaveIsStillReportedWithAnotherMovieInTheList()
    {
        var disk = new Disk { Hold = "writeText" };
        await using var context = SessionOn(disk, new Source([Fight, Seven], fixtures: false));
        SaveFightClub(context);
        await context.DisposeComponentsAsync();
        await Finish(context, disk);

        var cut = OpenIn(context);

        Assert.Equal($"{SavedReport}{MovieEditor.DetailsWritten(550)} {HoldsTwo}", Paragraph(cut));
    }

    [Fact]
    public async Task ASaveThatRemovesACorrectionHeDidNotWaitForIsNotReportedAsLostTyping()
    {
        var disk = new Disk
        {
            Store = StoreOf(SavedId with { Records = [new RecordOverride(Year: 1998, Runtime: 139)] }),
            Hold = "writeText",
        };
        await using var context = SessionOn(disk);
        var cut = OpenIn(context);
        Fill(cut, "year", "");
        Press(cut);
        await context.DisposeComponentsAsync();
        await Finish(context, disk);

        cut = OpenIn(context);

        var removed = MovieEditor.Written(
            RecordStoreReader.DefaultFileName, "MovieLibrary", removed: true, saved: null);
        Assert.Equal($"{removed} {Holds}", Paragraph(cut));
    }

    // ---- a grant after a change of page ----

    private static void GrantFolder(IRenderedComponent<MovieEditor> cut) =>
        cut.Find("fluent-button.record-folder").Click();


    [Fact]
    public async Task AReportThatWaitedForAReadIsSaidWhenAGrantReadsTheFile()
    {
        var disk = new Disk { Hold = "writeText" };
        await using var context = SessionOn(disk);
        SaveFightClub(context);
        await context.DisposeComponentsAsync();
        await Finish(context, disk);
        disk.Lapsed = true;
        var cut = OpenIn(context);
        Assert.DoesNotContain("Saved.", Paragraph(cut), StringComparison.Ordinal);

        var before = OutrightMoves(context).Count;
        var state = cut.Find("p.record-state").GetAttribute("blazor:elementreference");

        GrantFolder(cut);

        cut.WaitForAssertion(() => Assert.Equal(
            $"{SavedReport}{MovieEditor.DetailsWritten(550)} {Holds}", Paragraph(cut)));

        AssertReportedInTheRow(context, cut, before, state, $"{SavedReport}{MovieEditor.DetailsWritten(550)}");

        cut = await LeaveAndReturn(context);

        Assert.Equal(Holds, Paragraph(cut));
    }

    /// <summary>The elements focus was moved to outright, in order.</summary>
    private static List<string> OutrightMoves(BunitContext context) =>
        context.JSInterop.Invocations
            .Where(i => i.Identifier == "Blazor._internal.domWrapper.focus")
            .Select(i => ((ElementReference)i.Arguments[0]!).Id)
            .ToList();

    /// <summary>Typed on Se7en with no file read, then the page is left and the grant is made from Fight Club.</summary>
    private static async Task<IRenderedComponent<MovieEditor>> TypeOnSevenThenReturn(BunitContext context)
    {
        var cut = OpenIn(context);
        Page.Toggle(cut, SevenKey).Click();
        Fill(cut, "display-title", "Seven", SevenKey);
        return await LeaveAndReturn(context);
    }

    [Fact]
    public async Task TypingFromAnEarlierVisitDoesNotStopTheGrantReadingTheFile()
    {
        var folder = new Lapsed(StoreOf(SavedId));
        await using var context = Session(folder, source: new Source([Fight, Seven], fixtures: false));
        var cut = await TypeOnSevenThenReturn(context);

        GrantFolder(cut);

        cut.WaitForAssertion(() => Assert.Equal("807", Box(cut, "tmdb-id")));
        Assert.Equal(HoldsTwo, Paragraph(cut));
        Page.Toggle(cut, SevenKey).Click();
        Assert.Equal("Seven", cut.Find($"[id='row-{SevenKey}-display-title']").GetAttribute("value"));
    }

    [Fact]
    public async Task AGrantThatDropsTypingFromAnEarlierVisitSaysSo()
    {
        var sevens = new FilmEntry
        {
            IdentityKey = RecordLink.IdentityKeyOf(Seven),
            Sheet = new SheetEcho("Se7en", "2:07:00", "David Fincher"),
            Records = [new RecordOverride(TmdbId: 807, Runtime: 127)],
        };
        var folder = new Lapsed(StoreOf(sevens));
        await using var context = Session(folder, source: new Source([Fight, Seven], fixtures: false));
        var cut = await TypeOnSevenThenReturn(context);
        var before = OutrightMoves(context).Count;
        var state = cut.Find("p.record-state").GetAttribute("blazor:elementreference");

        GrantFolder(cut);

        cut.WaitForAssertion(() => Assert.Equal(
            $"{MovieEditor.TypingDroppedSentence} {HoldsTwo}", Paragraph(cut)));
        AssertReportedInTheRow(context, cut, before, state, MovieEditor.TypingDroppedSentence);
    }

    /// <summary>One move, to the open row's outcome container: not to the folder button, and not out of the row.</summary>
    private static void AssertReportedInTheRow(
        BunitContext context, IRenderedComponent<MovieEditor> cut, int movesBefore, string? state, string report)
    {
        cut.WaitForAssertion(() => Assert.Equal(movesBefore + 1, OutrightMoves(context).Count));
        Assert.Equal(report, Outcome(cut));
        Assert.False(string.IsNullOrEmpty(state));
        Assert.Equal(state, OutrightMoves(context)[^1]);
    }

    /// <summary>The row in front of him, typed into on an earlier visit, is replaced by the file and says so.</summary>
    [Fact]
    public async Task AGrantReplacesEarlierTypingInTheOpenRowAndSaysSo()
    {
        var folder = new Lapsed(StoreOf(SavedId));
        await using var context = Session(folder);
        var cut = OpenIn(context);
        Fill(cut, "display-title", "Fight Club (1999)");
        cut = await LeaveAndReturn(context);
        Assert.Equal("Fight Club (1999)", Box(cut, "display-title"));
        var before = OutrightMoves(context).Count;
        var state = cut.Find("p.record-state").GetAttribute("blazor:elementreference");

        GrantFolder(cut);

        cut.WaitForAssertion(() => Assert.Equal("807", Box(cut, "tmdb-id")));
        Assert.Equal("", Box(cut, "display-title"));
        AssertReportedInTheRow(context, cut, before, state, MovieEditor.TypingDroppedSentence);
    }

    [Fact]
    public async Task AGrantWhoseRowHeClosedDoesNotTakeFocusFromWhereHeWent()
    {
        var folder = new Lapsed(StoreOf(SavedId));
        var source = new Source([Fight], fixtures: false);
        await using var context = Session(folder, source: source);
        var cut = OpenIn(context);
        Fill(cut, "display-title", "Fight Club (1999)");
        cut = await LeaveAndReturn(context);
        var before = OutrightMoves(context).Count;
        var unmoved = FocusMoves(context);

        var held = source.Held = new();
        GrantFolder(cut);
        Page.Toggle(cut, FightKey).Click();
        await context.Renderer.Dispatcher.InvokeAsync(() => held.SetResult((CatalogState.Ready, [Fight])));

        cut.WaitForAssertion(() =>
            Assert.StartsWith(MovieEditor.TypingDroppedSentence, Paragraph(cut), StringComparison.Ordinal));
        cut.WaitForAssertion(() => Assert.Equal(unmoved + 1, FocusMoves(context)));
        Assert.Equal(before, OutrightMoves(context).Count);
    }

    /// <summary>
    /// The next page reads the file before the write lands and collects after it has, with the payload still out.
    /// </summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AVisitThatReadTheFileBeforeTheWriteLandedLeavesTheReportForTheNext(bool payloadFails)
    {
        var disk = new Disk { Hold = "writeText", PayloadFails = payloadFails };
        var source = new Source([Fight], fixtures: false);
        await using var context = SessionOn(disk, source);
        SaveFightClub(context);
        await context.DisposeComponentsAsync();

        var held = source.Held = new();
        var early = EditorPage.Render(context);
        disk.Hold = "writePayload";
        await Finish(context, disk);
        await context.Renderer.Dispatcher.InvokeAsync(() => held.SetResult((CatalogState.Ready, [Fight])));
        source.Held = null;
        early.WaitForAssertion(() => Assert.Equal(Holds, Paragraph(early)));
        await Finish(context, disk);
        await context.DisposeComponentsAsync();

        var cut = OpenIn(context);

        Assert.Equal(
            payloadFails
                ? $"{SavedReport} {MovieEditor.LeftDetailsLost(FightName, 550)} {Holds}"
                : $"{SavedReport}{MovieEditor.DetailsWritten(550)} {Holds}",
            Paragraph(cut));
    }

    /// <summary>A save that only adds the runtime to a hand-written record reads the same before and after.</summary>
    [Fact]
    public async Task ASaveThatChangesNothingTheFormShowsIsStillReported()
    {
        var disk = new Disk
        {
            Store = StoreOf(SavedId with { Records = [new RecordOverride(TmdbId: 807)] }),
            Hold = "writeText",
        };
        await using var context = SessionOn(disk);
        var cut = OpenIn(context);
        Press(cut);
        await context.DisposeComponentsAsync();
        await Finish(context, disk);

        cut = OpenIn(context);

        Assert.StartsWith("Saved.", Paragraph(cut), StringComparison.Ordinal);
    }

    [Fact]
    public async Task AShortlistSaveHeDidNotWaitForNamesTheMovie()
    {
        var disk = new Disk { Store = ShortlistedFightClub(), Hold = "writeText" };
        await using var context = SessionOn(disk);
        var cut = OpenIn(context);
        Fill(cut, "display-title", "Fight Club (1999)");
        Press(cut);
        await context.DisposeComponentsAsync();
        await Finish(context, disk);

        cut = OpenIn(context);

        Assert.StartsWith(
            MovieEditor.LeftUndecided(FightName, "Saved. "), Paragraph(cut),
            StringComparison.Ordinal);
    }

    /// <summary>A retry is not offered where the file has moved on and the draft holding the details is dropped.</summary>
    [Fact]
    public async Task AFailedPayloadOnlySaveOffersNoRetryOnceItsDraftIsDropped()
    {
        var disk = new Disk { PayloadFails = true };
        await using var context = SessionOn(disk);
        var first = SaveFightClub(context);
        first.WaitForAssertion(() => Assert.StartsWith("Saved.", Outcome(first), StringComparison.Ordinal));
        disk.Hold = "writePayload";
        Press(first);
        await context.DisposeComponentsAsync();
        await Finish(context, disk);
        disk.Store = StoreOf(SavedId);

        var cut = OpenIn(context);

        Assert.StartsWith($"{MovieEditor.LeftDetailsLost(FightName, 550)} ", Paragraph(cut), StringComparison.Ordinal);
        Assert.DoesNotContain("still held", Paragraph(cut), StringComparison.Ordinal);
    }

    [Fact]
    public async Task TryAgainTakesDownTheReportItWasPressedUnder()
    {
        var disk = new Disk { Hold = "writeText", StoreFails = true };
        await using var context = SessionOn(disk);
        SaveFightClub(context);
        await context.DisposeComponentsAsync();
        await Finish(context, disk);
        disk.Unreadable = true;
        var cut = OpenIn(context);
        Assert.StartsWith("The correction to ", Paragraph(cut), StringComparison.Ordinal);
        disk.Unreadable = false;

        cut.Find("button.try-again").Click();

        cut.WaitForAssertion(() => Assert.Equal(Holds, Paragraph(cut)));
    }

    [Fact]
    public async Task AStoreWriteThatFailedAfterHeLeftIsSaidAndTheRetryTakesItDown()
    {
        var disk = new Disk { Hold = "writeText", StoreFails = true };
        await using var context = SessionOn(disk);
        SaveFightClub(context);
        await context.DisposeComponentsAsync();
        await Finish(context, disk);
        var moves = FocusMoves(context);

        var cut = OpenIn(context);

        Assert.StartsWith(
            $"The correction to {FightName} was not saved. 'record-store.json' was not written and is unchanged.",
            Paragraph(cut), StringComparison.Ordinal);
        Assert.Equal(moves + 1, FocusMoves(context));
        Assert.Equal("550", Box(cut, "tmdb-id"));

        disk.StoreFails = false;
        Press(cut);

        cut.WaitForAssertion(() => Assert.StartsWith("Saved.", Outcome(cut), StringComparison.Ordinal));
        Assert.Equal(Holds, Paragraph(cut));
    }

    [Fact]
    public async Task AStoreWriteThatFailedWhileHeWaitedIsNotReportedAgain()
    {
        var disk = new Disk { Hold = "writeText", StoreFails = true };
        await using var context = SessionOn(disk);
        var cut = SaveFightClub(context);
        await Finish(context, disk);
        cut.WaitForAssertion(() => Assert.Contains("was not written", Outcome(cut), StringComparison.Ordinal));

        cut = await LeaveAndReturn(context);

        Assert.Equal(Holds, Paragraph(cut));
    }

    /// <summary>The store already holds the save, so only the payload is written, and only its failure is news.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task APayloadOnlySaveHeLeftIsReportedOnlyWhenItFailed(bool fails)
    {
        var disk = new Disk { PayloadFails = true };
        await using var context = SessionOn(disk);
        var first = SaveFightClub(context);
        first.WaitForAssertion(() => Assert.StartsWith("Saved.", Outcome(first), StringComparison.Ordinal));
        disk.PayloadFails = fails;
        disk.Hold = "writePayload";
        Press(first);
        await context.DisposeComponentsAsync();
        await Finish(context, disk);

        var cut = OpenIn(context);

        var expected = MovieEditor.LeftRetry(FightName, 550);
        Assert.Equal(fails ? $"{expected} {Holds}" : Holds, Paragraph(cut));
    }

    /// <summary>With no folder API no visit ever reads the file, so the report cannot wait for one.</summary>
    [Fact]
    public async Task ADownloadHeDidNotWaitForIsReported()
    {
        var disk = new Disk { Supported = false, Hold = "download" };
        await using var context = SessionOn(disk);
        SaveFightClub(context);
        await context.DisposeComponentsAsync();
        await Finish(context, disk);

        var cut = OpenIn(context);

        Assert.StartsWith(
            $"{MovieEditor.Downloaded(RecordStoreReader.DefaultFileName)}{MovieEditor.DetailsNotAttempted()} ",
            Paragraph(cut), StringComparison.Ordinal);
    }

    /// <summary>A visit that reads no rows cannot hold the file against the save, so the report waits.</summary>
    [Fact]
    public async Task ASaveReportWaitsForAVisitThatCanReadTheRecords()
    {
        var disk = new Disk { Hold = "writeText" };
        var source = new Source([Fight], fixtures: false);
        await using var context = SessionOn(disk, source);
        SaveFightClub(context);
        await context.DisposeComponentsAsync();
        await Finish(context, disk);

        var held = source.Held = new();
        held.SetResult((CatalogState.Failed, []));
        var cut = EditorPage.Render(context);
        cut.WaitForAssertion(() => Assert.Equal(MovieEditor.CatalogFailedSentence, Paragraph(cut)));

        source.Held = null;
        cut.Find("button.try-again").Click();

        cut.WaitForAssertion(() => Assert.Equal(
            $"{SavedReport}{MovieEditor.DetailsWritten(550)} {Holds}", Paragraph(cut)));
    }

    // ---- Hidden records ----

    [Fact]
    public async Task SavingTheHideBoxBadgesTheRowHiddenFirstInPlaceAndSaysWhatTheBuildWillDo()
    {
        await using var page = new Page(movies: [Fight, Seven]);
        page.Writes.SetResult(true);
        var cut = page.Open();

        cut.Find(".record-hide fluent-checkbox").Change(true);
        Press(cut);

        var badges = Page.Toggle(cut, FightKey).QuerySelectorAll(".worklist-badge").Select(b => b.TextContent).ToList();
        Assert.Equal([Worklist.HiddenBadge, ConfidenceBand.BadgeFor(Confidence.Uncertain)!], badges);

        var said = Outcome(cut);
        Assert.Contains("will leave it out of the published catalog", said, StringComparison.Ordinal);
        Assert.Contains($"keeps its row and its {Worklist.HiddenBadge} badge", said, StringComparison.Ordinal);
        Assert.DoesNotContain("will apply it", said, StringComparison.Ordinal);

        // The row stays in the list and no longer counts as needing attention: Se7en alone does.
        Assert.StartsWith("1 record", cut.Find("p.worklist-counts").TextContent, StringComparison.Ordinal);
        Assert.Contains("Fight Club", cut.FindAll(".worklist-title").Select(t => t.TextContent));
    }

    /// <summary>
    /// The accepted departure from "one consequence per save": a record holding a candidate shortlist AND the
    /// hidden flag. The candidates arm wins the first sentence, and the hidden clause is appended to it; drop
    /// the append and the owner is told only about the shortlist while the record is also leaving the catalog.
    /// </summary>
    /// <remarks>
    /// The shortlist comes from the file, because nothing on the form writes one; the hide box is pressed,
    /// because that box is still there and is now the only checkbox on the form.
    /// </remarks>
    [Fact]
    public async Task ASaveHoldingBothAShortlistAndTheHideFlagSaysBothConsequences()
    {
        await using var page = new Page(ShortlistedFightClub(), movies: [Fight, Seven]);
        page.Writes.SetResult(true);
        var cut = page.Open();

        // The hide box IS the change here, so the bytes differ and the save writes.
        cut.Find(".record-hide fluent-checkbox").Change(true);
        Press(cut);

        var said = Outcome(cut);

        Assert.Contains("as a shortlist and no TMDB id", said, StringComparison.Ordinal);
        Assert.Contains("807, 808", said, StringComparison.Ordinal);
        Assert.Contains("is also hidden", said, StringComparison.Ordinal);
        Assert.Contains($"its {Worklist.HiddenBadge} badge", said, StringComparison.Ordinal);
        Assert.Contains("not counted as needing attention", said, StringComparison.Ordinal);
    }

    [Fact]
    public async Task ClearingTheHideBoxOnAHiddenRowTakesTheBadgeAwayAgain()
    {
        var entry = new FilmEntry
        {
            IdentityKey = new string('f', 40),
            Records = [new RecordOverride(Hidden: true, PublishedKey: FightKey)],
        };

        await using var page = new Page(RecordStoreReader.Write(RecordStore.Empty with { Films = [entry] }), movies: [Fight, Seven]);
        page.Writes.SetResult(true);
        var cut = page.Open();

        Assert.Contains(Worklist.HiddenBadge, Page.Toggle(cut, FightKey).QuerySelectorAll(".worklist-badge").Select(b => b.TextContent));

        cut.Find(".record-hide fluent-checkbox").Change(false);
        Press(cut);

        Assert.DoesNotContain(Worklist.HiddenBadge, Page.Toggle(cut, FightKey).QuerySelectorAll(".worklist-badge").Select(b => b.TextContent));
    }

    // ============================================================ the payload half of the save

    private const string Bearer = "eyJhbGciOiJIUzI1NiJ9.eyJhdWQiOiJ0ZXN0In0.c2ln";

    private const string TwoFilms = """
        {"total_results":2,"results":[
          {"id":550,"title":"Fight Club","release_date":"1999-10-15","original_title":"Fight Club"},
          {"id":807,"title":"Se7en","release_date":"1995-09-22","original_title":"Seven"}]}
        """;

    private const string FightClubDetails = """
        {"id":550,"title":"Fight Club","runtime":139,"vote_average":8.4,"overview":"Insomnia.",
         "genres":[{"id":18,"name":"Drama"}],"credits":{"cast":[{"name":"Brad Pitt","order":0}]}}
        """;

    /// <summary>Answers a search with two films and anything else with Fight Club's details. No network.</summary>
    private sealed class Canned : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct) =>
            Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(request.RequestUri!.AbsolutePath.Contains("/search/", StringComparison.Ordinal)
                    ? TwoFilms
                    : FightClubDetails),
            });
    }

    /// <summary>Like <see cref="Canned"/>, but a details request waits until the test lets it through.</summary>
    private sealed class Gated : HttpMessageHandler
    {
        public TaskCompletionSource Release { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            var search = request.RequestUri!.AbsolutePath.Contains("/search/", StringComparison.Ordinal);
            if (!search) await Release.Task.WaitAsync(ct);
            return new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(search ? TwoFilms : FightClubDetails) };
        }
    }

    /// <summary>Searches, chooses Fight Club (550) and waits until its details are held, which the Save control says.</summary>
    private static void ChooseFightClub(IRenderedComponent<MovieEditor> cut)
    {
        cut.Find("button.record-lookup-search").Click();
        cut.WaitForAssertion(() => Assert.Equal(2, cut.FindAll("fieldset.record-lookup-results input[type=radio]").Count));
        cut.FindAll("fieldset.record-lookup-results input[type=radio]")[0].Change(true);
        cut.WaitForAssertion(() => Assert.NotEmpty(cut.FindAll($"[id='row-{FightKey}-details']")));
    }

    private static string Said(IRenderedComponent<MovieEditor> cut) => Outcome(cut);

    [Fact]
    public async Task ASaveAfterChoosingAResultWritesThePayloadAndSaysSoAfterTheVerdict()
    {
        await using var page = new Page(lookup: true);
        page.Writes.SetResult(true);
        page.PayloadWrites.SetResult(true);
        var cut = page.Open();

        ChooseFightClub(cut);
        Press(cut);

        // The LITERAL path. Against CachePayload.PathFor(550) this held while the payload was being written
        // to a top-level movies/ that no build reads.
        Assert.Equal(["enrich-cache/movies/550.json"], page.PayloadPaths);
        var held = JsonSerializer.Deserialize<StoredMovie>(Assert.Single(page.PayloadTexts), CachePayload.Options);
        Assert.Equal(550, held?.Movie?.Id);
        Assert.Equal("Insomnia.", held?.Movie?.Overview);

        var said = Said(cut);
        Assert.StartsWith("Saved.", said, StringComparison.Ordinal);
        Assert.EndsWith(MovieEditor.DetailsWritten(550), said, StringComparison.Ordinal);
        Assert.Contains("the next build will apply it", said, StringComparison.Ordinal);
        Assert.DoesNotContain("but", said.Split(' ', StringSplitOptions.RemoveEmptyEntries), StringComparer.OrdinalIgnoreCase);
    }

    /// <summary>
    /// ONE report per press. The cache result is a clause of the one sentence, never a second announcement:
    /// one outcome paragraph, and nothing written to either region by this page.
    /// </summary>
    [Fact]
    public async Task TheCacheResultIsPartOfTheOneReportAndNeverASecondOne()
    {
        await using var page = new Page(lookup: true);
        page.Writes.SetResult(true);
        page.PayloadWrites.SetResult(true);
        var cut = page.Open();

        ChooseFightClub(cut);
        Press(cut);

        Assert.Single(cut.FindAll("p.record-state"));
        Assert.Empty(page.Region.Said);
        Assert.Empty(page.Region.Alerted);
    }

    /// <summary>The store is the correction; the payload is a request saved on the next build, and so comes second.</summary>
    [Fact]
    public async Task ThePayloadIsWrittenAfterTheStoreAndNeverBefore()
    {
        await using var page = new Page(lookup: true);
        page.Writes.SetResult(true);
        page.PayloadWrites.SetResult(true);
        var cut = page.Open();

        ChooseFightClub(cut);
        Press(cut);

        var order = page.Module.Invocations
            .Where(i => i.Identifier is "writeText" or "writePayload")
            .Select(i => i.Identifier)
            .ToList();
        Assert.Equal(["writeText", "writePayload"], order);
    }

    /// <summary>
    /// A payload write that fails leaves the correction saved and says both, in that order. The failure must
    /// not reach the method's own catch, whose message would REPLACE the verdict.
    /// </summary>
    [Fact]
    public async Task AFailedPayloadWriteLeavesTheStoreSavedAndAppendsTheFailureClause()
    {
        await using var page = new Page(lookup: true);
        page.Writes.SetResult(true);
        page.PayloadWrites.SetResult(false);
        var cut = page.Open();

        ChooseFightClub(cut);
        Press(cut);

        Assert.Single(page.Written);
        var said = Said(cut);
        Assert.StartsWith("Saved.", said, StringComparison.Ordinal);
        Assert.EndsWith(MovieEditor.DetailsNotWritten(550), said, StringComparison.Ordinal);
        Assert.DoesNotContain("but", said.Split(' ', StringSplitOptions.RemoveEmptyEntries), StringComparer.OrdinalIgnoreCase);
        Assert.Empty(page.Region.Alerted);
    }

    [Fact]
    public async Task ASaveWithNoDetailsHeldSaysNothingAboutThem()
    {
        await using var page = new Page();
        page.Writes.SetResult(true);
        var cut = page.Open();

        Decide(cut, "own-id");
        Fill(cut, "tmdb-id", "807");
        Press(cut);

        Assert.Empty(page.PayloadPaths);
        Assert.Empty(cut.FindAll($"[id='row-{FightKey}-details']"));

        // THE WHOLE WORD, not "TMDB details": no verdict says "details" and all four payload arms do, so this
        // fails for any arm that speaks here. Pinned on "TMDB details" it passed while the mismatch arm fired
        // on EVERY save with no payload held, because that sentence never puts those two words together.
        Assert.DoesNotContain("details", Said(cut), StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// THE ONE THAT MATTERS. Typing in the id box does not clear the held payload, so 550's details can sit on
    /// a draft that saves 807. Nothing is written for 807, the correction still saves, and the save SAYS so:
    /// silence here would contradict the panel, which still reads that 550's details were fetched.
    /// </summary>
    [Fact]
    public async Task DetailsHeldForAnotherFilmThanTheOneSavedAreNeverWritten()
    {
        await using var page = new Page(lookup: true);
        page.Writes.SetResult(true);
        page.PayloadWrites.SetResult(true);
        var cut = page.Open();

        ChooseFightClub(cut);
        Fill(cut, "tmdb-id", "807");
        Press(cut);

        Assert.Empty(page.PayloadPaths);
        var film = Assert.Single(Parse(Assert.Single(page.Written)).Films);
        Assert.Equal(807, Assert.Single(film.Records).TmdbId);
        var said = Said(cut);
        Assert.StartsWith("Saved.", said, StringComparison.Ordinal);
        Assert.Empty(cut.FindAll($"[id='row-{FightKey}-details']"));

        // It SAYS so rather than going quiet. Silence is what misleads here: the panel still reads "Fetched
        // TMDB's details for id 550." because typing in the id box never clears it, so he would hold evidence
        // the payload was fetched and no statement that it went unused. Pinned on the clause that carries the
        // reason -- Contains("were not saved") would pass against DetailsNotWritten too.
        Assert.Contains("no longer names that id", said, StringComparison.Ordinal);
        Assert.Equal(MovieEditor.DetailsForAnotherFilm(550), said[said.IndexOf(" The details fetched", StringComparison.Ordinal)..]);
    }

    /// <summary>
    /// The arm fires on the DOWNLOAD route too, which is why it carries no restatement of the verdict: there
    /// the message begins by saying nothing was written to the repository folder, so "your correction was
    /// saved" would have been false.
    /// </summary>
    [Fact]
    public async Task TheDownloadRouteAlsoSaysDetailsHeldForAnotherFilmWereNotSaved()
    {
        await using var page = new Page(supported: false, folder: null, lookup: true);
        var cut = page.Open();

        ChooseFightClub(cut);
        Fill(cut, "tmdb-id", "807");
        Press(cut);

        Assert.Empty(page.PayloadPaths);
        Assert.Contains("no longer names that id", Said(cut), StringComparison.Ordinal);
    }

    [Fact]
    public async Task TheDownloadRouteSaysTheDetailsWereNotAttempted()
    {
        await using var page = new Page(supported: false, folder: null, lookup: true);
        var cut = page.Open();

        ChooseFightClub(cut);
        Press(cut);

        Assert.Empty(page.PayloadPaths);
        Assert.Equal(1, page.Downloads);
        var said = Said(cut);
        Assert.StartsWith(MovieEditor.Downloaded(RecordStoreReader.DefaultFileName), said, StringComparison.Ordinal);
        Assert.EndsWith(MovieEditor.DetailsNotAttempted(), said, StringComparison.Ordinal);
    }

    [Fact]
    public async Task TheSaveControlIsDescribedByTheDetailsSentenceOnlyWhileDetailsAreHeld()
    {
        await using var page = new Page(lookup: true);
        var cut = page.Open();

        var before = cut.Find("fluent-button.record-save").GetAttribute("aria-describedby");
        Assert.DoesNotContain("details", before, StringComparison.Ordinal);

        ChooseFightClub(cut);

        var after = cut.Find("fluent-button.record-save").GetAttribute("aria-describedby")!.Split(' ');
        Assert.Contains($"row-{FightKey}-details", after);
        Assert.All(after, id => Assert.NotEmpty(cut.FindAll($"[id='{id}']")));
        Assert.Equal(before, string.Join(' ', after.Where(id => !id.EndsWith("-details", StringComparison.Ordinal))));
    }

    /// <summary>
    /// I2 (b). Re-choosing the film the store already names spends a request and leaves the bytes unchanged.
    /// The payload is a separate file, so it is still written, after no store write, in the one report.
    /// </summary>
    [Fact]
    public async Task AnUnchangedStoreStillWritesTheHeldPayloadAndSaysSoInTheOneReport()
    {
        await using var page = new Page(StoreOf(Standing()), lookup: true);
        page.Writes.SetResult(true);
        page.PayloadWrites.SetResult(true);
        var cut = page.Open();

        ChooseFightClub(cut);
        Press(cut);

        Assert.Empty(page.Written);
        Assert.Equal(["enrich-cache/movies/550.json"], page.PayloadPaths);
        Assert.Equal(MovieEditor.NothingToSaveSentence + MovieEditor.DetailsWritten(550), Said(cut));
        Assert.Single(cut.FindAll("p.record-state"));
        Assert.Empty(page.Region.Said);
        Assert.Empty(page.Region.Alerted);
    }

    /// <summary>On the download route there is no folder, so the unchanged-store save says the payload was not attempted.</summary>
    [Fact]
    public async Task AnUnchangedStoreOnTheDownloadRouteSaysTheDetailsWereNotAttempted()
    {
        await using var page = new Page(StoreOf(Standing()), supported: false, folder: null, lookup: true);
        var cut = page.Open();

        ChooseFightClub(cut);
        Press(cut);

        Assert.Equal(0, page.Downloads);
        Assert.Empty(page.PayloadPaths);
        Assert.Equal(MovieEditor.NothingToSaveSentence + MovieEditor.DetailsNotAttempted(), Said(cut));
    }

    /// <summary>
    /// The composition the sentences were FALSE on, and which had no test at all. The failure sentence here
    /// may not be the one the Written arm uses: that one closes by saying record-store.json was written,
    /// which on this arm is the opposite of what the verdict just said.
    /// </summary>
    [Fact]
    public async Task AnUnchangedStoreWhosePayloadWriteFailsOffersTheRetryAndClaimsNoStoreWrite()
    {
        await using var page = new Page(StoreOf(Standing()), lookup: true);
        page.PayloadWrites.SetResult(false);
        var cut = page.Open();

        ChooseFightClub(cut);
        Press(cut);

        Assert.Empty(page.Written);
        var said = Said(cut);
        Assert.Equal(MovieEditor.NothingToSaveSentence + MovieEditor.DetailsNotWrittenRetryable(550), said);

        // The defect itself, pinned as text rather than as a member: the Written arm's closing asserts a store
        // write, and appending it here told him his correction was on disk on the one arm whose verdict says
        // it did not need to be. Reassuring and false is worse than silent.
        Assert.DoesNotContain($"{RecordStoreReader.DefaultFileName} was written", said, StringComparison.Ordinal);
        Assert.Single(cut.FindAll("p.record-state"));
        Assert.Empty(page.Region.Alerted);
    }

    /// <summary>
    /// The sentences WORD FOR WORD. Every other test in this family composes them by member reference, so all
    /// of them passed against a verdict reading "Nothing was written" beside a suffix reading "were saved
    /// too" -- a message that denied a write and then reported one. A member compared with itself holds
    /// whichever words it holds.
    /// </summary>
    [Fact]
    public void TheUnchangedStoreVerdictsAndTheRetrySentenceAreRenderedWordForWord()
    {
        Assert.Equal(
            "Nothing was written to record-store.json, because it already says exactly what this save would "
            + "have written. The version before your last save is untouched.",
            MovieEditor.NothingToSaveSentence);

        // Names the file, claims nothing about its CONTENTS, and disclaims the file in its own next clause.
        Assert.Equal(
            "Nothing was written to record-store.json, because this save would have produced exactly the "
            + "record store this page is already holding. That is what it was compared against: this page's "
            + "own draft, not the file, which was not read.",
            MovieEditor.NothingToSaveUnreadSentence);

        Assert.Equal(
            " The movie's TMDB details were not saved. enrich-cache/movies/550.json could not be written, so "
            + "the next build will ask TMDB for them and spend one request doing it. The details are still "
            + "held and nothing else here needs writing, so press \"Save to folder\" again: that press tries "
            + "this one file and nothing else.",
            MovieEditor.DetailsNotWrittenRetryable(550));

        // The dropped word. "too" asserted a companion write that this suffix cannot know about: it is
        // appended to the unchanged-store verdicts as well, where no store write happened.
        Assert.DoesNotContain("too", MovieEditor.DetailsWritten(550), StringComparison.Ordinal);

        // The store-written sibling, which until now NOTHING pinned as text -- every test referencing it
        // compared it with itself. Three facts in one order: the negation, the store write that brackets it
        // and makes the retry's own "Nothing was written" verdict legible, then the retry last, because the
        // last clause is the one he acts on and acting is what keeping the payload exists for.
        Assert.Equal(
            " The movie's TMDB details were not saved. enrich-cache/movies/550.json could not be written, so "
            + "the next build will ask TMDB for them and spend one request doing it. Only that file was "
            + "missed: record-store.json was written, exactly as this message began by saying. The details "
            + "are still held, so press \"Save to folder\" again: that press tries this one file and "
            + "nothing else.",
            MovieEditor.DetailsNotWritten(550));

        // One press, one description: the two failure sentences end identically on purpose, so a change to
        // either without the other is drift between two accounts of the same button.
        const string onePress = "so press \"Save to folder\" again: that press tries this one file and nothing else.";
        Assert.EndsWith(onePress, MovieEditor.DetailsNotWritten(550), StringComparison.Ordinal);
        Assert.EndsWith(onePress, MovieEditor.DetailsNotWrittenRetryable(550), StringComparison.Ordinal);
    }

    /// <summary>
    /// A payload write that fails AFTER the store write used to be unrecoverable: Reseat rebuilds the draft
    /// from the record and the saved override, neither of which carries details, so the fetch he had already
    /// paid for was dropped and the next build bought the same film again with no press able to stop it.
    /// </summary>
    [Fact]
    public async Task APayloadWriteThatFailsAfterTheStoreWriteIsRetriedByTheNextPress()
    {
        await using var page = new Page(lookup: true);
        page.Writes.SetResult(true);
        page.PayloadWrites.SetResult(false);
        var cut = page.Open();

        ChooseFightClub(cut);
        Press(cut);

        // The store write stands and the payload did not: the save says so, and says the build will buy them.
        Assert.Single(page.Written);
        Assert.EndsWith(MovieEditor.DetailsNotWritten(550), Said(cut), StringComparison.Ordinal);

        // THE RETRY. The store now matches, so this press takes the unchanged-store arm -- which is the arm
        // that writes a held payload. Without the details surviving Reseat it would hold nothing and say
        // nothing, and the request would be spent for good.
        page.PayloadWrites.SetResult(true);
        Press(cut);

        // TWICE, the same file: the failed attempt and the retry. One entry would mean the second press
        // wrote nothing, which is the state this fix exists to prevent.
        Assert.Equal(["enrich-cache/movies/550.json", "enrich-cache/movies/550.json"], page.PayloadPaths);
        // The UNREAD variant: this page read no store file, so the second press cannot speak about the
        // file, only about the draft it compared itself against. The suffix is identical either way.
        Assert.Equal(MovieEditor.NothingToSaveUnreadSentence + MovieEditor.DetailsWritten(550), Said(cut));
        Assert.Single(cut.FindAll("p.record-state"));
        Assert.Empty(page.Region.Alerted);
    }

    /// <summary>
    /// I2 (a). A press while the fetch is in flight holds nothing (Choose cleared it), so it writes nothing
    /// and says nothing about details. Once the fetch lands, the next press writes the payload.
    /// </summary>
    [Fact]
    public async Task APressDuringTheFetchWritesNoPayloadAndALaterPressWritesIt()
    {
        var gate = new Gated();
        await using var page = new Page(StoreOf(Standing()), lookup: true, handler: gate);
        page.Writes.SetResult(true);
        page.PayloadWrites.SetResult(true);
        var cut = page.Open();

        cut.Find("button.record-lookup-search").Click();
        cut.WaitForAssertion(() => Assert.Equal(2, cut.FindAll("fieldset.record-lookup-results input[type=radio]").Count));
        cut.FindAll("fieldset.record-lookup-results input[type=radio]")[0].Change(true);
        cut.WaitForAssertion(() => Assert.Equal(RecordLookup.Fetching, cut.Find("p.record-lookup-wait").TextContent));

        Press(cut);
        Assert.Empty(page.PayloadPaths);
        Assert.Equal(MovieEditor.NothingToSaveSentence, Said(cut));

        gate.Release.SetResult();
        cut.WaitForAssertion(() => Assert.NotEmpty(cut.FindAll($"[id='row-{FightKey}-details']")));
        Press(cut);
        cut.WaitForAssertion(() => Assert.Equal(MovieEditor.NothingToSaveSentence + MovieEditor.DetailsWritten(550), Said(cut)));

        Assert.Equal(MovieEditor.NothingToSaveSentence + MovieEditor.DetailsWritten(550), Said(cut));
        Assert.Equal(["enrich-cache/movies/550.json"], page.PayloadPaths);
    }

    // ============================================================ I3: the sentences nothing read

    [Fact]
    public async Task TheFetchingAndFetchedSentencesAreRenderedWordForWord()
    {
        var gate = new Gated();
        await using var page = new Page(lookup: true, handler: gate);
        var cut = page.Open();

        cut.Find("button.record-lookup-search").Click();
        cut.WaitForAssertion(() => Assert.Equal(2, cut.FindAll("fieldset.record-lookup-results input[type=radio]").Count));
        cut.FindAll("fieldset.record-lookup-results input[type=radio]")[0].Change(true);

        cut.WaitForAssertion(() => Assert.Equal("Fetching this movie's details from TMDB.", cut.Find("p.record-lookup-wait").TextContent));

        gate.Release.SetResult();
        cut.WaitForAssertion(() => Assert.Equal("Fetched TMDB's details for id 550.", cut.Find("p.record-lookup-result").TextContent));
        cut.WaitForAssertion(() => Assert.Equal("", cut.Find("p.record-lookup-wait").TextContent));
    }

    [Fact]
    public async Task TheHeldDetailsSentenceIsRenderedBeforeThePressWordForWord()
    {
        await using var page = new Page(lookup: true);
        var cut = page.Open();

        ChooseFightClub(cut);

        Assert.Equal(
            "This movie's TMDB details are held. Saving also writes them to enrich-cache/movies/550.json, so the next build does not spend a request on them.",
            cut.Find($"[id='row-{FightKey}-details']").TextContent);
    }

    [Fact]
    public void TheHeldDetailsSentenceHasBothArmsPinnedOnTheirExactText()
    {
        Assert.Equal(
            "This movie's TMDB details are held. Saving also writes them to enrich-cache/movies/550.json, so the next build does not spend a request on them.",
            RecordForm.DetailsHeldSentence(550, apiSupported: true));
        Assert.Equal(
            "This movie's TMDB details are held, but saving will not write them, so the next build will ask TMDB for them again.",
            RecordForm.DetailsHeldSentence(550, apiSupported: false));

        // AND THE DOWNLOAD ARM DOES NOT REPEAT WHAT ITS OWN DESCRIBED-BY LIST ALREADY SAYS, which is why it
        // lost a clause rather than gaining a disclosure entry. On this route SaveDescribedBy is grant,
        // backup and details together, and GrantSentence is DownloadMechanismSentence, which already states
        // that the browser cannot write to a folder; this arm used to state it a second time, so a reader of
        // Save's description heard it twice. Pinning the text above alone would not stop that: the clause
        // could come back inside a reworded sentence and the expectation would simply be updated to match.
        // The pair below is the invariant -- one sentence owns the folder fact, and it is not this one.
        Assert.Contains("cannot write to a folder", RecordForm.DownloadMechanismSentence, StringComparison.Ordinal);
        Assert.DoesNotContain("folder", RecordForm.DetailsHeldSentence(550, apiSupported: false), StringComparison.Ordinal);
    }

    [Fact]
    public async Task TheHeldDetailsSentenceOnTheDownloadRouteIsTheRenderedOne()
    {
        await using var page = new Page(supported: false, folder: null, lookup: true);
        var cut = page.Open();

        ChooseFightClub(cut);

        Assert.Equal(RecordForm.DetailsHeldSentence(550, apiSupported: false), cut.Find($"[id='row-{FightKey}-details']").TextContent);
    }

    /// <summary>Two reports can say the same thing and be two reports. One taken leaves the other to be taken.</summary>
    [Fact]
    public void TakingOneReportLeavesAnEqualOneBehind()
    {
        var book = new DraftBook();
        var first = new LeftSave(FightKey, "Saved.");
        var second = new LeftSave(FightKey, "Saved.");
        book.Leave(first);
        book.Leave(second);

        Assert.Same(first, Assert.Single(book.Take(save => ReferenceEquals(save, first))));
        Assert.Same(second, Assert.Single(book.Take(_ => true)));
    }
}
