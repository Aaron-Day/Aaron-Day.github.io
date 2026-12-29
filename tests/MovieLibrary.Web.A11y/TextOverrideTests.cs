using Microsoft.Playwright;
using MovieLibrary.Web.A11y.Harness;
using Xunit.Abstractions;

namespace MovieLibrary.Web.A11y;

/// <summary>
/// What happens when the reader overrides the text - its spacing, and then its size.
/// </summary>
/// <remarks>
/// <para>
/// <b>SC 1.4.12 Text Spacing, Level AA</b> and <b>SC 1.4.4 Resize Text, Level AA</b>. Two criteria, one
/// method: force the override a reader's own stylesheet or browser setting would force, then look for
/// content that has gone. app.css carries the promise for the first - unitless <c>line-height: 1.5</c> on
/// both of its prose rules, so a spacing override cannot clip a line box - and nothing asserted it.
/// </para>
/// <para>
/// <b>1.4.4's pinch-zoom half is already covered and is not repeated here.</b> index.html's viewport meta
/// has no <c>maximum-scale</c> and no <c>user-scalable=no</c>, and axe's <c>meta-viewport</c> rule carries
/// the <c>wcag2aa</c> tag, so the scan's own tag list already fails a run that reintroduces either. What
/// was uncovered is the text-only half: a reader who doubles their browser's font size without zooming the
/// page.
/// </para>
/// <para>
/// <b>200% TEXT AT 320 CSS PX IS NOT A REQUIREMENT, and the figures that used to stand here no longer
/// hold.</b> They said the document scrolled horizontally at that pair - scrollWidth 372 against
/// clientWidth 320, a pager row needing 361px and every grid cell running 16.1px past its track - and they
/// were true when they were taken. Re-measured by the gate on 2026-12-28, over the published site: root
/// 32px, <b>scrollWidth 320 against clientWidth 320, nothing past the viewport</b>, the widest cell's
/// content 256.0px inside a 256.0px track and the pager row needing 256.0px against a 256.0px line box. The
/// wall's own layout work since closed it. The report below now prints all four numbers rather than the
/// document pair alone, because the document metric says only THAT the page is too wide and the two things
/// that could make it so - the pager row and the cells' own content - are fixed in different files.
/// </para>
/// <para>
/// <b>IT STAYS A REPORT, and that is not because it passes.</b> The pair is 1.4.10 Reflow's viewport
/// stacked on top of 1.4.4's text scale, about 800% effective zoom, and neither criterion asks for it:
/// Reflow's 320px is derived from 1280px at 400% at the DEFAULT text size, and 1.4.4 is about the author's
/// own presentation size doubled. Promoting a clean reading here to an assertion would gate a requirement
/// no criterion makes, and the next design that chose to spend width at this pair would read as a
/// conformance regression. So the theory below runs at the viewports where the requirement actually lands,
/// the reading at 320px is printed so nobody has to re-derive it, and 375px remains the narrowest width
/// this project measures clean.
/// </para>
/// </remarks>
[Collection(BrowserCollection.Name)]
public class TextOverrideTests(BrowserGate gate, ITestOutputHelper output)
{
    /// <summary>
    /// The override SC 1.4.12 names, verbatim: 1.5 times the font size for line height, 0.12em between
    /// letters, 0.16em between words, and 2em after a paragraph.
    /// </summary>
    internal const string TextSpacing =
        "* { line-height: 1.5 !important; letter-spacing: 0.12em !important; "
        + "word-spacing: 0.16em !important } p { margin-bottom: 2em !important }";

    /// <summary>200% of the 16px default root size, which is what SC 1.4.4 asks for.</summary>
    private const string DoubledText = "html { font-size: 32px }";

