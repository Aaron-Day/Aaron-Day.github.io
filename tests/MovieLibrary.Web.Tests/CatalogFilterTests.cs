using MovieLibrary.Core.Matching;
using MovieLibrary.Core.Models;
using MovieLibrary.Web.Models;
using MovieLibrary.Web.Services;

namespace MovieLibrary.Web.Tests;

/// <summary>
/// What each facet does to a list, with no component and no renderer in the way. The page tests prove the
/// wiring; these prove the filtering, and they prove it over a catalog where every facet can tell films apart,
/// because a filter exercised on records that all share one genre, one band and one decade filters nothing and
/// passes anyway.
/// </summary>
public class CatalogFilterTests
{
    private static readonly double Confident = MatchScorer.AcceptThreshold + 0.20;
    private static readonly double Uncertain = MatchScorer.AcceptThreshold - 0.20;

    /// <param name="srt">
    /// The record's sort title, and null -- as it is for every film in <see cref="Library"/> -- where the
    /// display title is already where the film files, which is about half of the real catalog. See
    /// <see cref="Articled"/>.
    /// </param>
    private static MovieRecord Film(
        string title, int? year = 1990, int runtime = 100, int id = 1, double mc = -1,
        int[]? genres = null, string[]? directors = null, string? key = null, string? srt = null,
        string? cert = null, bool? checkedAlready = null, string? franchise = null, string? released = null,
        double vote = 0) =>
        new(I: id, K: key ?? title, T: title, Y: year, Rt: runtime, P: null, B: null,
            G: genres ?? [], Ag: "Drama", Vote: vote, Dir: directors ?? [], Ov: null, Tag: null, Cast: [],
            Col: null, Own: null, Mc: mc < 0 ? (id == 0 ? 0 : Confident) : mc, Srt: srt,
            Cert: cert, CertChecked: checkedAlready, Rel: released, Fr: franchise);

    /// <summary>
    /// Nine films that differ on every axis a facet can see: three bands, three genre ids in several
    /// combinations, four decades and a missing year, and two directors.
    /// </summary>
    private static readonly MovieRecord[] Library =
    [
        Film("Alpha", year: 1994, runtime: 140, id: 11, genres: [18, 28], directors: ["Jane Campion"]),
        Film("beta", year: 1999, runtime: 90, id: 12, genres: [35]),
        Film("Gamma", year: 2003, runtime: 120, id: 13, genres: [18], directors: ["Sofia Coppola", "Francis Coppola"]),
        Film("Delta", year: 1971, runtime: 100, id: 14, mc: Uncertain, genres: [28]),
        Film("Epsilon", year: null, runtime: 80, id: 0, key: "z-epsilon"),
        Film("Zeta", year: 2008, runtime: 150, id: 15, mc: Uncertain, genres: [35, 18]),
        Film("Eta", year: null, runtime: 110, id: 0, key: "a-eta"),
        Film("Theta", year: 1985, runtime: 100, id: 16, genres: [28, 35]),
        Film("Iota", year: 2001, runtime: 95, id: 17, genres: []),
    ];

    /// <summary>
    /// A store with nothing in it: no star, no score, no list. What every contract in this file that is
    /// about the CATALOG's facets is measured against, so the owner's own two cannot quietly take part
    /// in a sort or a filter they are not the subject of. The ones that ARE about them seed their own.
    /// </summary>
    private static PreferenceStore NoMarks => new(new FakePreferenceStorage());

    private static string[] Titles(FilterState state) =>
        CatalogFilter.Apply(Library, state, NoMarks).Select(m => m.T).ToArray();

    private static string[] Sorted(params string[] titles) =>
        titles.OrderBy(t => t, StringComparer.InvariantCultureIgnoreCase).ToArray();

    // ================================================================ the default

    [Fact]
    public void NoFilterShowsEveryFilmOnceInTitleOrder()
    {
        var shown = Titles(FilterState.Default);

        Assert.Equal(Library.Length, shown.Length);
        Assert.Equal(Sorted(Library.Select(m => m.T).ToArray()), shown);
    }

    /// <remarks>
    /// "beta" is lower case on purpose. An ordinal sort puts every capital before it and the list reads
    /// Alpha, Delta, ..., Zeta, beta: a title sort that looks broken to anyone who can read.
    /// </remarks>
    [Fact]
    public void TitleOrderIgnoresCase()
    {
        var shown = Titles(FilterState.Default);

        Assert.True(Array.IndexOf(shown, "beta") < Array.IndexOf(shown, "Delta"));
        Assert.True(Array.IndexOf(shown, "beta") > Array.IndexOf(shown, "Alpha"));
    }

    // ================================================================ search

    [Theory]
    [InlineData("alp", new[] { "Alpha" })]
    [InlineData("ALP", new[] { "Alpha" })]
    [InlineData("eta", new[] { "Eta", "Zeta", "Theta", "beta" })]
    [InlineData("nothing like it", new string[0])]
    public void SearchMatchesAnywhereInTheTitleWithoutRegardToCase(string query, string[] expected)
    {
        Assert.Equal(Sorted(expected), Titles(FilterState.Default with { Query = query }));
    }

    [Fact]
    public void SearchMatchesADirectorAndNotOnlyATitle()
    {
        Assert.Equal(new[] { "Gamma" }, Titles(FilterState.Default with { Query = "coppola" }));
    }

    [Fact]
    public void SearchSeesEveryDirectorOfAFilmAndNotOnlyTheFirst()
    {
        Assert.Equal(new[] { "Gamma" }, Titles(FilterState.Default with { Query = "Francis" }));
        Assert.Equal(new[] { "Gamma" }, Titles(FilterState.Default with { Query = "Sofia" }));
    }

    [Fact]
    public void SearchDoesNotGuessAtSpellings()
    {
        Assert.Empty(Titles(FilterState.Default with { Query = "alfa" }));
        Assert.Empty(Titles(FilterState.Default with { Query = "janne campion" }));
    }

    // ================================================================ confidence

    [Theory]
    [InlineData(Confidence.Confident, new[] { "Alpha", "beta", "Gamma", "Theta", "Iota" })]
    [InlineData(Confidence.Uncertain, new[] { "Delta", "Zeta" })]
    [InlineData(Confidence.Unmatched, new[] { "Epsilon", "Eta" })]
    public void EachBandShowsExactlyItsOwnFilms(Confidence band, string[] expected)
    {
        Assert.Equal(Sorted(expected), Titles(FilterState.Default with { Band = band }));
    }

    /// <remarks>
    /// The pipeline writes mc 0 for an unmatched film even when its best candidate scored well. The band is
    /// decided by ConfidenceBand.Of, which reads the id first: a film with I 0 and a high score is Unmatched,
    /// and a filter that banded on the score alone would call it Confident and hide it from the one view that
    /// exists to find it.
    /// </remarks>
    [Fact]
    public void AnUnmatchedFilmIsUnmatchedWhateverScoreItCarries()
    {
        var films = new[] { Film("Ghost", id: 0, mc: 0.99), Film("Plain", id: 5, mc: 0.99) };

        var unmatched = CatalogFilter.Apply(films, FilterState.Default with { Band = Confidence.Unmatched }, NoMarks);

        Assert.Equal(new[] { "Ghost" }, unmatched.Select(m => m.T));
    }

