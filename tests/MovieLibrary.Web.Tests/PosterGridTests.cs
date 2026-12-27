using AngleSharp.Dom;
using Bunit;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Rendering;
using Microsoft.Extensions.DependencyInjection;
using MovieLibrary.Core.Models;
using MovieLibrary.Web.Components;
using MovieLibrary.Web.Models;
using MovieLibrary.Web.Services;

namespace MovieLibrary.Web.Tests;

/// <summary>
/// The paged grid. Everything here is driven through the component's PARAMETERS rather than by calling its
/// helpers, because the helpers are what an implementer is tempted to test and the parameters are what
/// Task 8 will actually drive.
/// <para>
/// What this file cannot prove: the rendered size of the pager buttons and the column count at 320 CSS px.
/// Both need layout, and both are reported from a browser pass instead -- a bUnit proxy for "focusable" is
/// "carries no disabled attribute", which is what is asserted here and is not the same claim.
/// </para>
/// </summary>
public class PosterGridTests : BunitContext
{
    private readonly ManualTimeProvider clock;

    public PosterGridTests()
    {
        JSInterop.Mode = JSRuntimeMode.Loose;
        this.AddLocalOnlyFields();
        clock = this.AddAnnouncer();
    }

    private Announcer Spoken() => Services.GetRequiredService<Announcer>();

    /// <summary>
    /// <paramref name="count"/> records, all confident and none with a poster: this file is about paging,
    /// and PosterTileTests owns what a tile does with a record.
    /// </summary>
    private static IReadOnlyList<MovieRecord> Films(int count) =>
        Enumerable.Range(1, count)
            .Select(i => new MovieRecord(i, "k" + i, "Film " + i, 1990, 100, null, null, [], "Drama", 0d,
                                         [], null, null, [], null, null, 1d))
            .ToList();

    /// <summary>
    /// A stand-in for <c>Movies.razor</c>: it owns the page number, adopts what the grid raises, and keeps
    /// a record of every value raised. <paramref name="Adopt"/> false is the parent that refuses to
    /// converge, which is how the clamp's "at most once per distinct out-of-range value" is observable.
    /// </summary>
    private sealed class GridHost : ComponentBase
    {
        [Parameter] public IReadOnlyList<MovieRecord> Items { get; set; } = [];
        [Parameter] public int StartPage { get; set; } = 1;
        [Parameter] public int PageSize { get; set; } = 60;
        [Parameter] public bool Adopt { get; set; } = true;

        /// <summary>
        /// Whether this parent owns the page size, which is what decides if the grid offers a picker at
        /// all. Default FALSE, so every test written before the picker existed still renders the grid it
        /// was written against.
        /// </summary>
        [Parameter] public bool OwnsSize { get; set; }

        /// <summary>
        /// The nouns, or null to pass neither -- which is what every test written before the parameter
        /// existed does, so those tests render the grid exactly as it shipped.
        /// </summary>
        [Parameter] public string? NounSingular { get; set; }

        [Parameter] public string? NounPlural { get; set; }

        public List<int> Raised { get; } = [];

        public List<int> RaisedSizes { get; } = [];

        private int page;
        private int size;
        private bool started;

        protected override void OnParametersSet()
        {
            if (started) return;
            started = true;
            page = StartPage;
            size = PageSize;
        }

        protected override void BuildRenderTree(RenderTreeBuilder builder)
        {
            builder.OpenComponent<PosterGrid<MovieRecord>>(0);
            builder.AddComponentParameter(1, nameof(PosterGrid<MovieRecord>.Items), Items);
            builder.AddComponentParameter(2, nameof(PosterGrid<MovieRecord>.Page), page);
            builder.AddComponentParameter(3, nameof(PosterGrid<MovieRecord>.PageSize), size);
            builder.AddComponentParameter(4, nameof(PosterGrid<MovieRecord>.PageChanged),
                EventCallback.Factory.Create<int>(this, OnPageChanged));

            if (OwnsSize)
            {
                builder.AddComponentParameter(5, nameof(PosterGrid<MovieRecord>.PageSizeChanged),
                    EventCallback.Factory.Create<int>(this, OnPageSizeChanged));
            }

            if (NounSingular is not null)
            {
                builder.AddComponentParameter(6, nameof(PosterGrid<MovieRecord>.NounSingular), NounSingular);
            }

            if (NounPlural is not null)
            {
                builder.AddComponentParameter(7, nameof(PosterGrid<MovieRecord>.NounPlural), NounPlural);
            }

            builder.AddFilmTile(8);
            builder.CloseComponent();
        }

        private void OnPageChanged(int value)
        {
            Raised.Add(value);
            if (Adopt) page = value;
        }

        /// <remarks>
        /// <b>Deliberately what both walls do, line for line:</b> the holding page is worked out from the
        /// OLD pair and then the size is adopted. A stand-in that just took the size would make the grid's
        /// own announcement describe a page no real parent would have put it on, and the sentence this
        /// file asserts would be true of nothing that ships. <c>PagingTests</c> owns the arithmetic.
        /// </remarks>
        private void OnPageSizeChanged(int value)
        {
            RaisedSizes.Add(value);
            if (!Adopt) return;

            page = Paging.PageHolding(page, size, value);
            size = value;
        }
    }

    private IRenderedComponent<GridHost> RenderGrid(
        int films, int page = 1, int pageSize = 60, bool adopt = true, bool ownsSize = false,
        string? nounSingular = null, string? nounPlural = null) =>
        Render<GridHost>(p => p
            .Add(x => x.Items, Films(films))
            .Add(x => x.StartPage, page)
            .Add(x => x.PageSize, pageSize)
            .Add(x => x.Adopt, adopt)
            .Add(x => x.OwnsSize, ownsSize)
            .Add(x => x.NounSingular, nounSingular)
            .Add(x => x.NounPlural, nounPlural));

