using System.Net;
using MovieLibrary.Core.Caching;
using MovieLibrary.Web.Editor.Tmdb;
using Xunit;

namespace MovieLibrary.Web.Tests;

public class EditorTmdbTests
{
    const string Bearer = "eyJhbGciOiJIUzI1NiJ9.eyJhdWQiOiJ0ZXN0In0.c2ln";

    [Fact]
    public void AV4TokenIsAccepted()
    {
        var holder = new TokenHolder();
        Assert.Equal(TokenVerdict.Accepted, holder.Accept(Bearer));
        Assert.True(holder.Held);
    }

    [Theory]
    [InlineData("  " + Bearer + "  ")]
    [InlineData("Bearer " + Bearer)]
    [InlineData("\"" + Bearer + "\"")]
    [InlineData("'" + Bearer + "'")]
    public void TheShapesAPasteArrivesInAreAllAccepted(string pasted)
    {
        var holder = new TokenHolder();
        Assert.Equal(TokenVerdict.Accepted, holder.Accept(pasted));
    }

    /// <summary>
    /// The security decision of this task. Detect() returns QueryKey for a v3 key AND for a typo, and that
    /// mode exists to put the secret in the URL. The editor sends a header or nothing.
    /// </summary>
    [Theory]
    [InlineData("8f3a2b1c4d5e6f708192a3b4c5d6e7f8")]  // a real-shaped v3 key
    [InlineData("not-a-token-at-all")]
    public void AnythingThatIsNotAV4TokenIsRefused(string pasted)
    {
        var holder = new TokenHolder();
        Assert.Equal(TokenVerdict.NotABearerToken, holder.Accept(pasted));
        Assert.False(holder.Held);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    public void AnEmptyPasteIsNotAnExceptionAndNotAToken(string pasted)
    {
        var holder = new TokenHolder();
        Assert.Equal(TokenVerdict.Empty, holder.Accept(pasted));   // Detect() would THROW on this
        Assert.False(holder.Held);
    }

    [Fact]
    public void ForgetLeavesNothingHeld()
    {
        var holder = new TokenHolder();
        holder.Accept(Bearer);
        holder.Forget();
        Assert.False(holder.Held);
    }

    [Fact]
    public void ARefusedTokenNeverAppearsInTheVerdict()
    {
        // A COMPILE-TIME tripwire, not a runtime guarantee, and the name oversells it. The verdict is an enum
        // on purpose: there is no string field for a token to ride out on. What this line really watches is
        // the enum-ness -- Enum.GetNames<TokenVerdict>() stops compiling the day somebody turns TokenVerdict
        // into a class with a payload, which is the only way a value could get in. The assertion itself can
        // only fail if a member is RENAMED to contain "eyJ". Do not try to strengthen it with reflection over
        // the members: being an enum is already a compile-time fact, and a guard the compiler already is has
        // been written and thrown away three times on this project.
        Assert.All(Enum.GetNames<TokenVerdict>(), name => Assert.DoesNotContain("eyJ", name, StringComparison.Ordinal));
    }

    [Fact]
    public async Task ASearchWithNoTokenNeverReachesTheNetwork()
    {
        var client = new EditorTmdbClient(new TokenHolder());
        var outcome = await client.SearchAsync("fight club", CancellationToken.None);
        Assert.Equal(LookupStatus.NoToken, outcome.Status);
        Assert.Empty(outcome.Results);
    }

    /// <summary>
    /// Answers each request with the next canned response and records the paths asked for, so the failures a
    /// real network will not produce on demand can be produced here and a test can see how MANY requests a
    /// call made.
    /// </summary>
    /// <remarks>
    /// <b>It honours the cancellation token, because a real handler does.</b> A stub that ignored it would let
    /// the cancellation tests pass or fail for reasons that have nothing to do with the filter they exist to
    /// pin. <b>And it records the path</b>: nothing else can catch a details call that quietly became two
    /// requests, which would double what accepting a match costs him.
    /// </remarks>
    private sealed class CannedHandler(params Func<HttpResponseMessage>[] make) : HttpMessageHandler
    {
        private int served;

        public List<string> Paths { get; } = [];

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            ct.ThrowIfCancellationRequested();
            Paths.Add(request.RequestUri!.PathAndQuery.TrimStart('/'));
            return Task.FromResult(make[Math.Min(served++, make.Length - 1)]());
        }
    }

