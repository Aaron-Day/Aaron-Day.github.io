using System.Diagnostics;
using System.Globalization;
using System.Net;
using System.Net.Http.Headers;
using System.Text.Json;
using MovieLibrary.Core.Caching;
using MovieLibrary.Core.Throttling;
using MovieLibrary.Core.Tmdb;

namespace MovieLibrary.Web.Editor.Tmdb;

/// <summary>One TMDB search result, as the panel shows it. Editor-local and read by nothing else.</summary>
internal sealed record LookupResult(int TmdbId, string Title, int? Year, string? PosterPath, string? OriginalTitle);

internal enum LookupStatus { Ok, NoToken, Unauthorized, TooManyRequests, Unreachable }

/// <summary>A film's details and cast, ready to be written into the enrich cache.</summary>
internal sealed record DetailsOutcome(LookupStatus Status, StoredMovie? Payload);

/// <summary><paramref name="TotalResults"/> is TMDB's own total, which can exceed what one page returns.</summary>
internal sealed record LookupOutcome(LookupStatus Status, IReadOnlyList<LookupResult> Results, int TotalResults);

/// <summary>
/// The editor's own TMDB client. <b>Not the injected HttpClient</b>: Program.cs:28 registers that one scoped
/// with BaseAddress set to the site origin, so a default Authorization header there would attach the token to
/// every same-origin fetch for the whole session. This one talks to TMDB only, and sets the header per request.
/// </summary>
/// <remarks>
/// Films only. A TV id written into a film record would be resolved against <c>3/movie/{id}</c> at
/// <c>confidence = 1d</c> with <c>fromOverride = true</c> (MoviePipeline.cs:331-334), "which no later rule may
/// withdraw", and TMDB's movie and series id spaces overlap, so it would bind the row to an unrelated film
/// permanently. There is no search/tv call here and there must not be one.
/// <para>The clock is MONOTONIC. SlidingWindowRateLimiter's own remark says a wall clock stepping backwards
/// produces absurd waits, and the browser's wall clock is the user's to change.</para>
/// </remarks>
internal sealed class EditorTmdbClient : IDisposable
{
    private readonly TokenHolder tokens;
    private readonly HttpClient http;
    private readonly SlidingWindowRateLimiter limiter;
    private readonly TimeProvider time;
    private readonly DateTimeOffset anchor;
    private readonly long anchorStamp;

    public EditorTmdbClient(TokenHolder tokens) : this(tokens, null) { }

    /// <summary>
    /// The handler is for tests, which have to reach the failure paths a real network will not produce on
    /// demand: a 200 carrying a non-JSON body, and a cancellation. It is not a seam the app uses -- the
    /// public constructor is what DI resolves, and it passes null for the browser's own fetch handler.
    /// </summary>
    internal EditorTmdbClient(TokenHolder tokens, HttpMessageHandler? handler)
        : this(tokens, handler, new SlidingWindowRateLimiter(40, TimeSpan.FromSeconds(10))) { }

    /// <summary>For tests that need the limiter to queue a search without a ten second wait.</summary>
    internal EditorTmdbClient(
        TokenHolder tokens, HttpMessageHandler? handler, SlidingWindowRateLimiter limiter, TimeProvider? time = null)
    {
        // The clock is a test seam, like the handler and the limiter above it. The default is the real one and
        // the shape is unchanged: an anchor plus monotonic elapsed time, so a wall-clock adjustment mid-session
        // cannot move the window. A test passing ManualTimeProvider gets the same arithmetic off a clock it
        // steps itself, which is the only way to spend a permit and then expire it without real seconds passing.
        this.time = time ?? TimeProvider.System;
        anchor = this.time.GetUtcNow();
        anchorStamp = this.time.GetTimestamp();
        this.limiter = limiter;
        this.tokens = tokens;
        http = handler is null ? new HttpClient() : new HttpClient(handler);
        http.BaseAddress = new Uri("https://api.themoviedb.org/");
    }

    private DateTimeOffset Now => anchor + time.GetElapsedTime(anchorStamp);

    /// <summary>How long the next search would wait, so the panel can say so BEFORE sending.</summary>
    public TimeSpan DelayBefore() => limiter.DelayBefore(Now);

