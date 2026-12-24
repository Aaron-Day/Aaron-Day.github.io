using AngleSharp.Dom;
using Bunit;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.DependencyInjection;
using MovieLibrary.Core.Store;
using MovieLibrary.Web.Editor;
using MovieLibrary.Web.Editor.Components;
using MovieLibrary.Web.Editor.Store;

namespace MovieLibrary.Web.Tests;

/// <summary>
/// The form inside the open row, rendered on its own. Every assertion is a fact a keyboard or a screen reader
/// meets: a label that really resolves, a state sentence that is really referenced, an error that is announced
/// both ways, and no control at all where nothing can be edited.
/// </summary>
public sealed class RecordFormTests
{
    /// <summary>A matched key, so every id in the form is proved to survive beginning with a digit.</summary>
    private const string K = "550-139";

    private static readonly MovieLibrary.Core.Models.MovieRecord Movie =
        EditorCatalogTests.Film(550, "Fight Club", 139, 0.5, "David Fincher");

    private static string Id(string rest) => $"row-{K}-{rest}";

    private sealed class Harness : IAsyncDisposable
    {
        public BunitContext Context { get; } = new();

        public int Saves { get; private set; }

        public int Grants { get; private set; }

        public Harness()
        {
            Context.JSInterop.Mode = JSRuntimeMode.Loose;
            Context.Services.AddSingleton<IStatusRegion>(new EditorShellTests.SilentRegion());
            Context.Services.AddScoped<MovieLibrary.Web.Editor.Tmdb.TokenHolder>();
            Context.Services.AddScoped<MovieLibrary.Web.Editor.Tmdb.EditorTmdbClient>();
        }

        public IRenderedComponent<RecordForm> Render(
            RecordDraft draft, bool editable = true, bool api = true, string? folder = "MovieLibrary",
            StoreReading store = StoreReading.Read, bool saving = false, string outcome = "",
            FilmEntry? entry = null) =>
            Context.Render<RecordForm>(p => p
                .Add(f => f.Row, new WorklistRow(Movie, new string('a', 40), MovieLibrary.Core.Matching.Confidence.Uncertain, "x", entry))
                .Add(f => f.Draft, draft)
                .Add(f => f.Editable, editable)
                .Add(f => f.ApiSupported, api)
                .Add(f => f.FolderName, folder)
                .Add(f => f.Store, store)
                .Add(f => f.Saving, saving)
                .Add(f => f.Outcome, outcome)
                .Add(f => f.Save, () => Saves++)
                .Add(f => f.ChooseFolder, () => Grants++));

        public ValueTask DisposeAsync() => Context.DisposeAsync();
    }

    private static RecordDraft Draft(RecordOverride? saved = null) => RecordDraft.For(Movie, saved);

    /// <summary>Every input that holds a value, as against the override checkboxes and the chooser's radios.</summary>
    /// <remarks>
    /// The lookup panel's two text boxes (the token and the query) are NOT draft fields: they carry no state
    /// sentence and write nothing to the draft, so they are excluded here and counted on their own where a
    /// test needs the raw total. Text inputs went from 9 to 11 when the panel arrived, on purpose.
    /// </remarks>
    private static IReadOnlyList<IElement> ValueInputs(IRenderedComponent<RecordForm> cut) =>
        cut.FindAll("input").Where(i => i.GetAttribute("type") == "text" && !(i.Id ?? "").Contains("-lookup-")).ToList();

    [Fact]
    public async Task EveryInputHasARealLabelThatResolves()
    {
        await using var h = new Harness();
        var draft = Draft(new RecordOverride(Candidates: [807, 808], Runtime: 139));
        draft.AddExtra();
        var cut = h.Render(draft);

        var inputs = cut.FindAll("input");
        Assert.NotEmpty(inputs);

        // The relation DIRECTLY, and never through MarkupRules.AccessibleName: that helper accepts a
        // placeholder as a last resort, exactly as the HTML accessible name computation does, so a
        // placeholder-only input passes it and the test would not catch the thing it exists to catch.
        foreach (var input in inputs)
        {
            var byFor = cut.FindAll("label[for]").Any(l => l.GetAttribute("for") == input.Id);
            var wrapping = input.Closest("label") is not null;

            Assert.True(byFor || wrapping, MarkupRules.Describe(input) + " has no label pointing at it.");
            Assert.False(input.HasAttribute("placeholder"), MarkupRules.Describe(input) + " has a placeholder.");
        }
    }

    [Fact]
    public async Task TheFieldsAreGroupedAndEveryGroupHasALegend()
    {
        await using var h = new Harness();
        var draft = Draft(new RecordOverride(Candidates: [807], Runtime: 139));
        draft.AddExtra();
        var cut = h.Render(draft);

        var legends = cut.FindAll("fieldset > legend").Select(l => l.TextContent.Trim()).ToList();

        foreach (var named in new[] { "Match", "Titles", "Facts", "Source", "Extra fields" })
            Assert.Contains(named, legends);

        // NEVER an exact count: A29 adds a fieldset per extras row and the chooser adds another.
        Assert.All(cut.FindAll("fieldset"), set =>
        {
            var legend = set.Children.FirstOrDefault(c => c.LocalName == "legend");
            Assert.NotNull(legend);
            Assert.False(string.IsNullOrWhiteSpace(legend.TextContent));
        });

        // A legend is not a heading, which is what keeps the heading-order skip guard alive until Task 6.
        Assert.Empty(cut.FindAll("h1, h2, h3, h4, h5, h6"));
    }

    /// <summary>
    /// The shortlist says what choosing it DECIDES, where it is chosen, and the candidates input is actually
    /// described by that sentence.
    /// </summary>
    /// <remarks>
    /// <para><b>The ASSOCIATION is the assertion, not the string.</b> n5's lesson on this very page was that
    /// every test asserted a sentence's text and none asked whether it was true of anything -- so this one
    /// checks that the candidates input's own aria-describedby names the paragraph, that the paragraph is the
    /// constant, and that the TMDB id input is NOT described by it. A paragraph on the page that no input
    /// points at is a sentence nobody is told.</para>
    /// <para><b>And that it survives the choice</b>, which is the whole reason it is not in the state
    /// sentence: the state sentence stops saying it at exactly the moment the owner is about to save.</para>
    /// <para><b>Where it RENDERS moved with 3.2</b> -- into the decision group, beside the option it is
    /// about, because that is where the choice is now made. The described-by reference did not move, which
    /// is the point of referring by id: the paragraph is before the input in the document and the
    /// association is unaffected.</para>
    /// </remarks>
    [Fact]
    public async Task TheShortlistSaysWhatItDecidesAndSaysItAfterTheChoiceIsMade()
    {
        await using var h = new Harness();
        var cut = h.Render(Draft());

        var decides = Assert.Single(cut.FindAll($"[id='{Id("candidates-decides")}']"));
        Assert.Equal(FieldDraft.DecidesNoMatch, decides.TextContent.Trim(), StringComparer.Ordinal);

        // The input is described BY it. This is the half a text-only assertion cannot see.
        var described = cut.Find($"[id='{Id("candidates")}']").GetAttribute("aria-describedby") ?? "";
        Assert.Contains(Id("candidates-decides"), described.Split(' '), StringComparer.Ordinal);

        // Not on the field that behaves as expected: a mirror paragraph there is noise on nine fields.
        Assert.DoesNotContain(
            Id("candidates-decides"),
            (cut.Find($"[id='{Id("tmdb-id")}']").GetAttribute("aria-describedby") ?? "").Split(' '),
            StringComparer.Ordinal);

        // It renders INSIDE the decision group, beside the option it is about, and not in the candidates
        // field's own container -- the choice is made in the group, so the consequence belongs there.
        Assert.NotNull(decides.Closest("fieldset.record-chooser"));
        Assert.Null(decides.Closest("div.record-field"));

        // Immediately after the option it is about, and inside the option list rather than after it, so it
        // stays under that option if another is ever added below.
        Assert.Equal(Id("match-shortlist"),
                     decides.PreviousElementSibling!.QuerySelector("input")!.Id, StringComparer.Ordinal);
        Assert.Contains("record-options", decides.ParentElement!.ClassName ?? "");

        // It names the other option by its rendered label, so no reader has to resolve "the option above",
        // and from the same constant the radio renders from, so a reword cannot leave this pointing at a
        // label that is gone.
        Assert.Contains(
            "\"" + FieldDraft.DecideMatchById + "\"", FieldDraft.DecidesNoMatch, StringComparison.Ordinal);
        Assert.Contains(
            "\"" + FieldDraft.MatchLegend + "\"", FieldDraft.DecidesNoMatch, StringComparison.Ordinal);
        Assert.Equal(
            FieldDraft.DecideMatchById,
            cut.Find($"[id='{Id("match-own-id")}']").Closest("label")!.TextContent.Trim(),
            StringComparer.Ordinal);

        // AND IT SAYS WHAT THE FIELD IS FOR, not only what it does. The owner read what it does, saved
        // correctly with it, and still asked what it was even for -- because nothing said who would want a
        // shortlist. Both halves of the answer are the ones the pipeline actually makes true: no search is
        // made for a record with candidates, and the shortlist is written into the run's review notes.
        Assert.Contains("more than one believable id", FieldDraft.DecidesNoMatch, StringComparison.Ordinal);
        Assert.Contains("review notes", FieldDraft.DecidesNoMatch, StringComparison.Ordinal);
        Assert.Contains("no TMDB request", FieldDraft.DecidesNoMatch, StringComparison.Ordinal);

        // STILL THERE ONCE CHOSEN. The state sentence is not, which is why this needed an id of its own.
        cut.Find($"[id='{Id("match-shortlist")}']").Change(true);

        Assert.Equal(FieldDraft.DecidesNoMatch,
                     cut.Find($"[id='{Id("candidates-decides")}']").TextContent.Trim(), StringComparer.Ordinal);
        Assert.Contains(Id("candidates-decides"),
                        (cut.Find($"[id='{Id("candidates")}']").GetAttribute("aria-describedby") ?? "").Split(' '),
                        StringComparer.Ordinal);
    }

