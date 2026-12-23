namespace MovieLibrary.Core.Tests;

/// <summary>
/// The job summary and the outputs file are advice to other tools and to the owner. A run that has already written a good
/// catalog is not failed because one of them could not be written, and a run outside Actions has neither.
/// </summary>
public class EnrichRunReportingTests
{
    private static RunHarness Fargo()
    {
        var h = new RunHarness { MoviesCsv = RunLibrary.Movies(RunLibrary.Fargo) };
        h.Tmdb = RunLibrary.FargoOnly();
        return h;
    }

    [Fact]
    public async Task AnUnwritableSummaryFileIsAWarningAndTheCatalogStillCounts()
    {
        using var h = Fargo();
        var services = h.Services() with { StepSummaryPath = Path.Combine(h.Root, "no-such-folder", "summary.md") };

        var result = await new MovieLibrary.Enrich.Run.EnrichRun(h.Options, services).RunAsync(CancellationToken.None);

        Assert.Equal(0, result.ExitCode);
        Assert.True(result.Deployable);
        Assert.Contains("WARNING", h.Err.ToString());
        Assert.True(h.Wrote("meta.json"));
        Assert.Contains("deployable=true", h.GitHubOutput);      // the other file is still written
    }

    [Fact]
    public async Task OutsideActionsThereAreNoFilesToWriteAndTheSummaryGoesToTheConsole()
    {
        using var h = Fargo();
        var services = h.Services() with { StepSummaryPath = null, OutputFilePath = null };

        var result = await new MovieLibrary.Enrich.Run.EnrichRun(h.Options, services).RunAsync(CancellationToken.None);

        Assert.Equal(0, result.ExitCode);
        Assert.Contains("## Enrichment run", h.Out.ToString());
        Assert.False(File.Exists(h.SummaryPath));
        Assert.False(File.Exists(h.GitHubOutputPath));
        Assert.Equal(string.Empty, h.Err.ToString());
    }

    [Fact]
    public async Task TwoRunsInOneJobAppendToTheSameSummary()
    {
        using var h = Fargo();

        await h.RunAsync();
        await h.RunAsync();

        Assert.Equal(2, h.Summary.Split("## Enrichment run").Length - 1);
        Assert.Equal(2, h.GitHubOutput.Split("deployable=true").Length - 1);
    }

    /// <summary>
    /// A malformed content-rating block does not stop the run, and the count reaches the job summary: the one place the owner
    /// reads it. This is the only test that drives <c>TmdbClient.CertificationsSkipped</c> through <c>EnrichRun</c> into the
    /// report, so a run that threaded a literal 0 there would pass every other test.
    /// </summary>
    [Fact]
    public async Task AMalformedContentRatingBlockDoesNotStopTheRunAndIsCountedInTheSummary()
    {
        using var h = Fargo();
        h.Tmdb = RunLibrary.FargoOnly(details:
            """{"id":275,"title":"Fargo","runtime":98,"genres":[{"id":80,"name":"Crime"}],"release_dates":{"results":5}}""");

        var result = await h.RunAsync();

        Assert.Equal(0, result.ExitCode);
        Assert.True(h.Wrote("movies.json"));
        Assert.Contains("Content ratings skipped as unreadable: **1**", h.Summary);
        Assert.Contains("deployable=true", h.GitHubOutput);
    }

    [Fact]
    public async Task ASuccessfulRunWritesNothingToTheErrorStream()
    {
        using var h = Fargo();

        await h.RunAsync();

        Assert.Equal(string.Empty, h.Err.ToString());
    }

    /// <summary>A console that fails the moment the summary is printed. By then the catalog is already on disk.</summary>
    private sealed class FailsOnTheSummary : StringWriter
    {
        public override void WriteLine(string? value)
        {
            if (value is not null && value.StartsWith("## Enrichment run", StringComparison.Ordinal))
                throw new InvalidOperationException("the console went away");
            base.WriteLine(value);
        }
    }

    /// <summary>
    /// Writing the summary is caught whatever it throws, not only for the two file exceptions. Anything that escapes
    /// reaches the catch-all, which exits 1 saying "Nothing was written." - after a catalog that was published in
    /// full, and with deployable=false already on the outputs file.
    /// </summary>
    [Fact]
    public async Task AnUnexpectedFailureWritingTheSummaryDoesNotChangeTheVerdictOnAPublishedCatalog()
    {
        using var h = Fargo();
        var services = h.Services() with { Out = new FailsOnTheSummary() };

        var result = await new MovieLibrary.Enrich.Run.EnrichRun(h.Options, services).RunAsync(CancellationToken.None);

        Assert.Equal(0, result.ExitCode);
        Assert.True(result.Deployable);
        Assert.True(h.Wrote("meta.json"));
        Assert.Contains("deployable=true", h.GitHubOutput);
        Assert.Contains("WARNING: could not write the job summary", h.Err.ToString());
        Assert.DoesNotContain("Nothing was written", h.Err.ToString());
    }

    /// <remarks>
    /// The match-confidence line, end to end through a real run rather than through a hand-built report, and the
    /// one thing only an end-to-end run can pin: WHICH films are banded. Banding the matched films instead of the
    /// catalog would compile, would keep every other test on this page green, and would silently drop every
    /// unmatched row from the tally -- leaving the owner reading a confidence line about a subset of his library
    /// and no way to tell. This run has one film TMDB knows and one it does not, so that mistake prints a total
    /// of one against two films.
    /// </remarks>
    [Fact]
    public async Task TheConfidenceLineCountsEveryFilmAndNotJustTheMatchedOnes()
    {
        using var h = Fargo();
        h.MoviesCsv = RunLibrary.Movies(
            RunLibrary.Fargo,
            ("A Film TMDB Has Never Heard Of", "1:40:00", "Nobody At All", "Drama"));

        await new MovieLibrary.Enrich.Run.EnrichRun(h.Options, h.Services()).RunAsync(CancellationToken.None);

        Assert.Contains("- Films: **2**", h.Out.ToString());
        Assert.Contains("Match confidence: **1** confident, **0** need review, **1** not matched", h.Out.ToString());
    }
}
