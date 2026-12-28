using MovieLibrary.Web.A11y.Harness;
using Xunit.Abstractions;

namespace MovieLibrary.Web.A11y;

/// <summary>
/// The nav's links are reachable at every width, which is what replaced the drawer.
/// </summary>
/// <remarks>
/// <b>This file is the successor to NavDrawerTests</b>, deleted with the drawer on 26 December 2026. Two
/// of that file's three tests tested the drawer's collapsed and open states and have no successor. The
/// third asserted the nav changed form at exactly 48rem; the nav no longer changes form, so what is worth
/// pinning is the property the change was made FOR -- every link hit-testable and in the tab order at the
/// narrowest width this project supports, with nothing running off the side.
/// <para>
/// The measurement is HIT-TESTABILITY and not <c>display</c>, the rule that file called T5: a conformant
/// layout could use any of several mechanisms, and asserting one bakes an implementation into a contract.
/// <see cref="Scripts.HitTestableCentre"/> answers the question directly.
/// </para>
/// </remarks>
[Collection(BrowserCollection.Name)]
public class NavLayoutTests(BrowserGate gate, ITestOutputHelper output)
{
    private const string Links = "#nav-links";

    [BrowserTheory]
    [InlineData(320)]
    [InlineData(767)]
    [InlineData(768)]
    [InlineData(1280)]
    public async Task EveryNavLinkIsReachableAtEveryWidth(int width)
    {
        await using var session = await gate.OpenAsync(width, 812);
        await session.GotoAsync("/");
        await session.GridAsync();

        var list = await session.Page.EvaluateAsync<string>(Scripts.HitTestableCentre, Links);

        output.WriteLine($"=== {width}px: {Links} is \"{list}\" ===");

        Assert.DoesNotContain("no element matches", list);
        Assert.Equal("ok", list);

        // There is no toggle to find any more. A selector that still matched one would mean the markup
        // kept the button while the tests moved on.
        var toggles = await session.Page.Locator("button.nav-toggle").CountAsync();

        Assert.Equal(0, toggles);
    }

    /// <summary>
    /// The links wrap rather than overflowing at the narrowest supported width. SC 1.4.10 Reflow, Level AA.
    /// </summary>
    /// <remarks>
    /// This is the assertion that catches the mistake the change invites: taking <c>display: none</c> off
    /// the collapsed class and stopping there leaves <c>.nav-links</c> a block <c>ul</c> below 48rem,
    /// which stacks the links vertically instead of wrapping them. That stack does not overflow, so it
    /// needs the row-count check beside the overflow one.
    /// </remarks>
    [BrowserFact]
    public async Task TheNavLinksWrapInsteadOfOverflowingOrStackingAtThreeTwenty()
    {
        await using var session = await gate.OpenAsync(320, 256);
        await session.GotoAsync("/");
        await session.GridAsync();

        var measured = await session.Page.EvaluateAsync<string[]>(
            @"() => {
                const ul = document.querySelector('#nav-links');
                const items = [...ul.querySelectorAll('li')];
                const rows = new Set(items.map(li => Math.round(li.getBoundingClientRect().top)));
                return [
                    String(ul.scrollWidth),
                    String(ul.clientWidth),
                    String(Math.round(ul.getBoundingClientRect().height)),
                    String(rows.size),
                    String(items.length),
                ];
            }");

        var (scrollWidth, clientWidth) = (int.Parse(measured[0]), int.Parse(measured[1]));
        var (height, rows, items) = (int.Parse(measured[2]), int.Parse(measured[3]), int.Parse(measured[4]));

        output.WriteLine(
            $"=== #nav-links: scrollWidth {scrollWidth}, clientWidth {clientWidth}, "
            + $"height {height}px, {items} links on {rows} row(s) ===");

        Assert.True(scrollWidth <= clientWidth,
            $"#nav-links overflows its own box at 320px: scrollWidth {scrollWidth} > clientWidth "
            + $"{clientWidth}. The links are wider than the viewport and the page scrolls sideways.");

        Assert.True(rows < items,
            $"All {items} nav links are on {rows} separate rows, which means each is on its own row -- "
            + "the links are stacking as block list items rather than wrapping. .nav-links needs "
            + "display: flex and flex-wrap: wrap at THIS width, not only inside the 48rem query.");
    }
}
