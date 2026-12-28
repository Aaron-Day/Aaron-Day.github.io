using MovieLibrary.Core.Models;
using MovieLibrary.Web.Models;
using MovieLibrary.Web.Services;

namespace MovieLibrary.Web.Tests;

/// <summary>The games wall's facets, sorts and vocabulary, over fixtures.</summary>
public class GameFilterTests
{
    private static GameRecord Game(
        string name, double? rating = null, int[]? players = null, int? playtime = null, int? age = null,
        int? year = null, string[]? mechanics = null, string[]? categories = null, string? handle = null) =>
        new(name, handle ?? name.ToLowerInvariant(), "", year, players?.FirstOrDefault(), players?.LastOrDefault(),
            players ?? [], null, playtime, age, null, rating, null, null,
            mechanics ?? [], categories ?? [], null, null);

    private static string[] Shown(GameRecord[] games, GameFilterState state) =>
        [.. GameFilter.Apply(games, state).Select(g => g.Name)];

    private static readonly GameFilterState None = GameFilterState.Unfiltered;

    // ================================================================ the rating

    [Theory]
    [InlineData(5.0, 10.0)]
    [InlineData(3.7, 7.4)]
    [InlineData(1.6666666666666665, 3.3)]
    public void TheStoredRatingIsShownDoubledToOnePlace(double stored, double shown) =>
        Assert.Equal(shown, GameFilter.OutOfTen(Game("a", rating: stored)));

    [Fact]
    public void AGameNobodyRatedHasNoRatingAndNotNought() =>
        Assert.Null(GameFilter.OutOfTen(Game("a")));

    /// <remarks>The source scale starts at 1, so a 0 in a hand-edited file is no rating.</remarks>
    [Fact]
    public void AStoredNoughtIsNoRating() =>
        Assert.Null(GameFilter.OutOfTen(Game("a", rating: 0)));

    [Fact]
    public void AnUnratedGameAndOneStoredAsNoughtStandTogetherAfterTheRatedOnes()
    {
        GameRecord[] games = [Game("Beta", rating: 0), Game("Alpha"), Game("Gamma", rating: 2)];

        Assert.Equal(["Gamma", "Alpha", "Beta"], Shown(games, None with { Sort = GameSort.Community }));
    }

    /// <remarks>
    /// 3.69 and 3.71 both print 7.4, so they stand in name order although the stored values run the other
    /// way. 3.9 prints 7.8 and leads.
    /// </remarks>
    [Fact]
    public void TheCommunityOrderIsTheOrderOfThePrintedRatings()
    {
        GameRecord[] games =
        [
            Game("Zulu", rating: 3.71), Game("Able", rating: 3.69), Game("Mike", rating: 3.9),
        ];

        Assert.Equal(["Mike", "Able", "Zulu"], Shown(games, None with { Sort = GameSort.Community }));
    }

    // ================================================================ the other sorts

    [Fact]
    public void NameOrderFilesAGameUnderTheWordAfterALeadingArticle()
    {
        GameRecord[] games = [Game("The Red Inn"), Game("Sagrada"), Game("A Feast"), Game("An Empire")];

        Assert.Equal(["An Empire", "A Feast", "The Red Inn", "Sagrada"], Shown(games, None));
    }

    [Theory]
    [InlineData(GameSort.Community)]
    [InlineData(GameSort.Playtime)]
    [InlineData(GameSort.Published)]
    public void ATieInAnyOrderIsSettledTheWayTheNameOrderFiles(GameSort sort)
    {
        GameRecord[] games = [Game("Sagrada"), Game("The Red Inn")];

        Assert.Equal(["The Red Inn", "Sagrada"], Shown(games, None with { Sort = sort }));
    }

    [Fact]
    public void NameOrderIgnoresCaseAndSettlesEqualNamesByHandle()
    {
        GameRecord[] games = [Game("beta"), Game("Same", handle: "z"), Game("Alpha"), Game("Same", handle: "a")];

        Assert.Equal(["alpha", "beta", "a", "z"], GameFilter.Apply(games, None).Select(g => g.Handle));
    }

