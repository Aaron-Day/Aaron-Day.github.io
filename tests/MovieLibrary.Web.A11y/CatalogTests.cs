using System.Text.Json;
using MovieLibrary.Core.Matching;
using MovieLibrary.Core.Models;
using MovieLibrary.Web.A11y.Harness;
using MovieLibrary.Web.Models;
using MovieLibrary.Web.Services;

namespace MovieLibrary.Web.A11y;

/// <summary>
/// The catalog the browser gate scans, checked as a catalog. None of these drives a browser, so all of them run
/// everywhere, which is the point: they are what stops a facet test in the browser from being written against a
/// catalog that cannot tell its own records apart.
/// </summary>
/// <remarks>
/// A filter exercised on records that all carry one genre filters nothing and passes anyway. This project has
/// shipped that once already: every record used to be <c>g: [28, 18]</c>, and ticking Drama showed 1,456 of
/// 1,456.
/// </remarks>
public class CatalogTests
{
    private static readonly JsonSerializerOptions Read = new(JsonSerializerDefaults.Web);

    private static readonly MovieRecord[] Records =
        JsonSerializer.Deserialize<MovieRecord[]>(Catalog.OnePosterAmong(Catalog.Records), Read)!;

    private static readonly CatalogMeta Meta = JsonSerializer.Deserialize<CatalogMeta>(Catalog.MetaJson(), Read)!;

    [Fact]
    public void TheCatalogHasTheMeasuredNumberOfRecords()
    {
        Assert.Equal(Catalog.Records, Records.Length);
    }

    [Fact]
    public void EveryGenreTheMetaNamesIsCarriedBySomeRecordsAndNotByAll()
    {
        var named = Meta.Genres.Keys.Select(int.Parse).ToList();

        // T1: a catalog that named nothing would loop over nothing and pass.
        Assert.True(named.Count >= 8, $"Only {named.Count} genre(s) are named. A spread needs at least eight.");

        foreach (var id in named)
        {
            var carrying = Records.Count(r => r.G.Contains(id));

            Assert.InRange(carrying, 1, Records.Length - 1);
        }
    }

    [Fact]
    public void EveryGenreARecordCarriesHasANameSoTheFacetNeverShowsABareNumber()
    {
        var carried = Records.SelectMany(r => r.G).Distinct().Order().ToList();

        Assert.Equal(carried, Meta.Genres.Keys.Select(int.Parse).Order());
        Assert.All(Meta.Genres.Values, name => Assert.False(string.IsNullOrWhiteSpace(name)));
    }

    /// <remarks>
    /// "Agrees" is that the Apple text is the sheet's label for the genre TMDB names for the record's FIRST id: the
    /// same words, or beginning with them ("Action &amp; Adventure" for Action), or the one abbreviation the sheet
    /// uses (Sci-Fi for Science Fiction). It is the order that is being pinned, so a set listed the other way round
    /// (Adventure first, labeled "Action &amp; Adventure") is a disagreement.
    /// </remarks>
    [Fact]
    public void GenresAreSingleAndDoubleAndAnAppleGenreAgreesWithTheFirst()
    {
        Assert.Contains(Records, r => r.G.Length == 1);
        Assert.Contains(Records, r => r.G.Length == 2);
        Assert.True(Records.Select(r => r.Ag).Distinct().Count() >= 5, "the Apple genre text is as flat as it was");

        var abbreviations = new Dictionary<string, string> { ["Science Fiction"] = "Sci-Fi" };

        // Records WITH a genre: the one unmatched film carries none, as the pipeline publishes it.
        foreach (var (first, apple) in Records.Where(r => r.G.Length > 0).Select(r => (First: r.G[0], r.Ag)).Distinct())
        {
            var named = Meta.Genres[first.ToString(System.Globalization.CultureInfo.InvariantCulture)];
            var label = abbreviations.GetValueOrDefault(named, named);

            Assert.True(apple is not null && apple.StartsWith(label, StringComparison.Ordinal),
                $"A record whose first genre is {first} ({named}) carries the Apple genre \"{apple}\", which does "
                + $"not begin with \"{label}\". The Apple text is the label for the FIRST id.");
        }
    }

