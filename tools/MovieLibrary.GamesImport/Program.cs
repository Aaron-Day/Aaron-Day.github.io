using System.Text.Encodings.Web;
using System.Text.Json;
using MovieLibrary.Core.Games;

// A ONE-OFF, RUN BY HAND. Nothing in the build calls this, and nothing should: by the owner's settled
// decision the editor is to be the only writer of games.json once this has run. It exists so that the 2023
// scrape can be turned into the published file reproducibly, by tested code. Running it again over an
// edited games.json would discard those edits.
if (args is not [var source, var destination])
{
    Console.Error.WriteLine("usage: GamesImport <source-scrape.json> <games.json>");
    return 1;
}

var games = ExpansionLinks.Applied(GameImport.From(File.ReadAllText(source)));

// No naming policy is set on purpose: GameRecord's own [JsonPropertyName] attributes carry the published
// keys and override any policy. Web defaults camel-case on write AND match case-insensitively on read, so
// a camelCased file would load correctly and only a reader of the file would notice.
var json = JsonSerializer.Serialize(games, new JsonSerializerOptions(JsonSerializerDefaults.Web)
{
    // Indented, because the owner reads this file as a git diff: a one-line array would show every change
    // as one modified line. LF on every machine, which is what .gitattributes checks the file out as.
    WriteIndented = true,
    NewLine = "\n",

    // So that an apostrophe in a title stays an apostrophe rather than becoming \u0027 -- these are titles
    // a person reads.
    Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
});

File.WriteAllText(destination, json);

var linked = games.Count(g => g.ExpandsHandle is not null);
Console.WriteLine($"{games.Count} games written, {linked} of them linked to the game they expand.");
return 0;
