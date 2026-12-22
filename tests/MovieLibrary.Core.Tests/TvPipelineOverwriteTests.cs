using MovieLibrary.Core.Models;
using MovieLibrary.Core.Store;
using MovieLibrary.Enrich.Pipeline;
using MovieLibrary.Enrich.Store;

namespace MovieLibrary.Core.Tests;

/// <summary>
/// The owner's per-episode overwrites and the staleness alarm, driven through the pipeline's public entry
/// point. The fake TMDB serves s1e2 as "Beta", aired 2001-10-02, 44 minutes, overview "Beta overview.".
/// </summary>
public class TvPipelineOverwriteTests
{
    private const string Series = "Alias";
    private const int SeriesId = 456;
    private static readonly string[] Names = ["Alpha", "Beta", "Gamma"];

    private static BoundStore Store(bool hidden = false, params EpisodeOverride[] corrections)
        => TestStore.SeriesWithEpisodes(Series, new RecordOverride(TmdbId: SeriesId, Hidden: hidden), corrections);

    private static Task<TvPipelineResult> Run(BoundStore store, bool furnished = true)
        => TestPipeline.Tv(seriesId: SeriesId, seasons: [(1, Names)], furnished: furnished)
            .RunAsync([new SheetRow("Alpha", "44:00:00", "", Series + ": The Complete Series", "Drama", Series)],
                      store, CancellationToken.None);

    private static EpisodeRecord Ep(ShowRecord show, int e) => show.Seasons.Single(s => s.N == 1).Eps.Single(x => x.E == e);

    private static EpisodeOverride Fix(EpisodeTmdb? evidence, string? title = null, string? air = null,
                                       int? runtime = null, string? overview = null,
                                       Dictionary<string, string>? extra = null)
        => new(1, 2, Extra: extra, Title: title, Air: air, Runtime: runtime, Overview: overview, Tmdb: evidence);

    private static readonly EpisodeTmdb Matching = new("Beta", "2001-10-02", 44, "Beta overview.");

    /// <remarks>
    /// The overwrite the owner asked for, with the rule it breaks stated in EpisodeTmdb: the published
    /// episode carries HIS title, not TMDB's, and the page cannot tell the difference -- the same arrangement
    /// a film's title override has.
    /// </remarks>
    [Fact]
    public async Task AnOverwrittenTitleIsWhatThePublishedEpisodeCarries()
    {
        var show = Assert.Single((await Run(Store(corrections: Fix(Matching, title: "Beta, Corrected")))).Shows);

        Assert.Equal("Beta, Corrected", Ep(show, 2).T);
        Assert.Equal("Alpha", Ep(show, 1).T);   // a neighbour is untouched
    }

    [Fact]
    public async Task AnOverwrittenAirDateRuntimeAndOverviewAreAllPublished()
    {
        var show = Assert.Single((await Run(Store(corrections:
            Fix(Matching, air: "1999-01-02", runtime: 61, overview: "Mine.")))).Shows);

        var ep = Ep(show, 2);
        Assert.Equal("1999-01-02", ep.Air);
        Assert.Equal(61, ep.Rt);
        Assert.Equal("Mine.", ep.Ov);
        Assert.Equal("Beta", ep.T);             // the member not overwritten keeps TMDB's value
    }

    /// <remarks>
    /// <b>THE PIPELINE WIRING, AND IT IS THE ONE THING IN THIS TASK THAT FAILS SILENTLY WITHOUT A TEST.</b>
    /// <c>EpisodeRecord.Ex</c> is a trailing OPTIONAL parameter on a positional record, so every existing
    /// construction compiles without it and a model change that never reached <c>Overwritten</c> would
    /// build clean and pass every other test here. This is the assertion that goes red for that.
    /// <para>
    /// IT CARRIES NO <c>tmdb</c> EVIDENCE AND THAT IS CORRECT. The evidence block exists for the four
    /// fields the owner overwrites over TMDB's own answer; TMDB has no field for his columns, so there is
    /// nothing for them to have gone stale against and the alarm says nothing. The reader's rule naming
    /// title, air, runtime and overview does not reach <c>extra</c> either.
    /// </para>
    /// <para>
    /// A NEIGHBOUR GETS NONE, which is the half that catches a wiring put on the wrong record, and the
    /// published map is NOT THE STORED ONE: the record must not hold a reference into the store that a
    /// later pass can still write through, exactly as <c>Apply</c> and <c>MoviePipeline</c> copy a
    /// record's own extras.
    /// </para>
    /// </remarks>
    [Fact]
    public async Task TheOwnersOwnFieldsForOneEpisodeReachThePublishedRecordAsACopy()
    {
        var stored = new Dictionary<string, string> { ["Shelf"] = "D4", ["Disc"] = "2" };

        var show = Assert.Single((await Run(Store(corrections: Fix(null, extra: stored)))).Shows);

        Assert.Equal(stored, Ep(show, 2).Ex);
        Assert.NotSame(stored, Ep(show, 2).Ex);
        Assert.Null(Ep(show, 1).Ex);
    }

