using MovieLibrary.Core.Models;
using MovieLibrary.Core.Store;
using MovieLibrary.Web.Editor.Store;

namespace MovieLibrary.Web.Tests;

public sealed class EpisodeDraftTests
{
    private static EpisodeRecord Ep(int e, string t) => new(e, t, true, null, null, null, null);

    private static ShowRecord Show() => new(
        1, "A Show", "a-show", null, 2015, "TV-14",
        [
            new SeasonRecord(0, 2, 2, [Ep(1, "Cold Open"), Ep(2, "Another Stray Row")]),
            new SeasonRecord(1, 2, 3, [Ep(1, "Pilot"), Ep(3, "The Missing One")]),
        ],
        2, 4, 0);

    [Fact]
    public void AStrayRowCanBePlacedIntoASlotTheSeriesLists()
    {
        Assert.Equal(PlacementRefusal.None,
            EpisodeDraft.CheckPlacement(Show(), [], "Cold Open", 1, 3));
    }

    /// <remarks>
    /// The pipeline will not invent an episode, so a screen that accepted this would write a correction
    /// whose only effect is a review-queue line the owner reads weeks later.
    /// </remarks>
    [Fact]
    public void ASlotTheSeriesDoesNotListIsRefused()
    {
        Assert.Equal(PlacementRefusal.NoSuchSlot,
            EpisodeDraft.CheckPlacement(Show(), [], "Cold Open", 9, 9));
    }

    /// <remarks>
    /// Season 0 is listed by the series (the bucket), so this is not the "series does not list it" refusal:
    /// the bucket is not a slot, and the reader throws on any season below 1.
    /// </remarks>
    [Fact]
    public void SeasonZeroIsRefusedEvenThoughTheSeriesListsIt()
    {
        Assert.Equal(PlacementRefusal.NoSuchSlot,
            EpisodeDraft.CheckPlacement(Show(), [], "Cold Open", 0, 1));
    }

    /// <remarks>The reader rejects two corrections for one slot, so the screen refuses it first.</remarks>
    [Fact]
    public void ASlotAnotherCorrectionAlreadyHoldsIsRefused()
    {
        var existing = new[] { new EpisodeOverride(1, 3, Row: "Another Stray Row") };

        Assert.Equal(PlacementRefusal.SlotAlreadyCorrected,
            EpisodeDraft.CheckPlacement(Show(), existing, "Cold Open", 1, 3));
    }

    /// <remarks>One purchase cannot be two episodes: the reader's rule, seen from the screen.</remarks>
    [Fact]
    public void ARowAnotherCorrectionAlreadySpendsIsRefused()
    {
        var existing = new[] { new EpisodeOverride(1, 4, Row: "Cold Open") };

        Assert.Equal(PlacementRefusal.RowAlreadyPlaced,
            EpisodeDraft.CheckPlacement(Show(), existing, "Cold Open", 1, 3));
    }

    /// <remarks>
    /// Only a row in the bucket is a row to place. A row already in a numbered season is one the build
    /// placed, and placing it again would spend a purchase that is already spent.
    /// </remarks>
    [Fact]
    public void ARowThatIsNotInTheBucketIsRefused()
    {
        Assert.Equal(PlacementRefusal.NotAStrayRow,
            EpisodeDraft.CheckPlacement(Show(), [], "Pilot", 1, 3));
    }

    [Fact]
    public void ARowThatIsBothSpentAndAimedAtAClaimedSlotReportsTheSlotOnly()
    {
        var existing = new[]
        {
            new EpisodeOverride(1, 3, Row: "Another Stray Row"),
            new EpisodeOverride(1, 1, Row: "Cold Open"),
        };

        Assert.Equal(PlacementRefusal.SlotAlreadyCorrected,
            EpisodeDraft.CheckPlacement(Show(), existing, "Cold Open", 1, 3));
    }

    [Fact]
    public void ASlotAlreadyCorrectedOutranksASpentRowThatIsNotAStray()
    {
        var existing = new[]
        {
            new EpisodeOverride(1, 3, Row: "Pilot"),
            new EpisodeOverride(1, 1, Row: "Pilot"),
        };

        Assert.Equal(PlacementRefusal.SlotAlreadyCorrected,
            EpisodeDraft.CheckPlacement(Show(), existing, "Pilot", 1, 3));
    }

