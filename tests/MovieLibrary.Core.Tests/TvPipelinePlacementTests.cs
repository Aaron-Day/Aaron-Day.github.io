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

    private static BoundStore Store(bool hidden = false, params EpisodeOverride[] corrections) => new()
    {
        Films = new Dictionary<string, FilmEntry>(StringComparer.Ordinal),
        Notes = [],
        Series = new Dictionary<string, SeriesEntry>(StringComparer.Ordinal)
        {
            [IdentityKey.ForSeriesName(Series)] = new SeriesEntry
            {
                IdentityKey = IdentityKey.ForSeriesName(Series),
                Sheet = new SheetEcho(Series),
                Record = new RecordOverride(Hidden: hidden),
                Episodes = corrections,
            },
        },
    };

    private static Task<TvPipelineResult> Run(BoundStore store, params string[] rowTitles)
        => TestPipeline.Tv(seriesId: 456, seasons: [(1, Names)])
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

        Assert.True(Owns(show, 1, 2));
        Assert.Equal(2, show.OwnedEpisodes);   // s1e2 plus "Beta", which found its slot taken and is in the bucket
        Assert.Equal("Beta", show.Seasons.Single(s => s.N == 0).Eps.Single().T);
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

        var show = Assert.Single((await Run(
            Store(corrections: new EpisodeOverride(1, 2, Owned: false)), row)).Shows);

        Assert.False(Owns(show, 1, 2));
        Assert.Equal("Beta", show.Seasons.Single(s => s.N == 0).Eps.Single().T);
        Assert.Equal(1, show.OwnedEpisodes);   // the purchase is still counted, once
    }

    /// <remarks>
    /// A correction naming a slot TMDB does not list changes nothing and says so in the review queue: an
    /// invented episode would be a fact about the owner's library that no source supports.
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
    /// published, and a note about it in the job report is one the owner cannot act on.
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
}
