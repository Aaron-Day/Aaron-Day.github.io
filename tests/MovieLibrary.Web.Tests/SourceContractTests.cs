using System.Text.RegularExpressions;

namespace MovieLibrary.Web.Tests;

/// <summary>Interfaces later tasks extend, pinned as source text because a compiler will not notice them breaking.</summary>
public class SourceContractTests
{
    [Fact]
    public void MainLayoutHasExactlyOneCodeBlockForTask3ToExtend()
    {
        var razor = WebRoot.Read("Layout", "MainLayout.razor");

        Assert.Single(Regex.Matches(razor, @"@code\s*\{"));
    }

    [Fact]
    public void ProgramRegistersTheAnnouncerBecauseTheTestsRegisterTheirOwn()
    {
        // Every bUnit test that renders MainLayout adds the announcer itself, so a missing line here would pass
        // the whole suite and then fail at boot with a DI error. This is the only check on that line, so it has
        // to be anchored: an unanchored pattern matches the line commented out too, which is exactly how a
        // registration gets lost. Proven below against the commented form rather than left to inspection.
        const string registration = @"(?m)^[ \t]*builder\.Services\.AddScoped<Announcer>\(\);";

        Assert.Matches(registration, WebRoot.Read("Program.cs"));
        Assert.DoesNotMatch(registration, "// builder.Services.AddScoped<Announcer>();");
    }

    /// <remarks>
    /// The same hole as the others, with a second one beside it: every bUnit test registers its own value, and
    /// <c>dotnet test</c> never compiles the Release arm, so both arms and which is which are pinned here.
    /// </remarks>
    [Fact]
    public void ProgramRegistersTheLocalOnlyFieldsBecauseTheTestsRegisterTheirOwn()
    {
        const string registration =
            @"(?m)^#if DEBUG\r?\n"
            + @"builder\.Services\.AddSingleton\(new LocalOnlyFields\(Shown: true\)\);\r?\n"
            + @"#else\r?\n"
            + @"builder\.Services\.AddSingleton\(new LocalOnlyFields\(Shown: false\)\);\r?\n"
            + @"#endif";

        Assert.Matches(registration, WebRoot.Read("Program.cs"));
        Assert.DoesNotMatch(registration,
            "#if DEBUG\n// builder.Services.AddSingleton(new LocalOnlyFields(Shown: true));\n#else\n"
            + "// builder.Services.AddSingleton(new LocalOnlyFields(Shown: false));\n#endif");
    }

    [Fact]
    public void TheSkipLinkDoesNotRelyOnItsOwnHref()
    {
        var razor = WebRoot.Read("Layout", "MainLayout.razor");

        Assert.Contains("@onclick=\"SkipToMain\" @onclick:preventDefault", razor, StringComparison.Ordinal);
    }

    /// <remarks>
    /// <b>Committing evidence and requiring it are two halves, and this is the second.</b> app.css cites
    /// <c>accessibility/bootstrap-removal-measurement.md</c> and <c>accessibility/bootstrap-toggle-diff.js</c> as
    /// what its base section was derived from, and the notes they came from are under the gitignored
    /// <c>.superpowers/</c>. <c>RepositoryFileTests.TheExampleRecordStoreIsInTheRepositoryAndTheReaderAcceptsIt</c>
    /// pairs a committed file with a test that reads it for the same reason; without one, renaming or deleting
    /// either file leaves every test green while a shipped stylesheet cites a missing document.
    /// <para>
    /// Content is asserted as well as existence. The script is the 37-property toggle script, counted from its
    /// own array, and not the 25-property snapshot helper an earlier pass mistook for it.
    /// </para>
    /// </remarks>
    [Fact]
    public void TheMeasurementRecordAndTheToggleScriptAppCssCitesAreInTheRepository()
    {
        var recordPath = WebRoot.RepoPath("accessibility", "bootstrap-removal-measurement.md");
        var scriptPath = WebRoot.RepoPath("accessibility", "bootstrap-toggle-diff.js");

        Assert.True(File.Exists(recordPath),
            recordPath + " is missing, and app.css's base section cites it as the record of what was measured.");
        Assert.True(File.Exists(scriptPath),
            scriptPath + " is missing, and the measurement record names it as the script behind the run.");

        var record = File.ReadAllText(recordPath);
        var script = File.ReadAllText(scriptPath);

        Assert.Contains("bootstrap-toggle-diff.js", record, StringComparison.Ordinal);
        Assert.Contains("getComputedStyle", record, StringComparison.Ordinal);
        Assert.Contains("sheet.disabled = true", record, StringComparison.Ordinal);
        Assert.Matches(@"37\s+properties", record);

        var props = Regex.Match(script, @"const props = \[(?<list>[^\]]*)\]");
        Assert.True(props.Success, "the script has no `const props = [...]` array");
        Assert.Equal(37, Regex.Matches(props.Groups["list"].Value, @"'[^']+'").Count);
        Assert.Contains("throw new Error", script, StringComparison.Ordinal);

        // A committed file must not cite an uncommitted one: the first line used to name reliance-table.md,
        // which lives under .superpowers/ and is not on a clone.
        Assert.DoesNotContain("reliance-table", script, StringComparison.Ordinal);
        Assert.DoesNotContain("reliance-table", record, StringComparison.Ordinal);
        Assert.Contains("bootstrap-removal-measurement.md", script.Split('\n')[0], StringComparison.Ordinal);
    }

    [Fact]
    public void FocusOnNavigateIsScopedToTheApp()
    {
        Assert.Contains("Selector=\"#app h1\"", WebRoot.Read("App.razor"), StringComparison.Ordinal);
    }

    /// <remarks>
    /// Found by glob, and it used to be one <c>[InlineData]</c> per file by hand. Two components were
    /// added and neither was in that list, so nothing stopped a later component introducing a
    /// <c>NavigateTo(</c> or a second <c>&lt;footer&gt;</c> -- the same hole the motion rule's
    /// <c>new[] { "MainLayout.razor.css", "NavMenu.razor.css" }</c> had, closed the same way, with
    /// <see cref="WebRoot.Files"/> as the live-region rule already uses it.
    /// <para>
    /// T1: a glob that stopped matching would loop over nothing and pass, so the subject count has a floor
    /// and the newest files are named. Every hand-written .razor is failable here -- there is no
    /// carve-out -- so the floor is the whole set rather than a subset of it, and later tasks only add.
    /// The size is in the assertion and deliberately not in this sentence: a number written here goes
    /// stale the next time a page is added, and the live-region rule's own subject-count assertion records
    /// a floor that silently lags the tree as a defect this repository has already had.
    /// </para>
    /// </remarks>
    [Fact]
    public void NoComponentRedirectsAndNoFooterIsAddedInsideTheApp()
    {
        var files = WebRoot.FilesWithEditor("*.razor").ToList();
        var paths = files.Select(f => f.Path).ToList();

        // RE-MEASURED on 2026-12-15 at twenty-three, where this floor had stood at twenty-one. One of the
        // two is EpisodeDetail.razor; the other predates this task, which is the drift a hand-maintained
        // floor has and the reason the number is measured rather than reasoned from the sentence below it.
        // RE-MEASURED on 2026-12-21 at twenty-four: EpisodeScreen.razor, the editor's episode screen.
        // RE-MEASURED on 2026-12-28 at twenty-seven: Games.razor, the board games wall. The breakdown
        // in the message had drifted as well -- it read eighteen web and six editor over a tree holding
        // nineteen and eight -- so the words were re-counted rather than incremented.
        // RE-MEASURED on 2026-12-28 at twenty-nine: GameDetail.razor, a game's own page. The floor said
        // twenty-seven over a tree that already held twenty-eight, and the breakdown said nineteen web
        // where the tree held twenty -- both counted again from the glob rather than incremented.
        // RE-MEASURED on 2026-12-29 at thirty-one: the TV editor and the editor bar.
        Assert.True(files.Count >= 31,
            "This rule found " + files.Count + " components. There are thirty-one hand-written .razor "
            + "files: twenty-one under the web project and ten under the editor project. Fewer means "
            + "WebRoot.FilesWithEditor stopped finding them, not that the app shrank -- and a rule with no "
            + "subjects passes over nothing.");

        // Named as well as counted, because a floor can be met by the wrong files. Three of these were
        // missing from the hand-maintained list this replaced, which is the whole reason it was replaced;
        // the favorite control is the newest, and it is the first component in the app that WRITES
        // anything, so a navigation call appearing in it is the live risk rather than a theoretical one.
        Assert.Contains("Components/PosterTile.razor", paths);
        Assert.Contains("Components/PosterGrid.razor", paths);
        Assert.Contains("Components/FacetPanel.razor", paths);
        Assert.Contains("Components/FavoriteButton.razor", paths);
        Assert.Contains("Components/RatingChoice.razor", paths);
        Assert.Contains("Components/ListChoices.razor", paths);
        Assert.Contains("Pages/Lists.razor", paths);
        Assert.Contains(WebRoot.EditorPrefix + "Pages/MovieEditor.razor", paths);
        Assert.Contains(WebRoot.EditorPrefix + "Components/RecordForm.razor", paths);

        foreach (var (path, text) in files)
        {
            Assert.DoesNotContain("RedirectTo", text, StringComparison.Ordinal);
            Assert.DoesNotContain("NavigateTo(", text, StringComparison.Ordinal);
            Assert.True(!text.Contains("<footer", StringComparison.OrdinalIgnoreCase),
                path + " adds a footer inside the app. index.html owns the one attribution footer.");
        }
    }

    /// <summary>
    /// Neither the tile nor either control that marks a title takes the announcer, and none of them speaks.
    /// </summary>
    /// <remarks>
    /// <b>SIXTY OF THEM ARE ON ONE PAGE, and that is the whole argument.</b> The announcer is latest-wins
    /// per region, so a tile that announced anything would be sixty owners of one region: press three stars
    /// quickly and two of the three utterances are dropped in an order nothing controls. A press needs no
    /// announcement in any case -- <c>aria-pressed</c> on the control the reader just activated is how a
    /// screen reader reports exactly this, and an utterance would be the same fact a second time.
    /// <para>
    /// The one thing the control cannot say for itself is a browser REFUSING to save, which is a fact about
    /// the device rather than about the title, so it is raised to the page through an <c>EventCallback</c>
    /// and the PAGE speaks -- once, from a member <c>MoviesStateTests</c> pins by name. That is the seam
    /// this rule protects: the easy "fix" for a silent refusal is an Announcer injected into the control.
    /// </para>
    /// <para>
    /// The RATING control is in the subject set for the same reason even though only one of it is ever on a
    /// page. Its twelve radios are one group, and a radio reports its own new state when it is chosen, so
    /// an utterance per choice would again be the fact a second time -- and a record page has a heading, a
    /// route announcement and a refusal sentence already competing for the same region.
    /// </para>
    /// <para>
    /// Matched as an injection and as a CALL rather than as a substring, because both files argue this in
    /// their own comments and name the type while doing so -- a substring scan would fail on the
    /// reasoning instead of on the code.
    /// </para>
    /// </remarks>
    [Fact]
    public void TheTileAndTheMarkControlsTakeNoAnnouncerAndSpeakNothing()
    {
        string[] subjects =
            ["PosterTile.razor", "FavoriteButton.razor", "RatingChoice.razor", "ListChoices.razor"];

        foreach (var file in subjects)
        {
            var text = WebRoot.Read("Components", file);

            // T1: the file was really read. An empty string would pass both assertions below.
            Assert.Contains("@", text, StringComparison.Ordinal);

            Assert.DoesNotContain("@inject Announcer", text, StringComparison.Ordinal);
            Assert.Empty(Regex.Matches(text, @"Announcer\.(?:Status|Alert|Route)\("));
        }
    }

    [Fact]
    public void TheWebProjectNeverReferencesTheEnrichProject()
    {
        // Enrich reads TMDB_TOKEN. Referencing it from the browser project would put that code in the payload.
        //
        // The SDK refuses this one before any test runs, and that is worth knowing before anyone writes a
        // second rule here. Enrich is <OutputType>Exe</OutputType> and the browser app is self-contained, so a
        // reference from EITHER MovieLibrary.Web or MovieLibrary.Web.Editor fails the build with NETSDK1150,
        // "a non self-contained executable cannot be referenced by a self-contained executable" (measured
        // 2026-12-14 by adding the reference to the editor's csproj; the error names MovieLibrary.Web, which
        // reaches the editor through its Debug-conditioned reference). An Editor->Web reference is circular for
        // the same reason. So the editor's "Core and nothing else" property has no reachable violation among
        // the four projects that exist, and a csproj rule asserting it would be a test that cannot fail. This
        // rule stays because it is cheap and states the intent in the file a reader opens first, not because it
        // is the thing standing in the way.
        Assert.DoesNotContain("MovieLibrary.Enrich", WebRoot.Read("MovieLibrary.Web.csproj"), StringComparison.Ordinal);
    }

