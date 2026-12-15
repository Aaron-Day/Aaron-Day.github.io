using System.Diagnostics;
using System.Net;
using System.Net.Http.Headers;
using System.Text.Json;
using MovieLibrary.Core.Throttling;

namespace MovieLibrary.Web.Editor.Tmdb;

/// <summary>One TMDB search result, as the panel shows it. Editor-local and read by nothing else.</summary>
internal sealed record LookupResult(int TmdbId, string Title, int? Year, string? PosterPath, string? OriginalTitle);

internal enum LookupStatus { Ok, NoToken, Unauthorized, TooManyRequests, Unreachable }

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
    private readonly DateTimeOffset anchor = DateTimeOffset.UtcNow;
    private readonly long anchorStamp = Stopwatch.GetTimestamp();

    public EditorTmdbClient(TokenHolder tokens) : this(tokens, null) { }

    /// <summary>
    /// The handler is for tests, which have to reach the failure paths a real network will not produce on
    /// demand: a 200 carrying a non-JSON body, and a cancellation. It is not a seam the app uses -- the
    /// public constructor is what DI resolves, and it passes null for the browser's own fetch handler.
    /// </summary>
    internal EditorTmdbClient(TokenHolder tokens, HttpMessageHandler? handler)
        : this(tokens, handler, new SlidingWindowRateLimiter(40, TimeSpan.FromSeconds(10))) { }

    /// <summary>For tests that need the limiter to queue a search without a ten second wait.</summary>
    internal EditorTmdbClient(TokenHolder tokens, HttpMessageHandler? handler, SlidingWindowRateLimiter limiter)
    {
        this.limiter = limiter;
        this.tokens = tokens;
        http = handler is null ? new HttpClient() : new HttpClient(handler);
        http.BaseAddress = new Uri("https://api.themoviedb.org/");
    }

    private DateTimeOffset Now => anchor + Stopwatch.GetElapsedTime(anchorStamp);

    /// <summary>How long the next search would wait, so the panel can say so BEFORE sending.</summary>
    public TimeSpan DelayBefore() => limiter.DelayBefore(Now);

    public async Task<LookupOutcome> SearchAsync(string query, CancellationToken ct)
    {
        if (!tokens.Held) return new LookupOutcome(LookupStatus.NoToken, [], 0);

        var wait = limiter.DelayBefore(Now);
        if (wait > TimeSpan.Zero) await Task.Delay(wait, ct);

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
