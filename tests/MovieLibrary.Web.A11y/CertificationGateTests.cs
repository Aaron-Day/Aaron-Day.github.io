using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.Playwright;
using MovieLibrary.Web.A11y.Harness;
using Xunit.Abstractions;

namespace MovieLibrary.Web.A11y;

/// <summary>
/// The content rating in a real browser: every certification state on both detail pages, the name a screen
/// reader is given for a rated tile, and the long off-scale token at the narrow widths.
/// </summary>
/// <remarks>
/// <para>
/// <b>THE FIXTURE MUST CONTAIN EACH STATE FIRST</b>, and <c>CatalogTests</c> proves it does. A scan of "a film
/// with no Content rating row" is a scan of nothing in a catalog that has no such film, so every theory row
/// here names a record by index and asserts the row it expects, not merely that the page is clean.
/// </para>
/// <para>
/// <b>THE TILE'S NAME IS A PROPERTY OF LAYOUT, AND ONLY A BROWSER CAN SEE IT.</b> The caption renders its
/// facts as flex children with no separator character in the DOM (PosterTile.razor says why), so the
/// element's <c>textContent</c> reads "1h 30m5.0/10Rated R". Whether the accessibility tree puts a word break
/// between the facts is decided by how the browser lays the flex items out, so it is read from Chromium's own
/// accessibility tree over CDP and not from the DOM. A bUnit test reports <c>TextContent</c>, which has no
/// spaces either way, and cannot tell the two apart.
/// </para>
/// </remarks>
[Collection(BrowserCollection.Name)]
public class CertificationGateTests(BrowserGate gate, ITestOutputHelper output)
{
    /// <summary>200% of the 16px default root size. The same override TextOverrideTests applies.</summary>
    private const string DoubledText = "html { font-size: 32px }";

    // ---- the film page, in every state ------------------------------------------------------------------

    /// <summary>A film index and the text its Content rating row must have, or null for "no such row".</summary>
    public static TheoryData<int, string?, string> FilmStates => new()
    {
        { 0, "R", "a fetched token" },
        { 1, null, "checked, and TMDB carries nothing: no row, and never 'Not rated'" },
        { 2, "Not checked yet", "matched and never looked up" },
        { 3, Harness.Catalog.LongToken, "a long off-scale token, shown as fetched" },
        { Harness.Catalog.UnmatchedIndex, null, "unmatched, no id: no row, and never 'Not checked yet'" },
    };

    [BrowserTheory]
    [MemberData(nameof(FilmStates))]
    public async Task EveryFilmStateIsCleanAndRendersExactlyTheRowItShould(int index, string? row, string why)
    {
        await using var session = await gate.OpenAsync();
        await session.GotoAsync("/movies/" + Harness.Catalog.KeyAt(index));
        await session.SettledAsync();

        await AssertRowAsync(session, row, why);

        var scan = await AxeScan.OfAsync(session.Page, $"film {index} ({why})", output);
        scan.MustBeClean(["skip-link", "listitem"]);
    }

    // ---- the series page, in every state its three published records reach ------------------------------

    public static TheoryData<string, string?, string> SeriesStates => new()
    {
        { "series-1", "TV-MA", "a fetched token" },
        { "series-2", "Not checked yet", "matched and never looked up" },
        { "series-6", null, "checked, and TMDB carries nothing: no row" },
    };

    [BrowserTheory]
    [MemberData(nameof(SeriesStates))]
    public async Task EverySeriesStateIsCleanAndRendersExactlyTheRowItShould(string slug, string? row, string why)
    {
        await using var session = await gate.OpenAsync();
        await session.GotoAsync("/tv/" + slug);
        await session.SettledAsync();

        await AssertRowAsync(session, row, why);

        var scan = await AxeScan.OfAsync(session.Page, $"series {slug} ({why})", output);
        scan.MustBeClean(["skip-link", "listitem"]);
    }

    private static async Task AssertRowAsync(PageSession session, string? row, string why)
    {
        var terms = session.Page.Locator("dl.facts dt").Filter(new LocatorFilterOptions { HasTextString = "Content rating" });

        if (row is null)
        {
            Assert.Equal(0, await terms.CountAsync());
            return;
        }

        Assert.Equal(1, await terms.CountAsync());

        var value = await terms.First.Locator("xpath=following-sibling::dd[1]").InnerTextAsync();
        Assert.Equal(row, value.Trim());
    }

