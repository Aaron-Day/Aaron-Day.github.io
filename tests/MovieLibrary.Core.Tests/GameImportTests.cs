using MovieLibrary.Core.Games;

namespace MovieLibrary.Core.Tests;

public class GameImportTests
{
    private const string OneRealRecord = """
        {"Games":[{
          "Mechanics":["Card Drafting","Hand Management"],
          "Categories":["Card Game","Post-Apocalyptic"],
          "MinPlayersBest":-1,"MaxPlayersBest":-1,
          "BggId":192458,"Upc":"5902560380095","Expansions":[],
          "Id":"OfW8SkMrMy","Name":"51st State: Master Set","Handle":"51st-state-master-set",
          "AtlasUrl":"https://www.boardgameatlas.com/game/OfW8SkMrMy/51st-state-master-set",
          "YearPublished":2016,"MinPlayers":1,"MaxPlayers":4,
          "MinPlaytime":60,"MaxPlaytime":90,"MinAge":14,
          "PlayerCounts":[1,2,3,4],"Description":"",
          "ImageUrl":"https://s3-us-west-1.amazonaws.com/5cc.images/games/uploaded/x.jpg",
          "RulesUrl":"http://portalgames.pl/files/rules/EN_51_RULEBOOK.pdf",
          "OfficialUrl":"https://portalgames.pl/en/all-game-list/51st-state-master-set/",
          "AverageRating":3.723478835978837,
          "AverageLearningComplexity":0,"AverageStrategyComplexity":0,
          "Players":"1-4 Players","Playtime":"60-90 Minutes"
        }],"Count":1}
        """;

    [Fact]
    public void ItKeepsTheEighteenFieldsThatCarrySomething()
    {
        var game = Assert.Single(GameImport.From(OneRealRecord));

        Assert.Equal("51st State: Master Set", game.Name);
        Assert.Equal("51st-state-master-set", game.Handle);
        Assert.Equal(2016, game.YearPublished);
        Assert.Equal(1, game.MinPlayers);
        Assert.Equal(4, game.MaxPlayers);
        Assert.Equal(60, game.MinPlaytime);
        Assert.Equal(90, game.MaxPlaytime);
        Assert.Equal(14, game.MinAge);
        Assert.Equal([1, 2, 3, 4], game.PlayerCounts);
        Assert.Equal(["Card Drafting", "Hand Management"], game.Mechanics);
        Assert.Equal(3.723478835978837, game.AverageRating);
        Assert.Equal(["Card Game", "Post-Apocalyptic"], game.Categories);
        Assert.Equal("http://portalgames.pl/files/rules/EN_51_RULEBOOK.pdf", game.RulesUrl);
        Assert.Equal("https://portalgames.pl/en/all-game-list/51st-state-master-set/", game.OfficialUrl);
    }

    private const string Campaign = "utm_source=boardgameatlas.com&utm_medium=search&utm_campaign=bga_ads";

    private static string? PublishedOfficialUrl(string sourceUrl)
    {
        var source = OneRealRecord.Replace(
            "\"OfficialUrl\":\"https://portalgames.pl/en/all-game-list/51st-state-master-set/\"",
            $"\"OfficialUrl\":\"{sourceUrl}\"");

        return Assert.Single(GameImport.From(source)).OfficialUrl;
    }

    [Fact]
    public void TheDeadSitesCampaignParametersAreNotPublished()
    {
        var published = PublishedOfficialUrl(
            "https://portalgames.pl/en/all-game-list/51st-state-master-set/?" + Campaign);

        Assert.Equal("https://portalgames.pl/en/all-game-list/51st-state-master-set/", published);
    }

    [Fact]
    public void AUrlWithNoQueryIsPublishedAsItStands()
    {
        const string url = "https://portalgames.pl/en/all-game-list/51st-state-master-set/";

        Assert.Equal(url, PublishedOfficialUrl(url));
    }

    [Fact]
    public void AParameterTheDestinationReadsSurvivesTheStripping()
    {
        var published = PublishedOfficialUrl(
            "https://www.kickstarter.com/projects/coe/tiny-epic-vikings?ref=discovery_category_newest&" + Campaign);

        Assert.Equal(
            "https://www.kickstarter.com/projects/coe/tiny-epic-vikings?ref=discovery_category_newest",
            published);
    }

    [Fact]
    public void AFragmentAfterTheQuerySurvivesTheStripping()
    {
        var published = PublishedOfficialUrl("https://e.test/game?" + Campaign + "#rules");

        Assert.Equal("https://e.test/game#rules", published);
    }

