using System.Collections.ObjectModel;
using System.Globalization;
using MovieLibrary.Core.Identity;
using MovieLibrary.Core.Matching;
using MovieLibrary.Core.Models;
using MovieLibrary.Core.Parsing;
using MovieLibrary.Core.Text;

namespace MovieLibrary.Enrich.Emit;

/// <summary>
/// Builds a full-size catalog from the Sheet alone, with zero TMDB calls, so UI
/// work is never gated on enrichment progress. Synthetic values are derived from a
/// stable hash (<see cref="Seed"/>) of the title or name, each field with its own salt, making every run byte-identical.
/// </summary>
/// <remarks>
/// <para>Real from the Sheet: title, runtime, directors, the Apple genre (<c>Ag</c>) and purchase bundle. Everything
/// else is synthesized, including the cast row, the genre facet ids and the collection, because a UI built
/// against empty values could not exercise them before a real run (about 5,600 requests).</para>
/// <para><b>Owned versus total.</b> As in a real run, the Sheet's episode rows are the owned episodes. A real run takes
/// the total from TMDB's season counts; a fixture has no TMDB, so it invents the episodes TMDB would list that the
/// owner lacks (<c>O</c> false, titled "Fixture episode N: ..."): at the numbers the owner skipped, and past the last
/// one. The shape is seeded per series so a library has them all: about one in ten fully owned (the reveal toggle
/// shows nothing extra), most missing a few, some about half, and some missing two thirds or more. Without this
/// every series would be fully owned and the owned-only view with its reveal toggle could not be built or reviewed.
/// Seasons follow the same rule: a padded series lists every season from 1 to its last owned one, so a season the
/// owner skipped is a wholly unowned season (Owned 0, six to twenty-four unowned episodes) among the owned ones, and
/// a big-gap series may list up to three more past the last. The owned-only season list must drop these; the full
/// list shows them.</para>
/// <para><b>Placement follows TvPipeline.</b> A bare-named row (no season) is matched by name against the series' TMDB
/// list, and a row that finds an episode CLAIMS it: it comes out owned in that episode's true season with a date, runtime
/// and overview. Only a name TMDB does not list falls through to season 0, the "unplaced" group: ordinal name order,
/// numbered from 1, no date, runtime or overview, never padded. Nobody knows the real match rate, so the fixtures cover
/// the range, drawn per series: three in ten fully matched (no season 0), six in ten matching 55 to 90 percent of their
/// names, one in ten matching none. Season 0 therefore holds a minority of owned episodes. A series with no numbered row
/// gets an invented TMDB list (at most 20 seasons) for its claimed rows; a series with numbered rows lets its matching
/// extras claim unowned slots of its numbered seasons, and when those run out its latest season grows, always leaving one
/// episode unowned in a padded series. The same numbered episode listed twice is one. A few owned numbered episodes are
/// ones TMDB does not list: owned, with nothing but a title. Some few-missing and half-missing series mix: early seasons
/// the owner has all of beside a latest season he has part of. Series spelling, genre and runtime are what most of a
/// series' rows say, ties ordinal, because Apple does not keep its export order stable.</para>
/// <para><b>Collections, taglines, air dates.</b> A collection holds two to five films that are neighbours in ordinal
/// title order, named after the first of them, so the "other films in this collection" view has films to show. About
/// four films in five get a synthetic tagline and the rest none, so both layouts are exercised. Every episode TMDB lists,
/// owned or not, has an ISO air date that ascends through its season.</para>
/// <para><b>No image path is ever produced</b> (<c>P</c>, <c>B</c>, cast <c>P</c>, episode stills): with no path the
/// UI cannot request an image, so fixture data cannot cause a single HTTP request.</para>
/// <para><b>No franchise and no sort-title provenance is supplied</b> (<c>Fr</c>, <c>SrtOwn</c>; <c>Srt</c>
/// itself is never set here either). A <c>dev-data</c> fixture catalogue therefore holds nothing for a
/// franchise line or a "Sorts as" row to show.</para>
/// <para><b>Match confidence, and the three bands.</b> A matched film is <c>0.95</c> unless it was drawn into the
/// uncertain minority (see <see cref="IsUncertain"/>), and an unmatched one is <c>0</c>. The best an algorithmic
/// match can score is 0.95, so <c>Mc == 1.0</c> means only "a human confirmed this in the record store", and
/// fixtures must never claim it. All three of <c>ConfidenceBand</c>'s bands therefore occur in a fixture run: until
/// they did, <c>Mc</c> was only ever 0 or 0.95 and the "Needs review" badge -- the LARGER of the two degraded bands
/// in the real catalog -- could not appear anywhere on a fixture-built site, which is the only way the owner can
/// look at the page without a real TMDB run.
/// A series is <c>1.0</c>: <c>TvPipeline</c> gives an exact name match 1.0, and a fixture series carries the name
/// from the Sheet itself, so it matches exactly by construction.</para>
/// <para><b>An unmatched film is genuinely degraded</b>, in the shape the pipeline really publishes (see
/// <c>tests/fixtures/movies-three-records.json</c>): no year, no genre ids, no cast, no overview, no tagline, no
/// collection and a vote of 0, with only the Sheet's own title, runtime, Apple genre, directors and bundle left.
/// Everything absent there is a field TMDB supplies, and TMDB supplied nothing. Giving these films a synthetic year
/// and a four-person cast made every tile on a fixture-built site look healthy, so a UI branch on a null year
/// passed over nothing and the degraded-record branches were never visibly exercised.</para>
/// </remarks>
public static class FixtureGenerator
{
    private static readonly SortedDictionary<int, string> GenreTable = new()
    {
        [28] = "Action", [12] = "Adventure", [16] = "Animation", [35] = "Comedy", [80] = "Crime",
        [99] = "Documentary", [18] = "Drama", [10751] = "Family", [14] = "Fantasy", [36] = "History",
        [27] = "Horror", [10402] = "Music", [9648] = "Mystery", [10749] = "Romance",
        [878] = "Science Fiction", [10770] = "TV Movie", [53] = "Thriller", [10752] = "War",
        [37] = "Western",
    };

