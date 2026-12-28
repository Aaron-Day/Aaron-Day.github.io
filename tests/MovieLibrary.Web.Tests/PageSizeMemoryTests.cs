using Bunit;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.DependencyInjection;
using MovieLibrary.Web.Components;

namespace MovieLibrary.Web.Tests;

/// <summary>The page size the walls remember: what they show on arrival, and what a choice saves.</summary>
public class PageSizeMemoryTests : BunitContext
{
    public PageSizeMemoryTests() => JSInterop.Mode = JSRuntimeMode.Loose;

    private FakePreferenceStorage Storage => Services.GetRequiredService<FakePreferenceStorage>();

    private static string Catalog =>
        "[" + string.Join(",", Enumerable.Range(1, 150).Select(i =>
            $"{{\"i\":{i},\"k\":\"k{i}\",\"t\":\"Film {i:D4}\",\"y\":1990,\"rt\":100,\"g\":[],\"ag\":\"Drama\","
            + "\"vote\":0,\"dir\":[],\"cast\":[],\"mc\":1}")) + "]";

    /// <summary>The app at an address, over a browser that reads synchronously, as a real one does.</summary>
    private IRenderedComponent<MovieLibrary.Web.App> Open(string address, int? stored)
    {
        if (address.StartsWith("/tv", StringComparison.Ordinal)) this.AddAnnouncer();
        else this.AddAnnouncerAndCatalog(StubCatalog.Json(Catalog));

        Storage.InProcess = true;
        Storage.Json = stored is { } size ? $"{{\"v\":1,\"size\":{size}}}" : "{\"v\":1}";

        return this.RenderAppAt(address);
    }

    private static string? Picked(IRenderedComponent<MovieLibrary.Web.App> cut) =>
        cut.Find("#page-size").GetAttribute("value");

    [Theory]
    [InlineData("/movies")]
    [InlineData("/tv")]
    public void AWallOpensOnTheRememberedSizeAndSavesNothingByOpening(string address)
    {
        var cut = Open(address, 100);

        Assert.Equal("100", Picked(cut));
        Assert.Equal(0, Storage.Writes);
    }

    [Theory]
    [InlineData("/movies?page=2", "60")]
    [InlineData("/movies?size=20", "20")]
    [InlineData("/tv?page=1", "60")]
    [InlineData("/tv?size=20", "20")]
    public void AnAddressThatNamesASizeOrAPageBeatsTheRememberedSize(string address, string expected)
        => Assert.Equal(expected, Picked(Open(address, 100)));

    [Theory]
    [InlineData("/movies")]
    [InlineData("/tv")]
    public void ChoosingASizeRemembersIt(string address)
    {
        var cut = Open(address, null);

        cut.Find("#page-size").Change("40");

        Assert.Equal("40", Picked(cut));
        Assert.Contains("\"size\":40", Storage.Json, StringComparison.Ordinal);
    }

    // The default is left out of the address, so the page's own write reads back as "no size named". It must
    // not be answered with the size that was remembered a moment before.
    [Theory]
    [InlineData("/movies")]
    [InlineData("/tv")]
    public void ChoosingTheDefaultOverARememberedSizeSticks(string address)
    {
        var cut = Open(address, 100);

        cut.Find("#page-size").Change("60");

        Assert.Equal("60", Picked(cut));
        Assert.Contains("\"size\":60", Storage.Json, StringComparison.Ordinal);
    }

    // A page number without a size means the default size, so a page press has to write the remembered one.
    [Fact]
    public void PagingOnARememberedSizeKeepsItAndPutsItInTheAddress()
    {
        var cut = Open("/movies", 100);

        cut.FindAll("nav[aria-label='Pagination, above the titles'] button")
            .Single(b => b.TextContent.Trim() == "Next")
            .Click();

        Assert.Equal("100", Picked(cut));
        Assert.Equal(50, cut.FindAll("ul.grid > li").Count);
        Assert.EndsWith("/movies?page=2&size=100", Services.GetRequiredService<NavigationManager>().Uri, StringComparison.Ordinal);
    }

    // The same echo, reached without touching the size: page one of the default size is a bare address.
    [Fact]
    public void GoingBackToPageOneOfASharedLinkDoesNotChangeTheSize()
    {
        var cut = Open("/movies?page=2", 100);

        cut.FindAll("nav[aria-label='Pagination, above the titles'] button")
            .Single(b => b.TextContent.Trim() == "Previous")
            .Click();

        Assert.Equal("60", Picked(cut));
        Assert.Equal(60, cut.FindAll("ul.grid > li").Count);
    }

    [Theory]
    [InlineData("/movies", ".catalog-state p")]
    [InlineData("/tv", ".tv-state p")]
    public void ARefusedSaveKeepsTheChosenSizeOnScreenAndSaysSo(string address, string sentence)
    {
        var cut = Open(address, 100);
        Storage.Refuse = true;

        cut.Find("#page-size").Change("60");

        Assert.Equal("60", Picked(cut));
        Assert.Contains(FavoriteButton.CouldNotSave, cut.FindAll(sentence).Select(p => p.TextContent.Trim()));
    }

    // In a browser the page's own address is reported back late, after the refused write has been undone.
    [Theory]
    [InlineData("/movies")]
    [InlineData("/tv")]
    public async Task ARefusedChoiceSurvivesTheAddressReportingBackLate(string address)
    {
        var late = new DeferredNavigationManager();
        Services.AddSingleton<NavigationManager>(late);
        var cut = Open(address, 100);
        late.BootFinished();

        // A size the address carries, so that choosing the default next changes what the address says.
        cut.Find("#page-size").Change("40");
        await cut.InvokeAsync(late.Deliver);
        Storage.Refuse = true;

        cut.Find("#page-size").Change("60");
        await cut.InvokeAsync(late.Deliver);

        Assert.Equal("60", Picked(cut));
    }
}