    [Fact]
    public async Task EveryFieldCarriesItsStateSentenceThroughDescribedBy()
    {
        await using var h = new Harness();
        var draft = Draft();
        var cut = h.Render(draft);

        var inputs = ValueInputs(cut);
        Assert.Equal(10, inputs.Count);

        // Ten value boxes plus the lookup panel's token and query boxes, which is what the raw count moved
        // to. It was nine and eleven before the franchise, which is the tenth and is not a draft field.
        Assert.Equal(12, cut.FindAll("input").Count(i => i.GetAttribute("type") == "text"));

        // THE FRANCHISE IS EXEMPT, AND THAT IS WHAT IT IS FOR: it overrides nothing, so there is no state
        // for a sentence to name and nothing to describe it with. Taken out BY ID rather than by the absence
        // of the attribute this rule is about, which would excuse any field that quietly lost its
        // description. Its own plainness is asserted, positively, in
        // TheFranchiseIsAPlainLabelledInputWithNoOverrideBoxAndNoGovernedSentence; what is checked here is
        // that the exemption covers exactly one input and that the other nine ARE the draft's nine fields.
        Assert.Single(inputs, i => i.Id == Id("franchise"));
        var described = inputs.Where(i => i.Id != Id("franchise")).ToList();
        Assert.Equal(draft.Fields.Count, described.Count);

        foreach (var input in described)
        {
            var ids = (input.GetAttribute("aria-describedby") ?? "")
                .Split(' ', StringSplitOptions.RemoveEmptyEntries);

            Assert.NotEmpty(ids);
            Assert.Equal(input.Id + "-state", ids[0]);

            // A40: every id in the list resolves in the SAME render, and the element it names has text.
            foreach (var id in ids)
            {
                var target = Assert.Single(cut.FindAll($"[id='{id}']"));
                Assert.False(string.IsNullOrWhiteSpace(target.TextContent));
            }
        }

        // The described text is this field's own, and not some other field's. It is now the relation and
        // the bare value rather than the whole sentence: literals, never Describe() or Relation read back,
        // because reading the members the markup renders from asserts only that the page is consistent
        // with itself.
        var tmdb = cut.Find($"[id='{Id("tmdb-id-state")}']");
        Assert.Equal("The site uses TMDB id 550", tmdb.TextContent.Trim(), StringComparer.Ordinal);

        var runtime = cut.Find($"[id='{Id("runtime-state")}']");
        Assert.Equal("Saved as 139 minutes", runtime.TextContent.Trim(), StringComparer.Ordinal);

        // THE RUNTIME IS NEVER DESCRIBED AS WHAT THE SITE SHOWS, in the editable view either: it is written
        // whether the box is ticked or not, so "shows" would be a claim about the file that is not true.
        Assert.DoesNotContain("show", runtime.TextContent, StringComparison.OrdinalIgnoreCase);

        // The error id is in the list ONLY while that error exists: an always-rendered empty paragraph is a
        // resolve target with no text, which is a described-by that says nothing.
        Assert.Empty(cut.FindAll($"[id='{Id("tmdb-id-error")}']"));
        Assert.DoesNotContain("-error", cut.Find($"[id='{Id("tmdb-id")}']").GetAttribute("aria-describedby")!,
            StringComparison.Ordinal);
    }

    /// <summary>The nine draft fields, in render order, as the markup slugs them.</summary>
    private static readonly string[] FieldSlugs =
    [
        "tmdb-id", "candidates", "display-title", "sort-title", "year", "runtime",
        "directors", "apple-genre", "purchase-info",
    ];

    private static string[] DescribedBy(IRenderedComponent<RecordForm> cut, string slug) =>
        (cut.Find($"[id='{Id(slug)}']").GetAttribute("aria-describedby") ?? "")
            .Split(' ', StringSplitOptions.RemoveEmptyEntries);

    /// <summary>The text a reader SEES: this paragraph's own text nodes, with the clipped span left out.</summary>
    private static string Shown(IElement state) =>
        string.Concat(state.ChildNodes.Where(n => n.NodeType == NodeType.Text).Select(n => n.TextContent)).Trim();

    /// <summary>
    /// THE ORDER OF THE DESCRIBED-BY LIST, AND THAT ITS FIRST ID ALWAYS NAMES TEXT. This is the one
    /// assertion the redesign rests on. The state paragraph no longer holds a sentence -- it holds a clipped
    /// relation and a bare value -- so if that element ever rendered empty, <c>ids[0]</c> would name an
    /// element with no text and a reader arriving at the field would get its name, its value and nothing at
    /// all about what the site holds: a description that resolves to nothing, which is the SC 1.3.1 failure
    /// the whole four-id list exists to avoid.
    /// </summary>
    /// <remarks>
    /// <para><b>Three states per field, never only the one a fresh draft opens in.</b> Unset, override
    /// ticked, and ticked with the box emptied -- the third is the state that would catch a paragraph
    /// rewired to read <c>Typed</c>. <see cref="FieldDraft.ShortValue"/> is what makes all three safe,
    /// because it reads <c>Resolved</c> and <c>Blank</c> and the box cannot touch either.</para>
    /// <para><b>The last id is pinned on the longest list there is</b> -- the shortlist's five -- as a whole
    /// sequence rather than as "the error is somewhere in it", because a reorder anywhere inside is the
    /// silent failure: every id still resolves, every id still has text, and only the reading order is
    /// wrong.</para>
    /// <para>Literals throughout, never <c>field.Relation</c> or <c>field.ShortValue</c> read back: a test
    /// that reads the members the markup renders from asserts only that the page agrees with itself.</para>
    /// </remarks>
    [Fact]
    public async Task TheDescribedByListKeepsItsOrderAndTheStateElementAlwaysHoldsText()
    {
        await using var h = new Harness();

        // ---------------------------------------- the relation is SPOKEN and the value is SHOWN
        var cut = h.Render(Draft());

        (string Slug, string Spoken, string Shown)[] expected =
        [
            ("tmdb-id", "The site uses TMDB id ", "550"),
            ("candidates", "Kept for this record ", "None kept."),
            ("display-title", "The site shows ", "Fight Club"),
            ("sort-title", "The site sorts this under ", "Fight Club"),
            ("year", "The site shows ", "1995"),
            ("runtime", "Saved as ", "139 minutes"),
            ("directors", "The site shows ", "David Fincher"),
            ("apple-genre", "The site shows ", "None."),
            ("purchase-info", "The site shows ", "None."),
        ];

        Assert.Equal(FieldSlugs, expected.Select(e => e.Slug).ToArray());

        foreach (var (slug, spoken, shown) in expected)
        {
            var state = Assert.Single(cut.FindAll($"[id='{Id(slug + "-state")}']"));
            var clipped = Assert.Single(state.QuerySelectorAll("span.visually-hidden"));

            // The relation, with the trailing space the Razor compiler drops when it is written as markup
            // rather than concatenated -- without it a reader hears "The site shows1995".
            Assert.Equal(spoken, clipped.TextContent, StringComparer.Ordinal);
            Assert.EndsWith(" ", clipped.TextContent, StringComparison.Ordinal);

            // The bare value, on its own, on screen. NEVER the sentence around it: that is the density.
            Assert.Equal(shown, Shown(state), StringComparer.Ordinal);
            Assert.DoesNotContain("Not overridden", Shown(state), StringComparison.Ordinal);
            Assert.DoesNotContain("Overridden", Shown(state), StringComparison.Ordinal);
            Assert.DoesNotContain("\"", Shown(state), StringComparison.Ordinal);
        }

        // ---------------------------------------- the error is LAST, and the whole order is the contract
        var second = h.Render(Draft());
        second.Find($"[id='{Id("match-shortlist")}']").Change(true);
        second.Find($"[id='{Id("candidates")}']").Input("not a list of ids");
        second.Find($"[id='{Id("candidates")}']").Blur();

        Assert.Equal(
            [
                Id("candidates-state"), Id("candidates-governed"),
                Id("candidates-decides"), Id("candidates-format"), Id("candidates-error"),
            ],
            DescribedBy(second, "candidates"));

        // And the error leaves the list the moment it is answered, from the same end.
        second.Find($"[id='{Id("candidates")}']").Input("807, 808");
        second.Find($"[id='{Id("candidates")}']").Blur();

        Assert.Equal(
            [
                Id("candidates-state"), Id("candidates-governed"),
                Id("candidates-decides"), Id("candidates-format"),
            ],
            DescribedBy(second, "candidates"));

        // ---------------------------------------- ids[0] names text, in every state the box can reach
        var third = h.Render(Draft());

        foreach (var slug in FieldSlugs)
        {
            StateIsFirstAndHoldsText(third, slug, "as opened");

            var boxes = third.FindAll($"[id='{Id(slug + "-override")}']");
            if (boxes.Count == 0) continue;   // the two Match fields: the decision group replaced the box

            boxes[0].Change(true);
            StateIsFirstAndHoldsText(third, slug, "override ticked");

            third.Find($"[id='{Id(slug)}']").Input("");
            StateIsFirstAndHoldsText(third, slug, "ticked and emptied");
        }
    }