    /// <summary>
    /// The real TMDB movie-genre ids and names, in id order. Every id a fixture film carries in <c>G</c> is a key
    /// here, so the fixture-mode <c>CatalogMeta.Genres</c> can be built from it and the facet never shows a bare
    /// number. Read-only: it is shared by every caller.
    /// </summary>
    public static IReadOnlyDictionary<int, string> Genres { get; } = new ReadOnlyDictionary<int, string>(GenreTable);

    private static readonly int[] GenreIds = [.. GenreTable.Keys];

    // How the Apple genre text finds a TMDB genre: by name, ignoring case. "Sci-Fi" is the Apple spelling of the
    // TMDB name "Science Fiction". "Kids" and "Holiday" have no TMDB namesake and fall through to the seed.
    private static readonly Dictionary<string, int> GenreByName = BuildNameIndex();

    private static Dictionary<string, int> BuildNameIndex()
    {
        var index = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase) { ["Sci-Fi"] = 878 };
        foreach (var (id, name) in GenreTable) index[name] = id;
        return index;
    }

    private static readonly string[] Sentences =
    [
        "A quiet life is upended when an old debt comes due.",
        "Two strangers discover they are chasing the same answer.",
        "An ordinary evening turns into the longest night of their lives.",
        "Everything changes after a single, unremarkable decision.",
        "The past refuses to stay buried.",
    ];

    // Invented on purpose: none of these is a real actor. The lengths are deliberately uneven, from five characters
    // to over sixty, with accents and an apostrophe ('), because stressing the cast row layout is the point.
    // Each pool has a PRIME size (23) so PickFour with any stride 1..22 always lands on four distinct entries.
    private static readonly string[] CastNames =
    [
        "Bo Lin", "Ada Kwe", "Ilo Venn", "Tam Orlo", "J. R. Vo", "Imogen Thrupp", "Lucan Dunmarrow",
        "Corwin Pellesmere", "Søren Ibbotsworth", "Zoë Anselm-Quirke", "Thaddeus Orrinwick",
        "Ptolemy Vandersloot", "Marisol Quindlebert", "Anwen Tolliver-Brae", "Yevgenia Strathmoor",
        "Odalys Fenwright-Haze", "Nkechi Oyelaran-Bright", "Zephyrine Marrowby-Dunmore",
        "Raghnall MacQuillan-Dourwood", "Fitzwilliam Crabtree-Holloway", "Esperanza Villalobos-Thornquist",
        "Hyacinthe Philomena Abernook-Kowalzig-Fitzmarrow-Dunstanbury",
        "Maximilian Alasdair Quillfeather-Dunstable von Wetherspoon-Marsh",
    ];

    private static readonly string[] CharacterNames =
    [
        "Kit", "Mum", "Himself", "Old Pete", "Young Mateo", "The Stranger", "The Baroness", "Sergeant Tuck",
        "Uncle Barnaby", "Dr. Imelda Voss", "Nurse Bellwether", "Grandmother Ysolde", "Second Henchman, Left",
        "Voice of the Computer", "Taxi Driver (uncredited)", "Captain Rowena Ashgrove",
        "The Innkeeper's Daughter", "Mrs. Philippa Tidewell-Cross", "Professor Ignatius Blackthorne-Wyke",
        "Lieutenant Commander Odette Varnham-Gray", "Detective Sergeant Alaric Penhallow-Strand",
        "Man in Elevator #2",
        "The Honourable Lady Ottoline Marchbanks-Thistlewood, Dowager Countess of Upper Nowhere",
    ];

    // Distinct salts give each synthetic field its own stream from one seed, so the collection, genres and
    // cast of a film are not all functions of the same low bits.
    private const int SaltCollection = 1, SaltGenre = 2, SaltSecondGenreChance = 3, SaltSecondGenre = 4,
                      SaltCastStart = 5, SaltCastStride = 6, SaltRoleStart = 7, SaltRoleStride = 8,
                      SaltTaglineChance = 9, SaltTaglineText = 10, SaltCollectionSize = 11,
                      SaltSeriesShape = 12, SaltSeasonTail = 13, SaltAirStart = 14, SaltEpisodeTitle = 15,
                      SaltTrailingSeasons = 16, SaltUnownedSeasonSize = 17, SaltYear = 18, SaltVote = 19,
                      SaltOverview = 20, SaltId = 21, SaltFirstYear = 22, SaltSeasonComplete = 23, SaltMixedSeries = 24,
                      SaltMatchShape = 25, SaltMatchRate = 26, SaltRowMatch = 27, SaltClaimOrder = 28, SaltSlotRank = 29,
                      SaltClaimSeasonSize = 30, SaltUnlisted = 31, SaltUnmatched = 32,
                      SaltUncertain = 33, SaltUncertainScore = 34, SaltCert = 35, SaltCertNothing = 36, SaltCertToken = 37;

    // Obviously synthetic, from a few words to a sentence that must wrap, because the tagline is a laid-out field.
    private static readonly string[] Taglines =
    [
        "Fixture: short.",
        "Fixture tagline, not a real one.",
        "Fixture: a made-up tagline of a middling length.",
        "Fixture: this tagline is invented to fill the space where a real one would go.",
        "Fixture: a deliberately long tagline that exists only so the layout has to decide where it wraps, whether " +
        "it truncates, and what happens to everything beside it when it does.",
    ];

    // The title of an episode the owner does not have: "Fixture episode 7: ..." with a stem of uneven length.
    private static readonly string[] UnownedTitleStems =
    [
        "Unowned",
        "Not In The Library Yet",
        "The One Missing From The Shelf",
        "A Gap In The Run",
        "A Deliberately Long Title For An Episode The Owner Does Not Have, To See Where It Wraps",
    ];

    // A season is padded up to its highest owned number, but never past this: one mistyped "Episode 2000000000"
    // on the Sheet must not become two billion fixture episodes.
    private const int MaxFilledEpisodeNumber = 200;

    // The same guard for seasons: one mistyped "Season 2000000000" must not become two billion fixture seasons.
    private const int MaxFilledSeasonNumber = 30;

    // An invented TMDB list (for a series with no numbered row) has at most this many seasons of at most 24 episodes,
    // and a series with numbered rows grows its latest season by at most this many to hold extra claimed rows.
    private const int MaxInventedSeasons = 20;
    private const int MaxInventedSlots = MaxInventedSeasons * 24;
    private const int MaxAppendedSlots = 30;

    /// <summary>
    /// A hash of the text that is the same in every process, on every machine and under every culture, because the
    /// output must be byte-identical between runs. Never <c>string.GetHashCode</c>, <c>HashCode.Combine</c> or a comparer's
    /// <c>GetHashCode</c>: .NET randomises those per process, and every in-process comparison would still pass.
    /// FixtureGeneratorGoldenTests pins literal values for exactly this reason.
    /// </summary>
    private static int Seed(string s)
    {
        var h = 17;
        foreach (var c in s) h = unchecked(h * 31 + c);

        // Mask, never Math.Abs: Math.Abs(int.MinValue) throws OverflowException, and some title hashes to it.
        return h & int.MaxValue;
    }

    /// <summary>A deterministic value in [0, bound) from a seed and a salt (a murmur3-style finaliser).</summary>
    private static int Pick(int seed, int salt, int bound)
    {
        unchecked
        {
            var x = (uint)seed ^ ((uint)salt * 0x9E3779B9u);
            x = (x ^ (x >> 16)) * 0x85EBCA6Bu;
            x = (x ^ (x >> 13)) * 0xC2B2AE35u;
            x ^= x >> 16;
            return (int)(x % (uint)bound);
        }
    }

    // How often each degraded band is drawn, chosen to put about as many badges on a fixture-built page as the
    // shipped one carries. The real catalog measured 20 unmatched and 171 uncertain of 1,456 -- 1.4% and
    // 11.8%; over the 1,457-row library the Core tests use these draws give 17 and 202, so 1.2% and 13.9%.
    // Neither figure is asserted anywhere: both move with the Sheet, and the real one with the TMDB cache too.
    private const int UnmatchedInEvery = 80, UncertainInEvery = 8;

    /// <summary>
    /// A film no TMDB search matched: id 0, and the Sheet's data alone. Every fixture film used to get a unique
    /// non-zero id, which is exactly why M122 reached production: no test could express the unmatched case.
    /// </summary>
    /// <remarks>
    /// Factored out because <see cref="Collections"/> asks the same question. A collection is a TMDB field, so a
    /// film TMDB never matched cannot be in one -- and leaving it in the draw would cut a run short and leave a
    /// collection of one, which <c>FixtureGeneratorRealismTests</c> rightly forbids.
    /// </remarks>
    private static bool IsUnmatched(int seed) => Pick(seed, SaltUnmatched, UnmatchedInEvery) == 0;

    // A certification fixture needs every matched state to exist, so the detail page's three renderings and the
    // facet are each met: a fetched token, a lookup that found nothing, and a title nothing has looked up.
    // An UNMATCHED film is (null, null) at its call site, because the pipeline never looks up an id it lacks.
    // The SERIES call site has no such guard, because this generator never produces an unmatched series (every show
    // is given an id); FixtureGeneratorCatalogTests pins that premise, so a generator that began to would fail there
    // instead of handing an id-less series a token.
    private const int CertUncheckedInEvery = 8, CertNothingInEvery = 6;

    /// <summary>
    /// The pair a matched title carries. ONE draw and not two independent ones: a token beside a null
    /// <c>CertChecked</c> is a state the pipeline cannot write (<see cref="CertificationFields.From"/>), and two
    /// independent picks would publish it.
    /// </summary>
    private static (string? Cert, bool? CertChecked) CertFor(int seed, IReadOnlyList<string> scale)
    {
        if (Pick(seed, SaltCert, CertUncheckedInEvery) == 0) return (null, null);
        if (Pick(seed, SaltCertNothing, CertNothingInEvery) == 0) return (null, true);
        return (scale[Pick(seed, SaltCertToken, scale.Count)], true);
    }

    /// <summary>A matched film the pipeline accepted on thin evidence: a REAL id with a score below the threshold.</summary>
    /// <remarks>
    /// The id is what separates this band from <see cref="IsUnmatched"/>, not the score: <c>ConfidenceBand.Of</c>
    /// checks <c>I == 0</c> first because the pipeline writes <c>Mc: 0</c> for every unmatched film even when its
    /// best candidate scored 0.4. So an uncertain fixture film keeps its id and carries every other TMDB field;
    /// only its score says a human should look at it.
    /// </remarks>
    private static bool IsUncertain(int seed) => Pick(seed, SaltUncertain, UncertainInEvery) == 0;

    /// <summary>
    /// An uncertain film's score: one of five 0.05 steps below <see cref="MatchScorer.AcceptThreshold"/>, so the
    /// band holds a spread rather than one repeated number.
    /// </summary>
    /// <remarks>
    /// Derived from <see cref="MatchScorer.AcceptThreshold"/> and NEVER spelled 0.75, for the reason
    /// <c>ConfidenceBand</c> gives: a literal would let these fixtures' idea of "confident" drift from the
    /// pipeline's silently, and the drift would show up as records badged wrongly rather than as a failing test.
    /// Never 0 either -- 0 is what the pipeline writes when no match was made at all.
    /// </remarks>
    private static double UncertainScore(int seed)
        => Math.Round(MatchScorer.AcceptThreshold - 0.05 * (1 + Pick(seed, SaltUncertainScore, 5)), 2);

    /// <summary>Four billed names in four distinct roles, from the two prime-sized pools.</summary>
    private static CastMember[] BuildCast(int seed)
    {
        var names = PickFour(CastNames, seed, SaltCastStart, SaltCastStride);
        var roles = PickFour(CharacterNames, seed, SaltRoleStart, SaltRoleStride);
        return [.. names.Select((name, i) => new CastMember(name, roles[i], null))];
    }

    /// <summary>Four distinct entries from a prime-sized pool: start anywhere, stride by any 1..size-1.</summary>
    private static string[] PickFour(string[] pool, int seed, int startSalt, int strideSalt)
    {
        var start = Pick(seed, startSalt, pool.Length);
        var stride = 1 + Pick(seed, strideSalt, pool.Length - 1);
        return [.. Enumerable.Range(0, 4).Select(k => pool[(start + k * stride) % pool.Length])];
    }

    /// <summary>An id must be unique within its list (favorites are keyed by it), so step past any taken one.</summary>
    private static int ClaimId(HashSet<int> taken, int first)
    {
        var id = first;
        while (!taken.Add(id)) id++;
        return id;
    }

    /// <summary>
    /// One or two TMDB genre ids. Each part of the Apple text that names a TMDB genre ("Action &amp; Adventure" is
    /// Action and Adventure) comes first, so the facet agrees with <c>Ag</c>. A genre that names none is drawn from
    /// the seed. A single genre gets a seeded second one about half the time, so films sit in two facet buckets.
    /// </summary>
    private static int[] GenresFor(string appleGenre, int seed)
    {
        var ids = appleGenre
            .Split('&', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries)
            .Where(GenreByName.ContainsKey)
            .Select(part => GenreByName[part])
            .Distinct()
            .Take(2)
            .ToList();

        if (ids.Count == 0) ids.Add(GenreIds[Pick(seed, SaltGenre, GenreIds.Length)]);

        if (ids.Count == 1 && Pick(seed, SaltSecondGenreChance, 2) == 0)
        {
            var second = GenreIds[Pick(seed, SaltSecondGenre, GenreIds.Length)];
            if (second != ids[0]) ids.Add(second);
        }

        return [.. ids];
    }

    /// <summary>
    /// Puts roughly a quarter of the MATCHED films (the same seeded pick as ever) into collections of two to five.
    /// They are taken in ordinal title order and cut into runs, each run named "{first title} Collection" the way
    /// TMDB names one, so a collection is a handful of neighbouring titles and the UI has other films to group. A
    /// lone film left over at the very end gets no collection rather than a collection of one.
    /// </summary>
    /// <remarks>
    /// Unmatched films are kept out of the draw rather than having their collection cleared afterwards. A
    /// collection is a TMDB field and TMDB matched nothing, so they have none either way -- but clearing it after
    /// the runs were cut would leave a run one member short, and a collection of one is the thing this method
    /// exists to avoid.
    /// </remarks>
    private static string?[] Collections(IReadOnlyList<SheetRow> rows)
    {
        var names = new string?[rows.Count];
        var members = Enumerable.Range(0, rows.Count)
            .Where(i => !IsUnmatched(Seed(rows[i].Title)) && Pick(Seed(rows[i].Title), SaltCollection, 4) == 0)
            .OrderBy(i => rows[i].Title, StringComparer.Ordinal)
            .ToList();

        for (var at = 0; members.Count - at >= 2;)
        {
            var left = members.Count - at;
            var first = rows[members[at]].Title;
            var size = Math.Min(left, 2 + Pick(Seed(first), SaltCollectionSize, 4));

            for (var k = at; k < at + size; k++) names[members[k]] = $"{first} Collection";
            at += size;
        }

        return names;
    }

    /// <summary>
    /// How many episodes TMDB would list past the owner's last one, drawn per season. The shape is drawn once per
    /// series from its name, so a library has all four: fully owned (0, the caller never asks), a few missing
    /// (1 to 4), about half missing, and a large gap (two to three times as many unowned as owned).
    /// </summary>
    private static int MissingTail(int shape, int owned, int seasonSeed)
    {
        if (shape <= 6) return 1 + Pick(seasonSeed, SaltSeasonTail, 4);

        if (shape <= 8)
        {
            var low = Math.Max(1, (owned + 1) / 2);
            return low + Pick(seasonSeed, SaltSeasonTail, owned - low + 1);
        }

        return 2 * owned + Pick(seasonSeed, SaltSeasonTail, owned + 2);
    }

    /// <summary>A weekly air date from the series' start; a season starts a year after the one before.</summary>
    private static string AirDate(DateTime start, int season, int episode)
    {
        var days = (long)(Math.Max(season, 1) - 1) * 365 + (long)(Math.Max(episode, 1) - 1) * 7;
        return start.AddDays(Math.Min(days, 36_500)).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
    }

    /// <summary>How many whole seasons TMDB would list past the owner's last: none for most, up to three for a big gap.</summary>
    private static int TrailingSeasons(int shape, int seriesSeed)
        => shape <= 6 ? 0
         : shape <= 8 ? Pick(seriesSeed, SaltTrailingSeasons, 2)
         : 1 + Pick(seriesSeed, SaltTrailingSeasons, 3);

    /// <summary>An episode TMDB lists and the owner does not have: a synthetic title, the series' runtime, no still.</summary>
    private static EpisodeRecord UnownedEpisode(string name, int season, int number, DateTime start, int runtime)
    {
        var title = $"Fixture episode {number}: " +
                    UnownedTitleStems[Pick(Seed($"{name}/{season}/{number}"), SaltEpisodeTitle, UnownedTitleStems.Length)];
        return new EpisodeRecord(number, title, false, AirDate(start, season, number), runtime, null,
                                 Sentences[Seed(title) % Sentences.Length]);
    }

    /// <summary>A season TMDB lists and the owner has no episode of: six to twenty-four unowned episodes, Owned 0.</summary>
    private static SeasonRecord UnownedSeason(string name, int season, DateTime start, int runtime)
    {
        var count = 6 + Pick(Seed($"{name}/{season}"), SaltUnownedSeasonSize, 19);
        var eps = Enumerable.Range(1, count).Select(n => UnownedEpisode(name, season, n, start, runtime)).ToArray();
        return new SeasonRecord(season, 0, eps.Length, eps);
    }

    /// <summary>
    /// Does a bare-named row find an episode of the same name in this series' TMDB list? A real run asks that of each
    /// name, and the answer depends on how well Apple's titles agree with TMDB's, which nobody knows yet. So the rate is
    /// drawn per series: three in ten series are matched in full (no unmatched rows), six in ten match 55 to 90 percent
    /// of their names (each name decided by its own hash, so row order never matters), one in ten matches none.
    /// </summary>
    private static bool Claims(int seriesSeed, string rowName)
    {
        var kind = Pick(seriesSeed, SaltMatchShape, 10);
        if (kind <= 2) return true;
        if (kind == 9) return false;
        return Pick(Seed(rowName), SaltRowMatch, 100) < 55 + Pick(seriesSeed, SaltMatchRate, 36);
    }

    /// <summary>
    /// The slots a set of claimers take: ranked by a hash of series, season and number, then put back in order. Which
    /// slots are chosen is fixed by names and numbers alone, never by the order of the Sheet's rows, and the hash is
    /// <see cref="Seed"/>, which is the same in every process.
    /// </summary>
    private static List<(int Season, int E)> PickSlots(string name, IEnumerable<(int Season, int E)> candidates, int count)
        => [.. candidates
            .OrderBy(c => Pick(Seed($"{name}/{c.Season}/{c.E}"), SaltSlotRank, int.MaxValue)).ThenBy(c => c.Season).ThenBy(c => c.E)
            .Take(count).OrderBy(c => c.Season).ThenBy(c => c.E)];

    /// <summary>The order claimers are dealt slots in: a hash of the name, ties ordinal, so row order never matters.</summary>
    private static List<string> ClaimOrder(IEnumerable<string> claimers)
        => [.. claimers.OrderBy(n => Pick(Seed(n), SaltClaimOrder, int.MaxValue)).ThenBy(n => n, StringComparer.Ordinal)];

    /// <summary>An episode a bare row claimed: owned, carrying the row's name and a TMDB-style date, runtime and overview.</summary>
    private static EpisodeRecord ClaimedEpisode(string who, int season, int number, DateTime start, int runtime)
        => new(number, who, true, AirDate(start, season, number), runtime, null, Sentences[Seed(who) % Sentences.Length]);

    /// <summary>
    /// An owned numbered row whose season and episode TMDB does not list is added owned with nothing but its title: no
    /// date, runtime, still or overview (TvPipeline.Place). A few episodes are drawn that way, so the state is reachable.
    /// </summary>
    private static bool Unlisted(string name, int season, int number)
        => Pick(Seed($"{name}/{season}/{number}/unlisted"), SaltUnlisted, 40) == 0;

    private static T MostCommon<T>(IEnumerable<T> values, IComparer<T> ties) where T : notnull
        => values.GroupBy(v => v).OrderByDescending(g => g.Count()).ThenBy(g => g.Key, ties).First().Key;

    /// <summary>
    /// A series' episode runtime: the most common among its rows (ties: the shorter), so the order of Apple's rows, which
    /// is not stable, cannot change it. A row that cannot be read is skipped; a series with none readable still throws.
    /// </summary>
    private static int SeriesRuntime(IReadOnlyList<SheetRow> rows)
    {
        var minutes = new List<int>();
        foreach (var row in rows)
        {
            try { minutes.Add(RuntimeParser.EpisodeMinutes(row.Runtime)); }
            catch (FormatException) { }
        }

        return minutes.Count > 0 ? MostCommon(minutes, Comparer<int>.Default) : RuntimeParser.EpisodeMinutes(rows[0].Runtime);
    }

    /// <summary>
    /// A series with numbered rows: its matching bare rows claim episodes TMDB lists and the owner would not otherwise
    /// have, scattered over the unowned slots of the numbered seasons. A padded series' latest numbered season keeps its
    /// highest unowned episode, so it stays incomplete. If the extras outnumber the free slots, TMDB's latest season runs
    /// longer than the owner's rows and grows to hold them (up to a limit). Returns the extras still without a slot, which
    /// are unmatched; the seasons are updated in place.
    /// </summary>
    private static List<string> ClaimSlots(
        List<SeasonRecord> seasons, List<string> claimers, int latest, string name, bool padded, DateTime start, int runtime)
    {
        var kept = padded
            ? seasons.Where(s => s.N == latest).SelectMany(s => s.Eps.Where(e => !e.O)).Select(e => e.E).DefaultIfEmpty(-1).Max()
            : -1;
        var free = seasons.SelectMany(s => s.Eps.Where(e => !e.O && !(s.N == latest && e.E == kept)).Select(e => (Season: s.N, e.E)));
        var slots = PickSlots(name, free, claimers.Count);
        var order = ClaimOrder(claimers);
        var claimed = slots.Zip(order).ToDictionary(x => x.First, x => x.Second);

        var lastEpisode = seasons.Where(s => s.N == latest).Select(s => s.Eps.Max(e => e.E)).DefaultIfEmpty(int.MaxValue).Max();
        var grown = lastEpisode <= MaxFilledEpisodeNumber ? order.Skip(slots.Count).Take(MaxAppendedSlots).ToList() : [];

        for (var i = 0; i < seasons.Count; i++)
        {
            var season = seasons[i];
            var eps = season.Eps.Select(e => claimed.TryGetValue((season.N, e.E), out var who) ? e with { T = who, O = true } : e);
            if (season.N == latest)
                eps = eps.Concat(grown.Select((who, k) => ClaimedEpisode(who, season.N, lastEpisode + 1 + k, start, runtime)));

            var all = eps.ToArray();
            seasons[i] = season with { Owned = all.Count(e => e.O), Total = all.Length, Eps = all };
        }

        return order.Skip(slots.Count + grown.Count).ToList();
    }

    /// <summary>
    /// A series with no numbered row has no TMDB list to claim from, so one is invented: the matching bare rows plus a
    /// shape-sized number of unowned episodes (none when the series is fully owned), in seasons of 6 to 24 episodes, at
    /// most <see cref="MaxInventedSeasons"/> of them: a series with hundreds of bare rows does not invent hundreds of
    /// seasons, and the rows beyond what such a list holds are unmatched. The rows take a pseudo-random subset of the
    /// slots, so unowned episodes sit among the owned ones, and the final episode of a padded list is never claimed, so
    /// the latest season is incomplete. Returns the seasons and the unmatched rows.
    /// </summary>
    private static (List<SeasonRecord> Seasons, List<string> Unmatched) ClaimedSeasons(
        string name, int shape, int bareCount, List<string> claimers, DateTime start, int runtime)
    {
        var order = ClaimOrder(claimers);
        var room = MaxInventedSlots - (shape > 0 ? 1 : 0);
        var kept = order.Take(room).ToList();
        var unowned = shape > 0 ? Math.Min(MissingTail(shape, bareCount, Seed($"{name}/claims")), MaxInventedSlots - kept.Count) : 0;
        var sizes = SeasonSizes(name, kept.Count + unowned);

        var all = sizes.SelectMany((size, k) => Enumerable.Range(1, size).Select(e => (Season: k + 1, E: e))).ToList();
        var claimed = PickSlots(name, unowned > 0 ? all[..^1] : all, kept.Count).Zip(kept).ToDictionary(x => x.First, x => x.Second);

        var seasons = sizes.Select((size, k) =>
        {
            var eps = Enumerable.Range(1, size).Select(e => claimed.TryGetValue((k + 1, e), out var who)
                ? ClaimedEpisode(who, k + 1, e, start, runtime)
                : UnownedEpisode(name, k + 1, e, start, runtime)).ToArray();
            return new SeasonRecord(k + 1, eps.Count(x => x.O), eps.Length, eps);
        }).ToList();

        return (seasons, order.Skip(room).ToList());
    }

    /// <summary>Season lengths for an invented list: 6 to 24 each, a short last one merged back, at most 20 seasons.</summary>
    private static List<int> SeasonSizes(string name, int total)
    {
        var sizes = new List<int>();
        for (var left = total; left > 0;)
        {
            var size = Math.Min(left, 6 + Pick(Seed($"{name}/{sizes.Count + 1}"), SaltClaimSeasonSize, 19));
            sizes.Add(size);
            left -= size;
        }

        if (sizes.Count > 1 && sizes[^1] < 6)
        {
            sizes[^2] += sizes[^1];
            sizes.RemoveAt(sizes.Count - 1);
        }

        if (sizes.Count <= MaxInventedSeasons) return sizes;

        // Drew too many short seasons: the same episodes spread evenly over the fewest seasons of at most 24.
        var count = (total + 23) / 24;
        return [.. Enumerable.Range(0, count).Select(k => total / count + (k < total % count ? 1 : 0))];
    }

    /// <summary>
    /// The seasons of one series. The Sheet's rows are the owned episodes and keep their numbers. TMDB would also
    /// list every number the owner does not have, so a padded season is the contiguous list 1..N, N being the
    /// highest owned number plus a seeded tail: a number the owner skipped is an unowned episode among the owned
    /// ones, not a hole. A bare-named row (no season) is matched against the invented TMDB list as TvPipeline.Place
    /// matches it against the real one: if it finds an episode it CLAIMS it, so it is owned in its true season with a
    /// date, runtime and overview (see Claims for how often); a name nothing claims, and any row numbered season 0, is
    /// the residue, season 0, the "unplaced" group: ordinal name order, numbered from 1, no date, runtime or overview,
    /// never padded. The same numbered episode listed twice is one (the first name in ordinal order). A few-missing or half-missing series may mix: some of its early seasons are complete (the
    /// owner has all of them) and the latest owned season never is; a big-gap series never does. Seasons work the same way: a padded series lists every season from 1 to its last owned one,
    /// so a season the owner skipped is a wholly unowned season (Owned 0) among the owned ones, and a big-gap series
    /// may list a few more past the last. A fully owned series is left exactly as the Sheet has it.
    /// </summary>
    private static SeasonRecord[] BuildSeasons(string name, int firstYear, int runtime, IEnumerable<ParsedEpisodeTitle> rows)
    {
        var parsed = rows.ToList();
        var seed = Seed(name);
        var shape = Pick(seed, SaltSeriesShape, 10);
        var start = new DateTime(firstYear, 1, 1).AddDays(Pick(seed, SaltAirStart, 300));

        var numbered = parsed.Where(p => p.Season >= 1).GroupBy(p => p.Season!.Value).OrderBy(g => g.Key).ToList();
        var lastNumbered = numbered.Count == 0 ? 0 : numbered[^1].Key;
        var mixed = shape is >= 1 and <= 8 && Pick(seed, SaltMixedSeries, 2) == 0;
        var seasons = new List<SeasonRecord>();

        seasons.AddRange(numbered
            .Select(s =>
            {
                var owned = s.OrderBy(p => p.Name, StringComparer.Ordinal)
                             .GroupBy(p => p.Episode!.Value).Select(g => (Number: g.Key, g.First().Name)).ToList();
                var taken = owned.Select(o => o.Number).ToHashSet();
                var seasonSeed = Seed($"{name}/{s.Key}");
                var holeFree = taken.Max() <= MaxFilledEpisodeNumber && Enumerable.Range(1, taken.Max()).All(taken.Contains);
                var complete = mixed && s.Key != lastNumbered && holeFree && Pick(seasonSeed, SaltSeasonComplete, 3) != 0;

                var eps = owned.Select(o => Unlisted(name, s.Key, o.Number)
                    ? new EpisodeRecord(o.Number, o.Name, true, null, null, null, null)
                    : new EpisodeRecord(o.Number, o.Name, true, AirDate(start, s.Key, o.Number), runtime, null,
                                        Sentences[Seed(o.Name) % Sentences.Length])).ToList();

                if (shape > 0 && !complete)
                {
                    var top = Math.Min(taken.Max(), MaxFilledEpisodeNumber) + MissingTail(shape, owned.Count, seasonSeed);
                    eps.AddRange(Enumerable.Range(1, top).Where(n => !taken.Contains(n))
                                           .Select(n => UnownedEpisode(name, s.Key, n, start, runtime)));
                }

                var ordered = eps.OrderBy(e => e.E).ToArray();
                return new SeasonRecord(s.Key, owned.Count, ordered.Length, ordered);
            }));

        // Bare rows: the ones that find a TMDB episode of their name claim it; the rest are unmatched.
        var claimers = parsed.Where(p => p.Season is null && Claims(seed, p.Name)).Select(p => p.Name).ToList();
        var unmatched = parsed.Where(p => p.Season is 0 || (p.Season is null && !Claims(seed, p.Name))).ToList();
        if (claimers.Count > 0 && numbered.Count > 0)
            unmatched.AddRange(ClaimSlots(seasons, claimers, lastNumbered, name, shape > 0, start, runtime)
                .Select(n => new ParsedEpisodeTitle(null, null, n)));
        else if (claimers.Count > 0)
        {
            var (invented, leftover) = ClaimedSeasons(name, shape, parsed.Count(p => p.Season is null), claimers, start, runtime);
            seasons.AddRange(invented);
            unmatched.AddRange(leftover.Select(n => new ParsedEpisodeTitle(null, null, n)));
        }

        var unplaced = unmatched
            .OrderBy(p => p.Name, StringComparer.Ordinal).ThenBy(p => p.Episode)
            .Select((p, i) => new EpisodeRecord(i + 1, p.Name, true, null, null, null, null))
            .ToArray();
        if (unplaced.Length > 0) seasons.Add(new SeasonRecord(0, unplaced.Length, unplaced.Length, unplaced));

        if (shape == 0) return [.. seasons.OrderBy(x => x.N)];

        // A series with no season to hang on (every row unmatched) still has TMDB seasons to reveal: at least one.
        var held = seasons.Select(x => x.N).ToHashSet();
        var latest = seasons.Count == 0 ? 0 : seasons.Max(x => x.N);
        var lastSeason = Math.Max(1, Math.Min(latest, MaxFilledSeasonNumber) + TrailingSeasons(shape, seed));
        return [.. seasons
            .Concat(Enumerable.Range(1, lastSeason).Where(n => !held.Contains(n))
                              .Select(n => UnownedSeason(name, n, start, runtime)))
            .OrderBy(x => x.N)];
    }

    public static (IReadOnlyList<MovieRecord> Movies, IReadOnlyList<ShowRecord> Shows) Build(
        IReadOnlyList<SheetRow> movieRows, IReadOnlyList<SheetRow> showRows)
    {
        var movies = new List<MovieRecord>(movieRows.Count);
        var movieIds = new HashSet<int>();
        var collections = Collections(movieRows);

        for (var index = 0; index < movieRows.Count; index++)
        {
            var row = movieRows[index];
            var seed = Seed(row.Title);

            // EVERY FIELD BELOW THAT TMDB WOULD HAVE SUPPLIED IS ABSENT WHEN THE FILM IS UNMATCHED, because that
            // is the shape the pipeline publishes. Real from the Sheet -- title, runtime, Apple genre, directors,
            // bundle -- stays; year, genre ids, vote, overview, tagline, cast and collection go. A fixture that
            // kept them rendered an unmatched film as a healthy tile, so a UI branch on a null year or an empty
            // cast passed over nothing.
            var unmatched = IsUnmatched(seed);
            var tmdbId = unmatched ? (int?)null : ClaimId(movieIds, 900_000 + Pick(seed, SaltId, 90_000));
            var cert = unmatched ? (Cert: (string?)null, CertChecked: (bool?)null) : CertFor(seed, Certifications.Films);
            var minutes = RuntimeParser.FilmMinutes(row.Runtime);   // the key's cut-separator and the record's Rt: one parse

            movies.Add(new MovieRecord(
                I: tmdbId ?? 0,
                K: RecordKey.ForFilm(tmdbId, minutes, IdentityKey.ForFilm(
                       TitleNormalizer.Normalize(row.Title),
                       minutes,
                       TitleNormalizer.NormalizeDirectors(row.Directors))),
                T: row.Title,
                Y: unmatched ? null : 1970 + Pick(seed, SaltYear, 55),
                Rt: minutes,
                P: null,                       // gradient placeholder in the UI; no path, so no request
                B: null,
                G: unmatched ? [] : GenresFor(row.Genre, seed),
                Ag: row.Genre,
                Vote: unmatched ? 0d : Math.Round(4.0 + Pick(seed, SaltVote, 60) / 10.0, 1),
                Dir: row.Directors.Split('&', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries),
                Ov: unmatched ? null : Sentences[Pick(seed, SaltOverview, Sentences.Length)],
                Tag: unmatched || Pick(seed, SaltTaglineChance, 5) == 0
                         ? null
                         : Taglines[Pick(seed, SaltTaglineText, Taglines.Length)],
                Cast: unmatched ? [] : BuildCast(seed),
                Col: collections[index],       // already null for an unmatched film: Collections leaves it out
                Own: string.IsNullOrWhiteSpace(row.PurchaseInfo) ? null : row.PurchaseInfo,
                Mc: unmatched ? 0d : IsUncertain(seed) ? UncertainScore(seed) : 0.95,
                Cert: cert.Cert,
                CertChecked: cert.CertChecked));
        }

        var showIds = new HashSet<int>();
        var shows = showRows
            .Where(r => !string.IsNullOrWhiteSpace(r.Series))
            .GroupBy(r => r.Series.Trim(), StringComparer.OrdinalIgnoreCase)
            .Select(g => (Name: MostCommon(g.Select(r => r.Series.Trim()), StringComparer.Ordinal), Rows: g.ToList()))
            .OrderBy(g => g.Name, StringComparer.Ordinal)
            .Select(g =>
            {
                var showSeed = Seed(g.Name);
                var firstYear = 1990 + Pick(showSeed, SaltFirstYear, 35);
                var cert = CertFor(showSeed, Certifications.Series);
                var seasons = BuildSeasons(g.Name, firstYear, SeriesRuntime(g.Rows),
                                           g.Rows.Select(r => EpisodeTitleParser.Parse(r.Title)));

                return new ShowRecord(
                    I: ClaimId(showIds, 800_000 + Pick(showSeed, SaltId, 90_000)),
                    T: g.Name,
                    Slug: Slug.From(g.Name),
                    P: null,
                    FirstYear: firstYear,
                    Ag: MostCommon(g.Rows.Select(r => r.Genre), StringComparer.Ordinal),
                    Seasons: seasons,
                    OwnedEpisodes: seasons.Sum(s => s.Owned),
                    TotalEpisodes: seasons.Sum(s => s.Total),
                    Mc: 1.0,
                    Cert: cert.Cert,
                    CertChecked: cert.CertChecked);
            }).ToList();

        return (movies, shows);
    }
}