    [Theory]
    // Both are real: the scrape appended to the end of the string, which put the campaign inside the fragment.
    [InlineData(
        "https://store.greaterthangames.com/sentinels-of-the-multiverse-oblivaeon.html#product-details-tab-description")]
    [InlineData("https://www.elfcreekgames.com/products/atlantis-rising#")]
    public void ACampaignAppendedAfterAFragmentIsStrippedAndTheFragmentKept(string url)
    {
        Assert.Equal(url, PublishedOfficialUrl(url + "?" + Campaign));
    }

    [Fact]
    public void AZeroComplexityIsAbsenceAndNotAScoreOfZero()
    {
        var game = Assert.Single(GameImport.From(OneRealRecord));

        // Both scales start at 1.00 in the real data, so a stored 0 would read as a very low score.
        Assert.Null(game.AverageLearningComplexity);
        Assert.Null(game.AverageStrategyComplexity);
    }

    [Fact]
    public void AnEmptyDescriptionBecomesNullSoNoRowIsDrawnForIt()
    {
        var game = Assert.Single(GameImport.From(OneRealRecord));

        Assert.Null(game.Description);
    }

    [Fact]
    public void AZeroRatingIsAbsenceToo()
    {
        var source = OneRealRecord.Replace("\"AverageRating\":3.723478835978837", "\"AverageRating\":0");

        var game = Assert.Single(GameImport.From(source));

        Assert.Null(game.AverageRating);
    }

    [Fact]
    public void AnAddOnWithNoPlayerCountOfItsOwnCarriesNoPlayerBounds()
    {
        // 9 of the real 308 are booster or expansion packs: MinPlayers, MaxPlayers and PlayerCounts
        // are all empty, because the pack is played with whatever its base game seats. Passing the
        // zeroes through would publish nine games that take no players.
        var source = OneRealRecord
            .Replace("\"MinPlayers\":1", "\"MinPlayers\":0")
            .Replace("\"MaxPlayers\":4", "\"MaxPlayers\":0")
            .Replace("\"PlayerCounts\":[1,2,3,4]", "\"PlayerCounts\":[]");

        var game = Assert.Single(GameImport.From(source));

        Assert.Null(game.MinPlayers);
        Assert.Null(game.MaxPlayers);
        Assert.Empty(game.PlayerCounts);
    }

    [Fact]
    public void AZeroYearAgeOrPlaytimeIsAbsence()
    {
        var source = OneRealRecord
            .Replace("\"YearPublished\":2016", "\"YearPublished\":0")
            .Replace("\"MinAge\":14", "\"MinAge\":0")
            .Replace("\"MinPlaytime\":60", "\"MinPlaytime\":0")
            .Replace("\"MaxPlaytime\":90", "\"MaxPlaytime\":0");

        var game = Assert.Single(GameImport.From(source));

        Assert.Null(game.YearPublished);
        Assert.Null(game.MinAge);
        Assert.Null(game.MinPlaytime);
        Assert.Null(game.MaxPlaytime);
    }

    [Fact]
    public void NothingCarriesTheDeadSitesIdentifiersForward()
    {
        var game = Assert.Single(GameImport.From(OneRealRecord));

        // Handle is the identity; the scrape's own id went with the site it belonged to.
        Assert.Equal("51st-state-master-set", game.Handle);
        // GameRecord has no property for any of the nine dropped fields, so there is none to assert
        // on. Look in the serialized form for the one that was a link: the dead catalogue page.
        Assert.DoesNotContain("boardgameatlas", System.Text.Json.JsonSerializer.Serialize(game));
    }

    [Fact]
    public void ItReadsEveryRecordOfTheRealFileAndKeepsTheirOrder()
    {
        // Guards the envelope: a reader that took d["Games"][0] alone, or that validated against
        // "Count" and threw, would both pass every test above.
        var source = OneRealRecord.Replace(
            "],\"Count\":1}",
            """
            ,{"Mechanics":[],"Categories":[],"MinPlayersBest":-1,"MaxPlayersBest":-1,"BggId":0,
            "Upc":"","Expansions":[],"Id":"Second","Name":"Second Game","Handle":"second-game",
            "AtlasUrl":"","YearPublished":2020,"MinPlayers":2,"MaxPlayers":2,"MinPlaytime":0,
            "MaxPlaytime":0,"MinAge":0,"PlayerCounts":[2],"Description":"","ImageUrl":"https://e.test/2.jpg",
            "RulesUrl":"","OfficialUrl":"","AverageRating":0,"AverageLearningComplexity":0,
            "AverageStrategyComplexity":0,"Players":"","Playtime":""}],"Count":9}
            """);

        var games = GameImport.From(source);

        Assert.Equal(2, games.Count);
        Assert.Equal("51st State: Master Set", games[0].Name);
        Assert.Equal("Second Game", games[1].Name);
    }
}
