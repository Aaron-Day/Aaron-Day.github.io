using System.Text.Json.Serialization;

namespace MovieLibrary.Core.Models;

/// <summary>
/// One board game, as <c>games.json</c> serves it.
/// </summary>
/// <remarks>
/// <b>The property names ARE the published keys, and that is a decision rather than a default.</b>
/// <see cref="MovieRecord"/> next door uses abbreviated names to hold a 1.5 MB file down, and this
/// record deliberately does not follow it: games.json is the only catalogue file the editor writes and the
/// owner commits, so it is the only one he reads as a git diff. Measured on the real 308 records, readable
/// keys cost 444 KB unindented (the published file is written indented, about 505 KB). Terse keys would
/// have saved in the region of 65 KB unindented, the exact figure depending on which abbreviations were
/// chosen. He chose legibility on 2026-12-28. Do not "optimise" these names.
///
/// <b>Every parameter names its own key, so that no writer has to remember a setting.</b>
/// <c>JsonSerializerDefaults.Web</c> camel-cases on write and matches case-insensitively on read, so a file
/// published with <c>name</c> and <c>yearPublished</c> would load correctly, and the mistake would first be
/// seen in a diff. An explicit <c>[JsonPropertyName]</c> overrides any naming policy, so every writer,
/// whether a one-off console tool or the editor's own save, produces these keys.
///
/// <b>A nullable number here means the source carried a sentinel, not that the value can be negative.</b>
/// The scrape wrote 0 for a missing rating, a missing complexity score, a missing year, age and playtime,
/// and for both player bounds of a booster or expansion pack, which has no player count of its own. Both
/// complexity scales genuinely start at 1.00 -- so a stored 0 would read as a very low score rather than as
/// silence. <see cref="Games.GameImport"/> converts those to null exactly once, at import, so nothing
/// downstream has to know the sentinel existed.
///
/// <b><see cref="Handle"/> is the identity.</b> It is populated and distinct on all 308 records, it is the
/// slug the game page is addressed by, and it is what <see cref="ExpandsHandle"/> points at. The scrape's
/// own identifier was dropped with the dead site it belonged to.
/// </remarks>
public sealed record GameRecord(
    [property: JsonPropertyName("Name")] string Name,
    [property: JsonPropertyName("Handle")] string Handle,
    [property: JsonPropertyName("ImageUrl")] string ImageUrl,
    [property: JsonPropertyName("YearPublished")] int? YearPublished,
    [property: JsonPropertyName("MinPlayers")] int? MinPlayers,
    [property: JsonPropertyName("MaxPlayers")] int? MaxPlayers,
    [property: JsonPropertyName("PlayerCounts")] int[] PlayerCounts,
    [property: JsonPropertyName("MinPlaytime")] int? MinPlaytime,
    [property: JsonPropertyName("MaxPlaytime")] int? MaxPlaytime,
    [property: JsonPropertyName("MinAge")] int? MinAge,
    [property: JsonPropertyName("Description")] string? Description,
    [property: JsonPropertyName("AverageRating")] double? AverageRating,
    [property: JsonPropertyName("AverageLearningComplexity")] double? AverageLearningComplexity,
    [property: JsonPropertyName("AverageStrategyComplexity")] double? AverageStrategyComplexity,
    [property: JsonPropertyName("Mechanics")] string[] Mechanics,
    [property: JsonPropertyName("Categories")] string[] Categories,
    [property: JsonPropertyName("RulesUrl")] string? RulesUrl,
    [property: JsonPropertyName("OfficialUrl")] string? OfficialUrl,
    [property: JsonPropertyName("ExpandsHandle")] string? ExpandsHandle = null);
