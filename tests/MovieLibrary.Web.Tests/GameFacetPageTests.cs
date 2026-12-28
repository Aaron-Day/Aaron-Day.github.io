using Bunit;
using Bunit.TestDoubles;
using Microsoft.Extensions.DependencyInjection;
using MovieLibrary.Web.Pages;
using MovieLibrary.Web.Services;

namespace MovieLibrary.Web.Tests;

/// <summary>The games panel on the wall, in the real app: what a press does to the tiles, the address and what is said.</summary>
public class GameFacetPageTests : BunitContext
{
    private sealed record Open(
        IRenderedComponent<MovieLibrary.Web.App> Cut, ManualTimeProvider Clock, BunitNavigationManager Nav);

    public GameFacetPageTests() => JSInterop.Mode = JSRuntimeMode.Loose;

    private Open Render(string address = "/games")
    {
        var (clock, stub) = this.AddAnnouncerAndCatalog(StubCatalog.Json("[]"));
        stub.Serves(StubCatalog.Games, AnnouncerTestExtensions.GamesResponder(CatalogOutcome.Ready));

        var cut = this.RenderAppAt(address);
        return new Open(cut, clock, Services.GetRequiredService<BunitNavigationManager>());
    }

    private Announcer Spoken() => Services.GetRequiredService<Announcer>();

    private static void Settle(Open open) => open.Clock.Advance(TimeSpan.FromHours(1));

    private static string[] Names(Open open) =>
        [.. open.Cut.FindAll("ul.grid .tile-title").Select(t => t.TextContent.Trim())];

    private static string Relative(Open open) => open.Nav.ToBaseRelativePath(open.Nav.Uri);

    private static void Tick(Open open, string label, bool on = true) =>
        open.Cut.FindAll("search label").Single(l => l.TextContent.Trim() == label)
            .QuerySelector("input")!.Change(on);

    private static void Choose(Open open, string label) =>
        open.Cut.FindAll("search label").Single(l => l.TextContent.Trim() == label)
            .QuerySelector("input")!.Change("on");

    private static void Type(Open open, string text) => open.Cut.Find("#q").Input(text);

    [Fact]
    public void ATickNarrowsTheWallWritesTheAddressAndSaysTheCount()
    {
        var open = Render();
        Settle(open);

        Tick(open, "Tile Placement");
        Settle(open);

        Assert.Equal(["Azul", "Azul: An Add-On"], Names(open));
        Assert.Equal("games?mechanic=Tile%20Placement", Relative(open));
        Assert.Equal("2 games match.", Spoken().StatusText);
    }

    /// <summary>The category that is a kind of record is not offered as one.</summary>
    [Fact]
    public void ExpansionIsNotACategory()
    {
        var open = Render();

        Assert.DoesNotContain(
            "Expansion", open.Cut.FindAll("search label").Select(l => l.TextContent.Trim()));
    }

    [Fact]
    public void AllOfAndAnyOfDifferWithTwoTicks()
    {
        var open = Render();
        Tick(open, "Tile Placement");
        Tick(open, "Set Collection");

        Assert.Equal(["Azul"], Names(open));

        Choose(open, "Any of the selected mechanics");
        Settle(open);

        Assert.Equal(["Azul", "Azul: An Add-On"], Names(open));
        Assert.Contains("mechmatch=any", Relative(open), StringComparison.Ordinal);
        Assert.Equal("2 games match.", Spoken().StatusText);
    }

    /// <summary>
    /// With one value or none ticked the two modes match the same games, so the switch is written to the
    /// address and nothing is said.
    /// </summary>
    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    public void SwitchingTheModeOverFewerThanTwoValuesAnnouncesNothing(int ticked)
    {
        var open = Render();
        Tick(open, "Tile Placement");
        Tick(open, "Set Collection");
        Tick(open, "Set Collection", on: false);
        if (ticked == 0) Tick(open, "Tile Placement", on: false);
        Settle(open);

        // A marker, so that silence is told apart from the same count said twice.
        Spoken().Status("marker");
        Settle(open);

        Choose(open, "Any of the selected mechanics");
        Settle(open);

        Assert.Contains("mechmatch=any", Relative(open), StringComparison.Ordinal);
        Assert.Equal("marker", Spoken().StatusText);
    }

