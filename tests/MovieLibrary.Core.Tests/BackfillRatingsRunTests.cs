using MovieLibrary.Enrich.Config;

namespace MovieLibrary.Core.Tests;

/// <summary>
/// <c>--backfill-ratings</c> as the owner runs it: through <c>EnrichRun</c>, against a stub TMDB and a stub Sheet that
/// fails the test if it is touched. These are the tests that say the mode is WIRED, which no test of
/// <c>BackfillRatings</c> on its own can: a flag that parses and then does an ordinary enrich run would spend the
/// owner's budget on a search pass and publish a catalog.
/// </summary>
public class BackfillRatingsRunTests
{
    private const string UsPg13 = """{"results":[{"iso_3166_1":"US","release_dates":[{"certification":"PG-13"}]}]}""";
    private const string UsTvMa = """{"results":[{"iso_3166_1":"US","rating":"TV-MA"}]}""";

    private static HttpResponseMessage Answer(HttpRequestMessage req)
    {
        var path = req.RequestUri!.AbsolutePath;
        var id = int.Parse(path.Split('/')[3]);
        return path.StartsWith("/3/tv/", StringComparison.Ordinal)
            ? TestPipeline.Json($$"""{"id":{{id}},"name":"S","overview":"x","poster_path":"/s.jpg","first_air_date":"2010-01-01","in_production":false,"number_of_seasons":3,"content_ratings":{{UsTvMa}}}""")
            : TestPipeline.Json($$"""{"id":{{id}},"title":"F","overview":"x","runtime":100,"release_date":"1999-01-01","vote_average":6.5,"poster_path":"/p.jpg","release_dates":{{UsPg13}}}""");
    }

    private static RunHarness Harness(BackfillWorld world, int budget)
    {
        var h = new RunHarness { Tmdb = Answer };
        h.Options = h.Options with { CacheRoot = world.CacheRoot, BackfillRatings = true, MaxRequests = budget };
        return h;
    }

    [Fact]
    public async Task TheModeReadsNoSheetPublishesNothingAndFillsThePayloads()
    {
        await using var world = await BackfillWorld.World(films: 3, series: 2);
        var before = world.IndexBytes();
        using var h = Harness(world, budget: 0);

        var result = await h.RunAsync();

        Assert.Equal(0, result.ExitCode);
        Assert.False(result.Deployable);
        // A FINISHED run, which the budget-stopped test below cannot reach. Bytes, not the count: a load followed by a
        // save keeps the count, and only reorders the out-of-canonical-order file seeded here.
        Assert.Equal(before, world.IndexBytes());
        Assert.Empty(h.SheetHandler.Requests);
        Assert.False(h.Wrote("movies.json"));
        Assert.False(h.Wrote("meta.json"));
        Assert.Equal(3, await world.FilmPayloadsWithACertificationAsync());
        Assert.Equal(2, await world.SeriesPayloadsWithACertificationAsync());
        Assert.Contains("5 title(s) checked", h.Out.ToString());
    }

    /// <remarks>The wiring of the same rule: the mode hands the pass the films on disk, not only those the index names.</remarks>
    [Fact]
    public async Task TheModeReachesAFilmPayloadNoIndexEntryNames()
    {
        await using var world = await BackfillWorld.World(films: 1);
        var editorId = await world.AddEditorWrittenFilmAsync(7777);
        using var h = Harness(world, budget: 0);

        await h.RunAsync();

        Assert.Equal("PG-13", (await world.FilmAsync(editorId))!.Certification!.Value);
        Assert.Contains("2 title(s) checked", h.Out.ToString());
    }

    [Fact]
    public async Task OnlyTheTwoMinimalRequestsAreMade()
    {
        await using var world = await BackfillWorld.World(films: 2, series: 1);
        using var h = Harness(world, budget: 0);

        await h.RunAsync();

        var asked = h.TmdbHandler.Requests.Select(r => r.RequestUri!.PathAndQuery).Order().ToList();
        Assert.Equal(
            ["/3/movie/1000?append_to_response=release_dates", "/3/movie/1001?append_to_response=release_dates",
             "/3/tv/5000?append_to_response=content_ratings"],
            asked);
    }

    /// <remarks>
    /// The pass writes each payload from DISK and keeps only the certification, so a film body whose <c>genres</c> is the
    /// wrong shape (the very body that halts an ordinary run: ADetailsBodyWhoseGenresChangedShapeStopsTheRunLoudly_NotSilently)
    /// must not stop it. The request count is pinned beside it: the lean read is the same one request per film.
    /// </remarks>
    [Fact]
    public async Task AFilmBodyWithMalformedGenresDoesNotStopThePassAndStillFillsTheCertification()
    {
        await using var world = await BackfillWorld.World(films: 2);
        using var h = Harness(world, budget: 0);
        h.Tmdb = req =>
        {
            var id = int.Parse(req.RequestUri!.AbsolutePath.Split('/')[3]);
            return TestPipeline.Json($$"""{"id":{{id}},"title":"F","genres":"Crime","release_dates":{{UsPg13}}}""");
        };

        var result = await h.RunAsync();

        Assert.Equal(0, result.ExitCode);
        Assert.Equal(2, await world.FilmPayloadsWithACertificationAsync());
        Assert.Equal(
            ["/3/movie/1000?append_to_response=release_dates", "/3/movie/1001?append_to_response=release_dates"],
            h.TmdbHandler.Requests.Select(r => r.RequestUri!.PathAndQuery).Order().ToList());
    }

