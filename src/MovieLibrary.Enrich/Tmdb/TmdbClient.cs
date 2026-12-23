using System.Diagnostics;
using System.Net;
using System.Net.Http.Headers;
using System.Text.Json;
using MovieLibrary.Core.Caching;
using MovieLibrary.Core.Matching;
using MovieLibrary.Core.Models;
using MovieLibrary.Core.Throttling;
using MovieLibrary.Core.Tmdb;

namespace MovieLibrary.Enrich.Tmdb;

/// <summary>
/// Thin TMDB client: budget first, then rate limit, then send with backoff. Transport faults,
/// timeouts, a malformed body, 429 and 5xx are retried; 404 is a null result; any other status,
/// and a caller-requested cancellation, are not retried.
/// </summary>
/// <param name="http">
/// <see cref="HttpClient.BaseAddress"/> must be set <b>with a trailing slash</b>
/// (<c>https://api.themoviedb.org/</c>); requests use relative URLs, so without a base address the
/// first call throws <see cref="InvalidOperationException"/> and without the slash the path is
/// resolved against the wrong directory.
/// </param>
/// <param name="clock">
/// Must be monotonic: <see cref="SlidingWindowRateLimiter"/> requires a non-decreasing
/// <c>now</c>. Production callers pass a fixed UTC base plus <c>Stopwatch.Elapsed</c>,
/// never a raw <c>DateTimeOffset.UtcNow</c>, which NTP can step backwards mid-run.
/// </param>
public sealed class TmdbClient(
    HttpClient http,
    string token,
    SlidingWindowRateLimiter limiter,
    RequestBudget budget,
    Func<DateTimeOffset> clock)
{
    private const int MaxAttempts = 5;

    // An unbounded Retry-After silently stalls a run (TMDB could send 3600), and past ~49.7 days
    // Task.Delay throws. Anything the server asks for beyond this is capped.
    private static readonly TimeSpan MaxRetryWait = TimeSpan.FromSeconds(60);

    // Trimmed once so that auth-mode detection and what goes on the wire agree on one string.
    // Trimmed once: Detect and the send must agree on the exact same string, or a token
    // with stray whitespace could be classified one way and transmitted another.
    private static string Clean(string? raw) => (raw ?? string.Empty).Trim();

    private readonly string _token = Clean(token);
    private readonly TmdbAuthMode _mode = TmdbAuth.Detect(Clean(token));

    public bool BudgetExhausted { get; private set; }

    public int RequestsUsed => budget.Used;

    /// <summary>
    /// Cast members skipped as unreadable (not an object, or no usable <c>name</c>) across every credits response this client
    /// has read. One odd member is skipped by design, so a run is not lost to it; the count is how that stays visible.
    /// A TMDB change that renames <c>name</c> skips every member of every film, which is thousands here and zero on a
    /// healthy run. A cast that is not read (a <c>castLimit</c> of 0) or is absent counts nothing.
    /// </summary>
    public int CastMembersSkipped { get; private set; }

    /// <summary>
    /// Titles whose content-rating block (<c>release_dates</c> or <c>content_ratings</c>) was not in a shape the parser
    /// reads, across every response this client has read. A certification is additive, unlike <c>genres</c>, which the
    /// genre filter depends on and which therefore still halts the run. One odd block is skipped by design, so a run is not
    /// lost to it: TMDB sends the same body every time, so a halt would last until the code changed. The title is recorded
    /// as never checked (a null lookup), never as checked-none, which is terminal and would claim TMDB was asked and
    /// carries nothing. The count is how that stays visible. A TMDB change to the block skips every title, which is
    /// thousands here and zero on a healthy run.
    /// </summary>
    public int CertificationsSkipped { get; private set; }

    public async Task<IReadOnlyList<MovieCandidate>> SearchMoviesAsync(
        string title, int? year, CancellationToken ct)
    {
        var path = $"3/search/movie?query={Uri.EscapeDataString(title)}" +
                   (year is { } y ? $"&year={y}" : string.Empty);

        using var doc = await GetAsync(path, ct);
        if (doc is null) return [];

        var results = new List<MovieCandidate>();
        foreach (var el in SearchResults(doc.RootElement, path))
        {
            var date = OptionalString(el, "release_date", path);
            int? parsedYear = date is { Length: >= 4 } && int.TryParse(date[..4], out var yy) ? yy : null;

            results.Add(new MovieCandidate(
                RequiredInt(el, "id", path),
                OptionalString(el, "title", path) ?? "",
                parsedYear,
                null,  // search results carry no runtime; filled by GetMovieWithReleasesAsync
                [],    // nor credits
                OptionalDouble(el, "popularity", path)));
        }
        return results;
    }

    /// <summary>
    /// One candidate's details, with its <c>release_dates</c> block carried UNPARSED beside them. The block rides on the
    /// request the pass already makes, so it costs nothing; it is not read here because most candidates lose the match,
    /// and a malformed block on a film that is not even in the library must not stop the run.
    /// </summary>
    /// <remarks>
    /// The block is a <see cref="JsonElement.Clone"/>, which owns its own buffer and so outlives the response document.
    /// Absent is carried as null (never checked), exactly as <see cref="GetMovieWithCreditsAsync"/> treats it. The
    /// caller parses the WINNER's with <see cref="TmdbMovieWithReleases.Certification"/> and nobody else's.
    /// </remarks>
    /// <exception cref="TmdbShapeException">A typed member of the details body has the wrong shape. The
    /// <c>release_dates</c> block is NOT checked here: <see cref="CertificationOf"/> reads it.</exception>
    public async Task<TmdbMovieWithReleases?> GetMovieWithReleasesAsync(int id, CancellationToken ct)
    {
        var path = $"3/movie/{id}?append_to_response=release_dates";
        using var doc = await GetAsync(path, ct);
        if (doc is null) return null;

        var movie = Shaped<TmdbMovie>(doc.RootElement, path);
        if (movie is null) return null;

        JsonElement? releases = doc.RootElement.TryGetProperty("release_dates", out var block) ? block.Clone() : null;
        return new TmdbMovieWithReleases(id, movie, releases);
    }

    /// <summary>
    /// The same request as <see cref="GetMovieWithReleasesAsync"/> (same path, so the same single request against the
    /// budget), returning ONLY the <c>release_dates</c> block. The film record is never parsed.
    /// </summary>
    /// <remarks>
    /// For the one caller that discards the details: the ratings backfill writes its payload from disk, so a fault in a
    /// member it never reads (<c>genres</c>) must not stop a pass that costs the owner about 1,600 requests. The ordinary
    /// run keeps <see cref="GetMovieWithReleasesAsync"/> and still halts on that fault. The block is a
    /// <see cref="JsonElement.Clone"/>, which owns its own buffer and so outlives the response document. Null covers a
    /// 404, a tripped budget and a body with no block: all never checked.
    /// </remarks>
    public async Task<JsonElement?> GetReleaseDatesAsync(int id, CancellationToken ct)
    {
        var path = $"3/movie/{id}?append_to_response=release_dates";
        using var doc = await GetAsync(path, ct);
        if (doc is null) return null;

        return doc.RootElement.TryGetProperty("release_dates", out var block) ? block.Clone() : null;
    }

    public async Task<IReadOnlyList<string>> GetDirectorsAsync(int movieId, CancellationToken ct)
        => (await GetCreditsAsync(movieId, 0, ct))?.Directors ?? [];

    /// <summary>
    /// One credits request, read in full: the directors (the scorer needs them) and the top
    /// <paramref name="castLimit"/> billed cast (the record keeps them). Throwing the cast away after paying for
    /// it is what made it unrecoverable from the cache. Null for a 404 or an exhausted budget.
    /// <para>A <i>member</i> that cannot be read (not an object, no usable <c>name</c>, a mistyped <c>order</c>) is
    /// skipped: this sits in the scoring path, and one odd entry must not abort a seed.</para>
    /// <para>A <i>container</i> of the wrong shape is a different thing. A body that is not an object, or a
    /// <c>cast</c> or <c>crew</c> that is present but not an array, means TMDB changed the response for every film, and
    /// the pipeline would cache the empty result as "TMDB has none" for five months. It throws instead.</para>
    /// </summary>
    /// <exception cref="InvalidDataException">The body, <c>cast</c> or <c>crew</c> has the wrong shape. The cast is not
    /// read when <paramref name="castLimit"/> is 0 or less, so its shape is not checked then.</exception>
    public async Task<TmdbCredits?> GetCreditsAsync(int movieId, int castLimit, CancellationToken ct)
    {
        using var doc = await GetAsync($"3/movie/{movieId}/credits", ct);
        if (doc is null) return null;

        RequireObject(doc.RootElement, movieId);
        return new TmdbCredits(
            Directors(doc.RootElement, movieId), TopBilledCast(doc.RootElement, castLimit, movieId));
    }

    /// <summary>
    /// Details (with genres and collection), the top-billed cast and the US certification in a single request, for the
    /// paths that never saw the credits during a search: a payload past its refresh window and a film named by an
    /// override. A body with no <c>credits</c> property at all (TMDB omits it without <c>append_to_response</c>) gives
    /// an empty cast rather than a second request or an exception. A <c>credits</c> that is present but not an object,
    /// or whose <c>cast</c> is present but not an array, throws: see <see cref="GetCreditsAsync"/>. A body with no
    /// <c>release_dates</c> property gives a null certification (never checked); one with the property but no US
    /// certification in it gives a lookup whose value is null (checked, none): see <see cref="UsCertification"/>. A
    /// <c>release_dates</c> block of the wrong shape gives a null certification too (never checked) and counts one in
    /// <see cref="CertificationsSkipped"/>; the rest of the body is still read, and still throws.
    /// </summary>
    /// <exception cref="InvalidDataException">The <c>credits</c> value or its <c>cast</c> has the wrong shape.</exception>
    /// <exception cref="TmdbShapeException">A typed member of the details body, such as <c>genres</c>, has the wrong
    /// shape. The <c>release_dates</c> block does not throw.</exception>
    public async Task<TmdbMovieWithCast?> GetMovieWithCreditsAsync(int id, int castLimit, CancellationToken ct)
    {
        using var doc = await GetAsync($"3/movie/{id}?append_to_response=credits,release_dates", ct);
        if (doc is null) return null;

        var movie = Shaped<TmdbMovie>(doc.RootElement, $"3/movie/{id}?append_to_response=credits,release_dates");
        if (movie is null) return null;

        IReadOnlyList<TmdbCastMember> cast = [];
        if (doc.RootElement.TryGetProperty("credits", out var credits))
        {
            RequireObject(credits, id);
            cast = TopBilledCast(credits, castLimit, id);
        }

        // No release_dates property at all is NULL (never checked), not a lookup that found nothing: TMDB omits an
        // appended block it could not build, and that is not the same as the country carrying no certification.
        var certification = doc.RootElement.TryGetProperty("release_dates", out var releases)
            ? ReadCertification(() => UsCertification(releases, id))
            : null;
        return new TmdbMovieWithCast(movie, cast, certification);
    }

    /// <summary>
    /// A film's certification from its carried <c>release_dates</c> block: null when the body had no block, and null
    /// (counted in <see cref="CertificationsSkipped"/>) when the block has the wrong shape. Never checked in both cases.
    /// </summary>
    internal CertificationLookup? CertificationOf(TmdbMovieWithReleases movie)
        => ReadCertification(() => movie.Certification());

    /// <summary>
    /// The same read for a bare <c>release_dates</c> block, with the same fault handling: a malformed block is a null
    /// lookup (never checked) and a count.
    /// </summary>
    internal CertificationLookup? CertificationOf(int id, JsonElement releaseDates)
        => ReadCertification(() => UsCertification(releaseDates, id));

    /// <summary>
    /// Runs one certification parse and turns its shape fault into a null lookup and a count. The catch is around the
    /// parse and nothing else: a fault in a record parse (<c>Shaped</c>) is load-bearing and must reach the caller.
    /// </summary>
    private CertificationLookup? ReadCertification(Func<CertificationLookup?> parse)
    {
        try
        {
            return parse();
        }
        catch (TmdbShapeException)
        {
            CertificationsSkipped++;
            return null;
        }
    }

    /// <summary>The US certification on a film's <c>release_dates</c>, or a lookup that found none.</summary>
    /// <remarks>
    /// <para>
    /// <b>The FIRST NON-EMPTY certification on the US entry</b>, in the order TMDB lists them. TMDB's
    /// entries are per release type (premiere, theatrical, digital, physical, TV) and several of them
    /// routinely carry an empty string while a later one carries the rating, so a reader that takes the
    /// first entry gets nothing for a great many films. The type is deliberately not inspected: the
    /// certification does not differ between a film's own release types in practice, and a filter on type
    /// would discard the rating whenever TMDB files it under one this code did not anticipate.
    /// </para>
    /// <para>
    /// <b>A result is always returned, never null.</b> Finding nothing is the lookup having run, which is
    /// a different state from never having looked, and the caller stores that difference.
    /// </para>
    /// </remarks>
    /// <exception cref="TmdbShapeException">The block itself is not an object (a number, string, array, boolean or JSON <c>null</c>), or the <c>results</c> or the US entry's <c>release_dates</c> is present but not an array, or a
    /// <c>certification</c> on the US entry is present but is neither a string nor JSON <c>null</c> (a number, object, array
    /// or boolean). An ABSENT member and a JSON <c>null</c> are both an absence, like a blank string, not a fault.</exception>
    internal static CertificationLookup UsCertification(JsonElement releaseDates, int id)
    {
        if (releaseDates.ValueKind != JsonValueKind.Object)
            throw new TmdbShapeException($"3/movie/{id} release_dates is {releaseDates.ValueKind}, not an object.");
        if (!releaseDates.TryGetProperty("results", out var results)) return new CertificationLookup(null);
        if (results.ValueKind != JsonValueKind.Array)
            throw new TmdbShapeException($"3/movie/{id} release_dates.results is {results.ValueKind}, not an array.");

        foreach (var country in results.EnumerateArray())
        {
            if (country.ValueKind != JsonValueKind.Object) continue;
            if (!country.TryGetProperty("iso_3166_1", out var code)) continue;
            if (code.ValueKind != JsonValueKind.String) continue;
            if (!string.Equals(code.GetString(), Certifications.Country, StringComparison.Ordinal)) continue;

            if (!country.TryGetProperty("release_dates", out var entries)) return new CertificationLookup(null);
            if (entries.ValueKind != JsonValueKind.Array)
                throw new TmdbShapeException(
                    $"3/movie/{id} release_dates for {Certifications.Country} is {entries.ValueKind}, not an array.");

            foreach (var entry in entries.EnumerateArray())
            {
                if (entry.ValueKind != JsonValueKind.Object) continue;
                if (!entry.TryGetProperty("certification", out var cert)) continue;
                if (cert.ValueKind == JsonValueKind.Null) continue;
                if (cert.ValueKind != JsonValueKind.String)
                    throw new TmdbShapeException(
                        $"3/movie/{id} release_dates for {Certifications.Country} has a certification that is {cert.ValueKind}, not a string.");

                var text = cert.GetString();
                if (!string.IsNullOrWhiteSpace(text)) return new CertificationLookup(text.Trim());
            }

            return new CertificationLookup(null);
        }

        return new CertificationLookup(null);
    }

    /// <summary>The US rating on a series' <c>content_ratings</c>, or a lookup that found none.</summary>
    /// <remarks>
    /// One rating per country here, not a list per release type, so this is the simpler of the pair. The
    /// same two rules hold: whitespace is not a rating, and finding nothing returns a result rather than
    /// null.
    /// </remarks>
    /// <exception cref="TmdbShapeException">The block itself is not an object (a number, string, array, boolean or JSON <c>null</c>), or the <c>results</c> is present but not an array, or the US entry's <c>rating</c> is present
    /// but is neither a string nor JSON <c>null</c> (a number, object, array or boolean). An ABSENT <c>rating</c> and a JSON
    /// <c>null</c> are both an absence, like a blank string, not a fault.</exception>
    internal static CertificationLookup UsRating(JsonElement contentRatings, int id)
    {
        if (contentRatings.ValueKind != JsonValueKind.Object)
            throw new TmdbShapeException($"3/tv/{id} content_ratings is {contentRatings.ValueKind}, not an object.");
        if (!contentRatings.TryGetProperty("results", out var results)) return new CertificationLookup(null);
        if (results.ValueKind != JsonValueKind.Array)
            throw new TmdbShapeException($"3/tv/{id} content_ratings.results is {results.ValueKind}, not an array.");

        foreach (var country in results.EnumerateArray())
        {
            if (country.ValueKind != JsonValueKind.Object) continue;
            if (!country.TryGetProperty("iso_3166_1", out var code)) continue;
            if (code.ValueKind != JsonValueKind.String) continue;
            if (!string.Equals(code.GetString(), Certifications.Country, StringComparison.Ordinal)) continue;

            if (!country.TryGetProperty("rating", out var rating)) return new CertificationLookup(null);
            if (rating.ValueKind == JsonValueKind.Null) return new CertificationLookup(null);
            if (rating.ValueKind != JsonValueKind.String)
                throw new TmdbShapeException(
                    $"3/tv/{id} content_ratings for {Certifications.Country} has a rating that is {rating.ValueKind}, not a string.");

            var text = rating.GetString();
            return new CertificationLookup(string.IsNullOrWhiteSpace(text) ? null : text.Trim());
        }

        return new CertificationLookup(null);
    }

    /// <summary>A string property, or null when it is absent, null, or not a string (GetString would throw on a number).</summary>
    private static string? StringOf(JsonElement obj, string name)
        => obj.ValueKind == JsonValueKind.Object && obj.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String
            ? v.GetString()
            : null;

    /// <summary>
    /// The credits object itself, checked once by each caller before <see cref="Directors"/> and
    /// <see cref="TopBilledCast"/> read it. Callers pass what TMDB sent for <c>credits</c>, so anything but an object
    /// is a changed response, not a film with no credits.
    /// </summary>
    private static void RequireObject(JsonElement credits, int movieId)
    {
        if (credits.ValueKind != JsonValueKind.Object) throw ShapeChanged(movieId, "credits", credits, "an object");
    }

    /// <summary>
    /// The <c>cast</c> or <c>crew</c> array of a credits object: null when the property is absent, an exception when it
    /// is present as anything but an array. Absent is not the same as mistyped: a credits object with no <c>cast</c>
    /// yields no cast, as it always has.
    /// </summary>
    private static JsonElement? ArrayOf(JsonElement credits, string name, int movieId)
    {
        if (!credits.TryGetProperty(name, out var value)) return null;
        if (value.ValueKind != JsonValueKind.Array) throw ShapeChanged(movieId, $"credits.{name}", value, "an array");
        return value;
    }

    private static InvalidDataException ShapeChanged(int movieId, string field, JsonElement actual, string expected)
        => new($"TMDB sent the credits of film {movieId} with '{field}' as {actual.ValueKind.ToString().ToLowerInvariant()}, " +
               $"not {expected}. A container that changes shape changes for every film, and caching the empty result " +
               "would hide it for months, so the run stops here.");

    private static IReadOnlyList<string> Directors(JsonElement credits, int movieId)
    {
        if (ArrayOf(credits, "crew", movieId) is not { } crew) return [];

        return [.. crew.EnumerateArray()
            .Where(c => StringOf(c, "job") == "Director")
            .Select(c => StringOf(c, "name") ?? "")
            .Where(n => n.Length > 0)];
    }

    /// <summary>TMDB lists the whole cast, hundreds of people for a big film; billing is its <c>order</c> field.</summary>
    private IReadOnlyList<TmdbCastMember> TopBilledCast(JsonElement credits, int limit, int movieId)
    {
        if (limit <= 0 || ArrayOf(credits, "cast", movieId) is not { } cast) return [];

        // ArrayOf above is what THROWS on a cast that is present and not an array; CachePayload.TopBilled
        // answers an empty list for that shape instead, because the editor must never throw across the interop
        // boundary. The order of these two calls is therefore load-bearing: the strict check first, the shared
        // selection second.
        var readable = cast.EnumerateArray().Count(c => !string.IsNullOrWhiteSpace(StringOf(c, "name")));
        CastMembersSkipped += cast.GetArrayLength() - readable;

        return CachePayload.TopBilled(credits, limit);
    }

    public Task<(TmdbSeries? Series, CertificationLookup? Certification)> SearchSeriesAsync(string name, CancellationToken ct)
        => SearchSeriesAsync(name, null, ct);

    /// <param name="firstAirYear">
    /// When given, TMDB is asked for series whose first air date falls in that year, which is what tells
    /// "The Biggest Loser" (2004) from "The Biggest Loser" (2020). Mirrors the year on <see cref="SearchMoviesAsync"/>.
    /// </param>
    /// <returns>
    /// The first hit's details and its US rating, from the ONE details request that already followed the search
    /// (<see cref="GetSeriesWithRatingAsync"/>). No hit, or a refused request, is <c>(null, null)</c>.
    /// </returns>
    public async Task<(TmdbSeries? Series, CertificationLookup? Certification)> SearchSeriesAsync(
        string name, int? firstAirYear, CancellationToken ct)
    {
        var path = $"3/search/tv?query={Uri.EscapeDataString(name)}" +
                   (firstAirYear is { } y ? $"&first_air_date_year={y}" : string.Empty);

        using var doc = await GetAsync(path, ct);
        if (doc is null) return (null, null);

        var first = SearchResults(doc.RootElement, path).FirstOrDefault();
        if (first.ValueKind == JsonValueKind.Undefined) return (null, null);

        return await GetSeriesWithRatingAsync(RequiredInt(first, "id", path), ct);
    }

    /// <summary>A series and its US rating in ONE request, which is why the rating costs nothing.</summary>
    /// <remarks>
    /// The one call that fetches a series. A body with no <c>content_ratings</c> property gives a null rating
    /// (never checked), not a lookup that found none. A block of the wrong shape (see <see cref="UsRating"/>) gives a
    /// null rating too and counts one in <see cref="CertificationsSkipped"/>.
    /// </remarks>
    /// <exception cref="TmdbShapeException">A typed member of the details body has the wrong shape. The
    /// <c>content_ratings</c> block does not throw.</exception>
    public async Task<(TmdbSeries? Series, CertificationLookup? Certification)> GetSeriesWithRatingAsync(
        int id, CancellationToken ct)
    {
        using var doc = await GetAsync($"3/tv/{id}?append_to_response=content_ratings", ct);
        if (doc is null) return (null, null);

        var series = Shaped<TmdbSeries>(doc.RootElement, $"3/tv/{id}?append_to_response=content_ratings");
        if (series is null) return (null, null);

        var rating = doc.RootElement.TryGetProperty("content_ratings", out var ratings)
            ? ReadCertification(() => UsRating(ratings, id))
            : null;

        return (series, rating);
    }

    public async Task<TmdbSeason?> GetSeasonAsync(int seriesId, int season, CancellationToken ct)
        => await GetAsAsync<TmdbSeason>($"3/tv/{seriesId}/season/{season}", ct);

    private async Task<T?> GetAsAsync<T>(string path, CancellationToken ct) where T : class
    {
        using var doc = await GetAsync(path, ct);
        return doc is null ? null : Shaped<T>(doc.RootElement, path);
    }

    /// <summary>
    /// The body as <typeparamref name="T"/>, with a wrong member type reported as a response-shape fault.
    /// </summary>
    /// <remarks>
    /// This runs OUTSIDE <see cref="GetAsync"/>'s try, and deliberately so: that try normalizes a body which is not
    /// JSON into a retryable failure, and a body whose members have the wrong types is not retryable. TMDB will send
    /// the identical body five times, and each one is a request off a budget the owner pays for. So this is converted
    /// where it happens rather than being allowed to fall through to the retry loop.
    /// </remarks>
    private static T? Shaped<T>(JsonElement body, string path) where T : class
    {
        try
        {
            return body.Deserialize<T>();
        }
        catch (JsonException ex)
        {
            throw new TmdbShapeException(
                $"TMDB's response to {path} parsed as JSON but does not have the shape this tool reads: {ex.Message}",
                ex);
        }
    }

    /// <summary>
    /// The <c>results</c> array of a search response. A missing property threw <see cref="KeyNotFoundException"/>
    /// here and a non-array threw <see cref="InvalidOperationException"/>, both straight out to the catch-all.
    /// </summary>
    private static JsonElement.ArrayEnumerator SearchResults(JsonElement body, string path)
    {
        if (!body.TryGetProperty("results", out var results))
            throw new TmdbShapeException(
                $"TMDB's response to {path} has no 'results' property. Every search response carries one, so this "
                + "is a changed API or a body from something other than TMDB.");

        if (results.ValueKind != JsonValueKind.Array)
            throw new TmdbShapeException(
                $"TMDB's response to {path} has 'results' as "
                + $"{results.ValueKind.ToString().ToLowerInvariant()}, not an array.");

        return results.EnumerateArray();
    }

    // ---- one member of a search hit ----------------------------------------------------------------
    //
    // Every one of these was read with the method that throws on the wrong type: GetProperty for a missing
    // property (KeyNotFoundException), GetInt32 / GetDouble / GetString for a value of another kind
    // (InvalidOperationException). None of those is caught anywhere, so a changed search response ended a run on
    // the catch-all's stack trace. TryGetInt32 is NOT the fix and reads as though it were: it returns false only
    // for a number that will not fit an int, and throws for a value that is not a number at all.

    /// <summary>A member the hit cannot be used without: its TMDB id.</summary>
    private static int RequiredInt(JsonElement hit, string name, string path)
    {
        if (!hit.TryGetProperty(name, out var value) || value.ValueKind != JsonValueKind.Number)
            throw new TmdbShapeException(
                $"TMDB sent a search hit for {path} with '{name}' as "
                + $"{(hit.TryGetProperty(name, out var v) ? v.ValueKind.ToString().ToLowerInvariant() : "absent")}, "
                + "not a number, so there is nothing to look up.");

        if (!value.TryGetInt32(out var number))
            throw new TmdbShapeException($"TMDB sent a search hit for {path} with a '{name}' too large to be a TMDB id: {value}.");

        return number;
    }

    /// <summary>A member a hit may omit. Absent is not the same as the wrong type: absent is ordinary.</summary>
    private static string? OptionalString(JsonElement hit, string name, string path)
    {
        if (!hit.TryGetProperty(name, out var value) || value.ValueKind == JsonValueKind.Null) return null;

        return value.ValueKind == JsonValueKind.String
            ? value.GetString()
            : throw new TmdbShapeException(
                $"TMDB sent a search hit for {path} with '{name}' as {value.ValueKind.ToString().ToLowerInvariant()}, not a string.");
    }

    /// <summary>As <see cref="OptionalString"/>, for popularity, which only orders the candidates.</summary>
    private static double OptionalDouble(JsonElement hit, string name, string path)
    {
        if (!hit.TryGetProperty(name, out var value) || value.ValueKind == JsonValueKind.Null) return 0d;

        return value.ValueKind == JsonValueKind.Number
            ? value.GetDouble()
            : throw new TmdbShapeException(
                $"TMDB sent a search hit for {path} with '{name}' as {value.ValueKind.ToString().ToLowerInvariant()}, not a number.");
    }

    /// <summary>
    /// Single choke point: budget first, then rate limit, then send with backoff.
    /// Returns null when the budget is spent so callers stop cleanly, and for a 404.
    /// Every attempt, retries included, passes budget -> DelayBefore -> wait -> Record.
    /// Throws <see cref="HttpRequestException"/> for a non-retryable status or once the retries
    /// are spent; transport faults and bad bodies surface as its <c>InnerException</c>.
    /// </summary>
    private async Task<JsonDocument?> GetAsync(string path, CancellationToken ct)
    {
        for (var attempt = 1; attempt <= MaxAttempts; attempt++)
        {
            if (!budget.TryConsume()) { BudgetExhausted = true; return null; }

            var delay = limiter.DelayBefore(clock());
            if (delay > TimeSpan.Zero) await Task.Delay(delay, ct);
            limiter.Record(clock());

            HttpRequestException failure;
            TimeSpan? retryAfter = null;
            var retryable = true;
            try
            {
                using var req = CreateRequest(path);
                using var res = await http.SendAsync(req, ct);
                // Read BEFORE the success check deliberately. The bad-body tests send Retry-After
                // on a response the parse then rejects, so the retry waits their stubbed delay
                // instead of the real backoff. Moving this below the check reads as a tidy-up and
                // makes those tests take 15 seconds.
                retryAfter = res.Headers.RetryAfter?.Delta;

                if (res.IsSuccessStatusCode)
                    return JsonDocument.Parse(await res.Content.ReadAsStringAsync(ct));

                if (res.StatusCode == HttpStatusCode.NotFound) return null;

                retryable = res.StatusCode == HttpStatusCode.TooManyRequests || (int)res.StatusCode >= 500;
                failure = new HttpRequestException(
                    $"TMDB {(int)res.StatusCode} for {path}", null, res.StatusCode);
            }
            catch (Exception ex) when (
                (ex is HttpRequestException or TaskCanceledException or JsonException)
                && !ct.IsCancellationRequested)
            {
                // A reset connection, a timeout, or a 200 carrying a proxy or captive-portal page.
                // A cancellation the caller asked for is excluded and propagates untouched.
                failure = new HttpRequestException($"TMDB request for {path} failed: {ex.Message}", ex);
            }

            if (!retryable || attempt == MaxAttempts) throw failure;

            var wait = retryAfter ?? TimeSpan.FromSeconds(Math.Pow(2, attempt - 1));
            if (wait > MaxRetryWait) wait = MaxRetryWait;
            if (wait > TimeSpan.Zero) await Task.Delay(wait, ct);
        }

        throw new UnreachableException(); // the final attempt always returns or throws above
    }

    private HttpRequestMessage CreateRequest(string path)
    {
        var url = path;
        if (_mode == TmdbAuthMode.QueryKey)
            url += (path.Contains('?') ? "&" : "?") + $"api_key={Uri.EscapeDataString(_token)}";

        var req = new HttpRequestMessage(HttpMethod.Get, url);
        if (_mode == TmdbAuthMode.BearerToken)
            req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", _token);
        return req;
    }
}
