using AngleSharp.Dom;
using Bunit;
using Microsoft.AspNetCore.Components;
using MovieLibrary.Core.Matching;
using MovieLibrary.Web.Components;
using MovieLibrary.Web.Models;

namespace MovieLibrary.Web.Tests;

/// <summary>
/// The panel on its own: the controls it renders, how each is named, what each raises. The page tests prove the
/// wiring and the filtering; this file is about the markup contract of the controls themselves, which is the
/// half the proven rules in <see cref="MarkupRules"/> can say something about.
/// </summary>
public class FacetPanelTests : BunitContext
{
    private static readonly GenreOption[] Genres =
        [new(28, "Action"), new(35, "Comedy"), new(18, "Drama")];

    private readonly List<FilterState> raised = [];
    private readonly List<string> typed = [];

    public FacetPanelTests() => JSInterop.Mode = JSRuntimeMode.Loose;

    /// <summary>
    /// The owner's two lists, for the cases about the list picker. Ids that are not derived from the names,
    /// as the real ones are not: a picker that showed the id would pass a test whose fixture used the name
    /// for both.
    /// </summary>
    private static readonly TitleList[] TwoLists = [new("L1", "Rewatch"), new("L2", "Sunday night")];

    /// <param name="lists">
    /// The lists this browser holds. EMPTY BY DEFAULT, which is what the owner sees until he makes one and
    /// the state in which the picker is not drawn at all.
    /// </param>
    /// <param name="catalogueFacets">
    /// False is the series wall: no search box, no confidence radios, no sort. The default is the films
    /// wall, which is every control.
    /// </param>
    private IRenderedComponent<FacetPanel> Panel(
        FilterState? state = null, string typedQuery = "", IReadOnlyList<GenreOption>? genres = null,
        IReadOnlyList<int>? decades = null, bool unknownYear = true,
        IReadOnlyList<TitleList>? lists = null, bool catalogueFacets = true) =>
        Render<FacetPanel>(p => p
            .Add(x => x.State, state ?? FilterState.Default)
            .Add(x => x.TypedQuery, typedQuery)
            .Add(x => x.Genres, genres ?? Genres)
            .Add(x => x.Decades, decades ?? [2000, 1990, 1980])
            .Add(x => x.HasUnknownYear, unknownYear)
            .Add(x => x.Lists, lists ?? [])
            .Add(x => x.CatalogueFacets, catalogueFacets)
            .Add(x => x.QueryInput, (string text) => typed.Add(text))
            .Add(x => x.StateChanged, (FilterState next) => raised.Add(next)));

    private static IElement Root(IRenderedComponent<FacetPanel> cut) => MarkupRules.Parse(cut.Markup);

    private static IElement Group(IRenderedComponent<FacetPanel> cut, string legend) =>
        cut.FindAll("fieldset").Single(f => f.QuerySelector("legend")!.TextContent.Trim() == legend);

    private static string[] Labels(IElement group) =>
        group.QuerySelectorAll("label").Select(l => l.TextContent.Trim()).ToArray();

    // ================================================================ the search box

    [Fact]
    public void TheSearchBoxIsALabelledSearchInputInsideTheSearchLandmark()
    {
        var cut = Panel();

        var input = cut.Find("search input#q");
        Assert.Equal("search", input.GetAttribute("type"));
        Assert.Equal("search", input.GetAttribute("enterkeyhint"));
        Assert.Equal("Search titles and directors", cut.Find("label[for=q]").TextContent.Trim());
        Assert.Equal("Search titles and directors", MarkupRules.AccessibleName(Root(cut).QuerySelector("#q")!));
    }

    /// <remarks>A placeholder is not a label: SC 1.3.1 and 3.3.2, and it is gone the moment the visitor types.</remarks>
    [Fact]
    public void NoControlReliesOnAPlaceholderForItsName()
    {
        var cut = Panel();

        Assert.Empty(cut.FindAll("[placeholder]"));
    }

    [Fact]
    public void ThereIsNoFormBecauseThereIsNothingForEnterToSubmit()
    {
        Assert.Empty(Panel().FindAll("form"));
    }

    /// <remarks>
    /// The box shows what has been TYPED, which trails the applied query by the filter debounce. Rendering the
    /// applied one would hand the next keystroke the page's older text, and the caret goes with it.
    /// </remarks>
    [Fact]
    public void TheSearchBoxShowsWhatWasTypedAndNotWhatHasBeenApplied()
    {
        var cut = Panel(state: FilterState.Default with { Query = "ab" }, typedQuery: "abcd");

        Assert.Equal("abcd", cut.Find("#q").GetAttribute("value"));
    }

