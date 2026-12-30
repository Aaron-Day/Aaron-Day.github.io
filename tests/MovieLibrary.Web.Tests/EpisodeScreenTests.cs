using System.Globalization;
using System.Text.RegularExpressions;
using AngleSharp.Dom;
using Bunit;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.DependencyInjection;
using MovieLibrary.Core.Identity;
using MovieLibrary.Core.Models;
using MovieLibrary.Core.Store;
using MovieLibrary.Web.Editor.Components;
using MovieLibrary.Web.Editor.Pages;
using MovieLibrary.Web.Editor.Store;

namespace MovieLibrary.Web.Tests;

/// <summary>
/// The local editor's episode screen: choosing a series, the unplaced bucket, and the two saves.
/// </summary>
/// <remarks>
/// <para><b>This class gets its own catalogue stub, and the five that serve films only keep refusing.</b> Four
/// suites render the host page through <see cref="EditorPage"/>, and every one of their stubs throws from both
/// series members on purpose: a stub returning an empty list is the trap, because a test asserting "no series"
/// goes green without ever reaching its subject. The screen fetches nothing until the section is opened, which
/// is what lets those stubs stay as they are.</para>
/// <para><b>The screen is rendered on its own and not through the page.</b> It injects two services and reads
/// no page state, so rendering the page around it would add the catalogue, the clock and the worklist to every
/// arrangement here without adding anything to the subject. That the page hosts it at all is the page's own
/// contract and is asserted there.</para>
/// </remarks>
public class EpisodeScreenTests
{
    private const string Title = "A Show";

    /// <summary>
    /// DELIBERATELY NOT what <c>Slug.From(Title)</c> would make. TitleNormalizer folds punctuation to spaces,
    /// so "a-show" and "A Show" have one folded value and therefore ONE identity key: with the realistic slug
    /// here, keying an entry on the slug instead of the series name was a mutation no assertion could see.
    /// </summary>
    private const string Slug = "a-show-file";
    private const string Stray = "Cold Open";

    private static EpisodeRecord Ep(int e, string t) => new(e, t, true, null, null, null, null);

    /// <summary>
    /// The fixture's own reason for existing: season 1 lists 1 and 3 and no 2, and season 2 lists only 4. A
    /// season's episode numbers are not a contiguous range, which is why the controls are selects and why
    /// changing the season cannot keep a number blindly.
    /// </summary>
    private static ShowRecord Show() => new(
        1, Title, Slug, null, 2015, "TV-14",
        [
            new SeasonRecord(0, 2, 2, [Ep(1, Stray), Ep(2, "Another Stray Row")]),
            new SeasonRecord(1, 2, 3,
            [
                new EpisodeRecord(1, "Pilot", true, "2015-04-27", 52, null, "Today's overview."),
                Ep(3, "The Missing One"),
            ]),
            new SeasonRecord(2, 0, 1, [Ep(4, "Late Arrival")]),
        ],
        2, 5, 0);

    /// <summary><see cref="Show"/> with no purchase in season 1 episode 1.</summary>
    private static ShowRecord FirstSlotFree()
    {
        var show = Show();
        var first = show.Seasons[1];
        return show with
        {
            Seasons =
            [
                show.Seasons[0],
                first with { Owned = 1, Eps = [first.Eps[0] with { O = false }, first.Eps[1]] },
                show.Seasons[2],
            ],
        };
    }

    /// <summary>
    /// A series with nothing but the unplaced bucket: no numbered season at all, which is the state in which
    /// a season fallback outside the numbered seasons offers the bucket's own episode numbers as slots.
    /// </summary>
    private static ShowRecord StraysOnly() => new(
        1, Title, Slug, null, 2015, "TV-14",
        [new SeasonRecord(0, 1, 1, [Ep(1, Stray)])],
        0, 1, 0);

    /// <summary>
    /// A series whose FIRST numbered season lists no episode -- an announced season nothing has filled in --
    /// and whose second lists one. What turns on it: choosing season 1 must say why it offers nothing and
    /// offer no press.
    /// </summary>
    private static ShowRecord EmptyFirstSeason() => new(
        1, Title, Slug, null, 2015, "TV-14",
        [
            new SeasonRecord(0, 1, 1, [Ep(1, Stray)]),
            new SeasonRecord(1, 0, 0, []),
            new SeasonRecord(2, 1, 1, [Ep(4, "Late Arrival")]),
        ],
        1, 2, 0);

    /// <summary>
    /// A series the build placed completely, so it has NO season 0 at all: <c>TvPipeline</c> writes
    /// <c>seasons[0]</c> only where something is left over. This is the ordinary state of a well-matched
    /// series and the great majority of the owner's are in it, and until 2026-12-22 no fixture here reached
    /// it.
    /// </summary>
    private static ShowRecord NoStrays() => new(
        1, Title, Slug, null, 2015, "TV-14",
        [new SeasonRecord(1, 1, 1, [new EpisodeRecord(1, "Pilot", true, "2015-04-27", 52, null, "Today's overview.")])],
        1, 1, 0);

    /// <summary>
    /// Two bucket rows whose names FOLD to one string: the id derivation lower-cases and turns every
    /// non-alphanumeric character into a hyphen, so "Cold Open" and "COLD OPEN" reduce alike. They are two
    /// rows to the store, to the placement rule and to the owner.
    /// </summary>
    private static ShowRecord FoldingStrayNames() => new(
        1, Title, Slug, null, 2015, "TV-14",
        [
            new SeasonRecord(0, 2, 2, [Ep(1, Stray), Ep(2, "COLD OPEN")]),
            new SeasonRecord(1, 1, 1, [new EpisodeRecord(1, "Pilot", true, "2015-04-27", 52, null, null)]),
        ],
        1, 3, 0);

    private static ShowSummary Summary() => new(1, Title, Slug, null, 2015, "TV-14", 2, 2, 5, 0);

    /// <summary>A catalogue that serves THIS series and refuses the film members, which the screen never calls.</summary>
    private sealed class SeriesSource(ShowRecord? show, CatalogState state = CatalogState.Ready) : ICatalogSource
    {
        public int IndexFetches { get; private set; }

        public int SeriesFetches { get; private set; }

        public Task<(CatalogState State, IReadOnlyList<MovieRecord> Movies)> MoviesAsync() =>
            throw new NotSupportedException("This test source serves series only.");

        public Task<(CatalogState State, CatalogMeta? Meta)> MetaAsync() =>
            throw new NotSupportedException("This test source serves series only.");

        public Task<(CatalogState State, IReadOnlyList<ShowSummary> Shows)> ShowsAsync()
        {
            IndexFetches++;
            IReadOnlyList<ShowSummary> shows = show is null ? [] : [Summary()];
            return Task.FromResult((state, shows));
        }

        public Task<(CatalogState State, ShowRecord? Show)> ShowAsync(string slug)
        {
            SeriesFetches++;
            return Task.FromResult((state, show is not null && show.Slug == slug ? show : null));
        }

        public Task<(CatalogState State, IReadOnlyList<GameRecord> Games)> GamesAsync() =>
            throw new NotSupportedException("This test source serves series only.");
    }

    private sealed class Screen : IAsyncDisposable
    {
        public BunitContext Context { get; } = new();

        public BunitJSModuleInterop Module { get; }

        public SeriesSource Source { get; }

        public Screen(
            string? store = null, ShowRecord? show = null, bool supported = true, bool writes = true,
            string? folder = "MovieLibrary")
        {
            Module = EditorPage.ScriptFolder(Context, supported, folder, storeText: store);
            Module.Setup<bool>("writeText", _ => true).SetResult(writes);
            Module.SetupVoid("download", _ => true).SetVoidResult();

            Source = new SeriesSource(show ?? Show());
            Context.Services.AddSingleton<ICatalogSource>(Source);
            Context.Services.AddScoped<LocalDirectory>();
        }

        public IRenderedComponent<EpisodeScreen> Render() => Context.Render<EpisodeScreen>();

        /// <summary>Opens the section and chooses the one series, which is two presses and two fetches.</summary>
        public IRenderedComponent<EpisodeScreen> Chosen()
        {
            var cut = Render();
            cut.Find("button.episode-open").Click();
            cut.Find("button.episode-choose").Click();
            return cut;
        }

        /// <summary>Every text that crossed the boundary as a write, in order.</summary>
        public List<string> Written => Module.Invocations
            .Where(i => i.Identifier == "writeText")
            .Select(i => (string)i.Arguments[1]!)
            .ToList();

        /// <summary>Every text that crossed the boundary as a browser download, in order.</summary>
        public List<string> Downloaded => Module.Invocations
            .Where(i => i.Identifier == "download")
            .Select(i => (string)i.Arguments[1]!)
            .ToList();

        /// <summary>Every focus move the screen asked the browser for, in order.</summary>
        public List<JSRuntimeInvocation> Focuses => Context.JSInterop.Invocations
            .Where(i => i.Identifier.EndsWith("focus", StringComparison.Ordinal))
            .ToList();

        public ValueTask DisposeAsync() => Context.DisposeAsync();
    }

    private static string StoreWith(params EpisodeOverride[] episodes) =>
        RecordStoreReader.Write(RecordStore.Empty with
        {
            Series =
            [
                new SeriesEntry
                {
                    IdentityKey = IdentityKey.ForSeriesName(Title),
                    Record = new RecordOverride(),
                    Episodes = episodes,
                },
            ],
        });

    private static RecordStore Saved(Screen screen) =>
        RecordStoreReader.Read(Assert.Single(screen.Written), "the store this test just wrote");

    /// <remarks>
    /// The strays come FIRST, before season 1, because they are what this screen exists to fix. The order is
    /// in the markup and not in CSS: a reordering rule would put a keyboard reader through the rows in one
    /// order and a sighted reader in another (SC 1.3.2 Meaningful Sequence).
    /// </remarks>
    [Fact]
    public async Task TheUnplacedRowsArePinnedAboveTheNumberedSeasons()
    {
        await using var screen = new Screen();
        var cut = screen.Chosen();

        var markup = cut.Markup;
        var bucket = markup.IndexOf(EpisodeScreen.UnplacedHeading, StringComparison.Ordinal);
        var row = markup.IndexOf(Stray, StringComparison.Ordinal);
        var seasons = markup.IndexOf(EpisodeScreen.SeasonsHeading, StringComparison.Ordinal);
        var firstSeason = markup.IndexOf("<details", StringComparison.Ordinal);

        Assert.True(bucket >= 0 && row >= 0 && seasons >= 0 && firstSeason >= 0,
            "The bucket heading, the stray row, the seasons heading and the first season's disclosure must "
            + $"all be in the markup. Found them at {bucket}, {row}, {seasons} and {firstSeason}.");
        Assert.True(bucket < row && row < seasons && seasons < firstSeason,
            "The bucket and its rows must come before the seasons heading and the first season, in the "
            + $"markup's own order. Found them at {bucket}, {row}, {seasons} and {firstSeason}.");

        // AND THE BUCKET HOLDS SEASON 0 AND NOTHING ELSE. An episode the build placed has no business in it:
        // the Place control exists for a stray row, and a press on a row the build already placed is refused
        // by a rule the owner should never have been offered a control for.
        Assert.Equal(
            [Stray, "Another Stray Row"],
            cut.FindAll("fieldset.episode-stray > legend").Select(l => l.TextContent));

        // The count is in a sentence under the heading and not in the heading, which is the bucket's name.
        Assert.Contains("2 purchases of this series could not be matched",
            cut.Find("p.episode-count").TextContent, StringComparison.Ordinal);

        // AND THE ORDER IS NOT PUT BACK BY THE STYLESHEET. A reordering rule would leave this test green and
        // still give a sighted reader a different sequence from a keyboard reader's.
        //
        // WithoutCssComments, not WithoutComments: this is a stylesheet, and the Razor stripper takes out
        // "@* *@" and whole-line "//" while leaving every "/* */" standing. Read through that one, a comment
        // in this sheet that merely named "order:" or "-reverse" would fail the two scans below.
        var sheet = WebRoot.WithoutCssComments(
            WebRoot.ReadSibling("MovieLibrary.Web.Editor", "Components", "EpisodeScreen.razor.css"));

        // Word-bounded, because "border:" ends in the property this rule is about.
        Assert.False(Regex.IsMatch(sheet, @"(?<![\w-])order\s*:"),
            "The stylesheet declares an order property, which would reorder the rows for a sighted reader "
            + "and leave a keyboard reader with the markup's own sequence.");
        Assert.False(Regex.IsMatch(sheet, @"-reverse"),
            "The stylesheet reverses a flex or grid direction, which does the same thing as an order "
            + "property and in the same way.");
    }

