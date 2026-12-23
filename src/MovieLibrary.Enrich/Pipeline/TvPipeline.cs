using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;
using MovieLibrary.Core.Caching;
using MovieLibrary.Core.Identity;
using MovieLibrary.Core.Models;
using MovieLibrary.Core.Parsing;
using MovieLibrary.Core.Store;
using MovieLibrary.Core.Text;
using MovieLibrary.Core.Tmdb;
using MovieLibrary.Enrich.Caching;
using MovieLibrary.Enrich.Reporting;
using MovieLibrary.Enrich.Store;
using MovieLibrary.Enrich.Tmdb;

namespace MovieLibrary.Enrich.Pipeline;

public sealed record TvPipelineResult(
    IReadOnlyList<ShowRecord> Shows, IReadOnlyList<string> ReviewQueue, bool StoppedOnBudget,
    IReadOnlyList<string> Hidden);

/// <summary>
/// A series' TMDB details as stored in <c>tv/{id}/series.json</c>, stamped with when they were fetched so the
/// payload ages out on its own clock. The index entry cannot stand in for it: it can be refreshed (or lost)
/// while the payload beside it is not.
/// </summary>
/// <remarks>
/// <c>Certification</c> is the US rating lookup: ABSENT means no request has looked yet, and a lookup whose
/// <c>Value</c> is null means TMDB was asked and carries none. The backfill relies on the two staying different.
/// </remarks>
public sealed record StoredSeries(
    DateTimeOffset FetchedUtc, TmdbSeries? Series,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] CertificationLookup? Certification = null);

/// <summary>
/// One season's episode list as stored in <c>tv/{id}/season-{n}.json</c>, with its own <c>fetchedUtc</c>. The
/// stamp is what lets a part-fetched series resume season by season, and what stops a season outliving
/// TMDB's six-month limit just because the series entry above it was refreshed.
/// </summary>
public sealed record StoredSeason(DateTimeOffset FetchedUtc, TmdbSeason? Season);