    /// <remarks>
    /// The tab-order budget the catalog's own remarks describe. ObscuredFocusTests and FocusVisibleTests walk the
    /// tab order in at most <see cref="TabWalk.Presses"/> presses and fail if the document has not been left by
    /// then. <see cref="TabWalk.ShellStops"/> stops are there whatever the catalog holds, and then one more for
    /// each decade and each genre. The press that did not fit would turn a green gate red for a reason that has
    /// nothing to do with focus. The bound is sized for the REAL library and not for this catalog (see
    /// <see cref="TabWalk"/>), so this one fits with room to spare and fails only when it names far more genres than
    /// TMDB has.
    /// </remarks>
    [Fact]
    public void TheGenreCountLeavesTheTabWalkRoomToFinish()
    {
        var decades = Records.Where(r => r.Y is not null).Select(r => r.Y!.Value / 10).Distinct().Count();
        var stops = TabWalk.ShellStops + decades + Meta.Genres.Count + TabWalk.StopsFromAFullPageOfTiles;

        Assert.True(stops < TabWalk.Presses,
            $"The panel adds {Meta.Genres.Count} genre stop(s) and {decades} decade stop(s), a full page adds "
            + $"{TabWalk.StopsFromAFullPageOfTiles} stops of its own ({TabWalk.ControlsPerTile} per tile), "
            + $"{stops} stops in all with the error bar up, and the tab walks allow {TabWalk.Presses} presses "
            + "including the one that leaves the document. Name fewer genres, or raise TabWalk.Presses in the "
            + "same change.");
    }

    /// <remarks>
    /// The other half of the budget, and the half that was missing. The test above compares this catalog with the
    /// bound, so it is only worth anything while the bound is not itself fitted to this catalog: the walks were
    /// once capped at forty, a number the gate fitted under by naming only nine genres, and the real library's panel
    /// could not have finished them. The bound must hold the most stops any library could produce, one press more
    /// to leave the document, and be derived from that and not typed as a figure.
    /// </remarks>
    [Fact]
    public void TheWalksAreAllowedEnoughPressesForTheLargestLibraryThePageCouldBeGiven()
    {
        var mostStops = TabWalk.GenresInTmdb + TabWalk.DecadesOfCinema + TabWalk.ShellStops
                        + TabWalk.StopsFromAFullPageOfTiles;
        var needed = mostStops + 1;

        Assert.True(TabWalk.Presses >= needed,
            $"The walks allow {TabWalk.Presses} presses, and a library with all {TabWalk.GenresInTmdb} of TMDB's "
            + $"genres across all {TabWalk.DecadesOfCinema} decades of film, showing a full page of "
            + $"{Catalog.PageSize} tiles at {TabWalk.ControlsPerTile} stops each, has {mostStops} stops and "
            + $"needs {needed}. A cap below that fits the gate's catalog and fails (or silently truncates) on "
            + "the real library.");

        // THE GRID'S OWN TERM, AND IT IS A PRODUCT RATHER THAN A COUNT OF TILES. It was the term missing from
        // the sum when a tile first became a link, and the shape of the defect repeated the day the tile gained
        // a second control: sixty tiles is no longer sixty stops. Said separately from the sum above so that
        // dropping either factor cannot be mistaken for a tidy-up, and read against the page size and the
        // per-tile count so that raising one without the other fails here rather than in the middle of a walk.
        Assert.True(TabWalk.StopsFromAFullPageOfTiles >= Catalog.PageSize * TabWalk.ControlsPerTile,
            $"A full page shows {Catalog.PageSize} tiles carrying {TabWalk.ControlsPerTile} controls each -- "
            + "the link around the body and the favorite button beside it -- and the bound counts "
            + $"{TabWalk.StopsFromAFullPageOfTiles} stops for the grid. The walk meets every one of them.");
    }