    /// <summary>
    /// A publish does not carry the editor's own leftovers into the site.
    /// </summary>
    /// <remarks>
    /// <b>MEASURED on 2026-12-28, both ways.</b> With a <c>games.json.bak</c> and a <c>games.json.tmp</c> beside
    /// the real file in <c>wwwroot/data</c>, <c>dotnet publish src/MovieLibrary.Web -c Release</c> put both of
    /// them in the output's <c>wwwroot/data</c> as files the site serves; with the two <c>Content Remove</c>
    /// items it does not, and <c>games.json</c> itself is still there.
    /// <para>
    /// <b>CI CANNOT CATCH THIS AND WILL NEVER START TO.</b> The deploy publishes from a fresh checkout and
    /// .gitignore keeps both names out of git, so the live site was never at risk and no workflow has anything
    /// to go red about. The exposure is a LOCAL publish after a save, which puts the owner's superseded
    /// catalogue into release/wwwroot/data/. That is the whole reason this rule is here: delete the two lines
    /// and nothing else in the repository, in CI or out of it, would say a word.
    /// </para>
    /// <para>
    /// Read as XML, for the reason the two rules above read theirs that way: the csproj explains at length what
    /// those lines are for, and a substring scan would be satisfied by the explanation.
    /// </para>
    /// </remarks>
    [Fact]
    public void APublishLeavesTheEditorsBackupAndTemporaryFilesBehind()
    {
        var project = System.Xml.Linq.XDocument.Parse(WebRoot.Read("MovieLibrary.Web.csproj"));

        var removed = project.Descendants("Content")
            .Select(e => e.Attribute("Remove")?.Value)
            .Where(v => v is not null)
            .ToList();

        Assert.Contains("wwwroot/**/*.bak", removed, StringComparer.Ordinal);
        Assert.Contains("wwwroot/**/*.tmp", removed, StringComparer.Ordinal);
    }

    /// <summary>
    /// The one guard on the plan's central requirement: no editor assembly in a published payload. The deploy
    /// runs <c>dotnet publish -c Release</c>, so a reference that sits in a Debug-conditioned ItemGroup is not in
    /// it, and one moved into an unconditioned group would ship the editor, its route and its folder-writing
    /// script to every visitor with every test still green. Read as XML rather than matched as text, because
    /// the csproj's own comments discuss the reference and a substring scan would count them.
    /// </summary>
    [Fact]
    public void TheEditorProjectIsReferencedOnceAndOnlyInsideADebugConditionedItemGroup()
    {
        var project = System.Xml.Linq.XDocument.Parse(WebRoot.Read("MovieLibrary.Web.csproj"));
        var references = project.Descendants("ProjectReference").ToList();

        // T1: the walk has to be seeing the project's references at all. Core and the editor are the two.
        Assert.True(references.Count >= 2,
            "This rule found " + references.Count + " ProjectReference element(s) in MovieLibrary.Web.csproj. "
            + "There are two, Core and the editor. Fewer means the file was not read the way this thinks it "
            + "was, and a rule that finds no reference to the editor would pass over nothing.");

        var editor = references
            .Where(r => ((string?)r.Attribute("Include") ?? "").Contains("MovieLibrary.Web.Editor", StringComparison.Ordinal))
            .ToList();

        Assert.True(editor.Count == 1,
            "MovieLibrary.Web.csproj references the editor project " + editor.Count + " time(s). It must be "
            + "exactly once, inside the Debug-only ItemGroup: a second reference elsewhere is one the "
            + "condition below does not govern.");

        var group = editor[0].Parent!;

        Assert.Equal("ItemGroup", group.Name.LocalName);
        Assert.Equal("'$(Configuration)' == 'Debug'", (string?)group.Attribute("Condition"));
    }

    /// <summary>
    /// Fluent UI reaches the EDITOR alone and never the published page. The rule above is what keeps Fluent's
    /// assembly and its stylesheet bundle out of a published payload: the Fluent PACKAGE is named in
    /// MovieLibrary.Web.Editor's csproj and in no other, so the whole of it travels with that one
    /// Debug-only <c>ProjectReference</c>. Two ways round it are left, and this is the rule for both -- a
    /// <c>PackageReference</c> to Fluent in the web project itself, and a link to Fluent's bundle in
    /// <c>wwwroot/index.html</c>.
    /// </summary>
    /// <remarks>
    /// <b>Why it exists, with the measurement.</b> On 2026-12-24 a <c>dotnet publish -c Release</c> of
    /// MovieLibrary.Web carried no Fluent assembly and no editor assembly, and nothing under the deployed
    /// <c>wwwroot</c> named Fluent at all, nor was there an <c>_content</c> folder. The payload's file count
    /// is deliberately NOT quoted here: most of it is catalogue data and it moves whenever the library does,
    /// so a reader comparing counts would be reading a number this rule is not about. That is the state being
    /// pinned, and it
    /// holds today only because of where the reference sits and where the stylesheet link sits. The editor's
    /// own page carries that link in a <c>HeadContent</c> block, which exists only where the editor does.
    /// <para>
    /// <b>The csproj half is not covered by the rule above</b>, which walks <c>ProjectReference</c> elements
    /// only: a <c>PackageReference</c> to Fluent in the web project would leave it green, and would be
    /// unconditioned, so Fluent's assembly would be downloaded by every visitor to the published site whether
    /// or not anything rendered a Fluent component.
    /// </para>
    /// <para>
    /// <b>index.html is the half nothing else would catch.</b> It is static and it is NOT
    /// configuration-conditioned -- there is no Debug arm for a link to fall out of and no <c>#if</c> to
    /// write there -- so a <c>link</c> element added to it ships, and in a published payload its href
    /// resolves to nothing, because the asset left with the reference. A 404 on a stylesheet is silent.
    /// </para>
    /// <para>
    /// <b>The csproj is read as XML and index.html as text, deliberately.</b> For the csproj it is the reason
    /// <c>TheEditorProjectIsReferencedOnceAndOnlyInsideADebugConditionedItemGroup</c> gives: that file's
    /// comments discuss its references by name, and the remark you are reading is itself the shape of prose a
    /// substring scan would fail on. index.html carries no such prose and should not -- a comment there
    /// explaining Fluent would mean someone had been considering the link, which is the thing to catch.
    /// </para>
    /// </remarks>
    [Fact]
    public void FluentReachesTheEditorAloneAndNeverThePublishedPage()
    {
        var project = System.Xml.Linq.XDocument.Parse(WebRoot.Read("MovieLibrary.Web.csproj"));
        var packages = project.Descendants("PackageReference").ToList();

        // T1: the walk has to be seeing the web project's package references at all. There are two, the
        // WebAssembly runtime and its DevServer, so a walk that found none would pass over a Fluent one.
        Assert.True(packages.Count >= 2,
            "This rule found " + packages.Count + " PackageReference element(s) in MovieLibrary.Web.csproj. "
            + "There are two, the WebAssembly runtime and the DevServer. Fewer means the file was not read "
            + "the way this thinks it was, and a rule that finds no package reference would pass over the "
            + "one it exists to catch.");

        var fluent = packages
            .Select(p => (string?)p.Attribute("Include") ?? "")
            .Where(include => include.Contains("FluentUI", StringComparison.Ordinal))
            .ToList();

        Assert.True(fluent.Count == 0,
            "MovieLibrary.Web.csproj takes the Fluent package directly: " + string.Join(", ", fluent)
            + ". It must not. Fluent belongs to MovieLibrary.Web.Editor, which this project references in "
            + "Debug alone; taken here it is in no conditioned ItemGroup, so its assembly and its stylesheet "
            + "bundle are downloaded by every visitor to the published site.");

        var page = WebRoot.Read("wwwroot", "index.html");

        // T1: the page was really read. An empty string would pass the assertion below.
        Assert.Contains("<!DOCTYPE html>", page, StringComparison.Ordinal);

        Assert.True(!page.Contains("FluentUI", StringComparison.Ordinal),
            "wwwroot/index.html names FluentUI. It must not. index.html is static and carries no "
            + "configuration condition, so a stylesheet link here ships to the published site, where the "
            + "asset does not exist: the editor's Debug-only ProjectReference is what brings it. The 404 is "
            + "silent. The editor's own page links the bundle from a HeadContent block instead, which exists "
            + "only in a build that has the editor in it.");
    }

    /// <summary>
    /// <c>index.html</c>'s body carries the <c>no-fuib-style</c> attribute, which turns off a global CSS
    /// reset that the editor's component library injects. Without it a Debug build is broken on every route.
    /// </summary>
    /// <remarks>
    /// <b>Why it exists, with the measurement.</b> On 2026-12-24, before the attribute was added, /movies in
    /// a Debug build had <b>3594px of the wall unreachable</b>, body background <c>#292929</c> instead of
    /// <c>var(--bg)</c>, and a computed font-size of 14px instead of 16px; /editor lost 199px the same way.
    /// Removing that one sheet in the browser restored all three and restoring it broke them again, so the
    /// causation is measured in both directions and not inferred.
    /// <para>
    /// <b>Nothing else catches this, which is the reason for the rule.</b> The whole suite was green while
    /// the app was broken: 1773 Core, 2358 Web and 203 gate tests all passed. The browser gate cannot see it
    /// because it scans a <b>Release</b> publish, and Release carries no editor and therefore no reset. The
    /// bUnit tests cannot see it because they render components, not the host page. A reader who deletes the
    /// attribute to tidy the page will therefore be told by every test that nothing is wrong.
    /// </para>
    /// <para>
    /// <b>It is an attribute, not a class.</b> The initializer tests
    /// <c>hasAttribute("no-fuib-style")</c> on body or html; a class of the same name does nothing at all,
    /// and the only symptom of getting that wrong is that nothing changes. This rule asserts the attribute
    /// form specifically, so the class mistake fails here rather than in a browser weeks later.
    /// </para>
    /// <para>
    /// The attribute is inert in a published build, which carries none of that library -- which is also why
    /// it is safe to keep in a static file that ships. The reset it suppresses also sets
    /// <c>box-sizing</c> and heading margins; this app has its own measured design system and wants neither.
    /// </para>
    /// </remarks>
    [Fact]
    public void TheHostPageTurnsOffTheInjectedResetThatWouldClipEveryPage()
    {
        var page = WebRoot.Read("wwwroot", "index.html");

        // T1: the page was really read, and its body tag was really found. Without this, a file that failed
        // to load, or a body tag that was renamed, would pass the assertion below by matching nothing.
        var body = System.Text.RegularExpressions.Regex.Match(page, "<body\\b[^>]*>");
        Assert.True(body.Success, "wwwroot/index.html has no <body> tag, so this rule read something that is "
            + "not the host page, or the page no longer has the element the attribute belongs on.");

        Assert.True(body.Value.Contains("no-fuib-style", StringComparison.Ordinal),
            "wwwroot/index.html's body tag is " + body.Value + ". It must carry the no-fuib-style attribute. "
            + "Without it the editor's component library adopts a global CSS reset whose "
            + "`body { height: 100dvh; overflow: hidden }` beats app.css, and a Debug build loses 3594px of "
            + "/movies, renders #292929 instead of var(--bg), and drops to a 14px font. No other test in this "
            + "repository catches that: the gate scans a Release publish, which has no editor in it.");

        Assert.False(body.Value.Contains("class=\"no-fuib-style\"", StringComparison.Ordinal),
            "wwwroot/index.html's body carries no-fuib-style as a CLASS. The initializer calls "
            + "hasAttribute(\"no-fuib-style\"), so a class does nothing whatever and the page stays broken "
            + "with no visible sign that the opt-out was attempted.");
    }

    [Fact]
    public void TheCoreProjectCarriesNoReferencesOfItsOwn()
    {
        // MovieLibrary.Web.csproj's comment beside its one ProjectReference says "Core carries ZERO package
        // references, so this adds only its own IL to the payload and no transitive dependency". That was
        // prose with nothing behind it, and it is the claim that makes the web project's first ever
        // ProjectReference cheap: a PackageReference added to Core comes into the browser payload with it,
        // transitively and without anyone deciding to, and a ProjectReference brings a whole project.
        //
        // Directory.Build.props IS read here, and it is read because that file now exists: it governs every
        // project in the repository, Core among them, so a PackageReference put there would arrive in the
        // payload exactly as one put in Core's own file would, and the comment that used to sit here named
        // that as the hole it could not see. Still not caught: a central package management file
        // (Directory.Packages.props, which this repository does not have) or an SDK that is not
        // Microsoft.NET.Sdk. It pins the ordinary spellings.
        // READ AS XML, not scanned as text, and the reason is the sibling rule above: both of these files
        // carry a comment explaining WHY they name no reference, so a substring match counts the explanation
        // and fails on a file that is correct. An element is an element.
        var files = new[]
        {
            ("src/MovieLibrary.Core/MovieLibrary.Core.csproj",
             WebRoot.ReadSibling("MovieLibrary.Core", "MovieLibrary.Core.csproj")),
            ("Directory.Build.props", File.ReadAllText(WebRoot.RepoPath("Directory.Build.props"))),
        };

        foreach (var (name, text) in files)
        {
            var project = System.Xml.Linq.XDocument.Parse(text);

            // T1: the file was really read and really parsed. An empty document has no root to ask about.
            Assert.Equal("Project", project.Root!.Name.LocalName);

            var referenced = project.Root
                .Descendants()
                .Select(e => e.Name.LocalName)
                .Where(n => n is "PackageReference" or "ProjectReference")
                .ToList();

            Assert.True(referenced.Count == 0,
                name + " names " + referenced.Count + " reference(s): " + string.Join(", ", referenced)
                + ". Core is the only project the browser payload references, so anything named in either "
                + "file is downloaded by every visitor, transitively and without anyone deciding to.");
        }
    }

