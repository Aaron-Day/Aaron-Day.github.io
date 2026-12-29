using Microsoft.Playwright;
using MovieLibrary.Web.A11y.Harness;
using Xunit.Abstractions;

namespace MovieLibrary.Web.A11y;

/// <summary>
/// The games wall with expansions under their base game, in a real browser over the published games: the
/// shared caption rows, the disclosures' own targets, the tab order and an axe scan.
/// </summary>
/// <remarks>
/// A disclosure is a second child of a list item whose rows the whole wall shares, which only a laid-out
/// page can show to be harmless.
/// </remarks>
[Collection(BrowserCollection.Name)]
public class GroupedGamesWallTests(BrowserGate gate, ITestOutputHelper output)
{
    /// <summary>
    /// Every list item of the wall that shares a row with a disclosure, checked against that row: the captions
    /// and the summaries start level and nothing under the tile overlaps it. Returns the counts, then faults.
    /// </summary>
    private const string Rows = """
        () => {
          const items = [...document.querySelectorAll("ul.grid > li")];
          const box = (li, s) => li.querySelector(":scope > " + s)?.getBoundingClientRect();
          const rows = new Map();
          for (const li of items) {
            const top = Math.round(li.getBoundingClientRect().top);
            rows.set(top, [...(rows.get(top) ?? []), li]);
          }
          let mixed = 0, faults = [];
          for (const [top, row] of rows) {
            const under = row.map(li => box(li, "details")).filter(Boolean);
            if (under.length && under.length < row.length) mixed++;
            for (const part of [".tile-title", ".tile-year", ".tile-meta"]) {
              const tops = row.map(li => li.querySelector(":scope > .tile " + part)?.getBoundingClientRect().top)
                .filter(v => v !== undefined);
              if (Math.max(...tops) - Math.min(...tops) > 1) faults.push(`row ${top}: ${part} ${tops.join(",")}`);
            }
            if (under.length && Math.max(...under.map(b => b.top)) - Math.min(...under.map(b => b.top)) > 1)
              faults.push(`row ${top}: summaries ${under.map(b => b.top).join(",")}`);
            for (const li of row) {
              const tile = box(li, ".tile"), group = box(li, "details"), cell = li.getBoundingClientRect();
              if (!group) continue;
              if (group.top < tile.bottom - 1) faults.push(`row ${top}: a disclosure overlaps its tile`);
              if (group.right > cell.right + 1 || group.bottom > cell.bottom + 1)
                faults.push(`row ${top}: a disclosure leaves its list item`);
            }
          }
          return [String(rows.size), String(mixed), ...faults];
        }
        """;

    private const string OpenFirst = "() => document.querySelector('ul.grid details').open = true";

    private const string OpenAll = "() => document.querySelectorAll('details').forEach(d => d.open = true)";

    private async Task<PageSession> GroupedAsync(int width, int height)
    {
        var session = await gate.OpenAsync(width, height);
        await session.GotoAsync("/games?view=grouped");
        await session.GridAsync();
        return session;
    }

    private async Task AssertRowsAlignAsync(PageSession session, string state)
    {
        var found = await session.Page.EvaluateAsync<string[]>(Rows);
        output.WriteLine($"{state}: {found[0]} rows, {found[1]} mixing tiles with and without a disclosure, "
                         + $"{found.Length - 2} fault(s)");

        Assert.True(int.Parse(found[1]) > 0, $"{state}: no row mixes the two, so nothing was compared.");
        Assert.True(found.Length == 2, $"{state}: " + string.Join("; ", found.Skip(2).Take(6)));
    }

    [BrowserTheory]
    [InlineData(1280, 1024)]
    [InlineData(392, 844)]
    public async Task TheCaptionsStayLevelAcrossARowWithADisclosureInIt(int width, int height)
    {
        await using var session = await GroupedAsync(width, height);

        await AssertRowsAlignAsync(session, $"{width}px, closed");

        await session.Page.EvaluateAsync(OpenFirst);
        await AssertRowsAlignAsync(session, $"{width}px, one open");

        await session.Page.EvaluateAsync(OpenAll);
        await AssertRowsAlignAsync(session, $"{width}px, all open");
    }