    /// <summary>
    /// The two pagers, by the NAME each landmark carries, because that is the thing that distinguishes
    /// them for a reader. A selector on <c>nav.pager</c> alone now matches both, which is how most of the
    /// tests in this file came to be scoped: every one that presses or reads ONE pager says which.
    /// </summary>
    private const string Above = "nav[aria-label='Pagination, above the titles']";

    private const string Below = "nav[aria-label='Pagination, below the titles']";

    /// <summary>The page label in one pager. Both show it, and <see cref="BothPagersSayTheSameThing"/> pins that.</summary>
    private static string PageLabel(IRenderedComponent<GridHost> cut, string pager = Above) =>
        cut.Find(pager + " span").TextContent;

    private static string Count(IRenderedComponent<GridHost> cut) => cut.Find("p.count").TextContent;

    /// <param name="pager">Which pager's button, defaulting to the one above the titles.</param>
    private static IElement Button(IRenderedComponent<GridHost> cut, string text, string pager = Above) =>
        cut.FindAll(pager + " button").Single(b => b.TextContent.Trim() == text);

    private static IElement Picker(IRenderedComponent<GridHost> cut) => cut.Find("#page-size");

    // ============================================================ the page count and the tiles on a page

    /// <remarks>
    /// The page label is asserted rather than the count sentence, because these numbers are below a
    /// thousand and so read the same in every culture. The sentence's formatting has a test of its own.
    /// </remarks>
    [Theory]
    [InlineData(1456, 60, 25)]   // the measured catalog at the shipped page size
    [InlineData(1, 60, 1)]
    [InlineData(60, 60, 1)]      // exactly full: no second, empty page
    [InlineData(61, 60, 2)]
    public void ThePageCountIsTheCeilingOfTheDivision(int films, int size, int pages)
    {
        Assert.Equal("Page 1 of " + pages, PageLabel(RenderGrid(films, pageSize: size)));
    }

    /// <remarks>
    /// The brief recorded the paging arithmetic as something that "cannot throw", and an earlier pass left
    /// the guard out on the grounds that a guard it could not make fail is the unfalsifiable code rule T1
    /// forbids. Both were wrong, and this test is the reason: PageSize is a public [Parameter], so one line
    /// of markup falsifies the guard.
    /// <para>
    /// ZERO divides. <c>(Items.Count + PageSize - 1) / PageSize</c> throws, and the Math.Max in PageCount
    /// is applied afterwards so it cannot help. NEGATIVE is worse, because it does not throw: at -1 with
    /// 130 titles PageCount is 1, the first shown is 1 and the last shown is -1, so the head renders
    /// "Showing 1 to -1 of 130 titles." over a list holding nothing. That is the empty-list "Page 1 of 1"
    /// defect again -- a page stating something false -- reached by another route, which is why the fix is
    /// a throw and not Math.Max(1, PageSize): clamping would answer a caller who wrote 0 with a page of
    /// one, and at this scale a caller who wrote -1 with all 1,456 tiles.
    /// </para>
    /// </remarks>
    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    public void APageSizeBelowOneIsRejectedRatherThanDividingOrLying(int size)
    {
        var thrown = Assert.ThrowsAny<ArgumentOutOfRangeException>(
            () => RenderGrid(130, pageSize: size));

        Assert.Equal("PageSize", thrown.ParamName);
    }

    [Fact]
    public void TheLastPageHoldsTheRemainderAndTheOnesBeforeItHoldAFullPage()
    {
        var cut = RenderGrid(1456, page: 25);

        Assert.Equal("Page 25 of 25", PageLabel(cut));
        Assert.Equal(16, cut.FindAll("ul.grid > li").Count);

        cut = RenderGrid(1456, page: 24);
        Assert.Equal(60, cut.FindAll("ul.grid > li").Count);
    }

    [Fact]
    public void APageShowsTheRecordsItsOffsetSelectsAndNoOthers()
    {
        var cut = RenderGrid(1456, page: 3);

        var titles = cut.FindAll("ul.grid > li .tile-title").Select(e => e.TextContent).ToList();

        Assert.Equal("Film 121", titles[0]);
        Assert.Equal("Film 180", titles[^1]);
    }

    // ============================================================ the list wrapper

    /// <remarks>
    /// Without the list, 60 sibling divs are read as one continuous run -- "Film 1 1990 Film 2 1990..." --
    /// with no item boundaries, no count and no list navigation. role="list" is explicit because WebKit
    /// drops list semantics when list-style is none, and display: grid on the container is the other known
    /// trigger: this element has both. Task 2 made the same call for the drawer's own list.
    /// <para>
    /// BOTH NEGATIVES HERE ARE SCOPED TO THE <c>ul</c> ITSELF, which they were not. The label check read
    /// <c>Assert.DoesNotContain("aria-label", list.OuterHtml)</c> over the whole sixty-tile subtree, so
    /// Task 7's badge could not carry an aria-label anywhere inside the grid without failing a test named
    /// after the list's item count. And a <c>ul.grid [role]</c> ban forbade ANY role on ANY descendant --
    /// including the <c>role="listitem"</c> PosterGrid's own comment instructs the next implementer to add
    /// if an <c>li</c> ever takes display: flex or display: contents, so following the component would have
    /// turned this red for correct code. That is rule T5's shape: a rule that rejects the canonical form
    /// gets deleted. The roles actually worth banning are the composite-widget ones, and the sibling test
    /// below is where they live.
    /// </para>
    /// </remarks>
    [Fact]
    public void TheTileWallIsAListWithOneItemPerTileAndTheCountComesFromTheListItself()
    {
        var cut = RenderGrid(130, page: 1);
        var list = cut.Find("ul.grid");

        Assert.Equal("list", list.GetAttribute("role"));
        Assert.Equal(60, cut.FindAll("ul.grid > li").Count);
        Assert.Equal(60, cut.FindAll("ul.grid > li > .tile").Count);

        // The item count a reader announces is the list's own. Nothing states it a second time: a label
        // carrying "60 items" would be a number to keep in step with the markup for no benefit, and it
        // would manufacture an SC 2.5.3 subject. The list's OWN attributes, not its subtree's.
        Assert.False(list.HasAttribute("aria-label"));
        Assert.False(list.HasAttribute("aria-labelledby"));
    }

