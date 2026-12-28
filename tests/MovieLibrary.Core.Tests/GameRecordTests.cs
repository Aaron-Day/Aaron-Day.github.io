using System.Text.Json;
using MovieLibrary.Core.Models;

namespace MovieLibrary.Core.Tests;

public class GameRecordTests
{
    // Web defaults camel-case the keys; the published keys are the property names, so the policy is switched off.
    private static readonly JsonSerializerOptions Web = new(JsonSerializerDefaults.Web) { PropertyNamingPolicy = null };

    [Fact]
    public void ThePublishedKeysAreThePropertyNamesSoADiffIsLegible()
    {
        var game = new GameRecord(
            "51st State: Master Set", "51st-state-master-set", "https://example.test/box.jpg",
            2016, 1, 4, [1, 2, 3, 4], 60, 90, 14, null, 3.72, null, null, [], [], null, null);

        var json = JsonSerializer.Serialize(game, Web);

        // The owner reads this file as a git diff, so the keys are the source's own words.
        Assert.Contains("\"Name\":\"51st State: Master Set\"", json);
        Assert.Contains("\"YearPublished\":2016", json);
        Assert.Contains("\"MaxPlaytime\":90", json);
        Assert.DoesNotContain("\"N\":", json);
    }

    [Fact]
    public void AnAbsentScoreRoundTripsAsNullAndNotAsZero()
    {
        var game = new GameRecord(
            "Unscored", "unscored", "https://example.test/b.jpg",
            null, 2, 4, [2, 3, 4], null, null, null, null, null, null, null, [], [], null, null);

        var back = JsonSerializer.Deserialize<GameRecord>(JsonSerializer.Serialize(game, Web), Web);

        Assert.NotNull(back);
        // Zero is a score a reader could believe. Null is the absence the pages check for.
        Assert.Null(back.AverageRating);
        Assert.Null(back.AverageLearningComplexity);
        Assert.Null(back.YearPublished);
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