    /// <summary>
    /// Every game is either an entry of the grouped wall or counted under one, over every page of it, and the
    /// arrival says both numbers.
    /// </summary>
    /// <remarks>
    /// The number of games is read from the FLAT wall, which nesting does not touch. Read from the grouped
    /// wall alone, both sides of the comparison would be the length of one list, and a wall that nested
    /// nothing would pass.
    /// </remarks>
    [BrowserFact]
    public async Task AnUnfilteredGroupedArrivalAccountsForEveryGameOfTheFlatWall()
    {
        await using var session = await gate.OpenAsync(1280, 1024);

        static int Total(string range) => int.Parse(
            range.Split(" of ")[1].Split(' ')[0], System.Globalization.NumberStyles.AllowThousands);

        await session.GotoAsync("/games");
        await session.GridAsync();
        var games = Total(await session.Page.Locator(".grid-head .count").InnerTextAsync());

        await session.GotoAsync("/games?view=grouped&size=100");
        await session.Page.Locator("ul.grid > li").First.WaitForAsync();
        var range = await session.Page.Locator(".grid-head .count").InnerTextAsync();
        var entries = Total(range);

        int tiles = 0, nested = 0, named = 0;
        for (var page = 1; (page - 1) * 100 < entries; page++)
        {
            await session.GotoAsync($"/games?view=grouped&size=100&page={page}");
            await session.Page.Locator("ul.grid > li").First.WaitForAsync();
            tiles += await session.Page.Locator("ul.grid > li > .tile").CountAsync();
            nested += await session.Page.Locator("ul.grid details .tile").CountAsync();
            named += await session.Page.Locator("ul.grid .tile-expands").CountAsync();
        }

        output.WriteLine($"\"{range}\": {games} games, {tiles} tiles, {nested} under a tile");

        Assert.Equal(entries, tiles);
        Assert.True(nested > 0, "Nothing is nested, so the grouped wall is the flat wall.");
        Assert.Equal(games, tiles + nested);

        // Only a tile standing without its base game names it, and unfiltered no base game is left out. So a
        // wall that nests some expansions and leaves others as tiles shows the line here.
        Assert.Equal(0, named);

        // Last, so that a wall that nests nothing fails on the counts above and not on this wait.
        await session.GotoAsync("/games?view=grouped");
        await session.AnnouncedAsync("status-announcer", $"{games} games match, in {entries} entries.");
    }

    /// <summary>
    /// The view chosen on the wall is the view a later load of the bare address opens on, in a real browser's
    /// storage. The second load names no view, so nothing but what was stored can group it.
    /// </summary>
    [BrowserFact]
    public async Task AChosenViewSurvivesAReload()
    {
        await using var session = await gate.OpenAsync(1280, 1024);
        await session.GotoAsync("/games");
        await session.GridAsync();
        Assert.Equal(0, await session.Page.Locator("ul.grid details").CountAsync());

        await session.Page.GetByRole(AriaRole.Radio, new() { Name = "Under the game they expand" }).CheckAsync();
        await session.Page.Locator("ul.grid details").First.WaitForAsync();

        await session.GotoAsync("/games");
        await session.GridAsync();

        Assert.True(await session.Page.GetByRole(AriaRole.Radio, new() { Name = "Under the game they expand" })
            .IsCheckedAsync());
        Assert.True(await session.Page.Locator("ul.grid details").CountAsync() > 0);
    }

    [BrowserTheory]
    [InlineData(320, 812, "")]
    [InlineData(392, 844, TextOverrideTests.TextSpacing)]
    [InlineData(375, 812, "html { font-size: 32px }")]
    public async Task TheSummariesAreFullTargetsAndNothingOpenedOverflows(int width, int height, string style)
    {
        await using var session = await GroupedAsync(width, height);
        if (style.Length > 0) await session.Page.AddStyleTagAsync(new PageAddStyleTagOptions { Content = style });
        await session.Page.EvaluateAsync("() => document.querySelectorAll('ul.grid details').forEach(d => d.open = true)");

        // RENDERED summaries only, which is what Scripts.UnderTheTouchToken adds over the version that was
        // written here: a summary behind a shut details has no box, and reading one anyway judges a phantom.
        // Every disclosure on the wall was just opened, so nothing is expected to be filtered out here -- but
        // the counted figure is the filtered one, so a wall that stopped laying its summaries out is read as
        // nothing measured rather than as nothing wrong.
        var small = await session.Page.EvaluateAsync<string[]>(
            Scripts.UnderTheTouchToken, "ul.grid summary");
        var widths = await session.Page.EvaluateAsync<int[]>(Scripts.DocumentWidths);
        var past = await session.Page.EvaluateAsync<string[]>(Scripts.Overflowing);
        var summaries = await session.Page.Locator("ul.grid summary").CountAsync();
        output.WriteLine($"{width}px {style}: {summaries} summaries, {small[0]} of them rendered, "
                         + $"scrollWidth {widths[0]}, clientWidth {widths[1]}");

        Assert.True(summaries > 0, $"No summary at {width}px, so no target was measured.");
        Assert.True(int.Parse(small[0]) == summaries,
            $"{summaries} summary element(s) are on the wall and {small[0]} of them are laid out, with every "
            + "disclosure opened. A summary with no box is a target this row cannot measure.");
        Assert.True(small.Length == 1,
            "Under the touch token: " + string.Join("; ", small.Skip(1).Take(8)));
        Assert.True(widths[0] <= widths[1] && past.Length == 0,
            $"Past the viewport at {width}px: " + string.Join("; ", past.Take(6)));
    }

