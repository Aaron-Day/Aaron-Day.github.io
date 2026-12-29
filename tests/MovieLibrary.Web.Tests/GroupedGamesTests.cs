using System.Text.Json;
using Bunit;
using Bunit.TestDoubles;
using Microsoft.Extensions.DependencyInjection;
using MovieLibrary.Core.Models;
using MovieLibrary.Web.Models;
using MovieLibrary.Web.Services;

namespace MovieLibrary.Web.Tests;

/// <summary>The games wall with expansions under the game they expand.</summary>
public class GroupedGamesTests : BunitContext
{
    private const string Grouped = "Under the game they expand";

    private sealed record Open(
        IRenderedComponent<MovieLibrary.Web.App> Cut, ManualTimeProvider Clock, BunitNavigationManager Nav);

    public GroupedGamesTests() => JSInterop.Mode = JSRuntimeMode.Loose;

    private static GameRecord Game(string handle, string? expands = null, int players = 2, bool expansion = false) =>
        new(handle, handle, "", null, players, players, [players], null, null, null, null, null, null, null,
            [], expansion || expands is not null ? [GameFilter.ExpansionCategory] : [], null, null, expands);

    /// <summary>Two expansions under one base, one base alone, and an expansion nobody holds the base of.</summary>
    private static readonly GameRecord[] Collection =
    [
        Game("alpha"),
        Game("alpha-one", expands: "alpha"),
        Game("alpha-six", expands: "alpha", players: 6),
        Game("beta"),
        Game("orphan-expansion", expansion: true),
    ];

    /// <summary>A handle naming nothing, a two-level chain, a cycle, a record hanging off it and a self-reference.</summary>
    private static readonly GameRecord[] Broken =
    [
        Game("dangling", expands: "nothing-here"),
        Game("chain-top"),
        Game("chain-middle", expands: "chain-top"),
        Game("chain-end", expands: "chain-middle"),
        Game("cycle-one", expands: "cycle-two"),
        Game("cycle-two", expands: "cycle-one"),
        Game("on-the-cycle", expands: "cycle-one"),
        Game("itself", expands: "itself"),
    ];

    private Open Render(string address, IReadOnlyList<GameRecord>? games = null)
    {
        var (clock, stub) = this.AddAnnouncerAndCatalog(StubCatalog.Json("[]"));
        stub.Serves(StubCatalog.Games, StubCatalog.Json(JsonSerializer.Serialize(games ?? Collection)));

        var cut = this.RenderAppAt(address);
        return new Open(cut, clock, Services.GetRequiredService<BunitNavigationManager>());
    }

    private Announcer Spoken() => Services.GetRequiredService<Announcer>();

    private static void Settle(Open open) => open.Clock.Advance(TimeSpan.FromHours(1));

    private static string[] Tiles(Open open) =>
        [.. open.Cut.FindAll("ul.grid > li > .tile .tile-title").Select(t => t.TextContent.Trim())];

    private static string[] Nested(Open open) =>
        [.. open.Cut.FindAll("ul.grid details .tile-title").Select(t => t.TextContent.Trim())];

    private static void Choose(Open open, string label) =>
        open.Cut.FindAll("search label").Single(l => l.TextContent.Trim() == label)
            .QuerySelector("input")!.Change("on");

    private static int WithNoBase => Collection.Count(g => g.ExpandsHandle is null);

    [Fact]
    public void AGroupedArrivalSaysHowManyGamesAndHowManyEntries()
    {
        var open = Render("/games?view=grouped");
        Settle(open);

        Assert.NotEqual(Collection.Length, WithNoBase);
        Assert.Equal(WithNoBase, Tiles(open).Length);
        Assert.Equal($"{Collection.Length} games match, in {WithNoBase} entries.", Spoken().StatusText);
        Assert.Equal($"Showing 1–{WithNoBase} of {WithNoBase} entries.", open.Cut.Find(".count").TextContent);
    }

    /// <summary>
    /// The grid counts tiles, so its noun follows WHETHER A TILE IS ACTUALLY HOLDING ANYTHING: all four
    /// places at once. Not the view -- the third row is the grouped view with a filter that leaves one game
    /// per tile, where "entries" would count a thing the page is not showing, and the announcer agrees with
    /// it: AFilteredArrivalSaysEntriesOnlyWhereTheyDifferFromGames pins that same address at "3 games match."
    /// </summary>
    [Theory]
    [InlineData("/games", "games", "Games")]
    [InlineData("/games?view=grouped", "entries", "Entries")]
    [InlineData("/games?view=grouped&q=-", "games", "Games")]
    public void TheGridNamesWhatItPages(string address, string noun, string capital)
    {
        var open = Render(address);

        Assert.EndsWith($" {noun}.", open.Cut.Find(".count").TextContent, StringComparison.Ordinal);
        Assert.Equal($"{capital} per page", open.Cut.Find("label[for=page-size]").TextContent.Trim());
        Assert.Equal(
            [$"Pagination, above the {noun}", $"Pagination, below the {noun}"],
            open.Cut.FindAll("nav.pager").Select(n => n.GetAttribute("aria-label")));
    }

