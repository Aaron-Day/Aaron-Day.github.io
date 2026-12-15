using System.Text.Json;
using MovieLibrary.Core.Caching;
using MovieLibrary.Core.Tmdb;

namespace MovieLibrary.Core.Tests;

/// <summary>
/// The payload format is a CONTRACT, not a preference. <c>enrich-cache/</c> is tracked, so a payload the editor
/// writes lands in a committed diff beside payloads CI wrote, and the pipeline reads both back with
/// <c>PropertyNameCaseInsensitive</c> unset -- exact case, or the field is silently null.
/// </summary>
public sealed class CachePayloadTests
{
    /// <summary>
    /// Every property of this string is load-bearing and was measured on a committed payload:
    /// two-space indent, LF and never CRLF, no BOM, NO trailing newline, <c>\u0027</c> for an apostrophe
    /// (the default strict encoder), and MIXED member casing, because an explicit JsonPropertyName beats the
    /// camelCase policy -- so the StoredMovie members are camelCase and the TmdbMovie members are the snake_case
    /// TMDB itself sends.
    /// </summary>
    [Fact]
    public void ThePayloadFormatIsTheOneTheCacheAlreadyHolds()
    {
        var payload = new StoredMovie(
            new DateTimeOffset(2026, 11, 3, 14, 49, 57, TimeSpan.Zero),
            new TmdbMovie(603, "The Matrix", "A hacker learns the truth.", "Free your mind.", 136,
                "1999-03-30", 8.2, "/p.jpg", "/b.jpg", [new TmdbGenre(28, "Action")],
                new TmdbCollection(2344, "The Matrix Collection")),
            [new TmdbCastMember("Keanu Reeves", "Neo's double", "/k.jpg")]);

        var json = JsonSerializer.Serialize(payload, CachePayload.Options);

        Assert.Equal(
            "{\n"
            + "  \"fetchedUtc\": \"2026-11-03T14:49:57+00:00\",\n"
            + "  \"movie\": {\n"
            + "    \"id\": 603,\n"
            + "    \"title\": \"The Matrix\",\n"
            + "    \"overview\": \"A hacker learns the truth.\",\n"
            + "    \"tagline\": \"Free your mind.\",\n"
            + "    \"runtime\": 136,\n"
            + "    \"release_date\": \"1999-03-30\",\n"
            + "    \"vote_average\": 8.2,\n"
            + "    \"poster_path\": \"/p.jpg\",\n"
            + "    \"backdrop_path\": \"/b.jpg\",\n"
            + "    \"genres\": [\n"
            + "      {\n"
            + "        \"id\": 28,\n"
            + "        \"name\": \"Action\"\n"
            + "      }\n"
            + "    ],\n"
            + "    \"belongs_to_collection\": {\n"
            + "      \"id\": 2344,\n"
            + "      \"name\": \"The Matrix Collection\"\n"
            + "    }\n"
            + "  },\n"
            + "  \"cast\": [\n"
            + "    {\n"
            + "      \"name\": \"Keanu Reeves\",\n"
            + "      \"character\": \"Neo\\u0027s double\",\n"
            + "      \"profile_path\": \"/k.jpg\"\n"
            + "    }\n"
            + "  ]\n"
            + "}",
            json);

        // The golden string above would be a tautology on its own -- it is whatever the code produced. These
        // name the properties that were MEASURED on a committed payload, so the two halves check each other:
        // if someone regenerates the literal from a changed serializer, these still fail.
        Assert.DoesNotContain("\r\n", json);
        Assert.EndsWith("}", json);                 // no trailing newline: the committed payloads have none
        Assert.Contains("\\u0027", json);             // the strict encoder, not a relaxed one
        Assert.Contains("\"release_date\"", json);   // an explicit JsonPropertyName beats the camelCase policy
        Assert.Contains("\"fetchedUtc\"", json);     // and the policy still applies where there is no attribute
    }

    /// <summary>
    /// Reading is exact-case, so a payload written with the DEFAULT options deserializes to a StoredMovie whose
    /// Movie is null. That is the benign half of getting this wrong: MoviePipeline tests
    /// <c>stored?.Movie is not null</c> and refetches. The malignant half is right casing with a relaxed encoder,
    /// which the golden test above is what catches.
    /// </summary>
    [Fact]
    public void DefaultOptionsDoNotProduceAReadablePayload()
    {
        var written = JsonSerializer.Serialize(
            new StoredMovie(DateTimeOffset.UnixEpoch, new TmdbMovie(603, "The Matrix", null, null, 136,
                null, 8.2, null, null)));

        var read = JsonSerializer.Deserialize<StoredMovie>(written, CachePayload.Options);

        Assert.NotNull(read);
        Assert.Null(read.Movie);
    }

