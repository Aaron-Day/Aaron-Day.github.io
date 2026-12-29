using System.Net;
using MovieLibrary.Core.Identity;
using MovieLibrary.Core.Models;
using MovieLibrary.Core.Parsing;
using MovieLibrary.Core.Sheets;
using MovieLibrary.Core.Store;
using MovieLibrary.Core.Text;
using MovieLibrary.Core.Throttling;
using MovieLibrary.Core.Tmdb;
using MovieLibrary.Enrich.Caching;
using MovieLibrary.Enrich.Config;
using MovieLibrary.Enrich.Emit;
using MovieLibrary.Enrich.Pipeline;
using MovieLibrary.Enrich.Reporting;
using MovieLibrary.Enrich.Sheets;
using MovieLibrary.Enrich.Store;
using MovieLibrary.Enrich.Tmdb;

namespace MovieLibrary.Enrich.Run;

/// <summary>
/// One run of the tool: read the Sheet, enrich it from TMDB (or synthesise it, in fixture mode), write the static JSON,
/// and report. <c>Main</c> is a shell over this; everything it touches comes in through <see cref="RunServices"/>, so a
/// test runs the whole thing with a stub Sheet, a stub TMDB and a frozen clock. Single use.
/// </summary>
/// <remarks>
/// <para><b>Exit codes.</b> 0 when a catalog was written, 1 on any fatal error. A budget stop is not an error (it is the
/// normal development path): it exits 0, but the result is never <see cref="RunResult.Deployable"/>, the summary says the
/// catalog is incomplete, and <c>GITHUB_OUTPUT</c> carries <c>deployable=false</c> for the deploy gate in
/// <c>.github/workflows/main.yml</c>.</para>
/// <para><b>Any exception out of <c>CatalogWriter.WriteAsync</c> means do not deploy.</b> The publish is ordered and
/// retried but not atomic across files, so a failure that surfaces once the moves have begun can leave the output
/// folder mixing new and stale files. One that surfaces while staging published nothing at all and left the previous
/// build untouched: the writer says which (<c>CatalogWriter.MovesBegan</c>), and only the wording differs.</para>
/// <para><b>The cache is saved in a <c>finally</c>, under no token.</b> Every TMDB response already paid for is in it.
/// It is saved with <see cref="CancellationToken.None"/>: a run that is being canceled is exactly when the save matters,
/// and a canceled token would write nothing. It is not saved when it was never loaded and holds nothing (a forced run
/// that died at once would otherwise replace the real index with an empty one), and it is not entered at all when loading
/// failed, so a corrupt index is left as it was for the operator.</para>
/// <para><b>One clock.</b> <see cref="RunServices.Now"/> feeds the TMDB client, both pipelines and <c>meta.builtUtc</c>.</para>
/// </remarks>
public sealed class EnrichRun(EnrichOptions options, RunServices services)
{
    private enum Phase { Starting, Sheet, Cache, Films, Series, Publishing, Backfill }

    /// <summary>
    /// How many titles between progress lines in each pass. Chosen for the real library (1,457 films, 122 series): about
    /// fifteen lines and about seven over a 40-to-70-minute seed, which is a readable trickle rather than a log nobody
    /// can read. They go to stdout only; the job summary is not affected by them.
    /// </summary>
    internal const int FilmsPerProgressLine = 100;

    /// <inheritdoc cref="FilmsPerProgressLine"/>
    internal const int SeriesPerProgressLine = 20;

    private Phase _phase = Phase.Starting;

    /// <summary>
    /// This run's TMDB client, once there is one. <see cref="FailAsync"/> reads its budget state, so a run that spent
    /// the budget in the film phase and then failed in the series phase does not report <c>stopped_on_budget=false</c>.
    /// A fixture run never builds one and can never stop on the budget.
    /// </summary>
    private TmdbClient? _tmdb;

    /// <summary>
    /// The cache was saved, or had nothing worth saving. Reported for every outcome, the failures that never reach the
    /// cache included: nothing was lost in those, so it stays true.
    /// </summary>
    private bool _cacheSaved = true;

    /// <summary>A fatal error already put into words. Thrown from deep inside the run, reported once, at the top.</summary>
    private sealed class FatalRunException(string headline, string advice) : Exception(headline)
    {
        public string Advice { get; } = advice;
    }

    /// <summary>Everything the publish step needs, from either source.</summary>
    private sealed record Catalog(
        IReadOnlyList<MovieRecord> Movies, IReadOnlyList<ShowRecord> Shows, ReviewQueue Review,
        IReadOnlyDictionary<int, string> Genres, int RequestsUsed, bool StoppedOnBudget, int CastMembersSkipped, int CertificationsSkipped, bool Fixtures,
        IReadOnlyList<string> Hidden);

