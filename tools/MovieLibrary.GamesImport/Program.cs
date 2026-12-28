using MovieLibrary.Core.Games;

// RUN BY HAND. Nothing in the build runs this, and nothing should: by the owner's settled decision the editor
// is to be the only writer of games.json once the scrape has been imported. It exists so that the 2023 scrape
// can be turned into the published file reproducibly, by tested code: GameImport, ExpansionLinks and
// GamesFile, all in MovieLibrary.Core.
const string Overwrite = "--overwrite";

if (args is not [var source, var destination, .. var options] || options is not ([] or [Overwrite]))
{
    Console.Error.WriteLine($"usage: GamesImport <source-scrape.json> <games.json> [{Overwrite}]");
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
