using System.Text.Json;
using MovieLibrary.Core.Games;
using MovieLibrary.Core.Models;

namespace MovieLibrary.Core.Tests;

/// <summary>
/// The one handle rule, which used to be two rules that disagreed.
/// </summary>
/// <remarks>
/// The editor refused anything but lower-case letters, digits and hyphens; the import tool's own guard
/// accepted <c>char.IsAsciiLetterOrDigit</c>, upper case included. Both writers now ask
/// <see cref="GameHandle.IsWellFormed"/>, so the cases below are the rule for both of them at once -- which is
/// the whole point of the test being here, in the project they share, rather than once in each.
/// </remarks>
public class GameHandleTests
{
    [Theory]
    [InlineData("azul")]
    [InlineData("clank-a-deckbuilding-adventure")]
    [InlineData("happy-little-dinosaurs-5-6-player-expansion-card-game-jan-2021")]
    [InlineData("7")]
    [InlineData("-")]
    public void AHandleOfLowerCaseLettersDigitsAndHyphensIsWellFormed(string handle) =>
        Assert.True(GameHandle.IsWellFormed(handle), handle);

    /// <summary>
    /// The characters neither writer may publish, the first case being the one they used to disagree on.
    /// </summary>
    /// <remarks>
    /// <b>UPPER CASE IS THE CASE THIS RULE EXISTS FOR.</b> A handle is the stem of two image file names, and
    /// on a case-insensitive filesystem <c>Azul.webp</c> and <c>azul.webp</c> are one file: two records
    /// differing only in case would read as two addresses and quietly share one box picture. The import tool
    /// accepted it and the editor refused it, so which answer the owner got depended on which writer he used.
    /// </remarks>
    [Theory]
    [InlineData("Azul")]
    [InlineData("AZUL")]
    [InlineData("azul 2")]
    [InlineData("azul/2")]
    [InlineData("../azul")]
    [InlineData("azul.webp")]
    [InlineData("azul_2")]
    [InlineData("café")]
    [InlineData("")]
    [InlineData(null)]
    public void AnythingElseIsNot(string? handle) =>
        Assert.False(GameHandle.IsWellFormed(handle), handle ?? "<null>");

    /// <summary>
    /// The rule is MEASURED and not chosen: every handle in the published collection matches it.
    /// </summary>
    /// <remarks>
    /// Both <see cref="GameHandle"/>'s own remarks and <c>GameDraft</c>'s handle hint say so, and a claim about
    /// the owner's only copy of his data should be read off that copy. It also fails loudly the day a save or
    /// an import puts a handle in the file that the next one of them would refuse -- which, with 308 records
    /// and no pipeline, nothing else would notice.
    /// </remarks>
    [Fact]
    public void EveryHandleInThePublishedCollectionIsWellFormed()
    {
        var path = Path.Combine(
            RepositoryFileTests.RepoRoot(), "src", "MovieLibrary.Web", "wwwroot", "data", "games.json");

        var games = JsonSerializer.Deserialize<List<GameRecord>>(File.ReadAllText(path));

        // The floor: a file that failed to parse, or parsed to nothing, would satisfy Assert.All vacuously.
        Assert.NotNull(games);
        Assert.NotEmpty(games);

        Assert.All(games, game => Assert.True(GameHandle.IsWellFormed(game.Handle), game.Handle));
    }
}
