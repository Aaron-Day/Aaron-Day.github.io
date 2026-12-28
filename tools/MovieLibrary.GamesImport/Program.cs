using System.Text.Json;
using MovieLibrary.Core.Games;
using MovieLibrary.Core.Models;
using MovieLibrary.GamesImport;

// RUN BY HAND. Nothing in the build runs this, and nothing should: by the owner's settled decision the editor
// is to be the only writer of games.json once the scrape has been imported. It exists so that the 2023 scrape
// can be turned into the published file reproducibly, by tested code: GameImport, ExpansionLinks and
// GamesFile, all in MovieLibrary.Core.
const string Overwrite = "--overwrite";

// The second verb: copy the published games' box art into the site. See BoxImages.
if (args is ["images", var gamesFile, var wwwroot, var downloadDir, .. var flags] && flags is [] or [Overwrite])
{
    var published = JsonSerializer.Deserialize<List<GameRecord>>(File.ReadAllText(gamesFile)) ?? [];

    // A handle becomes a file name, so one that could climb out of the directory is refused.
    // GameHandle.IsWellFormed and never a copy of its test: this guard used to accept
    // char.IsAsciiLetterOrDigit, upper case included, where the editor's GameDraft refuses it - two writers
    // disagreeing about what a handle may be, over a string that is a file-name stem on a case-insensitive
    // filesystem. One rule now, in Core, which both of them reference.
    var malformed = published.Where(g => !GameHandle.IsWellFormed(g.Handle)).Select(g => g.Handle).ToArray();
    if (malformed.Length > 0)
    {
        // Named, because "a handle" in a file of 308 is a search the owner should not have to run.
        Console.Error.WriteLine(
            $"A handle is not a plain slug ({GameHandle.Shape} only); nothing was fetched. "
            + $"The {malformed.Length} refused: {string.Join(", ", malformed.Select(h => $"\"{h}\""))}");
        return 1;
    }

    return await BoxImages.RunAsync(
        [.. published.Select(g => (g.Handle, g.ImageUrl))], wwwroot, downloadDir, flags is [Overwrite]);
}

if (args is not [var source, var destination, .. var options] || options is not ([] or [Overwrite]))
{
    Console.Error.WriteLine($"usage: GamesImport <source-scrape.json> <games.json> [{Overwrite}]");
    Console.Error.WriteLine($"       GamesImport images <games.json> <wwwroot> <download-dir-outside-the-project> [{Overwrite}]");
    return 1;
}

// The published file is the only copy of the owner's data, so replacing one has to be asked for.
if (options.Length == 0 && File.Exists(destination))
{
    Console.Error.WriteLine(
        $"{destination} already exists, and nothing was written. It may hold games or corrections entered in "
        + "the editor, which this tool does not know about and would discard. To replace it anyway, add "
        + $"{Overwrite}.");
    return 1;
}

var games = ExpansionLinks.Applied(GameImport.From(File.ReadAllText(source)));

File.WriteAllText(destination, GamesFile.Serialize(games));

var linked = games.Count(g => g.ExpandsHandle is not null);
Console.WriteLine($"{games.Count} games written, {linked} of them linked to the game they expand.");
return 0;
