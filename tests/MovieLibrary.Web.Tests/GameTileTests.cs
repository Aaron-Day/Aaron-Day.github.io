using AngleSharp.Dom;
using Bunit;
using MovieLibrary.Core.Models;
using MovieLibrary.Web.Components;
using MovieLibrary.Web.Models;
using MovieLibrary.Web.Services;

namespace MovieLibrary.Web.Tests;

/// <summary>
/// A board game's tile: the caption facts, and the square box its art sits in. What needs layout, the
/// rendered shape and whether the caption wraps, is not provable here; the stylesheet rules are.
/// </summary>
public class GameTileTests : BunitContext
{
    public GameTileTests() => this.AddLocalOnlyFields();

    private static GameRecord Game(
        double? rating = 3.7, int[]? players = null, int? playtime = 90, int? year = 2017,
        int? fewest = 2, int? most = 4) =>
        new("Gloomhaven", "gloomhaven", "https://example.invalid/provenance.jpg", year, fewest, most,
            players ?? [2, 3, 4], 60, playtime, 14, null, rating, null, null, [], [], null, null);

    private IRenderedComponent<PosterTile> RenderTile(GameRecord game, int? own = null) =>
        Render<PosterTile>(p => p.Add(x => x.Tile, TileView.ForGame(game, own)));

    private static string[] Captions(IRenderedComponent<PosterTile> cut) =>
        [.. cut.FindAll(".tile-meta > span").Select(e => e.ClassName + "=" + e.TextContent)];

    [Fact]
    public void AFullyPopulatedGameCarriesItsThreeFactsInOrder()
    {
        Assert.Equal(
            ["tile-players=2 to 4 players", "tile-playtime=90 minutes", "tile-community-rating=Community 7.4/10"],
            Captions(RenderTile(Game())));
    }

    [Theory]
    [InlineData(3.7, "Community 7.4/10")]
    [InlineData(5.0, "Community 10.0/10")]
    [InlineData(1.6666666666666665, "Community 3.3/10")]
    public void TheRatingIsShownOutOfTenAndNeverAsStored(double stored, string expected)
    {
        var cut = RenderTile(Game(rating: stored));

        Assert.Equal(expected, cut.Find(".tile-community-rating").TextContent);
        Assert.Empty(cut.FindAll(".tile-rating"));
    }

    [Theory]
    [InlineData(null)]
    [InlineData(0d)]
    [InlineData(-1d)]
    public void AnUnratedGameRendersNoRatingFactAtAll(double? stored)
    {
        var cut = RenderTile(Game(rating: stored));

        Assert.Equal(["tile-players=2 to 4 players", "tile-playtime=90 minutes"], Captions(cut));
    }

    [Theory]
    [InlineData(new[] { 2 }, "2 players")]
    [InlineData(new[] { 1 }, "1 player")]
    [InlineData(new[] { 1, 2 }, "1 to 2 players")]
    [InlineData(new[] { 2, 4, 6 }, "6 players")] // a gap: no published record has one
    public void ThePlayersFactNeverPromisesACountTheListLacks(int[] counts, string expected)
    {
        var cut = RenderTile(Game(players: counts));

        Assert.Equal(expected, cut.Find(".tile-players").TextContent);
    }

    [Fact]
    public void ThePlayersFactIsReadFromTheListAndNotTheTwoBounds()
    {
        var cut = RenderTile(Game(players: [3, 4], fewest: 2, most: 12));

        Assert.Equal("3 to 4 players", cut.Find(".tile-players").TextContent);
    }

    [Fact]
    public void AGameWithNoPlayerCountsRendersNoPlayersFact()
    {
        Assert.Empty(RenderTile(Game(players: [])).FindAll(".tile-players"));
    }

    [Theory]
    [InlineData(null)]
    [InlineData(0)]
    public void AGameWithNoPlaytimeRendersNoPlaytimeFact(int? longest)
    {
        var cut = RenderTile(Game(playtime: longest));

        Assert.Equal(["tile-players=2 to 4 players", "tile-community-rating=Community 7.4/10"], Captions(cut));
    }

    [Theory]
    [InlineData(8, "Your 8/10")]
    [InlineData(0, "Your 0/10")]
    public void TheOwnersScoreReplacesTheCommunityOne(int score, string expected)
    {
        var cut = RenderTile(Game(), own: score);

        Assert.Equal(
            ["tile-players=2 to 4 players", "tile-playtime=90 minutes", "tile-own-rating=" + expected],
            Captions(cut));
    }

    [Fact]
    public void TheArtIsTheCommittedThumbnailInASquareBox()
    {
        var img = RenderTile(Game()).Find("img");

        Assert.Equal("img/games/gloomhaven.webp", img.GetAttribute("src"));
        Assert.Equal("342", img.GetAttribute("width"));
        Assert.Equal("342", img.GetAttribute("height"));
        Assert.Equal("", img.GetAttribute("alt"));
        Assert.Equal("box-art", img.ClassName);
    }

