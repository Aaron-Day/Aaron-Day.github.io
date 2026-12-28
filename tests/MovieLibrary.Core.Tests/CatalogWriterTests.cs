using System.Text.RegularExpressions;
using System.Text.Json;
using MovieLibrary.Core.Models;
using MovieLibrary.Core.Store;
using MovieLibrary.Enrich.Pipeline;
using MovieLibrary.Enrich.Emit;

namespace MovieLibrary.Core.Tests;

public class CatalogWriterTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "ml-out-" + Guid.NewGuid());
    public void Dispose() { if (Directory.Exists(_dir)) Directory.Delete(_dir, true); }

    private static MovieRecord Movie(int id, string title) =>
        new(id, $"{id}-117", title, 1979, 117, "/p.jpg", null, [], "Sci-Fi & Fantasy", 8.1, ["Ridley Scott"],
            "overview", null, [], null, null, 0.95);

    private static ShowRecord Show(string title, string slug) =>
        new(456, title, slug, null, 2001, "Drama",
            [new SeasonRecord(1, 1, 2, [new EpisodeRecord(1, "Pilot", true, null, 44, null, null)])],
            1, 2, 1.0);

    private static CatalogMeta Meta() =>
        new("2026-10-23T00:00:00Z", 1, 1, 2, new() { ["878"] = "Science Fiction" },
            "This website uses TMDB and the TMDB APIs but is not endorsed, certified, or otherwise approved by TMDB.",
            []);

    [Fact]
    public async Task WritesTheFourArtefactsAtTheirSpecifiedPaths()
    {
        await new CatalogWriter(_dir).WriteAsync([Movie(348, "Alien")], [Show("Alias", "alias")],
                                                 Meta(), CancellationToken.None);

        Assert.True(File.Exists(Path.Combine(_dir, "movies.json")));
        Assert.True(File.Exists(Path.Combine(_dir, "shows.json")));
        Assert.True(File.Exists(Path.Combine(_dir, "meta.json")));
        Assert.True(File.Exists(Path.Combine(_dir, "tv", "alias.json")));
    }

    [Fact]
    public async Task ShowsIndexExcludesEpisodesToStaySmall()
    {
        await new CatalogWriter(_dir).WriteAsync([], [Show("Alias", "alias")], Meta(), CancellationToken.None);

        var json = await File.ReadAllTextAsync(Path.Combine(_dir, "shows.json"));
        Assert.DoesNotContain("Pilot", json);     // episodes live only in tv/{slug}.json
        Assert.Contains("\"ownedEpisodes\":1", json);
    }

    /// <summary>
    /// The sort title reaches the WALL's index and not only the per-series file.
    /// </summary>
    /// <remarks>
    /// <b>The series wall sorts, so it needs the field the sort reads.</b> <c>ShowRecord.Srt</c> has
    /// always been derived -- one leading English article dropped, or whatever <c>titles.sort</c> in the
    /// record store says -- and used to be written only into <c>tv/{slug}.json</c>, which the wall never
    /// opens. Without it in <c>shows.json</c> the series wall would file "The Bureau" under T while the
    /// movies wall files "The Empire Strikes Back" under E: one library sorting two ways. Null stays
    /// absent, so the rows whose sort title IS their display title carry no such field.
    /// </remarks>
    [Fact]
    public async Task ShowsIndexCarriesTheSortTitleWhenThereIsOneAndOmitsItOtherwise()
    {
        var sorted = Show("The Bureau", "the-bureau") with { Srt = "Bureau" };

        await new CatalogWriter(_dir).WriteAsync(
            [], [sorted, Show("Alias", "alias")], Meta(), CancellationToken.None);

        var json = await File.ReadAllTextAsync(Path.Combine(_dir, "shows.json"));

        Assert.Contains("\"srt\":\"Bureau\"", json);
        Assert.Single(Regex.Matches(json, "\"srt\""));   // and the row whose sort title IS its title has none
    }

    /// <remarks>
    /// <c>ex</c> is the owner's own columns for one episode, and it is OMITTED when there are none: an
    /// empty object on every episode in the library would add megabytes to a catalogue the browser
    /// downloads.
    /// </remarks>
    [Fact]
    public async Task AnEpisodesOwnFieldsAreWrittenAndAnEpisodeWithNoneCarriesNoSuchMember()
    {
        var show = Show("Alias", "alias") with
        {
            Seasons = [new SeasonRecord(1, 1, 2,
                [new EpisodeRecord(1, "Pilot", true, null, 44, null, null,
                                   new Dictionary<string, string> { ["Disc"] = "2" }),
                 new EpisodeRecord(2, "Truth Be Told", false, null, null, null, null)])],
        };

        await new CatalogWriter(_dir).WriteAsync([], [show], Meta(), CancellationToken.None);

        var json = await File.ReadAllTextAsync(Path.Combine(_dir, "tv", "alias.json"));

        Assert.Contains("\"ex\":{\"Disc\":\"2\"}", json, StringComparison.Ordinal);

        // AND EXACTLY ONE OF THEM. The series itself carries no extras here and neither does the second
        // episode, so a writer that emitted the member for a null map would be two more matches.
        Assert.Single(Regex.Matches(json, "\"ex\""));
    }

    /// <remarks>
    /// <c>CertChecked</c> is bool? and its only legal values are null and true. The writer serializes with
    /// <c>JsonIgnoreCondition.WhenWritingNull</c>, so a plain bool would write <c>"certChecked":false</c> on
    /// all ~1,600 published records -- about 32KB downloaded by every visitor to say nothing. This drives
    /// the REAL writer: a private copy of its options would test the copy, and stay green when the real
    /// ones changed. All three record types are covered, which means both files that hold them: movies.json
    /// holds <see cref="MovieRecord"/>, shows.json holds <see cref="ShowSummary"/> and tv/{slug}.json holds
    /// <see cref="ShowRecord"/>. The member NAMES are asserted, quotes and colon included, so a fixture
    /// title that happened to contain "cert" could not fail it.
    /// </remarks>
    [Fact]
    public async Task ARecordNobodyHasCheckedWritesNoCertificationMembersInAnyFile()
    {
        // These two `with`s change nothing at runtime, since null is the default. They are a compile-time
        // guard that CertChecked is nullable and that both members exist on the records.
        var film = Movie(348, "Alien") with { Cert = null, CertChecked = null };
        var show = Show("Alias", "alias") with { Cert = null, CertChecked = null };

        await new CatalogWriter(_dir).WriteAsync([film], [show], Meta(), CancellationToken.None);

        foreach (var file in new[] { "movies.json", "shows.json", Path.Combine("tv", "alias.json") })
        {
            var json = await File.ReadAllTextAsync(Path.Combine(_dir, file));

            Assert.DoesNotContain("\"cert\":", json);
            Assert.DoesNotContain("\"certChecked\":", json);
        }
    }

    // The same payload rule as CertChecked above, for SrtOwn: null or true, never false.
    [Fact]
    public async Task AFilmWhoseSortTitleWasDerivedWritesNoProvenanceMember()
    {
        var row = new SheetRow("The Fargo Story", "1:38:00", "Joel Coen", "", "Thriller", "");
        var pipeline = TestPipeline.ThatFailsIfSearched(275);
        var result = await pipeline.RunAsync(
            [row], TestStore.Films((row, [new RecordOverride(TmdbId: 275)])), CancellationToken.None);

        await new CatalogWriter(_dir).WriteAsync(result.Records, [], Meta(), CancellationToken.None);

        var json = await File.ReadAllTextAsync(Path.Combine(_dir, "movies.json"));
        Assert.Contains("\"srt\":\"Fargo Story\"", json);
        Assert.DoesNotContain("\"srtOwn\":", json);
    }

    /// <remarks>
    /// <b>THE POSITIVE CASE FOR THE TWO MEMBERS THIS BRANCH ADDED, and the absence test above is precisely why
    /// it has to exist</b> -- the reason
    /// <see cref="ACertificationThatExistsIsWrittenUnderItsCamelCaseNames"/> gives for <c>certChecked</c>:
    /// a member wrongly ignored outright passes every absence test there is. Before this, nothing in the
    /// repository read real written JSON for either one.
    /// <para>
    /// <b>WHAT THE MUTATIONS PRINTED, measured on 2026-12-24 against the tests as they stood WITHOUT this
    /// one.</b> <c>[JsonIgnore]</c> on <c>MovieRecord.Fr</c> failed 5 of Core's 1,772, and a
    /// <c>[JsonPropertyName("franchise")]</c> rename failed the SAME 5 -- every one of them in
    /// <c>FixtureGeneratorGoldenTests</c>, every one as "Assert.Equal() Failure: Strings differ". So the
    /// review that asked for this test was wrong to say nothing caught either, and what is true instead is
    /// subtler and worth the words. That golden hash covers <c>JsonSerializer.Serialize</c> under DEFAULT
    /// options, where this member is PascalCase and, in that generator's input, always NULL -- so it moves
    /// for any attribute at all while saying nothing about the camelCase bytes the writer publishes, it
    /// fails as a digest mismatch no reader can diagnose, and its own file documents how to re-derive the
    /// golden, which is exactly what a deliberate rename would do before shipping. With this test and
    /// <c>CatalogWriterGapTests</c>' fixture in place the same two mutations fail by NAME and print the
    /// wrong wire name beside the right one. Those counts are of a suite that grows, and nothing asserts
    /// them.
    /// </para>
    /// <para>
    /// The names are asserted as BYTES, quotes and colon included, and that is what makes a rename fail: a
    /// test that read the values back through <see cref="MovieRecord"/> would round-trip a wrong name happily,
    /// since producer and consumer share the type -- and so would the browser gate, whose harness serialises
    /// this same record and would therefore spell the member wrong in step with the app.
    /// <c>srtOwn</c> is asserted as <c>true</c> rather than merely
    /// present, because null and true are its only legal values. <c>srt</c> is in here too: it is the member
    /// <c>srtOwn</c> is about, and the pair is what a film page does a presence test on.
    /// </para>
    /// <para>
    /// The franchise fixture is a string that appears nowhere else on the record, so it cannot be satisfied by
    /// <c>col</c> -- TMDB's collection, a different member with a different author.
    /// </para>
    /// </remarks>
    [Fact]
    public async Task AFranchiseAndATypedSortTitleAreWrittenUnderTheirCamelCaseNames()
    {
        var film = Movie(348, "Alien") with { Srt = "Alien 1979", Fr = "Nostromo Saga", SrtOwn = true };

        await new CatalogWriter(_dir).WriteAsync([film], [], Meta(), CancellationToken.None);

        var json = await File.ReadAllTextAsync(Path.Combine(_dir, "movies.json"));

        Assert.Contains("\"fr\":\"Nostromo Saga\"", json);
        Assert.Contains("\"srt\":\"Alien 1979\"", json);
        Assert.Contains("\"srtOwn\":true", json);
    }

    /// <remarks>
    /// The POSITIVE case: a certification that exists is written, under its camelCase names. Without this,
    /// a member wrongly ignored outright would pass the absence test above. Checked-and-none is covered
    /// too: it writes <c>certChecked</c> alone, and that lone member is the whole record of "TMDB has none".
    /// shows.json is asserted too: <c>CatalogWriter</c> copies the pair from the record onto its
    /// <see cref="ShowSummary"/>, and without this a summary whose members were dropped would pass every test
    /// while the series wall read as never-checked for every series.
    /// </remarks>
    [Fact]
    public async Task ACertificationThatExistsIsWrittenUnderItsCamelCaseNames()
    {
        var rated = Movie(348, "Alien") with { Cert = "R", CertChecked = true };
        var none = Movie(349, "Unrated") with { CertChecked = true };
        var show = Show("Alias", "alias") with { Cert = "TV-14", CertChecked = true };

        await new CatalogWriter(_dir).WriteAsync([rated, none], [show], Meta(), CancellationToken.None);

        var movies = await File.ReadAllTextAsync(Path.Combine(_dir, "movies.json"));
        var tv = await File.ReadAllTextAsync(Path.Combine(_dir, "tv", "alias.json"));
        var shows = await File.ReadAllTextAsync(Path.Combine(_dir, "shows.json"));

        // Assert.True with a message, because Assert.Contains would print the whole file and never say which one.
        Assert.True(shows.Contains("\"cert\":\"TV-14\"", StringComparison.Ordinal), "shows.json has no \"cert\":\"TV-14\" in it: " + shows);
        Assert.True(shows.Contains("\"certChecked\":true", StringComparison.Ordinal), "shows.json has no \"certChecked\":true in it: " + shows);
        Assert.Contains("\"cert\":\"R\"", movies);
        Assert.Single(Regex.Matches(movies, "\"cert\":"));              // the checked-none film writes no token
        Assert.Equal(2, Regex.Matches(movies, "\"certChecked\":true").Count);
        Assert.Contains("\"cert\":\"TV-14\"", tv);
        Assert.Contains("\"certChecked\":true", tv);
    }

    /// <remarks>
    /// <b>A token in neither vocabulary is published exactly as TMDB sent it.</b> Every other fixture here is on-scale,
    /// so a writer that upper-cased, mapped or dropped an unfamiliar token would pass them all.
    /// </remarks>
    [Fact]
    public async Task AnOffScaleCertificationIsWrittenExactlyAsStored()
    {
        var film = Movie(350, "Odd") with { Cert = "M/PG", CertChecked = true };
        var show = Show("Alias", "alias") with { Cert = "tv-ma", CertChecked = true };

        await new CatalogWriter(_dir).WriteAsync([film], [show], Meta(), CancellationToken.None);

        var movies = await File.ReadAllTextAsync(Path.Combine(_dir, "movies.json"));
        var shows = await File.ReadAllTextAsync(Path.Combine(_dir, "shows.json"));
        var tv = await File.ReadAllTextAsync(Path.Combine(_dir, "tv", "alias.json"));

        Assert.True(movies.Contains("\"cert\":\"M/PG\"", StringComparison.Ordinal), "movies.json has no \"cert\":\"M/PG\" in it: " + movies);
        Assert.True(shows.Contains("\"cert\":\"tv-ma\"", StringComparison.Ordinal), "shows.json has no \"cert\":\"tv-ma\" in it: " + shows);
        Assert.True(tv.Contains("\"cert\":\"tv-ma\"", StringComparison.Ordinal), "tv/alias.json has no \"cert\":\"tv-ma\" in it: " + tv);
    }

    [Fact]
    public async Task PerShowFileCarriesEveryEpisodeIncludingUnowned()
    {
        await new CatalogWriter(_dir).WriteAsync([], [Show("Alias", "alias")], Meta(), CancellationToken.None);

        var json = await File.ReadAllTextAsync(Path.Combine(_dir, "tv", "alias.json"));
        Assert.Contains("Pilot", json);
        Assert.Contains("\"total\":2", json);
    }

    [Fact]
    public async Task MetaCarriesTheExactAttributionSentence()
    {
        await new CatalogWriter(_dir).WriteAsync([], [], Meta(), CancellationToken.None);

        using var doc = JsonDocument.Parse(await File.ReadAllTextAsync(Path.Combine(_dir, "meta.json")));
        Assert.Equal(
            "This website uses TMDB and the TMDB APIs but is not endorsed, certified, or otherwise approved by TMDB.",
            doc.RootElement.GetProperty("attribution").GetString());
    }

    [Fact]
    public async Task OutputIsMinifiedNotIndented()
    {
        await new CatalogWriter(_dir).WriteAsync([Movie(348, "Alien")], [], Meta(), CancellationToken.None);

        var json = await File.ReadAllTextAsync(Path.Combine(_dir, "movies.json"));
        Assert.DoesNotContain("\n  ", json);
    }

    // ---- Orphan pruning. Every test here works in its own temp _dir, never under src/. ----

    private string TvFile(string name) => Path.Combine(_dir, "tv", name);

    private void PlantTv(string name, string content = "{\"stale\":true}")
    {
        Directory.CreateDirectory(Path.Combine(_dir, "tv"));
        File.WriteAllText(TvFile(name), content);
    }

    [Fact]
    public async Task AnOrphanSeriesFileIsDeleted()
    {
        PlantTv("wonderfalls.json");

        await new CatalogWriter(_dir).WriteAsync([], [Show("Fringe", "fringe")], Meta(), default);

        Assert.True(File.Exists(TvFile("fringe.json")));
        Assert.False(File.Exists(TvFile("wonderfalls.json")));
    }

    [Fact]
    public async Task PrunedNamesWhatItDeletedAndNothingElse()
    {
        // The report line in Task 7 is drawn from this, so an empty list on a clean run is part of the contract:
        // a healthy run must stay quiet.
        PlantTv("wonderfalls.json");
        var writer = new CatalogWriter(_dir);
        Assert.Empty(writer.Pruned);   // before any write

        await writer.WriteAsync([], [Show("Fringe", "fringe")], Meta(), default);
        Assert.Equal(["tv/wonderfalls.json"], writer.Pruned);

        var quiet = new CatalogWriter(_dir);
        await quiet.WriteAsync([], [Show("Fringe", "fringe")], Meta(), default);
        Assert.Empty(quiet.Pruned);    // nothing left to delete: a healthy run reports nothing
    }

    [Fact]
    public async Task APruneNeverTouchesAFileOutsideTheTvFolderOrAFileItDidNotRecognise()
    {
        // The scoping, with a real library published: only *.json, only directly under tv/. Everything else in
        // the folder is some other tool's or the owner's, and the prune owns one folder and one extension.
        PlantTv("wonderfalls.json");
        PlantTv("README.md", "notes");
        PlantTv("fringe.json.bak", "backup");
        Directory.CreateDirectory(Path.Combine(_dir, "tv", "nested"));
        File.WriteAllText(Path.Combine(_dir, "tv", "nested", "deep.json"), "{}");
        File.WriteAllText(Path.Combine(_dir, "unrelated.json"), "{}");
        var writer = new CatalogWriter(_dir);

        await writer.WriteAsync([Movie(348, "Alien")], [Show("Fringe", "fringe")], Meta(), default);

        Assert.True(File.Exists(TvFile("fringe.json")));                  // published this run
        Assert.False(File.Exists(TvFile("wonderfalls.json")));            // the one orphan
        Assert.Equal(["tv/wonderfalls.json"], writer.Pruned);
        Assert.True(File.Exists(TvFile("README.md")));                    // not *.json
        Assert.True(File.Exists(TvFile("fringe.json.bak")));              // not *.json
        Assert.True(File.Exists(Path.Combine(_dir, "tv", "nested", "deep.json")));   // not recursive
        Assert.True(File.Exists(Path.Combine(_dir, "unrelated.json")));   // outside tv/
    }

    [Fact]
    public async Task ARunThatPublishesNoSeriesAtAllPrunesNothing()
    {
        // The catastrophic shape, and the reason the prune cannot be keyed to the slugs alone: with no slugs the
        // keep set is empty, so EVERY file here is an orphan and a library of 124 series would be deleted in one
        // run. EnrichRun refuses a Movies tab with no rows and has no equivalent for shows, so a renamed or
        // unshared Shows tab reaches the writer as a perfectly valid library with no television in it.
        PlantTv("fringe.json");
        PlantTv("wonderfalls.json");
        var writer = new CatalogWriter(_dir);

        await writer.WriteAsync([Movie(348, "Alien")], [], Meta(), default);

        Assert.True(File.Exists(TvFile("fringe.json")));
        Assert.True(File.Exists(TvFile("wonderfalls.json")));
        Assert.Empty(writer.Pruned);

        // And it SAYS so. Pruned alone cannot tell "nothing to prune" from "declined to prune 124 files",
        // and the job summary is drawn from these two lists.
        Assert.Equal(["tv/fringe.json", "tv/wonderfalls.json"], writer.NotPruned.Order(StringComparer.Ordinal));

        // And the films DID publish: this is a guard on the prune, not a refusal of the run. A writer that threw
        // or returned early would pass the three assertions above for the wrong reason.
        Assert.True(File.Exists(Path.Combine(_dir, "movies.json")));
        Assert.Contains("Alien", await File.ReadAllTextAsync(Path.Combine(_dir, "movies.json")));
    }

    [Fact]
    public async Task ARunWhoseSeriesCountCollapsedShortOfZeroPrunesNothingAndSaysWhy()
    {
        // The shape the zero check cannot see, and the one this guard exists for: a Shows tab that exported
        // partly, or was read while it was being written, arrives with a FEW rows and not with none. Four files
        // from the last build against one arriving series -- the keep set holds one name, so the other three
        // would be deleted in a single run.
        PlantTv("fringe.json");
        PlantTv("wonderfalls.json");
        PlantTv("firefly.json");
        PlantTv("carnivale.json");
        var writer = new CatalogWriter(_dir);

        await writer.WriteAsync([Movie(348, "Alien")], [Show("Fringe", "fringe")], Meta(), default);

        Assert.Empty(writer.Pruned);
        Assert.True(File.Exists(TvFile("wonderfalls.json")));
        Assert.True(File.Exists(TvFile("firefly.json")));
        Assert.True(File.Exists(TvFile("carnivale.json")));

        // And every kept file carries the reason. JobReport prints Stale verbatim, so without it this run reads
        // in the report exactly like four files a held handle refused to delete.
        Assert.Equal(4, writer.NotPruned.Count);
        Assert.All(writer.NotPruned, line =>
            Assert.Contains("1 series published where the last build had 4", line, StringComparison.Ordinal));

        // The series that DID arrive is published over its planted file, and so are the films: this is a guard
        // on the prune, not a refusal of the run.
        Assert.Contains("Fringe", await File.ReadAllTextAsync(TvFile("fringe.json")));
        Assert.Contains("Alien", await File.ReadAllTextAsync(Path.Combine(_dir, "movies.json")));
    }

    [Fact]
    public async Task AnOrdinaryShrinkStillPrunesItsOrphan()
    {
        // The guard must not stop the thing the prune is for. Four files, three series arriving: one orphan,
        // far inside the floor, so it goes. Without this a guard that refused EVERY prune would satisfy the
        // collapse test above and nothing would notice.
        PlantTv("fringe.json");
        PlantTv("wonderfalls.json");
        PlantTv("firefly.json");
        PlantTv("carnivale.json");
        var writer = new CatalogWriter(_dir);

        await writer.WriteAsync(
            [Movie(348, "Alien")],
            [Show("Fringe", "fringe"), Show("Wonderfalls", "wonderfalls"), Show("Firefly", "firefly")],
            Meta(), default);

        Assert.Equal(["tv/carnivale.json"], writer.Pruned);
        Assert.Empty(writer.NotPruned);
        Assert.False(File.Exists(TvFile("carnivale.json")));
    }

    [Fact]
    public async Task ExactlyHalfIsNotACollapseAndStillPrunes()
    {
        // The comparison is "fewer than half", not "half or fewer", and nothing else in this suite tells those
        // two apart: at two series against four files a <= would refuse this prune while every assertion in the
        // collapse test above still passed.
        PlantTv("fringe.json");
        PlantTv("wonderfalls.json");
        PlantTv("firefly.json");
        PlantTv("carnivale.json");
        var writer = new CatalogWriter(_dir);

        await writer.WriteAsync(
            [Movie(348, "Alien")],
            [Show("Fringe", "fringe"), Show("Wonderfalls", "wonderfalls")],
            Meta(), default);

        Assert.Equal(["tv/carnivale.json", "tv/firefly.json"], writer.Pruned.Order(StringComparer.Ordinal));
        Assert.Empty(writer.NotPruned);
    }

    [Fact]
    public async Task APruneThatCannotListTheFolderIsReportedAsNotPrunedAndNotAsAPartialPublish()
    {
        // meta.json is staged and moved last, so by the time it lands every file this run publishes is in place.
        // Removing tv/ right after that move makes the prune's own directory listing throw, the one call in it
        // that is not guarded per file. MovesBegan is already true by then, which is what turned that throw
        // into "the catalog may be only partly published" when the catalog was in fact complete.
        PlantTv("wonderfalls.json");
        var writer = new CatalogWriter(_dir, (temp, final) =>
        {
            File.Move(temp, final, overwrite: true);
            if (Path.GetFileName(final) == "meta.json") Directory.Delete(Path.Combine(_dir, "tv"), true);
        }, TimeSpan.Zero);

        await writer.WriteAsync([Movie(348, "Alien")], [Show("Fringe", "fringe")], Meta(), default);   // must not throw

        Assert.True(writer.MovesBegan);
        Assert.Empty(writer.Pruned);
        var left = Assert.Single(writer.NotPruned);
        Assert.StartsWith("tv/", left, StringComparison.Ordinal);
        Assert.True(File.Exists(Path.Combine(_dir, "movies.json")));   // the films did publish
    }

    [Fact]
    public async Task APublishedSlugIsKeptWhateverItsCase()
    {
        // ONLY DISCRIMINATING ON A CASE-SENSITIVE FILE SYSTEM, which is CI (ubuntu-latest) and not the owner's
        // Windows. MEASURED: swapping the keep set's comparer to Ordinal leaves all 78 test cases across the
        // four CatalogWriter files green on this box -- counted 2026-12-22, where the figure read 74 before
        // that and matched no grouping of these files at any commit. Re-count rather than trusting it. Green
        // because on NTFS the planted Fringe.json and the published fringe.json are ONE file and the move
        // adopts the new case, so the enumerated name matches either comparer. On Linux they are two files and
        // the Ordinal mutation deletes the one this run published - which is what this pins, there.
        PlantTv("Fringe.json");

        var writer = new CatalogWriter(_dir);
        await writer.WriteAsync([], [Show("Fringe", "fringe")], Meta(), default);

        Assert.Empty(writer.Pruned);
        Assert.Empty(writer.NotPruned);
        Assert.True(File.Exists(TvFile("fringe.json")));   // the published file, whatever case it ended up in
    }
}
