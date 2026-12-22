using System.Globalization;
using System.Text.RegularExpressions;
using Bunit;
using Microsoft.Extensions.DependencyInjection;
using MovieLibrary.Core.Identity;
using MovieLibrary.Core.Models;
using MovieLibrary.Core.Store;
using MovieLibrary.Web.Editor.Components;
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
    }

    private sealed class Screen : IAsyncDisposable
    {
        public BunitContext Context { get; } = new();

        public BunitJSModuleInterop Module { get; }

        public SeriesSource Source { get; }

        public Screen(
            string? store = null, ShowRecord? show = null, bool supported = true, bool writes = true)
        {
            Module = EditorPage.ScriptFolder(Context, supported, folder: null, storeText: store);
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
        var sheet = WebRoot.WithoutComments(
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

        // The two selects of the one row, and the episode select holds season 1's own numbers: 1 and 3.
        Assert.Equal(["1", "2"], Options(cut, "season"));
        Assert.Equal(["1", "3"], Options(cut, "episode"));

        // Changing the season rebuilds the episode select, and the number it held is not kept where the new
        // season does not list it: season 2 lists 4 alone.
        cut.Find($"#{RowId}-season").Change("2");
        Assert.Equal(["4"], Options(cut, "episode"));
        Assert.Equal("4", Selected(cut, "episode"));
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

        cut.Find($"#{RowId}-episode").Change("3");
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
    /// Each refusal reaches the owner as a sentence naming the rule, through the row's own outcome paragraph.
    /// The four cases are EpisodeDraft's, and this test proves the screen SHOWS them rather than swallowing
    /// them: a refusal nobody sees is a correction the owner thinks he made.
    /// <para><b>Two of the four cannot be produced from this screen at all, and the test says so rather than
    /// pretending otherwise.</b> The two selects offer only the seasons and episodes the series lists and
    /// never season 0, so no such slot cannot be aimed at; and a Place control exists only for a row the
    /// bucket holds, so a row the build already placed has none. For those two the assertion is that the
    /// screen offers nothing that produces them -- checked against every pair the controls really offer --
    /// and that the sentence exists anyway, because CheckPlacement is public and a refusal with no sentence
    /// is reported as an empty paragraph.</para>
    /// </remarks>
    [Theory]
    [InlineData(PlacementRefusal.NoSuchSlot)]
    [InlineData(PlacementRefusal.SlotAlreadyCorrected)]
    [InlineData(PlacementRefusal.RowAlreadyPlaced)]
    [InlineData(PlacementRefusal.NotAStrayRow)]
    public async Task ARefusedPlacementIsReportedAndNothingIsWritten(PlacementRefusal refusal)
    {
        var sentence = EpisodeDraft.Sentence(refusal, Stray);
        Assert.Contains(Stray, sentence, StringComparison.Ordinal);

        var store = refusal switch
        {
            // Another correction holds season 1 episode 1, which is where the controls start.
            PlacementRefusal.SlotAlreadyCorrected => StoreWith(EpisodeDraft.Placement("Another Stray Row", 1, 1)),

            // This row is already spent by a correction on another slot.
            PlacementRefusal.RowAlreadyPlaced => StoreWith(EpisodeDraft.Placement(Stray, 1, 3)),

            _ => RecordStoreReader.Write(RecordStore.Empty),
        };

        await using var screen = new Screen(store);
        var cut = screen.Chosen();

        if (refusal is PlacementRefusal.NoSuchSlot or PlacementRefusal.NotAStrayRow)
        {
            foreach (var season in Options(cut, "season"))
            {
                cut.Find($"#{RowId}-season").Change(season);

                foreach (var episode in Options(cut, "episode"))
                    Assert.NotEqual(
                        refusal,
                        EpisodeDraft.CheckPlacement(
                            Show(), [], Stray, int.Parse(season, CultureInfo.InvariantCulture),
                            int.Parse(episode, CultureInfo.InvariantCulture)));
            }

            Assert.Empty(screen.Written);
            return;
        }

        cut.Find($"#{RowId} button.episode-save").Click();

        var outcome = cut.Find($"#{RowId}-outcome");
        Assert.Equal(sentence, outcome.TextContent.Trim());

        // The paragraph is named by the controls only while it carries text, so the refusal is reachable from
        // the control that caused it in the same render that wrote it.
        Assert.Equal($"{RowId}-outcome", cut.Find($"#{RowId}-season").GetAttribute("aria-describedby"));

        // NOTHING WAS WRITTEN. A refusal that also saved would be the worst of both answers.
        Assert.Empty(screen.Written);
    }

    /// <remarks>
    /// <b>The one failure that must never be silent.</b> With no folder grant the write cannot happen; a save
    /// that quietly did nothing is the worst outcome available, which is why LocalDirectory throws on a write
    /// with no grant rather than no-opping.
    /// </remarks>
    [Fact]
    public async Task ASaveWithNoFolderGrantSaysSoAndDoesNotClaimToHaveSaved()
    {
        // The module is there and says the API is supported, so the write is really attempted; what it
        // answers is false, which is the lapsed-or-unreadable case LocalDirectory refuses rather than no-ops.
        await using var screen = new Screen(RecordStoreReader.Write(RecordStore.Empty), writes: false);
        var cut = screen.Chosen();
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

        cut.Find($"#{RowId} button.episode-save").Click();

        var said = cut.Find($"#{RowId}-outcome").TextContent;
        Assert.Contains("Nothing was saved", said, StringComparison.Ordinal);
        Assert.Contains("never writes over a file it could not read", said, StringComparison.Ordinal);
        Assert.Empty(screen.Written);
    }

    /// <remarks>The evidence is captured on save, so the owner never types it and cannot omit it.</remarks>
    [Fact]
    public async Task SavingAnOverwriteRecordsWhatTmdbCurrentlySays()
    {
        await using var screen = new Screen(RecordStoreReader.Write(RecordStore.Empty));
        var cut = screen.Chosen();

        const string panel = "episode-s1-e1";

        // The box is ticked and then typed into, which is the whole of the override state: a typed value with
        // the box clear writes nothing, and the field's own sentence says so.
        cut.Find($"#{panel}-title-override").Change(true);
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

    private static string RowId => "episode-row-" + Stray.ToLowerInvariant().Replace(' ', '-');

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
}
