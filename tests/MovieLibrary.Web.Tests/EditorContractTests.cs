using AngleSharp.Dom;
using Bunit;
using Microsoft.AspNetCore.Components;
using MovieLibrary.Core.Models;
using MovieLibrary.Core.Store;
using MovieLibrary.Web.Editor.Components;
using MovieLibrary.Web.Editor.Pages;
using MovieLibrary.Web.Editor.Store;

namespace MovieLibrary.Web.Tests;

/// <summary>
/// The editor's markup under the same <see cref="MarkupRules"/> the public pages answer to: "exempt from
/// nothing". MarkupContractTests cannot reach it, by design -- its scopes are the addresses the SITE serves,
/// AppUnderTest reflects over the web assembly alone, and splicing "/editor" in would break the identity
/// that file asserts between its address set and its scope count -- "addresses + 3" route scopes and
/// "addresses + 4" in all, the four extras being the movies page's failed state, a film page with a real
/// film in it, a series page with a real series in it and the host page -- as well as the two skip guards,
/// which are claims about the web app's markup and stay true. (That identity read "addresses + 2" here
/// while two of those extras did not exist; it is spelled out rather than quoted so the next reader checks
/// the file.) So the editor has its own scopes here, rendered directly with the editor's page as the root,
/// exactly as the other editor test classes do (it needs no router and no route; the test project
/// references the editor unconditionally, so these contracts run in Release as well, which is what "exempt
/// from nothing" asks for: the editor answers to the same markup rules in the configuration the site ships
/// in, not only in the one it is reachable in), and the same house pattern: every rule asserts its subject set has a measured floor
/// first, because a loop over nothing passes.
/// <para>
/// Heading ORDER is a contract here, and the paragraph this one replaces was false. It said the editor has
/// exactly one heading in its whole markup, so there was no adjacent pair to compare: the movie page renders
/// an h1 and h2s of its own, and the TV page renders an h1 with an h2 and two h3s under it once a series is
/// open. There were always pairs, and while that paragraph stood it was the stated reason heading
/// order went ungated in the editor -- so the structure the episode screen's accessibility ruling prescribes
/// would have been asserted by nothing at all.
/// </para>
/// </summary>
public sealed class EditorContractTests
{
    private sealed record Scope(string Where, IElement Root);

    private sealed class Source : ICatalogSource
    {
        public Task<(CatalogState State, IReadOnlyList<MovieLibrary.Core.Models.ShowSummary> Shows)> ShowsAsync() =>
            throw new NotSupportedException("This test source serves films only.");

        public Task<(CatalogState State, MovieLibrary.Core.Models.ShowRecord? Show)> ShowAsync(string slug) =>
            throw new NotSupportedException("This test source serves films only.");

        public Task<(CatalogState State, IReadOnlyList<GameRecord> Games)> GamesAsync() =>
            throw new NotSupportedException("This test source serves films only.");

        public CatalogState State { get; init; } = CatalogState.Ready;
        public bool Fixtures { get; init; }
        public TaskCompletionSource? Hold { get; init; }

        // A film with a poster, so the worklist's thumbnail is in the markup: without one the image rules
        // would have no subject here at all.
        private static readonly MovieRecord Film =
            EditorCatalogTests.Film(550, "Fight Club", 139, 0.5, "David Fincher") with { P = "/fight-club.jpg" };

        public async Task<(CatalogState State, IReadOnlyList<MovieRecord> Movies)> MoviesAsync()
        {
            if (Hold is { } h) await h.Task;
            return (State, [Film]);
        }

        public Task<(CatalogState State, CatalogMeta? Meta)> MetaAsync() =>
            Task.FromResult((State, (CatalogMeta?)(CatalogMeta.Empty with { Fixtures = Fixtures })));
    }

    /// <summary>
    /// The film every other scope sees, plus one series, for the scope that opens a series on the TV page.
    /// </summary>
    /// <remarks>
    /// <b>A SECOND CLASS AND NOT A WEAKENING OF <see cref="Source"/>.</b> That stub and the four like it in
    /// the other suites throw from both series members on purpose: a stub answering "no series" is the trap,
    /// because a rule asserting "no series" goes green without ever reaching its subject, and four suites
    /// render the movie page through one shared helper. The film members are delegated rather than copied.
    /// </remarks>
    private sealed class FilmsAndOneSeries : ICatalogSource
    {
        private const string Title = "A Show";

        private const string Slug = "a-show-file";

        private readonly Source films = new();

        private static readonly MovieLibrary.Core.Models.ShowRecord Series = new(
            1, Title, Slug, null, 2015, "TV-14",
            [
                new SeasonRecord(0, 1, 1, [new EpisodeRecord(1, "Cold Open", true, null, null, null, null)]),
                new SeasonRecord(1, 1, 1,
                    [new EpisodeRecord(1, "Pilot", true, "2015-04-27", 52, null, "Today's overview.")]),
            ],
            2, 2, 0);

