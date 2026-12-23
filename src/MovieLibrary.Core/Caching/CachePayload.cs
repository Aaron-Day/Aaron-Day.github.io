using System.Text.Json;
using System.Text.Json.Serialization;
using MovieLibrary.Core.Tmdb;

namespace MovieLibrary.Core.Caching;

/// <summary>
/// What a certification lookup found. The OBJECT's absence is the never-checked state.
/// </summary>
/// <remarks>
/// <para>
/// <b>Three states, two of them absences, and they are not the same fact.</b> This object absent means
/// nothing has looked yet -- true of every payload written before this feature, which is why its absence
/// is the default rather than a gap needing a migration. Present with a null <see cref="Value"/> means
/// the lookup ran and TMDB carries no certification for that country, which is common for foreign and
/// obscure titles. Present with a value means rated.
/// </para>
/// <para>
/// <b>An empty string is never the marker.</b> <c>RecordStore</c>'s own remark already rules that out:
/// an empty string reads as a value rather than an absence. A lookup that found an empty
/// <c>certification</c> stores a null <see cref="Value"/>, not "".
/// </para>
/// <para>
/// <b>The never-checked state writes nothing.</b> <see cref="StoredMovie.Certification"/> is ignored when null
/// even though <see cref="CachePayload.Options"/> writes nulls everywhere else: <c>enrich-cache/</c> is tracked and
/// its bytes are the contract, so a bare <c>"certification": null</c> would churn every payload on disk for no
/// information. The ignore is on the member, not the options, so a lookup's own null <see cref="Value"/> still
/// writes, which is the whole difference between "checked, none" and "never checked".
/// </para>
/// <para>
/// This distinction is what makes the backfill resumable. Without it a stopped run cannot tell a title it
/// has already asked about from one it has not, so every attempt re-spends the whole ~1,596 requests.
/// </para>
/// </remarks>
public sealed record CertificationLookup(string? Value);

/// <summary>
/// A film's TMDB details as stored in <c>movies/{id}.json</c>, stamped with when they were fetched so a
/// payload ages out on its own clock. The index entry cannot stand in for it: a store-forced id has none, and a
/// payload can outlive the entry that first pointed at it. <c>Movie.Genres</c> and <see cref="Cast"/> are kept here
/// because nothing else retains them: <c>Cast == null</c> means "never recorded" (fetched when a request can be spared),
/// while an empty list means TMDB has none.
/// </summary>
public sealed record StoredMovie(
    DateTimeOffset FetchedUtc, TmdbMovie? Movie, IReadOnlyList<TmdbCastMember>? Cast = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] CertificationLookup? Certification = null);

/// <summary>
/// The payload contract: where a film's details live, how they are spelled on disk, and how much cast is kept.
/// </summary>
/// <remarks>
/// <para><b>In Core because two projects must agree on it forever.</b> The enrich pipeline writes these files and
/// reads them back; the editor writes one when the owner accepts a match, so the next build does not buy the same
/// details again. The editor cannot reference the pipeline (it is an executable, and the self-contained WASM app
/// that references the editor in Debug would fail with NETSDK1150), so a copy of this shape in the editor would be
/// a second declaration of a format that must never drift. The failure mode of drift is not a crash: it is the
/// pipeline reading a field as null and the owner paying TMDB for it again.</para>
/// <para><b>The bytes are the contract, not just the member names.</b> <c>enrich-cache/</c> is tracked, so a
/// payload one writer produces sits in a committed diff beside payloads the other wrote. Indentation, the newline,
/// the absence of a trailing newline and the strict encoder's <c>\u0027</c> are all part of it: two writers that
/// agree on the members and disagree on the encoder churn the same file on alternate runs.</para>
/// <para><b>The member casing is deliberately mixed.</b> An explicit <c>JsonPropertyName</c> beats
/// <see cref="JsonNamingPolicy.CamelCase"/>, so <see cref="StoredMovie"/>'s own members are camelCase while
/// <see cref="TmdbMovie"/>'s keep the snake_case names TMDB sends. <c>PropertyNameCaseInsensitive</c> is NOT set
/// here and must not be: reading is exact-case, which is what makes a mis-cased payload fail loudly as a null
/// rather than quietly as a half-read record.</para>
/// </remarks>
public static class CachePayload
{
    /// <summary>
    /// <c>NewLine</c> is pinned because the cache is committed and CI (Linux) and this machine (Windows) both
    /// write it: without it the same payload differs by line ending depending on who last touched it.
    /// </summary>
    public static JsonSerializerOptions Options { get; } = new()
    {
        WriteIndented = true,
        NewLine = "\n",
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase
    };

