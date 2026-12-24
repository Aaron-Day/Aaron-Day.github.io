using System.Globalization;
using System.Text.Json;
using MovieLibrary.Core.Caching;
using MovieLibrary.Core.Identity;
using MovieLibrary.Core.Matching;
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

public sealed record MoviePipelineResult(
    IReadOnlyList<MovieRecord> Records,
    IReadOnlyList<string> ReviewQueue,
    int RequestsUsed,
    bool StoppedOnBudget,
    IReadOnlyDictionary<int, string> Genres,
    IReadOnlyList<string> Hidden);

/// <summary>
/// Resolves every sheet row to a <see cref="MovieRecord"/>: the record store first, then the cache, then a TMDB
/// search. Every row is emitted, matched or not. An unmatched film comes from sheet data alone with
/// <c>I == 0</c> and <c>Mc == 0</c>; dropping it would silently under-report the library.
/// </summary>
/// <remarks>
/// <para><b>Sequential.</b> <see cref="CacheStore"/> is not thread-safe and <c>Resolve</c> mutates it on an alias hit.</para>
/// <para><b>Order.</b> Rows run in folded-title order (ordinal), not sheet order, so a budgeted run is resumed the
/// same way every time. <see cref="MoviePipelineResult.Records"/> comes out in that order too.</para>
/// <para><b>The record store.</b> A film whose row has a store entry asserting a TMDB id takes that id without a
/// search, at <c>Mc</c> 1.0, and no later rule may withdraw it. Entries bind by the row's identity key
/// (<see cref="IdentityKey.ForFilm"/>: folded title, runtime minutes, folded directors), which is what keeps one
/// correction off the other cuts of a film that shares its title. An entry may also withhold the id and offer
/// candidates, or correct published fields without touching the match at all. See <see cref="BoundStore"/>.</para>
/// <para><b>Cost.</b> An uncached film costs one search, one details call for each of the first
/// <see cref="DetailFloor"/> candidates in the order <c>Rank</c> puts them, and one credits call for each of those
/// whose runtime is within tolerance plus every one named like the film (when none agrees and none is named, the
/// best-ranked): about 5 requests. A film where none of those agrees on runtime keeps going to
/// <see cref="DetailCeiling"/> candidates, which is the only way the right film is found when it is neither
/// popular nor named exactly as the sheet names it, and costs up to about 21. The matched film's details
/// and its credits (genres, top-billed cast) are reused for its record, not refetched: the cast comes out of the same
/// credits response that gave the directors. A payload past its refresh window, and a film the store forces an id for,
/// take details, genres, cast and the US certification from one <c>append_to_response=credits,release_dates</c>
/// request. The certification is stored in the payload as a <see cref="CertificationLookup"/> and published as the
/// record's <c>Cert</c> and <c>CertChecked</c>; a payload no request has looked at yet publishes neither, and a
/// lookup that found nothing publishes <c>CertChecked</c> alone. A search's candidate fetches append the
/// <c>release_dates</c> block too, at no extra request, and only the chosen film's block is parsed; a fetch that carries
/// no block keeps whatever the stored payload already recorded.</para>
/// <para><b>Budget.</b> A budget trip mid-row makes that row's lookup incomplete: an exhausted client's empty or
/// partial answer is indistinguishable from "TMDB has no such film". The scored result is still used for this
/// run, but it is never cached, so the next run redoes the row instead of suppressing the film for 30 days.</para>
/// <para><b>Freshness.</b> A stored payload older than <see cref="RefreshPolicy.Window"/> is refetched, whatever the
/// index says. If it cannot be (budget spent) the stale copy is used for this run rather than a blank card.</para>
/// <para><b>Cross-row rules.</b> Some conflicts only show once every row is resolved: two rows holding one TMDB id, two
/// holding one key. After the loop, <see cref="CatalogReconciler"/> rejects a row that took another film's id, collapses
/// rows that still share a key, and notes a probable duplicate. It is a pure post-pass: it makes no request, so it
/// spends none of the TMDB budget. Its review lines come first in <see cref="MoviePipelineResult.ReviewQueue"/>.</para>
/// <para><b>Failures.</b> None of these are caught here. Transport faults, a bad status and a body that is not JSON
/// arrive as <see cref="HttpRequestException"/>. A details body that parses but whose typed members have the wrong
/// shape (<c>genres</c>, <c>belongs_to_collection</c>), and a search response with no <c>results</c> array, arrive as
/// <see cref="Tmdb.TmdbShapeException"/>: the request succeeded and the body parsed, so it is neither a request
/// failure nor retryable, and TMDB would send the identical body to every retry. Credits whose
/// <c>cast</c> or <c>crew</c> container has the wrong shape throw <see cref="InvalidDataException"/>, so a changed
/// TMDB response stops the run instead of caching a blank cast; a single unreadable cast member is skipped instead. So is a
/// winner's malformed <c>release_dates</c>: that title is recorded as never checked and counted in
/// <see cref="TmdbClient.CertificationsSkipped"/>, because a certification is additive and the genre filter does not depend on it.
/// A malformed sheet runtime throws <see cref="FormatException"/> before any request is made. The cache index lives in
/// memory until the caller saves it, so a caller that wants the work kept across a failure must call
/// <see cref="CacheStore.SaveAsync"/> in a <c>finally</c>.</para>
/// </remarks>
/// <param name="progress">
/// Told how far the pass has got as each row finishes, for the caller's periodic progress line. Optional, and the pass
/// does nothing with it but count: a seeding run is 40 to 70 minutes long and this is the only sign it is moving.
/// </param>
public sealed class MoviePipeline(
    TmdbClient tmdb, CacheStore cache, Func<DateTimeOffset> clock, IProgress<PassProgress>? progress = null)
{
    /// <summary>
    /// How many candidates are enriched before the pass is content with what it has: the cost every film
    /// that already resolves goes on paying, and no more.
    /// </summary>
    internal const int DetailFloor = 3;

    /// <summary>
    /// And how many it will enrich while nothing it has seen can win. TMDB answers a search with 20 results
    /// and is never paged here, so this is a ceiling on the extra cost, not a page size.
    /// </summary>
    internal const int DetailCeiling = 10;

    public async Task<MoviePipelineResult> RunAsync(
        IReadOnlyList<SheetRow> rows,
        BoundStore bound,
        CancellationToken ct)
    {
        var resolved = new List<ResolvedFilm>(rows.Count);
        var genreNames = new SortedDictionary<int, string>();   // only ids a record actually carries
        var now = clock();

        // Stable order so a budgeted run resumes predictably rather than arbitrarily.
        // Runtime breaks title ties, so two cuts of one film do not depend on the sheet's row order
        // (Apple's export order is not stable). Parsing it here also means a malformed runtime fails
        // before any request is spent, instead of partway through the run.
        var ordered = rows
            .Select(r => (Row: r, Title: TitleNormalizer.Normalize(r.Title), Runtime: RuntimeParser.FilmMinutes(r.Runtime)))
            .OrderBy(x => x.Title.Value, StringComparer.Ordinal)
            .ThenBy(x => x.Runtime)
            .ToList();

        var done = 0;
        foreach (var (row, title, runtime) in ordered)
        {
            ct.ThrowIfCancellationRequested();

            var directors = TitleNormalizer.NormalizeDirectors(row.Directors);
            var key = IdentityKey.ForFilm(title, runtime, directors);

            // One pass per record the store asks for, and exactly one when it asks for nothing. The key above
            // is the ROW's and stays the row's: an override corrects the catalog, not the sheet, so the cache
            // lookup and the search are unaffected by it.
            IReadOnlyList<RecordOverride?> wanted =
                bound.Films.TryGetValue(key, out var entry) ? [.. entry.Records] : [null];

            for (var i = 0; i < wanted.Count; i++)
                resolved.Add(await ResolveAsync(row, title, runtime, directors, key, wanted[i], i + 1, genreNames, now, ct));

            // After the records, so the count still means rows FINISHED. An expanded row is one row.
            progress?.Report(new PassProgress { Done = ++done, Total = ordered.Count });
        }

        // Rules that compare one row with another can only run once every row is resolved. A pure post-pass: it holds
        // no client and makes no request, because the TMDB budget is the owner's and spending any of it here is a defect.
        var reconciled = CatalogReconciler.Reconcile(resolved);

        // The rules' lines FIRST, then the loop's in row order. The job summary shows only the first 150 lines of the film
        // section and the real queue is longer, so lines put last would be exactly the ones it cuts. A rejected row's own
        // line has already been replaced by the reconciler: the one it had became false.
        var review = reconciled.Notes.Concat(reconciled.Films.Select(f => f.ReviewLine).OfType<string>()).ToList();

        // Built from the resolved rows rather than the records: the sheet row is what the owner recognises.
        var hidden = reconciled.Hidden
            .Select(f => ResolvedFilm.Line(f.Row, "hidden by the record store, so it was not published"))
            .ToList();

        return new MoviePipelineResult(
            [.. reconciled.Films.Select(f => f.Record)], review, tmdb.RequestsUsed, tmdb.BudgetExhausted, genreNames, hidden);
    }

    private static string Describe(MatchOutcome outcome, double confidence, int? tmdbId)
        => $"{outcome} at {confidence.ToString("0.00", CultureInfo.InvariantCulture)}, " +
           $"id {tmdbId?.ToString(CultureInfo.InvariantCulture) ?? "none"}";

    private sealed record Enrichment(
        IReadOnlyList<MovieCandidate> Candidates,
        IReadOnlyDictionary<int, TmdbMovie> Details,
        IReadOnlyDictionary<int, IReadOnlyList<TmdbCastMember>> Cast,
        IReadOnlyDictionary<int, TmdbMovieWithReleases> Releases);

    private async Task<Enrichment> EnrichCandidatesAsync(
        IReadOnlyList<MovieCandidate> candidates, NormalizedTitle title, int sheetRuntime, CancellationToken ct)
    {
        // Runtime and director carry 0.70 of the score but search results hold neither. Details
        // (which carry the runtime) are fetched in Rank's order. Credits (the directors) cost the same
        // again, so they are fetched only where they can still matter: runtime alone rules out most
        // candidates, and director is a confirmation.
        var details = new Dictionary<int, TmdbMovie>();
        var cast = new Dictionary<int, IReadOnlyList<TmdbCastMember>>();
        var releases = new Dictionary<int, TmdbMovieWithReleases>();
        var enriched = new List<MovieCandidate>();

        foreach (var c in Rank(candidates, title))
        {
            if (tmdb.BudgetExhausted || enriched.Count == DetailCeiling) break;

            // Past the floor, keep paying only while nothing enriched so far agrees on runtime. Runtime is
            // 0.40 of the score and the one signal a search result cannot carry, so a pass that has not
            // found one has no candidate that can be accepted, whatever its director turns out to be. This
            // is where the films that scored 0.0 were lost: with the list cut to three by popularity, an
            // exact match on title, runtime AND director was never fetched, so it was never scored. Home
            // Alone, Batman, Spider-Man, Seven and Transformers were all of them this.
            if (enriched.Count >= DetailFloor
                && enriched.Any(e => MatchScorer.RuntimeAgrees(e.RuntimeMinutes, sheetRuntime)))
                break;

            var got = await tmdb.GetMovieWithReleasesAsync(c.TmdbId, ct);
            var movie = got?.Movie;
            if (got is not null)
            {
                details[c.TmdbId] = got.Movie;
                releases[c.TmdbId] = got; // unparsed: only the winner's block is read
            }
            enriched.Add(c with { RuntimeMinutes = movie?.Runtime });
        }

        if (enriched.Count == 0) return new Enrichment(candidates, details, cast, releases);

        var wantsCredits = enriched
            .Select(c => MatchScorer.RuntimeAgrees(c.RuntimeMinutes, sheetRuntime))
            .ToArray();

        // Every candidate named exactly like the film (folded on both sides) gets its credits,
        // whether or not its runtime agrees. An edition cut is routinely listed on TMDB at a very
        // different length, a decoy that happens to land within tolerance must not be the only
        // candidate whose director is known, and two films that share a name (a remake) can only be
        // told apart by director. The usual pass holds three candidates, so this adds at most two
        // requests to the typical one. When nothing agrees and nothing is named, the best-ranked
        // candidate is the last resort, so a director signal survives a missing or wrong runtime.
        var anyNamed = false;
        for (var i = 0; i < enriched.Count; i++)
        {
            if (!MatchScorer.TitleAgrees(enriched[i].Title, title)) continue;

            wantsCredits[i] = true;
            anyNamed = true;
        }

        if (!anyNamed && !wantsCredits.Contains(true)) wantsCredits[0] = true;

        for (var i = 0; i < enriched.Count; i++)
        {
            if (!wantsCredits[i] || tmdb.BudgetExhausted) continue;

            // The same single request also carries the cast. Keep it: it is paid for, and the stored payload
            // cannot recover it later.
            var credits = await tmdb.GetCreditsAsync(enriched[i].TmdbId, CachePayload.CastLimit, ct);
            enriched[i] = enriched[i] with { Directors = credits?.Directors ?? [] };
            if (credits is not null) cast[enriched[i].TmdbId] = credits.Cast;
        }

        return new Enrichment(enriched, details, cast, releases);
    }

    /// <summary>
    /// The order candidates are enriched in: the ones TMDB names exactly as the sheet does first, then the
    /// ones released in the year the sheet's title hints at, then the most popular.
    /// </summary>
    /// <remarks>
    /// Popularity alone decided this, and popularity is the one signal the scorer refuses to score. For a
    /// title as common as Batman or Home Alone it ranks sequels, documentaries and same-named unrelated films
    /// above the film itself, and the pass then never fetched the runtime that would have settled it. Ordering
    /// on the signals the scorer DOES use costs nothing: both are already in the search result. OrderBy is
    /// stable, so candidates that tie keep TMDB's own relevance order.
    /// </remarks>
    private static IEnumerable<MovieCandidate> Rank(
        IReadOnlyList<MovieCandidate> candidates, NormalizedTitle title)
        => candidates
            .OrderByDescending(c => MatchScorer.TitleAgrees(c.Title, title))
            .ThenByDescending(c => title.YearHint is { } y && c.Year == y)
            .ThenByDescending(c => c.Popularity);

    /// <summary>
    /// The film's details and cast for its record. Details fetched this run are the freshest there are and replace
    /// the stored copy. Otherwise the stored copy is used while it is inside the refresh window, and
    /// refetched (details, genres and cast in one request) once it is not. If it cannot be refetched, a stale
    /// copy still beats a blank card.
    /// </summary>
    /// <remarks>
    /// <c>Cast == null</c> in a payload means "never recorded" (credits skipped by the gate, or a budget trip), and
    /// is fetched once when a request can be spared. <c>[]</c> means TMDB has none, and is not asked for again.
    /// </remarks>
    private async Task<StoredMovie?> LoadDetailsAsync(
        int id, TmdbMovie? fresh, IReadOnlyList<TmdbCastMember>? freshCast, CertificationLookup? freshCert,
        DateTimeOffset now, CancellationToken ct)
    {
        var path = CachePayload.PathFor(id);
        StoredMovie current;
        var changed = true;

        StoredMovie? stored;
        try { stored = await cache.ReadPayloadAsync<StoredMovie>(path, ct); }
        catch (JsonException) { stored = null; } // a write cut short: refetch and overwrite it rather than fail every later run

        if (fresh is not null)
        {
            // A lookup the search fetched wins. When it carried none (a body with no release_dates block), what the
            // stored copy already knew is kept: overwriting it with "nothing has looked yet" would hand a title the
            // backfill had finished back to it, and it would be paid for a second time.
            current = new StoredMovie(now, fresh, freshCast, freshCert ?? stored?.Certification);
        }
        else
        {
            if (stored?.Movie is not null && !RefreshPolicy.NeedsRefresh(stored.FetchedUtc, now))
            {
                current = stored;
                changed = false;
            }
            else if (!tmdb.BudgetExhausted && await tmdb.GetMovieWithCreditsAsync(id, CachePayload.CastLimit, ct) is { } fetched)
            {
                // A body with no release_dates block gives a null lookup (never checked), which must not wipe
                // what the copy being replaced had already recorded.
                current = new StoredMovie(now, fetched.Movie, fetched.Cast, fetched.Certification ?? stored?.Certification);
            }
            else
            {
                return stored;
            }
        }

        if (current.Cast is null && !tmdb.BudgetExhausted)
        {
            var credits = await tmdb.GetCreditsAsync(id, CachePayload.CastLimit, ct);
            if (credits is not null || !tmdb.BudgetExhausted) // null and still within budget: TMDB has none
            {
                current = current with { Cast = credits?.Cast ?? [] };
                changed = true;
            }
        }

        if (changed) await cache.WritePayloadAsync(path, current, ct);
        return current;
    }

    /// <summary>
    /// One published record: the store's decision if it has one, otherwise the cache, otherwise a search.
    /// </summary>
    /// <param name="sheetRuntime">The row's runtime. The cache lookup and the search use THIS, never the override's.</param>
    /// <param name="key">The row's identity key, already computed. Also the store's binding key.</param>
    /// <param name="over">The store's record for this one output record, or null when the store says nothing.</param>
    /// <param name="position">The record's 1-based place in its store entry, 1 when there is none. It keeps unmatched records of one row apart.</param>
    private async Task<ResolvedFilm> ResolveAsync(
        SheetRow row, NormalizedTitle title, int sheetRuntime, string directors, string key,
        RecordOverride? over, int position,
        SortedDictionary<int, string> genreNames, DateTimeOffset now, CancellationToken ct)
    {
        int? tmdbId = null;
        var confidence = 0d;
        TmdbMovie? fresh = null;   // the chosen film's details, when this run's search already fetched them
        IReadOnlyList<TmdbCastMember>? freshCast = null; // and its cast, when the credits gate fetched them
        CertificationLookup? freshCert = null; // and its certification, parsed from ITS block alone
        string? reviewNote = null; // why a human should look at this row, when one should
        var fromOverride = false;  // the owner forced this id, which no later rule may withdraw

        // The record store is the only way an id is forced: it comes ahead of the cache and the search, and
        // nothing later may withdraw it. The Overrides tab it replaced was retired in Task 7.
        if (over?.TmdbId is { } asserted)
        {
            tmdbId = asserted;
            confidence = 1d;
            fromOverride = true;
        }
        else if (over?.Candidates is { Length: > 0 } choices)
        {
            // He saw these and did not choose. A search would find the same ones, so none is made: the record
            // stays unmatched (I == 0, Mc == 0), carries the "Not matched" badge, and this line is where he
            // comes back to finish the decision.
            reviewNote =
                $"record store: {choices.Length.ToString(CultureInfo.InvariantCulture)} candidate(s), none chosen: " +
                string.Join(", ", choices.Select(c => c.ToString(CultureInfo.InvariantCulture)));
        }
        else if (cache.Resolve(key, title.Value, sheetRuntime, directors, now) is { } hit)
        {
            // On an alias hit this is the SOURCE entry, so its Key and RuntimeMinutes are not
            // ours. Only the answer (TmdbId, Confidence) is meaningful here.
            tmdbId = hit.TmdbId;
            confidence = hit.Confidence;

            // A flagged match is still waiting for a human, so it must not drop out of the queue
            // the moment it is cached. Accepted matches start at AcceptThreshold; a store-forced id is 1.0.
            if (tmdbId is null) reviewNote = "unmatched";
            else if (confidence < MatchScorer.AcceptThreshold)
                reviewNote = Describe(MatchOutcome.Flagged, confidence, tmdbId);
        }
        else if (string.IsNullOrWhiteSpace(title.Cleaned))
        {
            // Cleaned is empty when a title was nothing but a parenthetical; searching
            // TMDB for an empty string burns a request and returns noise.
            reviewNote = "unmatched";
        }
        else if (tmdb.BudgetExhausted)
        {
            reviewNote = "not searched, request budget spent";
        }
        else
        {
            var candidates = await tmdb.SearchMoviesAsync(title.Cleaned, title.YearHint, ct);
            var enrichment = await EnrichCandidatesAsync(candidates, title, sheetRuntime, ct);
            var match = MatchScorer.Score(title, sheetRuntime, row.Directors, enrichment.Candidates);

            tmdbId = match.TmdbId;
            confidence = match.Confidence;
            if (tmdbId is { } matched)
            {
                enrichment.Details.TryGetValue(matched, out fresh);
                enrichment.Cast.TryGetValue(matched, out freshCast);

                // Parsed here, for the winner only: a loser's block is never read at all. A winner's malformed block
                // is a never-checked title and a count, not a halt: see TmdbClient.CertificationsSkipped.
                if (enrichment.Releases.TryGetValue(matched, out var winner)) freshCert = tmdb.CertificationOf(winner);
            }

            // BudgetExhausted flips inside the call that hits the ceiling, so it can only be read
            // AFTER the lookups. An exhausted client returns the same empty or half-enriched result
            // as "TMDB has no such film". That result is still used for this run (the requests are
            // already paid for) but must never be cached: it would suppress the film for 30 days.
            var complete = !tmdb.BudgetExhausted;
            if (complete)
                cache.Put(new CacheEntry(key, tmdbId, confidence, now,
                                         Negative: tmdbId is null, title.Value, sheetRuntime, directors));

            if (match.Outcome != MatchOutcome.Accepted)
                reviewNote = !complete && tmdbId is null
                    ? "not resolved, request budget spent"
                    : Describe(match.Outcome, confidence, tmdbId);
        }

        // The PUBLISHED runtime, which the store may have corrected. BuildRecordAsync sets both Rt and K from
        // it, so an expanded row's four records get four runtimes and four distinct keys.
        var published = over?.Runtime ?? sheetRuntime;

        var (record, tmdbTitle) = await BuildRecordAsync(
            row, title, published, key, position, tmdbId, confidence, fresh, freshCast, freshCert, genreNames, now, ct);

        // Kept beside the record, not on it: the cross-row rules need the sheet row, the identity key and the
        // title TMDB gave the film, and the published record carries none of them.
        return new ResolvedFilm(Apply(over, record), row, title, key, tmdbTitle, fromOverride, reviewNote, position,
            Hidden: over?.Hidden ?? false);
    }

    /// <summary>
    /// The record with the store's field overrides laid over it.
    /// </summary>
    /// <remarks>
    /// <para><b>Returns the record untouched when the store says nothing</b>, which is the overwhelming majority
    /// and the reason this is an early return rather than a chain of <c>?? record.X</c>: a row with no entry
    /// must come out byte-for-byte as it did before this task, including a title with a stray space in it.</para>
    /// <para><b>Identity, key, runtime and every TMDB-derived field are absent here.</b> <c>I</c>, <c>K</c>,
    /// <c>Rt</c> and <c>Mc</c> are set by the caller; the poster, backdrop, genres, vote, overview, tagline,
    /// cast and collection have no override by design, because a wrong one of those means a wrong MATCH.</para>
    /// <para><b><c>Rel</c> IS THE ONE TMDB-DERIVED FIELD THIS METHOD TOUCHES, and the store cannot set it --
    /// only clear it.</b> No entry in the store carries a release date; an overridden YEAR withdraws TMDB's,
    /// for the reason stated on the assignment below and argued in full on <see cref="MovieRecord.Rel"/>.
    /// A row the store says nothing about still comes out byte-for-byte unchanged, because the early return
    /// above never reaches this.</para>
    /// </remarks>
    private static MovieRecord Apply(RecordOverride? over, MovieRecord record)
    {
        if (over is null) return record;

        var display = over.Titles?.Display?.Trim() is { Length: > 0 } chosen ? chosen : record.T;
        var givenSort = over.Titles?.Sort?.Trim() is { Length: > 0 } given ? given : null;
        var sort = givenSort ?? SortTitle.From(display);

        return record with
        {
            T = display,
            // Omitted when it would only repeat the display title: a consumer sorts on Srt ?? T.
            Srt = sort == display.Trim() ? null : sort,
            // HE TYPED IT, as against the pipeline stripping a leading article. Captured here because downstream
            // the two are one string. Null and never false, see MovieRecord.SrtOwn, and null when Srt itself is
            // omitted, since there is then nothing to report.
            SrtOwn = givenSort is not null && sort != display.Trim() ? true : null,
            Fr = over.Franchise?.Trim() is { Length: > 0 } franchise ? franchise : null,
            Y = over.Year ?? record.Y,
            // AN OVERRIDDEN YEAR PUBLISHES NO RELEASE DATE. Owner decision, 2026-12-22: the override states
            // that TMDB matched the wrong edition, so TMDB's release date is the date of a DIFFERENT artefact
            // and the catalogue holds none for the film this record is about. It is withheld here rather than
            // downstream because the published record keeps no note of where Y came from -- see
            // MovieRecord.Rel, which carries the whole argument and why reconstructing this in the markup
            // would be a different rule. Nothing marks that a date was withheld.
            //
            // THIS DOES NOT GENERALISE TO EPISODES. An episode correction OVERWRITES the air date itself
            // (TvPipeline.Overwritten), so a corrected episode's published Air is the owner's own value and
            // there is no mismatch to suppress.
            Rel = over.Year is null ? record.Rel : null,
            Dir = over.Directors is { } directors
                ? directors.Split('&', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries)
                : record.Dir,
            Ag = over.AppleGenre ?? record.Ag,
            Own = over.PurchaseInfo ?? record.Own,
            // Copied, not aliased: the store's dictionary is the parsed file's and must not be handed to a
            // serializer that another record also holds a reference to.
            Ex = over.Extra is { Count: > 0 } extra ? new Dictionary<string, string>(extra) : null,
        };
    }

    /// <returns>
    /// The record, and the title TMDB gives the film it matched (null when unmatched, or when its details never loaded).
    /// The record's own <c>T</c> is the sheet's title, so the TMDB one would otherwise be lost.
    /// </returns>
    private async Task<(MovieRecord Record, string? TmdbTitle)> BuildRecordAsync(
        SheetRow row, NormalizedTitle title, int runtime, string identityKey, int position,
        int? tmdbId, double confidence, TmdbMovie? fresh, IReadOnlyList<TmdbCastMember>? freshCast, CertificationLookup? freshCert,
        SortedDictionary<int, string> genreNames, DateTimeOffset now, CancellationToken ct)
    {
        var stored = tmdbId is { } id ? await LoadDetailsAsync(id, fresh, freshCast, freshCert, now, ct) : null;
        var details = stored?.Movie;
        var genres = details?.Genres ?? [];
        foreach (var genre in genres) genreNames.TryAdd(genre.Id, genre.Name);
        var collection = details?.BelongsToCollection?.Name?.Trim();

        // THE YEAR AND THE PUBLISHED RELEASE DATE COME OUT OF ONE READ, which is the whole reason this is a
        // statement and not two expressions. The byline's year IS the first four characters of the date the
        // detail page's Released row prints, so for every cached film the two surfaces are literally the same
        // string and cannot drift; sourced separately they would agree until the day they did not.
        //
        // A DATE WHOSE FIRST FOUR CHARACTERS ARE NOT A YEAR PUBLISHES NO DATE EITHER. The year then falls back
        // to the sheet's hint, and publishing the string beside a year it did not produce is exactly the drift
        // above. So the one condition answers both, and MovieRecord.Rel's "Y is this string's first four
        // characters" holds for every record that carries one.
        int? year;
        string? released = null;

        if (details?.ReleaseDate is { Length: >= 4 } d && int.TryParse(d[..4], out var y))
        {
            year = y;
            released = d;
        }
        else
        {
            year = title.YearHint;
        }

        var (cert, certChecked) = CertificationFields.From(stored?.Certification);

        var record = new MovieRecord(
            I: tmdbId ?? 0,
            K: RecordKey.ForFilm(tmdbId, runtime, identityKey, position),
            T: row.Title,
            Y: year,
            Rt: runtime,
            P: details?.PosterPath,
            B: details?.BackdropPath,
            G: [.. genres.Select(g => g.Id)],
            Ag: row.Genre,
            Vote: details?.VoteAverage ?? 0d,
            Dir: row.Directors.Split('&', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries),
            Ov: details?.Overview,
            Tag: details?.Tagline,
            Cast: [.. (stored?.Cast ?? []).Select(m => new CastMember(m.Name, m.Character ?? string.Empty, m.ProfilePath))],
            Col: string.IsNullOrEmpty(collection) ? null : collection,
            Own: string.IsNullOrWhiteSpace(row.PurchaseInfo) ? null : row.PurchaseInfo,
            // An unmatched film is always 0, even when its best candidate scored a little: the
            // scorer reports that sub-threshold score, but no match was made.
            Mc: tmdbId is null ? 0d : Math.Round(confidence, 4),
            Srt: DerivedSortTitle(row.Title),
            Cert: cert,
            CertChecked: certChecked,
            Rel: released);

        return (record, details?.Title);
    }

    /// <summary>
    /// The sort title when it differs from the display title, and null when it would only repeat it -- which is
    /// the great majority, so the payload grows only for the titles that need it. A consumer sorts on
    /// <c>Srt ?? T</c>.
    /// </summary>
    /// <remarks>
    /// <b>THE QUANTITY ABOVE IS WHAT THIS METHOD RETURNS, AND IT IS NOT THE PUBLISHED <c>srt</c>.</b>
    /// MEASURED on 2026-12-24 by running <see cref="SortTitle.From"/> over every display title in
    /// <c>src/MovieLibrary.Web/wwwroot/data/movies.json</c>: of 1,475 films, 247 (16.7%) get a sort title that
    /// differs from their title, so this method returns NULL for the other 1,228 -- 83.3%, which is what "the
    /// great majority" says. Nothing asserts either number and both move with the sheet.
    /// <para>
    /// <b>"Just over half" is a DIFFERENT quantity, one method away, and saying it here inverted this
    /// paragraph once</b> -- commit <c>71301cc</c>, corrected on 2026-12-24. That figure belongs to the
    /// PUBLISHED field: 750 of the same 1,475 films publish no <c>srt</c> at all (50.8%), and it is so much
    /// larger because the record store's <c>titles.sort</c> overrides what this derived, so hundreds of films
    /// publish a sort title this method never produced. <c>CatalogFilter.SortTitleOf</c> and
    /// <c>CatalogFilterTests</c>' fixture parameter doc both state the published figure, and both are right
    /// where they stand. Do not reconcile the three: two of them are about the payload and this one is not.
    /// </para>
    /// <para>
    /// The comparison is against the TRIMMED display title, not the raw cell. <c>SortTitle.From</c> trims, so
    /// comparing against the raw value would write an <c>srt</c> for every row whose title carries a stray
    /// leading or trailing space -- potentially hundreds of records gaining a field that says nothing.
    /// </para>
    /// </remarks>
    private static string? DerivedSortTitle(string displayTitle)
    {
        var display = displayTitle.Trim();
        var sort = SortTitle.From(display);

        return sort == display ? null : sort;
    }
}