    private static Func<HttpResponseMessage> Json(string body) =>
        () => new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(body) };

    private static Func<HttpResponseMessage> Html(string body) => Json(body);

    private const string MatrixDetails = """
        {"id":603,"title":"The Matrix","overview":"A hacker learns the truth.","tagline":"Welcome to the Real World.",
         "runtime":136,"release_date":"1999-03-30","vote_average":8.2,"poster_path":"/p.jpg","backdrop_path":"/b.jpg",
         "genres":[{"id":28,"name":"Action"}],
         "belongs_to_collection":{"id":2344,"name":"The Matrix Collection"},
         "credits":{"cast":[{"name":"Keanu Reeves","character":"Neo","profile_path":"/k.jpg","order":0}]}}
        """;

    private const string DetailsWithEmptyCredits = """
        {"id":603,"title":"The Matrix","runtime":136,"vote_average":8.2,"credits":{"cast":[]}}
        """;

    private const string NoTitleDetails = """
        {"id":603,"vote_average":8.2}
        """;

    private const string DetailsWithSixCast = """
        {"id":603,"title":"The Matrix","runtime":136,"vote_average":8.2,"credits":{"cast":[
          {"name":"One","order":0},{"name":"Two","order":1},{"name":"Three","order":2},
          {"name":"Four","order":3},{"name":"Five","order":4},{"name":"Six","order":5}]}}
        """;

    private static TokenHolder Holding()
    {
        var holder = new TokenHolder();
        holder.Accept(Bearer);
        return holder;
    }

    /// <summary>
    /// A 200 whose body is not JSON -- a captive portal answering with its own sign-in page is the ordinary
    /// cause. Before the filter covered the parse, JsonException escaped SearchAsync, and an exception
    /// escaping the editor reveals #blazor-error-ui, which is assertive: two assertive sources for one event.
    /// </summary>
    [Fact]
    public async Task A200ThatIsNotJsonComesBackAsAFailureAndNotAThrow()
    {
        using var client = new EditorTmdbClient(Holding(), new CannedHandler(() =>
            new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent("<html>sign in</html>") }));

        var outcome = await client.SearchAsync("fight club", CancellationToken.None);

        Assert.Equal(LookupStatus.Unreachable, outcome.Status);
        Assert.Empty(outcome.Results);
    }

    /// <summary>
    /// A 200 with JSON that is not the shape expected. Parse reads leniently on purpose, so this is Ok with
    /// nothing found rather than a failure -- the distinction the lenient-reading remark claims.
    /// </summary>
    [Fact]
    public async Task A200WithUnexpectedJsonIsAnEmptyResultAndNotAFailure()
    {
        using var client = new EditorTmdbClient(Holding(), new CannedHandler(() =>
            new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent("""{"nothing":"useful"}""") }));

        var outcome = await client.SearchAsync("fight club", CancellationToken.None);

        Assert.Equal(LookupStatus.Ok, outcome.Status);
        Assert.Empty(outcome.Results);
    }

    /// <summary>
    /// A cancellation that IS the caller's token is a new search replacing this one. It must propagate, so the
    /// panel renders nothing for a result the owner has already moved past -- not come back as Unreachable,
    /// which would report a failure that did not happen.
    /// </summary>
    [Fact]
    public async Task TheCallersOwnCancellationPropagates()
    {
        using var cts = new CancellationTokenSource();
        await cts.CancelAsync();

        using var client = new EditorTmdbClient(Holding(), new CannedHandler(() =>
            new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent("""{"results":[]}""") }));

        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => client.SearchAsync("fight club", cts.Token));
    }

    [Fact]
    public async Task TheDetailsRequestAsksForCreditsInTheSameCall()
    {
        var handler = new CannedHandler(Json(MatrixDetails));
        using var client = new EditorTmdbClient(Holding(), handler);

        await client.DetailsAsync(603, CancellationToken.None);

        // One request, not two: a second call for credits would double what an accepted match costs him.
        Assert.Equal("3/movie/603?append_to_response=credits", Assert.Single(handler.Paths));
    }

    [Fact]
    public async Task TheDetailsRequestBuildsAPayloadTheCacheCanRead()
    {
        using var client = new EditorTmdbClient(Holding(), new CannedHandler(Json(MatrixDetails)));

        var outcome = await client.DetailsAsync(603, CancellationToken.None);

        Assert.Equal(LookupStatus.Ok, outcome.Status);
        Assert.NotNull(outcome.Payload?.Movie);
        Assert.Equal(136, outcome.Payload.Movie.Runtime);          // the field a search result does not carry
        Assert.Equal("Action", Assert.Single(outcome.Payload.Movie.Genres!).Name);
        Assert.Equal(2344, outcome.Payload.Movie.BelongsToCollection!.Id);
    }

    /// <summary>
    /// <c>Cast</c> must be <c>[]</c> and never null. Null means "never recorded" to the pipeline, which then
    /// spends a separate credits request on it -- so a null here makes the editor's own success sentence false.
    /// </summary>
    [Fact]
    public async Task AFilmWithNoCastGetsAnEmptyListAndNeverNull()
    {
        using var client = new EditorTmdbClient(Holding(), new CannedHandler(Json(DetailsWithEmptyCredits)));

        var outcome = await client.DetailsAsync(603, CancellationToken.None);

        Assert.NotNull(outcome.Payload);
        Assert.NotNull(outcome.Payload.Cast);
        Assert.Empty(outcome.Payload.Cast);
    }

    /// <summary>
    /// The other way a film has no cast: the response carries no <c>credits</c> key at all. The same rule
    /// holds -- <c>[]</c> and never null -- and it is a separate branch from the empty-array case above, so it
    /// needs its own test or the branch is unpinned.
    /// </summary>
    [Fact]
    public async Task AResponseWithNoCreditsAtAllStillGetsAnEmptyListAndNeverNull()
    {
        using var client = new EditorTmdbClient(Holding(),
            new CannedHandler(Json("""{"id":603,"title":"The Matrix","runtime":136,"vote_average":8.2}""")));

        var outcome = await client.DetailsAsync(603, CancellationToken.None);

        Assert.Equal(LookupStatus.Ok, outcome.Status);
        Assert.NotNull(outcome.Payload?.Cast);
        Assert.Empty(outcome.Payload.Cast);
    }

    /// <summary>
    /// A credits value TMDB sent that this cannot read is REFUSED, not cached as a film with no cast.
    /// TmdbClient throws on these shapes (RequireObject, ArrayOf) because they mean the response changed; the
    /// editor must not throw, so it declines the payload and the owner is told the film could not be read.
    /// </summary>
    /// <remarks>
    /// Caching an empty cast here is the one wrong value the pipeline's own FATAL cannot undo. That failure
    /// halts the run, but LoadDetailsAsync serves a STORED payload verbatim while its Movie is non-null, so a
    /// film the editor had already written keeps the wrong cast for the whole refresh window.
    /// </remarks>
    [Theory]
    [InlineData("\"credits\":\"not an object\"")]
    [InlineData("\"credits\":7")]
    [InlineData("\"credits\":[]")]
    [InlineData("\"credits\":null")]
    [InlineData("\"credits\":{\"cast\":\"not an array\"}")]
    [InlineData("\"credits\":{\"cast\":7}")]
    [InlineData("\"credits\":{\"cast\":null}")]
    public async Task ACreditsValueThisCannotReadIsRefusedRatherThanCachedAsNoCast(string credits)
    {
        var body = $$"""{"id":603,"title":"The Matrix","runtime":136,"vote_average":8.2,{{credits}}}""";
        using var client = new EditorTmdbClient(Holding(), new CannedHandler(Json(body)));

        var outcome = await client.DetailsAsync(603, CancellationToken.None);

        Assert.Equal(LookupStatus.Unreachable, outcome.Status);
        Assert.Null(outcome.Payload);
    }

    /// <summary>
    /// A credits object with no <c>cast</c> key is a film with no cast, not a changed response: the pipeline's
    /// ArrayOf answers null for an absent property and throws only for a present one of the wrong kind.
    /// </summary>
    [Fact]
    public async Task ACreditsObjectWithNoCastKeyIsAFilmWithNoCastAndNotARefusal()
    {
        using var client = new EditorTmdbClient(Holding(),
            new CannedHandler(Json("""{"id":603,"title":"The Matrix","runtime":136,"credits":{}}""")));

        var outcome = await client.DetailsAsync(603, CancellationToken.None);

        Assert.Equal(LookupStatus.Ok, outcome.Status);
        Assert.NotNull(outcome.Payload?.Cast);
        Assert.Empty(outcome.Payload.Cast);
    }

    /// <summary>
    /// HttpClient's own timeout cancels the request rather than throwing HttpRequestException, so it arrives as
    /// an OperationCanceledException with the CALLER's token untouched. Without the arm that reads it, that
    /// escapes as an exception and the host page's error bar appears beside the panel's own saying.
    /// </summary>
    [Fact]
    public async Task AnHttpClientTimeoutOnTheDetailsRequestIsAStatusAndNotAThrow()
    {
        using var client = new EditorTmdbClient(Holding(),
            new CannedHandler(() => throw new TaskCanceledException("The request was canceled due to the configured HttpClient.Timeout")));

        var outcome = await client.DetailsAsync(603, CancellationToken.None);

        Assert.Equal(LookupStatus.Unreachable, outcome.Status);
        Assert.Null(outcome.Payload);
    }

    [Fact]
    public async Task TheCastIsCutToTheSharedLimit()
    {
        using var client = new EditorTmdbClient(Holding(), new CannedHandler(Json(DetailsWithSixCast)));

        var outcome = await client.DetailsAsync(603, CancellationToken.None);

        Assert.Equal(CachePayload.CastLimit, outcome.Payload!.Cast!.Count);
    }

    /// <summary>
    /// The literal, because the test above compares the constant with itself. Every committed payload holds at
    /// most this many cast members, so changing it churns every file under enrich-cache/movies in one commit
    /// and must be a decision, not a side effect: update this number deliberately, with that churn in view.
    /// </summary>
    [Fact]
    public void TheCastLimitIsFourAndCannotChangeQuietly()
    {
        Assert.Equal(4, CachePayload.CastLimit);
    }

    /// <summary>
    /// <c>TmdbMovie.Title</c> is non-nullable and System.Text.Json does not enforce that, so a response with no
    /// title deserializes to <c>Title = null!</c> and would be WRITTEN as <c>"title": null</c>. The pipeline
    /// would then read a film with a null title back out of the cache for five months.
    /// </summary>
    [Fact]
    public async Task AResponseWithNoUsableTitleIsRefusedRatherThanWritten()
    {
        using var client = new EditorTmdbClient(Holding(), new CannedHandler(Json(NoTitleDetails)));

        var outcome = await client.DetailsAsync(603, CancellationToken.None);

        Assert.Equal(LookupStatus.Unreachable, outcome.Status);
        Assert.Null(outcome.Payload);
    }

    /// <summary>A response for a DIFFERENT film is not this film's payload, whatever else it contains.</summary>
    [Fact]
    public async Task AResponseForAnotherIdIsRefused()
    {
        using var client = new EditorTmdbClient(Holding(), new CannedHandler(Json(MatrixDetails)));

        var outcome = await client.DetailsAsync(604, CancellationToken.None);

        Assert.Equal(LookupStatus.Unreachable, outcome.Status);
        Assert.Null(outcome.Payload);
    }

    [Theory]
    [InlineData(HttpStatusCode.Unauthorized, nameof(LookupStatus.Unauthorized))]
    [InlineData(HttpStatusCode.TooManyRequests, nameof(LookupStatus.TooManyRequests))]
    [InlineData(HttpStatusCode.NotFound, nameof(LookupStatus.Unreachable))]
    public async Task EveryFailureComesBackAsAStatusAndNeverAsAThrow(HttpStatusCode code, string expectedName)
    {
        // The name, not the enum: LookupStatus is internal and an xunit theory's signature must be public.
        var expected = Enum.Parse<LookupStatus>(expectedName);
        using var client = new EditorTmdbClient(Holding(), new CannedHandler(() => new HttpResponseMessage(code)));

        var outcome = await client.DetailsAsync(603, CancellationToken.None);

        Assert.Equal(expected, outcome.Status);
        Assert.Null(outcome.Payload);
    }

    [Fact]
    public async Task ABodyThatIsNotJsonIsAStatusAndNotAThrow()
    {
        using var client = new EditorTmdbClient(Holding(), new CannedHandler(Html("<html>sign in</html>")));

        var outcome = await client.DetailsAsync(603, CancellationToken.None);

        Assert.Equal(LookupStatus.Unreachable, outcome.Status);
    }

    /// <summary>The caller's own cancellation is a NEW action replacing this one and must propagate untouched.</summary>
    [Fact]
    public async Task TheCallersDetailsCancellationPropagates()
    {
        using var cts = new CancellationTokenSource();
        await cts.CancelAsync();
        using var client = new EditorTmdbClient(Holding(), new CannedHandler(Json(MatrixDetails)));

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => client.DetailsAsync(603, cts.Token));
    }

    [Fact]
    public async Task NoTokenIsReportedBeforeAnyRequestIsMade()
    {
        var handler = new CannedHandler(Json(MatrixDetails));
        using var client = new EditorTmdbClient(new TokenHolder(), handler);

        var outcome = await client.DetailsAsync(603, CancellationToken.None);

        Assert.Equal(LookupStatus.NoToken, outcome.Status);
        Assert.Empty(handler.Paths);
    }
}
