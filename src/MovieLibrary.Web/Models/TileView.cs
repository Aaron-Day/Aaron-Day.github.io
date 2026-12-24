using MovieLibrary.Core.Matching;
using MovieLibrary.Core.Models;

namespace MovieLibrary.Web.Models;

/// <summary>
/// One line of a tile's caption: the words, and the class that says which line it is.
/// </summary>
/// <remarks>
/// The class is carried rather than derived from position because <c>PosterTileTests</c> reads the caption
/// back by name -- <c>.tile-runtime</c>, <c>.tile-rating</c> -- and a caption addressed by index would let a
/// reordering pass those assertions while changing what a reader meets first. Neither class is styled:
/// <c>PosterTile.razor.css</c> dresses them through <c>.tile-meta &gt; span</c>, so a new kind of fact needs
/// no stylesheet change and cannot arrive unstyled.
/// <para>
/// PUBLIC, and only because the component is. A <c>[Parameter]</c> on a generated component class is a
/// public property, so an internal parameter type is CS0053 Inconsistent accessibility -- not a warning
/// this project could waive, and the Razor SDK gives no way to make the component internal instead.
/// <c>FilmText</c> stays internal: it is called from inside the mapping and never named in a signature.
/// </para>
/// </remarks>
public readonly record struct TileFact(string Class, string Text);

