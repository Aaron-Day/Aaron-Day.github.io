using MovieLibrary.Core.Identity;
using MovieLibrary.Core.Models;
using MovieLibrary.Core.Store;
using MovieLibrary.Enrich.Pipeline;
using MovieLibrary.Enrich.Store;

namespace MovieLibrary.Core.Tests;

/// <summary>
/// The owner's episode corrections, driven through the same entry point as <c>TvPipelineTests</c>: the placement
/// step is private, so every assertion is on the published <c>ShowRecord</c> and the review queue.
/// </summary>
public class TvPipelinePlacementTests
{
    private const string Series = "Alias";
    private static readonly string[] Names = ["Alpha", "Beta", "Gamma", "Delta", "Epsilon"];

    private static SheetRow Ep(string title)
        => new(title, "44:00:00", "", Series + ": The Complete Series", "Drama", Series);

    private const int SeriesId = 456;

    /// <remarks>
    /// The record carries a TMDB id, as every real series entry does: <c>new RecordOverride(Hidden: false)</c>
    /// EQUALS the default by record equality, so the reader rejects it as "overrides nothing" and the suite
    /// would be running against a store no <c>record-store.json</c> can hold.
    /// </remarks>
    private static BoundStore Store(bool hidden = false, params EpisodeOverride[] corrections)
        => TestStore.SeriesWithEpisodes(Series, new RecordOverride(TmdbId: SeriesId, Hidden: hidden), corrections);

    private static Task<TvPipelineResult> Run(BoundStore store, params string[] rowTitles)
        => TestPipeline.Tv(seriesId: SeriesId, seasons: [(1, Names)])
            .RunAsync([.. rowTitles.Select(Ep)], store, CancellationToken.None);

    private static bool Owns(ShowRecord show, int season, int episode)
        => show.Seasons.Single(s => s.N == season).Eps.Single(e => e.E == episode).O;

    /// <remarks>
    /// The owner's case, end to end: a row his sheet lists that TMDB's list does not name the same way, which
    /// the build puts in the bucket, and a correction saying where it really goes. The slot stops reading
    /// "Missing", the bucket loses the row, and the count moves by exactly one.
    /// </remarks>
    [Fact]
    public async Task APlacementMovesARowOutOfTheBucketAndOwnsItsSlot()
    {
        var before = Assert.Single((await Run(Store(), "Gamma Reprise")).Shows);
        Assert.Contains(before.Seasons, s => s.N == 0);   // the control: with no correction it IS in the bucket
        Assert.False(Owns(before, 1, 3));

        var after = Assert.Single((await Run(
            Store(corrections: new EpisodeOverride(1, 3, Row: "Gamma Reprise")), "Gamma Reprise")).Shows);

        Assert.True(Owns(after, 1, 3));
        Assert.DoesNotContain(after.Seasons, s => s.N == 0);
        Assert.Equal(1, after.Seasons.Single(s => s.N == 1).Owned);
        Assert.Equal(5, after.Seasons.Single(s => s.N == 1).Total);
    }

    /// <remarks>
    /// <b>The double count this design exists to prevent.</b> With the row left in the bucket while the slot
    /// became owned, OwnedEpisodes would count one purchase twice and the byline would claim more episodes
    /// than the owner has -- the one claim a library page cannot get wrong.
    /// </remarks>
    [Fact]
    public async Task APlacementSpendsItsRowExactlyOnce()
    {
        var show = Assert.Single((await Run(
            Store(corrections: new EpisodeOverride(1, 3, Row: "Gamma Reprise")),
            "Gamma Reprise", "Alpha")).Shows);

        Assert.Equal(2, show.OwnedEpisodes);   // two rows bought, two episodes owned: not three
        Assert.DoesNotContain(show.Seasons, s => s.N == 0);
    }

