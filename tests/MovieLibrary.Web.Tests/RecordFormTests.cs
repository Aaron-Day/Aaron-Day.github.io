using AngleSharp.Dom;
using Bunit;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.FluentUI.AspNetCore.Components;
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

            // The form renders Fluent controls, and FluentTextInput, FluentCheckbox and FluentButton all
            // resolve LibraryConfiguration from DI. Without this the first render throws before a single
            // assertion runs. EditorPage.Register does the same for the whole-page harnesses.
            Context.Services.AddFluentUIComponents();
            Context.Services.AddSingleton<IStatusRegion>(new EditorShellTests.SilentRegion());
            Context.Services.AddScoped<MovieLibrary.Web.Editor.Tmdb.TokenHolder>();
            Context.Services.AddScoped<MovieLibrary.Web.Editor.Tmdb.EditorTmdbClient>();
        }

        /// <param name="renewable">
        /// The remembered folder while a renewal is on offer. Null in every state but the lapsed-permission
        /// one, which is the only state that renders <see cref="RecordForm.RenewableFolderSentence"/> -- and
        /// so the only state in which that sentence's moved half belongs in the disclosure at all.
        /// </param>
        public IRenderedComponent<RecordForm> Render(
            RecordDraft draft, bool editable = true, bool api = true, string? folder = "MovieLibrary",
            StoreReading store = StoreReading.Read, bool saving = false, string outcome = "",
            FilmEntry? entry = null, string? renewable = null) =>
            Context.Render<RecordForm>(p => p
                .Add(f => f.Row, new WorklistRow(Movie, new string('a', 40), MovieLibrary.Core.Matching.Confidence.Uncertain, "x", entry))
                .Add(f => f.Draft, draft)
                .Add(f => f.Editable, editable)
                .Add(f => f.ApiSupported, api)
                .Add(f => f.FolderName, folder)
                .Add(f => f.RenewableFolder, renewable)
                .Add(f => f.Store, store)
                .Add(f => f.Saving, saving)
                .Add(f => f.Outcome, outcome)
                .Add(f => f.Save, () => Saves++)
                .Add(f => f.ChooseFolder, () => Grants++));

        public ValueTask DisposeAsync() => Context.DisposeAsync();
    }

    private static RecordDraft Draft(RecordOverride? saved = null) => RecordDraft.For(Movie, saved);

    /// <summary>Every box that holds a value, as against the override checkboxes and the chooser's radios.</summary>
    /// <remarks>
    /// <para>
    /// The lookup panel's two text boxes (the token and the query) are NOT draft fields: they carry no state
    /// sentence and write nothing to the draft, so they are excluded here and counted on their own where a
    /// test needs the raw total. Text inputs went from 9 to 11 when the panel arrived, on purpose.
    /// </para>
    /// <para>
    /// THE SELECTOR IS THE CUSTOM ELEMENT AND NOT <c>input[type=text]</c>, because the form's own boxes are
    /// <c>FluentTextInput</c> now and the real <c>&lt;input&gt;</c> is inside a shadow root bUnit never
    /// renders. The lookup panel's two are still native, which is why excluding them by id still works and
    /// why a bare <c>input</c> count in this file now means "the panel's, and the radios".
    /// </para>
    /// </remarks>
    private static IReadOnlyList<IElement> ValueInputs(IRenderedComponent<RecordForm> cut) =>
        cut.FindAll("fluent-text-input").Where(i => !(i.Id ?? "").Contains("-lookup-")).ToList();

    /// <summary>Types into a Fluent text box, the way the browser does.</summary>
    /// <remarks>
    /// <c>Immediate="true"</c> makes <c>FluentTextInput</c> raise its own <c>textimmediate</c> event on every
    /// keystroke; it binds no <c>oninput</c> at all, so bUnit's <c>Input()</c> throws "no handler" rather than
    /// failing an assertion. Measured off the rendered element: the only value-carrying handlers on a
    /// fluent-text-input are <c>ontextimmediate</c> and <c>onchange</c>.
    /// </remarks>
    private static void Type(IElement box, string text) =>
        box.TriggerEvent("ontextimmediate", new ChangeEventArgs { Value = text });

    /// <summary>Leaves a Fluent control, the way the browser does.</summary>
    /// <remarks>
    /// The form listens on <c>OnFocusOut</c>, which is <c>focusout</c> and not <c>blur</c> -- deliberately, so
    /// that leaving the shadow input counts. bUnit's <c>Blur()</c> dispatches <c>onblur</c>, which nothing here
    /// binds.
    /// </remarks>
    private static void Leave(IElement box) =>
        box.TriggerEvent("onfocusout", new Microsoft.AspNetCore.Components.Web.FocusEventArgs());

    [Fact]
    public async Task EveryInputHasARealLabelThatResolves()
    {
        await using var h = new Harness();
        var draft = Draft(new RecordOverride(Candidates: [807, 808], Runtime: 139));
        draft.AddExtra();
        var cut = h.Render(draft);

        // BOTH ELEMENT KINDS, AND THE FLUENT HALF IS WHY THIS LINE CHANGED. It read `input` alone until
        // 2026-12-24, and after the conversion that is the chooser's radios and the lookup panel's two
        // native boxes: the draft fields, the franchise and the extras rows are `fluent-text-input`,
        // whose real input is in a shadow root bUnit never renders. Assert.NotEmpty still passed on the
        // radios, so the test looked healthy while the placeholder ban below went unasserted for nine of the
        // form's eleven boxes -- Placeholder="@field.Resolved" on all of them passed the whole suite. Proved
        // by adding it to one field and watching this fail.
        //
        // THE COUNT IS ASSERTED, because the way a widened selector fails is by matching nothing while
        // reading perfectly, and NotEmpty cannot tell that from a pass. Eleven: eight draft fields, the
        // franchise, and this draft's one extras row, which is two boxes. It was twelve until the candidate
        // ids field went with the shortlist on 2026-12-24 -- the override checkboxes cost nothing here,
        // because a checkbox is not a text input and was never in this count.
        //
        // The raw selector and not ValueInputs: that helper drops the lookup panel's ids because its callers
        // count the FORM's own boxes, and this is the one test that has to cover every box on the page.
        var fluent = cut.FindAll("fluent-text-input");
        Assert.Equal(11, fluent.Count);

        var inputs = cut.FindAll("input").Concat(fluent).ToList();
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

        // A legend is not a heading, and this form still renders none -- which is what keeps the page's
        // heading-order skip guard reading an outline this component cannot disturb. The disclosure at the
        // foot of the form was the one thing that might have changed that answer, and it did not: its moved
        // halves are a <dl>, so they attribute every half to its control and add nothing to the rotor. Four
        // headings per opened row was the alternative, at a level that would have had to be invented against
        // the PAGE outline.
        Assert.Empty(cut.FindAll("h1, h2, h3, h4, h5, h6"));
    }

    /// <summary>
    /// The one option whose effect is said nowhere else says it beside itself, before the press, and goes on
    /// saying it after the press.
    /// </summary>
    /// <remarks>
    /// <para><b>THIS TEST WAS ABOUT THE SHORTLIST OPTION AND IS NOW ABOUT THE ONE OPTION LEFT WITH A
    /// DESCRIPTION.</b> It used to pin the paragraph that said what keeping a shortlist DECIDES: rendered
    /// inside the option list, immediately after its own radio, surviving the choice because the state
    /// sentence stops saying it at exactly the moment the owner is about to save. The option went on
    /// 2026-12-24 -- the owner does not keep shortlists and said so -- and its paragraph went with it. Every
    /// one of those properties is required of the paragraph that remains, which is the cost of leaving the
    /// match to the build, so the test is retargeted rather than deleted: what it was protecting is a rule
    /// about where a consequence is said, not a fact about one option.</para>
    /// <para><b>AND THIS ONE IS ON ITS RADIO'S aria-describedby, which the shortlist's deliberately was
    /// not.</b> That was measured: the shortlist's was ninety words, and a reader arrowing the options would
    /// have heard all of them every time the selection passed over it, in a group where the key that cuts the
    /// speech off is the key that changes the selection. This one is two sentences, and it is the only
    /// description in the group, so there is nothing for a traversal to wade through.</para>
    /// <para><b>No Fluent box carries the attribute</b>, which is the other half of what the association leg
    /// used to assert. A half-kept chain, where one field still pointed at a paragraph and the rest did not,
    /// is the state this suite must never report as healthy.</para>
    /// </remarks>
    [Fact]
    public async Task TheOneDescribedOptionSaysItsCostBesideItselfAndKeepsSayingItAfterThePress()
    {
        await using var h = new Harness();
        var cut = h.Render(Draft());

        var cost = Assert.Single(cut.FindAll($"[id='{Id("match-alone-cost")}']"));
        Assert.Equal(FieldDraft.AloneCost, cost.TextContent.Trim(), StringComparer.Ordinal);

        // ON THE RADIO IT IS ABOUT, and resolving, which is the association leg this test keeps.
        var alone = cut.Find($"[id='{Id("match-alone")}']");
        Assert.Equal(Id("match-alone-cost"), alone.GetAttribute("aria-describedby"), StringComparer.Ordinal);

        // NOT on a Fluent box, and not on any of them: the attribute came off every one together.
        Assert.All(ValueInputs(cut), box => Assert.False(box.HasAttribute("aria-describedby")));

        // It renders INSIDE the decision group, beside the option it is about, and not in a field's own
        // container -- the press is made in the group, so the consequence belongs there.
        Assert.NotNull(cost.Closest("fieldset.record-chooser"));
        Assert.Null(cost.Closest("div.record-field"));

        // Immediately after the option it is about, and inside the option list rather than after it, so it
        // stays under that option if another is ever added below.
        Assert.Equal(Id("match-alone"),
                     cost.PreviousElementSibling!.QuerySelector("input")!.Id, StringComparer.Ordinal);
        Assert.Contains("record-options", cost.ParentElement!.ClassName ?? "");

        // AND IT NAMES NO CONTROL IT CANNOT POINT AT. The sentence it replaced in this position named the
        // other option by its rendered label; this one names none, because what it describes is what happens
        // to the box below it, and that box is where the next tab stop lands.
        Assert.Equal(
            FieldDraft.LeaveMatchAlone,
            alone.Closest("label")!.TextContent.Trim(),
            StringComparer.Ordinal);

        // STILL THERE ONCE PRESSED. The state sentence is not, which is why this needed an id of its own.
        cut.Find($"[id='{Id("match-own-id")}']").Change(true);
        cut.Find($"[id='{Id("match-alone")}']").Change(true);

        Assert.Equal(FieldDraft.AloneCost,
                     cut.Find($"[id='{Id("match-alone-cost")}']").TextContent.Trim(), StringComparer.Ordinal);
        Assert.NotNull(cut.Find($"[id='{Id("match-alone-cost")}']").Closest("fieldset.record-chooser"));
    }

    /// <summary>
    /// Every field still RENDERS its state sentence, with its own id and its own text -- and nothing points
    /// at it any more.
    /// </summary>
    /// <remarks>
    /// <para>
    /// THIS TEST USED TO BE THE DESCRIBED-BY CHAIN, and the chain is gone. <c>FluentTextInput</c> puts the
    /// real <c>&lt;input&gt;</c> in a shadow root and binds no <c>aria-*</c> on to it, so an
    /// <c>aria-describedby</c> written here would sit on a host with no role, naming ids the input it stands
    /// for cannot see. The owner was asked with the cost spelled out -- nine fields' state sentence, format
    /// hint and save error stop being announced on focus -- and accepted it. RecordForm.razor carries the
    /// reason beside the markup.
    /// </para>
    /// <para>
    /// WHAT IS LEFT IS WORTH MORE THAN NOTHING, which is why this was repurposed rather than deleted. The
    /// sentences are still on the page, still in reading order beside their field, and a reader who browses
    /// rather than tabs still meets them. The failure this guards is the one that would be invisible: a
    /// field whose paragraph quietly stops rendering, or renders empty, now that no attribute references it
    /// and no id-resolution test can notice it is gone. The second leg -- that NO box carries the attribute
    /// -- is the other half: a chain half-restored on one field would be worse than none, because it would
    /// read as healthy.
    /// </para>
    /// </remarks>
    [Fact]
    public async Task EveryFieldStillRendersItsStateSentenceThoughNothingPointsAtIt()
    {
        await using var h = new Harness();
        var draft = Draft();
        var cut = h.Render(draft);

        var inputs = ValueInputs(cut);
        Assert.Equal(9, inputs.Count);

        // Nine Fluent boxes in the form, and the lookup panel's two, which are the only native text inputs
        // left on this page. It was ten and twelve until the candidate ids field went with the shortlist on
        // 2026-12-24. Counted apart rather than together, because they are different elements and a single
        // total would hide one kind turning into the other.
        Assert.Equal(2, cut.FindAll("input").Count(i => i.GetAttribute("type") == "text"));
        Assert.Equal(11, cut.FindAll("fluent-text-input").Count + 2);

        // THE FRANCHISE IS EXEMPT, AND THAT IS WHAT IT IS FOR: it overrides nothing, so there is no state
        // for a sentence to name and nothing to describe it with. Taken out BY ID rather than by the absence
        // of the attribute this rule is about, which would excuse any field that quietly lost its
        // description. Its own plainness is asserted, positively, in
        // TheFranchiseIsAPlainLabelledInputWithNoOverrideBoxAndNoGovernedSentence; what is checked here is
        // that the exemption covers exactly one input and that the other eight ARE the draft's eight fields.
        Assert.Single(inputs, i => i.Id == Id("franchise"));
        var described = inputs.Where(i => i.Id != Id("franchise")).ToList();
        Assert.Equal(draft.Fields.Count, described.Count);

        foreach (var input in described)
        {
            // The sentence is still rendered, still carries the id the markup builds from the field's own
            // slug, and still holds text. Asserted off the INPUT's id rather than off a list of slugs, so a
            // field that is renamed takes its paragraph with it or fails here.
            var state = Assert.Single(cut.FindAll($"[id='{input.Id}-state']"));
            Assert.False(string.IsNullOrWhiteSpace(state.TextContent));
            Assert.Equal("p", state.LocalName);
            Assert.Contains("record-field-state", state.ClassList);

            // And it is this field's own paragraph, in the same container: the sentence a browsing reader
            // meets after the box is the one about that box.
            Assert.Same(input.Closest("div.record-field"), state.Closest("div.record-field"));

            // THE ATTRIBUTE IS GONE, ON EVERY BOX. Not "gone on this one": the loss was accepted whole, and
            // a single box that still carried a list would point at paragraphs its shadow input cannot see.
            Assert.False(input.HasAttribute("aria-describedby"));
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
        // whether the box holds anything or not, so "shows" would be a claim about the file that is not
        // true.
        Assert.DoesNotContain("show", runtime.TextContent, StringComparison.OrdinalIgnoreCase);

        // The error paragraph is rendered ONLY while that error exists, which was true before any of this and
        // is the one leg of the old chain that did not depend on the attribute: an always-rendered empty
        // paragraph is a blank line under a field that has nothing wrong with it.
        Assert.Empty(cut.FindAll($"[id='{Id("tmdb-id-error")}']"));
        Assert.Empty(cut.FindAll("[aria-describedby*='-error']"));
    }

    /// <summary>The eight draft fields, in render order, as the markup slugs them.</summary>
    private static readonly string[] FieldSlugs =
    [
        "tmdb-id", "display-title", "sort-title", "year", "runtime",
        "directors", "apple-genre", "purchase-info",
    ];

    /// <summary>
    /// The ids of the paragraphs that describe one field, in the order a reader meets them on the page.
    /// </summary>
    /// <remarks>
    /// This replaced a read of the field's <c>aria-describedby</c>. The attribute is gone -- see
    /// <see cref="EveryFieldStillRendersItsStateSentenceThoughNothingPointsAtIt"/> -- so the order that is
    /// left to defend is the DOCUMENT order, which is what a reader browsing the page meets and the only
    /// order anything still has. This read "The candidates field's 'decides' paragraph is not here on
    /// purpose": that field, that paragraph and the test that asserted it all went with the shortlist on
    /// 2026-12-24. What this helper still does not reach is the chooser's own cost paragraph, for the same
    /// reason the old sentence gave -- it renders beside the option it describes, inside the chooser's
    /// fieldset rather than any field's container, and
    /// <see cref="TheOneDescribedOptionSaysItsCostBesideItselfAndKeepsSayingItAfterThePress"/> asserts it
    /// there.
    /// </remarks>
    private static string[] Paragraphs(IRenderedComponent<RecordForm> cut, string slug) =>
        cut.Find($"[id='{Id(slug)}']").Closest("div.record-field")!
            .QuerySelectorAll("p[id]").Select(p => p.Id!).ToArray();

    /// <summary>The text a reader SEES: this paragraph's own text nodes, with the clipped span left out.</summary>
    private static string Shown(IElement state) =>
        string.Concat(state.ChildNodes.Where(n => n.NodeType == NodeType.Text).Select(n => n.TextContent)).Trim();

    /// <summary>
    /// THE ORDER THE PARAGRAPHS RENDER IN, AND THAT THE STATE ELEMENT ALWAYS HOLDS TEXT. This is the one
    /// assertion the redesign rests on. The state paragraph does not hold a sentence -- it holds a clipped
    /// relation and a bare value -- so if that element ever rendered empty, a reader arriving at the field
    /// would get its name, its value and nothing at all about what the site holds.
    /// </summary>
    /// <remarks>
    /// <para><b>Three states per field, never only the one a fresh draft opens in.</b> Unset, override
    /// ticked, and ticked with the box emptied -- the third is the state that would catch a paragraph
    /// rewired to read <c>Typed</c>. <see cref="FieldDraft.ShortValue"/> is what makes all three safe,
    /// because it reads <c>Resolved</c> and <c>Blank</c> and the box cannot touch either.</para>
    /// <para><b>The order is pinned on the longest run there is</b> -- the shortlist's four paragraphs -- as
    /// a whole sequence rather than as "the error is somewhere in it", because a reorder anywhere inside is
    /// the silent failure: every paragraph still renders, every one still has text, and only the reading
    /// order is wrong. THIS USED TO BE THE <c>aria-describedby</c> LIST and is now document order, for the
    /// reason <see cref="Paragraphs"/> gives: with the attribute gone, where the paragraph sits on the page
    /// is the whole of what tells a reader which field it belongs to, so the order carries more now than it
    /// did, not less.</para>
    /// <para>Literals throughout, never <c>field.Relation</c> or <c>field.ShortValue</c> read back: a test
    /// that reads the members the markup renders from asserts only that the page agrees with itself.</para>
    /// </remarks>
    [Fact]
    public async Task TheDescribedByListKeepsItsOrderAndTheStateElementAlwaysHoldsText()
    {
        await using var h = new Harness();

        // ---------------------------------------- the relation is SPOKEN and the value is SHOWN
        var cut = h.Render(Draft());

        // TWO OF THE EIGHT SPEAK NOTHING IN FRONT OF THE VALUE, and that is the fix of 2026-12-24 rather
        // than two fields missing a relation. A relation is lifted from the arm of the field's sentence
        // that HAS a value, so in front of the field's Blank word it read "The site uses TMDB id No match."
        // -- on the worklist's commonest row -- and "The site shows None." for a genre and a purchase the
        // catalog holds neither of. The blank word is already a sentence, so it stands alone and the clipped
        // span is not rendered at all. It was three of nine while the shortlist was a field, whose relation
        // was spoken in front of "None kept." in every render, including after he had typed a list into it.
        (string Slug, string Spoken, string Shown)[] expected =
        [
            ("tmdb-id", "The site uses TMDB id ", "550"),
            ("display-title", "The site shows ", "Fight Club"),
            ("sort-title", "The site sorts this under ", "Fight Club"),
            ("year", "The site shows ", "1995"),
            ("runtime", "Saved as ", "139 minutes"),
            ("directors", "The site shows ", "David Fincher"),
            ("apple-genre", "", "None."),
            ("purchase-info", "", "None."),
        ];

        Assert.Equal(FieldSlugs, expected.Select(e => e.Slug).ToArray());

        foreach (var (slug, spoken, shown) in expected)
        {
            var state = Assert.Single(cut.FindAll($"[id='{Id(slug + "-state")}']"));
            var clipped = state.QuerySelectorAll("span.visually-hidden");

            if (spoken.Length == 0)
            {
                // NO SPAN AT ALL, and not an empty one: an element holding nothing is markup a later reader
                // has to work out the emptiness of, and there is nothing for it to hold here.
                Assert.Empty(clipped);
            }
            else
            {
                // The relation, with the trailing space the Razor compiler drops when it is written as markup
                // rather than concatenated -- without it a reader hears "The site shows1995".
                var span = Assert.Single(clipped);
                Assert.Equal(spoken, span.TextContent, StringComparer.Ordinal);
                Assert.EndsWith(" ", span.TextContent, StringComparison.Ordinal);
            }

            // WHAT A READER HEARS, WHOLE, and this is the assertion the defect above would have failed: both
            // halves were separately right and it was their JOIN that said "The site uses TMDB id No match."
            // Nothing between the two and nothing in front of either.
            Assert.Equal(spoken + shown, state.TextContent.Trim(), StringComparer.Ordinal);

            // The bare value, on its own, on screen. NEVER the sentence around it: that is the density.
            Assert.Equal(shown, Shown(state), StringComparer.Ordinal);
            Assert.DoesNotContain("Not overridden", Shown(state), StringComparison.Ordinal);
            Assert.DoesNotContain("Overridden", Shown(state), StringComparison.Ordinal);
            Assert.DoesNotContain("\"", Shown(state), StringComparison.Ordinal);
        }

        // ---------------------------------------- the error is LAST, and the whole order is the contract
        //
        // ON THE GOVERNED FIELD, which is the only field that still carries two paragraphs before the error:
        // the sentence naming the control that decides it, then what the site holds. It used to be asserted
        // on the candidate ids, whose four paragraphs -- governed, state, format, error -- were the longest
        // list on the form; that field went with the shortlist on 2026-12-24 and the id is what is left.
        var second = h.Render(Draft());
        Type(second.Find($"[id='{Id("tmdb-id")}']"), "nonsense");
        Leave(second.Find($"[id='{Id("tmdb-id")}']"));

        Assert.Equal(
            [Id("tmdb-id-governed"), Id("tmdb-id-state"), Id("tmdb-id-error")],
            Paragraphs(second, "tmdb-id"));

        // And the error leaves the list the moment it is answered, from the same end.
        second.Find($"[id='{Id("match-own-id")}']").Change(true);
        Type(second.Find($"[id='{Id("tmdb-id")}']"), "807");
        Leave(second.Find($"[id='{Id("tmdb-id")}']"));

        Assert.Equal(
            [Id("tmdb-id-governed"), Id("tmdb-id-state")],
            Paragraphs(second, "tmdb-id"));

        // ---------------------------------------- the state paragraph holds text, in every state the box reaches
        var third = h.Render(Draft());

        // THE STATES A BOX REACHES ARE NOW TYPED ONES, which is what Change B did to this loop: it used to
        // tick each field's override box, then empty it, because those were the two states a box could be
        // put into. There is no box to tick, so the states are "as opened", "holding a value" and "emptied
        // again" -- and the paragraph must hold text in all three, exactly as before.
        foreach (var slug in FieldSlugs)
        {
            StateIsFirstAndHoldsText(third, slug, "as opened");
            Assert.Empty(third.FindAll($"[id='{Id(slug + "-override")}']"));

            Type(third.Find($"[id='{Id(slug)}']"), slug == "tmdb-id" ? "807" : "something");
            StateIsFirstAndHoldsText(third, slug, "holding a value");

            Type(third.Find($"[id='{Id(slug)}']"), "");
            StateIsFirstAndHoldsText(third, slug, "emptied again");
        }
    }

    /// <summary>
    /// The state paragraph is the first thing after the field's box, and it holds text.
    /// </summary>
    /// <remarks>
    /// "First" used to mean <c>ids[0]</c> of the described-by list. With the attribute gone it means first
    /// ON THE PAGE after the control, which is the position a reader actually meets, and it is read off the
    /// box's own ancestor rather than off a list of ids -- a paragraph that moved out of its field's
    /// container would pass an id lookup and fail here.
    /// </remarks>
    private static void StateIsFirstAndHoldsText(
        IRenderedComponent<RecordForm> cut, string slug, string state)
    {
        // The box sits in the fluent-field the component wraps itself in; the state paragraph is that
        // wrapper's next sibling.
        var box = cut.Find($"[id='{Id(slug)}']");
        var after = box.Closest("fluent-field")!.NextElementSibling;

        Assert.NotNull(after);
        Assert.Equal(Id(slug + "-state"), after.Id, StringComparer.Ordinal);

        var first = Assert.Single(cut.FindAll($"[id='{Id(slug + "-state")}']"));
        Assert.False(
            string.IsNullOrWhiteSpace(first.TextContent),
            $"{slug} ({state}): the state paragraph holds no text, so the field says nothing about what the "
            + "site holds.");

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

            // A TEXT BOX AND NOT A SPINNER, asserted by WHICH COMPONENT renders rather than by a type
            // attribute. The old assertion read type="text" off a native input; a fluent-text-input carries
            // no type in the render at all -- the custom element sets its own at connect time -- so reading
            // it back would compare null with null for a number field too. FluentNumberField is the control
            // this must never become, and it renders a different element, so the element name is the test.
            Assert.Equal("fluent-text-input", input.LocalName, StringComparer.Ordinal);
            Assert.Equal("numeric", input.GetAttribute("inputmode"));
        }

        // m4 WAS ABOUT THE CANDIDATES FIELD, which took no numeric keypad because the keypad has no comma.
        // That field went with the shortlist on 2026-12-24, and the rule it stood for is kept as its
        // complement: the keypad is on the three integer fields and NOWHERE else, so a text field that
        // acquires one -- a list, a date, anything with a separator in it -- fails here.
        Assert.Equal(
            [Id("tmdb-id"), Id("year"), Id("runtime")],
            cut.FindAll("[inputmode]").Select(i => i.Id));

        // m9: every one of these turns on native constraint validation, whose bubble is a second error channel
        // nothing references -- a second way of saying what is wrong, which cannot be measured for contrast.
        // Both element kinds are named: the form's own boxes are Fluent and the lookup panel's are native.
        Assert.Empty(cut.FindAll("input[type=number], fluent-number-field"));
        foreach (var banned in new[] { "pattern", "min", "max", "step", "maxlength", "required" })
            Assert.Empty(cut.FindAll($"input[{banned}], fluent-text-input[{banned}]"));
    }

    /// <summary>
    /// An invalid field says so in visible text, in its own container, and its box carries no ARIA that
    /// cannot reach a reader.
    /// </summary>
    /// <remarks>
    /// <para><b>This test used to say the field said so TWO ways, and the second way was never real.</b> It
    /// was called <c>AnInvalidFieldSaysSoBothWaysAndNeitherAlone</c> and read <c>aria-invalid="true"</c> off
    /// the <c>fluent-text-input</c> host, which is where the form wrote it and where nothing read it: the
    /// 5.1.0 bundle contains the string <c>aria-invalid</c> zero times, the element declares no such
    /// property, and the input that takes focus is in a shadow root bUnit does not render. So the assertion
    /// was green against markup no reader ever met.</para>
    /// <para>The attribute came off on 2026-12-24 and this pins its ABSENCE instead, which is the one
    /// assertion a dead attribute cannot satisfy. It is not a behaviour change: nothing was announced before
    /// and nothing is announced now. What a reader gets is the visible message, so what this test holds is
    /// that message's WORDS and its POSITION.</para>
    /// </remarks>
    [Fact]
    public async Task AnInvalidFieldSaysSoInTextAndItsBoxCarriesNoAriaThatCannotWork()
    {
        await using var h = new Harness();
        var draft = Draft();
        var cut = h.Render(draft);

        Type(cut.Find($"[id='{Id("year")}']"), "1500");
        Leave(cut.Find($"[id='{Id("year")}']"));

        var input = cut.Find($"[id='{Id("year")}']");

        var error = cut.Find($"[id='{Id("year-error")}']");
        var message = error.TextContent.Trim();
        Assert.Equal("Enter a release year between 1870 and 2200.", message);

        // NEITHER INERT ATTRIBUTE, ON ANY OF THE FORM'S FLUENT BOXES AND NOT ONLY ON THE ONE IN ERROR.
        // Both would sit on a roleless host in front of a shadow input, where nothing forwards them, so
        // either one re-added reads as a working chain and delivers no speech. Over every box, because the
        // way this comes back is a ninth field written from the wrong template rather than this one.
        Assert.All(ValueInputs(cut), box => Assert.False(box.HasAttribute("aria-invalid")));
        Assert.All(ValueInputs(cut), box => Assert.False(box.HasAttribute("aria-describedby")));
        Assert.Contains(input.Id, ValueInputs(cut).Select(b => b.Id), StringComparer.Ordinal);

        // THE ERROR USED TO BE REFERENCED, AND NOW IT IS ONLY PLACED. aria-describedby came off every Fluent
        // box with the owner's agreement, so what is left to assert is that the message renders in this
        // field's own container, directly under the box a reader has just left -- the position is the whole
        // of the association now. A message in some other field's container would pass an id lookup and fail
        // here.
        Assert.Same(input.Closest("div.record-field"), error.Closest("div.record-field"));
        Assert.Equal(Id("year-error"), Paragraphs(cut, "year").Last(), StringComparer.Ordinal);

        // And the message says WHAT is wrong, which is now the whole of what any reader gets: "Invalid" would
        // say only that something is, which is all the removed flag ever pretended to carry.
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
        Assert.Equal("true", cut.Find("fluent-button.record-save").GetAttribute("aria-disabled"));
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
        Assert.Empty(cut.FindAll("fluent-button.record-save"));
        Assert.Empty(cut.FindAll("fluent-button.record-folder"));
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

        // WITH A SHORTLIST IN THE FILE, so the per-candidate shortcuts are inside the duplicate-name check
        // below as well as the two decision options. The group itself always renders now; before 3.2 it did
        // not, and without a saved shortlist this check was asked of a form that had no radios in it at all.
        var draft = Draft(new RecordOverride(Candidates: [807, 808], Runtime: 139));
        draft.AddExtra();
        draft.AddExtra();
        draft.AddExtra();
        draft.Extras[2].Name = "collection";
        var cut = h.Render(draft);

        // Two decision options plus one shortcut per offered id.
        Assert.Equal(4, cut.FindAll("fieldset.record-chooser input[type=radio]").Count);

        // Both halves of A29, not either/or: the legend names the group and is NOT part of an input's
        // accessible name, so without unique label text twelve inputs are all called "Field name".
        var rows = cut.FindAll("fieldset.record-extra");
        Assert.Equal(3, rows.Count);
        Assert.Equal("Extra field 3", rows[2].QuerySelector("legend")!.TextContent.Trim());
        Assert.Equal("Field 3 name", cut.Find($"label[for='{Id("extra-3-name")}']").TextContent.Trim());
        Assert.Equal("Field 3 value", cut.Find($"label[for='{Id("extra-3-value")}']").TextContent.Trim());

        // SC 2.5.3: the name CONTAINS the visible text verbatim, and the position comes first so the name is
        // stable while he types the key and unique when two rows hold the same text.
        var remove = rows[2].QuerySelector("fluent-button.record-remove")!;
        Assert.Equal("Remove", remove.TextContent.Trim());
        Assert.Equal("Remove field 3, \"collection\"", remove.GetAttribute("aria-label"));
        Assert.Equal("Remove field 2", rows[1].QuerySelector("fluent-button.record-remove")!.GetAttribute("aria-label"));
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
        Type(cut.Find($"[id='{Id("extra-2-name")}']"), "col");
        Assert.Equal(string.Empty, Reference(2));
        Type(cut.Find($"[id='{Id("extra-2-name")}']"), "coll");
        Assert.Equal(string.Empty, Reference(2));

        // Keyed on the LOOP INDEX, removing an earlier row shifts every key below it, so the row he was in
        // would be patched into the element ABOVE and his own element destroyed. Focus after the remove goes
        // to the surviving row's name input, and which element that is answers the question.
        cut.FindAll("fluent-button.record-remove")[0].Click();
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

        cut.Find("fluent-button.record-add").Click();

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
        var add = cut.Find("fluent-button.record-add").GetAttribute("blazor:elementreference")!;

        // The pressed control is destroyed by the action it performs, so focus goes to the next row's name.
        var before = Focuses(h).Count;
        cut.FindAll("fluent-button.record-remove")[0].Click();
        Assert.Equal(before + 1, Focuses(h).Count);
        Assert.Equal(second, ((ElementReference)Focuses(h)[^1].Arguments[0]!).Id);

        // The last row leaves nothing below it, so focus goes to the Add button rather than to the body.
        cut.Find("fluent-button.record-remove").Click();
        Assert.Empty(cut.FindAll("fieldset.record-extra"));
        Assert.Equal(add, ((ElementReference)Focuses(h)[^1].Arguments[0]!).Id);
    }

    /// <summary>
    /// 3.2: the match is ONE decision, so it is one radio group, with a fieldset and a legend, and it is
    /// there whether or not a shortlist has been saved. It used to render only once candidates were ALREADY
    /// in the file, which left the two override checkboxes as the only way to decide a record's first
    /// correction -- and those two boxes, sharing their first word and meaning opposite things, are the
    /// defect. No field has one now.
    /// </summary>
    /// <remarks>
    /// The group is asserted in BOTH states, because "always rendered" is the fix and a test that only ever
    /// renders the saved-shortlist draft would have passed before the fix too. The per-candidate shortcuts
    /// are still conditional, and that is A31 rather than 3.2: there is nothing to offer until the file
    /// holds some ids.
    /// <para><b>TWO OPTIONS, AND STILL NOT A CHECKBOX.</b> The shortlist option went on 2026-12-24, so a
    /// single checkbox would now express the same two states in fewer pixels. It must not: a checkbox PAIR
    /// is what caused the original defect, and the fieldset and legend are what make this read AS a decision
    /// about the record rather than as a setting on the box below. The accessibility lead ruled on this when
    /// the option was removed, and the last leg of this test is what fails if it is collapsed.</para>
    /// <para>The checkbox count is the form's whole answer to Change B: one box on the form, and it is the
    /// hide box, which is not a field's override and never was.</para>
    /// </remarks>
    [Fact]
    public async Task TheMatchDecisionIsOneRadioGroupThatIsAlwaysThereAndNoFieldHasACheckbox()
    {
        await using var h = new Harness();

        // FIRST CORRECTION, nothing saved: the decision is still offered, and that is the repair.
        var fresh = h.Render(Draft());
        var freshGroup = fresh.Find("fieldset.record-chooser");
        Assert.Equal(
            [FieldDraft.LeaveMatchAlone, FieldDraft.DecideMatchById],
            freshGroup.QuerySelectorAll("input[type=radio]")
                .Select(r => r.Closest("label")!.TextContent.Trim()).ToList());
        Assert.True(fresh.Find($"[id='{Id("match-alone")}']").HasAttribute("checked"));

        // TWO OPTIONS AND NOT ONE CHECKBOX: a fieldset, a legend, and radios inside it.
        Assert.Equal(FieldDraft.MatchLegend, freshGroup.QuerySelector("legend")!.TextContent.Trim());
        Assert.Empty(freshGroup.QuerySelectorAll("fluent-checkbox, input[type=checkbox]"));

        // The boxes that caused this are gone, and so is every other field's -- a populated box is the
        // override now. The one that is left is the hide box, which overrides no pipeline value.
        Assert.Empty(fresh.FindAll($"[id='{Id("tmdb-id-override")}']"));
        Assert.Empty(fresh.FindAll($"[id='{Id("candidates-override")}']"));
        Assert.Empty(fresh.FindAll("label.record-toggle fluent-checkbox[id$='-override']"));
        var box = Assert.Single(fresh.FindAll("fluent-checkbox"));
        Assert.Equal(Id("hide"), box.Id, StringComparer.Ordinal);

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
        Assert.Equal(4, radios.Count);

        // ONE NAME ACROSS ALL FOUR, which is what makes them one decision: the generic id option and the
        // per-candidate shortcuts in two groups would be two decisions, and both could be checked at once --
        // the exact state the two checkboxes allowed.
        Assert.All(radios, r => Assert.Equal($"row-{K}-match", r.GetAttribute("name")));
        Assert.Equal(
            [FieldDraft.LeaveMatchAlone, FieldDraft.DecideMatchById, "Use 807", "Use 808"],
            radios.Select(r => r.Closest("label")!.TextContent.Trim()).ToList());

        // A31: the ids the file holds are offered as values, so nothing is retyped to decide between them.
        // C3: the record opens with the ALONE option checked rather than with no option checked at all --
        // there is no option for holding a shortlist any more, and an unchecked group of two is a 4.1.2
        // defect that only a record like this one would ever have shown.
        Assert.Empty(cut.FindAll($"[id='{Id("candidates")}']"));
        Assert.True(radios[0].HasAttribute("checked"));
        Assert.Equal(1, radios.Count(r => r.HasAttribute("checked")));

        // Not buttons: A32 forbids a focus move on choosing, so with buttons nothing would announce the
        // change and A48 leaves no region to fix it with. The checked state IS the announcement.
        var focuses = Focuses(h).Count;
        cut.Find($"[id='{Id("match-use-807")}']").Change(true);
        Assert.Equal(focuses, Focuses(h).Count);
        Assert.Equal("807", cut.Find($"[id='{Id("tmdb-id")}']").GetAttribute("value"));
        Assert.Equal(0, h.Saves);

        // STILL EXACTLY ONE CHECKED, after a press that rewrote the field. Two checkboxes could not say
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
    /// the TMDB id I enter below" while "Use 807" is checked sets a boolean that is already set: the render
    /// tree comes out identical, Blazor emits no DOM edit, and the browser's own native check move stands
    /// with nothing behind it -- the group SHOWS the option he pressed and the component still reads the
    /// other one. The announcement and the component disagree until some later press happens to differ.
    /// <para><b>THE PAIR THIS USED TO ESCAPE FROM NO LONGER EXISTS.</b> Two governed fields meant two
    /// <c>Overridden</c> booleans and a state where both were set, which no press could produce but code
    /// could: the group then rendered with NOTHING checked, deliberately, so that every option was a live
    /// press and any one of them resolved it. With one governed field <c>Decided</c> is total, so the last
    /// legs of this test are now the opposite assertion -- never nothing checked, from any starting state,
    /// including the one a hand-written shortlist record opens in.</para>
    /// </remarks>
    [Fact]
    public async Task PressingAnyOptionLeavesExactlyOneCheckedRadioAndItIsTheOnePressed()
    {
        await using var h = new Harness();
        var draft = Draft(new RecordOverride(Candidates: [807, 808], Runtime: 139));
        var cut = h.Render(draft);

        string[] every = ["match-alone", "match-own-id", "match-use-807", "match-use-808"];

        static List<string> CheckedIn(IRenderedComponent<RecordForm> rendered) =>
            rendered.Find("fieldset.record-chooser")
                .QuerySelectorAll("input[type=radio]")
                .Where(r => r.HasAttribute("checked"))
                .Select(r => r.Id!)
                .ToList();

        // ONE CHECKED BEFORE ANY PRESS, on a record whose file holds a shortlist: C3 at the markup.
        Assert.Equal([Id("match-alone")], CheckedIn(cut));

        // Every ORDERED PAIR, so each option is pressed from each of the states the others leave behind --
        // which is what makes this a sequence test and not four independent ones. The defect this control
        // replaces was reachable only by a sequence.
        foreach (var from in every)
        {
            foreach (var to in every)
            {
                cut.Find($"[id='{Id(from)}']").Change(true);
                Assert.Equal([Id(from)], CheckedIn(cut));

                cut.Find($"[id='{Id(to)}']").Change(true);
                Assert.Equal([Id(to)], CheckedIn(cut));
            }
        }

        // AND NO STATE OF THE DRAFT LEAVES THE GROUP EMPTY, which is the assertion that replaced the escape
        // legs: with two options, nothing checked is a 4.1.2 defect in the smallest group there is, and the
        // reading that produces it -- a shortlist in the file counted as a decision -- is the one C3 forbids.
        foreach (var state in new Action[]
                 {
                     () => draft.Decide(RecordDraft.MatchDecision.Alone),
                     () => draft.Decide(RecordDraft.MatchDecision.Id),
                     () => draft.Choose(807),
                     () => { draft.Decide(RecordDraft.MatchDecision.Id); draft.TmdbId.Typed = ""; },
                     () => { draft.Decide(RecordDraft.MatchDecision.Alone); draft.TmdbId.Typed = "550"; },
                 })
        {
            state();
            Assert.Single(CheckedIn(h.Render(draft)));
        }
    }

    /// <summary>
    /// SC 3.3.7 Redundant Entry. A radio group selects as it TRAVERSES, so a keyboard reader who arrows down
    /// the options to read them runs every handler on the way past -- and the option that leaves the match to
    /// the build empties the id box. Arrowing back is not an undo unless the text was kept.
    /// </summary>
    /// <remarks>
    /// It was the SHORTLIST box that made this bite, and that box is gone: with nothing offered, its refill
    /// had nothing to refill from, so a shortlist he had just typed came back blank and the field then
    /// reported that nothing was entered. The id box has a weaker fallback that is not nothing -- the value
    /// the site already shows -- so what is lost there is the id he MEANT, replaced by the one he was
    /// correcting away from, which is the same redundant entry with a quieter symptom. The override checkbox
    /// this control replaces never did either -- FieldDraft.Tick leaves the text alone on the way out,
    /// deliberately.
    /// </remarks>
    [Fact]
    public async Task ArrowingPastTheOptionsDoesNotDestroyWhatHeTyped()
    {
        await using var h = new Harness();

        // FIRST CORRECTION, which is the case this whole control exists for.
        var draft = Draft();
        var cut = h.Render(draft);

        // 603 and NOT 550: the record's own id is what the prefill falls back to, so a typed 550 would pass
        // this leg even if nothing had been set aside at all.
        cut.Find($"[id='{Id("match-own-id")}']").Change(true);
        Type(cut.Find($"[id='{Id("tmdb-id")}']"), "603");
        cut.Find($"[id='{Id("match-alone")}']").Change(true);
        Assert.Equal("", cut.Find($"[id='{Id("tmdb-id")}']").GetAttribute("value"));

        cut.Find($"[id='{Id("match-own-id")}']").Change(true);
        Assert.Equal("603", cut.Find($"[id='{Id("tmdb-id")}']").GetAttribute("value"));
        Assert.Null(draft.ProblemFor(draft.TmdbId));

        // And again over the option that would otherwise have replaced it with a prefill.
        cut.Find($"[id='{Id("match-own-id")}']").Change(true);
        Type(cut.Find($"[id='{Id("tmdb-id")}']"), "550");
        cut.Find($"[id='{Id("match-alone")}']").Change(true);
        cut.Find($"[id='{Id("match-own-id")}']").Change(true);
        Assert.Equal("550", cut.Find($"[id='{Id("tmdb-id")}']").GetAttribute("value"));

        // AND AN OFFERED ID IS NEVER WHAT COMES BACK. It has a radio of its own, so it was never typed and
        // is never lost; keeping it would overwrite the id he really did enter.
        var offered = Draft(new RecordOverride(Candidates: [807, 808], Runtime: 139));
        var second = h.Render(offered);

        second.Find($"[id='{Id("match-own-id")}']").Change(true);
        Type(second.Find($"[id='{Id("tmdb-id")}']"), "550");
        second.Find($"[id='{Id("match-use-807")}']").Change(true);
        Assert.Equal("807", second.Find($"[id='{Id("tmdb-id")}']").GetAttribute("value"));

        second.Find($"[id='{Id("match-own-id")}']").Change(true);
        Assert.Equal("550", second.Find($"[id='{Id("tmdb-id")}']").GetAttribute("value"));
    }

    /// <summary>
    /// SC 3.3.2. The one field whose value is NOT saved by typing it carries the instruction saying so:
    /// always rendered, naming the choice that saves it. No other field carries anything in that position,
    /// and that is a ruling, not an omission.
    /// </summary>
    /// <remarks>
    /// <para><b>IT WAS A PARTITION AND IT IS NOW A SINGLETON.</b> Every field used to have either an override
    /// checkbox or, where the decision control governed it, the sentence that stood in the box's place --
    /// because the box WAS an instruction: always rendered, above the caption, naming the field, and saying
    /// before he typed that the input saves nothing until the box is ticked. The boxes went on 2026-12-24,
    /// when the owner asked for a populated field to mean overridden. Typing IS saving for those seven
    /// fields now, so they have no precondition to state and NOTHING stands where their boxes were.</para>
    /// <para><b>Do not "restore the symmetry" with a sentence for the seven.</b> It would describe a rule the
    /// form does not have. The one field that still needs its sentence is the TMDB id, whose precondition
    /// survived intact: the radio group decides whether the id is written, and the box alone cannot say which
    /// option is chosen. If a field here ever gains an unstated precondition again it needs a sentence of its
    /// own, and this test is where that would be pinned.</para>
    /// </remarks>
    [Fact]
    public async Task OnlyTheGovernedFieldCarriesAnInstructionAndTheOthersCarryNothingInItsPlace()
    {
        await using var h = new Harness();
        var draft = Draft();
        var cut = h.Render(draft);

        var governed = Assert.Single(draft.Fields, f => f.GoverningChoice.Length > 0);
        Assert.Same(draft.TmdbId, governed);

        // NO OVERRIDE BOX ANYWHERE. The one checkbox on the form is the hide box, which is not a field's.
        Assert.Empty(cut.FindAll("fluent-checkbox[id$='-override']"));
        var box = Assert.Single(cut.FindAll("fluent-checkbox"));
        Assert.Equal(Id("hide"), box.Id, StringComparer.Ordinal);

        foreach (var (slug, field) in new[]
                 {
                     ("tmdb-id", draft.TmdbId),
                     ("display-title", draft.DisplayTitle), ("sort-title", draft.SortTitle),
                     ("year", draft.Year), ("runtime", draft.Runtime), ("directors", draft.Directors),
                     ("apple-genre", draft.AppleGenre), ("purchase-info", draft.PurchaseInfo),
                 })
        {
            // THE PARAGRAPHS THIS FIELD RENDERS, in the order a reader meets them. This read the field's
            // aria-describedby until the boxes became Fluent and the attribute came off all of them
            // together; the failure it catches is unchanged -- a field claiming a precondition it has not
            // got, or the governed one losing the only statement of the one it has.
            var paragraphs = Paragraphs(cut, slug);

            Assert.Empty(cut.FindAll($"[id='{Id(slug + "-override")}']"));

            if (field.GoverningChoice.Length == 0)
            {
                Assert.Empty(cut.FindAll($"[id='{Id(slug + "-governed")}']"));
                Assert.DoesNotContain(Id(slug + "-governed"), paragraphs, StringComparer.Ordinal);
                Assert.Equal(string.Empty, field.GovernedSentence);

                // AND ITS ONE PARAGRAPH IS THE STATE SENTENCE, which says what the SITE holds and claims
                // nothing about whether the box is saved. Nothing was invented to replace the box.
                Assert.Equal([Id(slug + "-state")], paragraphs);
                continue;
            }

            var sentence = Assert.Single(cut.FindAll($"[id='{Id(slug + "-governed")}']"));
            Assert.Equal(field.GovernedSentence, sentence.TextContent.Trim(), StringComparer.Ordinal);
            Assert.Contains(Id(slug + "-governed"), paragraphs, StringComparer.Ordinal);

            // It names the choice, from the same constant the radio renders from, and the group it is in.
            Assert.Contains(field.GoverningChoice, field.GovernedSentence, StringComparison.Ordinal);
            Assert.Contains(FieldDraft.MatchLegend, field.GovernedSentence, StringComparison.Ordinal);
            Assert.Equal(
                field.GoverningChoice,
                cut.Find($"[id='{Id("match-own-id")}']").Closest("label")!.TextContent.Trim(),
                StringComparer.Ordinal);

            // The governed sentence renders BEFORE the box and the state sentence after it (A27, M5): the
            // reader is told what governs the field before being offered it, and what the site holds after.
            Assert.Equal(
                [Id(slug + "-governed"), Id(slug + "-state")],
                paragraphs.Where(id => id.EndsWith("-governed", StringComparison.Ordinal)
                                    || id.EndsWith("-state", StringComparison.Ordinal)).ToArray());
        }
    }

    /// <summary>
    /// Every described-by on a radio resolves to an element with text, in the same render. The contract rule
    /// that resolves ids looks at the whole editor; this is the other half, and it is on the radios because
    /// the A40 loop beside it only ever walked the form's value inputs.
    /// </summary>
    [Fact]
    public async Task EveryDescribedByOnARadioResolvesToASentenceThatIsThere()
    {
        await using var h = new Harness();
        var cut = h.Render(Draft(new RecordOverride(Candidates: [807, 808], Runtime: 139)));

        var radios = cut.FindAll("fieldset.record-chooser input[type=radio]");
        Assert.Equal(4, radios.Count);

        // Exactly one of them carries a description: the option whose effect is said nowhere else.
        var described = radios.Where(r => r.HasAttribute("aria-describedby")).ToList();
        Assert.Equal(Id("match-alone"), Assert.Single(described).Id, StringComparer.Ordinal);

        foreach (var radio in described)
            foreach (var id in radio.GetAttribute("aria-describedby")!
                         .Split(' ', StringSplitOptions.RemoveEmptyEntries))
                Assert.NotEmpty(cut.Find($"[id='{id}']").TextContent.Trim());

        // AND NO RADIO CARRIES A LONG ONE. The rule this leg is left from: the shortlist option's paragraph
        // was ninety words and was deliberately kept OFF its radio, because in a radio group the arrow key
        // that would move past a description is the key that changes the selection, so it would be re-read
        // on every arrival with no way to cut it off. That option is gone; what the rule becomes is a cap,
        // so the next long sentence written into this group fails here rather than being measured by hand.
        Assert.All(described, r => Assert.InRange(
            cut.Find($"[id='{r.GetAttribute("aria-describedby")}']").TextContent.Trim()
                .Split(' ', StringSplitOptions.RemoveEmptyEntries).Length,
            1, 40));
    }

    [Fact]
    public async Task NothingInTheFormSubmitsOnInputOrOnFocus()
    {
        await using var h = new Harness();
        var draft = Draft(new RecordOverride(Candidates: [807, 808], Runtime: 139));
        draft.AddExtra();
        var cut = h.Render(draft);

        Type(cut.Find($"[id='{Id("display-title")}']"), "Se7en");
        Leave(cut.Find($"[id='{Id("display-title")}']"));
        cut.Find($"[id='{Id("match-use-807")}']").Change(true);
        Type(cut.Find($"[id='{Id("extra-1-name")}']"), "collection");
        Leave(cut.Find($"[id='{Id("extra-1-name")}']"));

        // SC 3.2.1 and SC 3.2.2: nothing saves, nothing reorders, nothing moves focus. Only Save saves.
        Assert.Equal(0, h.Saves);
        cut.Find("fluent-button.record-save").Click();
        Assert.Equal(1, h.Saves);
    }

    [Fact]
    public async Task NoFieldIsMarkedInvalidBeforeItHasBeenLeftOrSaveHasBeenPressed()
    {
        await using var h = new Harness();
        var draft = Draft();
        var cut = h.Render(draft);

        // A HALF-TYPED YEAR IS AN ERROR HE HAS NOT FINISHED MAKING, and saying so on the way to a valid one
        // is noise he cannot stop (m7). It used to be a freshly ticked override that reached this state --
        // ticked, nothing entered -- and no form field can be in that state since the boxes went, so the
        // state this pins is reached the way he reaches it: by typing.
        Assert.Null(draft.ProblemFor(draft.Year));
        Assert.Empty(cut.FindAll($"[id='{Id("year-override")}']"));

        // WHAT "MARKED INVALID" MEANS ON THIS FORM IS THE ERROR PARAGRAPH, and only that. Until 2026-12-24
        // these three states were read off `aria-invalid` on the box; that attribute was inert on a
        // fluent-text-input -- the 5.1.0 bundle has no such property -- and it is gone, so the timing is
        // asserted on the one thing a reader actually meets. Each state also pins that the box carries no
        // such attribute, which is what stops the inert flag coming back under a green suite.
        Type(cut.Find($"[id='{Id("year")}']"), "18");
        Assert.Equal("Enter a release year between 1870 and 2200.", draft.ProblemFor(draft.Year));
        Assert.Empty(cut.FindAll($"[id='{Id("year-error")}']"));
        Assert.False(cut.Find($"[id='{Id("year")}']").HasAttribute("aria-invalid"));

        // Nor per keystroke: a message appearing and vanishing on every character is noise he cannot stop,
        // and it re-renders the paragraph under the box he is typing in.
        Type(cut.Find($"[id='{Id("year")}']"), "1");
        Assert.Empty(cut.FindAll($"[id='{Id("year-error")}']"));
        Assert.False(cut.Find($"[id='{Id("year")}']").HasAttribute("aria-invalid"));

        Leave(cut.Find($"[id='{Id("year")}']"));
        Assert.Equal(
            "Enter a release year between 1870 and 2200.",
            cut.Find($"[id='{Id("year-error")}']").TextContent.Trim(), StringComparer.Ordinal);
        Assert.False(cut.Find($"[id='{Id("year")}']").HasAttribute("aria-invalid"));

        // The other half: Save marks every field that is wrong, including ones he never left. The id is the
        // field that can be wrong with no keystroke at all -- its option decides whether the box is saved,
        // and pressing it over a record with no match to prefill leaves the box empty and the field claimed.
        var fresh = Draft();
        fresh.Decide(RecordDraft.MatchDecision.Id);
        fresh.TmdbId.Typed = "";
        var second = h.Render(fresh);
        Assert.Empty(second.FindAll($"[id='{Id("tmdb-id-error")}']"));
        second.Find("fluent-button.record-save").Click();
        Assert.Equal(
            FieldDraft.NothingEntered,
            second.Find($"[id='{Id("tmdb-id-error")}']").TextContent.Trim(), StringComparer.Ordinal);
        Assert.False(second.Find($"[id='{Id("tmdb-id")}']").HasAttribute("aria-invalid"));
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
            // The decision comes first and the field it governs follows it, with no override box of its
            // own: that order is what makes "the id I enter below" true, and the missing box is 3.2 itself.
            // The shortlist option went on 2026-12-24, leaving two options plus one shortcut per offered id.
            Id("match-alone"), Id("match-own-id"), Id("match-use-807"),

            // The lookup panel sits between the chooser and the fields: its token box, then its query.
            // The token box is there because no token is held; with one, only the query renders.
            Id("lookup-token"), Id("lookup-query"),

            // AND FROM HERE IT IS BOXES ALL THE WAY DOWN, which is the whole of Change B in one list: every
            // field used to be preceded by its own "-override" checkbox, and a populated box is the override
            // now. The franchise is no longer the odd one out for having no box -- what still sets it apart
            // is that nothing beside it claims there is a value on the other side. "collection" below proves
            // less than it looks: it says only that no input is CALLED that, and a field derived from
            // belongs_to_collection but named "franchise" would satisfy it. What makes this the owner's
            // grouping rather than TMDB's is the store's own member and a pipeline that never writes one,
            // and a list of input ids can see neither.
            Id("tmdb-id"),
            Id("display-title"), Id("sort-title"),
            Id("year"), Id("runtime"), Id("directors"), Id("franchise"),
            Id("apple-genre"), Id("purchase-info"),
            Id("extra-1-name"), Id("extra-1-value"),

            // The hide box: last. It had no id of its own while it was native, because the WRAPPING LABEL
            // encloses it and no `for` is needed to name it; it has one now only because FluentCheckbox
            // invents a random one otherwise, and a stable name is worth more in the DOM than a generated
            // one. The association is still the wrap: nothing points at this id.
            Id("hide"),
        ];

        // EVERY CONTROL KIND, in one document-ordered sweep. It used to be `input` alone, which was the
        // whole form; the form's boxes and tick boxes are Fluent custom elements now and the radios and the
        // lookup panel's two are still native, so a selector naming one kind would quietly stop covering
        // most of the form.
        Assert.Equal(
            expected,
            cut.FindAll("input, fluent-text-input, fluent-checkbox").Select(i => i.Id).ToArray());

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
    // m1. WHAT READS THIS SHEET AND WHAT DOES NOT. WebRoot.Files enumerates under the WEB project, so the
    // whole-project style contracts built on it -- StyleContractTests among them -- do not see this file at
    // all; WebRoot.EditorFiles is the separate walk, and WorklistTests uses it for the target-size, viewport,
    // motion and hover floors and for the Fluent size overrides. So this sheet is not unbound, but what binds
    // it is a different and shorter list, and anything not on that list has to be asserted here.
    // The legend rules are the case in point: the scoped sheet inherits nothing from Worklist.razor.css, so
    // the rules that file carries against the base section's legend float have to be repeated here, and
    // asserted here, or the first reader with a larger font meets a legend floated full-width at a size that
    // ignores it.
    // (This note used to begin "Until Task 6 widens WebRoot.Files", which named a task from an earlier plan.
    // Task 6 in the current plan is the field-details disclosure and does nothing of the kind, so the number
    // is removed rather than renumbered: the widening is not scheduled, and a reader should not go looking
    // for a task that would do it.)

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
        // The text box's own look, and the button's. BOTH MOVED TO THE FLUENT RULES AND BOTH ARE ASSERTED
        // THROUGH ::deep, which is the part that would otherwise fail in silence: this sheet is scoped, the
        // Fluent elements carry no scope attribute, and a rule written without ::deep compiles to a selector
        // that matches nothing while reading perfectly. The button's two were satisfied by app.css's base
        // `button` rule until these stopped being buttons; that rule cannot match a custom element, so the
        // look is given again here and pinned here.
        Assert.Matches(@"::deep fluent-text-input::part\(root\)\s*\{[^}]*min-height:\s*var\(--touch\)", css);
        Assert.Matches(@"::deep fluent-text-input::part\(root\)\s*\{[^}]*border-color:\s*var\(--line-strong\)", css);
        // The BUTTON's look is not here and must not be: app.css's base rule names fluent-button beside
        // button, which is what keeps one declaration of it (StyleContractTests refuses a second). What is
        // this form's own is the two measured corrections, and they are pinned here because nothing else
        // would notice them going.
        Assert.DoesNotMatch(@"::deep fluent-button\s*\{[^}]*border:\s*2px", css);
        Assert.Matches(@"::deep fluent-button\s*\{[^}]*align-self:\s*flex-start", css);
        Assert.Matches(@"::deep fluent-button\s*\{[^}]*overflow-wrap:\s*anywhere", css);

        // AND NO ::part RULE FOR THE BUTTON, WHICH IS A DIFFERENT CLAIM FROM THE ONE ABOVE AND THE ONE
        // app.css GOT WRONG. Its base-button comment said the box Fluent paints inside the host was corrected
        // in this sheet through ::part. No such rule exists and there is nothing for one to reach: read off
        // the 5.1.0 bundle, fluent-button's shadow styles are written against :host, so the host IS the
        // painted box, and its shadow tree holds one `.content` wrapper carrying no part at all. A document
        // rule on the host outranks those :host styles whatever their specificity, which is why widening
        // app.css's selector was enough on its own. The TEXT INPUT is the control that needs ::part, because
        // its painted box really is a shadow child, and it has two rules for it -- so this pins the
        // difference between the two controls rather than the absence alone. That comment was corrected on
        // 2026-12-24; this assertion is what stops the next reader re-adding what it described.
        Assert.DoesNotMatch(@"fluent-button[^\s{,]*::part", css);
        Assert.Matches(@"fluent-text-input::part\(root\)", css);
        Assert.Matches(@"fluent-text-input::part\(control\)", css);

        // AND NO FLUENT RULE WITHOUT IT. One missing ::deep is one control silently left at Fluent's own
        // size, which is what the whole block exists to correct.
        foreach (System.Text.RegularExpressions.Match rule in
                 System.Text.RegularExpressions.Regex.Matches(css, @"^\s*([^{}@\n][^{}]*)\{", System.Text.RegularExpressions.RegexOptions.Multiline))
        {
            var selector = rule.Groups[1].Value;
            if (!selector.Contains("fluent-", StringComparison.Ordinal)) continue;
            Assert.Contains("::deep", selector, StringComparison.Ordinal);
        }

        // m8: one column from the start, and nothing may size a track from its content.
        Assert.Matches(@"min-width:\s*0", css);

        // A27 and A33: an unset field is never shown by fading it. opacity turns axe's color-contrast
        // INCOMPLETE, which is configured here as a hard failure. text-muted was Bootstrap's muted class;
        // nothing defines it now, so naming it would be a dead selector.
        Assert.DoesNotContain("opacity", css, StringComparison.Ordinal);
        Assert.DoesNotContain("text-muted", css, StringComparison.Ordinal);
        Assert.DoesNotContain("gradient", css, StringComparison.Ordinal);

        // A44, AND THE ONE RULE THAT MAY DECLARE `outline`, NARROWED ON 2026-12-24 RATHER THAN DROPPED.
        // This screen moves focus programmatically, which is the case where the ring is the only thing
        // telling a sighted keyboard user where focus went, so this sheet may neither suppress the ring nor
        // paint a second one. It does now declare `outline`, once: fluent-text-input delegates focus into
        // its own shadow root, so app.css's global `:focus-visible` -- a document rule -- never matches the
        // host and cannot cross to the input that does. No ring arrives, so there is nothing for an
        // outline-offset to move, and this sheet DELIVERS the app's ring rather than replacing it, in the
        // same token at the same width and offset. app.css:291 carries that rule and its limit.
        // WHAT THIS PINS is that the exception stays one rule and stays the app's own ring. A second
        // selector, a different colour or width, or a `none` or `0` anywhere each fails here -- which is
        // every way this could turn into a second ring, a foreign ring, or no ring at all.
        var outlineRules = System.Text.RegularExpressions.Regex.Matches(css, @"[^{}]*\{[^}]*outline[^}]*\}");
        var onlyOutline = Assert.Single(outlineRules);
        Assert.Matches(
            @"\.record-form ::deep fluent-text-input:focus\s*\{\s*outline:\s*3px solid var\(--accent\);"
            + @"\s*outline-offset:\s*2px;?\s*\}",
            onlyOutline.Value);
        Assert.DoesNotMatch(@"outline\s*:\s*(none|0)", css);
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

        // Eight override fields, the franchise, plus the extras row's name and value.
        Assert.Equal(11, fields.Count);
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

        // Its radios are not the chooser's: the chooser's four stay four (no results are shown here yet).
        Assert.Empty(chooser.QuerySelectorAll("fieldset"));
        Assert.Null(cut.Find("fluent-button.record-remove").Closest("div.record-fields"));
        Assert.Null(cut.Find("fluent-button.record-add").Closest("div.record-fields"));

        // AND THE SENTENCES ARE STILL THERE. The point of tiling rather than hiding: every OVERRIDE field
        // keeps its state sentence, and the governed one keeps the sentence naming what decides it. Three of
        // the eleven boxes have never had one: the extras row's two, and the franchise, which overrides
        // nothing and so has no state to name. Counted both ways on purpose -- relative to the boxes, so a
        // field that lost its sentence fails, and against the draft's own eight, so a ninth field cannot be
        // added with no sentence and still satisfy the subtraction.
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
        cut.Find(".record-hide fluent-checkbox");

    [Fact]
    public async Task TheHideBoxIsOneCheckboxInItsOwnBlockAfterEveryGroupAndBeforeSave()
    {
        await using var h = new Harness();
        var cut = h.Render(Draft());

        var box = HideBox(cut);
        var label = box.Closest("label")!;

        Assert.Equal(RecordForm.HiddenLabel, label.TextContent.Trim());
        Assert.StartsWith("Leave", label.TextContent.Trim(), StringComparison.Ordinal);
        // NO role, aria-checked OR aria-label WRITTEN HERE, and that is still the assertion after the move to
        // Fluent rather than a leftover: fluent-checkbox sets its role and its checked state on
        // ElementInternals, where the accessibility tree reads them and an attribute probe does not. An
        // aria-checked written on top would be a second source of truth for the same state. The wrapping
        // label still carries no `for`, because it does not need one -- the element it wraps is
        // form-associated, so it is labelable and the wrap alone is the association.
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

        // THE REASSURANCE STAYS, THE ENUMERATION MOVED. This used to pin "scores, favourites and list
        // memberships are kept" on this sentence; that clause is reference material and is now
        // RecordForm.HiddenConsequenceDetail, in the disclosure at the foot of the form and in nothing's
        // described-by. What a reader standing on the box still needs is the promise itself, which is pinned
        // here, and the badge clause above it -- the one thing he can SEE and would not otherwise understand.
        // The assertion is amended rather than dropped: the two halves are pinned, in the two places they are.
        Assert.Contains("comes back when hidden is cleared", sentence.TextContent, StringComparison.Ordinal);
        Assert.DoesNotContain("list memberships", sentence.TextContent, StringComparison.OrdinalIgnoreCase);
        Assert.Equal(
            RecordForm.HiddenConsequenceDetail,
            Disclosure(cut).QuerySelector($"[id='{Id("hidden-consequence-detail")}']")!.TextContent.Trim(),
            StringComparer.Ordinal);

        // Save's description list does not carry this sentence: it is read from the box, not on every Save focus.
        var save = cut.Find("fluent-button.record-save").GetAttribute("aria-describedby")!;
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
        // RE-MEASURED ON THE FLUENT CONTROL, in Edge on /editor, because a custom element wrapped in a label
        // could plausibly toggle twice -- fluent-field forwards a click on itself to the control, and the
        // wrapping label forwards one too. It does not: a click on the box moved the draft one way, and a
        // click on the label's WORDS moved it back, one toggle each. The bound handlers on the rendered
        // element are onchange and onfocusout, so this dispatch is still the whole of what a click reaches.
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
    /// THE FORM'S ONE FIELD WITH NO PARAGRAPH BESIDE IT, asserted as plain. Every other correction here
    /// pairs an input with a sentence naming the value the site holds; that premise is that there IS a value
    /// to override, and TMDB supplies no franchise -- it has belongs_to_collection, which the owner
    /// considered and declined as the source. So a sentence here would have nothing true to say about THIS
    /// film, only about the schema.
    /// </summary>
    /// <remarks>
    /// <para><b>WHAT THIS TEST PROTECTS CHANGED ON 2026-12-24, and the name is kept because it is still
    /// literally true and is cited from the markup.</b> Its first clause used to be the discriminating one:
    /// every other field carried an override checkbox and this was the only field without. The checkboxes
    /// went when the owner asked for a populated field to mean overridden, so "no override box" is now true
    /// of every field on the form and distinguishes nothing. What is left is the half that was always
    /// load-bearing: this field has NO PARAGRAPH AT ALL, no state sentence and no governed sentence, because
    /// there is nothing on the other side of it to name.</para>
    /// <para><b>This is still the test that fails when someone tidies the asymmetry away.</b> The franchise
    /// is not a <c>FieldDraft</c>, so it cannot acquire a <c>GovernedSentence</c> without first being made
    /// one; what it CAN acquire is a paragraph in this markup, and a checkbox put back here would
    /// re-introduce for one field the state the other eight no longer have.</para>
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
        Assert.Equal("fluent-text-input", input.LocalName, StringComparer.Ordinal);

        // A label element of its own pointing at it, and the words are the field's name.
        var label = Assert.Single(cut.FindAll("label[for]"), l => l.GetAttribute("for") == Id("franchise"));
        Assert.Equal(RecordForm.FranchiseLabel, label.TextContent.Trim());

        // NO CHECKBOX, NO GOVERNED SENTENCE, NO STATE SENTENCE -- and so nothing to describe it with. An
        // empty described-by is an attribute pointing at nothing, so there is none. The first of these is
        // true of every field now; the other two are this field's alone.
        Assert.Empty(cut.FindAll($"[id='{Id("franchise-override")}']"));
        Assert.Empty(cut.FindAll($"[id='{Id("franchise-governed")}']"));
        Assert.Empty(cut.FindAll($"[id='{Id("franchise-state")}']"));
        Assert.False(input.HasAttribute("aria-describedby"));
        Assert.Null(input.Closest("div.record-field")!.QuerySelector("fluent-checkbox"));

        // AND NO SENTENCE OF ANY KIND BESIDE IT, read off the markup rather than off the id convention:
        // the three ids above are what a triple WOULD be called, and a paragraph answers to no name. The
        // container is a label and a box, so an empty paragraph list is the whole of it. Still exactly that
        // after the move to Fluent: the label is inside the fluent-field the component wraps itself in, and
        // the component renders no paragraph of its own -- its Message slot is unused here.
        Assert.Empty(input.Closest("div.record-field")!.QuerySelectorAll("p"));

        // AND THE FORM'S ONE CHECKBOX IS NOT A FIELD'S. It was eight -- seven override boxes and the hide
        // box -- until the seven went on 2026-12-24. What is left hides the record, which overrides no
        // pipeline value and belongs to no field, so a box reappearing in a field's container fails the
        // assertion above and a box reappearing anywhere fails this one.
        var box = Assert.Single(cut.FindAll("fluent-checkbox"));
        Assert.Equal(Id("hide"), box.Id, StringComparer.Ordinal);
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
        Assert.Contains(Id("year"), group.QuerySelectorAll("fluent-text-input").Select(i => i.Id));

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

        Type(cut.Find($"[id='{Id("franchise")}']"), "Halloweentown");

        Assert.Equal("Halloweentown", draft.Franchise);
        Assert.Equal("Halloweentown", draft.Build(139, null).Franchise);

        // AND THE ENTRY SURVIVES IT. The franchise is the whole of this correction, and a draft the page
        // judges to correct nothing is one it DELETES the entry for -- not the field, the entry.
        Assert.False(draft.OverridesNothing);

        // A box holding nothing but spaces is not a correction, which is what the reader and the pipeline
        // both make of one.
        Type(cut.Find($"[id='{Id("franchise")}']"), "   ");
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

    // ------------------------------------------------------------------ the disclosure at the foot of the form
    //
    // FOUR LONG DESCRIPTIONS ON THE CONTROLS LOST THEIR BEHIND-THE-SCENES HALF TO ONE DISCLOSURE. The tests
    // below are the invariants that make the split sound, and the first two come from a measurement rather
    // than from reasoning -- `.superpowers/sdd/phase3-ruling-report.md` sections A and C hold it.
    //
    // A NATIVE <details>, which is why these tests can read `open` and the <dl> straight off the markup: a
    // <details> written in RecordForm.razor is an element written in RecordForm.razor, so it carries the
    // component's own b-* scope attribute, needs no ::deep in the sheet, and its <summary> is an ordinary
    // document element that matches :focus-visible and takes app.css's one global ring for free. A
    // FluentAccordion would be a child component: every selector for it would need ::deep, and if its shadow
    // toggle delegates focus the sheet would need a SECOND `outline` declaration -- which
    // TheScopedStylesheetCarriesTheRulesItCannotInherit refuses and app.css:291 would have to name.

    private static IElement Disclosure(IRenderedComponent<RecordForm> cut) =>
        Assert.Single(cut.FindAll("details.record-help"));

    /// <summary>Every id an aria-describedby in this render names, whatever element carries the attribute.</summary>
    private static HashSet<string> DescribedIds(IRenderedComponent<RecordForm> cut) =>
        cut.FindAll("[aria-describedby]")
            .SelectMany(e => e.GetAttribute("aria-describedby")!.Split(' ', StringSplitOptions.RemoveEmptyEntries))
            .ToHashSet(StringComparer.Ordinal);

    /// <summary>
    /// THE MOVED HALVES ARE REFERENCED BY NOTHING. This is the invariant the split rests on, and the obvious
    /// alternative -- asserting the half is hidden -- is the one that passes while the bug is live.
    /// </summary>
    /// <remarks>
    /// <para><b>Hidden does not mean omitted.</b> Measured in real Edge with axe-core 4.14.0 for the phase 3
    /// ruling: the accname directly-referenced exception means a node named by <c>aria-describedby</c>
    /// contributes its FULL text whatever its visibility -- the probe returned <c>""</c> for a collapsed node
    /// under a plain computation and the whole paragraph under labelled-by context. So a half put back into a
    /// described-by list "because it is collapsed anyway" is read out in full on arrival, and the only thing
    /// that says otherwise is the ABSENCE of its id from every list.</para>
    /// <para><b>Both legs are here because each one misses the other's mutation.</b> The id leg fails when a
    /// reference comes back. The TEXT leg fails when the prose is copied back into a paragraph that is
    /// already referenced, which leaves every id exactly where it was and every id-shaped assertion green.</para>
    /// <para><b>And it is asserted in all three states</b>, because two of the three halves render in one
    /// state each: a leg that only ever ran against the ordinary state would never see the folder button's
    /// half or the download route's.</para>
    /// </remarks>
    [Fact]
    public async Task TheMovedHalvesAreInNothingsDescribedByAndInNoDescribedSentence()
    {
        await using var h = new Harness();

        foreach (var cut in new[]
                 {
                     h.Render(Draft()),
                     h.Render(Draft(), api: false, folder: null),
                     h.Render(Draft(), folder: null, renewable: "MovieLibrary"),
                 })
        {
            var described = DescribedIds(cut);
            Assert.NotEmpty(described);

            var disclosure = Disclosure(cut);

            // NON-VACUITY FIRST. Every moved half carries an id of this form's own naming, so the loops below
            // have subjects. With no ids they would pass over an empty set, which is the shape that reports a
            // live defect as healthy -- the precedent for an unreferenced id on a paragraph is already in this
            // form at row-{k}-candidates-decides.
            var inside = disclosure.QuerySelectorAll("[id]").ToList();
            Assert.NotEmpty(inside);
            Assert.Equal(disclosure.QuerySelectorAll("dd").Length, inside.Count);

            foreach (var moved in inside)
                Assert.DoesNotContain(moved.Id!, described, StringComparer.Ordinal);

            foreach (var id in described)
            {
                var target = cut.Find($"[id='{id}']");
                foreach (var moved in inside)
                    Assert.DoesNotContain(moved.TextContent.Trim(), target.TextContent, StringComparison.Ordinal);
            }
        }
    }

    /// <summary>
    /// CLOSED when the row opens, and <c>open</c> is the only honest way to ask it.
    /// </summary>
    /// <remarks>
    /// <para><b>Do NOT assert display, offsetHeight or getClientRects here or in the browser.</b> Measured in
    /// Edge for the phase 3 ruling: a <c>&lt;p&gt;</c> inside a CLOSED <c>&lt;details&gt;</c> reads
    /// <c>display: block</c>, <c>content-visibility: visible</c>, <c>offsetHeight 18</c> and one client rect.
    /// Only <c>checkVisibility()</c> returns false. Three of the four obvious assertions pass on a collapsed
    /// disclosure and on an open one alike, so a test written on <c>display</c> would pass against a
    /// disclosure that was never collapsed at all.</para>
    /// <para><b>And no ARIA of its own</b>, which is the whole reason the element is native. The browser
    /// supplies the expanded state, the keyboard operation and the announcement; an <c>aria-expanded</c>
    /// written here would be a second source of truth for a state this component does not own, and an
    /// <c>aria-controls</c> or a key handler would break the form header's "NO KEY HANDLER" rule as written.
    /// RecordEditor.razor:61 is the same decision on the same page, with the reasoning stated in full.</para>
    /// </remarks>
    [Fact]
    public async Task TheDisclosureOpensClosedAndCarriesNoAriaOfItsOwn()
    {
        await using var h = new Harness();
        var disclosure = Disclosure(h.Render(Draft()));

        Assert.False(disclosure.HasAttribute("open"));

        var summary = Assert.Single(disclosure.QuerySelectorAll("summary"));
        Assert.Same(disclosure.FirstElementChild, summary);
        Assert.False(string.IsNullOrWhiteSpace(summary.TextContent));

        foreach (var aria in new[] { "role", "aria-expanded", "aria-controls", "aria-label", "aria-labelledby" })
        {
            Assert.False(disclosure.HasAttribute(aria), "The disclosure carries " + aria + ".");
            Assert.False(summary.HasAttribute(aria), "Its summary carries " + aria + ".");
        }

        // It renders INSIDE the open row and immediately before the outcome container, so that reading order
        // after a save does not run past a collapsed panel to reach what the save said.
        Assert.Equal("record-state", disclosure.NextElementSibling!.ClassName, StringComparer.Ordinal);
    }

    /// <summary>
    /// EVERY MOVED HALF IS ATTRIBUTED to the control it came off, which is the condition the ruling put on
    /// allowing one disclosure instead of four.
    /// </summary>
    /// <remarks>
    /// <para><b>A description list and not four headings.</b> Four headings per opened row would add four
    /// entries to the page's heading rotor every time he opens a row -- and the level would have to be chosen
    /// against the PAGE outline, not the form's, which renders no heading at all. A <c>&lt;dl&gt;</c>
    /// attributes every half, invents no heading level inside a list row, and adds nothing to the rotor.</para>
    /// <para><b>Each term is the control's EXISTING label constant and never a literal.</b> Two copies of one
    /// control's name is the defect the badge word in <see cref="RecordForm.HiddenConsequence"/> is
    /// interpolated to avoid: a restated label here could disagree with what the control renders, and nothing
    /// would say so. So the terms are compared against the very constants the form names its controls with.</para>
    /// </remarks>
    [Fact]
    public async Task EveryMovedHalfIsAttributedToTheControlItCameOff()
    {
        await using var h = new Harness();
        var disclosure = Disclosure(h.Render(Draft()));

        var dl = Assert.Single(disclosure.QuerySelectorAll("dl"));
        Assert.Equal(dl.QuerySelectorAll("dt").Length, dl.QuerySelectorAll("dd").Length);
        Assert.All(dl.QuerySelectorAll("dt"), dt => Assert.NotEqual("", dt.TextContent.Trim()));
        Assert.All(dl.QuerySelectorAll("dd"), dd => Assert.NotEqual("", dd.TextContent.Trim()));

        // NO HEADING, in a form that renders none: the heading-order guard above this one reads the whole
        // component, and a disclosure built from headings is the mutation it would have to catch.
        Assert.Empty(disclosure.QuerySelectorAll("h1, h2, h3, h4, h5, h6"));

        // THE TERMS ARE THE LIVE LABELS. The hide box is the one control that renders in every editable row,
        // which is what makes the disclosure itself unconditional -- see the state theory below for the
        // other two.
        var terms = dl.QuerySelectorAll("dt").Select(dt => dt.TextContent.Trim()).ToList();
        Assert.Contains(RecordForm.HiddenLabel, terms, StringComparer.Ordinal);

        // AND NO ROW FOR "Leave it to the build", WHICH IS THE ONE CONTROL THAT GOT ITS HALF BACK. Its moved
        // half was a single clause restating the radio's own accessible name, so on 2026-12-24 it was deleted
        // rather than kept, and the clause saying what the option COSTS -- that the build may spend a TMDB
        // request on this record -- went back to the visible description beside the radio. The option beside
        // it had always stated its own zero cost in visible text, so the pair now read the same way in the
        // same place. Asserted, because a row restored here would put the restatement back and nothing else
        // would say so.
        Assert.DoesNotContain(FieldDraft.LeaveMatchAlone, terms, StringComparer.Ordinal);
        Assert.Empty(disclosure.QuerySelectorAll($"[id='{Id("match-alone-cost-detail")}']"));

        // And the half under each term is the half that came out of that control's sentence, by constant: the
        // pairing is what the <dl> is FOR, so a <dd> moved under the wrong <dt> has to fail something.
        Assert.Equal(
            RecordForm.HiddenConsequenceDetail,
            dl.QuerySelector($"dt:nth-of-type(1) + dd")!.TextContent.Trim(), StringComparer.Ordinal);
        Assert.Equal(RecordForm.HiddenLabel, dl.QuerySelector("dt:nth-of-type(1)")!.TextContent.Trim(), StringComparer.Ordinal);

        // THE SUMMARY IS A LITERAL AND NEVER COMPUTED. Which halves are inside varies by state, so a summary
        // built from them would change its words under a reader who had learnt them.
        Assert.Equal(
            RecordForm.BehindTheScenesSummary,
            disclosure.QuerySelector("summary")!.TextContent.Trim(), StringComparer.Ordinal);
    }

    /// <summary>
    /// WHICH HALVES ARE IN IT IS THE STATE'S ANSWER, and where no half applies there is no disclosure at all.
    /// </summary>
    /// <remarks>
    /// <para>Two of the three halves belong to one state each: the folder button's renders only where the API
    /// is supported, no folder is granted and one is remembered, and Save's download half only on the
    /// download route. The two are mutually exclusive, so the list is never three rows long. The hide box's
    /// is the one that is always there, which is why the ordinary state is one row and not two: "Leave it to
    /// the build" had the fourth half until 2026-12-24, when its one clause -- a restatement of the radio's
    /// own name -- was deleted and the cost clause went back to the visible description.</para>
    /// <para><b>A disclosure that opens onto nothing is a defect this project has ruled on before</b>, on the
    /// public series page. Where nothing can be corrected this form renders no controls at all -- that is the
    /// NOTHING IS MADE INERT paragraph in its header -- so none of the three halves has a control to be
    /// about, and the element must not render. That is the last row of this theory and it is the one a naive
    /// "render it always" fails.</para>
    /// </remarks>
    [Theory]
    // the ordinary working state: a folder granted, the repository route
    [InlineData(true, true, "MovieLibrary", null, 1)]
    // the download route: no folder API at all
    [InlineData(true, false, null, null, 2)]
    // the lapsed permission: remembered, not granted
    [InlineData(true, true, null, "MovieLibrary", 2)]
    // no folder granted and none remembered: the picker's state, and neither half applies
    [InlineData(true, true, null, null, 1)]
    // nothing can be corrected, so there is no control for any half to be about
    [InlineData(false, true, "MovieLibrary", null, 0)]
    public async Task TheDisclosureHoldsTheHalvesTheStateHasAndDoesNotRenderWithNone(
        bool editable, bool api, string? folder, string? renewable, int halves)
    {
        await using var h = new Harness();
        var cut = h.Render(Draft(), editable: editable, api: api, folder: folder, renewable: renewable);

        if (halves == 0)
        {
            Assert.Empty(cut.FindAll("details.record-help"));
            return;
        }

        var disclosure = Disclosure(cut);
        var terms = disclosure.QuerySelectorAll("dt").Select(dt => dt.TextContent.Trim()).ToList();

        Assert.Equal(halves, terms.Count);
        Assert.Equal(halves, disclosure.QuerySelectorAll("dd").Length);

        // The one that is always there, then the one this state adds, named by the label the control is
        // actually WEARING in that state -- the folder button's name differs by mechanism, and Save's does.
        // "Leave it to the build" is in NO state's list: its half went back to the visible description.
        Assert.Contains(RecordForm.HiddenLabel, terms, StringComparer.Ordinal);
        Assert.DoesNotContain(FieldDraft.LeaveMatchAlone, terms, StringComparer.Ordinal);

        if (renewable is { } remembered)
        {
            Assert.Contains(RecordForm.RenewFolderName(remembered), terms, StringComparer.Ordinal);
            Assert.Equal(
                RecordForm.RenewableFolderDetail,
                disclosure.QuerySelector($"[id='{Id("grant-detail")}']")!.TextContent.Trim(), StringComparer.Ordinal);

            // AND THE VISIBLE HALF IS STILL THE VISIBLE HALF: the clause he asked for twice over -- that the
            // corrections already in the store are read as soon as the permission is given -- did NOT move.
            var grant = cut.Find($"[id='{Id("grant")}']").TextContent;
            Assert.Equal(RecordForm.RenewableFolderSentence(remembered), grant.Trim(), StringComparer.Ordinal);
            Assert.Contains("read as soon as it is given", grant, StringComparison.Ordinal);
        }
        else
        {
            Assert.DoesNotContain(RecordForm.RenewFolderName("MovieLibrary"), terms, StringComparer.Ordinal);
            Assert.Empty(cut.FindAll($"[id='{Id("grant-detail")}']"));
        }

        if (!api)
        {
            Assert.Contains(RecordForm.DownloadName, terms, StringComparer.Ordinal);
            Assert.Equal(
                RecordForm.DownloadNoBackupDetail,
                disclosure.QuerySelector($"[id='{Id("backup-detail")}']")!.TextContent.Trim(), StringComparer.Ordinal);

            // The mitigation stays on screen, which is the half a reader standing on Save is owed: there is no
            // backup, BUT the file is read back through the next build's own reader. Only the mechanism moved.
            var backup = cut.Find($"[id='{Id("backup")}']").TextContent;
            Assert.Equal(RecordForm.DownloadNoBackupSentence, backup.Trim(), StringComparer.Ordinal);
            Assert.Contains("read back through the same reader", backup, StringComparison.Ordinal);
            Assert.DoesNotContain(".bak", backup, StringComparison.Ordinal);
        }
        else
        {
            Assert.DoesNotContain(RecordForm.DownloadName, terms, StringComparer.Ordinal);
            Assert.Empty(cut.FindAll($"[id='{Id("backup-detail")}']"));
        }

        // THE OPTION'S OWN VISIBLE HALF, in every state, and it carries BOTH things said nowhere else on the
        // screen: what the option takes away, and what it COSTS. The search clause is the cost -- it says the
        // build may spend a TMDB request on this record -- and it was in the disclosure until 2026-12-24,
        // while the option beside it stated its own zero cost in visible text the whole time. The clause that
        // merely restates the option's NAME is in neither place now.
        var cost = cut.Find($"[id='{Id("match-alone-cost")}']").TextContent;
        Assert.Equal(FieldDraft.AloneCost, cost.Trim(), StringComparer.Ordinal);
        Assert.Contains("comes back if you return to the option that saves it", cost, StringComparison.Ordinal);
        Assert.Contains("searches for a match", cost, StringComparison.Ordinal);
        Assert.DoesNotContain("however it would have", cost, StringComparison.Ordinal);

        // ITS COST IS IN VISIBLE TEXT BESIDE THE RADIO and not behind a summary, which is the asymmetry this
        // closed. It was a PAIR of options stating their TMDB request cost that way until 2026-12-24; the
        // other one went with the shortlist, and this is the one that was in the disclosure.
        Assert.Contains(
            "searches for a match for this record if it needs to", FieldDraft.AloneCost, StringComparison.Ordinal);

        // AND IT IS THE ONLY DESCRIBED CONTROL IN THAT GROUP, so the disclosure has no second option's half
        // to hold: the moved halves are the hide box, the folder button and Save, plus this one.
        Assert.Equal(
            [Id("match-alone-cost")],
            cut.FindAll("fieldset.record-chooser input[aria-describedby]")
                .Select(r => r.GetAttribute("aria-describedby")));
    }
}