    /// <remarks>
    /// <b>The one copy of a number this harness is allowed, and this is what keeps it honest.</b>
    /// <c>Catalog.PageSize</c> has to be a <c>const</c> -- a default parameter value and
    /// <c>TabWalk.StopsFromAFullPageOfTiles</c> are both constants and C# will not have either from a
    /// property -- so it cannot simply read <c>Paging.DefaultSize</c>. Without this assertion, raising the
    /// product's default would leave the gate paging its mirror at sixty while the browser showed something
    /// else: the page count, the tail page and every tile count here would describe a wall that is not on
    /// screen, and the gate would be green about it.
    /// </remarks>
    [Fact]
    public void TheGatesPageSizeIsTheProductsOwnDefault()
    {
        Assert.Equal(Paging.DefaultSize, Catalog.PageSize);
    }

    [Fact]
    public void YearsSpanSeveralDecadesAndSomeRecordsHaveNone()
    {
        Assert.True(Records.Select(r => r.Y).Where(y => y is not null).Select(y => y!.Value / 10).Distinct().Count() >= 5);
        Assert.Contains(Records, r => r.Y is null);
    }

    /// <remarks>
    /// <b>The subject floor for every film page scan in this project.</b> Site.Addresses lands on
    /// <c>Catalog.FirstKey</c>, and if that record carried the bare shape the loop builds -- no backdrop, no
    /// tagline, no overview, no cast, no collection, no extra fields -- the scan would render a heading, a
    /// byline and one definition list, and would read as covering a page most of which was never there. Rule
    /// T1: the thing that quietly empties is what has to be asserted.
    /// </remarks>
    [Fact]
    public void TheRecordTheFilmPageScanLandsOnHasSomethingInEveryPartOfThePage()
    {
        var subject = Assert.Single(Records, r => r.K == Catalog.FirstKey);

        Assert.False(string.IsNullOrWhiteSpace(subject.B), "no backdrop, so the page's one wide img is absent");
        Assert.False(string.IsNullOrWhiteSpace(subject.Tag), "no tagline");
        Assert.False(string.IsNullOrWhiteSpace(subject.Ov), "no overview, so the Overview section is absent");
        Assert.False(string.IsNullOrWhiteSpace(subject.Col), "no collection row in the Details list");
        Assert.False(string.IsNullOrWhiteSpace(subject.Own), "no purchase row in the Details list");
        Assert.False(string.IsNullOrWhiteSpace(subject.Rel),
            "no release date, so the byline falls back to the bare year and its date branch goes unscanned");
        Assert.NotEmpty(subject.Dir);
        Assert.NotEmpty(subject.G);

        // AND THE TWO CANNOT CONTRADICT EACH OTHER. There is no Released row any more -- the date moved
        // into the byline on 2026-12-24 and the row went with it -- so this no longer guards a row against
        // the line above it. What it still guards is the FIXTURE's faithfulness: the pipeline takes Y from
        // the first four characters of the release date, so a fixture whose two disagreed would put a shape
        // on screen that no build produces, in the one state every film page scan is taken from. It matters
        // more now, not less: the byline shows the date when Rel is present and the bare year only when it
        // is absent, and a fixture holding a mismatched pair would make those two branches look
        // interchangeable when the whole point is that one of them means an overridden year.
        Assert.Equal(subject.Y?.ToString(System.Globalization.CultureInfo.InvariantCulture), subject.Rel?[..4]);

        // The cast list, and the three branches a browser can tell apart: a portrait, the placeholder that
        // stands in for a missing one, and a name with no character to put after it.
        Assert.True(subject.Cast.Length >= 3, $"{subject.Cast.Length} cast member(s); three branches need three");
        Assert.Contains(subject.Cast, m => !string.IsNullOrWhiteSpace(m.P));
        Assert.Contains(subject.Cast, m => m.P is null);
        Assert.Contains(subject.Cast, m => string.IsNullOrEmpty(m.C));
        Assert.All(subject.Cast, m => Assert.False(string.IsNullOrWhiteSpace(m.N), "a cast member with no name"));

        // The second definition list exists only for a record with extra fields, and it is the owner's own
        // columns: the part of the page no code here interprets and no other record can stand in for.
        Assert.NotNull(subject.Ex);
        Assert.NotEmpty(subject.Ex);
        Assert.All(subject.Ex, p =>
        {
            Assert.False(string.IsNullOrWhiteSpace(p.Key));
            Assert.False(string.IsNullOrWhiteSpace(p.Value));
        });
    }