    /// <remarks>
    /// Two sheet rows with identical text are two purchases. Spending one must leave the other to be matched,
    /// which a comparison by value would not: it would spend both and lose a purchase.
    /// </remarks>
    [Fact]
    public async Task APlacementSpendsOneOfTwoIdenticalRowsNotBoth()
    {
        var show = Assert.Single((await Run(
            Store(corrections: new EpisodeOverride(1, 5, Row: "Beta")), "Beta", "Beta")).Shows);

        Assert.True(Owns(show, 1, 5));
        Assert.True(Owns(show, 1, 2));          // the second "Beta" still matched by name
        Assert.Equal(2, show.OwnedEpisodes);
    }

    /// <remarks>
    /// Placement runs BEFORE the name-matching pass, so a correction beats the pipeline's guess rather than
    /// racing it. The fixture makes the two disagree: a row whose name matches s1e2 is corrected to s1e5,
    /// and 5 is where it lands.
    /// </remarks>
    [Fact]
    public async Task ACorrectionBeatsTheNameMatchItContradicts()
    {
        var control = Assert.Single((await Run(Store(), "Beta")).Shows);
        Assert.True(Owns(control, 1, 2));      // without the correction the name match takes s1e2

        var show = Assert.Single((await Run(
            Store(corrections: new EpisodeOverride(1, 5, Row: "Beta")), "Beta")).Shows);

        Assert.True(Owns(show, 1, 5));
        Assert.False(Owns(show, 1, 2));
        Assert.Equal(1, show.OwnedEpisodes);
    }

    /// <remarks>
    /// A row whose own number is wrong is the other half of the race: a numbered row claims by number alone, so
    /// without the correction it owns s1e2 whatever its name says. The correction names it by its episode name.
    /// </remarks>
    [Fact]
    public async Task ACorrectionBeatsTheNumberAMisnumberedRowCarries()
    {
        const string Row = "Season 1, Episode 2: Beta";

        var control = Assert.Single((await Run(Store(), Row)).Shows);
        Assert.True(Owns(control, 1, 2));

        var show = Assert.Single((await Run(
            Store(corrections: new EpisodeOverride(1, 5, Row: "Beta")), Row)).Shows);

        Assert.True(Owns(show, 1, 5));
        Assert.False(Owns(show, 1, 2));
        Assert.Equal(1, show.OwnedEpisodes);
    }

    /// <remarks>The same race for a row the correction claims onto a slot a NAMED row would otherwise take.</remarks>
    [Fact]
    public async Task ACorrectionKeepsASlotAgainstANameMatchThatWouldHaveTakenIt()
    {
        // "Beta" would take s1e2 by name; the correction owns s1e2 with a different row. Both stay owned
        // purchases, and "Beta" cannot displace the owner's claim.
        var show = Assert.Single((await Run(
            Store(corrections: new EpisodeOverride(1, 2, Row: "Beta Reprise")), "Beta", "Beta Reprise")).Shows);

        // THE DISCRIMINATOR. With the correction ignored "Beta" owns s1e2 and "Beta Reprise" is the one in the
        // bucket, so this line fails and nothing else here does: the two assertions below hold either way.
        Assert.Equal("Beta", show.Seasons.Single(s => s.N == 0).Eps.Single().T);
        Assert.True(Owns(show, 1, 2));
        Assert.Equal(2, show.OwnedEpisodes);   // s1e2 plus "Beta", which found its slot taken and is in the bucket
    }

