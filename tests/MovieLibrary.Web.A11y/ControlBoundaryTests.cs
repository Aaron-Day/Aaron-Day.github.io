using MovieLibrary.Web.A11y.Harness;
using Xunit.Abstractions;

namespace MovieLibrary.Web.A11y;

/// <summary>
/// No control the page actually renders draws its boundary in the decoration-only token.
/// </summary>
/// <remarks>
/// <para>
/// <b>SC 1.4.11 Non-text Contrast, Level AA</b> - and the reason it is here rather than in the axe scan
/// is that <b>axe has no non-text-contrast rule at all</b>, at any tag. Nothing in the axe run can see
/// this, now or when the rule list grows. app.css states the measurement it rests on: <c>--line</c>
/// (#262b38) is <b>1.37:1</b> against <c>--bg</c> and fails, so it is reserved for decoration, and
/// <c>--line-strong</c> (#657084) is <b>3.89:1</b> and is what a control's own boundary uses.
/// </para>
/// <para>
/// <b>What this adds to the source scan.</b>
/// <c>StyleContractTests.NoControlsBoundaryIsDrawnInTheDecorationOnlyToken</c> greps the stylesheets, and
/// its own remarks name what reading a selector cannot see: <c>.try-again</c>, <c>.clear-filters</c> and
/// <c>#blazor-error-ui .dismiss</c> are buttons selected by class, so no scan for a control's element
/// name reaches a rule written under one of those - and the one real regression this project had was exactly
/// that shape, the Try again
/// button dropped to <c>--line</c> while it carried <c>aria-disabled</c> and
/// <c>background: transparent</c>, which left it with no boundary a low-vision reader could find for the
/// whole of a retry. Reading the rendered page does not care how a control was selected. It also sees
/// through an inline style, which is in no stylesheet at all.
/// </para>
/// <para>
/// <b>The token color is read off the page, not retyped.</b> <see cref="Scripts.DecorationBorderedControls"/>
/// gives a hidden probe <c>color: var(--line)</c> and compares against its computed color, so retuning
/// the token moves this check with it rather than leaving a stale hex here. The hex figures in these
/// remarks are quoted from app.css's own header, which is where the contrast ratios are recorded.
/// </para>
/// <para>
/// <b>And the probe is asserted to have RESOLVED, because without that both halves of this gate fail
/// open on a token rename.</b> Rename <c>--line</c> to <c>--edge</c> through the stylesheets and point a
/// control's border at the renamed token: <c>color: var(--line)</c> becomes invalid at computed-value
/// time, the inherited <c>color</c> declaration is dropped, the probe silently becomes the body text
/// color, and the bad-list comes back empty over a page carrying the exact 1.37:1 regression. That was
/// measured, not reasoned about. The source half in <c>StyleContractTests</c> misses the same rename for
/// a different reason - its predicate matches the literal string <c>var(--line)</c> - and carries a live
/// positive witness for it.
/// </para>
/// </remarks>
[Collection(BrowserCollection.Name)]
public class ControlBoundaryTests(BrowserGate gate, ITestOutputHelper output)
{
    /// <summary>
    /// The two widths that lay the nav out differently, each over the loaded and the failed catalog.
    /// </summary>
    /// <remarks>
    /// Below 48rem the nav's links wrap onto a row under the brand; at or above it they sit beside it. The
    /// active link's underline is a border, so it is a subject in all four cases. The failed catalog is what
    /// renders <c>.try-again</c>. Of the three controls selected by class, where the source scan cannot see
    /// an override, <c>.try-again</c> and <c>#blazor-error-ui .dismiss</c> are subjects here.
    /// <c>.clear-filters</c> is not, because it renders only when filters leave a wall with nothing to show
    /// and no case in this theory applies one --
    /// <see cref="TheClearFiltersButtonOnAWallFilteredEmptyDrawsItsBoundaryInTheContrastingToken"/> is the
    /// case that renders it, and until that test existed the third class-selected control had no browser
    /// check at all.
    /// </remarks>
    public static TheoryData<int, bool> Cases => new()
    {
        { 320, false },
        { 320, true },
        { 1280, false },
        { 1280, true },
    };

