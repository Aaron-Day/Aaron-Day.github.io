using System.Net;
using MovieLibrary.Core.Caching;
using MovieLibrary.Enrich.Run;
using MovieLibrary.Enrich.Tmdb;

namespace MovieLibrary.Core.Tests;

public class BackfillRatingsTests
{
    // ---- the safety contract: the committed index is never rewritten --------------------------------

    /// <remarks>
    /// THE WHOLE POINT OF THE MODE. A pass stopped by its budget must leave the committed index exactly as it found
    /// it. This is the --force-refresh failure the code refuses outright, reached by a different route, and it is the
    /// assertion that says this route cannot reach it. The count alone is not enough: a pass that loaded the index and
    /// saved it back keeps the count and still rewrites the file, so the BYTES are compared too, and the seeded file
    /// is out of canonical order so that any save changes them.
    /// </remarks>
    [Fact]
    public async Task APassStoppedByItsBudgetLeavesTheIndexUntouched()
    {
        await using var world = await BackfillWorld.World(films: 6, budget: 2);
        var before = world.IndexBytes();

        var report = await world.RunAsync();

        Assert.Equal(2, report.Checked);
        Assert.Equal(4, report.Remaining);
        Assert.Equal(report.IndexEntriesBefore, report.IndexEntriesAfter);
        Assert.Equal(6, await world.IndexEntryCountOnDiskAsync());
        Assert.Equal(before, world.IndexBytes());
    }

    /// <remarks>The same contract across both passes at once, with series entries in the index as the pipeline writes them.</remarks>
    [Fact]
    public async Task ABudgetStoppedPassOverFilmsAndSeriesLeavesTheIndexUntouched()
    {
        await using var world = await BackfillWorld.World(films: 4, series: 3, budget: 3, unmatched: 1, aliases: 1);
        var before = world.IndexBytes();

        var report = await world.RunAsync();

        Assert.Equal(3, report.Checked);
        Assert.Equal(world.IndexEntriesSeeded, report.IndexEntriesAfter);
        Assert.Equal(9, await world.IndexEntryCountOnDiskAsync());
        Assert.Equal(before, world.IndexBytes());
    }

    [Fact]
    public async Task AFinishedPassLeavesTheIndexUntouchedToo()
    {
        await using var world = await BackfillWorld.World(films: 3, series: 2, budget: 0);
        var before = world.IndexBytes();

        var report = await world.RunAsync();

        Assert.Equal(5, report.Checked);
        Assert.Equal(0, report.Remaining);
        Assert.Equal(before, world.IndexBytes());
    }

    // ---- resumability ---------------------------------------------------------------------------------

    /// <remarks>
    /// Resumability is what the recorded lookup state buys. Without it every pass re-asks about every title and the
    /// whole ~1,596 requests are re-spent on each attempt.
    /// </remarks>
    [Fact]
    public async Task ASecondPassAsksOnlyAboutTitlesNothingHasLookedAt()
    {
        await using var world = await BackfillWorld.World(films: 6, budget: 2);

        var first = await world.RunAsync();
        var firstAsked = world.RequestedIds.ToList();
        var second = await world.RunAsync();
        var secondAsked = world.RequestedIds.Skip(firstAsked.Count).ToList();

        Assert.Equal(2, first.Checked);
        Assert.Equal(2, second.Checked);
        Assert.Equal(2, second.Remaining);
        Assert.Empty(firstAsked.Intersect(secondAsked));
        Assert.Equal(4, world.RequestedIds.Distinct().Count());

        await world.RunAsync();
        var fourth = await world.RunAsync();

        Assert.Equal(0, fourth.Checked);
        Assert.Equal(0, fourth.Remaining);
        Assert.Equal(6, world.RequestedIds.Count);            // six titles, six requests, over four passes
        Assert.Equal(6, await world.FilmPayloadsWithACertificationAsync());
    }

    [Fact]
    public async Task ATitleTmdbCarriesNoCertificationForIsNotAskedAboutAgain()
    {
        await using var world = await BackfillWorld.World(films: 1, series: 1, budget: 4, certification: null);

        var first = await world.RunAsync();
        var second = await world.RunAsync();

        Assert.Equal(2, first.Checked);
        Assert.Equal(0, second.Checked);
        Assert.Equal(0, second.Remaining);
        Assert.Single(world.RequestedIds);
        Assert.Single(world.RequestedSeriesIds);

        // Recorded as "checked, none" (a lookup with a null value), which is not the absence that means "never asked".
        var stored = await world.FilmAsync(BackfillWorld.FirstFilmId);
        Assert.NotNull(stored!.Certification);
        Assert.Null(stored.Certification!.Value);
    }