/// <summary>
/// Everything <see cref="Components.PosterTile"/> draws, with nothing in it that knows what a film is.
/// </summary>
/// <remarks>
/// <para>
/// <b>Why this exists.</b> A series tile is the same tile: a poster, a title, a year, up to three terse
/// facts, a confidence badge, one anchor around the body. The franchise line under the title is for films
/// only: a series record has no franchise, so <c>ForShow</c> passes null there on purpose. The alternative
/// was a second component with a second stylesheet, and <c>PosterTile.razor.css</c> is the named subject of
/// eleven assertions across three test files -- the badge variants, the rem font-size, the forced-colors
/// block -- so a copy of it would have been 192 measured lines that nothing held together. The two pages now
/// look alike by construction rather than by inspection, which is what SC 3.2.3 Consistent Navigation and
/// SC 3.2.4 Consistent Identification ask for and what a reader who has learned one wall gets for free on
/// the other.
/// </para>
/// <para>
/// <b>The mapping is where the subject-specific judgement lives</b>, and that is the point of the split:
/// the guard that keeps "0.0/10" off an unmatched film belongs to films and would be nonsense on a series,
/// while a series' own guard -- no episode list, so no episode count -- would be nonsense on a film. The
/// component below renders what it is handed and decides none of it.
/// </para>
/// </remarks>
public sealed record TileView(
    string Href, string? Poster, string Title, string? Franchise, int? Year, TileFact[] Meta, Confidence Band)
{
    /// <summary>A film's tile.</summary>
    /// <remarks>
    /// <para>
    /// <b>THE RATING IS GUARDED, AND THE GUARD IS THE WHOLE POINT.</b> <c>Vote</c> is 0d on every unmatched
    /// record -- 30 of the 1,488 published -- and those are precisely the records the page exists to
    /// surface. Rendering "0.0/10" would state as a fact that a film nobody looked up scored zero, so the
    /// fact is ABSENT rather than zero, the same way the year is absent when <c>Y</c> is null. A matched
    /// film TMDB has not rated is the same shape and the same guard covers it. Runtime needs none: no
    /// published film has <c>rt &lt;= 0</c>, and <c>RuntimeParser</c> rejects what it cannot read.
    /// </para>
    /// <para>
    /// <b>THE CERTIFICATION IS GUARDED ON ABSENCE ONLY, NEVER ON VALUE.</b> The vote guard turns a present
    /// sentinel (0d, meaning nobody looked it up) into absence; this one acts on genuine absence and never
    /// touches a supplied value. A title nothing has looked at (<c>CertChecked</c> null) and one TMDB
    /// carries no certification for (<c>CertChecked</c> true) both have a null <c>Cert</c>, and both render
    /// NO fact at all -- not a placeholder and not an empty span. A token TMDB did supply is rendered
    /// exactly as fetched, with no vocabulary lookup and no special case, because the page reports what the
    /// source says: an off-scale token such as "NR" or one in neither list is shown, never dropped.
    /// </para>
    /// <para>
    /// <c>tile-rating</c> is TMDB's vote; <c>tile-cert</c> is the content certification. The names collide
    /// in the code and nowhere in the DOM text, which reads "8.4/10" and "Rated R".
    /// </para>
    /// <para>
    /// All three facts stay TERSE because they are inside the anchor and so inside its accessible name --
    /// "Se7en 1995 1h 50m 8.4/10 Rated R, link", read on each of 60 tiles. The third fact was weighed
    /// against that cost by the owner on 2026-12-22 and accepted; a fourth would need weighing again.
    /// </para>
    /// <para>
    /// <c>Franchise</c> is its own member and not a <see cref="TileFact"/>: it sits under the title rather than
    /// in the caption row, and it has to wrap where a caption fact may not. A null or blank <c>Fr</c> is null
    /// here, so no element is rendered for it.
    /// </para>
    /// <para>
    /// <c>href</c> IS RELATIVE, as <c>NotFound.razor</c>'s is, so it resolves against
    /// <c>&lt;base href="/"&gt;</c> and the one deploy that is not at a domain root keeps working.
    /// </para>
    /// </remarks>
    public static TileView ForFilm(MovieRecord film)
    {
        ArgumentNullException.ThrowIfNull(film);

        var facts = new List<TileFact>(3) { new("tile-runtime", FilmText.Runtime(film.Rt)) };

        if (film.Vote > 0d) facts.Add(new("tile-rating", FilmText.Rating(film.Vote)));

        if (!string.IsNullOrWhiteSpace(film.Cert)) facts.Add(new("tile-cert", FilmText.Certification(film.Cert)));

        var franchise = string.IsNullOrWhiteSpace(film.Fr) ? null : film.Fr;

        return new("movies/" + film.K, film.P, film.T, franchise, film.Y, [.. facts], ConfidenceBand.Of(film));
    }

    /// <summary>A series' tile, from the index row rather than its full record.</summary>
    /// <remarks>
    /// <para>
    /// <b>THE SEASON AND EPISODE FACTS ARE GUARDED, and the season guard has a subject today.</b> 7 of the
    /// 122 series in the live library have no NUMBERED season at all -- every episode the owner has sits in the build's
    /// unplaced bucket, which is season 0 and is not a season -- so <c>SeasonCount</c> is 0 on them while
    /// their episode counts are not. "0 seasons" would state as a fact that a series the owner holds 21
    /// episodes of has none. A fact nobody measured is ABSENT, so those tiles show a title, a year, an
    /// episode count, a certification where TMDB has one, and, in a local build, a badge.
    /// </para>
    /// <para>
    /// The EPISODE guard has no subject today -- every one of the 122 carries at least one -- and it stays
    /// anyway, because "0 of 0 episodes" is the same lie one field over and the first series to arrive
    /// empty should not be the thing that discovers it. The counts were measured on 2026-11-24 and move
    /// with the sheet; nothing here asserts them.
    /// </para>
    /// <para>
    /// The year is the year the series STARTED, which is what <c>FirstYear</c> holds and what every library
    /// shows beside a series title. A range would need the last air date, which the index does not carry.
    /// </para>
    /// <para>
    /// <c>href</c> is built from the SLUG the build wrote, which is also the only string
    /// <c>CatalogService.GetShowAsync</c> will accept, so a title that somehow carried a path in it cannot
    /// become a request for something else.
    /// </para>
    /// </remarks>
    public static TileView ForShow(ShowSummary show)
    {
        ArgumentNullException.ThrowIfNull(show);

        var facts = new List<TileFact>(3);

        if (show.SeasonCount > 0) facts.Add(new("tile-seasons", ShowText.Seasons(show.SeasonCount)));

        if (show.TotalEpisodes > 0)
            facts.Add(new("tile-episodes", ShowText.Episodes(show.OwnedEpisodes, show.TotalEpisodes)));

        // Its own guard, as the film's is: a certification is a property of the show, not of the owned
        // episodes beside it, and an absent one is no fact rather than a token.
        if (!string.IsNullOrWhiteSpace(show.Cert)) facts.Add(new("tile-cert", FilmText.Certification(show.Cert)));

        return new("tv/" + show.Slug, show.P, show.T, Franchise: null, show.FirstYear, [.. facts],
                   ConfidenceBand.Of(show));
    }
}