    /// <remarks>
    /// An empty map is NOT an empty object in the published file. <c>CatalogWriter</c> omits a null member
    /// and would write <c>"ex":{}</c> for an empty one, and an empty object on every episode in the library
    /// is megabytes of a catalogue every visitor downloads. The series and film sides collapse an empty map
    /// the same way, in <c>Apply</c> and in <c>MoviePipeline</c>.
    /// </remarks>
    [Fact]
    public async Task AnEmptyExtraMapPublishesNoFieldsAtAll()
    {
        var show = Assert.Single((await Run(Store(corrections: Fix(null, extra: [])))).Shows);

        Assert.Null(Ep(show, 2).Ex);
    }

    /// <remarks>
    /// <b>THE ALARM, which is the whole reason the evidence is stored.</b> The overwrite was written against
    /// one TMDB value and TMDB now returns another, so the owner is told -- naming both values. The overwrite
    /// STILL APPLIES: his correction is not silently abandoned because TMDB moved.
    /// </remarks>
    [Fact]
    public async Task AnOverwriteWhoseEvidenceNoLongerMatchesTmdbIsReportedAndStillApplies()
    {
        var stale = new EpisodeTmdb("Old Beta", "2000-01-01", 30, "Old overview.");
        var result = await Run(Store(corrections: Fix(stale, "Mine", "1999-01-02", 61, "Mine.")));

        var ep = Ep(Assert.Single(result.Shows), 2);
        Assert.Equal(("Mine", "1999-01-02", 61, "Mine."), (ep.T, ep.Air, ep.Rt, ep.Ov));   // published regardless

        foreach (var expected in new[]
        {
            "title was overwritten against \"Old Beta\"; TMDB now says \"Beta\"",
            "air date was overwritten against \"2000-01-01\"; TMDB now says \"2001-10-02\"",
            "overview was overwritten against \"Old overview.\"; TMDB now says \"Beta overview.\"",
            "runtime was overwritten against 30 min; TMDB now says 44 min",
        })
            Assert.Contains(result.ReviewQueue, l => l.Contains(expected, StringComparison.Ordinal)
                                                     && l.Contains("s1e2", StringComparison.Ordinal));
    }

    /// <remarks>Evidence that still matches says nothing: an alarm that fires every run is an alarm nobody reads.</remarks>
    [Fact]
    public async Task AnOverwriteWhoseEvidenceStillMatchesSaysNothing()
    {
        var result = await Run(Store(corrections: Fix(Matching, "Mine", "1999-01-02", 61, "Mine.")));

        Assert.Empty(result.ReviewQueue);
        Assert.Equal("Mine", Ep(Assert.Single(result.Shows), 2).T);   // the overwrite did run
    }

    /// <remarks>
    /// Only the fields the owner overwrote are compared: drift in a value he never touched is not his
    /// correction going stale.
    /// </remarks>
    [Fact]
    public async Task EvidenceForAFieldThatIsNotOverwrittenIsNotCompared()
    {
        var result = await Run(Store(corrections:
            Fix(new EpisodeTmdb("Old Beta", "2000-01-01", 30, "Old."), title: null, runtime: 61)));

        Assert.Single(result.ReviewQueue);
        Assert.Contains("runtime", Assert.Single(result.ReviewQueue), StringComparison.Ordinal);
    }

    /// <remarks>
    /// A title is a title: "beta" is not "Beta", and a comparison that folded case would swallow the alarm
    /// for exactly the kind of edit TMDB contributors make. Case is the one difference a test can pin;
    /// a culture-sensitive comparison differs only under cultures this suite does not set, so the guard
    /// against that one is the ordinal comparison being spelled out, not a test.
    /// </remarks>
    [Fact]
    public async Task EvidenceThatDiffersOnlyInCaseStillRaisesTheAlarm()
    {
        var result = await Run(Store(corrections: Fix(new EpisodeTmdb("beta"), title: "Mine")));

        Assert.Contains("was overwritten against \"beta\"; TMDB now says \"Beta\"", Assert.Single(result.ReviewQueue),
            StringComparison.Ordinal);
    }