    /// <remarks>
    /// The other half of the same invariant. A question TMDB gave no answer to must NOT be recorded as "checked,
    /// none": that state is the one this mode never revisits, so it would be permanent and silent.
    /// </remarks>
    [Fact]
    public async Task ATitleTmdbGaveNoAnswerForIsRemainingAndAskedAboutAgain()
    {
        await using var world = await BackfillWorld.World(films: 2, series: 1, answer: _ => null);

        var first = await world.RunAsync();
        var second = await world.RunAsync();

        Assert.Equal(0, first.Checked);
        Assert.Equal(3, first.Remaining);
        Assert.Equal(3, second.Remaining);
        Assert.Equal(4, world.RequestedIds.Count);             // two films, over two passes
        Assert.Equal(2, world.RequestedSeriesIds.Count);       // one series, over two passes
        Assert.Equal(0, await world.FilmPayloadsWithACertificationAsync());
        Assert.Equal(0, await world.SeriesPayloadsWithACertificationAsync());
    }

    /// <remarks>An alias shares its source's id. Asking twice per pass doubles the spend on a title TMDB cannot answer.</remarks>
    [Fact]
    public async Task AnIdSeveralIndexEntriesShareIsAskedAboutOnceAPass()
    {
        await using var world = await BackfillWorld.World(films: 1, aliases: 2, answer: _ => null);

        var report = await world.RunAsync();

        Assert.Single(world.RequestedIds);
        Assert.Equal(1, report.Remaining);
    }

    /// <remarks>
    /// Once the client reports its budget spent, the pass asks nothing more. The real client would refuse each further
    /// call anyway, so this pins the pass's own stop rather than the client's: a stop that lived only in the client
    /// would leave the pass reading and counting every remaining payload as if it were being asked.
    /// </remarks>
    [Theory]
    [InlineData(3, 0)]   // the flag goes up in the film pass
    [InlineData(1, 2)]   // the flag goes up on the last film, so the whole series pass must be refused
    public async Task NothingIsAskedOnceTheBudgetFlagIsUp(int films, int series)
    {
        await using var world = await BackfillWorld.World(films: films, series: series);
        var cache = new MovieLibrary.Enrich.Caching.CacheStore(world.CacheRoot);
        await cache.LoadAsync(CancellationToken.None);
        var spent = false;
        var asked = 0;

        Task<CertificationLookup?> Ask(int id, CancellationToken ct)
        {
            Assert.False(spent, $"asked about {id} after the budget flag was up");
            asked++;
            spent = true;
            return Task.FromResult<CertificationLookup?>(new CertificationLookup("PG"));
        }

        var report = await BackfillRatings.RunAsync(cache, Ask, Ask, world.SeriesIds, BackfillRatings.FilmIdsOnDisk(world.CacheRoot), () => spent, CancellationToken.None);

        Assert.Equal(1, asked);
        Assert.Equal(1, report.Checked);
        Assert.Equal(films + series - 1, report.Remaining);
    }

    // ---- what is skipped, and what is a series --------------------------------------------------------

    [Fact]
    public async Task AnUnmatchedEntryIsSkippedAndIsNotCountedAsRemaining()
    {
        await using var world = await BackfillWorld.World(films: 2, budget: 1, unmatched: 1);

        var report = await world.RunAsync();

        Assert.Equal(1, report.Checked);
        Assert.Equal(1, report.Skipped);
        Assert.Equal(1, report.Remaining);                     // the second film, which the budget stopped
    }

    [Fact]
    public async Task AnUnmatchedEntryAloneFinishesTheMode()
    {
        await using var world = await BackfillWorld.World(films: 1, unmatched: 2);

        await world.RunAsync();
        var second = await world.RunAsync();

        Assert.Equal(2, second.Skipped);
        Assert.Equal(0, second.Remaining);
        Assert.Equal(0, second.Checked);
    }

