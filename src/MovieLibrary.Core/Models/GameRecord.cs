namespace MovieLibrary.Core.Models;

/// <summary>
/// One board game, as <c>games.json</c> serves it.
/// </summary>
/// <remarks>
/// <b>The property names ARE the published keys, and that is a decision rather than a default.</b>
/// <see cref="MovieRecord"/> next door uses one- and two-letter names to hold a 1.5 MB file down, and this
/// record deliberately does not follow it: games.json is the only catalogue file the editor writes and the
/// owner commits, so it is the only one he reads as a git diff. Measured on the real 308 records, readable
/// keys cost 444 KB against 379 KB terse -- 65 KB, about 4% of what movies.json already sends. He chose
/// legibility on 2026-12-28. Do not "optimise" these names.
///
/// <b>A nullable number here means the source carried a sentinel, not that the value can be negative.</b>
/// The scrape wrote 0 for a missing rating, a missing complexity score, a missing year, age and playtime,
/// and both complexity scales genuinely start at 1.00 -- so a stored 0 would read as a very low score
/// rather than as silence. <see cref="Games.GameImport"/> converts those to null exactly once, at import,
/// so nothing downstream has to know the sentinel existed.
///
/// <b><see cref="Handle"/> is the identity.</b> It is populated and distinct on all 308 records, it is the
/// slug the game page is addressed by, and it is what <see cref="ExpandsHandle"/> points at. The scrape's
/// own identifier was dropped with the dead site it belonged to.
/// </remarks>
public sealed record GameRecord(
    string Name,
    string Handle,
    string ImageUrl,
    int? YearPublished,
    int MinPlayers,
    int MaxPlayers,
    int[] PlayerCounts,
    int? MinPlaytime,
    int? MaxPlaytime,
    int? MinAge,
    string? Description,
    double? AverageRating,
    double? AverageLearningComplexity,
    double? AverageStrategyComplexity,
    string[] Mechanics,
    string[] Categories,
    string? RulesUrl,
    string? OfficialUrl,
    string? ExpandsHandle = null);