    // ================================================================ genre

    [Fact]
    public void AGenreShowsEveryFilmCarryingItAmongAnyOfItsIds()
    {
        Assert.Equal(Sorted("Alpha", "Gamma", "Zeta"), Titles(FilterState.Default.WithGenre(18, true)));
    }

    [Fact]
    public void TwoGenresAreEitherOrNotBoth()
    {
        var shown = Titles(FilterState.Default.WithGenre(28, true).WithGenre(35, true));

        // Alpha (18, 28), beta (35), Delta (28), Zeta (35, 18), Theta (28, 35): all five, not just Theta.
        Assert.Equal(Sorted("Alpha", "beta", "Delta", "Zeta", "Theta"), shown);
    }

    [Fact]
    public void AFilmWithNoGenreAtAllIsNeverInAGenre()
    {
        var shown = Titles(FilterState.Default.WithGenre(18, true).WithGenre(28, true).WithGenre(35, true));

        Assert.DoesNotContain("Iota", shown);
        Assert.DoesNotContain("Epsilon", shown);
    }

    // ================================================================ decade

    [Fact]
    public void ADecadeShowsTheFilmsFromItsTenYears()
    {
        // 1999 is the 1990s, 2001 to 2008 are the 2000s: the boundary is the decade and not the century.
        Assert.Equal(Sorted("Alpha", "beta"), Titles(FilterState.Default.WithDecade(1990, true)));
        Assert.Equal(Sorted("Gamma", "Iota", "Zeta"), Titles(FilterState.Default.WithDecade(2000, true)));
    }

    [Fact]
    public void TwoDecadesAreEitherOr()
    {
        Assert.Equal(Sorted("Alpha", "beta", "Delta"),
                     Titles(FilterState.Default.WithDecade(1990, true).WithDecade(1970, true)));
    }

    /// <remarks>
    /// THE NULL-YEAR POLICY (R-M), both halves. A decade filter on its own excludes a film with no year, because
    /// it belongs to no decade -- and "Year unknown" is a checkbox of its own, so those films stay reachable and
    /// the totals the visitor can add up agree with the unfiltered count.
    /// </remarks>
    [Fact]
    public void AFilmWithNoYearIsInNoDecadeUnlessYearUnknownIsTicked()
    {
        var everyDecade = FilterState.Default
            .WithDecade(1970, true).WithDecade(1980, true).WithDecade(1990, true)
            .WithDecade(2000, true).WithDecade(2010, true);

        Assert.DoesNotContain("Epsilon", Titles(everyDecade));
        Assert.DoesNotContain("Eta", Titles(everyDecade));

        Assert.Equal(Sorted("Epsilon", "Eta"), Titles(FilterState.Default with { YearUnknown = true }));
        Assert.Contains("Epsilon", Titles(everyDecade with { YearUnknown = true }));
    }

    [Fact]
    public void EveryFilmIsInExactlyOneYearBucket()
    {
        var inABucket = CatalogFilter.DecadesOf(Library)
            .SelectMany(d => Titles(FilterState.Default.WithDecade(d, true)))
            .Concat(Titles(FilterState.Default with { YearUnknown = true }))
            .ToList();

        Assert.Equal(Library.Length, inABucket.Count);
        Assert.Equal(inABucket.Count, inABucket.Distinct().Count());
    }

    // ================================================================ the facets together

    [Fact]
    public void FacetsNarrowEachOtherAndSearchNarrowsThemAll()
    {
        var state = FilterState.Default.WithGenre(18, true).WithDecade(1990, true);
        Assert.Equal(new[] { "Alpha" }, Titles(state));

        Assert.Equal(new[] { "Alpha" }, Titles(state with { Query = "campion", Band = Confidence.Confident }));
        Assert.Empty(Titles(state with { Band = Confidence.Uncertain }));
    }

    // ================================================================ sort

    [Fact]
    public void YearSortsNewestFirstWithTheUndatedLastAndTitleBreakingTies()
    {
        var shown = Titles(FilterState.Default with { Sort = SortOrder.Year });

        Assert.Equal(new[] { "Zeta", "Gamma", "Iota", "beta", "Alpha", "Theta", "Delta", "Epsilon", "Eta" }, shown);
    }

    [Fact]
    public void RuntimeSortsLongestFirstWithTitleBreakingTies()
    {
        var shown = Titles(FilterState.Default with { Sort = SortOrder.Runtime });

        // Delta and Theta are both 100 minutes: Delta first.
        Assert.Equal(new[] { "Zeta", "Alpha", "Gamma", "Eta", "Delta", "Theta", "Iota", "beta", "Epsilon" }, shown);
    }

    // ---------------------------------------------------------------- the sort title

    /// <summary>
    /// Three films whose sort order is not their display order, and whose year and runtime are deliberately
    /// identical so that in EVERY order the title tiebreak decides the whole list.
    /// </summary>
    /// <remarks>
    /// Only the first carries an <c>Srt</c>; the other two file by their display titles, which is the
    /// <c>?? T</c> half of the rule, and they sit either side of where <c>Srt</c> puts the first. Sorted on
    /// the display title this reads Dune, Fargo, The Empire Strikes Back -- a different order, which is what
    /// makes these tests able to fail.
    /// </remarks>
    private static readonly MovieRecord[] Articled =
    [
        Film("The Empire Strikes Back", srt: "Empire Strikes Back", year: 1980, runtime: 124, id: 41),
        Film("Dune", year: 1980, runtime: 124, id: 42),
        Film("Fargo", year: 1980, runtime: 124, id: 43),
    ];

    /// <summary>The display titles of <see cref="Articled"/> in sort-title order: D, E(mpire), F.</summary>
    private static readonly string[] BySortTitle = ["Dune", "The Empire Strikes Back", "Fargo"];

    /// <remarks>
    /// The pipeline publishes <c>Srt</c> on every record that needs one and the record store overrides it,
    /// and until this nothing in the web app read it: one of the corrections the store advertises was a
    /// no-op, and the contract written on <c>MovieRecord.Srt</c> -- "a consumer sorts on <c>Srt ?? T</c>" --
    /// was a sentence its only consumer did not honour.
    /// </remarks>
    [Fact]
    public void TitleOrderIsTheSortTitleAndNotTheDisplayTitle()
    {
        var shown = CatalogFilter.Apply(Articled, FilterState.Default, NoMarks).Select(m => m.T);

        Assert.Equal(BySortTitle, shown);
    }

