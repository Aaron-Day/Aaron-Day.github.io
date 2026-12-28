using MovieLibrary.Core.Models;
using MovieLibrary.Core.Matching;

namespace MovieLibrary.Web.Models;

/// <summary>How the movies page orders what the filters leave. Every value has its own direction.</summary>
public enum SortOrder
{
    /// <summary>The movies wall's default: it stands the films of a franchise together, oldest first.</summary>
    /// <remarks>
    /// <para>
    /// A film files under the franchise the owner typed for it, else its sort title, else its title: the
    /// first of the three that is not blank once trimmed. So a film with no franchise takes its place among
    /// the franchises by its own name.
    /// </para>
    /// <para>
    /// Films that file under the same words are ordered by release date, earliest first, and then by record
    /// key. A film with a year and no release date is placed by its year, ahead of that year's dated films; a
    /// film with neither comes after those that have one.
    /// </para>
    /// <para>The series wall does not offer this order: a series publishes no franchise.</para>
    /// </remarks>
    Franchise,

    /// <summary>A to Z. The series wall's default, and offered on both walls.</summary>
    /// <remarks>
    /// A title files under its sort title where it has one, else its title. The walls differ over a sort
    /// title that is blank: the movies wall skips it and files the film under its title, and the series wall
    /// files the series under the blank itself. On the movies wall, films that file under the same words are
    /// then ordered by release date, earliest first, and then by record key; the franchise plays no part. On
    /// the series wall there is no date step: the slug settles a tie.
    /// </remarks>
    Title,

    /// <summary>Newest first. A film with no year sorts after every film that has one.</summary>
    Year,

    /// <summary>Longest first.</summary>
    Runtime,

    /// <summary>Highest rating first. Which rating that is differs between the walls.</summary>
    /// <remarks>
    /// <para>
    /// <b>On the movies wall there are three tiers.</b> A film the owner has scored ranks by his score. A film
    /// he has not scored ranks, on the same ten-point scale, by TMDB's vote where that is above zero. A film
    /// with neither comes after all of those. His score replaces the vote outright, so a film he gave 8 sits
    /// below an unscored film TMDB puts at 8.4.
    /// </para>
    /// <para>
    /// <b>On the series wall only his score ranks.</b> Every series he has not scored comes after all of
    /// those he has.
    /// </para>
    /// <para>
    /// <b>No score is never read as zero.</b> Nought is a verdict he can give, and the ten-point scale starts
    /// there, so a title with nothing to rank it by cannot be mixed in among the ones he rated nought. A vote
    /// of zero, by contrast, is no measurement: it is what an unmatched film carries.
    /// </para>
    /// <para>
    /// Titles that tie, including those with nothing to rank them by, are ordered by sort title, else title,
    /// and then by record key on the movies wall or slug on the series wall. No release date is consulted.
    /// </para>
    /// </remarks>
    Rating,
}

/// <summary>One genre the facet offers: TMDB's id and the name the visitor reads.</summary>
public readonly record struct GenreOption(int Id, string Name);