    [Fact]
    public void EveryKeystrokeIsRaisedWithTheWholeText()
    {
        var cut = Panel();

        cut.Find("#q").Input("a");
        cut.Find("#q").Input("ab");

        Assert.Equal(new[] { "a", "ab" }, typed);
        Assert.Empty(raised);   // typing is not a facet change: the page debounces it
    }

    // ================================================================ confidence

    [Fact]
    public void ConfidenceIsOneRadioGroupWithTheThreeChoicesInOrder()
    {
        var group = Group(Panel(), "Match confidence");

        Assert.Equal(new[] { "All titles", "Needs review", "Not matched" }, Labels(group));

        var radios = group.QuerySelectorAll("input").ToList();
        Assert.All(radios, r => Assert.Equal("radio", r.GetAttribute("type")));
        Assert.Single(radios.Select(r => r.GetAttribute("name")).Distinct());
    }

    [Theory]
    [InlineData(null, "All titles")]
    [InlineData(Confidence.Uncertain, "Needs review")]
    [InlineData(Confidence.Unmatched, "Not matched")]
    public void ExactlyTheChosenBandIsChecked(Confidence? band, string expected)
    {
        var group = Group(Panel(FilterState.Default with { Band = band }), "Match confidence");

        var checkedLabels = group.QuerySelectorAll("input")
            .Where(r => r.HasAttribute("checked")).Select(r => r.ParentElement!.TextContent.Trim());

        Assert.Equal(new[] { expected }, checkedLabels);
    }

    /// <remarks>
    /// One concept, one label. The tile's badge, the build summary and this radio all name the same band, and a
    /// visitor who reads "Needs review" on a tile and is offered "Uncertain matches" in the filter has to guess that
    /// they are one thing; a voice-control user cannot say the word they saw. The words are
    /// <c>ConfidenceBand.BadgeFor</c>'s, whose remarks say why "Uncertain" is not among them, and the radio for a
    /// band must read exactly what a tile of that band is badged with.
    /// </remarks>
    [Theory]
    [InlineData(Confidence.Uncertain)]
    [InlineData(Confidence.Unmatched)]
    public void EachBandsRadioSaysWhatTheTileBadgeForThatBandSays(Confidence band)
    {
        var group = Group(Panel(FilterState.Default with { Band = band }), "Match confidence");

        var chosen = group.QuerySelectorAll("input")
            .Single(r => r.HasAttribute("checked")).ParentElement!.TextContent.Trim();

        Assert.Equal(ConfidenceBand.BadgeFor(band), chosen);
    }

    [Fact]
    public void ChoosingABandRaisesTheStateWithThatBand()
    {
        var cut = Panel();

        cut.FindAll("input[name=conf]")[2].Change(true);
        cut.FindAll("input[name=conf]")[1].Change(true);
        cut.FindAll("input[name=conf]")[0].Change(true);

        Assert.Equal(new Confidence?[] { Confidence.Unmatched, Confidence.Uncertain, null },
                     raised.Select(s => s.Band));
    }

    // ================================================================ genre

    [Fact]
    public void GenreIsACheckboxGroupNamedByTheMetasNamesAndNeverByTheirIds()
    {
        var group = Group(Panel(), "Genre");

        Assert.Equal(new[] { "Action", "Comedy", "Drama" }, Labels(group));
        Assert.All(group.QuerySelectorAll("input"), c => Assert.Equal("checkbox", c.GetAttribute("type")));
        Assert.DoesNotMatch(@"\b(28|35|18)\b", group.TextContent);
    }

    /// <remarks>
    /// R-C's empty-map case. With no names there is no genre control at all: not a bare id, not an empty
    /// fieldset with a dangling legend, and not an error -- and the other facets are untouched.
    /// </remarks>
    [Fact]
    public void WithNoGenreNamesThereIsNoGenreFieldsetAtAllAndTheRestStillRender()
    {
        var cut = Panel(genres: []);

        Assert.DoesNotContain(cut.FindAll("legend"), l => l.TextContent.Trim() == "Genre");
        Assert.Equal(new[] { "Match confidence", "Decade" },
                     cut.FindAll("fieldset").Select(f => f.QuerySelector("legend")!.TextContent.Trim()));
        Assert.All(cut.FindAll("fieldset"), f => Assert.NotEmpty(f.QuerySelectorAll("input")));
        Assert.NotNull(cut.Find("#q"));
        Assert.NotNull(cut.Find("#sort"));
    }