    /// <summary>
    /// Reflow's normative viewport, the narrowest phone and the desktop baseline. A spacing override adds no
    /// width of its own that a 320px layout cannot absorb, which is the claim under test, so the narrow
    /// sizes are the interesting ones here.
    /// </summary>
    public static TheoryData<int, int, string> SpacingViewports => new()
    {
        { 320, 256, "SC 1.4.10 Reflow's normative viewport (1280x1024 at 400%)" },
        { 320, 812, "the narrowest phone in portrait" },
        { 1280, 1024, "the unzoomed desktop baseline" },
    };

    /// <summary>
    /// Where 200% text is a requirement. 320px is deliberately absent and is reported separately; see the
    /// class remarks for why it is not a conformance viewport for this criterion.
    /// </summary>
    public static TheoryData<int, int, string> DoubledViewports => new()
    {
        { 375, 812, "a common phone in portrait, and the narrowest width measured clean" },
        { 768, 1024, "a tablet in portrait" },
        { 1280, 1024, "the unzoomed desktop baseline" },
    };

    [BrowserTheory]
    [MemberData(nameof(SpacingViewports))]
    public async Task TheTextSpacingOverrideLosesNoContent(int width, int height, string why)
    {
        await using var session = await gate.OpenAsync(width, height);
        await session.GotoAsync("/");
        await session.GridAsync();

        // The two prose rules as the browser resolved them, PRINTED and not asserted on, and the reason is
        // worth writing down. app.css declares line-height: 1.5 unitless on both, and at the default 16px
        // root that computes to 24px - which is exactly what `line-height: 24px` would compute to as well.
        // An assertion here could not tell the promise from its defect, so the unitless claim is asserted
        // in TextAtTwoHundredPercentLosesNoContent instead, where the root size has moved and the two
        // forms give different answers. This print is here because the numbers belong beside the override.
        foreach (var prose in new[] { ".catalog-state p", ".attribution p" })
        {
            var metrics = await session.Page.EvaluateAsync<string[]>(Scripts.TextMetrics, prose);
            output.WriteLine($"  {prose}: {metrics[0]} font {metrics[1]} line {metrics[2]} "
                             + $"letter {metrics[3]} word {metrics[4]}");

            Assert.DoesNotContain("no element matches", metrics[0]);
        }

        await session.Page.AddStyleTagAsync(new PageAddStyleTagOptions { Content = TextSpacing });
        await session.GridAsync();

        // THE OVERRIDE TOOK. A style tag that failed to apply would leave every assertion below measuring
        // the ordinary page and reporting a clean pass on a check that never ran.
        var overridden = await session.Page.EvaluateAsync<string[]>(Scripts.TextMetrics, ".catalog-state p");
        Assert.DoesNotContain("no element matches", overridden[0]);
        Assert.Equal(Pixels(overridden[1]) * 0.12, Pixels(overridden[3]), 1);
        Assert.Equal(Pixels(overridden[1]) * 0.16, Pixels(overridden[4]), 1);

        // SC 1.4.12's FOURTH LEG, which nothing read. The criterion names four overrides and this test
        // injects all four, but only letter-spacing and word-spacing were asserted to have taken -
        // line-height is asserted in the 1.4.4 test instead, for the reason given above - so
        // `p { margin-bottom: 2em !important }` could be defeated silently while this test still read as
        // covering the criterion's whole override. What defeats it is an author declaration with higher
        // specificity AND !important, which beats a reader's !important whatever the order the two arrive
        // in: `.catalog-state p { margin-bottom: 0 !important }` is enough, and it is the shape a sheet
        // tidying up its own paragraphs would take.
        Assert.True(Math.Abs(Pixels(overridden[5]) - Pixels(overridden[1]) * 2) <= 0.5,
            $"The paragraph-spacing override did not take at {width}x{height} ({why}): {overridden[0]} "
            + $"computes margin-bottom {overridden[5]} where `p {{ margin-bottom: 2em }}` on a "
            + $"{overridden[1]} font asks for {Pixels(overridden[1]) * 2}px. SC 1.4.12 Text Spacing, "
            + "Level AA names four overrides - line height, letter spacing, word spacing and paragraph "
            + "spacing - and a page may not prevent any of them. An author rule with higher specificity "
            + "and !important beats a reader's !important however the two are ordered, so the likely "
            + "cause is a declaration like `.catalog-state p { margin-bottom: 0 !important }`.");

        var widths = await session.Page.EvaluateAsync<int[]>(Scripts.DocumentWidths);
        var overflowing = await session.Page.EvaluateAsync<string[]>(Scripts.Overflowing);

        Assert.True(widths[0] <= widths[1],
            $"With the SC 1.4.12 text-spacing override applied at {width}x{height} ({why}) the document "
            + $"scrolls horizontally: scrollWidth {widths[0]} against clientWidth {widths[1]}. The spacing a "
            + "reader asks for has to fit in the layout the page already has.");

        Assert.True(overflowing.Length == 0,
            $"{overflowing.Length} element(s) extend past the viewport at {width}x{height} ({why}) once the "
            + "SC 1.4.12 text-spacing override is applied: " + string.Join("; ", overflowing)
            + ". The document's own scrollWidth did not catch this, so the overflow is inside an ancestor "
            + "that clips it - invisible to the usual check and just as unreadable.");

        await AssertNothingIsClippedAsync(session, $"{width}x{height} ({why})", "SC 1.4.12 Text Spacing");

        // Two controls that have to stay operable, named because they are the two the brief predicted would
        // break first. The nav links read min-height: var(--touch), which is an ABSOLUTE 44px and so does
        // not grow with the text; the skip link is position: fixed and cannot be reflowed out of the way.
        await AssertTheNavControlIsOperableAsync(session, width, height, "SC 1.4.12 Text Spacing");
        await AssertTheSkipLinkIsOperableAsync(session);
    }