    [Fact]
    public void ASpentRowOutranksARowThatIsNotAStray()
    {
        var existing = new[] { new EpisodeOverride(1, 1, Row: "Pilot") };

        Assert.Equal(PlacementRefusal.RowAlreadyPlaced,
            EpisodeDraft.CheckPlacement(Show(), existing, "Pilot", 1, 3));
    }

    [Fact]
    public void PlacementNamesTheRowAndTheSlot()
    {
        var placed = EpisodeDraft.Placement("Cold Open", 2, 5);

        Assert.Equal(2, placed.Season);
        Assert.Equal(5, placed.Episode);
        Assert.Equal("Cold Open", placed.Row);
        Assert.Null(placed.Owned);
        Assert.Null(placed.Title);
        Assert.Null(placed.Tmdb);
    }

    [Fact]
    public void RowNamesAreComparedByOrdinalNotFoldedCase()
    {
        Assert.Equal(PlacementRefusal.NotAStrayRow,
            EpisodeDraft.CheckPlacement(Show(), [], "cold open", 1, 3));
    }

    [Fact]
    public void ASpentRowIsMatchedByOrdinalNotFoldedCase()
    {
        var existing = new[] { new EpisodeOverride(1, 4, Row: "cold open") };

        Assert.Equal(PlacementRefusal.None,
            EpisodeDraft.CheckPlacement(Show(), existing, "Cold Open", 1, 3));
    }

    [Fact]
    public void ADisownedEpisodeDoesNotSpendItsRow()
    {
        var existing = new[] { new EpisodeOverride(1, 4, Row: "Cold Open", Owned: false) };

        Assert.Equal(PlacementRefusal.None,
            EpisodeDraft.CheckPlacement(Show(), existing, "Cold Open", 1, 3));
    }

    /// <remarks>
    /// <b>The evidence is captured from the record and never typed.</b> That is what makes the staleness
    /// alarm trustworthy -- typed evidence would be a second thing to get wrong -- and the store rejects an
    /// overwrite with none at all.
    /// </remarks>
    [Fact]
    public void AnOverwriteRecordsWhatTmdbCurrentlySays()
    {
        var episode = new EpisodeRecord(1, "Pilot", true, "2015-04-27", 52, "/pilot.jpg", "An agent comes home.");

        var fix = EpisodeDraft.Overwrite(null, 1, 1, episode, title: "The Pilot",
            air: null, runtime: null, overview: null, extra: null);

        Assert.Equal("The Pilot", fix.Title);
        Assert.Equal(new EpisodeTmdb("Pilot"), fix.Tmdb);
    }

    /// <remarks>Editing an episode that already has a correction keeps that correction's placement.</remarks>
    [Fact]
    public void AnOverwriteOnACorrectedEpisodeKeepsItsRowAndOwnedFlag()
    {
        var current = new EpisodeOverride(1, 3, Row: "Cold Open", Owned: true);
        var episode = new EpisodeRecord(3, "The Missing One", false, null, null, null, null);

        var fix = EpisodeDraft.Overwrite(current, 1, 3, episode, title: "Cold Open",
            air: null, runtime: null, overview: null, extra: null);

        Assert.Equal("Cold Open", fix.Row);
        Assert.True(fix.Owned);
        Assert.Equal("Cold Open", fix.Title);
    }

    private static EpisodeOverride TitledLongAgo() => new(
        1, 1, Title: "The Pilot", Tmdb: new EpisodeTmdb("Pilot As It Was"));

    private static EpisodeRecord TmdbToday() =>
        new(1, "Pilot As It Is Now", true, "2015-04-27", 52, null, "Today's overview.");

    /// <remarks>
    /// The form is resubmitted whole, so the unchanged title arrives again with a new runtime. Its baseline
    /// must stay what TMDB said when the owner decided, or the drift since is never reported.
    /// </remarks>
    [Fact]
    public void EditingOneFieldDoesNotRebaselineTheStalenessWarningOfAnother()
    {
        var fix = EpisodeDraft.Overwrite(TitledLongAgo(), 1, 1, TmdbToday(), title: "The Pilot",
            air: null, runtime: 55, overview: null, extra: null);

        Assert.Equal("Pilot As It Was", fix.Tmdb!.Title);
        Assert.Equal(52, fix.Tmdb.Runtime);
    }

    [Fact]
    public void ChangingAFieldsOverrideTextRebaselinesThatField()
    {
        var fix = EpisodeDraft.Overwrite(TitledLongAgo(), 1, 1, TmdbToday(), title: "A Different Title",
            air: null, runtime: null, overview: null, extra: null);

        Assert.Equal("Pilot As It Is Now", fix.Tmdb!.Title);
    }

