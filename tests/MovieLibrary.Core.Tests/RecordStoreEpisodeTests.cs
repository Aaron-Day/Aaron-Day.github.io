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

    /// <remarks>
    /// <see cref="EpisodeOverride"/> is positional, so an omitted "season" reads as 0 and meets the same rule.
    /// The message has to name that cause too, or the owner is told about a bucket he never mentioned.
    /// </remarks>
    [Fact]
    public void AMissingSeasonIsRejectedAndTheMessageNamesTheMissingKeyAsACause()
    {
        var error = Rejected(Series("""[{"episode":1}]"""));

        Assert.Contains("targets season 0", error.Message, StringComparison.Ordinal);
        Assert.Contains("the key is missing", error.Message, StringComparison.Ordinal);
        Assert.Contains("bucket", error.Message, StringComparison.Ordinal);
    }

    /// <remarks>
    /// Negative numbers, because the rule is "below one" and a mutation to "equals zero" passes every
    /// input the zero tests use.
    /// </remarks>
    [Fact]
    public void ANegativeSeasonIsRejected()
    {
        var error = Rejected(Series("""[{"season":-1,"episode":1}]"""));

        Assert.Contains("targets season -1", error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void ANegativeEpisodeIsRejected()
    {
        var error = Rejected(Series("""[{"season":1,"episode":-2}]"""));

        Assert.Contains("targets episode -2", error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void AnEmptyStringRowNameIsRejected()
    {
        var error = Rejected(Series("""[{"season":1,"episode":1,"row":""}]"""));

        Assert.Contains("empty row name", error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void ATmdbBlockWithNothingInItIsRejectedWhetherOrNotAnythingIsOverwritten()
    {
        var withOverwrite = Rejected(Series("""[{"season":1,"episode":1,"title":"T","tmdb":{}}]"""));
        var placementOnly = Rejected(Series("""[{"season":1,"episode":1,"owned":true,"tmdb":{}}]"""));

        Assert.Contains("\"tmdb\" block with nothing in it", withOverwrite.Message, StringComparison.Ordinal);
        Assert.Contains("\"tmdb\" block with nothing in it", placementOnly.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void ATmdbBlockWithAnyOneMemberIsAccepted()
    {
        var store = Read(Series("""[{"season":1,"episode":1,"runtime":40,"tmdb":{"runtime":42}}]"""));

        Assert.Equal(42, Assert.Single(Assert.Single(store.Series).Episodes).Tmdb!.Runtime);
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

    /// <remarks>
    /// <b>The editor's save path is Write then Read</b> (<c>StoreDraft.ToValidatedJson</c>), and every other test
    /// here only reads hand-written text. Every member is set, so a member the serializer dropped or mangled
    /// shows as a difference; the expected values are literals and the written text is only the middle step.
    /// </remarks>
    [Fact]
    public void AFullyPopulatedOverrideSurvivesWriteThenRead()
    {
        var first = Read(Series("""
            [{"season":2,"episode":5,"row":"Ep Five","owned":false,
              "extra":{"Shelf":"C2","Disc":"3"},
              "title":"Typed Title","air":"2019-04-07","runtime":44,"overview":"Typed overview.",
              "tmdb":{"title":"TMDB Title","air":"2019-04-08","runtime":43,"overview":"TMDB overview."}}]
            """));

        var again = Read(RecordStoreReader.Write(first));

        var episode = Assert.Single(Assert.Single(again.Series).Episodes);
        Assert.Equal(2, episode.Season);
        Assert.Equal(5, episode.Episode);
        Assert.Equal("Ep Five", episode.Row);
        Assert.False(episode.Owned);
        Assert.Equal(2, episode.Extra!.Count);
        Assert.Equal("C2", episode.Extra["Shelf"]);
        Assert.Equal("3", episode.Extra["Disc"]);
        Assert.Equal("Typed Title", episode.Title);
        Assert.Equal("2019-04-07", episode.Air);
        Assert.Equal(44, episode.Runtime);
        Assert.Equal("Typed overview.", episode.Overview);
        Assert.Equal("TMDB Title", episode.Tmdb!.Title);
        Assert.Equal("2019-04-08", episode.Tmdb.Air);
        Assert.Equal(43, episode.Tmdb.Runtime);
        Assert.Equal("TMDB overview.", episode.Tmdb.Overview);
    }

    private static RecordStore StoreWith(params EpisodeOverride[] episodes) => new()
    {
        Version = RecordStore.CurrentVersion,
        Films = [],
        Series =
        [
            new SeriesEntry
            {
                IdentityKey = "0123456789abcdef0123456789abcdef01234567",
                Record = new RecordOverride { TmdbId = 11 },
                Episodes = episodes,
            },
        ],
    };

    /// <remarks>
    /// <c>WhenWritingNull</c> ignores nulls and not empty collections, so without the writer's own rule every
    /// series the editor saved would gain an <c>"episodes": []</c> line. Both directions, as literal text.
    /// </remarks>
    [Fact]
    public void ASeriesWithNoOverridesIsWrittenWithNoEpisodesKeyAndReadsBackEmpty()
    {
        var written = RecordStoreReader.Write(StoreWith());

        Assert.DoesNotContain("\"episodes\"", written, StringComparison.Ordinal);
        Assert.Empty(Assert.Single(Read(written).Series).Episodes);
    }

    [Fact]
    public void ASeriesWithAnOverrideIsWrittenWithTheEpisodesKeyAndReadsBackIntact()
    {
        var written = RecordStoreReader.Write(StoreWith(new EpisodeOverride(3, 7, Row: "Seven")));

        Assert.Contains("\"episodes\": [", written, StringComparison.Ordinal);
        var episode = Assert.Single(Assert.Single(Read(written).Series).Episodes);
        Assert.Equal(3, episode.Season);
        Assert.Equal(7, episode.Episode);
        Assert.Equal("Seven", episode.Row);
    }

    [Fact]
    public void AVersionThreeStoreWithNoEpisodesArrayReadsAsEmpty()
    {
        var store = Read("""{"version":3,"films":[],"series":[{"identityKey":"0123456789abcdef0123456789abcdef01234567","record":{"tmdbId":11}}]}""");

        Assert.Equal(4, store.Version);
        Assert.Empty(Assert.Single(store.Series).Episodes);
    }
}
