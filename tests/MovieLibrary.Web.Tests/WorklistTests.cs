using Microsoft.AspNetCore.Components;
using AngleSharp.Dom;
using Bunit;
using Microsoft.Extensions.DependencyInjection;
using MovieLibrary.Core.Matching;
using MovieLibrary.Core.Models;
using MovieLibrary.Web.Editor;
using MovieLibrary.Web.Editor.Components;
using MovieLibrary.Web.Editor.Store;

namespace MovieLibrary.Web.Tests;

/// <summary>The worklist rendered directly. Every assertion here is about a row a keyboard or a reader meets.</summary>
public sealed class WorklistTests
{
    private sealed class Region : IStatusRegion
    {
        public List<string> Said { get; } = [];

        public List<string> Alerted { get; } = [];

        public void Status(string text) => Said.Add(text);

        public void Alert(string text) => Alerted.Add(text);
    }

    /// <summary>One context with a clock the test owns and a region it can read back.</summary>
    private sealed class Harness : IAsyncDisposable
    {
        public BunitContext Context { get; } = new();
        public ManualTimeProvider Clock { get; } = new();
        public Region Region { get; } = new();

        public Harness()
        {
            Context.JSInterop.Mode = JSRuntimeMode.Loose;
            Context.Services.AddSingleton<TimeProvider>(Clock);
            Context.Services.AddSingleton<IStatusRegion>(Region);
        }

        public IRenderedComponent<Worklist> Render(
            IReadOnlyList<WorklistRow> rows, string? open = null, Action<string>? opened = null, Action? closed = null) =>
            Context.Render<Worklist>(p => p
                .Add(w => w.Rows, rows)
                .Add(w => w.OpenKey, open)
                .Add(w => w.Opened, (string k) => opened?.Invoke(k))
                .Add(w => w.Closed, () => closed?.Invoke()));

        public ValueTask DisposeAsync() => Context.DisposeAsync();
    }

    internal static WorklistRow Row(MovieRecord movie)
    {
        var band = ConfidenceBand.Of(movie);
        return new WorklistRow(movie, RecordLink.IdentityKeyOf(movie), band, ConfidenceBand.BadgeFor(band), null);
    }

    private static MovieRecord Film(int id, string title, int runtime, double mc, string? poster = null) =>
        EditorCatalogTests.Film(id, title, runtime, mc, "A. Director") with { P = poster };

    // A matched key begins with a digit ("550-139"), which is the common case: 255 of the 285 worklist rows.
    private static readonly WorklistRow Uncertain = Row(Film(550, "Fight Club", 139, 0.5));
    private static readonly WorklistRow Unmatched = Row(Film(0, "Lost Reel", 90, 0));
    private static readonly WorklistRow Second = Row(Film(807, "Se7en", 127, 0.6));

