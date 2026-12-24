using System.Globalization;
using MovieLibrary.Core.Matching;
using MovieLibrary.Core.Models;
using MovieLibrary.Web.Models;

namespace MovieLibrary.Web.Services;

/// <summary>What the films page shows for a filter: the pure half of the facet panel, with no component in it.</summary>
public static class CatalogFilter
{
    /// <summary>
    /// The films that pass every facet, in the order the state asks for. Never reorders or mutates
    /// <paramref name="films"/>.
    /// </summary>
    /// <remarks>
    /// <para>
    /// <b>Search is a plain case-insensitive substring over the title and every director.</b> No fuzzy matching,
    /// no diacritic folding, no splitting into words: <c>OrdinalIgnoreCase</c> is the whole rule.
    /// </para>
    /// <para>
    /// <b>The band is <see cref="ConfidenceBand.Of"/> and is never recomputed from <c>Mc</c> here.</b> That method
    /// reads the id before the score, because the pipeline writes <c>Mc: 0</c> for an unmatched film whatever its
    /// best candidate scored.
    /// </para>
    /// <para>
    /// <b>Sort is by the SORT title -- <c>Srt ?? T</c> -- culture-aware and case-insensitive, with the key as the
    /// last tiebreak</b> so two films that differ only in the thing being sorted by never swap places between
    /// renders. See <see cref="SortTitleOf"/> for what <c>Srt</c> is and what it changes on screen.
    /// </para>
    /// <para>
    /// <b>The year and runtime orders break their ties on the same key</b>, and that is the requirement rather
    /// than consistency for its own sake: a title tiebreak IS title ordering, so a film filed under E in the
    /// default view and under T in the year view would be the worse outcome. There is one title order here.
    /// </para>
    /// </remarks>
    public static IReadOnlyList<MovieRecord> Apply(
        IReadOnlyList<MovieRecord> films, FilterState state, PreferenceStore marks)
    {
        IEnumerable<MovieRecord> shown = Marked(films, state, marks, TitleKind.Film, m => m.K);

        if (state.Query.Length > 0)
            shown = shown.Where(m => Mentions(m, state.Query));

        if (state.Band is { } band)
            shown = shown.Where(m => ConfidenceBand.Of(m) == band);

        if (state.Genres.Count > 0)
            shown = shown.Where(m => m.G is { } genres && genres.Any(state.Genres.Contains));

        if (state.Decades.Count > 0 || state.YearUnknown)
            shown = shown.Where(m => m.Y is { } year ? state.Decades.Contains(DecadeOf(year)) : state.YearUnknown);

        if (state.Ratings.Count > 0 || state.RatingNone)
            shown = shown.Where(m => MatchesRating(m.Cert, m.CertChecked, state));

        return [.. Order(shown, state.Sort, marks)];
    }

    /// <summary>
    /// The series that pass every facet the series wall offers, in the order the state asks for.
    /// </summary>
    /// <remarks>
    /// <para>
    /// <b>THIS WALL USED TO OFFER NEITHER SEARCH NOR SORT, AND THAT WAS A RULING RATHER THAN AN
    /// OVERSIGHT.</b> It is recorded here because it was overturned deliberately, by the owner, on
    /// 2026-12-01: the argument was that <c>shows.json</c> is written in the order his sheet puts the
    /// series in and that a page which re-sorted would disagree with the file for no reason a reader
    /// could see. What that argument actually supports is a DEFAULT, not the absence of a control -- the
    /// films wall is written from its own sheet in the same way and has always offered sort -- and the
    /// cost of the omission was that crossing from one wall to the other took the search box away.
    /// </para>
    /// <para>
    /// <b>GENRE IS STILL OUT, AND THAT ONE IS THE DATA TALKING.</b> A film carries <c>G</c>, a list of
    /// TMDB genre ids the checkboxes match against; a series carries <c>Ag</c>, ONE aggregate genre
    /// string meant for display. There is nothing to tick. <see cref="FilterState.Genres"/> is therefore
    /// not read here at all: a /tv address carrying genre ids filters nothing, which is the same answer
    /// the panel gives by never offering the control.
    /// </para>
    /// <para>
    /// <b>SEARCH READS THE TITLE ALONE</b>, where the films wall also reads every director, because
    /// <see cref="ShowSummary"/> has no directors to read. The label above the box says so rather than
    /// leaving a visitor to discover it: "Search titles" on this wall, "Search titles and directors" on
    /// the other.
    /// </para>
    /// <para>
    /// <b>THE BAND IS <see cref="ConfidenceBand.Of(ShowSummary)"/></b> and is never recomputed from
    /// <c>Mc</c> here, for the same reason the films wall gives: that method reads the id before the
    /// score, because an unmatched row carries <c>Mc: 0</c> whatever its best candidate scored.
    /// </para>
    /// </remarks>
    public static IReadOnlyList<ShowSummary> ApplyToShows(
        IReadOnlyList<ShowSummary> shows, FilterState state, PreferenceStore marks)
    {
        IEnumerable<ShowSummary> shown = Marked(shows, state, marks, TitleKind.Series, s => s.Slug);

        if (state.Query.Length > 0)
            shown = shown.Where(s => s.T.Contains(state.Query, StringComparison.OrdinalIgnoreCase));

        if (state.Band is { } band)
            shown = shown.Where(s => ConfidenceBand.Of(s) == band);

        if (state.Decades.Count > 0 || state.YearUnknown)
            shown = shown.Where(s =>
                s.FirstYear is { } year ? state.Decades.Contains(DecadeOf(year)) : state.YearUnknown);

        if (state.Ratings.Count > 0 || state.RatingNone)
            shown = shown.Where(s => MatchesRating(s.Cert, s.CertChecked, state));

        return [.. Order(shown, state.Sort, marks)];
    }

