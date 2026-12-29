using System.Globalization;
using Microsoft.AspNetCore.Components;
using MovieLibrary.Core.Matching;
using MovieLibrary.Core.Models;
using MovieLibrary.Web.Models;

namespace MovieLibrary.Web.Services;

/// <summary>
/// The address of the films, series and games walls, in both directions: what the visitor's choices write
/// into the query string, and what a query string says they chose. ONE place for the parameter names and for
/// every token's spelling, so that the writer and the reader cannot drift apart.
/// </summary>
/// <remarks>
/// <para>
/// <b>Why this is a service and not code in <c>Movies.razor</c>.</b>
/// <c>SourceContractTests.NoComponentRedirectsAndNoFooterIsAddedInsideTheApp</c> scans every hand-written
/// <c>.razor</c> for a navigation call and has no carve-out, and the URL contract needs that call. A
/// <c>.cs</c> file is outside the scan, and an injected service is the shape <see cref="Announcer"/> already has.
/// This is the only sanctioned place for the call.
/// </para>
/// <para>
/// <b>State is read the router's way.</b> The page declares <c>[SupplyParameterFromQuery]</c> properties and hands
/// the raw strings to <see cref="Read"/>; nothing parses <c>NavigationManager.Uri</c> by hand. Every parameter is
/// declared as a STRING (or string array), never an int, because the router's own conversion THROWS on a value it
/// cannot parse: <c>?genre=abc</c> or <c>?page=99999999999</c> typed into an address bar would otherwise be an
/// unhandled exception and the error bar. Parsing here makes junk mean "no filter".
/// </para>
/// <para>
/// <b>Defaults are dropped, not written.</b> An empty search writes no <c>q</c>, the first page no <c>page</c>,
/// the wall's own default order (<see cref="FilterState.DefaultSort"/>) no <c>sort</c>: the address of an
/// unfiltered page is just <c>/movies</c>, and a visitor who clears everything is back on it.
/// </para>
/// </remarks>
public sealed class QueryState(NavigationManager nav)
{
    public const string QueryKey = "q";
    public const string ConfidenceKey = "conf";
    public const string GenreKey = "genre";
    public const string DecadeKey = "decade";
    public const string CertKey = "cert";
    public const string SortKey = "sort";
    public const string PageKey = "page";

    /// <summary>
    /// How many titles a page holds. In the address beside the page number, because it is the other half of
    /// WHERE IN THE RESULT the reader is -- and because he reads this library on a phone and on a desktop,
    /// so the address he sends himself should arrive showing what he chose.
    /// </summary>
    /// <remarks>
    /// NOT in <see cref="FilterState"/>, and the distinction is worth the sentence: a size changes nothing
    /// about WHICH titles match, so putting it in the filter would make every filter comparison in both
    /// pages -- and the no-match sentence's own decision -- turn on a view preference.
    /// </remarks>
    public const string SizeKey = "size";

    /// <summary>The owner's own facets. Both walls use these two names, because both walls offer them.</summary>
    public const string FavoriteKey = "fav";

    public const string ListKey = "list";

    // ---- The games wall's keys. The three walls share one address space, so each of these is a word no
    // film or series key uses: a key meaning two things would let a link copied between walls narrow
    // silently. q, sort, page and size are shared because they mean the same on all three, and the games
    // sort TOKENS differ (see GameSort). fav and list are not games keys: that wall has neither control.

    /// <summary>A player count, repeated. The plural noun the control asks about.</summary>
    public const string PlayersKey = "players";

    /// <summary>A playtime band, repeated. Not "runtime", which is a film's and is a sort token.</summary>
    public const string PlaytimeKey = "playtime";

    /// <summary>A suggested-age band, repeated. Not "cert": an age is not a certification.</summary>
    public const string AgeKey = "age";

    /// <summary>A mechanic by name, repeated.</summary>
    public const string MechanicKey = "mechanic";

    /// <summary>
    /// A category by name, repeated. Not "genre": that key carries TMDB's numeric ids.
    /// </summary>
    public const string CategoryKey = "category";

    /// <summary>"any" where a game need carry only one of the ticked mechanics. Absent means all.</summary>
    public const string MechanicsMatchKey = "mechmatch";

