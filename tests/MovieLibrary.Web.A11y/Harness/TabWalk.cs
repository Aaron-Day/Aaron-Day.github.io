using MovieLibrary.Web.Models;

namespace MovieLibrary.Web.A11y.Harness;

/// <summary>
/// How many key presses a walk of the page's tab order is allowed, and the arithmetic that number comes from.
/// </summary>
/// <remarks>
/// <para>
/// A walk presses Tab until focus leaves the document and gives up after <see cref="Presses"/>, because a focus trap
/// would otherwise walk for ever. The number has to be fitted to the PAGE THAT SHIPS and never to the catalog the
/// gate happens to serve. It was once forty, which the gate fitted under only because its genre list was cut to
/// nine: the real library's panel has about forty-one stops and could not have finished the walk.
/// </para>
/// <para>
/// <b>To re-derive it,</b> count the stops the filter panel adds on the real library: one per genre the library
/// carries and one per decade it spans, on top of <see cref="ShellStops"/>. Measured on 10 November 2026 from
/// <c>enrich-cache/movies</c> (1,425 films with a cached TMDB record): all 19 genres and 10 decades (the 1930s to
/// the 2020s). With <see cref="ShellStops"/> as it stands that is 16 + 19 + 10 = 45 stops, and 46 presses to leave.
/// The sheet's own years may add a decade or an unknown-year film, which is why the headroom below is computed from
/// the CEILING and not from that measurement: TMDB names 19 movie genres in all, and the whole of cinema is 14
/// decades (the 1890s to the 2020s), so the shell and the panel
/// together cannot exceed 49 stops. <b>On top of that come the tiles</b> - each one a link to its
/// film since the film page shipped, and each one a favorite button as well since the star shipped - which is
/// <see cref="StopsFromAFullPageOfTiles"/> = 120 more and by far the largest term in the sum, so at the default
/// page size no library can have more than <see cref="MostStopsTheRealPageCanHave"/> = 169 stops. It needs one press more than that to
/// leave, and <see cref="SpareForNewControls"/> is room for a control someone adds to the shell later.
/// </para>
/// <para>
/// The genre and decade groups are <c>details</c> disclosures that start closed, so a walk that opens none of them
/// makes 6 stops in the panel and not 30 to 34 (FacetPanelTests counts it exactly). The ceiling above is left as it
/// is on purpose: it is still the right bound for a walk that has opened every group, and lowering it would make
/// the gate fail the day someone opens them.
/// </para>
/// </remarks>
internal static class TabWalk
{
    /// <summary>
    /// Stops that are there whatever the catalog holds, with the error bar up: the skip link, the brand,
    /// the nav's FOUR links (Movies, TV, Games, Lists), the search box, "Favorites only", the confidence group,
    /// Year unknown, the sort, the page size picker, the two pagers' two buttons EACH, and the error
    /// bar's two.
    /// </summary>
    /// <remarks>
    /// <b>It moves when the nav, the panel or the grid's own toolbar does, which is why all three are
    /// listed.</b> The Lists page added a third link and this number was 11 while the nav had two; the
    /// favorites facet added a checkbox and made it 13; the size picker and the second pager made it 16 --
    /// one select, and two more buttons for the pager now under the tiles; removing the Menu button took it
    /// from 16 to 15. Every time, the spare below
    /// would have absorbed it silently, which is exactly how a bound comes to be fitted to the page as it
    /// was rather than as it is.
    /// <b>There is no drawer any more</b> (removed 26 December 2026), so the nav's links are stops at
    /// every width and this count no longer depends on one. It went from 16 to 15 when the Menu button
    /// went; NavLayoutTests pins that the links stay reachable at 320px without it. <b>The games wall
    /// took it back to 16 on 28 December 2026</b>, and that movement is +1 and nothing else: the Menu
    /// button's -1 had already shipped, so a change that read this as "one off, one on" would have left
    /// the ceiling a stop short of the page it walks.
    /// <para>
    /// <b>This number is the shell's PLUS the movies wall's own toolbar, and the games wall does not use
    /// it.</b> That wall's panel is its own and several times the size, so it has its own sum below:
    /// <see cref="MostStopsTheGamesWallCanHave"/>. Keeping the two apart is deliberate. One bound large
    /// enough for the games wall would leave the movies wall some two hundred spare presses, in which a
    /// focus trap on it could walk quietly to completion.
    /// </para>
    /// <para>
    /// <b>The confidence group is a stop in a local build only</b> (<c>LocalOnlyFields</c>), and the gate
    /// publishes Release, so the page it walks has one stop fewer than this counts. It stays in the number
    /// because this is a ceiling and has to hold for a build that draws the group.
    /// </para>
    /// <para>
    /// <b>The LIST picker is not in it, and that is the gate's browser rather than the page.</b> The select
    /// is drawn only where this browser holds a list, and the gate starts every scan on an empty
    /// <c>localStorage</c> -- so a scan never meets it, and a number that counted it would be a bound
    /// fitted to a page the gate cannot reach. The owner's own browser has one more stop here than this.
    /// </para>
    /// </remarks>
    public const int ShellStops = 16;