    private static string NameOf(IElement button) =>
        string.Join(' ', button.TextContent.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));

    private static IReadOnlyList<WorklistRow> Three => [Uncertain, Unmatched, Second];

    [Fact]
    public async Task TheListIsAListAndEveryChildIsAnItem()
    {
        await using var h = new Harness();
        var cut = h.Render(Three);

        var list = cut.Find("ul.worklist");
        Assert.Equal("list", list.GetAttribute("role"));
        Assert.Equal(3, list.Children.Length);
        Assert.All(list.Children, c => Assert.Equal("li", c.LocalName));
        Assert.DoesNotContain("grid", list.ClassList);
    }

    [Fact]
    public async Task ACollapsedRowHasExactlyOneFocusableElementAndItIsItsToggle()
    {
        await using var h = new Harness();
        var cut = h.Render(Three);   // no row open: an open one makes the count ~23 for an unrelated reason

        Assert.All(cut.FindAll("ul.worklist > li"), li =>
        {
            var only = Assert.Single(TabStops.Stops(li));
            Assert.Equal("button", only.LocalName);
            Assert.Equal("false", only.GetAttribute("aria-expanded"));
        });
    }

    [Fact]
    public async Task ARowsToggleHasNoLabelOfItsOwnAndItsNameIsItsText()
    {
        await using var h = new Harness();
        var cut = h.Render(Three);

        Assert.All(cut.FindAll("button.worklist-row"), toggle =>
        {
            Assert.False(toggle.HasAttribute("aria-label"));
            Assert.False(toggle.HasAttribute("aria-labelledby"));
        });
    }

    /// <summary>
    /// Every markup test above renders with no focus target, so none of them sees the ONE row that renders from
    /// the capturing branch. A row becomes that row only after a close, so close one, then hold every toggle to
    /// the contract: the same attributes on both branches, which is what the shared attribute set guarantees.
    /// </summary>
    [Fact]
    public async Task TheRowThatTookFocusAfterACloseKeepsEveryToggleContractOfTheOthers()
    {
        await using var h = new Harness();
        var cut = h.Render(Three, open: Uncertain.Movie.K);

        cut.Find("[id='row-550-139-fields'] button.worklist-close").Click();

        var toggles = cut.FindAll("button.worklist-row");
        Assert.Equal(3, toggles.Count);
        Assert.Single(toggles, b => b.HasAttribute("blazor:elementreference"));   // the capturing branch is in the set

        Assert.All(toggles, toggle =>
        {
            Assert.Equal("button", toggle.GetAttribute("type"));
            Assert.Equal("false", toggle.GetAttribute("aria-expanded"));
            Assert.False(toggle.HasAttribute("aria-label"));
            Assert.False(toggle.HasAttribute("aria-labelledby"));
            Assert.StartsWith("row-", toggle.GetAttribute("aria-controls"), StringComparison.Ordinal);
        });
        Assert.All(cut.FindAll("ul.worklist > li"), li => Assert.Equal("button", Assert.Single(TabStops.Stops(li)).LocalName));
    }

    [Fact]
    public async Task TheToggleNameCarriesTheBandThenTheTitleThenTheYearThenTheRuntime()
    {
        await using var h = new Harness();
        var cut = h.Render([Uncertain]);

        var name = NameOf(cut.Find("button.worklist-row"));
        var order = new[] { ConfidenceBand.BadgeFor(Confidence.Uncertain)!, "Fight Club", "1995", "2h 19m" }
            .Select(part => name.IndexOf(part, StringComparison.Ordinal)).ToList();

        Assert.DoesNotContain(-1, order);
        Assert.Equal(order.Order().ToList(), order);
    }

    [Fact]
    public async Task TheBandComesBeforeTheTitleInTheDocument()
    {
        await using var h = new Harness();
        var cut = h.Render([Uncertain]);

        var toggle = cut.Find("button.worklist-row");
        var badge = toggle.QuerySelector(".worklist-badge")!;
        var title = toggle.QuerySelector(".worklist-title")!;

        Assert.True((badge.CompareDocumentPosition(title) & DocumentPositions.Following) != 0);
        Assert.StartsWith(ConfidenceBand.BadgeFor(Confidence.Uncertain)!, NameOf(toggle), StringComparison.Ordinal);
    }

    /// <summary>
    /// A pair the real library holds twice: one TMDB film, two cuts, both sheet rows agreeing with TMDB so both
    /// score 0.85 and land in the same band with the same title and year. Only the runtime separates them, which
    /// is why the key folds the runtime in. MovieLibrary.Web.Tests cannot reference the Core test project, so the
    /// pair is copied here; three arbitrary films would make the uniqueness check vacuous for the one case that occurs.
    /// </summary>
    [Fact]
    public async Task EveryRowsToggleIsNamedDifferentlyEvenForTwoCutsOfOneFilm()
    {
        await using var h = new Harness();
        const string title = "The Lord of the Rings: The Fellowship of the Ring";
        var cut = h.Render([Row(Film(120, title, 178, 0.85)), Row(Film(120, title, 228, 0.85)), Uncertain, Unmatched]);

        cut.FindAll("input[name=worklist-band]")[4].Change(true);   // All records: the pair is confident

        var names = cut.FindAll("button.worklist-row").Select(NameOf).ToList();

        Assert.Equal(4, names.Count);
        Assert.Equal(names.Count, names.Distinct(StringComparer.Ordinal).Count());
        Assert.Contains(names, n => n.Contains(title, StringComparison.Ordinal) && n.Contains("2h 58m", StringComparison.Ordinal));
        Assert.Contains(names, n => n.Contains(ConfidenceBand.BadgeFor(Confidence.Uncertain)!, StringComparison.Ordinal)
                                    && n.Contains("Fight Club", StringComparison.Ordinal));
    }

    [Fact]
    public async Task TheOpenRowsToggleSaysTrueAsAStringAndPointsAtSomethingThatExistsEvenWhenTheKeyStartsWithADigit()
    {
        await using var h = new Harness();
        var cut = h.Render(Three, open: Uncertain.Movie.K);

        Assert.Equal("550-139", Uncertain.Movie.K);

        var toggle = cut.FindAll("button.worklist-row").Single(b => b.GetAttribute("aria-expanded") == "true");
        var controls = toggle.GetAttribute("aria-controls");

        Assert.Equal("row-550-139-fields", controls);
        // Looked up by attribute: an id that begins with a digit is a CSS syntax error as a bare selector, which
        // is why the id carries a letter prefix and why this must be tested with a MATCHED key.
        Assert.Single(cut.FindAll($"[id='{controls}']"));
    }

    [Fact]
    public async Task AClosedRowsToggleSaysFalseAsAStringRatherThanOmittingIt()
    {
        await using var h = new Harness();
        var cut = h.Render(Three);

        Assert.All(cut.FindAll("button.worklist-row"), b => Assert.Equal("false", b.GetAttribute("aria-expanded")));
    }

    [Fact]
    public async Task ARecordWithNoPosterEmitsNoImageAtAll()
    {
        await using var h = new Harness();
        var cut = h.Render([Uncertain]);

        Assert.Empty(cut.FindAll("img"));
        Assert.Single(cut.FindAll("span.worklist-thumb[aria-hidden=true]"));
    }

    [Fact]
    public async Task APosterCarriesEmptyAltAndIntegerDimensionsAndNothingStretchesIt()
    {
        await using var h = new Harness();
        var cut = h.Render([Row(Film(550, "Fight Club", 139, 0.5, poster: "/abc.jpg"))]);

        var image = cut.Find("img");

        Assert.True(image.HasAttribute("alt"));
        Assert.Equal(string.Empty, image.GetAttribute("alt"));
        Assert.True(int.TryParse(image.GetAttribute("width"), out _));
        Assert.True(int.TryParse(image.GetAttribute("height"), out _));
        Assert.DoesNotContain(image.GetAttribute("src") ?? "", "null", StringComparison.Ordinal);

        // A20: no ancestor of the poster is a .tile, and the list is not a .grid.
        for (var p = image.ParentElement; p is not null; p = p.ParentElement)
            Assert.DoesNotContain("tile", p.ClassList);
    }

    [Fact]
    public async Task TheBadgeWordsAreCoresAndNotOurs()
    {
        await using var h = new Harness();
        var cut = h.Render(Three);

        foreach (var row in Three)
        {
            var toggle = cut.FindAll("li").Single(li => li.TextContent.Contains(row.Movie.T, StringComparison.Ordinal));
            Assert.Equal(row.Badge, toggle.QuerySelector(".worklist-badge")!.TextContent.Trim());
        }

        Assert.Equal(ConfidenceBand.BadgeFor(Confidence.Unmatched),
            cut.Find(".worklist-badge-unmatched").TextContent.Trim());
    }

    [Fact]
    public async Task TheSearchFieldHasARealLabelAndNotAPlaceholder()
    {
        await using var h = new Harness();
        var cut = h.Render(Three);

        var input = cut.Find("search input[type=search]");
        var label = cut.Find($"label[for='{input.Id}']");

        Assert.False(string.IsNullOrWhiteSpace(label.TextContent));
        Assert.False(input.HasAttribute("placeholder"));
        Assert.Single(cut.FindAll("search"));
        Assert.False(cut.Find("search").HasAttribute("aria-label"));
        Assert.False(cut.Find("search").HasAttribute("aria-labelledby"));
    }

    [Fact]
    public async Task TheCountsSentenceIsComposedFromCoresWordsAndIsPlainText()
    {
        await using var h = new Harness();
        var cut = h.Render(Three);

        var sentence = cut.Find(".worklist-counts");

        Assert.Contains(ConfidenceBand.BadgeFor(Confidence.Unmatched)!, sentence.TextContent, StringComparison.Ordinal);
        Assert.Contains(ConfidenceBand.BadgeFor(Confidence.Uncertain)!, sentence.TextContent, StringComparison.Ordinal);
        Assert.Contains("3 records need attention", sentence.TextContent, StringComparison.Ordinal);

        for (var p = (IElement?)sentence; p is not null; p = p.ParentElement)
        {
            Assert.False(p.HasAttribute("aria-live"));
            Assert.NotEqual("status", p.GetAttribute("role"));
            Assert.NotEqual("alert", p.GetAttribute("role"));
        }

        // Between the search landmark and the list, which is where it is read.
        var all = cut.FindAll("search, p.worklist-counts, ul.worklist").Select(e => e.LocalName + "." + e.ClassName).ToList();
        Assert.Equal(["search.worklist-search", "p.worklist-counts", "ul.worklist"], all);
    }

    [Fact]
    public async Task TheRevealedRegionIsANamedGroupThatTakesFocus()
    {
        await using var h = new Harness();
        var cut = h.Render(Three, open: Uncertain.Movie.K);

        var panel = cut.Find("[id='row-550-139-fields']");

        Assert.Equal("div", panel.LocalName);

        // NOT a bare generic, and the distinction is the whole point: ARIA prohibits aria-labelledby on role
        // generic, so the name asserted below would be computed and then dropped, and the confirmation A24
        // moves focus here to give -- "you opened the record you meant to", on a 285-row list -- would never
        // be spoken. "group" names without being a landmark, and it is outside MarkupRules.LeafWidgetRoles,
        // so the panel is still neither a leaf widget nor a nested-widget outer element.
        Assert.Equal("group", panel.GetAttribute("role"));
        Assert.Equal("-1", panel.GetAttribute("tabindex"));

        // TWO Ls, named in its own assertion rather than only read through a selector. The panel was written
        // with the real attribute and later had it renamed to aria-labeledby by a repo-wide American-English
        // spelling pass (789bd57) -- one L is not an attribute at all, so for 8 days the panel had no
        // accessible name and arrived silent. Reading the attribute straight into Find() did catch that -- an
        // empty selector matches nothing and bUnit's Find throws -- but it reported it as "no element matched
        // [id='']", which sends the next author looking for a missing title span instead of at the attribute.
        var namedBy = panel.GetAttribute("aria-labelledby");
        Assert.False(string.IsNullOrWhiteSpace(namedBy),
            "The panel has no aria-labelledby, so role=group computes no name and the record's title is never "
            + "spoken when focus arrives. Check the spelling before the markup: aria-labeledby is silent.");

        var named = cut.Find($"[id='{namedBy}']");
        Assert.Equal("Fight Club", named.TextContent.Trim());
        Assert.Equal(1, h.Context.JSInterop.Invocations.Count(i => i.Identifier.EndsWith("focus", StringComparison.Ordinal)));
    }

    [Fact]
    public async Task OpeningARowClosesAnotherAndRaisesOneOpenedAndNoClosed()
    {
        await using var h = new Harness();
        var opened = new List<string>();
        var closes = 0;
        var cut = h.Render(Three, opened: opened.Add, closed: () => closes++);

        cut.FindAll("button.worklist-row")[0].Click();
        cut.FindAll("button.worklist-row")[1].Click();

        Assert.Equal(2, opened.Count);
        Assert.Equal(0, closes);
        Assert.Single(cut.FindAll("[aria-expanded=true]"));
        Assert.Single(cut.FindAll("[id$='-fields']"));
    }

    [Fact]
    public async Task CloseInsideTheRegionClosesItAndReturnsFocusToItsOwnToggle()
    {
        await using var h = new Harness();
        var cut = h.Render(Three, open: Uncertain.Movie.K);
        var focusesBefore = h.Context.JSInterop.Invocations.Count(i => i.Identifier.EndsWith("focus", StringComparison.Ordinal));

        cut.Find("[id='row-550-139-fields'] button.worklist-close").Click();

        Assert.Empty(cut.FindAll("[aria-expanded=true]"));
        var focuses = h.Context.JSInterop.Invocations.Where(i => i.Identifier.EndsWith("focus", StringComparison.Ordinal)).ToList();
        Assert.Equal(focusesBefore + 1, focuses.Count);

        var target = (ElementReference)focuses[^1].Arguments[0]!;
        var toggle = cut.FindAll("button.worklist-row").Single(b => b.GetAttribute("aria-controls") == "row-550-139-fields");
        Assert.Equal(toggle.GetAttribute("blazor:elementreference"), target.Id);
    }

    [Fact]
    public async Task ManyUnmatchedRecordsRenderBecauseTheKeyIsThePublishedKeyAndNotTheIdWhichIsZero()
    {
        await using var h = new Harness();
        var rows = Enumerable.Range(0, 30).Select(i => Row(Film(0, $"Unknown {i}", 90 + i, 0))).ToList();

        Assert.All(rows, r => Assert.Equal(0, r.Movie.I));

        var cut = h.Render(rows);

        Assert.Equal(30, cut.FindAll("ul.worklist > li").Count);
    }

    /// <summary>The correction nobody had ruled on: filtering out the open row would remove its form from under him.</summary>
    [Fact]
    public async Task AFilterChangeClosesTheOpenRowEvenWhenItIsFilteredOut()
    {
        await using var h = new Harness();
        var closes = 0;
        var cut = h.Render(Three, open: Uncertain.Movie.K, closed: () => closes++);
        Assert.Single(cut.FindAll("[aria-expanded=true]"));

        cut.Find("input[type=search]").Input("Se7en");
        h.Clock.Advance(TimeSpan.FromMilliseconds(Worklist.FilterDebounceMs));

        Assert.Empty(cut.FindAll("[aria-expanded=true]"));
        Assert.Equal(1, closes);
        Assert.Single(cut.FindAll("ul.worklist > li"));

        // Zero expanded rows is true of ANY filtered-out row, so it proves nothing alone: the row is simply not
        // there. The hazard is the key outliving the filter, so bring the row back and it must still be closed.
        cut.Find("input[type=search]").Input("");
        h.Clock.Advance(TimeSpan.FromMilliseconds(Worklist.FilterDebounceMs));

        Assert.Equal(3, cut.FindAll("ul.worklist > li").Count);
        Assert.Empty(cut.FindAll("[aria-expanded=true]"));
        Assert.Empty(cut.FindAll("[id$='-fields']"));
    }

    [Fact]
    public async Task ABandChoiceClosesTheOpenRowToo()
    {
        await using var h = new Harness();
        var cut = h.Render(Three, open: Uncertain.Movie.K);

        cut.FindAll("input[name=worklist-band]")[1].Change(true);

        Assert.Empty(cut.FindAll("[aria-expanded=true]"));
        Assert.Single(cut.FindAll("ul.worklist > li"));
    }

    [Fact]
    public async Task TheCountIsAnnouncedOnceAfterTheTypingStopsAndNeverPerKeystroke()
    {
        await using var h = new Harness();
        var cut = h.Render(Three);

        foreach (var text in new[] { "S", "Se", "Se7" })
        {
            cut.Find("input[type=search]").Input(text);
            h.Clock.Advance(TimeSpan.FromMilliseconds(Worklist.FilterDebounceMs));
        }

        Assert.Empty(h.Region.Said);

        h.Clock.Advance(TimeSpan.FromMilliseconds(Worklist.AnnounceDebounceMs));

        Assert.Equal([Worklist.MatchSentence(1)], h.Region.Said);
    }

    [Fact]
    public async Task LeavingClearsTheRegionAndLeavesNoTimerArmed()
    {
        var h = new Harness();
        var cut = h.Render(Three);
        cut.Find("input[type=search]").Input("S");
        h.Clock.Advance(TimeSpan.FromMilliseconds(Worklist.FilterDebounceMs));
        Assert.True(h.Clock.ArmedTimers > 0);

        await h.DisposeAsync();

        Assert.Equal(string.Empty, h.Region.Said[^1]);
        Assert.Equal(0, h.Clock.ArmedTimers);
    }

    [Fact]
    public async Task TheWorstMatchesSitOnTopAndTheSortCanBeChanged()
    {
        await using var h = new Harness();
        var cut = h.Render([Second, Uncertain, Unmatched]);

        string[] Titles() => cut.FindAll(".worklist-title").Select(t => t.TextContent.Trim()).ToArray();

        Assert.Equal(["Lost Reel", "Fight Club", "Se7en"], Titles());

        cut.Find("select").Change("title");

        Assert.Equal(["Fight Club", "Lost Reel", "Se7en"], Titles());
    }

    // ------------------------------------------------------------------ the stylesheet, read from the file
    //
    // Until the project-wide style contracts reach the editor's project, a stylesheet here is bound by nothing
    // else, and a target-size INCOMPLETE is a build break that only a hand-run scan would see. These are the
    // floors, in the shape StyleContractTests uses. They go redundant the day those globs are widened, which is
    // the correct lifecycle for a floor.

    private static string Css() => string.Join(Environment.NewLine, WebRoot.EditorFiles("*.razor.css").Select(File.ReadAllText));

    private static IEnumerable<(string Selector, string Body)> Rules(string css)
    {
        var bare = System.Text.RegularExpressions.Regex.Replace(css, @"/\*.*?\*/", "", System.Text.RegularExpressions.RegexOptions.Singleline);
        foreach (System.Text.RegularExpressions.Match m in
                 System.Text.RegularExpressions.Regex.Matches(bare, @"([^{}@]+)\{([^{}]*)\}"))
            yield return (m.Groups[1].Value.Trim(), m.Groups[2].Value);
    }

    [Fact]
    public void NothingInTheWorklistTruncatesText()
    {
        var css = Css();

        Assert.NotEmpty(css);
        foreach (var banned in new[] { "line-clamp", "text-overflow", "overflow: hidden", "overflow:hidden" })
            Assert.DoesNotContain(banned, css, StringComparison.Ordinal);
    }

    [Fact]
    public void TheThumbnailSetsOneAxisAndLeavesTheOtherAutoWithTheRatioThatDrivesIt()
    {
        var thumb = Rules(Css()).Single(r => r.Selector == ".worklist-thumb").Body;

        Assert.Matches(@"height\s*:\s*auto", thumb);
        Assert.Matches(@"aspect-ratio\s*:\s*2\s*/\s*3", thumb);
        Assert.DoesNotMatch(@"(?<!-)height\s*:(?!\s*auto)", thumb);
    }

    [Fact]
    public void NoWrapIsPermittedOnTheRuntimeTokenAndNowhereElse()
    {
        var holders = Rules(Css()).Where(r => System.Text.RegularExpressions.Regex.IsMatch(r.Body, @"white-space\s*:\s*nowrap"))
            .Select(r => r.Selector).ToList();

        Assert.Equal([".worklist-runtime"], holders);
    }

    /// <summary>
    /// The three declarations that make Fluent's controls obey this project's floors are still in the
    /// editor's stylesheets, and every rule that reaches a Fluent element reaches it through
    /// <c>::deep</c>.
    /// </summary>
    /// <remarks>
    /// <para>
    /// WITHOUT THIS TEST, DELETING ANY OF THEM LEAVES THE WHOLE SUITE GREEN while the controls silently
    /// return to Fluent's own sizes: 16x16 for the tick box and 14px text at every root size, which is SC
    /// 1.4.4 Resize Text. Nothing else can notice. The target-size report asserts no size at all; the
    /// stylesheet floor beside this one checks that <c>min-height: var(--touch)</c> appears SOMEWHERE
    /// across the editor's sheets, which the panel's own rules already satisfy; and the browser gate's
    /// target-size check is set at 24x24, which a 16px box fails only on one axis of one control that the
    /// gate does not open. Measured in Edge on /editor, at root 14px / 16px / 32px: with these
    /// declarations the tick box reads 21 / 24 / 48 and the text 16 / 16 / 32; without them, 16 / 16 / 16
    /// and 14 / 14 / 14.
    /// </para>
    /// <para>
    /// THE ::deep LEG IS THE ONE THAT ACTUALLY BIT. These sheets are scoped: the build rewrites every
    /// selector to carry the component's attribute, and that attribute is never put on markup a child
    /// component renders. Measured on the real page -- div.record-form carries b-wr7miv866r and every
    /// fluent-* element carries no b-* attribute at all -- so <c>fluent-checkbox { }</c> compiles to
    /// <c>fluent-checkbox[b-wr7miv866r]</c> and matches nothing, reading perfectly while doing nothing.
    /// Three of these rules sat in the tree in exactly that state.
    /// </para>
    /// <para>
    /// Each leg was proved by deleting the declaration it names and watching this fail -- recorded in the
    /// task report, because a guard nobody has seen fail is a guard nobody has tested.
    /// </para>
    /// </remarks>
    /// <summary>
    /// Fluent's own per-field margin stays turned off, and the tile separation it relies on stays put.
    /// </summary>
    /// <remarks>
    /// <para>
    /// THIS RULE IS WORTH 216px OF FORM HEIGHT and nothing else in the suite would notice it going.
    /// FluentField defaults its class to <c>my-3-o</c>, 12 above and 12 below each of the nine text
    /// boxes. Re-read on the live editor on 2026-12-25, after the override checkboxes retired and the
    /// editor's token was scoped to 24: the form stands 1433 at 1024x768 with a 16px root, of which 522
    /// is margin and padding, and this one class is 216 of that. Delete the declaration and the form
    /// silently regrows by about a seventh, with every test still green -- which is the whole reason
    /// this exists, the same reason the size overrides above it do. The first reading, the one the rule
    /// was originally measured against, was 2422 with 758 of margin and padding and 240 from this
    /// class, taken when the form still had ten text boxes and eight checkbox fields.
    /// </para>
    /// <para>
    /// THE SECOND LEG IS THE ONE THAT IS EASY TO BREAK BY ACCIDENT. Zeroing the inside-tile margin is
    /// only safe while the space BETWEEN tiles stays larger: <c>.record-field</c>'s own <c>1rem</c> is
    /// now the only thing separating one field's last sentence from the next field's checkbox. A later
    /// tidy-up that trims it -- reasonably enough, on its own terms -- would leave inside and between
    /// equal again, which is the 1.3.1 grouping weakness zeroing the margin was partly meant to fix.
    /// Asserting it here means that change fails a test instead of passing review.
    /// </para>
    /// <para>
    /// The selector names the ELEMENT as well as the class on purpose, and this asserts that too: a
    /// bare <c>.my-3-o</c> compiles to <c>.my-3-o[b-wr7miv866r]</c>, matches nothing, and slips the
    /// ::deep assertion in this file entirely, because that assertion only looks at selectors naming a
    /// fluent- element. It would read correctly and do nothing.
    /// </para>
    /// </remarks>
    [Fact]
    public void TheStylesheetTurnsOffFluentsFieldMarginAndKeepsTheTilesApart()
    {
        var rules = Rules(Css()).ToList();

        var field = Assert.Single(
            rules, r => r.Selector.Contains("my-3-o", StringComparison.Ordinal));
        Assert.Contains("fluent-field.my-3-o", field.Selector, StringComparison.Ordinal);
        Assert.Matches(@"margin-top\s*:\s*0", field.Body);
        Assert.Matches(@"margin-bottom\s*:\s*0", field.Body);

        // The separation the rule above depends on. Named by its own selector rather than by searching
        // the sheet for the value, so that moving the declaration keeps the guard honest.
        var tile = Assert.Single(
            rules, r => r.Selector.Trim() == ".record-field");
        Assert.Matches(@"margin\s*:\s*0 0 1rem", tile.Body);
    }

    [Fact]
    public void TheStylesheetKeepsItsFluentSizeOverrides()
    {
        var rules = Rules(Css()).ToList();

        // TWO RULES NOW NAME fluent-checkbox, so each is found by what it CARRIES rather than by being the
        // only one -- the same filtering the --fontSizeBase Single() below uses, and for the same reason.
        var checkbox = Assert.Single(
            rules,
            r => r.Selector.Contains("fluent-checkbox", StringComparison.Ordinal)
                 && !r.Selector.Contains(":state(", StringComparison.Ordinal));
        Assert.Matches(@"width\s*:\s*1\.5rem", checkbox.Body);
        Assert.Matches(@"height\s*:\s*1\.5rem", checkbox.Body);

        // AND THE SIZE MUST NOT TRAVEL WITH A :state() SELECTOR. An engine that does not understand
        // :state() drops the whole rule the selector sits in. Folding the checked fill into the rule above
        // -- as :not(:state(checked)), which is the tidier-looking way to write it -- would take 1.5rem
        // with it on such an engine and reopen the SC 2.5.8 floor that rule's own block calls the thing
        // nothing may go below. This is the assertion that keeps the two apart.
        Assert.DoesNotContain(":state(", checkbox.Selector, StringComparison.Ordinal);

        // THE CHECKED FILL. Without it the tick Fluent draws is #242424 on --panel2, 1.07 to 1, and the
        // owner cannot see that a box he has ticked is ticked -- SC 1.4.11 Non-text Contrast, Level AA.
        // The tick itself needs no declaration: on --accent it measures 9.52 to 1.
        var checkedBox = Assert.Single(
            rules, r => r.Selector.Contains("fluent-checkbox:state(checked)", StringComparison.Ordinal));
        Assert.Matches(@"background-color\s*:\s*var\(--accent\)", checkedBox.Body);
        Assert.Matches(@"border-color\s*:\s*var\(--accent\)", checkedBox.Body);

        // The token reset is on the form's own div, which is why it needs no ::deep: a custom property
        // inherits straight through a shadow boundary, and that is the only thing that does.
        //
        // THERE ARE THREE BARE `.record-form` RULES IN THIS ENUMERATION, not the two this comment claimed
        // until 2026-12-24. The layout rule, this one, and the reduced-motion block's: Rules()' regex cannot
        // match a selector containing `@`, so it skips the `@media (prefers-reduced-motion: reduce)` line and
        // yields the rule NESTED inside it under its own bare selector. Counted, not reasoned about -- three
        // of them, one carrying --fontSizeBase. The Single() below resolves regardless because it filters on
        // what the rule CARRIES and not on there being one: this is the only one declaring --fontSizeBase,
        // and the motion block declares --duration tokens. The filter is why the count cannot break it, but
        // the count is the first thing a reader checks, so it is stated correctly rather than left at two.
        var form = Assert.Single(
            rules, r => r.Selector == ".record-form" && r.Body.Contains("--fontSizeBase", StringComparison.Ordinal));
        Assert.Matches(@"--fontSizeBase300\s*:\s*max\(16px, 1rem\)", form.Body);
        Assert.Matches(@"--fontSizeBase200\s*:\s*max\(16px, 1rem\)", form.Body);

        var control = Assert.Single(rules, r => r.Selector.Contains("::part(control)", StringComparison.Ordinal));
        Assert.Matches(@"font-size\s*:\s*max\(16px, 1rem\)", control.Body);

        // AND EVERY FLUENT RULE GOES THROUGH ::deep. One that does not is a rule that matches nothing.
        foreach (var rule in rules.Where(r => r.Selector.Contains("fluent-", StringComparison.Ordinal)))
            Assert.Contains("::deep", rule.Selector, StringComparison.Ordinal);
    }

    [Fact]
    public void TheStylesheetKeepsTheTargetSizeAndViewportAndMotionFloors()
    {
        var css = Css();

        Assert.DoesNotContain("44px", css, StringComparison.Ordinal);
        Assert.Matches(@"min-height\s*:\s*var\(--touch\)", css);
        Assert.DoesNotMatch(@"\d(vh|dvh|svh|lvh|vw)", css);
        Assert.DoesNotMatch(@"position\s*:\s*(sticky|fixed)", css);
        // Declarations only: the closing comment says there is no motion, and must be allowed to.
        Assert.DoesNotMatch("(transition|animation)", string.Join(" ", Rules(css).Select(r => r.Body)));
        Assert.DoesNotContain("orientation", css, StringComparison.Ordinal);

        // Hover only where a pointer can hover: remove the media block and no :hover may remain.
        var outside = System.Text.RegularExpressions.Regex.Replace(
            System.Text.RegularExpressions.Regex.Replace(css, @"/\*.*?\*/", "", System.Text.RegularExpressions.RegexOptions.Singleline),
            @"@media \(hover: hover\)\s*\{[^{}]*\{[^{}]*\}\s*\}", "");
        Assert.DoesNotContain(":hover", outside, StringComparison.Ordinal);
    }

    [Fact]
    public void NoElementInTheEditorCarriesAPositiveTabindex()
    {
        var files = WebRoot.EditorFiles("*.razor").ToList();

        Assert.NotEmpty(files);
        foreach (var file in files)
            Assert.DoesNotMatch(@"tabindex\s*=\s*""[1-9]", File.ReadAllText(file));
    }

    // ---- Hidden records (Task 8, steps 2-4) ----

    private static WorklistRow Hide(WorklistRow row) => row with { Hidden = true };

    private static readonly WorklistRow Quiet = Row(Film(603, "The Matrix", 136, 1.0));

    private static List<string> Titles(IRenderedComponent<Worklist> cut) =>
        cut.FindAll(".worklist-title").Select(t => t.TextContent).ToList();

    private static List<string> BadgesOf(IRenderedComponent<Worklist> cut, WorklistRow row) =>
        Assert.Single(cut.FindAll("button.worklist-row"), b => b.GetAttribute("aria-controls") == $"row-{row.Movie.K}-fields")
            .QuerySelectorAll(".worklist-badge").Select(b => b.TextContent).ToList();

    [Fact]
    public async Task AHiddenRowWearsTheHiddenBadgeAndNothingElseWhenItIsConfident()
    {
        await using var h = new Harness();
        var hidden = Hide(Quiet);
        var cut = h.Render([hidden, Uncertain]);

        cut.FindAll("input[name=worklist-band]")[4].Change(true);   // All records

        Assert.Equal([Worklist.HiddenBadge], BadgesOf(cut, hidden));
        Assert.Equal(["Hidden"], BadgesOf(cut, hidden));   // the const is not what is under test, the word is
        Assert.Equal("Hidden", Assert.Single(cut.FindAll(".worklist-badge-hidden")).TextContent);
    }

    [Fact]
    public async Task HiddenIsHeardBeforeTheOtherBadgeAndNeverReplacesIt()
    {
        await using var h = new Harness();
        var corrected = Hide(Uncertain with { Corrected = true });
        var unmatched = Hide(Unmatched);
        var uncertain = Hide(Second);
        var cut = h.Render([corrected, unmatched, uncertain]);

        // Hidden leads in all three pairs (Corrected, Unmatched, Uncertain), and the other badge follows it.
        Assert.Equal([Worklist.HiddenBadge, Worklist.CorrectedBadge], BadgesOf(cut, corrected));
        Assert.Equal([Worklist.HiddenBadge, ConfidenceBand.BadgeFor(Confidence.Unmatched)!], BadgesOf(cut, unmatched));
        Assert.Equal([Worklist.HiddenBadge, ConfidenceBand.BadgeFor(Confidence.Uncertain)!], BadgesOf(cut, uncertain));
    }

    /// <summary>
    /// The hidden badge's dashed edge is declared once, and the forced-colors block's `border` shorthand
    /// resets border-style to solid at equal specificity, so the declaration has to come AGAIN after the last
    /// shorthand. Read from the parsed rules in source order, never searched for in the file's text: the
    /// stylesheet's own comments quote both `border:` and `border-style: dashed`.
    /// </summary>
    [Fact]
    public void TheHiddenBadgesDashedEdgeIsDeclaredAfterTheLastBorderShorthandOnTheBadge()
    {
        var rules = Rules(Css()).ToList();

        var lastShorthand = rules.FindLastIndex(r =>
            r.Selector.Contains(".worklist-badge", StringComparison.Ordinal)
            && !r.Selector.Contains("-hidden", StringComparison.Ordinal)
            && System.Text.RegularExpressions.Regex.IsMatch(r.Body, @"(?<![-\w])border\s*:"));
        Assert.True(lastShorthand >= 0, "no .worklist-badge rule declares the border shorthand");

        Assert.Contains(rules.Skip(lastShorthand + 1), r =>
            r.Selector.Contains(".worklist-badge-hidden", StringComparison.Ordinal)
            && System.Text.RegularExpressions.Regex.IsMatch(r.Body, @"border-style\s*:\s*dashed"));
    }

    [Fact]
    public async Task TheHiddenRadioIsFourthOfFiveBeforeAllRecordsAndRendersTheBadgesOwnWord()
    {
        await using var h = new Harness();
        var cut = h.Render([Quiet]);

        var labels = cut.FindAll("input[name=worklist-band]").Select(r => r.ParentElement!.TextContent.Trim()).ToList();

        Assert.Equal(5, labels.Count);
        Assert.Equal(Worklist.HiddenBadge, labels[3]);
        Assert.Equal("All records", labels[4]);
    }

    [Fact]
    public async Task TheHiddenBandShowsExactlyTheHiddenRowsAndNoOthers()
    {
        await using var h = new Harness();
        var hidden = Hide(Quiet);
        var hiddenToo = Hide(Unmatched);
        var cut = h.Render([hidden, hiddenToo, Uncertain, Second]);

        cut.FindAll("input[name=worklist-band]")[3].Change(true);   // Hidden

        // By title, and the rows that are NOT hidden are asserted absent: under a fall-through to "show
        // everything" all four titles would be here and the count of the hidden two would still be right.
        var shown = Titles(cut);
        Assert.Equal(["Lost Reel", "The Matrix"], shown.OrderBy(t => t, StringComparer.Ordinal).ToList());
        Assert.DoesNotContain("Fight Club", shown);
        Assert.DoesNotContain("Se7en", shown);
    }

    [Fact]
    public async Task AHiddenRowIsNotCountedAsNeedingAttentionButStaysInTheList()
    {
        await using var h = new Harness();
        var cut = h.Render([Hide(Uncertain), Unmatched, Second]);

        // Fight Club is uncertain and would make three; it is hidden, so two. The row is still listed.
        Assert.Contains("2 records need attention", cut.Find(".worklist-counts").TextContent, StringComparison.Ordinal);
        Assert.Contains("Fight Club", Titles(cut));
        Assert.Equal(3, Titles(cut).Count);
    }
}
