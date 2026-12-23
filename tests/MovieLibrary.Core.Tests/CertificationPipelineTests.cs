using MovieLibrary.Core.Caching;
using MovieLibrary.Core.Identity;
using MovieLibrary.Core.Models;
using MovieLibrary.Core.Text;
using MovieLibrary.Core.Tmdb;
using MovieLibrary.Enrich.Pipeline;
using MovieLibrary.Enrich.Store;

namespace MovieLibrary.Core.Tests;

/// <summary>
/// The fetched certification, driven through both pipelines to the published record and the stored payload.
/// Every case that asserts an ABSENCE has a sibling that asserts a real value survives the same path: an
/// absence test alone passes for a pipeline that drops the value on the floor.
/// </summary>
public class CertificationPipelineTests
{
    private static readonly SheetRow Fargo =
        new("Fargo", "1:38:00", "Joel Coen & Ethan Coen", "Blu-ray 2019", "Drama", "");

    private static string FargoKey => IdentityKey.ForFilm(TitleNormalizer.Normalize("Fargo"), 98,
        TitleNormalizer.NormalizeDirectors("Joel Coen & Ethan Coen"));

    private const string Details =
        """{"id":275,"title":"Fargo","overview":"Fresh","runtime":98,"release_date":"1996-03-08","vote_average":7.5,"poster_path":"/p.jpg","genres":[{"id":80,"name":"Crime"}],""";

    private const string Credits = """ "credits":{"cast":[{"name":"Frances McDormand","character":"Marge","profile_path":"/fm.jpg","order":0}],"crew":[]}""";

    private static string Body(string? releaseDates)
        => Details + Credits + (releaseDates is null ? "}" : ",\"release_dates\":" + releaseDates + "}");

    private const string UsPg13 = """{"results":[{"iso_3166_1":"US","release_dates":[{"certification":"PG-13"}]}]}""";
    private const string NoUs = """{"results":[{"iso_3166_1":"GB","release_dates":[{"certification":"15"}]}]}""";

    private static TmdbMovie Bare() => new(275, "Fargo", "Old", null, 98, "1996-03-08", 7.5, "/old.jpg", null);

    private static async Task SeedAsync(TestPipeline.Harness h, StoredMovie payload)
    {
        h.Cache.Put(new CacheEntry(FargoKey, 275, 0.85, TestPipeline.Now, false, "fargo", 98));
        await h.Cache.WritePayloadAsync("movies/275.json", payload, CancellationToken.None);
    }

    private static TestPipeline.Harness Refreshing(string body)
        => TestPipeline.Create(0, req => req.RequestUri!.AbsolutePath == "/3/movie/275"
            ? TestPipeline.Json(body) : TestPipeline.NotFound());

    private static Task<StoredMovie?> Stored(TestPipeline.Harness h)
        => h.Cache.ReadPayloadAsync<StoredMovie>("movies/275.json", CancellationToken.None);

    // ---- films: a payload past its window is refetched, and the fetch carries the lookup ----

    [Fact]
    public async Task ARefreshedFilmWithAUsCertificationPublishesAndStoresIt()
    {
        var h = Refreshing(Body(UsPg13));
        await SeedAsync(h, new StoredMovie(TestPipeline.Now.AddDays(-200), Bare()));

        var result = await h.Pipeline.RunAsync([Fargo], BoundStore.Empty, CancellationToken.None);

        var r = Assert.Single(result.Records);
        Assert.Equal("PG-13", r.Cert);
        Assert.True(r.CertChecked);
        Assert.Equal("PG-13", (await Stored(h))!.Certification!.Value);
    }

    [Fact]
    public async Task ARefreshedFilmWithNoUsCertificationIsCheckedWithNoValue()
    {
        var h = Refreshing(Body(NoUs));
        await SeedAsync(h, new StoredMovie(TestPipeline.Now.AddDays(-200), Bare()));

        var result = await h.Pipeline.RunAsync([Fargo], BoundStore.Empty, CancellationToken.None);

        var r = Assert.Single(result.Records);
        Assert.Null(r.Cert);
        Assert.True(r.CertChecked);
        var lookup = (await Stored(h))!.Certification;
        Assert.NotNull(lookup);          // a lookup that ran, not an absent one
        Assert.Null(lookup.Value);
    }