    /// <remarks>
    /// The composite-widget roles are the ones that would promise arrow-key navigation this grid does not
    /// implement. role="list" is a document-structure role and carries no keyboard contract at all, which
    /// is the distinction an earlier draft of the brief collapsed.
    /// <para>
    /// This is where the role ban belongs, and it is named: grid, row and gridcell, plus aria-rowcount.
    /// The sibling test above used to ban every role on every descendant, which also banned the one role
    /// the component's own comment tells a later implementer to add. row and gridcell are included here
    /// because they were the half that ban did cover and this one did not -- a stray role="row" on an li
    /// is nonsense without role="grid", but nonsense that announces itself to a reader.
    /// </para>
    /// </remarks>
    [Fact]
    public void TheGridClaimsNoCompositeWidgetSemanticsAndEveryStopInItIsOneTileSLink()
    {
        var root = MarkupRules.Parse(RenderGrid(130).Markup);
        var grid = root.QuerySelector("ul.grid")!;

        Assert.Null(root.QuerySelector("[role='grid']"));
        Assert.Null(root.QuerySelector("[role='row']"));
        Assert.Null(root.QuerySelector("[role='gridcell']"));
        Assert.Null(root.QuerySelector("[aria-rowcount]"));

        // ONE STOP PER TILE AND NOT ONE MORE. The grid is sixty tab stops now, which is the cost of making
        // the wall reachable at all; what this holds is that the cost is exactly sixty. The assertion used
        // to be Assert.Empty, from when nothing in here was focusable, and the shape it was really guarding
        // is this: a second control per tile would make the wall a hundred and twenty stops, and a reader
        // would Tab twice per film to get past it.
        var stops = MarkupRules.InteractiveElements(grid);

        Assert.Equal(60, stops.Count);
        Assert.All(stops, s => Assert.Equal("a", s.LocalName));
        Assert.Equal(60, grid.QuerySelectorAll("li > .tile > a.tile-body").Length);

        // No EXPLICIT tabindex anywhere, positive or negative. The anchors are in the tab order because
        // they are anchors with an href, which is the order the DOM gives them; a tabindex would be this
        // component asserting an order of its own against a wall whose paint order CSS controls.
        Assert.Empty(grid.QuerySelectorAll("[tabindex]"));
    }

    // ============================================================ the empty list

    /// <remarks>
    /// The whole head is gated, count and pager together. Gating only the count left two dimmed buttons
    /// and the words "Page 1 of 1" asserting a page of titles that does not exist, with no sentence
    /// anywhere to contradict it. Gating on PageCount > 1 instead would dissolve the pager under a filter
    /// while it holds focus, which is the case rule R9 exists for.
    /// <para>
    /// This is also the only observable proof that PageCount is never 0. A naive ceiling division yields 0
    /// over an empty list, and Math.Clamp(1, 1, 0) throws ArgumentException because its minimum would
    /// exceed its maximum -- so a render that completes at all is the assertion.
    /// </para>
    /// </remarks>
    [Fact]
    public void AnEmptyListRendersNoCountSentenceNoPagerAndNoPageOfOne()
    {
        var cut = RenderGrid(0);

        Assert.Empty(cut.FindAll(".grid-head"));
        Assert.Empty(cut.FindAll("p.count"));
        Assert.Empty(cut.FindAll("nav.pager"));
        Assert.Empty(cut.FindAll("ul.grid"));
        Assert.DoesNotContain("Page 1 of", cut.Markup);
        Assert.Equal(string.Empty, cut.Markup.Trim());
    }

    [Fact]
    public void AnEmptyListStillClampsToPageOneRatherThanToPageZero()
    {
        // Nothing renders either way, so the raise is the only observable. With no titles there is exactly
        // one page, so a parent asking for page 7 is told to come back to 1 and a parent already on 1 is
        // told nothing at all.
        Assert.Empty(RenderGrid(0).Instance.Raised);
        Assert.Equal(1, Assert.Single(RenderGrid(0, page: 7).Instance.Raised));
    }

    // ============================================================ the clamp

    /// <remarks>
    /// Task 8 filtering 1,456 titles down to 10 while the parent holds page 12 is the case: without the
    /// clamp the grid renders nothing under the words "Showing 661 to 720 of 10 titles. Page 12 of 1."
    /// The correction raises PageChanged so the parent converges, and announces NOTHING -- a deep link to
    /// page 99 is not a change the user made while reading the page.
    /// </remarks>
    [Theory]
    [InlineData(0, 1)]
    [InlineData(-5, 1)]
    [InlineData(99, 3)]
    [InlineData(4, 3)]
    public void APageOutsideTheRangeRendersTheClampedPageAndRaisesTheClampedNumber(int asked, int clamped)
    {
        var cut = RenderGrid(130, page: asked);   // 130 at 60 a page is 3 pages

        Assert.Equal("Page " + clamped + " of 3", PageLabel(cut));
        Assert.Equal(clamped, Assert.Single(cut.Instance.Raised));
    }

