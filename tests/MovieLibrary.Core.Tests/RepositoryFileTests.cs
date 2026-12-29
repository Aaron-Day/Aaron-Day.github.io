using System.Globalization;
using MovieLibrary.Core.Store;
using MovieLibrary.Enrich.Config;

namespace MovieLibrary.Core.Tests;

/// <summary>
/// Hand-maintained files that nothing else in the build reads: the Actions workflows, which only GitHub ever
/// executes, <c>.env.example</c>, which only a person ever reads, and <c>record-store.example.json</c>, which only
/// a person ever edits. All of them describe how this tool is run, and all of them can
/// go stale without a single test noticing - which is how the workflow came to float on mutable tags and the example
/// file came to offer a setting that now exits 1.
/// </summary>
public class RepositoryFileTests
{
    /// <summary>The repository root, found by walking up to the solution file rather than guessing a depth.</summary>
    /// <remarks>
    /// Internal rather than private because a second test class needs the same walk, and two copies of it are
    /// two things to fix the day the layout changes. <c>GameHandleTests</c> reads the published games file
    /// through it.
    /// </remarks>
    internal static string RepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "MovieLibrary.slnx")))
            dir = dir.Parent;

        Assert.NotNull(dir);   // the test is worthless if it silently cannot find the repo
        return dir.FullName;
    }

    /// <summary>
    /// Every workflow in <c>.github/workflows</c>, found by glob and not by name.
    /// </summary>
    /// <remarks>
    /// This used to read <c>main.yml</c> alone, and it was the only workflow there was. The accessibility gate added
    /// <c>a11y.yml</c>, which would have been pinned by nothing: the rule would have read as covering the
    /// repository's workflows while covering one of them - the same shape of defect as a contract whose subject
    /// set has quietly emptied, reached by the other direction. A glob plus the floor below means a new
    /// workflow is covered the moment it lands.
    /// </remarks>
    private static string[] WorkflowFiles()
    {
        var folder = Path.Combine(RepoRoot(), ".github", "workflows");
        var files = Directory.GetFiles(folder, "*.yml").Concat(Directory.GetFiles(folder, "*.yaml"))
            .OrderBy(f => f, StringComparer.Ordinal)
            .ToArray();

        Assert.True(files.Length >= 2,
            $"Found {files.Length} workflow file(s) in {folder}. This repository has at least two - the deploy "
            + "in main.yml and the accessibility gate in a11y.yml - so fewer means the glob stopped finding "
            + "them and every assertion below would pass over nothing.");

        return files;
    }

    private static string[] UsesLines()
    {
        var lines = WorkflowFiles()
            .SelectMany(file => File.ReadAllText(file).ReplaceLineEndings().Split(Environment.NewLine)
                .Select(l => l.Trim())
                .Where(l => l.StartsWith("- uses:", StringComparison.Ordinal)
                            || l.StartsWith("uses:", StringComparison.Ordinal)))
            .ToArray();

        Assert.NotEmpty(lines);   // read from the files, so a renamed workflow fails here rather than passing vacuously
        return lines;
    }

    /// <summary>
    /// The accessibility gate names no secret. It is a browser gate on a public repository, and the whole
    /// reason it is a separate workflow is that the deploy job holds the TMDB secret and this one must not.
    /// A secret reference appearing here would undo the separation silently.
    /// </summary>
    /// <remarks>
    /// <b>Full-line comments are stripped first, and only full-line ones.</b> The gate's own comments explain
    /// at length which secret it must not hold, so a plain substring scan over the whole file fails on the
    /// documentation rather than on a reference - the same trap SourceContractTests works around by not
    /// spelling the name it scans for. A line whose first non-blank character is <c>#</c> cannot carry a
    /// usable secret reference, so dropping those loses nothing; an INLINE comment is deliberately not
    /// stripped, because in <c>run: echo "${{ secrets.X }}" # note</c> the reference sits before the
    /// <c>#</c> and truncating there would hide it. The floor below is what proves the strip left a file.
    /// </remarks>
    [Fact]
    public void TheAccessibilityGateReferencesNoSecret()
    {
        var path = Path.Combine(RepoRoot(), ".github", "workflows", "a11y.yml");
        var yaml = string.Join(Environment.NewLine,
            File.ReadAllText(path).ReplaceLineEndings().Split(Environment.NewLine)
                .Where(l => !l.TrimStart().StartsWith('#')));

        Assert.Contains("dotnet test tests/MovieLibrary.Web.A11y", yaml, StringComparison.Ordinal);

        Assert.DoesNotContain("TMDB_TOKEN", yaml, StringComparison.Ordinal);
        Assert.DoesNotContain("secrets.", yaml, StringComparison.Ordinal);
    }

    /// <summary>
    /// Every third-party action in every workflow is pinned to a full commit SHA. This repository is public and the deploy job holds
    /// <c>contents: write</c> with the TMDB secret in scope, so a <c>vN</c> tag - which the action's owner, or anyone
    /// who takes over the account, can repoint at any moment - is unreviewed code with write access to master and to
    /// gh-pages on the next push. A SHA cannot be repointed.
    /// </summary>
    [Fact]
    public void EveryActionTheWorkflowUsesIsPinnedToACommitSha()
    {
        Assert.All(UsesLines(), line =>
        {
            var reference = line.Split("uses:", 2)[1].Split('#')[0].Trim();
            var at = reference.Split('@');

            Assert.Equal(2, at.Length);
            Assert.Matches("^[0-9a-f]{40}$", at[1]);
        });
    }

    /// <summary>
    /// A bare SHA says nothing about what it is, so nobody can tell whether it is a year out of date. The trailing
    /// comment carries the version the SHA was the tip of, and the two are bumped together.
    /// </summary>
    [Fact]
    public void EveryPinSaysWhichVersionTheShaWas()
        => Assert.All(UsesLines(), line => Assert.Matches(@"uses: \S+@[0-9a-f]{40} # v\d+\.\d+\.\d+$", line));

    /// <summary>
    /// <c>.env.example</c> is where a local run learns about the request budget, and the only place that explains it.
    /// It offered <c>FORCE_REFRESH</c> with no mention that the tool now refuses it unless the budget is unlimited, so
    /// copying the file and uncommenting that one line exits 1 before anything is fetched; and it never named
    /// <c>MAX_REQUESTS_PER_RUN</c> at all, although every local run silently defaults to 40 of 9,500 requests.
    /// </summary>
    [Fact]
    public void TheExampleEnvFileNamesTheBudgetAndWhatForceRefreshNeedsWithIt()
    {
        var text = File.ReadAllText(Path.Combine(RepoRoot(), ".env.example"));

        Assert.Contains("MAX_REQUESTS_PER_RUN", text);
        Assert.Contains("FORCE_REFRESH=false", text);

        // The refusal is about the PAIR, so the force-refresh advice has to carry the budget with it.
        Assert.Contains("REQUIRES MAX_REQUESTS_PER_RUN=0", text);
    }

    /// <summary>The backfill is a mode the owner runs by hand, and this file is the only place that says how.</summary>
    [Fact]
    public void TheExampleEnvFileDocumentsTheBackfillAndItsBudget()
    {
        var text = File.ReadAllText(Path.Combine(RepoRoot(), ".env.example"));

        Assert.Contains("BACKFILL_RATINGS=false", text);
        Assert.Contains("--backfill-ratings", text);

        // The budget advice in the BACKFILL paragraph: "MAX_REQUESTS_PER_RUN=0" alone is already satisfied by the
        // force-refresh paragraph the test above asserts, so the phrase is the one only this paragraph holds.
        Assert.Contains("MAX_REQUESTS_PER_RUN=0 or --max-requests 0", text);
        Assert.Contains("RESUMABLE", text);
    }

    /// <summary>
    /// <c>record-store.example.json</c> is where <see cref="RecordStoreReader"/>'s parse failure sends a
    /// hand-editor, and the only written-down copy of the store's format that is actually in the repository.
    /// </summary>
    /// <remarks>
    /// <b>Why a tracked example and not the spec.</b> The message used to name
    /// <c>docs/superpowers/specs/2026-11-16-record-store-design.md</c>, and <c>docs/</c> is gitignored
    /// (<c>.gitignore:465</c>), so on any clone it cited a document that is not there - worse than citing
    /// nothing. This file is committed, which is also what makes this test meaningful on a clone: the earlier
    /// test that read the spec had to be dropped because it would pass here and fail everywhere else.
    /// <para>
    /// <b>Parsed through the real reader, not eyeballed.</b> The example is hand-authored and nothing in the
    /// build loads it, so nothing else can notice it going stale into a shape the reader refuses - which is
    /// exactly what happened to the spec's own section 5.2 example, which showed <c>tmdbId</c> and
    /// <c>candidates</c> in one record. Anybody copying it got a rejection.
    /// </para>
    /// <para>
    /// The exact counts below are the non-vacuity guard this project's <c>Assert.NotEmpty</c>-before-
    /// <c>Assert.All</c> rule asks for, and they are stronger than it: a file that parsed into an empty store
    /// fails on the count rather than passing over nothing.
    /// </para>
    /// </remarks>
    [Fact]
    public void TheExampleRecordStoreIsInTheRepositoryAndTheReaderAcceptsIt()
    {
        var path = Path.Combine(RepoRoot(), RecordStoreReader.ExampleFileName);

        Assert.True(File.Exists(path),
            path + " is missing. RecordStoreReader's parse failure names it as where the format is written "
            + "down, so a clone without it sends its reader to a file that is not there - which is the exact "
            + "defect this file was added to fix.");

        var text = File.ReadAllText(path);

        // Throws RecordStoreException on anything the reader would refuse, which is the whole point.
        var store = RecordStoreReader.Read(text, RecordStoreReader.ExampleFileName);

        // ASSERTED AGAINST THE FILE'S OWN TEXT, and not against store.Version. The reader UPGRADES an older
        // version in place, so the parsed value is CurrentVersion whatever the file says -- an assertion on it
        // is one no edit to this file can fail, and this example's job is to show the CURRENT shape to someone
        // writing an entry by hand. It said "version": 1 for the whole of version 2's existence until this
        // assertion was written.
        Assert.Contains(
            "\"version\": " + RecordStore.CurrentVersion.ToString(CultureInfo.InvariantCulture), text,
            StringComparison.Ordinal);
        Assert.Equal(RecordStore.CurrentVersion, store.Version);
        Assert.Equal(3, store.Films.Count);

        // Named rather than merely counted, because a count can be met by three copies of one shape and the
        // example exists to show the shapes. One entry asserting an id with its titles and extras; one
        // offering candidates and no id; one expanding a single sheet row into three films.
        var asserted = Assert.Single(store.Films[0].Records);
        Assert.Equal(9000001, asserted.TmdbId);
        Assert.Equal("The Phantom Orchard", asserted.Titles!.Display);
        Assert.Equal("Phantom Orchard, The", asserted.Titles!.Sort);
        Assert.Equal("2019-03-14", Assert.Contains("Purchase Date", asserted.Extra!));

        // The example documents publishedKey on the ordinary case and on the bundle, which is where it matters
        // most. Named here so that dropping it from the file fails rather than passing quietly.
        Assert.Equal("9000001-112", asserted.PublishedKey);

        // The franchise, for the same reason and with more of it: it is the member version 6 added, it is the
        // newest line in the file, and TMDB supplies no part of it -- so the example is the only written-down
        // place a hand-editor can see where it goes. Everything else this test names was already named; this
        // one was not, and deleting the line from the file left every assertion here green.
        Assert.Equal("Phantom Orchard", asserted.Franchise);

        var ambiguous = Assert.Single(store.Films[1].Records);
        Assert.Null(ambiguous.TmdbId);
        Assert.Equal([9000002, 9000003], ambiguous.Candidates!);

        var expanded = store.Films[2].Records;
        Assert.Equal(3, expanded.Count);
        Assert.All(expanded, r => Assert.NotNull(r.Runtime));
        Assert.Equal(3, expanded.Select(r => (r.TmdbId, r.Runtime)).Distinct().Count());
        Assert.Equal("9000004-95", expanded[0].PublishedKey);

        // The example hides ONE film of the bundle, which is the case the per-record granularity exists for:
        // the hidden record is hidden and its siblings are not. Named so that dropping the line fails.
        Assert.Equal([false, true, false], expanded.Select(r => r.Hidden).ToArray());

        var series = Assert.Single(store.Series).Record;
        Assert.Equal(9000007, series.TmdbId);
        Assert.Equal("Lanterns of Brackwater (2019)", series.Titles!.Display);

        // The reader's shape error points a hand-editor here for the "episodes" list, so the example has to
        // carry one of each kind: a placement that overwrites nothing, and an overwrite with its evidence.
        var episodes = Assert.Single(store.Series).Episodes;
        Assert.Equal(2, episodes.Count);
        Assert.Equal("Lanterns of Brackwater - The Flood", episodes[0].Row);
        Assert.True(episodes[0].Owned);
        Assert.Null(episodes[0].Tmdb);
        Assert.Equal("The Long Tide", episodes[1].Title);
        Assert.Equal("Tide", episodes[1].Tmdb!.Title);

        // And the overwrite of a field TMDB gave NOTHING for, which is the commonest overwrite there is and
        // the one a hand-editor cannot write from the other half of the example: its evidence is a listing
        // rather than a value. Named so that dropping it from the file fails rather than passing quietly.
        Assert.Equal(["overview"], episodes[1].Tmdb!.GaveNothing!);
        Assert.NotNull(episodes[1].Overview);

        // The sheet echo is the one block that makes the file readable by a human, so an example without it
        // would be missing the part that is not about the reader at all.
        Assert.All(store.Films, f => Assert.False(string.IsNullOrWhiteSpace(f.Sheet.Title)));
    }

    /// <summary>
    /// Every argument the workflows hand the enrich tool is one the tool still recognizes. An unrecognized
    /// argument used to be ignored and is now fatal, which closed a way to spend the TMDB budget by typo and
    /// opened the one failure mode that costs more than that bug: a deploy that exits on an argument it used
    /// to tolerate. Nothing in the build reads these files, so nothing else can catch it.
    /// </summary>
    /// <remarks>
    /// <b>Only what follows a bare <c>--</c> reaches the tool.</b>
    /// <c>dotnet run --project X -c Release</c> passes no arguments at all, because <c>-c</c> is a
    /// <c>dotnet run</c> option. The floor is therefore on the INVOCATIONS and not on the arguments: today
    /// every invocation passes none, and "none" is exactly what the deploy needs
    /// <c>EnrichOptions.Load</c> to go on accepting. A run line that stopped being found fails here rather
    /// than passing over an empty set.
    /// </remarks>
    [Fact]
    public void EveryArgumentTheWorkflowsHandTheEnrichToolIsOneItStillRecognizes()
    {
        var invocations = WorkflowFiles()
            .SelectMany(file => File.ReadAllText(file).ReplaceLineEndings().Split(Environment.NewLine))
            .Select(line => line.Trim())
            .Where(line => !line.StartsWith('#')
                           && line.Contains("dotnet run", StringComparison.Ordinal)
                           && line.Contains("src/MovieLibrary.Enrich", StringComparison.Ordinal))
            .ToList();

        Assert.NotEmpty(invocations);

        Assert.All(invocations, line =>
        {
            var halves = line.Split(" -- ", 2);
            string[] args = halves.Length == 2 ? halves[1].Split(' ', StringSplitOptions.RemoveEmptyEntries) : [];

            // Throws ArgumentException on an argument Load does not recognize, which is the whole point.
            Assert.Equal(args.Contains("--fixtures"),
                         EnrichOptions.Load(args, new Dictionary<string, string>()).Fixtures);
        });
    }

    /// <summary>
    /// NO WORKFLOW COMMITS THE CATALOG BACK, and with the data folder tracked this is the rule that keeps
    /// it safe to track. The catalog has exactly one writer -- a local run of scripts/enrich-local.ps1,
    /// committed by hand -- and the deploy's own enrich step is a backstop whose output is published and
    /// then discarded with the runner. A second writer would mean a merge conflict on a 1.4 MB movies.json,
    /// which cannot be resolved by reading it.
    /// </summary>
    /// <remarks>
    /// <b>The wide forms are what this is really for.</b> While the folder was gitignored, a `git add -A`
    /// in a workflow swept up nothing; now it would commit the whole catalog on every deploy, silently
    /// and correctly as far as git is concerned. So the scan is for the shape of the add, not for the word
    /// "data": every add in every workflow must name its path after a `--` separator, which is also what
    /// stops a path that begins with a dash being read as an option.
    /// </remarks>
    [Fact]
    public void NoWorkflowAddsTheCatalogToACommit()
    {
        var adds = WorkflowFiles()
            .SelectMany(file => File.ReadAllText(file).ReplaceLineEndings().Split(Environment.NewLine)
                .Select(l => l.Trim())
                .Where(l => l.StartsWith("git add", StringComparison.Ordinal)))
            .ToArray();

        // The floor: the cache commit is the one add this repository has, so zero means the scan broke
        // rather than that the rule holds.
        Assert.NotEmpty(adds);

        Assert.All(adds, line =>
        {
            Assert.Contains(" -- ", line, StringComparison.Ordinal);

            var paths = line.Split(" -- ", 2)[1]
                .Split(' ', StringSplitOptions.RemoveEmptyEntries);

            Assert.NotEmpty(paths);
            Assert.All(paths, path =>
            {
                Assert.Equal("enrich-cache", path);
                Assert.DoesNotContain("wwwroot", path, StringComparison.Ordinal);
            });
        });
    }

    /// <summary>
    /// The script that IS the catalog's writer exists and is the one the documentation sends him to. A
    /// path in prose is the kind of thing that rots quietly: .gitignore, the deploy workflow and
    /// scripts/README.md all name this file, and none of them is executed by anything that would notice.
    /// </summary>
    [Fact]
    public void TheLocalEnrichScriptExistsWhereEverythingSaysItIs()
    {
        var root = RepoRoot();
        var script = Path.Combine(root, "scripts", "enrich-local.ps1");

        Assert.True(File.Exists(script), script + " is named by .gitignore, main.yml and scripts/README.md.");

        var text = File.ReadAllText(script);

        // It runs the real tool, and it never takes the token -- a command line is readable by every
        // process on the machine and is kept in the shell history.
        Assert.Contains("dotnet run --project src/MovieLibrary.Enrich", text, StringComparison.Ordinal);
        Assert.DoesNotContain("TMDB_TOKEN=", text, StringComparison.Ordinal);
        Assert.DoesNotContain("--token", text, StringComparison.Ordinal);

        foreach (var named in new[] { "scripts/enrich-local.ps1" })
        {
            Assert.Contains(named, File.ReadAllText(Path.Combine(root, ".gitignore")), StringComparison.Ordinal);
            Assert.Contains(named, File.ReadAllText(Path.Combine(root, ".github", "workflows", "main.yml")),
                            StringComparison.Ordinal);
        }
    }

    /// <summary>
    /// NO TEST READS THE REAL CATALOG, and this guard exists because tracking the data folder took away
    /// the thing that used to enforce it by accident. While it was gitignored, a test that read
    /// <c>src/MovieLibrary.Web/wwwroot/data/</c> found no file in CI and failed there loudly. Now the file
    /// IS in CI, so the same test would pass -- over the owner's own library -- and then go red the next
    /// time he buys a film. Rule T3 rules out the usual escape: there is no runtime skip on xunit 2.9.3.
    /// </summary>
    /// <remarks>
    /// <b>The pair on one line, not the path alone.</b> EnrichOptionsTests asserts that the output root IS
    /// that path, five times, and must go on doing so: naming a path is not reading it. What no test may do
    /// is hand the path to the file system, so the scan is for a line that carries both the path and a
    /// <c>File.</c> or <c>Directory.</c> call. <c>dev-data/</c> is in the same scan and is still gitignored,
    /// where the old accident still applies -- it is here so that tracking it later cannot reopen this.
    /// </remarks>
    [Fact]
    public void NoTestReadsTheOwnersOwnCatalog()
    {
        var tests = Directory
            .EnumerateFiles(Path.Combine(RepoRoot(), "tests"), "*.cs", SearchOption.AllDirectories)
            .Where(f => !f.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}",
                                    StringComparison.Ordinal))
            .ToArray();

        // The floor: this file is one of them, so a glob that found nothing fails here rather than passing.
        Assert.True(tests.Length > 20, $"Only {tests.Length} test sources found; the glob is wrong.");

        foreach (var file in tests)
        {
            var lines = File.ReadAllText(file).ReplaceLineEndings().Split(Environment.NewLine);
            for (var i = 0; i < lines.Length; i++)
            {
                var line = lines[i];
                if (line.TrimStart().StartsWith("///", StringComparison.Ordinal)) continue;

                var names = line.Contains("wwwroot/data", StringComparison.Ordinal)
                            || line.Contains("dev-data", StringComparison.Ordinal);

                var reads = line.Contains("File.", StringComparison.Ordinal)
                            || line.Contains("Directory.", StringComparison.Ordinal);

                Assert.False(names && reads,
                    $"{Path.GetFileName(file)}:{i + 1} reads the owner's own catalog: {line.Trim()}");
            }
        }
    }

    /// <summary>
    /// GITHUB'S OWN FUNCTION IS <c>cancelled()</c>, WITH TWO Ls, and there is no <c>canceled()</c> alias.
    /// This repository spells everything else the American way, which is exactly what makes this one
    /// dangerous: a find-and-replace over the tree takes it out silently, the YAML still parses, and the
    /// failure is an "Unrecognized function" raised by Actions on the deploy and nowhere else -- not in a
    /// build, not in a test run, not in the accessibility gate. It has happened once already.
    /// </summary>
    [Fact]
    public void NoWorkflowAmericanizesGitHubsOwnCancelledFunction()
    {
        var found = 0;

        foreach (var file in WorkflowFiles())
        {
            var text = File.ReadAllText(file);

            // "canceled(" is not a substring of "cancelled(", so this catches the Americanized spelling
            // alone -- including inside a comment, where a reader would copy it from.
            Assert.DoesNotContain("canceled(", text, StringComparison.OrdinalIgnoreCase);

            found += text.Split("cancelled()", StringSplitOptions.None).Length - 1;
        }

        // The floor. Without it this test passes on a workflow that stopped using the function at all, and
        // the next person to reintroduce it gets no warning.
        Assert.True(found > 0, "No workflow calls cancelled(); this guard is now vacuous.");
    }

    /// <summary>
    /// THE SHARED BUILD SETTINGS REACH EVERY PROJECT. The four settings every project needs -- the target
    /// framework, implicit usings, nullable and TreatWarningsAsErrors -- were written out in all seven
    /// project files, and seven copies of a setting are seven chances for one to drift. They live in one file
    /// now, and that trades the drift for a different failure: a project that stops being governed by it.
    /// </summary>
    /// <remarks>
    /// MSBuild imports the NEAREST Directory.Build.props walking up from a project and then STOPS, so
    /// tests/Directory.Build.props replaces the root file for all three test projects rather than adding to
    /// it, and the explicit import it carries is the only reason the root's settings reach them.
    /// <para>
    /// What each assertion below is worth, measured rather than assumed. The import is the one the BUILD
    /// already defends, both ways: delete it and TargetFramework goes empty (NETSDK1013); put TargetFramework
    /// back in this file to clear that and the next failure is implicit usings (hundreds of CS0246). There is
    /// no arrangement that loses the import quietly, so that assertion is kept for its failure message, which
    /// names the one line to restore instead of burying it under compiler output, and it claims nothing more.
    /// </para>
    /// <para>
    /// The rest is this rule's own work, because the build is happy either way and these are the silent ones:
    /// a setting dropped from the root file, where every project then compiles with warnings as warnings, and
    /// a project that sets TreatWarningsAsErrors false for itself. Both were mutated and both fail here.
    /// </para>
    /// </remarks>
    [Fact]
    public void TheSharedBuildSettingsGovernEveryProject()
    {
        var root = RepoRoot();
        var projects = Directory
            .EnumerateFiles(root, "*.csproj", SearchOption.AllDirectories)
            .Where(f => !f.Split(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)
                          .Any(s => s is "obj" or "bin"))
            .ToList();

        // T1: a scan that found no project would pass every assertion below. There are eight.
        Assert.True(projects.Count >= 8,
            $"This rule found {projects.Count} project file(s) under {root}. There are eight, four under "
            + "src, three under tests and one under tools. Fewer means the walk is not seeing the "
            + "repository.");

        var shared = File.ReadAllText(Path.Combine(root, "Directory.Build.props"));
        foreach (var setting in new[] { "TargetFramework", "ImplicitUsings", "Nullable", "TreatWarningsAsErrors" })
            Assert.Contains($"<{setting}>", shared, StringComparison.Ordinal);

        // The import, without which the test projects are governed by nothing. Matched on the function name
        // rather than on the whole line: the path expression may be spelled differently and still work, but
        // there is no reaching a file above without asking for one.
        var tests = File.ReadAllText(Path.Combine(root, "tests", "Directory.Build.props"));
        Assert.Contains("<Import", tests, StringComparison.Ordinal);
        Assert.Contains("GetPathOfFileAbove", tests, StringComparison.Ordinal);

        // And no project quietly opts out of the one that cannot be allowed to lapse. A project may override
        // a shared setting -- that is what makes sharing them safe -- but turning warnings back into warnings
        // means the next one goes unread.
        foreach (var project in projects)
            Assert.DoesNotContain("<TreatWarningsAsErrors>false<", File.ReadAllText(project), StringComparison.Ordinal);
    }

    /// <summary>
    /// THE WEB TEST STEP STAYS IN DEBUG. Three of that project's tests exist only in Debug, because the
    /// editor they cover is referenced from MovieLibrary.Web in Debug alone: the two EditorStatusRegionTests
    /// and RouteAnnouncerTests.TheEditorIsAnnouncedByTheNameOfItsHeadingCharacterForCharacter. Add
    /// <c>-c Release</c> to that command to match the Core one beside it and those three are not compiled:
    /// the suite still reports success, three tests lighter, and the only trace is a total nobody reads.
    /// </summary>
    /// <remarks>
    /// Core's own step DOES run Release, so that the publish step reuses its Release build rather than
    /// compiling Core twice, and Core has no conditional compilation, so its count is the same either way.
    /// The two commands therefore disagree on
    /// purpose, which is exactly the shape a later tidy-up would "fix". This rule is the note that says not to.
    /// </remarks>
    [Fact]
    public void TheWebTestCommandIsNotReleaseBuiltAndTheCoreOneIs()
    {
        var text = File.ReadAllText(Path.Combine(RepoRoot(), ".github", "workflows", "main.yml"));

        var commands = text
            .Split('\n')
            .Select(l => l.Trim())
            .Where(l => l.StartsWith("dotnet test ", StringComparison.Ordinal))
            .ToList();

        // T1: both commands were found. A rule that reads no command passes over nothing.
        Assert.Equal(2, commands.Count);

        var core = Assert.Single(commands, c => c.Contains("MovieLibrary.Core.Tests", StringComparison.Ordinal));
        var web = Assert.Single(commands, c => c.Contains("MovieLibrary.Web.Tests", StringComparison.Ordinal));

        Assert.Contains("-c Release", core, StringComparison.Ordinal);
        Assert.DoesNotContain("-c Release", web, StringComparison.Ordinal);
        Assert.DoesNotContain("--configuration Release", web, StringComparison.Ordinal);
    }
}
