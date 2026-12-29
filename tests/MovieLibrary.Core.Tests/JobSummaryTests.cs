using MovieLibrary.Core.Matching;
using MovieLibrary.Enrich.Reporting;

namespace MovieLibrary.Core.Tests;

/// <summary>
/// The job summary is the one page of this tool the owner reads, so a healthy run must be quiet and anything that went
/// wrong without stopping the run must be on it. Two counters exist because two things are deliberately let through
/// silently (a TMDB shape change that empties every cast, and a cast member that cannot be read), and these lines are the
/// protection. The budget banner is what the deploy gate in <c>.github/workflows/main.yml</c> has to be able to see.
/// </summary>
/// <remarks>
/// The review queue is the part with a history. It was one flat list ordered films-before-series, capped at fifty, and
/// the same truncated string went to stdout - so on a first full run, where the film section alone is dozens of lines,
/// the series lines were printed nowhere at all: not on the page, not in the log, and not in <c>meta.json</c>, which
/// publishes an empty queue by the owner's decision. A wrong series mis-attributes every owned episode row under it.
/// The tests from <see cref="TheLogGetsEveryLineAndSaysNothingAboutTruncation"/> down are about that.
/// </remarks>
public class JobSummaryTests
{
    private static JobReport Healthy() => new(
        Films: 1457, Series: 122, TotalEpisodes: 13850, OwnedEpisodes: 9120,
        RequestsUsed: 38, MaxRequests: 40, StoppedOnBudget: false, Fixtures: false,
        Review: ReviewQueue.Empty, MatchedFilms: 1400, FilmsWithEmptyCast: 0, CastMembersSkipped: 0, CertificationsSkipped: 0,
        Bands: new BandCounts(Confident: 1300, Uncertain: 100, Unmatched: 57))   // 1,457, the Films count above
    { Hidden = [], Stale = [], Removed = [] };

    /// <summary>The Actions step summary page: capped per section.</summary>
    private static string Page(JobReport r) => JobSummary.Build(r).StepSummary;

    /// <summary>What goes to stdout, and so into the job log: everything.</summary>
    private static string Log(JobReport r) => JobSummary.Build(r).Console;

    private static ReviewQueue Queue(
        IReadOnlyList<string>? overrides = null, IReadOnlyList<string>? films = null, IReadOnlyList<string>? series = null)
        => new() { OverrideNotes = overrides ?? [], Films = films ?? [], Series = series ?? [] };

    private static string[] Lines(int count, string stem)
        => [.. Enumerable.Range(1, count).Select(i => $"{stem} {i:000}")];

    [Fact]
    public void AHealthyRunSaysWhatWasBuiltAndNothingElse()
    {
        var text = Page(Healthy());

        Assert.Contains("## Enrichment run", text);
        Assert.Contains("Films: **1,457**", text);
        Assert.Contains("Series: **122** (13,850 episodes listed, 9,120 owned)", text);
        Assert.Contains("TMDB requests: **38** of 40", text);
        Assert.DoesNotContain("INCOMPLETE", text);
        Assert.DoesNotContain("Do not deploy", text);
        Assert.DoesNotContain("no cast", text);
        Assert.DoesNotContain("unreadable", text);
        Assert.DoesNotContain("Needs review", text);
        Assert.DoesNotContain("Fixture", text);
    }

    [Fact]
    public void ABudgetStoppedRunIsMarkedIncompleteAndNotForDeploying()
    {
        var text = Page(Healthy() with { StoppedOnBudget = true, RequestsUsed = 40 });

        Assert.Contains("INCOMPLETE", text);
        Assert.Contains("Do not deploy", text);
        Assert.Contains("max-requests", text);
        Assert.StartsWith("## Enrichment run", text);
        Assert.True(text.IndexOf("INCOMPLETE", StringComparison.Ordinal) < text.IndexOf("Films:", StringComparison.Ordinal),
            "the warning comes before the numbers, where it cannot be skimmed past");
    }

    [Fact]
    public void ARunWithNoBudgetCeilingSaysUnlimited()
    {
        var text = Page(Healthy() with { MaxRequests = 0, RequestsUsed = 5600 });

        Assert.Contains("TMDB requests: **5,600** (unlimited)", text);
    }

    // ---- the two silent-failure counters -------------------------------------------------------------