    [Theory]
    [InlineData("/games?view=grouped&q=alpha", "3 games match, in 1 entry.")]
    [InlineData("/games?view=grouped&q=a", "5 games match, in 3 entries.")]
    [InlineData("/games?view=grouped&q=orphan", "1 game matches.")]
    [InlineData("/games?view=grouped&q=-", "3 games match.")]
    [InlineData("/games?q=alpha", "3 games match.")]
    public void AFilteredArrivalSaysEntriesOnlyWhereTheyDifferFromGames(string address, string sentence)
    {
        var open = Render(address);
        Settle(open);

        Assert.Equal(sentence, Spoken().StatusText);
    }

    [Theory]
    [InlineData("/games?view=grouped&players=2", "1 matching expansion for alpha")]
    [InlineData("/games?view=grouped&q=alpha", "2 matching expansions for alpha")]
    [InlineData("/games?view=grouped", "2 expansions for alpha")]
    [InlineData("/games?view=grouped&sort=playtime", "2 expansions for alpha")]
    public void ASummaryUnderAFilterCountsMatchingExpansions(string address, string summary)
    {
        var open = Render(address);

        Assert.Equal(summary, open.Cut.Find("ul.grid summary").TextContent.Trim());
    }

    [Fact]
    public void ExpansionsGoUnderTheirBaseInAClosedDisclosureBesideTheTile()
    {
        var open = Render("/games?view=grouped");

        var group = open.Cut.Find("ul.grid details");
        Assert.False(group.HasAttribute("open"));
        Assert.Equal("2 expansions for alpha", group.QuerySelector("summary")!.TextContent.Trim());
        Assert.Equal("LI", group.ParentElement!.TagName);
        Assert.Contains("tile", group.PreviousElementSibling!.ClassList);
        Assert.Equal(["alpha-one", "alpha-six"], Nested(open));
        Assert.Equal("list", group.QuerySelector("ul")!.GetAttribute("role"));
        Assert.Empty(group.QuerySelectorAll("h1, h2, h3, h4, h5, h6"));
    }

    /// <summary>One expansion, and the singular.</summary>
    [Fact]
    public void AGroupOfOneSaysOneExpansion()
    {
        var open = Render("/games?view=grouped", [Game("alpha"), Game("alpha-one", expands: "alpha")]);

        Assert.Equal("1 expansion for alpha", open.Cut.Find("ul.grid summary").TextContent.Trim());
    }

    [Theory]
    [InlineData("/games")]
    [InlineData("/games?view=grouped")]
    public void EveryGameIsOnTheWallExactlyOnce(string address)
    {
        var open = Render(address);

        Assert.Equal(
            Collection.Select(g => g.Name).Order(), open.Cut.FindAll("ul.grid .tile-title")
                .Select(t => t.TextContent.Trim()).Order());
        Assert.Equal(address.EndsWith("grouped", StringComparison.Ordinal) ? 1 : 0,
                     open.Cut.FindAll("ul.grid details").Count);
    }

    [Fact]
    public void AnExpansionWithNoBaseInTheCollectionKeepsItsOwnTile()
    {
        var open = Render("/games?view=grouped");

        Assert.Contains("orphan-expansion", Tiles(open));
    }

    [Fact]
    public void AFilterOnlyAnExpansionPassesShowsItAsItsOwnTileWithoutItsBase()
    {
        var open = Render("/games?view=grouped&players=6");
        Settle(open);

        Assert.Equal(["alpha-six"], Tiles(open));
        Assert.Empty(open.Cut.FindAll("ul.grid details"));
        Assert.Equal("1 game matches.", Spoken().StatusText);
    }

    /// <summary>A base that passes discloses only the expansions that pass too.</summary>
    [Fact]
    public void ABaseThatPassesDisclosesOnlyWhatPasses()
    {
        var open = Render("/games?view=grouped&players=2");

        Assert.Equal(["alpha", "beta", "orphan-expansion"], Tiles(open));
        Assert.Equal(["alpha-one"], Nested(open));
    }

    [Fact]
    public void HandlesTypedWronglyLoseNoRecord()
    {
        var open = Render("/games?view=grouped", Broken);

        Assert.Equal(
            Broken.Select(g => g.Name).Order(), open.Cut.FindAll("ul.grid .tile-title")
                .Select(t => t.TextContent.Trim()).Order());
    }

    [Fact]
    public void AChainGoesUnderItsTopAndACycleStandsAsTiles()
    {
        var groups = GameFilter.Arrange(Broken, GameView.Grouped, Broken)
            .ToDictionary(g => g.Game.Handle, g => g.Expansions.Select(e => e.Handle).ToArray());

        Assert.Equal(
            ["chain-top", "cycle-one", "cycle-two", "dangling", "itself", "on-the-cycle"], groups.Keys.Order());
        Assert.Equal(["chain-middle", "chain-end"], groups["chain-top"]);
        Assert.All(groups.Where(g => g.Key != "chain-top"), g => Assert.Empty(g.Value));
    }