    [Fact]
    public void MainLayoutAnchorsTheSettleDelayToEveryRenderAndNotJustTheFirst()
    {
        // Source text, because bUnit cannot tell the wiring from its absence: its renderer commits in the same
        // clock instant as the call that asked for the render, so a re-armed timer and an un-armed one fall due
        // together. AnnouncerTests drives RenderCommitted itself for the behavior this line buys.
        var razor = WebRoot.Read("Layout", "MainLayout.razor");

        Assert.Matches(@"OnAfterRender\(bool firstRender\)\s*=>\s*Announcer\.RenderCommitted\(\);", razor);
        Assert.DoesNotMatch(@"if\s*\(\s*firstRender\s*\)", razor);
    }

    [Fact]
    public void TheAlertRegionIsTheOnlyAssertiveRegionInAnyComponent()
    {
        // LiveRegionTests only renders MainLayout with a stub body, so a role="alert" added by a page or a child
        // component is invisible to it. The likeliest violation is a later task marking the VISIBLE failed-state
        // element role="alert" -- which it must not, because the hidden alert region already speaks that failure
        // and the user would hear it twice, from two assertive regions, in an order nobody controls.
        //
        // What this cannot catch: an assertive region built from a variable, a computed attribute, a splatted
        // dictionary, or markup that arrives from a .cs component. It turns "a reviewer has to notice" into a red
        // test for the ordinary spelling, which is the point; it is not proof.
        var files = WebRoot.FilesWithEditor("*.razor").ToList();

        // T1. Every assertion in this rule is inside the loop, so a walk that stopped matching would pass
        // over nothing -- and the *.razor half is only indirectly shadowed by
        // NoComponentOutsideTheLayoutDeclaresALiveRegion, which has a floor of its own but a different
        // marker set. MainLayout is named because its branch is the POSITIVE one: it asserts the one
        // allowed role is present, so if the owner falls out of the walk the rule stops checking the only
        // thing it can observe being right.
        // RE-MEASURED on 2026-11-29: twenty-one, where this floor had stood at the fifteen that were
        // here when it was written. A floor that lags the tree by six files is six files the glob could
        // stop finding without this rule noticing, which is the one thing it exists to notice.
        // RE-MEASURED on 2026-12-15: twenty-three, one of them EpisodeDetail.razor.
        // RE-MEASURED on 2026-12-21: twenty-four, one of them EpisodeScreen.razor.
        // RE-MEASURED on 2026-12-28 at twenty-seven: Games.razor, the board games wall. The breakdown
        // in the message had drifted as well -- it read eighteen web and six editor over a tree holding
        // nineteen and eight -- so the words were re-counted rather than incremented.
        // RE-MEASURED on 2026-12-28 at twenty-nine: GameDetail.razor, a game's own page. The floor said
        // twenty-seven over a tree that already held twenty-eight, and the breakdown said nineteen web
        // where the tree held twenty -- both counted again from the glob rather than incremented.
        Assert.True(files.Count >= 29,
            "This rule found " + files.Count + " components. There are twenty-nine hand-written .razor "
            + "files (twenty-one in the web project, eight in the editor); fewer means "
            + "WebRoot.FilesWithEditor stopped finding them.");
        Assert.Contains("Layout/MainLayout.razor", files.Select(f => f.Path));
        Assert.Contains(WebRoot.EditorPrefix + "Pages/MovieEditor.razor", files.Select(f => f.Path));

        foreach (var (path, text) in files)
        {
            var assertive = new[] { "role=\"alert\"", "role='alert'", "aria-live=\"assertive\"", "aria-live='assertive'" }
                .Where(marker => text.Contains(marker, StringComparison.Ordinal))
                .ToArray();

            if (path == "Layout/MainLayout.razor") Assert.Equal(new[] { "role=\"alert\"" }, assertive);
            else Assert.Empty(assertive);
        }
    }

    [Fact]
    public void NoCodePathRaisesAnAlertAndThenRethrows()
    {
        // catch { Announcer.Alert(..); throw; } is the shape that makes two assertive regions speak at once: the
        // hidden alert region for the handled failure, and #blazor-error-ui for the exception that got away. A
        // code path does one or the other.
        //
        // What this cannot catch: a rethrow further from the Alert call than one statement, a rethrow in a
        // different method up the stack, or an exception that escapes without the word throw. The canonical
        // spelling is what it pins.
        var files = WebRoot.FilesWithEditor("*.cs", "*.razor").ToList();

        // T1, and this one had nothing shadowing it at all: the only assertion is inside the loop, and no
        // other contract scans the *.cs half, so a walk that stopped matching would leave the rule green
        // over nothing. The two named files are the only two that mention Alert( today -- the service that
        // defines it and the two pages that raise it -- so they are the files the rule has to be able to
        // see for it to mean anything.
        // RE-MEASURED on 2026-11-29: forty-eight, where this floor had stood at thirty-six. The same
        // drift the .razor floor above had, for the same reason -- the tree grew and the floor did not.
        // RE-MEASURED again the same day at forty-nine, for Models/FilterText.cs, and at fifty on
        // 2026-11-30 for Models/Paging.cs.
        // RE-MEASURED on 2026-12-15 at fifty-eight, of which EpisodeDetail.razor is one.
        // RE-MEASURED on 2026-12-21 at sixty-one: EpisodeScreen.razor and the editor's own .cs files had
        // both grown past this floor, and the number is the tree's, counted rather than carried forward.
        // RE-MEASURED on 2026-12-28 at sixty-nine, of which Games.razor is one. The floor had stood at
        // sixty-one over a tree that already held sixty-eight, so it was counted again from the glob
        // rather than incremented.
        // RE-MEASURED on 2026-12-28 at seventy-two: GameDetail.razor and Models/GameProse.cs, a game's own
        // page and the transform that renders its scraped description. The floor said sixty-nine over a
        // tree that already held seventy, so it was counted again from the glob rather than incremented.
        Assert.True(files.Count >= 72,
            "This rule found " + files.Count + " files. There are seventy-two hand-written .razor and .cs "
            + "files across the web and the editor projects: twenty-nine .razor (twenty-one web, eight "
            + "editor) and forty-three .cs (twenty-seven web, sixteen editor). Fewer means "
            + "WebRoot.FilesWithEditor stopped finding them.");

        var paths = files.Select(f => f.Path).ToList();
        Assert.Contains("Services/Announcer.cs", paths);
        Assert.Contains("Pages/Movies.razor", paths);
        Assert.Contains("Pages/FilmDetail.razor", paths);
        Assert.Contains(WebRoot.EditorPrefix + "Pages/MovieEditor.razor", paths);
        Assert.Contains(WebRoot.EditorPrefix + "Store/EditorState.cs", paths);

        foreach (var (path, text) in files)
            Assert.DoesNotMatch(@"Alert\([^;]*\);\s*throw\b", text);
    }

    [Fact]
    public void TheRouteRegionHasExactlyOneCallerAndItIsTheRouteAnnouncer()
    {
        // Announcer.Route is internal, so nothing in the web project stops a second component announcing a route
        // name of its own. The design intends one caller; until now nothing said so. A second caller would give
        // #route-announcer two owners and the latest-wins rule would silently drop one of them.
        //
        // What this cannot catch: a caller that reaches the method through a differently named expression than
        // ".Route(", or through reflection.
        var callers = WebRoot.FilesWithEditor("*.cs", "*.razor")
            .Where(f => Regex.IsMatch(f.Text, @"\.Route\s*\("))
            .Select(f => f.Path)
            .ToArray();

        Assert.Equal(new[] { "Layout/RouteAnnouncer.razor" }, callers);
    }

    [Fact]
    public void ProgramRegistersTheCatalogServiceBecauseTheTestsRegisterTheirOwn()
    {
        // The same hole as the announcer's, for the same reason: every bUnit test registers its own
        // CatalogService through AnnouncerTestExtensions.AddAnnouncer, so a missing line here would pass all
        // 315 tests and then fail at boot with a DI error on the first page render -- the movies page, which is
        // "/" . Anchored for the same reason too: an unanchored pattern matches the line commented out, which is
        // exactly how a registration gets lost. Proven below against the commented form.
        // CatalogServiceTests.TheRegistrationShapeProgramUsesResolves is the other half: that this line, with
        // the HttpClient Program.cs already registers, actually resolves.
        const string registration = @"(?m)^[ \t]*builder\.Services\.AddScoped<CatalogService>\(\);";

        Assert.Matches(registration, WebRoot.Read("Program.cs"));
        Assert.DoesNotMatch(registration, "// builder.Services.AddScoped<CatalogService>();");
    }

    /// <summary>
    /// And the owner's saved state, which is the same hole one service along.
    /// </summary>
    /// <remarks>
    /// <b>Both lines, because the store is useless without the storage behind it.</b> Every bUnit test
    /// registers its own pair through <c>PreferenceTestExtensions.AddPreferences</c>, so losing either line
    /// here passes the whole suite and then fails at boot with a DI error on the first page render -- and
    /// that page is "/", every visit, because both walls inject the store for their tiles' stars.
    /// <para>
    /// The INTERFACE is named in the pattern rather than just the concrete class: a registration of
    /// <c>LocalPreferenceStorage</c> as itself would resolve nothing, since the store asks for
    /// <c>IPreferenceStorage</c>. Anchored, and proven against the commented-out form, for the reason the
    /// catalog's own rule gives -- commenting a line out is exactly how a registration gets lost.
    /// </para>
    /// </remarks>
    [Fact]
    public void ProgramRegistersTheOwnersSavedStateBecauseTheTestsRegisterTheirOwn()
    {
        const string storage =
            @"(?m)^[ 	]*builder\.Services\.AddScoped<IPreferenceStorage, LocalPreferenceStorage>\(\);";
        const string store = @"(?m)^[ 	]*builder\.Services\.AddScoped<PreferenceStore>\(\);";

        var program = WebRoot.Read("Program.cs");

        Assert.Matches(storage, program);
        Assert.Matches(store, program);

        Assert.DoesNotMatch(storage, "// builder.Services.AddScoped<IPreferenceStorage, LocalPreferenceStorage>();");
        Assert.DoesNotMatch(store, "// builder.Services.AddScoped<PreferenceStore>();");
    }

    /// <remarks>
    /// <b>R-K, and the number is still the whole point of it.</b> The page now HANDS the grid a page size,
    /// because the reader can choose one and the choice lives in the address -- but it hands it a FIELD. A
    /// literal page size in this tag would be a second copy of a number <c>Paging.DefaultSize</c> already
    /// owns, one edit away from disagreeing with the grid's own default, with the browser gate's page count
    /// and with the tab walk's bound. That is what the last assertion here is for, and it is what the
    /// earlier form of this contract ("and never a page size") was really protecting.
    /// <para>
    /// The list is pinned exactly rather than as "does not contain X", so a parameter added here has to be
    /// justified in this comment rather than appearing quietly. It used to read "exactly three things" and
    /// match a SELF-CLOSING tag. The grid became generic when the series list needed the same pager, the
    /// same clamp and the same announcement, so the page now also names the type, the key and the tile --
    /// and the tag has children, which is why the pattern no longer ends at "/&gt;". Those attributes are
    /// what NOT having a second copy of 200 lines of paging logic costs.
    /// </para>
    /// <para>
    /// The two nouns are here because each wall names what it holds: see the remarks on the grid's
    /// ChildContent parameter.
    /// </para>
    /// </remarks>
    [Fact]
    public void TheFilmsPageHandsTheGridItsListItsPageItsSizeItsCallbacksAndATileButNeverANumber()
    {
        var tag = Regex.Match(WebRoot.Read("Pages", "Movies.razor"), @"<PosterGrid\b[^>]*>");

        Assert.True(tag.Success, "Pages/Movies.razor no longer renders a PosterGrid, so this contract has no subject.");

        var attributes = Regex.Matches(tag.Value, @"\b(?<name>[A-Z][A-Za-z]*)=""").Select(m => m.Groups["name"].Value);

        Assert.Equal(
            new[]
            {
                "Context", "Items", "KeyOf", "NounPlural", "NounSingular", "Page", "PageChanged", "PageSize",
                "PageSizeChanged", "TItem",
            },
            attributes.OrderBy(a => a, StringComparer.Ordinal));

        // The size it hands over is a field and never a figure. ANY digit in the tag fails this, which is
        // the point: there is no other reason for one to be in it.
        Assert.DoesNotContain(tag.Value, (char c) => char.IsDigit(c));
    }

    [Fact]
    public void ProgramRegistersTheClockAndTheQueryStateBecauseTheTestsRegisterTheirOwn()
    {
        // The same hole as the announcer's and the catalog's: every bUnit test registers its own clock and
        // its own QueryState through AnnouncerTestExtensions.AddAnnouncerAndCatalog, so a missing line here would
        // pass the whole suite and then fail at boot with a DI error on the first render of the movies page --
        // which is "/". Anchored, and proven below against the commented form.
        const string clock = @"(?m)^[ \t]*builder\.Services\.AddSingleton\(TimeProvider\.System\);";
        const string query = @"(?m)^[ \t]*builder\.Services\.AddScoped<QueryState>\(\);";

        var program = WebRoot.Read("Program.cs");

        Assert.Matches(clock, program);
        Assert.Matches(query, program);
        Assert.DoesNotMatch(clock, "// builder.Services.AddSingleton(TimeProvider.System);");
        Assert.DoesNotMatch(query, "// builder.Services.AddScoped<QueryState>();");
    }