    /// <summary>The same for categories.</summary>
    public const string CategoriesMatchKey = "catmatch";

    /// <summary>"grouped" where expansions stand under their game. Absent means their own tiles.</summary>
    public const string ViewKey = "view";

    internal const string AnyMatch = "any";

    internal const string GroupedView = "grouped";

    /// <summary>
    /// How a chosen default view is stored. Never written to an address, which drops the default.
    /// </summary>
    internal const string TilesView = "tiles";

    /// <summary>
    /// The spelling of the favorites facet in a <c>fav</c> parameter.
    /// </summary>
    /// <remarks>
    /// A WORD and not a 1, matching <see cref="UnknownYear"/>: these addresses are meant to be sent to
    /// himself on another device, where <c>?fav=only</c> says what it filters and <c>?fav=1</c> has to be
    /// guessed at. Anything else in the parameter means no filter, which is the rule every value here
    /// follows.
    /// </remarks>
    internal const string FavoritesOnly = "only";

    /// <summary>The spelling of the "Year unknown" bucket in a <c>decade</c> parameter.</summary>
    internal const string UnknownYear = "unknown";

    /// <summary>
    /// The spelling of the "No content rating on TMDB" bucket in a <c>cert</c> parameter.
    /// </summary>
    /// <remarks>
    /// A WORD and not a 1, for the reason <see cref="UnknownYear"/> is: these addresses are meant to be sent
    /// to people. It rides the same key as the tokens because it is one more thing the facet can ask for.
    /// No token in either vocabulary spells it, in any case.
    /// </remarks>
    internal const string NoRating = "none";

    /// <summary>
    /// The bands the panel offers a radio for, in a build that draws the confidence group at all.
    /// <see cref="Confidence.Confident"/> is not one of them, so it is not readable from an address either: a
    /// filter the panel has no control for would narrow the list invisibly. Where
    /// <see cref="LocalOnlyFields.Shown"/> is false the panel offers no band, so <see cref="ReadBand"/> reads
    /// none, for the same reason.
    /// </summary>
    private static readonly Confidence[] OfferedBands = [Confidence.Uncertain, Confidence.Unmatched];

    // ================================================================ reading

    /// <summary>The filter an address asks for. Total: no input throws, and an unreadable value means none.</summary>
    /// <param name="wall">
    /// The asking wall with nothing chosen. What it says about itself -- <see cref="FilterState.DefaultSort"/>
    /// and <see cref="FilterState.OffersFranchiseOrder"/> -- governs the reading and is carried on the result.
    /// </param>
    public static FilterState Read(
        LocalOnlyFields localOnly, string? q, string? conf, string[]? genre, string[]? decade, string[]? cert,
        string? sort, string? fav, string? list, FilterState wall)
    {
        var decades = new List<int>();
        var unknown = false;

        foreach (var value in decade ?? [])
        {
            if (string.Equals(value, UnknownYear, StringComparison.OrdinalIgnoreCase)) unknown = true;
            else if (TryNumber(value, out var year)) decades.Add(year / 10 * 10);
        }

        var ratings = new List<string>();
        var noRating = false;

        foreach (var value in cert ?? [])
        {
            if (string.Equals(value, NoRating, StringComparison.OrdinalIgnoreCase)) noRating = true;
            else if (!string.IsNullOrWhiteSpace(value)) ratings.Add(value.Trim());
        }

        var genres = new List<int>();
        foreach (var value in genre ?? [])
            if (TryNumber(value, out var id)) genres.Add(id);

        return wall with
        {
            Query = (q ?? string.Empty).Trim(),
            Band = ReadBand(localOnly, conf),
            Genres = [.. genres.Distinct().Order()],
            Decades = [.. decades.Distinct().Order()],
            YearUnknown = unknown,
            Sort = ReadSort(sort, wall),
            Ratings = Certifications.Canonical(ratings),
            RatingNone = noRating,
            FavoritesOnly = string.Equals(fav, FavoritesOnly, StringComparison.OrdinalIgnoreCase),

            // The id is taken as it is written, with no validation here: this class cannot know which
            // lists a browser holds, and FilterState.Within is where an id nothing names is dropped. Blank
            // is nothing rather than a list called "".
            ListId = string.IsNullOrWhiteSpace(list) ? null : list.Trim(),
        };
    }