    // ---- B5: the name a screen reader is given for a rated tile -----------------------------------------

    /// <summary>
    /// The computed ACCESSIBLE NAME of a certified tile's link, read from the browser's own accessibility tree,
    /// has a word break between every pair of facts.
    /// </summary>
    /// <remarks>
    /// <b>If this fails, it is a finding, and the repair is NOT to put a separator in the DOM.</b> The comment
    /// in PosterTile.razor forbids it for a reason that still holds: it would put punctuation into the spoken
    /// name of every tile. Take the measurement to an accessibility ruling.
    /// </remarks>
    [BrowserFact]
    public async Task ARatedTilesAccessibleNameSeparatesEveryFact()
    {
        await using var session = await gate.OpenAsync();
        await session.GotoAsync("/");
        await session.GridAsync();

        // The wall sorts by title, so the first tile is not record 0; take the first tile that carries a
        // certification fact, and mark it so the accessibility tree can be asked about exactly that node.
        var link = session.Page.Locator("a.tile-body").Filter(new LocatorFilterOptions { Has = session.Page.Locator(".tile-cert") }).First;
        await link.EvaluateAsync("e => e.setAttribute('data-probe', 'rated')");
        var dom = (await link.EvaluateAsync<string>("e => e.textContent"))!;
        var name = await AccessibleNameAsync(session.Page, "a[data-probe='rated']");

        output.WriteLine($"textContent:     \"{dom}\"");
        output.WriteLine($"accessible name: \"{name}\"");

        Assert.Matches(@"\d/10Rated \S", dom);                          // a rated tile, and the DOM really has no separator

        Assert.Matches(@"\d/10\s+Rated \S", name);                      // the join that has never existed here: digit-then-letter
        Assert.Matches(@"\d+m\s+\d\.\d/10", name);                      // the existing letter-then-digit join
        Assert.DoesNotContain("10Rated", name);
    }

    /// <summary>The name Chromium's accessibility tree computes for the first element matching a selector.</summary>
    private static async Task<string> AccessibleNameAsync(IPage page, string selector)
    {
        var cdp = await page.Context.NewCDPSessionAsync(page);
        try
        {
            await cdp.SendAsync("DOM.enable");
            await cdp.SendAsync("Accessibility.enable");

            var document = await cdp.SendAsync("DOM.getDocument", new Dictionary<string, object> { ["depth"] = 0 });
            var root = document!.Value.GetProperty("root").GetProperty("nodeId").GetInt32();
            var found = await cdp.SendAsync("DOM.querySelector",
                new Dictionary<string, object> { ["nodeId"] = root, ["selector"] = selector });
            var node = found!.Value.GetProperty("nodeId").GetInt32();
            Assert.True(node > 0, $"nothing matches {selector}");

            var tree = await cdp.SendAsync("Accessibility.getPartialAXTree",
                new Dictionary<string, object> { ["nodeId"] = node, ["fetchRelatives"] = false });
            var self = tree!.Value.GetProperty("nodes")[0];

            Assert.Equal("link", self.GetProperty("role").GetProperty("value").GetString());
            return self.GetProperty("name").GetProperty("value").GetString()!;
        }
        finally { await cdp.DetachAsync(); }
    }

    // ---- B6: a long token at the narrow widths ----------------------------------------------------------

    /// <summary>The long-token film's detail page, which is where an unbounded Content rating value would show.</summary>
    [BrowserTheory]
    [InlineData(320, 256, "SC 1.4.10 Reflow's normative viewport")]
    [InlineData(320, 812, "the narrowest phone in portrait")]
    [InlineData(1280, 1024, "the desktop baseline")]
    public async Task ALongTokenOnTheFilmPageDoesNotScrollTheDocument(int width, int height, string why)
    {
        await using var session = await gate.OpenAsync(width, height);
        await session.GotoAsync("/movies/" + Harness.Catalog.KeyAt(3));
        await session.SettledAsync();

        await AssertRowAsync(session, Harness.Catalog.LongToken, "long token");
        await AssertNoOverflowAsync(session, $"film detail, long token, {width}x{height} ({why})");
    }