    [Fact]
    public async Task ChoosingASeriesListsItsSeasonsAndEpisodes()
    {
        await using var screen = new Screen();
        var cut = screen.Render();

        // Nothing is fetched until the section is opened, which is what keeps the four page suites green.
        Assert.Equal(0, screen.Source.IndexFetches);
        Assert.Equal(0, screen.Source.SeriesFetches);

        cut.Find("button.episode-open").Click();
        Assert.Equal(1, screen.Source.IndexFetches);
        Assert.Equal(0, screen.Source.SeriesFetches);
        Assert.Empty(cut.FindAll("details"));

        cut.Find("button.episode-choose").Click();
        Assert.Equal(1, screen.Source.SeriesFetches);

        // One disclosure per NUMBERED season, and the bucket is not one of them.
        Assert.Equal(2, cut.FindAll("details").Count);
        Assert.Equal(["Season 1", "Season 2"], cut.FindAll("details > summary").Select(s => s.TextContent.Trim()));

        // The two selects of the one row, each behind its prompt, and the episode select holds the chosen
        // season's own numbers: 1 and 3.
        Assert.Equal(["", "1", "2"], Options(cut, "season"));
        Assert.Equal([""], Options(cut, "episode"));
        Aim(cut, "1", "3");
        Assert.Equal(["", "1", "3"], Options(cut, "episode"));

        // Changing the season rebuilds the episode select, and the number it held is not kept where the new
        // season does not list it: season 2 lists 4 alone.
        cut.Find($"#{RowId}-season").Change("2");
        Assert.Equal(["", "4"], Options(cut, "episode"));
        Assert.Equal("", Selected(cut, "episode"));
    }

    /// <remarks>
    /// The save writes one override into this series' entry, creating the entry when the store holds none --
    /// which is the normal case, since 7 of the owner's 122 series have an entry at all.
    /// </remarks>
    [Fact]
    public async Task SavingAPlacementWritesOneOverrideIntoTheSeriesEntry()
    {
        await using var screen = new Screen(RecordStoreReader.Write(RecordStore.Empty));
        var cut = screen.Chosen();

        Aim(cut, "1", "3");
        cut.Find($"#{RowId} button.episode-save").Click();

        var entry = Assert.Single(Saved(screen).Series);
        Assert.Equal(IdentityKey.ForSeriesName(Title), entry.IdentityKey);
        Assert.Equal(Title, entry.Sheet.Title);

        var written = Assert.Single(entry.Episodes);
        Assert.Equal((1, 3, Stray), (written.Season, written.Episode, written.Row));
        Assert.Null(written.Tmdb);

        Assert.Contains(EpisodeScreen.SavedSentence, cut.Find($"#{RowId}-outcome").TextContent,
            StringComparison.Ordinal);
    }

    /// <remarks>
    /// The screen reads the store when the section opens. It can be opened at a moment
    /// when the file gives no text, which leaves the draft empty, and Place can be pressed at a later moment
    /// when the file can be read. <c>Blocked</c> does not stop that press: it refuses only while the reader
    /// REFUSED the text, and text that was never read never reached the reader. A write composed from the
    /// draft would then serialise the empty store plus one placement, replace every correction the file
    /// holds, and have the row report a save.
    /// <para>
    /// So the write composes from the file as it reads AT THE PRESS, not from whatever the draft held when
    /// the screen opened. A film correction stands in for the loss here because it is the kind this screen
    /// can never recreate: nothing on it edits films.
    /// </para>
    /// </remarks>
    [Fact]
    public async Task AStoreThatBecameReadableAfterTheSectionOpenedIsNotOverwrittenFromTheEmptyDraft()
    {
        await using var screen = new Screen(store: null);
        var cut = screen.Chosen();

        screen.Module.Setup<string?>("readText", RecordStoreReader.DefaultFileName).SetResult(StoreWithAFilm());

        Aim(cut, "1", "3");
        cut.Find($"#{RowId} button.episode-save").Click();

        var saved = Saved(screen);

        var film = Assert.Single(saved.Films);
        Assert.Equal(FilmKey, film.IdentityKey);

        var written = Assert.Single(Assert.Single(saved.Series).Episodes);
        Assert.Equal((1, 3, Stray), (written.Season, written.Episode, written.Row));
    }

    private const string FilmKey = "ffffffffffffffffffffffffffffffffffffffff";

    /// <summary>A store holding one film correction and no series entry at all, which is the owner's shape.</summary>
    private static string StoreWithAFilm() =>
        RecordStoreReader.Write(RecordStore.Empty with
        {
            Films =
            [
                new FilmEntry
                {
                    IdentityKey = FilmKey,
                    Records = [new RecordOverride(Runtime: 139, PublishedKey: "fight-club-1999")],
                },
            ],
        });

    /// <remarks>
    /// Each refusal reaches the owner as a sentence naming the rule, through the row's own outcome paragraph,
    /// and the focus move is half of that report rather than a detail of it. The four cases are EpisodeDraft's,
    /// and this test proves the screen SHOWS them rather than swallowing them: a refusal nobody sees is a
    /// correction the owner thinks he made.
    /// <para><b>The sentence is pinned by a literal that is in it and in no other one.</b> All four interpolate
    /// the row's name, so "the sentence contains the row" passes for every one of them -- swapping two arms'
    /// bodies left the whole suite green -- and comparing the rendered text with
    /// <c>EpisodeDraft.Sentence(refusal, ...)</c> compares two readings of the same function. The consequence
    /// is not cosmetic: a spent row under the claimed-slot sentence would read "choose another episode",
    /// which cannot un-spend a purchase and is an instruction the owner cannot carry out (SC 3.3.3).</para>
    /// <para><b>Three of the four cannot be produced from this screen at all.</b> A claimed slot is not
    /// offered. The other two are not proven the same way, because they are not decided the same way. No such slot is decided FROM the season and the
    /// episode, so looping every pair the two dependent selects really offer is that claim itself. Not a stray
    /// row is decided from the show and the row NAME alone -- season and episode never enter it -- so the same
    /// loop would prove only that the fixture's bucket holds the row; what carries that claim is WHICH ROWS
    /// GET A CONTROL, asserted against the rows the screen actually offers a press for, with a row the bucket
    /// does not hold as the positive control. Both sentences exist anyway, because CheckPlacement is public
    /// and a refusal with no sentence is reported as an empty paragraph.</para>
    /// </remarks>
    [Theory]
    [InlineData(PlacementRefusal.NoSuchSlot)]
    [InlineData(PlacementRefusal.SlotAlreadyCorrected)]
    [InlineData(PlacementRefusal.RowAlreadyPlaced)]
    [InlineData(PlacementRefusal.NotAStrayRow)]
    public async Task ARefusedPlacementIsReportedAndNothingIsWritten(PlacementRefusal refusal)
    {
        var sentence = EpisodeDraft.Sentence(refusal, Stray);

        // ONE DISTINGUISHING LITERAL PER REFUSAL. Each of these four phrases is in its own sentence and in no
        // other, which the loop below is what actually says: a marker shared by two sentences would make this
        // whole test pass with the two arms' bodies exchanged.
        var marker = refusal switch
        {
            PlacementRefusal.NoSuchSlot => "season 0 is the unplaced bucket rather than a season",
            PlacementRefusal.SlotAlreadyCorrected => "the record store keeps one correction per episode",
            PlacementRefusal.RowAlreadyPlaced => "one purchase cannot be two episodes",
            PlacementRefusal.NotAStrayRow => "The build already placed",
            _ => throw new ArgumentOutOfRangeException(nameof(refusal), refusal, "No marker for this refusal."),
        };

        Assert.Contains(marker, sentence, StringComparison.Ordinal);
        Assert.Contains(Stray, sentence, StringComparison.Ordinal);

        foreach (var other in Enum.GetValues<PlacementRefusal>().Where(r => r != refusal))
            Assert.DoesNotContain(marker, EpisodeDraft.Sentence(other, Stray), StringComparison.Ordinal);

        var store = refusal switch
        {
            // Another correction holds season 1 episode 1.
            PlacementRefusal.SlotAlreadyCorrected => StoreWith(EpisodeDraft.Placement("Another Stray Row", 1, 1)),

            // This row is already spent by a correction on another slot.
            PlacementRefusal.RowAlreadyPlaced => StoreWith(EpisodeDraft.Placement(Stray, 1, 3)),

            _ => RecordStoreReader.Write(RecordStore.Empty),
        };

        await using var screen = new Screen(store);
        var cut = screen.Chosen();

        if (refusal is PlacementRefusal.NoSuchSlot)
        {
            // THE SEASON AND THE EPISODE ARE WHAT THIS REFUSAL IS DECIDED FROM, so every pair the controls
            // offer is the claim. The season select offers numbered seasons alone and the episode select is
            // rebuilt from whichever one is chosen, so this walks the whole offered set.
            foreach (var season in Options(cut, "season").Where(v => v.Length > 0))
            {
                cut.Find($"#{RowId}-season").Change(season);

                foreach (var episode in Options(cut, "episode").Where(v => v.Length > 0))
                    Assert.NotEqual(
                        refusal,
                        EpisodeDraft.CheckPlacement(
                            Show(), [], Stray, int.Parse(season, CultureInfo.InvariantCulture),
                            int.Parse(episode, CultureInfo.InvariantCulture)));
            }

            Assert.Empty(screen.Written);
            return;
        }

        if (refusal is PlacementRefusal.NotAStrayRow)
        {
            // SEASON AND EPISODE NEVER ENTER THIS ONE, so the claim is about which rows carry a press. Every
            // row the screen offers one for is a row the bucket holds, so no press can reach this refusal.
            var offered = cut.FindAll("fieldset.episode-stray")
                .Where(f => f.QuerySelector("button.episode-save") is not null)
                .Select(f => f.QuerySelector("legend")!.TextContent)
                .ToList();

            Assert.Equal([Stray, "Another Stray Row"], offered);

            foreach (var name in offered)
                Assert.NotEqual(refusal, EpisodeDraft.CheckPlacement(Show(), [], name, 1, 1));

            // AND THE RULE IS NOT VACUOUS: a row the bucket does not hold is exactly what it refuses, "Pilot"
            // is such a row in this fixture, and the screen offers no press for it.
            Assert.Equal(refusal, EpisodeDraft.CheckPlacement(Show(), [], "Pilot", 1, 3));
            Assert.DoesNotContain("Pilot", offered);

            Assert.Empty(screen.Written);
            return;
        }

        if (refusal is PlacementRefusal.SlotAlreadyCorrected)
        {
            // THE CLAIMED SLOT IS NOT OFFERED, so no press on this screen can reach the refusal.
            cut.Find($"#{RowId}-season").Change("1");
            Assert.Equal(["", "3"], Options(cut, "episode"));
            Assert.Empty(screen.Written);
            return;
        }

        // Read BEFORE any re-render: bUnit emits an element's reference id into the markup it parses, and a
        // later render does not carry it.
        var outcomeRef = cut.Find($"#{RowId}-outcome").GetAttribute("blazor:elementreference");
        Assert.False(string.IsNullOrEmpty(outcomeRef));

        Aim(cut);

        var before = screen.Focuses.Count;
        cut.Find($"#{RowId} button.episode-save").Click();

        var outcome = cut.Find($"#{RowId}-outcome");
        Assert.Equal(sentence, outcome.TextContent.Trim());
        Assert.Contains(marker, outcome.TextContent, StringComparison.Ordinal);

        // The paragraph is named by the controls only while it carries text, so the refusal is reachable from
        // the control that caused it in the same render that wrote it.
        Assert.StartsWith($"{RowId}-outcome", DescribedBy(cut, $"#{RowId}-season"), StringComparison.Ordinal);

        // WHERE FOCUS LANDED IS THE OTHER HALF OF THE REPORT. A spent row cannot be fixed by anything on this
        // screen, so focus goes to the sentence itself.
        Assert.Equal(
            outcomeRef, ((ElementReference)Assert.Single(screen.Focuses.Skip(before)).Arguments[0]!).Id);

        // NOTHING WAS WRITTEN. A refusal that also saved would be the worst of both answers.
        Assert.Empty(screen.Written);
    }