    public async Task<RunResult> RunAsync(CancellationToken ct)
    {
        try
        {
            return await RunCoreAsync(ct);
        }
        catch (FatalRunException ex)
        {
            return await FailAsync(ex.Message, ex.Advice);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            return await FailAsync("Canceled.",
                "Nothing was published. Responses already fetched were saved to the cache, so a re-run continues from here.");
        }
        catch (TaskCanceledException ex) when (!ct.IsCancellationRequested)
        {
            // Not the caller stopping the run but an HttpClient timeout: it cancels the client's own token and leaves
            // ct untouched, so the arm above declines it and without this one it reaches the catch-all and prints a
            // stack trace. TmdbClient normalizes its own timeouts into HttpRequestException; the Sheet client does not,
            // so the phase picks the words here the same way it does for a request that failed outright.
            return await FailAsync($"Enrichment failed: {DescribeTimeout(_phase == Phase.Sheet)} ({ex.Message})",
                                   "Nothing was written.");
        }
        catch (SheetAccessException ex)
        {
            return await FailAsync($"FATAL: {ex.Message}",
                "The Sheet must stay link-shared (anyone with the link can view) for the anonymous CSV endpoint to work. " +
                "Nothing was written.");
        }
        catch (SheetSchemaException ex)
        {
            return await FailAsync($"FATAL: {ex.Message}",
                "A tab was renamed or its columns changed, so the Sheet no longer has the layout this tool reads. " +
                "Check the tab names and the column headers. Nothing was written.");
        }
        catch (HttpRequestException ex)
        {
            // TmdbClient normalizes every TMDB failure into HttpRequestException, and the Sheet client lets Google's through.
            // The same exception type means different things in the two phases, so the phase picks the words.
            var reason = _phase == Phase.Sheet ? DescribeSheetFailure(ex) : DescribeTmdbFailure(ex);
            return await FailAsync($"Enrichment failed: {reason} ({ex.Message})", "Nothing was written.");
        }
        catch (TmdbShapeException ex)
        {
            // A request that SUCCEEDED and a body that parsed, so neither the HttpRequestException arm above nor its
            // advice about credentials and rate limits fits, and the InvalidDataException arm below would send the
            // owner to fix a title on the Shows tab. The advice is the same in every phase because the cause is:
            // TMDB's response no longer matches the typed models, and only a code change answers that.
            return await FailAsync($"FATAL: {ex.Message}",
                "The typed models under src/MovieLibrary.Core/Tmdb no longer match what TMDB sends. The run stopped " +
                "rather than publish a catalog with silent gaps, and the requests it had already spent are in " +
                "enrich-cache/ so the next run does not pay for them again. Nothing was written.");
        }
        catch (CatalogWriter.AttributionException ex)
        {
            // Ahead of the InvalidDataException arm, whose Publishing advice is about the Shows tab: this is the one
            // guard in the writer that no cell on the Sheet can trip or fix.
            return await FailAsync($"FATAL: {ex.Message}",
                "TMDB's terms fix the sentence, so this is a code change to revert, not something to correct on the " +
                "Sheet: pass CatalogMeta.TmdbAttribution. Nothing was written.");
        }
        catch (InvalidDataException ex)
        {
            return await FailAsync($"FATAL: {ex.Message}", _phase switch
            {
                Phase.Cache => "Delete the cache index (or restore it from git) to rebuild it at full request cost. Nothing was written.",
                Phase.Films => "TMDB sent a response in a shape this tool does not expect, and the run stopped on purpose rather " +
                               "than publish a catalog with silent gaps. Nothing was written.",
                // Every InvalidDataException these two phases can raise is a slug guard, and it stays that way only
                // because a TMDB response-shape fault is a TmdbShapeException caught above: TvPipeline's two (empty or
                // leading-hyphen slug, and two series sharing one) and CatalogWriter's two (a slug that cannot name a
                // file, and two that collide case-insensitively). A slug is Slug.From(the Shows tab's series name) and
                // nothing else: TvPipeline computes it and checks it BEFORE bound.Series is ever read, and Apply never
                // writes Slug - "a store entry may relabel a series but never move it". So no entry in
                // record-store.json can resolve one of these, and naming it here sent the owner to add an entry,
                // re-run, and get a byte-identical FATAL with no hint why.
                Phase.Series or Phase.Publishing =>
                    "Fix the title on the Shows tab, then re-run. Nothing was written.",
                _ => "Nothing was written."
            });
        }
        catch (Exception ex)
        {
            Warn(ex.StackTrace);
            return await FailAsync($"Enrichment failed: {ex.GetType().Name}: {ex.Message}", "Nothing was written.");
        }
    }