    /// <remarks>
    /// <b>THE QUEUE FOR THE CASE ABOVE, which nothing asserted and which was wrong.</b> "Beta" went to the
    /// bucket because the owner's own correction took s1e2, and the report said
    /// "1 owned row(s) not found on TMDB's list" -- about a row TMDB lists at s1e2 BY THAT EXACT NAME. The
    /// slot a correction holds is in <c>claimed</c>, so the existing exclusion read the displacement as an
    /// ordinary name match by another row; only an <c>Owned: false</c>, which leaves the slot unclaimed, was
    /// recognised. Fixed 2026-12-22, and the row gets a line of its own instead: excluding it without one
    /// would take a displaced purchase out of the report altogether.
    /// </remarks>
    [Fact]
    public async Task ABareRowACorrectionDisplacedIsNotBlamedOnTmdbAndIsReportedAsTheOwnersDoing()
    {
        var queue = (await Run(
            Store(corrections: new EpisodeOverride(1, 2, Row: "Beta Reprise")), "Beta", "Beta Reprise"))
            .ReviewQueue;

        Assert.DoesNotContain(queue, line =>
            line.Contains("not found on TMDB's list", StringComparison.Ordinal));

        var said = Assert.Single(queue, line => line.Contains("Beta", StringComparison.Ordinal));

        Assert.Contains("a correction has already given to another row", said, StringComparison.Ordinal);
        Assert.Contains("unplaced episodes", said, StringComparison.Ordinal);
        Assert.Contains(Series, said, StringComparison.Ordinal);
    }

    /// <remarks>
    /// <b>THE OTHER HALF: a bare row TMDB really does not list is still blamed on TMDB.</b> Without this the
    /// exclusion above could be written as "never count a bare row" and nothing would fail -- which would
    /// silence the one line the owner uses to find a purchase his library cannot place.
    /// </remarks>
    [Fact]
    public async Task ABareRowTmdbDoesNotListIsStillReportedAsNotOnTmdbsList()
    {
        var queue = (await Run(Store(), "A Row That Matches Nothing")).ReviewQueue;

        Assert.Contains(queue, line =>
            line.Contains("1 owned row(s) not found on TMDB's list", StringComparison.Ordinal));
    }

    [Fact]
    public async Task OwnedWithNoRowOwnsTheSlotAndSpendsNoRow()
    {
        var show = Assert.Single((await Run(
            Store(corrections: new EpisodeOverride(1, 4, Owned: true)), "Stray Row")).Shows);

        Assert.True(Owns(show, 1, 4));
        Assert.Equal("Stray Row", show.Seasons.Single(s => s.N == 0).Eps.Single().T);   // nothing was spent
        Assert.Equal(2, show.OwnedEpisodes);
    }

    /// <remarks>
    /// Undoing a wrong auto-match: the slot goes back to unowned AND its row goes back to the bucket, because
    /// the row is still a purchase of something and dropping it would lose it.
    /// </remarks>
    [Theory]
    [InlineData("Beta")]
    [InlineData("Season 1, Episode 2: Beta")]
    public async Task OwnedFalseUnclaimsTheSlotAndReturnsItsRowToTheBucket(string row)
    {
        var control = Assert.Single((await Run(Store(), row)).Shows);
        Assert.True(Owns(control, 1, 2));      // without the correction the row owns the slot

        var result = await Run(Store(corrections: new EpisodeOverride(1, 2, Owned: false)), row);
        var show = Assert.Single(result.Shows);

        Assert.False(Owns(show, 1, 2));
        Assert.Equal("Beta", show.Seasons.Single(s => s.N == 0).Eps.Single().T);
        Assert.Equal(1, show.OwnedEpisodes);   // the purchase is still counted, once

        // The owner chose this. A line blaming TMDB's list for it would nag him on every run.
        Assert.DoesNotContain(result.ReviewQueue, l => l.Contains("not found on TMDB", StringComparison.Ordinal));
    }

    /// <remarks>The control for the line above: a row that really is not on TMDB's list is still reported.</remarks>
    [Fact]
    public async Task ARowTmdbCannotPlaceIsStillReportedAsNotFoundOnItsList()
    {
        var result = await Run(Store(corrections: new EpisodeOverride(1, 2, Owned: false)), "Stray Row");

        Assert.Contains(result.ReviewQueue, l => l.Contains("1 owned row(s) not found on TMDB's list", StringComparison.Ordinal));
    }

