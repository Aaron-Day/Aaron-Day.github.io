using System.Net;
using System.Text.Json;
using MovieLibrary.Core.Caching;
using MovieLibrary.Core.Throttling;
using MovieLibrary.Core.Tmdb;
using MovieLibrary.Enrich.Caching;
using MovieLibrary.Enrich.Pipeline;
using MovieLibrary.Enrich.Run;
using MovieLibrary.Enrich.Tmdb;

namespace MovieLibrary.Core.Tests;

/// <summary>
/// A throwaway cache that the certification backfill can run against: an index, film payloads and series payloads,
/// every byte built here. Nothing real is read and nothing can reach a network.
/// </summary>
/// <remarks>
/// <para><b>The index file is written out of canonical order on purpose.</b> <c>CacheStore.SaveAsync</c> writes its
/// entries sorted by key, so an index it had just written would round-trip byte for byte and a stray save from the
/// backfill would be invisible to a byte comparison. This one is written in descending key order, so any save
/// reorders it and <see cref="IndexBytes"/> changes.</para>
/// <para><b>The lookups mirror the real client's budget behaviour</b>: the call that goes over the ceiling is made,
/// returns null and flips the flag; it does not refuse to be asked. A fake that quietly stopped one request early
/// would make every "stopped by its budget" assertion true of a mode that never noticed the budget at all.</para>
/// </remarks>
internal sealed class BackfillWorld : IAsyncDisposable
{
    public const int FirstFilmId = 1000;
    public const int FirstSeriesId = 5000;

    /// <summary>A payload's age as seeded: far enough back to be unmistakable if anything re-stamps it.</summary>
    public static readonly DateTimeOffset OldFetch = new(2026, 11, 3, 8, 30, 0, TimeSpan.Zero);

    private readonly string _root = Path.Combine(Path.GetTempPath(), "ml-backfill-" + Guid.NewGuid());
    private readonly int _budget;
    private readonly Func<int, CertificationLookup?> _answer;
    private readonly Func<HttpRequestMessage, HttpResponseMessage>? _bound;
    private int _used;
    private bool _tripped;

    public List<int> RequestedIds { get; } = [];
    public List<int> RequestedSeriesIds { get; } = [];
    public IReadOnlyList<int> FilmIds { get; }
    public IReadOnlyList<int> SeriesIds { get; }
    public string IndexPath => Path.Combine(_root, "index.json");
    public string CacheRoot => _root;
    public int IndexEntriesSeeded { get; }

    /// <param name="films">Film payloads, each with an index entry.</param>
    /// <param name="series">Series payloads, each with an index entry, as <c>TvPipeline</c> writes them.</param>
    /// <param name="budget">Requests one pass may make; 0 is unlimited, as in the real budget.</param>
    /// <param name="unmatched">Index entries with no TMDB id at all.</param>
    /// <param name="aliases">Extra index entries that share the first film's id, as a re-encode's alias does.</param>
    /// <param name="answer">What the TMDB stand-in says for an id; null is "no answer". Default: the same lookup for all.</param>
    /// <param name="seriesBase">The first series id. Pass <see cref="FirstFilmId"/> to make the id spaces overlap.</param>
    /// <param name="bound">When set, the lookups are the REAL bindings over a real client answering from this delegate.</param>
    private BackfillWorld(
        int films, int series, int budget, int unmatched, int aliases, int seriesBase,
        Func<int, CertificationLookup?> answer, Func<HttpRequestMessage, HttpResponseMessage>? bound)
    {
        _budget = budget;
        _answer = answer;
        _bound = bound;
        FilmIds = [.. Enumerable.Range(FirstFilmId, films)];
        SeriesIds = [.. Enumerable.Range(seriesBase, series)];

        var entries = new List<CacheEntry>();
        foreach (var id in FilmIds)
            entries.Add(new CacheEntry($"film-{id}", id, 0.9, OldFetch, false, $"film {id}", 100));
        foreach (var id in SeriesIds)
            entries.Add(new CacheEntry($"series-{id}", id, 0.9, OldFetch, false, $"series {id}", 0, ""));
        for (var i = 0; i < unmatched; i++)
            entries.Add(new CacheEntry($"unmatched-{i}", null, 0, OldFetch, true, $"unmatched {i}", 90));
        for (var i = 0; i < aliases; i++)
            entries.Add(new CacheEntry($"alias-{i}", FirstFilmId, 0.9, OldFetch, false, "film alias", 101));

        IndexEntriesSeeded = entries.Count;
        Directory.CreateDirectory(_root);
        File.WriteAllText(IndexPath, JsonSerializer.Serialize(
            entries.OrderByDescending(e => e.Key, StringComparer.Ordinal).ToList(), CachePayload.Options));

        var seed = new CacheStore(_root);
        foreach (var id in FilmIds)
            seed.WritePayloadAsync(CachePayload.PathFor(id), FilmPayload(id), CancellationToken.None).GetAwaiter().GetResult();
        foreach (var id in SeriesIds)
            seed.WritePayloadAsync(BackfillRatings.SeriesPath(id), SeriesPayload(id), CancellationToken.None).GetAwaiter().GetResult();
    }

    public static StoredMovie FilmPayload(int id) => new(
        OldFetch, new TmdbMovie(id, $"Film {id}", "An old overview.", null, 100, "1999-01-01", 6.5, "/old.jpg", null),
        [new TmdbCastMember("Old Actor", "Role", "/a.jpg")]);