    /// <remarks>
    /// Both of these orders break their ties on the title, and a title tiebreak is title ordering: a film
    /// filed under E in title order and under T here would be worse than either rule applied alone.
    /// Every film in <see cref="Articled"/> shares a year AND a runtime, so the tiebreak is the only thing
    /// deciding this list -- an assertion that passed on the leading key would prove nothing.
    /// </remarks>
    [Theory]
    [InlineData(SortOrder.Year)]
    [InlineData(SortOrder.Runtime)]
    public void TheYearAndRuntimeOrdersBreakTheirTiesOnTheSortTitleToo(SortOrder sort)
    {
        var shown = CatalogFilter.Apply(Articled, FilterState.Default with { Sort = sort }, NoMarks).Select(m => m.T);

        Assert.Equal(BySortTitle, shown);
    }

    // ----------------------------------------------------------------

    [Fact]
    public void SortOnlyReordersAndNeverFilters()
    {
        foreach (var sort in Enum.GetValues<SortOrder>())
            Assert.Equal(Library.Length, Titles(FilterState.Default with { Sort = sort }).Length);
    }

    /// <remarks>
    /// A list built here, not the shared Library: a mutant that sorted the source in place would reorder the shared
    /// array on the first test to call it, and every later test would then start from the already-reordered list
    /// and find nothing to complain about. Three films whose title, runtime and year orders all disagree.
    /// </remarks>
    [Fact]
    public void TheSourceListIsNeverReordered()
    {
        var source = new[]
        {
            Film("Mid", year: 1980, runtime: 100, id: 31),
            Film("Zed", year: 1990, runtime: 10, id: 32),
            Film("Alpha", year: 1970, runtime: 200, id: 33),
        };

        foreach (var sort in Enum.GetValues<SortOrder>())
        {
            _ = CatalogFilter.Apply(source, FilterState.Default with { Sort = sort }, NoMarks);

            Assert.Equal(new[] { "Mid", "Zed", "Alpha" }, source.Select(m => m.T));
        }
    }

    [Fact]
    public void TwoFilmsWithOneTitleKeepAStableOrderByKeyWhateverOrderTheyArriveIn()
    {
        var one = Film("Twins", key: "b", id: 21);
        var two = Film("Twins", key: "a", id: 22);

        foreach (var sort in Enum.GetValues<SortOrder>())
        {
            Assert.Equal(new[] { "a", "b" }, CatalogFilter.Apply([one, two], FilterState.Default with { Sort = sort }, NoMarks).Select(m => m.K));
            Assert.Equal(new[] { "a", "b" }, CatalogFilter.Apply([two, one], FilterState.Default with { Sort = sort }, NoMarks).Select(m => m.K));
        }
    }

    // ================================================================ the options the panel offers

    [Fact]
    public void GenreOptionsAreTheMetasNamesKeyedByIntegerAndSortedByName()
    {
        var meta = CatalogMeta.Empty with
        {
            Genres = new Dictionary<string, string> { ["35"] = "Comedy", ["18"] = "Drama", ["28"] = "action" },
        };

        Assert.Equal(new[] { new GenreOption(28, "action"), new GenreOption(35, "Comedy"), new GenreOption(18, "Drama") },
                     CatalogFilter.GenreOptions(meta));
    }

    [Fact]
    public void AGenreKeyThatIsNotAnIntegerOrHasNoNameIsNotOffered()
    {
        var meta = CatalogMeta.Empty with
        {
            Genres = new Dictionary<string, string>
            {
                ["18"] = "Drama", ["x"] = "Not an id", ["99"] = "", ["98"] = "   ", ["-3"] = "Negative",
                ["0"] = "Zero", ["+7"] = "Signed", [" 5"] = "Padded",
            },
        };

        Assert.Equal(new[] { new GenreOption(18, "Drama") }, CatalogFilter.GenreOptions(meta));
    }

    /// <remarks>R-C's empty-map case, at the level where it can be said without a renderer.</remarks>
    [Fact]
    public void AMetaWithNoGenresOffersNone()
    {
        Assert.Empty(CatalogFilter.GenreOptions(CatalogMeta.Empty));
    }

    [Fact]
    public void DecadeOptionsAreTheDecadesFilmsAreActuallyInNewestFirst()
    {
        Assert.Equal(new[] { 2000, 1990, 1980, 1970 }, CatalogFilter.DecadesOf(Library));
    }

    [Fact]
    public void YearUnknownIsOnlyOfferedWhenAFilmHasNoYear()
    {
        Assert.True(CatalogFilter.AnyYearUnknown(Library));
        Assert.False(CatalogFilter.AnyYearUnknown(Library.Where(m => m.Y is not null).ToList()));
    }

    [Theory]
    [InlineData(1990, "1990s")]
    [InlineData(2000, "2000s")]
    [InlineData(1920, "1920s")]
    public void ADecadeIsLabeledByItsFirstYear(int decade, string label)
    {
        Assert.Equal(label, CatalogFilter.DecadeLabel(decade));
    }

    // ================================================================ choices the panel cannot show

    [Fact]
    public void WithinDropsWhatThePanelHasNoControlFor()
    {
        var asked = FilterState.Default.WithGenre(18, true).WithGenre(999, true)
            .WithDecade(1990, true).WithDecade(1800, true) with { YearUnknown = true };

        var shown = asked.Within(genres: [18, 28], decades: [1990, 2000], yearUnknownExists: false, ratings: [], noRatingExists: false, lists: []);

        Assert.Equal(new[] { 18 }, shown.Genres);
        Assert.Equal(new[] { 1990 }, shown.Decades);
        Assert.False(shown.YearUnknown);
    }

    [Fact]
    public void WithinKeepsYearUnknownWhenThePanelOffersIt()
    {
        var asked = FilterState.Default with { YearUnknown = true };

        Assert.True(asked.Within([], [], yearUnknownExists: true, ratings: [], noRatingExists: false, lists: []).YearUnknown);
    }

    // ================================================================ the state itself

    [Fact]
    public void SortAloneIsNotAFilter()
    {
        Assert.False((FilterState.Default with { Sort = SortOrder.Runtime }).IsFiltering);
        Assert.True((FilterState.Default with { Query = "a" }).IsFiltering);
        Assert.True((FilterState.Default with { Band = Confidence.Uncertain }).IsFiltering);
        Assert.True(FilterState.Default.WithGenre(1, true).IsFiltering);
        Assert.True(FilterState.Default.WithDecade(1990, true).IsFiltering);
        Assert.True((FilterState.Default with { YearUnknown = true }).IsFiltering);
    }

    [Fact]
    public void TickingAndUntickingKeepsGenresSortedAndDistinct()
    {
        var state = FilterState.Default.WithGenre(35, true).WithGenre(18, true).WithGenre(35, true).WithGenre(28, true);
        Assert.Equal(new[] { 18, 28, 35 }, state.Genres);

        Assert.Equal(new[] { 18, 35 }, state.WithGenre(28, false).Genres);
        Assert.Equal(new[] { 18, 28, 35 }, state.WithGenre(99, false).Genres);
    }
    // ================================================================ the owner's own two facets

    /// <summary>The one list in the document below, and the id its entries point at.</summary>
    private const string Rewatch = "L1";

