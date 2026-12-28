using MovieLibrary.Web.A11y.Harness;
using Xunit.Abstractions;

namespace MovieLibrary.Web.A11y;

/// <summary>
/// No two-dimensional scrolling, at the one viewport a criterion names and at four this project chose.
/// </summary>
/// <remarks>
/// <para>
/// <b>ONLY 320x256 IS NORMATIVE.</b> SC 1.4.10 Reflow, Level AA, asks for no scrolling in two dimensions
/// at <b>320 CSS px wide for vertically scrolling content</b> and <b>256 CSS px tall for horizontally
/// scrolling content</b> - two clauses, each naming one dimension, and the 256 is the one that gets
/// forgotten. 320x256 is the viewport the criterion's Understanding document derives from a 1280x1024
/// starting viewport at 400% zoom, which is why both numbers are tested together here: this app scrolls
/// vertically, so it is the 320 that binds, and the 256 is the height that zoom leaves to it. The other
/// four sizes below are a HOUSE RULE - "it must work on phones and tablets" - and a failure at 768x1024
/// must never be reported as a conformance failure. Each case says which it is, and so does the failure
/// message.
/// </para>
/// </remarks>
[Collection(BrowserCollection.Name)]
public class ReflowTests(BrowserGate gate, ITestOutputHelper output)
{
    /// <summary>The viewport a 1280x1024 starting viewport leaves at 400% zoom. See the class remarks.</summary>
    private const int NormativeWidth = 320;

    private const int NormativeHeight = 256;

    public static TheoryData<int, int, string> Viewports => new()
    {
        { NormativeWidth, NormativeHeight, "SC 1.4.10 Reflow, Level AA (1280x1024 at 400%)" },
        { 320, 812, "house rule: the narrowest phone in portrait" },
        { 375, 812, "house rule: a common phone in portrait" },
        { 768, 1024, "house rule: a tablet in portrait" },
        { 1280, 1024, "house rule: the unzoomed desktop baseline" },
    };

    [BrowserTheory]
    [MemberData(nameof(Viewports))]
    public async Task NoHorizontalScrollAtAnyOfTheseViewports(int width, int height, string why)
    {
        await using var session = await gate.OpenAsync(width, height);
        await session.GotoAsync("/");
        await session.GridAsync();

        // A pass over a page with no franchise line on it says nothing about that line, so the subject is
        // checked first. Visible ones only: an element with no box cannot overflow anything.
        var franchises = await session.Page.Locator(".tile-franchise:visible").CountAsync();
        output.WriteLine($"{width}x{height}: {franchises} franchise line(s) on the page");

        // Only OUR catalog is guaranteed to carry one. Under A11Y_BASE_URL the site under scan is someone
        // else's -- Catalog.WriteInto never runs there -- and the published site carries no franchise at all
        // until the owner types one, so demanding the subject there would report a missing FEATURE as a
        // regression. Just the subject check is skipped: the reflow assertions below are this test's purpose,
        // they do not depend on the subject, and skipping THOSE against a real site is the whole point of it.
        if (Gate.BaseUrl is null)
        {
            Assert.True(franchises > 0,
                $"No .tile-franchise is on screen at {width}x{height}, so this reflow check would not have "
                + "measured the franchise line at all. Catalog.Build sets the franchises; check that some "
                + "still file on the first page of the movies wall.");
        }
        else
        {
            output.WriteLine($"{Gate.BaseUrlVariable} is set, so the catalog is not ours: subject check skipped, reflow still measured.");
        }

        var widths = await session.Page.EvaluateAsync<int[]>(Scripts.DocumentWidths);
        var overflowing = await session.Page.EvaluateAsync<string[]>(Scripts.Overflowing);

        output.WriteLine($"{width}x{height} ({why}): scrollWidth {widths[0]}, clientWidth {widths[1]}, "
                         + $"{overflowing.Length} element(s) past the viewport");
        foreach (var element in overflowing) output.WriteLine("  " + element);

        Assert.True(widths[0] <= widths[1],
            $"The document scrolls horizontally at {width}x{height}: scrollWidth {widths[0]} against "
            + $"clientWidth {widths[1]}. This viewport is {why}.");

        // The document metric alone misses a child overflowing inside an overflow: hidden ancestor, which
        // the reader still cannot see. Both halves, with a 1 px tolerance for subpixel rounding.
        Assert.True(overflowing.Length == 0,
            $"{overflowing.Length} element(s) extend past the viewport at {width}x{height}, which is {why}: "
            + string.Join("; ", overflowing)
            + ". The document's own scrollWidth did not catch this, which means the overflow is inside an "
            + "ancestor that clips it - invisible to the usual check and just as unreadable.");
    }

    /// <summary>
    /// The grid falls to exactly two columns below 22.5rem, which is a density HOUSE RULE and not a
    /// criterion: one column is the canonical Reflow outcome and is fully conformant.
    /// </summary>
    /// <remarks>
    /// This is where PosterGrid's arithmetic gets checked for real, and the two columns it asserts are now
    /// the BASE rule's: auto-fill with minmax(7rem, 1fr) resolves to two tracks of 140px in a 288px grid at
    /// this width, because three would need 352px.
    /// <para>
    /// This remark used to say that auto-fill "would put a third cramped column on a narrow phone", which
    /// was the stated reason an explicit repeat(2, 1fr) took over below 22.5rem. MEASURED 2026-12-25, that
    /// was false: the base rule gives two columns at 361px unaided -- one pixel past the query, where none
    /// of it applies -- and a third track first fits at a 392px viewport. The declaration was removed and
    /// PosterGrid.razor.css carries the whole reading; the query remains and carries the narrow gutter.
    /// This test is what stops the removal from costing the density house rule, which is why it asserts a
    /// count rather than a declaration.
    /// </para>
    /// The DOM-level tests still cannot see any of these numbers, because none of them is in the markup.
    /// </remarks>
    [BrowserFact]
    public async Task TheGridFallsToTwoColumnsAtTheNarrowestWidth()
    {
        await using var session = await gate.OpenAsync(NormativeWidth, NormativeHeight);
        await session.GotoAsync("/");
        await session.GridAsync();

        var columns = await session.Page.EvaluateAsync<int>(Scripts.GridColumns);
        output.WriteLine($"grid columns at {NormativeWidth}px: {columns}");

        Assert.Equal(2, columns);
    }

