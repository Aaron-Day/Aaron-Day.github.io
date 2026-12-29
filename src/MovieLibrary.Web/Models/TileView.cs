using MovieLibrary.Core.Matching;
using MovieLibrary.Core.Models;
using MovieLibrary.Web.Services;

namespace MovieLibrary.Web.Models;

/// <summary>
/// One line of a tile's caption: the words, and the class that says which line it is.
/// </summary>
/// <remarks>
/// The class is carried rather than derived from position because <c>PosterTileTests</c> reads the caption
/// back by name -- <c>.tile-runtime</c>, <c>.tile-rating</c> -- and a caption addressed by index would let a
/// reordering pass those assertions while changing what a reader meets first. Neither of those two is styled
/// on its own: <c>PosterTile.razor.css</c> dresses every fact through <c>.tile-meta &gt; span</c>, so a fact
/// cannot arrive unstyled. A new KIND of fact usually needs no stylesheet change either, and that was once
/// true of all of them -- <c>tile-own-rating</c> is the first exception, because the owner's own score is
/// gold and so carries a rule of its own.
/// <para>
/// PUBLIC, and only because the component is. A <c>[Parameter]</c> on a generated component class is a
/// public property, so an internal parameter type is CS0053 Inconsistent accessibility -- not a warning
/// this project could waive, and the Razor SDK gives no way to make the component internal instead.
/// <c>FilmText</c> stays internal: it is called from inside the mapping and never named in a signature.
/// </para>
/// </remarks>
public readonly record struct TileFact(string Class, string Text);

/// <summary>The shape of the artwork a tile holds, which decides the box reserved for it.</summary>
public enum TileShape
{
    /// <summary>A 2:3 poster, for a film or a series.</summary>
    Poster,

    /// <summary>A square box, for a board game, whose art is fitted whole inside it.</summary>
    Square,
}