    /// <remarks>
    /// A correction naming a slot TMDB does not list changes nothing and says so in the review queue: an
    /// invented episode would be a fact about the owner's library that no source supports. This is the
    /// POSITIVE twin of <c>ACorrectionNoteForAHiddenSeriesStaysOutOfThePublishedReport</c>: it proves the note
    /// is produced for this exact correction, which is what gives that test's absence any meaning.
    /// </remarks>
    [Fact]
    public async Task ACorrectionForASlotTmdbDoesNotListIsReportedAndChangesNothing()
    {
        var result = await Run(Store(corrections: new EpisodeOverride(1, 99, Owned: true)), "Alpha");
        var show = Assert.Single(result.Shows);

        Assert.Contains(result.ReviewQueue, l => l.Contains("s1e99", StringComparison.Ordinal)
                                                 && l.Contains("does not list", StringComparison.Ordinal));
        Assert.Equal(5, show.TotalEpisodes);
        Assert.Equal(1, show.OwnedEpisodes);
        Assert.Single(show.Seasons);
    }

    /// <remarks>A correction naming a row the sheet does not hold is the same shape of mistake.</remarks>
    [Fact]
    public async Task ACorrectionClaimingARowTheSheetDoesNotHoldIsReportedAndChangesNothing()
    {
        var result = await Run(Store(corrections: new EpisodeOverride(1, 3, Row: "Not On The Sheet")), "Alpha");
        var show = Assert.Single(result.Shows);

        Assert.Contains(result.ReviewQueue, l => l.Contains("Not On The Sheet", StringComparison.Ordinal)
                                                 && l.Contains("not on the sheet", StringComparison.Ordinal));
        Assert.False(Owns(show, 1, 3));
        Assert.Equal(1, show.OwnedEpisodes);
    }

    /// <remarks>
    /// The notes Place writes about a correction belong to the series' held-back lines: a hidden series is not
    /// published, and a note about it in the job report is one the owner cannot act on. An absence proves
    /// nothing alone, so read it with its POSITIVE twin
    /// <c>ACorrectionForASlotTmdbDoesNotListIsReportedAndChangesNothing</c>: that test shows the same
    /// correction DOES produce a note when the series is published.
    /// </remarks>
    [Fact]
    public async Task ACorrectionNoteForAHiddenSeriesStaysOutOfThePublishedReport()
    {
        var result = await Run(
            Store(hidden: true, corrections: new EpisodeOverride(1, 99, Owned: true)), "Alpha");

        Assert.Empty(result.Shows);
        Assert.Single(result.Hidden);
        Assert.DoesNotContain(result.ReviewQueue, l => l.Contains("s1e99", StringComparison.Ordinal));
    }

    // ---- a correction that places nothing ------------------------------------------------------------

    /// <remarks>
    /// A correction carrying neither a row nor an ownership flag (a runtime fix, say) is a shape the reader
    /// accepts. Nothing in the pipeline reads its other members, so it must change nothing: marking its slot
    /// owned would add an episode to OwnedEpisodes with no purchase behind it.
    /// </remarks>
    [Fact]
    public async Task AMetadataOnlyCorrectionDoesNotMarkItsSlotOwned()
    {
        var show = Assert.Single((await Run(
            Store(corrections: new EpisodeOverride(1, 3, Runtime: 40, Tmdb: new EpisodeTmdb(Runtime: 42))),
            "Alpha")).Shows);

        Assert.False(Owns(show, 1, 3), "a metadata-only correction marked its slot owned");
        Assert.True(show.OwnedEpisodes == 1,
            $"OwnedEpisodes is {show.OwnedEpisodes}: the correction inflated it with no purchase behind it");
    }

    /// <remarks>A bare season and episode, no other member, is the same shape and the same rule.</remarks>
    [Fact]
    public async Task ABareCorrectionDoesNotMarkItsSlotOwned()
    {
        var show = Assert.Single((await Run(Store(corrections: new EpisodeOverride(1, 3)), "Alpha")).Shows);

        Assert.False(Owns(show, 1, 3), "a bare correction marked its slot owned");
        Assert.True(show.OwnedEpisodes == 1,
            $"OwnedEpisodes is {show.OwnedEpisodes}: the correction inflated it with no purchase behind it");
    }