    /// <summary>The length of TMDB's movie genre list. A library cannot carry more genres than TMDB names.</summary>
    public const int GenresInTmdb = 19;

    /// <summary>Decades of film, the 1890s to the 2020s. A library cannot span more.</summary>
    public const int DecadesOfCinema = 14;

    /// <summary>
    /// The games wall's stops outside its panel's groups, with the error bar up: the skip link, the brand,
    /// the four nav links, the search box, the sort, the page size picker, the two pagers' two buttons
    /// each, and the error bar's two. No favorites box and no confidence radios: that wall has neither.
    /// </summary>
    public const int GamesShellStops = 15;

    /// <summary>
    /// The mechanics in the published collection, MEASURED on 28 December 2026. A vocabulary of the games
    /// catalogue and not a fixed scale: the spare below absorbs a few more, and
    /// <c>GamesPanelTests</c> counts the real page against this sum.
    /// </summary>
    public const int MechanicsPublished = 116;

    /// <summary>The categories likewise, without <c>Expansion</c>.</summary>
    public const int CategoriesPublished = 76;

    /// <summary>
    /// The games panel with every disclosure open. Players, playtime and minimum age are each a summary and
    /// one box per option. Mechanics and categories are each a summary, the all-of or any-of radios (one
    /// group, so one stop), the tail's summary, and one box per value in or behind it.
    /// </summary>
    public const int GamesPanelStops =
        (1 + GameFilterState.MostPlayersOffered) + (1 + PlaytimeBands) + (1 + AgeBands)
        + (3 + MechanicsPublished) + (3 + CategoriesPublished);

    private const int PlaytimeBands = 4;

    private const int AgeBands = 4;

    /// <summary>The most tab stops the games wall can have at the default page size.</summary>
    public const int MostStopsTheGamesWallCanHave =
        GamesShellStops + GamesPanelStops + StopsFromAFullPageOfTiles;

    /// <summary><see cref="Presses"/> for the games wall.</summary>
    public const int GamesPresses = MostStopsTheGamesWallCanHave + 1 + SpareForNewControls;

    /// <summary>The bound for a walk of one address.</summary>
    public static int PressesAt(string address) =>
        address.StartsWith("/games", StringComparison.Ordinal) ? GamesPresses : Presses;

    /// <summary>Room for a control added to the shell later, so that adding one does not turn the gate red.</summary>
    public const int SpareForNewControls = 5;

    /// <summary>
    /// The tab stops ONE TILE contributes: the anchor around its body, and the favorite button beside it.
    /// </summary>
    /// <remarks>
    /// <b>Multiplied by the page size below, which is why it is a named constant and not a 2 in a sum.</b> A
    /// third control on a tile - a watched mark, a rating - is sixty more stops, and the only honest way for
    /// the next person to add one is to change this number in the same commit. The star is painted over the
    /// poster (<c>position: absolute</c>), and it is still a stop of its own: tab order is DOM order, where
    /// it follows the tile's link, and taking a control out of flow removes it from neither.
    /// </remarks>
    public const int ControlsPerTile = 2;

    /// <summary>
    /// The tab stops a full page of tiles contributes: every tile's link and every tile's star.
    /// </summary>
    /// <remarks>
    /// <b>This is the largest single term in the bound, and leaving it out was the defect.</b> Until the film
    /// page shipped a tile held no interactive element at all, and <c>PosterGridTests</c> pinned that: the
    /// grid was sixty list items and nought stops. Each tile then gained one anchor around its body, so a full
    /// page of them was sixty stops BEFORE the shell and the panel, and a walk capped at the old 50 would have
    /// run out of presses in the middle of the grid - on every forward walk, at every viewport, in two test
    /// classes - and failed as though the page had a focus trap in it. The favorite control DOUBLED it, which
    /// is the same defect one task later: 120 stops in the grid alone, and a bound left at 105 would have gone
    /// red on the first push in exactly the shape of a focus trap.
    /// <para>
    /// <b>This is a full page at the DEFAULT size, not the largest a reader can have.</b> The picker offers
    /// <c>Paging.Sizes</c> up to 100 and the choice is remembered, and 100 tiles are 200 stops, more than
    /// <see cref="MostStopsTheRealPageCanHave"/>. The gate only ever walks the default: each browser context
    /// starts on an empty <c>localStorage</c> and no walk chooses a size or asks for one in its address. A
    /// walk of a browser that had remembered 100 would run out of presses on a full page.
    /// </para>
    /// </remarks>
    public const int StopsFromAFullPageOfTiles = Catalog.PageSize * ControlsPerTile;

    /// <summary>The most tab stops any library the page could be given can produce.</summary>
    public const int MostStopsTheRealPageCanHave =
        ShellStops + GenresInTmdb + DecadesOfCinema + StopsFromAFullPageOfTiles;

    /// <summary>
    /// The presses a walk may make. A walk over N stops needs N + 1 of them, the last being the one that leaves the
    /// document, so a catalog fits when its stops are FEWER than this.
    /// </summary>
    public const int Presses = MostStopsTheRealPageCanHave + 1 + SpareForNewControls;
}