    [BrowserTheory]
    [InlineData(375, 812, "a common phone in portrait")]
    [InlineData(1280, 1024, "the desktop baseline")]
    public async Task ALongTokenOnTheFilmPageSurvivesTwoHundredPercentText(int width, int height, string why)
    {
        await using var session = await gate.OpenAsync(width, height);
        await session.GotoAsync("/movies/" + Harness.Catalog.KeyAt(3));
        await session.SettledAsync();
        await session.Page.AddStyleTagAsync(new PageAddStyleTagOptions { Content = DoubledText });

        Assert.Equal("32px", await session.Page.EvaluateAsync<string>(
            "() => getComputedStyle(document.documentElement).fontSize"));
        await AssertNoOverflowAsync(session, $"film detail, long token, 200% text, {width}x{height} ({why})");
    }

    /// <summary>
    /// REPORT-ONLY, AND IT REPORTS A DEFECT: with sixty tiles carrying a 35-character off-scale token, both walls
    /// scroll horizontally at 320px. Nothing here asserts that, so the standing gate stays green over a finding
    /// that is open; an assertion goes in when someone has ruled on the repair.
    /// </summary>
    /// <remarks>
    /// <b>THE CAUSE IS NAMED, AND THE REPAIR IS NOT THIS TEST'S TO MAKE.</b> <c>PosterTile.razor.css</c> gives
    /// <c>.tile-meta &gt; span</c> <c>white-space: nowrap</c>, so a caption fact is one unbreakable line, and a
    /// fact wider than the column widens its grid track. The design stores and shows any token TMDB sends, so
    /// the width of a token is not bounded by anything this app controls. The tokens TMDB's US scale carries
    /// today are all short; this is the case the design permits and the stylesheet does not survive.
    /// </remarks>
    [BrowserTheory]
    [InlineData("/", 320, 256, "SC 1.4.10 Reflow's normative viewport")]
    [InlineData("/tv", 320, 256, "SC 1.4.10 Reflow's normative viewport")]
    [InlineData("/", 375, 812, "a common phone in portrait")]
    [InlineData("/tv", 375, 812, "a common phone in portrait")]
    public async Task ReportALongTokenOnEveryTileOfTheWall(string address, int width, int height, string why)
    {
        await using var session = await gate.OpenAsync(width, height);
        await session.ServeCatalogAsync(Harness.Catalog.LongTokenCatalogJson());
        await session.Page.Context.RouteAsync(PageSession.ShowsPattern, route => route.FulfillAsync(new RouteFulfillOptions
        {
            Status = 200,
            ContentType = "application/json; charset=utf-8",
            Body = Harness.Catalog.LongTokenShowsJson(),
        }));

        await session.GotoAsync(address);
        await session.SettledAsync();

        // The measurement was really taken over long captions: most of a page of them, and not zero. An
        // unmatched series (id 0) carries none, so the series wall holds fewer than sixty.
        var carrying = await session.Page.Locator(".tile-cert")
            .Filter(new LocatorFilterOptions { HasTextString = Harness.Catalog.LongToken }).CountAsync();
        Assert.True(carrying >= Harness.Catalog.PageSize - 10, $"{carrying} tile(s) carry the long token");

        var widths = await session.Page.EvaluateAsync<int[]>(Scripts.DocumentWidths);
        output.WriteLine($"REPORT {address} at {width}x{height} ({why}), a {Harness.Catalog.LongToken.Length}-character token on {carrying} tiles: "
                         + $"scrollWidth {widths[0]}, clientWidth {widths[1]} -> "
                         + (widths[0] > widths[1] ? "SCROLLS HORIZONTALLY" : "reflows cleanly"));
    }