    [Fact]
    public void APosterTileIsNotSquared()
    {
        var film = new MovieRecord(807, "807-110", "Se7en", 1995, 110, "/se7en.jpg", null, [], "Thriller", 8.4,
            [], null, null, [], null, null, 0.95);

        var img = Render<PosterTile>(p => p.Add(x => x.Tile, TileView.ForFilm(film, own: null))).Find("img");

        Assert.False(img.HasAttribute("class"));
        Assert.Equal("513", img.GetAttribute("height"));
    }

    [Fact]
    public void TheTileLinksToTheGameAndIsNamedByItsVisibleTextAlone()
    {
        var cut = RenderTile(Game());
        var anchor = cut.Find("a.tile-body");

        Assert.Equal("games/gloomhaven", anchor.GetAttribute("href"));
        Assert.Equal(
            ["Gloomhaven", "2017", "2 to 4 players", "90 minutes", "Community 7.4/10"],
            anchor.Descendants<IText>().Select(t => t.Text.Trim()).Where(t => t.Length > 0));
        Assert.Empty(cut.FindAll("[aria-label], [aria-labelledby], [title]"));
    }

    [Fact]
    public void AGameWithNoYearRendersNoYearElement()
    {
        Assert.Empty(RenderTile(Game(year: null)).FindAll(".tile-year"));
    }

    /// <remarks>Two per tile on a wall: the link, and whatever one control its slot is given.</remarks>
    [Fact]
    public void AGameTileAddsNoControlOfItsOwnBesideItsLinkAndItsSlot()
    {
        var cut = Render<PosterTile>(p => p
            .Add(x => x.Tile, TileView.ForGame(Game(), own: null))
            .Add(x => x.ActionSlot, "<button type=\"button\">Favorite</button>"));

        Assert.Equal(2, MarkupRules.InteractiveElements(MarkupRules.Parse(cut.Markup)).Count());
    }

    /// <remarks>The wall's own component in the slot: the star is a sibling of the link and never inside it.</remarks>
    [Fact]
    public void AStarredGameTileHoldsOnlyItsBodyAndTheControl()
    {
        this.AddPreferences();
        var game = Game();

        var cut = Render<PosterTile>(p => p
            .Add(x => x.Tile, TileView.ForGame(game, own: null))
            .Add<FavoriteButton>(x => x.ActionSlot, star => star
                .Add(c => c.Kind, TitleKind.Game)
                .Add(c => c.Key, game.Handle)
                .Add(c => c.TmdbId, 0)
                .Add(c => c.Title, game.Name)
                .Add(c => c.Year, game.YearPublished)));

        Assert.Equal(["tile-body", "tile-fav"], cut.FindAll(".tile > *").Select(e => e.ClassList[0]));
    }

    /// <remarks>
    /// 99 is the source's stand-in for no ceiling. The fewest count is the record's own, so it is 1 where the
    /// record says 1. The last two rows sit on either side of <c>GameText.LargestCeilingPrinted</c>.
    /// </remarks>
    [Theory]
    [InlineData(2, 99, "2 or more players")]
    [InlineData(1, 99, "1 or more players")]
    [InlineData(4, 30, "4 to 30 players")]
    [InlineData(4, 31, "4 or more players")]
    public void AGameWithNoCeilingNamesItsFewestAndNoLargest(int fewest, int most, string expected)
    {
        var cut = RenderTile(Game(players: [.. Enumerable.Range(fewest, most - fewest + 1)]));

        Assert.Equal(expected, cut.Find(".tile-players").TextContent);
    }

    [Theory]
    [InlineData(new[] { 99 })]
    [InlineData(new[] { 98, 99 })]
    public void AListWhollyAboveTheCeilingSaysNothing(int[] counts)
    {
        Assert.Empty(RenderTile(Game(players: counts)).FindAll(".tile-players"));
    }

    /// <remarks>
    /// "3 or more" would promise 4, which the players filter refuses, and the largest count is not one to
    /// print.
    /// </remarks>
    [Fact]
    public void AListWithAGapAndNoCeilingSaysNothing()
    {
        Assert.Empty(RenderTile(Game(players: [3, 99])).FindAll(".tile-players"));
    }

    [Fact]
    public void TheSquareBoxFitsTheArtWholeAndCoversThePlaceholderToo()
    {
        var css = WebRoot.Read("Components", "PosterTile.razor.css");

        Assert.Matches(
            @"\.tile img\.box-art,\s*\.tile \.poster-placeholder\.box-art\s*\{\s*height:\s*auto;\s*"
            + @"aspect-ratio:\s*1\s*/\s*1;\s*object-fit:\s*contain;\s*\}",
            css);
    }

    [Fact]
    public void AGamesCaptionFactsAreAllowedToWrap()
    {
        Assert.Matches(
            @"\.tile-meta > \.tile-expands,\s*\.tile-meta > \.tile-players,\s*\.tile-meta > \.tile-playtime,\s*"
            + @"\.tile-meta > \.tile-community-rating\s*\{\s*white-space:\s*normal;",
            WebRoot.Read("Components", "PosterTile.razor.css"));
    }
}
