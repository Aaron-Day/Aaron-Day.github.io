using System.Net;
using System.Text.Json;
using MovieLibrary.Core.Caching;
using MovieLibrary.Core.Models;
using MovieLibrary.Core.Throttling;
using MovieLibrary.Enrich.Tmdb;

namespace MovieLibrary.Core.Tests;

public class CertificationTests
{
    /// <remarks>
    /// The ORDER is the assertion, not the membership. A certification scale is a relationship between
    /// the options and their sequence is the only place it can live, so a vocabulary that is sorted
    /// rather than declared would pass a set comparison and still read "NC-17, PG, PG-13, R" on screen.
    /// </remarks>
    [Fact]
    public void TheVocabulariesAreInScaleOrderAndNotSorted()
    {
        Assert.Equal(["G", "PG", "PG-13", "R", "NC-17"], Certifications.Films);
        Assert.Equal(["TV-Y", "TV-Y7", "TV-G", "TV-PG", "TV-14", "TV-MA"], Certifications.Series);

        Assert.NotEqual([.. Certifications.Films.Order(StringComparer.Ordinal)], Certifications.Films);
    }

    /// <remarks>
    /// A payload written before this feature carries no certification member at all, and that ABSENCE is
    /// the never-checked state rather than a gap needing a migration. This is the assertion that lets the
    /// backfill tell the two absences apart, so it is also what makes it resumable.
    /// </remarks>
    [Fact]
    public void APayloadWrittenBeforeThisFeatureReadsAsNeverChecked()
    {
        const string old = """{"fetchedUtc":"2026-11-03T02:17:02+00:00","movie":null,"cast":[]}""";

        var read = JsonSerializer.Deserialize<StoredMovie>(old, CachePayload.Options);

        Assert.NotNull(read);
        Assert.Null(read.Certification);
    }

    /// <summary>
    /// "Checked, TMDB carries none" and "never checked" are different states, and this pins them in the
    /// BYTES as well as in the objects.
    /// </summary>
    /// <remarks>
    /// <para>
    /// <b>Why the wire text is asserted and not only the round-trip.</b> The object-level distinction
    /// SURVIVES a change to the cache's bytes: if <c>CachePayload.Options</c> were to omit nulls, a
    /// checked-none lookup would be written as <c>{}</c>, which still deserializes to a non-null lookup
    /// with a null <c>Value</c>, so a round-trip alone stays green while tracked <c>enrich-cache/</c>
    /// payloads change on disk. The text assertions are what catch that.
    /// </para>
    /// <para>
    /// <b>Not every payload, and the difference was measured, not assumed.</b> On 2026-12-22, 570 of the
    /// 1,474 tracked movie payloads held at least one null and would shrink under omit-nulls; the other
    /// 904 held none and would be byte-identical. An earlier draft of this remark said they all change.
    /// That is wrong, and so is the usual reason given for it -- that TMDB's <c>tagline</c> and
    /// <c>belongs_to_collection</c> are routinely null. This file stores a TYPED PROJECTION
    /// (<see cref="StoredMovie"/> around <see cref="TmdbMovie"/>), not TMDB's raw body, so a field TMDB
    /// sent as null is frequently not a member here at all. The churn is real and large; it is not total.
    /// </para>
    /// <para>
    /// Both states are round-tripped, never-checked included, so that the final comparison is a
    /// deserialized absence against a deserialized lookup rather than a constructor default against the
    /// object just constructed.
    /// </para>
    /// </remarks>
    [Fact]
    public void CheckedWithNoValueIsNotTheSameStateAsNeverChecked()
    {
        var checkedNone = new StoredMovie(DateTimeOffset.UnixEpoch, null, [], new CertificationLookup(null));
        var neverChecked = new StoredMovie(DateTimeOffset.UnixEpoch, null, []);

        var checkedJson = JsonSerializer.Serialize(checkedNone, CachePayload.Options);
        var neverJson = JsonSerializer.Serialize(neverChecked, CachePayload.Options);

        Assert.DoesNotContain("\"certification\"", neverJson);
        Assert.Contains("\"certification\": {", checkedJson);
        Assert.Contains("\"value\": null", checkedJson);

        var checkedBack = JsonSerializer.Deserialize<StoredMovie>(checkedJson, CachePayload.Options);
        var neverBack = JsonSerializer.Deserialize<StoredMovie>(neverJson, CachePayload.Options);

        Assert.Null(neverBack!.Certification);
        Assert.NotNull(checkedBack!.Certification);
        Assert.Null(checkedBack.Certification!.Value);
    }