/// <summary>
/// Everything the facet panel can say, and nothing else. The page number is NOT in here: a page is where in
/// the result the visitor is, and every change to this record sends them back to the first one.
/// </summary>
/// <remarks>
/// <para>
/// <b>Within one facet the choices are OR, across facets they are AND.</b> Ticking Drama and Comedy shows films
/// that are either; ticking Drama and the 1990s shows the Dramas of the 1990s. A film cannot be in two decades,
/// so for decades OR is the only reading that works, and genres follow the same rule so that the two checkbox
/// groups behave alike.
/// </para>
/// <para>
/// <b>The query is held trimmed.</b> A search of nothing but spaces is no search, and it must not write
/// <c>?q=%20</c> into the address bar.
/// </para>
/// <para>
/// <b>Genres and Decades are sorted and distinct</b>, which is what lets two states be compared by their
/// canonical text (see <c>QueryState.Canonical</c>) instead of by a hand-written equality over two lists.
/// </para>
/// </remarks>
public sealed record FilterState(
    string Query,
    Confidence? Band,
    IReadOnlyList<int> Genres,
    IReadOnlyList<int> Decades,
    bool YearUnknown,
    SortOrder Sort,
    bool FavoritesOnly = false,
    string? ListId = null,
    IReadOnlyList<string>? Ratings = null,
    bool RatingNone = false)
{
    /// <summary>The certification tokens ticked. Empty means the facet is not narrowing anything.</summary>
    public IReadOnlyList<string> Ratings { get; init; } = Ratings ?? [];

    /// <summary>
    /// The order this state's wall shows when nothing has been chosen: the one value of <see cref="Sort"/>
    /// the address leaves out, and what an absent or unreadable <c>sort</c> is read as.
    /// </summary>
    /// <remarks>
    /// Carried by the state so that the reader and the writer of an address cannot be told two different
    /// defaults. A wall states it once, in <see cref="Unfiltered"/>, and every <c>with</c> keeps it.
    /// <para>
    /// The movies wall's default is <see cref="SortOrder.Franchise"/>; the series wall's is
    /// <see cref="SortOrder.Title"/>. The value here when none is set is the series wall's, so a movies state
    /// built with <c>new</c> that omits this silently behaves as a series state: its address leaves out Title
    /// and spells out Franchise, and nothing fails at build or run time. The movies wall MUST set it, which
    /// <see cref="Unfiltered"/> does.
    /// </para>
    /// </remarks>
    public SortOrder DefaultSort { get; init; } = SortOrder.Title;

    /// <summary>
    /// Whether this state's wall offers <see cref="SortOrder.Franchise"/>. The panel draws the option only
    /// where this is true, and the address reader takes the token only where this is true.
    /// </summary>
    /// <remarks>
    /// <b>Stated on its own and never worked out from <see cref="DefaultSort"/>.</b> Which order a wall
    /// opens in and which orders it offers are two facts: a wall that changed its default to Title would
    /// still offer the franchise order, and a test of the default would silently take the option away.
    /// </remarks>
    public bool OffersFranchiseOrder { get; init; }

    /// <summary>No filter at all, in a wall's own default order: what it shows with an empty address.</summary>
    public static FilterState Unfiltered(SortOrder defaultSort, bool offersFranchiseOrder) =>
        new("", null, [], [], false, defaultSort)
        {
            DefaultSort = defaultSort,
            OffersFranchiseOrder = offersFranchiseOrder,
        };

    /// <summary>No filter at all, on a wall that opens in title order and offers no franchise order.</summary>
    public static FilterState Default { get; } = Unfiltered(SortOrder.Title, offersFranchiseOrder: false);

    /// <summary>
    /// Whether anything is narrowing the list. Sort is deliberately not counted: it reorders what is shown and
    /// removes nothing, so "Clear all filters" leaves it alone and the opening announcement is not replaced by a
    /// count merely because the visitor chose a different order.
    /// </summary>
    public bool IsFiltering => HasCatalogFacet || FavoritesOnly || ListId is not null;

    /// <summary>
    /// Whether any of the CATALOG's own facets is on: the search, the confidence band, genres, decades,
    /// year unknown, and the certification group. The owner's two facets (favorites and a list) are not
    /// among them.
    /// </summary>
    /// <remarks>
    /// <b>The one place that lists them</b>, read by <see cref="IsFiltering"/> and by
    /// <c>FilterText.NothingShown</c>, which used to keep its own hand-copied list and let it drift when
    /// the certification group was added (a ticked rating over an empty wall then said "You have not marked
    /// any favorites yet."). A new catalog facet is added here and nowhere else.
    /// </remarks>
    public bool HasCatalogFacet =>
        Query.Length > 0 || Band is not null || Genres.Count > 0 || Decades.Count > 0 || YearUnknown
        || Ratings.Count > 0 || RatingNone;

    /// <summary>This state with one genre ticked or unticked.</summary>
    public FilterState WithGenre(int id, bool on) => this with { Genres = Toggle(Genres, id, on) };

    /// <summary>This state with one decade (the first year of it, 1990 for the 1990s) ticked or unticked.</summary>
    public FilterState WithDecade(int decade, bool on) => this with { Decades = Toggle(Decades, decade, on) };

    /// <summary>This state with one certification ticked or unticked.</summary>
    public FilterState WithRating(string token, bool on) => this with { Ratings = Toggle(Ratings, token, on) };

    /// <summary>This state with "No content rating on TMDB" ticked or unticked.</summary>
    public FilterState WithRatingNone(bool on) => this with { RatingNone = on };

    /// <remarks>Ordinal: a token is TMDB's own spelling, and folding case would merge two it keeps apart.</remarks>
    private static string[] Toggle(IReadOnlyList<string> current, string value, bool on) =>
        Certifications.Canonical(
            on ? current.Append(value) : current.Where(v => !string.Equals(v, value, StringComparison.Ordinal)));

    private static int[] Toggle(IReadOnlyList<int> current, int value, bool on) =>
        [.. (on ? current.Append(value) : current.Where(v => v != value)).Distinct().Order()];

    /// <summary>
    /// The state that can actually be shown: choices the panel has no control for are dropped. A genre the
    /// catalog's meta does not name, a decade no film is in, and "Year unknown" when every film has a year are
    /// all things an address can ask for and the panel cannot display, and a filter the visitor can neither see
    /// nor untick must not be silently narrowing the list.
    /// </summary>
    public FilterState Within(
        IEnumerable<int> genres, IEnumerable<int> decades, bool yearUnknownExists,
        IEnumerable<string> ratings, bool noRatingExists, IEnumerable<string> lists)
    {
        var knownRatings = ratings.ToHashSet(StringComparer.Ordinal);
        var knownGenres = genres.ToHashSet();
        var knownDecades = decades.ToHashSet();
        var knownLists = lists.ToHashSet(StringComparer.Ordinal);

        return this with
        {
            Genres = [.. Genres.Where(knownGenres.Contains)],
            Decades = [.. Decades.Where(knownDecades.Contains)],
            YearUnknown = YearUnknown && yearUnknownExists,

            // A rating this wall holds nothing in -- the film and series vocabularies are disjoint, so
            // ?cert=TV-MA on the movies wall names a real rating that wall can never match -- and the
            // "no rating" bucket when no title was checked and found bare. Neither has a control.
            Ratings = [.. Ratings.Where(knownRatings.Contains)],
            RatingNone = RatingNone && noRatingExists,

            // A LIST THIS BROWSER DOES NOT HAVE, which is a shape the others are not: an address carrying
            // ?list= travels, and the id in it means nothing on another device or after the list is
            // deleted. Dropped rather than left to match nothing, because a filter that empties the wall
            // and offers no control to undo it is a wall that looks broken.
            ListId = ListId is { } id && knownLists.Contains(id) ? id : null,
        };
    }
}
