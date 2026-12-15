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
        // The verdict is an enum on purpose: there is no string for the value to ride out on.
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
}