    /// <summary>
    /// A document in the shape the browser really holds: one list, two starred films, two films in the
    /// list, and four scores -- one of them a NOUGHT, because nought is a verdict on this scale and the
    /// whole of the rating order turns on its not being read as "unscored".
    /// </summary>
    /// <remarks>
    /// The keys are <see cref="Library"/>'s keys, which <see cref="Film"/> defaults to the title, and the
    /// ids beside them are the fixture's ids: a document that carried the wrong id would still filter
    /// correctly here, so these are right for the sake of the shape rather than for any assertion.
    /// <para>
    /// A SERIES entry is in it under a key that is also a FILM's ("Zeta") on purpose: the two maps are
    /// separate spaces and nothing stops a slug reading like a key, so a films filter that reached the
    /// series map would star Zeta and no test about series would notice.
    /// </para>
    /// </remarks>
    private const string Document =
        """
        {"v":1,"lists":[{"id":"L1","name":"Rewatch"}],
         "films":{"Alpha":{"i":11,"fav":true,"rate":10},
                  "Gamma":{"i":13,"fav":true,"rate":7,"lists":["L1"]},
                  "Theta":{"i":16,"rate":7,"lists":["L1"]},
                  "Zeta":{"i":15,"rate":0}},
         "series":{"Zeta":{"i":99,"fav":true},
                   "the-bureau":{"i":2309,"fav":true},
                   "a-bare-series":{"i":881,"lists":["L1"]}}}
        """;

    private static async Task<PreferenceStore> MarkedAsync(string document = Document)
    {
        var store = new PreferenceStore(new FakePreferenceStorage(document));
        await store.LoadAsync();

        return store;
    }

    private static async Task<string[]> MarkedTitlesAsync(FilterState state)
    {
        var marks = await MarkedAsync();
        return CatalogFilter.Apply(Library, state, marks).Select(m => m.T).ToArray();
    }

    [Fact]
    public async Task FavoritesOnlyShowsTheStarredFilmsAndNothingElse() =>
        Assert.Equal(
            new[] { "Alpha", "Gamma" },
            await MarkedTitlesAsync(FilterState.Default with { FavoritesOnly = true }));

    [Fact]
    public async Task AListShowsWhatIsInThatList() =>
        Assert.Equal(
            new[] { "Gamma", "Theta" },
            await MarkedTitlesAsync(FilterState.Default with { ListId = Rewatch }));

    /// <remarks>
    /// AND across the two, like every other pair of facets: Alpha is starred and not in the list, Theta is
    /// in the list and not starred, and only Gamma is both. An OR here would have shown all three, and
    /// "Favorites only" would have stopped narrowing anything the moment a list was chosen.
    /// </remarks>
    [Fact]
    public async Task AStarAndAListTogetherShowOnlyWhatIsBoth() =>
        Assert.Equal(
            new[] { "Gamma" },
            await MarkedTitlesAsync(FilterState.Default with { FavoritesOnly = true, ListId = Rewatch }));

    /// <remarks>
    /// The catalog's facets still apply on top: Gamma is genre 18 and Alpha is 18 and 28, so a starred
    /// wall filtered to genre 28 is Alpha alone. A favorite that ignored the rest of the panel would be a
    /// facet that quietly won.
    /// </remarks>
    [Fact]
    public async Task FavoritesOnlyNarrowsWhatTheCatalogFacetsLeftRatherThanReplacingIt() =>
        Assert.Equal(
            new[] { "Alpha" },
            await MarkedTitlesAsync(FilterState.Default.WithGenre(28, true) with { FavoritesOnly = true }));

    /// <remarks>
    /// <b>This passes before the count change and is a pin, not a demonstration.</b> The wall's list filter
    /// walks the PUBLISHED items and asks the store about each, so a membership whose key is in no published
    /// item has nothing to be shown as, whatever the store holds. Gamma and Theta are in the list; the
    /// stored keys that no item carries stay stored and never appear.
    /// </remarks>
    [Fact]
    public async Task AListNeverShowsAMembershipWhoseKeyIsInNoPublishedItem()
    {
        var marks = await MarkedAsync(
            """
            {"v":1,"lists":[{"id":"L1","name":"Rewatch"}],
             "films":{"Gamma":{"i":13,"lists":["L1"]},
                      "no-such-film":{"i":1,"lists":["L1"]}},
             "series":{"no-such-series":{"i":2,"lists":["L1"]}}}
            """);

        var shown = CatalogFilter.Apply(Library, FilterState.Default with { ListId = Rewatch }, marks);

        Assert.Equal(new[] { "Gamma" }, shown.Select(m => m.T).ToArray());
        Assert.Equal(3, marks.CountIn(Rewatch));
    }

    [Fact]
    public async Task AListNobodyHasPutAnythingInLeavesNothingRatherThanEverything()
    {
        var marks = await MarkedAsync();

        Assert.Empty(CatalogFilter.Apply(Library, FilterState.Default with { ListId = "L9" }, marks));
    }

    /// <remarks>
    /// <b>The films map and the series map are separate spaces.</b> "Zeta" is starred as a SERIES in the
    /// document and is a film in the library; a films filter that read the wrong map would show it here.
    /// </remarks>
    [Fact]
    public async Task AStarOnASeriesDoesNotStarTheFilmThatSharesItsKey() =>
        Assert.DoesNotContain("Zeta", await MarkedTitlesAsync(FilterState.Default with { FavoritesOnly = true }));

    // ================================================================ the franchise order and its dates

    private static string[] KeysIn(SortOrder sort, params MovieRecord[] films) =>
        CatalogFilter.Apply(films, FilterState.Default with { Sort = sort }, NoMarks).Select(m => m.K).ToArray();

    private static string[] TitlesIn(SortOrder sort, params MovieRecord[] films) =>
        CatalogFilter.Apply(films, FilterState.Default with { Sort = sort }, NoMarks).Select(m => m.T).ToArray();

    /// <remarks>
    /// Inside the franchise the titles and the keys both run against the dates, so only the date can order
    /// that pair. The other franchise is dated between them and files first, so the franchise has to outrank
    /// the date.
    /// </remarks>
    [Fact]
    public void FilmsSharingAFranchiseAreOrderedByReleaseDateOldestFirst() =>
        Assert.Equal(
            ["Alien Resurrection", "GoldenEye", "Die Another Day"],
            TitlesIn(
                SortOrder.Franchise,
                Film("Die Another Day", key: "a", franchise: "James Bond", released: "2002-11-20"),
                Film("GoldenEye", key: "b", franchise: "James Bond", released: "1995-11-16"),
                Film("Alien Resurrection", key: "c", franchise: "Alien", released: "1997-11-12")));

    /// <remarks>
    /// "Skyfall" files under J, between "Heat" and "Jaws". In title order it would be last, and its typed
    /// sort title would put it last too: the franchise has to outrank both.
    /// </remarks>
    [Fact]
    public void AFilmFilesUnderItsFranchiseAheadOfItsSortTitle() =>
        Assert.Equal(
            ["Heat", "Skyfall", "Jaws"],
            TitlesIn(
                SortOrder.Franchise,
                Film("Jaws"),
                Film("Skyfall", franchise: "James Bond", srt: "Zzz"),
                Film("Heat")));

