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

    [Fact]
    public void CheckedWithNoValueIsNotTheSameStateAsNeverChecked()
    {
        var checkedNone = new StoredMovie(DateTimeOffset.UnixEpoch, null, [], new CertificationLookup(null));
        var neverChecked = new StoredMovie(DateTimeOffset.UnixEpoch, null, []);

        var roundTripped = JsonSerializer.Deserialize<StoredMovie>(
            JsonSerializer.Serialize(checkedNone, CachePayload.Options), CachePayload.Options);

        Assert.NotNull(roundTripped!.Certification);
        Assert.Null(roundTripped.Certification!.Value);
        Assert.Null(neverChecked.Certification);
    }

    /// <remarks>
    /// CertChecked is bool? and its only legal values are null and true. The publisher serializes with
    /// JsonIgnoreCondition.WhenWritingNull, so a plain bool would write "certChecked":false on all ~1,600
    /// published records -- about 32KB downloaded by every visitor to say nothing. False is never written.
    /// </remarks>
    [Fact]
    public void ANeverCheckedRecordWritesNoCertificationMembersAtAll()
    {
        var film = Film() with { Cert = null, CertChecked = null };

        var json = JsonSerializer.Serialize(film, Published);

        Assert.DoesNotContain("cert", json, StringComparison.OrdinalIgnoreCase);
    }

    private static readonly JsonSerializerOptions Published = new()
    {
        WriteIndented = false,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        DefaultIgnoreCondition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull,
    };

    private static MovieRecord Film() =>
        new(550, "k", "Se7en", 1995, 127, null, null, [], "Drama", 8.4d, ["David Fincher"],
            null, null, [], null, null, 0.99d);
}