    // ================================================================================ the series fixture

    private static readonly ShowSummary[] Shows =
        JsonSerializer.Deserialize<ShowSummary[]>(Catalog.ShowsJson(), Read)!;

    [Fact]
    public void TheSeriesIndexHasTheMeasuredNumberOfSeries()
    {
        Assert.Equal(Catalog.Series, Shows.Length);
        Assert.True(Shows.Length > Catalog.PageSize,
            $"{Shows.Length} series fit on one page of {Catalog.PageSize}, so the pager on /tv would "
            + "never be scanned with a Next to press.");
    }

    /// <remarks>
    /// The same argument as the genre spread above, one page over: a branch exercised over records that all
    /// carry one band renders one variant and passes anyway. Both degraded bands have to be present AND the
    /// confident majority with them, because a series page states TMDB's totals only for a confident one.
    /// The badges are not part of this any more: the gate publishes Release, which draws none
    /// (<c>LocalOnlyFields</c>).
    /// </remarks>
    [Fact]
    public void EveryConfidenceBandIsCarriedBySomeSeriesAndNotByAll()
    {
        foreach (var band in Enum.GetValues<Confidence>())
        {
            var carrying = Shows.Count(s => ConfidenceBand.Of(s) == band);

            Assert.InRange(carrying, 1, Shows.Length - 1);
        }
    }

    /// <remarks>
    /// A series with nothing in it shows a title, a year and no counts at all. None of the owner's 122 is
    /// in that state today -- the 7 with no NUMBERED season still carry every episode they own in the
    /// unplaced bucket -- so this fixture is the ONLY subject the guard in <c>TileView.ForShow</c> has
    /// anywhere, and without it a change that printed "0 seasons" would go green in every scan.
    /// </remarks>
    [Fact]
    public void SomeSeriesHasNoEpisodeListAtAllAndMostDo()
    {
        Assert.Contains(Shows, s => s.SeasonCount == 0 && s.TotalEpisodes == 0);
        Assert.True(Shows.Count(s => s.TotalEpisodes > 0) >= Shows.Length - 1);
    }

    [Fact]
    public void SeriesAreCompleteAndPartialAndSomeHaveNoFirstYear()
    {
        Assert.Contains(Shows, s => s.TotalEpisodes > 0 && s.OwnedEpisodes == s.TotalEpisodes);
        Assert.Contains(Shows, s => s.OwnedEpisodes < s.TotalEpisodes);
        Assert.Contains(Shows, s => s.FirstYear is null);
        Assert.Contains(Shows, s => s.FirstYear is not null);

        // Never more owned than exist: the text says "45 of 984" and the reverse would be nonsense on screen.
        Assert.All(Shows, s => Assert.InRange(s.OwnedEpisodes, 0, s.TotalEpisodes));
    }

    [Fact]
    public void EverySeriesHasATitleAndADistinctSlug()
    {
        Assert.All(Shows, s => Assert.False(string.IsNullOrWhiteSpace(s.T)));
        Assert.Equal(Shows.Length, Shows.Select(s => s.Slug).Distinct(StringComparer.Ordinal).Count());
    }

    [Fact]
    public void NoSeriesCarriesAPosterPathSoNoTileOnTheSeriesListRequestsAnImage()
    {
        Assert.All(Shows, s => Assert.Null(s.P));
    }

    [Fact]
    public void WriteIntoPublishesTheSeriesIndexBesideTheMovies()
    {
        var root = Path.Combine(Path.GetTempPath(), "ml-gate-" + Guid.NewGuid());
        try
        {
            Catalog.WriteInto(root);

            Assert.Equal(Catalog.Series,
                         JsonSerializer.Deserialize<ShowSummary[]>(
                             File.ReadAllText(Path.Combine(root, "data", "shows.json")), Read)!.Length);
        }
        finally
        {
            if (Directory.Exists(root)) Directory.Delete(root, recursive: true);
        }
    }

    private static ShowRecord Show(int n) =>
        JsonSerializer.Deserialize<ShowRecord>(Catalog.ShowJson(n), Read)!;