    /// <remarks>
    /// A pair from the real catalogue that files under the same words: "The Heat" by its derived sort
    /// title and "Heat" by its title. Their record keys run the opposite way to their release dates.
    /// </remarks>
    [Theory]
    [InlineData(SortOrder.Franchise)]
    [InlineData(SortOrder.Title)]
    public void TwoFilmsFilingUnderTheSameWordsAreOrderedByReleaseDate(SortOrder sort) =>
        Assert.Equal(
            ["949-170", "136795-117"],
            KeysIn(
                sort,
                Film("The Heat", key: "136795-117", srt: "Heat", year: 2013, released: "2013-06-27"),
                Film("Heat", key: "949-170", year: 1995, released: "1995-12-15")));

    /// <remarks>
    /// A blank that is not skipped would file first, so the film carrying it is one that belongs LAST:
    /// leading is the failure.
    /// </remarks>
    [Fact]
    public void AWhitespaceFranchiseFallsThroughToTheSortTitle() =>
        Assert.Equal(
            ["Mike", "Aardvark"],
            TitlesIn(SortOrder.Franchise, Film("Aardvark", franchise: "   ", srt: "Zulu"), Film("Mike")));

    [Theory]
    [InlineData(SortOrder.Franchise)]
    [InlineData(SortOrder.Title)]
    public void AWhitespaceSortTitleFallsThroughToTheTitle(SortOrder sort) =>
        Assert.Equal(["Alpha", "Zulu"], TitlesIn(sort, Film("Zulu", srt: "  "), Film("Alpha")));

    /// <remarks>
    /// A film whose year the owner overrode publishes no release date. It is placed by that year, ahead of
    /// the year's dated films, and a film with neither comes last. The keys run the other way throughout.
    /// </remarks>
    [Fact]
    public void AFilmWithNoReleaseDateIsPlacedByItsYearAndOneWithNeitherComesLast() =>
        Assert.Equal(
            ["d", "c", "b", "a"],
            KeysIn(
                SortOrder.Franchise,
                Film("Set", key: "a", year: null),
                Film("Set", key: "b", year: 2018, released: "2018-11-08"),
                Film("Set", key: "c", year: 2018),
                Film("Set", key: "d", year: 2000, released: "2000-11-17")));

    /// <remarks>
    /// Pins the SPLIT the owner chose: the date settles a tie in the franchise and title orders and in no
    /// other. The pair is real, one year and one sort title, with keys that run against the dates. Their
    /// real TMDB votes differ, 6.9 and 5.836; both are set to 6 here so that the rating order has a tie to
    /// break.
    /// </remarks>
    [Theory]
    [InlineData(SortOrder.Year)]
    [InlineData(SortOrder.Runtime)]
    [InlineData(SortOrder.Rating)]
    public void TheOtherOrdersBreakTiesOnTheRecordKeyAndNotOnTheDate(SortOrder sort) =>
        Assert.Equal(
            ["133121-100", "71679-95"],
            KeysIn(
                sort,
                Film("Resident Evil: Retribution", key: "71679-95", srt: "Resident Evil 2012", year: 2012,
                    released: "2012-09-12", vote: 6),
                Film("Resident Evil: Damnation", key: "133121-100", srt: "Resident Evil 2012", year: 2012,
                    released: "2012-09-25", vote: 6)));

    // ================================================================ the rating order, with TMDB's vote

    [Fact]
    public void TmdbsVoteRanksAFilmTheOwnerHasNotScored() =>
        Assert.Equal(
            ["Zulu", "Alpha"],
            TitlesIn(SortOrder.Rating, Film("Alpha", vote: 5.1), Film("Zulu", vote: 8.4)));

    /// <remarks>
    /// One scale, his where given: his 8 replaces a vote of 2.0, which puts that film above a 7.0 and below
    /// an 8.4.
    /// </remarks>
    [Fact]
    public async Task HisOwnScoreReplacesTheVoteAndMayRankBelowIt()
    {
        var marks = await MarkedAsync("""{"v":1,"lists":[],"films":{"His":{"i":1,"rate":8}},"series":{}}""");
        MovieRecord[] films = [Film("Low", vote: 7.0), Film("His", vote: 2.0), Film("Theirs", vote: 8.4)];

        var shown = CatalogFilter.Apply(films, FilterState.Default with { Sort = SortOrder.Rating }, marks);

        Assert.Equal(["Theirs", "His", "Low"], shown.Select(m => m.T));
    }

    /// <remarks>
    /// A vote of zero is what an unmatched film carries and is no measurement. His nought is one, so the
    /// film he gave it to stays ahead; the unmeasured film is named to win any tie between the two.
    /// </remarks>
    [Fact]
    public async Task AZeroVoteIsAnAbsentMeasurementAndSortsAfterEverythingRated()
    {
        var marks = await MarkedAsync("""{"v":1,"lists":[],"films":{"Zulu":{"i":1,"rate":0}},"series":{}}""");
        MovieRecord[] films = [Film("Aardvark", vote: 0), Film("Zulu", vote: 7), Film("Middle", vote: 0.4)];

        var shown = CatalogFilter.Apply(films, FilterState.Default with { Sort = SortOrder.Rating }, marks);

        Assert.Equal(["Middle", "Zulu", "Aardvark"], shown.Select(m => m.T));
    }

    // ================================================================ his own score, as an order

    /// <remarks>
    /// <b>NOUGHT IS A VERDICT AND UNSCORED IS NOT A NOUGHT.</b> Zeta is scored 0 and must come ahead of
    /// every film with no score at all -- and it is ZETA that carries the nought rather than a film early
    /// in the alphabet, which is the whole reason this list can tell the two readings apart: with
    /// <c>?? 0</c> in the sort Zeta would tie with the five blanks and the title tiebreak would file it
    /// LAST, where the rule puts it fourth. The tie at 7 goes to title order (Gamma before Theta). Every
    /// film in <see cref="Library"/> carries no vote, so the unscored ones are unmeasured too and form the
    /// tail, in title order.
    /// </remarks>
    [Fact]
    public async Task TheRatingOrderIsHighestFirstThenTitleWithEverythingUnscoredAfterAllOfIt() =>
        Assert.Equal(
            new[] { "Alpha", "Gamma", "Theta", "Zeta", "beta", "Delta", "Epsilon", "Eta", "Iota" },
            await MarkedTitlesAsync(FilterState.Default with { Sort = SortOrder.Rating }));

