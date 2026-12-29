using AngleSharp.Dom;
using Bunit;
using MovieLibrary.Web.Components;
using MovieLibrary.Web.Models;
using MovieLibrary.Web.Services;

namespace MovieLibrary.Web.Tests;

/// <summary>
/// The games panel on its own: what it offers, how each control is named, what is open and what each press
/// raises. <c>GameFacetPageTests</c> is the wiring.
/// </summary>
public class GameFacetPanelTests : BunitContext
{
    private readonly List<GameFilterState> raised = [];

    public GameFacetPanelTests() => JSInterop.Mode = JSRuntimeMode.Loose;

    /// <summary>One value either side of each cut, and the value on it.</summary>
    private static readonly GameVocabulary Vocabulary = new(
        [
            new("Common One", GameFilter.CommonMechanicFloor + 5),
            new("Common Two", GameFilter.CommonMechanicFloor),
            new("Rare One", GameFilter.CommonMechanicFloor - 1),
            new("Rare Two", 1),
        ],
        [
            new("Common Theme", GameFilter.CommonCategoryFloor),
            new("Rare Theme", GameFilter.CommonCategoryFloor - 1),
        ]);

    private IRenderedComponent<GameFacetPanel> Panel(
        GameFilterState? state = null, GameVocabulary? vocabulary = null) =>
        Render<GameFacetPanel>(p => p
            .Add(x => x.State, state ?? GameFilterState.Unfiltered)
            .Add(x => x.Vocabulary, vocabulary ?? Vocabulary)
            .Add(x => x.StateChanged, (GameFilterState next) => raised.Add(next)));

    private static GameFilterState Mechanics(params string[] names) =>
        GameFilterState.Unfiltered with { Mechanics = names };

    private static IElement Group(IRenderedComponent<GameFacetPanel> cut, string name) =>
        cut.FindAll("details.facet-group")
            .Single(d => d.QuerySelector("summary")!.TextContent.StartsWith(name, StringComparison.Ordinal));

    /// <summary>
    /// The name of every set of radios on the panel. The view's are always there, so an assertion that they
    /// are the only ones cannot pass by failing to find any.
    /// </summary>
    private static string[] RadioNames(IRenderedComponent<GameFacetPanel> cut) =>
        [.. cut.FindAll("input[type=radio]").Select(i => i.GetAttribute("name")!).Distinct()];

    private static string[] Labels(IElement within, string selector) =>
        [.. within.QuerySelectorAll(selector).Select(e => e.TextContent.Trim())];

    [Fact]
    public void TheGroupsAreOfferedInOrderAndAllClosedOverAnUnfilteredWall()
    {
        var cut = Panel();

        Assert.Equal(
            ["Players", "Playtime", "Minimum age", "Mechanics", "Categories"],
            cut.FindAll("details.facet-group > summary").Select(s => s.TextContent.Trim()));
        Assert.All(cut.FindAll("details"), d => Assert.False(d.HasAttribute("open")));
        Assert.Equal(["view"], RadioNames(cut));
        Assert.Equal("Search games", cut.Find("label[for=q]").TextContent.Trim());
    }

    [Fact]
    public void EveryOptionOfTheFixedGroupsReadsAlone()
    {
        var cut = Panel();

        Assert.Equal(
            [
                "1 player", "2 players", "3 players", "4 players", "5 players", "6 players", "7 players",
                "8 or more players",
            ],
            Labels(Group(cut, "Players"), "label"));
        Assert.Equal(
            ["30 minutes or less", "31 to 60 minutes", "61 to 120 minutes", "Over 120 minutes"],
            Labels(Group(cut, "Playtime"), "label"));
        Assert.Equal(
            ["Age 8 or under", "Age 9 to 12", "Age 13 to 14", "Age 15 or over"],
            Labels(Group(cut, "Minimum age"), "label"));
    }

