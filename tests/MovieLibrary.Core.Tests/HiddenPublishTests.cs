namespace MovieLibrary.Core.Tests;

/// <summary>
/// Hiding, through the whole tool: Sheet and record-store.json in, written JSON out. These are whole-run
/// tests on purpose - the drop is an ordering claim about reconciliation, counts and the writer, and a
/// pipeline-level test is handed a bound store and sees none of that.
/// </summary>
public class HiddenPublishTests
{
    private const string Plain = "Blade Runner";
    private const string FinalCut = "Blade Runner: The Final Cut";

    /// <summary>TMDB knows only forced ids 78 and 275: a search finds nothing, so an id can only come from the store.</summary>
    private static Func<HttpRequestMessage, HttpResponseMessage> ForcedOnly() => req => req.RequestUri!.AbsolutePath switch
    {
        "/3/search/movie" => TestPipeline.Json(TestPipeline.EmptyResults),
        "/3/movie/78" => TestPipeline.Json(RunLibrary.DetailsWithCredits(78, Plain)),
        "/3/movie/275" => TestPipeline.Json(RunLibrary.DetailsWithCredits(275, "Fargo")),
        _ => TestPipeline.NotFound()
    };

    /// <summary>Two sheet rows that publish ONE key: seconds are truncated, so 1:57:10 and 1:57:40 are both 117 minutes.</summary>
    private static RunHarness TieLibrary()
    {
        var h = new RunHarness();
        h.MoviesCsv = RunLibrary.Movies(
            (Plain, "1:57:10", "Ridley Scott", "Sci-Fi"),
            (FinalCut, "1:57:40", "Ridley Scott", "Sci-Fi"));
        h.Tmdb = ForcedOnly();
        return h;
    }

    [Fact]
    public async Task AHiddenFilmIsNotPublishedAndItsMatchStaysInTheCache()
    {
        using var h = new RunHarness();
        h.MoviesCsv = RunLibrary.Movies(RunLibrary.Fargo, (Plain, "1:57:10", "Ridley Scott", "Sci-Fi"));
        h.WriteStore(RunLibrary.Store(
            films: [(RunLibrary.Fargo.Title, RunLibrary.Fargo.Runtime, RunLibrary.Fargo.Directors, 275)],
            hiddenFilms: [(Plain, "1:57:10", "Ridley Scott", 78)],
            version: 3));
        h.Tmdb = ForcedOnly();   // no search finds either: both ids are forced

        await h.RunAsync();

        var published = h.IdsByTitle("movies.json");
        Assert.Contains("Fargo", published.Keys);
        Assert.DoesNotContain(Plain, published.Keys);

        // The whole of "un-hiding never spends a TMDB request": the film's details are still on disk. A forced id
        // writes no cache INDEX entry (only a searched match does), so the payload is the thing to look for.
        Assert.True(File.Exists(Path.Combine(h.CacheDir, "movies", "78.json")));
    }

    [Fact]
    public async Task HidingTheKeptRowOfACollapseTieSurfacesTheRowThatPreviouslyLost()
    {
        // The collapse keeps the longest title, which is the Final Cut - so hiding it must leave the plain cut
        // published, not a hole.
        using var h = TieLibrary();
        h.WriteStore(RunLibrary.Store(
            films: [(Plain, "1:57:10", "Ridley Scott", 78)],
            hiddenFilms: [(FinalCut, "1:57:40", "Ridley Scott", 78)],
            version: 3));

        await h.RunAsync();

        var titles = h.IdsByTitle("movies.json").Keys;
        Assert.Contains(Plain, titles);
        Assert.DoesNotContain(FinalCut, titles);
        Assert.Single(titles);
    }

    [Fact]
    public async Task ATieWhoseEveryMemberIsHiddenPublishesNothingForThatKey()
    {
        // The other direction, and it must stay true: hiding is not "keep one anyway".
        using var h = TieLibrary();
        h.WriteStore(RunLibrary.Store(
            hiddenFilms: [(Plain, "1:57:10", "Ridley Scott", 78), (FinalCut, "1:57:40", "Ridley Scott", 78)],
            version: 3));

        await h.RunAsync();

        Assert.Empty(h.IdsByTitle("movies.json"));
    }

    [Fact]
    public async Task TheJobSummaryNamesWhatWasHidden()
    {
        // Task 7 makes this pass. Written here because it is the same fixture, and a hidden record the
        // owner cannot see reported is how the collapse notes went unnoticed for months.
        using var h = TieLibrary();
        h.WriteStore(RunLibrary.Store(
            films: [(Plain, "1:57:10", "Ridley Scott", 78)],
            hiddenFilms: [(FinalCut, "1:57:40", "Ridley Scott", 78)],
            version: 3));

        await h.RunAsync();

        Assert.Contains(FinalCut, h.Summary, StringComparison.Ordinal);
    }
}