        public Task<(CatalogState State, IReadOnlyList<MovieRecord> Movies)> MoviesAsync() => films.MoviesAsync();

        public Task<(CatalogState State, CatalogMeta? Meta)> MetaAsync() => films.MetaAsync();

        public Task<(CatalogState State, IReadOnlyList<MovieLibrary.Core.Models.ShowSummary> Shows)> ShowsAsync() =>
            Task.FromResult<(CatalogState, IReadOnlyList<MovieLibrary.Core.Models.ShowSummary>)>(
                (CatalogState.Ready, [new MovieLibrary.Core.Models.ShowSummary(1, Title, Slug, null, 2015, "TV-14", 1, 2, 2, 0)]));

        public Task<(CatalogState State, MovieLibrary.Core.Models.ShowRecord? Show)> ShowAsync(string slug) =>
            Task.FromResult<(CatalogState, MovieLibrary.Core.Models.ShowRecord?)>(
                (CatalogState.Ready, string.Equals(slug, Slug, StringComparison.Ordinal) ? Series : null));

        public Task<(CatalogState State, IReadOnlyList<GameRecord> Games)> GamesAsync() => films.GamesAsync();
    }

    private enum Open { No, Row, RowWithAnExtraField, EpisodeSectionOnASeries }

    /// <summary>The folder the granted scopes are given, and so the name the granted sentence must carry.</summary>
    private const string GrantedFolder = "MovieLibrary";

    private const string ExtraFieldScope = "the editor ready, folder granted, a row open with an extra field";

    private static Scope Render(
        string where, string environment = "Development", ICatalogSource? source = null,
        string? folder = GrantedFolder,
        Open open = Open.No, string waitFor = "ul.worklist")
    {
        var context = new BunitContext();

        try
        {
            EditorPage.ScriptFolder(context, folder: folder, storeText: RecordStoreReader.Write(RecordStore.Empty));

            // A manual clock: nothing here may let the worklist's debounce timers fire mid-render.
            EditorPage.Register(
                context, EditorPage.Environment(environment), source ?? new Source(),
                new EditorShellTests.SilentRegion(), new ManualTimeProvider());

            // The episode screen is on the TV page, so its scope renders that page and every other the movie one.
            IRenderedComponent<IComponent> cut = open == Open.EpisodeSectionOnASeries
                ? context.Render<TvEditor>()
                : EditorPage.Render(context);
            if (waitFor.Length > 0) cut.WaitForState(() => cut.FindAll(waitFor).Count > 0);

            if (open == Open.EpisodeSectionOnASeries)
            {
                // Two presses, because the screen fetches nothing until the section is opened and the series
                // index and the series itself are two fetches. No worklist row is opened here: the open-row
                // states are three scopes already, and this one is named for the episode section alone.
                cut.Find("button.episode-open").Click();
                cut.Find("button.episode-choose").Click();
            }
            else if (open != Open.No)
            {
                cut.Find("button.worklist-row").Click();
                if (open == Open.RowWithAnExtraField) cut.Find("fluent-button.record-add").Click();
            }

            return new Scope(where, MarkupRules.Parse(cut.Markup));
        }
        finally
        {
            context.DisposeAsync().AsTask().GetAwaiter().GetResult();
        }
    }

    private static Func<IElement, bool> Says(string sentence, string selector = ".catalog-state p") =>
        root => root.QuerySelector(selector)?.TextContent.Trim() == sentence;

    private static Func<IElement, bool> Has(string selector) => root => root.QuerySelector(selector) is not null;

    /// <summary>
    /// The editor's states, each with the thing that proves it was REACHED: a scope that rendered the wrong
    /// state would pass every rule below while covering none of what it is named for.
    /// <para>
    /// "No grant" and "a grant" are rendered with a row open: a closed worklist reads the same either way,
    /// because the folder is only ever shown inside the form, so closed they would be one scope twice. The
    /// seventh scope adds one extra field, the only state in which the remove button exists, and the eighth
    /// is the TV page with a series chosen, which is the only state that renders the episode screen's own
    /// headings, groups and controls.
    /// </para>
    /// </summary>
    private static readonly Lazy<IReadOnlyList<(Scope Scope, Func<IElement, bool> Reached)>> Scopes = new(() =>
    [
        (Render("the editor when not local", environment: "Production", waitFor: ""),
            Says(MovieEditor.NotLocalSentence)),
        (Render("the editor while loading", source: new Source { Hold = new TaskCompletionSource() }, waitFor: ""),
            Says(MovieEditor.LoadingSentence)),
        (Render("the editor with a failed fetch", source: new Source { State = CatalogState.Failed },
                waitFor: "button.try-again"),
            Says(MovieEditor.CatalogFailedSentence)),
        (Render("the editor over a synthetic catalog", source: new Source { Fixtures = true }),
            Says(MovieEditor.SyntheticSentence)),
        // The two grant scopes differ in exactly one observable way, the form's grant sentence, so the
        // proof IS that sentence: a row being open is true of both and would let either stand in for the other.
        (Render("the editor ready, no folder granted, one row open", folder: null, open: Open.Row),
            Says(RecordForm.NoFolderSentence, ".record-grant")),
        (Render("the editor ready, folder granted, one row open", open: Open.Row),
            Says("Saving to: " + GrantedFolder, ".record-grant")),
        (Render(ExtraFieldScope, open: Open.RowWithAnExtraField),
            Has("fluent-button.record-remove")),
        // THE TV PAGE, ON A CHOSEN SERIES. No scope above renders the episode screen at all, so without this
        // one its headings, its group role, its labelled-by reference, its described-by ids and its
        // fieldset-and-legend pairs are asserted by nothing: changing both h3s to h5 or to p would be green
        // everywhere. This scope is what makes those contracts reach the markup the episode screen's
        // accessibility ruling prescribes.
        (Render("the TV editor, folder granted, open on a series",
                source: new FilmsAndOneSeries(), open: Open.EpisodeSectionOnASeries, waitFor: "button.episode-open"),
            Has("fieldset.episode-stray")),
    ]);