    public async Task<LookupOutcome> SearchAsync(string query, CancellationToken ct)
    {
        if (!tokens.Held) return new LookupOutcome(LookupStatus.NoToken, [], 0);

        var wait = limiter.DelayBefore(Now);
        if (wait > TimeSpan.Zero) await Task.Delay(wait, time, ct);

        using var request = new HttpRequestMessage(
            HttpMethod.Get, $"3/search/movie?query={Uri.EscapeDataString(query)}&include_adult=false");

        // Per request. Never http.DefaultRequestHeaders -- see the class remark.
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", tokens.Bearer);

        // ONE filter over send, read AND parse, for the reason EditorFocus.Move has one: an exception that
        // escapes the editor reveals the host page's #blazor-error-ui, which carries an assertive role of its
        // own, and this project forbids two assertive sources for one event outright. A failure here has to
        // come back as a LookupStatus the panel can report, never as a throw.
        //
        // The ways this fails are NOT all HttpRequestException:
        //   JsonException -- a 200 whose body is not JSON. A captive portal answering with its own sign-in
        //                    page is the ordinary cause: the status line says 200 while the body says HTML.
        //   OperationCanceledException, caller's token NOT cancelled -- HttpClient's own timeout cancels this
        //                    way rather than throwing HttpRequestException.
        //   OperationCanceledException, caller's token cancelled -- a NEW SEARCH replacing this one. That is
        //                    not a failure and must propagate untouched, so the panel renders nothing for a
        //                    result the owner has already moved past.
        try
        {
            limiter.Record(Now);
            using var response = await http.SendAsync(request, ct);

            if (response.StatusCode == HttpStatusCode.Unauthorized)
                return new LookupOutcome(LookupStatus.Unauthorized, [], 0);

            if (response.StatusCode == HttpStatusCode.TooManyRequests)
                return new LookupOutcome(LookupStatus.TooManyRequests, [], 0);

            if (!response.IsSuccessStatusCode)
                return new LookupOutcome(LookupStatus.Unreachable, [], 0);

            return Parse(await response.Content.ReadAsStringAsync(ct));
        }
        catch (Exception ex) when (ex is HttpRequestException or JsonException
                                   || (ex is OperationCanceledException && !ct.IsCancellationRequested))
        {
            return new LookupOutcome(LookupStatus.Unreachable, [], 0);
        }
    }

    /// <summary>
    /// The details behind an accepted match, in exactly the shape the enrich cache holds, so the next build
    /// reads them instead of buying them again.
    /// </summary>
    /// <remarks>
    /// <para><b>One request, with credits appended</b>, exactly as <c>TmdbClient.GetMovieWithCreditsAsync</c>
    /// does: a second call for credits would double what accepting a match costs him.</para>
    /// <para><b>A response this cannot fully trust is refused, not written.</b> The pipeline takes a stored
    /// payload verbatim for 150 days, so a payload missing the fields a card is built from is not a saving --
    /// it is a wrong record with a five month life and a committed deploy behind it. <c>TmdbMovie.Title</c> is
    /// non-nullable and System.Text.Json does not enforce that, so a response with no title would be written
    /// as a null one.</para>
    /// <para><b>Cast is never null here.</b> Null means "never recorded" to the pipeline and costs a separate
    /// credits request; this call always asked for credits, so it always knows, and an empty list is the honest
    /// answer for a film TMDB has no cast for.</para>
    /// <para><b>The stamp's honesty is bounded.</b> <c>FetchedUtc</c> comes from the browser's wall clock
    /// (anchored once, then advanced monotonically), and the owner can set that clock. One running far ahead
    /// makes the payload look fresher than TMDB's terms allow it to be cached. It is his own machine and his own
    /// cache, so this is recorded here rather than fixed.</para>
    /// </remarks>
    public async Task<DetailsOutcome> DetailsAsync(int tmdbId, CancellationToken ct)
    {
        if (!tokens.Held) return new DetailsOutcome(LookupStatus.NoToken, null);

        var wait = limiter.DelayBefore(Now);
        if (wait > TimeSpan.Zero) await Task.Delay(wait, time, ct);

        var path = string.Create(CultureInfo.InvariantCulture,
            $"3/movie/{tmdbId}?append_to_response=credits");

        using var request = new HttpRequestMessage(HttpMethod.Get, path);
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", tokens.Bearer);

        // ONE filter over send, read AND parse, for the reason SearchAsync has one: an exception escaping the
        // editor reveals the host page's error bar, which carries an assertive role of its own, and this project
        // forbids two assertive sources for one event. The caller's own cancellation is a new action replacing
        // this one and propagates untouched.
        try
        {
            limiter.Record(Now);
            using var response = await http.SendAsync(request, ct);

            if (response.StatusCode == HttpStatusCode.Unauthorized)
                return new DetailsOutcome(LookupStatus.Unauthorized, null);

            if (response.StatusCode == HttpStatusCode.TooManyRequests)
                return new DetailsOutcome(LookupStatus.TooManyRequests, null);

            if (!response.IsSuccessStatusCode)
                return new DetailsOutcome(LookupStatus.Unreachable, null);

            return Shape(await response.Content.ReadAsStringAsync(ct), tmdbId, Now);
        }
        catch (Exception ex) when (ex is HttpRequestException or JsonException
                                   || (ex is OperationCanceledException && !ct.IsCancellationRequested))
        {
            return new DetailsOutcome(LookupStatus.Unreachable, null);
        }
    }