    // ---- a listing that was never complete -----------------------------------------------------------

    private static async Task<TvPipelineResult> RunOnABudget(int budget, BoundStore store, params string[] rowTitles)
    {
        var tv = new FakeTv().Add(new FakeShow(SeriesId, "Stub series",
            [new FakeSeason(1, Names), new FakeSeason(2, ["Zeta", "Eta"])]));

        return await TestPipeline.CreateTv(budget, tv.Respond).Pipeline
            .RunAsync([.. rowTitles.Select(Ep)], store, CancellationToken.None);
    }

    /// <remarks>
    /// Budget 2 with the id forced: the series details, then season 1, and season 2 is never fetched. A
    /// correction aimed at season 2 is the owner being right about an episode we were not shown, and the report
    /// must not say TMDB does not list it. A correction for a slot that WAS listed still applies, because a
    /// listed slot is known good whatever else is missing.
    /// </remarks>
    [Fact]
    public async Task ACorrectionIsNotBlamedOnTmdbWhenTheBudgetLeftItsSeasonUnloaded()
    {
        var result = await RunOnABudget(2,
            Store(corrections: [new EpisodeOverride(2, 1, Owned: true), new EpisodeOverride(1, 4, Owned: true)]),
            "Alpha");

        Assert.True(result.StoppedOnBudget);
        var show = Assert.Single(result.Shows);

        Assert.DoesNotContain(result.ReviewQueue, l => l.Contains("does not list", StringComparison.Ordinal));
        Assert.Contains(result.ReviewQueue, l => l.Contains("s2e1", StringComparison.Ordinal)
                                                 && l.Contains("not applied", StringComparison.Ordinal));
        Assert.True(Owns(show, 1, 4));         // the listed slot's correction applied
        Assert.Equal(2, show.OwnedEpisodes);
    }

    /// <remarks>The same for a series that never resolved: it has no list at all, so it cannot contradict anyone.</remarks>
    [Fact]
    public async Task ACorrectionIsNotBlamedOnTmdbWhenTheSeriesNeverResolved()
    {
        var result = await TestPipeline.TvWithNoResults()
            .RunAsync([Ep("Alpha")], Store(corrections: new EpisodeOverride(1, 3, Owned: true)), CancellationToken.None);

        Assert.DoesNotContain(result.ReviewQueue, l => l.Contains("does not list", StringComparison.Ordinal));
        Assert.Contains(result.ReviewQueue, l => l.Contains("s1e3", StringComparison.Ordinal)
                                                 && l.Contains("not applied", StringComparison.Ordinal));
    }

    // ---- a numbered row against a slot a correction holds --------------------------------------------

    /// <remarks>
    /// Two DIFFERENT purchases aimed at one slot: the correction placed "Beta" on s1e5 and the sheet also says
    /// "Season 1, Episode 5: Delta". Absorbing Delta would count one episode for two purchases with no word to
    /// the owner. It goes to the bucket, as a bare row would, and he is told the two disagree.
    /// </remarks>
    [Fact]
    public async Task ANumberedRowAimedAtASlotACorrectionHoldsIsBucketedAndReported()
    {
        var result = await Run(
            Store(corrections: new EpisodeOverride(1, 5, Row: "Beta")), "Beta", "Season 1, Episode 5: Delta");
        var show = Assert.Single(result.Shows);

        Assert.True(Owns(show, 1, 5));
        Assert.True(show.OwnedEpisodes == 2,
            $"OwnedEpisodes is {show.OwnedEpisodes} for two purchases: the Delta row was absorbed and lost");
        Assert.Equal("Delta", show.Seasons.Single(s => s.N == 0).Eps.Single().T);

        Assert.Contains(result.ReviewQueue, l => l.Contains("Delta", StringComparison.Ordinal)
                                                 && l.Contains("s1e5", StringComparison.Ordinal));
        Assert.DoesNotContain(result.ReviewQueue, l => l.Contains("not found on TMDB", StringComparison.Ordinal));
    }

