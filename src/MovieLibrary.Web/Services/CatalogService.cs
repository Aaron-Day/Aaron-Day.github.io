using System.Net.Http.Json;
using System.Text.Json;
using MovieLibrary.Core.Models;
using MovieLibrary.Web.Models;

namespace MovieLibrary.Web.Services;

/// <summary>Fetches the published catalog once and holds it for the session.</summary>
/// <remarks>
/// <para>
/// <b>The TASK is cached, not the result.</b> movies.json is about 800 KB on disk, so two components rendering
/// in the same frame share one request instead of racing. (It is SMALLER over the wire, not larger as an earlier
/// note here claimed: GitHub Pages gzips application/json, so roughly 200 to 300 KB arrives. The caching is
/// still right; the premise used to justify it was not.)
/// </para>
/// <para>
/// <b>No announcer, deliberately.</b> Caller rule R11 is one alert per failure the USER can see, not one per
/// fetch, and two fetches behind one grid are one failure. The page decides what the user has lost and says it
/// once; a service that also alerted would double-speak, and the announcer's latest-wins would then pick which
/// half of the sentence survived.
/// </para>
/// <para>
/// <b>A failure is never cached, and the eviction happens at the NEXT call rather than inside
/// <see cref="Load"/>.</b> The obvious shape -- passing an <c>evict</c> closure into <c>Load</c> -- is wrong in
/// a way that only a test can see: <c>movies ??= Load(..., () =&gt; movies = null)</c> assigns the field AFTER
/// <c>Load</c> returns, so when the chain completes synchronously (a stub handler that throws inline, or a
/// cached <c>Task.FromException</c>) the closure clears a field that is then overwritten with the completed
/// FAILED task. The failure is cached, every later call serves it, and Try again becomes a button that cannot
/// help. In a real browser the fetch is genuinely async and the same code works, so the defect's presence
/// depends on the stub. Checking the cached task at the next call has no ordering question in it at all.
/// </para>
/// <para>
/// <b>An empty value may never mean failure.</b> <see cref="CatalogResult{T}.State"/> carries that; the value is
/// only a safe default so callers need no null checks.
/// </para>
/// </remarks>
public sealed class CatalogService(HttpClient http)
{
    private readonly TextWriter log = Console.Error;

    /// <summary>Test seam: lets a test read what was reported without touching process-wide console state.</summary>
    internal CatalogService(HttpClient http, TextWriter log) : this(http) => this.log = log;

    private Task<CatalogResult<IReadOnlyList<MovieRecord>>>? movies;
    private Task<CatalogResult<CatalogMeta>>? meta;
    private Task<CatalogResult<IReadOnlyList<ShowSummary>>>? shows;
    private Task<CatalogResult<IReadOnlyList<GameRecord>>>? games;

    /// <summary>
    /// One cached task per series the reader has opened, keyed by the slug the INDEX spells.
    /// </summary>
    /// <remarks>
    /// Unbounded on purpose: the live library has 122 series, so a reader who opened every one of them would
    /// hold about 5 MB, and that is the worst case rather than a leak that grows with time. An eviction policy
    /// would be a second cache rule beside the subtle one this file already has.
    /// </remarks>
    private readonly Dictionary<string, Task<CatalogResult<ShowRecord?>>> series =
        new(StringComparer.Ordinal);

    public Task<CatalogResult<IReadOnlyList<MovieRecord>>> GetMoviesAsync()
    {
        if (HasFailed(movies)) movies = null;
        return movies ??= Load<IReadOnlyList<MovieRecord>>("data/movies.json", []);
    }

    /// <summary>
    /// The series index: every show the library holds, with no episodes in any of them.
    /// </summary>
    /// <remarks>
    /// About 23 KB against the 5 MB the full series records come to, which is the whole reason the build
    /// writes a projection. See <see cref="ShowSummary"/>.
    /// </remarks>
    public Task<CatalogResult<IReadOnlyList<ShowSummary>>> GetShowsAsync()
    {
        if (HasFailed(shows)) shows = null;
        return shows ??= Load<IReadOnlyList<ShowSummary>>("data/shows.json", []);
    }

    /// <summary>
    /// The board games, with every description, mechanic and category in one file.
    /// </summary>
    /// <remarks>
    /// <para>
    /// <b>No index/detail split, and that is measured rather than assumed.</b> The 308 games first published
    /// come to about 505 KB as written, against the 1.5 MB movies.json already sends for 1,475 films, so a
    /// projection would cost a second file and a second fetch to save nothing. shows.json is small only
    /// because episodes live in per-series files and run to megabytes between them; games have no equivalent.
    /// </para>
    /// <para>
    /// <b>This file is authored, not built.</b> It was generated once, by hand, and the owner commits it. No
    /// build step produces, validates or rewrites it, so a shape change to <see cref="GameRecord"/> has to
    /// reach the file and everything that writes it -- there is no pipeline that would catch them drifting
    /// apart.
    /// </para>
    /// </remarks>
    public Task<CatalogResult<IReadOnlyList<GameRecord>>> GetGamesAsync()
    {
        if (HasFailed(games)) games = null;
        return games ??= Load<IReadOnlyList<GameRecord>>("data/games.json", []);
    }