    private static void StateIsFirstAndHoldsText(
        IRenderedComponent<RecordForm> cut, string slug, string state)
    {
        var ids = DescribedBy(cut, slug);
        Assert.NotEmpty(ids);
        Assert.Equal(Id(slug + "-state"), ids[0], StringComparer.Ordinal);

        var first = Assert.Single(cut.FindAll($"[id='{ids[0]}']"));
        Assert.False(
            string.IsNullOrWhiteSpace(first.TextContent),
            $"{slug} ({state}): the element ids[0] names holds no text, so the description resolves to "
            + "nothing.");

        // And the SEEN half is there too: a paragraph whose only text is inside the clipped span is a blank
        // cell on screen, which is the ambiguity FieldDraft.Blank exists to prevent.
        Assert.False(
            string.IsNullOrWhiteSpace(Shown(first)),
            $"{slug} ({state}): the state paragraph shows nothing, so the cell is blank on screen.");
    }

    [Fact]
    public async Task TheIntegerFieldsAreTextWithNumericInputModeAndNotNumberSpinners()
    {
        await using var h = new Harness();
        var cut = h.Render(Draft());

        foreach (var slug in new[] { "tmdb-id", "year", "runtime" })
        {
            var input = cut.Find($"[id='{Id(slug)}']");
            Assert.Equal("text", input.GetAttribute("type"));
            Assert.Equal("numeric", input.GetAttribute("inputmode"));
        }

        // m4: the candidates field takes no numeric keypad, because the keypad has no comma.
        Assert.False(cut.Find($"[id='{Id("candidates")}']").HasAttribute("inputmode"));

        // m9: every one of these turns on native constraint validation, whose bubble is a second error channel
        // with no aria-describedby link -- it breaks A40's association and cannot be measured for contrast.
        Assert.Empty(cut.FindAll("input[type=number]"));
        foreach (var banned in new[] { "pattern", "min", "max", "step", "maxlength", "required" })
            Assert.Empty(cut.FindAll($"input[{banned}]"));
    }

    [Fact]
    public async Task AnInvalidFieldSaysSoBothWaysAndNeitherAlone()
    {
        await using var h = new Harness();
        var draft = Draft();
        var cut = h.Render(draft);

        cut.Find($"[id='{Id("year-override")}']").Change(true);
        cut.Find($"[id='{Id("year")}']").Input("1500");
        cut.Find($"[id='{Id("year")}']").Blur();

        var input = cut.Find($"[id='{Id("year")}']");

        // From a string, never a bool: a bool attribute is present-and-empty when true and omitted when
        // false, and ARIA reads both as undefined.
        Assert.Equal("true", input.GetAttribute("aria-invalid"));

        var message = cut.Find($"[id='{Id("year-error")}']").TextContent.Trim();
        Assert.Equal("Enter a release year between 1870 and 2200.", message);
        Assert.Contains(Id("year-error"), input.GetAttribute("aria-describedby")!, StringComparison.Ordinal);

        // Neither alone: aria-invalid says something is wrong without saying what, and a message nothing
        // references is a message a reader never reaches.
        Assert.NotEqual("Invalid", message);
    }

    [Fact]
    public async Task NoFieldIsDisabledAndNoInputIsReadonly()
    {
        await using var h = new Harness();
        var draft = Draft(new RecordOverride(Candidates: [807], Runtime: 139));
        draft.AddExtra();
        var cut = h.Render(draft, folder: null);

        Assert.Empty(cut.FindAll("[disabled]"));
        Assert.Empty(cut.FindAll("input[readonly]"));

        // A55 and M14's unavailable Save is aria-disabled and stays focusable, which is the whole point.
        Assert.Equal("true", cut.Find("button.record-save").GetAttribute("aria-disabled"));
    }

    [Fact]
    public async Task TheFormOffersNoControlAtAllWhenNothingIsEditable()
    {
        await using var h = new Harness();
        var draft = Draft();
        var cut = h.Render(draft, editable: false);

        // M6: readonly has no effect on a checkbox, so a read-only form cannot be built, and a disabled one
        // is forbidden. There is nothing to make inert, so there is nothing rendered.
        Assert.Empty(cut.FindAll("input"));
        Assert.Empty(cut.FindAll("button.record-save"));
        Assert.Empty(cut.FindAll("button.record-folder"));
        Assert.Empty(cut.FindAll("[disabled]"));
        Assert.Empty(TabStops.Stops(cut.Find("div.record-form")));

        // The A27 sentences survive as prose, so he can still read what the site shows, and one sentence says
        // why nothing can be changed.
        Assert.Contains(RecordForm.NotEditableSentence, cut.Markup, StringComparison.Ordinal);
        foreach (var field in draft.Fields)
            Assert.Contains(field.Describe(), cut.Markup, StringComparison.Ordinal);

        // C2: the outcome container is the same element in every state, including this one.
        Assert.Single(cut.FindAll("p.record-state[tabindex='-1']"));
    }

    [Fact]
    public async Task TheFormRendersNoFormElementAndEveryButtonIsTypeButton()
    {
        await using var h = new Harness();
        var draft = Draft(new RecordOverride(Candidates: [807], Runtime: 139));
        draft.AddExtra();
        var cut = h.Render(draft);

        // A bare <form> turns Enter in any text field into a native GET submit, which reloads the whole
        // WebAssembly app and loses every unsaved edit -- worse than the redirect A3 forbids.
        Assert.Empty(cut.FindAll("form"));
        Assert.NotEmpty(cut.FindAll("button"));
        Assert.All(cut.FindAll("button"), b => Assert.Equal("button", b.GetAttribute("type")));

        var source = Source();
        foreach (var banned in new[] { "<form", "EditForm", "DataAnnotationsValidator", "ValidationSummary", "ValidationMessage" })
            Assert.DoesNotContain(banned, source, StringComparison.Ordinal);
    }

    [Fact]
    public async Task EachExtraRowIsItsOwnGroupAndItsRemoveButtonNamesItsField()
    {
        await using var h = new Harness();

        // WITH A SHORTLIST SAVED, so the per-candidate shortcuts are inside the duplicate-name check below
        // as well as the three decision options. The group itself always renders now; before 3.2 it did not,
        // and without a saved shortlist this check was asked of a form that had no radios in it at all.
        var draft = Draft(new RecordOverride(Candidates: [807, 808], Runtime: 139));
        draft.AddExtra();
        draft.AddExtra();
        draft.AddExtra();
        draft.Extras[2].Name = "collection";
        var cut = h.Render(draft);

        // Three decision options plus one shortcut per offered id.
        Assert.Equal(5, cut.FindAll("fieldset.record-chooser input[type=radio]").Count);

        // Both halves of A29, not either/or: the legend names the group and is NOT part of an input's
        // accessible name, so without unique label text twelve inputs are all called "Field name".
        var rows = cut.FindAll("fieldset.record-extra");
        Assert.Equal(3, rows.Count);
        Assert.Equal("Extra field 3", rows[2].QuerySelector("legend")!.TextContent.Trim());
        Assert.Equal("Field 3 name", cut.Find($"label[for='{Id("extra-3-name")}']").TextContent.Trim());
        Assert.Equal("Field 3 value", cut.Find($"label[for='{Id("extra-3-value")}']").TextContent.Trim());

        // SC 2.5.3: the name CONTAINS the visible text verbatim, and the position comes first so the name is
        // stable while he types the key and unique when two rows hold the same text.
        var remove = rows[2].QuerySelector("button.record-remove")!;
        Assert.Equal("Remove", remove.TextContent.Trim());
        Assert.Equal("Remove field 3, \"collection\"", remove.GetAttribute("aria-label"));
        Assert.Equal("Remove field 2", rows[1].QuerySelector("button.record-remove")!.GetAttribute("aria-label"));
        Assert.Empty(MarkupRules.AnAriaLabelContainsTheVisibleTextItReplaces(cut.Find("div.record-form")));

        // No two controls in the form answer to the same words.
        var names = MarkupRules.InteractiveElements(cut.Find("div.record-form"))
            .Select(MarkupRules.AccessibleName).ToList();
        Assert.All(names, n => Assert.False(string.IsNullOrWhiteSpace(n)));
        Assert.Equal(names.Count, names.Distinct(StringComparer.OrdinalIgnoreCase).Count());
    }

    /// <summary>
    /// M12, through the one signal bUnit gives: Blazor applies a reference capture only on the render that
    /// CREATES the element, so a reference attribute that is empty on a later render is an element that was
    /// kept, and the id in a focus call identifies which element instance focus really went to.
    /// </summary>
    [Fact]
    public async Task AnExtraRowKeepsFocusAndCaretWhileItsNameIsTyped()
    {
        await using var h = new Harness();
        var draft = Draft();
        draft.AddExtra();
        draft.AddExtra();
        var cut = h.Render(draft);

        string Reference(int position) =>
            cut.Find($"[id='{Id($"extra-{position}-name")}']").GetAttribute("blazor:elementreference")!;

        var first = Reference(1);
        var second = Reference(2);
        Assert.False(string.IsNullOrEmpty(first) || string.IsNullOrEmpty(second));

        // Keyed on the TYPED KEY, every keystroke would be a new key and a new input: the capture would be
        // re-applied and the attribute would carry a fresh id instead of being empty.
        cut.Find($"[id='{Id("extra-2-name")}']").Input("col");
        Assert.Equal(string.Empty, Reference(2));
        cut.Find($"[id='{Id("extra-2-name")}']").Input("coll");
        Assert.Equal(string.Empty, Reference(2));

        // Keyed on the LOOP INDEX, removing an earlier row shifts every key below it, so the row he was in
        // would be patched into the element ABOVE and his own element destroyed. Focus after the remove goes
        // to the surviving row's name input, and which element that is answers the question.
        cut.FindAll("button.record-remove")[0].Click();
        Assert.Single(cut.FindAll("fieldset.record-extra"));
        var moved = ((ElementReference)Focuses(h)[^1].Arguments[0]!).Id;
        Assert.Equal(second, moved);
        Assert.NotEqual(first, moved);
    }