    /// <remarks>
    /// A series payload is reached by id and its index entry names tv/{id}/series.json, so a pass that treated an
    /// index entry as a film would leave all 122 series unrated for good while reporting itself finished. That
    /// defect is invisible to every film assertion above, which is why this test exists.
    /// </remarks>
    [Fact]
    public async Task TheSeriesPassFillsSeriesPayloadsToo()
    {
        await using var world = await BackfillWorld.World(films: 1, series: 2, budget: 9);

        var report = await world.RunAsync();

        Assert.Equal(3, report.Checked);
        Assert.Equal(2, await world.SeriesPayloadsWithACertificationAsync());
        Assert.Equal(1, await world.FilmPayloadsWithACertificationAsync());
        Assert.Equal(2, world.RequestedSeriesIds.Count);
        Assert.Single(world.RequestedIds);
    }

    /// <remarks>
    /// The series' own index entries are not films with a missing payload: counting them as skipped would report 122
    /// phantom problems on the real library.
    /// </remarks>
    [Fact]
    public async Task ASeriesIndexEntryIsNeitherAFilmLookupNorASkippedEntry()
    {
        await using var world = await BackfillWorld.World(films: 0, series: 3, budget: 9);

        var report = await world.RunAsync();

        Assert.Equal(0, report.Skipped);
        Assert.Empty(world.RequestedIds);
        Assert.Equal(3, report.Checked);
    }

    /// <remarks>Film and series ids are separate TMDB namespaces. A film 1000 and a series 1000 are two questions.</remarks>
    [Fact]
    public async Task AFilmAndASeriesSharingAnIdAreBothAsked()
    {
        await using var world = await BackfillWorld.World(
            films: 1, series: 1, seriesBase: BackfillWorld.FirstFilmId, certification: "R");

        var report = await world.RunAsync();

        Assert.Equal(2, report.Checked);
        Assert.Equal([BackfillWorld.FirstFilmId], world.RequestedIds);
        Assert.Equal([BackfillWorld.FirstFilmId], world.RequestedSeriesIds);
        Assert.Equal("R", (await world.FilmAsync(BackfillWorld.FirstFilmId))!.Certification!.Value);
        Assert.Equal("R", (await world.SeriesAsync(BackfillWorld.FirstFilmId))!.Certification!.Value);
    }

    // ---- the certification is ADDITIVE: nothing else about the payload moves ------------------------

    /// <remarks>
    /// <c>FetchedUtc</c> is what <c>RefreshPolicy.NeedsRefresh</c> reads to decide when a payload's title, cast and
    /// poster are bought again. The backfill refetched none of them, so re-stamping would freeze the whole library's
    /// metadata for another 150 days while claiming it was fresh.
    /// </remarks>
    [Fact]
    public async Task AFilmKeepsItsFetchedStampAndEverythingElseWhenItsCertificationIsFilledIn()
    {
        await using var world = await BackfillWorld.World(films: 1, certification: "PG");

        await world.RunAsync();

        var stored = (await world.FilmAsync(BackfillWorld.FirstFilmId))!;
        Assert.Equal(BackfillWorld.OldFetch, stored.FetchedUtc);
        Assert.Equal("PG", stored.Certification!.Value);
        var original = BackfillWorld.FilmPayload(BackfillWorld.FirstFilmId);
        Assert.Equal(original.Movie, stored.Movie);
        Assert.Equal(original.Cast, stored.Cast);
    }

    [Fact]
    public async Task ASeriesKeepsItsFetchedStampAndEverythingElseWhenItsRatingIsFilledIn()
    {
        await using var world = await BackfillWorld.World(series: 1, certification: "TV-MA");

        await world.RunAsync();

        var stored = (await world.SeriesAsync(BackfillWorld.FirstSeriesId))!;
        Assert.Equal(BackfillWorld.OldFetch, stored.FetchedUtc);
        Assert.Equal("TV-MA", stored.Certification!.Value);
        Assert.Equal(BackfillWorld.SeriesPayload(BackfillWorld.FirstSeriesId).Series, stored.Series);
    }

    // ---- the real bindings: which request, and what a film with no block means -----------------------

