using Bunit;
using MovieLibrary.Core.Identity;
using MovieLibrary.Core.Matching;
using MovieLibrary.Core.Models;
using MovieLibrary.Core.Store;
using MovieLibrary.Core.Text;
using MovieLibrary.Web.Editor.Store;

namespace MovieLibrary.Web.Tests;

/// <summary>The editor's load: the catalog and the store bound together, over a stub source and a scripted script.</summary>
public sealed class EditorCatalogTests
{
    private sealed class Source(
        CatalogState state, IReadOnlyList<MovieRecord> movies, CatalogMeta? meta = null) : ICatalogSource
    {
        public Task<(CatalogState State, IReadOnlyList<MovieLibrary.Core.Models.ShowSummary> Shows)> ShowsAsync() =>
            throw new NotSupportedException("This test source serves films only.");

        public Task<(CatalogState State, MovieLibrary.Core.Models.ShowRecord? Show)> ShowAsync(string slug) =>
            throw new NotSupportedException("This test source serves films only.");

        // THROWS RATHER THAN ANSWERING "no games", on the argument the series members above are written on: a
        // stub that answers with an empty collection lets a rule about games go green without ever reaching
        // one. Nothing in this class renders the games page.
        public Task<(CatalogState State, IReadOnlyList<GameRecord> Games)> GamesAsync() =>
            throw new NotSupportedException("This test source serves films only.");

        public Task<(CatalogState State, IReadOnlyList<MovieRecord> Movies)> MoviesAsync() => Task.FromResult((state, movies));

        public Task<(CatalogState State, CatalogMeta? Meta)> MetaAsync() => Task.FromResult((state, meta));
    }

    /// <summary>
    /// A published film the way the pipeline publishes it: a matched record's key is its id and runtime, an
    /// unmatched one's is the hash of the identity key.
    /// </summary>
    internal static MovieRecord Film(int id, string title, int runtime, double mc, params string[] directors)
    {
        var identity = IdentityKey.ForFilm(
            TitleNormalizer.Normalize(title), runtime,
            TitleNormalizer.NormalizeDirectors(string.Join(" & ", directors)));

        return new MovieRecord(
            I: id, K: RecordKey.ForFilm(id == 0 ? null : id, runtime, identity),
            T: title, Y: 1995, Rt: runtime, P: null, B: null, G: [], Ag: "", Vote: 0, Dir: directors,
            Ov: null, Tag: null, Cast: [], Col: null, Own: null, Mc: mc);
    }

    /// <summary>A scripted folder: what the script answers to the three questions the load asks.</summary>
    private static (BunitContext Context, LocalDirectory Directory) Folder(
        string? text, bool supported = true, string? folder = "MovieLibrary")
    {
        var context = new BunitContext();
        var module = context.JSInterop.SetupModule(LocalDirectory.ModulePath);
        module.Setup<bool>("supported").SetResult(supported);
        module.Setup<string?>("status").SetResult(folder);
        module.Setup<string?>("readText", RecordStoreReader.DefaultFileName).SetResult(text);
        return (context, new LocalDirectory(context.JSInterop.JSRuntime));
    }

    private static async Task<EditorState> Load(
        IReadOnlyList<MovieRecord> movies, string? storeText = null, CatalogState state = CatalogState.Ready,
        CatalogMeta? meta = null)
    {
        var (context, directory) = Folder(storeText);
        using (context)
            return await new EditorCatalog(new Source(state, movies, meta), directory).LoadAsync();
    }

    private static FilmEntry EntryFor(string identityKey, int tmdbId, int runtime) => new()
    {
        IdentityKey = identityKey,
        Records = [new RecordOverride(TmdbId: tmdbId, Runtime: runtime)],
    };

    private static string StoreOf(params FilmEntry[] films) =>
        RecordStoreReader.Write(RecordStore.Empty with { Films = films });

    private static readonly string KeyA = new('a', 40);
    private static readonly string KeyB = new('b', 40);