    [Fact]
    public async Task AddingARowMovesFocusIntoIt()
    {
        await using var h = new Harness();
        var cut = h.Render(Draft());
        var before = Focuses(h);

        cut.Find("button.record-add").Click();

        // A30: the action is invisible without it -- the row appears below the control he pressed and nothing
        // tells him so. Its own label is then read as focus arrives, which is the statement.
        var moved = Assert.Single(Focuses(h).Skip(before.Count));
        Assert.Equal(
            cut.Find($"[id='{Id("extra-1-name")}']").GetAttribute("blazor:elementreference"),
            ((ElementReference)moved.Arguments[0]!).Id);
    }

    [Fact]
    public async Task RemovingARowMovesFocusDeliberately()
    {
        await using var h = new Harness();
        var draft = Draft();
        draft.AddExtra();
        draft.AddExtra();
        var cut = h.Render(draft);

        // Captured on the render that created them: a reference capture is applied once per element instance.
        var second = cut.Find($"[id='{Id("extra-2-name")}']").GetAttribute("blazor:elementreference")!;
        var add = cut.Find("button.record-add").GetAttribute("blazor:elementreference")!;

        // The pressed control is destroyed by the action it performs, so focus goes to the next row's name.
        var before = Focuses(h).Count;
        cut.FindAll("button.record-remove")[0].Click();
        Assert.Equal(before + 1, Focuses(h).Count);
        Assert.Equal(second, ((ElementReference)Focuses(h)[^1].Arguments[0]!).Id);

        // The last row leaves nothing below it, so focus goes to the Add button rather than to the body.
        cut.Find("button.record-remove").Click();
        Assert.Empty(cut.FindAll("fieldset.record-extra"));
        Assert.Equal(add, ((ElementReference)Focuses(h)[^1].Arguments[0]!).Id);
    }

    /// <summary>
    /// 3.2: the match is ONE decision, so it is one radio group, and it is there whether or not a shortlist
    /// has been saved. It used to render only once candidates were ALREADY in the file, which left the two
    /// override checkboxes as the only way to decide a record's first correction -- and those two boxes,
    /// sharing their first word and meaning opposite things, are the defect. Neither field has one now.
    /// </summary>
    /// <remarks>
    /// The group is asserted in BOTH states, because "always rendered" is the fix and a test that only ever
    /// renders the saved-shortlist draft would have passed before the fix too. The per-candidate shortcuts
    /// are still conditional, and that is A31 rather than 3.2: there is nothing to offer until he has seen
    /// some ids.
    /// </remarks>
    [Fact]
    public async Task TheMatchDecisionIsOneRadioGroupThatIsAlwaysThereAndNeitherFieldHasACheckbox()
    {
        await using var h = new Harness();

        // FIRST CORRECTION, nothing saved: the decision is still offered, and that is the repair.
        var fresh = h.Render(Draft());
        var freshGroup = fresh.Find("fieldset.record-chooser");
        Assert.Equal(
            [FieldDraft.LeaveMatchAlone, FieldDraft.DecideMatchById, FieldDraft.KeepShortlist],
            freshGroup.QuerySelectorAll("input[type=radio]")
                .Select(r => r.Closest("label")!.TextContent.Trim()).ToList());
        Assert.True(fresh.Find($"[id='{Id("match-alone")}']").HasAttribute("checked"));

        // The two boxes that caused this are gone, and every other field still has its own.
        Assert.Empty(fresh.FindAll($"[id='{Id("tmdb-id-override")}']"));
        Assert.Empty(fresh.FindAll($"[id='{Id("candidates-override")}']"));
        Assert.Equal(8, fresh.FindAll("input[type=checkbox]").Count);   // seven override boxes and the hide box

        var draft = Draft(new RecordOverride(Candidates: [807, 808], Runtime: 139));
        var cut = h.Render(draft);

        var group = cut.Find("fieldset.record-chooser");
        Assert.Equal(FieldDraft.MatchLegend, group.QuerySelector("legend")!.TextContent.Trim());

        // NOT the legend of the fieldset around it: a reader entering this group hears both names, and two
        // nested groups called the same thing name neither.
        Assert.NotEqual(
            FieldDraft.MatchLegend,
            group.Closest("fieldset:not(.record-chooser)")!.QuerySelector("legend")!.TextContent.Trim(),
            StringComparer.Ordinal);

        var radios = group.QuerySelectorAll("input[type=radio]").ToList();
        Assert.Equal(5, radios.Count);

        // ONE NAME ACROSS ALL FIVE, which is what makes them one decision: the id options and the shortlist
        // option in two groups would be two decisions, and both could be checked at once -- the exact state
        // the two checkboxes allowed.
        Assert.All(radios, r => Assert.Equal($"row-{K}-match", r.GetAttribute("name")));
        Assert.Equal(
            [FieldDraft.LeaveMatchAlone, FieldDraft.DecideMatchById, "Use 807", "Use 808",
             FieldDraft.KeepShortlist],
            radios.Select(r => r.Closest("label")!.TextContent.Trim()).ToList());

        // A31: the ids he already saw are pre-filled and offered as values. Nothing is retyped.
        Assert.Equal("807, 808", cut.Find($"[id='{Id("candidates")}']").GetAttribute("value"));
        Assert.True(radios[4].HasAttribute("checked"));
        Assert.Equal(1, radios.Count(r => r.HasAttribute("checked")));

        // Not buttons: A32 forbids a focus move on choosing, so with buttons nothing would announce the
        // change and A48 leaves no region to fix it with. The checked state IS the announcement.
        var focuses = Focuses(h).Count;
        cut.Find($"[id='{Id("match-use-807")}']").Change(true);
        Assert.Equal(focuses, Focuses(h).Count);
        Assert.Equal("807", cut.Find($"[id='{Id("tmdb-id")}']").GetAttribute("value"));
        Assert.Equal(string.Empty, cut.Find($"[id='{Id("candidates")}']").GetAttribute("value"));
        Assert.Equal(0, h.Saves);

        // STILL EXACTLY ONE CHECKED, after a press that rewrote both fields. Two checkboxes could not say
        // this: the whole point of one group is that the platform enforces it.
        Assert.Equal(
            1,
            cut.Find("fieldset.record-chooser").QuerySelectorAll("input[type=radio]")
                .Count(r => r.HasAttribute("checked")));
    }

    /// <summary>
    /// EVERY RADIO, EVERY STATE: pressing one leaves exactly one checked attribute in the group and it is on
    /// the element pressed. The per-radio assertions elsewhere cannot say this -- each of them passes while
    /// the group as a whole is wrong -- and two of this control's rules exist only because of states this
    /// table reaches: ChoseOwnId's subtraction of the offered ids, and Decide's refusal to be a no-op.
    /// </summary>
    /// <remarks>
    /// The no-op is the subtle one and it is a 4.1.2 contradiction rather than a wrong value. Pressing "Use
    /// the TMDB id I enter below" while "Use 807" is checked sets booleans that are already set: the render
    /// tree comes out identical, Blazor emits no DOM edit, and the browser's own native check move stands
    /// with nothing behind it -- the group SHOWS the option he pressed and the component still reads the
    /// other one. The announcement and the component disagree until some later press happens to differ.
    /// </remarks>
    [Fact]
    public async Task PressingAnyOptionLeavesExactlyOneCheckedRadioAndItIsTheOnePressed()
    {
        await using var h = new Harness();
        var draft = Draft(new RecordOverride(Candidates: [807, 808], Runtime: 139));
        var cut = h.Render(draft);

        string[] every =
            ["match-alone", "match-own-id", "match-use-807", "match-use-808", "match-shortlist"];

        // Every ORDERED PAIR, so each option is pressed from each of the states the others leave behind --
        // which is what makes this a sequence test and not five independent ones. The defect this control
        // replaces was reachable only by a sequence.
        foreach (var from in every)
        {
            foreach (var to in every)
            {
                cut.Find($"[id='{Id(from)}']").Change(true);
                cut.Find($"[id='{Id(to)}']").Change(true);

                var checkedNow = cut.Find("fieldset.record-chooser")
                    .QuerySelectorAll("input[type=radio]")
                    .Where(r => r.HasAttribute("checked"))
                    .Select(r => r.Id)
                    .ToList();

                Assert.Equal([Id(to)], checkedNow);
                Assert.False(draft.TmdbId.Overridden && draft.Candidates.Overridden,
                    $"{from} then {to} set both overrides, which is the state this control exists to make "
                    + "unreachable.");
            }
        }

        // AND THE PAIR, which no sequence of presses can produce, so it is set by hand: no radio is checked,
        // which is what makes all five of them a live press, and any one of them resolves it.
        draft.TmdbId.Overridden = true;
        draft.Candidates.Overridden = true;
        var paired = h.Render(draft);
        Assert.DoesNotContain(
            paired.Find("fieldset.record-chooser").QuerySelectorAll("input[type=radio]"),
            r => r.HasAttribute("checked"));

        foreach (var option in every)
        {
            draft.TmdbId.Overridden = true;
            draft.Candidates.Overridden = true;
            var escape = h.Render(draft);
            escape.Find($"[id='{Id(option)}']").Change(true);

            Assert.False(draft.TmdbId.Overridden && draft.Candidates.Overridden,
                option + " did not get out of the both-overridden state, so the error telling him to choose "
                + "an option names a control that cannot act on it.");
        }
    }