    /// <remarks>
    /// <b>The one failure that must never be silent.</b> The API is there and the write is really attempted;
    /// the script answers false, which is the lapsed-permission-or-unreadable-file case. A save that quietly
    /// did nothing is the worst outcome available, which is why LocalDirectory throws on a write it could not
    /// make rather than no-opping. The NAME says that case and not "no folder grant", which was a different
    /// branch from the one this arranges.
    /// </remarks>
    [Fact]
    public async Task ASaveTheFolderScriptRefusesToWriteSaysSoAndDoesNotClaimToHaveSaved()
    {
        // The module is there and says the API is supported, so the write is really attempted; what it
        // answers is false, which is the lapsed-or-unreadable case LocalDirectory refuses rather than no-ops.
        await using var screen = new Screen(RecordStoreReader.Write(RecordStore.Empty), writes: false);
        var cut = screen.Chosen();
        Aim(cut);
        cut.Find($"#{RowId} button.episode-save").Click();

        var said = cut.Find($"#{RowId}-outcome").TextContent;

        Assert.Contains("was not written", said, StringComparison.Ordinal);
        Assert.Contains(RecordStoreReader.DefaultFileName, said, StringComparison.Ordinal);
        Assert.DoesNotContain("Saved into", said, StringComparison.Ordinal);
    }

    /// <remarks>
    /// <b>A store this editor could not read is a store it must not write over.</b> Reading one is not a
    /// failure of the save and is reported when the section opens, not when a press lands; what the press gets
    /// is a refusal naming the file and carrying the reader's own words, because the fix is in the file. The
    /// screen's empty draft would otherwise be written out as the whole store, which deletes every correction
    /// the file holds.
    /// </remarks>
    [Fact]
    public async Task ASaveIsRefusedOutrightWhileTheStoreCouldNotBeRead()
    {
        await using var screen = new Screen("{ this is not a record store");
        var cut = screen.Chosen();

        // Said when the section opens, because it is true before any press and the owner can act on it then.
        var opening = cut.Find("p.episode-state").TextContent;
        Assert.Contains(RecordStoreReader.DefaultFileName, opening, StringComparison.Ordinal);
        Assert.Contains("could not be read", opening, StringComparison.Ordinal);

        Aim(cut);
        cut.Find($"#{RowId} button.episode-save").Click();

        var said = cut.Find($"#{RowId}-outcome").TextContent;
        Assert.Contains("Nothing was saved", said, StringComparison.Ordinal);
        Assert.Contains("never writes over a file it could not read", said, StringComparison.Ordinal);
        Assert.Empty(screen.Written);
    }

    /// <remarks>
    /// <b>THE ONE SAVE ROUTE A BROWSER WITHOUT THE FOLDER API HAS, and nothing exercised it.</b> Every other
    /// arrangement in this class says the API is supported, so the download arm and its sentence were never
    /// executed by any test: deleting the arm outright compiles clean under warnings-as-errors and leaves the
    /// whole suite green, while an owner on such a browser is told to go and fetch a file that was never
    /// produced and loses the correction he just made. That fallback exists precisely so those owners can keep
    /// their corrections.
    /// </remarks>
    [Fact]
    public async Task ASaveOnABrowserWithoutTheFolderApiDownloadsTheStoreAndSaysSo()
    {
        await using var screen = new Screen(RecordStoreReader.Write(RecordStore.Empty), supported: false);
        var cut = screen.Chosen();
        Aim(cut);
        cut.Find($"#{RowId} button.episode-save").Click();

        // THE STORE CROSSED THE BOUNDARY, as a download and not as a write, and it is the real store rather
        // than a file name: what the owner is told to put back has to be what he was handed.
        Assert.Empty(screen.Written);
        var json = Assert.Single(screen.Downloaded);

        var entry = Assert.Single(RecordStoreReader.Read(json, "the store this test just downloaded").Series);
        var written = Assert.Single(entry.Episodes);
        Assert.Equal((1, 1, Stray), (written.Season, written.Episode, written.Row));

        // AND HE IS TOLD WHICH OF THE TWO HAPPENED, because what he has to do next is different.
        var said = cut.Find($"#{RowId}-outcome").TextContent;
        Assert.Contains(EpisodeScreen.DownloadedSentence, said, StringComparison.Ordinal);
        Assert.Contains("Put it back in the repository yourself", said, StringComparison.Ordinal);
        Assert.DoesNotContain(EpisodeScreen.SavedSentence, said, StringComparison.Ordinal);
    }

    /// <remarks>
    /// <b>The season a row's selects offer must be one a purchase can go into.</b> EpisodesOf and
    /// Strays filter on the same season number, so a fallback to season 0 populates the episode select FROM
    /// THE BUCKET -- and the build assigns those numbers as it walks a name-ordered list, so every one of them
    /// shifts the moment any row is placed. Offering one as an episode to place into hands the owner a number
    /// that means a different row by the time he presses it. There is nothing in this series to place into, so
    /// there is no control, and the reason stands where the control would have been.
    /// </remarks>
    [Fact]
    public async Task ASeriesWithNoNumberedSeasonOffersNoPlaceControlAndSaysWhy()
    {
        await using var screen = new Screen(RecordStoreReader.Write(RecordStore.Empty), show: StraysOnly());
        var cut = screen.Chosen();

        // The row is still named and still there: it is a purchase the build could not place, and that it
        // exists is the thing this screen is for saying.
        Assert.Equal([Stray], cut.FindAll("fieldset.episode-stray > legend").Select(l => l.TextContent));

        // AND NOTHING IS OFFERED TO PLACE IT WITH. Not the press, and not the selects either: a season select
        // over an empty list and an episode select over the bucket are both controls that cannot work.
        Assert.True(cut.FindAll("button.episode-save").Count == 0,
            "This series lists no numbered season with an episode in it and a Place control is offered anyway. The "
            + "only slot it can aim at is season 0 and episode 0, and season 0 is the unplaced bucket: the "
            + "press is refused by a rule the owner was handed a control for.");
        Assert.True(cut.FindAll($"#{RowId}-season").Count == 0,
            "A season select is offered over a series with no numbered season, so it has no option in it "
            + "and nothing it offers can be chosen.");
        Assert.True(cut.FindAll($"#{RowId}-episode").Count == 0,
            "An episode select is offered over a series with no numbered season. Its options can only be "
            + "the unplaced bucket's own episode numbers, which the build assigns over a name-ordered list "
            + "and which mean a different row the moment any row is placed.");

        var why = cut.Find($"#{RowId}-nowhere").TextContent.Trim();
        Assert.Equal(EpisodeScreen.NowhereToPlaceSentence, why);
        Assert.Contains("lists no numbered season with an episode in it", why, StringComparison.Ordinal);

        Assert.Empty(screen.Written);
    }

    /// <remarks>
    /// <b>A numbered season the series lists with no episode in it is no slot either.</b> The pipeline writes a
    /// season's episodes straight through with no floor and the record is built with no filter on the count, so
    /// an announced season nobody has filled in arrives as a season that lists nothing. Aimed at, it makes the
    /// episode 0, and the placement check answers no-such-slot -- a refusal four separate comments say cannot
    /// arise from this screen. It stays unarisable because
    /// the press standing beside one is marked unavailable and its click ignored before any rule is asked
    /// (owner decision, 2026-12-22; the reasoning is on the press itself).
    /// </remarks>
    [Fact]
    public async Task ASeasonThatListsNoEpisodeSaysSoAndItsPressDoesNothing()
    {
        await using var screen = new Screen(RecordStoreReader.Write(RecordStore.Empty), show: EmptyFirstSeason());
        var cut = screen.Chosen();

        // EVERY NUMBERED SEASON IS STILL OFFERED, the empty one included: a season the series lists is never
        // silently missing from the select the owner chooses in.
        Assert.Equal(["", "1", "2"], Options(cut, "season"));
        Assert.True(cut.FindAll($"#{RowId}-nowhere").Count == 0,
            "Nothing is missing before a season is chosen, so there is no absence for a sentence to explain.");

        // AND CHOOSING IT DROPS THE EPISODE SELECT, with the reason named by the select that caused it and
        // an instruction that can be carried out, because this branch is only reached where another season
        // has an episode in it.
        cut.Find($"#{RowId}-season").Change("1");

        Assert.True(cut.FindAll($"#{RowId}-episode").Count == 0,
            "Season 1 lists no episode and an episode select is offered for it anyway, so it has no option "
            + "in it and the aim behind it is episode 0.");

        var why = cut.Find($"#{RowId}-nowhere").TextContent.Trim();
        Assert.Equal(EpisodeScreen.EmptySeasonSentence(1), why);
        Assert.Contains("Season 1 lists no episode", why, StringComparison.Ordinal);
        Assert.Contains("Choose a season that lists one", why, StringComparison.Ordinal);
        Assert.Contains($"{RowId}-nowhere", cut.Find($"#{RowId}-season").GetAttribute("aria-describedby")!,
            StringComparison.Ordinal);

        // THE PRESS IS STILL THERE AND SAYS IT IS UNAVAILABLE (owner decision, 2026-12-22). Removing it took
        // a tab stop away under the owner's hand while the only explanation was attached to the select he
        // still had focus on, where a changing description is not reliably spoken.
        var press = Assert.Single(cut.FindAll($"#{RowId} button.episode-save"));

        Assert.Equal("true", press.GetAttribute("aria-disabled"));
        Assert.Contains($"{RowId}-nowhere", press.GetAttribute("aria-describedby")!, StringComparison.Ordinal);

        // AND PRESSING IT DOES NOTHING AT ALL -- no write, and no sentence either, because the control and
        // its description have already said why. It has no episode to aim at, so a press that
        // went through would reach the no-such-slot refusal this screen states cannot arise from it.
        press.Click();

        Assert.Empty(screen.Written);
        Assert.Equal("", cut.Find($"#{RowId}-outcome").TextContent.Trim());

        // The season that DOES list an episode still offers a live press, which is the half a guard written
        // the wrong way round fails.
        Aim(cut, "2", "4");
        Assert.Null(cut.Find($"#{RowId} button.episode-save").GetAttribute("aria-disabled"));
    }

    /// <remarks>
    /// <b>THE ORDINARY STATE OF A WELL-MATCHED SERIES, and no fixture here reached it until 2026-12-22.</b>
    /// <c>TvPipeline</c> writes <c>seasons[0]</c> only where something is left over, so a series the build
    /// placed completely has no bucket at all and no row under the bucket's heading. The sentence appended
    /// its instruction OUTSIDE its ternary, so this state read "No purchase of this series is unplaced.
    /// Place each one into the episode it really is." -- something to do, with nothing to do it to and no
    /// control anywhere under that heading. It is the SC 3.3.3 defect three other sentences on this screen
    /// are each written to avoid, in the one state most of the owner's series are in.
    /// <para>
    /// The seasons and the panel are asserted too, because a guard that emptied the whole screen would
    /// satisfy the absence assertions above on its own.
    /// </para>
    /// </remarks>
    [Fact]
    public async Task AnEmptyBucketIsNotToldToPlaceAnything()
    {
        await using var screen = new Screen(RecordStoreReader.Write(RecordStore.Empty), show: NoStrays());
        var cut = screen.Chosen();

        Assert.Empty(cut.FindAll("fieldset.episode-stray"));

        var said = cut.Find("p.episode-count").TextContent.Trim();

        Assert.Equal("No purchase of this series is unplaced.", said);
        Assert.DoesNotContain("Place each one", said, StringComparison.Ordinal);

        // THE HEADING STILL STANDS OVER SOMETHING. This paragraph is the bucket's whole content here, so an
        // empty bucket is a section that states its own emptiness rather than a heading over nothing.
        Assert.Equal(
            [EpisodeScreen.UnplacedHeading, EpisodeScreen.SeasonsHeading],
            cut.FindAll("h3").Select(h => h.TextContent.Trim()));

        // And the series is still fully rendered, which is what a guard that emptied the screen fails.
        Assert.Single(cut.FindAll("details.episode-season"));
        Assert.Single(cut.FindAll(".episode-panel"));
    }

