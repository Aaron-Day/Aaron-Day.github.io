using System.Text.Json;
using MovieLibrary.Core.Caching;
using MovieLibrary.Core.Models;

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
}
