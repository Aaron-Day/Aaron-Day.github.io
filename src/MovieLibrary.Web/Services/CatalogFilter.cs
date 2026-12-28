using System.Globalization;
using MovieLibrary.Core.Matching;
using MovieLibrary.Core.Models;
using MovieLibrary.Web.Models;

namespace MovieLibrary.Web.Services;

/// <summary>What the movies page shows for a filter: the pure half of the facet panel, with no component in it.</summary>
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
    /// <b>What a film files under is compared culture-aware and case-insensitive, and the record key is the
    /// last tiebreak in every order</b>, so two films that are equal in everything else never swap places
    /// between renders. See <see cref="SortTitleOf(MovieRecord)"/> for the title a film files under and
    /// <see cref="FranchiseKeyOf"/> for the franchise order's key.
    /// </para>
    /// <para>
    /// <b>The year, runtime and rating orders break their ties on the sort title and then the record key.</b>
    /// That sort title is the one the title order files by, and that is the requirement rather than consistency
    /// for its own sake: a film filed under E in title order and under T in the year view would be the worse
    /// outcome.
    /// </para>
    /// <para>
    /// <b>The franchise and title orders alone put the release date between their leading key and the record
    /// key.</b> So two films with the same sort title, level on year, runtime or rating, can stand one way
    /// round in title order and the other way round in the order by that quantity. That split is the owner's
    /// decision: he asked for the date in those two orders, was offered it for the other three and declined.
    /// Do not extend it to them.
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
    /// movies wall is written from its own sheet in the same way and has always offered sort -- and the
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
    /// <b>SEARCH READS THE TITLE ALONE</b>, where the movies wall also reads every director, because
    /// <see cref="ShowSummary"/> has no directors to read. The label above the box says so rather than
    /// leaving a visitor to discover it: "Search series" on this wall, "Search movies and directors" on
    /// the other.
    /// </para>
    /// <para>
    /// <b>THE BAND IS <see cref="ConfidenceBand.Of(ShowSummary)"/></b> and is never recomputed from
    /// <c>Mc</c> here, for the same reason the movies wall gives: that method reads the id before the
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
        SortOrder.Franchise => films
            .OrderBy(FranchiseKeyOf, Titles)
            .ThenBy(ReleasedKeyOf, StringComparer.Ordinal)
            .ThenBy(m => m.K, StringComparer.Ordinal),
        // HIS SCORE WHERE HE GAVE ONE, OTHERWISE TMDB'S, AND AN UNMEASURED FILM AFTER ALL OF IT.
        // A zero vote is NOT a score of zero: it is what an unmatched film carries, and this app already
        // reads it that way -- the film page and the tile print the vote only when it is above zero.
        // double.MinValue, not 0 and not -1, because nought IS a verdict on his ten-point scale and an
        // unmeasured film may not sort among the films he thought were worthless.
        SortOrder.Rating => films
            .OrderByDescending(m => marks.RatingOf(TitleKind.Film, m.K) is { } own ? (double)own
                : m.Vote > 0d ? m.Vote
                : double.MinValue)
            .ThenBy(SortTitleOf, Titles).ThenBy(m => m.K, StringComparer.Ordinal),
        SortOrder.Year => films
            .OrderByDescending(m => m.Y ?? int.MinValue)   // newest first, and a film with no year after them all
            .ThenBy(SortTitleOf, Titles).ThenBy(m => m.K, StringComparer.Ordinal),
        SortOrder.Runtime => films
            .OrderByDescending(m => m.Rt)
            .ThenBy(SortTitleOf, Titles).ThenBy(m => m.K, StringComparer.Ordinal),
        _ => films
            .OrderBy(SortTitleOf, Titles)
            .ThenBy(ReleasedKeyOf, StringComparer.Ordinal)
            .ThenBy(m => m.K, StringComparer.Ordinal),
    };

    /// <summary>
    /// The same four orders over series, tie-broken on the slug the build wrote.
    /// </summary>
    /// <remarks>
    /// <b><see cref="SortOrder.Runtime"/> IS THE ONE MEMBER THAT CANNOT MEAN WHAT IT MEANS ON THE OTHER
    /// WALL.</b> A series has no runtime -- <see cref="ShowSummary"/> carries seasons and episodes and no
    /// minutes at all -- so "Longest first" is ordered here by TOTAL EPISODES, and the series wall's
    /// select says "Episodes, most first" where the movies wall says "Runtime, longest first". The option
    /// keeps its place among the orders both walls offer, under the same control: what changes is the word,
    /// because the word is the only honest part. There are no minutes to sort a series by, and dropping the
    /// option would leave this wall with no order by size at all. The two selects are not the same length in
    /// any case: the movies wall alone offers the franchise order.
    /// <para>
    /// EVERY ORDER HERE TIE-BREAKS ON THE SORT TITLE AND THEN THE SLUG, so two series that differ only in the
    /// thing being sorted by never swap places between renders. The movies wall does the same with its record
    /// key in its year, runtime and rating orders; its franchise and title orders put a release date before
    /// the key, which no order here does.
    /// </para>
    /// <para>
    /// <b><see cref="SortOrder.Rating"/> IS HIS OWN SCORE ALONE HERE</b>, where the movies wall falls back to
    /// TMDB's vote for a film he has not scored.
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
    /// The title a film files under: its sort title when it has one that is not blank, its display title when
    /// it does not. THE ONE PLACE the movies wall decides that, so no two of its orders can drift into two
    /// different title orders.
    /// </summary>
    /// <remarks>
    /// <c>MovieRecord.Srt</c> is null unless the title sorts somewhere its display title would not -- the
    /// pipeline strips one leading English article, and <c>titles.sort</c> in the record store overrides what
    /// it derived. Sorting on <c>Srt</c> alone would file about half of the catalog's films under null.
    /// <para>
    /// WHAT THIS CHANGES ON SCREEN, decided by the owner: a leading article stops counting.
    /// <i>The Empire Strikes Back</i> carries <c>Srt</c> "Empire Strikes Back" and files under E, not T. The
    /// DISPLAY title is untouched -- the tile still reads "The Empire Strikes Back" -- and search still reads
    /// <c>T</c>, because a visitor typing "the empire" is typing what they can see.
    /// </para>
    /// </remarks>
    private static string SortTitleOf(MovieRecord film) => FirstNamed(film.Srt, film.T);

    /// <summary>
    /// Where a series files: its sort title when it has one, its display title when it does not. Unlike a
    /// film's, a blank sort title is not skipped here. The movies wall skips one because of the owner's words
    /// for that wall, "use the first non-whitespace/non-empty/non-null field". This wall keeps the plain
    /// fallback, and no blank reaches either wall today: the pipeline drops a blank sort override, and the
    /// published catalog holds no blank sort title.
    /// </summary>
    private static string SortTitleOf(ShowSummary show) => show.Srt ?? show.T;

    /// <summary>The first string, trimmed, unless that leaves nothing; then the fallback as it stands.</summary>
    private static string FirstNamed(string? first, string fallback) =>
        first?.Trim() is { Length: > 0 } named ? named : fallback;

    /// <summary>
    /// Where a film files in the franchise order: under its franchise, else its sort title, else its title,
    /// the first of the three that is not blank once trimmed.
    /// </summary>
    private static string FranchiseKeyOf(MovieRecord film) => FirstNamed(film.Fr, SortTitleOf(film));

    /// <summary>
    /// When a film was released, as a string that sorts ordinally: its release date where one is published,
    /// else its year, else a value that sorts after every real date.
    /// </summary>
    /// <remarks>
    /// <b>The year branch serves real films.</b> A film whose year the owner overrode publishes no release
    /// date, because the override says TMDB matched a different edition, so it is placed by the corrected
    /// year. The <c>-00-00</c> puts it ahead of that year's dated films: arbitrary, but the same every time.
    /// Invariant formatting, because CI runs the invariant culture and this app runs en-US.
    /// <para>
    /// The ordinal comparison, and the <c>-00-00</c> with it, depend on every published <c>Rel</c> being
    /// <c>yyyy-MM-dd</c> with zero padding: "2013-6-7" would sort after "2013-12-31". Nothing here checks
    /// that, and the pipeline checks only that the first four characters are a year.
    /// </para>
    /// </remarks>
    private static string ReleasedKeyOf(MovieRecord film) =>
        film.Rel?.Trim() is { Length: > 0 } released ? released
        : film.Y is { } year ? year.ToString("0000", CultureInfo.InvariantCulture) + "-00-00"
        : "9999-99-99";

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