    private async Task<RunResult> RunCoreAsync(CancellationToken ct)
    {
        // Known before the Sheet is even fetched, so a missing secret costs nothing. A fixture run and a
        // print-keys run are let through: neither is allowed to make a request, and EnrichOptions.Load has
        // already emptied the token for both, so neither could authenticate one if it tried.
        if (!options.Fixtures && !options.PrintKeys && string.IsNullOrWhiteSpace(options.Token))
            throw new FatalRunException("FATAL: TMDB_TOKEN is not set.",
                "Add it to .env locally, or as an Actions *repository* secret in CI. Codespaces secrets are a separate " +
                "store and are not visible here. Nothing was written.");

        // Before the Sheet is fetched: the backfill reads nothing from it, so it must not depend on it or fail on it.
        if (options.BackfillRatings) return await BackfillAsync(ct);

        _phase = Phase.Sheet;
        var sheets = new GoogleSheetClient(services.SheetHttp);

        Say($"Fetching sheet {options.SheetId}...");
        var movieRows = await sheets.FetchMoviesAsync(options.SheetId, ct);
        var showRows = await sheets.FetchShowsAsync(options.SheetId, ct);
        Say($"  {movieRows.Count} films, {showRows.Count} episode rows");

        RequireReadableRuntimes(movieRows);

        // Before the store is read, because this is a diagnostic about the SHEET and has to work when the
        // store is the thing that is broken: an unreadable record-store.json is exactly when its owner needs
        // a key to write into it. After RequireReadableRuntimes, because a row whose runtime cell cannot be
        // read has no identity key to print, and that guard names those rows and says how to fix them.
        if (options.PrintKeys) return await PrintKeysAsync(movieRows, showRows);

        // Read and bound BEFORE the fixture branch on purpose. A fixture run makes no TMDB call, so it is the
        // cheapest possible way to find out that a hand-edited store is malformed, or that an entry now names a
        // row that is no longer on the sheet. Phase 1 ships without the editor, so hand-editing is the way the
        // store is maintained, and this is the check that makes that bearable.
        RecordStore store;
        try
        {
            store = await RecordStoreReader.ReadFileAsync(options.StoreFile, ct);
        }
        catch (RecordStoreException ex)
        {
            throw new FatalRunException($"FATAL: {ex.Message}", "Nothing was written.");
        }

        var bound = StoreBinder.Bind(store, movieRows, showRows);
        Say($"  record store: {bound.Films.Count} film entries, {bound.Series.Count} series entries, " +
            $"{bound.Notes.Count} note(s)");

        // On a real run these reach the owner through ReviewQueue.OverrideNotes and the job summary. A fixture
        // run publishes ReviewQueue.Empty, so they would vanish -- and a fixture run is exactly when the store
        // is being checked.
        if (options.Fixtures) foreach (var note in bound.Notes) Say("  " + note);

        if (options.Fixtures)
        {
            Say("Fixture mode: synthesizing a full catalog, no TMDB calls.");
            var (movies, shows) = FixtureGenerator.Build(movieRows, showRows);
            var synthetic = new Catalog(movies, shows, ReviewQueue.Empty, FixtureGenerator.Genres,
                                          RequestsUsed: 0, StoppedOnBudget: false, CastMembersSkipped: 0, CertificationsSkipped: 0, Fixtures: true,
                                          Hidden: []);
            return await ConcludeAsync(await PublishAsync(synthetic, ct));
        }

        // Everything below this line is a real run: the fixture branch above has already returned.
        RequireAFilmLibrary(movieRows);

        return await RunAgainstTmdbAsync(movieRows, showRows, bound, ct);
    }

    /// <summary>
    /// <c>--backfill-ratings</c>: the certification of every cached title nothing has looked at yet, and nothing else.
    /// </summary>
    /// <remarks>
    /// <b>The cache index is loaded and never saved.</b> There is deliberately no <c>TrySaveCacheAsync</c> here: see
    /// <see cref="BackfillRatings"/> for why a save from this mode is the --force-refresh failure by another route.
    /// The result is never deployable, because no catalog was written; the next ordinary run publishes the ratings
    /// from the payloads this one filled in.
    /// </remarks>
    private async Task<RunResult> BackfillAsync(CancellationToken ct)
    {
        var cache = new CacheStore(options.CacheRoot);
        _phase = Phase.Cache;
        await cache.LoadAsync(ct);       // a corrupt index must reach the operator, as it does for a normal run

        _phase = Phase.Backfill;
        var tmdb = _tmdb = new TmdbClient(
            services.TmdbHttp, options.Token, services.Limiter, new RequestBudget(options.MaxRequests), services.Now);

        var report = await BackfillRatings.RunAsync(
            cache, BackfillRatings.FilmLookup(tmdb), BackfillRatings.SeriesLookup(tmdb),
            BackfillRatings.SeriesIdsOnDisk(options.CacheRoot), BackfillRatings.FilmIdsOnDisk(options.CacheRoot),
            () => tmdb.BudgetExhausted, ct);

        Say($"Backfill: {report.Checked} title(s) checked, {report.Remaining} still to check, " +
            $"{report.Skipped} entr{(report.Skipped == 1 ? "y" : "ies")} skipped (no TMDB id or no payload). " +
            $"{tmdb.RequestsUsed} request(s) used. The cache index was not changed " +
            $"({report.IndexEntriesAfter} entries).");
        if (report.Remaining > 0)
            Say(tmdb.BudgetExhausted
                ? "Stopped on the request budget. Run it again to continue: finished titles are not asked about twice."
                : "Some titles got no answer from TMDB and will be asked about again on the next run.");

        var result = new RunResult(0, tmdb.BudgetExhausted, Deployable: false, CacheSaved: true);
        await WriteOutputsAsync(result);
        return result;
    }

    /// <summary>
    /// Every Movies row's runtime is checked before the first request. One that cannot be read would otherwise abort the
    /// whole film pass with a bare format error naming no row, and a fixture run would die the same way.
    /// </summary>
    private static void RequireReadableRuntimes(IReadOnlyList<SheetRow> movieRows)
    {
        var bad = movieRows.Where(r => !RuntimeParser.TryFilmMinutes(r.Runtime, out _)).ToList();
        if (bad.Count == 0) return;

        throw new FatalRunException(
            $"FATAL: {bad.Count} row(s) on the Movies tab have a runtime that cannot be read: " +
            string.Join("; ", bad.Select(r => $"'{r.Title}' (runtime '{r.Runtime}')")) + ".",
            "A film runtime is written h:mm:ss, such as 1:31:00. Fix the Runtime cell on the Movies tab, then re-run. " +
            "Nothing was spent or written.");
    }

