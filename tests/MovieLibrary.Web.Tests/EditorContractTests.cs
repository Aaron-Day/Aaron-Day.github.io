using AngleSharp.Dom;
using Bunit;
using Microsoft.AspNetCore.Components.WebAssembly.Hosting;
using Microsoft.Extensions.DependencyInjection;
using MovieLibrary.Core.Models;
using MovieLibrary.Core.Store;
using MovieLibrary.Web.Editor;
using MovieLibrary.Web.Editor.Components;
using MovieLibrary.Web.Editor.Pages;
using MovieLibrary.Web.Editor.Store;

namespace MovieLibrary.Web.Tests;

/// <summary>
/// The editor's markup under the same <see cref="MarkupRules"/> the public pages answer to: "exempt from
/// nothing". MarkupContractTests cannot reach it, by design -- its scopes are the addresses the SITE serves,
/// AppUnderTest reflects over the web assembly alone, and splicing "/editor" in would break the identity
/// "addresses + 2 = scopes" and the two skip guards, which are claims about the web app's markup and stay
/// true. So the editor has its own scopes here, rendered directly with RecordEditor as the root, exactly as
/// the other editor test classes do (it needs no router and no route; the test project references the
/// editor unconditionally, so these contracts run in Release as well, which spec 8.5 "exempt from
/// nothing" requires), and the same house pattern: every rule asserts its subject set has a measured floor
/// first, because a loop over nothing passes.
/// <para>
/// Heading ORDER is a contract here, and the paragraph this one replaces was false. It said the editor has
/// exactly one heading in its whole markup, so there was no adjacent pair to compare: the page renders an h1
/// and two h2s of its own, the episode screen adds a third h2 always and an h3 with two h4s under it once a
/// series is open. There were always pairs, and while that paragraph stood it was the stated reason heading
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

    private enum Open { No, Row, RowWithAnExtraField }

    /// <summary>The folder the granted scopes are given, and so the name the granted sentence must carry.</summary>
    private const string GrantedFolder = "MovieLibrary";

    private const string ExtraFieldScope = "the editor ready, folder granted, a row open with an extra field";

    private static Scope Render(
        string where, string environment = "Development", Source? source = null, string? folder = GrantedFolder,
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

            var cut = EditorPage.Render(context);
            if (waitFor.Length > 0) cut.WaitForState(() => cut.FindAll(waitFor).Count > 0);

            if (open != Open.No)
            {
                cut.Find("button.worklist-row").Click();
                if (open == Open.RowWithAnExtraField) cut.Find("button.record-add").Click();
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
    /// last scope adds one extra field, the only state in which the remove button exists.
    /// </para>
    /// </summary>
    private static readonly Lazy<IReadOnlyList<(Scope Scope, Func<IElement, bool> Reached)>> Scopes = new(() =>
    [
        (Render("the editor when not local", environment: "Production", waitFor: ""),
            Says(RecordEditor.NotLocalSentence)),
        (Render("the editor while loading", source: new Source { Hold = new TaskCompletionSource() }, waitFor: ""),
            Says(RecordEditor.LoadingSentence)),
        (Render("the editor with a failed fetch", source: new Source { State = CatalogState.Failed },
                waitFor: "button.try-again"),
            Says(RecordEditor.CatalogFailedSentence)),
        (Render("the editor over a synthetic catalog", source: new Source { Fixtures = true }),
            Says(RecordEditor.SyntheticSentence)),
        // The two grant scopes differ in exactly one observable way, the form's grant sentence, so the
        // proof IS that sentence: a row being open is true of both and would let either stand in for the other.
        (Render("the editor ready, no folder granted, one row open", folder: null, open: Open.Row),
            Says(RecordForm.NoFolderSentence, ".record-grant")),
        (Render("the editor ready, folder granted, one row open", open: Open.Row),
            Says("Saving to: " + GrantedFolder, ".record-grant")),
        (Render(ExtraFieldScope, open: Open.RowWithAnExtraField),
            Has("button.record-remove")),
    ]);

    private static IReadOnlyList<Scope> EveryScope() => Scopes.Value.Select(s => s.Scope).ToList();

    private static void TheScopesAreTheSevenStatesTheyAreNamedFor()
    {
        var scopes = Scopes.Value;

        // Scopes is a hand-written literal, so this count can only change at a visible edit of that list;
        // it will not notice a state rendering wrongly. The loop below is the real guard, and it is what
        // stops two entries standing in for one another.
        Assert.True(scopes.Count == 7,
            "The editor contracts have " + scopes.Count + " scopes, so the list was edited. Seven states "
            + "are covered: not local, loading, failed, synthetic, ready with no grant, ready with a grant, "
            + "and a row open with an extra field. A different number means one was added or dropped, and "
            + "every message here that says seven needs the same edit.");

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
    public void TheScopesReachTheStatesTheyAreNamedFor() => TheScopesAreTheSevenStatesTheyAreNamedFor();

    [Fact]
    public void EveryStateOfTheEditorRendersExactlyOneH1()
    {
        TheScopesAreTheSevenStatesTheyAreNamedFor();

        Subjects(s => MarkupRules.TopLevelHeadings(s).Count, "<h1>", 7,
            "The heading is outside every branch of RecordEditor and so is one per scope, seven; fewer means "
            + "a branch of the page stopped rendering it.");

        NoViolations(MarkupRules.ExactlyOneTopLevelHeading,
            "The editor must render exactly one <h1> in every state: FocusOnNavigate's selector is \"#app h1\".");
    }

    [Fact]
    public void EveryEditorHeadingLevelFollowsTheOneBeforeIt()
    {
        TheScopesAreTheSevenStatesTheyAreNamedFor();

        // 10, measured from the tree on 2026-12-21, the day the episode screen's own h2 arrived. Not derived
        // from any earlier number: a count that looks arithmetic is where this project's heading-count errors
        // have come from.
        Subjects(s => MarkupRules.AdjacentHeadingPairs(s).Count, "adjacent heading pair", 10,
            "The skip rule loops over these. Fewer means a heading the page or the episode screen used to "
            + "render stopped rendering, and the rule is then comparing less than it reads as comparing.");

        NoViolations(MarkupRules.HeadingLevelsNeverSkipALevel,
            "A heading level skipped on the way down tells a reader navigating by heading that a level "
            + "exists which does not, so the outline they build of the page is wrong (SC 1.3.1).");
    }

    [Fact]
    public void EveryEditorImgHasAnAltAttributeEvenIfEmpty()
    {
        TheScopesAreTheSevenStatesTheyAreNamedFor();

        Subjects(s => MarkupRules.Images(s).Count, "<img>", 4,
            "One thumbnail in each of the four scopes that list the film (synthetic, and the three with a row "
            + "open). Fewer means the Source here lost its poster path or the worklist row stopped emitting "
            + "the image, and both image contracts are then checking nothing.");

        NoViolations(MarkupRules.EveryImageHasAnAltAttribute,
            "An <img> with no alt attribute makes a screen reader announce the file name.");
    }

    [Fact]
    public void EveryEditorImgHasExplicitWidthAndHeight()
    {
        TheScopesAreTheSevenStatesTheyAreNamedFor();

        Subjects(s => MarkupRules.Images(s).Count, "<img>", 4,
            "One thumbnail in each of the four scopes that list the film (synthetic, and the three with a row "
            + "open). Fewer means the Source here lost its poster path or the worklist row stopped emitting "
            + "the image, and both image contracts are then checking nothing.");

        NoViolations(MarkupRules.EveryImageHasExplicitWidthAndHeight,
            "Without width and height the user agent cannot reserve the box before the image arrives.");
    }

    [Fact]
    public void NoFocusableWidgetInTheEditorIsNestedInsideAnother()
    {
        TheScopesAreTheSevenStatesTheyAreNamedFor();

        // 98, measured from the tree on 2026-12-08 after the match decision replaced two override
        // checkboxes with a radio group: 95 before, +3. NOT derived from the old number -- a count that
        // looks arithmetic is exactly where the 82/85 error came from.
        Subjects(s => MarkupRules.LeafWidgets(s).Count, "element with a leaf widget role", 98,
            "The nested-widget rule loops over these. Fewer means worklist rows, search, filter or form "
            + "controls stopped rendering as widgets in the ready scopes.");

        NoViolations(MarkupRules.NoFocusableWidgetIsNestedInsideAnother,
            "A focusable control inside another is not reliably announced (SC 4.1.2).");
    }

    [Fact]
    public void EveryEditorInteractiveElementHasAnAccessibleName()
    {
        TheScopesAreTheSevenStatesTheyAreNamedFor();

        // 108, measured from the tree on 2026-12-08. The floor said 99 while the tree held 105, so nine
        // controls -- the whole search block and more -- could have stopped rendering with this rule still
        // green. A floor is only a drop detector if it is the number the tree actually has.
        Subjects(s => MarkupRules.InteractiveElements(s).Count, "interactive element", 108,
            "The accessible-name rule loops over these. Fewer means controls stopped rendering in the ready "
            + "scopes, for instance the whole worklist search block (24 of the 108); the contract below "
            + "names the ones that must not go missing.");

        NoViolations(MarkupRules.EveryInteractiveElementHasAnAccessibleName,
            "A control with no accessible name is announced as its role and nothing else (SC 4.1.2).");
    }

    /// <summary>
    /// SC 2.5.3 Label in Name. The editor's one control with an author label over visible text is the
    /// extra-field remove button (text "Remove", aria-label naming the field), and it exists only while a
    /// row carries an extra field. The count is asserted for THAT scope on its own, so the contract cannot
    /// quietly go back to looping over nothing if the scope loses the field.
    /// </summary>
    [Fact]
    public void TheRemoveButtonSatisfiesLabelInNameAndIsASubject()
    {
        TheScopesAreTheSevenStatesTheyAreNamedFor();

        var withField = Scopes.Value.Single(s => s.Scope.Where == ExtraFieldScope).Scope;
        var subjects = MarkupRules.ElementsWhoseLabelReplacesVisibleText(withField.Root);

        Assert.True(subjects.Count >= 1,
            "SC 2.5.3 applies to " + subjects.Count + " control(s) in " + withField.Where + ". There is at "
            + "least one, the extra-field remove button; none means the scope no longer opens a row with an "
            + "extra field, and the rule below would pass over an empty set.");

        NoViolations(MarkupRules.AnAriaLabelContainsTheVisibleTextItReplaces,
            "Someone operating the page by voice says the words they can see. If the accessible name does "
            + "not contain the visible text, the spoken command does not match the control.");
    }

    /// <summary>
    /// MEASURED, from the tree: across the seven scopes the contracts see 7 headings, 4 images, 99 interactive
    /// elements, 95 leaf widgets, 20 tabindex carriers and 82 failable id references, and each rule above
    /// holds its own floor at that number. A floor survives one control being swapped for another and a
    /// whole block vanishing only if the block is large enough to move it, so the controls the worklist and
    /// form are built around are NAMED here as well. The case this exists for: the search block closes before
    /// the list, so deleting it left every wait-for-the-list satisfied and every row clickable while taking
    /// about 24 controls and two label references per scope out of four scopes.
    /// </summary>
    [Fact]
    public void TheContractsCanSeeTheEditorsOwnControlsByName()
    {
        TheScopesAreTheSevenStatesTheyAreNamedFor();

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
        TheScopesAreTheSevenStatesTheyAreNamedFor();

        // 20, and re-measured at 20 after the match decision: the radio group adds no focus target with a
        // tabindex of its own, because a radio group's focus is the platform's to manage.
        Subjects(s => MarkupRules.ElementsWithATabIndex(s).Count, "element with a tabindex", 20,
            "The heading and the state container carry tabindex minus one in every state, and the worklist "
            + "and form add the rest. Fewer means a focus target lost its tabindex, and the positive-tabindex "
            + "rule is then reading less of the page.");

        NoViolations(MarkupRules.NoElementHasAPositiveTabIndex,
            "A positive tabindex jumps an element ahead of document order for the whole page.");
    }

    [Fact]
    public void EveryEditorIdReferenceResolvesToAnIdInTheSameRender()
    {
        TheScopesAreTheSevenStatesTheyAreNamedFor();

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
        Subjects(s => MarkupRules.FailableIdReferences(s).Count, "id reference the rule can fail on", 94,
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
    /// What this test gives that those scans do not: it runs on every build, in Release, over all seven
    /// states, with no publish, no server and no Debug artefact. And it exists for a defect a scan DID catch
    /// and a gate would have swallowed -- see the history in MarkupRules.EveryAriaAttributeIsARealOne: the
    /// attribute was written correctly, proved correct by one of those scans, and then renamed by a
    /// repo-wide American-English spelling pass.
    /// </para>
    /// </remarks>
    [Fact]
    public void EveryAriaAttributeInTheEditorIsARealAriaAttribute()
    {
        TheScopesAreTheSevenStatesTheyAreNamedFor();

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
    /// </remarks>
    private const int AriaAttributeFloor = 45;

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
        TheScopesAreTheSevenStatesTheyAreNamedFor();

        Subjects(s => MarkupRules.ElementsWithANamingAttribute(s).Count,
            "element carrying aria-label or aria-labelledby", NamingAttributeFloor,
            "The panel's own aria-labelledby is one per open-row scope and the remove control's aria-label "
            + "is the fourth. Fewer means the panel stopped naming itself, which is the defect this rule "
            + "exists for, or a state stopped rendering an open row at all.");

        NoViolations(MarkupRules.EveryNamingAttributeSitsOnARoleThatPermitsOne,
            "A name on a role that forbids one is computed and then dropped, so the element arrives silent "
            + "while the markup reads correctly and nothing anywhere reports an error.");
    }

    /// <summary>
    /// Measured across the seven scopes on 2026-12-08: four elements carry a naming attribute -- the
    /// disclosure panel in each of the three open-row scopes, and the remove control in the one scope that
    /// has an extra field to remove.
    /// </summary>
    /// <remarks>
    /// FOUR IS THE POINT, not a thin floor to apologise for. The editor names almost nothing by hand: every
    /// field has a real label, every group a real legend, and both are read by the host language rather than
    /// by an ARIA attribute. The two places that could not use a label -- a focusable container and an
    /// icon-free control whose own text would repeat the field's -- are hand-named, and one of those two was
    /// where the name was being dropped. A rule over four subjects is covering the whole population.
    /// </remarks>
    private const int NamingAttributeFloor = 4;

    /// <remarks>
    /// The role half, in the project where a mangled role token would do the most damage: the editor's
    /// panel carries <c>role="group"</c> for one reason only -- to make the name it was given exposable --
    /// and <c>role="gruop"</c> would read as a passing rule while putting the 301087a defect straight back.
    /// </remarks>
    [Fact]
    public void EveryRoleInTheEditorIsARealRole()
    {
        TheScopesAreTheSevenStatesTheyAreNamedFor();

        Subjects(s => MarkupRules.ElementsWithARole(s).Count, "element carrying a role attribute",
            RoleFloor,
            "The worklist's own role=\"list\" and the open panel's role=\"group\" are the subjects. Fewer "
            + "means one of the two went, and the panel's is what makes its name exposable at all.");

        NoViolations(MarkupRules.EveryRoleIsARealRole,
            "A token that is not a role is ignored by ARIA and reported by nothing, so the element keeps "
            + "its implicit role and whatever the role was for is silently absent.");
    }

    /// <summary>
    /// Measured across the seven scopes on 2026-12-08: seven elements declare a role. One per scope that
    /// renders the worklist (its <c>role="list"</c>) and a second in each of the three open-row scopes (the
    /// panel's <c>role="group"</c>).
    /// </summary>
    private const int RoleFloor = 7;
}