    /// <summary>
    /// The scroll reserve under the fixed error bar resolves to the LARGER of 6rem and the bar's own cap, at
    /// every tested viewport height.
    /// </summary>
    /// <remarks>
    /// SC 2.4.11 Focus Not Obscured (Minimum), Level AA, new in WCAG 2.2. The bar is position: fixed at
    /// bottom: 0, so a control scrolled into view lands under it unless the scrollport reserves at least as
    /// much room as the bar can occupy. HEIGHT is the dimension that governs.
    /// <para>
    /// <b>A correction to how this gets described.</b> The 40dvh branch wins at EVERY viewport taller than
    /// 240px, not only at 256px: 40% of 256 is 102.4px against 6rem's 96px, and the gap only widens as the
    /// viewport grows. What is special about 256px is that it is the normative Reflow height, which is where
    /// the old flat 6rem was measured and found 6.4px short - so it is the viewport the fix was made for,
    /// not the only one where the two branches differ. app.css says this correctly; a summary of it did not.
    /// </para>
    /// </remarks>
    [BrowserTheory]
    [MemberData(nameof(Viewports))]
    public async Task TheScrollReserveNeverFallsBelowTheBarsOwnCap(int width, int height, string why)
    {
        await using var session = await gate.OpenAsync(width, height);
        await session.GotoAsync("/");
        await session.GridAsync();

        var reserve = await session.Page.EvaluateAsync<double[]>(Scripts.ScrollReserve);
        var (resolved, sixRem, barMax, viewport) = (reserve[0], reserve[1], reserve[2], reserve[3]);
        var expected = Math.Max(sixRem, barMax);

        output.WriteLine(
            $"{width}x{height} ({why}): scroll-padding-bottom {resolved}px = "
            + $"max(6rem {sixRem}px, --bar-max {barMax}px) over a {viewport}px viewport");

        Assert.True(Math.Abs(resolved - expected) < 0.5,
            $"html reserves {resolved}px at the bottom of the scrollport at {width}x{height}, but the error "
            + $"bar can occupy up to {barMax}px there (--bar-max is 40dvh) and the 6rem floor is {sixRem}px. "
            + "A reserve below the larger of the two leaves a control that was scrolled into view sitting "
            + "under the bar.");
    }

    /// <summary>
    /// The episode page at the normative viewport. The theory above drives "/" alone, and this page lays
    /// out nothing it covers: a two-column art grid that falls to one column below 48rem, an artwork frame
    /// capped at 15rem, and a prose paragraph in a min-width: 0 column. Only ONE of those three names a
    /// criterion in the stylesheet -- the content track's minmax(0, 1fr), whose paragraph cites SC 1.4.4 and
    /// SC 1.4.10 for a long word pushing the row past the viewport. The rem breakpoint states the reflow
    /// argument in words without naming a criterion, and the 15rem frame cap names none at all; an earlier
    /// version of this summary said all three cited both, by line, and the ranges had drifted as well. None
    /// of the three is
    /// measured anywhere today. Both addresses: the placeholder box and the still box are the same width
    /// but only one of them has an img in it, and only the furnished one renders the overview.
    /// </summary>
    public static TheoryData<string> EpisodeAddresses => new()
    {
        Site.EpisodeUrl,
        Site.FurnishedEpisodeUrl,
    };

    [BrowserTheory]
    [MemberData(nameof(EpisodeAddresses))]
    public async Task NoHorizontalScrollOnTheEpisodePageAtTheNormativeViewport(string address)
    {
        await using var session = await gate.OpenAsync(NormativeWidth, NormativeHeight);
        await session.GotoAsync(address);
        await session.SettledAsync();

        // The same two readings the theory above takes, and deliberately the same two: a second reflow
        // harness is how two pages come to disagree about what overflow means.
        var widths = await session.Page.EvaluateAsync<int[]>(Scripts.DocumentWidths);
        var overflowing = await session.Page.EvaluateAsync<string[]>(Scripts.Overflowing);

        output.WriteLine($"{address} at {NormativeWidth}x{NormativeHeight}: scrollWidth {widths[0]}, "
                         + $"clientWidth {widths[1]}, {overflowing.Length} element(s) past the viewport");
        foreach (var element in overflowing) output.WriteLine("  " + element);

        Assert.True(widths[0] <= widths[1],
            $"The episode page scrolls horizontally at {address}, {NormativeWidth}x{NormativeHeight}: "
            + $"scrollWidth {widths[0]} against clientWidth {widths[1]}. SC 1.4.10 Reflow, Level AA.");

        Assert.True(overflowing.Length == 0,
            $"{overflowing.Length} element(s) extend past the viewport at {address}: "
            + string.Join("; ", overflowing));
    }
}
