using MovieLibrary.Core.Store;

namespace MovieLibrary.Core.Tests;

public class RecordStoreEpisodeTests
{
    private static RecordStore Read(string json) => RecordStoreReader.Read(json, "test.json");

    private static RecordStoreException Rejected(string json)
        => Assert.Throws<RecordStoreException>(() => Read(json));

    private static string Series(string episodes) =>
        """
        {"version":5,"films":[],"series":[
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

    /// <remarks>
    /// <b>PARITY WITH A FILM AND A SERIES RECORD, which get this refusal in <c>RequireUsableRecord</c>.</b>
    /// A key with no name can never appear on a page: the site would show the name, and there is none. Until
    /// this rule existed the owner got no word at all that he had typed a field which can never appear.
    /// Whitespace as well as empty, because the reader tests <c>string.IsNullOrWhiteSpace</c> here exactly as
    /// it does there, and a single space renders a term with no text in it just as an empty string does.
    /// </remarks>
    [Theory]
    [InlineData("\"\"")]
    [InlineData("\"  \"")]
    public void AnEpisodeCorrectionWithABlankExtraKeyIsRejected(string key)
    {
        var error = Rejected(Series("[{\"season\":1,\"episode\":1,\"extra\":{" + key + ":\"x\"}}]"));

        Assert.Contains("\"extra\" key that is blank", error.Message, StringComparison.Ordinal);
        Assert.Contains("s1e1", error.Message, StringComparison.Ordinal);
    }

    /// <remarks>
    /// <b>AND A BLANK VALUE IS ACCEPTED, WHICH IS THE DECISION AND NOT THE OTHER HALF OF THE GAP.</b> The
    /// pair says nothing, so <c>ExtraFields</c> gives it no row where a page lists the map -- that is the
    /// designed answer, and it is why <c>"Tape": ""</c> is an ordinary shape in the page fixtures. A reader
    /// that refused it would reject the owner's whole store over one empty cell, and no test here reads his
    /// store, so nothing could tell us whether it holds one. This assertion is what fails if someone
    /// completes the symmetry.
    /// </remarks>
    [Fact]
    public void AnEpisodeCorrectionWithABlankExtraValueIsAccepted()
    {
        var store = Read(Series("""[{"season":1,"episode":1,"extra":{"Tape":"","Disc":"  "}}]"""));

        var episode = Assert.Single(Assert.Single(store.Series).Episodes);
        Assert.Equal("", episode.Extra!["Tape"]);
        Assert.Equal("  ", episode.Extra["Disc"]);
    }

    [Fact]
    public void AnOverwriteWithNoTmdbEvidenceIsRejected()
    {
        var error = Rejected(Series("""[{"season":1,"episode":1,"title":"Typed","runtime":42}]"""));

        Assert.Contains("overwrites title, runtime with no \"tmdb\" block", error.Message, StringComparison.Ordinal);

        // AND IT NAMES BOTH WAYS OUT. A field TMDB gave no value for has no value to copy, so an instruction
        // that only says "hold the value TMDB gave" is one the owner cannot carry out for the very field he
        // most wants to overwrite. The listing is the other way, and the message has to say so.
        Assert.Contains("\"gaveNothing\"", error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void AnOverwrittenFieldWhoseOwnEvidenceIsMissingIsRejected()
    {
        var error = Rejected(Series("""[{"season":1,"episode":1,"title":"T","runtime":40,"tmdb":{"runtime":42}}]"""));

        Assert.Contains("overwrites title but its \"tmdb\" block records nothing for it", error.Message,
            StringComparison.Ordinal);

        // Same reason as the no-block message: either the value or the listing satisfies this rule, and a
        // message naming only the value sends the owner of an empty field looking for one that is not there.
        Assert.Contains("\"gaveNothing\"", error.Message, StringComparison.Ordinal);
    }

    /// <remarks>Each field is checked on its own: every one overwritten with evidence for another is named.</remarks>
    [Theory]
    [InlineData("title", "\"title\":\"T\",\"tmdb\":{\"air\":\"2000-01-01\"}")]
    [InlineData("air", "\"air\":\"2000-01-01\",\"tmdb\":{\"title\":\"Old\"}")]
    [InlineData("runtime", "\"runtime\":40,\"tmdb\":{\"title\":\"Old\"}")]
    [InlineData("overview", "\"overview\":\"O\",\"tmdb\":{\"title\":\"Old\"}")]
    public void EachOverwrittenFieldNeedsItsOwnEvidence(string field, string body)
    {
        var error = Rejected(Series("[{\"season\":1,\"episode\":1," + body + "}]"));

        Assert.Contains($"overwrites {field} but its \"tmdb\" block records nothing", error.Message,
            StringComparison.Ordinal);
    }

    [Fact]
    public void EvidenceForAFieldThatIsNotOverwrittenIsAccepted()
    {
        var store = Read(Series("""[{"season":1,"episode":1,"title":"T","tmdb":{"title":"Old","runtime":42}}]"""));

        Assert.Equal(42, Assert.Single(Assert.Single(store.Series).Episodes).Tmdb!.Runtime);
    }

    /// <remarks>
    /// <b>THE RULE THE TASK TURNS ON: a field is evidenced OR recorded as one TMDB gave nothing for.</b> The
    /// owner overwrites a field TMDB carries no value for, which is the main reason to write an overwrite at
    /// all, and the only evidence there is to record is that TMDB answered with nothing. The block here holds
    /// a value for another field, so it is not empty and the per-field rule is the only one that could refuse
    /// it.
    /// </remarks>
    [Fact]
    public void AnOverwrittenFieldRecordedAsOneTmdbGaveNothingForIsEvidencedEnough()
    {
        var store = Read(Series("""
            [{"season":1,"episode":1,"title":"T","overview":"Mine.",
              "tmdb":{"title":"Old","gaveNothing":["overview"]}}]
            """));

        var evidence = Assert.Single(Assert.Single(store.Series).Episodes).Tmdb!;
        Assert.Equal("Old", evidence.Title);
        Assert.Equal(["overview"], evidence.GaveNothing!);
        Assert.True(evidence.GaveNothingFor("overview"));
        Assert.False(evidence.GaveNothingFor("title"));
    }

    /// <remarks>
    /// <b>AND A BLOCK THAT LISTS A FIELD IS NOT A BLOCK WITH NOTHING IN IT.</b> Every value is null here,
    /// which is the exact shape the empty-block rule refuses, and the listing is the one fact the block
    /// exists to carry: TMDB was asked for that field and answered with nothing. This is what the editor
    /// writes when the owner overwrites a field TMDB has no value for, so refusing it is the dead end he met.
    /// </remarks>
    [Fact]
    public void ABlockWhoseOnlyContentIsAGaveNothingListingIsNotEmpty()
    {
        var store = Read(Series("""[{"season":1,"episode":1,"overview":"Mine.","tmdb":{"gaveNothing":["overview"]}}]"""));

        var evidence = Assert.Single(Assert.Single(store.Series).Episodes).Tmdb!;
        Assert.Null(evidence.Overview);
        Assert.Equal(["overview"], evidence.GaveNothing!);
    }

    /// <remarks>
    /// A name nothing recognizes records nothing, so without this the field it was meant for is refused for
    /// having no evidence and the message names the block rather than the one word that is wrong. The
    /// capitalized case is here because the comparison is ordinal, as every other comparison in this store
    /// is: folding case would accept a name the pipeline's own lookup would then miss.
    /// </remarks>
    [Theory]
    [InlineData("overveiw")]
    [InlineData("Overview")]
    [InlineData("air date")]
    public void ANameThatIsNotOneOfTheFourFieldsIsRejected(string name)
    {
        var error = Rejected(Series(
            "[{\"season\":1,\"episode\":1,\"overview\":\"Mine.\",\"tmdb\":{\"gaveNothing\":[\"" + name + "\"]}}]"));

        Assert.Contains($"lists \"{name}\" in \"gaveNothing\"", error.Message, StringComparison.Ordinal);
        Assert.Contains("title, air, runtime, overview", error.Message, StringComparison.Ordinal);
    }

    /// <remarks>
    /// Two opposite claims about one field, with no right answer to pick between them: a value is what TMDB
    /// answered, a listing is TMDB answering with nothing. Both the one-field and the two-field wording,
    /// because a message that said "lists it" of two fields would be describing something else.
    /// </remarks>
    [Fact]
    public void AFieldBothEvidencedAndListedInGaveNothingIsRejected()
    {
        var one = Rejected(Series("""
            [{"season":1,"episode":1,"overview":"Mine.","tmdb":{"overview":"TMDB's.","gaveNothing":["overview"]}}]
            """));
        var two = Rejected(Series("""
            [{"season":1,"episode":1,"title":"T","overview":"Mine.",
              "tmdb":{"title":"Old","overview":"TMDB's.","gaveNothing":["overview","title"]}}]
            """));

        Assert.Contains("records a TMDB value for overview and also lists it in \"gaveNothing\"", one.Message,
            StringComparison.Ordinal);
        Assert.Contains("Keep whichever is true", one.Message, StringComparison.Ordinal);
        Assert.Contains("records a TMDB value for title, overview and also lists them in \"gaveNothing\"",
            two.Message, StringComparison.Ordinal);
    }

    /// <remarks>
    /// <b>THE SAME REFUSAL AN EMPTY "candidates" LIST GETS, on the same reasoning</b>: a member that is present
    /// and says nothing is one its writer meant to say something with. The message says to leave the member
    /// out, because an empty list is not how "nothing was missing" is written.
    /// </remarks>
    [Fact]
    public void AnEmptyGaveNothingListIsRejected()
    {
        var error = Rejected(Series("""[{"season":1,"episode":1,"title":"T","tmdb":{"title":"Old","gaveNothing":[]}}]"""));

        Assert.Contains("has an empty \"gaveNothing\" list", error.Message, StringComparison.Ordinal);
        Assert.Contains("omit the member altogether", error.Message, StringComparison.Ordinal);
    }

    /// <remarks>
    /// <b>A version-4 file has no "gaveNothing" anywhere, which is indistinguishable from a version-5 file
    /// with the member omitted</b> -- the version-3 sentence one number along, and the reason this upgrade is
    /// the version number and nothing else.
    /// </remarks>
    [Fact]
    public void AVersionFourStoreReadsAsCurrentWithNoGaveNothingListing()
    {
        var store = Read("""
            {"version":4,"films":[],"series":[{"identityKey":"0123456789abcdef0123456789abcdef01234567",
             "record":{"tmdbId":11},
             "episodes":[{"season":1,"episode":1,"title":"T","tmdb":{"title":"Old"}}]}]}
            """);

        Assert.Equal(5, store.Version);
        Assert.Null(Assert.Single(Assert.Single(store.Series).Episodes).Tmdb!.GaveNothing);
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
    /// <b>A v2 file has no episodes anywhere, which is indistinguishable from a version-5 file with the
    /// member omitted</b> -- so the upgrade is the version number and nothing else. The construction is
    /// deliberately "version-5" and not "v4", which is what this said while 4 was current: the assertion two
    /// lines down is that the CURRENT version is 5, and a reader comparing the two sentences read the older
    /// one as naming the version in force.
    /// </remarks>
    [Fact]
    public void AVersionTwoStoreReadsAsCurrentVersionWithNoEpisodeOverrides()
    {
        var store = Read("""{"version":2,"films":[],"series":[{"identityKey":"0123456789abcdef0123456789abcdef01234567","record":{"tmdbId":11}}]}""");

        Assert.Equal(5, store.Version);
        Assert.Equal(5, RecordStore.CurrentVersion);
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

    /// <remarks>
    /// <b>The editor's save path is Write then Read</b>, so a listing the writer dropped would be a save that
    /// comes back as an overwrite with no evidence at all: refused on the next read, naming a block the owner
    /// never typed. The absent half is here too, because the store is sparse by house rule and an episode
    /// whose fields TMDB all answered has no listing to write.
    /// </remarks>
    [Fact]
    public void AGaveNothingListingIsWrittenAndReadBackAndIsAbsentWhenThereIsNone()
    {
        var listed = RecordStoreReader.Write(StoreWith(new EpisodeOverride(
            1, 1, Overview: "Mine.", Tmdb: new EpisodeTmdb(GaveNothing: ["overview"]))));
        var valued = RecordStoreReader.Write(StoreWith(new EpisodeOverride(
            1, 1, Title: "Mine", Tmdb: new EpisodeTmdb(Title: "TMDB's"))));

        Assert.Contains("\"gaveNothing\": [", listed, StringComparison.Ordinal);
        Assert.DoesNotContain("gaveNothing", valued, StringComparison.Ordinal);
        Assert.Equal(["overview"], Assert.Single(Assert.Single(Read(listed).Series).Episodes).Tmdb!.GaveNothing!);
    }

    [Fact]
    public void AVersionThreeStoreWithNoEpisodesArrayReadsAsEmpty()
    {
        var store = Read("""{"version":3,"films":[],"series":[{"identityKey":"0123456789abcdef0123456789abcdef01234567","record":{"tmdbId":11}}]}""");

        Assert.Equal(5, store.Version);
        Assert.Empty(Assert.Single(store.Series).Episodes);
    }

    /// <summary>A series entry with exactly the record and episodes given, for the cases the helper above cannot spell.</summary>
    private static string Entry(string record, string episodes) =>
        "{\"version\":5,\"films\":[],\"series\":[{\"identityKey\":\"0123456789abcdef0123456789abcdef01234567\"," +
        "\"record\":" + record + ",\"episodes\":" + episodes + "}]}";

    /// <remarks>
    /// The owner's commonest use: a series that matched fine with one episode in the wrong slot. It needs no
    /// record override, and demanding one made him invent a dummy. Every other fixture here pairs "episodes"
    /// with a tmdbId, which is why the suite could not see it.
    /// </remarks>
    [Fact]
    public void ASeriesEntryCarryingOnlyEpisodeCorrectionsIsAccepted()
    {
        var store = Read(Entry("{}", """[{"season":1,"episode":3,"owned":true}]"""));

        var entry = Assert.Single(store.Series);
        Assert.Single(entry.Episodes);
    }

    /// <remarks>The other half: an entry with no override and no episodes still corrects nothing, and the message says episodes too.</remarks>
    [Fact]
    public void ASeriesEntryWithNoOverrideAndNoEpisodesIsStillRejectedAndTheMessageNamesEpisodes()
    {
        var error = Rejected(Entry("{}", "[]"));

        Assert.Contains("overrides nothing", error.Message, StringComparison.Ordinal);
        Assert.Contains("should be deleted", error.Message, StringComparison.Ordinal);
        Assert.Contains("episodes", error.Message, StringComparison.Ordinal);
    }

    /// <remarks>An entry that says something wrong in its record is still checked when episodes sit beside it.</remarks>
    [Fact]
    public void AnEpisodesEntryDoesNotExemptItsRecordFromTheOtherRules()
    {
        var error = Rejected(Entry("""{"tmdbId":1,"candidates":[2,3]}""",
                                   """[{"season":1,"episode":3,"owned":true}]"""));

        Assert.Contains("sets both \"tmdbId\" and \"candidates\"", error.Message, StringComparison.Ordinal);
    }

    /// <remarks>
    /// An <c>owned:false</c> override never reads its row, so naming Beta there and again on the placement
    /// that moves it is the natural way to write "move Beta from e2 to e5", not two claims on one purchase.
    /// </remarks>
    [Fact]
    public void ADisownNamingARowDoesNotCollideWithAPlacementNamingTheSame()
    {
        var store = Read(Series("""
            [{"season":1,"episode":2,"owned":false,"row":"Beta"},{"season":1,"episode":5,"row":"Beta"}]
            """));

        Assert.Equal(2, Assert.Single(store.Series).Episodes.Count);
    }

    /// <remarks>
    /// <b>THE RUNTIME RULE THE EPISODE PATH DID NOT INHERIT UNTIL 2026-12-22.</b> The record path has refused
    /// a non-positive runtime since it existed and the episode loop never did, so
    /// <c>{"runtime": -47}</c> loaded without a word and <c>TvPipeline.Overwritten</c> published it: the
    /// episode page rendered a negative runtime, or at 0 dropped the fact entirely, because the byline tests
    /// the value is above zero. The message is the record path's own, word for word, so the owner meets one
    /// sentence wherever he writes the mistake.
    /// <para>
    /// A POSITIVE RUNTIME STILL LOADS, which is the half that would break something: every correction the
    /// editor writes carries one.
    /// </para>
    /// </remarks>
    [Theory]
    [InlineData("-47")]
    [InlineData("0")]
    public void AnEpisodeCorrectionWithANonPositiveRuntimeIsRefused(string minutes)
    {
        var error = Rejected(Series(
            "[{\"season\":1,\"episode\":4,\"runtime\":" + minutes + ",\"tmdb\":{\"runtime\":44}}]"));

        Assert.Contains("\"runtime\": " + minutes, error.Message, StringComparison.Ordinal);
        Assert.Contains("A runtime is in whole minutes and is positive.", error.Message, StringComparison.Ordinal);

        // It names the SLOT, so the owner knows which of his corrections to open.
        Assert.Contains("s1e4", error.Message, StringComparison.Ordinal);
    }

    /// <remarks>The other side of the rule above: a real runtime is accepted, which is the common case.</remarks>
    [Fact]
    public void AnEpisodeCorrectionWithAPositiveRuntimeLoads()
    {
        var store = Read(Series("""[{"season":1,"episode":4,"runtime":44,"tmdb":{"runtime":41}}]"""));

        Assert.Equal(44, Assert.Single(Assert.Single(store.Series).Episodes).Runtime);
    }

    /// <remarks>
    /// <b>THE BASELINE IS DELIBERATELY NOT HELD TO THE SAME RULE.</b> The "tmdb" block records what TMDB SAID,
    /// and TMDB really does answer 0 for an episode that has not aired -- so refusing it would reject a
    /// faithful recording of the thing the staleness alarm exists to compare against. Only the value this
    /// store PUBLISHES has one legal shape.
    /// </remarks>
    [Fact]
    public void ABaselineRuntimeOfZeroIsWhatTmdbSaidAndIsKept()
    {
        var store = Read(Series("""[{"season":1,"episode":4,"runtime":44,"tmdb":{"runtime":0}}]"""));

        Assert.Equal(0, Assert.Single(Assert.Single(store.Series).Episodes).Tmdb!.Runtime);
    }
}
