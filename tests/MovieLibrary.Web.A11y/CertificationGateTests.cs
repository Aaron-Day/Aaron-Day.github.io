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

    /// <summary>
    /// A film index and the certification the page must state, WHEREVER the film page now carries it, or
    /// null for "this film states none at all". A token is a byline fact as of 2026-12-24 and draws no
    /// row; only "not checked yet" is still a row. <see cref="AssertFilmCertificationAsync"/> knows which
    /// is which, so these rows did not have to learn it.
    /// </summary>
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

        await AssertFilmCertificationAsync(session, row, why);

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

    /// <summary>
    /// What a FILM page must say about its certification, which is two different places since 2026-12-24.
    /// </summary>
    /// <remarks>
    /// A real token is a byline fact reading "Rated R", because the byline is a line of unlabelled facts
    /// and a bare token there would have nothing to say what it measures. "Not checked yet" stays a
    /// Details row: it is a statement about the catalogue rather than a fact about the film, and it needs
    /// the dt to be intelligible. The two must never both appear -- that would state one fact twice --
    /// so each branch asserts the absence of the other. THE SERIES PAGE IS UNCHANGED and still uses
    /// <see cref="AssertRowAsync"/>; this helper is the film page's alone.
    /// </remarks>
    private static async Task AssertFilmCertificationAsync(PageSession session, string? expected, string why)
    {
        var rows = session.Page.Locator("dl.facts dt")
            .Filter(new LocatorFilterOptions { HasTextString = "Content rating" });
        var bylineCert = session.Page.Locator(".film-byline > span")
            .Filter(new LocatorFilterOptions { HasTextString = "Rated " });

        if (expected is null)
        {
            Assert.Equal(0, await rows.CountAsync());
            Assert.Equal(0, await bylineCert.CountAsync());
            return;
        }

        if (expected == "Not checked yet")
        {
            await AssertRowAsync(session, expected, why);
            Assert.Equal(0, await bylineCert.CountAsync());
            return;
        }

        Assert.Equal(0, await rows.CountAsync());
        Assert.Equal(1, await bylineCert.CountAsync());
        Assert.Equal("Rated " + expected, (await bylineCert.First.InnerTextAsync()).Trim());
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

    // ---- the unmatched film's tile -------------------------------------------------------------------------

    /// <summary>
    /// The one unmatched film's wall TILE, which no standing wall scan shows: the wall sorts by title, so the tile
    /// is on wall page 5, and the arrival, Next-button and last-page scans visit pages 1, 2 and the last. Reached by
    /// searching for its title, which leaves a wall of one.
    /// </summary>
    [BrowserFact]
    public async Task TheUnmatchedFilmsTileIsCleanAndCarriesNoCertificationFact()
    {
        await using var session = await gate.OpenAsync();
        await session.GotoAsync("/?q=An%20Unlisted%20Fixture%20Film");
        await session.GridAsync(1);

        var tile = session.Page.Locator("a.tile-body").Filter(new LocatorFilterOptions { HasTextString = "An Unlisted Fixture Film" });
        Assert.Equal(1, await tile.CountAsync());
        Assert.Equal(0, await session.Page.Locator(".tile-cert").CountAsync());
        // The gate publishes Release, which draws no confidence badge and no confidence filter, so an unmatched
        // film's tile is where the deployed arm of Program.cs's LocalOnlyFields registration shows in a browser.
        // That the record IS the unmatched one rests on the search: one tile, for the fixture's unmatched title.
        Assert.Equal(0, await session.Page.Locator(".badge").CountAsync());
        Assert.Equal(0, await session.Page.Locator("input[name=conf]").CountAsync());

        var scan = await AxeScan.OfAsync(session.Page, "the unmatched film's tile", output);
        scan.MustBeClean(["skip-link", "listitem"]);
    }

    // ---- B5: the name a screen reader is given for a rated tile -----------------------------------------

    /// <summary>
    /// The computed ACCESSIBLE NAME of a certified tile's link, read from the browser's own accessibility tree,
    /// has a word break between every pair of facts -- on the movies wall AND on the series wall.
    /// </summary>
    /// <remarks>
    /// <b>If this fails, it is a finding, and the repair is NOT to put a separator in the DOM.</b> The comment
    /// in PosterTile.razor forbids it for a reason that still holds: it would put punctuation into the spoken
    /// name of every tile. Take the measurement to an accessibility ruling. Measured in Chromium (Edge) only.
    /// </remarks>
    [BrowserFact]
    public async Task ARatedTilesAccessibleNameSeparatesEveryFact()
    {
        var (dom, name) = await TileNameAsync("/");

        Assert.Matches(@"\d/10Rated \S", dom);                          // a rated tile, and the DOM really has no separator

        Assert.Matches(@"\d/10\s+Rated \S", name);                      // the join that has never existed here: digit-then-letter
        Assert.Matches(@"\d+m\s+\d\.\d/10", name);                      // the existing letter-then-digit join
        Assert.DoesNotContain("10Rated", name);
    }

    /// <summary>
    /// The same for a SERIES tile, whose join is a different one ("Rated TV-MA" after the episode count) from the
    /// film's "Rated R" after a vote. Only the series' own preceding fact is asserted; the film join is above.
    /// </summary>
    [BrowserFact]
    public async Task ARatedSeriesTilesAccessibleNameSeparatesEveryFact()
    {
        var (dom, name) = await TileNameAsync("/tv");

        Assert.Matches(@"\SRated TV-\S", dom);                          // the DOM really has no separator before the token
        Assert.Matches(@"\S\s+Rated TV-\S", name);                      // and the accessible name does
        Assert.DoesNotMatch(@"\SRated ", name);
    }

    /// <summary>The first wall tile carrying a certification fact: its DOM text and its accessible name.</summary>
    private async Task<(string Dom, string Name)> TileNameAsync(string address)
    {
        await using var session = await gate.OpenAsync();
        await session.GotoAsync(address);
        await session.SettledAsync();

        // The wall sorts by title, so the first tile is not record 0; take the first tile that carries a
        // certification fact, and mark it so the accessibility tree can be asked about exactly that node.
        var link = session.Page.Locator("a.tile-body").Filter(new LocatorFilterOptions { Has = session.Page.Locator(".tile-cert") }).First;
        await link.EvaluateAsync("e => e.setAttribute('data-probe', 'rated')");
        var dom = (await link.EvaluateAsync<string>("e => e.textContent"))!;
        var name = await AccessibleNameAsync(session.Page, "a[data-probe='rated']");

        output.WriteLine($"{address} textContent:     \"{dom}\"");
        output.WriteLine($"{address} accessible name: \"{name}\"");
        return (dom, name);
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

    /// <summary>
    /// The long-token film's detail page, which is where an unbounded certification would show. It is a
    /// BYLINE fact now, and that is a harder place for it than the row it came from: the row's dd could
    /// wrap freely, while .film-byline's spans are white-space: nowrap, so a long token is one unbreakable
    /// box. This is the test that says so.
    /// </summary>
    [BrowserTheory]
    [InlineData(320, 256, "SC 1.4.10 Reflow's normative viewport")]
    [InlineData(320, 812, "the narrowest phone in portrait")]
    [InlineData(1280, 1024, "the desktop baseline")]
    public async Task ALongTokenOnTheFilmPageDoesNotScrollTheDocument(int width, int height, string why)
    {
        await using var session = await gate.OpenAsync(width, height);
        await session.GotoAsync("/movies/" + Harness.Catalog.KeyAt(3));
        await session.SettledAsync();

        await AssertFilmCertificationAsync(session, Harness.Catalog.LongToken, "long token");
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
    /// REPORT-ONLY, AND IT REPORTS A STRESS CASE, NOT A KNOWN DEFECT: with a 35-character off-scale token on
    /// every tile, both walls scroll horizontally at 320px and 375px. Nothing here asserts that.
    /// </summary>
    /// <remarks>
    /// <para>
    /// <b>THE CAUSE IS NAMED, AND THE THRESHOLD IS MEASURED.</b> <c>PosterTile.razor.css</c> gives
    /// <c>.tile-meta &gt; span</c> <c>white-space: nowrap</c>, so a caption fact is one unbreakable line, and a fact
    /// wider than the column widens its grid track. <see cref="ReportWhereTheCaptionStartsToWidenTheWall"/> found
    /// the first overflow at 17 characters at 320px wide and 24 at 375px, on the movies wall.
    /// </para>
    /// <para>
    /// <b>WHETHER THAT IS REACHABLE DEPENDS ON AN UNVERIFIED ASSUMPTION.</b> The measurement assumes a ceiling of
    /// roughly 9 characters for what TMDB sends as a US certification ("Not Rated"; the usual value is shorter).
    /// That ceiling was recalled and never checked against TMDB, so a token of 17 or more characters turning up in
    /// the real catalogue is what would turn this from a limitation into a live SC 1.4.10 failure. This test stays
    /// report-only until then, and the repair is not this test's to make.
    /// </para>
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
    /// REPORT-ONLY, AND OPT-IN: skipped unless <c>A11Y_MEASURE=1</c>, because it opens about forty browser sessions
    /// and asserts nothing. The wall with short tokens on every tile; the 35-character token above is a stress case
    /// beyond the ~9-character ceiling this measurement ASSUMES (see the remarks on that test).
    /// </summary>
    [MeasurementTheory]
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

    [MeasurementFact]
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