    /// <summary>
    /// How many top-billed cast members a payload keeps. Shared, because the editor writing five where the
    /// pipeline writes four would make every editor-written payload differ from the CI-written one beside it.
    /// </summary>
    public const int CastLimit = 4;

    /// <summary>
    /// The cache root's folder name, relative to the repository root. One declaration, because the pipeline
    /// resolves payloads against it while the editor writes into a folder the owner granted, and those two
    /// roots are not the same place.
    /// </summary>
    public const string CacheRootFolder = "enrich-cache";

    /// <summary>
    /// The payload's path inside the CACHE ROOT. Invariant, because CI runs invariant culture and a grouping
    /// separator in a path is a path that does not exist.
    /// </summary>
    /// <remarks>
    /// <b>This is not the path to hand a writer rooted at the repository.</b> The pipeline resolves it against
    /// <c>CacheRoot</c> (<c>CacheStore</c> combines the two), so it correctly omits the cache folder. The editor
    /// writes into the folder the owner granted, which is the repository root -- <c>record-store.json</c> is
    /// written flat into it -- so it needs <see cref="RepoRelativePathFor"/> instead. Passing this one there
    /// puts the payload in a top-level <c>movies/</c> the next build never reads, which is a silent failure:
    /// the write succeeds and no request is saved.
    /// </remarks>
    public static string PathFor(int tmdbId) =>
        string.Create(System.Globalization.CultureInfo.InvariantCulture, $"movies/{tmdbId}.json");

    /// <summary>
    /// The payload's path from the REPOSITORY ROOT, for a writer rooted there rather than at the cache.
    /// </summary>
    public static string RepoRelativePathFor(int tmdbId) => $"{CacheRootFolder}/{PathFor(tmdbId)}";

    /// <summary>
    /// The top-billed cast a payload keeps, selected exactly as the pipeline selects it. TMDB lists the whole
    /// cast -- hundreds of people for a big film -- and billing is its <c>order</c> field.
    /// </summary>
    /// <remarks>
    /// <b>Shared because the SELECTION is part of the format.</b> Two writers that agree on the member names and
    /// disagree on which four people to keep, or on their order, produce payloads that differ for the same film,
    /// and the cache is committed, so they churn the same file. A member with no readable name is dropped rather
    /// than written blank; a missing or non-integer <c>order</c> sorts last and the array's own position then
    /// keeps TMDB's sequence.
    /// </remarks>
    /// <param name="credits">The <c>credits</c> object TMDB sent, NOT its <c>cast</c> array.</param>
    public static IReadOnlyList<TmdbCastMember> TopBilled(JsonElement credits, int limit)
    {
        if (limit <= 0 || credits.ValueKind != JsonValueKind.Object
            || !credits.TryGetProperty("cast", out var cast) || cast.ValueKind != JsonValueKind.Array)
            return [];

        return [.. cast.EnumerateArray()
            .Select((member, position) => (Member: member, Position: position))
            .Where(x => !string.IsNullOrWhiteSpace(Text(x.Member, "name")))
            .OrderBy(x => Billing(x.Member))
            .ThenBy(x => x.Position)
            .Take(limit)
            .Select(x => new TmdbCastMember(
                Text(x.Member, "name")!.Trim(), Text(x.Member, "character"), Text(x.Member, "profile_path")))];
    }

    private static int Billing(JsonElement member)
        => member.TryGetProperty("order", out var o) && o.ValueKind == JsonValueKind.Number && o.TryGetInt32(out var n)
            ? n
            : int.MaxValue;

    private static string? Text(JsonElement obj, string name)
        => obj.ValueKind == JsonValueKind.Object && obj.TryGetProperty(name, out var v)
           && v.ValueKind == JsonValueKind.String
            ? v.GetString()
            : null;
}
