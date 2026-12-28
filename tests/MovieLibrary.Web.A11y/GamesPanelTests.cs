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

    /// <summary>Every target in the panel smaller than the touch token on either axis, and the count read.</summary>
    private const string SmallTargets = """
        () => {
          const touch = parseFloat(getComputedStyle(document.documentElement).getPropertyValue("--touch"));
          const all = [...document.querySelectorAll("search summary, search .options label, search input[type=search], search select")];
          const small = all.filter(e => { const r = e.getBoundingClientRect(); return r.width < touch - .5 || r.height < touch - .5; })
            .map(e => e.textContent.trim() + " " + e.getBoundingClientRect().width + "x" + e.getBoundingClientRect().height);
          return [String(all.length), ...small];
        }
        """;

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

        var found = await session.Page.EvaluateAsync<string[]>(SmallTargets);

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