    [Fact]
    public async Task ARefreshedFilmWhoseBodyHasNoReleaseDatesBlockIsNeverChecked()
    {
        var h = Refreshing(Body(null));
        await SeedAsync(h, new StoredMovie(TestPipeline.Now.AddDays(-200), Bare()));

        var result = await h.Pipeline.RunAsync([Fargo], BoundStore.Empty, CancellationToken.None);

        var r = Assert.Single(result.Records);
        Assert.Null(r.Cert);
        Assert.Null(r.CertChecked);
        Assert.Null((await Stored(h))!.Certification);
    }

    [Fact]
    public async Task ARefreshThatCarriesNoLookupKeepsTheOneTheReplacedPayloadHad()
    {
        var h = Refreshing(Body(null));
        await SeedAsync(h, new StoredMovie(TestPipeline.Now.AddDays(-200), Bare(), null, new CertificationLookup("R")));

        var result = await h.Pipeline.RunAsync([Fargo], BoundStore.Empty, CancellationToken.None);

        var r = Assert.Single(result.Records);
        Assert.Equal("R", r.Cert);
        Assert.True(r.CertChecked);
        Assert.Equal("R", (await Stored(h))!.Certification!.Value);
    }

    /// <summary>
    /// <b>The direction the other refresh tests cannot reach:</b> a fetched "asked, TMDB carries none" must REPLACE a
    /// stored rating. Those tests seed no stored lookup, so a stored "R" is never in play. The fallback is at the level of
    /// the LOOKUP (a null lookup falls back to the stored one; a lookup whose value is null does not), and a coalesce one
    /// level deeper, <c>fetched.Value ?? stored.Value</c>, would read "asked, none" as "nothing looked" and keep a stale
    /// rating for good. The two members are asserted together: <c>Cert == null</c> alone is also true of never-checked.
    /// </summary>
    [Fact]
    public async Task ARefreshedFilmTmdbNowCarriesNoUsCertificationForReplacesTheStoredRatingWithCheckedNone()
    {
        var h = Refreshing(Body(NoUs));
        await SeedAsync(h, new StoredMovie(TestPipeline.Now.AddDays(-200), Bare(), null, new CertificationLookup("R")));

        var r = Assert.Single((await h.Pipeline.RunAsync([Fargo], BoundStore.Empty, CancellationToken.None)).Records);

        Assert.Null(r.Cert);
        Assert.True(r.CertChecked);      // checked, none: NOT never-checked
        var lookup = (await Stored(h))!.Certification;
        Assert.NotNull(lookup);
        Assert.Null(lookup.Value);       // and the "R" did not leak through
    }

    // ---- films: a payload still inside its window is served as it stands ----

    [Fact]
    public async Task AFreshStoredCertificationIsPublishedWithNoRequest()
    {
        var h = TestPipeline.Create(0, _ => throw new Xunit.Sdk.XunitException("no request was expected"));
        await SeedAsync(h, new StoredMovie(TestPipeline.Now, Bare(), [], new CertificationLookup("PG-13")));

        var result = await h.Pipeline.RunAsync([Fargo], BoundStore.Empty, CancellationToken.None);

        var r = Assert.Single(result.Records);
        Assert.Equal("PG-13", r.Cert);
        Assert.True(r.CertChecked);
    }

    [Fact]
    public async Task AFreshStoredCheckedWithNoneStaysCheckedWithNone()
    {
        var h = TestPipeline.Create(0, _ => throw new Xunit.Sdk.XunitException("no request was expected"));
        await SeedAsync(h, new StoredMovie(TestPipeline.Now, Bare(), [], new CertificationLookup(null)));

        var r = Assert.Single((await h.Pipeline.RunAsync([Fargo], BoundStore.Empty, CancellationToken.None)).Records);

        Assert.Null(r.Cert);
        Assert.True(r.CertChecked);
    }

    [Fact]
    public async Task AFreshStoredPayloadNobodyLookedAtPublishesNeitherMember()
    {
        var h = TestPipeline.Create(0, _ => throw new Xunit.Sdk.XunitException("no request was expected"));
        await SeedAsync(h, new StoredMovie(TestPipeline.Now, Bare(), []));

        var r = Assert.Single((await h.Pipeline.RunAsync([Fargo], BoundStore.Empty, CancellationToken.None)).Records);

        Assert.Null(r.Cert);
        Assert.Null(r.CertChecked);
    }

    // ---- films: a search's details carry no release_dates and must not erase what is already stored ----

