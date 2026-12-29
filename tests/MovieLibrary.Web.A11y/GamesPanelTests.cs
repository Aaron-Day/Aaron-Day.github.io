using Microsoft.Playwright;
using MovieLibrary.Web.A11y.Harness;
using Xunit.Abstractions;

namespace MovieLibrary.Web.A11y;

/// <summary>
/// The games wall's facet panel in a real browser, over the published games: its height, its targets, its
/// tab stops with everything open, and whether it reflows.
/// </summary>
/// <remarks>
/// Every other scan meets the panel with its disclosures closed, which is five summaries and nothing
/// behind them.
/// </remarks>
[Collection(BrowserCollection.Name)]
public class GamesPanelTests(BrowserGate gate, ITestOutputHelper output)
{
    /// <summary>The panel's height, and the heights of its two nested groups, in CSS px.</summary>
    private const string Heights = """
        () => {
          const panel = document.querySelector("search.facets");
          const group = name => [...panel.querySelectorAll("details.facet-group")]
            .find(d => d.querySelector("summary").textContent.trim().startsWith(name));
          const h = e => Math.round(e.getBoundingClientRect().height);
          return [h(panel), Math.round(panel.getBoundingClientRect().width), h(group("Mechanics")),
                  h(group("Categories"))];
        }
        """;

    /// <summary>The targets of the panel this row measures, RENDERED ONES ONLY.</summary>
    /// <remarks>
    /// The measurement itself is <see cref="Scripts.UnderTheTouchToken"/>, which filters to controls that are
    /// actually laid out. This selector reaches behind shut disclosures, and a shut <c>details</c> holds no
    /// box: before that filter existed, a filtered arrival -- where four of the five groups are latched shut
    /// -- flagged the first option label of each shut group, a control nobody can see or press.
    /// </remarks>
    private const string PanelTargets =
        "search summary, search .options label, search input[type=search], search select";

    /// <summary>Elements of the panel that reach past the panel or past the viewport.</summary>
    private const string PanelOverflow = """
        () => {
          const panel = document.querySelector("search.facets");
          const edge = Math.min(panel.getBoundingClientRect().right, document.documentElement.clientWidth);
          return [...panel.querySelectorAll("*")].filter(e => e.getClientRects().length && !e.classList.contains("visually-hidden"))
            .filter(e => e.getBoundingClientRect().right > edge + 1 || e.scrollWidth > e.clientWidth + 1 && e.clientWidth > 0 && !["SELECT","INPUT"].includes(e.tagName))
            .map(e => e.tagName + " " + e.textContent.trim().slice(0, 40) + " " + Math.round(e.getBoundingClientRect().right - edge));
        }
        """;

    private static ILocator Summary(PageSession session, string name) =>
        session.Page.Locator("search summary").Filter(new() { HasTextString = name }).First;

    private static ILocator Box(PageSession session, string name) =>
        session.Page.GetByRole(AriaRole.Checkbox, new() { Name = name, Exact = true });

    private static async Task OpenEverythingAsync(PageSession session) =>
        await session.Page.EvaluateAsync("() => document.querySelectorAll('search details').forEach(d => d.open = true)");

    /// <summary>
    /// Ticks two of each tag group and unticks them, which draws both pairs of radios and leaves the wall
    /// unfiltered.
    /// </summary>
    private static async Task LatchTheRadiosAsync(PageSession session)
    {
        string[] names = ["Hand Management", "Dice Rolling", "Card Game", "Fantasy"];

        foreach (var name in names) await Box(session, name).CheckAsync();
        foreach (var name in names) await Box(session, name).UncheckAsync();

        await session.Page.WaitForFunctionAsync("() => !location.search.includes('mechanic=') && !location.search.includes('category=')");
        await session.GridAsync();
    }

    private async Task<int[]> HeightsAsync(PageSession session, string state)
    {
        var h = await session.Page.EvaluateAsync<int[]>(Heights);
        output.WriteLine($"  {state}: panel {h[0]}px tall, {h[1]}px wide; Mechanics {h[2]}px; Categories {h[3]}px");
        return h;
    }