    /// <summary>
    /// SC 3.3.7 Redundant Entry. A radio group selects as it TRAVERSES, so a keyboard reader who arrows down
    /// the options to read them runs every handler on the way past -- and the option that leaves the match to
    /// the build empties both boxes. Arrowing back is not an undo unless the text was kept.
    /// </summary>
    /// <remarks>
    /// The worst case is the first correction, which is the case this whole control exists for: with nothing
    /// offered, the shortlist refill has nothing to refill from, so a shortlist he had just typed would come
    /// back blank and the field would then report that nothing is entered. The override checkbox this
    /// replaces never did this -- FieldDraft.Tick leaves the text alone on the way out, deliberately.
    /// </remarks>
    [Fact]
    public async Task ArrowingPastTheOptionsDoesNotDestroyWhatHeTyped()
    {
        await using var h = new Harness();

        // FIRST CORRECTION: nothing offered, so there is nothing to refill a shortlist from.
        var draft = Draft();
        var cut = h.Render(draft);

        cut.Find($"[id='{Id("match-shortlist")}']").Change(true);
        cut.Find($"[id='{Id("candidates")}']").Input("807, 808");

        cut.Find($"[id='{Id("match-alone")}']").Change(true);
        Assert.Equal("", cut.Find($"[id='{Id("candidates")}']").GetAttribute("value"));

        cut.Find($"[id='{Id("match-shortlist")}']").Change(true);
        Assert.Equal("807, 808", cut.Find($"[id='{Id("candidates")}']").GetAttribute("value"));
        Assert.Null(draft.ProblemFor(draft.Candidates));

        // The id side, and over the option that would otherwise have replaced it with a prefill.
        cut.Find($"[id='{Id("match-own-id")}']").Change(true);
        cut.Find($"[id='{Id("tmdb-id")}']").Input("550");
        cut.Find($"[id='{Id("match-alone")}']").Change(true);
        cut.Find($"[id='{Id("match-own-id")}']").Change(true);
        Assert.Equal("550", cut.Find($"[id='{Id("tmdb-id")}']").GetAttribute("value"));

        // AND AN OFFERED ID IS NEVER WHAT COMES BACK. It has a radio of its own, so it was never typed and
        // is never lost; keeping it would overwrite the id he really did enter.
        var offered = Draft(new RecordOverride(Candidates: [807, 808], Runtime: 139));
        var second = h.Render(offered);

        second.Find($"[id='{Id("match-own-id")}']").Change(true);
        second.Find($"[id='{Id("tmdb-id")}']").Input("550");
        second.Find($"[id='{Id("match-use-807")}']").Change(true);
        Assert.Equal("807", second.Find($"[id='{Id("tmdb-id")}']").GetAttribute("value"));

        second.Find($"[id='{Id("match-own-id")}']").Change(true);
        Assert.Equal("550", second.Find($"[id='{Id("tmdb-id")}']").GetAttribute("value"));
    }

    /// <summary>
    /// SC 3.3.2. A field whose override box was taken away must carry the instruction the box WAS: always
    /// rendered, naming the choice that saves it, and in its own described-by list. Otherwise the box saves
    /// nothing until a choice is made and the only string saying so is an error he reaches by making the
    /// mistake first.
    /// </summary>
    /// <remarks>
    /// The partition is driven off the FIELD and not off its group, which is why it can be asserted in one
    /// place: every checkbox belongs to a field whose GoverningChoice is empty, and every field with one has
    /// no checkbox, has the sentence, and names it. A field moved under the decision control later cannot be
    /// half-done.
    /// </remarks>
    [Fact]
    public async Task EveryFieldEitherHasAnOverrideBoxOrTheSentenceThatReplacedIt()
    {
        await using var h = new Harness();
        var draft = Draft();
        var cut = h.Render(draft);

        var governed = draft.Fields.Where(f => f.GoverningChoice.Length > 0).ToList();
        Assert.Equal(2, governed.Count);

        var boxes = cut.FindAll("input[type=checkbox]");
        Assert.Equal(draft.Fields.Count - governed.Count + 1, boxes.Count);   // +1: the hide box, which is not a field

        foreach (var (slug, field) in new[]
                 {
                     ("tmdb-id", draft.TmdbId), ("candidates", draft.Candidates),
                     ("display-title", draft.DisplayTitle), ("sort-title", draft.SortTitle),
                     ("year", draft.Year), ("runtime", draft.Runtime), ("directors", draft.Directors),
                     ("apple-genre", draft.AppleGenre), ("purchase-info", draft.PurchaseInfo),
                 })
        {
            var described = (cut.Find($"[id='{Id(slug)}']").GetAttribute("aria-describedby") ?? "")
                .Split(' ', StringSplitOptions.RemoveEmptyEntries);

            if (field.GoverningChoice.Length == 0)
            {
                Assert.Single(cut.FindAll($"[id='{Id(slug + "-override")}']"));
                Assert.Empty(cut.FindAll($"[id='{Id(slug + "-governed")}']"));
                Assert.DoesNotContain(Id(slug + "-governed"), described, StringComparer.Ordinal);
                continue;
            }

            Assert.Empty(cut.FindAll($"[id='{Id(slug + "-override")}']"));

            var sentence = Assert.Single(cut.FindAll($"[id='{Id(slug + "-governed")}']"));
            Assert.Equal(field.GovernedSentence, sentence.TextContent.Trim(), StringComparer.Ordinal);
            Assert.Contains(Id(slug + "-governed"), described, StringComparer.Ordinal);

            // It names the choice, from the same constant the radio renders from, and the group it is in.
            Assert.Contains(field.GoverningChoice, field.GovernedSentence, StringComparison.Ordinal);
            Assert.Contains(FieldDraft.MatchLegend, field.GovernedSentence, StringComparison.Ordinal);
            Assert.Equal(
                field.GoverningChoice,
                cut.Find($"[id='{Id(field.Shape == FieldShape.Candidates ? "match-shortlist" : "match-own-id")}']")
                    .Closest("label")!.TextContent.Trim(),
                StringComparer.Ordinal);

            // The state sentence is still ids[0] (A27, M5) and this one does not displace it.
            Assert.Equal(Id(slug + "-state"), described[0], StringComparer.Ordinal);
        }
    }

    /// <summary>
    /// Every described-by on a radio resolves to an element with text, in the same render. The contract rule
    /// that resolves ids looks at the whole editor; this is the other half, and it is on the radios because
    /// the A40 loop beside it only ever walked the nine value inputs.
    /// </summary>
    [Fact]
    public async Task EveryDescribedByOnARadioResolvesToASentenceThatIsThere()
    {
        await using var h = new Harness();
        var cut = h.Render(Draft(new RecordOverride(Candidates: [807, 808], Runtime: 139)));

        var radios = cut.FindAll("fieldset.record-chooser input[type=radio]");
        Assert.Equal(5, radios.Count);

        // Exactly one of them carries a description: the option whose effect is said nowhere else.
        var described = radios.Where(r => r.HasAttribute("aria-describedby")).ToList();
        Assert.Equal(Id("match-alone"), Assert.Single(described).Id, StringComparer.Ordinal);

        foreach (var radio in described)
            foreach (var id in radio.GetAttribute("aria-describedby")!
                         .Split(' ', StringSplitOptions.RemoveEmptyEntries))
                Assert.NotEmpty(cut.Find($"[id='{id}']").TextContent.Trim());

        // And the long one is NOT on a radio. In a radio group the arrow key that would move past it is the
        // key that changes the selection, so ninety words there are re-read on every arrival with no way to
        // cut them off, and the sentence exists to be read BEFORE the press rather than as part of it.
        Assert.All(radios, r => Assert.DoesNotContain(
            Id("candidates-decides"),
            (r.GetAttribute("aria-describedby") ?? "").Split(' '),
            StringComparer.Ordinal));
    }

    [Fact]
    public async Task NothingInTheFormSubmitsOnInputOrOnFocus()
    {
        await using var h = new Harness();
        var draft = Draft(new RecordOverride(Candidates: [807, 808], Runtime: 139));
        draft.AddExtra();
        var cut = h.Render(draft);

        cut.Find($"[id='{Id("display-title-override")}']").Change(true);
        cut.Find($"[id='{Id("display-title")}']").Input("Se7en");
        cut.Find($"[id='{Id("display-title")}']").Blur();
        cut.Find($"[id='{Id("match-use-807")}']").Change(true);
        cut.Find($"[id='{Id("extra-1-name")}']").Input("collection");
        cut.Find($"[id='{Id("extra-1-name")}']").Blur();

        // SC 3.2.1 and SC 3.2.2: nothing saves, nothing reorders, nothing moves focus. Only Save saves.
        Assert.Equal(0, h.Saves);
        cut.Find("button.record-save").Click();
        Assert.Equal(1, h.Saves);
    }