    /// <summary>
    /// Strict, unlike <see cref="Parse"/>. A search result with a missing field costs one line of a list the
    /// owner is reading with his own eyes; a payload with a missing field is published from the cache for five
    /// months.
    /// </summary>
    private static DetailsOutcome Shape(string body, int expectedId, DateTimeOffset now)
    {
        using var doc = JsonDocument.Parse(body);

        var movie = doc.RootElement.Deserialize<TmdbMovie>();
        if (movie is null || movie.Id != expectedId || string.IsNullOrWhiteSpace(movie.Title))
            return new DetailsOutcome(LookupStatus.Unreachable, null);

        // The pipeline's rule, matched deliberately so that an editor-written payload and a CI-written one
        // disagree about nothing. Credits ABSENT gives an empty cast, because TMDB omits the property without
        // append_to_response and that is a film this did not ask about rather than a film with no cast. A
        // credits value that is PRESENT and not an object, or whose cast is present and not an array, is a
        // changed response: TmdbClient.cs:117-122 says so and throws there (RequireObject, ArrayOf).
        //
        // The editor must not throw, so it refuses the payload instead. Both sides then decline to record a
        // cast they could not read, one loudly and one quietly.
        //
        // Writing an empty cast for an unreadable one would be the single case the pipeline's own FATAL cannot
        // rescue. That failure halts a whole run and so protects every film the run would have fetched -- but
        // LoadDetailsAsync takes a STORED payload verbatim while its Movie is non-null, so a film the editor
        // had already cached keeps its wrong empty cast for the refresh window regardless.
        if (!doc.RootElement.TryGetProperty("credits", out var credits))
            return new DetailsOutcome(LookupStatus.Ok, new StoredMovie(now, movie, []));

        if (credits.ValueKind != JsonValueKind.Object)
            return new DetailsOutcome(LookupStatus.Unreachable, null);

        if (credits.TryGetProperty("cast", out var members) && members.ValueKind != JsonValueKind.Array)
            return new DetailsOutcome(LookupStatus.Unreachable, null);

        return new DetailsOutcome(LookupStatus.Ok,
            new StoredMovie(now, movie, CachePayload.TopBilled(credits, CachePayload.CastLimit)));
    }

    /// <summary>
    /// Read leniently. Enrich throws TmdbShapeException on a missing field because a silent miss there would
    /// publish thousands of wrong records; here a field the response omits costs one line of a list the owner
    /// is reading with his own eyes, so a result with a missing title is better than no results at all.
    /// </summary>
    private static LookupOutcome Parse(string body)
    {
        using var doc = JsonDocument.Parse(body);
        var root = doc.RootElement;

        var total = root.TryGetProperty("total_results", out var t) && t.TryGetInt32(out var n) ? n : 0;

        if (!root.TryGetProperty("results", out var results) || results.ValueKind != JsonValueKind.Array)
            return new LookupOutcome(LookupStatus.Ok, [], total);

        var found = new List<LookupResult>();
        foreach (var el in results.EnumerateArray())
        {
            if (!el.TryGetProperty("id", out var idEl) || !idEl.TryGetInt32(out var id)) continue;

            var date = Text(el, "release_date");
            int? year = date is { Length: >= 4 } && int.TryParse(date[..4], out var y) ? y : null;
            var title = Text(el, "title") ?? "";
            var original = Text(el, "original_title");

            found.Add(new LookupResult(
                id, title, year, Text(el, "poster_path"),
                string.Equals(original, title, StringComparison.Ordinal) ? null : original));
        }

        return new LookupOutcome(LookupStatus.Ok, found, total == 0 ? found.Count : total);
    }

    private static string? Text(JsonElement el, string name) =>
        el.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;

    public void Dispose() => http.Dispose();
}
