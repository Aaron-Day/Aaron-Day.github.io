using System.Net;
using MovieLibrary.Web.Models;

namespace MovieLibrary.Web.Tests;

/// <summary>
/// What <c>CatalogService</c> guarantees for the board games. Every catalog here is written in this file:
/// no test reads the published one.
/// </summary>
public class GamesCatalogTests : IDisposable
{
    private readonly StubCatalog stub = new();

    /// <summary>
    /// The same sweep <see cref="CatalogServiceTests"/> makes, and for the same reason: the service catches
    /// broadly, so a request for an unscripted path would otherwise pass as an ordinary failure.
    /// </summary>
    public void Dispose()
    {
        Assert.Empty(stub.Unscripted);
        GC.SuppressFinalize(this);
    }

    private const string OneExpansion =
        """
        [{"Name":"Azul: An Add-On","Handle":"azul-an-add-on","ImageUrl":"https://e.test/a.jpg",
          "YearPublished":2017,"MinPlayers":null,"MaxPlayers":null,"PlayerCounts":[2,3,4],"MinPlaytime":30,
          "MaxPlaytime":45,"MinAge":8,"Description":null,"AverageRating":4.1,"AverageLearningComplexity":null,
          "AverageStrategyComplexity":null,"Mechanics":["Tile Placement"],"Categories":["Expansion"],
          "RulesUrl":null,"OfficialUrl":null,"ExpandsHandle":"azul"}]
        """;

    [Fact]
    public async Task TheGamesFileIsReadAsABareArrayLikeTheOtherTwoCatalogues()
    {
        var service = stub.Serves(StubCatalog.Games, StubCatalog.Json(OneExpansion)).Service();

        var result = await service.GetGamesAsync();

        Assert.Equal(CatalogState.Ready, result.State);
        var game = Assert.Single(result.Value);
        Assert.Equal("Azul: An Add-On", game.Name);
        Assert.Equal("azul", game.ExpandsHandle);
        Assert.Null(game.MinPlayers);
        Assert.Equal(["Tile Placement"], game.Mechanics);
    }

    [Fact]
    public async Task AFailedFetchGivesAnEmptyListAndSaysItFailed()
    {
        var service = stub.Serves(StubCatalog.Games, StubCatalog.Status(HttpStatusCode.NotFound)).Service();

        var result = await service.GetGamesAsync();

        Assert.Equal(CatalogState.Failed, result.State);
        Assert.Empty(result.Value);
    }

    [Fact]
    public async Task AFailureIsNotCachedSoTryingAgainFetchesAgain()
    {
        var service = stub.Serves(StubCatalog.Games,
            StubCatalog.Status(HttpStatusCode.NotFound), StubCatalog.Json(OneExpansion)).Service();

        await service.GetGamesAsync();
        var second = await service.GetGamesAsync();

        Assert.Equal(CatalogState.Ready, second.State);
        Assert.Equal(2, stub.RequestsFor(StubCatalog.Games));
    }

    [Fact]
    public async Task TheFetchIsSharedSoTwoComponentsDoNotBothDownloadIt()
    {
        var gate = new StubCatalog.Gate();
        var service = stub.Serves(StubCatalog.Games, gate.Holding(StubCatalog.Json("[]"))).Service();

        // Both calls are made while the first fetch is still in flight.
        var first = service.GetGamesAsync();
        var second = service.GetGamesAsync();
        gate.Open();
        await Task.WhenAll(first, second);

        Assert.Equal(1, stub.RequestsFor(StubCatalog.Games));
    }
}