    /// <summary>
    /// The bundle hole, and the one case where NEITHER existing pass can help. An Apple row holding several
    /// films gives each record its own display title, so what the build publishes carries the FILM's title --
    /// and the recomputed identity key is therefore the film's, not the bundle row's, which is what pass 2
    /// needs. Correct the match as well and the derived key moves off every published record too. With nothing
    /// recorded, nothing binds: the badge goes, the row rejoins the needs-a-decision count, reopening the
    /// record he just saved shows a blank form (A31, SC 3.3.7), and the next save files a SECOND entry under a
    /// key no sheet row of the bundle computes -- inert, and reported as applied.
    /// </summary>
    [Fact]
    public async Task ABundleRecordBindsOnTheRecordedKeyWhenNeitherTheDerivedKeyNorTheHashCanReachIt()
    {
        // Published with the film's own title, because a previous build applied this record's display override.
        var published = Film(9000004, "Hollow Moon", 95, 1.0, "Various");

        // The entry is the APPLE ROW's -- "Hollow Moon Triple Feature" at its own length -- so the key
        // recomputed from the published record is not this one, and pass 2 cannot reach it.
        Assert.NotEqual(KeyA, RecordLink.IdentityKeyOf(published), StringComparer.Ordinal);

        var entry = new FilmEntry
        {
            IdentityKey = KeyA,

            // He corrected the match, so the DERIVED key is "9000009-95" and no published record has it.
            Records = [new RecordOverride(
                TmdbId: 9000009, Runtime: 95, Titles: new TitleSet(Display: "Hollow Moon"),
                PublishedKey: published.K)],
        };

        var state = await Load([published], StoreOf(entry));

        var row = Assert.Single(state.Rows);
        Assert.NotNull(row.Entry);
        Assert.Equal(KeyA, row.IdentityKey, StringComparer.Ordinal);
        Assert.Equal(9000009, Assert.Single(row.Entry!.Records).TmdbId);
        Assert.True(row.Corrected);
        Assert.Empty(state.Unplaceable);
    }

    /// <summary>
    /// Two cuts of one film, which <c>CatalogReconciler.RejectConflictingIds</c> keeps apart ON PURPOSE
    /// because the owner owns both. Correct one cut's runtime to the other's and the two rows derive the SAME
    /// key, because a matched record's key is its id and its runtime and nothing of its row. The recorded key
    /// is what tells them apart, and it is preferred over the derived one for precisely this case.
    /// <para>Asserted in BOTH catalog orders. The preference has to hold because the binding consumes
    /// recorded keys before derived ones, not because the row owning the correction happened to be
    /// enumerated first -- which is the only reason this test passed when it was written.</para>
    /// </summary>
    [Fact]
    public async Task TwoCutsSharingAnIdBindToTheirOwnEntryAndNotToEachOthersDerivedKey()
    {
        var theatrical = Film(807, "Se7en", 127, 1.0, "David Fincher");
        var extended = Film(807, "Se7en", 150, 1.0, "David Fincher");

        // The two rows are two rows: the identity key hashes the runtime, so correcting one cannot merge them.
        Assert.NotEqual(RecordLink.IdentityKeyOf(theatrical), RecordLink.IdentityKeyOf(extended));

        var corrected = new FilmEntry
        {
            IdentityKey = RecordLink.IdentityKeyOf(theatrical),

            // 150 is the EXTENDED row's published runtime, so this entry derives "807-150" -- the extended
            // row's own key. Without the recorded key the extended row binds here and the theatrical one does
            // not bind at all.
            Records = [new RecordOverride(TmdbId: 807, Runtime: 150, PublishedKey: theatrical.K)],
        };

        // The published catalog is ordered by title then runtime, so which cut comes first is not this
        // test's choice to make. Both orders, therefore: with one map holding both kinds of key, the
        // [extended, theatrical] pass bound the correction to the extended row and nothing failed.
        foreach (var (first, second, order) in new[]
                 {
                     (theatrical, extended, "theatrical first"),
                     (extended, theatrical, "extended first"),
                 })
        {
            var state = await Load([first, second], StoreOf(corrected));

            var boundToTheatrical = state.Rows.Single(r => r.Movie.Rt == 127);
            var boundToExtended = state.Rows.Single(r => r.Movie.Rt == 150);

            Assert.True(boundToTheatrical.Entry is not null,
                        order + ": the theatrical row owns this correction and must hold it");
            Assert.True(boundToExtended.Entry is null,
                        order + ": the extended row must not hold another row's correction");
            Assert.Empty(state.Unplaceable);
        }
    }