    private static IReadOnlyList<Scope> EveryScope() => Scopes.Value.Select(s => s.Scope).ToList();

    private static void TheScopesAreTheEightStatesTheyAreNamedFor()
    {
        var scopes = Scopes.Value;

        // Scopes is a hand-written literal, so this count can only change at a visible edit of that list;
        // it will not notice a state rendering wrongly. The loop below is the real guard, and it is what
        // stops two entries standing in for one another.
        Assert.True(scopes.Count == 8,
            "The editor contracts have " + scopes.Count + " scopes, so the list was edited. Eight states "
            + "are covered: not local, loading, failed, synthetic, ready with no grant, ready with a grant, "
            + "a row open with an extra field, and the TV page open on a chosen series. A different "
            + "number means one was added or dropped, and every message and floor here needs re-measuring "
            + "rather than adjusting -- a count that looks arithmetic is where this project's counting "
            + "errors have come from.");

        foreach (var (scope, reached) in scopes)
            Assert.True(reached(scope.Root), scope.Where + " did not reach the state it is named for.");
    }

    private static void Subjects(Func<IElement, int> count, string what, int floor, string whatADropMeans)
    {
        var total = EveryScope().Sum(s => count(s.Root));

        Assert.True(total >= floor,
            "This rule found " + total + " " + what + " across " + EveryScope().Count + " editor scopes. "
            + floor + " were measured, and a rule over fewer is checking less than it reads as checking. "
            + whatADropMeans);
    }

    private static void NoViolations(Func<IElement, IReadOnlyList<string>> rule, string why)
    {
        var found = EveryScope()
            .SelectMany(s => rule(s.Root).Select(v => "  in " + s.Where + ": " + v))
            .ToList();

        Assert.True(found.Count == 0, why + Environment.NewLine + string.Join(Environment.NewLine, found));
    }

    [Fact]
    public void TheScopesReachTheStatesTheyAreNamedFor() => TheScopesAreTheEightStatesTheyAreNamedFor();

    [Fact]
    public void EveryStateOfTheEditorRendersExactlyOneH1()
    {
        TheScopesAreTheEightStatesTheyAreNamedFor();

        Subjects(s => MarkupRules.TopLevelHeadings(s).Count, "<h1>", 8,
            "The heading is outside every branch of each page and so is one per scope, eight; fewer means "
            + "a branch of a page stopped rendering it.");

        NoViolations(MarkupRules.ExactlyOneTopLevelHeading,
            "The editor must render exactly one <h1> in every state: FocusOnNavigate's selector is \"#app h1\".");
    }

    [Fact]
    public void EveryEditorHeadingLevelFollowsTheOneBeforeIt()
    {
        TheScopesAreTheEightStatesTheyAreNamedFor();

        // 10, measured from the tree on 2026-12-21, the day the episode screen's own h2 arrived. Not derived
        // from any earlier number: a count that looks arithmetic is where this project's heading-count errors
        // have come from.
        // RE-MEASURED at 15 the same day, when the eighth scope opened the episode section on a series. While
        // every scope rendered the screen CLOSED this rule only ever saw that always-rendered h2, so the
        // screen's h3 and its two h4s -- the structure the accessibility ruling prescribes -- were compared by
        // nothing, and changing both h4s to h5 or to p was green across the whole suite.
        // RE-MEASURED on 2026-12-29, a drop: the episode screen moved to the TV page, so the eighth scope no
        // longer renders the movie page's worklist around it. Read off the failing run.
        Subjects(s => MarkupRules.AdjacentHeadingPairs(s).Count, "adjacent heading pair", 7,
            "The skip rule loops over these. Fewer means a heading the page or the episode screen used to "
            + "render stopped rendering, and the rule is then comparing less than it reads as comparing.");

        NoViolations(MarkupRules.HeadingLevelsNeverSkipALevel,
            "A heading level skipped on the way down tells a reader navigating by heading that a level "
            + "exists which does not, so the outline they build of the page is wrong (SC 1.3.1).");
    }