    private static string[] Expands(Open open) =>
        [.. open.Cut.FindAll("ul.grid .tile-expands").Select(f => f.TextContent)];

    [Fact]
    public void AnExpansionShownWithoutItsBaseNamesItInTheCaption()
    {
        var open = Render("/games?view=grouped&players=6");

        var tile = open.Cut.Find("ul.grid > li > .tile");
        Assert.Equal(["Expands alpha"], Expands(open));
        Assert.Equal("Expands alpha", tile.QuerySelector(".tile-body .tile-meta > :first-child")!.TextContent);
        Assert.False(tile.QuerySelector("a")!.HasAttribute("aria-label"));
    }

    /// <remarks>
    /// The flat view, a grouped wall with every base on it, an expansion nested under a base that passed, and
    /// an expansion whose base nobody holds.
    /// </remarks>
    [Theory]
    [InlineData("/games")]
    [InlineData("/games?players=6")]
    [InlineData("/games?view=grouped")]
    [InlineData("/games?view=grouped&players=2")]
    [InlineData("/games?view=grouped&q=orphan")]
    public void NoOtherTileNamesABaseGame(string address)
    {
        var open = Render(address);

        Assert.NotEmpty(open.Cut.FindAll("ul.grid .tile"));
        Assert.Empty(Expands(open));
    }

    /// <summary>Choosing the flat view takes the line off the same tile.</summary>
    [Fact]
    public void SwitchingToTheFlatViewDropsTheBaseGamesName()
    {
        var open = Render("/games?view=grouped&players=6");

        Choose(open, "As their own tiles");

        Assert.Equal(["alpha-six"], Tiles(open));
        Assert.Empty(Expands(open));
    }

    /// <summary>
    /// With the middle of a chain filtered out the end stands alone and names the middle. A handle that
    /// names nothing gives no line.
    /// </summary>
    [Fact]
    public void ALeftOutBaseIsTheOneTheHandleNames()
    {
        var groups = GameFilter.Arrange(
                [.. Broken.Where(g => g.Handle != "chain-middle")], GameView.Grouped, Broken)
            .ToDictionary(g => g.Game.Handle, g => g.Expands);

        Assert.Equal("chain-middle", groups["chain-end"]);
        Assert.Null(groups["dangling"]);
        Assert.Null(groups["itself"]);
        Assert.Null(groups["cycle-one"]);
    }

    [Fact]
    public void TheViewRadiosAreTwoUnderAVisibleLegendAndTilesIsTheDefault()
    {
        var open = Render("/games");

        var group = open.Cut.Find("search fieldset.facet-view");
        Assert.Equal("Show expansions", group.QuerySelector("legend:not(.visually-hidden)")!.TextContent.Trim());
        Assert.Equal(["As their own tiles", Grouped],
                     group.QuerySelectorAll("label").Select(l => l.TextContent.Trim()));
        Assert.Equal([true, false], group.QuerySelectorAll("input[type=radio]").Select(i => i.HasAttribute("checked")));
    }

    /// <summary>
    /// The switch is announced by the page's count and by nothing new: no live region comes with it.
    /// </summary>
    [Fact]
    public void SwitchingTheViewSaysTheNewCountAndAddsNoLiveRegion()
    {
        var open = Render("/games");
        Settle(open);
        const string regions = "[aria-live], [role=status], [role=alert], [role=log]";
        var before = open.Cut.FindAll(regions).Count;

        // The shell's two. A region the page drew itself would be a third in one view or in both.
        Assert.Equal(["status-announcer", "alert-region"], open.Cut.FindAll("[role=status], [role=alert]").Select(r => r.Id));
        Assert.Empty(open.Cut.FindAll("main :is(" + regions + ")"));

        Choose(open, Grouped);
        Settle(open);

        Assert.Equal("games?view=grouped", open.Nav.ToBaseRelativePath(open.Nav.Uri));
        Assert.Equal($"{Collection.Length} games match, in {WithNoBase} entries.", Spoken().StatusText);
        Assert.Equal(before, open.Cut.FindAll(regions).Count);
        Assert.Empty(open.Cut.FindAll("main :is(" + regions + ")"));

        Choose(open, "As their own tiles");
        Settle(open);

        Assert.Equal("games", open.Nav.ToBaseRelativePath(open.Nav.Uri));
        Assert.Equal($"{Collection.Length} games match.", Spoken().StatusText);
    }

    [Fact]
    public void SwitchingTheViewGoesBackToPageOne()
    {
        var games = Enumerable.Range(1, 45).Select(n => Game($"game-{n:00}")).ToArray();
        var open = Render("/games?page=2&size=20", games);
        Assert.Equal("game-21", Tiles(open)[0]);

        Choose(open, Grouped);

        Assert.Equal("game-01", Tiles(open)[0]);
        Assert.DoesNotContain("page=", open.Nav.Uri, StringComparison.Ordinal);
    }
}