    /// <summary>
    /// A version 1 entry, and every hand-written one, has no recorded key -- and must still bind, because the
    /// derived key is correct for as long as the entry and the published output agree, which is their ordinary
    /// state. Dropping the derived pass would strand every entry written before version 2.
    /// </summary>
    [Fact]
    public async Task AnEntryWithNoRecordedKeyStillBindsOnTheDerivedOne()
    {
        var movie = Film(807, "Se7en", 127, 0.6, "David Fincher");

        var state = await Load([movie], StoreOf(EntryFor(RecordLink.IdentityKeyOf(movie), 807, 127)));

        var row = Assert.Single(state.Rows);
        Assert.NotNull(row.Entry);
        Assert.Null(Assert.Single(row.Entry!.Records).PublishedKey);
        Assert.Empty(state.Unplaceable);
    }

    [Fact]
    public async Task EveryPublishedRecordBecomesOneRowWithItsOwnIdentityKey()
    {
        MovieRecord[] movies = [Film(550, "Fight Club", 139, 0.9, "David Fincher"), Film(0, "Lost Reel", 90, 0, "A. Nobody"),
                                Film(807, "Se7en", 127, 0.6, "David Fincher")];

        var state = await Load(movies);

        Assert.Equal(3, state.Rows.Count);
        Assert.All(state.Rows, row => Assert.Equal(RecordLink.IdentityKeyOf(row.Movie), row.IdentityKey));
    }

    [Fact]
    public async Task TheBandAndTheBadgeComeFromCoreAndNotFromHere()
    {
        var state = await Load([Film(0, "Lost Reel", 90, 0), Film(550, "Fight Club", 139, 0.99), Film(807, "Se7en", 127, 0.5)]);

        var unmatched = state.Rows.Single(r => r.Movie.I == 0);
        var confident = state.Rows.Single(r => r.Movie.I == 550);

        Assert.Equal(Confidence.Unmatched, unmatched.Band);
        Assert.Equal(ConfidenceBand.BadgeFor(Confidence.Unmatched), unmatched.Badge);
        Assert.Equal(Confidence.Confident, confident.Band);
        Assert.Null(confident.Badge);
    }

    [Fact]
    public async Task TheCountsAreTheThreeBandsAndTheyAddUp()
    {
        var state = await Load([Film(0, "A", 90, 0), Film(0, "B", 91, 0), Film(807, "C", 127, 0.5), Film(550, "D", 139, 0.99)]);

        Assert.Equal(2, state.Unmatched);
        Assert.Equal(1, state.Uncertain);
        Assert.Equal(1, state.Confident);
        Assert.Equal(state.Rows.Count, state.Unmatched + state.Uncertain + state.Confident);
        Assert.Equal(3, state.NeedAttention);
    }

    [Fact]
    public async Task AnExistingStoreEntryIsAttachedToTheRowItBelongsTo()
    {
        var state = await Load([Film(550, "Fight Club", 139, 0.99), Film(807, "Se7en", 127, 0.5)],
            StoreOf(EntryFor(KeyA, 807, 127)));

        Assert.Equal(KeyA, state.Rows.Single(r => r.Movie.I == 807).Entry?.IdentityKey);
        Assert.Null(state.Rows.Single(r => r.Movie.I == 550).Entry);
        Assert.Empty(state.Unplaceable);
    }