    [Theory]
    // A plain US certification among other countries.
    [InlineData("""{"results":[{"iso_3166_1":"GB","release_dates":[{"certification":"18"}]},{"iso_3166_1":"US","release_dates":[{"certification":"R"}]}]}""", "R")]
    // The US entry exists and its certification is empty -- checked, nothing there. NOT "".
    [InlineData("""{"results":[{"iso_3166_1":"US","release_dates":[{"certification":""}]}]}""", null)]
    // The US entry's first few release types carry nothing and a later one carries the rating.
    [InlineData("""{"results":[{"iso_3166_1":"US","release_dates":[{"certification":""},{"certification":"PG-13"}]}]}""", "PG-13")]
    // No US entry at all.
    [InlineData("""{"results":[{"iso_3166_1":"FR","release_dates":[{"certification":"12"}]}]}""", null)]
    // An empty results list.
    [InlineData("""{"results":[]}""", null)]
    // Whitespace is not a certification.
    [InlineData("""{"results":[{"iso_3166_1":"US","release_dates":[{"certification":"  "}]}]}""", null)]
    // JSON null is an absence, like a blank string, and the next entry is still read.
    [InlineData("""{"results":[{"iso_3166_1":"US","release_dates":[{"certification":null}]}]}""", null)]
    [InlineData("""{"results":[{"iso_3166_1":"US","release_dates":[{"certification":null},{"certification":"PG"}]}]}""", "PG")]
    // Padding around a real value is trimmed.
    [InlineData("""{"results":[{"iso_3166_1":"US","release_dates":[{"certification":" R "}]}]}""", "R")]
    // A token in neither vocabulary comes back EXACTLY as TMDB sent it: not upper-cased, not mapped, not dropped.
    [InlineData("""{"results":[{"iso_3166_1":"US","release_dates":[{"certification":"NR"}]}]}""", "NR")]
    [InlineData("""{"results":[{"iso_3166_1":"US","release_dates":[{"certification":"tv-ma"}]}]}""", "tv-ma")]
    [InlineData("""{"results":[{"iso_3166_1":"US","release_dates":[{"certification":"M/PG"}]}]}""", "M/PG")]
    public void AFilmsUsCertificationIsTheFirstNonEmptyOneOnTheUsEntry(string body, string? expected)
    {
        using var doc = JsonDocument.Parse(body);

        var found = TmdbClient.UsCertification(doc.RootElement, 550);

        Assert.Equal(expected, found.Value);
    }

    [Theory]
    [InlineData("""{"results":[{"iso_3166_1":"US","rating":"TV-MA"}]}""", "TV-MA")]
    [InlineData("""{"results":[{"iso_3166_1":"US","rating":""}]}""", null)]
    [InlineData("""{"results":[{"iso_3166_1":"US","rating":"  "}]}""", null)]
    // JSON null is an absence, like a blank string.
    [InlineData("""{"results":[{"iso_3166_1":"US","rating":null}]}""", null)]
    [InlineData("""{"results":[{"iso_3166_1":"US","rating":" TV-MA "}]}""", "TV-MA")]
    // A token in neither vocabulary comes back EXACTLY as TMDB sent it: not upper-cased, not mapped, not dropped.
    [InlineData("""{"results":[{"iso_3166_1":"US","rating":"NR"}]}""", "NR")]
    [InlineData("""{"results":[{"iso_3166_1":"US","rating":"tv-ma"}]}""", "tv-ma")]
    [InlineData("""{"results":[{"iso_3166_1":"US","rating":"M/PG"}]}""", "M/PG")]
    [InlineData("""{"results":[{"iso_3166_1":"JP","rating":"G"}]}""", null)]
    [InlineData("""{"results":[]}""", null)]
    public void ASeriesUsRatingIsTheUsEntrysRating(string body, string? expected)
    {
        using var doc = JsonDocument.Parse(body);

        var found = TmdbClient.UsRating(doc.RootElement, 1399);

        Assert.Equal(expected, found.Value);
    }