    [Fact]
    public async Task NoFieldIsMarkedInvalidBeforeItHasBeenLeftOrSaveHasBeenPressed()
    {
        await using var h = new Harness();
        var draft = Draft();
        var cut = h.Render(draft);

        // A freshly ticked override is an error he has not made yet: nothing is entered, and saying so before
        // he has had the chance to type is noise he cannot stop (m7).
        //
        // THE BOX IS CLEARED TO REACH THAT STATE, because ticking now fills an empty box with the value the
        // site shows (FieldDraft.Tick): a ticked year is 1995 and correct, and emptying it is how he gets to
        // a ticked field with nothing in it. The fill itself is asserted in
        // TickingAnOverrideFillsTheBoxWithWhatTheSiteShows.
        cut.Find($"[id='{Id("year-override")}']").Change(true);
        Assert.Equal("1995", cut.Find($"[id='{Id("year")}']").GetAttribute("value"));
        Assert.Null(draft.ProblemFor(draft.Year));

        cut.Find($"[id='{Id("year")}']").Input("");
        Assert.Equal("Overridden, but no value is entered yet.", draft.ProblemFor(draft.Year));
        Assert.False(cut.Find($"[id='{Id("year")}']").HasAttribute("aria-invalid"));
        Assert.Empty(cut.FindAll($"[id='{Id("year-error")}']"));

        // Nor per keystroke: aria-invalid flipping on every character re-announces the field as he types.
        cut.Find($"[id='{Id("year")}']").Input("1");
        Assert.False(cut.Find($"[id='{Id("year")}']").HasAttribute("aria-invalid"));

        cut.Find($"[id='{Id("year")}']").Blur();
        Assert.Equal("true", cut.Find($"[id='{Id("year")}']").GetAttribute("aria-invalid"));

        // The other half: Save marks every field that is wrong, including ones he never visited.
        var fresh = Draft();
        fresh.TmdbId.Overridden = true;
        var second = h.Render(fresh);
        Assert.False(second.Find($"[id='{Id("tmdb-id")}']").HasAttribute("aria-invalid"));
        second.Find("button.record-save").Click();
        Assert.Equal("true", second.Find($"[id='{Id("tmdb-id")}']").GetAttribute("aria-invalid"));
    }

    [Fact]
    public async Task TheFormOffersNoTmdbDerivedField()
    {
        await using var h = new Harness();
        var draft = Draft(new RecordOverride(Candidates: [807], Runtime: 139));
        draft.AddExtra();
        var cut = h.Render(draft);

        // The exact set, so a field added later without a decision fails this test rather than shipping.
        string[] expected =
        [
            // The decision comes first and the two fields it governs follow it, with no override box of
            // their own: that order is what makes "the id I enter below" true, and the two missing boxes
            // are 3.2 itself.
            Id("match-alone"), Id("match-own-id"), Id("match-use-807"), Id("match-shortlist"),

            // The lookup panel sits between the chooser and the two fields: its token box, then its query.
            // The token box is there because no token is held; with one, only the query renders.
            Id("lookup-token"), Id("lookup-query"),
            Id("tmdb-id"), Id("candidates"),
            Id("display-title-override"), Id("display-title"), Id("sort-title-override"), Id("sort-title"),
            Id("year-override"), Id("year"), Id("runtime-override"), Id("runtime"),
            Id("directors-override"), Id("directors"),

            // The franchise, last in the Facts group and with NO box before it: it is the one plain field
            // and the absence of an override box is the whole of it. "collection" below proves less than it
            // looks: it says only that no input is CALLED that, and a field derived from
            // belongs_to_collection but named "franchise" would satisfy it. What makes this the owner's
            // grouping rather than TMDB's is the store's own member and a pipeline that never writes one,
            // and a list of input ids can see neither.
            Id("franchise"),
            Id("apple-genre-override"), Id("apple-genre"),
            Id("purchase-info-override"), Id("purchase-info"),
            Id("extra-1-name"), Id("extra-1-value"),

            // The hide box: last, and with no id of its own. The reason is the WRAPPING LABEL -- the label
            // encloses the input, so no `for` and therefore no id is needed to name it. Its described-by
            // points FROM the box AT the consequence paragraph, which is the paragraph's id, not the box's.
            "",
        ];

        Assert.Equal(expected, cut.FindAll("input").Select(i => i.Id).ToArray());

        // D8: if one of those is wrong then the MATCH is wrong, and the fix is the TMDB id. Two ways to
        // express one correction is two ways for them to disagree. The Apple genre is the SHEET's and is
        // the witness that this list is not matching on the word "genre" alone.
        foreach (var derived in new[] { "poster", "backdrop", "genres", "genre", "vote", "overview", "tagline",
                                        "cast", "collection", "confidence", "score", "band" })
            Assert.Empty(cut.FindAll($"[id='{Id(derived)}']"));

        Assert.Single(cut.FindAll($"[id='{Id("apple-genre")}']"));
    }

    [Fact]
    public async Task TheFormInstallsNoKeyHandler()
    {
        await using var h = new Harness();
        var draft = Draft(new RecordOverride(Candidates: [807], Runtime: 139));
        draft.AddExtra();
        var cut = h.Render(draft);

        // m6: A21 to A24 chose a disclosure precisely so there is no SC 2.1.2 obligation, and an Escape that
        // discarded unsaved edits would be a new silent loss. FacetPanel is the precedent: no role, no
        // tabindex of its own, no key handler, and a test that says so.
        Assert.Empty(cut.FindAll("[onkeydown], [onkeyup], [onkeypress]"));

        var source = Source();
        foreach (var banned in new[] { "@onkeydown", "@onkeyup", "@onkeypress", "Escape" })
            Assert.DoesNotContain(banned, source, StringComparison.Ordinal);
    }

    // ------------------------------------------------------------------ the stylesheet, read from the file
    //
    // m1. Until Task 6 widens WebRoot.Files the new stylesheet is bound by no project contract at all, and the
    // scoped sheet inherits nothing from Worklist.razor.css, so the rules that file carries against the base
    // section's legend float have to be here as well -- and asserted here, or the first reader with a larger
    // font meets a legend floated full-width at a size that ignores it. WorklistTests' own floors already read every
    // *.razor.css in this project, so the target-size, viewport, motion and hover floors are covered there.

    /// <summary>
    /// The component's CODE, with its prose removed. The prose has to be allowed to name what it forbids --
    /// Worklist.razor spells out the live-region markers for exactly this reason -- so a scan for a banned
    /// construct that read the comments too would fail on the sentence explaining why the construct is absent.
    /// </summary>
    private static string Source() => WithoutProse(File.ReadAllText(WebRoot.EditorFiles("RecordForm.razor").Single()));

    private static string Stylesheet() =>
        WithoutProse(File.ReadAllText(WebRoot.EditorFiles("RecordForm.razor.css").Single()));

    private static string WithoutProse(string text) =>
        System.Text.RegularExpressions.Regex.Replace(
            System.Text.RegularExpressions.Regex.Replace(
                text, @"(@\*.*?\*@)|(/\*.*?\*/)", "", System.Text.RegularExpressions.RegexOptions.Singleline),
            @"^\s*//.*$", "", System.Text.RegularExpressions.RegexOptions.Multiline);

    [Fact]
    public void TheScopedStylesheetCarriesTheRulesItCannotInherit()
    {
        var css = Stylesheet();

        Assert.Matches(@"legend\s*\{[^}]*float:\s*none", css);
        Assert.Matches(@"legend\s*\{[^}]*line-height:\s*1\.5", css);
        Assert.Matches(@"fieldset\s*\{[^}]*min-width:\s*0", css);
        Assert.Matches(@"input\[type=""radio""\]", css);
        Assert.Matches(@"font-size:\s*max\(16px, 1rem\)", css);
        // The text input's own box. These two used to be satisfied by the button block as well; the buttons'
        // look now lives in app.css's base rule (StyleContractTests pins it), so they are scoped to the rule
        // they describe rather than left to pass on any block in the file.
        Assert.Matches(@"input\[type=""text""\]\s*\{[^}]*border:\s*2px solid var\(--line-strong\)", css);
        Assert.Matches(@"input\[type=""text""\]\s*\{[^}]*min-height:\s*var\(--touch\)", css);

        // m8: one column from the start, and nothing may size a track from its content.
        Assert.Matches(@"min-width:\s*0", css);

        // A27 and A33: an unset field is never shown by fading it. opacity turns axe's color-contrast
        // INCOMPLETE, which is configured here as a hard failure. text-muted was Bootstrap's muted class;
        // nothing defines it now, so naming it would be a dead selector.
        Assert.DoesNotContain("opacity", css, StringComparison.Ordinal);
        Assert.DoesNotContain("text-muted", css, StringComparison.Ordinal);
        Assert.DoesNotContain("gradient", css, StringComparison.Ordinal);

        // A44 and the one permitted suppression: a programmatic focus move is the case where the ring is the
        // only thing telling a sighted keyboard user where focus went.
        Assert.DoesNotContain("outline", css, StringComparison.Ordinal);
    }