    /// <remarks>
    /// <b>The Seasons section's own half of the same season.</b> A numbered season the series lists with no
    /// episode in it rendered a summary and nothing behind it -- a disclosure that opens onto nothing, which
    /// is this screen's own standard broken from the other side: an absence with no reason beside it reads as
    /// a screen that failed rather than as a season the file has nothing in yet.
    /// <para>
    /// THE SENTENCE ASKS FOR NOTHING, which is what separates it from the one beside the season select. There
    /// is no control inside this disclosure to carry an instruction out, and an instruction the owner cannot
    /// carry out is the defect SC 3.3.3 is about rather than a help -- so the assertion that no "Choose" is in
    /// it is the point of the sentence and not a spelling check.
    /// </para>
    /// <para>
    /// The season that DOES list an episode is asserted here too, and it is the half a guard written the wrong
    /// way round fails: a sentence in every season, or panels in the empty one, each pass one of these pairs
    /// and fail the other.
    /// </para>
    /// </remarks>
    [Fact]
    public async Task AnEmptySeasonsDisclosureCarriesTheReasonItHoldsNothing()
    {
        await using var screen = new Screen(RecordStoreReader.Write(RecordStore.Empty), show: EmptyFirstSeason());
        var cut = screen.Chosen();

        var seasons = cut.FindAll("details.episode-season");

        // Both numbered seasons are disclosed, the empty one included -- the same rule the select follows.
        Assert.Equal(
            ["Season 1", "Season 2"],
            seasons.Select(s => s.QuerySelector("summary")!.TextContent.Trim()));

        // THE EMPTY ONE: the sentence, and no episode to correct.
        Assert.Empty(seasons[0].QuerySelectorAll(".episode-panel"));

        var why = Assert.Single(seasons[0].QuerySelectorAll("p.episode-nowhere")).TextContent.Trim();

        Assert.Equal(EpisodeScreen.EmptySeasonInListSentence(1), why);
        Assert.Contains("Season 1 lists no episode", why, StringComparison.Ordinal);
        Assert.Contains("nothing on this screen adds one", why, StringComparison.Ordinal);
        Assert.DoesNotContain("Choose", why, StringComparison.Ordinal);

        // THE ONE THAT LISTS AN EPISODE: its panel, and no sentence over it.
        Assert.Single(seasons[1].QuerySelectorAll(".episode-panel"));
        Assert.Empty(seasons[1].QuerySelectorAll("p.episode-nowhere"));

        Assert.Empty(screen.Written);
    }

    /// <remarks>The evidence is captured on save, so the owner never types it and cannot omit it.</remarks>
    [Fact]
    public async Task SavingAnOverwriteRecordsWhatTmdbCurrentlySays()
    {
        await using var screen = new Screen(RecordStoreReader.Write(RecordStore.Empty));
        var cut = screen.Chosen();

        const string panel = "episode-s1-e1";

        // Typing into the box is the whole of the override state since 2026-12-25: there is no box to tick
        // first, an empty input is no correction, and the field's own sentence says which of the two it is.
        cut.Find($"#{panel}-title").Input("Pilot As It Should Be");
        cut.Find($"#{panel} button.episode-save").Click();

        var written = Assert.Single(Assert.Single(Saved(screen).Series).Episodes);

        Assert.Equal((1, 1, "Pilot As It Should Be"), (written.Season, written.Episode, written.Title));

        // The baseline is the PUBLISHED episode's own title, which the screen read and the owner never typed.
        Assert.NotNull(written.Tmdb);
        Assert.Equal("Pilot", written.Tmdb.Title);

        // And nothing is captured for a field this save does not overwrite: an evidence block recording a
        // field nobody overwrote is a baseline that goes stale with nothing watching it.
        Assert.Null(written.Tmdb.Air);
        Assert.Null(written.Tmdb.Runtime);
        Assert.Null(written.Tmdb.Overview);
    }

    /// <remarks>
    /// <b>THE LIVE PATH OF THE 2026-12-22 DEFECT, which the unit fixtures could only describe.</b> The screen
    /// reads the PUBLISHED series file, and the build publishes a corrected field as the owner's own text:
    /// <c>TvPipeline.Overwritten</c> writes <c>T = fix.Title ?? built.T</c>. So this fixture gives s1e1 a
    /// title correction on file AND a published title equal to it -- the state every corrected episode is in
    /// one build later -- and then REWRITES that title. Capturing from the record would file the owner's own
    /// "The Pilot As Corrected" as TMDB's answer, after which the alarm compares his words with TMDB's on
    /// every build and nothing says so.
    /// <para>
    /// <b>Rewriting the corrected field is what triggers it, not editing a neighbour.</b> A field the owner
    /// leaves alone arrives with the same text, which the rule up to 2026-12-22 treated as a reason to keep
    /// the baseline -- so a save that only touches a second field was already safe, by accident of that
    /// rule. It is the field he retypes that had no baseline left to keep. The runtime is ticked here as
    /// well so that both halves are in one save: a field with no correction on file still captures from the
    /// published record, which for that field really is TMDB's.
    /// </para>
    /// <para>
    /// Asserted at the screen and not only in <c>EpisodeDraftTests</c> because the screen is what chooses
    /// which record to hand over, and that is the half that was wrong: the rule could be right and the
    /// argument still be the owner's own file.
    /// </para>
    /// </remarks>
    [Fact]
    public async Task SavingACorrectedEpisodeKeepsTheBaselineAndNotThePublishedCorrection()
    {
        const string corrected = "The Pilot As Corrected";

        var current = new EpisodeOverride(1, 1, Title: corrected, Tmdb: new EpisodeTmdb("Pilot"));

        // The published record carries the correction, which is what the build does with it. Everything else
        // about s1e1 is Show()'s own, so the runtime below is still TMDB's.
        var published = Show() with
        {
            Seasons =
            [
                Show().Seasons[0],
                new SeasonRecord(1, 2, 3,
                [
                    new EpisodeRecord(1, corrected, true, "2015-04-27", 52, null, "Today's overview."),
                    Ep(3, "The Missing One"),
                ]),
                Show().Seasons[2],
            ],
        };

        await using var screen = new Screen(StoreWith(current), show: published);
        var cut = screen.Chosen();

        const string panel = "episode-s1-e1";

        // The title box opens pre-filled from the correction, which is the premise of this test. It opened
        // ticked as well until 2026-12-25; the fill is what matters here and the fill is unchanged -- the
        // factory types a saved value into the box whether or not anything claims it.
        Assert.Equal(corrected, cut.Find($"#{panel}-title").GetAttribute("value"));

        cut.Find($"#{panel}-title").Input("The Pilot, Part One");

        // And a second field, which has no correction on file: typing into it IS the override.
        cut.Find($"#{panel}-runtime").Input("55");
        cut.Find($"#{panel} button.episode-save").Click();

        var written = Assert.Single(Assert.Single(Saved(screen).Series).Episodes);

        Assert.Equal(55, written.Runtime);
        Assert.Equal("The Pilot, Part One", written.Title);

        var evidence = written.Tmdb;
        Assert.NotNull(evidence);

        Assert.True(evidence.Title == "Pilot",
            "The title's baseline must still be what TMDB said when the correction was written. It is "
            + $"\"{evidence.Title}\". The published title is the owner's own correction, so capturing it "
            + "files his words as TMDB's answer and the staleness alarm then compares his words with "
            + "TMDB's on every build, forever.");

        // The runtime, which no correction stands over, IS captured from the published record -- and the
        // published 52 is TMDB's for exactly that reason.
        Assert.Equal(52, evidence.Runtime);

        // AND THE OWNER IS NOT TOLD ABOUT A ROW. This correction pins no purchase: the sentence that ends
        // "this row stays where it is for now" is for a placement, and said here it names something not in
        // play. Both literals, because the two sentences share their first half and only the tail differs.
        var said = cut.Find($"#{panel}-outcome").TextContent;
        Assert.Contains("so the episode reads on the site as it does now", said, StringComparison.Ordinal);
        Assert.DoesNotContain("this row stays where it is", said, StringComparison.Ordinal);
    }

    /// <remarks>
    /// <b>THE SILENT LOSS, AND THE SAVE THAT CALLED IT A SUCCESS.</b> <c>FieldDraft.Problem</c> was computed
    /// for every field on this screen and rendered zero times, and the blur handler set a <c>Left</c> flag
    /// nothing read. A runtime holding text that is not a whole number reaches
    /// <c>EpisodeDraft.Overwrite</c> as null, which it reads as "not overwritten", so the value was dropped;
    /// the paragraph beside the box went on saying it was overridden and the outcome said the next build
    /// would apply the correction. With the runtime the only corrected field, the committed file gained a
    /// correction that corrects nothing and the owner was told it was one.
    /// <para>
    /// What is asserted is what a reader HEARS: the box is marked invalid, the error is in that box's own
    /// described-by list, and the error says what is wrong and what to do. The state sentence is asserted
    /// alongside it because the two must not repeat each other -- one says what the field holds, the other
    /// what is wrong with it.
    /// </para>
    /// <para>
    /// IT TOOK A TICK AS WELL AS A KEYSTROKE UNTIL 2026-12-25, and the name said so. The override boxes are
    /// gone, so typing the unusable value is the whole of reaching this state -- which is the state the
    /// 2026-12-22 defect was found in, reached the shorter way.
    /// </para>
    /// </remarks>
    [Fact]
    public async Task ARuntimeThatIsNotAWholeNumberIsRefusedRatherThanDroppedInSilence()
    {
        await using var screen = new Screen(RecordStoreReader.Write(RecordStore.Empty));
        var cut = screen.Chosen();

        const string panel = "episode-s1-e1";

        cut.Find($"#{panel}-runtime").Input("fifty");
        cut.Find($"#{panel} button.episode-save").Click();

        // NOTHING WAS WRITTEN AND NOTHING SAYS IT WAS, by either route out of this screen.
        Assert.Empty(screen.Written);
        Assert.Empty(screen.Downloaded);
        Assert.Equal("", cut.Find($"#{panel}-outcome").TextContent.Trim());

        var box = cut.Find($"#{panel}-runtime");

        Assert.Equal("true", box.GetAttribute("aria-invalid"));
        Assert.Contains($"{panel}-runtime-error", box.GetAttribute("aria-describedby")!, StringComparison.Ordinal);
        Assert.Contains($"{panel}-runtime-state", box.GetAttribute("aria-describedby")!, StringComparison.Ordinal);

        // WHAT IS WRONG AND WHAT TO DO, never "Invalid", and not carried by a colour or an icon.
        Assert.Equal("Enter a whole number, for example 126.", cut.Find($"#{panel}-runtime-error").TextContent.Trim());

        // And the state sentence says what the field HOLDS, quoted as typed, so neither repeats the other.
        Assert.Equal("Overridden to \"fifty\".", cut.Find($"#{panel}-runtime-state").TextContent.Trim());

        // The fields the owner never typed into are not marked, so the press did not turn the whole panel red.
        Assert.Null(cut.Find($"#{panel}-title").GetAttribute("aria-invalid"));
        Assert.Empty(cut.FindAll($"#{panel}-title-error"));
    }

    // ---------------------------------------------------------------- THREE TESTS RETIRED ON 2026-12-25
    //
    // The four override checkboxes went at the owner's request -- he only ever sets values -- and three tests
    // here went with them, named so a reader looking for them in the history knows what to look for:
    //
    //   ATickedRuntimeWithAnEmptyBoxIsRefusedAsWell -- it ticked the runtime, emptied the box and pinned
    //     "Overridden, but no value is entered yet." as the error. That state needed a control saying
    //     "overridden" while the box said nothing, and no field on this screen has one now: an empty runtime
    //     box is simply not a correction. The sentence itself is still live, on the record form's Match
    //     field, and RecordFormTests pins it there.
    //
    //   AValueTypedWithTheOverrideBoxClearIsReportedRatherThanDropped -- it pinned the four messages of the
    //     form "This value is not saved while Override <field> is clear. Tick that box to save it, or clear
    //     this field." and the four -override elements. The condition it described cannot arise: a typed
    //     value IS the override, so there is nothing to warn about and no message naming a control that is
    //     gone.
    //
    //   AnOverviewTickedOverAnEmptyBoxIsPublishedAsDeliberatelyBlank -- it pinned "Overridden to empty." and
    //     a written Overview of "". THIS IS THE CAPABILITY BEING GIVEN UP and it retires with it, which is
    //     the one thing in this file worth saying twice: publishing an episode as deliberately without an
    //     overview is no longer something the screen can say. The store still reads a hand-written "" and
    //     the build still treats it as an assertion; only the editor's way of writing one has gone.
    //
    // What replaces them is the guard below, which the record form has had all along.