    [Fact]
    public async Task ASearchedFilmKeepsTheCertificationItsStoredPayloadAlreadyHad()
    {
        var routes = new Dictionary<string, string>
        {
            ["/3/search/movie"] = """{"results":[{"id":275,"title":"Fargo","release_date":"1996-03-08","popularity":30}]}""",
            ["/3/movie/275"] = Body(null),
            ["/3/movie/275/credits"] = """{"cast":[],"crew":[{"job":"Director","name":"Joel Coen"},{"job":"Director","name":"Ethan Coen"}]}""",
        };
        var h = TestPipeline.Create(0, req => routes.TryGetValue(req.RequestUri!.AbsolutePath, out var b)
            ? TestPipeline.Json(b) : TestPipeline.NotFound());
        // The payload exists but the INDEX does not, so the row is searched and the search's details are "fresh".
        await h.Cache.WritePayloadAsync("movies/275.json",
            new StoredMovie(TestPipeline.Now.AddDays(-1), Bare(), [], new CertificationLookup("R")), CancellationToken.None);

        var r = Assert.Single((await h.Pipeline.RunAsync([Fargo], BoundStore.Empty, CancellationToken.None)).Records);

        Assert.Equal("Fresh", (await Stored(h))!.Movie!.Overview); // the fresh details did replace the old ones
        Assert.Equal("R", r.Cert);
        Assert.True(r.CertChecked);
        Assert.Equal("R", (await Stored(h))!.Certification!.Value);
    }

    // ---- films: a SEARCH's candidate fetches carry release_dates, and only the winner's block is read ----

    private const string FargoCoens = """{"cast":[],"crew":[{"job":"Director","name":"Joel Coen"},{"job":"Director","name":"Ethan Coen"}]}""";

    /// <summary>
    /// A search that finds 275 (the Coens' Fargo, 98 minutes) and, when <paramref name="loserBlock"/> is given, a
    /// same-named 1:40 film 999 by someone else, whose <c>release_dates</c> is that text. The loser is fetched, which
    /// is what the test needs: an unfetched candidate proves nothing about whether its block is read.
    /// </summary>
    private static TestPipeline.Harness Searching(string? winnerBlock, string? loserBlock = null)
    {
        var routes = new Dictionary<string, string>
        {
            ["/3/search/movie"] = loserBlock is null
                ? """{"results":[{"id":275,"title":"Fargo","release_date":"1996-03-08","popularity":30}]}"""
                : """{"results":[{"id":275,"title":"Fargo","release_date":"1996-03-08","popularity":30},{"id":999,"title":"Fargo","release_date":"1996-01-01","popularity":10}]}""",
            ["/3/movie/275"] = Body(winnerBlock),
            ["/3/movie/275/credits"] = FargoCoens,
        };
        if (loserBlock is not null)
        {
            routes["/3/movie/999"] =
                """{"id":999,"title":"Fargo","runtime":120,"release_date":"1996-01-01","release_dates":""" + loserBlock + "}";
            routes["/3/movie/999/credits"] = """{"cast":[],"crew":[{"job":"Director","name":"Someone Else"}]}""";
        }
        return TestPipeline.Create(0, req => routes.TryGetValue(req.RequestUri!.AbsolutePath, out var b)
            ? TestPipeline.Json(b) : TestPipeline.NotFound());
    }

    private static bool Fetched(TestPipeline.Harness h, string path)
        => h.Handler.Requests.Any(r => r.RequestUri!.AbsolutePath == path);

    [Fact]
    public async Task AFilmMatchedBySearchCarriesItsCertificationIntoTheStoredPayloadAndTheRecord()
    {
        var h = Searching(UsPg13);

        var r = Assert.Single((await h.Pipeline.RunAsync([Fargo], BoundStore.Empty, CancellationToken.None)).Records);

        Assert.Equal(275, r.I);
        Assert.Equal("PG-13", r.Cert);
        Assert.True(r.CertChecked);
        Assert.Equal("PG-13", (await Stored(h))!.Certification!.Value);
    }

    [Fact]
    public async Task ACandidateFetchAppendsReleaseDatesAndSpendsNoExtraRequest()
    {
        var h = Searching(UsPg13);

        await h.Pipeline.RunAsync([Fargo], BoundStore.Empty, CancellationToken.None);

        var details = h.Handler.Requests.Where(r => r.RequestUri!.AbsolutePath == "/3/movie/275").ToList();
        Assert.Equal("?append_to_response=release_dates", Assert.Single(details).RequestUri!.Query);
        Assert.Equal(3, h.Handler.Requests.Count); // search, details, credits: the block rode along free
    }