    /// <summary>
    /// A Movies tab that came back with its header and no rows at all. The Sheet client only refuses a body with
    /// nothing in it whatsoever (<c>GoogleSheetClient.FetchAsync</c>), so a renamed tab, a sharing change or a partial
    /// response from Google arrives here as a perfectly valid empty library - and then publishes as one: an empty
    /// <c>movies.json</c>, <c>deployable=true</c>, exit 0, and the live site loses its whole film library behind a
    /// green check mark. Neither genre guard can catch it, because both are about matched films and there are none.
    /// </summary>
    /// <remarks>
    /// <para><b>Zero, not a percentage.</b> One film is a legitimate library and this must not second-guess the
    /// owner's Sheet. A drop floor would be better still - the cache index count is a free prior for "how big was
    /// this library last time" - but the zero case is the catastrophic one and is free.</para>
    /// <para><b>What can reach it.</b> Only a real, non-fixture run with a readable Movies tab: the fixture branch
    /// has returned above, so a synthetic catalog (never deployed, and legitimately empty for an empty Sheet)
    /// cannot trip it, and a tab that failed validation threw a <c>SheetSchemaException</c> before this. It runs
    /// before the first TMDB request, so no budget state exists yet to misread; and a budget stop could not fire it
    /// in any case, because every Sheet row is emitted whether or not it was resolved (<c>MoviePipeline</c>: "Every
    /// row is emitted, matched or not"), so a spent budget cannot turn a real library into zero films. The one state
    /// that fires it is a Movies tab with no data rows.</para>
    /// </remarks>
    private static void RequireAFilmLibrary(IReadOnlyList<SheetRow> movieRows)
    {
        if (movieRows.Count > 0) return;

        throw new FatalRunException(
            "FATAL: the Movies tab has a header row but no films.",
            "Publishing that would replace the site's entire film library with an empty one, so nothing was written " +
            "and nothing was spent. The likely causes are a renamed or moved 'Movies' tab, a change to the Sheet's " +
            "sharing, or an export that ran while the tab was empty. Open the Sheet, check the 'Movies' tab still " +
            "holds the Apple TV export, then re-run: the TMDB cache is untouched, so a good re-run costs nothing extra.");
    }

    // ---- --print-keys --------------------------------------------------------------------------------

    /// <summary>Marks a listed row whose key another row on the same tab carries too.</summary>
    private const string SharedKeyMarker = "  [shared key]";

    /// <summary>
    /// Every row's identity key, and then nothing else: no TMDB request, no record store, no catalog, no job
    /// summary, exit 0.
    /// </summary>
    /// <remarks>
    /// <para><b>Why it exists.</b> An entry in <c>record-store.json</c> names its row by a 40-character SHA-1
    /// over the row's folded title, runtime and directors. Nothing else prints one, so without this, correcting
    /// a bad match means guessing a key, running the tool, and reading the orphan note it comes back with.</para>
    /// <para><b>The Actions outputs are still written.</b> <see cref="WriteOutputsAsync"/>'s own contract is that
    /// every outcome writes them, so a step that finds the file without <c>deployable</c> knows the tool did not
    /// finish. <c>deployable=false</c> is exactly true of a run that published nothing. The job summary is NOT
    /// written: it is a report about a catalog, and there is no catalog.</para>
    /// <para><b>Shared keys are called out.</b> See <see cref="SayShared"/>: a key more than one row carries is
    /// the one key an entry cannot use to correct a single row, and printing it unmarked sends its owner to
    /// write an entry that will not do what he means.</para>
    /// </remarks>
    private async Task<RunResult> PrintKeysAsync(IReadOnlyList<SheetRow> movieRows, IReadOnlyList<SheetRow> showRows)
    {
        Say("Identity keys for every row on the sheet. Paste one into record-store.json as \"identityKey\".");
        Say("");

        // RuntimeParser.FilmMinutes, not TryFilmMinutes: RequireReadableRuntimes has already read every one of
        // these and stopped the run if any could not be read, so a "skip the unreadable ones" arm here would be
        // a branch no run can take. It is the same call MoviePipeline makes when it orders its rows.
        // Ordered as MoviePipeline orders them rather than as the export happens to be: Apple's row order is
        // not stable between exports, and this way two rows that share a key are printed next to each other.
        var films = movieRows
            .Select(r => (Title: TitleNormalizer.Normalize(r.Title), Minutes: RuntimeParser.FilmMinutes(r.Runtime), Row: r))
            .OrderBy(x => x.Title.Value, StringComparer.Ordinal)
            .ThenBy(x => x.Minutes)
            .Select(x => (
                Key: IdentityKey.ForFilm(x.Title, x.Minutes, TitleNormalizer.NormalizeDirectors(x.Row.Directors)),
                Label: $"'{x.Row.Title}' ({x.Row.Runtime}, {x.Row.Directors})"))
            .ToList();

        // Grouped as TvPipeline groups the Shows tab - trimmed, case-insensitively - because what an entry's
        // key addresses is one of those groups and not one episode row.
        var series = showRows
            .Select(r => r.Series.Trim())
            .Where(name => name.Length > 0)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .Order(StringComparer.Ordinal)
            .Select(name => (Key: IdentityKey.ForSeriesName(name), Label: $"'{name}'"))
            .ToList();

        var sharedFilms = SharedKeys(films);
        var sharedSeries = SharedKeys(series);

        foreach (var (key, label) in films)
            Say($"film   {key}  {label}{(sharedFilms.ContainsKey(key) ? SharedKeyMarker : "")}");

        foreach (var (key, label) in series)
            Say($"series {key}  {label}{(sharedSeries.ContainsKey(key) ? SharedKeyMarker : "")}");

        SayShared(sharedFilms, "Movies tab", "row", "rows");
        SayShared(sharedSeries, "Shows tab", "series name", "series names");
        SaySkippedShowRows(showRows);

        // Nothing was built, so nothing is deployable. CacheSaved is true because the cache was never loaded and
        // so there was nothing worth saving, which is what that flag's own doc comment says it means - false
        // would make the workflow warn that a cache had been lost.
        var result = new RunResult(ExitCode: 0, StoppedOnBudget: false, Deployable: false, CacheSaved: true);
        await WriteOutputsAsync(result);
        return result;
    }

