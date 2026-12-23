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