    /// <remarks>
    /// R-E. The URL write may not live in a .razor, because NoComponentRedirectsAndNoFooterIsAddedInsideTheApp
    /// forbids a navigation call there and has no carve-out. It lives in one service, and it is ALWAYS a
    /// replace: without it the back button walks backwards through forty filter states instead of returning to
    /// wherever the visitor came from. This pins both halves -- that there is exactly one caller, and that
    /// every call it makes replaces -- as source text, because a bUnit test of the service sees the history
    /// entry but not a second caller added somewhere else.
    /// </remarks>
    [Fact]
    public void TheOnlyNavigationInTheAppIsQueryStatesAndItAlwaysReplacesTheHistoryEntry()
    {
        var files = WebRoot.FilesWithEditor("*.cs", "*.razor").ToList();

        // T1: a walk that stopped matching would find no caller at all, and "exactly one" would then fail on
        // the wrong side. The service itself is named so that the subject set is known to include it, and
        // so is an editor file, because the walk was widened to the editor and a floor of its own says so.
        // The floor is the measured total of both projects' .razor and .cs files; the "14 .razor files" this
        // note used to give was the web project's count of a day long past and said nothing about the walk.
        Assert.Contains("Services/QueryState.cs", files.Select(f => f.Path));
        Assert.Contains(WebRoot.EditorPrefix + "Store/EditorState.cs", files.Select(f => f.Path));
        Assert.Contains(WebRoot.EditorPrefix + "Pages/MovieEditor.razor", files.Select(f => f.Path));
        // RE-MEASURED on 2026-11-29: forty-eight across the two projects, where this floor had stood at
        // thirty-three, forty-nine later the same day for Models/FilterText.cs, and fifty on 2026-11-30
        // for Models/Paging.cs.
        // RE-MEASURED on 2026-12-15 at fifty-eight, of which EpisodeDetail.razor is one.
        // RE-MEASURED on 2026-12-21 at sixty-one: EpisodeScreen.razor and the editor's own .cs files had
        // both grown past this floor, and the number is the tree's, counted rather than carried forward.
        // RE-MEASURED on 2026-12-28 at sixty-nine, of which Games.razor is one. The floor had stood at
        // sixty-one over a tree that already held sixty-eight, so it was counted again from the glob
        // rather than incremented.
        // RE-MEASURED on 2026-12-28 at seventy-two: GameDetail.razor and Models/GameProse.cs, a game's own
        // page and the transform that renders its scraped description. The floor said sixty-nine over a
        // tree that already held seventy, so it was counted again from the glob rather than incremented.
        Assert.True(files.Count >= 72,
            "This rule walked " + files.Count + " source files for a NavigateTo( caller. Seventy-two were counted "
            + "across the web and editor projects. Fewer means WebRoot.FilesWithEditor stopped finding "
            + "files, and a caller added in the missing ones would never be seen.");

        var callers = files.Where(f => f.Text.Contains("NavigateTo(", StringComparison.Ordinal)).ToList();

        Assert.Equal(new[] { "Services/QueryState.cs" }, callers.Select(c => c.Path));

        var calls = Regex.Matches(callers[0].Text, @"NavigateTo\([^;]*;");
        Assert.NotEmpty(calls);
        Assert.All(calls, call => Assert.Contains("replace: true", call.Value, StringComparison.Ordinal));
    }

    // ================================================================== live regions in page content

    /// <summary>The one component allowed to declare a live region, because it owns all three of them.</summary>
    private const string LiveRegionOwner = "Layout/MainLayout.razor";

    /// <summary>
    /// Every live-region marker a component's source declares: an alert, status or log ROLE, or an aria-live
    /// attribute whatever its value. Returned as the text found, so a failure can quote it.
    /// </summary>
    /// <remarks>
    /// A pure function over text it is handed, proven below against markup written for the purpose, because
    /// the contract that uses it runs over an app where the correct answer is "none" everywhere but one file:
    /// breaking the assertion inside that loop would still pass if the scan silently stopped matching.
    /// <para>
    /// aria-live="off" is reported too. It is not a live region, but it is not something a page should be
    /// declaring either, and a rule that let it through would let a typo through with it.
    /// </para>
    /// <para>
    /// What it cannot catch: a role or an aria-live built from a variable, a computed attribute, a splatted
    /// dictionary, or markup that arrives from a .cs component. It turns "a reviewer has to notice" into a red
    /// test for the ordinary spelling. It is not proof.
    /// </para>
    /// </remarks>
    internal static IReadOnlyList<string> LiveRegionMarkers(string text) =>
        AllLiveRegionMarkers(text).Distinct(StringComparer.Ordinal).ToList();

    /// <summary>
    /// Every live-region marker, duplicates included, so a count of regions can be asserted rather than a set
    /// of spellings.
    /// </summary>
    /// <remarks>
    /// The distinct set cannot count regions, and the layout's carve-out needs a count. A fourth region added
    /// to MainLayout that REUSED an existing marker -- a second <c>role="status"</c>, by far the likeliest
    /// accidental addition, because it is what a second polite announcement looks like -- collapses into the
    /// same three-element set and passes.
    /// </remarks>
    internal static IReadOnlyList<string> AllLiveRegionMarkers(string text) =>
        LiveRegionMarker.Matches(text).Select(m => m.Value).ToList();

    // The leading boundary stops data-aria-live and the like matching. Requiring the closing quote right
    // after the role word stops role="alertdialog" matching, which is a dialog and not a live region.
    private static readonly Regex LiveRegionMarker = new(
        @"(?<![\w-])(?:role\s*=\s*([""'])(?:alert|status|log)\1|aria-live\s*=\s*([""'])[^""']*\2)",
        RegexOptions.IgnoreCase);

    /// <remarks>
    /// SC 4.1.3 Status Messages, Level AA, and rule R2. The rule R2 cited a test that did not exist: the
    /// assertive scan above looks only for an alert role and an assertive aria-live, and LiveRegionTests
    /// renders MainLayout with a STUB body, so a status role on the movies page's visible loading paragraph
    /// passed all 295 tests before this. That is the likeliest violation by far, because it looks helpful: it
    /// would be a second utterance for the same words, from a region the announcer does not own, and on a
    /// repeated message the two would race in an order nobody controls.
    /// </remarks>
    [Fact]
    public void NoComponentOutsideTheLayoutDeclaresALiveRegion()
    {
        var files = WebRoot.FilesWithEditor("*.razor").ToList();
        var failable = files.Where(f => f.Path != LiveRegionOwner).ToList();

        // T1: the count is of what the rule can actually fail on, which is every .razor file except the one
        // carve-out. A discovery walk that stopped matching would otherwise loop over nothing and pass.
        //
        // The floor is asserted below and not restated here: it is the web project's hand-written .razor files
        // plus the editor's, outside the layout's own MainLayout, and a count written in prose is one edit from
        // being wrong.
        // _Imports is in the count because the rule can genuinely fail on it -- this is a text scan, and a
        // status role typed into it would be found and reported like any other. The floor was 4 when there
        // were six, which let two components fall out of WebRoot.Files before the rule noticed: the T1
        // failure mode exactly. Later work only adds components, so this floor only rises.
        //
        // The tile and the paged grid were the first to put real content inside main, which is the case rule R2's gate was
        // written for, and the gate was already here when it arrived: a count sentence and a pager are
        // exactly the markup someone would reach for a polite region with, and they are plain text in both
        // components. Each of the two says so in its own comment, spelled in words, because this scan is a
        // substring match and a comment quoting a marker fails just as the attribute would.
        // RE-MEASURED on 2026-12-15 at twenty-two, of which EpisodeDetail.razor is one. It is the .razor
        // count above less MainLayout.razor, so the two move together.
        // RE-MEASURED on 2026-12-21 at twenty-three, of which EpisodeScreen.razor is one. Still the .razor
        // count above less MainLayout.razor, so the two keep moving together.
        // RE-MEASURED on 2026-12-28 at twenty-six, of which Games.razor is one: still the .razor count
        // less MainLayout itself.
        Assert.True(failable.Count >= 26,
            "This rule found " + failable.Count + " components it could fail on, and the floor is every "
            + "hand-written .razor file outside the layout's own MainLayout, in the web project and the "
            + "editor. Fewer means WebRoot.FilesWithEditor stopped finding them, not that the app shrank "
            + "-- and a rule with no subjects passes over nothing.");

        // Named as well as counted, for the same reason the motion rule names its stylesheets: a floor can
        // be met by the wrong files. These two are the first content inside main, so they are the subjects
        // this gate was written for, and a path refactor that dropped them out of the walk would otherwise
        // leave the count intact.
        var paths = failable.Select(f => f.Path).ToList();

        Assert.Contains("Components/PosterTile.razor", paths);
        Assert.Contains("Components/PosterGrid.razor", paths);
        Assert.Contains("Components/FacetPanel.razor", paths);
        Assert.Contains("Components/FavoriteButton.razor", paths);
        Assert.Contains("Components/RatingChoice.razor", paths);
        Assert.Contains("Components/ListChoices.razor", paths);
        Assert.Contains("Pages/Lists.razor", paths);
        Assert.Contains("Pages/Movies.razor", paths);
        Assert.Contains("Pages/FilmDetail.razor", paths);
        Assert.Contains(WebRoot.EditorPrefix + "Pages/MovieEditor.razor", paths);
        Assert.Contains(WebRoot.EditorPrefix + "Components/RecordForm.razor", paths);

        foreach (var (path, text) in failable)
            Assert.True(LiveRegionMarkers(text).Count == 0,
                path + " declares " + string.Join(", ", LiveRegionMarkers(text)) + ". The announcer in "
                + LiveRegionOwner + " owns every live region in this app. A second one in page content is a "
                + "second utterance of the same words from a region nothing coordinates, and the two race in "
                + "an order nobody controls. Visible loading, count and failure text is plain text; the "
                + "spoken copy goes through Announcer.Status or Announcer.Alert.");

        // And the carve-out is not a hole. The layout owns exactly three regions and may not grow a fourth
        // without this saying so -- which needs the COUNT as well as the set, because the set is distinct:
        // a second role="status" beside the first is the likeliest fourth region and would not change it.
        var owner = files.Single(f => f.Path == LiveRegionOwner).Text;

        Assert.Equal(
            new[] { "aria-live=\"polite\"", "role=\"alert\"", "role=\"status\"" },
            LiveRegionMarkers(owner).OrderBy(m => m, StringComparer.Ordinal));
        Assert.Equal(3, AllLiveRegionMarkers(owner).Count);
    }

    [Theory]
    [InlineData("<p role=\"status\">Loading films</p>", "role=\"status\"")]
    [InlineData("<p role='status'>Loading films</p>", "role='status'")]
    [InlineData("<div role=\"log\">a line</div>", "role=\"log\"")]
    [InlineData("<div role = \"alert\">x</div>", "role = \"alert\"")]
    [InlineData("<div aria-live=\"polite\">x</div>", "aria-live=\"polite\"")]
    [InlineData("<div aria-live=\"assertive\">x</div>", "aria-live=\"assertive\"")]
    [InlineData("<div aria-live=\"off\">x</div>", "aria-live=\"off\"")]
    public void TheLiveRegionScanSeesTheMarker(string markup, string expected)
        => Assert.Equal(new[] { expected }, LiveRegionMarkers(markup));

    /// <remarks>
    /// T4 on the counting scan, which is the one thing the distinct set cannot do: two regions that share a
    /// spelling are two regions. If this collapsed them the layout's three-region carve-out would accept a
    /// fourth without saying anything.
    /// </remarks>
    [Fact]
    public void TheCountingScanSeesTwoRegionsThatShareASpellingAsTwo()
    {
        const string markup = "<div role=\"status\">one</div><div role=\"status\">two</div>";

        Assert.Equal(2, AllLiveRegionMarkers(markup).Count);
        Assert.Single(LiveRegionMarkers(markup));   // the set collapses them, which is why the count exists
    }

    [Theory]
    [InlineData("<p>Loading films</p>")]
    [InlineData("<button type=\"button\" aria-disabled=\"true\">Try again</button>")]
    [InlineData("<div role=\"alertdialog\">a dialog, not a live region</div>")]
    [InlineData("<div role=\"statusbar\">not a role at all, and not a live region either</div>")]
    [InlineData("<div data-aria-live=\"polite\">someone else's data attribute</div>")]
    [InlineData("<div aria-atomic=\"true\">atomic without live is not a region</div>")]
    public void TheLiveRegionScanDoesNotCryWolf(string markup)
        => Assert.Empty(LiveRegionMarkers(markup));

