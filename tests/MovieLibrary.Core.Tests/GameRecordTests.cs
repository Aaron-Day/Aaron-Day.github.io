using System.Text.Json;
using MovieLibrary.Core.Models;

namespace MovieLibrary.Core.Tests;

public class GameRecordTests
{
    // Plain Web defaults, naming policy and all: the record's own attributes have to carry the keys.
    private static readonly JsonSerializerOptions Web = new(JsonSerializerDefaults.Web);

    [Fact]
    public void ThePublishedKeysAreThePropertyNamesSoADiffIsLegible()
    {
        var game = new GameRecord(
            "51st State: Master Set", "51st-state-master-set", "https://example.test/box.jpg",
            2016, 1, 4, [1, 2, 3, 4], 60, 90, 14, null, 3.72, null, null, [], [], null, null);

        var json = JsonSerializer.Serialize(game, Web);

        // The owner reads this file as a git diff, so the keys are the source's own words.
        string[] keys =
        [
            "Name", "Handle", "ImageUrl", "YearPublished", "MinPlayers", "MaxPlayers", "PlayerCounts",
            "MinPlaytime", "MaxPlaytime", "MinAge", "Description", "AverageRating",
            "AverageLearningComplexity", "AverageStrategyComplexity", "Mechanics", "Categories", "RulesUrl",
            "OfficialUrl", "ExpandsHandle"
        ];

        Assert.All(keys, key => Assert.Contains($"\"{key}\":", json, StringComparison.Ordinal));
        Assert.DoesNotContain("\"name\":", json, StringComparison.Ordinal);
        Assert.DoesNotContain("\"yearPublished\":", json, StringComparison.Ordinal);
    }

    [Fact]
    public void AnAbsentNumberRoundTripsAsNullAndNotAsZero()
    {
        var game = new GameRecord(
            "Unscored", "unscored", "https://example.test/b.jpg",
            null, null, null, [], null, null, null, null, null, null, null, [], [], null, null);

        var back = JsonSerializer.Deserialize<GameRecord>(JsonSerializer.Serialize(game, Web), Web);

        Assert.NotNull(back);
        // Zero is a value a reader could believe. Null is the absence the pages check for.
        Assert.Null(back.AverageRating);
        Assert.Null(back.AverageLearningComplexity);
        Assert.Null(back.YearPublished);
        Assert.Null(back.MinPlayers);
        Assert.Null(back.MaxPlayers);
    }

    [Fact]
    public void AGameThatExpandsAnotherCarriesThatGamesHandle()
    {
        var game = new GameRecord(
            "Clank!: Sunken Treasures", "clank-sunken-treasures", "https://example.test/b.jpg",
            2017, 2, 4, [2, 3, 4], 30, 60, 13, null, 3.5, null, null, [], [], null, null,
            ExpandsHandle: "clank-a-deckbuilding-adventure");

        var json = JsonSerializer.Serialize(game, Web);

        Assert.Contains("\"ExpandsHandle\":\"clank-a-deckbuilding-adventure\"", json);
    }
}
