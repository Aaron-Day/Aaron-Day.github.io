using System.Text.Json;
using System.Text.Json.Serialization;
using MovieLibrary.Core.Identity;
using MovieLibrary.Core.Models;
using MovieLibrary.Core.Text;
using MovieLibrary.Web.Services;

namespace MovieLibrary.Web.A11y.Harness;

/// <summary>
/// The catalog the browser gate scans: synthetic, deterministic, and written into the served site's
/// <c>data/movies.json</c> before the first page load.
/// </summary>
/// <remarks>
/// <para>
/// <b>NO POSTER PATH ON ANY RECORD, AND THAT IS A BUDGET RULE, NOT AN OVERSIGHT.</b> A Ready scan renders one
/// tile per record on the page. With a poster path on each, 60 of them point at
/// <c>https://image.tmdb.org/t/p/w342...</c>, which is 60 external requests per scanned state, from CI, on a
/// public repository. Those are CDN reads and spend none of the owner's TMDB request budget, but a slow or
/// flaky CDN would make an accessibility gate red for a reason that has nothing to do with accessibility.
/// Task 6's own browser pass made the same call. <b>Do not "improve" this fixture by adding real poster
/// paths.</b> If a future reader wants a real <c>&lt;img&gt;</c> in front of axe, see
/// <see cref="OnePosterAmong"/>, which gives it one - and <c>BrowserGate</c> answers the request from
/// inside the test process, on every context it opens, so the count stays at zero whatever catalog the
/// page finds. That belt is there because this brace is not enough on its own: on the
/// <c>A11Y_BASE_URL</c> path <see cref="WriteInto"/> never runs at all, and the catalog under test is
/// then whatever the published site is serving.
/// </para>
/// <para>
/// <b>What that costs, said plainly so a green gate does not imply it.</b> Without a poster path
/// <c>PosterTile</c> renders its placeholder branch, <c>&lt;span class="poster-placeholder"
/// aria-hidden="true"&gt;</c>, so the <c>&lt;img&gt;</c> branch is not exercised <i>in a browser</i> by any
/// scan but <see cref="OnePosterAmong"/>'s. That branch's accessibility - <c>alt=""</c> present, explicit
/// <c>width</c> and <c>height</c> - is pinned at the DOM level by
/// <c>MovieLibrary.Web.Tests.MarkupContractTests</c>, whose own subject floor
/// (<c>TheImageAndControlContractsCanSeeTheFilmsPagesOwnMarkup</c>) proves it sees two real posters. The
/// coverage exists; it is not this project's.
/// </para>
/// <para>
/// <b>1,456 records</b>, the figure this project's comments are written against across the films page, the
/// grid, the tile and the confidence band -- <c>movies.json</c> holds 1,475 today, and nothing in this
/// harness turns on the difference: at a page size of 60, 1,456 makes 25 pages with 16 on the last, so
/// "Ready, page 1",
/// "Ready, a middle page" and "Ready, the last page" are three genuinely different DOM states rather than
/// three renders of the same one.
/// </para>
/// <para>
/// <b>THE GENRES ARE A REAL SPREAD, AND <c>meta.json</c> NAMES THEM.</b> Every record used to carry <c>g: [28,
/// 18]</c> and <c>ag: "Drama"</c>, which made the genre facet unfalsifiable in a browser: ticking Drama showed
/// 1,456 of 1,456 and passed. The records now cycle through eight genre sets (see <see cref="GenreSets"/>), and
/// <see cref="WriteInto"/> publishes the matching <c>data/meta.json</c> beside <c>movies.json</c>, because
/// without it the page's meta fetch fails, the genre map is empty and the fieldset is not rendered at all.
/// <b>The number of genres is modest.</b> <c>ObscuredFocusTests</c> and <c>FocusVisibleTests</c> walk the tab order
/// in at most <see cref="TabWalk.Presses"/> presses and fail if the document is not left by then; the panel adds one
/// stop per genre and per decade (eleven, and Year unknown), so with the shell, the pager and the error bar that is
/// twenty-two stops before any genre, and a full page of tiles adds
/// <see cref="TabWalk.StopsFromAFullPageOfTiles"/> = 120
/// links on top of all of it. Nine genres is ninety-one, inside the bound with room to spare, where the real panel
/// has about forty. The bound is sized for the real library and not for this catalog (see
/// <see cref="TabWalk"/>), and <c>CatalogTests</c> pins both that and this catalog's fit.
/// </para>
/// <para>
/// <b>What is still flat, and said so.</b> The loop's records are all matched with <c>mc: 0.95</c>. The
/// confidence radios and badges are drawn in a local build only (<c>LocalOnlyFields</c>) and the gate
/// publishes Release, so no scan here sees either, whatever shape a record has.
/// </para>
/// <para>
/// Serialized through <c>MovieRecord</c> itself, so a change to the RECORD's shape - a renamed or retyped
/// member - breaks this harness too instead of leaving it scanning a document the app can no longer read.
/// </para>
/// <para>
/// <b>The serializer options are a hand copy, and that is a real gap rather than a covered one.</b>
/// camelCase with nulls omitted is what <c>MovieLibrary.Enrich.Emit.CatalogWriter</c> writes, but its own
/// <c>JsonSerializerOptions</c> is private to a project this one does not reference and should not: a
/// browser gate has no business pulling in the TMDB and Google Sheet client to borrow a naming policy. So
/// switching <c>CatalogWriter</c> to snake_case would leave this harness writing camelCase, the page
/// reading no records, and the gate noticing only through the Ready states failing to appear. The record's
/// shape is covered here; the naming policy is not.
/// </para>
/// </remarks>
internal static class Catalog
{
    /// <summary>The measured size of the live library. See the remarks.</summary>
    public const int Records = 1456;

    /// <summary>
    /// The page size a wall shows on arrival.
    /// </summary>
    /// <remarks>
    /// The reader can now CHOOSE a size, so this is the default and not the only value. Nothing in the gate
    /// changes it -- every walk and every scan here is the default's, which is the state a reader arrives in
    /// -- and every figure in this harness is derived from it: the page count, the tail page, the tab walks'
    /// bound and the tile counts.
    /// <para>
    /// It stays a <c>const</c> because two of those derivations are themselves constants (a default
    /// parameter value and <c>TabWalk.StopsFromAFullPageOfTiles</c>) and C# will not have either from a
    /// property. <c>CatalogTests.TheGatesPageSizeIsTheProductsOwnDefault</c> is what stops the copy
    /// drifting: a change to <c>Paging.DefaultSize</c> fails it rather than leaving this harness describing
    /// a wall the browser is not showing.
    /// </para>
    /// </remarks>
    public const int PageSize = 60;