    public Task<CatalogResult<CatalogMeta>> GetMetaAsync()
    {
        if (HasFailed(meta)) meta = null;
        return meta ??= Load("data/meta.json", CatalogMeta.Empty);
    }

    /// <summary>
    /// One film by its published key, from the same cached catalog the grid reads, so a detail page costs
    /// no request of its own once the library is in memory.
    /// </summary>
    /// <remarks>
    /// <para>
    /// <b>Ready with a null value means "the catalog loaded and holds no film with that key".</b> It is the
    /// one place in this service where a null value carries meaning, and it is not the thing
    /// <see cref="CatalogResult{T}"/> forbids: an empty value still never stands for a FAILURE. Failed says
    /// nothing at all about whether the film exists, and a caller that could not tell the two apart would
    /// offer a retry over an address no number of fetches will ever resolve.
    /// </para>
    /// <para>
    /// A linear scan, not an index. 1,488 records is a fraction of a millisecond and happens once per
    /// navigation; a dictionary built beside the cached task would have to be invalidated with it, and the
    /// eviction rule above is already the subtlest thing in this file.
    /// </para>
    /// <para>
    /// <b>OrdinalIgnoreCase.</b> A key is digits, a hyphen and lower-case hex, so case cannot collide two
    /// records, and a deep link whose case was mangled in transit should find the film rather than a 404.
    /// </para>
    /// </remarks>
    public async Task<CatalogResult<MovieRecord?>> GetFilmAsync(string key)
    {
        ArgumentNullException.ThrowIfNull(key);

        var all = await GetMoviesAsync();

        return new(all.State, all.Value.FirstOrDefault(f => string.Equals(f.K, key, StringComparison.OrdinalIgnoreCase)));
    }

    /// <summary>
    /// One series and all its episodes, by the slug in its address.
    /// </summary>
    /// <remarks>
    /// <para>
    /// <b>THE INDEX DECIDES WHETHER A SHOW EXISTS, AND THE INDEX SPELLS THE PATH.</b> The slug arrives from
    /// the URL bar, where anything can be typed, and it would otherwise be interpolated straight into a
    /// request path: "../../" and a percent-encoded separator are the obvious shapes, and on a static host a
    /// request that climbs out of <c>data/tv/</c> is a request for some other published file. So the slug is
    /// LOOKED UP in the index first and the path is built from <see cref="ShowSummary.Slug"/> -- a string the
    /// build wrote and <c>CatalogWriter.EnsureSlugsAreUsable</c> vouched for -- rather than from the one the
    /// caller passed. A slug the index does not carry never becomes a request at all.
    /// </para>
    /// <para>
    /// <b>Ready with a null value means "no series has this address",</b> exactly as
    /// <see cref="GetFilmAsync"/> does, and for the same reason: a page that could not tell that from a
    /// failure would offer a retry over an address no number of fetches will ever resolve. A 404 on a slug
    /// the index DOES carry is a different thing -- a half-deployed site -- and stays Failed, where a retry
    /// is the right offer.
    /// </para>
    /// <para>
    /// Ordinal, and not OrdinalIgnoreCase as the film key is. A key is digits and lower-case hex, where case
    /// cannot collide two records; a slug is a title folded to words, so "The-Office" and "the-office" could
    /// be two different series, and matching them loosely would hand a reader the wrong show rather than its
    /// not-found page.
    /// </para>
    /// </remarks>
    public async Task<CatalogResult<ShowRecord?>> GetShowAsync(string slug)
    {
        ArgumentNullException.ThrowIfNull(slug);

        var index = await GetShowsAsync();

        if (index.State != CatalogState.Ready) return new(index.State, null);

        if (index.Value.FirstOrDefault(s => string.Equals(s.Slug, slug, StringComparison.Ordinal)) is not { } known)
            return new(CatalogState.Ready, null);

        if (series.TryGetValue(known.Slug, out var cached) && HasFailed(cached)) series.Remove(known.Slug);

        if (!series.TryGetValue(known.Slug, out var task))
            series[known.Slug] = task = Load<ShowRecord?>("data/tv/" + known.Slug + ".json", null);

        return await task;
    }