    /// <summary>
    /// What the owner has marked, over either wall: the star and the list, by the key the build wrote.
    /// </summary>
    /// <remarks>
    /// <b>ONE implementation for both walls, which is the point of the generic.</b> A film is keyed by its
    /// published key and a series by its slug -- the same two keys the record pages and the tiles write
    /// marks under -- and everything else about the two facets is identical, so a second copy here would
    /// be the place where the series wall quietly started answering "favorites only" differently.
    /// <para>
    /// A list the browser does not hold is NOT handled here: <see cref="FilterState.Within"/> drops that
    /// id before a wall ever asks, so a filter nothing can untick never reaches this method.
    /// </para>
    /// </remarks>
    private static IEnumerable<T> Marked<T>(
        IReadOnlyList<T> items, FilterState state, PreferenceStore marks, TitleKind kind, Func<T, string> keyOf)
    {
        IEnumerable<T> shown = items;

        if (state.FavoritesOnly) shown = shown.Where(item => marks.IsFavorite(kind, keyOf(item)));

        if (state.ListId is { } list) shown = shown.Where(item => marks.IsInList(kind, keyOf(item), list));

        return shown;
    }

    private static bool Mentions(MovieRecord film, string query) =>
        film.T.Contains(query, StringComparison.OrdinalIgnoreCase)
        || (film.Dir is { } directors && directors.Any(d => d.Contains(query, StringComparison.OrdinalIgnoreCase)));

    private static IEnumerable<MovieRecord> Order(
        IEnumerable<MovieRecord> films, SortOrder sort, PreferenceStore marks) => sort switch
    {
        // HIS OWN SCORE, HIGHEST FIRST, AND EVERYTHING UNSCORED AFTER ALL OF IT. int.MinValue rather than
        // -1 or 0 for "not scored": nought is a verdict on this scale, so an unscored film may not sort
        // among the ones he gave nought to. The tiebreak is the same title-then-key pair the other orders
        // use, so the hundred films he gave 8 are in title order inside that block -- and the unscored
        // tail is the default view's order exactly.
        SortOrder.Rating => films
            .OrderByDescending(m => marks.RatingOf(TitleKind.Film, m.K) ?? int.MinValue)
            .ThenBy(SortTitleOf, Titles).ThenBy(m => m.K, StringComparer.Ordinal),
        SortOrder.Year => films
            .OrderByDescending(m => m.Y ?? int.MinValue)   // newest first, and a film with no year after them all
            .ThenBy(SortTitleOf, Titles).ThenBy(m => m.K, StringComparer.Ordinal),
        SortOrder.Runtime => films
            .OrderByDescending(m => m.Rt)
            .ThenBy(SortTitleOf, Titles).ThenBy(m => m.K, StringComparer.Ordinal),
        _ => films
            .OrderBy(SortTitleOf, Titles).ThenBy(m => m.K, StringComparer.Ordinal),
    };