    /// <summary>
    /// The silent-corruption path. A record with an entry may have had its title, runtime or directors replaced,
    /// so its identity key cannot be recomputed from what it publishes; the row must carry the ENTRY's key, or a
    /// save binds to an entry that does not exist and writes a duplicate.
    /// </summary>
    [Fact]
    public async Task ARecordWithAnEntryIsKeyedByTheEntryAndNeverRecomputed()
    {
        var movie = Film(807, "Se7en", 127, 0.5, "David Fincher");

        var state = await Load([movie], StoreOf(EntryFor(KeyB, 807, 127)));

        Assert.NotEqual(RecordLink.IdentityKeyOf(movie), state.Rows.Single().IdentityKey);
        Assert.Equal(KeyB, state.Rows.Single().IdentityKey);
    }

    [Fact]
    public async Task AnEntryThatCannotBePlacedIsReportedRatherThanDropped()
    {
        var state = await Load([Film(807, "Se7en", 127, 0.5)],
            StoreOf(EntryFor(KeyA, 807, 127), EntryFor(KeyB, 999, 100)));

        Assert.Equal(KeyB, Assert.Single(state.Unplaceable).IdentityKey);
        Assert.Equal(1, state.Rows.Count(r => r.Entry is not null));
    }

    /// <summary>
    /// Two entries with different identity keys that publish ONE key: a matched record's key is its id and runtime
    /// and holds no part of the identity key. The map keeps the first, so the second must be NAMED, not dropped.
    /// </summary>
    [Fact]
    public async Task TwoEntriesResolvingToOnePublishedKeyNameTheLoserRatherThanDroppingIt()
    {
        var movie = Film(550, "Fight Club", 139, 0.5);

        var state = await Load([movie], StoreOf(EntryFor(KeyA, 550, 139), EntryFor(KeyB, 550, 139)));

        Assert.Equal(KeyA, state.Rows.Single().Entry?.IdentityKey);
        Assert.Equal(KeyB, Assert.Single(state.Unplaceable).IdentityKey);
    }

    /// <summary>
    /// An entry with several records is placed only when EVERY record is bound. Here the second entry's first record
    /// publishes a key the first entry already holds, while its second record binds cleanly; counting an entry as
    /// placed when any one record binds would leave the colliding correction neither shown nor named.
    /// </summary>
    [Fact]
    public async Task AMultiRecordEntryWithOneCollidingRecordIsNamedEvenThoughItsOtherRecordBinds()
    {
        var multi = new FilmEntry
        {
            IdentityKey = KeyB,
            Records = [new RecordOverride(TmdbId: 550, Runtime: 139), new RecordOverride(TmdbId: 807, Runtime: 127)],
        };

        var state = await Load([Film(550, "Fight Club", 139, 0.5), Film(807, "Se7en", 127, 0.5)],
            StoreOf(EntryFor(KeyA, 550, 139), multi));

        Assert.Equal(KeyB, Assert.Single(state.Unplaceable).IdentityKey);
        Assert.Equal(KeyA, state.Rows.Single(r => r.Movie.I == 550).Entry?.IdentityKey);
        Assert.Equal(KeyB, state.Rows.Single(r => r.Movie.I == 807).Entry?.IdentityKey);
    }

    /// <summary>A prompt on load is forbidden (A52) and would be rejected without a click anyway.</summary>
    [Fact]
    public async Task LoadingAsksTheScriptForStatusAndNeverForTheReconfirmThatPrompts()
    {
        var (context, directory) = Folder(text: StoreOf());
        using (context)
        {
            await new EditorCatalog(new Source(CatalogState.Ready, []), directory).LoadAsync();

            Assert.Contains(context.JSInterop.Invocations, i => i.Identifier == "status");
            Assert.DoesNotContain(context.JSInterop.Invocations, i => i.Identifier == "reconfirm");
        }
    }