    [BrowserTheory]
    [MemberData(nameof(DoubledViewports))]
    public async Task TextAtTwoHundredPercentLosesNoContent(int width, int height, string why)
    {
        await using var session = await gate.OpenAsync(width, height);
        await session.GotoAsync("/");
        await session.GridAsync();

        await session.Page.AddStyleTagAsync(new PageAddStyleTagOptions { Content = DoubledText });
        await session.GridAsync();

        // THE OVERRIDE TOOK, and this one is worth checking rather than assuming: a rule that lost to
        // anything the page sets on the root would have been ignored, and every assertion below would have
        // measured the ordinary page.
        var root = await session.Page.EvaluateAsync<string>(
            "() => getComputedStyle(document.documentElement).fontSize");
        Assert.Equal("32px", root);

        // THE UNITLESS LINE HEIGHT, where it can actually be seen. app.css declares line-height: 1.5 with
        // no unit on both of its prose rules, so a line box is font-size times 1.5 whatever the reader sets
        // the root to. Written as `line-height: 24px` it would compute to the same 24px at the default root
        // and to 24px here as well - two thirds of the 48px the text now needs - so this is the one place
        // the promise and its defect give different answers. It is the claim SC 1.4.12 rests on and the
        // claim this criterion exercises.
        foreach (var prose in new[] { ".catalog-state p", ".attribution p" })
        {
            var metrics = await session.Page.EvaluateAsync<string[]>(Scripts.TextMetrics, prose);
            output.WriteLine($"  {prose} at 200%: font {metrics[1]} line {metrics[2]}");

            Assert.DoesNotContain("no element matches", metrics[0]);
            Assert.Equal(Pixels(metrics[1]) * 1.5, Pixels(metrics[2]), 1);
        }

        var widths = await session.Page.EvaluateAsync<int[]>(Scripts.DocumentWidths);
        var overflowing = await session.Page.EvaluateAsync<string[]>(Scripts.Overflowing);

        output.WriteLine($"=== 200% text at {width}x{height} ({why}): root {root}, "
                         + $"scrollWidth {widths[0]}, clientWidth {widths[1]}, "
                         + $"{overflowing.Length} element(s) past the viewport");

        Assert.True(widths[0] <= widths[1],
            $"At 200% text ({root} root) and {width}x{height} ({why}) the document scrolls horizontally: "
            + $"scrollWidth {widths[0]} against clientWidth {widths[1]}. SC 1.4.4 Resize Text, Level AA. "
            + "The places this is most likely to come from are a control reading --touch, which is an "
            + "absolute 44px and does not grow, and the attribution logo's width: 10rem, which does.");

        Assert.True(overflowing.Length == 0,
            $"{overflowing.Length} element(s) extend past the viewport at 200% text and {width}x{height} "
            + $"({why}): " + string.Join("; ", overflowing.Take(6))
            + ". SC 1.4.4 Resize Text, Level AA.");

        await AssertNothingIsClippedAsync(session, $"200% text at {width}x{height}", "SC 1.4.4 Resize Text");
        await AssertTheNavControlIsOperableAsync(session, width, height, "SC 1.4.4 Resize Text");
    }