    /// <remarks>
    /// The alarm lands in the series' held-back lines, so a hidden series' alarm never reaches the report.
    /// An absence proves nothing alone: its closer twin is the case-only test above, which shows the same
    /// title overwrite DOES raise the alarm when the series is published.
    /// </remarks>
    [Fact]
    public async Task AnAlarmForAHiddenSeriesStaysOutOfThePublishedReport()
    {
        var result = await Run(Store(hidden: true, corrections:
            Fix(new EpisodeTmdb("Old Beta"), title: "Mine")));

        Assert.Empty(result.Shows);
        Assert.Single(result.Hidden);
        Assert.DoesNotContain(result.ReviewQueue, l => l.Contains("overwritten", StringComparison.Ordinal));
    }

    /// <remarks>
    /// An overwrite on a slot TMDB does not list is already refused where corrections are validated against
    /// TMDB's list; this checks from the overwrite side that it stays refused: nothing is published, no
    /// alarm is raised about evidence for an episode that is not there.
    /// </remarks>
    [Fact]
    public async Task AnOverwriteForASlotTmdbDoesNotListChangesNothing()
    {
        var result = await Run(Store(corrections:
            new EpisodeOverride(1, 99, Title: "Ghost", Tmdb: new EpisodeTmdb("Other"))));

        var show = Assert.Single(result.Shows);
        Assert.DoesNotContain(show.Seasons.SelectMany(s => s.Eps), e => e.T == "Ghost");
        Assert.Equal(3, show.Seasons.Single(s => s.N == 1).Eps.Length);
        Assert.DoesNotContain(result.ReviewQueue, l => l.Contains("was overwritten", StringComparison.Ordinal));
        Assert.Contains(result.ReviewQueue, l => l.Contains("s1e99", StringComparison.Ordinal));
    }

    /// <remarks>
    /// <b>THE ALARM MUST NOT DEPEND ON THE READER.</b> The reader refuses an overwrite whose own field has no
    /// evidence, but this builds the store directly, so it is the pipeline's own guard under test: with no
    /// evidence for a field there is nothing to say it drifted from, and comparing null with TMDB's value
    /// would fire every run with an empty "was". Title and runtime are overwritten, evidence is for the title
    /// alone and matches: the queue stays empty, and both overwrites are published.
    /// </remarks>
    [Fact]
    public async Task AnOverwrittenFieldWithNoEvidenceOfItsOwnRaisesNoAlarm()
    {
        var result = await Run(Store(corrections: Fix(new EpisodeTmdb(Title: "Beta"), title: "Mine", runtime: 61)));

        var ep = Ep(Assert.Single(result.Shows), 2);
        Assert.Equal(("Mine", 61), (ep.T, ep.Rt));
        Assert.Empty(result.ReviewQueue);
    }

    /// <remarks>
    /// The mirror: evidence for the runtime alone, title overwritten. The field that HAS evidence still alarms.
    /// </remarks>
    [Fact]
    public async Task EvidenceForOneFieldStillAlarmsForThatFieldWhenTheOtherHasNone()
    {
        var result = await Run(Store(corrections: Fix(new EpisodeTmdb(Runtime: 30), title: "Mine", runtime: 61)));

        var line = Assert.Single(result.ReviewQueue);
        Assert.Contains("runtime was overwritten against 30 min; TMDB now says 44 min", line, StringComparison.Ordinal);
    }

    /// <remarks>
    /// <b>THE POINT OF THE WHOLE MEMBER.</b> The owner typed an air date and an overview BECAUSE TMDB had
    /// none for them, and TMDB now has both: a field he filled in because TMDB was empty is precisely the
    /// field he wants to hear about when TMDB fills it, and that transition was invisible until the evidence
    /// could say "TMDB gave none". There is no recorded value to print, so the line says what the evidence
    /// records and what TMDB gives now, and it ends in the same clause the others do -- he is being told
    /// about drift, not about a change the build made.
    /// </remarks>
    [Fact]
    public async Task AFieldRecordedAsOneTmdbGaveNothingForAlarmsWhenTmdbFillsItIn()
    {
        var result = await Run(Store(corrections:
            Fix(new EpisodeTmdb(GaveNothing: ["air", "overview"]), air: "1999-01-02", overview: "Mine.")));

        var ep = Ep(Assert.Single(result.Shows), 2);
        Assert.Equal(("1999-01-02", "Mine."), (ep.Air, ep.Ov));   // published regardless

        Assert.Contains("s1e2 air date was overwritten when TMDB gave none for it; TMDB now says "
                        + "\"2001-10-02\". The overwrite still applies.",
                        Assert.Single(result.ReviewQueue, l => l.Contains("air date")), StringComparison.Ordinal);
        Assert.Contains("s1e2 overview was overwritten when TMDB gave none for it; TMDB now says "
                        + "\"Beta overview.\". The overwrite still applies.",
                        Assert.Single(result.ReviewQueue, l => l.Contains("overview")), StringComparison.Ordinal);
    }