    /// <remarks>
    /// The two most important tests of the task, at the layer the owner actually runs. A budget-stopped pass leaves the
    /// committed index as it was: its entry count, and its bytes.
    /// </remarks>
    [Fact]
    public async Task ABudgetStoppedRunLeavesTheCommittedIndexEntryCountAndBytesAlone()
    {
        await using var world = await BackfillWorld.World(films: 6, series: 2, budget: 0, unmatched: 1, aliases: 1);
        var before = world.IndexBytes();
        using var h = Harness(world, budget: 3);

        var result = await h.RunAsync();

        Assert.Equal(0, result.ExitCode);
        Assert.True(result.StoppedOnBudget);
        Assert.False(result.Deployable);
        Assert.Contains("stopped_on_budget=true", h.GitHubOutput);
        Assert.Equal(10, await world.IndexEntryCountOnDiskAsync());
        Assert.Equal(before, world.IndexBytes());
        Assert.Equal(3, h.TmdbHandler.Requests.Count);
        Assert.Contains("Run it again to continue", h.Out.ToString());
    }

    [Fact]
    public async Task ASecondRunPicksUpWhereTheFirstStoppedAndNeverAsksTwice()
    {
        await using var world = await BackfillWorld.World(films: 4, series: 2);
        var asked = new List<string>();

        for (var pass = 0; pass < 3; pass++)
        {
            using var h = Harness(world, budget: 2);
            await h.RunAsync();
            asked.AddRange(h.TmdbHandler.Requests.Select(r => r.RequestUri!.AbsolutePath));
        }

        Assert.Equal(6, asked.Count);
        Assert.Equal(6, asked.Distinct().Count());
        Assert.Equal(4, await world.FilmPayloadsWithACertificationAsync());
        Assert.Equal(2, await world.SeriesPayloadsWithACertificationAsync());
    }

    // ---- a failure part-way ---------------------------------------------------------------------------

    /// <remarks>
    /// The films are answered and then the series' RECORD is the wrong shape (a typed member, not its content_ratings block,
    /// which is skipped and counted instead), so the pass fails AFTER filling payloads.
    /// "Nothing was written." is true of an ordinary run's failures and false here: the owner would read it as his
    /// ~1,600 requests being lost and start again.
    /// </remarks>
    [Fact]
    public async Task APassThatFailsPartWayKeepsWhatItFilledAndSaysSo()
    {
        await using var world = await BackfillWorld.World(films: 2, series: 1);
        var before = world.IndexBytes();
        using var h = Harness(world, budget: 0);
        h.Tmdb = req => req.RequestUri!.AbsolutePath.StartsWith("/3/tv/", StringComparison.Ordinal)
            ? TestPipeline.Json("""{"id":5000,"name":"S","overview":"x","poster_path":"/s.jpg","first_air_date":"2010-01-01","in_production":false,"number_of_seasons":"three"}""")
            : Answer(req);

        var result = await h.RunAsync();

        Assert.Equal(1, result.ExitCode);
        Assert.Equal(2, await world.FilmPayloadsWithACertificationAsync());      // saved before the failure
        Assert.Equal(0, await world.SeriesPayloadsWithACertificationAsync());
        Assert.Equal(before, world.IndexBytes());
        Assert.Contains("already filled are saved", h.Err.ToString());
        Assert.Contains("resumes from where it stopped", h.Err.ToString());
        Assert.DoesNotContain("Nothing was written", h.Err.ToString());

        // And it is true: the next pass asks only about the series, not the two films again.
        var next = await world.RunAsync();
        Assert.Equal(1, next.Checked);
        Assert.Empty(world.RequestedIds);
    }

    // ---- the options ----------------------------------------------------------------------------------

    private static EnrichOptions Load(string[] args, params (string Key, string Value)[] env)
        => EnrichOptions.Load(args, env.ToDictionary(e => e.Key, e => e.Value));

    [Fact]
    public void TheSwitchAndTheVariableBothTurnItOnAndItIsOffOtherwise()
    {
        Assert.False(Load([]).BackfillRatings);
        Assert.True(Load(["--backfill-ratings"]).BackfillRatings);
        Assert.True(Load(["--backfill-ratings=true"]).BackfillRatings);
        Assert.False(Load(["--backfill-ratings=false"]).BackfillRatings);
        Assert.True(Load([], ("BACKFILL_RATINGS", "true")).BackfillRatings);
    }

    /// <remarks>Unlike --force-refresh, the budget is the point: no guard, and any figure including 0 (unlimited) is accepted.</remarks>
    [Theory]
    [InlineData("0")]
    [InlineData("40")]
    [InlineData("1600")]
    public void ItIsAllowedUnderABudget(string budget)
        => Assert.True(Load(["--backfill-ratings", "--max-requests", budget]).BackfillRatings);

    [Fact]
    public void ItIsRefusedTogetherWithForceRefreshWhateverTheBudget()
    {
        var withBudget = Assert.Throws<ArgumentException>(() => Load(["--backfill-ratings", "--force-refresh", "--max-requests", "0"]));
        Assert.Contains("--backfill-ratings", withBudget.Message);
        Assert.Contains("--force-refresh", withBudget.Message);

        Assert.Throws<ArgumentException>(() => Load(["--backfill-ratings"], ("FORCE_REFRESH", "true"), ("MAX_REQUESTS_PER_RUN", "0")));
    }

    [Theory]
    [InlineData("--fixtures")]
    [InlineData("--print-keys")]
    public void ItIsRefusedTogetherWithARunThatMayNotMakeARequest(string other)
        => Assert.Throws<ArgumentException>(() => Load(["--backfill-ratings", other]));

    [Fact]
    public void ANonsenseValueIsRefusedRatherThanGuessedAt()
        => Assert.Throws<ArgumentException>(() => Load(["--backfill-ratings=maybe"]));
}