    /// <summary>The keys that more than one row carries, each with the label of every row carrying it.</summary>
    private static Dictionary<string, List<string>> SharedKeys(IEnumerable<(string Key, string Label)> rows)
        => rows.GroupBy(r => r.Key, StringComparer.Ordinal)
               .Where(g => g.Count() > 1)
               .ToDictionary(g => g.Key, g => g.Select(r => r.Label).ToList(), StringComparer.Ordinal);

    /// <summary>
    /// The keys no store entry can use to correct one row, said plainly, with every row that carries each.
    /// Silent when there are none.
    /// </summary>
    /// <remarks>
    /// <para><b>This is the point of the flag, not a footnote to it.</b> An entry is bound by key
    /// (<c>StoreBinder</c>) and applied by key (<c>MoviePipeline</c>, <c>TvPipeline</c> look their row's key up
    /// in <c>BoundStore</c>), so an entry written against a key that two rows carry is applied to BOTH of them.
    /// Printing such a key unmarked would send its owner to write an entry that cannot do what he means, and
    /// nothing downstream would tell him: the entry binds, no note is produced, and both rows change together.
    /// </para>
    /// <para><b>No fix is offered because Phase 1 has none.</b> The key is a pure function of the folded title,
    /// the runtime and the folded directors, and the file addresses a row by nothing else. The owner's own
    /// library has such a pair - the two cuts of Blade Runner, which fold to one title, truncate to the same 117
    /// minutes and share a director (<c>IdentityKeyRealLibraryTests</c>).</para>
    /// </remarks>
    private void SayShared(Dictionary<string, List<string>> shared, string tab, string noun, string plural)
    {
        if (shared.Count == 0) return;

        Say("");
        Say($"WARNING: {shared.Count} identity key(s) on the {tab} are carried by more than one {noun}.");
        Say($"A record store entry names its {noun} by that key and is applied to EVERY {noun} the key names, so");
        Say($"an entry on a shared key corrects all the {plural} listed under it and can never correct one of them");
        Say("on its own. Nothing you can write in record-store.json separates them.");

        foreach (var (key, labels) in shared.OrderBy(e => e.Key, StringComparer.Ordinal))
        {
            Say("");
            Say($"  {key}  is carried by {labels.Count} {plural}:");
            foreach (var label in labels) Say($"    {label}");
        }
    }

    /// <summary>
    /// The Shows rows this listing has no key for, counted exactly as <c>TvPipeline.RunAsync</c> counts them.
    /// Silent when there are none.
    /// </summary>
    /// <remarks>
    /// The series projection above drops a row with a blank Series cell, because a series key is a function
    /// of the name and such a row has no name. Saying nothing made a block of malformed rows invisible in the
    /// one diagnostic built to show the owner his sheet: a short listing reads as a short Shows tab. A real
    /// run tells him (<c>TvPipeline</c> puts the same count in the review queue), so a run that spends
    /// nothing has no excuse not to.
    /// </remarks>
    private void SaySkippedShowRows(IReadOnlyList<SheetRow> showRows)
    {
        var blank = showRows.Count(r => string.IsNullOrWhiteSpace(r.Series));
        if (blank == 0) return;

        Say("");
        Say($"NOTE: {blank} row(s) have no series name and were skipped, so this listing has no key for");
        Say("them. A series is keyed on its name and these rows have none. A real run reports the same");
        Say("count in the review queue.");
    }

    private async Task<RunResult> RunAgainstTmdbAsync(
        IReadOnlyList<SheetRow> movieRows, IReadOnlyList<SheetRow> showRows, BoundStore bound, CancellationToken ct)
    {
        var cache = new CacheStore(options.CacheRoot);
        var loaded = false;
        if (!options.ForceRefresh)
        {
            _phase = Phase.Cache;
            await cache.LoadAsync(ct);     // before the try: a corrupt index must reach the operator, not be saved over
            loaded = true;
        }

        JobReport report;
        string? saveError;
        var completed = false;
        try
        {
            report = await PublishAsync(await EnrichAsync(cache, movieRows, showRows, bound, ct), ct);
            completed = true;
        }
        finally
        {
            // Responses already paid for are never thrown away, whatever failed after them.
            saveError = await TrySaveCacheAsync(cache, loaded);
            _cacheSaved = saveError is null;
            if (saveError is not null && !completed) Warn($"ALSO: {saveError}");
        }

        // The catalog is sound: the writer publishes in order with meta.json last, so a published run published all of
        // it. Losing this run's new cache entries costs requests later, not correctness, and failing here would withhold
        // a good catalog AND make the re-run pay for every response again. The next run protects itself: refetching
        // under the default budget stops early, and a budget-stopped catalog is already never deployable.
        if (saveError is not null)
        {
            Warn($"WARNING: {saveError}");
            report = report with { CacheSaveError = saveError };
        }

        return await ConcludeAsync(report);
    }

    /// <summary>Null when saved, or when there was nothing worth saving; otherwise what went wrong.</summary>
    private async Task<string?> TrySaveCacheAsync(CacheStore cache, bool loaded)
    {
        // A forced run starts from an empty index on purpose. If it dies before storing anything, saving would replace the
        // index on disk with nothing.
        if (!loaded && cache.Entries.Count == 0) return null;

        try
        {
            await cache.SaveAsync(CancellationToken.None);
            return null;
        }
        catch (Exception ex)
        {
            return $"the cache could not be saved ({ex.Message}). Every TMDB response this run paid for will be fetched again.";
        }
    }