    [Fact]
    public void AnEmptyCastOnEveryMatchedFilmIsOneUnmissableLine()
    {
        var text = Page(Healthy() with { FilmsWithEmptyCast = 1400 });

        Assert.Contains("Films with no cast: **1,400** of 1,400 matched", text);
        Assert.DoesNotContain("unreadable", text);
    }

    [Fact]
    public void SkippedCastMembersAreCountedWhenThereAreAny()
    {
        var text = Page(Healthy() with { CastMembersSkipped = 3 });

        Assert.Contains("Cast members skipped as unreadable: **3**", text);
        Assert.DoesNotContain("no cast", text);
    }

    [Fact]
    public void SkippedContentRatingsAreCountedWhenThereAreAnyAndSayWhatThatMeans()
    {
        var text = Page(Healthy() with { CertificationsSkipped = 4 });

        Assert.Contains("Content ratings skipped as unreadable: **4**", text);
        Assert.Contains("not checked yet", text);
        Assert.Contains("### Check these", text);
    }

    [Fact]
    public void ACleanRunSaysNothingAboutContentRatings()
    {
        var text = Page(Healthy());

        Assert.DoesNotContain("Content ratings skipped", text);
        Assert.DoesNotContain("### Check these", text);
    }

    [Fact]
    public void BothCountersPrintTogetherUnderOneHeading()
    {
        var text = Page(Healthy() with { FilmsWithEmptyCast = 2, CastMembersSkipped = 5 });

        Assert.Contains("Films with no cast: **2** of 1,400 matched", text);
        Assert.Contains("Cast members skipped as unreadable: **5**", text);
        Assert.Equal(1, text.Split("### Check these").Length - 1);
    }

    [Fact]
    public void EverythingAboveTheReviewQueueIsTheSameOnThePageAndInTheLog()
    {
        var r = Healthy() with
        {
            StoppedOnBudget = true, FilmsWithEmptyCast = 2, CastMembersSkipped = 5,
            Review = Queue(films: Lines(400, "film")),     // long enough that the two forms differ below the heading
        };
        var built = JobSummary.Build(r);

        var page = built.StepSummary[..built.StepSummary.IndexOf("### Needs review", StringComparison.Ordinal)];
        var log = built.Console[..built.Console.IndexOf("### Needs review", StringComparison.Ordinal)];

        Assert.Equal(page, log);
    }

    // ---- the review queue ----------------------------------------------------------------------------

    [Fact]
    public void TheReviewQueueIsListedWithItsCountAndTheWayToFixOne()
    {
        var text = Page(Healthy() with
        {
            Review = Queue(overrides: ["Record store entry 'Heat' matches no film"], films: ["Heat (2:50:00) -> unmatched"])
        });

        Assert.Contains("### Needs review (2)", text);
        Assert.Contains("- Record store entry 'Heat' matches no film", text);
        Assert.Contains("- Heat (2:50:00) -> unmatched", text);
        Assert.Contains("`record-store.json`", text);
    }

    [Fact]
    public void EachGroupIsPrintedUnderItsOwnLabelWithItsOwnCount()
    {
        var text = Page(Healthy() with
        {
            Review = Queue(overrides: ["an override note"], films: Lines(3, "film"), series: Lines(2, "series"))
        });

        Assert.Contains("### Needs review (6)", text);
        Assert.Contains("**Record store (1)**", text);
        Assert.Contains("**Films (3)**", text);
        Assert.Contains("**Series (2)**", text);
        Assert.True(text.IndexOf("**Record store (1)**", StringComparison.Ordinal) < text.IndexOf("**Films (3)**", StringComparison.Ordinal)
                    && text.IndexOf("**Films (3)**", StringComparison.Ordinal) < text.IndexOf("**Series (2)**", StringComparison.Ordinal),
            "the owner's failing corrections first, then films, then series");
    }

    [Fact]
    public void AGroupWithNothingInItIsNotPrintedAtAll()
    {
        var text = Page(Healthy() with { Review = Queue(series: ["a series line"]) });

        Assert.Contains("**Series (1)**", text);
        Assert.DoesNotContain("**Record store", text);
        Assert.DoesNotContain("**Films", text);
    }

    [Fact]
    public void ThePageShowsTheFirstLinesOfASectionAndCountsTheRest()
    {
        var text = Page(Healthy() with { Review = Queue(films: Lines(400, "film")) });

        Assert.Contains("### Needs review (400)", text);
        Assert.Contains("**Films (400)**", text);
        Assert.Contains("- film 150", text);
        Assert.DoesNotContain("film 151", text);
        Assert.Contains("- ...and 250 more, in this job's log", text);
    }

