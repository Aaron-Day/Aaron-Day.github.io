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

    public FacetPanelTests()
    {
        JSInterop.Mode = JSRuntimeMode.Loose;
        this.AddLocalOnlyFields();
    }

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
    /// <param name="searchLabel">Left null to exercise the component's own default, which is the movies wall's.</param>
    /// <param name="runtimeSortLabel">The same, and the same reason.</param>
    private IRenderedComponent<FacetPanel> Panel(
        FilterState? state = null, string typedQuery = "", IReadOnlyList<GenreOption>? genres = null,
        IReadOnlyList<int>? decades = null, bool unknownYear = true,
        IReadOnlyList<TitleList>? lists = null, string? searchLabel = null,
        string? runtimeSortLabel = null, IReadOnlyList<string>? ratings = null,
        bool hasNoRating = false, string? ratingSortLabel = null) =>
        Render<FacetPanel>(p =>
        {
            p.Add(x => x.State, state ?? Films)
             .Add(x => x.TypedQuery, typedQuery)
             .Add(x => x.Genres, genres ?? Genres)
             .Add(x => x.Decades, decades ?? [2000, 1990, 1980])
             .Add(x => x.HasUnknownYear, unknownYear)
             .Add(x => x.Ratings, ratings ?? [])
             .Add(x => x.HasNoRating, hasNoRating)
             .Add(x => x.Lists, lists ?? [])
             .Add(x => x.QueryInput, (string text) => typed.Add(text))
             .Add(x => x.StateChanged, (FilterState next) => raised.Add(next));

            if (searchLabel is not null) p.Add(x => x.SearchLabel, searchLabel);
            if (runtimeSortLabel is not null) p.Add(x => x.RuntimeSortLabel, runtimeSortLabel);
            if (ratingSortLabel is not null) p.Add(x => x.RatingSortLabel, ratingSortLabel);
        });

    /// <summary>The movies wall with nothing chosen, as Movies.razor states it.</summary>
    private static readonly FilterState Films =
        FilterState.Unfiltered(SortOrder.Franchise, offersFranchiseOrder: true);

    /// <summary>The series wall with nothing chosen, as Tv.razor states it.</summary>
    private static readonly FilterState Series =
        FilterState.Unfiltered(SortOrder.Title, offersFranchiseOrder: false);

    /// <summary>
    /// The panel AS THE SERIES WALL HANDS IT OVER: no genres, no franchise order, and the words that wall
    /// has to change.
    /// </summary>
    /// <remarks>
    /// The strings are Tv.razor's, spelled again here on purpose. A helper that read them from the page
    /// would pass whatever the page said, including a page that had stopped passing them at all.
    /// </remarks>
    private IRenderedComponent<FacetPanel> SeriesPanel(
        IReadOnlyList<TitleList>? lists = null, IReadOnlyList<string>? ratings = null) =>
        Panel(state: Series, genres: [], lists: lists, searchLabel: "Search series",
              runtimeSortLabel: "Episodes, most first", ratings: ratings,
              ratingSortLabel: "Your rating, highest first");

    private static IElement Root(IRenderedComponent<FacetPanel> cut) => MarkupRules.Parse(cut.Markup);

    private static IElement Group(IRenderedComponent<FacetPanel> cut, string legend) =>
        cut.FindAll("fieldset").Single(f => f.QuerySelector("legend")!.TextContent.Trim() == legend);

    private static string[] Labels(IElement group) =>
        group.QuerySelectorAll("label").Select(l => l.TextContent.Trim()).ToArray();

    // ================================================================ the search box

    [Fact]
    public void TheSearchBoxIsALabeledSearchInputInsideTheSearchLandmark()
    {
        var cut = Panel();

        var input = cut.Find("search input#q");
        Assert.Equal("search", input.GetAttribute("type"));
        Assert.Equal("search", input.GetAttribute("enterkeyhint"));
        Assert.Equal("Search movies and directors", cut.Find("label[for=q]").TextContent.Trim());
        Assert.Equal("Search movies and directors", MarkupRules.AccessibleName(Root(cut).QuerySelector("#q")!));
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
        var cut = Panel(state: Films with { Query = "ab" }, typedQuery: "abcd");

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
        var group = Group(Panel(Films with { Band = band }), "Match confidence");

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
        var group = Group(Panel(Films with { Band = band }), "Match confidence");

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

    /// <remarks>The same panel as the deployed site has it: the group goes whole, legend and all.</remarks>
    [Fact]
    public void OnTheDeployedSiteThereIsNoConfidenceFieldsetAtAll()
    {
        this.AddLocalOnlyFields(shown: false);

        var cut = Panel(genres: []);

        Assert.Equal(new[] { "Decade" },
                     cut.FindAll("fieldset").Select(f => f.QuerySelector("legend")!.TextContent.Trim()));
        Assert.Empty(cut.FindAll("input[name=conf]"));
        Assert.All(cut.FindAll("fieldset"), f => Assert.NotEmpty(f.QuerySelectorAll("input")));
        Assert.NotNull(cut.Find("#q"));
        Assert.NotNull(cut.Find("#sort"));
    }

    [Fact]
    public void OnlyTheChosenGenresAreChecked()
    {
        var group = Group(Panel(Films.WithGenre(35, true).WithGenre(18, true)), "Genre");

        var checkedLabels = group.QuerySelectorAll("input")
            .Where(c => c.HasAttribute("checked")).Select(c => c.ParentElement!.TextContent.Trim());

        Assert.Equal(new[] { "Comedy", "Drama" }, checkedLabels);
    }

    [Fact]
    public void TickingAndUntickingAGenreRaisesTheStateWithAndWithoutIt()
    {
        var cut = Panel(Films.WithGenre(18, true));

        cut.FindAll("fieldset").Single(f => f.QuerySelector("legend")!.TextContent == "Genre")
            .QuerySelectorAll("input")[1].Change(true);   // Comedy
        Assert.Equal(new[] { 18, 35 }, raised[^1].Genres);

        cut.FindAll("fieldset").Single(f => f.QuerySelector("legend")!.TextContent == "Genre")
            .QuerySelectorAll("input")[2].Change(false);  // Drama, which was on
        Assert.Empty(raised[^1].Genres);
    }

    // ================================================================ decade

    [Fact]
    public void EachDecadeHasACheckboxLabeledWithItsYearsAndNoGroupSeparator()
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
    public void SortIsASelectWithAVisibleLabelAndTheFilmsWallsFiveOrders()
    {
        var cut = Panel();

        Assert.Equal("Sort by", cut.Find("label[for=sort]").TextContent.Trim());
        Assert.Equal("Sort by", MarkupRules.AccessibleName(Root(cut).QuerySelector("#sort")!));
        Assert.False(cut.Find("#sort").HasAttribute("multiple"));

        // The movies wall's words, in the order they are offered: its own default first.
        var options = cut.FindAll("#sort option").Select(o => (o.GetAttribute("value")!, o.TextContent.Trim()));
        Assert.Equal(
            new[]
            {
                ("franchise", "Franchise, then release date"),
                ("title", "Title"),
                ("year", "Year, newest first"),
                ("runtime", "Runtime, longest first"),
                ("rating", "Rating, highest first"),
            },
            options);
    }

    /// <remarks>
    /// <b>"Your rating" IS HIS OWN SCORE'S NAME, and the movies wall's option may not borrow it.</b> The
    /// rating control's legend uses the phrase for that one quantity, and the content rating group is
    /// named around it. The series wall's option keeps it.
    /// </remarks>
    [Fact]
    public void TheFilmsWallsRatingOrderIsNotCalledYourRating()
    {
        var option = Panel().Find("#sort option[value=rating]").TextContent.Trim();

        Assert.False(
            option.Contains("Your rating", StringComparison.OrdinalIgnoreCase),
            $"The movies wall's sort option reads \"{option}\", which collides with \"Your rating\": " +
            "that phrase names the owner's own score and nothing else.");
    }

    /// <remarks>
    /// <b>The option follows the wall's own statement and not its default order.</b> A movies wall that
    /// opened in title order would still offer it.
    /// </remarks>
    [Theory]
    [InlineData(SortOrder.Title, true)]
    [InlineData(SortOrder.Franchise, true)]
    [InlineData(SortOrder.Title, false)]
    public void TheFranchiseOrderIsOfferedWhereTheWallSaysSoWhateverItsDefault(SortOrder wall, bool offers)
    {
        var cut = Panel(FilterState.Unfiltered(wall, offers));

        Assert.Equal(offers ? 1 : 0, cut.FindAll("#sort option[value=franchise]").Count);
    }

    [Theory]
    [InlineData(SortOrder.Franchise, "franchise")]
    [InlineData(SortOrder.Title, "title")]
    [InlineData(SortOrder.Year, "year")]
    [InlineData(SortOrder.Runtime, "runtime")]
    [InlineData(SortOrder.Rating, "rating")]
    public void TheSelectShowsTheSortInForce(SortOrder sort, string selected)
    {
        var cut = Panel(Films with { Sort = sort });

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
        // and the owner's "Favorites only" checkbox. The LIST picker is not here: this panel is rendered
        // with no lists, which is what the owner sees until he makes one, and the control is not drawn at
        // all until there is something to pick. ThePanelWithListsIsStill... covers the other case.
        Assert.Equal(1 + 3 + 3 + 4 + 1 + 2 + 1, controls.Count);
        Assert.Empty(MarkupRules.EveryInteractiveElementHasAnAccessibleName(root));
        Assert.Empty(MarkupRules.NoFocusableWidgetIsNestedInsideAnother(root));
        Assert.Empty(MarkupRules.EveryIdReferenceResolves(root));
        Assert.Equal(2, MarkupRules.FailableIdReferences(root).Count);   // label[for=q] and label[for=sort]
    }

    /// <remarks>Three fieldsets in a local build; two on the deployed site, which has no confidence group.</remarks>
    [Theory]
    [InlineData(true, 3)]
    [InlineData(false, 2)]
    public void EveryFieldsetHasALegend(bool shown, int fieldsets)
    {
        this.AddLocalOnlyFields(shown);

        var cut = Panel();

        Assert.All(cut.FindAll("fieldset"), f => Assert.NotNull(f.QuerySelector(":scope > legend")));
        Assert.Equal(fieldsets, cut.FindAll("fieldset").Count);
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
    /// "Favorites only" box -- which is a facet that costs ONE stop however much he has starred, where
    /// a page of his favorites would have cost a whole second wall. TabWalk.Presses (50) is derived
    /// from the CEILING of 44 stops and is left alone, because the ceiling is still the right bound for a walk
    /// that has opened every group; the real figure in the gate catalog is now far under it.
    /// </remarks>
    [Fact]
    public void TheRealLibrarysPanelCostsSixTabStopsWithNothingSelected()
    {
        var cut = Panel(genres: TmdbGenres, decades: TenDecades);

        // search + confidence + Favorites only + one summary per closed group + sort
        Assert.Equal(1 + 1 + 1 + 1 + 1 + 1, TabStops.Count(Root(cut)));
    }

    [Fact]
    public void ASelectionOpensItsGroupAndOnlyItsGroupAndTheStopsAreTheOpenGroupsControls()
    {
        var cut = Panel(state: Films with { Genres = [28] }, genres: TmdbGenres, decades: TenDecades);

        // search + confidence + Favorites only + (the open genre group's summary and its 19 boxes)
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
        var cut = Panel(state: Films with { Genres = Genres.Take(selected).Select(g => g.Id).ToList() });

        Assert.Equal(expected, Details(cut, "Genre").QuerySelector(":scope > summary")!.TextContent.Trim());
    }

    [Fact]
    public void TheDecadeCountIncludesYearUnknownBecauseThatBoxIsInTheSameGroup()
    {
        var cut = Panel(state: Films with { Decades = [1990, 2000], YearUnknown = true });

        Assert.Equal("Decade (3)", Details(cut, "Decade").QuerySelector(":scope > summary")!.TextContent.Trim());
    }

    [Fact]
    public void AGroupStartsOpenIfAndOnlyIfItHoldsASelection()
    {
        var none = Panel();
        Assert.All(none.FindAll("details"), d => Assert.False(d.HasAttribute("open")));

        var genre = Panel(state: Films with { Genres = [28] });
        Assert.True(Details(genre, "Genre").HasAttribute("open"));
        Assert.False(Details(genre, "Decade").HasAttribute("open"));

        var unknown = Panel(state: Films with { YearUnknown = true });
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
        var cut = Panel(state: Films with { Genres = [28] });
        cut.Render(p => p.Add(x => x.State, Films));
        Assert.True(Details(cut, "Genre").HasAttribute("open"));
        Assert.False(Details(cut, "Decade").HasAttribute("open"));

        cut.Render(p => p.Add(x => x.State, Films with { Decades = [1990] }));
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
    public void FavoritesOnlyIsAWrappedCheckboxWithNoIdAndNoFieldset()
    {
        var cut = Panel();

        var label = cut.Find("label.facet-fav");
        var box = label.QuerySelector("input[type=checkbox]");

        Assert.NotNull(box);
        Assert.Equal("Favorites only", label.TextContent.Trim());
        Assert.False(box.HasAttribute("id"));
        Assert.False(label.HasAttribute("for"));
        Assert.Equal("Favorites only", MarkupRules.AccessibleName(Root(cut).QuerySelector("input[type=checkbox]")!));
        Assert.Null(label.Closest("fieldset"));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void TheCheckboxShowsWhetherTheFacetIsInForce(bool on)
    {
        var cut = Panel(state: Films with { FavoritesOnly = on });

        Assert.Equal(on, ((AngleSharp.Html.Dom.IHtmlInputElement)cut.Find("label.facet-fav input")).IsChecked);
    }

    [Fact]
    public async Task TickingFavoritesOnlyRaisesTheStateWithItOnAndNothingElseChanged()
    {
        var cut = Panel(state: Films.WithGenre(18, true));

        await cut.Find("label.facet-fav input").ChangeAsync(new ChangeEventArgs { Value = true });

        var next = Assert.Single(raised);
        Assert.True(next.FavoritesOnly);
        Assert.Equal(new[] { 18 }, next.Genres);
    }

    [Fact]
    public async Task UntickingItRaisesTheStateWithItOff()
    {
        var cut = Panel(state: Films with { FavoritesOnly = true });

        await cut.Find("label.facet-fav input").ChangeAsync(new ChangeEventArgs { Value = false });

        Assert.False(Assert.Single(raised).FavoritesOnly);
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
        var cut = Panel(state: Films with { ListId = listId }, lists: TwoLists);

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
        var cut = Panel(state: Films with { ListId = "L1" }, lists: TwoLists);

        await cut.Find("#list").ChangeAsync(new ChangeEventArgs { Value = FacetPanel.AnyListValue });

        Assert.Null(Assert.Single(raised).ListId);
    }

    /// <remarks>The star is untouched by a list choice, as every facet is by every other.</remarks>
    [Fact]
    public async Task ChoosingAListLeavesTheStarAlone()
    {
        var cut = Panel(state: Films with { FavoritesOnly = true }, lists: TwoLists);

        await cut.Find("#list").ChangeAsync(new ChangeEventArgs { Value = "L1" });

        Assert.True(Assert.Single(raised).FavoritesOnly);
    }

    // ================================================================ the panel the series wall draws

    /// <remarks>
    /// <b>ONE component for both walls, and the series wall now draws ALL of it but the genre group.</b>
    /// The owner ruled on 2026-12-01 that this wall offers the search, the bands, the decades and the
    /// sort; what it offered before was his own two facets alone, behind a <c>CatalogFacets</c> switch
    /// that is gone. The genre group is absent for a reason that needs no switch: the wall hands this
    /// panel no genres, because shows.json carries no genre id for it to pass.
    /// </remarks>
    [Fact]
    public void TheSeriesWallsPanelIsEveryControlButTheGenreGroup()
    {
        var cut = SeriesPanel(TwoLists);

        Assert.NotNull(cut.Find("search.facets input#q"));
        Assert.Equal(3, cut.FindAll("input[type=radio][name=conf]").Count);
        Assert.NotNull(cut.Find("#sort"));
        Assert.NotNull(cut.Find("label.facet-fav"));
        Assert.NotNull(cut.Find("#list"));

        // The decade disclosure IS here and the genre one is not, which is the whole difference.
        var summaries = cut.FindAll("details > summary").Select(e => e.TextContent.Trim()).ToArray();
        Assert.Equal(["Decade"], summaries);
    }

    /// <remarks>
    /// <b>What differs between the walls, over the two renderings.</b> The search label, because there is
    /// no director in shows.json; the runtime option, because a series has no runtime; the rating option;
    /// and the franchise option, which the movies wall alone offers. The options both walls share are
    /// offered in the same order, which the franchise one, being first, does not disturb.
    /// </remarks>
    [Fact]
    public void TheWallsDifferInTheirSortOptionsButKeepTheSharedOnesInOneOrder()
    {
        var films = Root(Panel(lists: TwoLists));
        var series = Root(SeriesPanel(TwoLists));

        Assert.Equal("Search movies and directors", films.QuerySelector("label[for=q]")!.TextContent.Trim());
        Assert.Equal("Search series", series.QuerySelector("label[for=q]")!.TextContent.Trim());

        var filmOptions = films.QuerySelectorAll("#sort option").Select(o => o.TextContent.Trim()).ToArray();
        var seriesOptions = series.QuerySelectorAll("#sort option").Select(o => o.TextContent.Trim()).ToArray();

        Assert.Equal(
            ["Franchise, then release date", "Title", "Year, newest first", "Runtime, longest first", "Rating, highest first"],
            filmOptions);
        Assert.Equal(["Title", "Year, newest first", "Episodes, most first", "Your rating, highest first"], seriesOptions);

        // THE SLOT, NOT JUST THE WORDS. Past the franchise option the two selects line up one for one, so
        // ?sort=runtime means the same slot on both walls -- third of the four shared orders -- and
        // QueryState needs no second member to read. A select reordered on one wall would fail here.
        Assert.Equal(
            films.QuerySelectorAll("#sort option").Select(o => o.GetAttribute("value")).Skip(1),
            series.QuerySelectorAll("#sort option").Select(o => o.GetAttribute("value")));
    }

    /// <remarks>
    /// The names are the SAME names, read from the same component: this is what "identical rather than
    /// similar" means, and it is asserted over the two walls' renderings side by side.
    /// </remarks>
    [Fact]
    public void HisTwoFacetsAreNamedTheSameOnBothWalls()
    {
        var films = Root(Panel(lists: TwoLists));
        var series = Root(SeriesPanel(TwoLists));

        // #q IS DELIBERATELY NOT HERE: the search box is the one control whose name is MEANT to differ,
        // because the fields it searches differ. TheWallsDifferInTheirSortOptionsButKeepTheSharedOnesInOneOrder
        // is where that difference is pinned, so a label that drifted in either direction fails there.
        foreach (var selector in new[] { "label.facet-fav input", "#list", "#sort" })
        {
            Assert.Equal(
                MarkupRules.AccessibleName(films.QuerySelector(selector)!),
                MarkupRules.AccessibleName(series.QuerySelector(selector)!));
        }
    }

    /// <remarks>
    /// <b>EXACTLY ONE TAB STOP FEWER THAN THE MOVIES WALL, and it is the closed genre disclosure.</b>
    /// Measured: six stops with a list -- the search box, Favorites only, the list, the confidence group
    /// (one stop, as a radio group is), the closed Decade summary and the sort -- against the movies
    /// wall's seven. Written as the RELATIONSHIP rather than as two constants, because what matters is
    /// that the series wall costs nothing the movies wall does not; the keyboard route past the panel used
    /// to be one stop here and seven there, which is the difference the owner asked to be rid of.
    /// </remarks>
    [Fact]
    public void TheSeriesWallsPanelCostsOneTabStopFewerThanTheFilmsWallAndItIsTheGenreGroup()
    {
        Assert.Equal(TabStops.Count(Root(Panel())) - 1, TabStops.Count(Root(SeriesPanel())));

        Assert.Equal(
            TabStops.Count(Root(Panel(lists: TwoLists))) - 1,
            TabStops.Count(Root(SeriesPanel(TwoLists))));

        Assert.Equal(6, TabStops.Count(Root(SeriesPanel(TwoLists))));
    }

    [Fact]
    public void EveryControlOnTheSeriesWallsPanelHasAnAccessibleNameAndNoneNestsAnother()
    {
        var root = Root(SeriesPanel(TwoLists));

        Assert.Empty(MarkupRules.EveryInteractiveElementHasAnAccessibleName(root));
        Assert.Empty(MarkupRules.NoFocusableWidgetIsNestedInsideAnother(root));
        Assert.Empty(MarkupRules.EveryIdReferenceResolves(root));

        // label[for] on q, list and sort -- the same three the movies wall has, which is what says each of
        // those selects and the box is reached by a VISIBLE label rather than by an aria-label.
        Assert.Equal(3, MarkupRules.FailableIdReferences(root).Count);
    }

    /// <remarks>
    /// And with the list picker on the MOVIES wall the id references are three, which is what says the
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

    // ================================================================ the content rating group

    private static IElement RatingGroup(IRenderedComponent<FacetPanel> cut) =>
        cut.FindAll("details.facet-group")
           .Single(d => d.QuerySelector("summary")!.TextContent.Contains("Content rating"));

    private const string NoneLabel = "No content rating on TMDB";

    /// <remarks>
    /// SC 3.2.4 Consistent Identification. One phrase standing for two quantities is what it forbids;
    /// differing OPTIONS under one name doing one job is expressly fine, and this project has already read
    /// it that way for the sort select. "Content rating" and never "Rating": the catalog carries the
    /// owner's own score AND TMDB's vote, so three numbers are in play.
    /// </remarks>
    [Fact]
    public void BothWallsCallTheGroupContentRatingAndOfferTheirOwnVocabulary()
    {
        var films = Panel(ratings: ["PG-13", "R"]);
        var shows = SeriesPanel(ratings: ["TV-14", "TV-MA"]);

        foreach (var wall in new[] { films, shows })
        {
            var group = RatingGroup(wall);

            Assert.Equal("Content rating", group.QuerySelector("legend")!.TextContent.Trim());
            Assert.Contains("Content rating", group.QuerySelector("summary")!.TextContent);
            Assert.DoesNotContain("MPAA", group.TextContent, StringComparison.OrdinalIgnoreCase);
        }

        Assert.Contains("PG-13", films.Markup);
        Assert.DoesNotContain("TV-MA", films.Markup);
        Assert.Contains("TV-MA", shows.Markup);
        Assert.DoesNotContain("PG-13", shows.Markup);
    }

    /// <remarks>
    /// The options arrive in scale order from CatalogFilter and the panel must render them in the order it
    /// was handed, not sort them. Reading the rendered labels back in order is the only assertion that can
    /// fail on a re-sort.
    /// </remarks>
    [Fact]
    public void TheOptionsRenderInTheOrderTheyArriveAndAreNotReSorted()
    {
        var panel = Panel(ratings: ["G", "PG-13", "R", "NC-17"]);

        Assert.Equal(["G", "PG-13", "R", "NC-17"], Labels(RatingGroup(panel)));
    }

    /// <remarks>
    /// Scale tokens, then off-scale ones as CatalogFilter appends them, then the sentinel last, as Decade
    /// does. "NR" is a value TMDB really returns, and it sits directly above a bucket meaning TMDB carries
    /// none: two facts that both sound like "none", which is why the bucket spells itself out.
    /// </remarks>
    [Fact]
    public void AnOffScaleTokenSitsAfterTheScaleAndTheAbsentBucketIsLast()
    {
        var panel = Panel(ratings: ["R", "NR"], hasNoRating: true);

        Assert.Equal(["R", "NR", NoneLabel], Labels(RatingGroup(panel)));
    }

    [Fact]
    public void TheAbsentBucketIsOfferedOnlyWhenSomeTitleIsInThatState()
    {
        Assert.DoesNotContain(NoneLabel, Panel(ratings: ["R"], hasNoRating: false).Markup);
        Assert.Contains(NoneLabel, Panel(ratings: ["R"], hasNoRating: true).Markup);
    }

    /// <remarks>
    /// "Not rated", "Unrated" and "NR" are certification VALUES. A title TMDB carries nothing for is not a
    /// title a board declined to rate. And "Not checked" is the detail pages' THIRD state, which this
    /// control deliberately excludes.
    /// </remarks>
    [Fact]
    public void TheAbsentBucketIsNeverLabelledWithACertificationValueOrTheThirdState()
    {
        var group = RatingGroup(Panel(ratings: ["R"], hasNoRating: true));

        Assert.Contains(NoneLabel, Labels(group));
        foreach (var banned in new[] { "Not rated", "Unrated", "Not checked", "Unchecked", "checked titles" })
            Assert.DoesNotContain(banned, group.TextContent, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void TheGroupIsOmittedEntirelyWhenTheWallOffersNothing()
    {
        var panel = Panel(ratings: [], hasNoRating: false);

        Assert.DoesNotContain("Content rating", panel.Markup);
    }

    /// <remarks>
    /// Only the bucket on offer, which a wall holding nothing but checked-and-absent titles really is. The
    /// gate is an OR; an AND here would hide the one control such a wall has.
    /// </remarks>
    [Fact]
    public void TheGroupRendersWithOnlyTheBucketWhenThereAreNoOptions()
    {
        var group = RatingGroup(Panel(ratings: [], hasNoRating: true));

        Assert.Equal([NoneLabel], Labels(group));
    }

    /// <remarks>
    /// The group carries no author label of any kind. MarkupContractTests holds a LIVE assertion that zero
    /// controls app-wide have an author label over visible text; one here trips it. A title attribute is
    /// separately banned by existing tests. An option's text is exactly the bare token and nothing inside
    /// a label is markup.
    /// </remarks>
    [Fact]
    public void NothingInTheGroupCarriesAnAuthorLabelOrATitleAttributeOrInnerMarkup()
    {
        var group = RatingGroup(Panel(ratings: ["R", "NR"], hasNoRating: true));

        var everyElement = group.QuerySelectorAll("*").Prepend(group).ToList();

        // Attribute NAMES are enumerated, not a known list searched: an attribute nobody thought of is caught.
        Assert.Empty(everyElement.SelectMany(e => e.Attributes
            .Where(a => a.Name.StartsWith("aria-", StringComparison.OrdinalIgnoreCase)
                        || a.Name is "role" or "tabindex" or "title")
            .Select(a => e.LocalName + "[" + a.Name + "]")));
        // The <details> carries class and (when a selection opened it) open, and Blazor's own b-xxxx
        // scoped-style marker, and nothing else.
        Assert.All(group.Attributes.Where(a => !a.Name.StartsWith("b-", StringComparison.Ordinal)),
                   a => Assert.Contains(a.Name, new[] { "class", "open" }));
        Assert.Empty(group.QuerySelectorAll("label > :not(input)"));
    }

    [Fact]
    public void TheGroupStartsOpenWhenTheAddressAlreadyAsksForARating()
    {
        var panel = Panel(ratings: ["R"], state: Films with { Ratings = ["R"] });

        Assert.True(RatingGroup(panel).HasAttribute("open"));
    }

    /// <remarks>
    /// The sentinel alone must open the group: a collapsed group would hide the ticked box and leave the
    /// count in the summary as the only cue, and the count names no option.
    /// </remarks>
    [Fact]
    public void TheGroupStartsOpenWhenOnlyTheAbsentBucketIsAsked()
    {
        var panel = Panel(ratings: [], hasNoRating: true, state: Films with { RatingNone = true });

        Assert.True(RatingGroup(panel).HasAttribute("open"));
        Assert.Equal("Content rating (1)", RatingGroup(panel).QuerySelector("summary")!.TextContent.Trim());
    }

    [Fact]
    public void TheGroupIsClosedWhenNothingIsSelectedAndStaysOpenOnceItHeldASelection()
    {
        var panel = Panel(ratings: ["R"]);
        Assert.False(RatingGroup(panel).HasAttribute("open"));

        panel.Render(p => p.Add(x => x.State, Films with { RatingNone = true }));
        panel.Render(p => p.Add(x => x.State, Films));

        Assert.True(RatingGroup(panel).HasAttribute("open"));
    }

    [Fact]
    public void TickingAnOptionAndTheBucketRaiseTheirOwnState()
    {
        var panel = Panel(ratings: ["G", "R"], hasNoRating: true);
        // Re-found after every change: a raised state re-renders and retires the old handlers.
        IElement Box(int i) => RatingGroup(panel).QuerySelectorAll("input[type=checkbox]")[i];

        Box(0).Change(true);
        Assert.Equal(["G"], raised[^1].Ratings);

        Box(1).Change(true);
        Assert.Equal(["R"], raised[^1].Ratings);
        Assert.False(raised[^1].RatingNone);

        Box(2).Change(true);
        Assert.True(raised[^1].RatingNone);
        Assert.Empty(raised[^1].Ratings);
    }

    [Fact]
    public void UntickingAnOptionAndTheBucketRaiseTheStateWithThemRemoved()
    {
        var panel = Panel(ratings: ["G", "R"], hasNoRating: true,
                          state: Films with { Ratings = ["G", "R"], RatingNone = true });
        IElement Box(int i) => RatingGroup(panel).QuerySelectorAll("input[type=checkbox]")[i];

        Box(0).Change(false);
        Assert.Equal(["R"], raised[^1].Ratings);
        Assert.True(raised[^1].RatingNone);

        Box(2).Change(false);
        Assert.False(raised[^1].RatingNone);
        Assert.Equal(["G", "R"], raised[^1].Ratings);
    }

    [Fact]
    public void ACheckedStateShowsOnTheMatchingBoxesOnly()
    {
        var panel = Panel(ratings: ["G", "R"], hasNoRating: true,
                          state: Films with { Ratings = ["R"] });

        var checkedBoxes = RatingGroup(panel).QuerySelectorAll("label")
            .Where(l => ((AngleSharp.Html.Dom.IHtmlInputElement)l.QuerySelector("input")!).IsChecked)
            .Select(l => l.TextContent.Trim());

        Assert.Equal(["R"], checkedBoxes);
    }

    // ================================================================ which control focus lands on

    /// <remarks>
    /// <b>The target has to be a control that is ALWAYS there</b>, because the caller is "Clear all
    /// filters" -- a button removed by the very action it performs, after which focus is on a removed node
    /// and the next Tab restarts above the skip link. That control is THE SEARCH BOX ON EITHER WALL, which
    /// is why this loops over both shapes of the panel rather than asserting one: the series wall's panel
    /// used to open with the checkbox, and a fallback is what this method no longer needs. A default
    /// <c>ElementReference</c> would throw rather than fail quietly, so the wrong target is loud.
    /// </remarks>
    [Fact]
    public async Task FocusFirstAsyncTakesTheSearchBoxOnEitherWall()
    {
        foreach (var genres in new[] { Genres, (IReadOnlyList<GenreOption>)[] })
        {
            using var context = new BunitContext();
            context.JSInterop.Mode = JSRuntimeMode.Loose;
            context.AddLocalOnlyFields();

            var cut = context.Render<FacetPanel>(p => p
                .Add(x => x.State, Films)
                .Add(x => x.TypedQuery, "")
                .Add(x => x.Genres, genres)
                .Add(x => x.Decades, [2000])
                .Add(x => x.HasUnknownYear, true)
                .Add(x => x.Lists, TwoLists));

            var expected = cut.Find("#q").GetAttribute("blazor:elementreference");
            Assert.False(string.IsNullOrEmpty(expected), "#q carries no element reference to compare.");

            await cut.InvokeAsync(() => cut.Instance.FocusFirstAsync());

            var focus = context.JSInterop.VerifyFocusAsyncInvoke();
            Assert.Equal(expected, ((ElementReference)focus.Arguments[0]!).Id);
        }
    }
}
