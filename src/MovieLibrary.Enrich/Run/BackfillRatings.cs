using MovieLibrary.Core.Caching;
using MovieLibrary.Enrich.Caching;
using MovieLibrary.Enrich.Pipeline;
using MovieLibrary.Enrich.Tmdb;

namespace MovieLibrary.Enrich.Run;

/// <summary>What one backfill pass did.</summary>
/// <param name="Checked">Titles asked about in this pass whose answer was recorded, "checked, none" included.</param>
/// <param name="Skipped">Index entries that can never be checked: no TMDB id, or an id with no readable payload on disk.</param>
/// <param name="Remaining">Titles still never checked when the pass ended: the budget stopped it, or TMDB gave no answer.</param>
public sealed record BackfillReport(
    int Checked, int Skipped, int Remaining, int IndexEntriesBefore, int IndexEntriesAfter);

/// <summary>
/// Fills in the certification for titles already in the cache, without re-resolving a single match.
/// </summary>
/// <remarks>
/// <para>
/// <b>THIS IS NOT A REFRESH AND MUST NEVER BECOME ONE.</b> It loads the committed index, writes payload
/// files, and leaves the index exactly as it found it. <c>EnrichOptions</c> refuses --force-refresh under
/// a budget because a forced run never loads the index while <c>CacheStore.SaveAsync</c> replaces it
/// whole, so a budget-stopped forced run commits a truncated index that costs about 7,000 requests to
/// recover. Do not call <c>SaveAsync</c> from here, and do not call anything that resolves a match.
/// </para>
/// <para>
/// <b>It writes the certification and NOTHING ELSE, <c>FetchedUtc</c> included.</b> A payload's
/// <c>FetchedUtc</c> is what <c>RefreshPolicy.NeedsRefresh</c> reads to decide when its title, runtime, cast and
/// poster are bought again. The backfill refetched none of those, so re-stamping would push every payload's
/// refresh out by another 150 days while claiming the metadata was fresh: one field purchased, the whole
/// payload's age reset.
/// </para>
/// <para>
/// <b>Resumable by construction.</b> A pass asks only about payloads that carry no <c>CertificationLookup</c>,
/// so a pass stopped by its budget is resumed by running it again. A lookup whose <c>Value</c> is null means
/// "checked, TMDB carries none" and is never asked about again; a lookup that got no answer is NOT recorded
/// as that, because a title wrongly landed in "checked, none" is permanent and silent.
/// </para>
/// <para>
/// <b>Series ARE in the index</b> (<c>TvPipeline</c> puts one entry per series, keyed by its TMDB id), but that id
/// names a <c>tv/{id}/series.json</c> payload, not a <c>movies/{id}.json</c> one, and the two id spaces overlap.
/// So the series pass is handed its own ids, and an index entry whose id is one of them is not a film.
/// </para>
/// </remarks>
public static class BackfillRatings
{
    public static async Task<BackfillReport> RunAsync(
        CacheStore cache,
        Func<int, CancellationToken, Task<CertificationLookup?>> lookUpFilm,
        Func<int, CancellationToken, Task<CertificationLookup?>> lookUpSeries,
        IReadOnlyCollection<int> seriesIds,
        IReadOnlyCollection<int> filmIdsOnDisk,
        Func<bool> budgetExhausted,
        CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(cache);
        ArgumentNullException.ThrowIfNull(lookUpFilm);
        ArgumentNullException.ThrowIfNull(lookUpSeries);
        ArgumentNullException.ThrowIfNull(seriesIds);
        ArgumentNullException.ThrowIfNull(filmIdsOnDisk);
        ArgumentNullException.ThrowIfNull(budgetExhausted);

        var before = cache.Entries.Count;
        var tally = new Tally();
        var series = new HashSet<int>(seriesIds);

        // FILMS come through the index first, which is where an entry's id and its Skipped count are written down.
        // An id is asked about once however many entries name it: an alias entry shares its source's id.
        var asked = new HashSet<int>();
        foreach (var entry in cache.Entries)
        {
            ct.ThrowIfCancellationRequested();

            if (entry.TmdbId is not { } id) { tally.Skipped++; continue; }
            if (!asked.Add(id)) continue;

            var path = CachePayload.PathFor(id);
            var payload = await ReadAsync<StoredMovie>(cache, path, ct);
            if (payload is null)
            {
                // A series entry names tv/{id}/series.json, handled below; it is not a film with a lost payload.
                if (!series.Contains(id)) tally.Skipped++;
                continue;
            }

            if (payload.Certification is not null) continue;
            if (budgetExhausted()) { tally.Remaining++; continue; }

            var found = await lookUpFilm(id, ct);
            if (found is null) { tally.Remaining++; continue; }

            await cache.WritePayloadAsync(path, payload with { Certification = found }, ct);
            tally.Done++;
        }

        // ...and then the film payloads on disk that no index entry names. The editor writes one when the owner
        // accepts a film's details and it never writes index.json, so such a payload is fresh, carries no
        // certification, and is invisible to the walk above; the ordinary run takes a fresh payload verbatim and
        // would not ask for the rating for up to 150 days either.
        foreach (var id in filmIdsOnDisk.Distinct())
        {
            ct.ThrowIfCancellationRequested();

            if (!asked.Add(id)) continue;

            var path = CachePayload.PathFor(id);
            var payload = await ReadAsync<StoredMovie>(cache, path, ct);
            if (payload is null) { tally.Skipped++; continue; }

            if (payload.Certification is not null) continue;
            if (budgetExhausted()) { tally.Remaining++; continue; }

            var found = await lookUpFilm(id, ct);
            if (found is null) { tally.Remaining++; continue; }

            await cache.WritePayloadAsync(path, payload with { Certification = found }, ct);
            tally.Done++;
        }

        // SERIES are handed over by id: the walk of the index above cannot tell a series entry from a film's.
        foreach (var id in seriesIds.Distinct())
        {
            ct.ThrowIfCancellationRequested();

            var path = SeriesPath(id);
            var payload = await ReadAsync<StoredSeries>(cache, path, ct);
            if (payload is null) { tally.Skipped++; continue; }

            if (payload.Certification is not null) continue;
            if (budgetExhausted()) { tally.Remaining++; continue; }

            var found = await lookUpSeries(id, ct);
            if (found is null) { tally.Remaining++; continue; }

            await cache.WritePayloadAsync(path, payload with { Certification = found }, ct);
            tally.Done++;
        }

        return new BackfillReport(tally.Done, tally.Skipped, tally.Remaining, before, cache.Entries.Count);
    }