    [Fact]
    public void EveryEditorImgHasAnAltAttributeEvenIfEmpty()
    {
        TheScopesAreTheEightStatesTheyAreNamedFor();

        Subjects(s => MarkupRules.Images(s).Count, "<img>", 4,
            "One thumbnail in each of the four scopes that list the film (synthetic and the three with a "
            + "row open). Fewer means a Source here lost its poster path or the "
            + "worklist row stopped emitting the image, and both image contracts are then checking nothing.");

        NoViolations(MarkupRules.EveryImageHasAnAltAttribute,
            "An <img> with no alt attribute makes a screen reader announce the file name.");
    }

    [Fact]
    public void EveryEditorImgHasExplicitWidthAndHeight()
    {
        TheScopesAreTheEightStatesTheyAreNamedFor();

        Subjects(s => MarkupRules.Images(s).Count, "<img>", 4,
            "One thumbnail in each of the four scopes that list the film (synthetic and the three with a "
            + "row open). Fewer means a Source here lost its poster path or the "
            + "worklist row stopped emitting the image, and both image contracts are then checking nothing.");

        NoViolations(MarkupRules.EveryImageHasExplicitWidthAndHeight,
            "Without width and height the user agent cannot reserve the box before the image arrives.");
    }

    [Fact]
    public void NoFocusableWidgetInTheEditorIsNestedInsideAnother()
    {
        TheScopesAreTheEightStatesTheyAreNamedFor();

        // 98, measured from the tree on 2026-12-08 after the match decision replaced two override
        // checkboxes with a radio group: 95 before, +3. NOT derived from the old number -- a count that
        // looks arithmetic is exactly where the 82/85 error came from.
        // RE-MEASURED at 142 on 2026-12-21. The floor had lagged the tree twice over: at seven scopes the
        // tree already held 123, because every Local scope renders the episode screen's own open control, and
        // the eighth scope then brought the section's own selects, boxes and presses. A floor 44 below the
        // tree is 44 controls that could stop rendering as widgets with this rule still green.
        // RE-MEASURED at 118 on 2026-12-24, which is a DROP and the only kind of change that may lower this
        // number: the record form gave up seven override checkboxes, the shortlist option's radio and the
        // candidate ids input, in each of the scopes that open a row. Read off the tree, not subtracted --
        // a count that looks arithmetic is exactly where the 82/85 error came from.
        // RE-MEASURED at 114 on 2026-12-25, a drop again: the episode screen gave up its four override
        // checkboxes, which only the eighth scope renders. Read off the failing run's own report of what
        // the tree holds, and not by taking four off the last figure.
        // RE-MEASURED on 2026-12-29, a drop: the episode screen moved to the TV page, so the eighth scope no
        // longer renders the movie page's worklist around it. Read off the failing run.
        // RE-MEASURED on 2026-12-29 with the editor bar, on every scope but the not-local one.
        Subjects(s => MarkupRules.LeafWidgets(s).Count, "element with a leaf widget role", 122,
            "The nested-widget rule loops over these. Fewer means worklist rows, search, filter or form "
            + "controls stopped rendering as widgets in the ready scopes.");

        NoViolations(MarkupRules.NoFocusableWidgetIsNestedInsideAnother,
            "A focusable control inside another is not reliably announced (SC 4.1.2).");
    }

    [Fact]
    public void EveryEditorInteractiveElementHasAnAccessibleName()
    {
        TheScopesAreTheEightStatesTheyAreNamedFor();

        // 108, measured from the tree on 2026-12-08. The floor said 99 while the tree held 105, so nine
        // controls -- the whole search block and more -- could have stopped rendering with this rule still
        // green. A floor is only a drop detector if it is the number the tree actually has.
        // RE-MEASURED at 158 on 2026-12-21, and the same lesson landed again: at seven scopes the tree held
        // 133 while this said 108, so twenty-five controls could have gone unnoticed. The eighth scope adds
        // the episode section's own chooser, selects, override boxes, field inputs and presses.
        // RE-MEASURED at 140 on 2026-12-24, a DROP for the reason the leaf-widget floor above records: the
        // record form's seven override boxes, the shortlist radio and the candidates input are gone from
        // every scope that opens a row. The episode screen's own boxes were untouched and still counted.
        // RE-MEASURED at 136 on 2026-12-25: those four episode boxes have now gone too, at the owner's own
        // request, and the eighth scope is the only one that rendered them. Read off the failing run's own
        // report of what the tree holds, and not by taking four off the last figure.
        // RE-MEASURED on 2026-12-29, a drop: the episode screen moved to the TV page, so the eighth scope no
        // longer renders the movie page's worklist around it. Read off the failing run.
        // RE-MEASURED on 2026-12-29 with the editor bar, on every scope but the not-local one.
        Subjects(s => MarkupRules.InteractiveElements(s).Count, "interactive element", 142,
            "The accessible-name rule loops over these. Fewer means controls stopped rendering in the ready "
            + "scopes, for instance the whole worklist search block in each of the four scopes that list the "
            + "film; the contract below names the ones that must not go missing.");

        NoViolations(MarkupRules.EveryInteractiveElementHasAnAccessibleName,
            "A control with no accessible name is announced as its role and nothing else (SC 4.1.2).");
    }