    /// <remarks>The value ON the floor is in the group and the one below it is behind the tail.</remarks>
    [Theory]
    [InlineData("Mechanics", new[] { "Common One", "Common Two" }, new[] { "Rare One", "Rare Two" })]
    [InlineData("Categories", new[] { "Common Theme" }, new[] { "Rare Theme" })]
    public void ATagGroupIsCutAtItsFloor(string name, string[] common, string[] rare)
    {
        var group = Group(Panel(), name);

        Assert.Equal(common, Labels(group, "fieldset > .options > label"));
        Assert.Equal(rare, Labels(group, "details.facet-tail label"));
        Assert.Equal(
            "Less common " + name.ToLowerInvariant(),
            group.QuerySelector("details.facet-tail > summary")!.TextContent.Trim());

        // Inside the group's fieldset, so a box in the tail still reports the group by name.
        Assert.NotNull(group.QuerySelector("fieldset details.facet-tail"));
    }

    /// <summary>
    /// The cuts over a collection shaped like the published one at each cut: 17 mechanics used by 18 games
    /// and 99 used by 17, then 18 categories used by 9 and 58 used by 8.
    /// </summary>
    /// <remarks>
    /// <b>The counts are written out and not taken from the floor constants</b>, so that moving either floor
    /// by one fails here. A fixture built from a floor moves with it and cannot.
    /// </remarks>
    [Fact]
    public void TheCutsGiveSeventeenMechanicsAndEighteenCategories()
    {
        static GameTag[] Shaped(int common, int lowestCommon, int rare, int highestRare) =>
        [
            .. Enumerable.Range(0, common + rare)
                .Select(n => new GameTag($"Tag {n:000}", n < common ? lowestCommon : highestRare)),
        ];

        var cut = Panel(vocabulary: new(Shaped(17, 18, 99, 17), Shaped(18, 9, 58, 8)));

        Assert.Equal(17, Group(cut, "Mechanics").QuerySelectorAll("fieldset > .options > label").Length);
        Assert.Equal(99, Group(cut, "Mechanics").QuerySelectorAll("details.facet-tail label").Length);
        Assert.Equal(18, Group(cut, "Categories").QuerySelectorAll("fieldset > .options > label").Length);
        Assert.Equal(58, Group(cut, "Categories").QuerySelectorAll("details.facet-tail label").Length);
    }

    /// <summary>A link carrying one rare value opens both levels, so its own box is not out of sight.</summary>
    [Fact]
    public void ATailOnlySelectionOpensTheGroupAndItsTail()
    {
        var group = Group(Panel(Mechanics("Rare Two")), "Mechanics");

        Assert.True(group.HasAttribute("open"));
        Assert.True(group.QuerySelector("details.facet-tail")!.HasAttribute("open"));
        Assert.Equal("Mechanics (1)", group.QuerySelector("summary")!.TextContent.Trim());
        Assert.Equal(
            "Less common mechanics (1)", group.QuerySelector("details.facet-tail > summary")!.TextContent.Trim());
    }

    [Fact]
    public void ACommonSelectionOpensTheGroupAndNotTheTail()
    {
        var group = Group(Panel(Mechanics("Common One")), "Mechanics");

        Assert.True(group.HasAttribute("open"));
        Assert.False(group.QuerySelector("details.facet-tail")!.HasAttribute("open"));
    }

    [Fact]
    public void EachLevelCountsItsOwnSelections()
    {
        var group = Group(Panel(Mechanics("Common One", "Rare One", "Rare Two")), "Mechanics");

        Assert.Equal("Mechanics (3)", group.QuerySelector("summary")!.TextContent.Trim());
        Assert.Equal(
            "Less common mechanics (2)", group.QuerySelector("details.facet-tail > summary")!.TextContent.Trim());
    }

