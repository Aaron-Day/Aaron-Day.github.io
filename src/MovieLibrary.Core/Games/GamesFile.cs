using System.Text.Encodings.Web;
using System.Text.Json;
using MovieLibrary.Core.Models;

namespace MovieLibrary.Core.Games;

/// <summary>
/// The text of <c>games.json</c>: the one place that decides how its bytes are laid out.
/// </summary>
/// <remarks>
/// <b>No naming policy is set on purpose.</b> <see cref="GameRecord"/>'s own
/// <c>[JsonPropertyName]</c> attributes carry the published keys and override any policy. Web defaults
/// camel-case on write AND match case-insensitively on read, so a camelCased file would load correctly and
/// only a reader of the file would notice.
/// </remarks>
public static class GamesFile
{
    private static readonly JsonSerializerOptions Write = new(JsonSerializerDefaults.Web)
    {
        // Indented, because the owner reads this file as a git diff: a one-line array would show every change
        // as one modified line. LF on every machine, which is what .gitattributes checks the file out as.
        WriteIndented = true,
        NewLine = "\n",

        // So that an apostrophe in a title stays an apostrophe rather than becoming \u0027 -- these are titles
        // a person reads.
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };

    public static string Serialize(IReadOnlyList<GameRecord> games)
    {
        ArgumentNullException.ThrowIfNull(games);

        return JsonSerializer.Serialize(games, Write);
    }
}