    [BrowserFact]
    public async Task ReportThePanelsHeightWithTheTailShutAndOpen()
    {
        await using var session = await gate.OpenAsync(1280, 1024);
        await session.GotoAsync("/games");
        await session.GridAsync();

        await HeightsAsync(session, "everything closed");

        await Summary(session, "Mechanics").ClickAsync();
        var shut = await HeightsAsync(session, "Mechanics open, tail shut");

        await Summary(session, "Less common mechanics").ClickAsync();
        var open = await HeightsAsync(session, "Mechanics open, tail open");

        await Summary(session, "Categories").ClickAsync();
        await HeightsAsync(session, "both groups open, Categories tail shut");

        await OpenEverythingAsync(session);
        await HeightsAsync(session, "everything open");

        Assert.True(open[0] > shut[0] * 2,
            $"Opening the tail took the panel from {shut[0]}px to {open[0]}px. The tail is most of the "
            + "vocabulary, so a panel that barely grew either drew it already or never opened it.");
    }

    [BrowserFact]
    public async Task EveryTargetInTheOpenPanelIsAtLeastTheTouchToken()
    {
        await using var session = await gate.OpenAsync(1280, 1024);
        await session.GotoAsync("/games");
        await session.GridAsync();
        await OpenEverythingAsync(session);
        await LatchTheRadiosAsync(session);

        var found = await session.Page.EvaluateAsync<string[]>(Scripts.UnderTheTouchToken, PanelTargets);

        var boxes = await session.Page.Locator("search input[type=checkbox]").CountAsync();
        Assert.True(boxes > 0 && int.Parse(found[0]) > boxes, $"Only {found[0]} targets were read.");
        Assert.True(found.Length == 1, "Under the touch token: " + string.Join("; ", found.Skip(1).Take(8)));
    }

    /// <summary>
    /// The second tick inserts the radios ABOVE the box just ticked; focus stays on the box.
    /// </summary>
    [BrowserFact]
    public async Task TheRadiosArriveAboveTheTickedBoxAndFocusStaysOnIt()
    {
        await using var session = await gate.OpenAsync(1280, 1024);
        await session.GotoAsync("/games");
        await session.GridAsync();
        await Summary(session, "Mechanics").ClickAsync();

        await Box(session, "Hand Management").FocusAsync();
        await session.Page.Keyboard.PressAsync("Space");
        await Box(session, "Dice Rolling").FocusAsync();
        await session.Page.Keyboard.PressAsync("Space");

        await session.Page.GetByRole(AriaRole.Radio, new() { Name = "Any of the selected mechanics" }).WaitForAsync();

        var focused = await session.Page.EvaluateAsync<string>(
            "() => document.activeElement.closest('label')?.textContent.trim() ?? document.activeElement.tagName");
        Assert.Equal("Dice Rolling", focused);
    }

    /// <summary>A walk of the whole tab order with every disclosure open and both pairs of radios drawn.</summary>
    [BrowserFact]
    public async Task TheOpenedGamesWallFitsItsTabWalkBound()
    {
        await using var session = await gate.OpenAsync(1280, 1024);
        await session.GotoAsync("/games");
        await session.GridAsync();
        await OpenEverythingAsync(session);
        await LatchTheRadiosAsync(session);
        Assert.True(await session.Page.EvaluateAsync<bool>(Scripts.RevealErrorBar));
        await session.Page.Locator("#blazor-error-ui .dismiss").WaitForAsync();

        // Out of the document first, as every walk here does: FocusOnNavigate leaves focus inside main.
        await session.Page.EvaluateAsync("() => { const s = document.querySelector('.skip-link, a[href=\"#main-content\"]'); s.focus(); }");

        var presses = await TabWalk.PressesAtAsync(session.Page, "/games");
        var boxes = await session.Page.Locator("search input[type=checkbox]").CountAsync();

        var stops = 1;
        var left = false;
        for (var press = 0; press < presses && !left; press++)
        {
            await session.Page.Keyboard.PressAsync("Tab");
            left = await session.Page.EvaluateAsync<bool>(
                "() => !document.activeElement || document.activeElement === document.body");
            if (!left) stops++;
        }

        output.WriteLine($"/games with everything open: {stops} tab stops, {boxes} boxes in the panel, "
                         + $"{presses} presses allowed");

        Assert.True(left,
            $"{presses} Tab presses did not walk focus out of the document, which is one press for every "
            + "control on the page and a few spare. Focus is held at " + await session.FocusedDescriptionAsync()
            + ".");
        Assert.True(boxes > 0 && stops > boxes,
            $"The walk made {stops} stops with {boxes} boxes in the panel, so it did not go through the opened "
            + "panel.");
    }