    /// <summary>
    /// No two controls in one episode panel answer to the same words, and every one of them answers to
    /// something.
    /// </summary>
    /// <remarks>
    /// <b>THE ONE GUARD THE RECORD FORM HAS AND THIS SCREEN DID NOT.</b>
    /// <c>RecordFormTests.EachExtraRowIsItsOwnGroupAndItsRemoveButtonNamesItsField</c> ends by running this
    /// over <c>div.record-form</c>; nothing in this file ran it over an episode panel, so the collision the
    /// record form refuses by test was refused here only by <c>FieldDraft.Label</c> and
    /// <c>FieldDraft.OverrideLabel</c> happening to differ. There was no collision -- the box was named
    /// "Override runtime" and the input "Runtime in minutes" -- and with the box gone there is one control a
    /// field, so what this pins is that it STAYS one name a control as fields are added.
    /// <para>
    /// ONE PANEL AND NOT THE WHOLE SCREEN, which is the same scope the record form uses. Every episode in
    /// the series renders its own panel with the same four captions, so a screen-wide uniqueness check would
    /// fail on correct markup: "Episode title" is meant to appear once per episode. The extras rows are
    /// added here because their captions are numbered per row, which is the part of the naming that CAN
    /// collide, and the add and save controls come with the panel.
    /// </para>
    /// </remarks>
    [Fact]
    public async Task NoTwoControlsInOneEpisodePanelShareAnAccessibleName()
    {
        await using var screen = new Screen(RecordStoreReader.Write(RecordStore.Empty));
        var cut = screen.Chosen();

        const string panel = "episode-s1-e1";

        // Two extras rows, because one would never show two numbered captions beside each other and the
        // numbering is the half that has to stay unique.
        cut.Find($"#{panel} button.episode-add").Click();
        cut.Find($"#{panel} button.episode-add").Click();

        var open = cut.Find($"#{panel}");
        var controls = MarkupRules.InteractiveElements(open);

        // The scan read the panel: four fields, two extras rows of two boxes each, add and save.
        Assert.Equal(10, controls.Count);

        var names = controls.Select(MarkupRules.AccessibleName).ToList();

        Assert.All(names, n => Assert.False(string.IsNullOrWhiteSpace(n)));
        Assert.Equal(names.Count, names.Distinct(StringComparer.OrdinalIgnoreCase).Count());
    }

    /// <remarks>
    /// <b>TWO ROWS WITH ONE NAME WERE COLLAPSED IN SILENCE.</b> <c>ExtraRow.Map</c> assigns through the
    /// indexer, so the second row replaced the first and the save reported success having dropped a field
    /// the owner typed -- no exception, no review line, nothing. The LATER row carries the error, because it
    /// is the one he just typed, and the earlier one is left unmarked.
    /// </remarks>
    [Fact]
    public async Task TwoExtraFieldsWithOneNameAreRefusedRatherThanCollapsed()
    {
        await using var screen = new Screen(RecordStoreReader.Write(RecordStore.Empty));
        var cut = screen.Chosen();

        const string panel = "episode-s1-e1";

        cut.Find($"#{panel} button.episode-add").Click();
        cut.Find($"#{panel} button.episode-add").Click();

        cut.Find($"#{panel}-extra-1-name").Input("Format");
        cut.Find($"#{panel}-extra-1-value").Input("4K");
        cut.Find($"#{panel}-extra-2-name").Input("Format");
        cut.Find($"#{panel}-extra-2-value").Input("Blu-ray");

        cut.Find($"#{panel} button.episode-save").Click();

        Assert.Empty(screen.Written);
        Assert.Equal(
            "Another field above is already called \"Format\". Give each extra field its own name.",
            cut.Find($"#{panel}-extra-2-error").TextContent.Trim());

        // The first row is the one that would have survived the collapse, so it is not what is wrong.
        Assert.Empty(cut.FindAll($"#{panel}-extra-1-error"));
    }

    /// <remarks>
    /// A row with a value and no name reaches <c>ExtraRow.Map</c> as the key <c>""</c>, which the record
    /// store's reader refuses by name. Caught in the field, so the owner is marked at the box rather than
    /// handed an operation-level sentence about a file with nothing identified in it.
    /// </remarks>
    [Fact]
    public async Task AnExtraFieldWithAValueAndNoNameIsRefusedAtTheBox()
    {
        await using var screen = new Screen(RecordStoreReader.Write(RecordStore.Empty));
        var cut = screen.Chosen();

        const string panel = "episode-s1-e1";

        cut.Find($"#{panel} button.episode-add").Click();
        cut.Find($"#{panel}-extra-1-value").Input("4K");
        cut.Find($"#{panel} button.episode-save").Click();

        Assert.Empty(screen.Written);
        Assert.Equal(
            "Give this field a name, or clear its value. The name is what the site would show.",
            cut.Find($"#{panel}-extra-1-error").TextContent.Trim());
    }

    // A LITERAL, including the trailing "-1": that is the Stray row's bucket number, and RowId's whole
    // purpose is that the number is there. Folding the name here the way the screen folds it would be the
    // same expression on both sides of every assertion that uses this.
    private const string RowId = "episode-row-cold-open-1";

    /// <remarks>
    /// <b>A REFUSAL BELONGS TO THE ROW THAT WAS PRESSED, and two rows whose names fold together are the
    /// case that decides it.</b> The ids are lower-cased with every non-alphanumeric character turned into
    /// a hyphen, so without the row's bucket number in them "Cold Open" and "COLD OPEN" would be one id --
    /// one fieldset id, one outcome paragraph, one described-by target, one reference slot and one aim for
    /// two sets of selects. The owner would press Place on the second and read the answer under the first
    /// as well, and a duplicate id is an accessibility failure on its own account.
    /// <para>
    /// The ids are LITERALS, both of them. Calling the screen's own derivation for the expected side would
    /// pass over any derivation at all, this one included.
    /// </para>
    /// <para>
    /// RowAlreadyPlaced is the refusal used: a correction already spends the second row on a slot of its
    /// own, so the press is refused and the only question left is WHERE the sentence lands.
    /// </para>
    /// </remarks>
    [Fact]
    public async Task TwoStrayRowsWhoseNamesFoldTogetherAreStillTwoRowsInTheMarkup()
    {
        await using var screen = new Screen(
            StoreWith(EpisodeDraft.Placement("COLD OPEN", 2, 1)), show: FoldingStrayNames());
        var cut = screen.Chosen();

        Assert.Equal(
            ["episode-row-cold-open-1", "episode-row-cold-open-2"],
            cut.FindAll("fieldset.episode-stray").Select(f => f.GetAttribute("id")).ToList());

        Aim(cut, "1", "1", "episode-row-cold-open-2");
        cut.Find("#episode-row-cold-open-2 button.episode-save").Click();

        Assert.Contains(
            "Another correction already places",
            cut.Find("#episode-row-cold-open-2-outcome").TextContent, StringComparison.Ordinal);
        Assert.Contains(
            "COLD OPEN", cut.Find("#episode-row-cold-open-2-outcome").TextContent, StringComparison.Ordinal);
        Assert.Equal("", cut.Find("#episode-row-cold-open-1-outcome").TextContent.Trim());
    }

    private const string PilotWarning =
        "Season 1 episode 1, \"Pilot\", is already filled by a purchase. Placing \"Cold Open\" into it sends "
        + "that purchase back to the unplaced purchases at the next build.";

    private static string? DescribedBy(IRenderedComponent<EpisodeScreen> cut, string selector) =>
        cut.Find(selector).GetAttribute("aria-describedby");

    [Fact]
    public async Task AFilledEpisodeIsSaidBeforeThePressAndThePressStillPlaces()
    {
        await using var screen = new Screen(RecordStoreReader.Write(RecordStore.Empty));
        var cut = screen.Chosen();
        Aim(cut);

        Assert.Equal(PilotWarning, cut.Find($"#{RowId}-displaces").TextContent.Trim());
        Assert.Equal($"{RowId}-displaces", DescribedBy(cut, $"#{RowId}-season"));
        Assert.Equal($"{RowId}-displaces", DescribedBy(cut, $"#{RowId}-episode"));
        Assert.Equal($"{RowId}-displaces episode-grant", DescribedBy(cut, $"#{RowId} button.episode-save"));
        Assert.Null(cut.Find($"#{RowId} button.episode-save").GetAttribute("aria-disabled"));

        cut.Find($"#{RowId} button.episode-save").Click();

        var placed = Assert.Single(Assert.Single(Saved(screen).Series).Episodes);
        Assert.Equal((1, 1, Stray), (placed.Season, placed.Episode, placed.Row));

        // The slot now carries a correction, so it is no longer offered and there is nothing left to warn
        // about.
        Assert.Empty(cut.FindAll($"#{RowId}-displaces"));
        Assert.Equal(
            $"{RowId}-outcome {RowId}-placed {RowId}-unchosen episode-grant",
            DescribedBy(cut, $"#{RowId} button.episode-save"));
    }

    /// <remarks>The control for the test above, which passes for a build that warns about every slot.</remarks>
    [Fact]
    public async Task AnEmptyEpisodeCarriesNoWarningAndTheWarningFollowsTheSelects()
    {
        await using var screen = new Screen(RecordStoreReader.Write(RecordStore.Empty), show: FirstSlotFree());
        var cut = screen.Chosen();
        Aim(cut);

        Assert.Empty(cut.FindAll($"#{RowId}-displaces"));
        Assert.Null(DescribedBy(cut, $"#{RowId}-season"));
        Assert.Null(DescribedBy(cut, $"#{RowId}-episode"));
        Assert.Equal("episode-grant", DescribedBy(cut, $"#{RowId} button.episode-save"));

        cut.Find($"#{RowId}-episode").Change("3");

        Assert.StartsWith("Season 1 episode 3, \"The Missing One\",",
            cut.Find($"#{RowId}-displaces").TextContent.Trim(), StringComparison.Ordinal);
        Assert.Equal($"{RowId}-displaces episode-grant", DescribedBy(cut, $"#{RowId} button.episode-save"));

        cut.Find($"#{RowId}-episode").Change("1");

        Assert.Empty(cut.FindAll($"#{RowId}-displaces"));
        Assert.Equal("episode-grant", DescribedBy(cut, $"#{RowId} button.episode-save"));
    }

    /// <remarks>The answer to the press just made is read ahead of the sentence that was already standing.</remarks>
    [Fact]
    public async Task AFailedSaveIsDescribedAheadOfTheStandingWarning()
    {
        await using var screen = new Screen(RecordStoreReader.Write(RecordStore.Empty), writes: false);
        var cut = screen.Chosen();

        Aim(cut);
        cut.Find($"#{RowId} button.episode-save").Click();

        Assert.Equal($"{RowId}-outcome {RowId}-displaces episode-grant", DescribedBy(cut, $"#{RowId} button.episode-save"));
    }

    // ------------------------------------------------------------ the folder

    private const string Save = $"#{RowId} button.episode-save";

    private static string Grant(IRenderedComponent<EpisodeScreen> cut) =>
        cut.Find("#episode-grant").TextContent.Trim();

    private static List<IElement> Saves(IRenderedComponent<EpisodeScreen> cut) =>
        cut.FindAll("button.episode-save").ToList();

    /// <remarks>The script holds no folder until it is asked for its status, so the ask is the fix.</remarks>
    [Fact]
    public async Task ARememberedGrantIsPickedUpOnLoadWithoutAPress()
    {
        await using var screen = new Screen(RecordStoreReader.Write(RecordStore.Empty));
        screen.Render();

        Assert.Single(screen.Module.Invocations, i => i.Identifier == "status");
        Assert.DoesNotContain(screen.Module.Invocations, i => i.Identifier is "grant" or "reconfirm");
        Assert.Equal(0, screen.Source.IndexFetches);
    }

    [Fact]
    public async Task WithNoFolderEverChosenTheScreenSaysSoBeforeThePressAndThePressDoesNothing()
    {
        await using var screen = new Screen(folder: null);
        var cut = screen.Chosen();

        // Aimed, so the folder is the only thing left to make the press unavailable.
        Aim(cut);
        Aim(cut, rowId: SecondRowId);

        Assert.Equal(EpisodeScreen.NoFolderSentence, Grant(cut));
        Assert.Equal(
            EpisodeScreen.ShowingSentence(Title) + " " + EpisodeScreen.NoFolderSentence,
            cut.Find("p.episode-state").TextContent.Trim());

        var folder = cut.Find("button.episode-folder");
        Assert.Equal(GameForm.ChooseFolderName, folder.TextContent.Trim());
        Assert.Equal("episode-grant", folder.GetAttribute("aria-describedby"));

        Assert.All(Saves(cut), b =>
        {
            Assert.Equal("true", b.GetAttribute("aria-disabled"));
            Assert.False(b.HasAttribute("disabled"));
            Assert.EndsWith("episode-grant", b.GetAttribute("aria-describedby"), StringComparison.Ordinal);
        });

        cut.Find(Save).Click();
        cut.Find("div.episode-panel button.episode-save").Click();

        Assert.Empty(screen.Written);
        Assert.Empty(screen.Downloaded);
        Assert.Equal("", cut.Find($"#{RowId}-outcome").TextContent.Trim());
    }