    /// <summary>
    /// A mode switch over one ticked value shows the same games, so the reader stays on his page. A name no
    /// game carries is not a second value. A new order or a new selection goes back to page 1.
    /// </summary>
    [Theory]
    [InlineData("mechanic=Tile%20Placement&", "mode", true, "mechmatch=any")]
    [InlineData("mechanic=Tile%20Placement&mechanic=Renamed%20Away&", "mode", true, "mechmatch=any")]
    [InlineData("", "mode", true, "mechmatch=any")]
    [InlineData("mechanic=Tile%20Placement&", "sort", false, "sort=published")]
    [InlineData("mechanic=Tile%20Placement&", "tick", false, "players=2")]
    public void AModeSwitchThatChangesNothingKeepsThePage(string query, string press, bool kept, string written)
    {
        var games = Enumerable.Range(1, 45).Select(n =>
            $$"""
            {"Name":"Game {{n:00}}","Handle":"game-{{n:00}}","ImageUrl":"","MinPlayers":2,"MaxPlayers":2,
             "PlayerCounts":[2],"Mechanics":["Second","Tile Placement"],"Categories":[]}
            """);
        var (clock, stub) = this.AddAnnouncerAndCatalog(StubCatalog.Json("[]"));
        stub.Serves(StubCatalog.Games, StubCatalog.Json($"[{string.Join(',', games)}]"));

        // The radios are drawn once two boxes have been ticked together, so start with two and drop one.
        var cut = this.RenderAppAt("/games?mechanic=Tile%20Placement&mechanic=Second");
        var open = new Open(cut, clock, Services.GetRequiredService<BunitNavigationManager>());
        open.Nav.NavigateTo($"games?{query}page=2&size=20");
        open.Cut.WaitForAssertion(() => Assert.Equal("Game 21", Names(open)[0]));

        if (press == "sort") open.Cut.Find("#sort").Change("published");
        else if (press == "tick") Tick(open, "2 players");
        else Choose(open, "Any of the selected mechanics");

        Assert.Contains(written, Relative(open), StringComparison.Ordinal);
        Assert.Equal(kept, Relative(open).Contains("page=2", StringComparison.Ordinal));
        Assert.Equal(kept ? "Game 21" : "Game 01", Names(open)[0]);
    }

    /// <remarks>Padded and typed against the same text arriving in a link.</remarks>
    [Fact]
    public void ATypedQueryWithSpacesAroundItMatchesWhatItsLinkMatches()
    {
        var open = Render();

        Type(open, "  azul  ");
        open.Clock.Advance(TimeSpan.FromMilliseconds(Games.FilterDebounceMs));

        open.Cut.WaitForAssertion(() => Assert.Equal("games?q=azul", Relative(open)));
        var typed = Names(open);

        // The same spaces, encoded, in a link.
        open.Nav.NavigateTo("games");
        open.Nav.NavigateTo("games?q=%20%20azul%20%20");

        Assert.Equal(["Azul", "Azul: An Add-On"], typed);
        Assert.Equal(typed, Names(open));
    }

    [Fact]
    public void ALinkFillsTheSearchBoxAndItsBoxes()
    {
        var open = Render("/games?q=azul&players=2");

        Assert.Equal("azul", open.Cut.Find("#q").GetAttribute("value"));
        Assert.True(open.Cut.FindAll("search label").Single(l => l.TextContent.Trim() == "2 players")
            .QuerySelector("input")!.HasAttribute("checked"));
    }

    /// <summary>
    /// Nothing is left in force after Clear all filters: not a ticked box, not the address, and not text
    /// still in the search box for the next press to apply.
    /// </summary>
    [Fact]
    public void ClearAllLeavesNoFilterToComeBack()
    {
        var open = Render("/games?mechanic=Trick-taking&mechanic=Renamed%20Away&sort=playtime&view=grouped");
        Type(open, "zzz");
        open.Clock.Advance(TimeSpan.FromMilliseconds(Games.FilterDebounceMs));
        open.Cut.WaitForAssertion(() => Assert.Empty(Names(open)));

        open.Cut.Find(".no-match button").Click();

        Assert.Equal("games?sort=playtime&view=grouped", Relative(open));
        Assert.Equal(4, Names(open).Length);
        Assert.Equal(string.Empty, open.Cut.Find("#q").GetAttribute("value"));
        Assert.DoesNotContain(open.Cut.FindAll("search input[type=checkbox]"), i => i.HasAttribute("checked"));

        Tick(open, "3 players");

        Assert.Equal("games?sort=playtime&view=grouped&players=3", Relative(open));
        Assert.Equal(["Azul", "The Crew"], Names(open));
    }

    [Fact]
    public void ClearAllPutsFocusOnTheSearchBox()
    {
        var open = Render("/games?q=zzz");

        open.Cut.Find(".no-match button").Click();

        var search = (Microsoft.AspNetCore.Components.ElementReference)typeof(Components.GameFacetPanel)
            .GetField("search", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!
            .GetValue(open.Cut.FindComponent<Components.GameFacetPanel>().Instance)!;

        var focus = JSInterop.VerifyFocusAsyncInvoke();
        Assert.Equal(search.Id, ((Microsoft.AspNetCore.Components.ElementReference)focus.Arguments[0]!).Id);
    }

    [Fact]
    public void AFacetPressKeepsAMechanicNoGameCarriesInTheAddress()
    {
        var open = Render("/games?mechanic=Renamed%20Away");

        Tick(open, "Tile Placement");

        Assert.Equal("games?mechanic=Renamed%20Away&mechanic=Tile%20Placement", Relative(open));
        Assert.Equal(["Azul", "Azul: An Add-On"], Names(open));
    }
}