    /// <summary>
    /// SC 2.5.3 Label in Name. The editor's controls with an author label over visible text are the
    /// extra-field remove button (text "Remove", aria-label naming the field), which exists only while a row
    /// carries an extra field, and the editor bar's three links (text "Movie", "TV" and "Game", aria-label
    /// naming the page). The remove button's scope is counted on its own, so the contract cannot quietly go
    /// back to looping over the bar alone if that scope loses the field.
    /// </summary>
    [Fact]
    public void TheRemoveButtonSatisfiesLabelInNameAndIsASubject()
    {
        TheScopesAreTheEightStatesTheyAreNamedFor();

        var withField = Scopes.Value.Single(s => s.Scope.Where == ExtraFieldScope).Scope;
        var subjects = MarkupRules.ElementsWhoseLabelReplacesVisibleText(withField.Root);

        Assert.True(subjects.Count >= 4,
            "SC 2.5.3 applies to " + subjects.Count + " control(s) in " + withField.Where + ". There are at "
            + "least four, the extra-field remove button and the bar's three links; fewer means the scope no "
            + "longer opens a row with an extra field or the bar stopped rendering.");

        Subjects(s => MarkupRules.ElementsWhoseLabelReplacesVisibleText(s).Count,
            "control whose author label replaces visible text", 22,
            "The bar's three links in each of the seven local scopes and the one remove button.");

        NoViolations(MarkupRules.AnAriaLabelContainsTheVisibleTextItReplaces,
            "Someone operating the page by voice says the words they can see. If the accessible name does "
            + "not contain the visible text, the spoken command does not match the control.");
    }

    /// <summary>
    /// MEASURED, from the tree on 2026-12-21: across the eight scopes the contracts see 8 headings, 5 images,
    /// 158 interactive elements, 142 leaf widgets, 38 tabindex carriers and 123 failable id references, and
    /// each rule above holds its own floor at that number. Five of those floors had fallen behind the tree
    /// before the eighth scope was added, which is the drift a hand-maintained floor has and the reason every
    /// one of them was re-measured here rather than adjusted.
    /// A floor survives one control being swapped for another and a
    /// whole block vanishing only if the block is large enough to move it, so the controls the worklist and
    /// form are built around are NAMED here as well. The case this exists for: the search block closes before
    /// the list, so deleting it left every wait-for-the-list satisfied and every row clickable while taking
    /// about 24 controls and two label references per scope out of four scopes.
    /// </summary>
    [Fact]
    public void TheContractsCanSeeTheEditorsOwnControlsByName()
    {
        TheScopesAreTheEightStatesTheyAreNamedFor();

        var listed = Scopes.Value.Where(s => s.Scope.Root.QuerySelector("ul.worklist") is not null)
            .Select(s => s.Scope).ToList();

        Assert.True(listed.Count == 4,
            "Four scopes list the film, and " + listed.Count + " do. Fewer means a ready scope stopped "
            + "reaching the worklist, and the named controls below would be looked for in fewer places.");

        foreach (var scope in listed)
        {
            var controls = MarkupRules.InteractiveElements(scope.Root);
            var references = MarkupRules.FailableIdReferences(scope.Root);

            Assert.True(controls.Any(e => e.Id == "worklist-query"), scope.Where + " lost the search input.");
            Assert.True(controls.Any(e => e.Id == "worklist-sort"), scope.Where + " lost the sort select.");
            Assert.True(controls.Count(e => e.GetAttribute("name") == "worklist-band") == 5,
                scope.Where + " should offer five band radios.");
            Assert.True(controls.Any(e => e.ClassList.Contains("worklist-row")), scope.Where + " lost its row.");

            foreach (var id in new[] { "worklist-query", "worklist-sort" })
                Assert.True(references.Any(r => r.Attribute == "for" && r.Id == id),
                    scope.Where + " has no label pointing at #" + id + ".");
        }

        foreach (var scope in listed.Where(s => s.Root.QuerySelector("button.worklist-row[aria-expanded=true]") is not null))
            Assert.True(
                MarkupRules.InteractiveElements(scope.Root).Any(e => e.ClassList.Contains("record-save")),
                scope.Where + " has a row open and no save button.");
    }