    [Fact]
    public void AnUnchangedFieldWithNoEvidenceOnFileIsCapturedFresh()
    {
        var current = new EpisodeOverride(1, 1, Title: "The Pilot", Runtime: 50, Tmdb: new EpisodeTmdb(Runtime: 49));

        var fix = EpisodeDraft.Overwrite(current, 1, 1, TmdbToday(), title: "The Pilot",
            air: null, runtime: 50, overview: null, extra: null);

        Assert.Equal("Pilot As It Is Now", fix.Tmdb!.Title);
        Assert.Equal(49, fix.Tmdb.Runtime);
    }

    /// <remarks>
    /// Each baseline differs from the others and from what TMDB says today, so a line that passes another
    /// field's baseline, or recaptures, cannot coincide with the right answer.
    /// </remarks>
    [Fact]
    public void UnchangedAirAndOverviewKeepTheirOwnBaselines()
    {
        var current = new EpisodeOverride(1, 1, Air: "2015-05-01", Overview: "Mine.",
            Tmdb: new EpisodeTmdb(Title: "Title Baseline", Air: "2014-01-09", Overview: "Overview Baseline"));

        var fix = EpisodeDraft.Overwrite(current, 1, 1, TmdbToday(), title: null,
            air: "2015-05-01", runtime: null, overview: "Mine.", extra: null);

        Assert.Equal("2014-01-09", fix.Tmdb!.Air);
        Assert.Equal("Overview Baseline", fix.Tmdb.Overview);
    }

    [Fact]
    public void ACorrectionThatOverwritesNothingCarriesNoEvidenceBlock()
    {
        var extra = new Dictionary<string, string> { ["Format"] = "4K" };

        var fix = EpisodeDraft.Overwrite(TitledLongAgo(), 1, 1, TmdbToday(), title: null,
            air: null, runtime: null, overview: null, extra: extra);

        Assert.Null(fix.Tmdb);
        Assert.Null(fix.Title);
        Assert.Same(extra, fix.Extra);
    }

    [Fact]
    public void ACorrectionThatOverwritesNothingStillRoundTripsThroughTheStore()
    {
        var fix = EpisodeDraft.Overwrite(null, 1, 1, TmdbToday(), title: null,
            air: null, runtime: null, overview: null, extra: new() { ["Format"] = "4K" });
        var store = RecordStore.Empty with
        {
            Series = [new SeriesEntry { IdentityKey = new string('a', 40), Record = new RecordOverride(), Episodes = [fix] }],
        };

        var back = RecordStoreReader.Read(RecordStoreReader.Write(store), "a draft");

        Assert.Equal("4K", Assert.Single(Assert.Single(back.Series).Episodes).Extra!["Format"]);
    }

    /// <remarks>
    /// <b>THE DEAD END THE OWNER REPORTED, and the reason this capture has two kinds of baseline.</b> He ticks
    /// the override box for a field TMDB carries no value for -- which is the main reason to write one -- and
    /// the capture has no value to take, so the save failed at the reader naming an evidence block he never
    /// typed. Recording the field as one TMDB gave nothing for is a fact the block can hold, so the save
    /// completes and the alarm has something to watch.
    /// </remarks>
    [Fact]
    public void AnOverwriteOfAFieldTmdbGivesNothingForRoundTripsThroughTheStore()
    {
        var unfurnished = new EpisodeRecord(1, "Pilot", true, null, null, null, null);

        var fix = EpisodeDraft.Overwrite(null, 1, 1, unfurnished, title: null,
            air: null, runtime: null, overview: "Mine, because TMDB has none.", extra: null);

        var store = RecordStore.Empty with
        {
            Series = [new SeriesEntry { IdentityKey = new string('a', 40), Record = new RecordOverride(), Episodes = [fix] }],
        };

        var back = RecordStoreReader.Read(RecordStoreReader.Write(store), "a draft");

        var episode = Assert.Single(Assert.Single(back.Series).Episodes);
        Assert.Equal("Mine, because TMDB has none.", episode.Overview);
        Assert.Equal(["overview"], episode.Tmdb!.GaveNothing!);
        Assert.Null(episode.Tmdb.Overview);
    }