    /// <remarks>
    /// Nothing scored by him and no vote on any film: every film is unmeasured, so the whole list falls
    /// through to the title tiebreak. The added film files under its sort title, between "beta" and "Delta",
    /// where its display title would put it near the end.
    /// </remarks>
    [Fact]
    public void TheRatingOrderOverALibraryNobodyHasRatedIsTitleOrder() =>
        Assert.Equal(
            ["Alpha", "beta", "The Cask", "Delta", "Epsilon", "Eta", "Gamma", "Iota", "Theta", "Zeta"],
            TitlesIn(SortOrder.Rating, [.. Library, Film("The Cask", id: 18, srt: "Cask")]));

    /// <remarks>
    /// Every film in <see cref="Library"/> carries <c>Vote: 0</c>, so only an order that reads his document
    /// can put Alpha first: its 10 is there and nowhere in the record.
    /// </remarks>
    [Fact]
    public async Task TheRatingOrderReadsHisScoreFromHisDocument()
    {
        var shown = await MarkedTitlesAsync(FilterState.Default with { Sort = SortOrder.Rating });

        Assert.Equal("Alpha", shown[0]);
        Assert.All(Library, m => Assert.Equal(0, m.Vote));
    }

    // ================================================================ the series wall

    private static ShowSummary Show(
        string title, string slug, int? firstYear = 2001, double mc = 1, int id = 1,
        int totalEpisodes = 1, string? srt = null, string? cert = null, bool? checkedAlready = null) =>
        new(I: id, T: title, Slug: slug, P: null, FirstYear: firstYear, Ag: "Drama",
            SeasonCount: 1, OwnedEpisodes: 1, TotalEpisodes: totalEpisodes, Mc: mc, Srt: srt,
            Cert: cert, CertChecked: checkedAlready);

    /// <summary>
    /// Four series in the order the build wrote them, which is NOT title order, so a fixture already in
    /// alphabetical order could not tell a sort from the absence of one.
    /// </summary>
    /// <remarks>
    /// Each row differs from the others in every field a facet reads, which is what lets one fixture
    /// serve all of them: "The Bureau" is the only one whose sort title is not its display title (it
    /// files under B), "A Doubtful Series" is the only Uncertain, "A Bare Series" the only Unmatched
    /// (id 0, which is what makes it so whatever Mc says), and "An Unlisted Series" the only one with no
    /// first year. The episode counts are four different numbers for the same reason.
    /// </remarks>
    private static readonly ShowSummary[] Series =
    [
        Show("The Bureau", "the-bureau", firstYear: 2015, totalEpisodes: 50, srt: "Bureau"),
        Show("A Doubtful Series", "a-doubtful-series", firstYear: 1994, mc: 0.5, totalEpisodes: 12),
        Show("An Unlisted Series", "an-unlisted-series", firstYear: null, totalEpisodes: 30),
        Show("A Bare Series", "a-bare-series", firstYear: 2003, mc: 0, id: 0, totalEpisodes: 4),
    ];

    private static async Task<string[]> SeriesTitlesAsync(FilterState state)
    {
        var marks = await MarkedAsync();
        return CatalogFilter.ApplyToShows(Series, state, marks).Select(s => s.T).ToArray();
    }

    /// <remarks>
    /// <b>TITLE ORDER AND NOT THE FILE'S OWN, which is the change the owner asked for on 2026-12-01 and
    /// the one visible consequence of it.</b> This wall used to show shows.json in the order his sheet
    /// put the series in. It now defaults to the same A-to-Z the movies wall has always defaulted to,
    /// because the two walls answering the same question differently was the complaint. The fixture is
    /// deliberately not in title order, so this assertion fails if the sort is ever dropped again.
    /// <para>
    /// "The Bureau" files under B: its sort title is "Bureau", exactly as a film's leading article is
    /// dropped. That is the one row here proving the series wall reads <c>Srt</c> and not <c>T</c>.
    /// </para>
    /// </remarks>
    [Fact]
    public async Task TheSeriesWallWithNoFacetOnIsInTitleOrderByTheSortTitle() =>
        Assert.Equal(
            new[] { "A Bare Series", "A Doubtful Series", "An Unlisted Series", "The Bureau" },
            await SeriesTitlesAsync(FilterState.Default));

    /// <remarks>
    /// The series wall does not skip a blank sort title as the movies wall does: the series files under the
    /// blank, which puts it first where its title would put it last.
    /// </remarks>
    [Fact]
    public void ASeriesWithAWhitespaceSortTitleFilesUnderTheBlankAndNotTheTitle() =>
        Assert.Equal(
            ["Zulu", "Alpha"],
            CatalogFilter.ApplyToShows(
                    [Show("Alpha", "alpha"), Show("Zulu", "zulu", srt: "  ")], FilterState.Default, NoMarks)
                .Select(s => s.T));

    /// <remarks>
    /// And THE ORDER SURVIVES THE FACET: the two that pass come back sorted, not in the order the
    /// document happens to list them in, which here is the reverse of it.
    /// </remarks>
    [Fact]
    public async Task TheSeriesWallSortsWhatAFacetLeaves()
    {
        var marks = await MarkedAsync(
            """
            {"v":1,"lists":[],"films":{},
             "series":{"a-bare-series":{"i":881,"fav":true},"the-bureau":{"i":2309,"fav":true}}}
            """);

        var shown = CatalogFilter.ApplyToShows(Series, FilterState.Default with { FavoritesOnly = true }, marks);

        Assert.Equal(new[] { "A Bare Series", "The Bureau" }, shown.Select(s => s.T));
    }

    [Fact]
    public async Task TheSeriesWallFiltersByTheStarUnderTheSlug() =>
        Assert.Equal(
            new[] { "The Bureau" },
            await SeriesTitlesAsync(FilterState.Default with { FavoritesOnly = true }));

    [Fact]
    public async Task TheSeriesWallFiltersByTheList() =>
        Assert.Equal(
            new[] { "A Bare Series" },
            await SeriesTitlesAsync(FilterState.Default with { ListId = Rewatch }));

    /// <remarks>
    /// <b>THE TITLE ALONE, because a series has no directors to search.</b> The movies wall reads the
    /// title and every director from one box labelled "Search titles and directors"; this wall's box
    /// says "Search titles" because that is all there is to read.
    /// </remarks>
    [Fact]
    public async Task TheSeriesWallSearchesTheTitleCaseInsensitively() =>
        Assert.Equal(
            new[] { "The Bureau" },
            await SeriesTitlesAsync(FilterState.Default with { Query = "bUrEaU" }));

    /// <remarks>
    /// <b>GENRE IS IGNORED HERE AND THAT IS THE DATA, NOT AN OVERSIGHT.</b> A series carries one
    /// aggregate genre string rather than the id list the checkboxes match on, so the panel never offers
    /// the control -- and an address copied from the movies wall, which CAN carry genre ids, must
    /// therefore filter nothing rather than empty the wall with no way to untick it.
    /// </remarks>
    [Fact]
    public async Task AGenreIdInTheAddressFiltersNothingOnTheSeriesWall() =>
        Assert.Equal(
            await SeriesTitlesAsync(FilterState.Default),
            await SeriesTitlesAsync(FilterState.Default.WithGenre(18, true)));

