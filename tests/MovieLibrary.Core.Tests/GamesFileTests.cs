using MovieLibrary.Core.Games;
using MovieLibrary.Core.Models;

namespace MovieLibrary.Core.Tests;

public class GamesFileTests
{
    [Fact]
    public void TheFileIsWrittenIndentedWithLfEndingsItsOwnKeysAndReadablePunctuation()
    {
        var game = new GameRecord(
            "Aaron's Café & Co", "aarons-cafe", "https://e.test/a.jpg", 2016, 2, null, [2, 3], null, null, null,
            null, 3.5, null, null, [], ["Card Game"], null, null);

        // Joined with a literal LF, so that neither the platform's line ending nor this source file's can
        // stand in for the one the writer is meant to use.
        var expected = string.Join('\n',
            "[",
            "  {",
            "    \"Name\": \"Aaron's Café & Co\",",
            "    \"Handle\": \"aarons-cafe\",",
            "    \"ImageUrl\": \"https://e.test/a.jpg\",",
            "    \"YearPublished\": 2016,",
            "    \"MinPlayers\": 2,",
            "    \"MaxPlayers\": null,",
            "    \"PlayerCounts\": [",
            "      2,",
            "      3",
            "    ],",
            "    \"MinPlaytime\": null,",
            "    \"MaxPlaytime\": null,",
            "    \"MinAge\": null,",
            "    \"Description\": null,",
            "    \"AverageRating\": 3.5,",
            "    \"AverageLearningComplexity\": null,",
            "    \"AverageStrategyComplexity\": null,",
            "    \"Mechanics\": [],",
            "    \"Categories\": [",
            "      \"Card Game\"",
            "    ],",
            "    \"RulesUrl\": null,",
            "    \"OfficialUrl\": null,",
            "    \"ExpandsHandle\": null",
            "  }",
            "]");

        Assert.Equal(expected, GamesFile.Serialize([game]));
    }
}