    /// <remarks>
    /// <b>The subject floor for every series page scan in this project.</b> Site.Addresses lands on
    /// <c>Catalog.FirstSlug</c>, and if that record carried the bare shape the loop builds -- no
    /// seasons, no episodes, nothing owned and nothing missing, no extra fields -- the scan would render a
    /// heading, a byline and one definition list and would read as covering a page most of which was never
    /// there. It also has to be PART-OWNED: a complete series renders no "Missing" row at all, and the
    /// mark is the one thing on this page that exists to be read rather than looked at.
    /// </remarks>
    [Fact]
    public void TheSeriesTheShowPageScanLandsOnHasSomethingInEveryPartOfThePage()
    {
        var subject = Show(0);

        Assert.Equal(Catalog.FirstSlug, subject.Slug);
        Assert.Equal(Confidence.Confident, ConfidenceBand.Of(subject));
        Assert.False(string.IsNullOrWhiteSpace(subject.T));
        Assert.False(string.IsNullOrWhiteSpace(subject.Ag), "no genre row in the Details list");
        Assert.NotNull(subject.FirstYear);

        // Several seasons, so the page renders more than one disclosure and the gate walks past a closed
        // one to reach the next.
        Assert.True(subject.Seasons.Length >= 2, $"{subject.Seasons.Length} season(s); the page needs two");

        // AND AN UNPLACED BUCKET BESIDE THEM: season 0 is not a season, so it is in the records and out of
        // the count, and the page labels it "Season unknown" and sorts it last. With no bucket here that
        // label ships unscanned and NumberedSeasons has nothing to exclude.
        Assert.Contains(subject.Seasons, s => s.N == 0);
        Assert.Equal(subject.Seasons.Length - 1, subject.NumberedSeasons());
        Assert.All(subject.Seasons.Where(s => s.N == 0),
                   s => Assert.All(s.Eps, e => Assert.True(e.O, "an unplaced episode the owner does not own")));

        // Part-owned, and the gap is INSIDE a season rather than a whole season absent: a row marked
        // Missing beside rows that are not is what the mark has to be legible against.
        Assert.Contains(subject.Seasons, s => s.Eps.Any(e => e.O) && s.Eps.Any(e => !e.O));
        Assert.InRange(subject.OwnedEpisodes, 1, subject.TotalEpisodes - 1);

        // The owner's own columns, which is the part of the page no code here interprets.
        Assert.NotNull(subject.Ex);
        Assert.NotEmpty(subject.Ex);

        Assert.All(subject.Seasons, season =>
        {
            Assert.Equal(season.Total, season.Eps.Length);
            Assert.Equal(season.Owned, season.Eps.Count(e => e.O));
            Assert.All(season.Eps, e => Assert.False(string.IsNullOrWhiteSpace(e.T), "an episode with no title"));

            // Episode numbers are unique within a season, which is what @key on the row relies on.
            Assert.Equal(season.Eps.Length, season.Eps.Select(e => e.E).Distinct().Count());
        });

        // The numbered seasons run from 1 upwards with no gap, so a missing season cannot be mistaken for
        // one the owner simply has none of.
        Assert.Equal(Enumerable.Range(1, subject.NumberedSeasons()),
                     subject.Seasons.Where(s => s.N > 0).Select(s => s.N));

        // THE FURNISHED EPISODE. Rule T1: Catalog.FurnishedCode addresses it and a scan lands there, so a
        // fixture that dropped the still would leave that scan reporting on the placeholder page the
        // arrival scan already covers, and reading as a scan of the img branch.
        var furnished = Assert.Single(subject.Seasons.SelectMany(s => s.Eps), e => e.S is { Length: > 0 });

        Assert.False(string.IsNullOrWhiteSpace(furnished.Ov),
                     "the furnished episode has no overview, so the Overview section is absent from it");
        Assert.False(furnished.O,
                     "the furnished episode is OWNED, so the byline's \"Not in your library\" polarity is "
                     + "rendered by no scan in this project");
        Assert.NotNull(furnished.Air);
        Assert.NotNull(furnished.Rt);

        // AND ITS OWN FIELDS, pinned here exactly as the series' Ex is above. Site.FurnishedEpisodeUrl is
        // the ONLY address that renders the episode page's "Additional information" list -- it carries the
        // axe scan in EpisodePageTests and is in ReflowTests' episode list, where an unbroken value in one
        // of the owner's columns is the thing .facts dt/dd carry overflow-wrap: anywhere for. A fixture
        // edit that dropped these would leave both scans reporting on a page with no such list at all.
        Assert.NotNull(furnished.Ex);
        Assert.NotEmpty(furnished.Ex);
        Assert.All(furnished.Ex, p =>
        {
            Assert.False(string.IsNullOrWhiteSpace(p.Key), "an episode extra with no name");
            Assert.False(string.IsNullOrWhiteSpace(p.Value), "an episode extra with no value");
        });

        // One value with nowhere to break, which is the only shape that can fail the reflow measurement --
        // and A SPACE IS NOT THE ONLY BREAK OPPORTUNITY. UAX #14 breaks after a hyphen and after a slash
        // too, so a value this guard let through on the space alone can still wrap at 320px with no
        // overflow-wrap at all, which is what the hyphenated fixture this replaces did.
        Assert.Contains(furnished.Ex,
                        p => p.Value.Length >= 40 && p.Value.IndexOfAny([' ', '-', '/']) < 0);

        // AND NO OTHER EPISODE CARRIES ANY. The absent branch is what the arrival scans cover, and a second
        // furnished map would make this address stop being the only scan of the list.
        Assert.Single(subject.Seasons.SelectMany(s => s.Eps), e => e.Ex is { Count: > 0 });

        // AND s1e1 IS STILL BARE, which is the other half and the half that is easy to lose: the arrival
        // scan is the only scan of the placeholder branch, and that branch is the only shape in which an
        // aria-hidden span shares a frame with a focusable heart (EpisodeDetail.razor, the paragraph that
        // opens "aria-hidden GOES ON THE SPAN").
        Assert.Null(subject.Seasons.Single(s => s.N == 1).Eps.Single(e => e.E == 1).S);
        Assert.NotEqual(Catalog.FirstCode, Catalog.FurnishedCode);
    }