    [Fact]
    public void NoEditorElementHasAPositiveTabIndex()
    {
        TheScopesAreTheEightStatesTheyAreNamedFor();

        // 20, and re-measured at 20 after the match decision: the radio group adds no focus target with a
        // tabindex of its own, because a radio group's focus is the platform's to manage.
        // RE-MEASURED at 38 on 2026-12-21. This message used to enumerate its whole composition and had
        // stopped accounting for the episode screen's own state paragraph, which every Local scope renders:
        // the tree held 32 at seven scopes while this said 20. The eighth scope adds the section's per-row
        // and per-episode outcome paragraphs and the episode panel itself.
        // RE-MEASURED on 2026-12-29, a drop: the episode screen moved to the TV page, so the eighth scope no
        // longer renders the movie page's worklist around it. Read off the failing run.
        Subjects(s => MarkupRules.ElementsWithATabIndex(s).Count, "element with a tabindex", 31,
            "Each page's heading carries tabindex minus one in every state, as do the movie page's state "
            + "container and the episode screen's own state paragraph, and the worklist, the open forms "
            + "and the episode screen's outcome paragraphs and episode panel add the rest. "
            + "Fewer means a focus target lost its tabindex, and the positive-tabindex rule is then reading "
            + "less of the page.");

        NoViolations(MarkupRules.NoElementHasAPositiveTabIndex,
            "A positive tabindex jumps an element ahead of document order for the whole page.");
    }

    [Fact]
    public void EveryEditorIdReferenceResolvesToAnIdInTheSameRender()
    {
        TheScopesAreTheEightStatesTheyAreNamedFor();

        // 94, RE-MEASURED after the match decision rather than derived: 85 before, +9. The two override
        // checkboxes it removed were wrapping labels with no for attribute, so they held no reference, and
        // the consequence paragraph it MOVED kept its id and its one reference. What it ADDED is three per
        // open-row scope -- the two governed fields' "saved only while" sentences and the one description on
        // the option that clears both boxes -- across the three such scopes.
        //
        // 85, MEASURED 2026-12-08, and the three it gained are the disclosure panel's own aria-labelledby --
        // one per open-row scope, and there are three such scopes. It read 82 until then, and that number was
        // taken while the panel's attribute was renamed: the array and the markup both said aria-labeledby,
        // so the reference matched and was counted, and the floor recorded the count of a live defect.
        //
        // WHICH MEANS THIS FLOOR WAS NOT THE LOCKSTEP DETECTOR IT LOOKED LIKE. Fixing the array without the
        // markup takes the total to exactly 82 -- measured, not reasoned -- and `total >= floor` passes on
        // equality, so a half-fix would have gone through green. The headroom happened to equal the panel's
        // own reference count. The real detectors are EveryAriaAttributeInTheEditorIsARealAriaAttribute for
        // the markup side and MarkupRuleTests' IdReferenceAttributes check for the array side; this floor
        // only answers "is the rule still looking at the references it was written for".
        // RE-MEASURED at 123 on 2026-12-21: 109 at seven scopes, where this floor still said 94, and the
        // eighth scope adds the episode section's own label, description and group-name references.
        // RE-MEASURED at 87 on 2026-12-24, and the drop is a real loss rather than a rule gone blind: the
        // nine fields' aria-describedby came off when the boxes became Fluent (see AriaAttributeFloor). Both
        // 123 and 87 were read off the run.
        //
        // THE BREAKDOWN THAT USED TO STAND HERE WAS WRONG, AND IT IS NOT REPLACED WITH ANOTHER, because no
        // breakdown derived from the diff closes. Its two errors, both checkable from this tree:
        //   * It counted the nine `for` attributes as part of the loss while also saying this walk still sees
        //     them. "for" is in MarkupRules.IdReferenceAttributes and is read on `label`, and the label
        //     FluentTextInput renders still carries it -- RecordFormTests.EveryInputHasARealLabelThatResolves
        //     resolves a label[for] for every one of the twelve Fluent boxes. Those nine still resolve and
        //     are still counted, so they cannot be any part of a LOSS.
        //   * It said "twenty-seven describedby", which is one id per field per scope. This rule counts ONE
        //     ENTRY PER ID, and the deleted DescribedBy(slug, field) emitted 13 per open-row scope: nine
        //     state ids, "governed" for each of the two governed fields, and "decides" and "format" for the
        //     shortlist. Thirteen across three scopes is 39 -- not 27, and not 36.
        // 39 against a measured drop of 36 does not balance, and nothing in the diff accounts for the three.
        // Reconstructing it would take this same rule RUN at d79138d, which is a measurement and not a
        // reading of a diff, and nobody has run it. So the number to reason from is the one from the run, and
        // what this floor is for is unchanged and is stated above: "is the rule still looking at the
        // references it was written for". It is not, and never was, a lockstep detector.
        // RE-MEASURED at 84 on 2026-12-24, and this drop of three DOES close, which is why it is written out
        // where the one above is not: the candidate ids input went, taking the label[for] FluentTextInput
        // renders for it, and exactly three of the eight scopes open a record row. Nothing else in this count
        // moved. The shortlist option's radio was never in it -- its ninety-word paragraph was deliberately
        // not on that radio's described-by, for the reason recorded beside the markup -- and the seven
        // override boxes were not either, because their words were a WRAPPING label, which carries no `for`.
        // Read off the run all the same, and checked against the diff rather than derived from it.
        // RE-MEASURED on 2026-12-29, a drop: the episode screen moved to the TV page, so the eighth scope no
        // longer renders the movie page's worklist around it. Read off the failing run.
        Subjects(s => MarkupRules.FailableIdReferences(s).Count, "id reference the rule can fail on", 82,
            "The labels, descriptions and aria-controls in the worklist and the open forms are the "
            + "references. Fewer means a label or description was removed, so whatever it provided is no "
            + "longer checked to resolve; losing the search block alone takes two per ready scope.");

        NoViolations(MarkupRules.EveryIdReferenceResolves,
            "An attribute pointing at an id that is not in the render is silently ignored, so whatever it "
            + "was providing is simply absent.");
    }