    /// <summary>
    /// The base game's name on an expansion standing without it, at the three widths the caption is tightest.
    /// The searches reach the longest names and the longest single words among the published base games.
    /// </summary>
    [BrowserTheory]
    [InlineData(320, 812, "")]
    [InlineData(392, 844, "")]
    [InlineData(375, 812, "html { font-size: 32px }")]
    public async Task ABaseGamesNameStaysInsideItsColumn(int width, int height, string style)
    {
        await using var session = await gate.OpenAsync(width, height);
        var measured = 0;

        foreach (var search in new[] { "Sunken Treasures", "The Dark War", "Terra Incognita", "OblivAeon" })
        {
            await session.GotoAsync("/games?view=grouped&q=" + Uri.EscapeDataString(search));
            await session.Page.Locator("ul.grid > li").First.WaitForAsync();
            if (style.Length > 0) await session.Page.AddStyleTagAsync(new PageAddStyleTagOptions { Content = style });

            var facts = (await session.Page.EvaluateAsync<string[]>(Scripts.CaptionFacts))
                .Where(f => f.StartsWith("tile-expands|", StringComparison.Ordinal)).ToList();
            foreach (var fact in facts) output.WriteLine($"{width}px {style}: {fact}");
            measured += facts.Count;

            Assert.All(facts, f => Assert.True(
                double.Parse(f.Split("|over=")[1].Split('|')[0], System.Globalization.CultureInfo.InvariantCulture) <= 1,
                $"Past its column at {width}px: {f}"));

            var widths = await session.Page.EvaluateAsync<int[]>(Scripts.DocumentWidths);
            var past = await session.Page.EvaluateAsync<string[]>(Scripts.Overflowing);
            Assert.True(widths[0] <= widths[1] && past.Length == 0,
                $"Past the viewport at {width}px: " + string.Join("; ", past.Take(6)));
        }

        Assert.True(measured >= 4, $"Only {measured} tiles named a base game at {width}px.");
    }

    [BrowserFact]
    public async Task AnOpenedGroupedWallIsCleanToAxe()
    {
        await using var session = await GroupedAsync(1280, 1024);
        await session.Page.EvaluateAsync(OpenFirst);

        var scan = await AxeScan.OfAsync(session.Page, "games, grouped, one group open", output);
        scan.MustBeClean();
    }

    [BrowserFact]
    public async Task TheGroupedWallWithEverythingOpenFitsItsTabWalkBound()
    {
        await using var session = await GroupedAsync(1280, 1024);
        await session.Page.EvaluateAsync(OpenAll);

        await session.Page.EvaluateAsync("() => document.querySelector('a[href$=\"#main-content\"], .skip-link').focus()");

        var presses = await TabWalk.PressesAtAsync(session.Page, "/games");
        var summaries = await session.Page.Locator("ul.grid summary").CountAsync();
        var stops = 1;
        var onSummaries = 0;
        var left = false;

        for (var press = 0; press < presses && !left; press++)
        {
            await session.Page.Keyboard.PressAsync("Tab");
            var tag = await session.Page.EvaluateAsync<string>("() => document.activeElement?.tagName ?? 'BODY'");
            left = tag == "BODY";
            if (!left) stops++;
            if (tag == "SUMMARY" && await session.Page.EvaluateAsync<bool>("() => !!document.activeElement.closest('ul.grid')"))
                onSummaries++;
        }

        output.WriteLine($"grouped /games, all open: {stops} stops, {onSummaries} of {summaries} group summaries, "
                         + $"{presses} presses allowed");

        Assert.True(left, $"{presses} presses did not leave the document; focus is at "
                          + await session.FocusedDescriptionAsync());
        Assert.True(summaries > 0 && onSummaries == summaries);
    }
}
