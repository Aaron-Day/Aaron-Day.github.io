using System.Reflection;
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

    // ---- Every published spelling, as a literal, written and read. A shared link holds these words, so a
    // respelling breaks it; the round trip above cannot see one, because both halves would move together.

    [Theory]
    [InlineData(PlaytimeBand.UpTo30, "upto30")]
    [InlineData(PlaytimeBand.From31To60, "31-60")]
    [InlineData(PlaytimeBand.From61To120, "61-120")]
    [InlineData(PlaytimeBand.Over120, "over120")]
    public void APlaytimeBandIsSpelledAsPublished(PlaytimeBand band, string token)
    {
        var written = QueryState.ParametersFor(GameFilterState.Unfiltered with { Playtimes = [band] });
        var read = QueryState.ReadGames(null, null, [token], null, null, null, null, null, null, null);

        Assert.Equal([token], Assert.IsType<string[]>(written["playtime"]));
        Assert.Equal([band], read.Playtimes);
    }

    [Theory]
    [InlineData(AgeBand.UpTo8, "upto8")]
    [InlineData(AgeBand.From9To12, "9-12")]
    [InlineData(AgeBand.From13To14, "13-14")]
    [InlineData(AgeBand.Over14, "over14")]
    public void AnAgeBandIsSpelledAsPublished(AgeBand band, string token)
    {
        var written = QueryState.ParametersFor(GameFilterState.Unfiltered with { Ages = [band] });
        var read = QueryState.ReadGames(null, null, null, [token], null, null, null, null, null, null);

        Assert.Equal([token], Assert.IsType<string[]>(written["age"]));
        Assert.Equal([band], read.Ages);
    }

    /// <remarks>
    /// The default order writes nothing to the address, but its token is still the select's option value.
    /// </remarks>
    [Theory]
    [InlineData(GameSort.Name, "name", null)]
    [InlineData(GameSort.Community, "community", "community")]
    [InlineData(GameSort.Playtime, "playtime", "playtime")]
    [InlineData(GameSort.Published, "published", "published")]
    public void AGamesSortIsSpelledAsPublished(GameSort sort, string token, string? inAddress)
    {
        var written = QueryState.ParametersFor(GameFilterState.Unfiltered with { Sort = sort });

        Assert.Equal(token, QueryState.SortToken(sort));
        Assert.Equal(inAddress, written["sort"]);
        Assert.Equal(sort, QueryState.ReadGameSort(token));
    }

    /// <remarks>All is the default and is written as absent.</remarks>
    [Theory]
    [InlineData(MatchMode.All, null)]
    [InlineData(MatchMode.Any, "any")]
    public void AMatchModeIsSpelledAsPublished(MatchMode mode, string? token)
    {
        var written = QueryState.ParametersFor(
            GameFilterState.Unfiltered with { MechanicsMode = mode, CategoriesMode = mode });
        var read = QueryState.ReadGames(null, null, null, null, null, null, token, token, null, null);

        Assert.Equal(token, written["mechmatch"]);
        Assert.Equal(token, written["catmatch"]);
        Assert.Equal(mode, read.MechanicsMode);
        Assert.Equal(mode, read.CategoriesMode);
    }

    /// <remarks>Tiles is the default and is written as absent.</remarks>
    [Theory]
    [InlineData(GameView.Tiles, null)]
    [InlineData(GameView.Grouped, "grouped")]
    public void AViewIsSpelledAsPublished(GameView view, string? token)
    {
        var written = QueryState.ParametersFor(GameFilterState.Unfiltered with { View = view });
        var read = QueryState.ReadGames(null, null, null, null, null, null, null, null, token, null);

        Assert.Equal(token, written["view"]);
        Assert.Equal(view, read.View);
    }

    /// <summary>A member added to any of these fails here until its spelling has a row above.</summary>
    [Fact]
    public void EveryMemberHasItsSpellingPinned()
    {
        // Each row's first argument, read from the attribute as compiled: an enum arrives as its number.
        static void Covers<T>(string theory) where T : struct, Enum =>
            Assert.Equal(
                Enum.GetValues<T>(),
                typeof(GameQueryStateTests).GetMethod(theory)!.GetCustomAttributesData()
                    .Where(a => a.AttributeType == typeof(InlineDataAttribute))
                    .Select(a => (IReadOnlyList<CustomAttributeTypedArgument>)a.ConstructorArguments[0].Value!)
                    .Select(row => (T)Enum.ToObject(typeof(T), row[0].Value!)));

        Covers<PlaytimeBand>(nameof(APlaytimeBandIsSpelledAsPublished));
        Covers<AgeBand>(nameof(AnAgeBandIsSpelledAsPublished));
        Covers<GameSort>(nameof(AGamesSortIsSpelledAsPublished));
        Covers<MatchMode>(nameof(AMatchModeIsSpelledAsPublished));
        Covers<GameView>(nameof(AViewIsSpelledAsPublished));
    }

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