    [Fact]
    public async Task ARememberedFolderThatIsNotPermittedIsNamedAndOfferedAgain()
    {
        await using var screen = new Screen(folder: null);
        screen.Module.Setup<string?>("remembered").SetResult("Films");
        screen.Module.Setup<string?>("reconfirm").SetResult("Films");
        var cut = screen.Chosen();
        Aim(cut);

        Assert.Equal(EpisodeScreen.RenewableFolderSentence("Films"), Grant(cut));
        Assert.Equal("true", cut.Find(Save).GetAttribute("aria-disabled"));
        Assert.Equal(GameForm.RenewFolderName("Films"), cut.Find("button.episode-folder").TextContent.Trim());

        cut.Find("button.episode-folder").Click();

        Assert.Equal("Saving to: Films", Grant(cut));
        Assert.DoesNotContain(screen.Module.Invocations, i => i.Identifier == "grant");
    }

    [Fact]
    public async Task AGrantedFolderIsNamedAndSavingIsAvailable()
    {
        await using var screen = new Screen(RecordStoreReader.Write(RecordStore.Empty));
        var cut = screen.Chosen();
        Aim(cut);
        Aim(cut, rowId: SecondRowId);

        Assert.Equal("Saving to: MovieLibrary", Grant(cut));
        Assert.Equal(
            EpisodeScreen.ShowingSentence(Title), cut.Find("p.episode-state").TextContent.Trim());
        Assert.All(Saves(cut), b => Assert.Null(b.GetAttribute("aria-disabled")));
    }

    /// <remarks>A browser with no folder API saves by download, so nothing there is marked unavailable.</remarks>
    [Fact]
    public async Task WithNoFolderApiNothingIsUnavailableAndNoFolderIsAskedFor()
    {
        await using var screen = new Screen(
            RecordStoreReader.Write(RecordStore.Empty), supported: false, folder: null);
        var cut = screen.Chosen();
        Aim(cut);
        Aim(cut, rowId: SecondRowId);

        Assert.Equal(EpisodeScreen.NoApiSentence, Grant(cut));
        Assert.Empty(cut.FindAll("button.episode-folder"));
        Assert.All(Saves(cut), b => Assert.Null(b.GetAttribute("aria-disabled")));

        cut.Find(Save).Click();

        Assert.Single(screen.Downloaded);
    }

    [Fact]
    public async Task WhileASaveIsOutEverySaveSaysSoAndASecondPressIsIgnored()
    {
        await using var screen = new Screen(RecordStoreReader.Write(RecordStore.Empty));
        var write = screen.Module.Setup<bool>("writeText", _ => true);
        var cut = screen.Chosen();
        Aim(cut);
        Aim(cut, rowId: SecondRowId);

        cut.Find(Save).Click();

        Assert.Equal(EpisodeScreen.SavingSentence, Grant(cut));
        Assert.All(Saves(cut), b => Assert.Equal("true", b.GetAttribute("aria-disabled")));

        cut.Find("div.episode-panel button.episode-save").Click();
        Assert.Single(screen.Written);

        write.SetResult(true);
        cut.WaitForAssertion(() => Assert.Equal("Saving to: MovieLibrary", Grant(cut)));
    }

    /// <remarks>
    /// A panel built with no folder was built from an empty store. After the grant it has to hold what the
    /// file holds, beside what was typed, or a save drops the fields he never saw.
    /// </remarks>
    [Fact]
    public async Task GrantingTheFolderReadsTheStoreKeepsTheTypingAndEnablesTheSave()
    {
        await using var screen = new Screen(store: null, folder: null);
        screen.Module.Setup<string?>("grant").SetResult("MovieLibrary");
        var cut = screen.Chosen();
        Aim(cut, "1", "3");

        cut.Find("#episode-s1-e1-title").Input("Typed before the grant");
        cut.Find("#episode-s1-e1 button.episode-add").Click();
        cut.Find("#episode-s1-e1-extra-1-name").Input("Disc");
        cut.Find("#episode-s1-e1-extra-1-value").Input("2");
        screen.Module.Setup<string?>("readText", RecordStoreReader.DefaultFileName)
            .SetResult(StoreWith(new EpisodeOverride(1, 1, Runtime: 44, Tmdb: new EpisodeTmdb(Runtime: 52))));

        var moves = screen.Focuses.Count;
        cut.Find("button.episode-folder").Click();

        Assert.Equal("Saving to: MovieLibrary", Grant(cut));
        Assert.Equal(EpisodeScreen.ShowingSentence(Title), cut.Find("p.episode-state").TextContent.Trim());
        Assert.Equal("44", cut.Find("#episode-s1-e1-runtime").GetAttribute("value"));
        Assert.Equal(moves + 1, screen.Focuses.Count);
        Assert.Null(cut.Find(Save).GetAttribute("aria-disabled"));

        cut.Find("#episode-s1-e1-title").Closest("div.episode-panel")!.QuerySelector("button.episode-save")!.Click();

        var written = Assert.Single(Assert.Single(Saved(screen).Series).Episodes);
        Assert.Equal(("Typed before the grant", 44), (written.Title, written.Runtime));
        Assert.Equal("2", written.Extra!["Disc"]);
    }

    [Fact]
    public async Task ADismissedPickerSaysNothingWasChosen()
    {
        await using var screen = new Screen(folder: null);
        var cut = screen.Chosen();

        cut.Find("button.episode-folder").Click();

        Assert.Contains(GameEditor.NoFolderChosenSentence, cut.Markup.Replace("&#x27;", "'"), StringComparison.Ordinal);
        Assert.Equal(EpisodeScreen.NoFolderSentence, Grant(cut));
    }

    /// <remarks>The script drops its handle while the picker is up, so the screen asks again what stands.</remarks>
    [Fact]
    public async Task ADismissedPickerThatCostTheFolderMakesTheSavesUnavailable()
    {
        await using var screen = new Screen(RecordStoreReader.Write(RecordStore.Empty));
        var cut = screen.Chosen();
        Aim(cut);

        screen.Module.Setup<string?>("status").SetResult(null);
        cut.Find("button.episode-folder").Click();

        Assert.Equal(EpisodeScreen.NoFolderSentence, Grant(cut));
        Assert.Equal("true", cut.Find(Save).GetAttribute("aria-disabled"));
    }

    [Fact]
    public async Task OpeningBeforeTheFolderHasAnsweredDoesNotReadTheStoreWithoutIt()
    {
        await using var screen = new Screen(RecordStoreReader.Write(RecordStore.Empty));
        var status = screen.Module.Setup<string?>("status");
        var cut = screen.Render();

        cut.Find("button.episode-open").Click();
        Assert.DoesNotContain(screen.Module.Invocations, i => i.Identifier == "readText");

        status.SetResult("MovieLibrary");
        cut.WaitForAssertion(
            () => Assert.Single(screen.Module.Invocations, i => i.Identifier == "readText"));
    }

    // ------------------------------------------------------------ choosing the slot

    /// <summary>
    /// Season 1 lists an owned episode and two free ones; season 2 lists one owned episode under the same
    /// number as season 1's first.
    /// </summary>
    private static ShowRecord Slots() => new(
        1, Title, Slug, null, 2015, "TV-14",
        [
            new SeasonRecord(0, 2, 2, [Ep(1, Stray), Ep(2, "Another Stray Row")]),
            new SeasonRecord(1, 1, 3,
                [Ep(1, "Pilot"), Ep(2, "Day 8: 12 Noon - 1:00 P.M.") with { O = false }, Ep(3, "Three") with { O = false }]),
            new SeasonRecord(2, 1, 1, [Ep(1, "Return")]),
        ],
        2, 4, 0);

    private static string CorrectedTitle(int season, int episode) => "Corrected " + season + "-" + episode;

    private static EpisodeOverride Claim(int season, int episode) =>
        new(season, episode, Title: CorrectedTitle(season, episode), Tmdb: new EpisodeTmdb("Was"));

    private static List<string> Texts(IRenderedComponent<EpisodeScreen> cut, string part) =>
        cut.Find($"#{RowId}-{part}").QuerySelectorAll("option").Select(o => o.TextContent).ToList();

    /// <remarks>
    /// An owned episode accepts a placement and a corrected one refuses it, so the first is offered and the
    /// second is not.
    /// </remarks>
    [Fact]
    public async Task TheEpisodeSelectOffersOwnedAndFreeEpisodesAndNotACorrectedOne()
    {
        await using var screen = new Screen(StoreWith(Claim(1, 3)), show: Slots());
        var cut = screen.Chosen();

        cut.Find($"#{RowId}-season").Change("1");

        Assert.Equal(["", "1", "2"], Options(cut, "episode"));
        Assert.Equal(
            ["Choose an episode", "1: Pilot", "2: Day 8: 12 Noon - 1:00 P.M."], Texts(cut, "episode"));
    }

    /// <remarks>
    /// The number is the length of the list the option opens, so an owned episode counts and a corrected one
    /// does not.
    /// </remarks>
    [Fact]
    public async Task ASeasonOptionSaysHowManyOfItsEpisodesCanBePlaced()
    {
        await using var screen = new Screen(RecordStoreReader.Write(RecordStore.Empty), show: Slots());
        var cut = screen.Chosen();

        Assert.Equal(
            ["Choose a season", "Season 1 - 3 of 3 can be placed", "Season 2 - 1 of 1 can be placed"],
            Texts(cut, "season"));

        await using var claimed = new Screen(StoreWith(Claim(1, 3)), show: Slots());
        var after = claimed.Chosen();
        after.Find($"#{RowId}-season").Change("1");

        Assert.Equal("Season 1 - 2 of 3 can be placed", Texts(after, "season")[1]);
        Assert.Equal(2, Options(after, "episode").Count(v => v.Length > 0));
    }

    [Theory]
    [InlineData(1, 3)]
    [InlineData(2, 2, 3)]
    public async Task ASeasonWithSomeEpisodesCorrectedSaysHowManyAreLeftOut(int count, params int[] corrected)
    {
        await using var screen = new Screen(
            StoreWith([.. corrected.Select(e => Claim(1, e))]), show: Slots());
        var cut = screen.Chosen();

        cut.Find($"#{RowId}-season").Change("1");

        Assert.Equal(
            EpisodeScreen.LeftOutSentence(1, count), cut.Find($"#{RowId}-left-out").TextContent.Trim());
        Assert.Equal($"{RowId}-left-out", DescribedBy(cut, $"#{RowId}-season"));
        Assert.Equal($"{RowId}-left-out", DescribedBy(cut, $"#{RowId}-episode"));
    }

    /// <remarks>
    /// Season 2 holds no correction while season 1 does, so the sentence must follow the chosen season and
    /// not the series.
    /// </remarks>
    [Fact]
    public async Task ASeasonWithNothingCorrectedSaysNothingAboutEpisodesLeftOut()
    {
        await using var screen = new Screen(StoreWith(Claim(1, 3)), show: Slots());
        var cut = screen.Chosen();

        void Absent()
        {
            Assert.Empty(cut.FindAll($"#{RowId}-left-out"));
            Assert.DoesNotContain("left out", cut.Find($"#{RowId}").TextContent);
        }

        Absent();
        cut.Find($"#{RowId}-season").Change("2");
        Absent();
        cut.Find($"#{RowId}-season").Change("1");
        Assert.Single(cut.FindAll($"#{RowId}-left-out"));
        cut.Find($"#{RowId}-season").Change("");
        Absent();
    }

    [Fact]
    public async Task NeitherSelectArrivesAnsweredAndPlaceIsUnavailableUntilBothAre()
    {
        await using var screen = new Screen(RecordStoreReader.Write(RecordStore.Empty), show: Slots());
        var cut = screen.Chosen();

        // The sentence names what is still outstanding, which changes once the season is answered.
        void Unavailable(string outstanding = EpisodeScreen.UnchosenSentence)
        {
            Assert.Equal("true", cut.Find(Save).GetAttribute("aria-disabled"));
            Assert.Equal($"{RowId}-unchosen episode-grant", DescribedBy(cut, Save));
            Assert.Equal(outstanding, cut.Find($"#{RowId}-unchosen").TextContent);
            cut.Find(Save).Click();
            Assert.Empty(screen.Written);
            Assert.Equal("", cut.Find($"#{RowId}-outcome").TextContent.Trim());
        }

        Assert.Equal("", Selected(cut, "season"));
        Assert.Equal("", Selected(cut, "episode"));
        Unavailable();

        cut.Find($"#{RowId}-season").Change("1");
        Assert.Equal("", Selected(cut, "episode"));
        Unavailable(EpisodeScreen.UnchosenEpisodeSentence);

        cut.Find($"#{RowId}-episode").Change("2");
        Assert.Null(cut.Find(Save).GetAttribute("aria-disabled"));
        Assert.Empty(cut.FindAll($"#{RowId}-unchosen"));

        // Going back to either prompt takes the answer away again.
        cut.Find($"#{RowId}-episode").Change("");
        Unavailable(EpisodeScreen.UnchosenEpisodeSentence);
        cut.Find($"#{RowId}-episode").Change("2");
        cut.Find($"#{RowId}-season").Change("");
        Assert.Equal("", Selected(cut, "episode"));
        Unavailable();
    }