    private async Task<Catalog> EnrichAsync(
        CacheStore cache, IReadOnlyList<SheetRow> movieRows, IReadOnlyList<SheetRow> showRows,
        BoundStore bound, CancellationToken ct)
    {
        // Kept on the run as well as here: FailAsync reads its budget state, so a failure that follows a budget stop
        // reports the stop rather than denying it.
        var tmdb = _tmdb = new TmdbClient(
            services.TmdbHttp, options.Token, services.Limiter, new RequestBudget(options.MaxRequests), services.Now);

        var (movieResult, tvResult) = await RunPipelinesAsync(tmdb, cache, movieRows, showRows, bound, ct);

        return new Catalog(
            movieResult.Records,
            tvResult.Shows,
            // Three lists of the same type, so they are named: see ReviewQueue. The summary prints them in this
            // order - the owner's own corrections failing first, because they are not a doubtful match but a
            // mistake to fix - under one label each, and caps each one separately.
            new ReviewQueue
            {
                OverrideNotes = [.. bound.Notes],
                Films = movieResult.ReviewQueue,
                Series = tvResult.ReviewQueue,
            },
            movieResult.Genres,
            tmdb.RequestsUsed,
            movieResult.StoppedOnBudget || tvResult.StoppedOnBudget,
            tmdb.CastMembersSkipped,
            tmdb.CertificationsSkipped,
            Fixtures: false,
            Hidden: [.. movieResult.Hidden, .. tvResult.Hidden]);
    }

    /// <summary>
    /// The one place the bound record store is handed to its pipelines. Both take the same <see cref="BoundStore"/>,
    /// and handing either of them <see cref="BoundStore.Empty"/> compiles and then applies nothing at all with no
    /// error anywhere, so <c>EnrichRunStoreWiringTests</c> reads the published ids back to pin it.
    /// </summary>
    private async Task<(MoviePipelineResult Movies, TvPipelineResult Shows)> RunPipelinesAsync(
        TmdbClient tmdb, CacheStore cache, IReadOnlyList<SheetRow> movieRows, IReadOnlyList<SheetRow> showRows,
        BoundStore bound, CancellationToken ct)
    {
        _phase = Phase.Films;
        var movieResult = await new MoviePipeline(tmdb, cache, services.Now, Progress("films", FilmsPerProgressLine, tmdb))
            .RunAsync(movieRows, bound, ct);

        _phase = Phase.Series;
        var tvResult = await new TvPipeline(tmdb, cache, services.Now, Progress("series", SeriesPerProgressLine, tmdb))
            .RunAsync(showRows, bound, ct);

        return (movieResult, tvResult);
    }

    /// <summary>
    /// A pass's progress line. The request count is read when the line is printed, not when this is built, so the
    /// number is the run's own at that moment - which is what says whether a long quiet stretch is moving or stuck.
    /// </summary>
    private PassReporter Progress(string noun, int every, TmdbClient tmdb)
        => new(noun, every, () => tmdb.RequestsUsed, Say);