    [Fact]
    public async Task AFailedCatalogFetchYieldsNoRowsAndSaysFailed()
    {
        var state = await Load([], state: CatalogState.Failed);

        Assert.Equal(CatalogState.Failed, state.Catalog);
        Assert.Empty(state.Rows);
        Assert.False(state.Editable);
    }

    [Fact]
    public async Task ASyntheticCatalogIsFlaggedAndNotSilentlyTrusted()
    {
        var state = await Load([Film(550, "Fight Club", 139, 0.99)], meta: CatalogMeta.Empty with { Fixtures = true });

        Assert.True(state.Synthetic);
        Assert.False(state.Editable);
    }

    [Fact]
    public async Task AMissingStoreFileIsAnEmptyStoreAndNotAFailure()
    {
        var state = await Load([Film(807, "Se7en", 127, 0.5)], storeText: null);

        Assert.Equal(StoreReading.NotRead, state.Store);
        Assert.Empty(state.Draft.Store.Films);
        Assert.Equal(RecordStore.CurrentVersion, state.Draft.Store.Version);
        Assert.Single(state.Rows);
        Assert.True(state.Editable);
    }

    [Fact]
    public async Task AMalformedStoreFileIsReportedWithTheReadersOwnMessageAndNothingIsEditable()
    {
        const string broken = "{ this is not json";
        var expected = Assert.Throws<RecordStoreException>(
            () => RecordStoreReader.Read(broken, RecordStoreReader.DefaultFileName));

        var state = await Load([Film(807, "Se7en", 127, 0.5)], broken);

        Assert.Equal(StoreReading.Refused, state.Store);
        Assert.Equal(expected.Message, state.StoreProblem);
        Assert.Empty(state.Rows);
        Assert.False(state.Editable);
    }

    [Fact]
    public async Task ABrowserThatCannotWriteToAFolderSaysSoAndCarriesNoFolder()
    {
        var (context, directory) = Folder(text: null, supported: false, folder: null);
        using (context)
        {
            var state = await new EditorCatalog(new Source(CatalogState.Ready, []), directory).LoadAsync();

            Assert.False(state.ApiSupported);
            Assert.Null(state.FolderName);
        }
    }

    [Fact]
    public async Task AGrantedFolderCarriesItsNameAndItsStoreIsRead()
    {
        var (context, directory) = Folder(text: StoreOf());
        using (context)
        {
            var state = await new EditorCatalog(new Source(CatalogState.Ready, []), directory).LoadAsync();

            Assert.True(state.ApiSupported);
            Assert.Equal("MovieLibrary", state.FolderName);
            Assert.Equal(StoreReading.Read, state.Store);
        }
    }

    /// <summary>
    /// The 30 records the pipeline matched to nothing are the ones this editor exists for, and the first thing
    /// a correction does is give one an id -- which moves the key the entry will publish and leaves the
    /// published catalog, the previous build's output, where it was. The hash in an unmatched key is the
    /// first eight characters of its ROW's identity key, which no override can move, so it is the way back.
    /// </summary>
    [Fact]
    public async Task AnUnmatchedRecordWhoseCorrectionNowAssertsAnIdIsStillBoundToItsEntry()
    {
        var movie = Film(0, "Lost Reel", 90, 0, "A. Nobody");
        var key = RecordLink.IdentityKeyOf(movie);

        var state = await Load([movie], StoreOf(EntryFor(key, 807, 90)));

        Assert.Equal(key, state.Rows.Single().IdentityKey);
        Assert.Equal(key, state.Rows.Single().Entry?.IdentityKey);
        Assert.True(state.Rows.Single().Corrected);
        Assert.Empty(state.Unplaceable);
    }