    /// <summary>
    /// The same four orders over series, tie-broken on the slug the build wrote.
    /// </summary>
    /// <remarks>
    /// <b><see cref="SortOrder.Runtime"/> IS THE ONE MEMBER THAT CANNOT MEAN WHAT IT MEANS ON THE OTHER
    /// WALL.</b> A series has no runtime -- <see cref="ShowSummary"/> carries seasons and episodes and no
    /// minutes at all -- so "Longest first" is ordered here by TOTAL EPISODES, and the series wall's
    /// select says "Episodes, most first" where the films wall says "Runtime, longest first". The option
    /// keeps its place among the orders both walls offer, under the same control: what changes is the word,
    /// because the word is the only honest part. There are no minutes to sort a series by, and dropping the
    /// option would leave this wall with no order by size at all. The two selects are not the same length in
    /// any case: the films wall alone offers the franchise order.
    /// <para>
    /// EVERY ORDER TIE-BREAKS ON THE SORT TITLE AND THEN THE SLUG, exactly as the films wall breaks on
    /// the sort title and then the key, so two series that differ only in the thing being sorted by never
    /// swap places between renders.
    /// </para>
    /// </remarks>
    private static IEnumerable<ShowSummary> Order(
        IEnumerable<ShowSummary> shows, SortOrder sort, PreferenceStore marks) => sort switch
    {
        SortOrder.Rating => shows
            .OrderByDescending(s => marks.RatingOf(TitleKind.Series, s.Slug) ?? int.MinValue)
            .ThenBy(SortTitleOf, Titles).ThenBy(s => s.Slug, StringComparer.Ordinal),
        SortOrder.Year => shows
            .OrderByDescending(s => s.FirstYear ?? int.MinValue)
            .ThenBy(SortTitleOf, Titles).ThenBy(s => s.Slug, StringComparer.Ordinal),
        SortOrder.Runtime => shows
            .OrderByDescending(s => s.TotalEpisodes)
            .ThenBy(SortTitleOf, Titles).ThenBy(s => s.Slug, StringComparer.Ordinal),
        _ => shows
            .OrderBy(SortTitleOf, Titles).ThenBy(s => s.Slug, StringComparer.Ordinal),
    };

    /// <summary>
    /// Where a film files: its sort title when it has one, its display title when it does not. THE ONE PLACE
    /// this app decides that, so the three orders above cannot drift into two different title orders.
    /// </summary>
    /// <remarks>
    /// <c>MovieRecord.Srt</c> is null unless the title sorts somewhere its display title would not -- the
    /// pipeline strips one leading English article, and <c>titles.sort</c> in the record store overrides what
    /// it derived -- so <c>Srt ?? T</c> is the whole rule. Sorting on <c>Srt</c> alone would file the great
    /// majority of the catalog under null.
    /// <para>
    /// WHAT THIS CHANGES ON SCREEN, decided by the owner: a leading article stops counting.
    /// <i>The Empire Strikes Back</i> carries <c>Srt</c> "Empire Strikes Back" and files under E, not T. The
    /// DISPLAY title is untouched -- the tile still reads "The Empire Strikes Back" -- and search still reads
    /// <c>T</c>, because a visitor typing "the empire" is typing what they can see.
    /// </para>
    /// </remarks>
    private static string SortTitleOf(MovieRecord film) => film.Srt ?? film.T;

    /// <summary>Where a series files, by the same rule and for the same reason as a film's.</summary>
    private static string SortTitleOf(ShowSummary show) => show.Srt ?? show.T;

    private static readonly StringComparer Titles = StringComparer.InvariantCultureIgnoreCase;

    /// <summary>
    /// The genres the panel offers, from <c>CatalogMeta.Genres</c>, sorted by name. THE ONE PLACE the map's string
    /// keys become the integers <c>MovieRecord.G</c> carries, so no comparison site converts for itself. A key that
    /// is not a positive integer, or a name that is blank, is dropped: neither can be matched against a film, and a
    /// bare id on screen is exactly what the facet must never show.
    /// </summary>
    public static IReadOnlyList<GenreOption> GenreOptions(CatalogMeta meta) =>
    [
        .. meta.Genres
            .Select(g => (Parsed: int.TryParse(g.Key, NumberStyles.None, CultureInfo.InvariantCulture, out var id), Id: id, g.Value))
            .Where(g => g.Parsed && g.Id > 0 && !string.IsNullOrWhiteSpace(g.Value))
            .Select(g => new GenreOption(g.Id, g.Value.Trim()))
            .OrderBy(g => g.Name, Titles).ThenBy(g => g.Id),
    ];