    public static int Pages => (Records + PageSize - 1) / PageSize;

    public static int OnTheLastPage => Records - (Pages - 1) * PageSize;

    /// <summary>
    /// The key of the record a film page scan lands on. Read from the catalog rather than typed, so a change
    /// to the key format cannot leave <c>Site.Addresses</c> pointed at an address the page answers with "No
    /// film in the library has this address." -- a scan that would still be green, on a page showing nothing.
    /// It is record 0, which <see cref="Build"/> furnishes for exactly this purpose.
    /// </summary>
    public static string FirstKey => Build(1)[0].K;

    /// <summary>
    /// The handle of the game a game-page scan lands on.
    /// </summary>
    /// <remarks>
    /// <b>A LITERAL, which every other address in this harness is not, and the reason is a rule rather than
    /// a shortcut.</b> This harness WRITES the films and the series it scans, so their keys are derived from
    /// what it wrote; it writes no games document at all, because the games wall is scanned against the
    /// owner's own published collection. Deriving a handle would mean reading
    /// <c>wwwroot/data/games.json</c>, and <c>RepositoryFileTests.NoTestReadsTheOwnersOwnCatalog</c> forbids
    /// any test in this repository from doing that.
    /// <para>
    /// <b>A STALE VALUE FAILS LOUDLY RATHER THAN SCANNING NOTHING</b>, which is what makes the literal safe:
    /// <c>PageSession.GameAsync</c> waits for <c>.game-art</c>, which only a loaded game renders, so a
    /// renamed record times the gate out by name instead of leaving a green scan of a not-found page. The
    /// collection is a frozen 2023 snapshot, so the value changes only if the owner renames the record.
    /// </para>
    /// <para>
    /// It is this record and not the alphabetically first for a reason worth keeping: it carries three
    /// expansions, seven mechanics, a category, both complexity scores, a community rating, both outward
    /// links and a description holding the one heading shape the description transform rewrites -- so the
    /// scan lands on a page with every section of it drawn rather than on the quietest game in the library.
    /// </para>
    /// </remarks>
    public const string FirstGameHandle = "pandemic";

    private static readonly JsonSerializerOptions Published = new()
    {
        WriteIndented = false,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    };

    /// <summary>
    /// Writes <c>data/movies.json</c> and <c>data/meta.json</c> under a served site root, creating the folder.
    /// </summary>
    public static void WriteInto(string siteRoot)
    {
        var folder = Path.Combine(siteRoot, "data");
        Directory.CreateDirectory(folder);
        File.WriteAllText(Path.Combine(folder, "movies.json"), Json(Build(Records)));
        File.WriteAllText(Path.Combine(folder, "meta.json"), MetaJson());
        File.WriteAllText(Path.Combine(folder, "shows.json"), ShowsJson());

        var tv = Path.Combine(folder, "tv");
        Directory.CreateDirectory(tv);
        foreach (var n in PublishedShows)
            File.WriteAllText(Path.Combine(tv, $"series-{n + 1}.json"), ShowJson(n));
    }

    /// <summary>
    /// The series whose full records are published, by index into the series list.
    /// </summary>
    /// <remarks>
    /// <b>Not all 122, and that is deliberate.</b> A tile links to every series, but only the addresses
    /// <see cref="Site.Addresses"/> yields are navigated to, and 122 files of episodes would be several
    /// megabytes written before every browser run for three of them to be opened. These three are the
    /// three shapes the series page has to render: the furnished one the arrival scan lands on, one with
    /// no episode list at all, and one whose match is below the accept threshold -- the case where the
    /// page drops the denominators and the Missing marks entirely.
    /// <para>
    /// A series with no file behind it reaches the page's "no series in the library has this address"
    /// state, which is a real state worth scanning and is what any OTHER slug now produces.
    /// </para>
    /// </remarks>
    public static readonly int[] PublishedShows = [0, 1, 5];

    /// <summary>One series' full record, episodes and all, as <c>tv/{slug}.json</c> carries it.</summary>
    public static string ShowJson(int n) => JsonSerializer.Serialize(BuildShow(n), Published);

    /// <summary>
    /// The still path the one furnished episode carries.
    /// </summary>
    /// <remarks>
    /// <b>NOT a file on the served site and NOT a CDN read, which is why the budget rule at the top of this
    /// file does not reach it.</b> EpisodeDetail renders it as
    /// <c>https://image.tmdb.org/t/p/w300{S}</c>, and <c>BrowserGate.StubPostersAsync</c> answers
    /// <c>https://image.tmdb.org/**</c> from inside this process on EVERY context it opens, with a 1x1 PNG.
    /// The rule above is about COUNT -- 60 tiles or 122 of them, each with a path -- and one episode page
    /// renders at most one still. Named like the film fixture's three paths for the same reason.
    /// </remarks>
    private const string SyntheticStill = "/one-synthetic-still.jpg";

    /// <summary>
    /// The one furnished overview. Several sentences, for the reason the film fixture's own gives: the real
    /// ones are, and a one-word body would render the Overview heading and its section without putting a
    /// paragraph in front of anything. Nothing here is matched against.
    /// </summary>
    private const string EpisodeOverview =
        "A fixture overview for one episode. It is several sentences long because the real ones are, and "
        + "because the Overview section on this page is a plain div, an h2 and one paragraph -- so a "
        + "one-word body would put the heading in front of axe without putting a paragraph there. Nothing "
        + "here is matched against.";

