using MovieLibrary.Core.Models;

namespace MovieLibrary.Core.Games;

/// <summary>
/// Works out which game each expansion expands, once, so that nothing derives it at runtime.
/// </summary>
/// <remarks>
/// <b>Never derive this while the site is running.</b> The relationship is stored in the data and editable
/// from then on. A retitle would silently re-link a record, and a heuristic that mis-nests one is worse than
/// the flat wall -- so the rule runs by hand, its output is committed, and the owner corrects it in the editor.
///
/// <b>The rule:</b> a record is an expansion when its categories contain "Expansion" -- 67 of 308. Its parent
/// is the longest-named record that is NOT itself so categorised and whose name the expansion's name starts
/// with. Longest matters: "Azul: Summer Pavilion - Glazed Pavilion Expansion" starts with both "Azul" and
/// "Azul: Summer Pavilion", and only the second is its real parent.
///
/// <b>What it gets wrong, measured on the real 308:</b> 61 of 67 resolve. Four Clank! expansions miss because
/// their base is titled "Clank! A Deck-Building Adventure", and none of their names begins with all of that;
/// "Tiny Epic Defenders: The Dark War Expansion" misses because its base is titled "Tiny Epic Defenders
/// (Second Edition)". Those five are in <see cref="ByHand"/>. The sixth, "Smash Up: The Bigger
/// Geekier Box", has no base game in the collection and stays parentless on purpose -- the grouped view draws
/// it as its own top-level tile, because hiding it would make a record unreachable in one of two views.
///
/// <b>A known source error this does NOT fix.</b> "Clank! Expeditions: Temple of the Ape Lords" and
/// "Clank! In! Space!: Cyber Station 11" are categorised as non-expansions although they are expansions. The
/// data is wrong, not the rule. They stay top-level and the owner can link them in the editor. Widening the
/// rule to guess at them is how a heuristic starts mis-nesting records that it reads correctly today.
/// </remarks>
public static class ExpansionLinks
{
    private const string ExpansionCategory = "Expansion";

    /// <summary>
    /// The five the prefix rule cannot reach, keyed by the expansion's handle. A link here is applied only
    /// when the parent it names is actually in the collection.
    /// </summary>
    public static IReadOnlyDictionary<string, string> ByHand { get; } =
        new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["clank-adventuring-party"] = "clank-a-deckbuilding-adventure",
            ["clank-expeditions-gold-and-silk"] = "clank-a-deckbuilding-adventure",
            ["clank-sunken-treasures-expansion"] = "clank-a-deckbuilding-adventure",
            ["clank-the-mummys-curse-expansion"] = "clank-a-deckbuilding-adventure",
            ["tiny-epic-defenders-the-dark-war-expansion"] = "tiny-epic-defenders-2nd-edition",
        };

    public static IReadOnlyList<GameRecord> Applied(IReadOnlyList<GameRecord> games)
    {
        ArgumentNullException.ThrowIfNull(games);

        var held = games.Select(g => g.Handle).ToHashSet(StringComparer.Ordinal);
        var parents = games.Where(g => !IsExpansion(g)).ToArray();

        return [.. games.Select(g => g.ExpandsHandle is not null || !IsExpansion(g)
            ? g
            : g with { ExpandsHandle = ParentOf(g, parents, held) })];
    }

    private static bool IsExpansion(GameRecord game) =>
        game.Categories.Contains(ExpansionCategory, StringComparer.Ordinal);

    private static string? ParentOf(GameRecord game, GameRecord[] parents, HashSet<string> held)
    {
        if (ByHand.TryGetValue(game.Handle, out var named))
            return held.Contains(named) ? named : null;

        return parents
            .Where(p => p.Handle != game.Handle
                        && game.Name.StartsWith(p.Name, StringComparison.Ordinal)
                        && p.Name.Length < game.Name.Length)
            .OrderByDescending(p => p.Name.Length)
            .ThenBy(p => p.Handle, StringComparer.Ordinal)
            .FirstOrDefault()
            ?.Handle;
    }
}