    /// <summary>
    /// The panel with BOTH TAILS OPEN and both pairs of match radios drawn, scanned by axe.
    /// </summary>
    /// <remarks>
    /// <para>
    /// <b>The arrival scan cannot reach any of this.</b> <c>RouteScanTests</c> lands on <c>/games</c> with
    /// five summaries and nothing behind them, so axe has never seen a nested <c>details</c> inside a
    /// <c>fieldset</c>, the tail summary's own accessible name, 157 option labels at once, or a match-mode
    /// radio group that exists only once two boxes are ticked. Those are the four things this state adds and
    /// the three rules named below are what axe runs against them.
    /// </para>
    /// <para>
    /// <b>The radios are latched into existence and then the selection is undone</b>, which is what
    /// <see cref="LatchTheRadiosAsync"/> does: the control stays drawn at nought selections once it has been
    /// drawn, so the scan meets it over an UNFILTERED wall and therefore over a full page of tiles as well.
    /// A scan taken with two mechanics still ticked would be a scan of a short wall.
    /// </para>
    /// </remarks>
    [BrowserFact]
    public async Task TheOpenPanelWithItsTailsOpenIsCleanToAxe()
    {
        await using var session = await gate.OpenAsync(1280, 1024);
        await session.GotoAsync("/games");
        await session.GridAsync();
        await OpenEverythingAsync(session);
        await LatchTheRadiosAsync(session);

        // THE FOUR THINGS THIS STATE EXISTS FOR, before a word is said about what axe found. A scan of a
        // panel whose tails never opened is the arrival scan again, and it reports clean.
        var tails = session.Page.Locator("search details.facet-tail[open]");
        Assert.Equal(2, await tails.CountAsync());
        Assert.Equal(2, await session.Page.Locator("search fieldset.facet-match").CountAsync());
        Assert.True(await session.Page.Locator("search .options label").CountAsync() > 150,
            "Fewer than 150 option labels are drawn, so the tails did not open and this is the arrival scan.");
        Assert.NotEqual(string.Empty,
            (await tails.First.Locator("summary").TextContentAsync())!.Trim());

        var scan = await AxeScan.OfAsync(session.Page, "games, every facet group and both tails open", output);

        // MEASURED from this scan's own pass list, not copied from another row: summary-name is the tail and
        // group summaries, label is every box and radio, and listitem is the nav's and the grid's.
        scan.MustBeClean(["skip-link", "listitem", "label", "summary-name", "select-name"]);
    }