    /// <summary>
    /// A payload, or null when it is missing or unreadable. Both pipelines treat a payload cut short by a killed
    /// write as absent (<c>catch (JsonException)</c>); without the same here one truncated file would throw out of the
    /// pass and halt every later run at the same title. A payload that cannot be read is counted as skipped, and the
    /// ordinary run, which refetches and overwrites it, is what repairs it.
    /// </summary>
    private static async Task<T?> ReadAsync<T>(CacheStore cache, string path, CancellationToken ct) where T : class
    {
        try { return await cache.ReadPayloadAsync<T>(path, ct); }
        catch (System.Text.Json.JsonException) { return null; }
    }

    private sealed class Tally
    {
        public int Done;
        public int Skipped;
        public int Remaining;
    }

    internal static string SeriesPath(int id)
        => string.Create(System.Globalization.CultureInfo.InvariantCulture, $"tv/{id}/series.json");

    /// <summary>
    /// The ids of every series payload on disk under <paramref name="cacheRoot"/>: the folders <c>tv/{id}</c>
    /// that hold a <c>series.json</c>. Sorted, so a resumed pass walks in the order the last one did.
    /// </summary>
    internal static IReadOnlyList<int> SeriesIdsOnDisk(string cacheRoot)
    {
        var tv = Path.Combine(cacheRoot, "tv");
        if (!Directory.Exists(tv)) return [];

        return [.. Directory.EnumerateDirectories(tv)
            .Select(d => (Dir: d, Name: Path.GetFileName(d)))
            .Where(x => int.TryParse(x.Name, System.Globalization.NumberStyles.None,
                                     System.Globalization.CultureInfo.InvariantCulture, out _)
                        && File.Exists(Path.Combine(x.Dir, "series.json")))
            .Select(x => int.Parse(x.Name, System.Globalization.CultureInfo.InvariantCulture))
            .Order()];
    }

    /// <summary>
    /// The ids of every film payload on disk under <paramref name="cacheRoot"/>: the files <c>movies/{id}.json</c>.
    /// Sorted, so a resumed pass walks in the order the last one did.
    /// </summary>
    internal static IReadOnlyList<int> FilmIdsOnDisk(string cacheRoot)
    {
        var movies = Path.Combine(cacheRoot, "movies");
        if (!Directory.Exists(movies)) return [];

        return [.. Directory.EnumerateFiles(movies, "*.json")
            .Select(f => Path.GetFileNameWithoutExtension(f))
            .Where(n => int.TryParse(n, System.Globalization.NumberStyles.None,
                                     System.Globalization.CultureInfo.InvariantCulture, out _))
            .Select(n => int.Parse(n, System.Globalization.CultureInfo.InvariantCulture))
            .Order()];
    }

    /// <summary>
    /// The film question, bound to the one request that asks only it. <c>release_dates</c> alone: the credits
    /// variant would buy cast and crew that this mode then throws away.
    /// </summary>
    /// <remarks>
    /// Three outcomes, and they are not the same fact. A block present, even with empty <c>results</c>, parses to a
    /// lookup: CHECKED, terminal (its value is null when TMDB carries none). A null from the client (404, or the
    /// budget tripped) and a film that came back with no block at all are both NEVER CHECKED: the answer was not
    /// obtained, so none is recorded and a later pass asks again. A malformed block is the same: never checked, counted in
    /// <see cref="TmdbClient.CertificationsSkipped"/>, and the pass carries on. The film's OTHER members (<c>genres</c>)
    /// are not read at all, because this mode writes the payload it already has on disk and discards the details; a fault
    /// in them cannot stop a pass. The ordinary enrich run does read them, and still halts on that fault.
    /// </remarks>
    internal static Func<int, CancellationToken, Task<CertificationLookup?>> FilmLookup(TmdbClient tmdb)
        => async (id, ct) => (await tmdb.GetReleaseDatesAsync(id, ct)) is { } block ? tmdb.CertificationOf(id, block) : null;

    /// <summary>The series question: <c>GetSeriesWithRatingAsync</c> is already the single minimal request.</summary>
    internal static Func<int, CancellationToken, Task<CertificationLookup?>> SeriesLookup(TmdbClient tmdb)
        => async (id, ct) => (await tmdb.GetSeriesWithRatingAsync(id, ct)).Certification;
}