    [Fact]
    public async Task AChosenEpisodeSurvivesAChangeToASeasonThatOffersItsNumber()
    {
        await using var screen = new Screen(RecordStoreReader.Write(RecordStore.Empty), show: Slots());
        var cut = screen.Chosen();

        Aim(cut, "1", "1");
        cut.Find($"#{RowId}-season").Change("2");

        Assert.Equal("1", Selected(cut, "episode"));
        Assert.Null(cut.Find(Save).GetAttribute("aria-disabled"));
    }

    /// <remarks>Another row's save claims the episode this row was aimed at.</remarks>
    [Fact]
    public async Task AnEpisodeThatASaveHasClaimedIsLetGoByEveryRowAimedAtIt()
    {
        await using var screen = new Screen(RecordStoreReader.Write(RecordStore.Empty), show: Slots());
        var cut = screen.Chosen();

        Aim(cut, "1", "2");
        Aim(cut, "1", "2", SecondRowId);
        cut.Find(Save).Click();

        Assert.Single(screen.Written);
        Assert.Equal("", Selected(cut, "episode"));
        Assert.Equal("1", Selected(cut, "season"));
        Assert.Equal("true", cut.Find($"#{SecondRowId} button.episode-save").GetAttribute("aria-disabled"));
        Assert.DoesNotContain("2", cut.Find($"#{SecondRowId}-episode").QuerySelectorAll("option")
            .Select(o => o.GetAttribute("value")));
    }

    [Fact]
    public async Task ASeasonWhoseEveryEpisodeIsCorrectedSaysSoAndAsksForAnother()
    {
        await using var screen = new Screen(StoreWith(Claim(2, 1)), show: Slots());
        var cut = screen.Chosen();

        cut.Find($"#{RowId}-season").Change("2");

        Assert.Empty(cut.FindAll($"#{RowId}-episode"));
        Assert.Equal(EpisodeScreen.CorrectedSeasonSentence(2), cut.Find($"#{RowId}-nowhere").TextContent.Trim());
        Assert.Empty(cut.FindAll($"#{RowId}-left-out"));
        Assert.Equal($"{RowId}-nowhere", DescribedBy(cut, $"#{RowId}-season"));
        Assert.Equal($"{RowId}-nowhere episode-grant", DescribedBy(cut, Save));
        Assert.Equal("true", cut.Find(Save).GetAttribute("aria-disabled"));
    }

    [Fact]
    public async Task ASeriesWhoseEveryEpisodeIsCorrectedRendersASentenceAndNoControls()
    {
        await using var screen = new Screen(
            StoreWith(Claim(1, 1), Claim(1, 2), Claim(1, 3), Claim(2, 1)), show: Slots());
        var cut = screen.Chosen();

        Assert.Empty(cut.FindAll($"#{RowId} select"));
        Assert.Empty(cut.FindAll(Save));
        Assert.Equal(
            EpisodeScreen.EveryEpisodeCorrectedSentence, cut.Find($"#{RowId}-nowhere").TextContent.Trim());
    }

    /// <remarks>
    /// Published titles run past two hundred characters and an option cannot wrap. The expected strings are
    /// built from counts written here, not from the screen's limit.
    /// </remarks>
    [Fact]
    public async Task AnEpisodeOptionNamesTheEpisodeAndALongOneIsCutAndMarked()
    {
        var whole = new string('a', 57);
        var over = new string('b', 58);
        var pair = new string('c', 55) + "\U0001F600" + "tail";

        var show = Slots() with
        {
            Seasons =
            [
                Slots().Seasons[0],
                new SeasonRecord(1, 0, 4, [Ep(1, whole), Ep(2, over), Ep(3, pair), Ep(4, " ")]),
            ],
        };

        await using var screen = new Screen(RecordStoreReader.Write(RecordStore.Empty), show: show);
        var cut = screen.Chosen();
        cut.Find($"#{RowId}-season").Change("1");

        Assert.Equal(
            [
                "Choose an episode",
                "1: " + whole,
                "2: " + new string('b', 56) + "\u2026",
                "3: " + new string('c', 55) + "\u2026",
                "4",
            ],
            Texts(cut, "episode"));
    }

    private const string SecondRowId = "episode-row-another-stray-row-2";

    private static void Aim(
        IRenderedComponent<EpisodeScreen> cut, string season = "1", string episode = "1", string rowId = RowId)
    {
        cut.Find($"#{rowId}-season").Change(season);
        cut.Find($"#{rowId}-episode").Change(episode);
    }

    private static List<string> Options(IRenderedComponent<EpisodeScreen> cut, string part) =>
        cut.Find($"#{RowId}-{part}").QuerySelectorAll("option").Select(o => o.GetAttribute("value")!).ToList();

    /// <summary>
    /// The one option the select marks as chosen, and it says so rather than throwing on the empty case: a
    /// select showing a number nothing chose is the defect, and "sequence contains no elements" does not name
    /// it.
    /// </summary>
    private static string Selected(IRenderedComponent<EpisodeScreen> cut, string part)
    {
        var options = cut.Find($"#{RowId}-{part}").QuerySelectorAll("option");
        var marked = options.Where(o => o.HasAttribute("selected")).Select(o => o.GetAttribute("value")!).ToList();

        Assert.True(marked.Count == 1,
            $"The {part} select must mark exactly one option as chosen, or it shows a number nothing chose. "
            + $"It marks {marked.Count} of its {options.Length} option(s): "
            + string.Join(", ", options.Select(o => o.GetAttribute("value"))));

        return marked[0];
    }

    // ------------------------------------------------------------ a placement, seen and undone

    private const string Placed = $"#{RowId}-placed";
    private const string Undo = $"#{RowId} button.episode-undo";