    /// <summary>
    /// <b>A SHARED LINK CARRYING A LONG-TAIL MECHANIC, OPENED ON A PHONE.</b> Both latches open, so the
    /// reader arrives with roughly five thousand pixels of panel above the one tile that matched.
    /// </summary>
    /// <remarks>
    /// <para>
    /// <b>This is the case the panel's height is actually paid in, and nothing else here reaches it.</b>
    /// Every other row above opens the groups by script on a 1280px desktop, where the panel is a rail
    /// beside the tiles; below the wall's two-column breakpoint the panel is a block ABOVE them, and a
    /// shared link is the one arrival that opens a tail without anybody pressing anything --
    /// <c>GameFacetPanel</c>'s rule is that a group is open if and only if it holds a selection, and the
    /// inner latch is "any selected value that sits in the tail", so one tail value in the address opens
    /// both.
    /// </para>
    /// <para>
    /// <b>The mechanic is a literal and the page is not read for one.</b>
    /// <c>Increased Value of Unchosen Resources</c> is carried by one published record, so it is both the
    /// rarest tail value and the longest name in the vocabulary at 37 characters -- the value that wraps to
    /// a second row in the rail and the value whose tail cannot be mistaken for the common seventeen. A
    /// test may not read the owner's own catalogue to find one; if he retires that mechanic the wall shows
    /// no tile, the first assertion fails by name, and the gate says so rather than passing over an
    /// unfiltered wall.
    /// </para>
    /// <para>
    /// <b>What is asserted is reflow and reach, not a height.</b> The height is the owner's chosen design
    /// and is printed, never gated: a nested disclosure holding 99 options at the touch floor cannot be
    /// short. What would be a defect is the panel scrolling sideways at this width, a control under the
    /// touch floor, or the tile being unreachable -- so the distance from the document top to the first
    /// tile is printed and the tile is asserted to be in the document and focusable from the panel.
    /// </para>
    /// </remarks>
    [BrowserTheory]
    [InlineData(375, 812, "")]
    [InlineData(320, 812, "")]
    [InlineData(375, 812, "html { font-size: 32px }")]
    public async Task ASharedLinkCarryingATailMechanicOpensBothLatchesOnAPhone(
        int width, int height, string style)
    {
        const string Rare = "Increased Value of Unchosen Resources";

        await using var session = await gate.OpenAsync(width, height);
        await session.GotoAsync("/games?mechanic=" + Uri.EscapeDataString(Rare));
        await session.Page.Locator("ul.grid > li").First.WaitForAsync();

        if (style.Length > 0)
            await session.Page.AddStyleTagAsync(new PageAddStyleTagOptions { Content = style });

        var tiles = await session.Page.Locator("ul.grid > li").CountAsync();

        Assert.True(tiles is > 0 and < Catalog.PageSize,
            $"\"{Rare}\" left {tiles} tile(s) on the wall. This case needs a mechanic the published "
            + "collection still carries and still narrows the wall with; a full page means the address was "
            + "ignored and nothing below is about a filtered arrival at all.");

        // BOTH LATCHES, which is the whole subject. The outer condition is "any selection anywhere in the
        // group" and the inner is "any selected value that sits in the tail", and a reader who followed this
        // link cannot see what he filtered by unless both are open.
        var group = session.Page.Locator("search details.facet-group")
            .Filter(new() { HasTextString = "Mechanics" }).First;

        Assert.True(await group.GetAttributeAsync("open") is not null,
            "The Mechanics group arrived CLOSED on a link that filters by a mechanic, so the reader is shown "
            + "a narrowed wall with no visible reason for it.");
        Assert.True(await group.Locator("details.facet-tail").GetAttributeAsync("open") is not null,
            "The group opened and its tail did not, so the one ticked box is behind a second closed "
            + "disclosure and the reader still cannot see what narrowed the wall.");
        Assert.True(await session.Page.GetByRole(AriaRole.Checkbox, new() { Name = Rare, Exact = true })
            .IsCheckedAsync());

        // The cost, printed. The first tile's offset from the document top IS the five thousand pixels, and
        // it is a fact about the design rather than a failure of one.
        var reach = await session.Page.EvaluateAsync<double[]>("""
            () => {
              const panel = document.querySelector("search.facets").getBoundingClientRect();
              const tile = document.querySelector("ul.grid > li").getBoundingClientRect();
              const top = document.scrollingElement.scrollTop;
              return [panel.height, tile.top + top, document.scrollingElement.scrollHeight];
            }
            """);

        output.WriteLine($"{width}x{height} {style}: panel {reach[0]:F0}px tall, first tile {reach[1]:F0}px "
                         + $"down a {reach[2]:F0}px document, {tiles} tile(s)");

        var small = await session.Page.EvaluateAsync<string[]>(Scripts.UnderTheTouchToken, PanelTargets);

        // THE FLOOR, because the measurement now skips what is not laid out and a filtered arrival latches
        // four of the five groups SHUT. Six controls survive any arrival -- five group summaries and the
        // search field -- so a count at or under six means the one group this link opened was not reached and
        // there is no option label in the reading at all.
        output.WriteLine($"  {small[0]} rendered target(s) in the panel");
        Assert.True(int.Parse(small[0]) > 6,
            $"Only {small[0]} rendered target(s) were measured in the panel. Five group summaries and the "
            + "search field are drawn on every arrival, so this reading holds no option label of the group "
            + "the address opened and the assertion below would pass over an unmeasured panel.");

        Assert.True(small.Length == 1, "Under the touch token: " + string.Join("; ", small.Skip(1).Take(8)));

        var widths = await session.Page.EvaluateAsync<int[]>(Scripts.DocumentWidths);
        var past = await session.Page.EvaluateAsync<string[]>(Scripts.Overflowing);

        Assert.True(widths[0] <= widths[1] && past.Length == 0,
            $"The wall scrolls in two dimensions at {width}x{height} with the tail open: scrollWidth "
            + $"{widths[0]} against clientWidth {widths[1]}, {past.Length} element(s) past the viewport: "
            + string.Join("; ", past.Take(6)) + ". SC 1.4.10 Reflow, Level AA.");
    }