    [Fact]
    public void OnlyTheChosenGenresAreChecked()
    {
        var group = Group(Panel(FilterState.Default.WithGenre(35, true).WithGenre(18, true)), "Genre");

        var checkedLabels = group.QuerySelectorAll("input")
            .Where(c => c.HasAttribute("checked")).Select(c => c.ParentElement!.TextContent.Trim());

        Assert.Equal(new[] { "Comedy", "Drama" }, checkedLabels);
    }

    [Fact]
    public void TickingAndUntickingAGenreRaisesTheStateWithAndWithoutIt()
    {
        var cut = Panel(FilterState.Default.WithGenre(18, true));

        cut.FindAll("fieldset").Single(f => f.QuerySelector("legend")!.TextContent == "Genre")
            .QuerySelectorAll("input")[1].Change(true);   // Comedy
        Assert.Equal(new[] { 18, 35 }, raised[^1].Genres);

        cut.FindAll("fieldset").Single(f => f.QuerySelector("legend")!.TextContent == "Genre")
            .QuerySelectorAll("input")[2].Change(false);  // Drama, which was on
        Assert.Empty(raised[^1].Genres);
    }

    // ================================================================ decade

    [Fact]
    public void EachDecadeHasACheckboxLabelledWithItsYearsAndNoGroupSeparator()
    {
        var group = Group(Panel(), "Decade");

        Assert.Equal(new[] { "2000s", "1990s", "1980s", "Year unknown" }, Labels(group));
    }

    [Fact]
    public void YearUnknownIsOnlyOfferedWhenAFilmHasNoYear()
    {
        Assert.DoesNotContain("Year unknown", Labels(Group(Panel(unknownYear: false), "Decade")));
    }

    [Fact]
    public void WithNothingToChooseThereIsNoDecadeFieldsetEither()
    {
        var cut = Panel(decades: [], unknownYear: false);

        Assert.DoesNotContain(cut.FindAll("legend"), l => l.TextContent.Trim() == "Decade");
    }

    [Fact]
    public void ADecadeAndYearUnknownRaiseTheirOwnChoices()
    {
        var cut = Panel();

        cut.FindAll("fieldset").Single(f => f.QuerySelector("legend")!.TextContent == "Decade")
            .QuerySelectorAll("input")[1].Change(true);                  // 1990s
        Assert.Equal(new[] { 1990 }, raised[^1].Decades);
        Assert.False(raised[^1].YearUnknown);

        cut.FindAll("fieldset").Single(f => f.QuerySelector("legend")!.TextContent == "Decade")
            .QuerySelectorAll("input")[3].Change(true);                  // Year unknown
        Assert.True(raised[^1].YearUnknown);
    }

    // ================================================================ sort

    [Fact]
    public void SortIsASelectWithAVisibleLabelAndFourOrders()
    {
        var cut = Panel();

        Assert.Equal("Sort by", cut.Find("label[for=sort]").TextContent.Trim());
        Assert.Equal("Sort by", MarkupRules.AccessibleName(Root(cut).QuerySelector("#sort")!));
        Assert.False(cut.Find("#sort").HasAttribute("multiple"));

        // "Your rating" and not "Rating": the catalogue carries TMDB's vote as well, and the two are
        // different numbers about the same film. The order is the order they are offered in, which puts
        // the owner's own last because it is the one that only means something once he has scored things.
        var options = cut.FindAll("#sort option").Select(o => (o.GetAttribute("value")!, o.TextContent.Trim()));
        Assert.Equal(
            new[]
            {
                ("title", "Title"),
                ("year", "Year, newest first"),
                ("runtime", "Runtime, longest first"),
                ("rating", "Your rating, highest first"),
            },
            options);
    }

    [Theory]
    [InlineData(SortOrder.Title, "title")]
    [InlineData(SortOrder.Year, "year")]
    [InlineData(SortOrder.Runtime, "runtime")]
    [InlineData(SortOrder.Rating, "rating")]
    public void TheSelectShowsTheSortInForce(SortOrder sort, string selected)
    {
        var cut = Panel(FilterState.Default with { Sort = sort });

        Assert.Equal(selected, cut.Find("#sort").GetAttribute("value") ?? cut.FindAll("#sort option")
            .Single(o => o.HasAttribute("selected")).GetAttribute("value"));
    }