    [Fact]
    public void TheClampAnnouncesNothingSoTheFirstRenderIsSilent()
    {
        RenderGrid(130, page: 99);
        clock.Advance(TimeSpan.FromHours(1));

        Assert.Equal(string.Empty, Spoken().StatusText);
    }

    [Fact]
    public void TheComponentNeverWritesToItsOwnPageParameter()
    {
        // The parent refuses to converge, so the only thing that could change Page is the grid itself.
        var cut = RenderGrid(130, page: 99, adopt: false);

        Assert.Equal(99, cut.FindComponent<PosterGrid<MovieRecord>>().Instance.Page);
        Assert.Equal("Page 3 of 3", PageLabel(cut));
    }

    /// <remarks>
    /// Raising an EventCallback from a parameter hook loops for ever against a parent that recomputes Page
    /// rather than adopting what it is handed, which Task 8's filter state plausibly will. The guard is
    /// one raise per distinct out-of-range value.
    /// </remarks>
    [Fact]
    public void TheCorrectionIsRaisedAtMostOncePerDistinctOutOfRangeValue()
    {
        var cut = RenderGrid(130, page: 99, adopt: false);

        cut.Render();
        cut.Render();
        cut.Render(p => p.Add(x => x.PageSize, 60));

        // The clamped value is what is raised, once, however many renders the parent produces.
        Assert.Equal(3, Assert.Single(cut.Instance.Raised));
    }

    // ============================================================ the pager