    /// <summary>
    /// <b>NO RULE IN THE GAMES PANEL'S OWN STYLESHEET MATCHES ANYTHING THE FILM AND TV PANEL DRAWS.</b>
    /// </summary>
    /// <remarks>
    /// <para>
    /// <b>The two panels share ONE isolation scope</b> -- the web project's file gives
    /// <c>FacetPanel.razor.css</c> and <c>GameFacetPanel.razor.css</c> the same <c>CssScope</c>, so that the
    /// first one's surface, fields, option labels, legends and group summaries reach the games component
    /// without being written twice. The price is that the arrow points both ways: a selector added to the
    /// GAMES sheet is compiled with the same attribute and restyles the films and series panel the moment it
    /// matches anything there. That has happened once already on this branch.
    /// </para>
    /// <para>
    /// <b>Read off the rendered page and not off the source, and that is the point.</b> A source scan can
    /// see which classes a selector names; it cannot see which of them the OTHER component renders, and the
    /// built bundle is where the shared attribute is actually applied. So every selector in the games sheet
    /// is run against the films panel in a browser with every group open, and must match nothing; then the
    /// same selectors are run against the games panel, where each must match something. Without that second
    /// half a renamed class would match nothing anywhere and this would read as a pass.
    /// </para>
    /// </remarks>
    [BrowserFact]
    public async Task NoSelectorInTheGamesPanelsSheetMatchesAnythingTheFilmAndTvPanelDraws()
    {
        var root = Gate.RepositoryRoot();
        Assert.NotNull(root);

        var sheet = await File.ReadAllTextAsync(
            Path.Combine(root, "src", "MovieLibrary.Web", "Components", "GameFacetPanel.razor.css"));

        var rules = sheet.Count(c => c == '{');
        var selectors = Selectors(sheet);
        output.WriteLine($"{rules} rule(s) in GameFacetPanel.razor.css, {selectors.Count} distinct subject(s): "
                         + string.Join(" | ", selectors));

        // RULE T1, in both halves: a parse that returned nothing would make every assertion below vacuous.
        // The two numbers differ on purpose and the gap is not slack -- the sheet's pressed-state rule shares
        // a subject with the rule it shadows, so three rules reduce to two things to look for. Both are
        // floors: the sheet has declared at least three rules since it was written, and no rewrite of it can
        // leave fewer than two subjects without deleting a rule, which should be read here rather than passed
        // over.
        Assert.True(rules >= 3,
            $"Only {rules} rule(s) were found in GameFacetPanel.razor.css. It has declared at least three "
            + "since it was written, so either the sheet shrank or this parse stopped working.");

        Assert.True(selectors.Count >= 2,
            $"Only {selectors.Count} distinct selector(s) came out of GameFacetPanel.razor.css's {rules} "
            + "rules, so this check has almost nothing to run.");

        await using var session = await gate.OpenAsync(1280, 1024);

        foreach (var (address, wall) in new[] { ("/", "the movies wall"), ("/tv", "the series wall") })
        {
            await session.GotoAsync(address);
            await session.GridAsync();
            await OpenEverythingAsync(session);

            var matched = await MatchesAsync(session, selectors);

            output.WriteLine($"{wall}: {string.Join(", ", selectors.Zip(matched, (s, n) => s + "=" + n))}");

            Assert.All(selectors.Zip(matched), pair => Assert.True(pair.Second == 0,
                $"\"{pair.First}\" is declared in GameFacetPanel.razor.css and matches {pair.Second} "
                + $"element(s) inside {wall}'s facet panel. The two panels share one isolation scope, so a "
                + "rule written for the games panel is compiled with the same attribute and restyles this "
                + "one. Move the rule to FacetPanel.razor.css if both panels want it, or narrow the "
                + "selector to markup only GameFacetPanel.razor renders."));
        }

        // AND THE SAME SELECTORS ON THE GAMES PANEL, where every one of them must match. A class renamed on
        // one side only matches nothing anywhere, and the loop above would pass over a sheet that had
        // stopped styling anything at all.
        await session.GotoAsync("/games");
        await session.GridAsync();
        await OpenEverythingAsync(session);
        await LatchTheRadiosAsync(session);

        var here = await MatchesAsync(session, selectors);
        output.WriteLine("the games panel: " + string.Join(", ", selectors.Zip(here, (s, n) => s + "=" + n)));

        Assert.All(selectors.Zip(here), pair => Assert.True(pair.Second > 0,
            $"\"{pair.First}\" is declared in GameFacetPanel.razor.css and matches nothing in the games "
            + "panel either, so it styles no element on the site and the check above passed over a dead "
            + "rule. Either the markup it was written for is gone or the class has been renamed on one side."));
    }