    [Theory]
    [InlineData(GameSort.Playtime)]
    [InlineData(GameSort.Published)]
    public void TheNumberOrdersRunDownwardsWithTiesByNameAndAbsenceLast(GameSort sort)
    {
        GameRecord Of(string name, int? value) => sort == GameSort.Playtime
            ? Game(name, playtime: value)
            : Game(name, year: value);
        GameRecord[] games = [Of("None", null), Of("Tie b", 50), Of("Low", 10), Of("Tie a", 50)];

        Assert.Equal(["Tie a", "Tie b", "Low", "None"], Shown(games, None with { Sort = sort }));
    }

    [Fact]
    public void CommunityTiesAndAbsencesStandInNameOrder()
    {
        GameRecord[] games = [Game("d"), Game("c", rating: 4), Game("b"), Game("a", rating: 4)];

        Assert.Equal(["a", "c", "b", "d"], Shown(games, None with { Sort = GameSort.Community }));
    }

    // ================================================================ the bands

    [Theory]
    [InlineData(1, PlaytimeBand.UpTo30)]
    [InlineData(30, PlaytimeBand.UpTo30)]
    [InlineData(31, PlaytimeBand.From31To60)]
    [InlineData(60, PlaytimeBand.From31To60)]
    [InlineData(61, PlaytimeBand.From61To120)]
    [InlineData(120, PlaytimeBand.From61To120)]
    [InlineData(121, PlaytimeBand.Over120)]
    public void EachPlaytimeBandHoldsItsOwnEnds(int minutes, PlaytimeBand band) =>
        Assert.Equal(band, GameFilter.PlaytimeBandOf(Game("a", playtime: minutes)));

    [Theory]
    [InlineData(1, AgeBand.UpTo8)]
    [InlineData(8, AgeBand.UpTo8)]
    [InlineData(9, AgeBand.From9To12)]
    [InlineData(12, AgeBand.From9To12)]
    [InlineData(13, AgeBand.From13To14)]
    [InlineData(14, AgeBand.From13To14)]
    [InlineData(15, AgeBand.Over14)]
    public void EachAgeBandHoldsItsOwnEnds(int age, AgeBand band) =>
        Assert.Equal(band, GameFilter.AgeBandOf(Game("a", age: age)));

    [Fact]
    public void AGameWithNoPlaytimeAgeOrPlayerListAnswersNoChoiceInThatGroup()
    {
        GameRecord[] games = [Game("bare")];

        Assert.Empty(Shown(games, None with { Playtimes = Enum.GetValues<PlaytimeBand>() }));
        Assert.Empty(Shown(games, None with { Ages = Enum.GetValues<AgeBand>() }));
        Assert.Empty(Shown(games, None with { Players = [1, 2, 3, 4, 5, 6, 7, 8] }));
        Assert.Equal(["bare"], Shown(games, None));
    }

    [Fact]
    public void TicksWithinPlayersPlaytimeAndAgeAreAlternatives()
    {
        GameRecord[] games =
        [
            Game("a", players: [2], playtime: 20, age: 8), Game("b", players: [3, 4], playtime: 90, age: 14),
            Game("c", players: [5], playtime: 45, age: 10),
        ];

        Assert.Equal(["a", "b"], Shown(games, None.WithPlayers(2, true).WithPlayers(4, true)));
        Assert.Equal(["a", "b"], Shown(games,
            None.WithPlaytime(PlaytimeBand.UpTo30, true).WithPlaytime(PlaytimeBand.From61To120, true)));
        Assert.Equal(["a", "b"], Shown(games,
            None.WithAge(AgeBand.UpTo8, true).WithAge(AgeBand.From13To14, true)));
    }