    /// <remarks>
    /// The shared-address sentence needs two unplaced rows at one address, and the arrival scan must not be
    /// the one that finds it: <c>Catalog.FirstRow</c> feeds <c>Site.Addresses</c>, so a colliding pair that
    /// sorted first would have moved the address the arrival scan lands on, and that scan -- the only one of
    /// the plain unplaced page -- would then be a scan of the sentence's page instead.
    /// </remarks>
    [Fact]
    public void TwoUnplacedRowsShareOneAddressAndNeitherIsTheArrivalScansRow()
    {
        var bucket = Show(0).Seasons.Single(s => s.N == 0);

        var sharing = bucket.Eps.Where(e => EpisodeCode.RowSlug(e.T) == Catalog.SharedRow).ToList();

        Assert.Equal(2, sharing.Count);
        Assert.NotEqual(sharing[0].T, sharing[1].T);   // different NAMES at one address, the sentence's case

        Assert.NotEqual(Catalog.FirstRow, Catalog.SharedRow);

        // The arrival scan's own row is at an address of its own, so that page stays the plain unplaced one.
        Assert.Single(bucket.Eps, e => EpisodeCode.RowSlug(e.T) == Catalog.FirstRow);
    }

    /// <remarks>
    /// The other two published records exist to be the shapes the furnished one is not, and a scan that
    /// landed on either expecting the first would be scanning a page that is not there.
    /// </remarks>
    [Fact]
    public void ThePublishedSeriesCoverTheThreeShapesTheSeriesPageRenders()
    {
        Assert.Equal(3, Catalog.PublishedShows.Length);

        var shapes = Catalog.PublishedShows.Select(Show).ToList();

        Assert.Contains(shapes, s => ConfidenceBand.Of(s) == Confidence.Confident && s.Seasons.Length > 0);
        Assert.Contains(shapes, s => s.Seasons.Length == 0);                      // no episode list at all
        Assert.Contains(shapes, s => ConfidenceBand.Of(s) != Confidence.Confident);

        // Each one's record agrees with its row in the index, which is what the page's byline and its
        // Details list are built from on one side and its tile on the other.
        foreach (var n in Catalog.PublishedShows)
        {
            var record = Show(n);
            var row = JsonSerializer.Deserialize<ShowSummary[]>(Catalog.ShowsJson(), Read)![n];

            Assert.Equal(row.Slug, record.Slug);
            Assert.Equal(row.T, record.T);
            Assert.Equal(row.I, record.I);
            Assert.Equal(row.Mc, record.Mc);
            // NumberedSeasons and not Seasons.Length, which is the whole point of the bucket: the index
            // row counts seasons and the record carries one entry that is not one.
            Assert.Equal(row.SeasonCount, record.NumberedSeasons());
            Assert.Equal(row.OwnedEpisodes, record.OwnedEpisodes);
            Assert.Equal(row.TotalEpisodes, record.TotalEpisodes);
            Assert.Equal(row.OwnedEpisodes, record.Seasons.Sum(s => s.Owned));
            Assert.Equal(row.TotalEpisodes, record.Seasons.Sum(s => s.Total));
        }
    }