    /// <remarks>
    /// A wrong-shaped member is a changed response, not a title with no certification. Swallowing it into
    /// an absence would mark every title checked-with-nothing and the backfill would never ask again.
    /// </remarks>
    [Theory]
    [InlineData("""{"results":{"iso_3166_1":"US"}}""")]
    [InlineData("""{"results":[{"iso_3166_1":"US","release_dates":"R"}]}""")]
    // Present but neither a string nor JSON null: a changed response, never "checked, nothing". All three
    // non-string kinds the docs promise are covered, so a guard narrowed to one of them cannot survive.
    [InlineData("""{"results":[{"iso_3166_1":"US","release_dates":[{"certification":7}]}]}""")]
    [InlineData("""{"results":[{"iso_3166_1":"US","release_dates":[{"certification":true}]}]}""")]
    [InlineData("""{"results":[{"iso_3166_1":"US","release_dates":[{"certification":[]}]}]}""")]
    [InlineData("""{"results":[{"iso_3166_1":"US","release_dates":[{"certification":{}}]}]}""")]
    public void AWrongShapedReleaseDatesIsAResponseShapeFaultAndNotAnAbsence(string body)
    {
        using var doc = JsonDocument.Parse(body);

        Assert.Throws<TmdbShapeException>(() => TmdbClient.UsCertification(doc.RootElement, 550));
    }