    [Fact]
    public void ThePathIsTheOneThePipelineReads()
    {
        Assert.Equal("movies/603.json", CachePayload.PathFor(603));

        // THE LITERAL DESTINATION, not PathFor compared with itself. The editor writes into the folder the
        // owner granted, which is the repository root, so it needs the cache folder in the path; the pipeline
        // resolves against the cache root and must NOT have it. Asserting one against the other would hold
        // whichever way round they were, which is how a payload went to a top-level movies/ the build never
        // reads -- a write that succeeds and saves no request.
        Assert.Equal("enrich-cache/movies/603.json", CachePayload.RepoRelativePathFor(603));
        Assert.NotEqual(CachePayload.PathFor(603), CachePayload.RepoRelativePathFor(603));
    }

    /// <summary>
    /// <c>Cast</c> null and <c>Cast</c> empty are DIFFERENT on the wire, and the difference costs a request.
    /// Null means "never recorded" and makes the pipeline fetch credits separately; <c>[]</c> means TMDB has
    /// none and is not asked again. A serializer that dropped a null member, or wrote one as <c>[]</c>, would
    /// turn one into the other silently -- so both forms are pinned here rather than inferred from the record.
    /// </summary>
    [Theory]
    [InlineData(null, "\"cast\": null")]
    [InlineData(new string[0], "\"cast\": []")]
    public void NeverRecordedAndHasNoneAreDifferentOnTheWire(string[]? names, string expected)
    {
        var payload = new StoredMovie(DateTimeOffset.UnixEpoch, Bare(),
            names?.Select(n => new TmdbCastMember(n, null, null)).ToArray());

        var json = JsonSerializer.Serialize(payload, CachePayload.Options);

        Assert.Contains(expected, json);
        Assert.Equal(names is null, JsonSerializer.Deserialize<StoredMovie>(json, CachePayload.Options)!.Cast is null);
    }

    // ============================================================ the shared cast selection

    /// <summary>
    /// <b>These exist because the editor calls <see cref="CachePayload.TopBilled"/> with credits NOTHING has
    /// vetted.</b> Inside the pipeline, <c>ArrayOf</c> has already thrown on a malformed <c>cast</c> before this
    /// is reached, so every shape below is unreachable there -- and that is exactly why they were untested. The
    /// editor has no such guard and must not throw across the JS interop boundary at all: an exception escaping
    /// it reveals the host page's error bar, which is assertive, and one event may not produce two spoken
    /// statements. So "answers an empty list rather than throwing" is this method's contract to the editor, and
    /// an empty list is also the honest answer: a credits object this cannot read names no cast.
    /// </summary>
    [Theory]
    [InlineData("\"not an object\"")]
    [InlineData("{}")]
    [InlineData("{\"cast\": \"not an array\"}")]
    [InlineData("{\"cast\": 7}")]
    [InlineData("{\"cast\": null}")]
    [InlineData("[]")]
    public void ACreditsShapeThisCannotReadNamesNoCast(string credits)
    {
        using var doc = JsonDocument.Parse(credits);

        Assert.Empty(CachePayload.TopBilled(doc.RootElement, CachePayload.CastLimit));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    public void NoRoomMeansNoCast(int limit)
    {
        using var doc = JsonDocument.Parse("""{"cast":[{"name":"One","order":0}]}""");

        Assert.Empty(CachePayload.TopBilled(doc.RootElement, limit));
    }

    /// <summary>
    /// Billing is TMDB's <c>order</c>, not the array's sequence, and the two disagree here on purpose. A
    /// missing or non-integer order sorts LAST, and the array position then keeps TMDB's own sequence among
    /// those -- so "Late" and "Unordered" come after every numbered member, in the order TMDB listed them.
    /// </summary>
    [Fact]
    public void BillingOrderDecidesWhoIsKeptAndAMissingOrderSortsLast()
    {
        using var doc = JsonDocument.Parse("""
            {"cast":[
              {"name":"Late"},
              {"name":"Third","order":2},
              {"name":"Unordered","order":"nine"},
              {"name":"First","order":0},
              {"name":"Second","order":1}]}
            """);

        var cast = CachePayload.TopBilled(doc.RootElement, 4);

        Assert.Equal(["First", "Second", "Third", "Late"], cast.Select(c => c.Name));
    }

    /// <summary>
    /// A member with no readable name is dropped rather than written blank: a payload is published from the
    /// cache for 150 days, and a nameless cast line would be on a card for all of it.
    /// </summary>
    [Fact]
    public void AMemberWithNoReadableNameIsDroppedAndTheNameIsTrimmed()
    {
        using var doc = JsonDocument.Parse("""
            {"cast":[
              {"name":"   ","order":0},
              {"name":null,"order":1},
              {"name":7,"order":2},
              {"name":"  Keanu Reeves  ","character":"  Neo  ","order":3}]}
            """);

        var kept = Assert.Single(CachePayload.TopBilled(doc.RootElement, 4));

        Assert.Equal("Keanu Reeves", kept.Name);

        // The CHARACTER is deliberately not trimmed: the pipeline has never trimmed it, and this method moved
        // out of the pipeline without changing. Pinned so a later tidy-up of the name's Trim does not quietly
        // take the character with it.
        Assert.Equal("  Neo  ", kept.Character);
    }

    private static TmdbMovie Bare() =>
        new(603, "The Matrix", null, null, 136, null, 8.2, null, null);
}
