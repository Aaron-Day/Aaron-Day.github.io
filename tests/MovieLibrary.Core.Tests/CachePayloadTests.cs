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
    }
}
