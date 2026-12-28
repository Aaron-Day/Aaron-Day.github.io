namespace MovieLibrary.Web.Models;

/// <summary>How the games wall orders what the filters leave. Each has one direction.</summary>
/// <remarks>
/// Not <see cref="SortOrder"/>: a game has no franchise and no episode count. The member names are the
/// address tokens (see <c>QueryState.SortToken</c>), and they share the <c>sort</c> key with the other
/// walls, so none may spell a <see cref="SortOrder"/> member. That is why it is Community and Published
/// where the films wall says Rating and Year: they are different quantities.
/// </remarks>
public enum GameSort
{
    /// <summary>A to Z ignoring a leading article, the default.</summary>
    Name,

    /// <summary>Highest community rating first, as shown out of ten. An unrated game comes last.</summary>
    Community,

    /// <summary>Longest maximum playtime first. A game with none comes last.</summary>
    Playtime,

    /// <summary>Newest first. A game with no year comes last.</summary>
    Published,
}

/// <summary>A band of <c>MaxPlaytime</c>, in minutes. A game with no maximum is in none of them.</summary>
/// <remarks>
/// MEASURED over the published 308 on 2026-12-28: 64 are 30 or less, 147 are 31 to 60, 69 are 61 to 120,
/// 15 are over 120, and 13 carry none.
/// </remarks>
public enum PlaytimeBand
{
    UpTo30,
    From31To60,
    From61To120,
    Over120,
}

/// <summary>A band of <c>MinAge</c>, the suggested youngest player. A game with none is in none of them.</summary>
/// <remarks>
/// <para>
/// MEASURED over the published 308 on 2026-12-28, as age: games. 5: 1, 6: 6, 7: 9, 8: 65, 9: 1, 10: 46,
/// 12: 30, 13: 59, 14: 58, 17: 14, 18: 8, none: 11.
/// </para>
/// <para>
/// So the bands hold 81, 77, 117 and 22. The first cut follows the tall column at 8, the second keeps 9 to
/// 12 together, the third holds the two adjacent columns at 13 and 14, and nothing sits at 15 or 16, so the
/// last is the 17 and 18 titles. The bands do not overlap: ticking several asks for any of them.
/// </para>
/// </remarks>
public enum AgeBand
{
    UpTo8,
    From9To12,
    From13To14,
    Over14,
}

/// <summary>Whether a game must carry every ticked value in a group, or at least one.</summary>
public enum MatchMode
{
    All,
    Any,
}

/// <summary>Where the wall puts an expansion.</summary>
public enum GameView
{
    /// <summary>As their own tiles, the default.</summary>
    Tiles,

    /// <summary>Under the game they expand.</summary>
    Grouped,
}

/// <summary>
/// Everything the games panel can say. The page number is not in here, for the reason
/// <see cref="FilterState"/> gives.
/// </summary>
/// <remarks>
/// <para>
/// <b>Within players, playtime and age the ticks are OR.</b> Mechanics and categories each follow their own
/// <see cref="MatchMode"/>. Across groups it is always AND.
/// </para>
/// <para>
/// <b><see cref="View"/> is in here although it is not a facet.</b> It changes what the wall counts, and the
/// count is announced only when <c>QueryState.Canonical</c> of this record changes. Held beside the record
/// it would be silent.
/// </para>
/// <para>
/// <c>QueryState.ReadGames</c> trims the query and leaves every list sorted and distinct. Each <c>With</c>
/// method does the same for the one list it changes, and <see cref="Within"/> only removes. The constructor
/// and a <c>with</c> expression keep what they are given, and there is no <c>WithQuery</c>: whoever sets
/// the query that way trims it, because it is matched as held.
/// </para>
/// <para>
/// Two states are compared by their canonical text, which writes the lists in the order held, so build them
/// by those routes. Record equality compares the lists by reference; do not use it for that.
/// </para>
/// </remarks>
public sealed record GameFilterState
{
    /// <summary>The largest player count offered, and it means this many or more.</summary>
    public const int MostPlayersOffered = 8;

    public static GameFilterState Unfiltered { get; } = new();

    public string Query { get; init; } = "";

    /// <summary>1 to <see cref="MostPlayersOffered"/>.</summary>
    public IReadOnlyList<int> Players { get; init; } = [];

    public IReadOnlyList<PlaytimeBand> Playtimes { get; init; } = [];

    public IReadOnlyList<AgeBand> Ages { get; init; } = [];

    public IReadOnlyList<string> Mechanics { get; init; } = [];

    public IReadOnlyList<string> Categories { get; init; } = [];

    public MatchMode MechanicsMode { get; init; }

    public MatchMode CategoriesMode { get; init; }

    public GameView View { get; init; }

    public GameSort Sort { get; init; }

    /// <summary>Whether anything is removing records. Sort, view and match mode alone remove none.</summary>
    public bool IsFiltering =>
        Query.Length > 0 || Players.Count > 0 || Playtimes.Count > 0 || Ages.Count > 0
        || Mechanics.Count > 0 || Categories.Count > 0;

    public GameFilterState WithPlayers(int count, bool on) => this with { Players = Toggle(Players, count, on) };

    public GameFilterState WithPlaytime(PlaytimeBand band, bool on) =>
        this with { Playtimes = Toggle(Playtimes, band, on) };

    public GameFilterState WithAge(AgeBand band, bool on) => this with { Ages = Toggle(Ages, band, on) };

    public GameFilterState WithMechanic(string name, bool on) =>
        this with { Mechanics = Toggle(Mechanics, name, on, StringComparer.Ordinal) };

    public GameFilterState WithCategory(string name, bool on) =>
        this with { Categories = Toggle(Categories, name, on, StringComparer.Ordinal) };

    /// <summary>
    /// This state without the mechanics and categories nothing carries: an address can name one, and a
    /// filter with no control to untick it must not narrow the wall.
    /// </summary>
    public GameFilterState Within(IEnumerable<string> mechanics, IEnumerable<string> categories)
    {
        var knownMechanics = mechanics.ToHashSet(StringComparer.Ordinal);
        var knownCategories = categories.ToHashSet(StringComparer.Ordinal);

        return this with
        {
            Mechanics = [.. Mechanics.Where(knownMechanics.Contains)],
            Categories = [.. Categories.Where(knownCategories.Contains)],
        };
    }

    private static T[] Toggle<T>(IReadOnlyList<T> current, T value, bool on, IComparer<T>? order = null) =>
        [.. (on ? current.Append(value) : current.Where(v => !EqualityComparer<T>.Default.Equals(v, value)))
            .Distinct().Order(order)];
}