    /// <summary>How many elements inside the panel each selector matches, in the selectors' own order.</summary>
    private static Task<int[]> MatchesAsync(PageSession session, IReadOnlyList<string> selectors) =>
        session.Page.EvaluateAsync<int[]>("""
            list => list.map(s => {
              const panel = document.querySelector("search.facets");
              if (!panel) return -1;
              try { return [...panel.querySelectorAll(s)].length + (panel.matches(s) ? 1 : 0); }
              catch { return -2; }
            })
            """, selectors.ToArray());

    /// <summary>
    /// The selectors a stylesheet declares, comments stripped, each comma-separated part its own entry, the
    /// pseudo-classes a static page can never be in removed, and the result deduplicated.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Deliberately simple, and it holds because the sheet it reads is: three rules, no at-rule and no
    /// nesting. A sheet that grew either would put a <c>@media</c> condition in this list, which
    /// <c>querySelectorAll</c> throws on - and the caller reports -2 for a selector it could not run rather
    /// than counting it as zero matches, so the failure is loud instead of a silent pass.
    /// </para>
    /// <para>
    /// <b><c>:active</c> AND ITS RELATIVES ARE STRIPPED, AND THAT IS WHAT MAKES THE SECOND HALF REAL.</b>
    /// Nothing on a page nobody is pressing is <c>:active</c>, so <c>.facet-tail &gt; summary:active</c>
    /// matches zero elements on EVERY wall, the games one included -- which is a true leak result and a
    /// FALSE dead-rule result, and the first version of this test failed on exactly that. Reduced to its
    /// static part the selector answers the question actually being asked: would a rule written under this
    /// head reach markup the other panel draws? A pressed-state rule leaks in precisely the same way as the
    /// rule it shadows, so dropping the state and keeping the structure loses nothing a leak check wants.
    /// </para>
    /// </remarks>
    private static IReadOnlyList<string> Selectors(string css)
    {
        var stripped = System.Text.RegularExpressions.Regex.Replace(
            css, @"/\*.*?\*/", " ", System.Text.RegularExpressions.RegexOptions.Singleline);

        return [.. stripped.Split('}', StringSplitOptions.RemoveEmptyEntries)
            .Select(block => block.Split('{')[0].Trim())
            .Where(head => head.Length > 0)
            .SelectMany(head => head.Split(','))
            .Select(one => Static(one.Trim()))
            .Where(one => one.Length > 0)
            .Distinct(StringComparer.Ordinal)];
    }

    /// <summary>The same selector with every state pseudo-class a resting page cannot satisfy removed.</summary>
    private static string Static(string selector) =>
        System.Text.RegularExpressions.Regex.Replace(
            selector, @":(active|hover|focus|focus-visible|focus-within|target|visited)\b", string.Empty)
            .Trim();

    /// <remarks>
    /// SC 1.4.10 Reflow at its own viewport, SC 1.4.4 at the narrowest width this project measures it, and
    /// SC 1.4.12's spacing on the narrowest phone.
    /// </remarks>
    [BrowserTheory]
    [InlineData(320, 256, "")]
    [InlineData(1280, 1024, "")]
    [InlineData(375, 812, "html { font-size: 32px }")]
    [InlineData(1280, 1024, "html { font-size: 32px }")]
    [InlineData(320, 812, TextOverrideTests.TextSpacing)]
    [InlineData(1280, 1024, TextOverrideTests.TextSpacing)]
    public async Task NothingInTheOpenPanelOverflowsIt(int width, int height, string style)
    {
        await using var session = await gate.OpenAsync(width, height);
        await session.GotoAsync("/games");
        await session.GridAsync();
        await OpenEverythingAsync(session);
        await LatchTheRadiosAsync(session);

        if (style.Length > 0)
            await session.Page.AddStyleTagAsync(new PageAddStyleTagOptions { Content = style });

        await HeightsAsync(session, $"everything open at {width}x{height} {style}");
        var past = await session.Page.EvaluateAsync<string[]>(PanelOverflow);

        Assert.True(past.Length == 0,
            $"{past.Length} element(s) of the open panel reach past it at {width}x{height}: "
            + string.Join("; ", past.Take(8)));
    }
}