    [Fact]
    public void ChoosingASortRaisesTheStateWithThatSort()
    {
        var cut = Panel();

        cut.Find("#sort").Change("runtime");
        cut.Find("#sort").Change("year");

        Assert.Equal(new[] { SortOrder.Runtime, SortOrder.Year }, raised.Select(s => s.Sort));
    }

    // ================================================================ what the panel must not contain

    /// <remarks>
    /// R-A, as a contract on the rendered markup. Every control is native. Nothing here is a button wearing a
    /// pressed state, a multiple select or a slider (a two-handle slider fails SC 2.5.7 Dragging Movements, new
    /// in WCAG 2.2), and nothing speaks: the count goes through the announcer, once.
    /// </remarks>
    [Fact]
    public void EveryControlIsNativeAndThePanelDeclaresNoLiveRegion()
    {
        var cut = Panel();

        Assert.Empty(cut.FindAll("[aria-pressed]"));
        Assert.Empty(cut.FindAll("select[multiple]"));
        Assert.Empty(cut.FindAll("input[type=range]"));
        Assert.Empty(cut.FindAll("[role=button]"));
        Assert.Empty(cut.FindAll("button"));
        Assert.Empty(cut.FindAll("[aria-live], [role=status], [role=alert], [role=log]"));
    }

    [Fact]
    public void EveryControlHasAnAccessibleNameAndNoneNestsAnother()
    {
        var root = Root(Panel());

        var controls = MarkupRules.InteractiveElements(root);

        // T1: the panel offers a search box, three radios, three genres, four decade boxes, a select,
        // the two disclosure summaries -- which are focusable and must be named like any other control --
        // and the owner's "Favourites only" checkbox. The LIST picker is not here: this panel is rendered
        // with no lists, which is what the owner sees until he makes one, and the control is not drawn at
        // all until there is something to pick. ThePanelWithListsIsStill... covers the other case.
        Assert.Equal(1 + 3 + 3 + 4 + 1 + 2 + 1, controls.Count);
        Assert.Empty(MarkupRules.EveryInteractiveElementHasAnAccessibleName(root));
        Assert.Empty(MarkupRules.NoFocusableWidgetIsNestedInsideAnother(root));
        Assert.Empty(MarkupRules.EveryIdReferenceResolves(root));
        Assert.Equal(2, MarkupRules.FailableIdReferences(root).Count);   // label[for=q] and label[for=sort]
    }

    [Fact]
    public void EveryFieldsetHasALegend()
    {
        var cut = Panel();

        Assert.All(cut.FindAll("fieldset"), f => Assert.NotNull(f.QuerySelector(":scope > legend")));
        Assert.Equal(3, cut.FindAll("fieldset").Count);
    }

    // ================================================================ focus

    [Fact]
    public async Task FocusFirstAsyncFocusesTheSearchBox()
    {
        var cut = Panel();

        await cut.InvokeAsync(() => cut.Instance.FocusFirstAsync());

        JSInterop.VerifyFocusAsyncInvoke();
    }

    [Fact]
    public async Task ABrokenFocusCallIsSwallowedBecauseAnEscapeWouldRevealTheErrorBar()
    {
        JSInterop.SetupVoid("Blazor._internal.domWrapper.focus", _ => true)
            .SetException(new Microsoft.JSInterop.JSException("the element has gone"));
        var cut = Panel();

        await cut.InvokeAsync(() => cut.Instance.FocusFirstAsync());   // does not throw
    }

    // ================================================================ the keyboard cost of the panel

    private static IReadOnlyList<GenreOption> TmdbGenres =>
        Enumerable.Range(1, 19).Select(n => new GenreOption(n, "Genre " + n)).ToArray();

    private static readonly int[] TenDecades = [2020, 2010, 2000, 1990, 1980, 1970, 1960, 1950, 1940, 1930];

    /// <remarks>
    /// The real library's panel: all 19 of TMDB's genres and 10 decades, nothing selected. It was 33 stops ahead
    /// of the pager (the search box, one for the confidence radio group, 19 genres, 10 decades, Year unknown and
    /// the sort) and is 6 now: those same three, one summary per closed group, and the owner's own
    /// "Favourites only" box -- which is a facet that costs ONE stop however much he has starred, where
    /// a page of his favourites would have cost a whole second wall. TabWalk.Presses (50) is derived
    /// from the CEILING of 44 stops and is left alone, because the ceiling is still the right bound for a walk
    /// that has opened every group; the real figure in the gate catalogue is now far under it.
    /// </remarks>
    [Fact]
    public void TheRealLibrarysPanelCostsSixTabStopsWithNothingSelected()
    {
        var cut = Panel(genres: TmdbGenres, decades: TenDecades);

        // search + confidence + Favourites only + one summary per closed group + sort
        Assert.Equal(1 + 1 + 1 + 1 + 1 + 1, TabStops.Count(Root(cut)));
    }