    /// <remarks>The bounds are deliberately wider than the list, which is what the filter must read.</remarks>
    [Fact]
    public void APlayerCountIsReadFromThePublishedListAndEightMeansEightOrMore()
    {
        var gappy = Game("gappy", players: [2, 4]) with { MinPlayers = 1, MaxPlayers = 12 };
        GameRecord[] games = [gappy, Game("big", players: [9, 10]), Game("eight", players: [8])];

        Assert.Empty(Shown(games, None.WithPlayers(3, true)));
        Assert.Empty(Shown(games, None.WithPlayers(7, true)));
        Assert.Equal(["big", "eight"], Shown(games, None.WithPlayers(8, true)));
    }

    // ================================================================ mechanics and categories

    private static readonly GameRecord[] Tagged =
    [
        Game("both", mechanics: ["Dice", "Draft"], categories: ["War", "Party"]),
        Game("first", mechanics: ["Dice"], categories: ["War"]),
        Game("second", mechanics: ["Draft"], categories: ["Party"]),
        Game("neither"),
    ];

    [Theory]
    [InlineData(MatchMode.All, new string[0], new[] { "both", "first", "neither", "second" })]
    [InlineData(MatchMode.Any, new string[0], new[] { "both", "first", "neither", "second" })]
    [InlineData(MatchMode.All, new[] { "Dice" }, new[] { "both", "first" })]
    [InlineData(MatchMode.Any, new[] { "Dice" }, new[] { "both", "first" })]
    [InlineData(MatchMode.All, new[] { "Dice", "Draft" }, new[] { "both" })]
    [InlineData(MatchMode.Any, new[] { "Dice", "Draft" }, new[] { "both", "first", "second" })]
    public void AllAndAnyDifferOnlyFromTwoMechanics(MatchMode mode, string[] ticked, string[] shown) =>
        Assert.Equal(shown, Shown(Tagged, None with { Mechanics = ticked, MechanicsMode = mode }));

    [Theory]
    [InlineData(MatchMode.All, new[] { "both" })]
    [InlineData(MatchMode.Any, new[] { "both", "first", "second" })]
    public void CategoriesHaveTheirOwnMode(MatchMode mode, string[] shown) =>
        Assert.Equal(shown, Shown(Tagged, None with { Categories = ["Party", "War"], CategoriesMode = mode }));

    [Fact]
    public void AcrossGroupsItIsAndWhateverEachModeSays()
    {
        var state = None with
        {
            Mechanics = ["Dice"], MechanicsMode = MatchMode.Any,
            Categories = ["Party"], CategoriesMode = MatchMode.Any,
        };

        Assert.Equal(["both"], Shown(Tagged, state));
    }

    [Fact]
    public void TheSearchReadsTheNameIgnoringCase() =>
        Assert.Equal(["second"], Shown(Tagged, None with { Query = "SEC" }));

    [Fact]
    public void TheViewRemovesNothing()
    {
        GameRecord[] games = [Game("base"), Game("more") with { ExpandsHandle = "base" }];

        Assert.Equal(["base", "more"], Shown(games, None with { View = GameView.Grouped }));
    }

    [Fact]
    public void TheVocabularyCountsGamesInNameOrderAndLeavesExpansionOut()
    {
        GameRecord[] games =
        [
            Game("a", mechanics: ["draft", "Dice", "Dice"], categories: ["Expansion", "War"]),
            Game("b", mechanics: ["Dice"], categories: ["Expansion"]),
        ];

        var vocabulary = GameFilter.VocabularyOf(games);

        Assert.Equal([new GameTag("Dice", 2), new GameTag("draft", 1)], vocabulary.Mechanics);
        Assert.Equal([new GameTag("War", 1)], vocabulary.Categories);
    }

    // ================================================================ ticking and unticking