/// <summary>
/// Everything <see cref="Components.PosterTile"/> draws, with nothing in it that knows what a film is.
/// </summary>
/// <remarks>
/// <para>
/// <b>Why this exists.</b> A series tile is the same tile: a poster, a title, a year, a row of terse
/// facts, a confidence badge, one anchor around the body. A FILM tile carries at most three of those
/// facts -- a runtime, ONE rating and a certification -- because the owner's own score REPLACES TMDB's
/// rather than joining it; a series has no vote to replace, so a rated one reaches four, which the owner
/// weighed and accepted on 2026-12-23. The franchise line under the title is for films
/// only: a series record has no franchise, so <c>ForShow</c> passes null there on purpose. The alternative
/// was a second component with a second stylesheet, and <c>PosterTile.razor.css</c> is read as a SUBJECT by
/// name -- by <c>StyleContractTests</c> and <c>DegradedRecordTests</c>, for the badge variants, the rem
/// font-size, the forced-colors block and the gold on the owner's own score -- so a copy of it would have
/// been a second sheet of measured arguments that nothing held together. (This sentence used to put a number
/// on those assertions and on the sheet's length. Neither figure matched any reading of the tree, and the
/// argument does not need one, so the arithmetic is gone rather than re-measured.) The walls, the games
/// wall with them, look alike by construction rather than by inspection, which is what SC 3.2.3 Consistent
/// Navigation and SC 3.2.4 Consistent Identification ask for and what a reader who has learned one wall gets
/// for free on the others.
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
    private const string TmdbPoster = "https://image.tmdb.org/t/p/w342";

    /// <summary>A film or series poster unless the mapping says otherwise.</summary>
    /// <remarks><see cref="Poster"/> is the image's whole address, or null for none.</remarks>
    public TileShape Shape { get; init; }

    private static string? PosterAddress(string? path) => path is { Length: > 0 } ? TmdbPoster + path : null;

    /// <summary>A film's tile.</summary>
    /// <remarks>
    /// <para>
    /// <b>TMDB'S RATING IS GUARDED, AND THE GUARD IS THE WHOLE POINT.</b> Rendering "0.0/10" would state as
    /// a fact that a film nobody looked up scored zero, so the fact is ABSENT rather than zero, the same way
    /// the year is absent when <c>Y</c> is null. <c>Vote</c> is 0d both on an unmatched record and on a
    /// matched film TMDB carries no vote for, and the one guard covers both shapes. Runtime needs none: no
    /// published film has <c>rt &lt;= 0</c>, and <c>RuntimeParser</c> rejects what it cannot read.
    /// </para>
    /// <para>
    /// <b>THE GUARD IS DEFENSIVE AND HAS NO SUBJECT TODAY, and it is argued that way here because a count
    /// has stood in this paragraph twice and drifted both times.</b> It read "30 of the 1,488 published";
    /// MEASURED on 2026-12-24 against <c>src/MovieLibrary.Web/wwwroot/data/movies.json</c>, the catalogue
    /// holds 1,475 films, none of them unmatched and none with a vote at or below zero. Nothing here or
    /// below asserts those numbers and they move with the sheet. The guard stays anyway: an unmatched record
    /// returns the moment a title fails to match, nothing in the pipeline promises it will not, and the
    /// first film to arrive that way must not be the thing that discovers the lie. That is the same reason
    /// <c>ForShow</c> keeps an episode guard with no subject of its own.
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
    /// <c>tile-rating</c> is TMDB's vote, <c>tile-own-rating</c> is the OWNER'S own score, and
    /// <c>tile-cert</c> is the content certification. The names collide in the code and nowhere in the DOM
    /// text, which reads "8.4/10", "Your 8/10" and "Rated R".
    /// </para>
    /// <para>
    /// <b>"RATING" MEANS TWO DIFFERENT QUANTITIES IN THIS CODEBASE, ONE KEYSTROKE APART, AND BOTH REACH THIS
    /// FILE.</b> <c>FilterState.Ratings</c>, <c>CatalogFilter.MatchesRating</c>,
    /// <c>CatalogFilter.RatingOptions</c> and <c>AnyWithNoRating</c> are all the CERTIFICATION -- "Rated R".
    /// <c>SortOrder.Rating</c> and <c>PreferenceStore.RatingOf</c> are the owner's own score. "Add the
    /// rating to the tile" can be read either way, and one reading wires "Rated R" into the gold and looks
    /// plausible on screen.
    /// </para>
    /// <para>
    /// <b>HIS SCORE IS HANDED IN, NOT LOOKED UP HERE.</b> It is not on the record and never will be --
    /// <c>movies.json</c> publishes no rating of his, because it is a browser-local preference -- so
    /// <c>own</c> is a parameter that both walls fill from <c>PreferenceStore.RatingOf</c>. Neither this
    /// type nor <see cref="Components.PosterTile"/> takes the store: the component "renders what it is
    /// handed and decides none of it", which is the same rule the favorite control on both walls follows.
    /// </para>
    /// <para>
    /// <b>THIS MAKES AN EXISTING SORT HONEST.</b> Both walls already offer his own rating as a sort order
    /// and both already rank by <c>PreferenceStore.RatingOf</c> (<c>CatalogFilter.Order</c>), while the tile
    /// showed TMDB's number -- so that order looked like no order at all. The key is now the thing on
    /// screen. The two comparers still differ on purpose, and <c>CatalogFilter</c> says why where they live:
    /// the films one falls back to TMDB's vote for a film he has not scored, the series one is his score
    /// alone.
    /// </para>
    /// <para>
    /// The facts stay TERSE because they are inside the anchor and so inside its accessible name --
    /// "Se7en 1995 1h 50m Your 8/10 Rated R, link", read on each of 60 tiles. The third fact was weighed
    /// against that cost by the owner on 2026-12-22 and accepted, and this note went on to say that a fourth
    /// would need weighing again. IT HAS BEEN WEIGHED: he asked for his own score on the tile on 2026-12-23
    /// and accepted the fourth fact that adds to a rated SERIES tile. A film tile still carries at most
    /// three, because his score REPLACES TMDB's rather than joining it. <c>ForShow</c>, which has no vote to
    /// replace, reaches four, and so does <c>ForGame</c> on an expansion that names its base game.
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
    public static TileView ForFilm(MovieRecord film, int? own)
    {
        ArgumentNullException.ThrowIfNull(film);

        // THREE AND NOT FOUR: his score REPLACES TMDB's below, so a film tile can never carry both.
        var facts = new List<TileFact>(3) { new("tile-runtime", FilmText.Runtime(film.Rt)) };

        // TWO GUARDS ON THE SAME SLOT, WITH OPPOSITE RULES, ONE CHARACTER APART -- and the wrong one FOR HIS
        // SCORE is the one sitting right beneath. HIS score is guarded on PRESENCE, because 0 is a score he
        // gave: the scale is TitlePreference.MinRating 0 to MaxRating 10, chosen as TMDB's own units so the two
        // numbers compare, which leaves no value free to mean "unrated". `own > 0` would drop a film he
        // rated nothing with no test failing, which is why PosterTileTests renders a stored zero. TMDB's is
        // guarded on VALUE, correctly, because 0d there is a sentinel meaning nobody looked the film up.
        if (own is { } score) facts.Add(new("tile-own-rating", FilmText.OwnRating(score)));
        else if (film.Vote > 0d) facts.Add(new("tile-rating", FilmText.Rating(film.Vote)));

        if (!string.IsNullOrWhiteSpace(film.Cert)) facts.Add(new("tile-cert", FilmText.Certification(film.Cert)));

        var franchise = string.IsNullOrWhiteSpace(film.Fr) ? null : film.Fr;

        return new("movies/" + film.K, PosterAddress(film.P), film.T, franchise, film.Y, [.. facts],
                   ConfidenceBand.Of(film));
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
    /// <b>A RATED SERIES TILE REACHES FOUR CAPTION FACTS</b>, and the owner weighed and accepted that
    /// on 2026-12-23 -- see <see cref="ForFilm"/>'s remarks for the cost it was weighed against. There is no
    /// series vote here to replace, so his score is an ADDITION where it is a substitution on a film. It
    /// cannot be the fact that makes a series caption the widest one: "Your 10/10" is its longest form at
    /// ten characters, and the longest episode fact in the published library -- MEASURED on 2026-12-24
    /// against <c>src/MovieLibrary.Web/wwwroot/data/shows.json</c> -- is nineteen, as in
    /// "207 of 233 episodes". Whether a caption that long already widens a 320px track is a question about
    /// the episode fact and not about this one.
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
    public static TileView ForShow(ShowSummary show, int? own)
    {
        ArgumentNullException.ThrowIfNull(show);

        // FOUR, because nothing here is replaced: a rated series tile carries all of seasons, episodes, his
        // score and the certification.
        var facts = new List<TileFact>(4);

        if (show.SeasonCount > 0) facts.Add(new("tile-seasons", ShowText.Seasons(show.SeasonCount)));

        if (show.TotalEpisodes > 0)
            facts.Add(new("tile-episodes", ShowText.Episodes(show.OwnedEpisodes, show.TotalEpisodes)));

        // PRESENCE, for the reason ForFilm's own note gives in full, and an ADDITION rather than a
        // substitution: there is no series vote to replace. The position is the movies wall's -- the fact
        // immediately before the certification -- so the score sits in the same place on both walls.
        if (own is { } score) facts.Add(new("tile-own-rating", FilmText.OwnRating(score)));

        // Its own guard, as the film's is: a certification is a property of the show, not of the owned
        // episodes beside it, and an absent one is no fact rather than a token.
        if (!string.IsNullOrWhiteSpace(show.Cert)) facts.Add(new("tile-cert", FilmText.Certification(show.Cert)));

        return new("tv/" + show.Slug, PosterAddress(show.P), show.T, Franchise: null, show.FirstYear, [.. facts],
                   ConfidenceBand.Of(show));
    }

    /// <summary>A board game's tile: players, playtime and one rating, each absent when the record has none.</summary>
    /// <remarks>
    /// <para>
    /// The rating is <see cref="GameFilter.OutOfTen"/>'s, the number the Community order sorts on, and is
    /// never the stored 1 to 5 average. That helper returns null for an unrated game, so no rating fact is
    /// rendered. <paramref name="own"/> replaces it, guarded on presence as <see cref="ForFilm"/>'s is, so
    /// the tile carries at most one rating.
    /// </para>
    /// <para>
    /// <paramref name="expands"/> is the base game's name, passed only for an expansion standing on the
    /// grouped wall without it (<c>GameGroup.Expands</c>). It is the one case with a fourth fact, and it
    /// comes first: it says what the thing is before the numbers about it.
    /// </para>
    /// <para>
    /// The image is the committed thumbnail named by the handle. <see cref="GameRecord.ImageUrl"/> records
    /// where it came from and is never rendered. A game has no franchise and no match confidence, so it
    /// carries no badge.
    /// </para>
    /// </remarks>
    public static TileView ForGame(GameRecord game, int? own, string? expands = null)
    {
        ArgumentNullException.ThrowIfNull(game);

        var facts = new List<TileFact>(4);

        if (expands is not null) facts.Add(new("tile-expands", GameText.Expands(expands)));

        if (GameText.Players(game.PlayerCounts) is { } players) facts.Add(new("tile-players", players));

        if (GameText.Playtime(game.MaxPlaytime) is { } playtime) facts.Add(new("tile-playtime", playtime));

        if (own is { } score) facts.Add(new("tile-own-rating", FilmText.OwnRating(score)));
        else if (GameFilter.OutOfTen(game) is { } community)
            facts.Add(new("tile-community-rating", GameText.CommunityRating(community)));

        return new("games/" + game.Handle, $"img/games/{game.Handle}.webp", game.Name, Franchise: null,
                   game.YearPublished, [.. facts], Confidence.Confident)
        {
            Shape = TileShape.Square,
        };
    }
}