    /// <summary>
    /// The owner's own fields the one furnished episode carries, so the EPISODE page's "Additional
    /// information" list is rendered and scanned.
    /// </summary>
    /// <remarks>
    /// <b>ON THE FURNISHED EPISODE AND NOT ON s1e1, BECAUSE s1e1'S JOB IS TO BE BARE.</b> That address is
    /// the arrival scan's and the only scan of the placeholder branch -- an aria-hidden span sharing a frame
    /// with a focusable heart, which <c>EpisodeDetail.razor</c>'s "aria-hidden GOES ON THE SPAN" paragraph
    /// and <see cref="Furnished"/>'s own remark both turn on -- so the fixture keeps everything optional off
    /// it. This episode is the one address where every optional member of <c>EpisodeRecord</c> renders
    /// together, which is what the rest of <see cref="Furnished"/> is for.
    /// <para>
    /// <b>REFLOW IS NOT WHAT DECIDES IT, whatever a reading of ReflowTests' list may suggest.</b> That
    /// list -- <c>ReflowTests.EpisodeAddresses</c> -- holds BOTH <c>Site.EpisodeUrl</c>, which is
    /// <c>Catalog.FirstCode</c> and so s1e1, and <c>Site.FurnishedEpisodeUrl</c>. Either placement would
    /// have been measured at the normative viewport, and the bare-episode invariant would have been
    /// untouched either way: its <c>Assert.Single</c> counts STILLS, which this adds none of.
    /// </para>
    /// <para>
    /// ONE VALUE IS A LONG UNBROKEN STRING, and the reflow scan this address does get is where that is
    /// measured: <c>.facts dt</c> and <c>.facts dd</c> carry <c>overflow-wrap: anywhere</c> in app.css
    /// PRECISELY because the owner's own values can hold a string with nowhere to break (SC 1.4.10), and a
    /// fixture of ordinary words would leave that rule asserted by nothing. The other two are ordinary. The
    /// keys are out of Ordinal order here as the series' own are, so a page that sorted nothing renders
    /// them in the order this literal spells. Nothing here is matched against.
    /// </para>
    /// <para>
    /// <b>UNBROKEN MEANS NO HYPHEN EITHER, AND THAT IS WHY THIS VALUE READS AS ONE WORD.</b> UAX #14 gives
    /// a break opportunity AFTER a hyphen and after a slash, exactly as a space does, so a hyphenated value
    /// -- which this was -- wraps at 320px whether or not <c>overflow-wrap: anywhere</c> is there, and the
    /// rule it exists to make failable stays asserted by nothing. Its longest unbreakable run was ten
    /// characters. <c>CatalogTests</c> guards the shape against all three characters for that reason; do
    /// not make this readable by hyphenating it.
    /// </para>
    /// </remarks>
    public static Dictionary<string, string> EpisodeExtras => new()
    {
        ["Shelf"] = "Blu-ray, box 3",
        ["Source"] = "fixtureepisodecapturewithnobreakanywhereinitatallwhatsoever",
        ["Note"] = "Ripped 2019",
    };

    /// <summary>
    /// The title of the SECOND of two unplaced rows that share one address, and the first is the bucket's
    /// own second row, "A Fixture Episode 2".
    /// </summary>
    /// <remarks>
    /// <b>It differs from that title by one colon and nothing else</b>, which is the shape
    /// <c>EpisodeDetail.SharedNameSentence</c> exists for: <c>EpisodeCode.RowSlug</c> folds punctuation, so
    /// the two rows are different names at one address and the page says so. Every bucket row used to slug
    /// distinctly, so that sentence -- the longest run of prose on the page -- was rendered by no scan.
    /// <para>
    /// <b>It is the FIFTH row, and which rows collide is the whole design.</b> Rows sort by number first
    /// (<c>EpisodeOrder.Sorted</c>), so the first row is "Episode 1" whatever the others are called, and
    /// <see cref="FirstRow"/> -- which feeds <c>Site.Addresses</c>, and so the arrival scan -- does not move.
    /// A colliding pair that sorted first would have made the arrival scan itself render the sentence.
    /// <c>CatalogTests</c> pins that the pair collides and that it is not the first row.
    /// </para>
    /// </remarks>
    private const string SharedAddressTitle = "A Fixture: Episode 2";

    private static ShowRecord BuildShow(int n)
    {
        var summary = BuildShows(n + 1)[n];
        var (seasons, total, owned, unplaced) = ShapeOf(n);

        return new ShowRecord(
            I: summary.I,
            T: summary.T,
            Slug: summary.Slug,
            P: null,                     // no path, so the page cannot request an image
            FirstYear: summary.FirstYear,
            Ag: summary.Ag,
            Seasons: n == 0
                ? Furnished(BuildSeasons(seasons, total, owned, unplaced))
                : BuildSeasons(seasons, total, owned, unplaced),
            OwnedEpisodes: owned,
            TotalEpisodes: total,
            Mc: summary.Mc,
            Srt: null,
            Cert: summary.Cert,
            CertChecked: summary.CertChecked,

            // The owner's own columns, so the "Additional information" list is rendered and scanned. Only
            // on the furnished one: the other two exist to be thin. The EPISODE's own are a different
            // member on a different record and ride the furnished episode; see EpisodeExtras.
            Ex: n == 0
                ? new Dictionary<string, string> { ["Shelf"] = "Blu-ray, box 3", ["Note"] = "Ripped 2019" }
                : null);
    }

    /// <summary>
    /// Splits a series' episodes evenly across its seasons, and its owned ones from the front.
    /// </summary>
    /// <remarks>
    /// From the FRONT, because that is what a part-owned series looks like: the owner has the early
    /// seasons and is missing the late ones. Spreading the gaps evenly would hide the case where a whole
    /// season is absent, which is the one a reader is looking for.
    /// </remarks>
    private static SeasonRecord[] BuildSeasons(int seasons, int total, int owned, int unplaced)
    {
        if (seasons == 0) return [];

        // Season 0 FIRST, because that is the order the build writes it in and the page's job is to move
        // it to the end. A fixture that handed the page the order it wanted would never test that.
        var result = new SeasonRecord[seasons + (unplaced > 0 ? 1 : 0)];
        var offset = 0;

        if (unplaced > 0)
        {
            var bucket = new EpisodeRecord[unplaced];
            for (var e = 0; e < unplaced; e++)
                // NUMBERED FROM 1, as TvPipeline numbers them: it orders the unplaced rows by name and
                // gives them i + 1. All-zero numbers would be a fixture that disagreed with the shipped
                // data about the one thing the row's @key depends on.
                bucket[e] = new EpisodeRecord(
                    e + 1, e == 4 ? SharedAddressTitle : EpisodeTitleFor(9, e), true, null, 22 + e, null, null);

            // Every episode in it is OWNED: it exists because the owner has them, so there is nothing in
            // it to mark Missing and owned equals total by construction.
            result[0] = new SeasonRecord(0, unplaced, unplaced, bucket);
            offset = 1;
        }

        total -= unplaced;
        owned -= unplaced;

        var each = total / seasons;
        var left = owned;

        for (var s = 0; s < seasons; s++)
        {
            var inSeason = s == seasons - 1 ? total - each * (seasons - 1) : each;
            var ownedHere = Math.Clamp(left, 0, inSeason);
            left -= ownedHere;

            var episodes = new EpisodeRecord[inSeason];
            for (var e = 0; e < inSeason; e++)
                episodes[e] = new EpisodeRecord(
                    E: e + 1,
                    T: EpisodeTitleFor(s, e),
                    O: e < ownedHere,
                    Air: $"{1998 + s:0000}-0{1 + e % 9}-1{e % 10}",
                    Rt: 22 + e % 20,
                    S: null,
                    Ov: null);

            result[s + offset] = new SeasonRecord(s + 1, ownedHere, inSeason, episodes);
        }

        return result;
    }