    /// <summary>
    /// A PRINT-ONLY measurement of 200% text at SC 1.4.10 Reflow's 320px width, which NO criterion requires
    /// and which this app does not survive.
    /// </summary>
    /// <remarks>
    /// <b>Nothing here may ever become a conformance assertion.</b> Stacking Reflow's viewport on 1.4.4's
    /// text scale is roughly 800% effective zoom: Reflow's 320px is derived from a 1280px viewport at 400%
    /// at the default text size, and SC 1.4.4 is about the author's own presentation size doubled. Asking
    /// for both at once is asking for something the standard does not. It is measured and printed because
    /// the number is useful - it says which parts give way first, and by how much - and because this task's
    /// brief asked for the combination, so the reason it is not gated belongs in the repository rather than
    /// only in a report.
    /// </remarks>
    [BrowserFact]
    public async Task ReportTwoHundredPercentTextAtReflowWidthWhichNoCriterionRequires()
    {
        await using var session = await gate.OpenAsync(320, 812);
        await session.GotoAsync("/");
        await session.GridAsync();

        await session.Page.AddStyleTagAsync(new PageAddStyleTagOptions { Content = DoubledText });
        await session.GridAsync();

        var root = await session.Page.EvaluateAsync<string>(
            "() => getComputedStyle(document.documentElement).fontSize");
        var widths = await session.Page.EvaluateAsync<int[]>(Scripts.DocumentWidths);
        var overflowing = await session.Page.EvaluateAsync<string[]>(Scripts.Overflowing);

        // Rule T1 for a report: the only thing asserted is that the measurement was really taken, because a
        // report printed off a page that never applied the override says nothing while reading as though it
        // said something.
        Assert.Equal("32px", root);
        Assert.Equal(Catalog.PageSize, await session.Page.Locator("ul.grid > li").CountAsync());

        output.WriteLine("=== 200% text at 320x812: NOT A CONFORMANCE VIEWPORT. SC 1.4.10 Reflow's 320px "
                         + "is 1280px at 400% at the DEFAULT text size, and SC 1.4.4 is that size doubled; "
                         + "both at once is neither criterion's requirement. ===");
        output.WriteLine($"  root {root}, scrollWidth {widths[0]}, clientWidth {widths[1]}, "
                         + $"{overflowing.Length} element(s) past the viewport");
        foreach (var element in overflowing.Distinct().Take(8)) output.WriteLine("  " + element);

        // THE PER-CELL HALF OF THE SAME READING, which the class remarks above cite a figure for and nothing
        // here used to take. The document metric says the page is wider than the viewport; it does not say
        // what made it so, and the two candidates - the pager row and the grid's own cells - are fixed in
        // different places. Printed as the widest of each.
        var parts = await session.Page.EvaluateAsync<double[]>(CellAndPagerWidths);

        output.WriteLine($"  widest grid cell content {parts[0]:F1}px in a {parts[1]:F1}px track "
                         + $"({parts[2]:F1}px past it); the pager row needs {parts[3]:F1}px against a "
                         + $"{parts[4]:F1}px line box");
    }