    public static StoredSeries SeriesPayload(int id)
        => new(OldFetch, new TmdbSeries(id, $"Series {id}", "An old overview.", "/s.jpg", "2010-01-01", false, 3));

    /// <summary>The world the brief's tests describe: every lookup answers <paramref name="certification"/>.</summary>
    public static Task<BackfillWorld> World(
        int films = 0, int series = 0, int budget = 0, string? certification = "PG-13", int unmatched = 0,
        int aliases = 0, int seriesBase = FirstSeriesId, Func<int, CertificationLookup?>? answer = null)
        => Task.FromResult(new BackfillWorld(
            films, series, budget, unmatched, aliases, seriesBase,
            answer ?? (_ => new CertificationLookup(certification)), bound: null));

    /// <summary>The same cache, with the lookups bound as production binds them, over a stub TMDB.</summary>
    public static Task<BackfillWorld> Bound(
        int films, int series, int budget, Func<HttpRequestMessage, HttpResponseMessage> respond, int seriesBase = FirstSeriesId)
        => Task.FromResult(new BackfillWorld(
            films, series, budget, 0, 0, seriesBase, _ => null, respond));

    /// <summary>One pass, against a freshly loaded cache and a fresh request budget, as a new process would have.</summary>
    public async Task<BackfillReport> RunAsync(CancellationToken ct = default)
    {
        _used = 0;
        _tripped = false;

        var cache = new CacheStore(_root);
        await cache.LoadAsync(ct);

        if (_bound is null)
            return await BackfillRatings.RunAsync(
                cache, (id, t) => Ask(RequestedIds, id, t), (id, t) => Ask(RequestedSeriesIds, id, t),
                SeriesIds, BackfillRatings.FilmIdsOnDisk(_root), () => _tripped, ct);

        var handler = new StubHandler(req =>
        {
            var path = req.RequestUri!.AbsolutePath;
            if (path.StartsWith("/3/movie/", StringComparison.Ordinal)) RequestedIds.Add(int.Parse(path[9..]));
            else if (path.StartsWith("/3/tv/", StringComparison.Ordinal)) RequestedSeriesIds.Add(int.Parse(path[6..]));
            LastQuery = req.RequestUri.Query;
            return _bound(req);
        });
        var http = new HttpClient(handler, disposeHandler: true) { BaseAddress = new Uri("https://api.themoviedb.org/") };
        var tmdb = new TmdbClient(
            http, "eyJ.stub.token", new SlidingWindowRateLimiter(100_000, TimeSpan.FromSeconds(1)),
            new RequestBudget(_budget), () => RunHarness.T0);

        Tmdb = tmdb;
        return await BackfillRatings.RunAsync(
            cache, BackfillRatings.FilmLookup(tmdb), BackfillRatings.SeriesLookup(tmdb), SeriesIds,
            BackfillRatings.FilmIdsOnDisk(_root), () => tmdb.BudgetExhausted, ct);
    }

    public string? LastQuery { get; private set; }

    /// <summary>The real client of the latest bound pass, so a test can read what it counted.</summary>
    public TmdbClient? Tmdb { get; private set; }

    /// <summary>
    /// A film payload on disk that NO index entry names, as the editor leaves one when the owner accepts a film's
    /// details: fresh, no certification, and the editor never writes index.json.
    /// </summary>
    public async Task<int> AddEditorWrittenFilmAsync(int id)
    {
        var fresh = FilmPayload(id) with { FetchedUtc = RunHarness.T0 };
        await new CacheStore(_root).WritePayloadAsync(CachePayload.PathFor(id), fresh, CancellationToken.None);
        return id;
    }

    private Task<CertificationLookup?> Ask(List<int> log, int id, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();

        if (_budget > 0 && _used >= _budget) { _tripped = true; return Task.FromResult<CertificationLookup?>(null); }

        _used++;
        log.Add(id);
        return Task.FromResult(_answer(id));
    }

    public byte[] IndexBytes() => File.ReadAllBytes(IndexPath);

    /// <summary>How many entries index.json holds, read from the file and not from any cache object.</summary>
    public Task<int> IndexEntryCountOnDiskAsync()
    {
        using var doc = JsonDocument.Parse(File.ReadAllBytes(IndexPath));
        return Task.FromResult(doc.RootElement.GetArrayLength());
    }

    public Task<StoredMovie?> FilmAsync(int id)
        => new CacheStore(_root).ReadPayloadAsync<StoredMovie>(CachePayload.PathFor(id), CancellationToken.None);

    public Task<StoredSeries?> SeriesAsync(int id)
        => new CacheStore(_root).ReadPayloadAsync<StoredSeries>(BackfillRatings.SeriesPath(id), CancellationToken.None);

    public async Task<int> FilmPayloadsWithACertificationAsync()
    {
        var n = 0;
        foreach (var id in FilmIds) if ((await FilmAsync(id))?.Certification is not null) n++;
        return n;
    }

    public async Task<int> SeriesPayloadsWithACertificationAsync()
    {
        var n = 0;
        foreach (var id in SeriesIds) if ((await SeriesAsync(id))?.Certification is not null) n++;
        return n;
    }

    public ValueTask DisposeAsync()
    {
        try { if (Directory.Exists(_root)) Directory.Delete(_root, true); } catch { /* best effort */ }
        return ValueTask.CompletedTask;
    }
}