    /// <summary>
    /// Gives ONE episode of the furnished series a still, an overview and fields of the owner's own: the
    /// first UNOWNED episode of its last numbered season.
    /// </summary>
    /// <remarks>
    /// <b>NOT s1e1, AND THAT IS THE WHOLE DESIGN.</b> Site.Addresses lands on <see cref="FirstCode"/>,
    /// which is s1e1, and furnishing THAT would have bought the still and the overview by deleting the only
    /// scan of the shape EpisodeDetail.razor's "aria-hidden GOES ON THE SPAN" paragraph says needs one: an
    /// aria-hidden span sitting in the same frame as a focusable heart, which is an SC 4.1.2 failure the
    /// moment the attribute moves up to the frame, and which axe's aria-hidden-focus can only catch on a
    /// record with NO artwork. The unplaced route cannot stand in for it -- MarkKey is null there, so that
    /// frame holds no focusable control at all. So s1e1 stays bare and this is a second address.
    /// <para>
    /// UNOWNED, because that is a third subject for one fixture change: the byline renders "In your library"
    /// and "Not in your library" as visible text in both polarities -- the page's own paragraph beginning
    /// "In your library" IS PRESENT IN BOTH POLARITIES says why, and is cited by those words rather than by
    /// line, which is the lesson that very paragraph states and this citation did not apply to itself -- owned
    /// comes from the FRONT here, and s1e1 is therefore owned -- so the negative polarity is rendered by no
    /// scan in this project. The last numbered season is where the gap is, by construction.
    /// </para>
    /// <para>
    /// IT MUTATES <c>season.Eps[at]</c> IN PLACE and returns the array it was given, so it reads as a pure
    /// transformer and is not one. That is harmless today for two reasons that must both stay true:
    /// <c>BuildSeasons</c> returns a fresh array on every call, and nothing caches the result of
    /// <c>BuildShow</c>. Cache either and the write would outlive the call that made it.
    /// </para>
    /// </remarks>
    private static SeasonRecord[] Furnished(SeasonRecord[] seasons)
    {
        var season = seasons.Where(s => s.N > 0).MaxBy(s => s.N)
            ?? throw new InvalidOperationException(
                "Show 0 has no numbered season to furnish an episode in. CatalogTests pins the shape this "
                + "reads; fix the fixture, not this method.");

        var at = Array.FindIndex(season.Eps, e => !e.O);

        if (at < 0)
            throw new InvalidOperationException(
                "Show 0's last numbered season is complete, so there is no unowned episode to furnish and "
                + "the byline's \"Not in your library\" polarity would be rendered by no scan. ShapeOf(0) "
                + "owns that gap; fix it there.");

        season.Eps[at] = season.Eps[at] with
        {
            S = SyntheticStill, Ov = EpisodeOverview, Ex = EpisodeExtras,
        };

        return seasons;
    }

    /// <summary>
    /// The code of the one episode carrying a still and an overview, for the scan that wants THAT state.
    /// </summary>
    /// <remarks>
    /// Derived and never typed, for <see cref="FirstCode"/>'s reason: a typed "s4e7" would silently become
    /// the NOT-FOUND state the day <see cref="ShapeOf"/> changed show 0's shape, and the scan would read as
    /// covering a still and an overview over a page holding one heading and one sentence. It reads the STILL
    /// rather than re-deriving Furnished's selection rule, so the two cannot drift.
    /// </remarks>
    public static string FurnishedCode
    {
        get
        {
            var show = BuildShow(0);

            var season = show.Seasons.FirstOrDefault(s => s.N > 0 && s.Eps.Any(e => e.S is { Length: > 0 }))
                ?? throw new InvalidOperationException(
                    "No numbered season of show 0 carries an episode with a still, so the episode page's "
                    + "still and overview branches have no address to be scanned at. CatalogTests pins the "
                    + "shape this reads; fix the fixture, not this property.");

            return EpisodeCode.Format(season.N, season.Eps.First(e => e.S is { Length: > 0 }).E);
        }
    }

    /// <summary>
    /// The row slug two unplaced rows share: the address whose page renders
    /// <c>EpisodeDetail.SharedNameSentence</c>.
    /// </summary>
    /// <remarks>
    /// Derived for <see cref="FirstCode"/>'s reason, from the slugs themselves and not from
    /// <see cref="SharedAddressTitle"/>, so it cannot drift from what the page counts. Through
    /// <c>EpisodeOrder.Sorted</c> because the page resolves the address to the first row in that order.
    /// </remarks>
    public static string SharedRow
    {
        get
        {
            var bucket = BuildShow(0).Seasons.FirstOrDefault(x => x.N == 0)
                ?? throw new InvalidOperationException(
                    "Show 0 has no unplaced bucket, so no two rows in it can share an address. CatalogTests "
                    + "pins the shape this reads; fix the fixture, not this property.");

            return EpisodeOrder.Sorted(bucket.Eps)
                       .Select(e => EpisodeCode.RowSlug(e.T))
                       .GroupBy(slug => slug, StringComparer.Ordinal)
                       .FirstOrDefault(g => g.Count() > 1)?.Key
                   ?? throw new InvalidOperationException(
                       "No two unplaced rows of show 0 share an address, so EpisodeDetail's shared-address "
                       + "sentence is rendered by no scan. See SharedAddressTitle.");
        }
    }

    /// <summary>An episode title, varied in length so a row has something to wrap, and never a real one.</summary>
    private static string EpisodeTitleFor(int season, int episode) => ((season + episode) % 4) switch
    {
        0 => $"The Episode With A Deliberately Long Name, Part {episode + 1}",
        1 => $"Episode {episode + 1}",
        2 => $"A Fixture Episode {episode + 1}",
        _ => $"Fixture {season + 1}.{episode + 1}",
    };

    /// <summary>The measured number of series in the live library, so the series list pages as it really does.</summary>
    public const int Series = 122;

