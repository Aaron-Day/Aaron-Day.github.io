using Bunit;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.DependencyInjection;
using MovieLibrary.Web.Models;
using MovieLibrary.Web.Pages;
using MovieLibrary.Web.Services;

namespace MovieLibrary.Web.Tests;

/// <summary>The view the games wall remembers: what it shows on arrival, and what a choice saves.</summary>
public class GameViewMemoryTests : BunitContext
{
    private const string Grouped = "Under the game they expand";
    private const string Tiles = "As their own tiles";

    /// <summary>61 games with nothing under them and one with an expansion: two pages of the default size.</summary>
    private static readonly string Collection = System.Text.Json.JsonSerializer.Serialize(
        Enumerable.Range(1, 62).Select(n => new
        {
            Name = $"Game {n:000}", Handle = $"game-{n:000}", ImageUrl = "",
            PlayerCounts = new[] { 2 }, Mechanics = Array.Empty<string>(), Categories = Array.Empty<string>(),
            ExpandsHandle = n == 62 ? "game-001" : null,
        }));

    private const string StoredGrouped = """{"v":1,"view":"grouped"}""";

    public GameViewMemoryTests() => JSInterop.Mode = JSRuntimeMode.Loose;

    private FakePreferenceStorage Storage => Services.GetRequiredService<FakePreferenceStorage>();

    private ManualTimeProvider clock = null!;

    /// <summary>The app at an address, over a browser that reads synchronously, as a real one does.</summary>
    private static IRenderedComponent<MovieLibrary.Web.App> Open(
        GameViewMemoryTests context, string address, string? stored)
    {
        var (time, stub) = context.AddAnnouncerAndCatalog(StubCatalog.Json("[]"));
        stub.Serves(StubCatalog.Games, StubCatalog.Json(Collection));
        context.clock = time;

        context.Storage.InProcess = true;
        context.Storage.Json = stored;

        return context.RenderAppAt(address);
    }

    private IRenderedComponent<MovieLibrary.Web.App> Open(string address, string? stored = StoredGrouped) =>
        Open(this, address, stored);

    private static string Checked(IRenderedComponent<MovieLibrary.Web.App> cut) =>
        cut.FindAll(".facet-view label")
            .Single(l => l.QuerySelector("input")!.HasAttribute("checked")).TextContent.Trim();

    private static void Choose(IRenderedComponent<MovieLibrary.Web.App> cut, string label) =>
        cut.FindAll(".facet-view label").Single(l => l.TextContent.Trim() == label)
            .QuerySelector("input")!.Change("on");

    private static void Press(IRenderedComponent<MovieLibrary.Web.App> cut, string label) =>
        cut.FindAll("nav.pager button").First(b => b.TextContent.Trim() == label).Click();

    private string Address() =>
        new Uri(Services.GetRequiredService<NavigationManager>().Uri).PathAndQuery;

    /// <summary>
    /// A SECOND app with its own store, given only the bytes the first one left in the browser: the same
    /// store read again would answer from memory whether or not anything was written.
    /// </summary>
    [Theory]
    [InlineData(null, Grouped)]
    [InlineData(StoredGrouped, Tiles)]
    public void AChosenViewIsThereOnTheNextVisit(string? before, string chosen)
    {
        Choose(Open("/games", before), chosen);

        using var later = new GameViewMemoryTests();
        var cut = Open(later, "/games", Storage.Json);

        Assert.Equal(chosen, Checked(cut));
        Assert.Equal(chosen == Grouped, cut.FindAll("ul.grid details").Count > 0);
    }

    [Theory]
    [InlineData("/games", Grouped)]
    [InlineData("/games?q=Game", Grouped)]
    [InlineData("/games?size=100", Grouped)]
    [InlineData("/games?page=1", Tiles)]
    [InlineData("/games?page=2", Tiles)]
    [InlineData("/games?view=", Tiles)]
    [InlineData("/games?view=unknown", Tiles)]
    [InlineData("/games?view=tiles", Tiles)]
    public void AnAddressThatNamesAViewOrAPageBeatsTheRememberedView(string address, string expected)
        => Assert.Equal(expected, Checked(Open(address)));

    [Theory]
    [InlineData(null)]
    [InlineData("""{"v":1,"view":"tiles"}""")]
    public void ALinkToTheGroupedViewOpensGroupedAndSavesNothing(string? stored)
    {
        Assert.Equal(Grouped, Checked(Open("/games?view=grouped", stored)));
        Assert.Equal(0, Storage.Writes);
    }

    /// <summary>The wall arrives grouped and says so once, as an arrival, with no change announced after.</summary>
    [Fact]
    public void ARememberedViewIsThereAtTheOpeningAndAnnouncesNoChange()
    {
        var cut = Open("/games");
        var announcer = Services.GetRequiredService<Announcer>();
        var said = new List<string>();
        announcer.Changed += () => said.Add(announcer.StatusText);
        clock.Advance(TimeSpan.FromHours(1));
        clock.Advance(TimeSpan.FromHours(1));

        Assert.Equal(Grouped, Checked(cut));
        Assert.Equal([Games.CountSentence(62, 61)], said.Where(s => s.Length > 0).Distinct());
        Assert.Equal(0, Storage.Writes);
    }

    /// <summary>
    /// A page with no view token is a page of the default view, so a page press on a remembered view has to
    /// name the view, or the wall would drop it on reading its own address back.
    /// </summary>
    [Fact]
    public void PagingOnARememberedViewKeepsItAndPutsItInTheAddress()
    {
        var cut = Open("/games");

        Press(cut, "Next");

        Assert.Equal("/games?page=2&view=grouped", Address());
        Assert.Equal(Grouped, Checked(cut));
        Assert.Equal("Showing 61\u201361 of 61 entries.", cut.Find("p.count").TextContent.Trim());
        Assert.Equal(0, Storage.Writes);
    }

    [Fact]
    public void ChoosingASizeOnARememberedViewPutsTheViewInTheAddress()
    {
        var cut = Open("/games");

        cut.Find("#page-size").Change("100");

        Assert.Equal("/games?size=100&view=grouped", Address());
        Assert.Equal(Grouped, Checked(cut));
    }

    [Fact]
    public void ChoosingTheDefaultOverARememberedViewSticks()
    {
        var cut = Open("/games");

        Choose(cut, Tiles);

        Assert.Equal("/games", Address());
        Assert.Equal(Tiles, Checked(cut));
        Assert.Contains("\"view\":\"tiles\"", Storage.Json, StringComparison.Ordinal);
    }

    [Fact]
    public void ARefusedSaveKeepsTheChosenViewOnScreenAndSaysSo()
    {
        var cut = Open("/games");
        Storage.Refuse = true;

        Choose(cut, Tiles);

        Assert.Equal(Tiles, Checked(cut));
        Assert.Contains(
            MovieLibrary.Web.Components.FavoriteButton.CouldNotSave,
            cut.FindAll(".games-state p").Select(p => p.TextContent.Trim()));
    }
}
