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
/// <b>The rule:</b> a record is an expansion when its categories contain "Expansion" -- 67 of 308 -- or when
/// <see cref="ByHand"/> names it. Its parent is the one <see cref="ByHand"/> gives, and otherwise the
/// longest-named record that is NOT itself an expansion and whose name the expansion's name starts with.
/// Longest matters: "Azul: Summer Pavilion - Glazed Pavilion Expansion" starts with both "Azul" and
/// "Azul: Summer Pavilion", and only the second is its real parent.
///
/// <b>What the prefix match gets wrong, measured on the real 308:</b> it resolves 61 of the 67 categorised
/// records. Four Clank! expansions miss because their base is titled "Clank! A Deck-Building Adventure", and
/// none of their names begins with all of that; "Tiny Epic Defenders: The Dark War Expansion" misses because
/// its base is titled "Tiny Epic Defenders (Second Edition)". Those five are in <see cref="ByHand"/>. The
/// sixth, "Smash Up: The Bigger Geekier Box", has no base game in the collection and stays parentless on
/// purpose -- the grouped view draws it as its own top-level tile, because hiding it would make a record
/// unreachable in one of two views.
///
/// <b>A known source error, answered by hand and not by the rule.</b> Eleven records are expansions that the
/// source did not categorise as such, among them "Wingspan: European Expansion" and "Clank! In! Space!: Cyber
/// Station 11". The owner chose on 2026-12-28 to link all eleven in <see cref="ByHand"/>. Their categories are
/// left as the source wrote them, so each carries a parent without the "Expansion" category. Widening the rule
/// to guess at them is how a heuristic starts mis-nesting records that it reads correctly today.
///
/// <b>The figures on the real 308:</b> 16 links by hand and 61 by prefix, which leaves 231 records top-level.
/// </remarks>
public static class ExpansionLinks
{
    private const string ExpansionCategory = "Expansion";

    /// <summary>
    /// The links the owner's collection needs that the prefix rule does not supply, keyed by the expansion's
    /// handle: five whose names do not begin with their base game's, and eleven that are not categorised as
    /// expansions. A link here is applied only when the parent it names is actually in the collection.
    /// </summary>
    public static IReadOnlyDictionary<string, string> ByHand { get; } =
        new Dictionary<string, string>(StringComparer.Ordinal)
        {
            // Categorised as expansions, but named unlike their base game.
            ["clank-adventuring-party"] = "clank-a-deckbuilding-adventure",
            ["clank-expeditions-gold-and-silk"] = "clank-a-deckbuilding-adventure",
            ["clank-sunken-treasures-expansion"] = "clank-a-deckbuilding-adventure",
            ["clank-the-mummys-curse-expansion"] = "clank-a-deckbuilding-adventure",
            ["tiny-epic-defenders-the-dark-war-expansion"] = "tiny-epic-defenders-2nd-edition",

            // Expansions the source did not categorise as such.
            ["bears-vs-babies-nsfw-expansion-pack"] =
                "bears-vs-babies-a-card-game-from-the-creators-of-exploding-kittens",
            ["cards-against-humanity-third-expansion"] = "cards-against-humanity",
            ["cards-against-humanity-fourth-expansion"] = "cards-against-humanity",
            ["cards-against-humanity-fifth-expansion"] = "cards-against-humanity",
            ["cards-against-humanity-sixth-expansion"] = "cards-against-humanity",
            ["happy-little-dinosaurs-5-6-player-expansion-card-game-jan-2021"] =
                "happy-little-dinosaurs-card-game-jan-2021",
            ["space-base-command-station-expansion"] = "space-base",
            ["what-do-you-meme-nsfw-expansion-deck"] =
                "what-do-you-meme-a-millennial-card-game-for-millennials-and-their-millennial-friends",
            ["wingspan-european-expansion"] = "wingspan",
            ["clank-expeditions-temple-of-the-ape-lords"] = "clank-a-deckbuilding-adventure",
            ["clank-in-space-cyber-station-11-expansion"] = "clank-in-space",
        };

    /// <summary>
    /// Returns the records with <see cref="GameRecord.ExpandsHandle"/> filled in for each expansion whose
    /// parent can be found.
    /// </summary>
    /// <remarks>
    /// An <see cref="GameRecord.ExpandsHandle"/> already on a record is preserved untouched, whatever it
    /// names. A null one is not remembered as a choice: a link the owner cleared is filled again on a re-run.
    /// </remarks>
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
        ByHand.ContainsKey(game.Handle) || game.Categories.Contains(ExpansionCategory, StringComparer.Ordinal);

    private static string? ParentOf(GameRecord game, GameRecord[] parents, HashSet<string> held)
    {
        if (ByHand.TryGetValue(game.Handle, out var named))
            return held.Contains(named) ? named : null;

        // The prefix has no word boundary, so "Catanzaro" would match a base game "Catan". Checked on the real
        // 308: none of the 61 links made here ends partway through a word.
        return parents
            .Where(p => game.Name.StartsWith(p.Name, StringComparison.Ordinal)
                        && p.Name.Length < game.Name.Length)
            .OrderByDescending(p => p.Name.Length)
            .ThenBy(p => p.Handle, StringComparer.Ordinal)
            .FirstOrDefault()
            ?.Handle;
    }
}