    /// <summary>
    /// Nothing in this project asks the browser to hold the screen one way up.
    /// </summary>
    /// <remarks>
    /// SC 1.3.4 Orientation, Level AA. The Screen Orientation API's <c>lock()</c> is the other way to fail
    /// it, and it fails it completely: a reader who has their device fixed in a mount, or who cannot rotate
    /// it, is simply shut out of the page. Nothing in this app has any reason to call it - there is no
    /// game, no video player and no canvas here - so the rule is a flat ban rather than a judgement.
    /// <para>
    /// <b>What is scanned, and what is deliberately not.</b> Every hand-written .razor and .cs in the web
    /// project, plus index.html, which is where all of this app's own script lives. Nothing under
    /// wwwroot/lib is scanned because nothing is vendored there: index.html loads blazor.webassembly.js and
    /// the app's own stylesheets and nothing else. The six Bootstrap .js bundles this remark used to measure
    /// were deleted along with every other file under lib/ that nothing loaded, the stylesheet followed once
    /// nothing depended on it, and <see cref="NothingIsVendoredThatIndexHtmlDoesNotLoad"/> keeps lib/ to what
    /// the page loads.
    /// </para>
    /// <para>
    /// The pattern matches the property and the lock call separately so that reading the orientation is
    /// caught as well as locking it. Reading it is not itself a failure, but there is nothing here that
    /// should want to, and a read is how a lock arrives later.
    /// </para>
    /// </remarks>
    [Fact]
    public void NothingLocksTheScreenOrientation()
    {
        const string pattern = @"screen\s*\.\s*orientation|orientation\s*\.\s*lock\s*\(";

        var files = WebRoot.FilesWithEditor("*.razor", "*.cs")
            .Append((Path: "wwwroot/index.html", Text: WebRoot.Read("wwwroot", "index.html")))
            .ToList();

        // Rule T1. A glob that stopped matching loops over nothing and passes, so the subjects are named:
        // index.html holds the boot watchdog, which is the only hand-written script in the project and so
        // the only place a lock could plausibly be written.
        Assert.Contains(files, f => f.Path == "wwwroot/index.html");
        Assert.Contains(files, f => f.Path == "Program.cs");
        Assert.Contains(files, f => f.Path == "Pages/Movies.razor");
        Assert.Contains(files, f => f.Path == WebRoot.EditorPrefix + "Store/LocalDirectory.cs");

        // RE-MEASURED on 2026-11-29: forty-nine, where this floor had stood at thirty-three, fifty later
        // the same day for Models/FilterText.cs, and fifty-one on 2026-11-30 for Models/Paging.cs.
        // RE-MEASURED on 2026-12-15 at fifty-nine, of which EpisodeDetail.razor is one.
        // RE-MEASURED on 2026-12-21 at sixty-two, which is the sixty-one above plus index.html. Counted, not
        // carried forward from the floor beside it.
        // RE-MEASURED on 2026-12-28 at seventy, which is the sixty-nine above plus index.html.
        // RE-MEASURED on 2026-12-28 at seventy-three, which is the seventy-two above plus index.html.
        Assert.True(files.Count >= 73,
            $"This rule found {files.Count} hand-written source file(s). There are seventy-three - "
            + "seventy-two .razor and .cs files across the web and editor projects, plus index.html - so "
            + "fewer means the glob stopped finding them and the loop below passes over nothing.");

        var hits = files
            .Where(f => Regex.IsMatch(f.Text, pattern))
            .Select(f => f.Path)
            .ToList();

        Assert.True(hits.Count == 0,
            string.Join(", ", hits) + " touches the Screen Orientation API. SC 1.3.4 Orientation (Level "
            + "AA): content must not restrict its view and operation to a single display orientation, and "
            + "screen.orientation.lock() does exactly that - a reader whose device is in a mount, or who "
            + "cannot rotate it, is shut out. Nothing in this app has a reason to read or lock the "
            + "orientation.");

        // Rule T4: the pattern is what gets mutated, not the assertion, so the forms it must catch are
        // pinned here rather than left to the scan above finding none of them.
        Assert.Matches(pattern, "await screen.orientation.lock('portrait');");
        Assert.Matches(pattern, "screen . orientation . lock ( 'landscape' )");
        Assert.Matches(pattern, "const o = window.screen.orientation;");
        Assert.DoesNotMatch(pattern, "window.addEventListener('orientationchange', onRotate);");
    }

    /// <summary>
    /// <c>ListChoices</c> moves focus only through <c>PageFocus</c>, pinned by route and not only by the
    /// behaviour its own tests observe.
    /// </summary>
    /// <remarks>
    /// <b>THE WIDER FORM OF THIS RULE IS TRUE:</b> no raw <c>X.FocusAsync()</c> call lives in the web project
    /// or the editor outside the two sanctioned helpers, <c>PageFocus.cs</c> and <c>EditorFocus.cs</c>, and
    /// <see cref="NoRawFocusCallExistsOutsideTheAllowlist"/> holds it for every <c>.cs</c> and <c>.razor</c>
    /// file in those two projects at once. It does not read <c>MovieLibrary.Core</c> or
    /// <c>MovieLibrary.Enrich</c>, and neither holds a component to move focus in: between them they carry
    /// no <c>.razor</c> file at all. For Core that is also pinned, by
    /// <c>TheCoreProjectCarriesNoReferencesOfItsOwn</c>, which reads the <c>PackageReference</c> and
    /// <c>ProjectReference</c> elements of that project AND of <c>Directory.Build.props</c>; a
    /// <c>FrameworkReference</c> would pass it, and Core carries none today. <b>For Enrich nothing is
    /// pinned</b>: it is a console tool that
    /// talks to TMDB, and the only rule on it is that the web project never references it
    /// (<c>TheWebProjectNeverReferencesTheEnrichProject</c>). Said plainly rather than implied, because a
    /// claim wider than what is asserted is what this whole rule exists to stop. There are TWO
    /// helpers rather than one because the editor cannot reach this one --
    /// <c>MovieLibrary.Web.Editor.Services.EditorFocus</c> states why the reference would be circular -- so
    /// each holds the one raw call its own assembly is allowed, and a test compares their filters.
    /// <para>
    /// What is pinned is the component whose own comment makes the claim. <c>ListChoices</c> raises
    /// <c>Warned</c> and <c>Refused</c> on the very events it now moves focus on, so a focus call that threw
    /// would reveal <c>#blazor-error-ui</c> and its assertive role -- two assertive sources for one event,
    /// which is the failure the whole of its focus work exists to avoid.
    /// </para>
    /// <para>
    /// The component is read through <see cref="WebRoot.WithoutComments"/>, so its prose is free to name the
    /// call as it really is written, parentheses and all: the scan learns about comments, the comments do
    /// not learn about the scan. This test used to read the file raw and the prose at the move wrote the
    /// method's name without parentheses to get past it, which is the editing-the-explanation-to-suit-the-checker
    /// direction that <see cref="WebRoot.WithoutComments"/>'s remark repudiates.
    /// </para>
    /// </remarks>
    [Fact]
    public void ListChoicesMovesFocusOnlyThroughPageFocus()
    {
        const string pattern = @"\.FocusAsync\(";

        // Stripped, so the file's prose may quote the call; see the remark. The two assertions just below
        // therefore read STRIPPED text: PageFocus.Outright is the routed call at the end of the move, and
        // Focus.NoneNote is a switch arm and an Aim argument, so both are code and survive the stripping.
        var component = WebRoot.WithoutComments(WebRoot.Read("Components", "ListChoices.razor"));
        var keeper = WebRoot.Read("Services", "PageFocus.cs");

        // Rule T1. A rule whose subject went missing or empty would pass over nothing, so the component is
        // asserted to be one that really does move focus: "no raw call" is only worth asserting of a file
        // that focuses something.
        Assert.Contains("PageFocus.Outright", component);
        Assert.Contains("Focus.NoneNote", component);

        // The POSITIVE CONTROL, and it is why the keeper is read at all: the one call allowed to be raw is
        // still written here, and the pattern below demonstrably catches that exact text. Without this a
        // pattern that had stopped matching anything would pass the assertion that follows in silence.
        Assert.Contains("await element.FocusAsync();", keeper);
        Assert.Matches(pattern, "await element.FocusAsync();");

        Assert.Empty(Regex.Matches(component, pattern));

        // Rule T4: the pattern is what gets mutated, not the assertion, so the forms it must catch -- and
        // the ones it must not -- are pinned here rather than left to a scan that finds none of them.
        Assert.Matches(pattern, "await chip.FocusAsync();");
        Assert.Matches(pattern, "_ = noneNote.FocusAsync(preventScroll: true);");

        // NO \w+ BEFORE THE DOT, and that is the whole point of these three. The pattern was written
        // \w+\.FocusAsync\( and silently let through every form whose receiver does not end in a word
        // character -- which is EXACTLY how a raw call in this component would be written, because its
        // destinations are dictionary lookups: chipButtons[id] and addButtons[id]. A rule that cannot see
        // the one shape the file would actually use is a rule that passes over nothing.
        Assert.Matches(pattern, "_ = chipButtons[id].FocusAsync();");
        Assert.Matches(pattern, "await element!.FocusAsync();");
        Assert.Matches(pattern, "_ = (target ?? nameBox).FocusAsync();");
        Assert.DoesNotMatch(pattern, "if (target is { } element) _ = await PageFocus.Outright(element);");
        Assert.DoesNotMatch(pattern, "// Through PageFocus.Outright and never a raw FocusAsync: this");
    }

    /// <summary>
    /// The four focus repairs on the Lists page go through <c>PageFocus.Outright</c>, and the Delete button's
    /// is still behind its structural guard.
    /// </summary>
    /// <remarks>
    /// Scoped to THIS page on purpose. A repo-wide ban on the raw call is wrong: raw calls are correct at
    /// several sites. What is pinned is that these four are routed, and that the dictionary lookup stays
    /// ahead of the call, so a miss means no call rather than a call with a default reference, which throws
    /// synchronously before any interop.
    /// </remarks>
    [Fact]
    public void ListsMovesFocusOnlyThroughPageFocusOutrightAndGuardsTheDeleteButton()
    {
        const string pattern = @"\.FocusAsync\(";

        // Prose is stripped, not bent: this page's own markup comment names ElementReference.FocusAsync()
        // WITH its parentheses, which is the accurate way to write a method call, and five other files carry
        // the same tabindex="-1" justification. Making the regex miss them by editing them would degrade the
        // explanation to suit the checker. WebRoot.WithoutComments is the one definition of what prose is.
        var page = WebRoot.WithoutComments(WebRoot.Read("Pages", "Lists.razor"));

        // Rule T1 and the positive control: the page does move focus, and the pattern catches real text.
        Assert.Equal(4, Regex.Matches(page, @"PageFocus\.Outright\(").Count);
        Assert.Matches(pattern, "await confirmText.FocusAsync();");
        Assert.Matches(pattern, "await deleteButtons[row].FocusAsync();");

        Assert.Empty(Regex.Matches(page, pattern));
        Assert.DoesNotContain("PageFocus.IfUnmoved(", page);

        // The guard is on the case label, ahead of the call, and the lookup is not indexed or forgiven.
        Assert.Matches(@"case Focus\.DeleteButton when aimed is \{ \} row && deleteButtons\.TryGetValue\(row, out var button\):\s+_ = await PageFocus\.Outright\(button\);", page);
        Assert.DoesNotContain("deleteButtons[", page.Replace("@ref=\"deleteButtons[id]\"", ""));
    }

    /// <summary>
    /// The skip link goes through <c>PageFocus.Outright</c>, never raw and never guarded.
    /// </summary>
    /// <remarks>
    /// Never <c>IfUnmoved</c>: the skip link's reader stands on a control that is not a keeper, so the guard
    /// would refuse every time (WCAG 2.4.1).
    /// <para>
    /// <b>WHAT IS STRIPPED.</b> <see cref="WebRoot.WithoutComments"/> removes <c>@* *@</c> blocks and
    /// whole-line <c>//</c> and <c>///</c> comments, so the <c>//</c> justification this file
    /// carries inside <c>@code</c> is prose to this scan and may write <c>.FocusAsync(</c> or
    /// <c>IfUnmoved(</c> with a parenthesis. The stripper was widened to <c>//</c> when the repo-wide raw
    /// call scan (<c>NoRawFocusCallExistsOutsideTheAllowlist</c>) arrived as its caller; a trailing comment after
    /// code is still read as code.
    /// </para>
    /// <para>
    /// Rule T1 is pinned to the call WITH ITS ARGUMENT, because the bare name <c>PageFocus.Outright</c> is
    /// satisfied by prose: the file's comments name it (<c>MainLayout.razor:35</c>).
    /// Those comments are stripped now, but a needle that only the call can satisfy does not depend on the
    /// stripper staying wide: delete the call and the non-vacuity check fails, whatever a comment says.
    /// </para>
    /// </remarks>
    [Theory]
    [InlineData("MainLayout.razor", "PageFocus.Outright(mainElement)")]
    public void TheShellMovesFocusOnlyThroughPageFocusOutright(string file, string call)
    {
        const string pattern = @"\.FocusAsync\(";

        var layout = WebRoot.WithoutComments(WebRoot.Read("Layout", file));
        var keeper = WebRoot.Read("Services", "PageFocus.cs");

        // Rule T1: the file really does move focus, so "no raw call" is said of something that focuses. The
        // argument is part of the needle -- see the remark for what the bare name would have let through.
        Assert.Contains(call, layout);

        // Positive control: the pattern demonstrably matches the sanctioned raw call that lives in PageFocus.
        Assert.Contains("await element.FocusAsync();", keeper);
        Assert.Matches(pattern, "await element.FocusAsync();");

        Assert.Empty(Regex.Matches(layout, pattern));
        Assert.DoesNotContain("PageFocus.IfUnmoved(", layout);
    }