    /// <remarks>
    /// The BLOCK's own kind, which is the container and not the settled certification-member rule. Anything but an
    /// object is a changed response, JSON null included (as for <c>credits</c> and <c>results</c>). The type is asserted
    /// exactly: <see cref="InvalidOperationException"/> also throws on these, and "it threw" would pass either way.
    /// </remarks>
    [Theory]
    [InlineData("5")]
    [InlineData("\"R\"")]
    [InlineData("null")]
    [InlineData("[]")]
    [InlineData("true")]
    public void AReleaseDatesBlockThatIsNotAnObjectIsAResponseShapeFault(string block)
    {
        using var doc = JsonDocument.Parse(block);

        var ex = Assert.Throws<TmdbShapeException>(() => TmdbClient.UsCertification(doc.RootElement, 550));

        Assert.Contains("3/movie/550 release_dates is", ex.Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("5")]
    [InlineData("\"R\"")]
    [InlineData("null")]
    [InlineData("[]")]
    [InlineData("true")]
    public void AContentRatingsBlockThatIsNotAnObjectIsAResponseShapeFault(string block)
    {
        using var doc = JsonDocument.Parse(block);

        var ex = Assert.Throws<TmdbShapeException>(() => TmdbClient.UsRating(doc.RootElement, 1399));

        Assert.Contains("3/tv/1399 content_ratings is", ex.Message, StringComparison.Ordinal);
    }

    /// <remarks>
    /// The series parser's own shape faults. Nothing else drives <c>UsRating</c>'s throws, and a changed
    /// <c>content_ratings</c> shape swallowed into an absence would mark every series checked-with-nothing.
    /// </remarks>
    [Theory]
    [InlineData("""{"results":{"iso_3166_1":"US"}}""")]
    // Every non-string kind the docs promise, not just a number: a guard narrowed to Number must fail here.
    [InlineData("""{"results":[{"iso_3166_1":"US","rating":7}]}""")]
    [InlineData("""{"results":[{"iso_3166_1":"US","rating":true}]}""")]
    [InlineData("""{"results":[{"iso_3166_1":"US","rating":[]}]}""")]
    [InlineData("""{"results":[{"iso_3166_1":"US","rating":{}}]}""")]
    public void AWrongShapedContentRatingsIsAResponseShapeFaultAndNotAnAbsence(string body)
    {
        using var doc = JsonDocument.Parse(body);

        Assert.Throws<TmdbShapeException>(() => TmdbClient.UsRating(doc.RootElement, 1399));
    }

    // ---- through the client, against a canned handler (never the network) ----

    /// <summary>Answers from a delegate and, like the real handler, honours the token it is handed.</summary>
    private sealed class Canned(Func<HttpRequestMessage, string> body) : HttpMessageHandler
    {
        public List<string> Paths { get; } = [];

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            ct.ThrowIfCancellationRequested();
            Paths.Add(request.RequestUri!.PathAndQuery);
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(body(request), System.Text.Encoding.UTF8, "application/json"),
            });
        }
    }

    private static (TmdbClient Client, Canned Handler) ClientAnswering(string body)
    {
        var handler = new Canned(_ => body);
        var http = new HttpClient(handler) { BaseAddress = new Uri("https://api.themoviedb.org/") };
        var client = new TmdbClient(http, "eyJ.stub.token",
            new SlidingWindowRateLimiter(100_000, TimeSpan.FromSeconds(1)), new RequestBudget(0),
            () => new DateTimeOffset(2026, 10, 24, 12, 0, 0, TimeSpan.Zero));
        return (client, handler);
    }

    [Fact]
    public async Task AFilmDetailCallAsksForReleaseDatesAndCarriesTheUsCertification()
    {
        var (client, handler) = ClientAnswering(
            """{"id":550,"title":"Fight Club","credits":{"cast":[]},"release_dates":{"results":[{"iso_3166_1":"US","release_dates":[{"certification":""},{"certification":"R"}]}]}}""");

        var both = await client.GetMovieWithCreditsAsync(550, 5, CancellationToken.None);

        Assert.Equal("/3/movie/550?append_to_response=credits,release_dates", Assert.Single(handler.Paths));
        Assert.Equal("R", both!.Certification!.Value);
    }

    [Fact]
    public async Task AFilmWithAnEmptyUsCertificationIsCheckedWithNothingNotNeverChecked()
    {
        var (client, _) = ClientAnswering(
            """{"id":550,"title":"X","release_dates":{"results":[{"iso_3166_1":"US","release_dates":[{"certification":""}]}]}}""");

        var both = await client.GetMovieWithCreditsAsync(550, 5, CancellationToken.None);

        Assert.NotNull(both!.Certification);
        Assert.Null(both.Certification.Value);
    }

    /// <remarks>A body with no release_dates block at all is a block TMDB did not build: never checked, so null.</remarks>
    [Fact]
    public async Task AFilmBodyWithNoReleaseDatesBlockIsNeverChecked()
    {
        var (client, _) = ClientAnswering("""{"id":550,"title":"X","credits":{"cast":[]}}""");

        var both = await client.GetMovieWithCreditsAsync(550, 5, CancellationToken.None);

        Assert.NotNull(both);
        Assert.Null(both.Certification);
    }

    [Fact]
    public async Task ASeriesDetailCallAsksForContentRatingsAndCarriesTheUsRating()
    {
        var (client, handler) = ClientAnswering(
            """{"id":1399,"name":"Game of Thrones","content_ratings":{"results":[{"iso_3166_1":"GB","rating":"18"},{"iso_3166_1":"US","rating":"TV-MA"}]}}""");

        var (series, rating) = await client.GetSeriesWithRatingAsync(1399, CancellationToken.None);

        Assert.Equal("/3/tv/1399?append_to_response=content_ratings", Assert.Single(handler.Paths));
        Assert.Equal("Game of Thrones", series!.Name);
        Assert.Equal("TV-MA", rating!.Value);
    }

    /// <remarks>
    /// A body that is the literal JSON <c>null</c> deserializes to no series. It must answer "no series", as the film
    /// calls do, and not throw <see cref="InvalidOperationException"/> from a property read on a null element.
    /// </remarks>
    [Fact]
    public async Task ASeriesBodyThatIsLiteralNullIsNoSeriesAndNotAFault()
    {
        var (client, _) = ClientAnswering("null");

        var (series, rating) = await client.GetSeriesWithRatingAsync(1399, CancellationToken.None);

        Assert.Null(series);
        Assert.Null(rating);
    }

    [Fact]
    public async Task ASeriesBodyWithNoContentRatingsBlockIsNeverChecked()
    {
        var (client, _) = ClientAnswering("""{"id":1399,"name":"Game of Thrones"}""");

        var (series, rating) = await client.GetSeriesWithRatingAsync(1399, CancellationToken.None);

        Assert.NotNull(series);
        Assert.Null(rating);
    }

    /// <remarks>
    /// The three states must survive the trip from payload to published record, and the pair is what the
    /// detail page reads to tell "TMDB has none" from "nobody looked". A single nullable string cannot
    /// carry it, which is the whole reason for the flag.
    /// </remarks>
    [Theory]
    [InlineData("PG-13", true, "PG-13", true)]   // rated
    [InlineData("tv-ma", true, "tv-ma", true)]    // rated with a token no scale holds: carried as it is
    [InlineData(null, true, null, true)]          // checked, TMDB carries none
    [InlineData(null, false, null, null)]         // never checked
    public void TheLookupStateReachesThePublishedRecord(
        string? stored, bool lookupRan, string? expectedCert, bool? expectedChecked)
    {
        var lookup = lookupRan ? new CertificationLookup(stored) : null;

        var (cert, wasChecked) = CertificationFields.From(lookup);

        Assert.Equal(expectedCert, cert);
        Assert.Equal(expectedChecked, wasChecked);
    }

    /// <remarks>
    /// The series payload's bytes are the contract too: <c>enrich-cache/</c> is tracked, so a never-checked
    /// series must write no <c>certification</c> member at all, while a lookup that found nothing must write
    /// its <c>{"value":null}</c>, which is the whole difference between the two states on disk.
    /// </remarks>
    [Fact]
    public void AStoredSeriesWritesItsLookupOnlyWhenOneRan()
    {
        var never = JsonSerializer.Serialize(
            new MovieLibrary.Enrich.Pipeline.StoredSeries(DateTimeOffset.UnixEpoch, null), CachePayload.Options);
        var none = JsonSerializer.Serialize(
            new MovieLibrary.Enrich.Pipeline.StoredSeries(DateTimeOffset.UnixEpoch, null, new CertificationLookup(null)), CachePayload.Options);
        var rated = JsonSerializer.Serialize(
            new MovieLibrary.Enrich.Pipeline.StoredSeries(DateTimeOffset.UnixEpoch, null, new CertificationLookup("TV-MA")), CachePayload.Options);

        Assert.DoesNotContain("certification", never, StringComparison.Ordinal);
        using var noneDoc = JsonDocument.Parse(none);
        var noneLookup = noneDoc.RootElement.GetProperty("certification");   // throws, naming the member, when it is absent
        Assert.Equal(JsonValueKind.Null, noneLookup.GetProperty("value").ValueKind);
        using var ratedDoc = JsonDocument.Parse(rated);
        Assert.Equal("TV-MA", ratedDoc.RootElement.GetProperty("certification").GetProperty("value").GetString());
    }

    /// <remarks>
    /// NC-17 ranks AFTER R although it sorts before it alphabetically, which is the whole reason the rank
    /// exists; an unknown token ranks last, and the tie-break among unknowns is ordinal.
    /// </remarks>
    [Fact]
    public void RankFollowsTheScaleAndPutsUnknownTokensLast()
    {
        Assert.True(Certifications.Rank("R") < Certifications.Rank("NC-17"));
        Assert.True(Certifications.Rank("NC-17") < Certifications.Rank("TV-Y"));
        Assert.True(Certifications.Rank("TV-14") < Certifications.Rank("TV-MA"));
        Assert.Equal(int.MaxValue, Certifications.Rank("M/PG"));
        Assert.Equal(int.MaxValue, Certifications.Rank("r"));

        Assert.Equal(["G", "R", "NC-17", "M/PG", "Z/Odd"], Certifications.Canonical(["Z/Odd", "NC-17", "M/PG", "R", "G", "R"]));
        Assert.Equal(["G", "R", "NC-17", "M/PG", "Z/Odd"], Certifications.Canonical(["M/PG", "G", "Z/Odd", "R", "NC-17"]));
    }
}