    [Fact]
    public void ASectionExactlyAtTheCapHasNoAndMoreLine()
    {
        var text = Page(Healthy() with { Review = Queue(films: Lines(150, "film")) });

        Assert.Contains("- film 150", text);
        Assert.DoesNotContain("...and", text);
    }

    /// <summary>
    /// The defect this shape exists to prevent. The film section is listed first and on a first full run it is long;
    /// with one cap shared across the whole queue, the series section - where one wrong value mis-attributes every
    /// owned episode row under it - printed nothing at all, on the very run that creates it.
    /// </summary>
    [Fact]
    public void ATruncatedFilmSectionCannotHideTheSeriesSection()
    {
        var series = "Alias -> matched TMDB (id 9), which is not the same name";
        var text = Page(Healthy() with { Review = Queue(films: Lines(400, "film"), series: [series]) });

        Assert.Contains("- ...and 250 more, in this job's log", text);
        Assert.Contains("**Series (1)**", text);
        Assert.Contains($"- {series}", text);
    }

    [Fact]
    public void TheCapIsPerSectionSoTwoLongSectionsBothPrintTheirShare()
    {
        var text = Page(Healthy() with { Review = Queue(films: Lines(400, "film"), series: Lines(400, "series")) });

        Assert.Contains("- film 150", text);
        Assert.DoesNotContain("film 151", text);
        Assert.Contains("- series 150", text);
        Assert.DoesNotContain("series 151", text);
        Assert.Equal(2, text.Split("more, in this job").Length - 1);
    }

    /// <summary>
    /// The log is the only complete record there is: meta.reviewQueue is published empty on purpose, and nothing writes
    /// the queue to a file. The page used to go to stdout as well, so every line it dropped existed nowhere at all.
    /// </summary>
    [Fact]
    public void TheLogGetsEveryLineAndSaysNothingAboutTruncation()
    {
        var r = Healthy() with { Review = Queue(films: Lines(400, "film"), series: Lines(400, "series")) };

        var log = Log(r);

        Assert.Contains("- film 400", log);
        Assert.Contains("- series 400", log);
        Assert.Contains("**Films (400)**", log);
        Assert.Contains("**Series (400)**", log);
        Assert.DoesNotContain("...and", log);
        Assert.DoesNotContain("at most", log);
        Assert.DoesNotContain("in this job", log);
    }

    [Fact]
    public void ThePageSaysItIsCappedAndWhereTheWholeListIs()
    {
        var text = Page(Healthy() with { Review = Queue(films: ["one line"]) });

        Assert.Contains("at most 150 lines", text);
        Assert.Contains("in this job", text);
    }

    // ---- fixtures and failures -----------------------------------------------------------------------

    [Fact]
    public void AFixtureRunSaysItIsSyntheticAndMadeNoRequests()
    {
        var text = Page(Healthy() with { Fixtures = true, RequestsUsed = 0, MaxRequests = 40 });

        Assert.Contains("Fixture run", text);
        Assert.Contains("synthetic", text);
        Assert.Contains("TMDB requests: **0** (fixture run, none made)", text);
        Assert.DoesNotContain("INCOMPLETE", text);
    }

    [Fact]
    public void AFailureNamesWhatHappenedAndWhatToDo()
    {
        var text = JobSummary.BuildFailure("The Sheet is not shared.", "Share it again.");

        Assert.StartsWith("## Enrichment run FAILED", text.StepSummary);
        Assert.Contains("The Sheet is not shared.", text.StepSummary);
        Assert.Contains("Share it again.", text.StepSummary);
        Assert.Equal(text.StepSummary, text.Console);
    }

    // ---- redaction and emitting -----------------------------------------------------------------------

    /// <summary>
    /// Redaction has to reach both forms. The run applies it at the print site for everything it prints, and the log
    /// form is the one carrying every line of text that came from outside this tool.
    /// </summary>
    [Fact]
    public void RedactingCoversThePageAndTheLogAlike()
    {
        var built = JobSummary.Build(Healthy() with { Review = Queue(films: Lines(400, "film"), series: ["secret 999"]) });

        var clean = built.Redacted(t => t.Replace("secret", "[redacted]", StringComparison.Ordinal));

        Assert.DoesNotContain("secret", clean.Console);
        Assert.DoesNotContain("secret", clean.StepSummary);
        Assert.Contains("[redacted] 999", clean.Console);
        Assert.Contains("[redacted] 999", clean.StepSummary);
    }