    private static string FilmBody(int id, string? releaseDates) =>
        $$"""{"id":{{id}},"title":"Film","overview":"New.","runtime":100,"release_date":"1999-01-01","vote_average":6.5,"poster_path":"/p.jpg"{{(releaseDates is null ? "" : ",\"release_dates\":" + releaseDates)}}}""";

    private static string SeriesBody(int id, string? ratings) =>
        $$"""{"id":{{id}},"name":"S","overview":"New.","poster_path":"/s.jpg","first_air_date":"2010-01-01","in_production":false,"number_of_seasons":3{{(ratings is null ? "" : ",\"content_ratings\":" + ratings)}}}""";

    private const string UsPg13 = """{"results":[{"iso_3166_1":"US","release_dates":[{"certification":"PG-13"}]}]}""";
    private const string NoResults = """{"results":[]}""";
    private const string UsTvMa = """{"results":[{"iso_3166_1":"US","rating":"TV-MA"}]}""";

    private static HttpResponseMessage Ok(string body) => TestPipeline.Json(body);

    private static int IdOf(HttpRequestMessage req) => int.Parse(req.RequestUri!.AbsolutePath.Split('/')[3]);

    /// <remarks>
    /// The film lookup asks for release_dates ALONE. The credits variant has the same request count and buys cast and
    /// crew this mode then throws away, which invites a later reader to write them too.
    /// </remarks>
    [Fact]
    public async Task TheFilmQuestionAsksForReleaseDatesAloneAndTheSeriesQuestionForContentRatingsAlone()
    {
        await using var film = await BackfillWorld.Bound(1, 0, 0, r => Ok(FilmBody(IdOf(r), UsPg13)));
        await film.RunAsync();
        Assert.Equal("?append_to_response=release_dates", film.LastQuery);

        await using var series = await BackfillWorld.Bound(0, 1, 0, r => Ok(SeriesBody(IdOf(r), UsTvMa)));
        await series.RunAsync();
        Assert.Equal("?append_to_response=content_ratings", series.LastQuery);
    }

    /// <remarks>Outcome 1 of 3: a block is present, so the answer was obtained. Even an empty one is a terminal "checked, none".</remarks>
    [Fact]
    public async Task ABlockWithAUsEntryRecordsItAndAnEmptyBlockRecordsCheckedNone()
    {
        await using var rated = await BackfillWorld.Bound(1, 1, 0,
            r => Ok(r.RequestUri!.AbsolutePath.Contains("/tv/") ? SeriesBody(IdOf(r), UsTvMa) : FilmBody(IdOf(r), UsPg13)));
        var first = await rated.RunAsync();
        Assert.Equal(2, first.Checked);
        Assert.Equal("PG-13", (await rated.FilmAsync(BackfillWorld.FirstFilmId))!.Certification!.Value);
        Assert.Equal("TV-MA", (await rated.SeriesAsync(BackfillWorld.FirstSeriesId))!.Certification!.Value);

        await using var empty = await BackfillWorld.Bound(1, 1, 0,
            r => Ok(r.RequestUri!.AbsolutePath.Contains("/tv/") ? SeriesBody(IdOf(r), NoResults) : FilmBody(IdOf(r), NoResults)));
        await empty.RunAsync();
        var second = await empty.RunAsync();
        Assert.Equal(0, second.Checked);
        Assert.Equal(0, second.Remaining);
        Assert.Single(empty.RequestedIds);
        Assert.Null((await empty.FilmAsync(BackfillWorld.FirstFilmId))!.Certification!.Value);
        Assert.NotNull((await empty.SeriesAsync(BackfillWorld.FirstSeriesId))!.Certification);
    }

    /// <remarks>Outcome 2 of 3: the client returned null (404, or the budget tripped). Nothing was learned; nothing is recorded.</remarks>
    [Fact]
    public async Task ATitleTmdbDoesNotKnowIsNeverCheckedAndIsAskedAgainOnTheNextPass()
    {
        await using var world = await BackfillWorld.Bound(1, 1, 0, _ => TestPipeline.NotFound());

        var first = await world.RunAsync();
        var second = await world.RunAsync();

        Assert.Equal(0, first.Checked);
        Assert.Equal(2, first.Remaining);
        Assert.Equal(2, second.Remaining);
        Assert.Equal(2, world.RequestedIds.Count);
        Assert.Null((await world.FilmAsync(BackfillWorld.FirstFilmId))!.Certification);
        Assert.Null((await world.SeriesAsync(BackfillWorld.FirstSeriesId))!.Certification);
    }