    /// <summary>
    /// Whether a cached task has already settled on a failure, which is the only thing worth re-fetching. A task
    /// still in flight is left alone however it will end: concurrent callers must share one request, and
    /// evicting a pending task would issue a second.
    /// <para>
    /// Each field is evicted on its own. Clearing both on any failure -- which an earlier draft did, because
    /// <see cref="Load"/> is generic and cannot know which field it serves -- would throw away a perfectly good
    /// cached meta because movies.json failed, and force a needless re-fetch of it.
    /// </para>
    /// </summary>
    private static bool HasFailed<T>(Task<CatalogResult<T>>? cached) =>
        cached is { IsCompletedSuccessfully: true } settled && settled.Result.State == CatalogState.Failed;

    private async Task<CatalogResult<T>> Load<T>(string path, T empty)
    {
        try
        {
            var value = await http.GetFromJsonAsync<T>(path);

            if (value is not null) return new(CatalogState.Ready, value);

            // A null value means a literal JSON `null` body, which is a broken or half-deployed catalog and
            // NOT an empty library. Reporting it Ready would show "0 movies" and let a grid render "No movies
            // match these filters." over a broken deployment -- word for word the false statement this type
            // exists to prevent. A genuinely empty ARRAY still arrives as Ready, with no records in it, and the
            // page has its own sentence for that. A 204 was measured NOT to reach here: the empty body throws
            // JsonException and is caught below, which is the same Failed outcome by a different route.
            Report(path, "the body was JSON null, which is not a catalog");
            return new(CatalogState.Failed, empty);
        }
        catch (Exception ex)
        {
            // Broadly, and then reported by kind. Every escape from here reaches OnInitializedAsync, the runtime
            // reveals #blazor-error-ui with its own role="alert" -- a SECOND assertive source for a fetch
            // failure, which this project's rules forbid -- and the page then sits on "Loading movies..." for
            // ever with no Try again button. So nothing escapes; what differs is whether it is also logged.
            if (!IsAFetchFailure(ex)) Report(path, ex.GetType().Name + ": " + ex.Message);

            return new(CatalogState.Failed, empty);
        }
    }

    /// <summary>
    /// The exception types that mean the network or the server rather than this code, and so are a failure to
    /// report to the user and nothing to log.
    /// </summary>
    /// <remarks>
    /// <para>
    /// <b>The captive portal, which is why this catch is broad at all.</b> An earlier draft of this service
    /// required <see cref="NotSupportedException"/> to PROPAGATE, reasoning that a serializer misconfiguration
    /// is a bug to surface; what it is really thrown for is a response whose content type is not JSON, and on a
    /// phone that is a hotel or airport Wi-Fi interstitial, a carrier proxy, or an in-app browser handing back
    /// <c>text/html</c> with status 200. Routing that through the user's assistive technology as an unhandled
    /// exception is the worst available outcome.
    /// </para>
    /// <para>
    /// MEASURED, and worth knowing: on this stack (.NET 10, <c>System.Net.Http.Json</c>) a <c>text/html</c>
    /// body does not produce <see cref="NotSupportedException"/> at all. It reaches the deserializer and throws
    /// <see cref="JsonException"/>, so a captive portal is indistinguishable from a truncated file -- which is
    /// fine, because both are the network rather than this code. <see cref="NotSupportedException"/> stays in
    /// the list because the type is documented for exactly that case and a runtime that starts throwing it
    /// again must not reach the user as an unhandled exception;
    /// <c>CatalogServiceTests.AFetchFailureIsFailedWithAnEmptyButNonNullValueAndIsNotLogged</c> raises it
    /// directly, so the entry is a failable subject rather than a decorative one.
    /// </para>
    /// <para>
    /// <see cref="OperationCanceledException"/> rather than only its <see cref="TaskCanceledException"/>
    /// subclass, because <c>HttpClient</c> raises the bare type in some cancellation paths, and
    /// <see cref="IOException"/> because a response stream can drop mid-read.
    /// </para>
    /// <para>
    /// Anything else still returns Failed -- the user's experience must not depend on which exception type a bug
    /// produced -- but is written to <see cref="log"/> as well, so a "no console errors" gate still catches a
    /// real bug instead of the bug being spoken to the user as a network problem.
    /// </para>
    /// </remarks>
    private static bool IsAFetchFailure(Exception ex) => ex is
        HttpRequestException            // offline, DNS, TLS, a 404 or a 500
        or JsonException                // a truncated, mangled or half-deployed file
        or OperationCanceledException   // a timeout, or a navigation away mid-fetch
        or IOException                  // the response stream dropped part-way through
        or NotSupportedException;       // the content type was not JSON: a captive portal serving text/html

    private void Report(string path, string what) =>
        log.WriteLine($"CatalogService: {path} did not yield a catalog. {what}");
}
