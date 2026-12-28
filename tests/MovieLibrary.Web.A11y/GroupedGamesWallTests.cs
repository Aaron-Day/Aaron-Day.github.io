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

    /// <summary>The arrival is announced with the number of tiles, which the grid's own sentence states.</summary>
    [BrowserFact]
    public async Task AnUnfilteredGroupedArrivalAnnouncesTheNumberOfTiles()
    {
        await using var session = await GroupedAsync(1280, 1024);

        var range = await session.Page.Locator(".grid-head .count").InnerTextAsync();
        var total = range.Split(" of ")[1].Split(' ')[0];
        output.WriteLine($"\"{range}\"");

        await session.AnnouncedAsync("status-announcer", $"{total} games match.");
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

        var small = await session.Page.EvaluateAsync<string[]>("""
            () => {
              const touch = parseFloat(getComputedStyle(document.documentElement).getPropertyValue("--touch"));
              return [...document.querySelectorAll("ul.grid summary")].map(s => s.getBoundingClientRect())
                .filter(r => r.width < touch - .5 || r.height < touch - .5).map(r => r.width + "x" + r.height);
            }
            """);
        var widths = await session.Page.EvaluateAsync<int[]>(Scripts.DocumentWidths);
        var past = await session.Page.EvaluateAsync<string[]>(Scripts.Overflowing);
        output.WriteLine($"{width}px {style}: {await session.Page.Locator("ul.grid summary").CountAsync()} summaries, "
                         + $"scrollWidth {widths[0]}, clientWidth {widths[1]}");

        Assert.Empty(small);
        Assert.True(widths[0] <= widths[1] && past.Length == 0,
            $"Past the viewport at {width}px: " + string.Join("; ", past.Take(6)));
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