    /// <remarks>
    /// Outcome 3 of 3, which is the one a careless binding gets wrong: the film came back but with NO release_dates
    /// block at all. The lookup is null, so it is never checked and counted as Remaining, not Checked. Recording it as
    /// "checked, none" would make a title TMDB never answered permanent and silent.
    /// </remarks>
    [Fact]
    public async Task AFilmThatCameBackWithNoBlockIsNeverCheckedAndCountsAsRemaining()
    {
        await using var world = await BackfillWorld.Bound(2, 1, 0,
            r => Ok(r.RequestUri!.AbsolutePath.Contains("/tv/") ? SeriesBody(IdOf(r), null) : FilmBody(IdOf(r), null)));

        var first = await world.RunAsync();
        var second = await world.RunAsync();

        Assert.Equal(0, first.Checked);
        Assert.Equal(3, first.Remaining);
        Assert.Equal(3, second.Remaining);
        Assert.Equal(4, world.RequestedIds.Count);                       // two films, asked again on the second pass
        Assert.Equal(0, await world.FilmPayloadsWithACertificationAsync());
        Assert.Equal(0, await world.SeriesPayloadsWithACertificationAsync());
    }

    [Fact]
    public async Task TheBudgetTrippingMidPassLeavesTheRestUnaskedAndTheIndexAlone()
    {
        await using var world = await BackfillWorld.Bound(4, 0, 2, r => Ok(FilmBody(IdOf(r), UsPg13)));
        var before = world.IndexBytes();

        var report = await world.RunAsync();

        Assert.Equal(2, report.Checked);
        Assert.Equal(2, report.Remaining);
        Assert.Equal(2, world.RequestedIds.Count);                       // the third call was refused before the wire
        Assert.Equal(before, world.IndexBytes());
    }

    /// <remarks>
    /// A block of the wrong shape is skipped, counted and left never checked: the pass carries on to the next title.
    /// It is NOT recorded as checked-none, which is terminal and would claim TMDB was asked and carries nothing. The
    /// two states are asserted apart: a null LOOKUP here, against a lookup whose Value is null for the second film.
    /// </remarks>
    [Fact]
    public async Task AMalformedFilmBlockIsNeverCheckedCountedAndThePassCarriesOn()
    {
        await using var world = await BackfillWorld.Bound(3, 0, 0,
            r => Ok(FilmBody(IdOf(r), IdOf(r) switch { 1000 => "[]", 1001 => NoResults, _ => UsPg13 })));

        var first = await world.RunAsync();

        Assert.Equal(2, first.Checked);                                  // the pass reached the third title
        Assert.Equal(1, first.Remaining);
        Assert.Equal(1, world.Tmdb!.CertificationsSkipped);
        Assert.Null((await world.FilmAsync(1000))!.Certification);       // never checked: no lookup at all
        var none = (await world.FilmAsync(1001))!.Certification;
        Assert.NotNull(none);                                            // checked, none: a lookup that ran
        Assert.Null(none.Value);
        Assert.Equal("PG-13", (await world.FilmAsync(1002))!.Certification!.Value);

        var second = await world.RunAsync();                             // and the skipped one is asked again
        Assert.Equal(1, second.Remaining);
        Assert.Equal(4, world.RequestedIds.Count);
    }

    [Fact]
    public async Task AMalformedSeriesBlockIsNeverCheckedCountedAndThePassCarriesOn()
    {
        await using var world = await BackfillWorld.Bound(0, 2, 0,
            r => Ok(SeriesBody(IdOf(r), IdOf(r) == BackfillWorld.FirstSeriesId ? "5" : UsTvMa)));

        var report = await world.RunAsync();

        Assert.Equal(1, report.Checked);
        Assert.Equal(1, report.Remaining);
        Assert.Equal(1, world.Tmdb!.CertificationsSkipped);
        Assert.Null((await world.SeriesAsync(BackfillWorld.FirstSeriesId))!.Certification);
        Assert.Equal("TV-MA", (await world.SeriesAsync(BackfillWorld.FirstSeriesId + 1))!.Certification!.Value);
    }

    // ---- a film the index does not know ------------------------------------------------------------