    /// <summary>
    /// The owner's own two facets alone, for a wall that offers only those.
    /// </summary>
    /// <remarks>
    /// <b>The nulls are the point.</b> The reading itself is wall-neutral -- it takes whichever default the
    /// asking wall carries -- and the series wall is the only one that reads this way today, because it is the
    /// only wall offering just these two facets. A state read this way carries no query, no
    /// band, no genre, no decade and the asking wall's default order, so an address that arrives at /tv
    /// carrying <c>?genre=18&amp;sort=year</c> -- a link copied from the movies wall, or a hand-typed guess
    /// -- asks for filters that wall has no control for and gets none of them. The same parameters are then
    /// REMOVED from the address by the next write, because <see cref="ParametersFor"/> spells every key it
    /// knows and a default is written as absent.
    /// </remarks>
    /// <param name="fav">The <c>fav</c> parameter as the address has it.</param>
    /// <param name="list">The <c>list</c> parameter as the address has it.</param>
    /// <param name="wall">The asking wall with nothing chosen, as <see cref="Read"/> takes it.</param>
    public static FilterState ReadMine(string? fav, string? list, FilterState wall) =>
        // This wall-neutral reading asks for no band, so which build it is makes no difference to it.
        Read(new LocalOnlyFields(Shown: false), null, null, null, null, null, null, fav, list, wall);

    private static Confidence? ReadBand(LocalOnlyFields localOnly, string? conf)
    {
        if (!localOnly.Shown) return null;

        foreach (var band in OfferedBands)
            if (string.Equals(BandToken(band), conf, StringComparison.OrdinalIgnoreCase)) return band;

        return null;
    }

    /// <summary>The page an address asks for, one-based. Anything that is not a positive whole number is page 1.</summary>
    public static int ReadPage(string? page) => TryNumber(page, out var number) ? number : 1;

    /// <summary>
    /// The size the page should use: the address's if it named one, otherwise the reader's stored choice,
    /// otherwise the wall's default.
    /// </summary>
    /// <remarks>
    /// <b>Offered and not merely positive.</b> <c>?size=7</c> would page a 1,456-title library into 208
    /// pages and the picker would show a size that is not one of its options -- a control that cannot say
    /// what the page is doing. <c>?size=5000</c> would decode every poster at once.
    /// <para>
    /// <b>A stored size applies only when the address names NEITHER a size nor a page.</b>
    /// <see cref="ParametersFor"/> drops a default instead of writing it, so a reader on the default
    /// sends a link with no size token -- which makes an explicit default and an unspecified size the
    /// same absence. A <c>page</c> is only meaningful in the size it was measured in, so a page token
    /// with no size token means the DEFAULT size: otherwise a shared <c>?page=3</c> would land a
    /// recipient holding 100 on a different hundred records than the sender was reading, with nothing on
    /// screen saying so.
    /// </para>
    /// <para>
    /// A token that is present but empty or unoffered counts as the address having spoken, and gets the
    /// default rather than the stored size: "?size=" is a mangled address, not a silent one.
    /// </para>
    /// </remarks>
    public static int ReadSize(string? size, string? page, int? stored)
    {
        if (TryNumber(size, out var number) && Paging.IsOffered(number)) return number;
        if (size is not null || page is not null) return Paging.DefaultSize;

        return stored is { } chosen && Paging.IsOffered(chosen) ? chosen : Paging.DefaultSize;
    }

    /// <summary>
    /// The order a token names, or the wall's default where it names none the wall offers.
    /// </summary>
    /// <remarks>
    /// <b>Offered and not merely named</b>, the rule <see cref="ReadSize"/> follows. A wall without the
    /// franchise order has no option for it, so reading its token there would leave the select blank: a
    /// control that cannot say what the page is doing.
    /// </remarks>
    public static SortOrder ReadSort(string? sort, FilterState wall)
    {
        foreach (var order in Enum.GetValues<SortOrder>())
        {
            if (order == SortOrder.Franchise && !wall.OffersFranchiseOrder) continue;
            if (string.Equals(SortToken(order), sort, StringComparison.OrdinalIgnoreCase)) return order;
        }

        return wall.DefaultSort;
    }