    /// <summary>
    /// And the check is a check. An entry whose key shares nothing with the published key's hash is not this
    /// row's, so it stays unbound and is named: a fallback that bound it anyway would pre-fill the form with
    /// another film's correction and save over it.
    /// </summary>
    [Fact]
    public async Task AnUnmatchedRecordIsNotBoundToAnEntryWhoseHashDisagrees()
    {
        var state = await Load([Film(0, "Lost Reel", 90, 0, "A. Nobody")], StoreOf(EntryFor(KeyB, 807, 90)));

        Assert.Null(state.Rows.Single().Entry);
        Assert.Equal(KeyB, Assert.Single(state.Unplaceable).IdentityKey);
    }

    /// <summary>
    /// A bundle's leftover record is NAMED and never paired with a published record on the runtime it states.
    /// Nothing recomputes an Apple row's identity key from a per-film record, so pass 2 cannot help here and
    /// there is no third pass to try: the entry is reported instead, which is the answer that cannot write one
    /// film's correction onto another.
    /// </summary>
    [Fact]
    public async Task ABundlesLeftoverRecordIsNamedRatherThanPairedOnTheRuntimeItStates()
    {
        var bundle = new FilmEntry
        {
            IdentityKey = KeyB,
            Records = [new RecordOverride(TmdbId: 550, Runtime: 139), new RecordOverride(TmdbId: 807, Runtime: 139)],
        };

        var state = await Load(
            [Film(550, "Fight Club", 139, 0.5), Film(998, "A", 139, 0.5), Film(999, "B", 139, 0.5)],
            StoreOf(bundle));

        Assert.Equal(KeyB, state.Rows.Single(r => r.Movie.I == 550).Entry?.IdentityKey);
        Assert.Null(state.Rows.Single(r => r.Movie.I == 998).Entry);
        Assert.Null(state.Rows.Single(r => r.Movie.I == 999).Entry);
        Assert.Equal(KeyB, Assert.Single(state.Unplaceable).IdentityKey);
    }

    /// <summary>
    /// A published record of another row never takes a bundle's slot. The owner corrected the first
    /// film's runtime from 139 to 119 and has not rebuilt: pass 1 misses that record because a matched
    /// published key is {id}-{runtime} and any runtime edit moves it, and pass 2 misses because the
    /// bundle's identity key hashed the Apple row and not the film. Tied on the runtime alone, the one
    /// published record left at 119 minutes was another film entirely -- so it took this slot, wore the
    /// Corrected badge, pre-filled id 550, and a save on it would have written over the bundle's real
    /// correction and reported a success. Nothing said so, because the slot was claimed.
    /// </summary>
    [Fact]
    public async Task APublishedRecordOfAnotherRowIsNeverBoundToABundleSlotThatMerelySharesItsRuntime()
    {
        const string row = "Fight Club / Se7en";
        var bundle = new FilmEntry
        {
            IdentityKey = KeyB,
            Records = [new RecordOverride(TmdbId: 550, Runtime: 119), new RecordOverride(TmdbId: 807, Runtime: 127)],
        };

        var state = await Load(
            [Film(550, row, 139, 0.5, "David Fincher"), Film(807, row, 127, 0.5, "David Fincher"),
             Film(9552, "The Exorcist", 119, 0.5, "William Friedkin")],
            StoreOf(bundle));

        var stranger = state.Rows.Single(r => r.Movie.I == 9552);
        Assert.Null(stranger.Entry);
        Assert.False(stranger.Corrected);

        // The construction, pinned: the sibling whose published key did not move IS bound, and the slot whose
        // runtime the owner corrected is the one left over.
        Assert.Equal(KeyB, state.Rows.Single(r => r.Movie.I == 807).Entry?.IdentityKey);
        Assert.Null(state.Rows.Single(r => r.Movie.I == 550).Entry);

        // And the correction nobody could place is NAMED, rather than claimed by a film it never came from.
        Assert.Equal(KeyB, Assert.Single(state.Unplaceable).IdentityKey);
    }