    /// <summary>
    /// The series index the <c>/tv</c> scan reads.
    /// </summary>
    /// <remarks>
    /// <para>
    /// <b>WITHOUT THIS FILE THE SCAN WOULD HAVE BEEN GREEN AND MEANINGLESS.</b> An unstubbed
    /// <c>shows.json</c> gets the host's 404 body, which is HTML, so the page renders its FAILED state: a
    /// heading, one sentence and a Try again button. axe would have found nothing wrong with it, the gate
    /// would have gone green, and no tile, no badge and no pager on that route would ever have been
    /// scanned. The same hole <c>meta.json</c> was added to close, one page over.
    /// </para>
    /// <para>
    /// <see cref="Series"/> of them, because 122 is what the library holds and three pages is what the
    /// pager has to cope with. The shapes are spread deliberately, and the spread is what stops a facet of
    /// the tile from being scanned over records that cannot tell each other apart:
    /// </para>
    /// <list type="bullet">
    /// <item>every confidence band, so a series page is scanned both with TMDB's totals and without them.
    /// The badges themselves are drawn in a local build only (<c>LocalOnlyFields</c>), so the gate, which
    /// publishes Release, renders neither variant;</item>
    /// <item>one series with NO episode list at all -- <c>SeasonCount</c> and <c>TotalEpisodes</c> both 0
    /// -- so the tile that shows a title, a year and nothing else is in the scan. No series in the owner's
    /// library is in that state today, and the branch exists for the one that arrives in it;</item>
    /// <item>a complete series, where owned equals total, and partial ones either side of it;</item>
    /// <item>a series with no first year, so the absent-year branch is rendered.</item>
    /// </list>
    /// <para>
    /// NO POSTER PATHS, for the reason the films fixture gives: a path makes the tile request an image.
    /// The <c>&lt;img&gt;</c> branch is scanned on <c>/movies</c>, which has a furnished record for it;
    /// here every tile takes the placeholder branch, which is the one the films scan barely sees.
    /// </para>
    /// </remarks>
    public static string ShowsJson() => JsonSerializer.Serialize(BuildShows(Series), Published);

    /// <summary>The slug the series page's scan lands on. Index 0, which is the furnished one.</summary>
    /// <remarks>
    /// <b>The subject floor for every series page scan in this project</b>, and the reason index 0 is a
    /// special case below rather than whatever the loop would have produced. Left to the formula it was
    /// both UNMATCHED and empty of episodes -- <c>n % 11 == 0</c> and the no-episode-list case at once --
    /// so the arrival scan would have landed on a heading, a byline and one sentence, and would have read
    /// as covering a page it never rendered. Rule T1: the thing that quietly empties is what has to be
    /// asserted, and <c>CatalogTests</c> asserts it.
    /// </remarks>
    public static string FirstSlug => BuildShows(1)[0].Slug;

    /// <summary>
    /// The code the episode page's scan lands on: the first episode of the first NUMBERED season of the
    /// series <see cref="FirstSlug"/> names.
    /// </summary>
    /// <remarks>
    /// <b>Derived from the record and never typed.</b> "s1e1" happens to be the answer today, and a typed
    /// "s1e1" would silently become the NOT-FOUND state the day <see cref="ShapeOf"/> changed index 0's
    /// season numbering -- a scan of a page holding one heading and one sentence, reading as a scan of a
    /// page with an episode on it. <c>PageSession.SettledAsync</c> waits for the Ready byline, so a code
    /// that stopped resolving fails the gate on a timeout instead, which is the loud failure.
    /// <para>
    /// Owned from the front, so the first episode of the first season is one the owner has: the page
    /// renders it whether or not the match is trusted.
    /// </para>
    /// </remarks>
    public static string FirstCode
    {
        get
        {
            var season = BuildShow(0).NumberedSeasons() is > 0
                ? BuildShow(0).Seasons.Where(x => x.N > 0).OrderBy(x => x.N).First()
                : throw new InvalidOperationException(
                    "Show 0 has no numbered season, so the episode page's scan has no code to land on. "
                    + "CatalogTests pins the shape this reads; fix the fixture, not this property.");

            return EpisodeCode.Format(season.N, season.Eps.Min(e => e.E));
        }
    }

    /// <summary>
    /// The row slug the unplaced-episode route's scan lands on: the first row of show 0's unplaced bucket,
    /// in the order the series page lists it.
    /// </summary>
    /// <remarks>
    /// Derived for <see cref="FirstCode"/>'s reason, and through <c>EpisodeOrder.Sorted</c> because that is
    /// the order the PAGE resolves the bucket in -- a slug taken from the file's own order would address a
    /// different row the day the fixture writes the bucket shuffled, which is a thing it does on purpose
    /// elsewhere.
    /// </remarks>
    public static string FirstRow
    {
        get
        {
            var bucket = BuildShow(0).Seasons.FirstOrDefault(x => x.N == 0)
                ?? throw new InvalidOperationException(
                    "Show 0 has no unplaced bucket, so the episode page's unplaced route has no row to land "
                    + "on. CatalogTests pins the shape this reads; fix the fixture, not this property.");

            return EpisodeCode.RowSlug(EpisodeOrder.Sorted(bucket.Eps).First().T);
        }
    }

    /// <summary>
    /// A series' certification, by the same four states as <see cref="CertificationOf"/>. Index 0 is the
    /// furnished series the arrival scan lands on and carries a token; 1 (matched, no episode list) was
    /// never looked up; 5 (below the accept threshold) was checked and TMDB carries nothing; an unmatched
    /// series (id 0) is (null, null) as the pipeline writes it.
    /// </summary>
    public static (string? Cert, bool? Checked) SeriesCertificationOf(int n) => n switch
    {
        0 => ("TV-MA", true),
        1 => (null, null),
        5 => (null, true),
        _ when n % 11 == 0 => (null, null),
        _ when n % 9 == 4 => (null, true),
        _ when n % 8 == 3 => (null, null),
        _ => (Certifications.Series[n % Certifications.Series.Count], true),
    };

    private static ShowSummary[] BuildShows(int count)
    {
        var shows = new ShowSummary[count];

        for (var n = 0; n < count; n++)
        {
            var (seasons, total, owned, _) = ShapeOf(n);
            var cert = SeriesCertificationOf(n);

            shows[n] = new ShowSummary(
                I: n == 0 ? 1 : n % 11 == 0 ? 0 : n + 1,   // unmatched where the id is 0, which the band reads
                T: SeriesTitleFor(n),
                Slug: $"series-{n + 1}",
                P: null,                          // see the remarks: no path, so the tile cannot request an image
                FirstYear: n == 0 ? 1998 : n % 19 == 0 ? null : 1951 + n % 73,
                Ag: GenreSets[n % GenreSets.Length].Apple,
                SeasonCount: seasons,
                OwnedEpisodes: owned,
                TotalEpisodes: total,
                Mc: n == 0 ? 0.95 : n % 5 == 0 ? 0.55 : 0.95,   // 0.55 is below the threshold: Uncertain
                Cert: cert.Cert,
                CertChecked: cert.Checked);
        }

        return shows;
    }