    /// <remarks>
    /// Both buttons on every page, and neither ever carries the disabled ATTRIBUTE. Disabling the button
    /// that has focus takes it out of the tab order, so focus falls back to the document body: no focus
    /// indicator anywhere, and the next Tab restarts above the skip link. For someone paging through 25
    /// pages by keyboard that happens twice a visit and is silent.
    /// <para>
    /// "No disabled attribute" is the bUnit PROXY for focusable. Real focusability needs a focus engine
    /// and belongs with the browser pass; this is what can be asserted here, and it is a weaker claim.
    /// </para>
    /// </remarks>
    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(25)]
    public void BothPagerButtonsExistOnEveryPageAndNeitherIsEverDisabled(int page)
    {
        var cut = RenderGrid(1456, page: page);
        var buttons = cut.FindAll("nav.pager button");

        // FOUR, because there are two pagers: two buttons each, in the same order, in both of them.
        Assert.Equal(4, buttons.Count);
        Assert.All(buttons, b => Assert.Null(b.GetAttribute("disabled")));
        Assert.All(buttons, b => Assert.Equal("button", b.GetAttribute("type")));
        Assert.Equal(new[] { "Previous", "Next", "Previous", "Next" },
                     buttons.Select(b => b.TextContent.Trim()));
    }

    /// <remarks>
    /// Rendered from the string "true" and never from a bool: Blazor writes a true bool attribute as
    /// present-and-empty and omits a false one, and ARIA reads both of those as undefined. The same trap
    /// the drawer's aria-expanded was written around.
    /// </remarks>
    [Theory]
    [InlineData(1, "true", null)]
    [InlineData(2, null, null)]
    [InlineData(24, null, null)]
    [InlineData(25, null, "true")]
    public void AtABoundTheButtonCarriesAriaDisabledAndNowhereElseDoes(
        int page, string? previous, string? next)
    {
        var cut = RenderGrid(1456, page: page);

        Assert.Equal(previous, Button(cut, "Previous").GetAttribute("aria-disabled"));
        Assert.Equal(next, Button(cut, "Next").GetAttribute("aria-disabled"));
    }

    [Fact]
    public void ASinglePageGreysBothButtonsAndStillRendersThePager()
    {
        var cut = RenderGrid(10);

        Assert.Equal("Page 1 of 1", PageLabel(cut));
        Assert.All(cut.FindAll("nav.pager button"),
            b => Assert.Equal("true", b.GetAttribute("aria-disabled")));
    }

    [Theory]
    [InlineData(1, "Previous")]
    [InlineData(25, "Next")]
    public void PressingAButtonAtItsBoundRaisesNothingAndSaysNothing(int page, string label)
    {
        var cut = RenderGrid(1456, page: page);

        Button(cut, label).Click();
        clock.Advance(TimeSpan.FromHours(1));

        Assert.Empty(cut.Instance.Raised);
        Assert.Equal("Page " + page + " of 25", PageLabel(cut));
        Assert.Equal(string.Empty, Spoken().StatusText);
    }

    [Fact]
    public void PressingNextMovesOnePageAndPreviousMovesBack()
    {
        var cut = RenderGrid(1456, page: 2);

        Button(cut, "Next").Click();
        Assert.Equal("Page 3 of 25", PageLabel(cut));

        Button(cut, "Previous").Click();
        Assert.Equal("Page 2 of 25", PageLabel(cut));

        Assert.Equal(new[] { 3, 2 }, cut.Instance.Raised);
    }

    /// <remarks>
    /// M5: the page number lives in the pager's own indicator and nowhere else. On screen twice is read
    /// twice. The indicator is also the non-color cue for which bound the user is at, which is what keeps
    /// the greyed button out of SC 1.4.1's way.
    /// </remarks>
    [Fact]
    public void ThePageNumberAppearsOnceAndTheCountSentenceDoesNotRepeatIt()
    {
        var cut = RenderGrid(130, page: 2);

        Assert.Equal("Page 2 of 3", PageLabel(cut));
        Assert.DoesNotContain("Page", Count(cut));
        // Once in the whole head, counted in the text a sighted reader sees rather than per element: the
        // pager landmark and its span both CONTAIN the label, and that is one appearance, not two.
        var head = cut.Find(".grid-head").TextContent;
        Assert.Equal(1, head.Split("Page 2 of 3").Length - 1);
    }

    // ============================================================ what the user hears

    /// <remarks>
    /// Rule R6: a complete sentence including its noun, because the region is atomic and the whole text is
    /// re-read. The range is spoken as "to" rather than as a dash, because how a reader pronounces a dash
    /// between two numbers is not something this page can decide; the visible range keeps the en dash.
    /// </remarks>
    [Fact]
    public void PressingNextAnnouncesThePageTheRangeAndTheTotal()
    {
        // en-US explicitly, because the literal below is an en-US literal. The culture has to be in force
        // before the click, because that is when the sentence is built.
        using var culture = new CultureScope("en-US");

        var cut = RenderGrid(1456, page: 1);

        Button(cut, "Next").Click();
        clock.Advance(TimeSpan.FromHours(1));

        Assert.Equal("Page 2 of 25. Showing 61 to 120 of 1,456 titles.", Spoken().StatusText);
    }

    /// <remarks>
    /// <b>SC 4.1.3 Status Messages, and a size change is the biggest one this component makes:</b> the
    /// range sentence, both page labels and every tile under them are different, focus has not moved, and
    /// nothing else on the page says a word about it. The sentence is the one a page press gets, because
    /// what the reader needs to know is the same thing -- where in the result he now is.
    /// </remarks>
    [Fact]
    public void ChoosingASizeAnnouncesThePageTheRangeAndTheTotal()
    {
        // en-US explicitly, because the literal below is an en-US literal. See the test above.
        using var culture = new CultureScope("en-US");

        var cut = RenderGrid(1456, page: 3, ownsSize: true);

        Picker(cut).Change("20");
        clock.Advance(TimeSpan.FromHours(1));

        Assert.Equal("Page 7 of 73. Showing 121 to 140 of 1,456 titles.", Spoken().StatusText);
    }

    /// <remarks>
    /// <b>ARRIVING at a size says nothing</b>, however it got into the address: a link he sent himself is
    /// not a change he made while reading, and the route name and the page title already cover arrival.
    /// The same rule the clamp correction follows, and the reason the announcement is guarded by having
    /// rendered once rather than by the size merely being off the default.
    /// </remarks>
    [Theory]
    [InlineData(20)]
    [InlineData(60)]
    public void ArrivingAtASizeSaysNothing(int size)
    {
        RenderGrid(1456, page: 2, pageSize: size, ownsSize: true);
        clock.Advance(TimeSpan.FromHours(1));

        Assert.Equal(string.Empty, Spoken().StatusText);
    }

    [Fact]
    public void PressingNextTwiceInsideTheSettleWindowAnnouncesOnlyTheSecondPage()
    {
        var cut = RenderGrid(1456, page: 1);

        Button(cut, "Next").Click();
        Button(cut, "Next").Click();
        clock.Advance(TimeSpan.FromHours(1));

        // Latest wins inside a region, which is right: five quick presses should speak the page the user
        // ended on and not the four they went past.
        Assert.StartsWith("Page 3 of 25.", Spoken().StatusText);
        Assert.DoesNotContain("Page 2 of 25", Spoken().StatusText);
    }

    [Fact]
    public void TheFirstRenderAnnouncesNothingAtAll()
    {
        RenderGrid(1456, page: 1);
        clock.Advance(TimeSpan.FromHours(1));

        // The page title and the route name already cover arrival, and R3 forbids repeating either.
        Assert.Equal(string.Empty, Spoken().StatusText);
    }

    /// <remarks>
    /// AC 10, and P11's correction: the announce and the clear are in the SAME component. Putting the clear
    /// on the page would leave the grid's sentence standing in the region any time the grid were unmounted
    /// while the page lived on, describing a page of tiles that is no longer rendered -- which is the thing
    /// rule R7 exists to prevent.
    /// </remarks>
    [Fact]
    public async Task TheGridClearsTheStatusRegionOnItsOwnDispose()
    {
        var cut = RenderGrid(1456, page: 1);

        Button(cut, "Next").Click();
        clock.Advance(TimeSpan.FromHours(1));
        Assert.NotEqual(string.Empty, Spoken().StatusText);   // a standing statement to clear

        await DisposeComponentsAsync();

        Assert.Equal(string.Empty, Spoken().StatusText);
    }

    [Fact]
    public async Task TheGridRaisesNoNewTextOnDisposeOnlyACancellation()
    {
        var cut = RenderGrid(1456, page: 1);

        Button(cut, "Next").Click();
        await DisposeComponentsAsync();

        // An empty string takes effect at once and cancels anything still waiting out the settle delay, so
        // advancing the clock afterwards must not deliver the message the click armed.
        clock.Advance(TimeSpan.FromHours(1));

        Assert.Equal(string.Empty, Spoken().StatusText);
    }

    /// <summary>
    /// A parent that unmounts the grid from inside its own <c>PageChanged</c> handler, which is the
    /// interleaving the plain host cannot produce.
    /// </summary>
    /// <remarks>
    /// The handler stops rendering the grid and then suspends on <see cref="Gate"/>. ComponentBase sees an
    /// incomplete task, calls StateHasChanged, and the renderer processes that render while
    /// <c>PosterGrid.Go</c> is still awaiting the callback -- so the grid is disposed, and its clear has
    /// already run, before <c>Go</c> resumes to speak. Nothing about this is exotic: Ready flipping to
    /// Failed, or a route away raised from the handler, both arrive the same way. It is a real
    /// TaskCompletionSource rather than a Task.Yield so that the test owns the ordering instead of
    /// inferring it.
    /// </remarks>
    private sealed class UnmountingHost : ComponentBase
    {
        [Parameter] public IReadOnlyList<MovieRecord> Items { get; set; } = [];

        private readonly TaskCompletionSource gate = new();
        private bool mounted = true;

        public List<int> Raised { get; } = [];

        protected override void BuildRenderTree(RenderTreeBuilder builder)
        {
            if (!mounted) return;

            builder.OpenComponent<PosterGrid<MovieRecord>>(0);
            builder.AddComponentParameter(1, nameof(PosterGrid<MovieRecord>.Items), Items);
            builder.AddComponentParameter(2, nameof(PosterGrid<MovieRecord>.Page), 1);
            builder.AddComponentParameter(3, nameof(PosterGrid<MovieRecord>.PageChanged),
                EventCallback.Factory.Create<int>(this, OnPageChanged));
            builder.AddFilmTile(4);
            builder.CloseComponent();
        }

        /// <summary>Lets the suspended handler return, so <c>Go</c> runs its remaining statements.</summary>
        public void LetTheHandlerFinish() => gate.TrySetResult();

        private async Task OnPageChanged(int value)
        {
            Raised.Add(value);
            mounted = false;
            await gate.Task;
        }
    }

    /// <remarks>
    /// Rule R7 from the other side. The grid is the region's only writer and its only clearer, so a
    /// sentence written after its own Dispose is a standing statement with nobody left to cancel it: the
    /// region would describe a page of tiles that is not on screen, readable in browse mode for as long as
    /// the layout lives. Go announces unconditionally after raising PageChanged, and that callback is an
    /// await the parent can do anything across, including unmounting this component.
    /// <para>
    /// What this does NOT cover, deliberately: a parent that recomputes <c>Page</c> instead of adopting the
    /// raised value, which would leave the region describing a page that never came on screen. That is a
    /// claim about a parent, it is Task 8's to make true, and coding around a parent that does not exist
    /// would be guessing. It is written into the report's list for Task 8's brief instead.
    /// </para>
    /// </remarks>
    [Fact]
    public async Task AParentThatUnmountsTheGridInsideItsHandlerGetsNoOrphanedAnnouncement()
    {
        var cut = Render<UnmountingHost>(p => p.Add(x => x.Items, Films(130)));

        cut.FindAll(Above + " button").Single(b => b.TextContent.Trim() == "Next").Click();

        // The raise happened and the grid is already gone, while Go is still suspended inside the callback.
        Assert.Equal(new[] { 2 }, cut.Instance.Raised);
        Assert.Empty(cut.FindAll("ul.grid"));

        await cut.InvokeAsync(cut.Instance.LetTheHandlerFinish);
        clock.Advance(TimeSpan.FromHours(1));

        cut.WaitForAssertion(() => Assert.Equal(string.Empty, Spoken().StatusText));
    }

    // ============================================================ how many to a page

    /// <remarks>
    /// <b>No picker where the parent does not own the size.</b> A select whose change went nowhere would
    /// read as a working control and not be one -- the same rule that keeps the list picker off a wall with
    /// no list on it. The grid cannot own the size itself: it is in the address, and the page is what reads
    /// and writes the address.
    /// </remarks>
    [Fact]
    public void ThereIsNoPickerWhereTheParentDoesNotOwnTheSize()
    {
        Assert.Empty(RenderGrid(130).FindAll("#page-size"));
        Assert.NotNull(Picker(RenderGrid(130, ownsSize: true)));
    }

    /// <remarks>
    /// The options are <c>Paging.Sizes</c> and not a list spelled here: a picker offering a size the
    /// address reader rejects would be a control whose use does nothing, and the reverse -- an offered size
    /// missing from the picker -- would be a page the reader cannot get back to. ONE list, read by both.
    /// </remarks>
    [Fact]
    public void ThePickerOffersTheOfferedSizesAndIsLabeledForTheControl()
    {
        var cut = RenderGrid(130, ownsSize: true);

        Assert.Equal(Paging.Sizes.Select(s => s.ToString("N0")),
                     cut.FindAll("#page-size option").Select(o => o.TextContent.Trim()));

        // The visible label IS the accessible name, through for/id. A select with no name is a control a
        // screen reader reads as "combo box" and nothing else (SC 4.1.2 Name, Role, Value).
        var label = cut.Find("label[for=page-size]");
        Assert.Equal("Titles per page", label.TextContent.Trim());
    }

    /// <remarks>
    /// The control shows the size in force, whatever put it there. A picker reading 60 on a wall paged at
    /// 20 is a control that denies what is on screen, and the reader's only way back is to guess.
    /// </remarks>
    [Theory]
    [InlineData(20)]
    [InlineData(60)]
    [InlineData(100)]
    public void ThePickerShowsTheSizeInForce(int size)
    {
        var cut = RenderGrid(1456, pageSize: size, ownsSize: true);

        Assert.Equal(size.ToString(), Picker(cut).GetAttribute("value"));
    }

    /// <remarks>
    /// <b>NOT PAGE ONE.</b> Asking for smaller pages is not asking to start again at the top of a
    /// 1,456-title wall. The title that was first on screen is still on screen: page 3 of 60 starts at
    /// film 121, and so does page 7 of 20.
    /// </remarks>
    [Fact]
    public void ChoosingASizeRaisesItAndTheReaderKeepsHisPlace()
    {
        var cut = RenderGrid(1456, page: 3, ownsSize: true);
        Assert.Equal("Film 121", cut.FindAll("ul.grid .tile-title")[0].TextContent.Trim());

        Picker(cut).Change("20");

        Assert.Equal(new[] { 20 }, cut.Instance.RaisedSizes);
        Assert.Equal("Page 7 of 73", PageLabel(cut));
        Assert.Equal("Film 121", cut.FindAll("ul.grid .tile-title")[0].TextContent.Trim());
        Assert.Equal(20, cut.FindAll("ul.grid > li").Count);
    }

    /// <remarks>
    /// The same size again raises nothing: Blazor re-renders the select from the parameter, so the control
    /// cannot drift out of step, and a write that changes nothing would still push an address.
    /// </remarks>
    [Fact]
    public void ChoosingTheSizeAlreadyInForceRaisesNothing()
    {
        var cut = RenderGrid(1456, ownsSize: true);

        Picker(cut).Change("60");

        Assert.Empty(cut.Instance.RaisedSizes);
    }

    /// <remarks>
    /// A value no option carries cannot arrive from the control, so this is about what the handler does
    /// with one anyway -- and an unoffered size is IGNORED rather than clamped, because the picker would
    /// then be showing a size the page is not using. 7 would be 208 pages of the real library; 5,000 would
    /// decode every poster at once. The address reader refuses the same values for the same reason.
    /// </remarks>
    [Theory]
    [InlineData("7")]
    [InlineData("5000")]
    [InlineData("0")]
    [InlineData("-20")]
    [InlineData("60.0")]
    [InlineData("sixty")]
    [InlineData("")]
    public void AnUnofferedSizeRaisesNothing(string chosen)
    {
        var cut = RenderGrid(1456, ownsSize: true);

        Picker(cut).Change(chosen);

        Assert.Empty(cut.Instance.RaisedSizes);
        Assert.Equal("Page 1 of 25", PageLabel(cut));
    }

    // ============================================================ two pagers

    /// <remarks>
    /// <b>The owner asked for a pager at both ends, and the reason is the one the file's own comment half
    /// gave:</b> the pager above is right for a reader who has not scrolled, and no use at all to the one
    /// who has just read to the end of sixty tiles three screens below it.
    /// </remarks>
    [Fact]
    public void ThePagerIsAboveTheTilesAndAgainBelowThem()
    {
        var cut = RenderGrid(130);
        var order = cut.FindAll(".grid-head, nav.pager, ul.grid")
            .Select(e => e.LocalName + (e.ClassName is { Length: > 0 } c ? "." + c : ""));

        Assert.Equal(new[] { "div.grid-head", "nav.pager", "ul.grid", "nav.pager" }, order);
    }

    /// <remarks>
    /// <b>DIFFERENT NAMES, and this is the whole accessibility argument for a second pager.</b> A screen
    /// reader's landmark list would otherwise hold two entries both reading "Pagination", with nothing to
    /// choose between them -- which is worse than having one, because the reader cannot tell which jump
    /// lands where. Found by ROLE AND NAME rather than by class, because the name is the assertion.
    /// </remarks>
    [Fact]
    public void TheTwoPagerLandmarksAreNamedApart()
    {
        var cut = RenderGrid(130);
        var names = cut.FindAll("nav.pager").Select(n => n.GetAttribute("aria-label"));

        Assert.Equal(new[] { "Pagination, above the titles", "Pagination, below the titles" }, names);
    }

    /// <remarks>
    /// The page label is in both, because each pager needs its own non-color cue for which bound its
    /// buttons are at (SC 1.4.1 Use of Color -- see the pager's CSS). The COUNT SENTENCE is not: it is one
    /// statement, and a second copy of it would be read twice by a reader walking the page.
    /// </remarks>
    [Fact]
    public void BothPagersSayTheSameThing()
    {
        var cut = RenderGrid(130, page: 2);

        Assert.Equal("Page 2 of 3", PageLabel(cut));
        Assert.Equal("Page 2 of 3", PageLabel(cut, Below));
        Assert.Single(cut.FindAll("p.count"));
    }

    /// <remarks>
    /// Pressing the bottom one does the same thing as pressing the top one, which is not free: both are
    /// rendered from one fragment, and this is what says so from the outside.
    /// </remarks>
    [Theory]
    [InlineData(Above)]
    [InlineData(Below)]
    public void EitherPagerMovesThePage(string pager)
    {
        var cut = RenderGrid(130);

        Button(cut, "Next", pager).Click();

        Assert.Equal(new[] { 2 }, cut.Instance.Raised);
        Assert.Equal("Page 2 of 3", PageLabel(cut, pager));
    }

    /// <remarks>Both ends gray the same button at a bound, or one of them would lie about where the reader is.</remarks>
    [Theory]
    [InlineData(Above)]
    [InlineData(Below)]
    public void BothPagersGreyTheSameButtonAtABound(string pager)
    {
        var cut = RenderGrid(130, page: 3);

        Assert.Null(Button(cut, "Previous", pager).GetAttribute("aria-disabled"));
        Assert.Equal("true", Button(cut, "Next", pager).GetAttribute("aria-disabled"));
    }

    // ============================================================ the numbers

    /// <remarks>
    /// Blazor WebAssembly takes the culture from the browser and the project does not set
    /// InvariantGlobalization, so a grouped total is correct behavior rather than a bug to stamp out.
    /// ASSERTED AGAINST LITERALS, not against another ToString("N0") call, which would prove only that the
    /// test and the component agree with each other -- rule T4's point. All three numbers are formatted,
    /// because a grouped total beside a bare range reads "Showing 1381-1440 of 1.456 titles." under de-DE.
    /// </remarks>
    [Theory]
    [InlineData("en-US", "Showing 1,381–1,440 of 1,456 titles.")]
    [InlineData("de-DE", "Showing 1.381–1.440 of 1.456 titles.")]
    public void TheNumbersAreGroupedInTheBrowsersCulture(string culture, string expected)
    {
        using var scope = new CultureScope(culture);

        Assert.Equal(expected, Count(RenderGrid(1456, page: 24)));
    }

    [Theory]
    [InlineData("en-US", "Page 2 of 25. Showing 61 to 120 of 1,456 titles.")]
    [InlineData("de-DE", "Page 2 of 25. Showing 61 to 120 of 1.456 titles.")]
    public void TheAnnouncementReadsTheSameNumbersTheSentenceDoes(string culture, string expected)
    {
        using var scope = new CultureScope(culture);

        var cut = RenderGrid(1456, page: 1);
        Button(cut, "Next").Click();
        clock.Advance(TimeSpan.FromHours(1));

        Assert.Equal(expected, Spoken().StatusText);
    }

    /// <remarks>
    /// Rule R6 wants singular and plural. A filter cutting the list to one title is reachable the moment
    /// Task 8 exists, and "of 1 titles" would then be frozen by whichever test pinned only the plural.
    /// </remarks>
    [Theory]
    [InlineData(1, "Showing 1–1 of 1 title.")]
    [InlineData(2, "Showing 1–2 of 2 titles.")]
    public void TheNounAgreesWithTheTotalInBothTheSentenceAndTheAnnouncement(int films, string expected)
    {
        using var scope = new CultureScope("en-US");

        var cut = RenderGrid(films);

        Assert.Equal(expected, Count(cut));

        // The same noun in the spoken copy, reached through a page that is in range so that Go runs.
        // PLURAL UNCONDITIONALLY, and the absence of a branch here is the assertion. The spoken singular
        // is unreachable by construction: Go runs only on a page change, and a page change needs at least
        // PageSize + 1 titles, so the total Go reads is never 1. A `films + 60 == 1 ? ... : ...` branch
        // stood here and was not merely dead -- it read as covering a case that cannot occur, in a test
        // named for covering both forms. Only the visible sentence above can be singular. Noun's own
        // remarks record why.
        var paged = RenderGrid(films + 60, page: 1);
        Button(paged, "Next").Click();
        clock.Advance(TimeSpan.FromHours(1));

        Assert.EndsWith((films + 60) + " titles.", Spoken().StatusText);
    }

    // ============================================================ the noun

    /// <summary>
    /// Every reader-facing place the noun appears moves together: the count sentence, the picker's label
    /// and BOTH pager landmark names.
    /// </summary>
    /// <remarks>
    /// The landmark names are in here because they are the two most likely to be forgotten -- they are
    /// the only ones not visible on screen, and a reader who navigates by landmark is the only one who
    /// meets them. A grid that said "308 games" in its sentence and "Pagination, above the titles" in its
    /// landmark would pass every other test in this file.
    /// </remarks>
    /// <remarks>
    /// <b>The separator is an EN DASH (U+2013), not a hyphen</b>, and a single item renders "1–1" rather
    /// than "1": <c>RangeSentence</c> takes the separator as a parameter and the visible call passes
    /// <c>EnDash</c> while the spoken one passes " to ". Typing a hyphen here fails with a diff that looks
    /// identical in most terminals.
    /// </remarks>
    [Fact]
    public void TheGridSaysTheNounItWasGiven()
    {
        var cut = RenderGrid(308, ownsSize: true, nounSingular: "game", nounPlural: "games");

        Assert.Equal("Showing 1–60 of 308 games.", Count(cut));
        Assert.Equal("Games per page", cut.Find("label[for='page-size']").TextContent);
        Assert.NotNull(cut.Find("nav[aria-label='Pagination, above the games']"));
        Assert.NotNull(cut.Find("nav[aria-label='Pagination, below the games']"));
    }

    /// <summary>
    /// The singular and the plural are separate parameters, so a noun whose plural is NOT the singular
    /// plus "s" reads right at both ends.
    /// </summary>
    /// <remarks>
    /// <b>"series" for both is the point of this test, not a curiosity.</b> With a regular pair an
    /// implementation that ignored <c>NounPlural</c> and rendered <c>NounSingular + "s"</c> would pass
    /// every test this task added -- a review found exactly that gap here. "series" + "s" is "seriess",
    /// so this fails against that implementation. The pair is also real rather than invented: Lists.razor
    /// renders Count(f.Series, "series", "series") for the same reason.
    /// </remarks>
    [Fact]
    public void ANounWhosePluralIsNotTheSingularPlusSReadsRightAtBothEnds()
    {
        Assert.Equal("Showing 1–1 of 1 series.",
            Count(RenderGrid(1, nounSingular: "series", nounPlural: "series")));

        Assert.Equal("Showing 1–5 of 5 series.",
            Count(RenderGrid(5, nounSingular: "series", nounPlural: "series")));
    }

    /// <summary>
    /// An empty noun throws rather than rendering " per page" over a nameless control and naming both
    /// landmarks "Pagination, above the ".
    /// </summary>
    /// <remarks>
    /// <c>ThrowsAny</c> and a <c>ParamName</c> check, copying
    /// <see cref="APageSizeBelowOneIsRejectedRatherThanDividingOrLying"/> above: the guard
    /// this pins sits immediately after the page-size guard, and asserting the same way means a reader
    /// comparing the two is comparing the subjects rather than the assertion styles.
    /// </remarks>
    [Theory]
    [InlineData("", "games", "NounSingular")]
    [InlineData("   ", "games", "NounSingular")]
    [InlineData("game", "", "NounPlural")]
    [InlineData("game", "   ", "NounPlural")]
    public void AnEmptyNounIsRejected(string singular, string plural, string expected)
    {
        var thrown = Assert.ThrowsAny<ArgumentException>(
            () => RenderGrid(10, nounSingular: singular, nounPlural: plural));

        Assert.Equal(expected, thrown.ParamName);
    }
}