    /// <remarks>
    /// <b>THE SECOND KIND OF BASELINE, and the half a later author will collapse into the first.</b> The form
    /// is resubmitted whole, so the overview the owner has not touched arrives again beside a new runtime. Its
    /// baseline is a LISTING rather than a value, and recapturing it would record the overview TMDB has today
    /// as the one he decided against -- the alarm would then compare two equal values and never report that
    /// TMDB has filled in a field he wrote because it was empty. TMDB has an overview now, so a recapture
    /// cannot coincide with the right answer.
    /// </remarks>
    [Fact]
    public void AFieldRecordedAsOneTmdbGaveNothingForKeepsThatRecordingWhenAnotherFieldIsEdited()
    {
        var current = new EpisodeOverride(1, 1, Overview: "Mine.", Tmdb: new EpisodeTmdb(GaveNothing: ["overview"]));

        var fix = EpisodeDraft.Overwrite(current, 1, 1, TmdbToday(), title: null,
            air: null, runtime: 55, overview: "Mine.", extra: null);

        Assert.Equal(["overview"], fix.Tmdb!.GaveNothing!);
        Assert.Null(fix.Tmdb.Overview);
        Assert.Equal(52, fix.Tmdb.Runtime);          // the field he did edit is captured fresh
    }

    /// <remarks>
    /// The other direction, which is what stops a listing outliving the decision it recorded: the owner
    /// retypes the field, TMDB has a value for it now, and the fresh capture is that value. A listing left
    /// behind here would contradict the value beside it and the store's reader would refuse the next save.
    /// </remarks>
    [Fact]
    public void ChangingAFieldThatWasRecordedAsGivenNothingRecapturesTheValueAndDropsTheListing()
    {
        var current = new EpisodeOverride(1, 1, Overview: "Mine.", Tmdb: new EpisodeTmdb(GaveNothing: ["overview"]));

        var fix = EpisodeDraft.Overwrite(current, 1, 1, TmdbToday(), title: null,
            air: null, runtime: null, overview: "Mine, rewritten.", extra: null);

        Assert.Equal("Today's overview.", fix.Tmdb!.Overview);
        Assert.Null(fix.Tmdb.GaveNothing);
    }

    /// <remarks>
    /// The runtime is the int-typed field and takes the other of the two capture helpers, so it is the one
    /// that can be wired on one side and not the other. TMDB has no runtime for this episode, so the overwrite
    /// has no value to record and the listing is the whole of its evidence.
    /// </remarks>
    [Fact]
    public void TheRuntimeOfAnEpisodeTmdbHasNoRuntimeForIsRecordedAsGivenNothing()
    {
        var unfurnished = new EpisodeRecord(1, "Pilot", true, "2015-04-27", null, null, "Today's overview.");

        var fix = EpisodeDraft.Overwrite(null, 1, 1, unfurnished, title: null,
            air: null, runtime: 55, overview: null, extra: null);

        Assert.Equal(55, fix.Runtime);
        Assert.Null(fix.Tmdb!.Runtime);
        Assert.Equal(["runtime"], fix.Tmdb.GaveNothing!);
    }

    /// <remarks>
    /// Several at once, in the order the block lists the fields, because a list assembled per field could put
    /// them in the order the owner happened to tick the boxes. The air date is the one TMDB HAS, so it is
    /// evidenced by value and must not appear in the listing beside the other two.
    /// </remarks>
    [Fact]
    public void TheFieldsTmdbGaveNothingForAreListedTogetherInTheBlocksOwnOrder()
    {
        var sparse = new EpisodeRecord(1, "Pilot", true, "2015-04-27", null, null, null);

        var fix = EpisodeDraft.Overwrite(null, 1, 1, sparse, title: null,
            air: "2015-05-01", runtime: 55, overview: "Mine.", extra: null);

        Assert.Equal(["runtime", "overview"], fix.Tmdb!.GaveNothing!);
        Assert.Equal("2015-04-27", fix.Tmdb.Air);
    }

    [Fact]
    public void AnOverwriteOfSeveralFieldsRoundTripsThroughTheStore()
    {
        var fix = EpisodeDraft.Overwrite(TitledLongAgo(), 1, 1, TmdbToday(), title: "The Pilot",
            air: "2015-05-01", runtime: 55, overview: "Mine.", extra: null);
        var store = RecordStore.Empty with
        {
            Series = [new SeriesEntry { IdentityKey = new string('a', 40), Record = new RecordOverride(), Episodes = [fix] }],
        };

        var back = RecordStoreReader.Read(RecordStoreReader.Write(store), "a draft");

        var read = Assert.Single(Assert.Single(back.Series).Episodes).Tmdb;
        Assert.Equal(new EpisodeTmdb("Pilot As It Was", "2015-04-27", 52, "Today's overview."), read);
    }
}