    /// <summary>
    /// REPORT-ONLY. The wall with realistic tokens on every tile, and a sweep of lengths to find where the
    /// caption starts to widen the grid. The 35-character stress token above exceeds anything TMDB sends.
    /// </summary>
    [BrowserTheory]
    [InlineData("PG")]   // the baseline: a token on the scale, for comparison
    [InlineData("Not Rated")]
    [InlineData("TV-Y7-FV")]
    [InlineData("Not Rated Yet")]
    [InlineData("Not Rated For")]
    public async Task ReportTheWallWithRealisticTokens(string token)
    {
        foreach (var (address, width, height, scale) in new[]
        {
            ("/", 320, 256, false), ("/", 375, 812, false), ("/", 320, 812, true), ("/", 375, 812, true),
            ("/tv", 320, 256, false), ("/tv", 375, 812, false), ("/tv", 320, 812, true), ("/tv", 375, 812, true),
        })
        {
            await using var session = await gate.OpenAsync(width, height);
            await session.ServeCatalogAsync(Harness.Catalog.LongTokenCatalogJson(token));
            await session.Page.Context.RouteAsync(PageSession.ShowsPattern, route => route.FulfillAsync(new RouteFulfillOptions
            {
                Status = 200,
                ContentType = "application/json; charset=utf-8",
                Body = Harness.Catalog.LongTokenShowsJson(token),
            }));
            await session.GotoAsync(address);
            await session.SettledAsync();
            if (scale) await session.Page.AddStyleTagAsync(new PageAddStyleTagOptions { Content = DoubledText });

            var widths = await session.Page.EvaluateAsync<int[]>(Scripts.DocumentWidths);
            output.WriteLine($"REPORT token \"{token}\" ({token.Length}) {address} {width}x{height}{(scale ? " 200%" : "")}: "
                             + $"scrollWidth {widths[0]}, clientWidth {widths[1]} -> {(widths[0] > widths[1] ? "SCROLLS" : "clean")}");
        }
    }

    [BrowserFact]
    public async Task ReportWhereTheCaptionStartsToWidenTheWall()
    {
        const string Source = Harness.Catalog.LongToken;
        foreach (var (width, height) in new[] { (320, 256), (375, 812) })
        {
            var first = -1;
            for (var length = 5; length <= Source.Length; length++)
            {
                var token = Source[..length].TrimEnd();
                await using var session = await gate.OpenAsync(width, height);
                await session.ServeCatalogAsync(Harness.Catalog.LongTokenCatalogJson(token));
                await session.GotoAsync("/");
                await session.SettledAsync();
                var widths = await session.Page.EvaluateAsync<int[]>(Scripts.DocumentWidths);
                if (widths[0] > widths[1] && first < 0)
                {
                    first = token.Length;
                    output.WriteLine($"REPORT THRESHOLD at {width}x{height}: first overflow with \"{token}\" ({token.Length} chars), scrollWidth {widths[0]} vs {widths[1]}");
                }
            }
            if (first < 0) output.WriteLine($"REPORT THRESHOLD at {width}x{height}: no overflow up to {Source.Length} chars");
        }
    }

    [BrowserFact]
    public async Task ReportTheLongTokenWallAtTwoHundredPercentTextAndReflowWidthWhichNoCriterionRequires()
    {
        await using var session = await gate.OpenAsync(320, 812);
        await session.ServeCatalogAsync(Harness.Catalog.LongTokenCatalogJson());
        await session.GotoAsync("/");
        await session.GridAsync();
        await session.Page.AddStyleTagAsync(new PageAddStyleTagOptions { Content = DoubledText });

        var widths = await session.Page.EvaluateAsync<int[]>(Scripts.DocumentWidths);
        output.WriteLine($"REPORT 200% text at 320x812 (NOT a conformance viewport), long token on every tile: "
                         + $"scrollWidth {widths[0]}, clientWidth {widths[1]}");
    }

    private async Task AssertNoOverflowAsync(PageSession session, string where)
    {
        var widths = await session.Page.EvaluateAsync<int[]>(Scripts.DocumentWidths);
        var overflowing = await session.Page.EvaluateAsync<string[]>(Scripts.Overflowing);

        output.WriteLine($"{where}: scrollWidth {widths[0]}, clientWidth {widths[1]}, {overflowing.Length} element(s) past the viewport");
        foreach (var element in overflowing) output.WriteLine("  " + element);

        Assert.True(widths[0] <= widths[1], $"{where}: the document scrolls horizontally ({widths[0]} against {widths[1]}).");
        Assert.True(overflowing.Length == 0, $"{where}: {overflowing.Length} element(s) extend past the viewport: " + string.Join("; ", overflowing));
    }
}