    [Fact]
    public void NeitherLevelClosesWhenTheSelectionGoes()
    {
        var cut = Panel(Mechanics("Rare Two"));

        cut.Render(p => p.Add(x => x.State, GameFilterState.Unfiltered));

        Assert.True(Group(cut, "Mechanics").HasAttribute("open"));
        Assert.True(Group(cut, "Mechanics").QuerySelector("details.facet-tail")!.HasAttribute("open"));
    }

    /// <summary>Drawn at two, kept at one and at none: focus may be standing on a radio.</summary>
    [Fact]
    public void TheMatchRadiosAreDrawnAtTwoSelectionsAndStay()
    {
        var cut = Panel(Mechanics("Common One"));
        Assert.Equal(["view"], RadioNames(cut));

        cut.Render(p => p.Add(x => x.State, Mechanics("Common One", "Common Two")));
        Assert.Equal(2, cut.FindAll("input[name=mechmatch]").Count);
        Assert.Empty(cut.FindAll("input[name=catmatch]"));

        cut.Render(p => p.Add(x => x.State, Mechanics("Common One")));
        Assert.Equal(2, cut.FindAll("input[name=mechmatch]").Count);

        cut.Render(p => p.Add(x => x.State, GameFilterState.Unfiltered));
        Assert.Equal(2, cut.FindAll("input[name=mechmatch]").Count);
    }

    /// <remarks>Each radio names its noun, the legend is shown, and both come before the first box.</remarks>
    [Theory]
    [InlineData("Mechanics", "mechanics", "mechmatch")]
    [InlineData("Categories", "categories", "catmatch")]
    public void TheMatchRadiosReadAloneAndComeFirst(string name, string noun, string radios)
    {
        var state = GameFilterState.Unfiltered with
        {
            Mechanics = ["Common One", "Common Two"],
            Categories = ["Common Theme", "Rare Theme"],
        };
        var group = Group(Panel(state), name);

        var match = group.QuerySelector("fieldset.facet-match")!;
        var legend = match.QuerySelector("legend")!;

        Assert.Equal("Games must have", legend.TextContent.Trim());
        Assert.False(legend.ClassList.Contains("visually-hidden"));
        Assert.Equal([$"All of the selected {noun}", $"Any of the selected {noun}"], Labels(match, "label"));
        Assert.All(match.QuerySelectorAll("input"), i => Assert.Equal(radios, i.GetAttribute("name")));
        Assert.True(match.QuerySelector("input")!.HasAttribute("checked"));
        Assert.Equal(match, group.QuerySelector("summary")!.NextElementSibling);
    }

    [Fact]
    public void APressRaisesTheWholeNextState()
    {
        var cut = Panel(Mechanics("Common One", "Common Two"));

        cut.FindAll("input[name=mechmatch]")[1].Change("on");
        Assert.Equal(MatchMode.Any, raised[^1].MechanicsMode);
        Assert.Equal(MatchMode.All, raised[^1].CategoriesMode);

        Group(cut, "Players").QuerySelectorAll("input")[2].Change(true);
        Assert.Equal([3], raised[^1].Players);

        Group(cut, "Categories").QuerySelector("details.facet-tail input")!.Change(true);
        Assert.Equal(["Rare Theme"], raised[^1].Categories);

        cut.Find("#sort").Change("published");
        Assert.Equal(GameSort.Published, raised[^1].Sort);
    }

    [Fact]
    public void NoBannedControlAppears()
    {
        var cut = Panel(GameFilterState.Unfiltered with
        {
            Mechanics = ["Common One", "Rare One"],
            Categories = ["Common Theme", "Rare Theme"],
        });

        Assert.Empty(cut.FindAll("[aria-pressed], [role], select[multiple], input[type=range], [placeholder]"));
        Assert.Empty(cut.FindAll("[aria-live], [tabindex]"));
    }

    [Fact]
    public void AnEmptyVocabularyDrawsNoGroupForIt()
    {
        var cut = Panel(vocabulary: new([], []));

        Assert.Equal(3, cut.FindAll("details").Count);
    }
}