    [Fact]
    public void UntickingAPlayerCountRemovesThatOneAlone()
    {
        var two = None.WithPlayers(4, true).WithPlayers(2, true);

        Assert.Equal([2, 4], two.Players);
        Assert.Equal([4], two.WithPlayers(2, false).Players);
        Assert.Empty(two.WithPlayers(2, false).WithPlayers(4, false).Players);
    }

    [Fact]
    public void UntickingAPlaytimeBandRemovesThatOneAlone()
    {
        var two = None.WithPlaytime(PlaytimeBand.Over120, true).WithPlaytime(PlaytimeBand.UpTo30, true);

        Assert.Equal([PlaytimeBand.UpTo30, PlaytimeBand.Over120], two.Playtimes);
        Assert.Equal([PlaytimeBand.Over120], two.WithPlaytime(PlaytimeBand.UpTo30, false).Playtimes);
        Assert.Empty(two.WithPlaytime(PlaytimeBand.UpTo30, false).WithPlaytime(PlaytimeBand.Over120, false).Playtimes);
    }

    [Fact]
    public void UntickingAnAgeBandRemovesThatOneAlone()
    {
        var two = None.WithAge(AgeBand.Over14, true).WithAge(AgeBand.UpTo8, true);

        Assert.Equal([AgeBand.UpTo8, AgeBand.Over14], two.Ages);
        Assert.Equal([AgeBand.Over14], two.WithAge(AgeBand.UpTo8, false).Ages);
        Assert.Empty(two.WithAge(AgeBand.UpTo8, false).WithAge(AgeBand.Over14, false).Ages);
    }

    [Fact]
    public void UntickingAMechanicRemovesThatOneAlone()
    {
        var two = None.WithMechanic("Trading", true).WithMechanic("Dice", true).WithMechanic("Dice", true);

        Assert.Equal(["Dice", "Trading"], two.Mechanics);
        Assert.Equal(["Trading"], two.WithMechanic("Dice", false).Mechanics);
        Assert.Empty(two.WithMechanic("Dice", false).WithMechanic("Trading", false).Mechanics);
    }

    [Fact]
    public void UntickingACategoryRemovesThatOneAlone()
    {
        var two = None.WithCategory("War", true).WithCategory("Card", true).WithCategory("Card", true);

        Assert.Equal(["Card", "War"], two.Categories);
        Assert.Equal(["War"], two.WithCategory("Card", false).Categories);
        Assert.Empty(two.WithCategory("Card", false).WithCategory("War", false).Categories);
    }

    [Theory]
    [InlineData("query")]
    [InlineData("players")]
    [InlineData("playtime")]
    [InlineData("age")]
    [InlineData("mechanic")]
    [InlineData("category")]
    public void AnyOneFacetAloneIsFiltering(string facet)
    {
        var state = facet switch
        {
            "query" => None with { Query = "a" },
            "players" => None.WithPlayers(2, true),
            "playtime" => None.WithPlaytime(PlaytimeBand.UpTo30, true),
            "age" => None.WithAge(AgeBand.UpTo8, true),
            "mechanic" => None.WithMechanic("Dice", true),
            "category" => None.WithCategory("War", true),
            _ => throw new ArgumentOutOfRangeException(nameof(facet), facet, null),
        };

        Assert.True(state.IsFiltering);
    }

    [Fact]
    public void WithEveryFacetClearNothingIsFilteringWhateverTheSortViewAndModes()
    {
        Assert.False(None.IsFiltering);
        Assert.False((None with
        {
            Sort = GameSort.Community,
            View = GameView.Grouped,
            MechanicsMode = MatchMode.Any,
            CategoriesMode = MatchMode.Any,
        }).IsFiltering);
    }

    [Fact]
    public void WithinDropsWhatNothingCarries()
    {
        var state = (None with { Mechanics = ["Dice", "Gone"], Categories = ["Expansion", "War"] })
            .Within(["Dice"], ["War"]);

        Assert.Equal(["Dice"], state.Mechanics);
        Assert.Equal(["War"], state.Categories);
    }
}