    /// <summary>Checks the genre table, builds <c>meta.json</c>'s content and writes everything. Returns what to report.</summary>
    /// <remarks>
    /// <c>meta.reviewQueue</c> is published <b>empty on purpose</b>, and the field is kept so the data contract does
    /// not change shape for the web app. The queue names the owner's own problem rows - a title that failed to match,
    /// the runtime his sheet has for it, an override that no longer matches anything - and <c>meta.json</c> is served
    /// publicly from the site, so it is reported where he actually reads it (the Actions job summary, via
    /// <see cref="JobReport.ReviewQueue"/>) and nowhere else. The owner chose this; do not "fix" it by filling it in.
    /// </remarks>
    private async Task<JobReport> PublishAsync(Catalog c, CancellationToken ct)
    {
        _phase = Phase.Publishing;

        // Films TMDB identified. Both genre checks are about them, and so is the empty-cast count further down.
        var matched = c.Movies.Where(m => m.I != 0).ToList();

        // Each film's G holds genre ids and meta.Genres is how the UI turns them into words. An id with no name is a bare
        // number on the genre facet, and the writer cannot see that: this is the last place it can be caught.
        var unnamed = GenreMap.MissingNames(c.Genres, c.Movies);
        if (unnamed.Count > 0)
            throw new FatalRunException(
                $"FATAL: {unnamed.Count} genre id(s) carried by films have no name: {string.Join(", ", unnamed)}.",
                "The genre facet would show bare numbers, so nothing was written. TMDB sent a genre without a name, or a " +
                "cached film payload lost one.");

        // The check above is structurally unable to fire on an EMPTY table: MoviePipeline.BuildRecordAsync fills the
        // names from the same details.Genres list it reads MovieRecord.G from, so no genres means no ids AND no names,
        // and there is nothing left to compare. An absent or renamed `genres` key is null rather than an error
        // (TmdbModels), so that is the shape a changed TMDB response arrives in: every film's G empty, and the genre
        // facet - one of the three approved layouts - a blank panel site-wide, deployed, with the payloads that caused
        // it cached for five months. TmdbClient makes the same call for a `credits` container of the wrong shape: a
        // changed response stops the run rather than publishing silent gaps. An absent container is the one shape it
        // leaves empty, because that is a film with no credits rather than a changed response
        // (TmdbClientCreditsRobustnessTests pins these).
        // A budget-stopped run is exempt, and must be. A film can be matched without its details ever loading - a store
        // entry forces an id without a lookup, and a cache-index hit whose payload file is gone resolves to
        // null - so once the budget is spent there can be matched films that contributed no genre name at all. That is
        // an ordinary budget stop - the normal development path - and failing it would be this guard
        // firing where its own reason does not reach. Nothing is risked by the exemption: a budget-stopped run is
        // never deployable, so a blank facet cannot reach the site through it.
        // Otherwise it cannot false-positive: a fixture run's films carry genres from FixtureGenerator.Genres, so
        // the table below is non-empty for it (pinned by EnrichRunFixtureTests), and a run that matched nothing at
        // all has matched.Count 0.
        // READ FROM THE NARROWED TABLE, which is the one the facet is drawn from. c.Genres is accumulated during
        // the record build, for every row the Sheet has - including rows the collapse drops and rows the store
        // hides - so it can name a genre no published film carries. Guarding on it leaves the hole this guard
        // exists to close: every published matched film with no genres, one hidden row whose payload still has
        // one, c.Genres non-empty, guard silent, facet blank, deployed.
        var genres = GenreMap.ForMeta(c.Genres, c.Movies);

        if (!c.StoppedOnBudget && matched.Count > 0 && genres.Count == 0)
            throw new FatalRunException(
                $"FATAL: {matched.Count} film(s) matched on TMDB, but not one genre name came back.",
                "The genre facet would be empty for the whole library, so nothing was written. TMDB has changed or " +
                "dropped the 'genres' field on a film's details, or every cached film payload lost it.");

        var meta = new CatalogMeta(
            BuiltUtc: services.Now().UtcDateTime.ToString("O"),
            MovieCount: c.Movies.Count,
            ShowCount: c.Shows.Count,
            TotalEpisodeCount: c.Shows.Sum(s => s.TotalEpisodes),
            Genres: genres,
            Attribution: CatalogMeta.TmdbAttribution,
            ReviewQueue: [],                      // deliberately empty: see the remark on this method
            OwnedEpisodeCount: c.Shows.Sum(s => s.OwnedEpisodes),
            Fixtures: c.Fixtures);

        try
        {
            await services.Writer.WriteAsync(c.Movies, c.Shows, meta, ct);
        }
        catch (Exception ex) when (ex is InvalidDataException or CatalogWriter.AttributionException
                                   || (ex is OperationCanceledException && ct.IsCancellationRequested))
        {
            throw;   // thrown before anything was staged or published: reported by the top-level handlers
        }
        catch (Exception ex)
        {
            // Both outcomes are "do not deploy", but they send the operator to opposite ends of the problem and only
            // the writer knows which happened: staging is all-or-nothing, and the move phase that follows it is
            // ordered and retried but not atomic. Sending the owner to inspect an output folder that is untouched and
            // coherent wastes the one thing a failed run gives them.
            throw services.Writer.MovesBegan
                ? new FatalRunException(
                    $"FATAL: the catalog may be only partly published ({ex.Message}).",
                    $"{options.OutputRoot} may now mix new and stale files. Do not deploy; re-run the tool.")
                : new FatalRunException(
                    $"FATAL: the catalog could not be written ({ex.Message}).",
                    $"Nothing was published: {options.OutputRoot} still holds the previous build, exactly as it was. " +
                    "Fix the cause and re-run the tool.");
        }

        Say($"Wrote {c.Movies.Count} films and {c.Shows.Count} series to {options.OutputRoot}");
        if (c.StoppedOnBudget)
            Say($"Stopped on the {options.MaxRequests}-request budget. The catalog was written for local preview but is " +
                "INCOMPLETE: series whose seasons were not fetched show episodes at season 0. Raise MAX_REQUESTS_PER_RUN " +
                "(0 = unlimited) and re-run before deploying.");

        return new JobReport(
            Films: c.Movies.Count, Series: c.Shows.Count,
            TotalEpisodes: meta.TotalEpisodeCount, OwnedEpisodes: c.Shows.Sum(s => s.OwnedEpisodes),
            RequestsUsed: c.RequestsUsed, MaxRequests: options.MaxRequests,
            StoppedOnBudget: c.StoppedOnBudget, Fixtures: c.Fixtures,
            Review: c.Review,
            MatchedFilms: matched.Count,
            FilmsWithEmptyCast: matched.Count(m => m.Cast.Length == 0),
            CastMembersSkipped: c.CastMembersSkipped,
            CertificationsSkipped: c.CertificationsSkipped,
            Bands: BandCounts.Of(c.Movies))
        {
            Hidden = [.. c.Hidden],
            // A deleted orphan is reported so the owner can see the run removed a file, but it is not a hidden
            // record: a Sheet rename deletes one with nothing hidden, so it has its own section and its own count.
            Removed = [.. services.Writer.Pruned.Select(p => $"{p} → deleted: no published series claims it")],
            // An orphan LEFT on disk is a fault, not a decision, so it is not a Hidden line.
            Stale = services.Writer.NotPruned,
        };
    }

    // ---- ending the run ------------------------------------------------------------------------------

    /// <summary>
    /// A catalog was written. It is deployable only when it is complete and real: a budget stop is written for local
    /// preview and exits 0 (the normal development path), and a fixture run is synthetic.
    /// </summary>
    private async Task<RunResult> ConcludeAsync(JobReport report)
    {
        var result = new RunResult(0, report.StoppedOnBudget, Deployable: !report.StoppedOnBudget && !report.Fixtures,
                                   CacheSaved: _cacheSaved);

        // Redacted() applies the token rule to both forms; EmitAsync sends the whole report to stdout and the capped
        // page to the step summary. They were one string, and the lines the page dropped then existed nowhere at all.
        await TryAsync(() => JobSummary.EmitAsync(
            JobSummary.Build(report).Redacted(Redact), services.Out, services.StepSummaryPath, CancellationToken.None));
        await WriteOutputsAsync(result);
        return result;
    }

