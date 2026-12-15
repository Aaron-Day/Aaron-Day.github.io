using System.Net;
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
    /// Answers every request with one canned response, so the failures a real network will not produce on
    /// demand can be produced here.
    /// </summary>
    private sealed class CannedHandler(Func<HttpResponseMessage> make) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            // Honours the token, because a real handler does. A stub that ignored it would let
            // TheCallersOwnCancellationPropagates pass or fail for reasons that have nothing to do with
            // SearchAsync's filter, which is the whole thing that test exists to pin.
            ct.ThrowIfCancellationRequested();
            return Task.FromResult(make());
        }
    }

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
}