    /// <remarks>
    /// The whole sentence and not two digits: the row's own season options hold digits whatever the store says.
    /// The second row is the other half, since a screen that marked every row would pass the first.
    /// </remarks>
    [Fact]
    public async Task APlacedRowSaysWhereItWasPlacedAndAnUnplacedOneSaysNothing()
    {
        await using var screen = new Screen(StoreWith(EpisodeDraft.Placement(Stray, 1, 3)));
        var cut = screen.Chosen();

        Assert.Equal(
            EpisodeScreen.PlacedSentence(Stray, "season 1 episode 3, \"The Missing One\"", 1),
            cut.Find(Placed).TextContent.Trim());
        Assert.NotNull(cut.Find(Undo));
        Assert.Equal($"{RowId}-placed episode-grant", DescribedBy(cut, Undo));
        Assert.Equal($"{RowId}-placed", DescribedBy(cut, $"#{RowId}-season"));
        Assert.Contains($"{RowId}-placed", DescribedBy(cut, Save)!, StringComparison.Ordinal);

        var other = cut.Find($"#{SecondRowId}");
        Assert.Null(other.QuerySelector("p.episode-placed"));
        Assert.Null(other.QuerySelector("button.episode-undo"));
        Assert.Single(cut.FindAll("button.episode-undo"));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ACorrectionThatPlacesNoPurchaseMarksNoRow(bool disowned)
    {
        var correction = disowned ? new EpisodeOverride(1, 3, Row: Stray, Owned: false) : Claim(1, 3);

        await using var screen = new Screen(StoreWith(correction));
        var cut = screen.Chosen();

        Assert.Empty(cut.FindAll("p.episode-placed"));
        Assert.Empty(cut.FindAll("button.episode-undo"));
    }

    [Fact]
    public async Task APlacementOnASlotTheSeriesDoesNotListIsStillMarkedByItsNumbers()
    {
        await using var screen = new Screen(StoreWith(EpisodeDraft.Placement(Stray, 8, 21)));
        var cut = screen.Chosen();

        Assert.Equal(
            EpisodeScreen.PlacedSentence(Stray, "season 8 episode 21", 1), cut.Find(Placed).TextContent.Trim());
    }

    [Fact]
    public async Task ASeriesWithNothingLeftToPlaceIntoStillMarksAndUndoes()
    {
        await using var screen = new Screen(
            StoreWith(EpisodeDraft.Placement(Stray, 1, 1), Claim(1, 3), Claim(2, 4)));
        var cut = screen.Chosen();

        Assert.NotNull(cut.Find($"#{RowId}-nowhere"));
        Assert.NotNull(cut.Find(Placed));
        Assert.NotNull(cut.Find(Undo));
    }

    [Fact]
    public async Task TwoPurchasesOfOneNameSayTheCorrectionTakesOnlyOne()
    {
        var show = Show();
        show = show with { Seasons = [show.Seasons[0] with { Eps = [Ep(1, Stray), Ep(2, Stray)] }, .. show.Seasons[1..]] };

        await using var screen = new Screen(StoreWith(EpisodeDraft.Placement(Stray, 1, 3)), show: show);
        var cut = screen.Chosen();

        Assert.Equal(
            EpisodeScreen.PlacedSentence(Stray, "season 1 episode 3, \"The Missing One\"", 2),
            cut.Find(Placed).TextContent.Trim());
    }

    [Fact]
    public async Task APlacementMadeNowIsMarkedAtOnce()
    {
        await using var screen = new Screen(RecordStoreReader.Write(RecordStore.Empty));
        var cut = screen.Chosen();
        Assert.Empty(cut.FindAll("p.episode-placed"));

        Aim(cut, "1", "3");
        cut.Find(Save).Click();

        Assert.NotNull(cut.Find(Placed));
        Assert.Single(cut.FindAll("p.episode-placed"));
    }

    private const string First = "episode-s1-e1";

    /// <summary>A correction to season 1 episode 1 that says something in every field the panel shows.</summary>
    private static EpisodeOverride Full() => new(
        1, 1, Extra: new Dictionary<string, string> { ["Disc"] = "2", ["Shelf"] = "top" },
        Title: "Pilot, Restored", Air: "2015-04-28", Runtime: 50, Overview: "His own overview.",
        Tmdb: new EpisodeTmdb("Pilot", "2015-04-27", 52, "Today's overview."));

    private static void FileNowSays(Screen screen, string? store) =>
        screen.Module.Setup<string?>("readText", RecordStoreReader.DefaultFileName).SetResult(store);

    private static void SaveFirst(IRenderedComponent<EpisodeScreen> cut) =>
        cut.Find($"#{First} button.episode-save").Click();

    private static string SaidByFirst(IRenderedComponent<EpisodeScreen> cut) =>
        cut.Find($"#{First}-outcome").TextContent.Trim();

    /// <remarks>
    /// The correction is parsed again at the press, so it is never the object the screen held: an extra field
    /// or a listing of what TMDB lacked is enough to make the two records unequal. The order of the extra
    /// fields in the file is nothing a field shows.
    /// </remarks>
    [Theory]
    [InlineData("extra field")]
    [InlineData("extra fields reordered")]
    [InlineData("listed as not given")]
    public async Task ASaveReplacesTheCorrectionItsSlotAlreadyHas(string holding)
    {
        var onFile = holding == "listed as not given"
            ? new EpisodeOverride(1, 1, Runtime: 50, Tmdb: new EpisodeTmdb(GaveNothing: ["runtime"]))
            : Full();

        await using var screen = new Screen(StoreWith(onFile));
        var cut = screen.Chosen();

        if (holding == "extra fields reordered")
            FileNowSays(screen, StoreWith(onFile with
            {
                Extra = new Dictionary<string, string> { ["Shelf"] = "top", ["Disc"] = "2" },
            }));

        cut.Find($"#{First}-title").Input("Typed now");
        SaveFirst(cut);

        var written = Assert.Single(Assert.Single(Saved(screen).Series).Episodes);
        Assert.Equal(("Typed now", onFile.Runtime), (written.Title, written.Runtime));
        Assert.Equal(onFile.Extra?.Count, written.Extra?.Count);
        Assert.Equal(EpisodeScreen.CorrectedSentence, SaidByFirst(cut));
    }

    [Theory]
    [InlineData("title")]
    [InlineData("air date")]
    [InlineData("runtime")]
    [InlineData("overview")]
    [InlineData("extra value")]
    [InlineData("extra added")]
    [InlineData("removed")]
    public async Task ASaveDoesNotWriteOverACorrectionTheFileChangedUnderTheFields(string change)
    {
        var was = Full();
        var now = change switch
        {
            "title" => was with { Title = "Changed by hand" },
            "air date" => was with { Air = "2015-05-01" },
            "runtime" => was with { Runtime = 61 },
            "overview" => was with { Overview = "Changed by hand." },
            "extra value" => was with { Extra = new Dictionary<string, string> { ["Disc"] = "3", ["Shelf"] = "top" } },
            "extra added" => was with
            {
                Extra = new Dictionary<string, string> { ["Disc"] = "2", ["Shelf"] = "top", ["Box"] = "1" },
            },
            _ => null,
        };

        await using var screen = new Screen(StoreWith(was));
        var cut = screen.Chosen();
        FileNowSays(screen, now is null ? RecordStoreReader.Write(RecordStore.Empty) : StoreWith(now));

        cut.Find($"#{First}-title").Input("Typed over the old file");
        SaveFirst(cut);

        Assert.Empty(screen.Written);
        Assert.Equal(EpisodeScreen.ChangedUnderFieldsSentence, SaidByFirst(cut));
        Assert.Equal(now?.Title ?? "", cut.Find($"#{First}-title").GetAttribute("value") ?? "");

        // And it is no dead end: the fields now hold the file's own, so the change typed again is saved.
        cut.Find($"#{First}-title").Input("Typed again");
        SaveFirst(cut);

        var written = Assert.Single(Assert.Single(Saved(screen).Series).Episodes);
        Assert.Equal(("Typed again", now?.Runtime), (written.Title, written.Runtime));
        Assert.Equal(now?.Extra?.OrderBy(p => p.Key).ToList(), written.Extra?.OrderBy(p => p.Key).ToList());
    }

    [Fact]
    public async Task ASaveDoesNotWriteOverACorrectionTheFileGainedForAnUncorrectedEpisode()
    {
        await using var screen = new Screen(RecordStoreReader.Write(RecordStore.Empty));
        var cut = screen.Chosen();
        FileNowSays(screen, StoreWith(Full()));

        cut.Find($"#{First}-title").Input("Typed over nothing");
        SaveFirst(cut);

        Assert.Empty(screen.Written);
        Assert.Equal(EpisodeScreen.ChangedUnderFieldsSentence, SaidByFirst(cut));
    }

    [Fact]
    public async Task ASaveCarriesOverWhatTheFileChangedAndNoFieldShows()
    {
        var was = new EpisodeOverride(1, 1, Title: "Mine", Tmdb: new EpisodeTmdb("Pilot"));

        await using var screen = new Screen(StoreWith(was));
        var cut = screen.Chosen();
        FileNowSays(screen, StoreWith(was with { Row = Stray, Owned = true, Tmdb = new EpisodeTmdb("Retitled") }));

        cut.Find($"#{First}-title").Input("Mine again");
        SaveFirst(cut);

        var written = Assert.Single(Assert.Single(Saved(screen).Series).Episodes);
        Assert.Equal((Stray, true, "Mine again"), (written.Row, written.Owned, written.Title));
        Assert.Equal("Retitled", written.Tmdb?.Title);
    }

    [Fact]
    public async Task ASecondSaveFromTheSameFieldsReplacesTheFirst()
    {
        await using var screen = new Screen(RecordStoreReader.Write(RecordStore.Empty));
        var cut = screen.Chosen();

        cut.Find($"#{First}-title").Input("Once");
        SaveFirst(cut);
        FileNowSays(screen, screen.Written[0]);

        cut.Find($"#{First}-title").Input("Twice");
        SaveFirst(cut);

        var store = RecordStoreReader.Read(screen.Written[1], "the second write");
        Assert.Equal("Twice", Assert.Single(Assert.Single(store.Series).Episodes).Title);
    }

    [Fact]
    public async Task ASaveAfterAFailedWriteIsNotToldTheFileChanged()
    {
        await using var screen = new Screen(RecordStoreReader.Write(RecordStore.Empty), writes: false);
        var cut = screen.Chosen();

        cut.Find($"#{First}-title").Input("Kept");
        SaveFirst(cut);
        SaveFirst(cut);

        Assert.Equal(2, screen.Written.Count);
        Assert.NotEqual(EpisodeScreen.ChangedUnderFieldsSentence, SaidByFirst(cut));
    }

    /// <remarks>
    /// A browser with no folder reads no file, so there is nothing to hold the fields against, and each
    /// download is composed from nothing: the second panel's holds no trace of the first panel's.
    /// </remarks>
    [Fact]
    public async Task WithNoStoreReadASaveIsNotToldTheFileChanged()
    {
        await using var screen = new Screen(supported: false);
        var cut = screen.Chosen();

        cut.Find($"#{First}-title").Input("First panel");
        SaveFirst(cut);
        cut.Find("#episode-s1-e3-title").Input("Other panel");
        cut.Find("#episode-s1-e3 button.episode-save").Click();
        SaveFirst(cut);

        Assert.Equal(3, screen.Downloaded.Count);
        Assert.Equal(EpisodeScreen.DownloadedSentence, SaidByFirst(cut));
    }

    [Fact]
    public async Task WithNoStoreReadASaveKeepsThePlacementTheScreenLastWrote()
    {
        await using var screen = new Screen(supported: false);
        var cut = screen.Chosen();

        Aim(cut, "1", "3");
        cut.Find($"#{RowId} button.episode-save").Click();
        cut.Find("#episode-s1-e3-title").Input("Named");
        cut.Find("#episode-s1-e3 button.episode-save").Click();

        var store = RecordStoreReader.Read(screen.Downloaded[1], "the second download");
        var written = Assert.Single(Assert.Single(store.Series).Episodes);
        Assert.Equal((Stray, "Named"), (written.Row, written.Title));
    }

    [Fact]
    public async Task APlacementDoesNotWriteOverACorrectionTheFileGainedSinceItWasRead()
    {
        await using var screen = new Screen(RecordStoreReader.Write(RecordStore.Empty));
        var cut = screen.Chosen();
        Aim(cut, "1", "1");
        FileNowSays(screen, StoreWith(Full()));

        cut.Find($"#{RowId} button.episode-save").Click();

        Assert.Empty(screen.Written);
        Assert.StartsWith("Nothing was saved.", cut.Find($"#{RowId}-outcome").TextContent.Trim(),
            StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AGrantThatReadsAChangedFileDoesNotLetOldFieldsGoOverIt(bool typed)
    {
        var was = Full();

        await using var screen = new Screen(StoreWith(was));
        screen.Module.Setup<string?>("grant").SetResult("MovieLibrary");
        var cut = screen.Chosen();
        if (typed) cut.Find($"#{First}-title").Input("Typed before the grant");
        FileNowSays(screen, StoreWith(was with { Runtime = 61 }));

        cut.Find("button.episode-folder").Click();

        // Fields he changed nothing in are the file's again. Fields he changed are left as he has them.
        Assert.Equal(typed ? "50" : "61", cut.Find($"#{First}-runtime").GetAttribute("value"));
        SaveFirst(cut);

        if (typed)
        {
            Assert.Empty(screen.Written);
            Assert.Equal(EpisodeScreen.ChangedUnderFieldsSentence, SaidByFirst(cut));
        }
        else
        {
            Assert.Equal(61, Assert.Single(Assert.Single(Saved(screen).Series).Episodes).Runtime);
        }
    }

    /// <summary>A store with a placement of each row, a typed title and a second series: all but one must stay.</summary>
    private static string StoreWithNeighbours(EpisodeOverride first)
    {
        var store = RecordStoreReader.Read(
            StoreWith(
                first,
                EpisodeDraft.Placement("Another Stray Row", 2, 4),
                new EpisodeOverride(1, 1, Title: "The Rains of Castamere", Tmdb: new EpisodeTmdb("Pilot"))),
            "this fixture");

        return RecordStoreReader.Write(store with
        {
            Series =
            [
                .. store.Series,
                new SeriesEntry
                {
                    IdentityKey = IdentityKey.ForSeriesName("Another Show"),
                    Record = new RecordOverride(),
                    Episodes = [EpisodeDraft.Placement(Stray, 1, 3)],
                },
            ],
        });
    }

    [Fact]
    public async Task UndoRemovesThatOnePlacementAndNothingElse()
    {
        await using var screen = new Screen(StoreWithNeighbours(EpisodeDraft.Placement(Stray, 1, 3)));
        var cut = screen.Chosen();

        cut.Find(Undo).Click();

        var saved = Saved(screen);
        var mine = Assert.Single(saved.Series, s => s.IdentityKey == IdentityKey.ForSeriesName(Title));
        Assert.Equal(
            [(2, 4, "Another Stray Row", (string?)null), (1, 1, null, "The Rains of Castamere")],
            mine.Episodes.Select(e => (e.Season, e.Episode, e.Row, e.Title)).ToList());
        var theirs = Assert.Single(saved.Series, s => s.IdentityKey != mine.IdentityKey);
        Assert.Equal(Stray, Assert.Single(theirs.Episodes).Row);

        Assert.Empty(cut.FindAll(Placed));
        Assert.Empty(cut.FindAll(Undo));
        Assert.NotNull(cut.Find($"#{SecondRowId}-placed"));
        Assert.Equal(
            EpisodeScreen.UndoneSentence(Stray, 1, 3, keptOtherCorrections: false),
            cut.Find($"#{RowId}-outcome").TextContent.Trim());
        Assert.Single(screen.Focuses.Skip(2));
    }

    [Fact]
    public async Task UndoKeepsWhatElseThatEpisodesCorrectionSays()
    {
        var both = new EpisodeOverride(
            1, 3, Row: Stray, Owned: true, Extra: new Dictionary<string, string> { ["Disc"] = "2" },
            Title: "Fixed", Tmdb: new EpisodeTmdb("The Missing One"));

        await using var screen = new Screen(StoreWith(both));
        var cut = screen.Chosen();

        cut.Find(Undo).Click();

        var kept = Assert.Single(Assert.Single(Saved(screen).Series).Episodes);
        Assert.Null(kept.Row);
        Assert.Null(kept.Owned);
        Assert.Equal("Fixed", kept.Title);
        Assert.Equal("The Missing One", kept.Tmdb?.Title);
        Assert.Equal("2", kept.Extra?["Disc"]);
        Assert.Equal(
            EpisodeScreen.UndoneSentence(Stray, 1, 3, keptOtherCorrections: true),
            cut.Find($"#{RowId}-outcome").TextContent.Trim());
    }

    [Fact]
    public async Task UndoingASeriesOnlyCorrectionTakesItsEntryOutOfTheFile()
    {
        await using var screen = new Screen(StoreWith(EpisodeDraft.Placement(Stray, 1, 3)));
        var cut = screen.Chosen();

        cut.Find(Undo).Click();

        Assert.Empty(Saved(screen).Series);
        Assert.Empty(cut.FindAll(Placed));
    }

    [Fact]
    public async Task UndoLeavesUnsavedTypingAlone()
    {
        await using var screen = new Screen(StoreWith(EpisodeDraft.Placement(Stray, 1, 3)));
        var cut = screen.Chosen();
        cut.Find("#episode-s1-e3-title").Input("Half typed");

        cut.Find(Undo).Click();

        Assert.Equal("Half typed", cut.Find("#episode-s1-e3-title").GetAttribute("value"));
        Assert.DoesNotContain("Half typed", Assert.Single(screen.Written), StringComparison.Ordinal);
    }

    /// <remarks>
    /// The file has changed under the open screen. The mark showed season 1 episode 3, so that is all the press
    /// may remove.
    /// </remarks>
    [Theory]
    [InlineData("moved")]
    [InlineData("gone")]
    [InlineData("unreadable")]
    public async Task UndoWritesNothingWhereTheFileNoLongerSaysWhatTheRowShowed(string change)
    {
        await using var screen = new Screen(StoreWith(EpisodeDraft.Placement(Stray, 1, 3)));
        var cut = screen.Chosen();
        var now = change switch
        {
            "moved" => StoreWith(EpisodeDraft.Placement(Stray, 2, 4)),
            "gone" => RecordStoreReader.Write(RecordStore.Empty),
            _ => null,
        };
        screen.Module.Setup<string?>("readText", _ => true).SetResult(now);

        cut.Find(Undo).Click();

        Assert.Empty(screen.Written);
        Assert.Equal(
            now is null ? EpisodeScreen.UndoNotReadSentence : EpisodeScreen.NothingToUndoSentence(Stray, 1, 3),
            cut.Find($"#{RowId}-outcome").TextContent.Trim());
    }

    [Fact]
    public async Task ABrowserWithNoFolderMarksADownloadedPlacementAndOffersNoUndo()
    {
        await using var screen = new Screen(supported: false, folder: null);
        var cut = screen.Chosen();

        Aim(cut, "1", "3");
        cut.Find(Save).Click();

        Assert.NotNull(cut.Find(Placed));
        Assert.Empty(cut.FindAll("button.episode-undo"));
    }
}