    [Theory]
    [InlineData(Confidence.Uncertain, "A Doubtful Series")]
    [InlineData(Confidence.Unmatched, "A Bare Series")]
    public async Task TheSeriesWallFiltersByTheConfidenceBand(Confidence band, string expected) =>
        Assert.Equal(
            new[] { expected },
            await SeriesTitlesAsync(FilterState.Default with { Band = band }));

    [Fact]
    public async Task TheSeriesWallFiltersByTheDecadeTheSeriesBeganIn() =>
        Assert.Equal(
            new[] { "A Bare Series" },
            await SeriesTitlesAsync(FilterState.Default.WithDecade(2000, true)));

    /// <remarks>
    /// A series with no first year is reachable only through "Year unknown", exactly as a film with no
    /// year is: it belongs to no decade, so no decade box can bring it back.
    /// </remarks>
    [Fact]
    public async Task TheSeriesWithNoFirstYearComesBackOnlyUnderYearUnknown() =>
        Assert.Equal(
            new[] { "An Unlisted Series" },
            await SeriesTitlesAsync(FilterState.Default with { YearUnknown = true }));

    [Fact]
    public async Task TheSeriesWallOrdersByFirstYearNewestFirstAndTheYearlessLast() =>
        Assert.Equal(
            new[] { "The Bureau", "A Bare Series", "A Doubtful Series", "An Unlisted Series" },
            await SeriesTitlesAsync(FilterState.Default with { Sort = SortOrder.Year }));

    /// <remarks>
    /// <b><see cref="SortOrder.Runtime"/> IS EPISODES HERE.</b> A series has no runtime, so the member
    /// the movies wall spends on "Runtime, longest first" is spent on total episodes, and the select says
    /// so. The fixture's four counts are four different numbers precisely so this cannot pass by
    /// accident against the title order.
    /// </remarks>
    [Fact]
    public async Task TheRuntimeOrderIsTotalEpisodesOnTheSeriesWall() =>
        Assert.Equal(
            new[] { "The Bureau", "An Unlisted Series", "A Doubtful Series", "A Bare Series" },
            await SeriesTitlesAsync(FilterState.Default with { Sort = SortOrder.Runtime }));

    /// <remarks>
    /// His own score, highest first, with everything unscored after all of it and in title order inside
    /// that tail -- the same ruling the movies wall records, keyed by the slug a series is marked under.
    /// </remarks>
    [Fact]
    public async Task TheSeriesWallOrdersByHisOwnScoreWithTheUnscoredAfterIt()
    {
        var marks = await MarkedAsync(
            """
            {"v":1,"lists":[],"films":{},
             "series":{"an-unlisted-series":{"i":3,"rate":9},"a-doubtful-series":{"i":2,"rate":4}}}
            """);

        var shown = CatalogFilter.ApplyToShows(Series, FilterState.Default with { Sort = SortOrder.Rating }, marks);

        Assert.Equal(
            new[] { "An Unlisted Series", "A Doubtful Series", "A Bare Series", "The Bureau" },
            shown.Select(s => s.T));
    }

    // ================================================================ what the panel can show

    /// <remarks>
    /// An address carrying a list id travels -- he sends himself a link, or deletes the list -- and the id
    /// means nothing here. Dropped rather than left to match nothing: a filter that empties the wall and
    /// offers no control to untick it is a wall that looks broken.
    /// </remarks>
    [Fact]
    public void WithinDropsAListThisBrowserDoesNotHold()
    {
        var asked = FilterState.Default with { ListId = "L9", FavoritesOnly = true };

        var shown = asked.Within([], [], yearUnknownExists: false, ratings: [], noRatingExists: false, lists: ["L1", "L2"]);

        Assert.Null(shown.ListId);
        Assert.True(shown.FavoritesOnly);   // the star is this browser's own and is never dropped
    }

    [Fact]
    public void WithinKeepsAListThisBrowserHolds() =>
        Assert.Equal(
            "L2",
            (FilterState.Default with { ListId = "L2" })
                .Within([], [], yearUnknownExists: false, ratings: [], noRatingExists: false, lists: ["L1", "L2"]).ListId);

    /// <remarks>Ordinal, as the document's own map is: two ids differing only in case are two lists.</remarks>
    [Fact]
    public void WithinComparesListIdsExactly() =>
        Assert.Null((FilterState.Default with { ListId = "l1" })
            .Within([], [], yearUnknownExists: false, ratings: [], noRatingExists: false, lists: ["L1"]).ListId);

    [Fact]
    public void EitherOfTheOwnersOwnFacetsIsAFilterAndHisOrderIsNot()
    {
        Assert.True((FilterState.Default with { FavoritesOnly = true }).IsFiltering);
        Assert.True((FilterState.Default with { ListId = "L1" }).IsFiltering);
        Assert.False((FilterState.Default with { Sort = SortOrder.Rating }).IsFiltering);
    }

    // ================================================================ content ratings

    private static MovieRecord Rated(string? cert, string title = "x", bool? checkedAlready = null) =>
        Film(title, cert: cert, checkedAlready: checkedAlready);

    private static ShowSummary RatedShow(string? cert, string title = "x", bool? checkedAlready = null) =>
        Show(title, title.ToLowerInvariant().Replace(' ', '-'), cert: cert, checkedAlready: checkedAlready);

    /// <remarks>
    /// Only values something on the wall holds are offered, and the order is the SCALE. NC-17 is in the
    /// fixture because G, PG-13 and R are already alphabetical: a test built on those three alone passes
    /// on an alphabetised list and proves nothing.
    /// </remarks>
    [Fact]
    public void TheRatingOptionsAreTheOnesSomeFilmHoldsInScaleOrder()
    {
        IReadOnlyList<MovieRecord> films =
            [Rated("R"), Rated("NC-17"), Rated("G"), Rated("R"), Rated("PG-13"), Rated(null, checkedAlready: true)];

        Assert.Equal(["G", "PG-13", "R", "NC-17"], CatalogFilter.RatingOptions(films));
    }

    [Fact]
    public void TheRatingOptionsForSeriesFollowTheSeriesScale()
    {
        IReadOnlyList<ShowSummary> shows = [RatedShow("TV-MA"), RatedShow("TV-14"), RatedShow("TV-Y7"), RatedShow("TV-Y")];

        Assert.Equal(["TV-Y", "TV-Y7", "TV-14", "TV-MA"], CatalogFilter.RatingOptionsForShows(shows));
    }

    [Fact]
    public void ATokenTmdbSpellsItsOwnWayIsOfferedAfterTheKnownScaleInTheOrderMet()
    {
        IReadOnlyList<MovieRecord> films = [Rated("Z/Odd"), Rated("R"), Rated("M/PG"), Rated("Z/Odd")];

        Assert.Equal(["R", "Z/Odd", "M/PG"], CatalogFilter.RatingOptions(films));
    }