    /// <remarks>
    /// THE EDITOR IS WHY THIS RULE IS STATIC, but not because a browser could never reach it -- an earlier
    /// version of this remark said that and overstated it, which is the same failure as the floor below.
    /// axe's aria-valid-attr is a wcag2a rule and the gate asserts that tag, so a browser WOULD catch a
    /// misspelled attribute. What is true: the CI gate does not reach the editor as it is pointed today,
    /// because MovieLibrary.Web references the editor in Debug alone while the gate publishes Release, so
    /// there is no editor assembly and no route in the scanned payload. That is how the gate is aimed, not a
    /// law of the harness -- A11Y_BASE_URL (Harness/Gate.cs) points the browser at any running server and
    /// bypasses the static host entirely, and the editor has been scanned that way twice by hand.
    /// <para>
    /// What this test gives that those scans do not: it runs on every build, in Release, over all EIGHT
    /// states, with no publish, no server and no Debug artefact. Eight is what
    /// TheScopesAreTheEightStatesTheyAreNamedFor asserts and what every other number in this file was
    /// re-measured against; this sentence said seven from before the eighth scope went in. And it exists for a defect a scan DID catch
    /// and a gate would have swallowed -- see the history in MarkupRules.EveryAriaAttributeIsARealOne: the
    /// attribute was written correctly, proved correct by one of those scans, and then renamed by a
    /// repo-wide American-English spelling pass.
    /// </para>
    /// </remarks>
    [Fact]
    public void EveryAriaAttributeInTheEditorIsARealAriaAttribute()
    {
        TheScopesAreTheEightStatesTheyAreNamedFor();

        // RE-MEASURED on 2026-12-29 with the editor bar, on every scope but the not-local one.
        Subjects(s => MarkupRules.ElementsWithAnAriaAttribute(s).Count, "element carrying an aria- attribute",
            AriaAttributeFloor,
            "The worklist rows, the open panel and the form's own controls carry them. Fewer means a state "
            + "stopped rendering what it is named for, and the rule is then reading less of the editor.");

        NoViolations(MarkupRules.EveryAriaAttributeIsARealOne,
            "An attribute whose name is not an ARIA attribute is an error nowhere -- unknown attributes are "
            + "legal -- so whatever it was meant to provide is absent and silent.");
    }

    /// <summary>
    /// Measured across the seven scopes on 2026-12-08, not guessed: 42 elements carry an aria- attribute. A
    /// floor over ELEMENTS INSPECTED and not over violations found, because a floor over violations reads zero
    /// the moment the misspelling is fixed and the rule then checks nothing for ever while printing green.
    /// </summary>
    /// <remarks>
    /// 45 as re-measured the same day, after the match decision: 42 before, and the three it gained are one
    /// aria-describedby per open-row scope, on the option that clears both boxes. The radio group itself adds
    /// nothing, which is the point of using a fieldset, a legend and real radios rather than ARIA -- and the
    /// three were re-measured rather than reasoned about, because the whole value of a floor is that it is
    /// the tree's own number and not a number that looks derivable.
    /// <para>
    /// 57, re-measured on 2026-12-21 across the eight scopes. It read 51 at seven, so this floor had fallen
    /// six behind on its own; the eighth scope adds the episode section's described-by references and its
    /// panel's labelled-by.
    /// </para>
    /// <para>
    /// 30, RE-MEASURED ON 2026-12-24, AND THE DROP IS THE POINT OF THE RULE RATHER THAN A FAILURE OF IT.
    /// The record form's nine fields each carried an <c>aria-describedby</c>; they are
    /// <c>FluentTextInput</c> now, whose real input is in a shadow root that no page-level id reference can
    /// cross, so the attribute came off all nine with the owner's agreement -- RecordForm.razor carries the
    /// reason. Three open-row scopes times nine is the twenty-seven this lost. The floor is lowered rather
    /// than the loss hidden, and it is lowered to what the tree really holds: the number is from the run,
    /// not from the arithmetic, which happens to agree.
    /// </para>
    /// <para>
    /// 29, re-measured on 2026-12-29: the episode screen moved to the TV page, so the eighth scope no longer
    /// renders the movie page's worklist around it.
    /// </para>
    /// <para>
    /// 57, re-measured on 2026-12-29 with the editor bar: the 29 and four more in each of the seven local
    /// scopes, which are the bar's landmark and its three links.
    /// </para>
    /// </remarks>
    private const int AriaAttributeFloor = 57;