    /// <summary>
    /// How many seasons and episodes a series has, and how many of them the owner holds.
    /// </summary>
    /// <remarks>
    /// Index 0 is the furnished series the scan lands on, so it is confident, has several seasons and is
    /// PART-OWNED -- a complete one would render no "Missing" row at all and the mark would go unscanned.
    /// Index 1 is the matched series with no episode list, which is 7 of the real 122. Index 2 is complete.
    /// Everything after that is spread by the formula.
    /// </remarks>
    private static (int Seasons, int Total, int Owned, int Unplaced) ShapeOf(int n)
    {
        // The furnished one carries an UNPLACED bucket as well -- season 0, which is not a season but the
        // build's home for owned episodes it could not place, and which the page labels "Season unknown".
        // The owner's copy of 24 has 29 of them. Without one here the label would ship unscanned, and
        // SeasonCount excluding the bucket while the episode counts include it would have no subject at
        // all: every assertion about the difference would be comparing 4 with 4.
        if (n == 0) return (4, 48, 41, 5);
        if (n == 1) return (0, 0, 0, 0);   // nothing at all: the page's fourth state
        if (n == 2) return (1, 12, 12, 0);   // complete, so no Missing row anywhere in it

        var seasons = 1 + n % 9;
        var total = seasons * (6 + n % 18);

        return (seasons, total, n % 7 == 0 ? total : Math.Max(0, total - 1 - n % 5), 0);
    }

    /// <summary>
    /// A series title, long enough and varied enough to be worth laying out, and never a real one.
    /// </summary>
    private static string SeriesTitleFor(int n) => (n % 6) switch
    {
        0 => $"A Series With A Deliberately Long Name, Part {n + 1}",
        1 => $"Fixture {n + 1}",
        2 => $"The Fixture Chronicles {n + 1}",
        3 => $"Fixture: The Next Fixture {n + 1}",
        4 => $"Fixture {n + 1}: Return Of The Fixture",
        _ => $"Series {n + 1}",
    };

    /// <summary>
    /// The meta document that names the genres the records carry. Without one the page's meta fetch gets the host's
    /// 404 body, which is HTML, so <c>CatalogService.GetMetaAsync</c> returns <c>CatalogMeta.Empty</c> and the
    /// genre facet renders NOTHING: the gate would be scanning a panel with one of its four fieldsets missing and
    /// reading as though it had scanned them all.
    /// </summary>
    public static string MetaJson() => JsonSerializer.Serialize(
        new CatalogMeta(
            BuiltUtc: "2026-01-01T00:00:00Z", MovieCount: Records, ShowCount: Series,
            TotalEpisodeCount: BuildShows(Series).Sum(s => s.TotalEpisodes),
            Genres: GenreNames.ToDictionary(g => g.Key.ToString(System.Globalization.CultureInfo.InvariantCulture), g => g.Value),
            Attribution: CatalogMeta.TmdbAttribution, ReviewQueue: []),
        Published);

    /// <summary>
    /// A body for one scan in which exactly ONE record carries a poster path, so axe has a real
    /// <c>&lt;img&gt;</c> element to evaluate. The request it makes is fulfilled from inside the test
    /// process by the route <c>BrowserGate</c> registers on every context, so this still reaches no CDN and
    /// makes no external request at all.
    /// </summary>
    public static string OnePosterAmong(int count)
    {
        var records = Build(count);
        records[0] = records[0] with { P = "/one-synthetic-poster.jpg" };
        return Json(records);
    }

    public static string Json(IReadOnlyList<MovieRecord> records) => JsonSerializer.Serialize(records, Published);

    /// <summary>The score <see cref="RatedPreferences"/> gives, chosen so "Your 8/10" is the caption's words.</summary>
    public const int OwnScore = 8;

    /// <summary>
    /// A saved-state document that gives the owner a score on EVERY THIRD FILM, so that a scanned WALL really
    /// renders <c>.tile-own-rating</c> and the browser gate has that element in front of it.
    /// </summary>
    /// <remarks>
    /// <b>THE SAME STRIDE AND THE SAME OFFSET AS THE FRANCHISE SEEDING IN <see cref="Build"/>, deliberately,
    /// and for the same reason</b> -- a pass over a page with none of these elements on it says nothing about
    /// them. His score is NOT in the catalog, though: <c>movies.json</c> publishes no rating of his because it
    /// is a browser-local preference, so this is seeded into <c>localStorage</c> instead of written into the
    /// served site, and that is the whole difference between the two subjects.
    /// <para>
    /// <b>Every third record and not just the first, because WHICH records land on wall page 1 is the movies
    /// wall's decision and not this harness's.</b> The wall's default order is the franchise order; a seeding
    /// that named page 1's records would be a second copy of that ordering, and it would go quietly wrong the
    /// day the order changed. Any 60 consecutive records contain twenty of these whatever the order, so the
    /// subject is on page 1 of either wall without this file knowing how either wall sorts.
    /// </para>
    /// <para>
    /// <b>Not seeded on every context.</b> The gate's other scans and walks are written against EMPTY saved
    /// state -- <c>ListsPageTests</c> says so in those words, and <c>ListChoicesFocusTests</c> seeds its own
    /// document with a <c>getItem</c> guard that a pre-seeded one would defeat -- so a test asks for this by
    /// calling <see cref="PageSession.SeedSavedStateAsync"/> and nothing else changes underneath them.
    /// </para>
    /// <para>
    /// Serialized through the product's own <c>PreferenceDocument</c> rather than hand-written JSON: the
    /// member names are that type's attributes, so a document built here cannot spell them differently from
    /// the one the app reads back.
    /// </para>
    /// </remarks>
    public static string RatedPreferences(int score = OwnScore)
    {
        var records = Build(Records);
        var document = new MovieLibrary.Web.Models.PreferenceDocument();

        for (var n = 1; n < Records; n += 3)
            document.Films[records[n].K] =
                new MovieLibrary.Web.Models.TitlePreference(TmdbId: records[n].I, Rating: score);

        return JsonSerializer.Serialize(document);
    }