    [Fact]
    public async Task EmitPrintsTheWholeReportAndAppendsTheCappedPageToTheStepSummary()
    {
        var path = Path.Combine(Path.GetTempPath(), "ml-summary-" + Guid.NewGuid() + ".md");
        try
        {
            var console = new StringWriter();
            var built = JobSummary.Build(Healthy() with { Review = Queue(films: Lines(400, "film")) });

            await JobSummary.EmitAsync(built, console, path, CancellationToken.None);

            Assert.Contains("- film 400", console.ToString());
            Assert.DoesNotContain("film 400", File.ReadAllText(path));
            Assert.Contains("...and 250 more", File.ReadAllText(path));
        }
        finally { File.Delete(path); }
    }

    [Fact]
    public async Task TwoEmissionsAppendToTheSameStepSummaryFile()
    {
        var path = Path.Combine(Path.GetTempPath(), "ml-summary-" + Guid.NewGuid() + ".md");
        try
        {
            var console = new StringWriter();
            var first = new JobSummary.SummaryText { Console = "first-log\n", StepSummary = "first\n" };
            var second = new JobSummary.SummaryText { Console = "second-log\n", StepSummary = "second\n" };

            await JobSummary.EmitAsync(first, console, path, CancellationToken.None);
            await JobSummary.EmitAsync(second, console, path, CancellationToken.None);

            Assert.Contains("first-log", console.ToString());
            Assert.Equal("first\nsecond\n", File.ReadAllText(path));
        }
        finally { File.Delete(path); }
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public async Task EmitWithNoStepSummaryFileOnlyPrints(string? path)
    {
        var console = new StringWriter();

        await JobSummary.EmitAsync(
            new JobSummary.SummaryText { Console = "only console\n", StepSummary = "page only\n" }, console, path,
            CancellationToken.None);

        Assert.Contains("only console", console.ToString());
        Assert.DoesNotContain("page only", console.ToString());
    }

    /// <remarks>
    /// The one line that says whether MATCHING went well. Nothing else on the page can: a run can spend its whole
    /// budget, queue nothing for review and still have guessed badly, because a wrong match with a high score is
    /// never queued. Printed unconditionally rather than under "Check these", since the healthy value is the
    /// information -- a run whose confident count dropped by three hundred looks exactly like a healthy one if the
    /// line only appears when something is wrong.
    /// </remarks>
    [Fact]
    public void TheSummarySaysHowFarTheRunTrustedItsOwnMatches()
    {
        var text = Page(Healthy());

        Assert.Contains("Match confidence: **1,300** confident, **100** need review, **57** not matched", text);
    }

    /// <summary>
    /// The words this page uses for a band, derived from the badge the SITE shows for it.
    /// </summary>
    /// <remarks>
    /// One transform, and it is grammar rather than vocabulary: the badge stands alone ("Needs review") while
    /// this page's phrase follows a count ("**100** need review"). Everything else is the badge's own words.
    /// <para>
    /// Derived rather than typed out again, because two independent sets of literals cannot hold a vocabulary
    /// together: renaming <c>BadgeFor</c>'s string left this test green while the badge on the site and the
    /// line on this page drifted apart, which is the one thing the test claims to prevent.
    /// </para>
    /// </remarks>
    private static string SummaryWordsFor(Confidence band) =>
        ConfidenceBand.BadgeFor(band)!.ToLowerInvariant().Replace("needs ", "need ", StringComparison.Ordinal);

    /// <remarks>
    /// In the same words the site badges films with, so the owner reading this page and the owner looking at
    /// the site are reading one vocabulary. The numbers come from the same band function, which is why they
    /// cannot disagree either.
    /// </remarks>
    [Fact]
    public void TheBandWordsAreTheOnesTheSiteUses()
    {
        var text = Page(Healthy());

        Assert.Contains(SummaryWordsFor(Confidence.Uncertain), text, StringComparison.Ordinal);
        Assert.Contains(SummaryWordsFor(Confidence.Unmatched), text, StringComparison.Ordinal);

        // Scoped to the one line the rule is about. Over the whole page this was a trap waiting for a film
        // called "Uncertain Glory" or a review note using the word: the rule is that the BAND is not named
        // with the pipeline's jargon, not that the word may never appear on the page.
        var line = Assert.Single(text.Split('\n'), l => l.Contains("Match confidence", StringComparison.Ordinal));
        Assert.DoesNotContain("uncertain", line, StringComparison.OrdinalIgnoreCase);
    }

    /// <remarks>
    /// A fixture run bands its synthetic films too. The line is about the catalog that was written, not about
    /// TMDB, so withholding it there would leave the fixture path untested on the one page that would show it.
    /// </remarks>
    [Fact]
    public void TheBandLineIsPrintedForAFixtureRunAsWell()
    {
        var text = Page(Healthy() with { Fixtures = true, Bands = new BandCounts(0, 0, 1457) });

        Assert.Contains("**0** confident", text);
        Assert.Contains("**1,457** not matched", text);
    }

    // ---- hidden records and stale series files ---------------------------------------------------------

    [Fact]
    public void TheHiddenSectionIsAbsentFromAQuietRun()
    {
        Assert.DoesNotContain("Hidden", Page(Healthy()));   // a healthy run is quiet: the project's own rule
    }

    [Fact]
    public void TheHiddenSectionNamesEveryRecordAndIsNotCountedAsReview()
    {
        // The review queue is NON-EMPTY on purpose. With Healthy()'s empty one, "Needs review" can never be
        // printed at all, so asserting its absence pins nothing - which is what this test did until measured.
        // One review line and two hidden ones: the heading has to read 1, and the hidden lines have to be
        // somewhere else on the page.
        var page = Page(Healthy() with
        {
            Review = Queue(films: ["Solaris → no match"]),
            Hidden = ["Blade Runner: The Final Cut → hidden", "Wonderfalls → hidden"],
        });

        Assert.Contains("### Hidden (2)", page);
        Assert.Contains("Blade Runner: The Final Cut", page);
        Assert.Contains("Wonderfalls", page);              // "every record", so both and not just the first

        Assert.Contains("### Needs review (1)", page);     // the one review line, and not three
        Assert.DoesNotContain("### Needs review (3)", page);
    }

    [Fact]
    public void TheHiddenSectionIsCappedOnThePageAndCompleteInTheLog()
    {
        // The same rule every review section follows, for the same reason: the page is a fixed thing to skim
        // and the log is the only complete record. 200 lines in, 150 on the page, 200 in the log.
        var r = Healthy() with { Hidden = Lines(200, "hidden") };

        Assert.Contains("hidden 150", Page(r));
        Assert.DoesNotContain("hidden 151", Page(r));
        Assert.Contains("hidden 200", Log(r));
    }

    [Fact]
    public void TheStaleSectionIsAbsentFromAQuietRun()
    {
        Assert.DoesNotContain("Stale series files", Page(Healthy()));
    }

    [Fact]
    public void StaleSeriesFilesAreNamedUnderTheirOwnHeadingAndNotAsHidden()
    {
        // A stale file can occur with nothing hidden, so the two sections are independent: this run hides nothing.
        var page = Page(Healthy() with { Stale = ["tv/wonderfalls.json", "tv/the-wire.json"] });

        Assert.Contains("### Stale series files (2)", page);
        Assert.Contains("tv/wonderfalls.json", page);
        Assert.Contains("tv/the-wire.json", page);
        Assert.DoesNotContain("### Hidden", page);
        Assert.DoesNotContain("Needs review", page);
    }

    [Fact]
    public void RemovedSeriesFilesAreReportedButNeverCountedAsHiddenRecords()
    {
        var page = Page(Healthy() with { Removed = ["tv/wonderfalls.json → deleted: no published series claims it"] });

        Assert.Contains("### Series files removed (1)", page, StringComparison.Ordinal);
        Assert.Contains("tv/wonderfalls.json", page, StringComparison.Ordinal);
        // No Hidden heading AT ALL, counted or bare: a run that hid nothing must not print one over a file
        // that a Shows-tab rename deleted.
        Assert.DoesNotContain("### Hidden", page, StringComparison.Ordinal);
        Assert.DoesNotContain("**Records", page, StringComparison.Ordinal);
    }

    [Fact]
    public void HiddenRecordsWithNoStaleFilesPrintNoStaleSection()
    {
        var page = Page(Healthy() with { Hidden = ["Wonderfalls → hidden"] });

        Assert.Contains("### Hidden (1)", page);
        Assert.DoesNotContain("Stale series files", page);
    }
}
