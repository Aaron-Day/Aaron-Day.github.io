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
    private readonly HttpClient http = new() { BaseAddress = new Uri("https://api.themoviedb.org/") };
    private readonly SlidingWindowRateLimiter limiter = new(40, TimeSpan.FromSeconds(10));
    private readonly DateTimeOffset anchor = DateTimeOffset.UtcNow;
    private readonly long anchorStamp = Stopwatch.GetTimestamp();

    public EditorTmdbClient(TokenHolder tokens) => this.tokens = tokens;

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

        HttpResponseMessage response;
        try
        {
            limiter.Record(Now);
            response = await http.SendAsync(request, ct);
        }
        catch (HttpRequestException)
        {
            return new LookupOutcome(LookupStatus.Unreachable, [], 0);
        }

        using (response)
        {
            if (response.StatusCode == HttpStatusCode.Unauthorized)
                return new LookupOutcome(LookupStatus.Unauthorized, [], 0);

            if (response.StatusCode == HttpStatusCode.TooManyRequests)
                return new LookupOutcome(LookupStatus.TooManyRequests, [], 0);

            if (!response.IsSuccessStatusCode)
                return new LookupOutcome(LookupStatus.Unreachable, [], 0);

            var body = await response.Content.ReadAsStringAsync(ct);
            return Parse(body);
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