    /// <summary>
    /// Deterministic, and varied where variety is what a browser can see: title length drives the tile's
    /// unclamped wrap, a missing year drives the tile's second branch, and a long title at 320px is what the
    /// two-column grid rule has to survive.
    /// </summary>
    private static MovieRecord[] Build(int count)
    {
        var records = new MovieRecord[count];

        for (var n = 0; n < count; n++)
        {
            var cert = CertificationOf(n);
            records[n] = new MovieRecord(
                I: n + 1,
                K: $"{n + 1}-{90 + n % 70}",
                T: TitleFor(n),
                Y: n % 23 == 0 ? null : 1928 + n % 97,
                Rt: 90 + n % 70,
                P: null,                      // see the remarks: no path, so the tile cannot request an image
                B: null,
                G: GenreSets[n % GenreSets.Length].Ids,
                Ag: GenreSets[n % GenreSets.Length].Apple,
                Vote: 5.0 + n % 50 / 10.0,
                Dir: ["A Director"],
                Ov: null,
                Tag: null,
                Cast: [],
                Col: null,
                Own: null,
                Mc: 0.95,
                Cert: cert.Cert,
                CertChecked: cert.Checked);
        }

        // A FRANCHISE ON EVERY THIRD RECORD, so that the tile's franchise line is on screen for the gate to
        // measure. ReflowTests fails if the page it reads has none. The name is the title with a word after
        // it, which is deliberate: the movies wall files a film under its franchise where it has one, and a
        // name that begins with the title leaves every film where its title would have put it. On the long
        // title shapes the name is long enough to wrap in a narrow column.
        for (var n = 1; n < count; n += 3) records[n] = records[n] with { Fr = records[n].T + " Saga" };

        // THE UNMATCHED FILM, last in RECORD order. The wall's default is the franchise order now, but every
        // franchise above begins with its own film's title, so the wall still shows these fixtures in title
        // order -- which puts this one on page 5, where no standing scan visits; see UnmatchedIndex.
        if (count == Records) records[UnmatchedIndex] = UnmatchedFilm();

        // ONE RECORD IS FURNISHED, AND IT IS THE ONE THE FILM PAGE'S SCAN LANDS ON (see FirstKey). Left as
        // the loop builds them, every record omits every optional part of the film page: no backdrop, no
        // tagline, no overview, no cast, no collection, no purchase line and no extra fields. A scan of
        // /movies/<key> would then see a heading, a byline and one definition list, and would read as
        // covering a page most of which it never rendered -- the applicability hole rule T1 is about.
        // These are the members NO TILE READS, so furnishing them changes nothing in any other scan: a tile
        // shows the title, the year, the runtime, the rating and, in a local build only, the badge. P stays null here, because a
        // poster path on a record on page 1 WOULD change every Ready scan, and that is OnePosterAmong's job
        // and the budget rule in the remarks above. The backdrop and the portrait are requests this
        // process answers itself -- BrowserGate routes image.tmdb.org on every context it opens.
        records[0] = records[0] with
        {
            // THE YEAR IS SET HERE AND THE RELEASE DATE WITH IT, FROM ONE DECADE. The loop gives every 23rd
            // record no year, which catches n == 0, and a film page with no year has no Released row either:
            // Rel is null wherever Y is, because the pipeline derives Y from the first four characters of
            // release_date. So the subject of every film page scan would have carried no Released row at
            // all -- the applicability hole rule T1 is about. The two agree character for character, as
            // MovieRecord.Rel requires; a fixture where they disagreed would be a shape no build produces.
            // Records that keep a year and no date stay faithful too: that is the 11 films in the live
            // catalogue whose details were never cached.
            Y = 1972,
            Rel = "1972-03-14",
            B = "/one-synthetic-backdrop.jpg",
            Tag = "A fixture tagline, which is the one line of prose above the overview.",
            Ov = "A fixture overview. It is several sentences long because the real ones are, and because a "
                 + "paragraph that wraps over four or five lines at 320 pixels is what the reflow and the "
                 + "text-override scans need to see on this page. Nothing here is matched against.",
            Cast =
            [
                // Three members, which is three branches: a portrait, the placeholder that stands in for a
                // missing one, and a billed name with no character to put after it.
                new CastMember("First Billed", "The Detective", "/one-synthetic-portrait.jpg"),
                new CastMember("Second Billed", "The Rookie", null),
                new CastMember("Third Billed", "", null),
            ],
            Col = "The Fixture Collection",
            Own = "The Fixture 3-Film Collection",
            Ex = new Dictionary<string, string> { ["Shelf"] = "B3", ["Case"] = "keep case" },
        };

        return records;
    }

    /// <summary>
    /// The genres the records carry, by TMDB id, with the names <see cref="MetaJson"/> publishes for them. Only ids a
    /// record actually uses are named, as the real pipeline does.
    /// </summary>
    private static readonly SortedDictionary<int, string> GenreNames = new()
    {
        [18] = "Drama", [35] = "Comedy", [28] = "Action", [12] = "Adventure", [53] = "Thriller",
        [10749] = "Romance", [99] = "Documentary", [878] = "Science Fiction", [27] = "Horror",
    };

    /// <summary>
    /// Eight genre sets cycled over the records: single and double, common and rare, so that ticking any one genre
    /// shows a different, non-empty, proper subset of the page. A catalog where every record is <c>[28, 18]</c>
    /// filters 1,456 films down to 1,456, and a facet test written against it passes over a filter that never
    /// filtered. The first id agrees with the Apple text, as the fixture generator's does.
    /// </summary>
    private static readonly (int[] Ids, string Apple)[] GenreSets =
    [
        ([18], "Drama"),
        ([35], "Comedy"),
        ([28, 12], "Action & Adventure"),
        ([18, 53], "Drama"),
        ([35, 10749], "Comedy"),
        ([99], "Documentary"),
        ([878, 28], "Sci-Fi"),
        ([27, 53], "Horror"),
    ];

    private static readonly string[] Shapes =
    [
        "Fixture {0}",
        "A Rather Longer Fixture Title Number {0} That Has To Wrap",
        "Fixture {0}: The Subtitle",
        "Fixture {0} — Part Two",
        "The Very Long Synthetic Fixture Title {0} Which Exists To Make A Tile Three Lines Tall At 320 Pixels",
    ];

    /// <summary>
    /// THE FOUR CERTIFICATION STATES, each at a fixed index so a page can be addressed by state and the
    /// fixture can be proven to hold all four (<c>CatalogTests</c>). Without one of them every assertion
    /// about it is made over nothing: a tile caption "with no rating fact" is vacuously true of a catalog in
    /// which no tile has one.
    /// </summary>
    /// <remarks>
    /// <list type="bullet">
    /// <item>0 - a fetched token, "R". It is also the furnished film the arrival scan lands on.</item>
    /// <item>1 - checked, and TMDB carries nothing: no token, <c>CertChecked</c> true.</item>
    /// <item>2 - matched and never looked up: no token, <c>CertChecked</c> null, so the detail page's
    /// "Not checked yet" row.</item>
    /// <item>3 - a long off-scale token, because the design stores and shows whatever TMDB sends.</item>
    /// <item><see cref="UnmatchedIndex"/> - no TMDB id at all, so (null, null) and no row.</item>
    /// </list>
    /// Everything else cycles the five MPAA tokens with a checked-nothing and a never-checked film in each
    /// cycle, so the first page of tiles carries every caption shape.
    /// </remarks>
    public static (string? Cert, bool? Checked) CertificationOf(int n) => n switch
    {
        0 => ("R", true),
        1 => (null, true),
        2 => (null, null),
        3 => (LongToken, true),
        _ => Cycled(n / 5),
    };