    /// <summary>
    /// The fields tile across the width, and the markup that lets them is asserted as well as the rule: a
    /// grid on the fieldset itself is at the mercy of how the platform builds a fieldset's box around its
    /// legend, and a grid that reached the chooser would put a radio group in a column.
    /// </summary>
    [Fact]
    public async Task EveryValueFieldSitsInsideATilingContainerAndTheChooserDoesNot()
    {
        await using var h = new Harness();
        var draft = Draft(new RecordOverride(Candidates: [807, 808], Runtime: 139));
        draft.AddExtra();
        var cut = h.Render(draft);

        var fields = cut.FindAll("div.record-field");

        // Nine override fields, the franchise, plus the extras row's name and value.
        Assert.Equal(12, fields.Count);
        Assert.All(fields, field =>
            Assert.Contains("record-fields", field.ParentElement!.ClassName ?? ""));

        // The container is never the fieldset, whose anonymous content box is the platform's to build.
        Assert.All(cut.FindAll("div.record-fields"), box => Assert.Equal("div", box.LocalName));

        // The chooser is a group of its own and takes the whole width: inside the Match fieldset, outside its
        // tiling container. Same for the Remove control, which belongs to the extras row and not to a column.
        var chooser = cut.Find("fieldset.record-chooser");
        Assert.Null(chooser.Closest("div.record-fields"));
        Assert.Equal("fieldset", chooser.ParentElement!.LocalName);

        // AND IT COMES BEFORE THEM, which is contracted and not incidental: its id option says "the id I
        // enter below", and below the fields that would point back up. The other order also puts the two
        // state sentences the press rewrites BEHIND him, with the next tab stop on the save control.
        // The lookup panel sits between the two, so the order is chooser, lookup, fields.
        var lookup = chooser.NextElementSibling!;
        Assert.Equal("fieldset", lookup.LocalName);
        Assert.Contains("record-lookup", lookup.ClassName ?? "");
        Assert.Equal("div", lookup.NextElementSibling!.LocalName);
        Assert.Contains("record-fields", lookup.NextElementSibling!.ClassName ?? "");

        // Its radios are not the chooser's: the chooser's five stay five (no results are shown here yet).
        Assert.Empty(chooser.QuerySelectorAll("fieldset"));
        Assert.Null(cut.Find("button.record-remove").Closest("div.record-fields"));
        Assert.Null(cut.Find("button.record-add").Closest("div.record-fields"));

        // AND THE SENTENCES ARE STILL THERE. The point of tiling rather than hiding: every OVERRIDE field
        // keeps its state sentence, its format instruction and the described-by link to both. Three of the
        // twelve boxes have never had one: the extras row's two, and the franchise, which overrides nothing
        // and so has no state to name. Counted both ways on purpose -- relative to the boxes, so a field
        // that lost its sentence fails, and against the draft's own nine, so a tenth triple cannot be added
        // with no sentence and still satisfy the subtraction.
        Assert.Equal(fields.Count - 3, cut.FindAll("p.record-field-state").Count);
        Assert.Equal(draft.Fields.Count, cut.FindAll("p.record-field-state").Count);
        Assert.NotEmpty(cut.FindAll("p.record-field-format"));
    }

    /// <summary>
    /// m8 again, from the other side. The floor in the track is the one thing that can break SC 1.4.10
    /// Reflow at 320px, and a bare <c>minmax(16rem, 1fr)</c> is the shape that does it.
    /// </summary>
    [Fact]
    public void TheTilingAsksTheContainerAndItsTrackFloorCannotOverflowANarrowOne()
    {
        var css = Stylesheet();

        var rule = System.Text.RegularExpressions.Regex.Match(
            css, @"\.record-fields\s*\{(?<body>[^}]*)\}");
        Assert.True(rule.Success, "No .record-fields rule in the stylesheet.");
        var body = rule.Groups["body"].Value;

        Assert.Matches(@"display:\s*grid", body);
        Assert.Contains("repeat(auto-fit, minmax(min(16rem, 100%), 1fr))", body, StringComparison.Ordinal);
        Assert.Matches(@"min-width:\s*0", body);

        // A ROW GAP OF ZERO, because .record-field already carries the margin between stacked fields and two
        // sources of the same space is 1.5 times the gap a field sitting alone in its group gets.
        Assert.Matches(@"gap:\s*0 1\.5rem", body);

        // THE TRAP, pinned by its absence: a floor that cannot shrink overflows a 288px container, and
        // ReflowTests measures every element's right edge rather than the document width alone.
        Assert.DoesNotMatch(@"minmax\(\s*\d", body);

        // auto-fit asks the CONTAINER. A width query would ask the viewport, which is neither the panel's
        // width nor a question this component can answer from inside a worklist row. The sheet's own
        // (hover: hover) query is left alone: what is forbidden is sizing this layout from the window.
        Assert.DoesNotMatch(@"@media[^{]*width", css);
    }

    private static IReadOnlyList<Bunit.JSRuntimeInvocation> Focuses(Harness h) =>
        h.Context.JSInterop.Invocations
            .Where(i => i.Identifier.EndsWith("focus", StringComparison.Ordinal))
            .ToList();

    // ---- Hidden records (Task 8, step 1) ----

    private static IElement HideBox(IRenderedComponent<RecordForm> cut) =>
        cut.Find(".record-hide input[type=checkbox]");

    [Fact]
    public async Task TheHideBoxIsOneNativeCheckboxInItsOwnBlockAfterEveryGroupAndBeforeSave()
    {
        await using var h = new Harness();
        var cut = h.Render(Draft());

        var box = HideBox(cut);
        var label = box.Closest("label")!;

        Assert.Equal(RecordForm.HiddenLabel, label.TextContent.Trim());
        Assert.StartsWith("Leave", label.TextContent.Trim(), StringComparison.Ordinal);
        Assert.False(box.HasAttribute("role"));
        Assert.False(box.HasAttribute("aria-checked"));
        Assert.False(box.HasAttribute("aria-label"));
        Assert.False(label.HasAttribute("for"));

        // Not in a group: one box is not a fieldset, and a fieldset of one reads "1 of 1".
        Assert.Null(box.Closest("fieldset"));

        // Document order: every fieldset, then the box, then the save area.
        var all = cut.FindAll("fieldset, .record-hide, .record-save-area").Select(e => e.LocalName == "fieldset" ? "f" : e.ClassList.First()).ToList();
        Assert.Equal(["record-hide", "record-save-area"], all.SkipWhile(n => n == "f").ToList());
    }

    [Fact]
    public async Task TheHideBoxIsDescribedByOnePermanentSentenceThatSaysTheConsequenceBeforeThePress()
    {
        await using var h = new Harness();
        var cut = h.Render(Draft());

        var box = HideBox(cut);
        var id = Assert.Single((box.GetAttribute("aria-describedby") ?? "").Split(' ', StringSplitOptions.RemoveEmptyEntries));
        Assert.Equal(Id("hidden-consequence"), id);

        var sentence = cut.Find($"[id='{id}']");
        Assert.Equal("p", sentence.LocalName);
        Assert.Contains("record-field-format", sentence.ClassList);
        Assert.Equal(RecordForm.HiddenConsequence, sentence.TextContent.Trim());
        Assert.Contains("next build leaves this record out of the published catalog", sentence.TextContent, StringComparison.Ordinal);
        Assert.Contains($"{Worklist.HiddenBadge} badge", sentence.TextContent, StringComparison.Ordinal);
        Assert.Contains("scores, favourites and list memberships are kept", sentence.TextContent, StringComparison.Ordinal);

        // Save's description list does not carry this sentence: it is read from the box, not on every Save focus.
        var save = cut.Find("button.record-save").GetAttribute("aria-describedby")!;
        Assert.DoesNotContain(id, save.Split(' '), StringComparer.Ordinal);

        // Rendered whether or not the box is ticked: a second render with the box ticked still carries it.
        var ticked = h.Render(Draft(new RecordOverride(Hidden: true)));
        Assert.True(HideBox(ticked).HasAttribute("checked"));
        Assert.Equal(RecordForm.HiddenConsequence, ticked.Find($"[id='{id}']").TextContent.Trim());
    }

    [Fact]
    public async Task TickingAndClearingTheHideBoxMovesTheDraftBothWays()
    {
        await using var h = new Harness();
        var draft = Draft();
        var cut = h.Render(draft);

        // The page's other checkbox tests dispatch the change event alone, and so does this one. MEASURED in
        // Edge against the dev server, because the count here is not obvious: a real click on this box fires
        // THREE events, click then input then change, not one. The single dispatch is still faithful because
        // only change is BOUND -- there is no @oninput or @onclick on the box -- so the two events this test
        // leaves out reach no handler, and the draft after a real click matches what it asserts here. If an
        // input or click handler is ever added, this test stops covering the control and has to send them.
        Assert.False(draft.Hidden);
        HideBox(cut).Change(true);
        Assert.True(draft.Hidden);
        Assert.True(HideBox(cut).HasAttribute("checked"));

        HideBox(cut).Change(false);
        Assert.False(draft.Hidden);
        Assert.False(HideBox(cut).HasAttribute("checked"));
    }

    [Fact]
    public async Task ASavedHiddenRecordOpensWithTheBoxTicked()
    {
        await using var h = new Harness();
        var cut = h.Render(Draft(new RecordOverride(Hidden: true)));

        Assert.True(HideBox(cut).HasAttribute("checked"));
    }

    // ------------------------------------------------------------------ the one plain field

