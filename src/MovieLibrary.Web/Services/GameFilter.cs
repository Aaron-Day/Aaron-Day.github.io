using System.Globalization;
using MovieLibrary.Core.Models;
using MovieLibrary.Core.Text;
using MovieLibrary.Web.Models;

namespace MovieLibrary.Web.Services;

/// <summary>One mechanic or category, and how many games carry it.</summary>
public readonly record struct GameTag(string Name, int Games);

/// <summary>Every mechanic and category the collection holds, each list in name order.</summary>
public sealed record GameVocabulary(IReadOnlyList<GameTag> Mechanics, IReadOnlyList<GameTag> Categories);

/// <summary>One tile on the games wall, and the expansions disclosed under it.</summary>
public sealed record GameGroup(GameRecord Game, IReadOnlyList<GameRecord> Expansions)
{
    /// <summary>
    /// The name of the base game, on an expansion that has a tile of its own in the grouped view because the
    /// filter left its base game out. Null on every other tile.
    /// </summary>
    public string? Expands { get; init; }
}

/// <summary>What the games wall shows for a filter: the pure half of its panel.</summary>
public static class GameFilter
{
    /// <summary>
    /// The category that says what a record is rather than what it is about. <see cref="VocabularyOf"/>
    /// leaves it out and <see cref="QueryState.ReadGames"/> strips it from an incoming address, so the panel
    /// never offers it and a link cannot carry it in. <see cref="Matches"/> and <see cref="Apply"/> are
    /// indifferent: a state that holds it is filtered by it like any other category. The control for
    /// expansions is <see cref="GameView"/>.
    /// </summary>
    public const string ExpansionCategory = "Expansion";

    /// <summary>A mechanic carried by this many games or more is listed in the panel, the rest behind it.</summary>
    /// <remarks>
    /// MEASURED over the published 308 on 2026-12-28: 116 mechanics, 17 at 18 or more. The lowest of those
    /// is 18 and the highest of the rest 17, so no two equal counts are parted.
    /// </remarks>
    public const int CommonMechanicFloor = 18;

    /// <summary>The same cut for categories.</summary>
    /// <remarks>
    /// MEASURED with <see cref="ExpansionCategory"/> excluded: 76 categories, 18 at 9 or more, and the
    /// highest of the rest 8.
    /// </remarks>
    public const int CommonCategoryFloor = 9;

    private static readonly StringComparer Names = StringComparer.InvariantCultureIgnoreCase;

    /// <summary>
    /// The community rating out of ten, to one decimal place, or null for a game nobody rated.
    /// </summary>
    /// <remarks>
    /// <para>
    /// <b>THE ONE PLACE the rating is rescaled.</b> <see cref="GameRecord.AverageRating"/> is a 1 to 5
    /// average and is shown doubled. Every page that prints it takes this number and formats it "0.0"; none
    /// multiplies. It lives here and not at a render site because the Community order sorts on it too.
    /// </para>
    /// <para>
    /// <b>Rounded here, so the order is the order of what is printed.</b> Two games that both read 7.4 stand
    /// in name order, not in the order of decimals no page shows. MEASURED: the 290 rated games fall on 46
    /// printed values. The rounding is the formatter's own, so it cannot differ from the caption at a
    /// midpoint.
    /// </para>
    /// <para>
    /// <b>Nought is no rating.</b> 18 games have none and are null; they print nothing and sort after every
    /// rated game. A stored 0 or less is treated the same way, because the source scale starts at 1. MEASURED:
    /// no published record holds 0, and the editor's form refuses one; this covers a hand-edited file, which
    /// the form never sees.
    /// </para>
    /// </remarks>
    public static double? OutOfTen(GameRecord game) =>
        game.AverageRating is { } stored and > 0
            ? double.Parse((stored * 2).ToString("0.0", CultureInfo.InvariantCulture), CultureInfo.InvariantCulture)
            : null;

    /// <summary>The games that pass every facet, in the state's order. Never mutates the input.</summary>
    /// <remarks>
    /// <see cref="GameFilterState.View"/> is not read: both views show the same records, and
    /// <see cref="Arrange"/> nests them. Search is a case-insensitive substring of the name alone.
    /// </remarks>
    public static IReadOnlyList<GameRecord> Apply(IReadOnlyList<GameRecord> games, GameFilterState state) =>
        [.. Order(games.Where(g => Matches(g, state)), state.Sort)];

    /// <summary>The wall's tiles, in the order given, with each record on exactly one of them.</summary>
    /// <remarks>
    /// <para>
    /// <b>Both views show the same records.</b> Grouped, an expansion goes under its base game only where
    /// that game is among <paramref name="shown"/>. Otherwise it is a tile of its own: nobody held that game,
    /// or the filter left it out. So a filter that only an expansion passes shows the expansion, and never
    /// brings back a base game that did not pass.
    /// </para>
    /// <para>
    /// <b>The handle is typed by hand in the editor</b>, so it may name nothing, name another expansion or go
    /// round in a circle. The published data cannot currently reach any of the three. A record goes under the
    /// furthest game its handles reach through games that are all in <paramref name="shown"/>. So a whole
    /// chain goes under the game at its top, and where the filter leaves out a link, what is below the gap
    /// gathers under the highest game below it. A record whose handles come back round, through games all
    /// shown, is a tile of its own.
    /// </para>
    /// <para>
    /// <b>A tile whose base game the filter left out names it</b>, in <see cref="GameGroup.Expands"/>, which
    /// is why <paramref name="library"/>, every game held, is needed. A handle that names nothing there gives
    /// no name.
    /// </para>
    /// </remarks>
    public static IReadOnlyList<GameGroup> Arrange(
        IReadOnlyList<GameRecord> shown, GameView view, IReadOnlyList<GameRecord> library)
    {
        if (view != GameView.Grouped) return [.. shown.Select(g => new GameGroup(g, []))];

        var held = shown.ToDictionary(g => g.Handle, StringComparer.Ordinal);
        var placed = shown.Select(g => (Game: g, Under: TopOf(g, held))).ToList();
        var nested = placed.Where(p => p.Under != p.Game.Handle).ToLookup(p => p.Under, p => p.Game);
        var names = library.ToDictionary(g => g.Handle, g => g.Name, StringComparer.Ordinal);

        string? LeftOut(GameRecord game) =>
            game.ExpandsHandle is { } above && !held.ContainsKey(above) ? names.GetValueOrDefault(above) : null;

        return
        [
            .. placed.Where(p => p.Under == p.Game.Handle)
                .Select(p => new GameGroup(p.Game, [.. nested[p.Game.Handle]]) { Expands = LeftOut(p.Game) }),
        ];
    }