    /// <summary>
    /// What the grid's cells and the pager row need against what they are given, in a fixed order: the
    /// widest cell's content, its track, how far it reaches past it, the pager's own scroll width and the
    /// width the pager is given.
    /// </summary>
    /// <remarks>
    /// <b>Measured off the cell's CONTENT and not off the cell.</b> A grid track is as wide as the grid
    /// gives it whatever is inside it, so <c>getBoundingClientRect</c> on the list item reports the track in
    /// both cases and a comparison of the two would always be zero. What reaches out is the content, so the
    /// reading is the furthest right edge among the cell's descendants against the cell's own.
    /// </remarks>
    private const string CellAndPagerWidths = """
        () => {
          let content = 0, track = 0, over = -1e9;
          for (const li of document.querySelectorAll("ul.grid > li")) {
            const cell = li.getBoundingClientRect();
            const right = Math.max(cell.right,
              ...[...li.querySelectorAll("*")].map(e => e.getBoundingClientRect().right));
            if (right - cell.right > over) {
              over = right - cell.right;
              content = right - cell.left;
              track = cell.width;
            }
          }
          const pager = document.querySelector("nav.pager");
          return [content, track, over, pager ? pager.scrollWidth : -1, pager ? pager.clientWidth : -1];
        }
        """;

    /// <summary>
    /// No visible element holds more content than its own clipped box shows - and the inventory of boxes
    /// that clip at all is printed beside it.
    /// </summary>
    /// <remarks>
    /// <b>Rule T1, and this is the honest part.</b> The clipping scan exempts the visually-hidden pattern,
    /// whose elements are all clipped by design. What survives the exemption today is images and inline
    /// <c>svg</c> icons, and none of them can lose text: their <c>overflow: clip</c> or <c>hidden</c> is the
    /// UA default for the element. So this assertion currently has <b>no text-bearing subject</b>,
    /// and saying so is the point of printing the count: the day a paragraph or a title gains
    /// <c>overflow: hidden</c> - which <c>PosterTile.razor.css</c> records as the single most likely
    /// regression in that file - it becomes a real check, and until then it is a guard rather than
    /// coverage. The guard has been seen to work: giving <c>.tile-title</c> a fixed height and
    /// <c>overflow: hidden</c> makes it report sixty clipped titles.
    /// </remarks>
    private async Task AssertNothingIsClippedAsync(PageSession session, string where, string criterion)
    {
        var containers = await session.Page.EvaluateAsync<string[]>(Scripts.ClippingContainers);
        var clipped = await session.Page.EvaluateAsync<string[]>(Scripts.ClippedContent);

        output.WriteLine($"  clipping boxes at {where}, visually-hidden aside: {containers.Length}");
        foreach (var container in containers.Distinct().Take(6)) output.WriteLine("    " + container);

        Assert.True(clipped.Length == 0,
            $"{clipped.Length} element(s) clip their own content at {where}: "
            + string.Join("; ", clipped.Distinct().Take(6)) + ". " + criterion
            + ", Level AA: text a reader asked to space out or enlarge must not be cut off. There were "
            + $"{containers.Length} clipping box(es) in this state.");
    }