    [Fact]
    public async Task ASearchThatFindsAFilmTmdbCarriesNoCertificationForIsCheckedWithNone_NotNeverChecked()
    {
        var h = Searching(NoUs);

        var r = Assert.Single((await h.Pipeline.RunAsync([Fargo], BoundStore.Empty, CancellationToken.None)).Records);

        Assert.Equal(275, r.I);
        Assert.Null(r.Cert);
        Assert.True(r.CertChecked);
        var lookup = (await Stored(h))!.Certification;
        Assert.NotNull(lookup);          // a lookup that ran: not the absent one the backfill would pay for again
        Assert.Null(lookup.Value);
    }

    [Fact]
    public async Task ASearchWhoseBodyHasNoReleaseDatesBlockAtAllIsStillNeverChecked()
    {
        var h = Searching(null);

        var r = Assert.Single((await h.Pipeline.RunAsync([Fargo], BoundStore.Empty, CancellationToken.None)).Records);

        Assert.Equal(275, r.I);
        Assert.Null(r.Cert);
        Assert.Null(r.CertChecked);
        Assert.Null((await Stored(h))!.Certification);
    }

    /// <summary>
    /// THE CRUX. A film that is not in the library has a block TMDB mangled; it loses the match; the run must not
    /// care. Only the winner's block is read, so only the winner's can stop a run. The cases are the kinds the parser
    /// refuses with a shape fault, plus a block that is not even an object.
    /// </summary>
    [Theory]
    [InlineData("""{"results":5}""")]
    [InlineData("""{"results":{}}""")]
    [InlineData("""{"results":[{"iso_3166_1":"US","release_dates":"R"}]}""")]
    [InlineData("""{"results":[{"iso_3166_1":"US","release_dates":[{"certification":7}]}]}""")]
    [InlineData("""{"results":[{"iso_3166_1":"US","release_dates":[{"certification":{}}]}]}""")]
    [InlineData("5")]
    [InlineData("null")]
    public async Task AMalformedBlockOnACandidateThatLosesDoesNotHaltTheRunAndTheWinnersRatingComesThrough(string loserBlock)
    {
        var h = Searching(UsPg13, loserBlock);

        var r = Assert.Single((await h.Pipeline.RunAsync([Fargo], BoundStore.Empty, CancellationToken.None)).Records);

        Assert.True(Fetched(h, "/3/movie/999"), "the loser was never fetched, so this proves nothing about it");
        Assert.Equal(275, r.I);
        Assert.Equal("PG-13", r.Cert);
        Assert.True(r.CertChecked);
        Assert.Equal("PG-13", (await Stored(h))!.Certification!.Value);
        Assert.Equal(0, h.Tmdb.CertificationsSkipped);   // never read, so never counted either
    }

    /// <summary>
    /// The winner's own malformed block is skipped, not a halt: the title is NEVER CHECKED (no lookup, so the backfill asks
    /// again) and the count reads 1. Asserted apart from checked-none, whose lookup exists and is terminal.
    /// </summary>
    [Theory]
    [InlineData("""{"results":5}""")]
    [InlineData("""{"results":[{"iso_3166_1":"US","release_dates":"R"}]}""")]
    [InlineData("""{"results":[{"iso_3166_1":"US","release_dates":[{"certification":7}]}]}""")]
    [InlineData("""{"results":[{"iso_3166_1":"US","release_dates":[{"certification":true}]}]}""")]
    [InlineData("5")]
    [InlineData("\"R\"")]
    [InlineData("null")]
    [InlineData("[]")]
    [InlineData("true")]
    public async Task AMalformedBlockOnTheWinnerIsNeverCheckedCountedAndDoesNotHaltTheRun(string winnerBlock)
    {
        var h = Searching(winnerBlock, UsPg13.Replace("PG-13", "R"));

        var r = Assert.Single((await h.Pipeline.RunAsync([Fargo], BoundStore.Empty, CancellationToken.None)).Records);

        Assert.Equal(275, r.I);                         // the run completed and the film is matched
        Assert.Null(r.Cert);                            // not the loser's "R"
        Assert.Null(r.CertChecked);                     // NEVER CHECKED, not checked-none (which would be true here)
        Assert.Null((await Stored(h))!.Certification);  // no lookup stored at all
        Assert.Equal(1, h.Tmdb.CertificationsSkipped);
    }

