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
    public async Task AHiddenFilmIsNotPublishedAndItsTmdbPayloadStaysOnDisk()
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
    public async Task TheJobSummaryNamesWhatWasHiddenAndSaysWhy()
    {
        // The phrase, not the title, and a hidden film that is NOT in a duplicate-key tie. Measured: with the
        // tie library (a hidden Final Cut beside a visible Blade Runner) the collapse drops the hidden row
        // before it can be reported hidden, and the summary says "dropped ..." from the collapse note alone -
        // so a title assertion there passes with the whole hidden report missing, which is how this test was
        // written wrongly in Task 3. Here Fargo shares no key with anything, so only the hidden report can
        // name it.
        using var h = new RunHarness();
        h.MoviesCsv = RunLibrary.Movies(RunLibrary.Fargo, (Plain, "1:57:10", "Ridley Scott", "Sci-Fi"));
        h.WriteStore(RunLibrary.Store(
            films: [(Plain, "1:57:10", "Ridley Scott", 78)],
            hiddenFilms: [(RunLibrary.Fargo.Title, RunLibrary.Fargo.Runtime, RunLibrary.Fargo.Directors, 275)],
            version: 3));
        h.Tmdb = ForcedOnly();

        await h.RunAsync();

        Assert.Contains("### Hidden (1)", h.Summary, StringComparison.Ordinal);
        Assert.Contains("hidden by the record store, so it was not published", h.Summary, StringComparison.Ordinal);
        Assert.Contains("Fargo", h.Summary, StringComparison.Ordinal);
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
    public async Task AHiddenRowsPurchaseInfoStillMergesIntoTheRowThatPublishes()
    {
        // WHERE THE DROP HAPPENS, pinned from the collapse side. A hidden row has to reach
        // CollapseDuplicateKeys: the owner bought both cuts, and MergeOwn is what stops the survivor
        // publishing only its own copy's purchase string. Move the partition ABOVE the collapse and this is
        // the test that fails - the whole suite passed under that move until this existed, and the
        // hidden-first ranking key became dead code with nothing to notice.
        // The store is written by hand because the shared builder offers no purchase override, and the
        // sheet gives every fixture row the same "Buy HD", which would make a merge indistinguishable
        // from no merge.
        using var h = TieLibrary();
        h.WriteStore($$"""
            { "version": 3, "films": [
              { "identityKey": "{{RunLibrary.FilmKey((Plain, "1:57:10", "Ridley Scott", 78))}}",
                "records": [ { "tmdbId": 78 } ] },
              { "identityKey": "{{RunLibrary.FilmKey((FinalCut, "1:57:40", "Ridley Scott", 78))}}",
                "records": [ { "tmdbId": 78, "hidden": true, "purchaseInfo": "Buy SD" } ] } ] }
            """);

        await h.RunAsync();

        using var movies = h.Json("movies.json");
        var film = Assert.Single(movies.RootElement.EnumerateArray().ToList());

        Assert.Equal(Plain, film.GetProperty("t").GetString());      // the visible row publishes
        var own = film.GetProperty("own").GetString() ?? "";
        Assert.Contains("Buy HD", own, StringComparison.Ordinal);    // its own copy
        Assert.Contains("Buy SD", own, StringComparison.Ordinal);    // and the hidden row's, merged in
    }

    [Fact]
    public async Task AHiddenRowDoesNotEarnAProbableDuplicateNote()
    {
        // The same ordering claim from the other side. NoteProbableDuplicates exists to tell the owner that
        // one film looks listed twice, which is a line he can act on - and a line about a record that is not
        // published is not. Move the partition BELOW that rule and this test is what fails.
        // Two rows, same title and id, runtimes that do NOT collide (117 and 125), so the collapse leaves
        // both and the note rule sees a pair.
        var rows = new (string, string, string, string)[]
        {
            (Plain, "1:57:10", "Ridley Scott", "Sci-Fi"),
            (Plain, "2:05:00", "Ridley Scott", "Sci-Fi"),
        };

        const string Note = "probably one film listed twice";

        // The CONTROL first, because without it this test would pass over a rule that never fires at all.
        using (var visible = new RunHarness())
        {
            visible.MoviesCsv = RunLibrary.Movies(rows);
            visible.Tmdb = ForcedOnly();
            visible.WriteStore(RunLibrary.Store(
                films: [(Plain, "1:57:10", "Ridley Scott", 78), (Plain, "2:05:00", "Ridley Scott", 78)],
                version: 3));

            await visible.RunAsync();

            Assert.Contains(Note, visible.Summary, StringComparison.Ordinal);
        }

        using var h = new RunHarness();
        h.MoviesCsv = RunLibrary.Movies(rows);
        h.Tmdb = ForcedOnly();
        h.WriteStore(RunLibrary.Store(
            films: [(Plain, "1:57:10", "Ridley Scott", 78)],
            hiddenFilms: [(Plain, "2:05:00", "Ridley Scott", 78)],
            version: 3));

        await h.RunAsync();

        Assert.DoesNotContain(Note, h.Summary, StringComparison.Ordinal);
        Assert.Single(h.IdsByTitle("movies.json"));
    }

    // ---- series -------------------------------------------------------------------------------------------

    private const string Wonderfalls = "Wonderfalls";

    /// <summary>Two series TMDB knows by id and by search; every episode runs 44 minutes.</summary>
    private static RunHarness SeriesLibrary()
    {
        var h = new RunHarness();
        h.MoviesCsv = RunLibrary.Movies(RunLibrary.Fargo);   // the run refuses an empty Movies tab
        h.ShowsCsv = RunLibrary.Shows(
            ("Season 1, Episode 1: Pilot", "Fringe", "Sci-Fi"),
            ("Season 1, Episode 1: Wax Lion", Wonderfalls, "Comedy"));
        var tv = new FakeTv()
            .Add(new FakeShow(1705, "Fringe", [new FakeSeason(1, ["Pilot"])]))
            .Add(new FakeShow(1639, Wonderfalls, [new FakeSeason(1, ["Wax Lion"])]));
        h.Tmdb = req => req.RequestUri!.AbsolutePath == "/3/search/movie"
            ? TestPipeline.Json(TestPipeline.EmptyResults)
            : tv.Respond(req);
        return h;
    }

    [Fact]
    public async Task AHiddenSeriesIsNotPublishedInTheIndex()
    {
        using var h = SeriesLibrary();
        h.WriteStore(RunLibrary.Store(
            series: [("Fringe", 1705)],
            hiddenSeries: [(Wonderfalls, 1639)],
            version: 3));

        var result = await h.RunAsync();
        Assert.True(result.ExitCode == 0, h.Err.ToString() + h.Out);

        var shows = h.IdsByTitle("shows.json");
        Assert.Contains("Fringe", shows.Keys);
        Assert.DoesNotContain(Wonderfalls, shows.Keys);
    }

    [Fact]
    public async Task AnOrphanSeriesFileTheRunDeletedIsReportedUnderItsOwnSectionNotAsAHiddenRecord()
    {
        // Pins the Pruned half of the report wiring at the run level: JobSummaryTests only proves the section
        // prints what it is handed, not that EnrichRun hands it the writer's lists. Nothing here is hidden: this
        // is what a series renamed on the Shows tab looks like, and it must not be counted as a hidden record.
        using var h = SeriesLibrary();
        Directory.CreateDirectory(Path.Combine(h.OutDir, "tv"));
        File.WriteAllText(Path.Combine(h.OutDir, "tv", "ghost.json"), "{}");
        h.WriteStore(RunLibrary.Store(series: [("Fringe", 1705)], version: 3));

        var result = await h.RunAsync();
        Assert.True(result.ExitCode == 0, h.Err.ToString() + h.Out);

        Assert.False(h.Wrote("tv/ghost.json"));
        // Still REPORTED: the owner sees that the run deleted a file.
        Assert.Contains("tv/ghost.json → deleted: no published series claims it", h.Summary, StringComparison.Ordinal);
        Assert.Contains("### Series files removed (1)", h.Summary, StringComparison.Ordinal);
        // But not as a record, and under NO Hidden heading at all: nothing here was hidden, so a "Hidden"
        // heading over this file would be the same mislabel as counting it, one level up.
        Assert.DoesNotContain("**Records", h.Summary, StringComparison.Ordinal);
        Assert.DoesNotContain("### Hidden", h.Summary, StringComparison.Ordinal);
        Assert.DoesNotContain("Stale series files", h.Summary, StringComparison.Ordinal);
    }

    [Fact]
    public async Task AnOrphanSeriesFileLeftOnDiskIsReportedStaleNotHidden()
    {
        // A run that publishes no series at all declines to prune (CatalogWriterTests pins why), so the orphan
        // is still served. That is a fault, and it must reach the summary as one: under Hidden it would read as
        // the owner's own decision, with the wrong advice.
        using var h = new RunHarness();
        h.MoviesCsv = RunLibrary.Movies(RunLibrary.Fargo);
        h.Tmdb = ForcedOnly();
        Directory.CreateDirectory(Path.Combine(h.OutDir, "tv"));
        File.WriteAllText(Path.Combine(h.OutDir, "tv", "ghost.json"), "{}");

        var result = await h.RunAsync();
        Assert.True(result.ExitCode == 0, h.Err.ToString() + h.Out);

        Assert.True(h.Wrote("tv/ghost.json"));
        Assert.Contains("### Stale series files (1)", h.Summary, StringComparison.Ordinal);
        Assert.Contains("tv/ghost.json", h.Summary, StringComparison.Ordinal);
        Assert.DoesNotContain("### Hidden", h.Summary, StringComparison.Ordinal);
    }

    [Fact]
    public async Task AHiddenSeriesStillSpendsItsRequestsSoUnHidingIsFree()
    {
        // The cost named in the task's preamble, PINNED. A future reader who "optimises" the skip in has to
        // delete this test to do it, and deleting it is the decision this records. The spec: matching is
        // unchanged, so a hidden record keeps its TMDB match in the cache and un-hiding never spends a request.
        using var h = SeriesLibrary();
        h.WriteStore(RunLibrary.Store(
            series: [("Fringe", 1705)],
            hiddenSeries: [(Wonderfalls, 1639)],
            version: 3));

        var result = await h.RunAsync();
        Assert.True(result.ExitCode == 0, h.Err.ToString() + h.Out);

        var paths = h.TmdbHandler.Requests.Select(r => r.RequestUri!.AbsolutePath).ToList();
        Assert.Contains("/3/tv/1639", paths);
        Assert.Contains("/3/tv/1639/season/1", paths);

        // What un-hiding would read. A forced id writes no cache INDEX entry (only a searched match does),
        // so the payloads are the thing to look for.
        Assert.True(File.Exists(Path.Combine(h.CacheDir, "tv", "1639", "series.json")));
        Assert.True(File.Exists(Path.Combine(h.CacheDir, "tv", "1639", "season-1.json")));
    }

    // ---- hidden records file no review lines --------------------------------------------------------------

    /// <summary>Wonderfalls with one owned row TMDB's list does not have: a review line when it is published.</summary>
    private static RunHarness SeriesWithAnUnplaceableRow()
    {
        var h = SeriesLibrary();
        h.ShowsCsv = RunLibrary.Shows(
            ("Season 1, Episode 1: Pilot", "Fringe", "Sci-Fi"),
            ("Season 1, Episode 1: Wax Lion", Wonderfalls, "Comedy"),
            ("Season 1, Episode 9: Not On TMDB", Wonderfalls, "Comedy"));
        return h;
    }

    private const string NotOnTmdbsList = "owned row(s) not found on TMDB's list";

    [Fact]
    public async Task AHiddenSeriesFilesNoReviewLines()
    {
        // The CONTROL first: the same series, published, does file the line. Without it the assertion below
        // passes over a fixture that never produced one.
        using (var visible = SeriesWithAnUnplaceableRow())
        {
            visible.WriteStore(RunLibrary.Store(series: [("Fringe", 1705), (Wonderfalls, 1639)], version: 3));
            await visible.RunAsync();
            Assert.Contains(NotOnTmdbsList, visible.Summary, StringComparison.Ordinal);
        }

        using var h = SeriesWithAnUnplaceableRow();
        h.WriteStore(RunLibrary.Store(series: [("Fringe", 1705)], hiddenSeries: [(Wonderfalls, 1639)], version: 3));

        var result = await h.RunAsync();
        Assert.True(result.ExitCode == 0, h.Err.ToString() + h.Out);

        Assert.Contains("### Hidden (1)", h.Summary, StringComparison.Ordinal);   // it IS reported, as hidden
        Assert.DoesNotContain(NotOnTmdbsList, h.Summary, StringComparison.Ordinal);
    }

    [Fact]
    public async Task AHiddenFilmFilesNoReviewLines()
    {
        // Two candidates and no chosen id: the record stays unmatched and files "candidate(s), none chosen",
        // a review line whenever the film is published. Built by hand because RunLibrary.Store always writes an id.
        static string StoreWith(bool hidden) => System.Text.Json.JsonSerializer.Serialize(new
        {
            version = 3,
            films = new object[]
            {
                new
                {
                    identityKey = RunLibrary.FilmKey((Plain, "1:57:10", "Ridley Scott", 0)),
                    sheet = new { title = Plain, runtime = "1:57:10", directors = "Ridley Scott" },
                    records = new[] { new { candidates = new[] { 78, 79 }, hidden } },
                },
                new
                {
                    identityKey = RunLibrary.FilmKey((RunLibrary.Fargo.Title, RunLibrary.Fargo.Runtime, RunLibrary.Fargo.Directors, 275)),
                    sheet = new { title = RunLibrary.Fargo.Title, runtime = RunLibrary.Fargo.Runtime, directors = RunLibrary.Fargo.Directors },
                    records = new[] { new { tmdbId = 275, hidden = false } },
                },
            },
            series = Array.Empty<object>(),
        });

        static RunHarness Library(bool hidden)
        {
            var h = new RunHarness();
            h.MoviesCsv = RunLibrary.Movies(RunLibrary.Fargo, (Plain, "1:57:10", "Ridley Scott", "Sci-Fi"));
            h.Tmdb = ForcedOnly();
            h.WriteStore(StoreWith(hidden));
            return h;
        }

        using (var visible = Library(hidden: false))
        {
            var control = await visible.RunAsync();
            Assert.True(control.ExitCode == 0, visible.Err.ToString() + visible.Out);
            Assert.Contains("### Needs review", visible.Summary, StringComparison.Ordinal);   // the control
        }

        using var h = Library(hidden: true);
        var result = await h.RunAsync();
        Assert.True(result.ExitCode == 0, h.Err.ToString() + h.Out);

        Assert.Contains("### Hidden (1)", h.Summary, StringComparison.Ordinal);
        Assert.DoesNotContain("### Needs review", h.Summary, StringComparison.Ordinal);
    }

    // ---- counts and the genre map -------------------------------------------------------------------------

    [Fact]
    public async Task EveryCountInMetaExcludesHiddenRecords()
    {
        // One run, four assertions. The two films are unmatched (SeriesLibrary's search is empty) which is fine:
        // every Sheet row is published whether or not TMDB matched it, so movieCount still counts them.
        using var h = SeriesLibrary();
        h.MoviesCsv = RunLibrary.Movies(RunLibrary.Fargo, (Plain, "1:57:10", "Ridley Scott", "Sci-Fi"));
        // Fargo is NOT forced: a forced id 275 counts as matched, SeriesLibrary has no /3/movie/275, and the
        // genre guard then (measured) throws FATAL because a matched film came back with no genres.
        h.WriteStore(RunLibrary.Store(
            series: [("Fringe", 1705)],
            hiddenFilms: [(Plain, "1:57:10", "Ridley Scott", 78)],
            hiddenSeries: [(Wonderfalls, 1639)],
            version: 3));

        var result = await h.RunAsync();
        Assert.True(result.ExitCode == 0, h.Err.ToString() + h.Out);

        // Fringe's own numbers, read off the published index rather than hard-coded: the assertion is "the hidden
        // series contributed nothing", and a literal would pass for the wrong reason if the fixture changed.
        int fringeTotal, fringeOwned;
        using (var shows = h.Json("shows.json"))
        {
            var fringe = Assert.Single(shows.RootElement.EnumerateArray());
            fringeTotal = fringe.GetProperty("totalEpisodes").GetInt32();
            fringeOwned = fringe.GetProperty("ownedEpisodes").GetInt32();
        }

        // BEFORE the equalities, so a fixture that stopped giving Fringe episodes fails by name instead of
        // letting two "0 == 0" assertions pass and reporting the sanity check as the fault.
        Assert.True(fringeTotal > 0 && fringeOwned > 0, "the fixture must give Fringe episodes, or the counts below compare zeros");

        using var doc = h.Json("meta.json");
        var meta = doc.RootElement;
        Assert.Equal(1, meta.GetProperty("movieCount").GetInt32());
        Assert.Equal(1, meta.GetProperty("showCount").GetInt32());
        Assert.Equal(fringeTotal, meta.GetProperty("totalEpisodeCount").GetInt32());
        Assert.Equal(fringeOwned, meta.GetProperty("ownedEpisodeCount").GetInt32());
    }

    [Fact]
    public async Task AGenreOnlyAHiddenFilmCarriesIsNotInTheGenreMap()
    {
        // Fargo is matched by search and carries 80 Crime and 53 Thriller. Blade Runner is resolved only by the
        // forced id 78, is hidden, and carries 27 Horror, which no other film does.
        using var h = new RunHarness();
        h.MoviesCsv = RunLibrary.Movies(RunLibrary.Fargo, (Plain, "1:57:10", "Ridley Scott", "Sci-Fi"));
        h.WriteStore(RunLibrary.Store(
            hiddenFilms: [(Plain, "1:57:10", "Ridley Scott", 78)],
            version: 3));
        var fargo = RunLibrary.FargoOnly();
        h.Tmdb = req => req.RequestUri!.AbsolutePath == "/3/movie/78"
            ? TestPipeline.Json(RunLibrary.DetailsWithCredits(78, Plain))
            : fargo(req);

        var result = await h.RunAsync();
        Assert.True(result.ExitCode == 0, h.Err.ToString() + h.Out);

        using var doc = h.Json("meta.json");
        var genres = doc.RootElement.GetProperty("genres").EnumerateObject().Select(p => p.Name).ToList();
        Assert.DoesNotContain("27", genres);   // the hidden film's own genre: a facet with nothing behind it
        Assert.Contains("80", genres);         // the map is still built, and kept what the published film carries
        Assert.Contains("53", genres);         // both of the published film's, not just the first
    }

    [Fact]
    public async Task AHiddenRowsGenresCannotKeepTheBlankFacetGuardQuiet()
    {
        // The hole narrowing opened, and the reason the FATAL guard reads the PUBLISHED table. c.Genres is
        // accumulated for every Sheet row, so a hidden row's payload alone can keep it non-empty while the facet
        // the site draws is empty. Fargo is matched by search and its details carry NO genres; Blade Runner is
        // hidden and carries 27. Guard on c.Genres and this run publishes a blank facet and exits 0.
        using var h = new RunHarness();
        h.MoviesCsv = RunLibrary.Movies(RunLibrary.Fargo, (Plain, "1:57:10", "Ridley Scott", "Sci-Fi"));
        h.WriteStore(RunLibrary.Store(
            hiddenFilms: [(Plain, "1:57:10", "Ridley Scott", 78)],
            version: 3));

        var noGenres = RunLibrary.FargoDetails.Replace(
            """"genres":[{"id":80,"name":"Crime"},{"id":53,"name":"Thriller"}]"""", """"genres":[]"""");
        Assert.DoesNotContain("\"id\":80", noGenres);   // the fixture edit landed, or this test proves nothing

        var fargo = RunLibrary.FargoOnly(details: noGenres);
        h.Tmdb = req => req.RequestUri!.AbsolutePath == "/3/movie/78"
            ? TestPipeline.Json(RunLibrary.DetailsWithCredits(78, Plain))
            : fargo(req);

        var result = await h.RunAsync();

        Assert.NotEqual(0, result.ExitCode);
        Assert.Contains("not one genre name came back", h.Err.ToString() + h.Out, StringComparison.Ordinal);
    }
}