    /// <summary>
    /// The nav makes no focus call of its own through <c>FocusAsync</c> or <c>PageFocus</c>. It had one move,
    /// the drawer's return to its own button, and that went with the drawer; a navigation's focus is
    /// FocusOnNavigate's business alone. The pattern does not look for a move made through JS interop, such
    /// as <c>movieLibrary.focusIfUnmoved</c> or <c>focusBySelector</c>.
    /// </summary>
    [Fact]
    public void TheNavMenuMovesNoFocus()
    {
        const string pattern = @"\.FocusAsync\(|PageFocus\.";

        var menu = WebRoot.WithoutComments(WebRoot.Read("Layout", "NavMenu.razor"));

        // Rule T1: the text read really is the menu's code, and the pattern catches both forms of a move.
        Assert.Contains("Navigation.LocationChanged += OnLocationChanged", menu);
        Assert.Matches(pattern, "await toggle.FocusAsync();");
        Assert.Matches(pattern, "await PageFocus.Outright(toggle);");

        Assert.Empty(Regex.Matches(menu, pattern));
    }

    /// <summary>
    /// The files allowed to hold a raw <c>.FocusAsync(</c> call, how many each holds, and why. Shared by the
    /// allowlist scan and the filter-agreement test, so a raw call cannot be added without also being held to
    /// the filter rule.
    /// </summary>
    private static readonly (string Path, int Calls, string Reason)[] RawFocusCalls =
    [
        ("Services/PageFocus.cs", 1,
            "the web app's one sanctioned raw call, inside the helper every other web call site routes through"),
        (WebRoot.EditorPrefix + "Services/EditorFocus.cs", 1,
            "the editor's one sanctioned raw call, inside its own helper: the editor cannot reach PageFocus, "
            + "because the web project references the editor and EditorFocus's class remark states the circularity"),
    ];

    /// <summary>
    /// A raw <c>ElementReference.FocusAsync()</c> call exists only in the files <see cref="RawFocusCalls"/>
    /// names, once each, and every entry still holds its call.
    /// </summary>
    /// <remarks>
    /// SCOPE. The scan reads the <c>.cs</c> and <c>.razor</c> files of the web project and the editor
    /// (<see cref="WebRoot.FilesWithEditor"/>). Core and Enrich are not read, and neither carries a
    /// <c>.razor</c> file at all, so neither holds a component whose focus could move. For Core that is
    /// also pinned, by <c>TheCoreProjectCarriesNoReferencesOfItsOwn</c>. <b>For Enrich nothing is
    /// pinned</b> beyond the web project never referencing it
    /// (<c>TheWebProjectNeverReferencesTheEnrichProject</c>): it is a console tool, and nothing pins what
    /// Enrich itself references. <see cref="ListChoicesMovesFocusOnlyThroughPageFocus"/> makes the same
    /// point in its own words; both say it because an earlier pass fixed only one of them and left this
    /// paragraph claiming more than anything asserts.
    /// <para>
    /// WHY THE RULE EXISTS. A focus move that throws and escapes reveals the host page's error bar, which
    /// carries an assertive ARIA role -- a second assertive source for one event, alongside the announcer's
    /// alert region. Every call site therefore goes through one helper per assembly that swallows the
    /// failure. This test is what stops a site being un-converted: a new raw call fails here until someone
    /// either routes it through the helper or adds it to the allowlist with a reason a reviewer can argue
    /// with.
    /// </para>
    /// <para>
    /// Both directions are asserted. A file that holds a call and is not listed fails, and a listed file
    /// that no longer holds its call fails too, because a stale carve-out is an exemption nothing uses and
    /// would silently cover the next call to appear in that file. Counts are per file for the same reason:
    /// a second call in <c>PageFocus.cs</c> is a call that bypasses <c>Move</c>.
    /// </para>
    /// <para>
    /// Comments are stripped by <see cref="WebRoot.WithoutComments"/>, never edited to suit the pattern:
    /// the prose sites name the method with its parentheses, in <c>@* *@</c>, <c>//</c> and <c>///</c>
    /// comments alike, and the rows below prove the stripper removes all three forms rather than leaving
    /// this sentence to be believed. Their number is deliberately not stated: it changes whenever a page
    /// gains or loses a <c>tabindex="-1"</c> justification, and nothing here asserts it. What this cannot
    /// catch: a focus move that never writes <c>.FocusAsync(</c>, such as
    /// <c>InvokeVoidAsync("focus", ...)</c>, and a raw call after code on the same line as a <c>//</c>.
    /// </para>
    /// </remarks>
    [Fact]
    public void NoRawFocusCallExistsOutsideTheAllowlist()
    {
        const string pattern = @"\.FocusAsync\(";

        var files = WebRoot.FilesWithEditor("*.cs", "*.razor").ToList();
        var paths = files.Select(f => f.Path).ToList();

        // T1: a walk that stopped finding files would pass over nothing. Named as well as counted -- the
        // floor can be met by the wrong files -- and the named ones are the allowlist's own subjects, the
        // file whose justification is a // comment (the reason the stripper was widened), and the page with
        // the most call sites to convert.
        // RE-MEASURED on 2026-12-15 at fifty-eight, of which EpisodeDetail.razor is one.
        // RE-MEASURED on 2026-12-21 at sixty-one: EpisodeScreen.razor and the editor's own .cs files had
        // both grown past this floor, and the number is the tree's, counted rather than carried forward.
        // RE-MEASURED on 2026-12-28 at sixty-nine, of which Games.razor is one. The floor had stood at
        // sixty-one over a tree that already held sixty-eight, so it was counted again from the glob
        // rather than incremented.
        // RE-MEASURED on 2026-12-28 at seventy-two: GameDetail.razor and Models/GameProse.cs, a game's own
        // page and the transform that renders its scraped description. The floor said sixty-nine over a
        // tree that already held seventy, so it was counted again from the glob rather than incremented.
        Assert.True(files.Count >= 72,
            "This rule scanned " + files.Count + " files. There are seventy-two. Fewer than that means "
            + "WebRoot.FilesWithEditor stopped finding them, not that the app shrank -- and a rule with no "
            + "subjects passes over nothing.");
        foreach (var (path, _, _) in RawFocusCalls) Assert.Contains(path, paths);
        Assert.Contains(WebRoot.EditorPrefix + "Pages/MovieEditor.razor", paths);
        Assert.Contains("Pages/Lists.razor", paths);

        // Positive controls. The pattern matches a real call's text, so one that stopped matching anything
        // cannot pass in silence; and the stripper really does remove each prose form the tree uses, so
        // "no match" below is said of code. Synthetic strings, so rewording a real comment cannot break them.
        Assert.Matches(pattern, "await element.FocusAsync();");
        foreach (var prose in new[]
                 {
                     "@* for ElementReference.FocusAsync(), which *@",
                     "    // ElementReference.FocusAsync() does not add tabindex",
                     "    /// and <c>ElementReference.FocusAsync()</c> focuses",
                 })
        {
            Assert.Matches(pattern, prose);
            Assert.Empty(Regex.Matches(WebRoot.WithoutComments(prose), pattern));
        }

        var found = files
            .Select(f => (f.Path, Calls: Regex.Matches(WebRoot.WithoutComments(f.Text), pattern).Count))
            .Where(f => f.Calls > 0)
            .ToDictionary(f => f.Path, f => f.Calls);

        var unlisted = found.Keys.Except(RawFocusCalls.Select(e => e.Path)).OrderBy(p => p).ToList();
        Assert.True(unlisted.Count == 0,
            "A raw .FocusAsync( call in a file the allowlist does not name: " + string.Join(", ", unlisted)
            + ". A focus move that throws and escapes reveals #blazor-error-ui, which carries an assertive role, "
            + "so the failure is announced twice. Route the call through PageFocus.Outright / PageFocus.IfUnmoved "
            + "(or EditorFocus in the editor). Add it to RawFocusCalls only with a reason, and give it a catch "
            + "filter that agrees with the helpers'.");

        foreach (var (path, calls, reason) in RawFocusCalls)
        {
            var actual = found.GetValueOrDefault(path);
            Assert.True(actual == calls,
                path + " holds " + actual + " raw .FocusAsync( call(s) and the allowlist says " + calls
                + " (" + reason + "). A count that fell is a stale carve-out: delete the entry so it cannot "
                + "quietly cover the next call. A count that rose is a call that bypasses the helper.");
        }
    }

    /// <summary>
    /// The catch filters on the raw-call sites -- every entry of <see cref="RawFocusCalls"/> -- name the
    /// same set of exceptions.
    /// </summary>
    /// <remarks>
    /// WHAT A DIVERGENCE MEANS. The two helpers are one rule written twice, because the editor cannot
    /// reach <c>PageFocus</c>: both swallow a focus failure, and a filter that fell behind -- say it stopped
    /// naming <c>InvalidOperationException</c>, which is what <c>FocusAsync</c> throws on a default
    /// reference -- would leave one assembly letting the exception escape and reveal <c>#blazor-error-ui</c>
    /// where the other swallows, and the error bar carries an assertive role: the two-assertive-sources
    /// failure this project forbids. The filters are compared as parsed sets, so re-wrapping the line cannot
    /// fail this and dropping a name must.
    /// <para>
    /// Scoped to the allowlisted files, not to every <c>catch (Exception ex) when</c> under <c>src/</c>:
    /// other filters guard other things (<c>Lists.razor</c>'s guards <c>OpenReadStream</c> and is
    /// deliberately narrower) and sweeping them in would make the narrower list read as drift.
    /// </para>
    /// <para>
    /// <b>THIS PINS AGREEMENT AND CONTENT.</b> Each helper's filter must be exactly
    /// <c>JSException</c>, <c>TaskCanceledException</c>, <c>ObjectDisposedException</c> and
    /// <c>InvalidOperationException</c>, and the two must agree with each other. The content is asserted here
    /// because for two of the four names nothing else can fail. MEASURED per name by removing it from both
    /// helpers at once, every other name left in place:
    /// <c>InvalidOperationException</c> is pinned by behaviour, and fails <c>PageFocusTests</c> and
    /// <c>EditorFocusTests</c>, which drive a default <c>ElementReference</c> through each helper;
    /// <c>JSException</c> is pinned by behaviour, and fails the tests that make interop throw and assert
    /// nothing escapes (the ones on <c>FacetPanel</c>, <c>ListChoices</c>, the Movies page and the editor's
    /// save row among them); <b><c>TaskCanceledException</c> and <c>ObjectDisposedException</c> are pinned
    /// ONLY here</b>, and before the content was asserted dropping either from both helpers left the whole
    /// project green. Those two come back FROM the browser, so pinning them by behaviour needs a thrown
    /// interop failure of that exact type, and no FOCUS test throws one:
    /// <c>PreferenceInteropTests</c> does throw both, at preference interop, whose own filter
    /// (<c>PreferenceStorage.Recoverable</c>) names those two and <c>JSException</c> and stops there,
    /// reaching neither helper. Dropping <c>ObjectDisposedException</c> from both would therefore have shipped a focus
    /// escape on the disposal race, which is the second assertive source this project forbids, with every
    /// test passing.
    /// <para>
    /// A legitimate change to the filter is expected to edit this test, and that is what the test is for: it
    /// makes the change deliberate in one place rather than something that merely happens to leave the
    /// suite green.
    /// </para>
    /// </remarks>
    [Fact]
    public void TheCatchFiltersOnTheRawFocusSitesNameTheSameExceptions()
    {
        var files = WebRoot.FilesWithEditor("*.cs", "*.razor").ToDictionary(f => f.Path, f => f.Text);

        // Positive control on the parser: wrapping and indentation differ between the real sites, and must
        // not matter; a missing name must.
        var flat = FilterOf("catch (Exception ex) when (ex is A or B or C) { }");
        Assert.Equal(new[] { "A", "B", "C" }, flat);
        Assert.Equal(flat, FilterOf("catch (Exception ex) when (ex is A or B\n                       or C)\n{ }"));
        Assert.NotEqual(flat, FilterOf("catch (Exception ex) when (ex is A or B) { }"));

        var filters = RawFocusCalls
            .Select(e => (e.Path, Filter: FilterOf(WebRoot.WithoutComments(files[e.Path]))))
            .ToList();

        Assert.NotEmpty(filters);
        var reference = filters[0];
        Assert.NotEmpty(reference.Filter);

        // CONTENT, not only agreement: see the remark. FilterOf sorts ordinally, so this is a set comparison.
        // A legitimate change to the filter edits this line, on purpose.
        string[] expected = ["InvalidOperationException", "JSException", "ObjectDisposedException", "TaskCanceledException"];
        foreach (var (path, filter) in filters)
            Assert.True(filter.SequenceEqual(expected),
                path + " catches {" + string.Join(", ", filter) + "} but the contract is {"
                + string.Join(", ", expected) + "}. Two of those four are pinned by no behaviour test, so this "
                + "is the only thing that notices one go missing from BOTH helpers.");

        foreach (var (path, filter) in filters)
            Assert.True(filter.SequenceEqual(reference.Filter),
                path + " catches {" + string.Join(", ", filter) + "} but " + reference.Path + " catches {"
                + string.Join(", ", reference.Filter) + "}. The editor's helper is a second copy of PageFocus's "
                + "and is only safe while its filter matches: a filter that fell behind lets one assembly reveal "
                + "#blazor-error-ui, an assertive source, where the other swallows.");
    }