    private static string WithBadGenres(string body)
        => body.Replace("\"genres\":[{\"id\":80,\"name\":\"Crime\"}]", "\"genres\":\"crime\"");

    /// <summary>
    /// THE ASSERTION THAT PROVES THE CATCH IS NARROW. A <c>genres</c> fault on the very same fetch still halts the run:
    /// a catch around the whole method body would swallow it and every other test here would still pass.
    /// </summary>
    [Fact]
    public async Task AGenresFaultOnTheWinnerStillHaltsTheRun()
    {
        var bad = WithBadGenres(Body(UsPg13));
        Assert.NotEqual(Body(UsPg13), bad);   // the substitution happened
        var routes = new Dictionary<string, string>
        {
            ["/3/search/movie"] = """{"results":[{"id":275,"title":"Fargo","release_date":"1996-03-08","popularity":30}]}""",
            ["/3/movie/275"] = bad,
            ["/3/movie/275/credits"] = FargoCoens,
        };
        var h = TestPipeline.Create(0, req => routes.TryGetValue(req.RequestUri!.AbsolutePath, out var b)
            ? TestPipeline.Json(b) : TestPipeline.NotFound());

        var ex = await Assert.ThrowsAsync<MovieLibrary.Enrich.Tmdb.TmdbShapeException>(
            () => h.Pipeline.RunAsync([Fargo], BoundStore.Empty, CancellationToken.None));

        Assert.Contains("3/movie/275", ex.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task AMalformedBlockOnTheRefreshPathIsCountedAndKeepsTheStoredRating()
    {
        var h = Refreshing(Body("""{"results":5}"""));
        await SeedAsync(h, new StoredMovie(TestPipeline.Now.AddDays(-200), Bare(), null, new CertificationLookup("R")));

        var r = Assert.Single((await h.Pipeline.RunAsync([Fargo], BoundStore.Empty, CancellationToken.None)).Records);

        Assert.Equal(1, h.Tmdb.CertificationsSkipped);
        Assert.Equal("Fresh", (await Stored(h))!.Movie!.Overview);         // the refresh itself was kept
        Assert.Equal("R", r.Cert);                                         // a null lookup falls back to what was stored
    }

    [Fact]
    public async Task AMalformedBlockOnTheRefreshPathOfAnUnratedFilmIsNeverCheckedNotCheckedNone()
    {
        var h = Refreshing(Body("""{"results":5}"""));
        await SeedAsync(h, new StoredMovie(TestPipeline.Now.AddDays(-200), Bare()));

        var r = Assert.Single((await h.Pipeline.RunAsync([Fargo], BoundStore.Empty, CancellationToken.None)).Records);

        Assert.Null(r.Cert);
        Assert.Null(r.CertChecked);
        Assert.Null((await Stored(h))!.Certification);
        Assert.Equal(1, h.Tmdb.CertificationsSkipped);
    }

    [Fact]
    public async Task AGenresFaultOnTheRefreshPathStillHaltsTheRun()
    {
        var bad = WithBadGenres(Body(UsPg13));
        Assert.NotEqual(Body(UsPg13), bad);
        var h = Refreshing(bad);
        await SeedAsync(h, new StoredMovie(TestPipeline.Now.AddDays(-200), Bare()));

        await Assert.ThrowsAsync<MovieLibrary.Enrich.Tmdb.TmdbShapeException>(
            () => h.Pipeline.RunAsync([Fargo], BoundStore.Empty, CancellationToken.None));
    }

    [Fact]
    public async Task AReSearchOfAFilmTheBackfillRecordedDoesNotEraseItsLookupWhenTheSearchCarriesNoBlock()
    {
        var h = Searching(null);
        await h.Cache.WritePayloadAsync("movies/275.json",
            new StoredMovie(TestPipeline.Now.AddDays(-1), Bare(), [], new CertificationLookup("R")), CancellationToken.None);

        var r = Assert.Single((await h.Pipeline.RunAsync([Fargo], BoundStore.Empty, CancellationToken.None)).Records);

        Assert.Equal("R", r.Cert);
        Assert.True(r.CertChecked);
        Assert.Equal("R", (await Stored(h))!.Certification!.Value);
    }

    /// <summary>
    /// A block that arrived with no US entry is a definite fresh observation (the same endpoint and block the refresh path
    /// reads), not a gap, so it replaces a stored "R". The two members are asserted TOGETHER: <c>Cert == null</c> alone
    /// is also true of never-checked, which is the opposite state.
    /// </summary>
    [Fact]
    public async Task AReSearchWhoseBlockHasNoUsEntryReplacesAStoredRatingWithCheckedNone()
    {
        var h = Searching(NoUs);
        await h.Cache.WritePayloadAsync("movies/275.json",
            new StoredMovie(TestPipeline.Now.AddDays(-1), Bare(), [], new CertificationLookup("R")), CancellationToken.None);

        var r = Assert.Single((await h.Pipeline.RunAsync([Fargo], BoundStore.Empty, CancellationToken.None)).Records);

        Assert.Null(r.Cert);
        Assert.True(r.CertChecked);      // checked, none: NOT never-checked
        var lookup = (await Stored(h))!.Certification;
        Assert.NotNull(lookup);
        Assert.Null(lookup.Value);       // and the "R" did not leak through
    }

    [Fact]
    public async Task AReSearchThatCarriesALookupReplacesTheStoredOneWithTheFetchedValue()
    {
        var h = Searching(UsPg13);
        await h.Cache.WritePayloadAsync("movies/275.json",
            new StoredMovie(TestPipeline.Now.AddDays(-1), Bare(), [], new CertificationLookup("R")), CancellationToken.None);

        var r = Assert.Single((await h.Pipeline.RunAsync([Fargo], BoundStore.Empty, CancellationToken.None)).Records);

        Assert.Equal("PG-13", r.Cert);
        Assert.Equal("PG-13", (await Stored(h))!.Certification!.Value);
    }

    // ---- series ----

    private const string Rated = """{"results":[{"iso_3166_1":"US","rating":"TV-MA"}]}""";
    private const string Unrated = """{"results":[{"iso_3166_1":"GB","rating":"18"}]}""";

    private static readonly SheetRow Alias = new("Pilot", "44:00:00", "", "Alias: The Complete Series", "Drama", "Alias");

    private static TestPipeline.TvHarness Tv(string? ratings, Func<DateTimeOffset>? clock = null, TestPipeline.TvHarness? share = null)
        => TestPipeline.CreateTv(0, new FakeTv
        {
            AnyQuery = new FakeShow(456, "Alias", [new FakeSeason(1, ["Pilot"])]) { ContentRatingsJson = ratings }
        }.Respond, clock, share);

    private static Task<StoredSeries?> StoredSeriesOf(TestPipeline.TvHarness h)
        => h.Cache.ReadPayloadAsync<StoredSeries>("tv/456/series.json", CancellationToken.None);

    [Fact]
    public async Task ASearchedSeriesWithAUsRatingPublishesAndStoresIt()
    {
        var h = Tv(Rated);

        var show = Assert.Single((await h.Pipeline.RunAsync([Alias], BoundStore.Empty, CancellationToken.None)).Shows);

        Assert.Equal("TV-MA", show.Cert);
        Assert.True(show.CertChecked);
        Assert.Equal("TV-MA", (await StoredSeriesOf(h))!.Certification!.Value);
    }

    [Fact]
    public async Task ASearchedSeriesTmdbRatesNowhereInTheUsIsCheckedWithNoValue()
    {
        var h = Tv(Unrated);

        var show = Assert.Single((await h.Pipeline.RunAsync([Alias], BoundStore.Empty, CancellationToken.None)).Shows);

        Assert.Null(show.Cert);
        Assert.True(show.CertChecked);
        var lookup = (await StoredSeriesOf(h))!.Certification;
        Assert.NotNull(lookup);
        Assert.Null(lookup.Value);
    }

    [Fact]
    public async Task ASeriesBodyWithNoContentRatingsBlockIsNeverChecked()
    {
        var h = Tv(null);

        var show = Assert.Single((await h.Pipeline.RunAsync([Alias], BoundStore.Empty, CancellationToken.None)).Shows);

        Assert.Null(show.Cert);
        Assert.Null(show.CertChecked);
        Assert.Null((await StoredSeriesOf(h))!.Certification);
    }

    [Theory]
    [InlineData("""{"results":5}""")]
    [InlineData("""{"results":[{"iso_3166_1":"US","rating":7}]}""")]
    [InlineData("5")]
    [InlineData("null")]
    [InlineData("[]")]
    public async Task AMalformedContentRatingsBlockLeavesTheSeriesNeverCheckedAndCountedAndDoesNotHaltTheRun(string block)
    {
        var h = Tv(block);

        var show = Assert.Single((await h.Pipeline.RunAsync([Alias], BoundStore.Empty, CancellationToken.None)).Shows);

        Assert.Equal("Alias", show.T);                              // the run completed and published the series
        Assert.Null(show.Cert);
        Assert.Null(show.CertChecked);                              // never checked, not checked-none
        Assert.Null((await StoredSeriesOf(h))!.Certification);      // no lookup stored at all
        Assert.Equal(1, h.Tmdb.CertificationsSkipped);
    }

    /// <summary>The series twin of the narrowness test: a fault in the series record itself still halts.</summary>
    [Fact]
    public async Task AFaultInTheSeriesRecordItselfStillHaltsTheRun()
    {
        var h = TestPipeline.CreateTv(0, req => req.RequestUri!.AbsolutePath switch
        {
            "/3/search/tv" => TestPipeline.Json("""{"results":[{"id":456,"name":"Alias"}]}"""),
            "/3/tv/456" => TestPipeline.Json("""{"id":456,"name":"Alias","number_of_seasons":"three","content_ratings":{"results":[]}}"""),
            _ => TestPipeline.NotFound(),
        });

        await Assert.ThrowsAsync<MovieLibrary.Enrich.Tmdb.TmdbShapeException>(
            () => h.Pipeline.RunAsync([Alias], BoundStore.Empty, CancellationToken.None));
    }

    [Fact]
    public async Task AWarmSeriesRunPublishesTheStoredRatingWithNoRequestAtAll()
    {
        var cold = Tv(Rated);
        await cold.Pipeline.RunAsync([Alias], BoundStore.Empty, CancellationToken.None);

        var warm = TestPipeline.CreateTv(0, _ => throw new Xunit.Sdk.XunitException("no request was expected"), shareCacheWith: cold);
        var show = Assert.Single((await warm.Pipeline.RunAsync([Alias], BoundStore.Empty, CancellationToken.None)).Shows);

        Assert.Equal("TV-MA", show.Cert);
        Assert.True(show.CertChecked);
    }

    [Fact]
    public async Task AnAgedSeriesRefreshThatCarriesNoRatingKeepsTheStoredOne()
    {
        var cold = Tv(Rated);
        await cold.Pipeline.RunAsync([Alias], BoundStore.Empty, CancellationToken.None);

        var later = Tv(null, () => TestPipeline.Now.AddDays(200), cold);
        var show = Assert.Single((await later.Pipeline.RunAsync([Alias], BoundStore.Empty, CancellationToken.None)).Shows);

        Assert.NotEmpty(later.Handler.Requests);                  // it really did refetch
        Assert.Equal("TV-MA", show.Cert);
        Assert.True(show.CertChecked);
    }

    /// <remarks>
    /// The series twins of the film test above, one per site that coalesces (the searched refresh and the forced-id
    /// refresh). A fetched block with no US entry is "asked, none" and replaces a stored "TV-MA"; only an absent block
    /// (the tests above) falls back to it.
    /// </remarks>
    [Fact]
    public async Task AnAgedSeriesTmdbNowRatesNowhereInTheUsForReplacesTheStoredRatingWithCheckedNone()
    {
        var cold = Tv(Rated);
        await cold.Pipeline.RunAsync([Alias], BoundStore.Empty, CancellationToken.None);

        var later = Tv(Unrated, () => TestPipeline.Now.AddDays(200), cold);
        var show = Assert.Single((await later.Pipeline.RunAsync([Alias], BoundStore.Empty, CancellationToken.None)).Shows);

        Assert.NotEmpty(later.Handler.Requests);                  // it really did refetch
        Assert.Null(show.Cert);
        Assert.True(show.CertChecked);
        var lookup = (await StoredSeriesOf(later))!.Certification;
        Assert.NotNull(lookup);
        Assert.Null(lookup.Value);
    }

    [Fact]
    public async Task AnAgedForcedSeriesTmdbNowRatesNowhereInTheUsForReplacesTheStoredRatingWithCheckedNone()
    {
        var cold = Tv(Rated);
        await cold.Pipeline.RunAsync([Alias], TestStore.ForcingSeries(("Alias", 456)), CancellationToken.None);

        var later = Tv(Unrated, () => TestPipeline.Now.AddDays(200), cold);
        var show = Assert.Single((await later.Pipeline
            .RunAsync([Alias], TestStore.ForcingSeries(("Alias", 456)), CancellationToken.None)).Shows);

        Assert.NotEmpty(later.Handler.Requests);
        Assert.Null(show.Cert);
        Assert.True(show.CertChecked);
        var lookup = (await StoredSeriesOf(later))!.Certification;
        Assert.NotNull(lookup);
        Assert.Null(lookup.Value);
    }

    [Fact]
    public async Task ASeriesTheStoreForcesAnIdForPublishesItsRatingToo()
    {
        var h = Tv(Rated);

        var show = Assert.Single((await h.Pipeline
            .RunAsync([Alias], TestStore.ForcingSeries(("Alias", 456)), CancellationToken.None)).Shows);

        Assert.Equal("TV-MA", show.Cert);
        Assert.True(show.CertChecked);
        Assert.Equal("TV-MA", (await StoredSeriesOf(h))!.Certification!.Value);
    }

    [Fact]
    public async Task AForcedSeriesServedFromItsFreshPayloadPublishesTheStoredRatingWithNoRequest()
    {
        var cold = Tv(Rated);
        await cold.Pipeline.RunAsync([Alias], TestStore.ForcingSeries(("Alias", 456)), CancellationToken.None);

        var warm = TestPipeline.CreateTv(0, _ => throw new Xunit.Sdk.XunitException("no request was expected"), shareCacheWith: cold);
        var show = Assert.Single((await warm.Pipeline
            .RunAsync([Alias], TestStore.ForcingSeries(("Alias", 456)), CancellationToken.None)).Shows);

        Assert.Equal("TV-MA", show.Cert);
        Assert.True(show.CertChecked);
    }

    [Fact]
    public async Task AnAgedForcedSeriesRefreshThatCarriesNoRatingKeepsTheStoredOne()
    {
        var cold = Tv(Rated);
        await cold.Pipeline.RunAsync([Alias], TestStore.ForcingSeries(("Alias", 456)), CancellationToken.None);

        var later = Tv(null, () => TestPipeline.Now.AddDays(200), cold);
        var show = Assert.Single((await later.Pipeline
            .RunAsync([Alias], TestStore.ForcingSeries(("Alias", 456)), CancellationToken.None)).Shows);

        Assert.NotEmpty(later.Handler.Requests);
        Assert.Equal("TV-MA", show.Cert);
        Assert.True(show.CertChecked);
        Assert.Equal("TV-MA", (await StoredSeriesOf(later))!.Certification!.Value);
    }

    [Fact]
    public async Task AnAgedSeriesTmdbCannotBeAskedAboutStillPublishesItsStoredRating()
    {
        var cold = Tv(Rated);
        await cold.Pipeline.RunAsync([Alias], BoundStore.Empty, CancellationToken.None);
        // Age the PAYLOAD only: the index entry stays fresh, so the aged copy is what the fallback serves.
        var kept = (await StoredSeriesOf(cold))!;
        await cold.Cache.WritePayloadAsync("tv/456/series.json",
            kept with { FetchedUtc = TestPipeline.Now.AddDays(-200) }, CancellationToken.None);

        var down = TestPipeline.CreateTv(0, _ => TestPipeline.NotFound(), shareCacheWith: cold);
        var show = Assert.Single((await down.Pipeline.RunAsync([Alias], BoundStore.Empty, CancellationToken.None)).Shows);

        Assert.NotEmpty(down.Handler.Requests);                    // it did try, and TMDB had nothing
        Assert.Equal("TV-MA", show.Cert);
        Assert.True(show.CertChecked);
    }

    [Fact]
    public async Task AnAgedForcedSeriesTmdbCannotBeAskedAboutStillPublishesItsStoredRating()
    {
        var cold = Tv(Rated);
        await cold.Pipeline.RunAsync([Alias], TestStore.ForcingSeries(("Alias", 456)), CancellationToken.None);

        var down = TestPipeline.CreateTv(0, _ => TestPipeline.NotFound(), () => TestPipeline.Now.AddDays(200), cold);
        var show = Assert.Single((await down.Pipeline
            .RunAsync([Alias], TestStore.ForcingSeries(("Alias", 456)), CancellationToken.None)).Shows);

        Assert.NotEmpty(down.Handler.Requests);                    // it did try, and TMDB had nothing
        Assert.Equal("TV-MA", show.Cert);
        Assert.True(show.CertChecked);
    }
}
