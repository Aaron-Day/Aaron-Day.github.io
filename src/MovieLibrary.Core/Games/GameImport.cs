using System.Text.Json;
using System.Text.Json.Serialization;
using MovieLibrary.Core.Models;

namespace MovieLibrary.Core.Games;

/// <summary>
/// Turns the 2023 scrape into <see cref="GameRecord"/>s.
/// </summary>
/// <remarks>
/// <b>This runs by hand, and its output is committed.</b> No build step calls it. The source it reads is a
/// dead site's export -- boardgameatlas.com is gone and BGG's API refuses anonymous reads -- so there is
/// nothing to re-fetch and nothing to reconcile against.
///
/// <b>THE EDITOR WRITES THE PUBLISHED FILE TOO, WHICH IS WHAT MAKES THE TOOL'S GUARD LOAD-BEARING.</b> This
/// paragraph used to call the editor writing it a plan that had not been carried out yet, and it stayed there
/// after it was: the games editor adds a game and saves a correction straight over <c>games.json</c>, through
/// <c>GamesFile.Serialize</c> exactly as the console tool does. Anything entered there is unknown to this
/// class, which rebuilds the whole file from the scrape, so the tool's refusal to overwrite an existing file
/// without <c>--overwrite</c> is NOT belt-and-braces. It is the only thing standing between a re-run and
/// every record the owner has authored or corrected by hand.
///
/// <b>Normalising the sentinels is this class's real job.</b> The scrape wrote 0 for a missing rating, year,
/// age, playtime and complexity score, and for both player bounds of a booster or expansion pack, which has
/// no player count of its own. It wrote -1 for a missing "best player count". Both complexity scales
/// genuinely begin at 1.00 and ratings at 1.67, so a 0 left in place reads as a very low score rather than as
/// silence -- which is the whole difference between a page drawing a row and a page drawing none. Convert
/// once here, and nothing downstream needs to know a sentinel ever existed.
///
/// <b>A replacement character in a description is dropped, not guessed at.</b> U+FFFD marks where the source
/// had already lost a character, so what it stood for is gone by definition, and publishing it draws a black
/// diamond on the page. The two real ones each follow a brand name and were probably trademark signs, but the
/// source uses both the registered and the unregistered sign, and putting the wrong legal symbol on somebody
/// else's brand is worse than putting none.
/// </remarks>
public static class GameImport
{
    private static readonly JsonSerializerOptions Read = new(JsonSerializerDefaults.Web);

    public static IReadOnlyList<GameRecord> From(string sourceJson)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(sourceJson);

        var source = JsonSerializer.Deserialize<Envelope>(sourceJson, Read)
            ?? throw new InvalidDataException("The games source did not parse as JSON.");

        if (source.Games is null)
            throw new InvalidDataException("The games source carried no \"Games\" array.");

        return [.. source.Games.Select(Convert)];
    }

    private static GameRecord Convert(Scraped g) => new(
        Name: g.Name ?? throw new InvalidDataException("A source record carried no Name."),
        Handle: g.Handle ?? throw new InvalidDataException($"'{g.Name}' carried no Handle to address it by."),
        ImageUrl: g.ImageUrl ?? string.Empty,
        YearPublished: Present(g.YearPublished),
        MinPlayers: Present(g.MinPlayers),
        MaxPlayers: Present(g.MaxPlayers),
        PlayerCounts: g.PlayerCounts ?? [],
        MinPlaytime: Present(g.MinPlaytime),
        MaxPlaytime: Present(g.MaxPlaytime),
        MinAge: Present(g.MinAge),
        Description: Said(g.Description?.Replace("\uFFFD", "")),
        AverageRating: Scored(g.AverageRating),
        AverageLearningComplexity: Scored(g.AverageLearningComplexity),
        AverageStrategyComplexity: Scored(g.AverageStrategyComplexity),
        Mechanics: g.Mechanics ?? [],
        Categories: g.Categories ?? [],
        RulesUrl: Linkable(Said(g.RulesUrl)),
        OfficialUrl: Linkable(Untracked(Said(g.OfficialUrl))));

    /// <summary>Zero is the scrape's "no number", for a field whose real values are all positive.</summary>
    private static int? Present(int value) => value > 0 ? value : null;

    /// <summary>Zero is the scrape's "nobody scored it", for scales that start at 1.00.</summary>
    private static double? Scored(double value) => value > 0 ? value : null;

    private static string? Said(string? text) => string.IsNullOrWhiteSpace(text) ? null : text;

    /// <summary>
    /// Passes on only an absolute http or https URL, with its text untouched. A page renders these fields as
    /// links, and other text there would become a dead relative link: one record's official link is a game's
    /// title with a campaign tag appended.
    /// </summary>
    private static string? Linkable(string? url) =>
        Uri.TryCreate(url, UriKind.Absolute, out var parsed)
        && (parsed.Scheme == Uri.UriSchemeHttp || parsed.Scheme == Uri.UriSchemeHttps)
            ? url
            : null;

    /// <summary>
    /// Removes the <c>utm_</c> parameters the scrape added to every official link. They attribute each visit
    /// to an ad campaign of a company that no longer exists, so publishing them would tell a publisher
    /// something false and useless; where the link goes is unchanged without them. Every other part of the
    /// URL is kept as written.
    /// </summary>
    /// <remarks>
    /// The scrape appended them to the end of the string without parsing it, so where a link already had a
    /// <c>#</c> they sit inside the fragment rather than the query. Each side of the <c>#</c> is stripped
    /// for that reason. This edits the text rather than rebuilding it through <see cref="Uri"/>, which would
    /// re-encode and normalise the parts that are meant to stay as they are.
    /// </remarks>
    private static string? Untracked(string? url)
    {
        if (url is null) return null;

        var hash = url.IndexOf('#');

        return hash < 0
            ? WithoutUtm(url)
            : $"{WithoutUtm(url[..hash])}#{WithoutUtm(url[(hash + 1)..])}";
    }

    private static string WithoutUtm(string part)
    {
        var mark = part.IndexOf('?');
        if (mark < 0) return part;

        var parameters = part[(mark + 1)..].Split('&');
        string[] kept = [.. parameters.Where(p => !p.StartsWith("utm_", StringComparison.Ordinal))];

        if (kept.Length == parameters.Length) return part;

        return kept.Length == 0 ? part[..mark] : $"{part[..mark]}?{string.Join('&', kept)}";
    }

    private sealed record Envelope(
        [property: JsonPropertyName("Games")] IReadOnlyList<Scraped>? Games);

    /// <summary>
    /// The source's own shape, less nine fields. Those are absent from this type deliberately, so that a field
    /// with no property here cannot reach the published file by accident.
    /// </summary>
    private sealed record Scraped(
        string? Name, string? Handle, string? ImageUrl, int YearPublished,
        int MinPlayers, int MaxPlayers, int[]? PlayerCounts,
        int MinPlaytime, int MaxPlaytime, int MinAge,
        string? Description, double AverageRating,
        double AverageLearningComplexity, double AverageStrategyComplexity,
        string[]? Mechanics, string[]? Categories,
        string? RulesUrl, string? OfficialUrl);
}