    [Fact]
    public void ASelectionOpensItsGroupAndOnlyItsGroupAndTheStopsAreTheOpenGroupsControls()
    {
        var cut = Panel(state: FilterState.Default with { Genres = [28] }, genres: TmdbGenres, decades: TenDecades);

        // search + confidence + Favourites only + (the open genre group's summary and its 19 boxes)
        // + the closed decade group's summary + sort
        Assert.Equal(1 + 1 + 1 + (1 + 19) + 1 + 1, TabStops.Count(Root(cut)));
    }

    // ================================================================ the disclosure

    private static IElement Details(IRenderedComponent<FacetPanel> cut, string name) =>
        cut.FindAll("details").Single(d => d.QuerySelector(":scope > summary")!.TextContent.Trim().StartsWith(name));

    [Fact]
    public void GenreAndDecadeAreEachADetailsWithASummaryAndTheConfidenceRadiosAreNot()
    {
        var cut = Panel();

        Assert.Equal(2, cut.FindAll("details").Count);
        Assert.Equal(new[] { "Genre", "Decade" },
                     cut.FindAll("details > summary").Select(s => s.TextContent.Trim()));
        Assert.Empty(cut.FindAll("details input[type=radio]"));
        Assert.Equal(3, cut.FindAll("input[type=radio]").Count);
    }

    /// <remarks>A summary is natively focusable and operable. Adding any of these would only be able to break it.</remarks>
    [Fact]
    public void ASummaryCarriesNoRoleNoTabindexAndNoHandler()
    {
        var cut = Panel();

        Assert.NotEmpty(cut.FindAll("summary"));
        Assert.All(cut.FindAll("summary"), s =>
            Assert.DoesNotContain(s.Attributes, a => a.Name is "role" or "tabindex"
                || a.Name.StartsWith("on", StringComparison.Ordinal)
                || a.Name.StartsWith("blazor:on", StringComparison.Ordinal)));
    }

    [Theory]
    [InlineData(0, "Genre")]
    [InlineData(1, "Genre (1)")]
    [InlineData(3, "Genre (3)")]
    public void TheGenreSummaryNamesTheGroupAndAddsTheCountOnlyWhenThereIsOne(int selected, string expected)
    {
        var cut = Panel(state: FilterState.Default with { Genres = Genres.Take(selected).Select(g => g.Id).ToList() });

        Assert.Equal(expected, Details(cut, "Genre").QuerySelector(":scope > summary")!.TextContent.Trim());
    }

    [Fact]
    public void TheDecadeCountIncludesYearUnknownBecauseThatBoxIsInTheSameGroup()
    {
        var cut = Panel(state: FilterState.Default with { Decades = [1990, 2000], YearUnknown = true });

        Assert.Equal("Decade (3)", Details(cut, "Decade").QuerySelector(":scope > summary")!.TextContent.Trim());
    }

    [Fact]
    public void AGroupStartsOpenIfAndOnlyIfItHoldsASelection()
    {
        var none = Panel();
        Assert.All(none.FindAll("details"), d => Assert.False(d.HasAttribute("open")));

        var genre = Panel(state: FilterState.Default with { Genres = [28] });
        Assert.True(Details(genre, "Genre").HasAttribute("open"));
        Assert.False(Details(genre, "Decade").HasAttribute("open"));

        var unknown = Panel(state: FilterState.Default with { YearUnknown = true });
        Assert.False(Details(unknown, "Genre").HasAttribute("open"));
        Assert.True(Details(unknown, "Decade").HasAttribute("open"));
    }

    /// <remarks>
    /// Unticking the last box must not close the group the visitor is standing in: focus on a closed-away control
    /// falls to the body. So open is a latch that selection sets and nothing in the panel clears.
    /// </remarks>
    [Fact]
    public void ClearingTheLastSelectionDoesNotCloseTheGroupAndALateSelectionOpensIt()
    {
        var cut = Panel(state: FilterState.Default with { Genres = [28] });
        cut.Render(p => p.Add(x => x.State, FilterState.Default));
        Assert.True(Details(cut, "Genre").HasAttribute("open"));
        Assert.False(Details(cut, "Decade").HasAttribute("open"));

        cut.Render(p => p.Add(x => x.State, FilterState.Default with { Decades = [1990] }));
        Assert.True(Details(cut, "Decade").HasAttribute("open"));
    }