    /// <summary>
    /// The pass this construction used to drive, pinned by its own absence. The owner gave the first film of
    /// this bundle a new id and has not rebuilt, so the key that record publishes has moved and the runtime it
    /// states is all that is left to tie it to a published film. A pass that paired them -- even from a pool
    /// narrowed to the Apple row's own films, which this fixture satisfies -- cannot be right in the class
    /// where it answers at all: while the runtime holds, the record's OWN film is in that pool and fits too,
    /// so either it binds or the one-to-one test fails; and once the runtime moves, the own film is excluded by
    /// the tie itself and every candidate left is by construction not the film the record came from. So the
    /// slot stays unbound, the entry is named, and this test goes red if a pass like it is reintroduced.
    /// </summary>
    /// <remarks>
    /// The price, stated where it is paid: this record cannot be re-opened or re-saved against its entry until
    /// the next build re-aligns the published keys. See EditorCatalog.Bind's remarks for the whole argument.
    /// </remarks>
    [Fact]
    public async Task ABundleSlotWhoseIdMovedIsLeftUnboundRatherThanTiedToASiblingsRuntime()
    {
        const string row = "Fight Club / Se7en";
        var bundle = new FilmEntry
        {
            IdentityKey = KeyB,
            Records = [new RecordOverride(TmdbId: 550, Runtime: 139), new RecordOverride(TmdbId: 807, Runtime: 127)],
        };

        var state = await Load(
            [Film(901, row, 139, 0.5, "David Fincher"), Film(807, row, 127, 0.5, "David Fincher"),
             Film(9552, "The Exorcist", 139, 0.5, "William Friedkin")],
            StoreOf(bundle));

        var moved = state.Rows.Single(r => r.Movie.I == 901);
        Assert.Null(moved.Entry);
        Assert.False(moved.Corrected);

        // The sibling whose published key did not move is still bound by pass 1, and the stranger that merely
        // shares the corrected runtime is bound by nothing -- which it never was, in either design.
        Assert.Equal(KeyB, state.Rows.Single(r => r.Movie.I == 807).Entry?.IdentityKey);
        Assert.Null(state.Rows.Single(r => r.Movie.I == 9552).Entry);

        // And the correction nobody could place is NAMED rather than silently absent.
        Assert.Equal(KeyB, Assert.Single(state.Unplaceable).IdentityKey);
    }

    /// <summary>
    /// A hidden record is still in the published catalog until the next build, so it has a row, and that row
    /// has to say what the build will do. Only the entry's OWN record at the bound position counts: the
    /// neighbour binds to nothing and stays unhidden.
    /// </summary>
    [Fact]
    public async Task ARowWhoseEntryIsHiddenSaysSoAndItsNeighbourDoesNot()
    {
        var published = Film(9000004, "Hollow Moon", 95, 1.0, "Various");
        var other = Film(9000005, "Other Film", 100, 1.0, "Various");

        var entry = new FilmEntry
        {
            IdentityKey = KeyA,
            Records = [new RecordOverride(TmdbId: 9000004, Runtime: 95, PublishedKey: published.K, Hidden: true)],
        };

        var state = await Load([published, other], StoreOf(entry));

        Assert.True(state.Rows.Single(r => r.Movie.K == published.K).Hidden);
        Assert.False(state.Rows.Single(r => r.Movie.K == other.K).Hidden);
    }

    /// <summary>
    /// The position guard on its own. The entry has two records and only the SECOND is hidden, so a rewrite
    /// that asks "does any record hide" instead of "does THIS record hide" answers true for position 1 and
    /// fails here; the single-record test above cannot tell the two apart.
    /// </summary>
    [Fact]
    public void IsHiddenAnswersForTheRecordAtThePositionAskedAboutNotForTheWholeEntry()
    {
        var entry = new FilmEntry
        {
            IdentityKey = KeyA,
            Records = [new RecordOverride(Runtime: 95), new RecordOverride(Runtime: 96, Hidden: true)],
        };

        Assert.False(EditorCatalog.IsHidden(entry, 1));
        Assert.True(EditorCatalog.IsHidden(entry, 2));
        Assert.False(EditorCatalog.IsHidden(entry, 3));
        Assert.False(EditorCatalog.IsHidden(null, 1));
    }