    /// <summary>
    /// The handle of the game whose tile <paramref name="game"/> belongs on: its own where it has no base
    /// game in <paramref name="held"/>, or where following the handles comes back to one already passed.
    /// </summary>
    private static string TopOf(GameRecord game, Dictionary<string, GameRecord> held)
    {
        var passed = new HashSet<string>(StringComparer.Ordinal) { game.Handle };
        var top = game;

        while (top.ExpandsHandle is { } next && held.TryGetValue(next, out var above))
        {
            if (!passed.Add(above.Handle)) return game.Handle;

            top = above;
        }

        return top.Handle;
    }

    public static bool Matches(GameRecord game, GameFilterState state) =>
        (state.Query.Length == 0 || game.Name.Contains(state.Query, StringComparison.OrdinalIgnoreCase))
        && (state.Players.Count == 0 || state.Players.Any(n => PlaysAt(game, n)))
        && (state.Playtimes.Count == 0
            || (PlaytimeBandOf(game) is { } playtime && state.Playtimes.Contains(playtime)))
        && (state.Ages.Count == 0 || (AgeBandOf(game) is { } age && state.Ages.Contains(age)))
        && Carries(game.Mechanics, state.Mechanics, state.MechanicsMode)
        && Carries(game.Categories, state.Categories, state.CategoriesMode);

    /// <summary>
    /// Read from the published list and never from the two bounds, so a game with no list answers no count.
    /// </summary>
    private static bool PlaysAt(GameRecord game, int count) =>
        count >= GameFilterState.MostPlayersOffered
            ? game.PlayerCounts.Any(c => c >= count)
            : game.PlayerCounts.Contains(count);

    public static PlaytimeBand? PlaytimeBandOf(GameRecord game) => game.MaxPlaytime switch
    {
        null => null,
        <= 30 => PlaytimeBand.UpTo30,
        <= 60 => PlaytimeBand.From31To60,
        <= 120 => PlaytimeBand.From61To120,
        _ => PlaytimeBand.Over120,
    };

    public static AgeBand? AgeBandOf(GameRecord game) => game.MinAge switch
    {
        null => null,
        <= 8 => AgeBand.UpTo8,
        <= 12 => AgeBand.From9To12,
        <= 14 => AgeBand.From13To14,
        _ => AgeBand.Over14,
    };

    private static bool Carries(string[] held, IReadOnlyList<string> wanted, MatchMode mode)
    {
        if (wanted.Count == 0) return true;

        bool Held(string name) => held.Contains(name, StringComparer.Ordinal);

        return mode == MatchMode.Any ? wanted.Any(Held) : wanted.All(Held);
    }

    /// <remarks>
    /// <para>
    /// <b>Every order files a game by <see cref="SortTitle.From"/></b>, the name less one leading article:
    /// the title order by it, the others to settle a tie, so a game does not move letters between views.
    /// </para>
    /// <para>
    /// A game has no sort title of its own to override this, where a film has one in the record store. What
    /// is derived here is final.
    /// </para>
    /// </remarks>
    private static IEnumerable<GameRecord> Order(IEnumerable<GameRecord> games, GameSort sort)
    {
        // Absent is below every value in each descending order, so it lands at the end.
        var ordered = sort switch
        {
            GameSort.Community => games.OrderByDescending(g => OutOfTen(g) ?? double.MinValue),
            GameSort.Playtime => games.OrderByDescending(g => g.MaxPlaytime ?? int.MinValue),
            GameSort.Published => games.OrderByDescending(g => g.YearPublished ?? int.MinValue),
            _ => games.OrderBy(g => SortTitle.From(g.Name), Names),
        };

        return ordered.ThenBy(g => SortTitle.From(g.Name), Names).ThenBy(g => g.Name, Names)
            .ThenBy(g => g.Handle, StringComparer.Ordinal);
    }

    /// <summary>What the panel can offer, with how many games carry each.</summary>
    public static GameVocabulary VocabularyOf(IReadOnlyList<GameRecord> games) => new(
        Tally(games.Select(g => g.Mechanics)),
        Tally(games.Select(g => g.Categories.Where(c => c != ExpansionCategory))));

    private static IReadOnlyList<GameTag> Tally(IEnumerable<IEnumerable<string>> perGame) =>
    [
        .. perGame.SelectMany(held => held.Distinct(StringComparer.Ordinal))
            .GroupBy(name => name, StringComparer.Ordinal)
            .Select(g => new GameTag(g.Key, g.Count()))
            .OrderBy(t => t.Name, Names).ThenBy(t => t.Name, StringComparer.Ordinal),
    ];
}