    [Fact]
    public void TheGroupStillHasItsFieldsetAndAnAccessibleLegendInsideTheDisclosure()
    {
        var cut = Panel();

        foreach (var name in new[] { "Genre", "Decade" })
        {
            var legend = Details(cut, name).QuerySelector(":scope > fieldset > legend")!;
            Assert.Equal(name, legend.TextContent.Trim());
            Assert.Contains("visually-hidden", legend.ClassName);
        }
    }
    // ================================================================ the owner's own two facets

    /// <remarks>
    /// The house pattern for a checkable: a WRAPPING label with no id and no for=, so the label itself is
    /// the target and there is no id reference to break. No fieldset either -- a group of one is not a
    /// group, and a legend would be a second reading of the words the label already carries.
    /// </remarks>
    [Fact]
    public void FavouritesOnlyIsAWrappedCheckboxWithNoIdAndNoFieldset()
    {
        var cut = Panel();

        var label = cut.Find("label.facet-fav");
        var box = label.QuerySelector("input[type=checkbox]");

        Assert.NotNull(box);
        Assert.Equal("Favourites only", label.TextContent.Trim());
        Assert.False(box.HasAttribute("id"));
        Assert.False(label.HasAttribute("for"));
        Assert.Equal("Favourites only", MarkupRules.AccessibleName(Root(cut).QuerySelector("input[type=checkbox]")!));
        Assert.Null(label.Closest("fieldset"));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void TheCheckboxShowsWhetherTheFacetIsInForce(bool on)
    {
        var cut = Panel(state: FilterState.Default with { FavouritesOnly = on });

        Assert.Equal(on, ((AngleSharp.Html.Dom.IHtmlInputElement)cut.Find("label.facet-fav input")).IsChecked);
    }

    [Fact]
    public async Task TickingFavouritesOnlyRaisesTheStateWithItOnAndNothingElseChanged()
    {
        var cut = Panel(state: FilterState.Default.WithGenre(18, true));

        await cut.Find("label.facet-fav input").ChangeAsync(new ChangeEventArgs { Value = true });

        var next = Assert.Single(raised);
        Assert.True(next.FavouritesOnly);
        Assert.Equal(new[] { 18 }, next.Genres);
    }

    [Fact]
    public async Task UntickingItRaisesTheStateWithItOff()
    {
        var cut = Panel(state: FilterState.Default with { FavouritesOnly = true });

        await cut.Find("label.facet-fav input").ChangeAsync(new ChangeEventArgs { Value = false });

        Assert.False(Assert.Single(raised).FavouritesOnly);
    }

    // ================================================================ the list picker

    /// <remarks>
    /// <b>Not drawn at all until there is a list to pick.</b> A select holding nothing but "Any list" is a
    /// control whose every use is a no-op, and the Lists page is where lists come from -- so the owner who
    /// has made none meets one control here instead of two, and the one he meets does something.
    /// </remarks>
    [Fact]
    public void TheListPickerIsAbsentWhenThisBrowserHoldsNoList()
    {
        var cut = Panel();

        Assert.Empty(cut.FindAll("#list"));
        Assert.Empty(cut.FindAll(".facet-list"));
        Assert.NotEmpty(cut.FindAll("label.facet-fav"));   // and the star is still there
    }

    /// <remarks>
    /// A select AND NOT a second group of checkboxes, because a title can be in several lists but the wall
    /// shows ONE at a time: two ticked lists would have to mean either union or intersection, and neither
    /// is guessable from two checkboxes. "Any list" is FIRST and is the no-list state -- never an empty
    /// option, which a screen reader reads as a list with no name.
    /// </remarks>
    [Fact]
    public void TheListPickerIsASelectWithAVisibleLabelAndAnyListFirst()
    {
        var cut = Panel(lists: TwoLists);

        Assert.Equal("List", cut.Find("label[for=list]").TextContent.Trim());
        Assert.Equal("List", MarkupRules.AccessibleName(Root(cut).QuerySelector("#list")!));
        Assert.Equal(
            new[] { ("any", "Any list"), ("L1", "Rewatch"), ("L2", "Sunday night") },
            cut.FindAll("#list option").Select(o => (o.GetAttribute("value")!, o.TextContent.Trim())));
    }

    [Theory]
    [InlineData(null, "any")]
    [InlineData("L1", "L1")]
    [InlineData("L2", "L2")]
    public void TheSelectShowsTheListInForce(string? listId, string expected)
    {
        var cut = Panel(state: FilterState.Default with { ListId = listId }, lists: TwoLists);

        Assert.Equal(expected, cut.Find("#list").GetAttribute("value"));
    }

    [Fact]
    public async Task ChoosingAListRaisesTheStateWithThatId()
    {
        var cut = Panel(lists: TwoLists);

        await cut.Find("#list").ChangeAsync(new ChangeEventArgs { Value = "L2" });

        Assert.Equal("L2", Assert.Single(raised).ListId);
    }

    /// <remarks>
    /// "Any list" is the one value that means NO list, and it has to arrive as null rather than as the
    /// string "any": a state carrying ListId "any" would write <c>?list=any</c> and filter the wall down
    /// to a list nobody has.
    /// </remarks>
    [Fact]
    public async Task ChoosingAnyListRaisesTheStateWithNoListAtAll()
    {
        var cut = Panel(state: FilterState.Default with { ListId = "L1" }, lists: TwoLists);

        await cut.Find("#list").ChangeAsync(new ChangeEventArgs { Value = FacetPanel.AnyListValue });

        Assert.Null(Assert.Single(raised).ListId);
    }

    /// <remarks>The star is untouched by a list choice, as every facet is by every other.</remarks>
    [Fact]
    public async Task ChoosingAListLeavesTheStarAlone()
    {
        var cut = Panel(state: FilterState.Default with { FavouritesOnly = true }, lists: TwoLists);

        await cut.Find("#list").ChangeAsync(new ChangeEventArgs { Value = "L1" });

        Assert.True(Assert.Single(raised).FavouritesOnly);
    }

    // ================================================================ the panel the series wall draws

    /// <remarks>
    /// <b>ONE component for both walls, and this is the half the series wall shows.</b> shows.json carries
    /// no director to search and no match confidence a tile displays, and the wall has ruled out a sort --
    /// so the three controls that are about the catalogue are gone and the two that are about HIM remain.
    /// A second component would be the place where "Favourites only" quietly differed between the walls,
    /// which is SC 3.2.4 Consistent Identification failing where a reader would certainly meet it.
    /// </remarks>
    [Fact]
    public void WithoutTheCatalogueFacetsTheSearchTheBandsAndTheSortAreGoneAndHisTwoRemain()
    {
        var cut = Panel(lists: TwoLists, catalogueFacets: false);

        Assert.Empty(cut.FindAll("#q"));
        Assert.Empty(cut.FindAll("input[type=search]"));
        Assert.Empty(cut.FindAll("input[type=radio]"));
        Assert.Empty(cut.FindAll("#sort"));
        Assert.Empty(cut.FindAll("details"));
        Assert.Empty(cut.FindAll("fieldset"));

        Assert.NotEmpty(cut.FindAll("label.facet-fav"));
        Assert.NotEmpty(cut.FindAll("#list"));

        // The search LANDMARK stays, and it is the panel rather than the text box: a reader who jumps to
        // it lands on the controls that filter this page, which on this wall are the two that are left.
        Assert.NotNull(cut.Find("search.facets"));
    }

    /// <remarks>
    /// <b>One parameter turns off ALL of the catalogue's facets and not three of the five.</b> A genre and
    /// a decade are catalogue facets too, and this wall's <c>CatalogFilter.ApplyToShows</c> ignores both --
    /// so a caller who handed this panel a genre list would otherwise have grown a group of checkboxes on
    /// the series wall whose every box was a control that did nothing. shows.json carries no genre, so the
    /// wall passes none today; this is the rule that keeps that from being the only thing stopping it.
    /// </remarks>
    [Fact]
    public void TheCatalogueFacetsStayOffEvenWhenTheCallerHandsThePanelGenresAndDecades()
    {
        var cut = Panel(genres: TmdbGenres, decades: TenDecades, unknownYear: true, catalogueFacets: false);

        Assert.Empty(cut.FindAll("details"));
        Assert.Empty(cut.FindAll("input[type=checkbox]:not(.facet-fav input)"));
        Assert.Equal(1, TabStops.Count(Root(cut)));
    }

    /// <remarks>
    /// The names are the SAME names, read from the same component: this is what "identical rather than
    /// similar" means, and it is asserted over the two walls' renderings side by side.
    /// </remarks>
    [Fact]
    public void HisTwoFacetsAreNamedTheSameOnBothWalls()
    {
        var films = Root(Panel(lists: TwoLists));
        var series = Root(Panel(lists: TwoLists, catalogueFacets: false));

        foreach (var selector in new[] { "label.facet-fav input", "#list" })
        {
            Assert.Equal(
                MarkupRules.AccessibleName(films.QuerySelector(selector)!),
                MarkupRules.AccessibleName(series.QuerySelector(selector)!));
        }
    }

    /// <remarks>
    /// Two stops, and that is the whole keyboard cost of the series wall's filters. It was none.
    /// </remarks>
    [Fact]
    public void TheSeriesWallsPanelCostsOneTabStopWithNoListAndTwoWithOne()
    {
        Assert.Equal(1, TabStops.Count(Root(Panel(catalogueFacets: false))));
        Assert.Equal(1 + 1, TabStops.Count(Root(Panel(lists: TwoLists, catalogueFacets: false))));
    }

    [Fact]
    public void EveryControlOnTheSeriesWallsPanelHasAnAccessibleNameAndNoneNestsAnother()
    {
        var root = Root(Panel(lists: TwoLists, catalogueFacets: false));

        Assert.Equal(2, MarkupRules.InteractiveElements(root).Count);
        Assert.Empty(MarkupRules.EveryInteractiveElementHasAnAccessibleName(root));
        Assert.Empty(MarkupRules.NoFocusableWidgetIsNestedInsideAnother(root));
        Assert.Empty(MarkupRules.EveryIdReferenceResolves(root));
        Assert.Single(MarkupRules.FailableIdReferences(root));   // label[for=list], the only one left
    }

    /// <remarks>
    /// And with the list picker on the FILMS wall the id references are three, which is what says the
    /// select is reached by a visible <c>label for</c> like the search box and the sort rather than by an
    /// aria-label nobody can see.
    /// </remarks>
    [Fact]
    public void TheFilmsWallsPanelWithAListHasOneMoreControlAndOneMoreIdReference()
    {
        var root = Root(Panel(lists: TwoLists));

        Assert.Equal(1 + 3 + 3 + 4 + 1 + 2 + 1 + 1, MarkupRules.InteractiveElements(root).Count);
        Assert.Empty(MarkupRules.EveryInteractiveElementHasAnAccessibleName(root));
        Assert.Empty(MarkupRules.NoFocusableWidgetIsNestedInsideAnother(root));
        Assert.Empty(MarkupRules.EveryIdReferenceResolves(root));
        Assert.Equal(3, MarkupRules.FailableIdReferences(root).Count);   // label[for] on q, list and sort
    }

    // ================================================================ which control focus lands on

    /// <remarks>
    /// <b>The target has to be a control that is ALWAYS there</b>, because the caller is "Clear all
    /// filters" -- a button removed by the very action it performs, after which focus is on a removed node
    /// and the next Tab restarts above the skip link. On the films wall that control is the search box; on
    /// a wall with no search box it is the checkbox, and a default <c>ElementReference</c> would throw
    /// rather than fail quietly.
    /// </remarks>
    [Fact]
    public async Task FocusFirstAsyncTakesTheSearchBoxOnTheFilmsWallAndTheCheckboxOnTheSeriesWall()
    {
        foreach (var (catalogueFacets, selector) in
                 new[] { (true, "#q"), (false, "label.facet-fav input") })
        {
            using var context = new BunitContext();
            context.JSInterop.Mode = JSRuntimeMode.Loose;

            var cut = context.Render<FacetPanel>(p => p
                .Add(x => x.State, FilterState.Default)
                .Add(x => x.TypedQuery, "")
                .Add(x => x.Genres, Genres)
                .Add(x => x.Decades, [2000])
                .Add(x => x.HasUnknownYear, true)
                .Add(x => x.Lists, TwoLists)
                .Add(x => x.CatalogueFacets, catalogueFacets));

            var expected = cut.Find(selector).GetAttribute("blazor:elementreference");
            Assert.False(string.IsNullOrEmpty(expected), $"{selector} carries no element reference to compare.");

            await cut.InvokeAsync(() => cut.Instance.FocusFirstAsync());

            var focus = context.JSInterop.VerifyFocusAsyncInvoke();
            Assert.Equal(expected, ((ElementReference)focus.Arguments[0]!).Id);
        }
    }
}