    /// <remarks>
    /// The narrowness pin: two numbered rows for one episode with NO correction involved are a duplicate
    /// purchase and are counted once, as they always were. Making every second claim a bucket entry would pass
    /// the test above and fail this one.
    /// </remarks>
    [Fact]
    public async Task TwoNumberedRowsForOneEpisodeStillCountOnceWhenNoCorrectionHoldsIt()
    {
        var result = await Run(Store(), "Season 1, Episode 3: Gamma", "Season 1, Episode 3: Gamma Again");
        var show = Assert.Single(result.Shows);

        Assert.True(Owns(show, 1, 3));
        Assert.Equal(1, show.OwnedEpisodes);
        Assert.DoesNotContain(show.Seasons, s => s.N == 0);
        Assert.Empty(result.ReviewQueue);
    }

    /// <remarks>
    /// The other side of the pair above. Two value-identical numbered rows are one purchase bought twice, and a
    /// correction that merely restates where that row goes must not turn them into two episodes: the second
    /// copy is not "a different row", so it is neither bucketed nor reported as a disagreement.
    /// </remarks>
    [Fact]
    public async Task TwoIdenticalNumberedRowsStillCountOnceWhenACorrectionNamesThem()
    {
        const string title = "Season 1, Episode 5: Epsilon";
        var result = await Run(Store(corrections: new EpisodeOverride(1, 5, Row: title)), title, title);
        var show = Assert.Single(result.Shows);

        Assert.True(Owns(show, 1, 5));
        Assert.True(show.OwnedEpisodes == 1,
            $"OwnedEpisodes is {show.OwnedEpisodes} for one purchase bought twice: the second copy was bucketed");
        Assert.DoesNotContain(show.Seasons, s => s.N == 0);
        Assert.DoesNotContain(result.ReviewQueue, l => l.Contains("One of the two is wrong", StringComparison.Ordinal));
    }

    /// <remarks>
    /// Same rule where the owner says he does not own the slot: two identical numbered rows are one purchase and
    /// reach the bucket once, as they would count once with no correction at all.
    /// </remarks>
    [Fact]
    public async Task TwoIdenticalNumberedRowsAtADisownedSlotReachTheBucketOnce()
    {
        const string title = "Season 1, Episode 2: Beta";
        var show = Assert.Single((await Run(
            Store(corrections: new EpisodeOverride(1, 2, Owned: false)), title, title)).Shows);

        Assert.False(Owns(show, 1, 2));
        Assert.True(show.OwnedEpisodes == 1,
            $"OwnedEpisodes is {show.OwnedEpisodes}: one purchase bought twice reached the bucket as two");
    }

    /// <remarks>The narrowness pin for the test above: two DIFFERENT numbered rows there are two purchases.</remarks>
    [Fact]
    public async Task TwoDifferentNumberedRowsAtADisownedSlotBothReachTheBucket()
    {
        var show = Assert.Single((await Run(
            Store(corrections: new EpisodeOverride(1, 2, Owned: false)),
            "Season 1, Episode 2: Beta", "Season 1, Episode 2: Beta Again")).Shows);

        Assert.Equal(2, show.OwnedEpisodes);
        Assert.Equal(2, show.Seasons.Single(s => s.N == 0).Eps.Length);
    }

    /// <remarks>
    /// A correction's Row is owner-written text, and a number past int.MaxValue used to throw out of the parser
    /// and abort the run after the TMDB requests were spent. It is a row that is not on the sheet, and says so.
    /// </remarks>
    [Fact]
    public async Task ACorrectionRowWithAnImpossibleSeasonNumberIsReportedNotThrown()
    {
        var result = await Run(
            Store(corrections: new EpisodeOverride(1, 2, Row: "Season 99999999999, Episode 1: Beta")), "Beta");

        Assert.Contains(result.ReviewQueue, l => l.Contains("not on the sheet", StringComparison.Ordinal));
    }