    /// <remarks>
    /// TMDB still giving nothing is the state the overwrite was written in: no news, and an alarm that fires
    /// every run is an alarm nobody reads. The unfurnished fixture serves every episode with no air date,
    /// runtime or overview, the way TMDB serves an episode it holds nothing about -- which is how the owner's
    /// own episode looked when he wrote these three.
    /// </remarks>
    [Fact]
    public async Task AFieldRecordedAsOneTmdbGaveNothingForStaysSilentWhileTmdbStillGivesNone()
    {
        var result = await Run(Store(corrections:
            Fix(new EpisodeTmdb(GaveNothing: ["air", "runtime", "overview"]),
                air: "1999-01-02", runtime: 61, overview: "Mine.")),
            furnished: false);

        var ep = Ep(Assert.Single(result.Shows), 2);
        Assert.Equal(("1999-01-02", 61, "Mine."), (ep.Air, ep.Rt, ep.Ov));   // the overwrites did run
        Assert.Empty(result.ReviewQueue);
    }

    /// <remarks>
    /// The runtime is int-typed and takes its own line rather than going through the string helper, in this
    /// half of the alarm exactly as in the other, so it is the one field that can be wired on one side and
    /// not the other. Minutes, and no quotation marks.
    /// </remarks>
    [Fact]
    public async Task TheRuntimeRecordedAsOneTmdbGaveNothingForAlarmsInMinutes()
    {
        var result = await Run(Store(corrections: Fix(new EpisodeTmdb(GaveNothing: ["runtime"]), runtime: 61)));

        Assert.Contains("s1e2 runtime was overwritten when TMDB gave none for it; TMDB now says 44 min. "
                        + "The overwrite still applies.", Assert.Single(result.ReviewQueue), StringComparison.Ordinal);
        Assert.Equal(61, Ep(Assert.Single(result.Shows), 2).Rt);
    }

    /// <remarks>
    /// <b>TMDB DROPPING A VALUE IS DRIFT, AND THE LINE MUST NOT RENDER IT AS A VALUE.</b> An episode TMDB holds
    /// nothing about carries no runtime, overview or air date, so the alarm has a recorded "was" and nothing to
    /// compare it against. That is exactly the case the owner needs told, but an empty pair of quotes -- or a
    /// bare " min" -- reads as something TMDB said, and he cannot tell it from a real value. Title is absent
    /// here on purpose: <see cref="EpisodeRecord.T"/> is NON-NULLABLE, so TMDB can never drop a title, and a
    /// test asserting it could would be asserting against an unreachable state.
    /// </remarks>
    [Fact]
    public async Task WhatTmdbNoLongerGivesIsReportedAsNothingAndNotAsAnEmptyValue()
    {
        var result = await Run(Store(corrections: Fix(Matching, air: "1999-01-02", runtime: 61, overview: "Mine.")),
                               furnished: false);

        var show = Assert.Single(result.Shows);
        Assert.Equal(("1999-01-02", 61, "Mine."), (Ep(show, 2).Air, Ep(show, 2).Rt, Ep(show, 2).Ov));

        Assert.Contains("s1e2 air date was overwritten against \"2001-10-02\"; TMDB now gives none. "
                        + "The overwrite still applies.", Assert.Single(result.ReviewQueue, l => l.Contains("air date")));
        Assert.Contains("s1e2 runtime was overwritten against 44 min; TMDB now gives none. "
                        + "The overwrite still applies.", Assert.Single(result.ReviewQueue, l => l.Contains("runtime")));
        Assert.Contains("s1e2 overview was overwritten against \"Beta overview.\"; TMDB now gives none. "
                        + "The overwrite still applies.", Assert.Single(result.ReviewQueue, l => l.Contains("overview")));

        Assert.DoesNotContain(result.ReviewQueue, l => l.Contains("says \"\"") || l.Contains("says  min"));
    }
}