    [Fact]
    public void WriteIntoPublishesEverySeriesRecordTheScanCanReach()
    {
        var root = Path.Combine(Path.GetTempPath(), "ml-gate-" + Guid.NewGuid());
        try
        {
            Catalog.WriteInto(root);

            foreach (var n in Catalog.PublishedShows)
            {
                var path = Path.Combine(root, "data", "tv", $"series-{n + 1}.json");

                Assert.True(File.Exists(path), path + " was not written, so that scan gets the host's 404 "
                            + "body and the page renders its not-found state instead of a series.");
            }

            Assert.Equal(Catalog.FirstSlug,
                         JsonSerializer.Deserialize<ShowRecord>(
                             File.ReadAllText(Path.Combine(root, "data", "tv", Catalog.FirstSlug + ".json")),
                             Read)!.Slug);
        }
        finally
        {
            if (Directory.Exists(root)) Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public void NoRecordCarriesAPosterPathExceptTheOneThatIsMeantTo()
    {
        Assert.Single(Records, r => r.P is not null);
    }

    /// <remarks>
    /// Without data/meta.json beside data/movies.json the page's meta fetch gets the host's 404 body, which is HTML,
    /// the genre map comes back empty and the facet is not rendered: a gate scanning a panel with a fieldset
    /// missing and reading as though it had scanned them all.
    /// </remarks>
    [Fact]
    public void WriteIntoPublishesTheMetaBesideTheMovies()
    {
        var root = Path.Combine(Path.GetTempPath(), "ml-gate-" + Guid.NewGuid());
        try
        {
            Catalog.WriteInto(root);

            var written = JsonSerializer.Deserialize<CatalogMeta>(
                File.ReadAllText(Path.Combine(root, "data", "meta.json")), Read)!;

            Assert.Equal(Meta.Genres, written.Genres);
            Assert.NotEmpty(written.Genres);
            Assert.Equal(Catalog.Records,
                         JsonSerializer.Deserialize<MovieRecord[]>(
                             File.ReadAllText(Path.Combine(root, "data", "movies.json")), Read)!.Length);
        }
        finally
        {
            if (Directory.Exists(root)) Directory.Delete(root, recursive: true);
        }
    }

    /// <summary>
    /// The gate's catalog holds EVERY certification state, at the indexes the certification scans address. Rule
    /// T1: a scan "of a film with no content-rating row" is a scan of nothing in a catalog that has no such film,
    /// and the same is true of a rated tile and of a caption with no rating fact.
    /// </summary>
    [Fact]
    public void TheCatalogCarriesEveryCertificationStateAtTheIndexTheScansAddress()
    {
        Assert.Equal(("R", true), (Records[0].Cert, Records[0].CertChecked));
        Assert.Equal((null, true), (Records[1].Cert, Records[1].CertChecked));
        Assert.Equal((null, null), (Records[2].Cert, Records[2].CertChecked));
        Assert.Equal(Catalog.LongToken, Records[3].Cert);

        Assert.All(new[] { 0, 1, 2, 3 }, n => Assert.True(Records[n].I > 0, $"film {n} must be matched"));

        var unmatched = Records[Catalog.UnmatchedIndex];
        Assert.Equal(0, unmatched.I);
        Assert.Null(unmatched.Cert);
        Assert.Null(unmatched.CertChecked);

        // The page the scans land on for each state is the page of THAT record: a key that resolved to
        // another film would scan the wrong state and still read as having scanned this one.
        foreach (var n in new[] { 0, 1, 2, 3, Catalog.UnmatchedIndex })
            Assert.Equal(Records[n].K, Catalog.KeyAt(n));

        // Never false, and a token never beside a never-checked flag: neither is a state the pipeline writes.
        Assert.All(Records, r => Assert.NotEqual(false, r.CertChecked));
        Assert.All(Records.Where(r => r.Cert is not null), r => Assert.True(r.CertChecked));

        // THE FIRST PAGES ARE ONE TITLE SHAPE. The wall sorts by title, so pages 1 and 2 are whichever shape sorts
        // first -- "A Rather Longer Fixture Title..." -- and that family (291 records, nearly five pages) must
        // itself carry every matched state, or the wall scans see pages of identical captions.
        var family = Records.Where(r => r.T.StartsWith("A Rather Longer", StringComparison.Ordinal)).ToList();
        Assert.True(family.Count >= 2 * Catalog.PageSize, $"{family.Count} record(s) in the family pages 1 and 2 are drawn from");
        Assert.True(family.Select(r => r.Cert).Where(c => c is not null).Distinct().Count() >= 5,
                    "the first pages' family needs at least five distinct tokens");
        Assert.Contains(family, r => r.Cert is null && r.CertChecked is true);
        Assert.Contains(family, r => r.Cert is null && r.CertChecked is null);

        // The long token is on ONE film, outside that family, so no standing wall scan carries it. See the
        // remarks on Catalog.LongToken, and CertificationGateTests for the reports that measure it.
        Assert.Single(Records, r => r.Cert == Catalog.LongToken);
        Assert.DoesNotContain(family, r => r.Cert == Catalog.LongToken);

        // The unmatched film is the only one with no id, and it is outside that family too, so neither of the
        // first two wall pages shows it. Its place in RECORD order (the last) says nothing about the wall, which
        // sorts by title: a browser measured it on wall page 5, which no standing scan visits (DomStateTests
        // visits pages 1, 2 and the last). CertificationGateTests reaches its tile by search instead.
        Assert.Equal(1, Records.Count(r => r.I == 0));
        Assert.DoesNotContain(family, r => r.I == 0);
    }

    [Fact]
    public void TheSeriesCarryEveryStateThePublishedSeriesPagesAndTheWallRender()
    {
        var rows = JsonSerializer.Deserialize<ShowSummary[]>(Catalog.ShowsJson(), Read)!;

        // The three published series are three of the states: a token, never looked up, checked-nothing.
        Assert.Equal(("TV-MA", true), (Show(0).Cert, Show(0).CertChecked));
        Assert.Equal((null, null), (Show(1).Cert, Show(1).CertChecked));
        Assert.True(Show(1).I > 0, "series 1 must be matched, or never-checked is the unmatched state");
        Assert.Equal((null, true), (Show(5).Cert, Show(5).CertChecked));

        // The wall's rows hold the same, plus the unmatched series.
        Assert.Contains(rows, r => r.Cert is { Length: > 0 });
        Assert.Contains(rows, r => r.Cert is null && r.CertChecked is true);
        Assert.Contains(rows, r => r.Cert is null && r.CertChecked is null && r.I > 0);
        Assert.Contains(rows, r => r.I == 0 && r.Cert is null && r.CertChecked is null);
        Assert.DoesNotContain(rows, r => r.Cert == Catalog.LongToken);
        Assert.All(rows, r => Assert.NotEqual(false, r.CertChecked));

        // And each published record agrees with its own row, as every other member does.
        foreach (var n in Catalog.PublishedShows)
        {
            Assert.Equal(rows[n].Cert, Show(n).Cert);
            Assert.Equal(rows[n].CertChecked, Show(n).CertChecked);
        }
    }
}