    [BrowserTheory]
    [MemberData(nameof(Cases))]
    public async Task NoRenderedControlDrawsItsBoundaryInTheDecorationOnlyToken(int width, bool failed)
    {
        await using var session = await gate.OpenAsync(width, 812);

        if (failed)
            await session.FailTheCatalogAsync();

        await session.GotoAsync("/");

        if (failed)
            await session.StateSentenceAsync(PageSession.CouldNotLoad);
        else
            await session.GridAsync();

        // The error bar is revealed so that #blazor-error-ui .dismiss is a subject: it is one of the two
        // class-selected controls, and on a page that works nothing reveals the bar by itself. This writes
        // the same inline display the Blazor runtime writes; ObscuredFocusTests' remarks set out why that
        // is a simulation and why it is the honest one available here.
        Assert.True(await session.Page.EvaluateAsync<bool>(Scripts.RevealErrorBar));
        await session.Page.Locator("#blazor-error-ui .dismiss").WaitForAsync();

        await session.Page.Locator("ul#nav-links a").First.WaitForAsync();

        var bordered = await session.Page.EvaluateAsync<string[]>(Scripts.BorderedControls);

        output.WriteLine($"=== bordered controls at {width}x812, catalog "
                         + $"{(failed ? "failed" : "loaded")}: {bordered.Length} ===");
        foreach (var control in bordered.OrderBy(c => c, StringComparer.Ordinal))
            output.WriteLine("  " + control);

        // THE SUBJECTS, before anything is said about them, and rule T1's floor. The assertion below
        // returns only the WRONG controls, so an empty answer reads identically whether every boundary is
        // right or no control has a boundary at all. These name what must be there rather than counting:
        // a count survives one subject being swapped for another, and a vanished subject is the failure
        // this project keeps finding.
        Assert.Contains(bordered, c => c.StartsWith("button.dismiss", StringComparison.Ordinal));

        if (failed)
            Assert.Contains(bordered, c => c.Contains(".try-again", StringComparison.Ordinal));

        Assert.Contains(bordered, c => c.StartsWith("a.active", StringComparison.Ordinal));

        Assert.True(bordered.Length >= (failed ? 3 : 9),
            $"Only {bordered.Length} visible control(s) paint a border at {width}x812 with the catalog "
            + $"{(failed ? "failed" : "loaded")}. The loaded page has the active nav link, the search box, the "
            + "sort menu, the size picker, four pager buttons across its two pagers and Dismiss, and the failed "
            + "page has the active nav link, Try again and Dismiss -- no wall there, so no panel, pager or "
            + "picker. Fewer means either the enumeration broke or "
            + "a control lost its border - and for .try-again, which sets "
            + "background: transparent, the border IS the control, so losing it is an SC 1.4.11 failure in "
            + "its own right rather than a broken test. Found: " + string.Join("; ", bordered));

        var boundary = await session.Page.EvaluateAsync<Boundary>(Scripts.DecorationBorderedControls);

        output.WriteLine($"  var(--line) resolves to {boundary.Decoration}; "
                         + $"body text is {boundary.Inherited}");

        // THE PROBE RESOLVED THE TOKEN, before a word is said about what it found - and this is the
        // assertion that stops the whole gate failing open. MEASURED: rename --line to --edge through the
        // stylesheets, a behavior-preserving refactor, and point .try-again's border at the renamed token.
        // `color: var(--line)` is then invalid at computed-value time; color is inherited, so the
        // declaration is dropped and the probe comes back as the color it inherits from body - the body
        // TEXT color, which no border here uses. The bad-list below misses every border, returns empty,
        // and the exact 1.37:1 regression this file exists to catch reads as a clean page. The source half
        // fails open the same way and on the same rename, which is why StyleContractTests now carries a
        // live positive witness beside its scan.
        //
        // It cannot mask the regression it guards: a border dropped to var(--line) leaves the token
        // defined, so the probe still resolves and the assertion below is the one that fires.
        Assert.True(boundary.Decoration != boundary.Inherited,
            $"The probe given `color: var(--line)` resolved to {boundary.Decoration}, which is the color "
            + "it inherits from <body> - so var(--line) did not resolve at all and this check has measured "
            + "nothing. An unresolved custom property in an inherited property is DROPPED, not defaulted, "
            + "so the probe silently becomes the body text color, which no border in this project uses, "
            + "and every comparison below misses. The likeliest cause is that the token has been renamed: "
            + "find its new name and change it here and in StyleContractTests' witness together. Until "
            + "then the SC 1.4.11 Non-text Contrast (Level AA) gate is not running.");

        Assert.True(boundary.Bad.Length == 0,
            $"At {width}x812 with the catalog {(failed ? "failed" : "loaded")}, "
            + $"{boundary.Bad.Length} rendered control(s) draw a border in var(--line): "
            + string.Join("; ", boundary.Bad)
            + ". app.css measures that token at 1.37:1 against --bg and records it as FAILING SC 1.4.11 "
            + "Non-text Contrast (Level AA); --line-strong is the 3.89:1 token reserved for a control's own "
            + "boundary. axe has no non-text-contrast rule, so nothing else in this repository catches it. "
            + "This has happened once already, to the Try again button, whose transparent background makes "
            + "its border the only thing there is to find.");
    }