    /// <summary>The exceptions named by the one <c>catch (Exception ex) when (ex is ...)</c> in the text, sorted.</summary>
    private static string[] FilterOf(string code)
    {
        var all = Regex.Matches(code, @"catch\s*\(\s*Exception\s+ex\s*\)\s*when\s*\(\s*ex\s+is\s+([^)]*)\)");
        Assert.Single(all);
        return Regex.Split(all[0].Groups[1].Value.Trim(), @"\s+or\s+")
            .Select(n => n.Trim())
            .OrderBy(n => n, StringComparer.Ordinal)
            .ToArray();
    }

    /// <summary>
    /// Nothing is vendored under <c>wwwroot/lib</c> that <c>index.html</c> does not load.
    /// </summary>
    /// <remarks>
    /// <para><b>Why this is a contract and not a tidy-up.</b> <c>dotnet publish</c> copies the whole of
    /// wwwroot into <c>release/wwwroot</c>, and the deploy step pushes that folder to gh-pages verbatim -- so
    /// a file under lib/ is DEPLOYED whether or not a browser ever asks for it. This repository carried 8.5 MB
    /// of Bootstrap, of which one 232 KB stylesheet was loaded: every grid, reboot, utilities and RTL variant,
    /// six JavaScript bundles the page had never referenced, and a source map for each. All of it published,
    /// none of it fetched.</para>
    /// <para><b>A source map is allowed beside the file it maps.</b> A minified file such as bootstrap.min.css
    /// ends with a <c>sourceMappingURL</c> comment, so dropping its map would 404 in anyone's devtools, and
    /// editing a vendored minified file to remove the comment is worse than keeping the map.</para>
    /// <para><b>Why it is phrased against index.html and not a file list.</b> A list would have to be edited
    /// in step with the page and would rot the moment a library was swapped; asking the page what it loads
    /// cannot. Adding a library therefore needs no change here -- referencing it is enough -- while dropping
    /// a reference and leaving the files behind fails.</para>
    /// </remarks>
    [Fact]
    public void NothingIsVendoredThatIndexHtmlDoesNotLoad()
    {
        var lib = WebRoot.SiblingPath("MovieLibrary.Web", "wwwroot", "lib");
        var page = WebRoot.Read("wwwroot", "index.html");

        // Rule T1. lib/ no longer exists, and an absent directory IS the clean state here - which means a
        // SiblingPath that resolved to the wrong place would also report "no lib/, nothing vendored" and pass.
        // The parent is asserted so that only a genuinely absent lib/ can produce the empty case. The page
        // above is read through WebRoot.Read, a different helper, so that call succeeding says nothing about
        // whether SiblingPath resolved.
        var wwwroot = Path.GetDirectoryName(lib)!;
        Assert.True(Directory.Exists(wwwroot),
            $"wwwroot did not resolve to a real directory ({wwwroot}), so the absence of lib/ beneath it "
            + "proves nothing. Fix WebRoot.SiblingPath before reading this test's result.");

        var vendored = (Directory.Exists(lib) ? Directory.EnumerateFiles(lib, "*", SearchOption.AllDirectories) : [])
            .Select(f => Path.GetRelativePath(lib, f).Replace(Path.DirectorySeparatorChar, '/'))
            .OrderBy(f => f, StringComparer.Ordinal)
            .ToList();

        // Bootstrap was deleted once nothing depended on it, and that is pinned from both sides. An empty
        // lib/ loops over nothing and passes whatever the page links, so the page is asserted too.
        Assert.DoesNotContain(vendored, f => f.Contains("bootstrap", StringComparison.OrdinalIgnoreCase));
        Assert.DoesNotContain("bootstrap", page, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("css/app.css", page, StringComparison.Ordinal);

        var unused = vendored
            .Where(f => !page.Contains("lib/" + f, StringComparison.Ordinal))
            .Where(f => !(f.EndsWith(".map", StringComparison.Ordinal)
                          && page.Contains("lib/" + f[..^4], StringComparison.Ordinal)))
            .ToList();

        Assert.True(unused.Count == 0,
            $"{unused.Count} vendored file(s) under wwwroot/lib are not loaded by index.html and not a source "
            + "map of a file that is. dotnet publish copies all of wwwroot and the deploy pushes it to "
            + "gh-pages, so each of these is deployed and never fetched. Delete them, or reference them: "
            + string.Join(", ", unused));
    }

    /// <summary>
    /// Every page with a Try again control names its state container in both of app.css's lists: the row's
    /// layout and the sentence's. A selector that matches nothing is not an error, so a container left out
    /// of either renders unstyled with nothing else failing.
    /// </summary>
    [Fact]
    public void EveryFetchingPagesStateContainerIsInBothOfAppCsssLists()
    {
        var pages = WebRoot.Files("*.razor")
            .Where(f => f.Path.StartsWith("Pages/", StringComparison.Ordinal)
                        && f.Text.Contains("class=\"try-again\"", StringComparison.Ordinal))
            .ToList();

        // The pages were found: seven fetch today.
        Assert.True(pages.Count >= 7, $"This rule found {pages.Count} page(s) with a Try again control.");

        var css = Regex.Replace(WebRoot.Read("wwwroot", "css", "app.css"), @"/\*.*?\*/", "", RegexOptions.Singleline);
        var lists = Regex.Matches(css, @"([^{}]+)[{]")
            .Select(rule => rule.Groups[1].Value.Split(',').Select(s => s.Trim()).ToHashSet(StringComparer.Ordinal))
            .ToList();

        // The two lists are told by the first container that was ever in them.
        var row = Assert.Single(lists, list => list.Contains(".catalog-state"));
        var sentence = Assert.Single(lists, list => list.Contains(".catalog-state p"));

        foreach (var (path, text) in pages)
        {
            // The container is the element the page moves focus to on a failure.
            var container = Regex.Match(text, "class=\"([a-z-]+-state)\"[^>]*@ref=\"stateContainer\"");
            Assert.True(container.Success, $"{path} has a Try again control and no state container this rule can find.");

            var name = "." + container.Groups[1].Value;

            Assert.True(row.Contains(name), $"{path}: '{name}' is not in app.css's state container list.");
            Assert.True(sentence.Contains(name + " p"),
                $"{path}: '{name} p' is not in app.css's state sentence list.");
        }
    }

    /// <summary>
    /// A CLASS USED BY MORE THAN ONE PAGE IS STYLED GLOBALLY -- in app.css -- never in one page's scoped sheet. Blazor
    /// compiles a scoped selector with the owning component's attribute, so <c>.facts</c> in
    /// FilmDetail.razor.css becomes <c>.facts[b-abc123]</c> and matches that page's markup alone. A second page
    /// using the same class renders it unstyled, and nothing anywhere fails: a selector that matches nothing is
    /// not an error, the page still renders, and the only symptom is a layout that silently lost its rules.
    /// </summary>
    /// <remarks>
    /// This is a regression test with a date. The series page was built on 2026-11-24 rendering the same
    /// sections and the same definition list as the film page, the two classes were renamed .film-section and
    /// .film-facts to .page-section and .facts to say so, and the rules were left behind in the scoped sheet --
    /// where the comment put in their place said they had moved to app.css, which they had not. Both pages lost
    /// their section margins, their 68ch measure and the fact list's grid, including the overflow-wrap that
    /// stops a long value scrolling the document at 320px (SC 1.4.10). Six days, every test green, and the
    /// browser gate cannot see it: axe does not check whether a layout rule exists.
    /// </remarks>
    [Fact]
    public void AClassSharedByTwoPagesIsStyledGloballyAndNotInOnePagesScopedSheet()
    {
        var pages = WebRoot.Files("*.razor")
            .Where(f => f.Path.StartsWith("Pages/", StringComparison.Ordinal))
            .ToList();

        // T1: the pages were found. Seven today -- EpisodeDetail.razor is the seventh, measured on
        // 2026-12-15 -- and a rule that reads none would pass over everything.
        Assert.True(pages.Count >= 7, $"This rule found {pages.Count} page(s) under Pages/.");

        // Only literal class attributes. An interpolated one (class="@Css") names a value this cannot know,
        // and guessing at it would make the rule unreliable in the direction that matters least.
        var owners = new Dictionary<string, HashSet<string>>(StringComparer.Ordinal);
        foreach (var (path, text) in pages)
            foreach (Match attribute in Regex.Matches(text, "class=\"([^\"{}@]+)\""))
                foreach (var token in attribute.Groups[1].Value.Split(' ', StringSplitOptions.RemoveEmptyEntries))
                    (owners.TryGetValue(token, out var set) ? set : owners[token] = new(StringComparer.Ordinal))
                        .Add(path);

        var shared = owners.Where(kv => kv.Value.Count > 1).OrderBy(kv => kv.Key, StringComparer.Ordinal).ToList();

        // T2: there are shared classes to check. Six today (clear-filters, facts, no-match, page-section,
        // try-again, visually-hidden); zero would mean the attribute scan stopped working, not that the pages share nothing.
        Assert.True(shared.Count >= 6,
            $"This rule found {shared.Count} class(es) used by more than one page. There are six.");

        // Comments stripped first, because app.css's own note names these classes in prose and a substring
        // match would read the explanation as the rule.
        var css = Regex.Replace(WebRoot.Read("wwwroot", "css", "app.css"), @"/\*.*?\*/", "", RegexOptions.Singleline);

        foreach (var (token, where) in shared)
        {
            var styled = Regex.IsMatch(css, @"[.]" + Regex.Escape(token) + @"(?![-\w])");

            Assert.True(styled,
                $"'{token}' is used by {where.Count} pages ({string.Join(", ", where.OrderBy(w => w, StringComparer.Ordinal))}) "
                + "but has no global rule in wwwroot/css/app.css. A scoped sheet cannot style it for both: "
                + "Blazor compiles the selector with one component's attribute, so the other page renders it "
                + "unstyled and nothing fails anywhere. Move the rules to app.css.");

            // AND NOT ALSO IN A SCOPED SHEET, which the first assertion alone does not say: one rule left in
            // app.css keeps the token present there while the rest sit scoped to a single page, which is the
            // same defect in a shape the count cannot see.
            // Styling a DESCENDANT through the hook is fine and is not this: Lists.razor.css reaches an
            // InputFile's own <input> with `.page-section ::deep .import-file`, where the hook is a context and
            // the thing being styled belongs to that page. So a selector counts only when the token is in its
            // LAST compound - the element the rule actually styles.
            foreach (var sheet in WebRoot.Files("*.razor.css").Where(f => f.Path.StartsWith("Pages/", StringComparison.Ordinal)))
            {
                var rules = Regex.Replace(sheet.Text, @"/[*].*?[*]/", "", RegexOptions.Singleline);

                foreach (Match rule in Regex.Matches(rules, @"([^{}]+)[{][^{}]*[}]"))
                    foreach (var selector in rule.Groups[1].Value.Split(','))
                    {
                        var parts = selector.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
                        if (parts.Length == 0) continue;

                        Assert.False(Regex.IsMatch(parts[^1], @"[.]" + Regex.Escape(token) + @"(?![-\w])"),
                            $"{sheet.Path} styles '.{token}' itself, in the selector '{selector.Trim()}'. That class is "
                            + $"used by {where.Count} pages, and a scoped selector compiles with this page's attribute "
                            + "alone, so the rule reaches this page and silently misses the others. Styling a "
                            + "descendant through it is fine; styling it is not. app.css is where it belongs.");
                    }
            }
        }
    }

    /// <summary>
    /// <b>@key ON EVERY ROW OF THE OWNER'S OWN FIELDS, ON ALL THREE PAGES THAT LIST THEM.</b> Removing it
    /// renders BYTE-IDENTICAL markup, so no bUnit assertion and no browser scan can see it go: Blazor then
    /// matches a row by its position in the sequence instead of by its name, and a row that goes away
    /// re-labels every row after it for one frame -- a term with the next row's value beside it, which is
    /// what a reader is reading at that moment. All three pages have carried the identical untested
    /// <c>@key</c> since each was written.
    /// </summary>
    /// <remarks>
    /// <b>ALL THREE AND NOT THE EPISODE PAGE ALONE.</b> A rule covering one page would be the drift the
    /// helper was extracted to remove: these three went out of step once already, over the filter and the
    /// order, and nothing failed. The rule covers whatever pages call the helper, so a fourth is in it the
    /// day it is written.
    /// <para>
    /// Comments are stripped first, because every one of the three explains <c>@key</c> in prose and a
    /// substring scan would read the explanation as the rule and pass with the attribute gone. The pattern
    /// reaches the element that OPENS the loop body and nothing else: <c>@key</c> on the <c>dl</c>, or on
    /// the <c>dt</c> inside the row, keys nothing a diff would use.
    /// </para>
    /// </remarks>
    [Fact]
    public void EveryPageListingTheOwnersOwnFieldsKeysItsRowsByName()
    {
        var pages = WebRoot.Files("*.razor")
            .Where(f => f.Path.StartsWith("Pages/", StringComparison.Ordinal))
            .Select(f => (f.Path, Text: WebRoot.WithoutComments(f.Text)))
            .Where(f => f.Text.Contains("ExtraFields.Rows(", StringComparison.Ordinal))
            .ToList();

        // T1: the callers were found, and a scan that found none would pass over everything. Three today,
        // which is every page in the app that lists the map.
        Assert.True(pages.Count >= 3,
            $"This rule found {pages.Count} page(s) calling ExtraFields.Rows. There are three.");

        // Named as well as counted, because a floor can be met by the wrong files -- and the episode page
        // is the newest of the three, so a floor alone would be met without it.
        var paths = pages.Select(p => p.Path).ToList();
        Assert.Contains("Pages/FilmDetail.razor", paths);
        Assert.Contains("Pages/ShowDetail.razor", paths);
        Assert.Contains("Pages/EpisodeDetail.razor", paths);

        // The element that OPENS the loop body: the list is reached from the helper call, through the dl
        // the three pages share, to the first element inside the loop.
        const string keyed =
            """ExtraFields\.Rows\([\s\S]*?<dl class="facts">\s*@foreach[^{}]*\{\s*<div @key=""";

        foreach (var (path, text) in pages)
            Assert.True(
                Regex.IsMatch(text, keyed),
                $"{path} lists the owner's own fields without @key on the element that opens the loop body. "
                + "Blazor then diffs those rows by position, so removing one re-labels every row after it "
                + "for a frame -- and the markup is identical either way, which is why nothing else here "
                + "can fail for it. Write <div @key=\"name\"> as the other pages do.");
    }

    /// <summary>
    /// NO EM DASH IN THE WEB OR EDITOR SOURCE. FavoriteButton's accessible name settled this for one control:
    /// a comma is a pause in every screen reader, and an em dash is read aloud as "em dash" by some and
    /// swallowed by others. The reasoning was never applied anywhere else, and eighteen em dashes were sitting
    /// in text people actually hear -- fourteen state sentences under the editor's fields, a radio option's
    /// label, the worklist's counts sentence and two paragraphs of its help text.
    /// </summary>
    /// <remarks>
    /// The rule is drawn WIDER than the reason: it covers comments too, where nothing is spoken. That is
    /// deliberate and it is not style policing. Telling a string from a comment by scanning lines is guesswork
    /// at the edges -- a trailing comment after code, a dash inside a verbatim string -- and a rule that is
    /// sometimes wrong about which is which is worse than one that is always right about the character. These
    /// two projects already write "--" everywhere, in prose and in code alike, so the wider rule costs nothing
    /// and has no exceptions to remember.
    /// <para>
    /// MovieLibrary.Core is NOT covered and keeps its em dashes. Its prose is comments, and the two in strings
    /// are exception messages that reach a console log, which no screen reader reads aloud. Extending this
    /// there would be a rewrite with no reader on the other end of it.
    /// </para>
    /// </remarks>
    [Fact]
    public void NoTextTheAppRendersUsesAnEmDash()
    {
        var files = WebRoot.FilesWithEditor("*.cs", "*.razor").ToList();

        // T1: the scan read the tree. Fifty-eight files across the two projects, measured on 2026-12-15, and
        // RE-MEASURED at sixty-one on 2026-12-21: the same count the three walks above hold, counted again
        // here rather than taken from one of them.
        // RE-MEASURED on 2026-12-28 at sixty-nine, with the three walks above.
        // RE-MEASURED on 2026-12-28 at seventy-two, with the three walks above: a game's own page and the
        // transform that renders its description.
        Assert.True(files.Count >= 72, $"This rule read {files.Count} file(s); there are seventy-two.");

        // T2: and it reads their CONTENT. A rule that matched nothing because every file came back empty would
        // pass silently. Non-empty is the honest check here: anything more specific is a guess about what every
        // file in two projects contains, and the first version of this line guessed wrong.
        Assert.All(files, f => Assert.NotEmpty(f.Text));

        var offenders = files
            .Where(f => f.Text.Contains('—'))
            .Select(f => f.Path)
            .ToList();

        Assert.True(offenders.Count == 0,
            "An em dash is in: " + string.Join(", ", offenders) + ". Write a comma, a colon or a full stop in "
            + "text the app renders -- a comma is a pause in every screen reader, an em dash is read aloud as "
            + "\"em dash\" by some and swallowed by others -- and \"--\" in a comment, as the rest of these "
            + "two projects do.");
    }

    /// <summary>
    /// Every hand-written source file that SHIPS and names the games catalogue: its path, or the type that
    /// models its records. The scope of the rule below.
    /// </summary>
    /// <remarks>
    /// <b>Named by what it touches and not by which folder it is in.</b> A writer of this file has to name
    /// either <c>games.json</c> or <see cref="MovieLibrary.Core.Models.GameRecord"/> -- the first to reach the
    /// path and the second to have anything to put there -- so a third one added later lands in this scope
    /// without anybody adding it. A folder list would not: the rule would read as covering the games code
    /// while covering the three folders that held it the day it was written.
    /// <para>
    /// <b>Tests are deliberately out of scope.</b> A test may set any serializer options it likes for its own
    /// fixtures, and <c>EnrichOptionsTests</c> does. What is pinned is what the site and its two writers ship.
    /// </para>
    /// </remarks>
    private static IReadOnlyList<(string Path, string Text)> GamesSources() =>
        new[] { "src", "tools" }
            .SelectMany(top => new[] { "*.cs", "*.razor" }
                .SelectMany(pattern => Directory.EnumerateFiles(
                    WebRoot.RepoPath(top), pattern, SearchOption.AllDirectories)))
            .Where(f => !f.Split('\\', '/').Any(s => s is "obj" or "bin"))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .OrderBy(f => f, StringComparer.OrdinalIgnoreCase)
            .Select(f => (Path.GetRelativePath(WebRoot.RepoPath(), f).Replace('\\', '/'), File.ReadAllText(f)))
            .Where(f => f.Item2.Contains("games.json", StringComparison.Ordinal)
                        || f.Item2.Contains("GameRecord", StringComparison.Ordinal))
            .ToList();

    /// <summary>
    /// The games catalogue has ONE writer of its bytes, and that writer sets no naming policy.
    /// </summary>
    /// <remarks>
    /// <para>
    /// <b>What was asked for was a grep for <c>PropertyNamingPolicy</c>, and a grep for that alone would have
    /// proved nothing. MEASURED:</b> adding <c>PropertyNamingPolicy = JsonNamingPolicy.CamelCase</c> to
    /// <c>GamesFile</c>'s own options and running <c>GamesFileTests</c> passes - 1 passed, 0 failed - because
    /// every member of <see cref="MovieLibrary.Core.Models.GameRecord"/> carries an explicit
    /// <c>[JsonPropertyName]</c> and an explicit name overrides any policy. Both records say so in their own
    /// remarks. So a policy on a writer of THIS type cannot camel-case this file, the mutation is a no-op, and
    /// a rule that can only ever fail on a no-op is the shape of contract this project counts as a defect.
    /// </para>
    /// <para>
    /// <b>So the teeth are the first assertion, which is the one the gap actually needed.</b> The readable-keys
    /// decision is held by the attributes; everything ELSE about this file's bytes - indented, LF on every
    /// machine, apostrophes left as apostrophes - is held by <c>GamesFile</c> alone, and by nothing but the
    /// byte-exact assertions on it. A third writer that called <c>JsonSerializer</c> directly would publish a
    /// one-line array with <c>\u0027</c> in the titles, load back correctly, pass every test in the repository,
    /// and be seen first in a diff of the owner's only copy of his data. That is what this refuses: in
    /// everything that ships and touches the games catalogue, <c>GamesFile</c> is the only caller.
    /// </para>
    /// <para>
    /// The naming-policy line is kept beside it because the owner's decision names it and a reader who
    /// introduces one should be made to read why it would do nothing -- not because it is load-bearing. The
    /// third assertion is the one that IS: delete a <c>[JsonPropertyName]</c> and that key camel-cases on the
    /// next save.
    /// </para>
    /// <para>
    /// Comments are stripped first, by the same stripper every other scan here uses: three of these files
    /// explain at length which setting must not be used, and a substring match over the raw text would fail on
    /// the documentation that exists to prevent the defect. A trailing <c>// note</c> after code is NOT
    /// stripped, so put a note on its own line.
    /// </para>
    /// </remarks>
    [Fact]
    public void TheGamesCatalogueHasOneWriterOfItsBytesAndThatWriterSetsNoNamingPolicy()
    {
        var files = GamesSources();

        // T1: the scan read the tree, and read the files a reader would expect it to have read. Twelve under
        // src/ and tools/, measured on 2026-12-28; named writers asserted by path, so a glob that stopped
        // matching .razor, or a walk that lost tools/, fails here rather than passing over an empty scope.
        // RE-MEASURED on 2026-12-28 at fifteen.
        Assert.True(files.Count >= 15, $"This rule read {files.Count} file(s); there are fifteen.");
        Assert.All(
            new[]
            {
                "src/MovieLibrary.Core/Games/GamesFile.cs",
                "src/MovieLibrary.Core/Models/GameRecord.cs",
                "src/MovieLibrary.Web.Editor/Pages/GameEditor.razor",
                "tools/MovieLibrary.GamesImport/Program.cs",
            },
            required => Assert.Contains(required, files.Select(f => f.Path), StringComparer.Ordinal));

        // T2: and it reads their CONTENT. Every one of them matched on a substring, so none can be empty.
        Assert.All(files, f => Assert.NotEmpty(f.Text));

        var stripped = files
            .Select(f => (f.Path, Code: WebRoot.WithoutComments(f.Text)))
            .ToList();

        var serializers = stripped
            .Where(f => f.Code.Contains("JsonSerializer.Serialize", StringComparison.Ordinal))
            .Select(f => f.Path)
            .ToList();

        Assert.True(
            serializers is ["src/MovieLibrary.Core/Games/GamesFile.cs"],
            "The games catalogue's bytes are serialized in: " + string.Join(", ", serializers)
            + ". GamesFile is meant to be the only one. It decides this file's whole layout -- indented, LF on "
            + "every machine, apostrophes left as apostrophes -- and a second caller would decide its own, "
            + "load back correctly, pass every test here, and be noticed first in a diff of the owner's only "
            + "copy of his data. Call GamesFile.Serialize.");

        var policies = stripped
            .Where(f => f.Code.Contains("PropertyNamingPolicy", StringComparison.Ordinal))
            .Select(f => f.Path)
            .ToList();

        Assert.True(policies.Count == 0,
            "A PropertyNamingPolicy is set in: " + string.Join(", ", policies)
            + ". The owner chose keys he can read in a git diff. A policy here would do nothing today, because "
            + "GameRecord names every key explicitly and an explicit name wins -- which is exactly why it must "
            + "not be here: it would read as the thing holding that decision while holding nothing.");

        // AND THE THING THAT DOES HOLD IT. Nineteen members, nineteen [JsonPropertyName]: delete one and that
        // key camel-cases on the next save, the file still loads, and only a diff would show it.
        var record = stripped.Single(f => f.Path == "src/MovieLibrary.Core/Models/GameRecord.cs").Code;

        Assert.Equal(
            typeof(MovieLibrary.Core.Models.GameRecord).GetProperties().Length,
            System.Text.RegularExpressions.Regex.Matches(record, @"\[property: JsonPropertyName\(").Count);
    }

    [Fact]
    public void TheEditorAndTheSiteAgreeOnWhichElementsFocusMayBeTakenFrom()
    {
        // Compared by VALUE, across the assembly boundary, and not as source text: two files can spell the same
        // thing while one of them is read at runtime from somewhere else. The editor cannot reference
        // PageFocus (Editor -> Web would be circular, and Core must stay free of JSInterop), so there are two
        // arrays, and this is the only thing that keeps them one.
        //
        // WHAT A FAILURE MEANS is not that two arrays differ. It is that a reader would be handed focus on one
        // route and refused it on the next, with nothing on screen saying which page was the odd one -- the
        // argument PageFocus.Keepers makes for being one array, now spanning an assembly boundary.
        //
        // WHAT THIS DOES NOT PIN: that nothing CORRUPTS either array. This rule compares the two values; it
        // says nothing about how either came to hold them.
        //
        // `static readonly` is a partial barrier and not the guard. It makes REASSIGNING the field a compile
        // error while the word is there -- but deleting that word is a one-line edit that builds clean, and it
        // never stopped an element write such as Keepers[0] = x, which is the likelier way for a helper to
        // corrupt a shared array. (Nothing in either project writes an element today. Measured, not assumed.)
        //
        // The deterministic guard is the EditorFocusTests case
        // TheWiderGuardPassesTheBaseKeepersAndTheExtrasAndDoesNotMutateKeepers: it copies Keepers before the
        // call and compares after, so it catches a reassignment AND an element write -- but only for
        // IfUnmovedFrom, the one overload that builds a new array. A later helper doing the same would need
        // its own.
        //
        // A reflection check that the field IsInitOnly was weighed and left out as a judgement, NOT because
        // something else covers it: it would catch only the deleted-`readonly` case and would miss the element
        // write entirely, which is the gap worth closing if anyone closes one. Do not add it.
        //
        // (Measured: mutating EditorFocus to assign Keepers fails this rule in a FULL run and passes when
        // SourceContractTests runs alone, because that failure is leaked state from the test that did the
        // assigning. A rule whose verdict depends on test order is not pinning what it appears to pin.)
        Assert.Equal(MovieLibrary.Web.Services.PageFocus.Keepers, MovieLibrary.Web.Editor.Services.EditorFocus.Keepers);
    }
}