    // ---- Hidden records with no row (Task 8, steps 6 and 7) ----

    /// <summary>
    /// After a build a hidden record is in no published file, so its slot never binds. It must NOT be reported
    /// as unplaceable (the owner asked for it, and NeedsAttention counts Unplaceable), and it MUST be listed
    /// from the store, because there is no row to show it.
    /// </summary>
    [Fact]
    public async Task AHiddenEntryWithNoPublishedRecordIsNotUnplaceableAndIsListedAsHidden()
    {
        var hidden = new FilmEntry
        {
            IdentityKey = KeyB,
            Sheet = new SheetEcho(Title: "Hollow Moon"),
            Records = [new RecordOverride(TmdbId: 999, Runtime: 100, Hidden: true)],
        };

        var state = await Load([Film(807, "Se7en", 127, 0.5)], StoreOf(EntryFor(KeyA, 807, 127), hidden));

        // Guard the fixture: the entry really is unbound, so only the hidden carve-out can explain the absence.
        Assert.DoesNotContain(state.Rows, r => r.Entry?.IdentityKey == KeyB);
        Assert.Empty(state.Unplaceable);

        var listed = Assert.Single(state.HiddenRecords);
        Assert.Equal(KeyB, listed.Entry.IdentityKey);
        Assert.Equal(1, listed.Position);
        Assert.Equal("Hollow Moon", listed.Title);
    }

    /// <summary>
    /// The carve-out is PER SLOT. One record of the entry is hidden and its sibling is genuinely unbound (no
    /// published record, not hidden): the entry must still be reported, or a real unplaceable correction goes
    /// silent behind a hidden neighbour.
    /// </summary>
    [Fact]
    public async Task AHiddenRecordDoesNotHideItsUnboundSiblingFromUnplaceable()
    {
        var entry = new FilmEntry
        {
            IdentityKey = KeyB,
            Records =
            [
                new RecordOverride(TmdbId: 999, Runtime: 100, Hidden: true),
                new RecordOverride(TmdbId: 998, Runtime: 101),
            ],
        };

        var state = await Load([Film(807, "Se7en", 127, 0.5)], StoreOf(entry));

        Assert.Equal(KeyB, Assert.Single(state.Unplaceable).IdentityKey);
        var listed = Assert.Single(state.HiddenRecords);
        Assert.Equal(1, listed.Position);
    }

    /// <summary>SheetEcho's members default to empty, so a hand-written entry has no title to show.</summary>
    [Fact]
    public async Task AHiddenRecordWithAnEmptySheetEchoIsNamedByItsIdentityKey()
    {
        var entry = new FilmEntry
        {
            IdentityKey = KeyB,
            Records = [new RecordOverride(TmdbId: 999, Runtime: 100, Hidden: true)],
        };

        var state = await Load([Film(807, "Se7en", 127, 0.5)], StoreOf(entry));

        Assert.Equal(KeyB, Assert.Single(state.HiddenRecords).Title);
    }

    /// <summary>
    /// The section names records with NO row. One hidden and still bound to a published record has a row, and
    /// its sibling hidden slot with none is the only one listed.
    /// </summary>
    [Fact]
    public async Task AHiddenRecordThatStillBindsToAPublishedRowIsNotListedAsHidden()
    {
        var published = Film(9000004, "Hollow Moon", 95, 1.0, "Various");
        var entry = new FilmEntry
        {
            IdentityKey = KeyA,
            Records =
            [
                new RecordOverride(TmdbId: 9000004, Runtime: 95, PublishedKey: published.K, Hidden: true),
                new RecordOverride(TmdbId: 999, Runtime: 100, Hidden: true),
            ],
        };

        var state = await Load([published], StoreOf(entry));

        Assert.True(state.Rows.Single().Hidden);
        Assert.Equal(2, Assert.Single(state.HiddenRecords).Position);
    }
}
