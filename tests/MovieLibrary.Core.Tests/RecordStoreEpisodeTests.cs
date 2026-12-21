using MovieLibrary.Core.Store;

namespace MovieLibrary.Core.Tests;

public class RecordStoreEpisodeTests
{
    private static RecordStore Read(string json) => RecordStoreReader.Read(json, "test.json");

    private static RecordStoreException Rejected(string json)
        => Assert.Throws<RecordStoreException>(() => Read(json));

    private static string Series(string episodes) =>
        """
        {"version":4,"films":[],"series":[
          {"identityKey":"0123456789abcdef0123456789abcdef01234567",
           "record":{"tmdbId":11},
           "episodes":
        """ + episodes + "}]}";

    [Fact]
    public void ASeasonOfZeroIsRejectedBecauseZeroIsTheBucketAndNotASeason()
    {
        var error = Rejected(Series("""[{"season":0,"episode":1}]"""));

        Assert.Contains("season 0", error.Message, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("bucket", error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void AnEpisodeBelowOneIsRejected()
    {
        var error = Rejected(Series("""[{"season":1,"episode":0}]"""));

        Assert.Contains("targets episode 0", error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void TwoOverridesForOneSlotAreRejected()
    {
        var error = Rejected(Series("""[{"season":2,"episode":3,"row":"A"},{"season":2,"episode":3,"row":"B"}]"""));

        Assert.Contains("second override for that slot", error.Message, StringComparison.Ordinal);
        Assert.Contains("s2e3", error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void TwoOverridesClaimingOneRowAreRejected()
    {
        var error = Rejected(Series("""[{"season":1,"episode":1,"row":"Pilot"},{"season":1,"episode":2,"row":"Pilot"}]"""));

        Assert.Contains("One purchase cannot be two episodes", error.Message, StringComparison.Ordinal);
        Assert.Contains("\"Pilot\"", error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void AnOverwriteWithNoTmdbEvidenceIsRejected()
    {
        var error = Rejected(Series("""[{"season":1,"episode":1,"title":"Typed","runtime":42}]"""));

        Assert.Contains("overwrites title, runtime with no \"tmdb\" block", error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void AnEmptyRowNameIsRejected()
    {
        var error = Rejected(Series("""[{"season":1,"episode":1,"row":"  "}]"""));

        Assert.Contains("empty row name", error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void APlacementWithARowIsAccepted()
    {
        var store = Read(Series(
            """[{"season":1,"episode":2,"row":"Ep Two","owned":true},{"season":1,"episode":3,"row":"Ep Three","title":"T","tmdb":{"title":"Old"}}]"""));

        var episodes = Assert.Single(store.Series).Episodes;
        Assert.Equal(2, episodes.Count);
        Assert.Equal(1, episodes[0].Season);
        Assert.Equal(2, episodes[0].Episode);
        Assert.Equal("Ep Two", episodes[0].Row);
        Assert.True(episodes[0].Owned);
        Assert.Equal("T", episodes[1].Title);
        Assert.Equal("Old", episodes[1].Tmdb!.Title);
    }

    /// <remarks>Owned with no Row is the owner's "I have this, my sheet never listed it" case.</remarks>
    [Fact]
    public void OwnedWithNoRowIsAccepted()
    {
        var store = Read(Series("""[{"season":4,"episode":9,"owned":true}]"""));

        var episode = Assert.Single(Assert.Single(store.Series).Episodes);
        Assert.Null(episode.Row);
        Assert.True(episode.Owned);
    }

    /// <remarks>
    /// <b>A v2 file has no episodes anywhere, which is indistinguishable from a v4 file with the member
    /// omitted</b> -- so the upgrade is the version number and nothing else.
    /// </remarks>
    [Fact]
    public void AVersionTwoStoreReadsAsCurrentVersionWithNoEpisodeOverrides()
    {
        var store = Read("""{"version":2,"films":[],"series":[{"identityKey":"0123456789abcdef0123456789abcdef01234567","record":{"tmdbId":11}}]}""");

        Assert.Equal(4, store.Version);
        Assert.Equal(4, RecordStore.CurrentVersion);
        Assert.Empty(Assert.Single(store.Series).Episodes);
    }

    [Fact]
    public void AVersionThreeStoreWithNoEpisodesArrayReadsAsEmpty()
    {
        var store = Read("""{"version":3,"films":[],"series":[{"identityKey":"0123456789abcdef0123456789abcdef01234567","record":{"tmdbId":11}}]}""");

        Assert.Equal(4, store.Version);
        Assert.Empty(Assert.Single(store.Series).Episodes);
    }
}