    /// <summary>
    /// <b>THE THIRD CONTROL SELECTED BY CLASS, on the one state that renders it.</b> A wall filtered to
    /// nothing draws "Clear all filters" and nothing else of the grid, and this is the only place in either
    /// suite that reads its boundary off a browser.
    /// </summary>
    /// <remarks>
    /// <para>
    /// <b>Carried open since the walls' own plan merged, and it was carried for a reason.</b> The theory
    /// above loads a bare address, where no filter is in force and the button is not in the DOM, so
    /// <c>.clear-filters</c> was named in the source scan's own list of controls a selector scan cannot
    /// reach while being reached by nothing. It matters for the reason <c>.try-again</c> matters: both take
    /// their look from the base <c>button</c> rule rather than declaring one, so a rule written under either
    /// class can move the border without any scan for a control's ELEMENT name noticing.
    /// </para>
    /// <para>
    /// <b>The games wall, because that is where this branch's risk is and the rule is global anyway.</b>
    /// <c>.clear-filters</c>'s only declaration is <c>flex: 0 0 auto</c> in app.css; the boundary comes from
    /// the base button rule in the same file, so either wall would exercise the same cascade. This wall
    /// offers neither the favourites facet nor the lists facet, so a search that matches nothing is how its
    /// empty state is reached, and the address does it without pressing anything.
    /// </para>
    /// <para>
    /// The axe scan beside it is the other thing this state is the only place to get: a wall whose whole
    /// grid, pager and picker are gone, leaving a focused paragraph and one button under a full panel.
    /// </para>
    /// </remarks>
    [BrowserFact]
    public async Task TheClearFiltersButtonOnAWallFilteredEmptyDrawsItsBoundaryInTheContrastingToken()
    {
        await using var session = await gate.OpenAsync(1280, 812);

        await session.GotoAsync("/games?q=zzzzzzzzzz");
        await session.Page.Locator(".no-match p").WaitForAsync();

        // THE SUBJECT, before anything is said about it. The whole point of this test is that the control is
        // ON SCREEN, and the bad-list below returns only the WRONG controls -- so a state that rendered no
        // button at all would read exactly like a state whose button is right.
        Assert.Equal(1, await session.Page.Locator("button.clear-filters").CountAsync());
        Assert.Equal(0, await session.Page.Locator("ul.grid").CountAsync());

        var bordered = await session.Page.EvaluateAsync<string[]>(Scripts.BorderedControls);

        output.WriteLine($"=== bordered controls on a games wall filtered empty: {bordered.Length} ===");
        foreach (var control in bordered.OrderBy(c => c, StringComparer.Ordinal))
            output.WriteLine("  " + control);

        Assert.Contains(bordered, c => c.Contains(".clear-filters", StringComparison.Ordinal));

        var boundary = await session.Page.EvaluateAsync<Boundary>(Scripts.DecorationBorderedControls);

        output.WriteLine($"  var(--line) resolves to {boundary.Decoration}; "
                         + $"body text is {boundary.Inherited}");

        // The probe resolved the token, before a word is said about what it found. The theory above records
        // in full why this assertion is what stops the whole gate failing open on a token rename.
        Assert.True(boundary.Decoration != boundary.Inherited,
            $"The probe given `color: var(--line)` resolved to {boundary.Decoration}, which is the color it "
            + "inherits from <body>, so var(--line) did not resolve and this check has measured nothing. See "
            + "NoRenderedControlDrawsItsBoundaryInTheDecorationOnlyToken for the whole reading.");

        Assert.True(boundary.Bad.Length == 0,
            $"{boundary.Bad.Length} rendered control(s) on a wall filtered empty draw a border in "
            + "var(--line): " + string.Join("; ", boundary.Bad)
            + ". app.css measures that token at 1.37:1 against --bg and records it as FAILING SC 1.4.11 "
            + "Non-text Contrast (Level AA); --line-strong is the 3.89:1 token reserved for a control's own "
            + "boundary. axe has no non-text-contrast rule, so nothing else in this repository catches it.");

        var scan = await AxeScan.OfAsync(session.Page, "the games wall, filtered to nothing", output);
        scan.MustBeClean(["skip-link", "listitem", "label", "summary-name", "select-name", "button-name"]);
    }

    /// <summary>
    /// What <see cref="Scripts.DecorationBorderedControls"/> returns: the decoration token's resolved
    /// color, the color an unresolved token would silently fall back to, and the controls drawn in it.
    /// </summary>
    /// <remarks>
    /// A class with settable properties rather than a record, for the reason
    /// <c>ObscuredFocusTests.Stop</c> gives: Playwright's .NET binding constructs the type with no
    /// arguments and fills it by property, and rejects a record outright.
    /// </remarks>
    public sealed class Boundary
    {
        public string Decoration { get; set; } = string.Empty;

        public string Inherited { get; set; } = string.Empty;

        public string[] Bad { get; set; } = [];
    }
}