    /// <summary>
    /// THE FORM'S ONE PLAIN FIELD, asserted as plain. Every other correction here is a triple: a checkbox,
    /// the input, and a sentence naming which value governs. The triple's whole premise is that there is a
    /// value to override, and TMDB supplies no franchise -- it has belongs_to_collection, which the owner
    /// considered and declined as the source. So a checkbox would offer a choice between a value and nothing
    /// that the empty box already expresses, and a governed sentence would have nothing true to say about
    /// THIS film.
    /// </summary>
    /// <remarks>
    /// <b>This is the test that fails when someone tidies the asymmetry away.</b> The franchise is not a
    /// <c>FieldDraft</c>, so it cannot acquire a <c>GovernedSentence</c> without first being made one; what
    /// it CAN acquire is a box and a paragraph in this markup.
    /// <para><b>The box is forbidden by id; the paragraph is forbidden outright, because a sentence needs
    /// no id to be read.</b> A tidy-up adding an unreferenced <c>record-field-format</c> paragraph saying
    /// "TMDB has no franchise." carries no id, so it satisfies every id-shaped assertion here and every
    /// count elsewhere -- and the claim about the schema this field exists to keep off the screen would
    /// then be on it, for every sighted reader of every film. So the container is asserted to hold no
    /// paragraph AT ALL: today it is exactly a label and an input, and anything added beside them fails
    /// whatever it is called and whatever points at it.</para>
    /// </remarks>
    [Fact]
    public async Task TheFranchiseIsAPlainLabelledInputWithNoOverrideBoxAndNoGovernedSentence()
    {
        await using var h = new Harness();
        var cut = h.Render(Draft());

        var input = cut.Find($"[id='{Id("franchise")}']");
        Assert.Equal("text", input.GetAttribute("type"));

        // A label element of its own pointing at it, and the words are the field's name.
        var label = Assert.Single(cut.FindAll("label[for]"), l => l.GetAttribute("for") == Id("franchise"));
        Assert.Equal(RecordForm.FranchiseLabel, label.TextContent.Trim());

        // NONE OF THE TRIPLE: no checkbox, no governed sentence, no state sentence -- and so nothing to
        // describe it with. An empty described-by is an attribute pointing at nothing, so there is none.
        Assert.Empty(cut.FindAll($"[id='{Id("franchise-override")}']"));
        Assert.Empty(cut.FindAll($"[id='{Id("franchise-governed")}']"));
        Assert.Empty(cut.FindAll($"[id='{Id("franchise-state")}']"));
        Assert.False(input.HasAttribute("aria-describedby"));
        Assert.Null(input.Closest("div.record-field")!.QuerySelector("input[type=checkbox]"));

        // AND NO SENTENCE OF ANY KIND BESIDE IT, read off the markup rather than off the id convention:
        // the three ids above are what a triple WOULD be called, and a paragraph answers to no name. The
        // container is a label and an input, so an empty paragraph list is the whole of it.
        Assert.Empty(input.Closest("div.record-field")!.QuerySelectorAll("p"));

        // And it is not one of the nine, which is what keeps the checkbox count in
        // EveryFieldEitherHasAnOverrideBoxOrTheSentenceThatReplacedIt a reading of the fields and not a
        // reading of the inputs: seven override boxes and the hide box, unchanged by this field's arrival.
        Assert.Equal(8, cut.FindAll("input[type=checkbox]").Count);
    }

    [Fact]
    public async Task TheFranchiseSitsWithTheFactsAboutTheFilmAndNotWithWhatItIsCalled()
    {
        await using var h = new Harness();
        var cut = h.Render(Draft());

        // A fact about the film, beside the year, the runtime and the directors. NOT "Titles", which is
        // about what a film is CALLED: a franchise is not a name this one goes by.
        var group = cut.Find($"[id='{Id("franchise")}']").Closest("fieldset")!;
        Assert.Equal("Facts", group.QuerySelector("legend")!.TextContent.Trim());
        Assert.Contains(Id("year"), group.QuerySelectorAll("input").Select(i => i.Id));

        // Inside the tiling container with the rest of them, so it is a column and not a full-width row.
        Assert.Contains(
            "record-fields",
            cut.Find($"[id='{Id("franchise")}']").Closest("div.record-field")!.ParentElement!.ClassName ?? "");
    }

    [Fact]
    public async Task TypingAFranchiseReachesTheDraftAndTheRecordASaveWouldWrite()
    {
        await using var h = new Harness();
        var draft = Draft();
        var cut = h.Render(draft);

        cut.Find($"[id='{Id("franchise")}']").Input("Halloweentown");

        Assert.Equal("Halloweentown", draft.Franchise);
        Assert.Equal("Halloweentown", draft.Build(139, null).Franchise);

        // AND THE ENTRY SURVIVES IT. The franchise is the whole of this correction, and a draft the page
        // judges to correct nothing is one it DELETES the entry for -- not the field, the entry.
        Assert.False(draft.OverridesNothing);

        // A box holding nothing but spaces is not a correction, which is what the reader and the pipeline
        // both make of one.
        cut.Find($"[id='{Id("franchise")}']").Input("   ");
        Assert.Null(draft.Build(139, null).Franchise);
        Assert.True(draft.OverridesNothing);
    }

    [Fact]
    public async Task ASavedFranchiseOpensInTheBoxRatherThanAskingForItAgain()
    {
        await using var h = new Harness();
        var draft = Draft(new RecordOverride(Franchise: "Halloweentown"));
        var cut = h.Render(draft);

        Assert.Equal("Halloweentown", cut.Find($"[id='{Id("franchise")}']").GetAttribute("value"));

        // Nothing has been typed, so a page offering Save only on a change still sees none -- and a save of
        // some other field carries this value through rather than stripping it.
        Assert.False(draft.Touched);
        Assert.Equal("Halloweentown", draft.Build(139, null).Franchise);
    }

    [Theory]
    [InlineData(null, "None.")]
    [InlineData("   ", "None.")]
    [InlineData("Halloweentown", "\"Halloweentown\".")]
    public async Task WhereNothingIsEditableTheFranchiseIsProseAndThereIsNoBox(string? saved, string told)
    {
        await using var h = new Harness();
        var cut = h.Render(Draft(new RecordOverride(Franchise: saved)), editable: false);

        // It is not a FieldDraft, so the read-only view's loop over Draft.Fields would drop it in silence --
        // the same hole the hide flag's own line was added to close.
        var line = Assert.Single(
            cut.FindAll("p.record-told"),
            p => p.TextContent.Contains(RecordForm.FranchiseLabel, StringComparison.Ordinal));

        Assert.Contains(told, line.TextContent, StringComparison.Ordinal);
        Assert.Empty(cut.FindAll("input"));
    }

    [Theory]
    [InlineData(false, RecordForm.HiddenToldNo)]
    [InlineData(true, RecordForm.HiddenToldYes)]
    public async Task WhereNothingIsEditableTheHideStateIsProseAndThereIsNoCheckbox(bool hidden, string told)
    {
        await using var h = new Harness();
        var cut = h.Render(Draft(new RecordOverride(Hidden: hidden)), editable: false);

        Assert.Empty(cut.FindAll("input"));
        Assert.Empty(cut.FindAll("[disabled], [aria-disabled]"));

        var line = Assert.Single(cut.FindAll("p.record-told"), p => p.TextContent.Contains(RecordForm.HiddenLabel, StringComparison.Ordinal));
        Assert.Contains(told, line.TextContent, StringComparison.Ordinal);
    }

    /// <summary>
    /// NotRead and Refused leave the draft empty by construction, so its Hidden is false for a reason that has
    /// nothing to do with the file. StoreReading.Read is the enum's default, which is why every other test in
    /// this file renders the line without naming it.
    /// </summary>
    [Theory]
    [InlineData(StoreReading.Read, true)]
    [InlineData(StoreReading.Refused, false)]
    [InlineData(StoreReading.NotRead, false)]
    public async Task TheReadOnlyHideLineIsOnlyToldWhereAStoreWasRead(StoreReading store, bool told)
    {
        await using var h = new Harness();
        var cut = h.Render(Draft(), editable: false, store: store);

        var lines = cut.FindAll("p.record-told").Where(p => p.TextContent.Contains(RecordForm.HiddenLabel, StringComparison.Ordinal));
        Assert.Equal(told ? 1 : 0, lines.Count());
    }

    /// <summary>
    /// The franchise's own half of that guard, and it is the half with a VALUE behind it rather than a flag.
    /// NotRead and Refused leave the draft empty by construction, so <c>Draft.Franchise</c> is empty for a
    /// reason that has nothing to do with the file: outside the guard the panel would tell the owner his
    /// film's franchise is "None." on the authority of a file nobody read, while a hand-written one sits
    /// in it unread.
    /// </summary>
    /// <remarks>
    /// A TWIN OF THE THEORY ABOVE AND NOT A SECOND AXIS ON IT, because the two lines can leave the guard
    /// one at a time. That theory filters on <see cref="RecordForm.HiddenLabel"/>, so it stays green while
    /// the franchise line is moved out and rendered in all three states -- which is the mutation this one
    /// exists to fail.
    /// </remarks>
    [Theory]
    [InlineData(StoreReading.Read, true)]
    [InlineData(StoreReading.Refused, false)]
    [InlineData(StoreReading.NotRead, false)]
    public async Task TheReadOnlyFranchiseLineIsOnlyToldWhereAStoreWasRead(StoreReading store, bool told)
    {
        await using var h = new Harness();
        var cut = h.Render(Draft(), editable: false, store: store);

        var lines = cut.FindAll("p.record-told")
            .Where(p => p.TextContent.Contains(RecordForm.FranchiseLabel, StringComparison.Ordinal));

        Assert.Equal(told ? 1 : 0, lines.Count());
    }
}