    [Fact]
    public void OnlyACheckedFilmWithNoCertificationIsInTheAbsentBucket()
    {
        Assert.True(CatalogFilter.AnyWithNoRating([Rated(null, checkedAlready: true)]));
        Assert.False(CatalogFilter.AnyWithNoRating([Rated(null, checkedAlready: null)]));
        Assert.False(CatalogFilter.AnyWithNoRating([Rated("R")]));
        Assert.True(CatalogFilter.AnyShowWithNoRating([RatedShow(null, checkedAlready: true)]));
        Assert.False(CatalogFilter.AnyShowWithNoRating([RatedShow(null)]));
        Assert.False(CatalogFilter.AnyShowWithNoRating([RatedShow("TV-MA")]));
    }

    [Fact]
    public void TickingARatingShowsOnlyFilmsCarryingItAndHidesEveryUncheckedOne()
    {
        IReadOnlyList<MovieRecord> films =
            [Rated("R", "Se7en"), Rated("G", "Bambi"), Rated(null, "Nobody Looked"), Rated(null, "Bare", true)];
        var state = FilterState.Default with { Ratings = ["R"] };

        Assert.Equal(["Se7en"], CatalogFilter.Apply(films, state, NoMarks).Select(f => f.T));
    }

    [Fact]
    public void TickingTwoRatingsShowsFilmsCarryingEitherOfThem()
    {
        IReadOnlyList<MovieRecord> films = [Rated("R", "Se7en"), Rated("G", "Bambi"), Rated("PG", "Babe")];
        var state = FilterState.Default.WithRating("R", true).WithRating("G", true);

        Assert.Equal(["Bambi", "Se7en"], CatalogFilter.Apply(films, state, NoMarks).Select(f => f.T));
    }

    [Fact]
    public void TickingTheAbsentBucketShowsOnlyCheckedFilmsWithNothingFound()
    {
        IReadOnlyList<MovieRecord> films =
            [Rated("R", "Se7en"), Rated(null, "Checked", true), Rated(null, "Unchecked")];
        var state = FilterState.Default with { RatingNone = true };

        Assert.Equal(["Checked"], CatalogFilter.Apply(films, state, NoMarks).Select(f => f.T));
    }

    [Fact]
    public void ARatingAndTheAbsentBucketTickedTogetherShowBoth()
    {
        IReadOnlyList<MovieRecord> films =
            [Rated("R", "Se7en"), Rated("G", "Bambi"), Rated(null, "Checked", true), Rated(null, "Unchecked")];
        var state = FilterState.Default with { Ratings = ["R"], RatingNone = true };

        Assert.Equal(["Checked", "Se7en"], CatalogFilter.Apply(films, state, NoMarks).Select(f => f.T));
    }

    [Fact]
    public void TheRatingFacetFiltersTheSeriesWallTheSameWay()
    {
        IReadOnlyList<ShowSummary> shows =
            [RatedShow("TV-MA", "Dark"), RatedShow("TV-G", "Bluey"), RatedShow(null, "Bare", true), RatedShow(null, "Unseen")];

        Assert.Equal(["Dark"], CatalogFilter.ApplyToShows(shows, FilterState.Default with { Ratings = ["TV-MA"] }, NoMarks).Select(s => s.T));
        Assert.Equal(["Bare"], CatalogFilter.ApplyToShows(shows, FilterState.Default with { RatingNone = true }, NoMarks).Select(s => s.T));
    }

    [Fact]
    public void ARatingTokenIsMatchedExactlyNotCaseFolded()
    {
        IReadOnlyList<MovieRecord> films = [Rated("R", "Se7en")];

        Assert.Empty(CatalogFilter.Apply(films, FilterState.Default with { Ratings = ["r"] }, NoMarks));
    }

    [Fact]
    public void TheRatingTogglersTickAndUntick()
    {
        var ticked = FilterState.Default.WithRating("R", true).WithRating("G", true).WithRating("R", true).WithRatingNone(true);

        Assert.Equal(["G", "R"], ticked.Ratings);   // scale order, whatever order they were ticked in
        Assert.True(ticked.RatingNone);
        Assert.True(ticked.IsFiltering);

        var cleared = ticked.WithRating("R", false).WithRating("G", false).WithRatingNone(false);

        Assert.Empty(cleared.Ratings);
        Assert.False(cleared.IsFiltering);
        Assert.True(FilterState.Default.WithRating("R", true).IsFiltering);
        Assert.True(FilterState.Default.WithRatingNone(true).IsFiltering);
    }

    /// <remarks>
    /// A filter the visitor can neither see nor untick must not be silently narrowing the list. The second
    /// half is the positive case: a rating this wall DOES hold survives, so the pruning is not a blanket drop.
    /// </remarks>
    [Fact]
    public void AnAddressAskingForARatingNoFilmHoldsIsDropped()
    {
        var asked = FilterState.Default with { Ratings = ["NC-17", "R"], RatingNone = true };

        var effective = asked.Within([], [], false, ["R"], noRatingExists: false, []);

        Assert.Equal(["R"], effective.Ratings);
        Assert.False(effective.RatingNone);
    }

    [Fact]
    public void TheAbsentBucketSurvivesWhenSomeTitleIsInIt()
    {
        var asked = FilterState.Default with { RatingNone = true };

        Assert.True(asked.Within([], [], false, [], noRatingExists: true, []).RatingNone);
    }

    /// <remarks>The vocabularies are disjoint, so each wall must drop the other's tokens -- both directions.</remarks>
    [Fact]
    public void AFilmTokenOnTheSeriesWallAndASeriesTokenOnTheFilmsWallAreBothDropped()
    {
        FilterState Ask(params string[] tokens) => FilterState.Default with { Ratings = tokens };

        IReadOnlyList<string> films = CatalogFilter.RatingOptions([Rated("PG-13")]);
        IReadOnlyList<string> series = CatalogFilter.RatingOptionsForShows([RatedShow("TV-MA")]);

        var onFilms = Ask("TV-MA", "PG-13").Within([], [], false, films, false, []);
        var onSeries = Ask("TV-MA", "PG-13").Within([], [], false, series, false, []);

        Assert.Equal(["PG-13"], onFilms.Ratings);
        Assert.Equal(["TV-MA"], onSeries.Ratings);
    }

    /// <remarks>
    /// The three predicates agree on what a value is. A whitespace-only Cert is not one: it is bare when
    /// checked, so it is in the absent bucket, and never offered as a rating. The pipeline is not expected
    /// to write it (blank is sent to "checked, none" at the boundary); the point is that they cannot disagree.
    /// </remarks>
    [Fact]
    public void AWhitespaceCertificationIsBareInEveryPredicate()
    {
        IReadOnlyList<MovieRecord> films = [Rated("  ", "Blank", true), Rated("R", "Se7en")];

        Assert.True(CatalogFilter.AnyWithNoRating(films));
        Assert.Equal(["R"], CatalogFilter.RatingOptions(films));
        Assert.Equal(["Blank"], CatalogFilter.Apply(films, FilterState.Default with { RatingNone = true }, NoMarks).Select(f => f.T));
    }
}
