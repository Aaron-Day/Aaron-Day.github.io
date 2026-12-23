using System.Net;
using MovieLibrary.Core.Throttling;
using MovieLibrary.Enrich.Tmdb;

namespace MovieLibrary.Core.Tests;

/// <summary>
/// A content-rating block TMDB sends in a shape the parser does not read is additive data, like a cast member: the title
/// is left never checked (a null lookup, never checked-none), the client counts it, and the run carries on. The record
/// parses around it (<c>genres</c>) are load-bearing and still throw, which the second half of this file pins.
/// </summary>
public class TmdbClientSkippedCertificationTests
{
    private static readonly DateTimeOffset T0 = new(2026, 11, 2, 10, 0, 0, TimeSpan.Zero);

    private static TmdbClient Client(string body)
    {
        var handler = new StubHandler(_ => new HttpResponseMessage(HttpStatusCode.OK)
            { Content = new StringContent(body, System.Text.Encoding.UTF8, "application/json") });
        var http = new HttpClient(handler) { BaseAddress = new Uri("https://api.themoviedb.org/") };
        return new TmdbClient(http, "eyJ.stub.token", new SlidingWindowRateLimiter(100_000, TimeSpan.FromSeconds(1)),
                              new RequestBudget(0), () => T0);
    }

    private static string Film(string releaseDates, string genres = """[{"id":80,"name":"Crime"}]""")
        => $$"""{"id":275,"title":"Fargo","genres":{{genres}},"release_dates":{{releaseDates}}}""";

    private static string Series(string ratings, string seasons = "5")
        => $$"""{"id":456,"name":"Alias","number_of_seasons":{{seasons}},"content_ratings":{{ratings}}}""";

    [Fact]
    public async Task AHealthyRunCountsNothing()
    {
        var c = Client(Film("""{"results":[{"iso_3166_1":"US","release_dates":[{"certification":"R"}]}]}"""));

        var film = await c.GetMovieWithCreditsAsync(275, 4, CancellationToken.None);

        Assert.Equal("R", film!.Certification!.Value);
        Assert.Equal(0, c.CertificationsSkipped);
    }

    [Theory]
    [InlineData("""{"results":5}""")]
    [InlineData("""{"results":[{"iso_3166_1":"US","release_dates":[{"certification":7}]}]}""")]
    [InlineData("[]")]
    [InlineData("null")]
    public async Task AMalformedReleaseDatesBlockGivesANullLookupAndCountsOne(string block)
    {
        var c = Client(Film(block));

        var film = await c.GetMovieWithCreditsAsync(275, 4, CancellationToken.None);

        Assert.NotNull(film);                    // the film is still read
        Assert.Equal("Fargo", film.Movie.Title);
        Assert.Null(film.Certification);         // NEVER CHECKED: not a lookup whose Value is null
        Assert.Equal(1, c.CertificationsSkipped);
    }

    [Fact]
    public async Task ACheckedNoneBlockIsALookupAndCountsNothing()
    {
        var c = Client(Film("""{"results":[]}"""));

        var film = await c.GetMovieWithCreditsAsync(275, 4, CancellationToken.None);

        Assert.NotNull(film!.Certification);     // checked, none: the other fact, and terminal
        Assert.Null(film.Certification.Value);
        Assert.Equal(0, c.CertificationsSkipped);
    }

    [Fact]
    public async Task AGenresFaultStillThrowsEvenWhenTheReleaseDatesAreAlsoMalformed()
    {
        var c = Client(Film("""{"results":5}""", genres: "\"crime\""));

        await AssertThrowsFast.Async<TmdbShapeException>(() => c.GetMovieWithCreditsAsync(275, 4, CancellationToken.None));

        Assert.Equal(0, c.CertificationsSkipped);   // the record parse threw first; the block was never reached
    }

    [Theory]
    [InlineData("""{"results":"none"}""")]
    [InlineData("""{"results":[{"iso_3166_1":"US","rating":{}}]}""")]
    [InlineData("3")]
    public async Task AMalformedContentRatingsBlockGivesANullRatingAndCountsOne(string block)
    {
        var c = Client(Series(block));

        var (series, rating) = await c.GetSeriesWithRatingAsync(456, CancellationToken.None);

        Assert.Equal("Alias", series!.Name);
        Assert.Null(rating);
        Assert.Equal(1, c.CertificationsSkipped);
    }

    [Fact]
    public async Task AFaultInTheSeriesRecordStillThrows()
    {
        var c = Client(Series("""{"results":5}""", seasons: "\"five\""));

        await AssertThrowsFast.Async<TmdbShapeException>(() => c.GetSeriesWithRatingAsync(456, CancellationToken.None));

        Assert.Equal(0, c.CertificationsSkipped);
    }

    [Fact]
    public async Task TheCountAddsUpAcrossRequests()
    {
        var c = Client(Film("""{"results":5}"""));

        await c.GetMovieWithCreditsAsync(275, 4, CancellationToken.None);
        await c.GetMovieWithCreditsAsync(275, 4, CancellationToken.None);

        Assert.Equal(2, c.CertificationsSkipped);
    }
}