    /// <remarks>
    /// A correction whose row was already spent by an earlier correction IS on the sheet, so the line must not
    /// say it is not.
    /// </remarks>
    [Fact]
    public async Task ARowAnEarlierCorrectionAlreadySpentIsReportedAsSpentNotAsMissing()
    {
        var result = await Run(
            Store(corrections: [new EpisodeOverride(1, 4, Row: "Beta"), new EpisodeOverride(1, 5, Row: "Beta")]),
            "Beta");

        Assert.Contains(result.ReviewQueue, l => l.Contains("already spent", StringComparison.Ordinal));
    }

    // ---- how the owner names a row -------------------------------------------------------------------

    /// <remarks>
    /// The owner copies the cell out of his sheet. The whole title must work, and must find the numbered row
    /// by number as well as name.
    /// </remarks>
    [Fact]
    public async Task ARowCanBeNamedByItsWholeSheetTitle()
    {
        const string Row = "Season 1, Episode 2: Beta";
        var result = await Run(Store(corrections: new EpisodeOverride(1, 5, Row: Row)), Row);
        var show = Assert.Single(result.Shows);

        Assert.True(Owns(show, 1, 5));
        Assert.False(Owns(show, 1, 2));
        Assert.Equal(1, show.OwnedEpisodes);
        Assert.DoesNotContain(result.ReviewQueue, l => l.Contains("not on the sheet", StringComparison.Ordinal));
    }

    /// <remarks>
    /// "Beta" is the episode name of two numbered rows. The owner is told the guess; writing the whole title
    /// chooses the row, and the other row stays where its own number puts it.
    /// </remarks>
    [Fact]
    public async Task ABareNameFittingTwoNumberedRowsIsReportedAndTheWholeTitleChoosesOne()
    {
        var first = await Run(Store(corrections: new EpisodeOverride(1, 5, Row: "Beta")),
                              "Season 1, Episode 2: Beta", "Season 1, Episode 4: Beta");

        Assert.Contains(first.ReviewQueue, l => l.Contains("different sheet rows", StringComparison.Ordinal));
        var guessed = Assert.Single(first.Shows);
        Assert.True(Owns(guessed, 1, 5));
        Assert.False(Owns(guessed, 1, 2));     // sheet order: the first row was spent
        Assert.True(Owns(guessed, 1, 4));

        var chosen = await Run(Store(corrections: new EpisodeOverride(1, 5, Row: "Season 1, Episode 4: Beta")),
                               "Season 1, Episode 2: Beta", "Season 1, Episode 4: Beta");

        Assert.DoesNotContain(chosen.ReviewQueue, l => l.Contains("different sheet rows", StringComparison.Ordinal));
        var show = Assert.Single(chosen.Shows);
        Assert.True(Owns(show, 1, 5));
        Assert.True(Owns(show, 1, 2));         // the other row kept its own number
        Assert.False(Owns(show, 1, 4));
    }

    /// <remarks>
    /// A bare row's whole title IS its name, so a plain "Beta" means the unnumbered row before it means the
    /// name part of a numbered one, and is not ambiguous with it.
    /// </remarks>
    [Fact]
    public async Task APlainNameMeansTheUnnumberedRowBeforeTheNameOfANumberedOne()
    {
        var result = await Run(Store(corrections: new EpisodeOverride(1, 5, Row: "Beta")),
                               "Season 1, Episode 4: Beta", "Beta");
        var show = Assert.Single(result.Shows);

        Assert.True(Owns(show, 1, 5));         // the bare "Beta" was spent here
        Assert.True(Owns(show, 1, 4));         // the numbered one kept its own number
        Assert.Equal(2, show.OwnedEpisodes);
        Assert.DoesNotContain(show.Seasons, s => s.N == 0);
        Assert.DoesNotContain(result.ReviewQueue, l => l.Contains("different sheet rows", StringComparison.Ordinal));
    }
}