    /// <remarks>
    /// <b>The editor writes a film's payload and never index.json</b>, so a film whose details the owner accepted
    /// there has a fresh payload with no certification and no index entry. A pass that walked only the index would
    /// not see it, would report nothing remaining, and the ordinary run takes a fresh payload verbatim, so the
    /// rating would stay "not checked yet" for up to 150 days.
    /// </remarks>
    [Fact]
    public async Task AFilmPayloadNoIndexEntryNamesIsStillAskedAbout()
    {
        await using var world = await BackfillWorld.World(films: 1);
        var editorId = await world.AddEditorWrittenFilmAsync(7777);

        var report = await world.RunAsync();

        Assert.Equal(2, report.Checked);
        Assert.Equal(0, report.Remaining);
        Assert.Contains(editorId, world.RequestedIds);
        Assert.Equal("PG-13", (await world.FilmAsync(editorId))!.Certification!.Value);
        Assert.Equal(1, await world.IndexEntryCountOnDiskAsync());      // and the index is still not written
    }

    /// <remarks>It is counted when the budget stops the pass, so Remaining cannot reach 0 over a title nobody asked about.</remarks>
    [Fact]
    public async Task AnUnindexedFilmIsRemainingWhenTheBudgetStopsThePass()
    {
        await using var world = await BackfillWorld.World(films: 1, budget: 1);
        await world.AddEditorWrittenFilmAsync(7777);

        var report = await world.RunAsync();

        Assert.Equal(1, report.Checked);
        Assert.Equal(1, report.Remaining);
    }

    /// <remarks>
    /// One payload cut short by a killed write must not halt the pass at that title for good. Both pipelines read a
    /// truncated payload as absent; the backfill did not, so the exception left every run stuck at the same id.
    /// The healthy film after it is still answered, and the broken one is counted as skipped.
    /// </remarks>
    [Theory]
    [InlineData(true)]     // a film the index names
    [InlineData(false)]    // a series
    public async Task ATruncatedPayloadIsSkippedAndTheRestOfThePassStillRuns(bool film)
    {
        await using var world = await BackfillWorld.World(films: 2, series: 2);
        var broken = film ? Path.Combine(world.CacheRoot, "movies", $"{BackfillWorld.FirstFilmId}.json")
                          : Path.Combine(world.CacheRoot, "tv", $"{BackfillWorld.FirstSeriesId}", "series.json");
        File.WriteAllText(broken, "{\"fetchedUtc\":\"2026-11-03T0");

        var report = await world.RunAsync();

        Assert.Equal(3, report.Checked);
        Assert.Equal(1, report.Skipped);
        Assert.Equal(0, report.Remaining);
    }

    [Fact]
    public void FilmIdsAreTheNumberedJsonFilesUnderMovies()
    {
        var root = Path.Combine(Path.GetTempPath(), "ml-movieids-" + Guid.NewGuid());
        try
        {
            Directory.CreateDirectory(Path.Combine(root, "movies"));
            foreach (var file in new[] { "12.json", "3.json", "abc.json", "4.txt", "5.json.tmp" })
                File.WriteAllText(Path.Combine(root, "movies", file), "{}");

            Assert.Equal([3, 12], BackfillRatings.FilmIdsOnDisk(root));
            Assert.Empty(BackfillRatings.FilmIdsOnDisk(Path.Combine(root, "nowhere")));
        }
        finally { Directory.Delete(root, true); }
    }

    // ---- finding the series ------------------------------------------------------------------------

    [Fact]
    public void SeriesIdsAreTheTvFoldersThatHoldASeriesFile()
    {
        var root = Path.Combine(Path.GetTempPath(), "ml-tvids-" + Guid.NewGuid());
        try
        {
            foreach (var (dir, file) in new[] { ("7", "series.json"), ("5", "series.json"), ("6", "season-1.json"), ("abc", "series.json") })
            {
                Directory.CreateDirectory(Path.Combine(root, "tv", dir));
                File.WriteAllText(Path.Combine(root, "tv", dir, file), "{}");
            }

            Assert.Equal([5, 7], BackfillRatings.SeriesIdsOnDisk(root));
            Assert.Empty(BackfillRatings.SeriesIdsOnDisk(Path.Combine(root, "nowhere")));
        }
        finally { Directory.Delete(root, true); }
    }
}