    /// <summary>
    /// The cycle for every record past the four named ones, drawn over <c>n / 5</c> and NOT over <c>n</c>.
    /// The wall shows these fixtures in title order -- its default is the franchise order, but every franchise
    /// here begins with its own film's title -- and the shape cycles with <c>n % 5</c> (<c>Shapes</c>), so the first page
    /// of tiles is whichever shape sorts first -- "A Rather Longer Fixture Title..." -- and is ALL of one
    /// residue class. A cycle over <c>n</c> itself would give that whole class one token and the first page a
    /// wall of identical captions: it did, the first time this was written, and "PG" was the only token any
    /// first-page scan saw.
    /// </summary>
    private static (string? Cert, bool? Checked) Cycled(int m) => m switch
    {
        _ when m % 9 == 5 => (null, true),
        _ when m % 8 == 6 => (null, null),
        _ => (Certifications.Films[m % Certifications.Films.Count], true),
    };

    /// <summary>
    /// A token the vocabulary does not list and that has spaces in it, at a length no scale token comes
    /// near. Spaces rather than one unbroken run, because a real off-scale token is words; the case that
    /// makes a <c>nowrap</c> caption fact unbounded is a long run that CAN wrap and is forbidden to.
    /// </summary>
    /// <remarks>
    /// <para>
    /// <b>A STRESS CASE, AND ITS WALL OVERFLOW IS NOT A LIVE DEFECT ON THE EVIDENCE WE HAVE.</b> At 35
    /// characters it makes a tile's caption wider than a narrow column (<c>.tile-meta &gt; span</c> is
    /// <c>white-space: nowrap</c>), and a wall carrying it scrolls horizontally at 320px. Measured on the movies
    /// wall with prefixes of this very token, the first length that scrolls is 17 characters at 320px wide and 24
    /// characters at 375px wide (<c>CertificationGateTests.ReportWhereTheCaptionStartsToWidenTheWall</c>).
    /// </para>
    /// <para>
    /// Whether a real token can reach those lengths is an ASSUMPTION and not a finding: the measurement takes
    /// roughly 9 characters ("Not Rated") as the ceiling of what TMDB sends for a US certification, and that
    /// ceiling was recalled, never checked against TMDB's data. Prefixes of this token up to 16 characters
    /// do not scroll the wall at 320px, so a real token found later at 17 or more is what would make this a live
    /// defect.
    /// </para>
    /// <para>
    /// <b>IT IS ON ONE FILM, AND THAT FILM IS NOT ON ANY SCANNED WALL PAGE</b> (index 3 is outside the
    /// "A Rather Longer" family that fills the first page, and the scans reach only pages 1, 2 and the last of the movies wall, and page 1 of the series wall),
    /// so no standing wall scan carries it. <see cref="LongTokenCatalogJson"/> and
    /// <see cref="LongTokenShowsJson"/> serve a token to the report-only tests, and this film exercises the DETAIL
    /// page, which does reflow.
    /// </para>
    /// </remarks>
    public const string LongToken = "Not Rated For Theatrical Exhibition";

    /// <summary>Where the unmatched film sits in RECORD order: the last record.</summary>
    /// <remarks>
    /// <b>RECORD ORDER, WHICH THE WALL NEVER SHOWS.</b> The wall shows these fixtures in title order -- its
    /// default is the franchise order, but every franchise here begins with its own film's title -- and "An Unlisted Fixture Film"
    /// sorts straight after the 291-title "A Rather Longer" family, so it falls on wall page 5, not the last page.
    /// The arrival scan and the Next-button scans visit pages 1, 2 and the last of the movies wall
    /// (<c>DomStateTests</c>), so none of them shows it. (No build the gate scans draws a badge: LocalOnlyFields.) The tile is reached by
    /// <c>CertificationGateTests.TheUnmatchedFilmsTileIsCleanAndCarriesNoCertificationFact</c>, which searches for
    /// it, and its detail page by the film-state theory.
    /// </remarks>
    public const int UnmatchedIndex = Records - 1;

    private static MovieRecord UnmatchedFilm()
    {
        var title = "An Unlisted Fixture Film";
        const int minutes = 90;

        return new MovieRecord(
            I: 0,
            K: RecordKey.ForFilm(null, minutes, IdentityKey.ForFilm(TitleNormalizer.Normalize(title), minutes, "")),
            T: title,
            Y: null,
            Rt: minutes,
            P: null,
            B: null,
            G: [],
            Ag: "Drama",
            Vote: 0d,
            Dir: ["A Director"],
            Ov: null,
            Tag: null,
            Cast: [],
            Col: null,
            Own: null,
            Mc: 0d,
            Cert: null,
            CertChecked: null);
    }

    /// <summary>The films catalog with EVERY record carrying <see cref="LongToken"/>, so page 1 holds sixty of them.</summary>
    public static string LongTokenCatalogJson(string token = LongToken) =>
        Json([.. Build(Records).Select(r => r.I == 0 ? r : r with { Cert = token, CertChecked = true })]);

    /// <summary>The series index with every matched series carrying <see cref="LongToken"/>.</summary>
    public static string LongTokenShowsJson(string token = LongToken) =>
        JsonSerializer.Serialize(
            BuildShows(Series).Select(r => r.I == 0 ? r : r with { Cert = token, CertChecked = true }), Published);

    /// <summary>The key of the film at an index, read from the catalog so it cannot drift from it.</summary>
    /// <summary>How many of the films carry this token, counted off the records the gate serves.</summary>
    public static int FilmsRated(string token) => Build(Records).Count(r => r.Cert == token);

    /// <summary>How many films were checked and TMDB carries nothing: the "No content rating on TMDB" bucket.</summary>
    public static int FilmsCheckedNone() => Build(Records).Count(r => r.Cert is null && r.CertChecked == true);

    /// <summary>How many of the series carry this token.</summary>
    public static int SeriesRated(string token) => BuildShows(Series).Count(s => s.Cert == token);

    /// <summary>How many series were checked and TMDB carries nothing.</summary>
    public static int SeriesCheckedNone() => BuildShows(Series).Count(s => s.Cert is null && s.CertChecked == true);

    public static string KeyAt(int n) => Build(n == UnmatchedIndex ? Records : n + 1)[n].K;

    private static string TitleFor(int n) =>
        string.Format(System.Globalization.CultureInfo.InvariantCulture, Shapes[n % Shapes.Length], n + 1);
}