/// <summary>
/// Resolves every series on the Sheet to a <see cref="ShowRecord"/>, once per series and never per episode:
/// a search, a details call, and one call per season, because a season call returns all of its episodes.
/// </summary>
/// <remarks>
/// <para><b>Sequential.</b> <see cref="CacheStore"/> is not thread-safe and <c>Resolve</c> mutates it on an alias
/// hit. Only <c>Resolve</c> and <c>Put</c> are used, and only the returned entry's <c>TmdbId</c> and
/// <c>Confidence</c> are read (an alias hit returns the source entry, whose key and runtime are not ours).</para>
/// <para><b>Order.</b> Series run in name order (ordinal) so a budgeted run resumes the same way every time.
/// Nothing depends on the order of the Sheet rows, which Apple does not keep stable: a series' name is its most
/// common spelling in the Sheet and its genre its most common genre, ties broken ordinally.</para>
/// <para><b>The record store.</b> A series with a store entry asserting a TMDB id takes that id without a
/// search, is <c>Mc</c> 1.0 (a human confirmed it, the only way to earn that unchecked) and gets no review line.
/// Only its details (one request, by id) and seasons are fetched. A forced id beats a cached guess, and is not
/// written to the index. An entry may instead withhold the id and offer candidates, or set the display title,
/// sort title and extras. It can never change the slug. AND IT CARRIES PER-EPISODE CORRECTIONS, which this
/// paragraph used to leave out although they are the half that changes what the published episodes SAY: each
/// one names a slot and may claim a row for it, disown it, or overwrite the title, air date, runtime,
/// overview and the owner's own extras on it. They are read with the entry, beside the id, and
/// <b>Corrections</b> below says what they do.</para>
/// <para><b>Corrections.</b> One per slot -- the store's reader rejects a second for the same one -- and they
/// are applied in two unrelated places. In MATCHING, a correction that names a row holds that slot for it, and
/// a disowned slot is held against every row: both are settled before the numbered rows claim anything, which
/// is why the claim rule below is not simply "by number". In EMISSION, a correction on a slot TMDB lists
/// overwrites the fields it carries on the episode built for it, field by field, and one carrying nothing is a
/// no-op rather than a special case. A correction naming a slot TMDB does not list is refused with a review
/// line, so there is never an episode invented here.</para>
/// <para><b>Is it the right show?</b> TMDB's first search result is only a guess. The search carries the Sheet
/// name's trailing year as <c>first_air_date_year</c>, and the result's name is folded and compared with the
/// Sheet's. An exact match is <c>Mc</c> 1.0; any other name is 0.5 and goes to the review queue naming both
/// names and the TMDB id. Rows without a series name are skipped and counted in one review line.</para>
/// <para><b>Slugs.</b> Every series' slug is checked before the first request. Two series that share one, or a
/// slug that is empty or starts with a hyphen, throw <see cref="InvalidDataException"/>: they would otherwise
/// overwrite each other's <c>data/tv/{slug}.json</c> without a sound.</para>
/// <para><b>Identity.</b> The cache key folds a trailing year back in, so <c>X</c> and <c>X (2020)</c> are two
/// series rather than one. Payloads are keyed by TMDB id, not slug, so a series that later resolves to a
/// different id cannot read the old id's seasons.</para>
/// <para><b>Seasons.</b> Seasons 1 to <c>number_of_seasons</c> are all fetched and every episode TMDB lists is
/// emitted with an <c>O</c> flag, so the owned-only view and the reveal toggle are both client-side filters.
/// A bare-named row can belong to any season, so the whole series is needed to place it. Season 0 (TMDB's
/// specials) is never fetched.</para>
/// <para><b>Matching.</b> A numbered row claims its episode by number and by nothing else -- the name plays no
/// part -- BUT NOT UNCONDITIONALLY, which this paragraph used to claim. A correction is settled first, so a
/// slot a correction has given to another row, or disowned, is not the numbered row's to take. A bare-named
/// row claims, by folded name, the first unclaimed episode in season order, and is flagged when the name
/// occurs more than once. Numbered rows claim first. Sheet runtimes are never used.</para>
/// <para><b>What happens to a row that claims nothing.</b> It is kept, never dropped, and WHERE it is kept
/// depends on why it claimed nothing. A numbered row whose slot TMDB simply does not list keeps its season and
/// number and is emitted as an extra episode in its own season. A numbered row turned away by a CORRECTION --
/// its slot disowned, or already given to a row that is not value-equal to it -- has its season and number
/// STRIPPED and goes to season 0 with the bare rows, because the number it carries now names an episode that
/// is somebody else's; the second of those two also files a review line saying one of the pair is wrong. Any
/// other row goes to season 0 as well. Season 0 is the "unplaced" group and its episodes are RENUMBERED from
/// 1 in name order, so nothing may build an address, a key or a name on a number taken from it.</para>
/// <para><b>Budget.</b> A budget trip mid-lookup leaves that series unresolved: an exhausted client's null is
/// indistinguishable from "TMDB has no such series", so it is never cached as a negative. A trip between
/// seasons keeps the series and the seasons already fetched, each stored with its own stamp, and the next run
/// fetches only the rest.</para>
/// <para><b>Freshness.</b> A stored payload older than <see cref="RefreshPolicy.Window"/> is refetched whatever
/// the index says. If it cannot be (budget spent, or TMDB no longer finds the series) the cached id and the
/// stale copy are kept for this run rather than a blank one, and a lost series is queued for review.
/// A series payload has no by-id endpoint, so refreshing it repeats the search and details calls.</para>
/// <para><b>Failures.</b> None of these are caught here. Transport faults, a bad status and a body that is not JSON
/// arrive as <see cref="HttpRequestException"/>. A series or season body that parses but whose typed members have
/// the wrong shape, a search response with no <c>results</c> array, and a first search hit with no integer <c>id</c>,
/// all arrive as <see cref="Tmdb.TmdbShapeException"/>: the request succeeded and the body parsed, so it is neither a
/// request failure nor retryable. A malformed <c>content_ratings</c> block is not among them: it leaves the series
/// never checked and is counted in <see cref="TmdbClient.CertificationsSkipped"/>. This pipeline reads no credits, so the credits-shape
/// <see cref="InvalidDataException"/> that films can raise does not arise here. The cache
/// index lives in memory until the caller saves it, so a caller that wants the work kept across a failure must
/// call <see cref="CacheStore.SaveAsync"/> in a <c>finally</c>.</para>
/// </remarks>
/// <param name="progress">
/// Told how far the pass has got as each series finishes, for the caller's periodic progress line. Optional, and the
/// pass does nothing with it but count. The total is the number of distinct series, which only this pass knows: the
/// Sheet's rows are episodes.
/// </param>
public sealed class TvPipeline(
    TmdbClient tmdb, CacheStore cache, Func<DateTimeOffset> clock, IProgress<PassProgress>? progress = null)
{
    /// <summary>
    /// A series has no directors, so it is cached with none and looked up with none. <see cref="CacheStore.Resolve"/>
    /// never aliases a row that has none: a series key is a pure function of its name, so there is no second entry to
    /// alias to, and the one thing an alias could do here is hand a series the id of a film that shares its folded
    /// title and runs two minutes or less.
    /// </summary>
    private const string NoDirectors = "";

    public Task<TvPipelineResult> RunAsync(IReadOnlyList<SheetRow> rows, CancellationToken ct)
        => RunAsync(rows, BoundStore.Empty, ct);

    /// <param name="bound">
    /// The record store, bound to these rows. An entry is looked up under the key <c>ResolveSeriesAsync</c>
    /// computes (the series name with its year folded back in), and can assert or withhold the TMDB id and set
    /// the display title, sort title and extras. It can never change the slug.
    /// </param>
    public async Task<TvPipelineResult> RunAsync(
        IReadOnlyList<SheetRow> rows, BoundStore bound, CancellationToken ct)
    {
        var now = clock();
        var review = new List<string>();

        var blank = rows.Count(r => string.IsNullOrWhiteSpace(r.Series));
        if (blank > 0) review.Add($"{blank} row(s) have no series name and were skipped");

        var allSeries = rows
            .Where(r => !string.IsNullOrWhiteSpace(r.Series))
            .GroupBy(r => r.Series.Trim(), StringComparer.OrdinalIgnoreCase)
            .Select(g => (Name: MostCommon(g.Select(r => r.Series.Trim())),
                          Genre: MostCommon(g.Select(r => r.Genre)),
                          Rows: g.ToList()))
            .OrderBy(s => s.Name, StringComparer.Ordinal)
            .Select(s => (s.Name, Slug: Slug.From(s.Name), s.Genre, s.Rows))
            .ToList();

        // Before a single request is spent: a bad slug means two shows sharing one output file.
        EnsureSlugsAreUsable(allSeries.Select(s => (s.Name, s.Slug)));

        var shows = new List<ShowRecord>(allSeries.Count);
        var hidden = new List<string>();
        var done = 0;

        foreach (var (name, slug, genre, group) in allSeries)
        {
            ct.ThrowIfCancellationRequested();

            var owned = group.Select(r => EpisodeTitleParser.Parse(r.Title)).ToList();
            var series = await ResolveSeriesAsync(name, bound, now, ct);
            // This series' lines are held back until the hidden guard below: a note about a record that is not
            // published is a line the owner cannot act on, and the film path files none for a hidden film either.
            var lines = new List<string>();
            foreach (var note in series.Notes) lines.Add($"{name} → {note}");

            var loaded = series is { Id: { } id, Details: { } details }
                ? await LoadSeasonsAsync(id, details, now, ct)
                : new LoadedSeasons([], false);
            if (loaded.Incomplete) lines.Add($"{name} → seasons incomplete, request budget spent");

            // Read here, below the resolve and the seasons and immediately above Place, so the hidden-guard
            // comment further down stays true: no request is spent or saved by where this lookup sits.
            var over = bound.Series.TryGetValue(IdentityKey.ForSeriesName(name), out var entry) ? entry.Record : null;
            var corrections = entry?.Episodes ?? [];

            // `lines`, not `review`: the held-back list. Place writes notes about the corrections, and a hidden
            // series' notes must stay out of the published report.
            // Whether TMDB's list for this series can be trusted to be the WHOLE list: the series resolved and
            // no season was lost to the request budget. One answer, shared by the "not found on TMDB's list"
            // line below and by Place, which must not blame TMDB for an episode it was never shown.
            var listingComplete = series.Details is not null && !loaded.Incomplete;
            var placement = Place(loaded.Seasons, listingComplete, owned, corrections, name, lines);
            if (placement.NotOnTmdb > 0 && listingComplete)
                lines.Add($"{name} → {placement.NotOnTmdb} owned row(s) not found on TMDB's list");

            if (over?.Hidden == true)
            {
                // AFTER the resolve and the seasons, on purpose: the TMDB matching is unchanged, so a hidden
                // series keeps its TMDB payloads fresh in the cache and un-hiding never spends a request.
                // Reading the override above ResolveSeriesAsync would save requests now and make the owner
                // pay full price later.
                hidden.Add($"{name} → hidden by the record store, so it was not published");
                progress?.Report(new PassProgress { Done = ++done, Total = allSeries.Count });
                continue;
            }

            review.AddRange(lines);

            var (cert, certChecked) = CertificationFields.From(series.Certification);

            shows.Add(Apply(over, new ShowRecord(
                I: series.Id ?? 0,
                T: name,
                Slug: slug,
                P: series.Details?.PosterPath,
                FirstYear: YearOf(series.Details?.FirstAirDate),
                Ag: genre,
                Seasons: placement.Seasons,
                OwnedEpisodes: placement.Seasons.Sum(s => s.Owned),
                TotalEpisodes: placement.Seasons.Sum(s => s.Total),
                Mc: series.Confidence,
                Cert: cert,
                CertChecked: certChecked)));

            // After the record, so the count means series FINISHED. The reporter decides which of these to print.
            progress?.Report(new PassProgress { Done = ++done, Total = allSeries.Count });
        }

        return new TvPipelineResult(shows, review, tmdb.BudgetExhausted, hidden);
    }

    /// <summary>
    /// The folded name a series is cached under and the record store binds an entry by: the folded name with a
    /// trailing year folded back in, so <c>X</c> and <c>X (2020)</c> are different series. The one definition of
    /// the rule lives in <see cref="IdentityKey.SeriesKeyValue"/>, which the store's binder calls too.
    /// </summary>
    internal static string KeyOf(NormalizedTitle title) => IdentityKey.SeriesKeyValue(title);

    private static void EnsureSlugsAreUsable(IEnumerable<(string Name, string Slug)> series)
    {
        var seen = new Dictionary<string, string>(StringComparer.Ordinal);

        foreach (var (name, slug) in series)
        {
            if (slug.Length == 0 || slug[0] == '-')
                throw new InvalidDataException(
                    $"The series '{name}' has the slug '{slug}', which is empty or starts with a hyphen. " +
                    "Rename it on the Sheet so it carries a real title.");

            if (!seen.TryAdd(slug, name))
                throw new InvalidDataException(
                    $"The series '{seen[slug]}' and '{name}' both have the slug '{slug}', so they would overwrite " +
                    "each other's data/tv file. Rename one of them on the Sheet.");
        }
    }

    private sealed record SeriesLookup(
        int? Id, TmdbSeries? Details, double Confidence, IReadOnlyList<string> Notes,
        CertificationLookup? Certification = null);

    /// <summary>
    /// TMDB's search gives its first result, which is only a guess. The same folded name as the Sheet's is a
    /// match (1.0); any other name is still used but is 0.5 and queued for review, naming both.
    /// </summary>
    private static (double Confidence, IReadOnlyList<string> Notes) Judge(NormalizedTitle sheet, TmdbSeries found)
    {
        if (string.Equals(TitleNormalizer.Normalize(found.Name).Value, sheet.Value, StringComparison.Ordinal))
            return (1d, []);

        return (0.5d, [$"matched TMDB \"{found.Name}\" (id {found.Id}), which is not the same name; correct it in record-store.json if it is wrong"]);
    }

    /// <summary>
    /// The show with the store's display title, sort title and extras laid over it. <b>Returns it untouched when
    /// the store says nothing</b>: a series with no entry must publish exactly what it did before the store
    /// existed (and deriving a sort title unconditionally would give "The Office" an <c>Srt</c> it never had).
    /// <b>The slug is never touched</b>: it is the page URL, the <c>tv/{slug}.json</c> file name and the key a
    /// visitor's saved state is filed under, so a store entry may relabel a series but never move it.
    /// </summary>
    private static ShowRecord Apply(RecordOverride? over, ShowRecord show)
    {
        if (over is null) return show;

        var display = over.Titles?.Display?.Trim() is { Length: > 0 } chosen ? chosen : show.T;
        var sort = over.Titles?.Sort?.Trim() is { Length: > 0 } given ? given : SortTitle.From(display);

        return show with
        {
            T = display,
            Srt = sort == display ? null : sort,
            Ex = over.Extra is { Count: > 0 } extra ? new Dictionary<string, string>(extra) : null,
        };
    }

    private static string MostCommon(IEnumerable<string> values)
        => values.GroupBy(v => v, StringComparer.Ordinal)
                 .OrderByDescending(g => g.Count()).ThenBy(g => g.Key, StringComparer.Ordinal)
                 .First().Key;

    /// <summary>
    /// Cache first (a fresh negative included), then TMDB. Returns what is known about the series, and the
    /// review notes for a human to look at.
    /// </summary>
    private async Task<SeriesLookup> ResolveSeriesAsync(
        string name, BoundStore bound, DateTimeOffset now, CancellationToken ct)
    {
        var title = TitleNormalizer.Normalize(name);

        // Normalize moves a trailing year into YearHint, leaving "X" and "X (2020)" with one folded Value and so
        // one cache identity. Put the year back so they stay two series.
        var keyed = title with { Value = KeyOf(title) };

        var key = IdentityKey.ForSeries(keyed);

        // The record store is the only way a series' id is forced: it comes ahead of the cache and the search.
        // The key is the one computed above, which folds a trailing year back in; the binder keys entries the same
        // way, so an entry cannot be filed one way and looked up another.
        if (bound.Series.TryGetValue(key, out var entry))
        {
            if (entry.Record.TmdbId is { } asserted) return await ResolveOverrideAsync(asserted, now, ct);

            if (entry.Record.Candidates is { Length: > 0 } candidates)
                return new SeriesLookup(null, null, 0d,
                    [$"record store: {candidates.Length.ToString(CultureInfo.InvariantCulture)} candidate(s), " +
                     "none chosen: " + string.Join(", ", candidates.Select(c => c.ToString(CultureInfo.InvariantCulture)))]);
        }

        var hit = cache.Resolve(key, keyed.Value, 0, NoDirectors, now);

        // A fresh negative is an answer, not a miss. Searching again would spend a request every run.
        if (hit is { TmdbId: null }) return new SeriesLookup(null, null, 0d, ["series not found"]);

        TmdbSeries? stale = null;
        CertificationLookup? staleCertification = null;
        if (hit is { TmdbId: { } cachedId })
        {
            var stored = await ReadAsync<StoredSeries>($"tv/{cachedId}/series.json", ct);
            if (stored?.Series is { } kept)
            {
                if (!RefreshPolicy.NeedsRefresh(stored.FetchedUtc, now))
                {
                    var (confidence, notes) = Judge(title, kept);
                    return new SeriesLookup(cachedId, kept, confidence, notes, stored.Certification);
                }

                stale = kept; // aged out: refetch, and fall back to this if TMDB cannot be asked or has lost it
                staleCertification = stored.Certification;
            }
        }

        if (!tmdb.BudgetExhausted)
        {
            var (found, foundCertification) = await tmdb.SearchSeriesAsync(title.Cleaned, title.YearHint, ct);
            if (found is not null)
            {
                var (confidence, notes) = Judge(title, found);
                cache.Put(new CacheEntry(key, found.Id, confidence, now, Negative: false, keyed.Value, 0, NoDirectors));

                // A body with no content_ratings block is a null lookup (never checked) and must not wipe what the
                // payload being replaced had recorded. That payload is read by the id the search FOUND: the index
                // entry that led here may have aged out with it, or pointed at another id altogether.
                var certification = foundCertification
                    ?? (await ReadAsync<StoredSeries>($"tv/{found.Id}/series.json", ct))?.Certification;
                await cache.WritePayloadAsync($"tv/{found.Id}/series.json", new StoredSeries(now, found, certification), ct);
                return new SeriesLookup(found.Id, found, confidence, notes, certification);
            }

            // BudgetExhausted flips inside the call that hits the ceiling, so it can only be read AFTER the
            // call. A refused request returns the same null as "TMDB has no such series" and must never be
            // cached as one: it would suppress the series for 30 days. Neither may an empty answer overwrite
            // an id we already hold (below).
            if (!tmdb.BudgetExhausted && hit is null)
            {
                cache.Put(new CacheEntry(key, null, 0d, now, Negative: true, keyed.Value, 0, NoDirectors));
                return new SeriesLookup(null, null, 0d, ["series not found"]);
            }
        }

        // No fresh answer. Without a known id the series stays unresolved for this run and nothing is written,
        // so the next run redoes it.
        if (hit is not { TmdbId: { } knownId })
            return new SeriesLookup(null, null, 0d, ["not resolved, request budget spent"]);

        // With one, keep it. The index entry is left alone: a refused or empty lookup is not a reason to forget
        // a series TMDB gave us, and the next run asks again.
        var reason = tmdb.BudgetExhausted
            ? (stale is null ? "series details unavailable, request budget spent" : null)
            : $"TMDB no longer finds this series; keeping its cached id {knownId}";
        List<string> reasons = reason is null ? [] : [reason];

        if (stale is null) return new SeriesLookup(knownId, null, hit.Confidence, reasons);

        var (staleConfidence, staleNotes) = Judge(title, stale);
        return new SeriesLookup(knownId, stale, staleConfidence, [.. reasons, .. staleNotes], staleCertification);
    }

    /// <summary>
    /// A series whose id the record store forces: the id is a human's, so it is not searched for, not cached in
    /// the index and not judged (<c>Mc</c> 1.0, no review line). Its details are still needed for the poster and
    /// the season count, by id, on the same stamped payload as any other series.
    /// </summary>
    private async Task<SeriesLookup> ResolveOverrideAsync(int id, DateTimeOffset now, CancellationToken ct)
    {
        var path = $"tv/{id}/series.json";
        var stored = await ReadAsync<StoredSeries>(path, ct);

        if (stored?.Series is { } current && !RefreshPolicy.NeedsRefresh(stored.FetchedUtc, now))
            return new SeriesLookup(id, current, 1d, [], stored.Certification);

        if (!tmdb.BudgetExhausted && await tmdb.GetSeriesWithRatingAsync(id, ct) is { Series: { } fetched } got)
        {
            var certification = got.Certification ?? stored?.Certification;
            await cache.WritePayloadAsync(path, new StoredSeries(now, fetched, certification), ct);
            return new SeriesLookup(id, fetched, 1d, [], certification);
        }

        // No fresh details. An aged copy still beats none. With nothing at all, the id stands alone: a spent
        // budget will be retried, and an id TMDB does not know is a typo worth telling the user about.
        if (stored?.Series is { } aged) return new SeriesLookup(id, aged, 1d, [], stored.Certification);

        return new SeriesLookup(id, null, 1d, [tmdb.BudgetExhausted
            ? "series details unavailable, request budget spent"
            : $"record store id {id} is not a series TMDB knows"]);
    }

    private async Task<T?> ReadAsync<T>(string path, CancellationToken ct) where T : class
    {
        try { return await cache.ReadPayloadAsync<T>(path, ct); }
        catch (JsonException) { return null; } // a write cut short: refetch and overwrite rather than fail every later run
    }

    private static int? YearOf(string? date)
        => date is { Length: >= 4 } && int.TryParse(date.AsSpan(0, 4), NumberStyles.None, CultureInfo.InvariantCulture, out var y)
            ? y : null;

    private sealed record LoadedSeason(int Number, TmdbSeason Season);

    private sealed record LoadedSeasons(IReadOnlyList<LoadedSeason> Seasons, bool Incomplete);

    /// <summary>
    /// Every season TMDB says the series has, each from its own stamped payload while that is fresh and from
    /// TMDB once it is not. <see cref="LoadedSeasons.Incomplete"/> means the budget ran out before a season
    /// that has no copy at all; the next run fetches only that.
    /// </summary>
    private async Task<LoadedSeasons> LoadSeasonsAsync(
        int seriesId, TmdbSeries details, DateTimeOffset now, CancellationToken ct)
    {
        var loaded = new List<LoadedSeason>();
        var incomplete = false;

        for (var number = 1; number <= details.NumberOfSeasons; number++)
        {
            var path = $"tv/{seriesId}/season-{number}.json";
            var stored = await ReadAsync<StoredSeason>(path, ct);

            if (stored?.Season is { } current && !RefreshPolicy.NeedsRefresh(stored.FetchedUtc, now))
            {
                loaded.Add(new LoadedSeason(number, current));
                continue;
            }

            if (!tmdb.BudgetExhausted && await tmdb.GetSeasonAsync(seriesId, number, ct) is { } fetched)
            {
                await cache.WritePayloadAsync(path, new StoredSeason(now, fetched), ct);
                loaded.Add(new LoadedSeason(number, fetched));
                continue;
            }

            // No fresh copy and no way to get one now. An aged copy still beats a blank season. With nothing
            // at all the season is pending when the budget is spent, and simply absent when TMDB said 404.
            if (stored?.Season is { } aged) loaded.Add(new LoadedSeason(number, aged));
            else if (tmdb.BudgetExhausted) incomplete = true;
        }

        return new LoadedSeasons(loaded, incomplete);
    }

    private sealed record Slot(int Season, int Episode, string Name);

    /// <param name="NotOnTmdb">
    /// Owned rows TMDB's list could not place. IT LEAVES OUT EVERY ROW THE OWNER'S OWN CORRECTIONS SENT TO THE
    /// BUCKET, and there are three ways that happens: an <c>Owned: false</c>, a NUMBERED row aimed at a slot a
    /// correction gave to another row, and a BARE row whose name matches only slots a correction has given
    /// away. Counting any of them here would blame TMDB for the owner's own decision. The third was counted
    /// until 2026-12-22, because a slot a correction holds is in <c>claimed</c> and so looked like an ordinary
    /// name match by another row. The two correction cases each file a review line naming the row; an
    /// <c>Owned: false</c> files none, because the owner wrote that line himself.
    /// </param>
    private sealed record Placement(SeasonRecord[] Seasons, int NotOnTmdb);

    /// <summary>
    /// Lays the owned rows over TMDB's episodes. Pure: no requests, no clock.
    /// </summary>
    /// <param name="listingComplete">
    /// True when the series resolved and no season was lost to the request budget. Passed in, not derived from
    /// <paramref name="loaded"/>: an empty or partial season list looks exactly like "TMDB has no such
    /// episode", and only the caller knows it was the budget and not TMDB.
    /// </param>
    /// <param name="review">
    /// The series' held-back lines. THE NOTES ABOUT A CORRECTION LAND HERE, in the doubtful-matches group,
    /// when the taxonomy in <c>EnrichRun</c> and <c>BoundStore</c> says the owner's own corrections failing
    /// belong in <c>OverrideNotes</c>, which prints first. That is a recorded cost and not an oversight:
    /// <c>OverrideNotes</c> is the bound store's own list, filled before any series is placed and with no
    /// per-series hold-back, so a note routed there would print for a hidden series, which is exactly what
    /// this list exists to prevent. Moving them needs the hold-back to reach <c>OverrideNotes</c> first; until
    /// then the heading is the price of the hold-back.
    /// </param>
    private static Placement Place(
        IReadOnlyList<LoadedSeason> loaded, bool listingComplete, IReadOnlyList<ParsedEpisodeTitle> owned,
        IReadOnlyList<EpisodeOverride> corrections, string seriesName, List<string> review)
    {
        // Every episode TMDB lists, in season then episode order: the slots an owned row can claim.
        var slots = loaded
            .SelectMany(s => s.Season.Episodes.Select(e =>
                new Slot(s.Number, e.EpisodeNumber, TitleNormalizer.Normalize(e.Name).Value)))
            .ToList();
        var listed = slots.Select(s => (s.Season, s.Episode)).ToHashSet();
        var claimed = new HashSet<(int Season, int Episode)>();
        var unplaced = new List<ParsedEpisodeTitle>();

        // THE OWNER'S CORRECTIONS, APPLIED BEFORE ANY MATCHING. A correction is a decision he has already made.
        // Running it after the passes below would let a name match take the slot first and leave the
        // correction to lose a race it should never have been in.
        // By reference: two sheet rows with the same text are two purchases, and record equality would spend both.
        var spent = new HashSet<ParsedEpisodeTitle>(ReferenceEqualityComparer.Instance);
        var disowned = new HashSet<(int Season, int Episode)>();
        // Slots a correction gave to a SHEET ROW, as opposed to slots a pass claimed, mapped to the row it
        // spent. A numbered row aimed at one of these is a different purchase than the one the owner placed
        // there unless it is value-equal to the spent row, in which case it is a second copy of that same
        // purchase (the same equality that decides the ambiguity line below).
        var heldByRow = new Dictionary<(int Season, int Episode), ParsedEpisodeTitle>();
        // Disowned slots mapped to the first numbered row bucketed from them, so a second copy of that row is
        // counted once there too, as it is wherever no correction is involved.
        var bucketedFromDisowned = new Dictionary<(int Season, int Episode), ParsedEpisodeTitle>();
        var returnedByOwner = 0;     // rows put back in the bucket by an Owned: false
        var conflictedWithFix = 0;   // numbered rows put in the bucket for aiming at a slot a correction holds

        foreach (var fix in corrections)
        {
            var slot = (fix.Season, fix.Episode);

            // A slot TMDB lists is known good, so a correction for it applies even when other seasons never
            // loaded. A slot that is not in the list proves nothing unless the list is whole: with the budget
            // spent or the series unresolved it may simply be a season we were never shown, and the owner's
            // correction is right.
            if (!listed.Contains(slot))
            {
                review.Add(listingComplete
                    ? $"{seriesName} → correction for s{fix.Season}e{fix.Episode} names an episode " +
                      "TMDB does not list for this series; nothing was changed"
                    : $"{seriesName} → correction for s{fix.Season}e{fix.Episode} was not applied: TMDB's " +
                      "episode list for this series is not fully loaded, so it could not be checked");
                continue;
            }

            if (fix.Owned == false)
            {
                // Unclaimed for good: no pass below may take this slot, and a row that would have is returned
                // to the bucket by those passes, because it is still a purchase of something.
                disowned.Add(slot);
                continue;
            }

            // A correction that places nothing and does not say "owned" has no effect on PLACEMENT: this loop
            // reads only its Season, Episode, Owned and Row. Its Title, Air, Runtime, Overview and Extra
            // are applied where the episodes are built, below, and its Tmdb is compared there and never
            // reaches the record.
            // It must not fall through to the claim below: that would publish a slot as owned with no
            // purchase behind it and inflate OwnedEpisodes.
            if (fix.Row is null && fix.Owned != true) continue;

            if (fix.Row is { } row)
            {
                // The row is named as the owner sees it: the whole sheet title ("Season 1, Episode 2: Beta"),
                // or just the episode name. A whole title must match a NUMBERED row by number and name. A plain
                // name is matched against the rows whose entire title it is (unnumbered ones) before it is
                // matched against the name part of a numbered title, so a bare "Beta" row is never confused with
                // "Season 1, Episode 2: Beta".
                var wanted = EpisodeTitleParser.Parse(row);
                var free = owned.Where(o => !spent.Contains(o)).ToList();
                var candidates = wanted.Season is not null
                    ? free.Where(o => o.Season == wanted.Season && o.Episode == wanted.Episode
                                      && string.Equals(o.Name, wanted.Name, StringComparison.Ordinal)).ToList()
                    : free.Where(o => o.Season is null
                                      && string.Equals(o.Name, wanted.Name, StringComparison.Ordinal)).ToList();
                if (candidates.Count == 0 && wanted.Season is null)
                    candidates = free.Where(o => string.Equals(o.Name, wanted.Name, StringComparison.Ordinal)).ToList();

                var match = candidates.FirstOrDefault();

                if (match is null)
                {
                    review.Add($"{seriesName} → correction for s{fix.Season}e{fix.Episode} claims the row " +
                               $"\"{row}\", which is not on the sheet for this series, or is already spent " +
                               "by an earlier correction; nothing was changed");
                    continue;
                }

                // Two identical rows are two purchases of one thing and either will do; two DIFFERENT rows
                // sharing a name (s1 and s2 "Beta") are a guess, and the owner is told which was used.
                if (candidates.Distinct().Count() > 1)
                    review.Add($"{seriesName} → correction for s{fix.Season}e{fix.Episode} names the row " +
                               $"\"{row}\", which fits {candidates.Distinct().Count()} different sheet rows; the " +
                               "first in sheet order was used. Write the row's whole sheet title to choose");

                // Spent HERE, so no pass below can claim this row again and the bucket cannot keep it:
                // one purchase, one slot.
                spent.Add(match);
                heldByRow[slot] = match;
            }

            // Reached only on explicit intent: owned with a row, or Owned: true with none to spend.
            claimed.Add(slot);
        }

        // Numbered rows claim first, and by number alone: the name plays no part. NOT unconditionally,
        // though -- the four branches below are the conditions, and all four are a CORRECTION'S doing. A slot
        // the owner disowned, or one a correction has already given to a row that is not this one, is not
        // this row's to take however exactly its number names it.
        foreach (var row in owned.Where(o => o.Season is not null && !spent.Contains(o)))
        {
            var slot = (row.Season!.Value, row.Episode!.Value);
            if (disowned.Contains(slot))
            {
                // Two identical numbered rows are one purchase bought twice, and count once; the bucket keeps
                // two BARE identical rows because nothing says they are the same episode.
                if (bucketedFromDisowned.TryGetValue(slot, out var first) && first == row) continue;
                bucketedFromDisowned[slot] = row;
                unplaced.Add(row with { Season = null, Episode = null }); // to the bucket, not its own season
                returnedByOwner++;
            }
            else if (heldByRow.TryGetValue(slot, out var heldRow) && heldRow == row)
            {
                // A second copy of the very row the correction spent: one purchase bought twice, counted once,
                // exactly as two identical numbered rows are when no correction is involved.
            }
            else if (heldByRow.ContainsKey(slot))
            {
                // A correction gave this slot to a row that is not value-equal to this one. Absorbing this one
                // the way two numbered rows for one episode are absorbed (a duplicate purchase, counted once)
                // would destroy a purchase of a different identity without a word, so it goes to the bucket
                // exactly as a bare row does.
                unplaced.Add(row with { Season = null, Episode = null });
                conflictedWithFix++;
                review.Add($"{seriesName} → \"{row.Name}\" is numbered s{slot.Item1}e{slot.Item2}, but a " +
                           "correction already gives that episode to another row; it was left with the " +
                           "unplaced episodes. One of the two is wrong");
            }
            else if (listed.Contains(slot)) claimed.Add(slot);
            else unplaced.Add(row);
        }

        // A bare name is matched against this series' episodes only, never anyone else's.
        foreach (var row in owned.Where(o => o.Season is null && !spent.Contains(o)).OrderBy(o => o.Name, StringComparer.Ordinal))
        {
            var name = TitleNormalizer.Normalize(row.Name).Value;
            var named = slots.Where(s => string.Equals(s.Name, name, StringComparison.Ordinal)).ToList();
            var free = named.FirstOrDefault(s => !claimed.Contains((s.Season, s.Episode))
                                                  && !disowned.Contains((s.Season, s.Episode)));

            if (free is null)
            {
                unplaced.Add(row);

                // WOULD HAVE HAD A SLOT BUT FOR THE OWNER: his decision and not a TMDB miss, so it must not
                // reach NotOnTmdb, which blames TMDB in so many words. TWO WAYS that happens and the second
                // was missing until 2026-12-22. An Owned: false leaves the named slot out of `claimed`, which
                // the first half of this test has always caught. A CORRECTION THAT GAVE THE SLOT TO ANOTHER
                // ROW puts it IN `claimed`, so the first half reads it as an ordinary name match by somebody
                // else and the row was reported as "not found on TMDB's list" -- about a row TMDB lists by
                // that exact name. It cannot be this row's own correction: a row a correction names is spent
                // and never reaches this loop.
                var displaced = named.Any(s => !claimed.Contains((s.Season, s.Episode))
                                               || heldByRow.ContainsKey((s.Season, s.Episode)));
                if (displaced) returnedByOwner++;

                // AND IT IS SAID OUT LOUD, because the exclusion alone would take the row out of the report
                // altogether: the owner moved a purchase and would see nothing about the one it displaced.
                // The numbered half of this case files the same kind of line a few blocks up.
                if (named.Any(s => heldByRow.ContainsKey((s.Season, s.Episode))))
                    review.Add($"{seriesName} → \"{row.Name}\" names an episode a correction has already " +
                               "given to another row; it was left with the unplaced episodes");

                continue;
            }

            claimed.Add((free.Season, free.Episode));
            if (named.Count > 1)
                review.Add($"{seriesName} → \"{row.Name}\" names {named.Count} episodes; " +
                           $"assigned to season {free.Season} episode {free.Episode}");
        }

        // Every correction on a slot TMDB lists, by slot: placement-only ones too, not just those carrying
        // metadata. That is deliberate: Overwritten with nothing to overwrite is a no-op, and not filtering
        // runs every placement test through it, which pins the owned-count protection in many places. A slot
        // TMDB does not list was refused above and there is no episode here to overwrite. The key is unique
        // because the store's reader rejects a second correction for one slot.
        var overwrites = corrections
            .Where(c => listed.Contains((c.Season, c.Episode)))
            .ToDictionary(c => (c.Season, c.Episode));

        var seasons = new SortedDictionary<int, List<EpisodeRecord>>();
        foreach (var (number, season) in loaded)
            seasons[number] = [.. season.Episodes.Select(e =>
            {
                var built = new EpisodeRecord(
                    E: e.EpisodeNumber,
                    T: e.Name,
                    O: claimed.Contains((number, e.EpisodeNumber)),
                    Air: e.AirDate,
                    Rt: e.Runtime,
                    S: e.StillPath,
                    Ov: e.Overview);
                return overwrites.TryGetValue((number, e.EpisodeNumber), out var fix)
                    ? Overwritten(built, number, fix, seriesName, review)
                    : built;
            })];

        // An owned row that claimed nothing is still owned. A numbered one keeps its season and number -- but
        // only the ones that reached here WITH one: a numbered row turned away by a correction had its season
        // and episode stripped above, precisely so that it lands in season 0 instead of being emitted as an
        // extra episode under a number that now belongs to another row.
        foreach (var row in unplaced.Where(o => o.Season >= 1)
                                    .OrderBy(o => o.Season).ThenBy(o => o.Episode)
                                    .ThenBy(o => o.Name, StringComparer.Ordinal))
        {
            if (!seasons.TryGetValue(row.Season!.Value, out var episodes))
                seasons[row.Season.Value] = episodes = [];

            if (episodes.Any(e => e.E == row.Episode)) continue; // a second row for the same episode

            episodes.Add(new EpisodeRecord(row.Episode!.Value, row.Name, true, null, null, null, null));
        }

        // Everything else has no place to hang on: season 0, the "unplaced episodes" group.
        var rest = unplaced.Where(o => o.Season is null or 0)
                           .OrderBy(o => o.Name, StringComparer.Ordinal).ThenBy(o => o.Episode)
                           .Select((o, i) => new EpisodeRecord(i + 1, o.Name, true, null, null, null, null))
                           .ToList();
        if (rest.Count > 0) seasons[0] = rest;

        var records = seasons.Select(kv =>
        {
            var eps = kv.Value.OrderBy(e => e.E).ToArray();
            return new SeasonRecord(kv.Key, eps.Count(e => e.O), eps.Length, eps);
        }).ToArray();

        return new Placement(records, unplaced.Count - returnedByOwner - conflictedWithFix);
    }

    /// <summary>
    /// Applies one episode's overwrites to what TMDB returned, and raises the alarm when the evidence stored
    /// with them no longer matches TMDB -- including when TMDB fills in a field the evidence records it had
    /// no value for.
    /// </summary>
    /// <remarks>
    /// <b>THE ALARM INFORMS AND NEVER DECIDES.</b> The overwrite is applied whether or not the evidence still
    /// matches; the lines go to <paramref name="review"/>, which is the series' held-back list, so a hidden
    /// series' alarms stay out of the job report like every other note written there. Both values go in the
    /// line, because "something changed" is not something the owner can act on. Every comparison is ORDINAL:
    /// CI runs under the invariant culture and the owner's machine does not, and a culture-aware comparison
    /// would make the alarm fire differently in the two places.
    /// </remarks>
    private static EpisodeRecord Overwritten(
        EpisodeRecord built, int season, EpisodeOverride fix, string seriesName, List<string> review)
    {
        // A field overwritten with NO evidence recorded for it is not compared at all: there is nothing to
        // say it drifted from, and comparing null with TMDB's value could never match, so the alarm would
        // fire every run with an empty "was". The reader refuses that shape at load; this does not rely on it.
        // A field whose evidence is a LISTING in "gaveNothing" has no "was" either and is not this method's
        // case: Filled below is the half that reports it.
        void Stale(string field, string? was, string? now)
        {
            if (was is not null && !string.Equals(was, now, StringComparison.Ordinal))
                review.Add($"{seriesName} → s{season}e{fix.Episode} {field} was overwritten against " +
                           $"\"{was}\"; {Says(now)}. The overwrite still applies.");
        }

        // TMDB dropping a value it used to have IS drift and must still be reported, but it is not TMDB
        // saying "": an empty pair of quotes reads as a value, and the owner cannot tell one from the
        // other. The runtime lines below say the same thing in their own words, for the same reason.
        static string Says(string? now) => now is null ? "TMDB now gives none" : $"TMDB now says \"{now}\"";

        // THE OTHER HALF OF THE ALARM, and the reason a field TMDB had no value for can be overwritten at
        // all. There is no "was" to compare here: the evidence is that TMDB answered with nothing, so the
        // drift is TMDB ANSWERING. The owner typed that value BECAUSE the field was empty, which makes a
        // value arriving in it exactly what he would want to hear about; TMDB still giving none is the state
        // he wrote the overwrite in and is no news at all. Says is reused rather than spelled a second time.
        // The two halves read different members, so neither relies on the reader having refused a field that
        // claims both a value and a listing.
        void Filled(string field, string recorded, string? now)
        {
            if (fix.Tmdb?.GaveNothingFor(recorded) == true && now is not null)
                review.Add($"{seriesName} → s{season}e{fix.Episode} {field} was overwritten when TMDB gave " +
                           $"none for it; {Says(now)}. The overwrite still applies.");
        }

        if (fix.Tmdb is { } evidence)
        {
            if (fix.Title is not null) Stale("title", evidence.Title, built.T);
            if (fix.Air is not null) Stale("air date", evidence.Air, built.Air);
            if (fix.Overview is not null) Stale("overview", evidence.Overview, built.Ov);
            if (fix.Runtime is not null && evidence.Runtime is not null && evidence.Runtime != built.Rt)
                review.Add($"{seriesName} → s{season}e{fix.Episode} runtime was overwritten against " +
                           $"{evidence.Runtime} min; " +
                           (built.Rt is null ? "TMDB now gives none" : $"TMDB now says {built.Rt} min") +
                           ". The overwrite still applies.");

            if (fix.Title is not null) Filled("title", "title", built.T);
            if (fix.Air is not null) Filled("air date", "air", built.Air);
            if (fix.Overview is not null) Filled("overview", "overview", built.Ov);

            // The runtime is int-typed and has no string line to share, exactly as its stale half above has
            // none, so it says the same thing in minutes.
            if (fix.Runtime is not null && evidence.GaveNothingFor("runtime") && built.Rt is not null)
                review.Add($"{seriesName} → s{season}e{fix.Episode} runtime was overwritten when TMDB gave " +
                           $"none for it; TMDB now says {built.Rt} min. The overwrite still applies.");
        }

        // Ex IS NOT AN OVERWRITE AND HAS NO EVIDENCE BLOCK, so it is absent from the alarm above rather
        // than exempted from it. The four fields there are TMDB's and the owner's correction stands over
        // one of TMDB's answers, which is what can go stale; these are columns TMDB has no field for at
        // all, so there is nothing to compare them against and nothing that could drift. Copied rather than
        // shared, exactly as Apply and MoviePipeline copy a record's own extras: the published record must
        // not hold a reference into the store a later pass can still write through. An EMPTY map publishes
        // NOTHING -- CatalogWriter omits a null member and would write "ex":{} for an empty one, and an
        // empty object on every episode in the library is megabytes of a catalogue the browser downloads.
        return built with
        {
            T = fix.Title ?? built.T,
            Air = fix.Air ?? built.Air,
            Rt = fix.Runtime ?? built.Rt,
            Ov = fix.Overview ?? built.Ov,
            Ex = fix.Extra is { Count: > 0 } extra ? new Dictionary<string, string>(extra) : built.Ex,
        };
    }
}