    internal const string BackfillKept =
        "The payloads this pass had already filled are saved and the cache index was not touched, so running " +
        "--backfill-ratings again resumes from where it stopped and does not ask about them twice.";

    private async Task<RunResult> FailAsync(string headline, string advice)
    {
        // "Nothing was written." is true of every failure in an ordinary run and FALSE here: the backfill saves each
        // payload as it fills it, so a pass that fails part-way has kept everything before the failure. Saying
        // otherwise invites the owner to start again and re-spend requests he has already paid for.
        if (_phase == Phase.Backfill)
            advice = advice.Replace("Nothing was written.", BackfillKept, StringComparison.Ordinal);

        Warn(headline);
        Warn(advice);

        // A run that spent the budget in the film phase and then failed in the series phase did stop on the budget.
        var result = new RunResult(1, StoppedOnBudget: _tmdb?.BudgetExhausted ?? false,
                                   Deployable: false, CacheSaved: _cacheSaved);
        await TryAsync(() => JobSummary.EmitAsync(
            JobSummary.BuildFailure(headline, advice).Redacted(Redact), TextWriter.Null, services.StepSummaryPath,
            CancellationToken.None));
        await WriteOutputsAsync(result);
        return result;
    }

    /// <summary>
    /// What the deploy step reads. <c>deployable</c> is the gate: true only for a complete, real catalog. Written for
    /// every outcome, so a step that finds the file without the key has itself failed to run. <c>cache_saved</c> is not
    /// part of the gate - a catalog that was published stays deployable - but a runner that cannot save its cache
    /// re-spends the whole budget on every run, and a banner on a page nobody has to read will not catch that.
    /// </summary>
    private async Task WriteOutputsAsync(RunResult result)
    {
        if (string.IsNullOrWhiteSpace(services.OutputFilePath)) return;

        var text = $"deployable={Flag(result.Deployable)}\nstopped_on_budget={Flag(result.StoppedOnBudget)}\n" +
                   $"cache_saved={Flag(result.CacheSaved)}\n";
        await TryAsync(() => File.AppendAllTextAsync(services.OutputFilePath, text, CancellationToken.None));
    }

    private static string Flag(bool value) => value ? "true" : "false";

    /// <summary>
    /// The summary and the outputs file are advice to other tools: failing to write one is a warning, not a verdict.
    /// Every exception, not only the two file ones - anything that escapes here reaches the catch-all, which says
    /// "Nothing was written.", and by this point a whole catalog may have been published.
    /// </summary>
    private async Task TryAsync(Func<Task> write)
    {
        try { await write(); }
        catch (Exception ex)
        {
            Warn($"WARNING: could not write the job summary or outputs file ({ex.Message}).");
        }
    }

    /// <summary>
    /// Everything this run prints goes through <see cref="Say"/> or <see cref="Warn"/>, so redaction belongs to the
    /// print site instead of being something each caller has to remember. The token has reached a log twice before,
    /// once through a record's <c>ToString</c> and once through <c>JsonSerializer</c>, and these lines are built from
    /// exceptions, file paths and Sheet titles: text from outside this file.
    /// </summary>
    private void Say(string text) => services.Out.WriteLine(Redact(text));

    /// <inheritdoc cref="Say"/>
    private void Warn(string? text) => services.Error.WriteLine(text is null ? null : Redact(text));

    /// <summary>The token is never printed. Logs on a public repository's Actions run are world-readable.</summary>
    private string Redact(string text)
    {
        var token = options.Token.Trim();
        return token.Length == 0 ? text : text.Replace(token, "[redacted]", StringComparison.Ordinal);
    }

    // ---- what a failed request means -----------------------------------------------------------------

    internal static string DescribeTmdbFailure(HttpRequestException ex) => ex.StatusCode switch
    {
        // 401 and 403: the credential is wrong, and retrying will never help.
        HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden =>
            "TMDB rejected the credential. Check the TMDB_TOKEN Actions secret.",
        // 429 and 5xx are retried; seeing one here means the retries ran out.
        HttpStatusCode.TooManyRequests => "TMDB rate-limited us and retries were exhausted.",
        { } code when (int)code >= 500 => $"TMDB returned {(int)code} and retries were exhausted.",
        { } code => $"TMDB returned {(int)code}.",
        // No status: a transport fault or a malformed body that survived every attempt.
        null => "A network or response-body fault survived five attempts."
    };

    internal static string DescribeSheetFailure(HttpRequestException ex) => ex.StatusCode switch
    {
        { } code => $"Google Sheets answered HTTP {(int)code}. Check SHEET_ID, and that the Sheet is still shared as " +
                    "'Anyone with the link can view'.",
        null => "A network fault stopped the request to Google Sheets."
    };

    /// <summary>
    /// An <see cref="HttpClient"/> timeout is not a failed request: it surfaces as a <see cref="TaskCanceledException"/>
    /// on the client's own token, and neither client sets a timeout, so both carry the 100-second default.
    /// <c>TmdbClient</c> normalizes its own into <see cref="HttpRequestException"/>; the Sheet client does
    /// not, so a Sheet that is merely slow needs the same advice here that a Google error status gets above, or it falls
    /// to the catch-all and the owner reads a stack trace.
    /// </summary>
    internal static string DescribeTimeout(bool sheet) => sheet
        ? "The request to Google Sheets timed out. Check SHEET_ID, and that the Sheet is still shared as " +
          "'Anyone with the link can view'."
        : "A TMDB request timed out.";
}
