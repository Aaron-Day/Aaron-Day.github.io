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

    /// <summary>One stray, and season 1 episode 1 filled or not by a purchase: what the selects first aim at.</summary>
    private static ShowRecord FirstSlot(bool owned) => new(
        1, "A Show", "a-show", null, 2015, "TV-14",
        [
            new SeasonRecord(0, 1, 1, [Ep(1, "Cold Open")]),
            new SeasonRecord(1, owned ? 1 : 0, 1, [new EpisodeRecord(1, "Pilot", owned, null, null, null, null)]),
        ],
        1, 1, 0);

    /// <remarks>
    /// The pipeline moves the row that held the episode back to the bucket, so this is how a wrongly numbered
    /// sheet row is repaired and it is not refused.
    /// </remarks>
    [Fact]
    public void APlacementOntoASlotAPurchaseAlreadyOwnsIsAccepted()
    {
        Assert.Equal(PlacementRefusal.None,
            EpisodeDraft.CheckPlacement(FirstSlot(owned: true), [], "Cold Open", 1, 1));
    }

    [Fact]
    public void APlacementOntoAFreeSlotIsStillAccepted()
    {
        Assert.Equal(PlacementRefusal.None,
            EpisodeDraft.CheckPlacement(FirstSlot(owned: false), [], "Cold Open", 1, 1));
    }

    [Fact]
    public void AFilledSlotNamesTheEpisodeThePlacementDisplaces()
    {
        var holder = EpisodeDraft.Displaced(FirstSlot(owned: true), [], "Cold Open", 1, 1);

        Assert.Equal("Pilot", holder?.T);
    }

    [Fact]
    public void AnEmptySlotDisplacesNothing()
    {
        Assert.Null(EpisodeDraft.Displaced(FirstSlot(owned: false), [], "Cold Open", 1, 1));
    }

    /// <remarks>
    /// Both slots here are filled, and each press is refused: the slot is corrected, or the row is already
    /// placed. A press that writes nothing sends nothing back, so there is nothing to warn about.
    /// </remarks>
    [Theory]
    [InlineData(1, "Another Stray Row")]
    [InlineData(3, "Cold Open")]
    public void ARefusedPlacementDisplacesNothing(int correctedEpisode, string placedRow)
    {
        var existing = new[] { new EpisodeOverride(1, correctedEpisode, Row: placedRow) };

        Assert.Null(EpisodeDraft.Displaced(FirstSlot(owned: true), existing, "Cold Open", 1, 1));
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
    /// overwrite with none at all. This episode has no correction on file, which is the one state in which
    /// the published record really does carry what TMDB currently says; <see cref="AsPublished"/> and the
    /// tests below it are about the state where it does not.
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

    /// <summary>What TMDB answers for s1e1 today, with no correction written over any of it.</summary>
    private static EpisodeRecord TmdbToday() =>
        new(1, "Pilot As It Is Now", true, "2015-04-27", 52, null, "Today's overview.");

    /// <summary>
    /// What the build publishes for an episode carrying <paramref name="fix"/>: TMDB's own answer with the
    /// owner's overwrites written over it. That file is the only record the editor's screen can read.
    /// </summary>
    /// <remarks>
    /// <b>EVERY FIXTURE THAT PAIRS A CORRECTION WITH A PUBLISHED RECORD HAS TO GO THROUGH THIS, and until
    /// 2026-12-22 not one of them did.</b> <c>TvPipeline.Overwritten</c> publishes
    /// <c>T = fix.Title ?? built.T</c> and the same for the air date, the runtime and the overview, so one
    /// build after a correction the published value for a corrected field IS the owner's own text. A fixture
    /// pairing a correction with a record that still shows TMDB's value for the corrected field describes a
    /// state the screen cannot be in, and that is what let the capture file his own words as TMDB's answer
    /// with every test in this file green.
    /// <para>
    /// Hand-copied rather than called, because this project cannot reference MovieLibrary.Enrich, where the
    /// published shape is decided. The two have to change together; the pipeline's own side is pinned by
    /// <c>TvPipelineOverwriteTests.AnOverwrittenTitleIsWhatThePublishedEpisodeCarries</c> and
    /// <c>AnOverwrittenAirDateRuntimeAndOverviewAreAllPublished</c> in the Core suite.
    /// </para>
    /// </remarks>
    private static EpisodeRecord AsPublished(EpisodeRecord built, EpisodeOverride fix) => built with
    {
        T = fix.Title ?? built.T,
        Air = fix.Air ?? built.Air,
        Rt = fix.Runtime ?? built.Rt,
        Ov = fix.Overview ?? built.Ov,
    };

    /// <remarks>
    /// The form is resubmitted whole, so the unchanged title arrives again with a new runtime. Its baseline
    /// must stay what TMDB said when the owner decided, or the drift since is never reported. The runtime
    /// has no correction on file, so the published 52 minutes really are TMDB's and are the right capture.
    /// </remarks>
    [Fact]
    public void EditingOneFieldDoesNotRebaselineTheStalenessWarningOfAnother()
    {
        var current = TitledLongAgo();

        var fix = EpisodeDraft.Overwrite(current, 1, 1, AsPublished(TmdbToday(), current), title: "The Pilot",
            air: null, runtime: 55, overview: null, extra: null);

        Assert.Equal("Pilot As It Was", fix.Tmdb!.Title);
        Assert.Equal(52, fix.Tmdb.Runtime);
    }

    /// <remarks>
    /// <b>THE DEFECT THIS WHOLE HELPER WAS RESHAPED FOR, and the case no fixture could reach while the
    /// published record was typed by hand.</b> The title already carries a correction, so the build has
    /// published "The Pilot" into <c>T</c>; the owner now rewrites it. Capturing fresh would file his own
    /// previous words as TMDB's answer, after which the alarm compares his words with TMDB's and reports
    /// drift that never happened on every build for as long as the correction stands. The baseline he
    /// decided against is the one that has to survive, whether or not he changed the text this time.
    /// <para>
    /// The assertion discriminates three wrong answers: "The Pilot" is what a capture from the published
    /// record gives, "Pilot As It Is Now" is what one from an unreachable fixture gives, and
    /// "A Different Title" is what typing the evidence would give.
    /// </para>
    /// </remarks>
    [Fact]
    public void ChangingAFieldsOverrideTextStillKeepsTheBaselineTmdbGaveWhenItWasWritten()
    {
        var current = TitledLongAgo();
        var published = AsPublished(TmdbToday(), current);

        // The published title IS the owner's correction, which is the premise of this test.
        Assert.Equal("The Pilot", published.T);

        var fix = EpisodeDraft.Overwrite(current, 1, 1, published, title: "A Different Title",
            air: null, runtime: null, overview: null, extra: null);

        Assert.Equal("Pilot As It Was", fix.Tmdb!.Title);
    }

    /// <remarks>
    /// The other half of the same rule: a field with NO correction on file has a published value that really
    /// is TMDB's, so it is captured from there. The runtime here is corrected, so its published 50 minutes
    /// are the owner's own and the 49 on file is the baseline that must survive -- the two numbers differ so
    /// that a capture from the record cannot coincide with the right answer.
    /// </remarks>
    [Fact]
    public void AFieldWithNoCorrectionOnFileIsCapturedFromThePublishedRecord()
    {
        var current = new EpisodeOverride(1, 1, Runtime: 50, Tmdb: new EpisodeTmdb(Runtime: 49));
        var published = AsPublished(TmdbToday(), current);

        Assert.Equal(50, published.Rt);
        Assert.Equal("Pilot As It Is Now", published.T);

        var fix = EpisodeDraft.Overwrite(current, 1, 1, published, title: "The Pilot",
            air: null, runtime: 50, overview: null, extra: null);

        Assert.Equal("Pilot As It Is Now", fix.Tmdb!.Title);
        Assert.Equal(49, fix.Tmdb.Runtime);
    }

    /// <remarks>
    /// Each baseline differs from the others and from what the published record shows, so a line that passes
    /// another field's baseline, or captures from the record, cannot coincide with the right answer. The
    /// title's evidence is for a field this correction does not overwrite, which the reader allows and which
    /// this save drops along with the un-ticked field.
    /// </remarks>
    [Fact]
    public void AirAndOverviewKeepTheirOwnBaselines()
    {
        var current = new EpisodeOverride(1, 1, Air: "2015-05-01", Overview: "Mine.",
            Tmdb: new EpisodeTmdb(Title: "Title Baseline", Air: "2014-01-09", Overview: "Overview Baseline"));

        var fix = EpisodeDraft.Overwrite(current, 1, 1, AsPublished(TmdbToday(), current), title: null,
            air: "2015-05-01", runtime: null, overview: "Mine.", extra: null);

        Assert.Equal("2014-01-09", fix.Tmdb!.Air);
        Assert.Equal("Overview Baseline", fix.Tmdb.Overview);
    }

    [Fact]
    public void ACorrectionThatOverwritesNothingCarriesNoEvidenceBlock()
    {
        var extra = new Dictionary<string, string> { ["Format"] = "4K" };
        var current = TitledLongAgo();

        var fix = EpisodeDraft.Overwrite(current, 1, 1, AsPublished(TmdbToday(), current), title: null,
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
    /// <b>A BLANK IS NOTHING, AND THE TITLE IS THE FIELD THAT PROVES IT.</b> <c>EpisodeRecord.T</c> is not
    /// nullable, so an episode TMDB has no name for arrives as <c>""</c> and never as null -- and the arm
    /// that records "TMDB gave no value for this" was therefore unreachable for the title whatever TMDB
    /// held. What was written instead was <c>"tmdb": { "title": "" }</c>, which <c>EpisodeTmdb</c>'s own
    /// documentation rules out in those words: an empty value field "reads as something TMDB said and the
    /// owner cannot tell one from the other". The Filled half of the staleness alarm reads the listing, so
    /// the cost is the alarm never reporting that TMDB has since named the episode.
    /// <para>
    /// An unaired episode is exactly this case and the owner naming one himself is the commonest reason to
    /// write a correction at all. Both halves are asserted -- the listing present AND the value absent --
    /// because recording both would satisfy either one alone.
    /// </para>
    /// </remarks>
    [Fact]
    public void AnEpisodeTmdbHasNoNameForRecordsTheListingAndNotAnEmptyTitle()
    {
        var unnamed = new EpisodeRecord(1, "", true, null, null, null, null);

        var fix = EpisodeDraft.Overwrite(null, 1, 1, unnamed, title: "Mine, because TMDB has none.",
            air: null, runtime: null, overview: null, extra: null);

        Assert.Equal(["title"], fix.Tmdb!.GaveNothing!);
        Assert.Null(fix.Tmdb.Title);

        // AND THE STORE TAKES IT. The reader refuses an overwritten field whose evidence records neither a
        // value nor a listing, which is what a blank title used to be one mistake away from.
        var store = RecordStore.Empty with
        {
            Series = [new SeriesEntry { IdentityKey = new string('b', 40), Record = new RecordOverride(), Episodes = [fix] }],
        };

        var back = RecordStoreReader.Read(RecordStoreReader.Write(store), "a draft");
        Assert.Equal(["title"], Assert.Single(Assert.Single(back.Series).Episodes).Tmdb!.GaveNothing!);
    }

    /// <remarks>
    /// <b>THE SECOND KIND OF BASELINE, and the half a later author will collapse into the first.</b> The form
    /// is resubmitted whole, so the overview the owner has not touched arrives again beside a new runtime. Its
    /// baseline is a LISTING rather than a value, and replacing it with a value would destroy the one fact
    /// the Filled half of the alarm reads -- the half that reports that TMDB has since supplied a field he
    /// wrote because it was empty. The published overview is his own text, so a capture from the record would
    /// also file words TMDB never said.
    /// </remarks>
    [Fact]
    public void AFieldRecordedAsOneTmdbGaveNothingForKeepsThatRecordingWhenAnotherFieldIsEdited()
    {
        var current = new EpisodeOverride(1, 1, Overview: "Mine.", Tmdb: new EpisodeTmdb(GaveNothing: ["overview"]));

        var fix = EpisodeDraft.Overwrite(current, 1, 1, AsPublished(TmdbToday(), current), title: null,
            air: null, runtime: 55, overview: "Mine.", extra: null);

        Assert.Equal(["overview"], fix.Tmdb!.GaveNothing!);
        Assert.Null(fix.Tmdb.Overview);
        Assert.Equal(52, fix.Tmdb.Runtime);          // no runtime correction stands over it, so 52 is TMDB's
    }

    /// <remarks>
    /// <b>THE WORSE HALF OF THE 2026-12-22 DEFECT, and the reason the rule cannot key off the text.</b> The
    /// owner wrote this overview because TMDB had none, so its evidence is a LISTING; he now rewrites it. The
    /// published overview is his own first attempt, and capturing it would turn the listing into a value TMDB
    /// never gave -- which deletes the Filled alarm permanently, because that alarm reads the listing and
    /// nothing else. The listing is a decision about what TMDB answered, so it survives the owner changing
    /// his mind about his own text. The published value is non-null here, which is exactly what a capture
    /// would have taken, so this assertion fails against that capture rather than passing vacuously.
    /// </remarks>
    [Fact]
    public void ChangingAFieldRecordedAsGivenNothingKeepsThatRecordingRatherThanFilingAValue()
    {
        var current = new EpisodeOverride(1, 1, Overview: "Mine.", Tmdb: new EpisodeTmdb(GaveNothing: ["overview"]));
        var published = AsPublished(TmdbToday(), current);

        Assert.Equal("Mine.", published.Ov);

        var fix = EpisodeDraft.Overwrite(current, 1, 1, published, title: null,
            air: null, runtime: null, overview: "Mine, rewritten.", extra: null);

        Assert.Equal(["overview"], fix.Tmdb!.GaveNothing!);
        Assert.Null(fix.Tmdb.Overview);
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
        var current = TitledLongAgo();

        var fix = EpisodeDraft.Overwrite(current, 1, 1, AsPublished(TmdbToday(), current), title: "The Pilot",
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
