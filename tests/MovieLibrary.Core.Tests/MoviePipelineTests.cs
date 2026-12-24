using MovieLibrary.Core.Models;
using MovieLibrary.Enrich.Pipeline;
using MovieLibrary.Enrich.Store;

namespace MovieLibrary.Core.Tests;

public class MoviePipelineTests
{
    private static SheetRow Row(string title, string runtime, string directors)
        => new(title, runtime, directors, "", "Sci-Fi & Fantasy", "");

    [Fact]
    public async Task UnmatchedFilmIsStillEmittedFromSheetData()
    {
        var pipeline = TestPipeline.WithNoTmdbResults();

        var result = await pipeline.RunAsync(
            [Row("Some Obscure Film", "1:35:00", "Nobody")], BoundStore.Empty, CancellationToken.None);

        var record = Assert.Single(result.Records);
        Assert.Equal("Some Obscure Film", record.T);
        Assert.Equal(95, record.Rt);
        Assert.Equal(0d, record.Mc);

        // No match means no details were ever loaded, so there is no release date to publish and the film
        // page draws no Released row. The 11 films in the live catalogue with no cached record are the same
        // shape from the other side: matched, but nothing on disk to read a date out of.
        Assert.Null(record.Rel);
        Assert.Contains("Some Obscure Film", result.ReviewQueue.Single());
    }

    [Fact]
    public async Task RunStopsCleanlyWhenTheBudgetIsSpent()
    {
        var pipeline = TestPipeline.WithBudget(1);

        var result = await pipeline.RunAsync(
            [Row("A", "1:30:00", "X"), Row("B", "1:40:00", "Y"), Row("C", "1:50:00", "Z")],
            BoundStore.Empty, CancellationToken.None);

        Assert.True(result.StoppedOnBudget);
        Assert.Equal(3, result.Records.Count); // all rows still emitted, unresolved ones at mc 0
    }
}