    /// <remarks>
    /// THE EDITOR IS WHERE THIS DEFECT ACTUALLY HAPPENED, which is why the rule exists and why the floor is
    /// so small. <c>Worklist.razor</c>'s disclosure panel was a bare
    /// <c>&lt;div tabindex="-1" aria-labelledby="..."&gt;</c> for eight days: role generic, which forbids a
    /// name, so the record's title was computed and dropped while the panel's focus move (then
    /// <c>TryFocus</c>, now <c>EditorFocus.Outright</c>) landed on it. A
    /// hand-run axe scan found it (as an INCOMPLETE, which <c>AxeScan.IncompleteIsAFailure</c> does not cover
    /// for this rule), the fix at 301087a added <c>role="group"</c>, and nothing in any build would have
    /// caught it. This is the build-time rule that now would.
    /// </remarks>
    [Fact]
    public void EveryNameInTheEditorSitsOnARoleThatPermitsIt()
    {
        TheScopesAreTheEightStatesTheyAreNamedFor();

        Subjects(s => MarkupRules.ElementsWithANamingAttribute(s).Count,
            "element carrying aria-label or aria-labelledby", NamingAttributeFloor,
            "The worklist panel's own aria-labelledby is one per open-row scope, the remove control's "
            + "aria-label is the fourth and the episode panel's labelled-by is the fifth; the editor bar's "
            + "landmark and three links are four more in each of the seven local scopes. Fewer means a panel "
            + "stopped naming itself, which is the defect this rule exists for, or a state stopped rendering "
            + "an open row, an open episode section or the bar.");

        NoViolations(MarkupRules.EveryNamingAttributeSitsOnARoleThatPermitsOne,
            "A name on a role that forbids one is computed and then dropped, so the element arrives silent "
            + "while the markup reads correctly and nothing anywhere reports an error.");
    }

    /// <summary>
    /// Measured across the eight scopes on 2026-12-21: five elements carry a naming attribute -- the
    /// worklist's disclosure panel in each of the three open-row scopes, the remove control in the one scope
    /// that has an extra field to remove, and the episode screen's own episode panel in the scope that opens
    /// the episode section. It read four across seven scopes, which is what it was measured at on 2026-12-08.
    /// </summary>
    /// <remarks>
    /// THE BAR IS MOST OF THE FIGURE BELOW: re-measured on 2026-12-29, its landmark and three links in each
    /// local scope. Outside it the editor names almost nothing by hand: every
    /// field has a real label, every group a real legend, and both are read by the host language rather than
    /// by an ARIA attribute. The two places that could not use a label -- a focusable container and an
    /// icon-free control whose own text would repeat the field's -- are hand-named, and one of those two was
    /// where the name was being dropped. Outside the bar the five are the whole population, and the
    /// fifth is the same shape as the first: a focusable container that no label can name.
    /// </remarks>
    private const int NamingAttributeFloor = 33;

    /// <remarks>
    /// The role half, in the project where a mangled role token would do the most damage: the editor's
    /// panel carries <c>role="group"</c> for one reason only -- to make the name it was given exposable --
    /// and <c>role="gruop"</c> would read as a passing rule while putting the 301087a defect straight back.
    /// </remarks>
    [Fact]
    public void EveryRoleInTheEditorIsARealRole()
    {
        TheScopesAreTheEightStatesTheyAreNamedFor();

        Subjects(s => MarkupRules.ElementsWithARole(s).Count, "element carrying a role attribute",
            RoleFloor,
            "The worklist's own role=\"list\", the editor bar's, the open worklist panel's role=\"group\" "
            + "and the episode screen's episode panel's are the subjects. Fewer means one of them went, and "
            + "each group role is what makes that panel's name exposable at all.");

        NoViolations(MarkupRules.EveryRoleIsARealRole,
            "A token that is not a role is ignored by ARIA and reported by nothing, so the element keeps "
            + "its implicit role and whatever the role was for is silently absent.");
    }

    /// <summary>
    /// Measured across the eight scopes on 2026-12-21: nine elements declare a role. One per scope that
    /// renders the worklist (its <c>role="list"</c>), which is five of the eight, a second in each of the
    /// three open-row scopes (the worklist panel's <c>role="group"</c>), and the episode screen's own episode
    /// panel (the same role, for the same reason) in the scope that opens the episode section. It read seven
    /// across seven scopes, which is what it was measured at on 2026-12-08. It fell to eight on 2026-12-29,
    /// when the episode screen moved to the TV page and the eighth scope stopped rendering a worklist and its
    /// list role. Fifteen since the editor bar, the same day: those eight and the bar's <c>role="list"</c> in
    /// each of the seven local scopes.
    /// </summary>
    private const int RoleFloor = 15;
}