    /// <summary>The spelling of a sort in the address and in the select's option values: the enum name, lower case.</summary>
    public static string SortToken(SortOrder sort) => sort.ToString().ToLowerInvariant();

    private static string BandToken(Confidence band) => band.ToString().ToLowerInvariant();

    /// <summary>Digits only (no sign, no space, no separator), positive, and in range.</summary>
    private static bool TryNumber(string? text, out int number) =>
        int.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out number) && number > 0;

    // ================================================================ reading: games

    /// <summary>The games filter an address asks for. Total, like <see cref="Read"/>.</summary>
    /// <remarks>
    /// A mechanic or category is taken as written; <see cref="GameFilterState.Within"/> drops one no game
    /// carries, which this class cannot know.
    /// </remarks>
    public static GameFilterState ReadGames(
        string? q, string[]? players, string[]? playtime, string[]? age, string[]? mechanic, string[]? category,
        string? mechmatch, string? catmatch, string? view, string? sort) =>
        new()
        {
            Query = (q ?? string.Empty).Trim(),
            Players =
            [
                .. (players ?? []).Select(v => TryNumber(v, out var n) ? n : 0)
                    .Where(n => n is > 0 and <= GameFilterState.MostPlayersOffered)
                    .Distinct().Order(),
            ],
            Playtimes = ReadTokens<PlaytimeBand>(playtime, PlaytimeToken),
            Ages = ReadTokens<AgeBand>(age, AgeToken),
            Mechanics = ReadNames(mechanic),
            Categories = [.. ReadNames(category).Where(c => c != GameFilter.ExpansionCategory)],
            MechanicsMode = ReadMatch(mechmatch),
            CategoriesMode = ReadMatch(catmatch),
            View = ViewNamed(view) ?? GameView.Tiles,
            Sort = ReadGameSort(sort),
        };

    /// <summary>
    /// The view the games wall should use: the address's if it named one, otherwise the reader's stored
    /// choice, otherwise the default.
    /// </summary>
    /// <remarks>
    /// <see cref="ReadSize"/>'s rule, for its reasons. The stored view applies only when the address carries
    /// neither a view nor a page: a page is a place in the result, and is only meaningful in the view it was
    /// counted in, so a page with no view token is a page of the default view. A view token that is present
    /// and names nothing is the address having spoken, and gets the default.
    /// </remarks>
    public static GameView ReadView(string? view, string? page, GameView? stored) =>
        view is null && page is null ? stored ?? GameView.Tiles : ViewNamed(view) ?? GameView.Tiles;

    /// <summary>The view a token names, or null where it names none.</summary>
    public static GameView? ViewNamed(string? token) =>
        string.Equals(token, GroupedView, StringComparison.OrdinalIgnoreCase) ? GameView.Grouped
        : string.Equals(token, TilesView, StringComparison.OrdinalIgnoreCase) ? GameView.Tiles
        : null;

    /// <summary>The spelling of a view, in storage and, for one that is not the default, in the address.</summary>
    public static string ViewToken(GameView view) => view switch
    {
        GameView.Tiles => TilesView,
        GameView.Grouped => GroupedView,
        _ => throw new ArgumentOutOfRangeException(nameof(view), view, null),
    };

    /// <summary>The games order a token names, or <see cref="GameSort.Name"/>.</summary>
    public static GameSort ReadGameSort(string? sort)
    {
        foreach (var order in Enum.GetValues<GameSort>())
            if (string.Equals(SortToken(order), sort, StringComparison.OrdinalIgnoreCase)) return order;

        return GameSort.Name;
    }

    /// <summary>The spelling of a games sort in the address and in the select's option values.</summary>
    public static string SortToken(GameSort sort) => sort.ToString().ToLowerInvariant();

    /// <summary>The spelling of a playtime band in the address.</summary>
    public static string PlaytimeToken(PlaytimeBand band) => band switch
    {
        PlaytimeBand.UpTo30 => "upto30",
        PlaytimeBand.From31To60 => "31-60",
        PlaytimeBand.From61To120 => "61-120",
        PlaytimeBand.Over120 => "over120",
        _ => throw new ArgumentOutOfRangeException(nameof(band), band, null),
    };

    /// <summary>The spelling of an age band in the address.</summary>
    public static string AgeToken(AgeBand band) => band switch
    {
        AgeBand.UpTo8 => "upto8",
        AgeBand.From9To12 => "9-12",
        AgeBand.From13To14 => "13-14",
        AgeBand.Over14 => "over14",
        _ => throw new ArgumentOutOfRangeException(nameof(band), band, null),
    };

    private static T[] ReadTokens<T>(string[]? values, Func<T, string> token) where T : struct, Enum =>
    [
        .. Enum.GetValues<T>()
            .Where(band => (values ?? []).Contains(token(band), StringComparer.OrdinalIgnoreCase)),
    ];

    private static string[] ReadNames(string[]? values) =>
    [
        .. (values ?? []).Where(v => !string.IsNullOrWhiteSpace(v)).Select(v => v.Trim())
            .Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal),
    ];

    private static MatchMode ReadMatch(string? value) =>
        string.Equals(value, AnyMatch, StringComparison.OrdinalIgnoreCase) ? MatchMode.Any : MatchMode.All;

    // ================================================================ writing: games

    /// <summary>The games wall's <see cref="ParametersFor(FilterState, int, int)"/>.</summary>
    public static IReadOnlyDictionary<string, object?> ParametersFor(
        GameFilterState state, int page = 1, int size = Paging.DefaultSize) =>
        new Dictionary<string, object?>
        {
            [QueryKey] = string.IsNullOrWhiteSpace(state.Query) ? null : state.Query.Trim(),
            [PlayersKey] = state.Players.Select(n => n.ToString(CultureInfo.InvariantCulture)).ToArray(),
            [PlaytimeKey] = state.Playtimes.Select(PlaytimeToken).ToArray(),
            [AgeKey] = state.Ages.Select(AgeToken).ToArray(),
            [MechanicKey] = state.Mechanics.ToArray(),
            [CategoryKey] = state.Categories.ToArray(),
            [MechanicsMatchKey] = state.MechanicsMode == MatchMode.Any ? AnyMatch : null,
            [CategoriesMatchKey] = state.CategoriesMode == MatchMode.Any ? AnyMatch : null,
            [ViewKey] = state.View == GameView.Grouped ? GroupedView : null,
            [SortKey] = state.Sort == GameSort.Name ? null : SortToken(state.Sort),
            [PageKey] = page > 1 ? page : null,
            [SizeKey] = size == Paging.DefaultSize ? null : size,

            // The other walls', written as absent so that a write from here removes them.
            [ConfidenceKey] = null,
            [GenreKey] = null,
            [DecadeKey] = null,
            [CertKey] = null,
            [FavoriteKey] = null,
            [ListKey] = null,
        };

    /// <summary>The games wall's <see cref="Canonical(FilterState, int, int)"/>.</summary>
    public static string Canonical(GameFilterState state, int page, int size = Paging.DefaultSize) =>
        Joined(ParametersFor(state, page, size));

    /// <summary>The games wall's <see cref="WriteFilters(FilterState, int)"/>.</summary>
    /// <remarks>It takes a page as well: that wall keeps its page through a change that shows the same games.</remarks>
    public void WriteFilters(GameFilterState state, int size = Paging.DefaultSize, int page = 1) =>
        Replace(ParametersFor(state, page, size));

    // ================================================================ writing

    /// <summary>
    /// The parameters that stand for a state, keyed by name. A value of null (or an empty array) means "this
    /// parameter is absent", which is how a default is dropped; this is the shape
    /// <c>GetUriWithQueryParameters</c> takes. Arrays rather than lists, because that method accepts arrays and
    /// throws on a <see cref="List{T}"/>.
    /// </summary>
    /// <param name="size">
    /// The chosen page size. The default is <see cref="Paging.DefaultSize"/>, and at the default the
    /// parameter is DROPPED like every other default here -- so the address of an unfiltered first page is
    /// still just <c>/movies</c>. Both pages pass their own size explicitly; the default exists for a
    /// caller asking what a filter alone looks like, which is what most of the tests here do.
    /// </param>
    public static IReadOnlyDictionary<string, object?> ParametersFor(
        FilterState state, int page = 1, int size = Paging.DefaultSize) =>
        new Dictionary<string, object?>
        {
            [QueryKey] = string.IsNullOrWhiteSpace(state.Query) ? null : state.Query.Trim(),
            [ConfidenceKey] = state.Band is { } band ? BandToken(band) : null,
            [GenreKey] = state.Genres.ToArray(),
            [DecadeKey] = state.Decades.Select(d => d.ToString(CultureInfo.InvariantCulture))
                               .Concat(state.YearUnknown ? [UnknownYear] : []).ToArray(),
            [CertKey] = Certifications.Canonical(state.Ratings).Concat(state.RatingNone ? [NoRating] : []).ToArray(),
            [SortKey] = state.Sort == state.DefaultSort ? null : SortToken(state.Sort),
            [FavoriteKey] = state.FavoritesOnly ? FavoritesOnly : null,
            [ListKey] = state.ListId,
            [PageKey] = page > 1 ? page : null,
            [SizeKey] = size == Paging.DefaultSize ? null : size,

            // The games wall's, written as absent so that a write from here removes them.
            [PlayersKey] = null,
            [PlaytimeKey] = null,
            [AgeKey] = null,
            [MechanicKey] = null,
            [CategoryKey] = null,
            [MechanicsMatchKey] = null,
            [CategoriesMatchKey] = null,
            [ViewKey] = null,
        };

    /// <summary>
    /// A state and a page as one comparable string, built from <see cref="ParametersFor"/> so that it contains
    /// exactly what an address would. The page compares what it last wrote with what the router hands back by
    /// this, to tell the echo of its own navigation from the visitor following a link.
    /// </summary>
    public static string Canonical(FilterState state, int page, int size = Paging.DefaultSize) =>
        Joined(ParametersFor(state, page, size));

    private static string Joined(IReadOnlyDictionary<string, object?> parameters) =>
        string.Join('&', parameters.Select(p => p.Value switch
        {
            null => null,
            Array { Length: 0 } => null,
            Array values => p.Key + "=" + string.Join(',', values.Cast<object>().Select(Escaped)),
            var value => p.Key + "=" + Escaped(value),
        }).Where(part => part is not null));

    private static string Escaped(object value) =>
        Uri.EscapeDataString(Convert.ToString(value, CultureInfo.InvariantCulture)!);

    /// <summary>Writes a whole filter state, and with it the first page: any change of filter returns to page 1.</summary>
    /// <remarks>
    /// The size is carried through rather than dropped, because narrowing the list is not a change of mind
    /// about how much of it to show at once. A caller that leaves it out writes the default, which for a
    /// page that holds a chosen size would silently put the reader back on 60.
    /// </remarks>
    public void WriteFilters(FilterState state, int size = Paging.DefaultSize) =>
        Replace(ParametersFor(state, 1, size));

    /// <summary>
    /// Writes the page and the size it is measured in, in ONE navigation, leaving every other parameter as it is.
    /// </summary>
    /// <remarks>
    /// <b>One write and not two, because the pair is one event.</b> Two writes would put an address on the
    /// history stack describing a state the reader never chose -- the new size at the old page -- and the
    /// page would adopt it between the two renders. A page press writes the size too: the reader may be on a
    /// remembered size the address does not name yet, and a page alone is read as the default size.
    /// </remarks>
    public void WritePaging(int page, int size) =>
        Replace(new Dictionary<string, object?>
        {
            [PageKey] = page > 1 ? page : null,
            [SizeKey] = size == Paging.DefaultSize ? null : size,
        });

    /// <summary>The games wall's <see cref="WritePaging(int, int)"/>, which names the view as well.</summary>
    /// <remarks>
    /// A page with no view token is read as a page of the default view (<see cref="ReadView"/>), and a wall
    /// opened on a remembered view has an address that does not name it yet.
    /// </remarks>
    public void WritePaging(int page, int size, GameView view) =>
        Replace(new Dictionary<string, object?>
        {
            [PageKey] = page > 1 ? page : null,
            [SizeKey] = size == Paging.DefaultSize ? null : size,
            [ViewKey] = view == GameView.Grouped ? GroupedView : null,
        });

    private void Replace(IReadOnlyDictionary<string, object?> parameters)
    {
        // Always replace:true. Without it the back button walks backwards through forty filter states instead
        // of returning to wherever the user came from.
        nav.NavigateTo(nav.GetUriWithQueryParameters(parameters), replace: true);
    }
}
