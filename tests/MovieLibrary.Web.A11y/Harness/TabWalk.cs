using Microsoft.Playwright;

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
    /// it.</b> That wall's panel is as long as the collection's vocabulary, so its walk counts the page's own
    /// controls (<see cref="PressesAtAsync"/>). The size of a bound has no part in catching a focus trap: a
    /// trapped walk never leaves the document, so any finite bound catches it.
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
    /// Every control in the document that can take a tab stop, a group of radios counting once: the skip link,
    /// the nav, the panel's summaries, boxes and radio groups, the toolbar and the tiles, as the page has them.
    /// </summary>
    /// <remarks>
    /// Controls behind a closed disclosure, or in a hidden error bar, are counted although a walk passes them
    /// by. So this is at least the number of stops and can be more, which is what a bound is for.
    /// </remarks>
    private const string Controls = """
        () => {
          const all = [...document.querySelectorAll("a[href], button, input, select, textarea, summary, [tabindex]")]
            .filter(e => e.tabIndex >= 0 && !e.disabled && e.type !== "hidden");
          const radios = new Set(all.filter(e => e.type === "radio").map(e => e.name));
          return all.filter(e => e.type !== "radio").length + radios.size;
        }
        """;

    /// <summary>The bound for a walk of the page as it stands, at one address.</summary>
    /// <remarks>
    /// <b>The games wall's is read from the page and not from a count of the collection</b>, so a game, a
    /// mechanic or a category added by the owner raises it with no edit here. Take it once the page has drawn
    /// everything the walk is to meet.
    /// <para>
    /// <b>THE ARITHMETIC, for the reader who wants the sum this replaces.</b> <see cref="Controls"/> counts
    /// the document's focusable controls with a radio GROUP counting once, adds one for the press that leaves
    /// the document, and adds <see cref="SpareForNewControls"/>. Measured on the published collection on
    /// 28 December 2026, with every disclosure open and both pairs of match radios drawn, the games wall
    /// counts <b>353 stops</b>: 6 in the shell (the skip link, the brand and the nav's four links), <b>220 in
    /// the panel</b> -- its search box, five group summaries, 8 player boxes, 4 playtime bands, 4 age bands,
    /// 17 common mechanics + a tail summary + 99 in the tail, 18 common categories + a tail summary + 58 in
    /// the tail, two match-mode radio GROUPS, the view radio group and the sort -- then the page-size picker,
    /// the two pagers' four buttons, the error bar's two, and
    /// <see cref="StopsFromAFullPageOfTiles"/> = 120 for the grid. A bound typed at that figure is exactly
    /// what this method exists not to be: the panel's 220 is the collection's own vocabulary, so a mechanic
    /// the owner adds moves it, and the derived count moves with him.
    /// </para>
    /// <para>
    /// <b>The films and series bound is left where it is, and that is the point of having two.</b> A single
    /// shared bound raised to clear 353 would leave roughly 180 spare presses on the movies wall, which has
    /// <see cref="MostStopsTheRealPageCanHave"/> = 169 -- room enough for a real trap on THAT wall to walk
    /// quietly to completion while the gate stayed green.
    /// </para>
    /// <para>
    /// <b>WHICH ADDRESSES THIS BRANCH COVERS, because the prefix answers more than the wall.</b>
    /// <c>/games</c> takes it, so a walk of the GROUPED view (<c>/games?view=grouped</c>) and of a wall
    /// narrowed by a shared link take it too, and the view switch itself is one of the controls counted --
    /// its two radios share a name, so they are one stop, exactly as the confidence group is. <b>A GAME'S OWN
    /// PAGE TAKES IT AS WELL</b> (<c>/games/{handle}</c> starts with the same prefix), and that is right
    /// rather than incidental: that page draws no panel, no pager and no picker, but it does draw one link
    /// per expansion and one per outside link, which is a per-record number no typed bound was ever fitted
    /// to. All three addresses are really pressed through rather than merely eligible for the branch:
    /// <c>FocusVisibleTests</c> walks the wall and the game page at two widths each, and the bound itself is
    /// taken and spent on the opened wall by <c>GamesPanelTests</c> and on the opened grouped view by
    /// <c>GroupedGamesWallTests</c>.
    /// </para>
    /// </remarks>
    public static async Task<int> PressesAtAsync(IPage page, string address) =>
        address.StartsWith("/games", StringComparison.Ordinal)
            ? await page.EvaluateAsync<int>(Controls) + 1 + SpareForNewControls
            : Presses;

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