    /// <summary>
    /// Every nav link is where a pointer can reach it, at every width.
    /// </summary>
    /// <remarks>
    /// Each link is asserted to EXIST first, by the absence of the "(no element matches ...)" answer,
    /// because a hit test against a selector that stopped matching is a pass that means nothing. Each link
    /// is tested and not the list around them: a wrapped list can have a reachable centre and an
    /// unreachable link.
    /// <para>
    /// <b>There is ONE assertion on the answer, and there used to be two.</b> An
    /// <c>Assert.Equal("ok", operable)</c> stood in front of the message below, so the message could never
    /// be shown: with the nav control <c>display: none</c> the
    /// failure read <c>Expected: ok / Actual: display: none</c> and named neither the criterion, nor the
    /// viewport, nor which control. Exactly the inverse of this task's other recorded trap, where a guard
    /// placed in front of an assertion masked it: here the thing in front was not a guard at all, only a
    /// worse copy of the same check.
    /// </para>
    /// </remarks>
    private async Task AssertTheNavControlIsOperableAsync(
        PageSession session, int width, int height, string criterion)
    {
        foreach (var href in new[] { "movies", "tv", "games", "lists" })
        {
            var operable = await session.Page.EvaluateAsync<string>(
                Scripts.HitTestableCentre, $"ul#nav-links a[href=\"{href}\"]");

            Assert.DoesNotContain("no element matches", operable);
            output.WriteLine($"  nav at {width}x{height}: {href} {operable}");

            Assert.True(operable == "ok",
                $"The nav link to \"{href}\" is not reachable where it is drawn at {width}x{height}, with "
                + $"the {criterion} override applied: {operable}. {criterion}, Level AA.");
        }
    }
    /// <summary>
    /// The skip link, focused, is where a pointer can reach it - and does not clip its own label.
    /// </summary>
    /// <remarks>
    /// It has to be focused first: <c>.visually-hidden-focusable</c> leaves it a 1x1 box until then, and a
    /// hit test on a 1x1 box measures nothing. Focus is walked out of the document and back in for the
    /// reason <c>FocusTests</c> records - on arrival focus is already on the h1 inside main, so a forward
    /// Tab from there never reaches the link.
    /// <para>
    /// <b>This is also the only place in the suite where the narrowed clipping carve-out has a subject.</b>
    /// <c>Scripts.ClipHelpers</c> exempts <c>.visually-hidden-focusable</c> only while it is
    /// unfocused - app.css's rule is
    /// <c>.visually-hidden-focusable:not(:focus):not(:focus-within)</c> - because focused, this link is an
    /// ordinary full-size visible control. The exemption used to be unconditional, which made the one
    /// control that becomes visible out of that pattern the one control that could never be reported as
    /// clipping its own text. Focus is already here, so the scan costs one evaluate.
    /// </para>
    /// </remarks>
    /// </remarks>
    private async Task AssertTheSkipLinkIsOperableAsync(PageSession session)
    {
        for (var press = 0; press < 40; press++)
        {
            if (await session.Page.EvaluateAsync<bool>(
                    "() => !document.activeElement || document.activeElement === document.body"
                    + " || document.activeElement === document.documentElement")) break;

            await session.Page.Keyboard.PressAsync("Shift+Tab");
        }

        await session.Page.Keyboard.PressAsync("Tab");

        var focused = await session.FocusedDescriptionAsync();
        Assert.Contains("skip-link", focused);

        var hit = await session.Page.EvaluateAsync<string>(Scripts.HitTestableCentre, "a.skip-link");
        output.WriteLine($"  skip link, focused: {hit} ({focused})");

        Assert.Equal("ok", hit);

        // THE NARROWED CARVE-OUT'S LIVE SUBJECT, and the state nothing else in the suite reaches. With the
        // link focused it is no longer exempt, so a clip on it is reportable for the first time - and this
        // runs with the SC 1.4.12 override applied, which is when a fixed-size control is likeliest to cut
        // its label off.
        var clipped = await session.Page.EvaluateAsync<string[]>(Scripts.ClippedContent);

        Assert.True(clipped.Length == 0,
            $"{clipped.Length} element(s) clip their own content while the skip link holds focus: "
            + string.Join("; ", clipped.Distinct().Take(6))
            + ". SC 1.4.12 Text Spacing, Level AA: text a reader asked to space out must not be cut off. "
            + "The skip link is the one control that leaves the visually-hidden pattern to become a "
            + "full-size visible box, so it is the one whose own label a clip would hide - and it is "
            + "exempt from this scan at every other moment, by design.");
    }

    /// <summary>A CSS px length as a number. "normal" is not a length and must never read as zero.</summary>
    private static double Pixels(string length)
    {
        Assert.EndsWith("px", length);
        return double.Parse(length[..^2], System.Globalization.CultureInfo.InvariantCulture);
    }
}
