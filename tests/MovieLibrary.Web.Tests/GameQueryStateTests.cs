using Bunit;
using Bunit.TestDoubles;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.DependencyInjection;
using MovieLibrary.Web.Models;
using MovieLibrary.Web.Services;

namespace MovieLibrary.Web.Tests;

/// <summary>The games wall's address, both directions, and that no wall's keys outlive a write from another.</summary>
public class GameQueryStateTests : BunitContext
{
    private static readonly GameFilterState Everything = new()
    {
        Query = "war & peace",
        Players = [2, 8],
        Playtimes = [PlaytimeBand.UpTo30, PlaytimeBand.Over120],
        Ages = [AgeBand.From9To12, AgeBand.Over14],
        Mechanics = ["Dice Rolling", "Push, Luck"],
        Categories = ["War"],
        MechanicsMode = MatchMode.Any,
        CategoriesMode = MatchMode.Any,
        View = GameView.Grouped,
        Sort = GameSort.Community,
    };

    private static GameFilterState Read(IReadOnlyDictionary<string, object?> address)
    {
        string? One(string key) => address[key] as string;
        string[]? Many(string key) => address[key] as string[];

        return QueryState.ReadGames(
            One("q"), Many("players"), Many("playtime"), Many("age"), Many("mechanic"), Many("category"),
            One("mechmatch"), One("catmatch"), One("view"), One("sort"));
    }

    [Fact]
    public void AnUnfilteredWallWritesNothing() =>
        Assert.Equal("", QueryState.Canonical(GameFilterState.Unfiltered, 1));

    [Fact]
    public void EveryChoiceSurvivesTheRoundTrip()
    {
        var read = Read(QueryState.ParametersFor(Everything));

        Assert.Equal(QueryState.Canonical(Everything, 1), QueryState.Canonical(read, 1));
    }

    [Fact]
    public void TheKeysAndTokensAreSpelledAsPublished() =>
        Assert.Equal(
            "q=war%20%26%20peace&players=2,8&playtime=upto30,over120&age=9-12,over14"
            + "&mechanic=Dice%20Rolling,Push%2C%20Luck&category=War&mechmatch=any&catmatch=any&view=grouped"
            + "&sort=community&page=2&size=20",
            QueryState.Canonical(Everything, 2, 20));

    /// <remarks>The page announces a new count only when this text changes, so the view must be in it.</remarks>
    [Fact]
    public void ChangingTheViewAloneChangesTheCanonicalText() =>
        Assert.NotEqual(
            QueryState.Canonical(GameFilterState.Unfiltered, 1),
            QueryState.Canonical(GameFilterState.Unfiltered with { View = GameView.Grouped }, 1));

    [Fact]
    public void JunkIsNoFilterAndNeverThrows()
    {
        var read = QueryState.ReadGames(
            "  ", ["0", "9", "-2", "two"], ["31", "from31to60"], ["13"], [" "], ["Expansion"],
            "all", "yes", "tiles", "rating");

        Assert.Equal("", QueryState.Canonical(read, 1));
    }

    /// <remarks>The sort key is shared by all three walls, so no token may mean an order on two of them.</remarks>
    [Fact]
    public void NoGamesSortTokenIsAFilmOrSeriesToken()
    {
        var theirs = Enum.GetValues<SortOrder>().Select(QueryState.SortToken).ToHashSet();
        var ours = Enum.GetValues<GameSort>().Select(QueryState.SortToken);

        Assert.DoesNotContain(ours, theirs.Contains);
    }

    private const string FilmAndSeriesAddress = "conf=unmatched&genre=18&decade=1990&cert=R&fav=only&list=abc";

    private const string GamesAddress =
        "players=2&playtime=upto30&age=upto8&mechanic=Dice&category=War&mechmatch=any&catmatch=any&view=grouped";

    private (QueryState Query, BunitNavigationManager Nav) At(string address)
    {
        var nav = Services.GetRequiredService<BunitNavigationManager>();
        nav.NavigateTo(address);
        return (new QueryState(nav), nav);
    }

    private static string Address(NavigationManager nav) => nav.ToBaseRelativePath(nav.Uri);

    [Fact]
    public void AWriteFromTheGamesWallRemovesEveryFilmAndSeriesKey()
    {
        var (query, nav) = At("games?" + FilmAndSeriesAddress);

        query.WriteFilters(GameFilterState.Unfiltered);

        Assert.Equal("games", Address(nav));
    }

    [Theory]
    [InlineData("movies")]
    [InlineData("tv")]
    public void AWriteFromAFilmOrSeriesWallRemovesEveryGamesKey(string wall)
    {
        var (query, nav) = At(wall + "?" + GamesAddress);

        query.WriteFilters(FilterState.Default);

        Assert.Equal(wall, Address(nav));
    }
}