    /// <summary>The decades some film is in, newest first. A decade nobody is in is not worth a checkbox.</summary>
    public static IReadOnlyList<int> DecadesOf(IReadOnlyList<MovieRecord> films) =>
        [.. films.Where(m => m.Y is not null).Select(m => DecadeOf(m.Y!.Value)).Distinct().OrderDescending()];

    /// <summary>Whether any film has no year, and so whether "Year unknown" is worth offering.</summary>
    public static bool AnyYearUnknown(IReadOnlyList<MovieRecord> films) => films.Any(m => m.Y is null);

    /// <summary>The decades some series began in, newest first.</summary>
    /// <remarks>
    /// <b>FIRST year and not every year the series ran.</b> A show that began in 1989 and ended in 2013
    /// belongs to one decade here, the one its tile prints, because the checkbox beside "1980s" has to
    /// mean the same thing as the number on screen. Filing that series under four decades would make the
    /// counts on this wall unreconcilable with the tiles under them.
    /// </remarks>
    public static IReadOnlyList<int> DecadesOfShows(IReadOnlyList<ShowSummary> shows) =>
        [.. shows.Where(s => s.FirstYear is not null)
            .Select(s => DecadeOf(s.FirstYear!.Value)).Distinct().OrderDescending()];

    /// <summary>Whether any series has no first year, and so whether "Year unknown" is worth offering.</summary>
    public static bool AnyShowYearUnknown(IReadOnlyList<ShowSummary> shows) =>
        shows.Any(s => s.FirstYear is null);

    /// <summary>Whether one title answers the certification facet.</summary>
    /// <remarks>
    /// <para>
    /// A title NEVER CHECKED answers neither a ticked token nor the absent bucket, so ticking anything in
    /// this facet hides it. That is correct and is the one visible consequence of the backfill being
    /// incomplete: the wall looks emptier than the total until the job has run.
    /// </para>
    /// <para>
    /// <c>StringComparer.Ordinal</c>, because the token is TMDB's own spelling and folding case would
    /// merge tokens it keeps apart.
    /// </para>
    /// </remarks>
    private static bool MatchesRating(string? cert, bool? wasChecked, FilterState state) =>
        !string.IsNullOrWhiteSpace(cert)
            ? state.Ratings.Contains(cert, StringComparer.Ordinal)
            : state.RatingNone && wasChecked is true;

    /// <summary>The certifications some title on this wall holds, in scale order.</summary>
    /// <remarks>
    /// Scale order from <see cref="Certifications"/>, then anything TMDB returned that the scale does not
    /// name, in the order it was met. A token the scale does not know is shown rather than dropped: the
    /// page reports what the source says. Offering only what something holds follows the Genre rule --
    /// a box that matches nothing is a control whose every use is a no-op.
    /// </remarks>
    private static IReadOnlyList<string> Scale(IEnumerable<string?> held, IReadOnlyList<string> scale)
    {
        var seen = held.Where(c => !string.IsNullOrWhiteSpace(c)).Select(c => c!)
            .Distinct(StringComparer.Ordinal).ToList();

        return [.. scale.Where(s => seen.Contains(s, StringComparer.Ordinal)),
                .. seen.Where(s => !scale.Contains(s, StringComparer.Ordinal))];
    }

    /// <summary>The certifications some film holds, in scale order.</summary>
    public static IReadOnlyList<string> RatingOptions(IReadOnlyList<MovieRecord> films) =>
        Scale(films.Select(f => f.Cert), Certifications.Films);

    /// <summary>The certifications some series holds, in scale order.</summary>
    public static IReadOnlyList<string> RatingOptionsForShows(IReadOnlyList<ShowSummary> shows) =>
        Scale(shows.Select(s => s.Cert), Certifications.Series);

    /// <summary>Whether some film was checked and TMDB carried nothing. Never-checked does not count.</summary>
    public static bool AnyWithNoRating(IReadOnlyList<MovieRecord> films) =>
        films.Any(f => string.IsNullOrWhiteSpace(f.Cert) && f.CertChecked is true);

    /// <summary>Whether some series was checked and TMDB carried nothing. Never-checked does not count.</summary>
    public static bool AnyShowWithNoRating(IReadOnlyList<ShowSummary> shows) =>
        shows.Any(s => string.IsNullOrWhiteSpace(s.Cert) && s.CertChecked is true);

    /// <summary>"1990s". The decade is a year, and the year is not a quantity, so it is never grouped (1,990s).</summary>
    public static string DecadeLabel(int decade) => decade.ToString(CultureInfo.InvariantCulture) + "s";

    private static int DecadeOf(int year) => year / 10 * 10;
}
