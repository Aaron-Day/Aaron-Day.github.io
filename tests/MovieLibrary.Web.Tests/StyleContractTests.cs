using System.Text.RegularExpressions;

namespace MovieLibrary.Web.Tests;

/// <summary>
/// The token set and the removed light-theme leftovers, as text. Later tasks consume the tokens by name, so a
/// rename or a dropped token breaks them silently: an undefined var() is just an invalid declaration.
/// </summary>
public class StyleContractTests
{
    private static readonly string AppCss = WebRoot.Read("wwwroot", "css", "app.css");

    private static string Root()
    {
        // The block that carries the tokens, not the first :root. There are three: the one that closes the base
        // section (:root { scroll-behavior } inside a prefers-reduced-motion query), this one, and the
        // dual-screen --seam block inside a horizontal-viewport-segments query. Only this one declares --bg.
        var m = Regex.Match(AppCss, @":root\s*\{(?<body>[^}]*--bg\s*:[^}]*)\}");
        Assert.True(m.Success, "app.css has no :root block that declares --bg");
        return m.Groups["body"].Value;
    }

    [Theory]
    [InlineData("--bg", "#0b0d12")]
    [InlineData("--panel", "#13161e")]
    [InlineData("--panel2", "#1a1e28")]
    [InlineData("--line", "#262b38")]
    [InlineData("--line-strong", "#657084")]
    [InlineData("--txt", "#e8eaf0")]
    [InlineData("--dim", "#8c93a6")]
    [InlineData("--accent", "#f5c518")]
    [InlineData("--accent2", "#4da3ff")]
    [InlineData("--touch", "44px")]
    // Two rules consume --bar-max by name -- #blazor-error-ui's max-height and html's
    // scroll-padding-bottom -- so it is pinned by name here with the rest of the set. The D2 test below
    // asserts the same value, but as part of a shape; this one is about the token existing under its name,
    // which is the thing that fails silently, because an undefined var() is just an invalid declaration.
    [InlineData("--bar-max", "40dvh")]
    public void TheTokenIsDefinedOnRootWithItsMeasuredValue(string name, string value)
    {
        Assert.Matches($@"{Regex.Escape(name)}\s*:\s*{Regex.Escape(value)}\s*;", Root());
    }

    [Fact]
    public void TheThemeIsDeclaredDarkAndAppliedToTheBody()
    {
        Assert.Matches(@"color-scheme\s*:\s*dark\s*;", Root());
        Assert.Matches(@"body\s*\{\s*background\s*:\s*var\(--bg\)\s*;\s*color\s*:\s*var\(--txt\)\s*;\s*\}", AppCss);
    }

    [Fact]
    public void TheFocusRingIsOneGlobalRuleOnTheAccentToken()
    {
        // Anchored to the start of a line so that only the bare global rule satisfies it: `.thing:focus-visible`
        // and `button:focus:not(:focus-visible)` both contain the pseudo-class and neither begins a line with it.
        Assert.Matches(@"(?m)^:focus-visible\s*\{[^}]*outline\s*:\s*3px solid var\(--accent\)", AppCss);
        Assert.DoesNotContain("#258cfb", AppCss);

        // ONE. The match above proves a line-anchored rule exists, not that it is the only one, so a second
        // global rule later in the file would satisfy it while deciding the ring itself. Counted over rules
        // with comments removed, in any selector list, so `a, :focus-visible {` counts too.
        //
        // A GLOBAL selector here is one carrying :focus-visible with no class, id or attribute to narrow it:
        // the bare form, but also `*:focus-visible`, `:root :focus-visible`, `:is(:focus-visible)` and
        // `html:focus-visible`. Those are the shapes that tie the ring at (0,1,0) or outrank it, so a reset
        // written as any of them decides the ring and an equality test on the bare spelling alone would miss
        // every one. `.thing:focus-visible` and `[type=x]:focus-visible` are NOT counted: they are qualified,
        // they outrank the ring by design, and the two that exist set only outline-offset. `:not(...)` is
        // stripped first, because `button:focus:not(:focus-visible)` names the pseudo-class to EXCLUDE it and
        // is the inverse of a ring rule, not another one.
        var css = WithoutComments(AppCss);
        var globalRings = Regex.Matches(css, @"(?<sel>[^{}]+)\{")
            .SelectMany(m => m.Groups["sel"].Value.Split(','))
            .Select(sel => Regex.Replace(Regex.Replace(sel, @"\s+", ""), @":not\([^)]*\)", ""))
            .Where(sel => sel.Contains(":focus-visible", StringComparison.Ordinal)
                          && !sel.Contains('.') && !sel.Contains('#') && !sel.Contains('['))
            .ToList();

        Assert.True(globalRings.Count == 1,
            $"app.css carries {globalRings.Count} global :focus-visible selector(s), and the ring is supposed "
            + "to be the only one: " + string.Join(" | ", globalRings)
            + ". A second global rule decides this app's one focus indicator between them on source order.");
        Assert.Equal(":focus-visible", globalRings[0]);

        // WHERE. The ring is (0,1,0) and so is `[type=search] { outline-offset: -2px }` in the base section, so
        // the ring wins that property only by coming later. The live subjects are the two search inputs, named
        // here so that a rename away from type="search" fails and not just passes over nothing.
        Assert.Contains("type=\"search\"", WebRoot.Read("Components", "FacetPanel.razor"), StringComparison.Ordinal);
        Assert.Contains("type=\"search\"",
            WebRoot.ReadSibling("MovieLibrary.Web.Editor", "Components", "Worklist.razor"), StringComparison.Ordinal);

        var compact = Regex.Replace(css, @"\s+", "");
        var search = compact.IndexOf("[type=search]{-webkit-appearance:textfield;outline-offset:-2px;}", StringComparison.Ordinal);
        var ring = compact.IndexOf("}:focus-visible{", StringComparison.Ordinal);
        Assert.True(search >= 0, "the base section's [type=search] rule was not found, so the order below would mean nothing");
        Assert.True(ring >= 0, "the global :focus-visible rule was not found");
        Assert.True(ring > search,
            "The focus ring and the base [type=search] rule are both (0,1,0), and the ring wins outline-offset "
            + "only because it comes later in the file. Moved above it, a focused search input draws its ring 2px "
            + "inward instead of 2px outward, with nothing in the cascade to say why.");
    }

    [Theory]
    [InlineData("#0071c1")]       // link blue, 3.82:1 on --bg
    [InlineData("#52585e")]       // attribution gray, 2.70:1 on --bg
    [InlineData("#c02d76")]       // code pink, 3.59:1 on --bg
    [InlineData("lightyellow")]   // the stock error bar
    [InlineData("scroll-padding-top")]
    public void TheLightThemeLeftoverIsGone(string leftover)
    {
        Assert.DoesNotContain(leftover, AppCss);
    }

    [Fact]
    public void TheDismissButtonIsNoLongerPositionedOverTheText()
    {
        // The stock position:absolute overlapped the message and the Reload link at 320px.
        Assert.Matches(@"\.dismiss\s*\{[^}]*margin-left\s*:\s*auto", AppCss);
        Assert.DoesNotMatch(@"\.dismiss\s*\{[^}]*position\s*:\s*absolute", AppCss);
    }

    [Fact]
    public void LinksAndTheAttributionUseTheTokens()
    {
        Assert.Matches(@"(?m)^a\s*\{\s*color\s*:\s*var\(--accent2\)", AppCss);
        // Up to the rule's closing brace at column 0: its comments mention braces, so [^}]* would stop early.
        Assert.Matches(@"(?s)\.attribution p\s*\{.*?color\s*:\s*var\(--txt\).*?
\}", AppCss);
    }

    /// <summary>
    /// app.css owns <c>.visually-hidden</c>: the skip link and every screen-reader-only label name it, and it is
    /// the rule's shape that keeps the text readable by assistive technology while it is off the screen.
    /// </summary>
    /// <remarks>
    /// This reads the file as text so that the selector list and the declarations are pinned exactly; the
    /// browser gate then measures what the page does with them.
    /// <para>
    /// Both rules are pinned whole: the selector list of each, item by item, and the declarations of each, with
    /// whitespace removed first so <c>display:none</c> and <c>display: none</c> are the same string. The
    /// focusable half of each selector is compared in full, because a regex that stops at the first brace
    /// swallows the rest of the list: dropping <c>:not(:focus-within)</c>, or the whole <c>:not(:focus)</c>
    /// term, left an earlier version of this test green. Without <c>:not(:focus)</c> in the second rule the
    /// skip link keeps <c>position: absolute !important</c> while focused, and the reveal that
    /// <c>.skip-link:focus</c> provides is lost.
    /// </para>
    /// <para>
    /// An unexpected extra declaration FAILS. The reason this rule exists is that it is byte-for-byte what
    /// Bootstrap shipped, taken over so that deleting Bootstrap changed nothing; a ninth declaration is a
    /// departure from that and should be made on purpose, by editing this test.
    /// </para>
    /// </remarks>
    [Fact]
    public void AppCssOwnsTheVisuallyHiddenRuleAndItsShapeIsIntact()
    {
        var rules = VisuallyHiddenRules();
        Assert.Equal(2, rules.Count);

        // Each of these takes the text out of the accessibility tree, or stops this being a clip.
        foreach (var rule in rules)
            foreach (var banned in new[] { "display:none", "visibility:hidden", "opacity:0", "clip-path", "content-visibility", "font-size:0" })
                Assert.DoesNotContain(banned, string.Concat(rule.Declarations));

        // The clip itself: width, height, padding, margin, overflow, clip, white-space and border, all !important.
        Assert.Equal(
            [".visually-hidden", ".visually-hidden-focusable:not(:focus):not(:focus-within)"],
            rules[0].Selectors);
        Assert.Equal(
            [
                "width:1px!important", "height:1px!important", "padding:0!important", "margin:-1px!important",
                "overflow:hidden!important", "clip:rect(0,0,0,0)!important", "white-space:nowrap!important",
                "border:0!important",
            ],
            rules[0].Declarations);

        // The absolute positioning is a separate rule with the :not(caption) carve-out; without it the 1px box
        // stays in flow.
        Assert.Equal(
            [".visually-hidden:not(caption)", ".visually-hidden-focusable:not(:focus):not(:focus-within):not(caption)"],
            rules[1].Selectors);
        Assert.Equal(["position:absolute!important"], rules[1].Declarations);
    }

    /// <remarks>
    /// The other half of the contract. app.css hides the skip link through the class, so the class has to be on
    /// the element: delete it from the markup and the link is a permanent visible bar on every page, and no
    /// other test notices (ShellTests asserts only skip-link, the href and the text; the browser gate's
    /// <c>Exempt</c> simply stops applying). The class is read out of MainLayout.razor and then required to
    /// appear in a selector of the rule above, so renaming it on either side alone fails here.
    /// </remarks>
    [Fact]
    public void TheSkipLinkCarriesTheClassTheVisuallyHiddenRuleHidesItBy()
    {
        var layout = WebRoot.Read("Layout", "MainLayout.razor");
        // Found by its href and the class read out of that tag, so the order of the two attributes is free.
        var tag = Regex.Match(layout, @"<a\b[^>]*\bhref=""#main-content""[^>]*>");
        Assert.True(tag.Success, "MainLayout.razor has no <a> with href=\"#main-content\", which is the skip link");
        var link = Regex.Match(tag.Value, @"\bclass=""(?<classes>[^""]*)""");
        Assert.True(link.Success, "the skip link, " + tag.Value + ", has no class attribute");

        var classes = link.Groups["classes"].Value.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        Assert.Contains("skip-link", classes);
        Assert.Contains("visually-hidden-focusable", classes);

        var cssSelectors = VisuallyHiddenRules().SelectMany(r => r.Selectors).ToList();
        Assert.Contains(cssSelectors, sel => sel.StartsWith(".visually-hidden-focusable:not(:focus):not(:focus-within)"));
    }

    /// <summary>
    /// Every rule in app.css whose selector list names <c>.visually-hidden</c> or <c>.visually-hidden-focusable</c>,
    /// with comments removed, each selector and declaration stripped of all whitespace.
    /// </summary>
    private static List<(List<string> Selectors, List<string> Declarations)> VisuallyHiddenRules()
    {
        var css = Regex.Replace(AppCss, @"/\*.*?\*/", "", RegexOptions.Singleline);

        return [.. Regex.Matches(css, @"(?<sel>[^{}]*)\{(?<body>[^{}]*)\}")
            .Where(m => Regex.IsMatch(m.Groups["sel"].Value, @"\.visually-hidden(-focusable)?(?![\w-])"))
            .Select(m => (
                Selectors: m.Groups["sel"].Value.Split(',').Select(x => Regex.Replace(x, @"\s+", "")).ToList(),
                Declarations: m.Groups["body"].Value.Split(';').Select(x => Regex.Replace(x, @"\s+", ""))
                    .Where(x => x.Length > 0).ToList()))];
    }

    /// <remarks>
    /// Was NoViewportUnitSitsBelowBodyInTheLayoutCss, and read
    /// <c>new[] { "MainLayout.razor.css", "NavMenu.razor.css" }</c> by hand -- the third of the
    /// hand-maintained file lists, and the one whose only cross-reference was a sentence in the motion
    /// rule's remarks that f354e3d deleted, so by the time PosterTile.razor.css and PosterGrid.razor.css arrived nothing
    /// connected the two at all. No live defect: neither new sheet uses a viewport unit. But the rule is
    /// about what sits below <c>body</c>, which is every scoped component sheet rather than the two that
    /// happened to exist when it was written, so it is found by glob like the motion rule beside it.
    /// <para>
    /// app.css is deliberately NOT in the set. It owns --bar-max: 40dvh and the error bar's max-height
    /// reads it, which is the measurement D2 exists to protect; a rule that banned viewport units there
    /// would reject correct CSS, which is rule T5's failure.
    /// </para>
    /// <para>
    /// T1: the only assertion is inside the loop, so the discovered set has a floor and six of the nineteen
    /// sheets are named (the four web sheets that carry layout or tiles, and two of the five editor sheets).
    /// It said "six of the eight" and "both editor sheets" while the message two lines below the floor said
    /// nineteen: the prose was written when there were eight and never moved with the number.
    /// </para>
    /// </remarks>
    [Fact]
    public void NoViewportUnitSitsBelowBodyInAnyComponentStylesheet()
    {
        // A 100dvh on .page would make #app a full viewport tall and push the attribution footer a screenful down.
        var sheets = WebRoot.FilesWithEditor("*.razor.css").ToList();
        var names = sheets.Select(s => s.Path).ToList();

        // RE-MEASURED on 2026-12-28 at twenty-two, one of them Games.razor.css. The breakdown had
        // drifted too -- it read fourteen web and five editor over a tree holding fifteen and seven --
        // so the words below were re-counted rather than incremented.
        // RE-MEASURED on 2026-12-29 at twenty-six: the twenty-two, the games facet panel's and the game page's
        // sheets, which went in without the figure being moved, then the TV editor's sheet and the editor bar's.
        Assert.True(sheets.Count >= 26,
            "This rule found " + sheets.Count + " component stylesheets. There are twenty-six: seventeen in "
            + "the web project and nine in the editor. Fewer means WebRoot.FilesWithEditor stopped finding "
            + "them, and a rule with no subjects passes over nothing.");

        Assert.Contains("Layout/MainLayout.razor.css", names);
        Assert.Contains("Layout/NavMenu.razor.css", names);
        Assert.Contains("Components/PosterTile.razor.css", names);
        Assert.Contains("Components/PosterGrid.razor.css", names);
        Assert.Contains(WebRoot.EditorPrefix + "Components/RecordForm.razor.css", names);
        Assert.Contains(WebRoot.EditorPrefix + "Components/Worklist.razor.css", names);

        foreach (var (path, text) in sheets)
            Assert.True(!Regex.IsMatch(text, @"\d(vh|dvh|svh|lvh)\b"),
                path + " sets a viewport unit below body. A 100dvh here makes #app a full viewport tall "
                + "and pushes the attribution footer a screenful down. The one viewport measurement this "
                + "project keeps is app.css's --bar-max, which the error bar reads.");
    }

    [Fact]
    public void TheStockSidebarLayoutIsGoneSoHeaderNeverSitsBesideMain()
    {
        var layoutCss = WebRoot.Read("Layout", "MainLayout.razor.css");
        Assert.DoesNotContain("flex-direction: row", layoutCss);
        Assert.DoesNotContain("min-width: 641px", layoutCss);
        Assert.DoesNotContain("sidebar", layoutCss);
    }

    [Fact]
    public void PressFeedbackOutranksAScopedClassRuleAndTheErrorBarsIdRule()
    {
        // (0,2,1) beats a scoped single-class rule at (0,2,0); the Dismiss button is set at (1,1,0), so it has its own.
        Assert.Matches(@":root :is\(a, button\):active\s*\{\s*background-color\s*:\s*var\(--line\)", AppCss);
        Assert.Matches(@"#blazor-error-ui \.dismiss:active\s*\{\s*background-color\s*:\s*var\(--line\)", AppCss);
        Assert.DoesNotMatch(@"(?m)^a:active, button:active", AppCss);
    }

    /// <remarks>
    /// D2. SC 2.4.11 Focus Not Obscured (Minimum), Level AA, new in WCAG 2.2. #blazor-error-ui is
    /// position:fixed at bottom:0, so a control brought into view by a focus move sits under it unless the
    /// scrollport reserves at least the bar's height. The reserve was 6rem, measured from the bar wrapped at
    /// 320px - Reflow's WIDTH. Reflow's other dimension is a 256px viewport HEIGHT, where the bar's own
    /// 40dvh cap is 102.4px and 6rem is 96px, so the mitigation was 6.4px short at precisely the size it
    /// existed for. What this pins is the shape AND one deliberate
    /// asymmetry. One token holds the cap, and html's scroll-padding-bottom is written as max(floor,
    /// that token) because scroll-padding costs nothing: it only moves where a scroll stops.
    /// .attribution's bottom padding deliberately does NOT read the token. That is real layout space on
    /// every page load, 432px of it on a 1080px-tall viewport, and what it would buy is a static sentence
    /// not being overlapped by an element that is display:none until something throws. A failed boot is
    /// only one way in and the least interesting one, because the page is then empty; the Blazor runtime
    /// also reveals the bar on ANY unhandled exception during execution, which is the case worth naming,
    /// because it is the one where catalog data is on screen and the footer has been scrolled to. The
    /// bar is dismissible whenever it appears. 2.4.11 is about a component with focus and does not reach
    /// that sentence, and TMDB's terms ask only that it be displayed, which it is. Harmonizing the two
    /// values, in either direction, is the regression this test exists to catch.
    /// What it cannot prove: that a real browser actually keeps the focused control clear. That needs a
    /// viewport and a focus move, and belongs to the browser gate.
    /// </remarks>
    [Fact]
    public void TheScrollReserveReadsTheBarsCapAndTheFooterReserveDeliberatelyDoesNot()
    {
        Assert.Matches(@"--bar-max\s*:\s*40dvh\s*;", Root());
        Assert.Matches(@"#blazor-error-ui\s*\{[^}]*max-height\s*:\s*var\(--bar-max\)", AppCss);
        Assert.Matches(@"html\s*\{\s*scroll-padding-bottom\s*:\s*max\(6rem,\s*var\(--bar-max\)\)\s*;\s*\}", AppCss);
        // The asymmetry is deliberate and is the point of this assertion: scroll-padding reads the cap
        // because it costs nothing, and .attribution does NOT because it is real layout space on every
        // page load -- 432px of it on a 1080px viewport -- bought against an element that is display:none
        // until an unhandled exception reveals it, and dismissible when one does. Not only a failed boot:
        // an exception while the app is running is the case where this overlap can actually be seen, with
        // the catalog on screen and the footer scrolled to. SC 2.4.11 is about a focused component and
        // does not reach a static sentence. Harmonizing these two values is the regression to catch.
        Assert.Matches(@"(?s)\.attribution\s*\{.*?padding\s*:\s*1rem 1\.5rem 6rem\s*;", AppCss);

        // The SCROLL reserve going bare, or a literal cap that no longer reads the token, is the bug
        // coming back by the same route it arrived: two numbers for one measurement. The footer's bare
        // 6rem is not that bug -- it is the deliberate asymmetry, and the assertion three lines above
        // REQUIRES it. Do not read these two as a ban on 6rem anywhere.
        Assert.DoesNotMatch(@"scroll-padding-bottom\s*:\s*6rem\s*;", AppCss);
        Assert.DoesNotMatch(@"max-height\s*:\s*40dvh", AppCss);
    }

    [Fact]
    public void TheNavBreakpointsAreMobileFirstSoThereIsNoGapWhereNeitherRuleApplies()
    {
        var css = WebRoot.Read("Layout", "NavMenu.razor.css");

        // max-width: 47.99rem against min-width: 48rem left 0.01rem where neither rule applied as intended.
        Assert.DoesNotContain("max-width", css);
        Assert.Contains("@media (min-width: 48rem)", css);

        // Mobile first: the narrow layout is the base rule, outside any query, and no rule at any width
        // hides any part of the nav. There is no drawer left to open it again.
        var rules = WithoutComments(css);
        var basis = rules[..rules.IndexOf("@media", StringComparison.Ordinal)];
        Assert.Matches(@"\.nav-links\s*\{[^}]*display\s*:\s*flex\s*;\s*flex-wrap\s*:\s*wrap", basis);
        Assert.DoesNotMatch(@"display\s*:\s*none", rules);
    }

    /// <remarks>
    /// D1. SC 1.4.1 Use of Color, Level A. NotFound's "Back to the library" sits inside a sentence of
    /// prose, which is technique failure F73's exact shape: a link distinguished from the text around it
    /// by color alone needs 3:1 against that text, and --accent2 (#4da3ff) against --txt (#e8eaf0) is
    /// 2.18:1. Nothing looked wrong because Bootstrap's reboot underlined links - which was the problem,
    /// not the defense, because it put the link's only non-color cue in a file this project does not own,
    /// where a dropped stylesheet or a link-underline utility would have taken it. Declaring it here makes it
    /// ours.
    /// The second half bans text-decoration: none everywhere EXCEPT at selectors this test names, which
    /// is stricter than 1.4.1 needs - a standalone control that happens to be an anchor is distinguished by
    /// its own box, not by color inside running text. It is written this way because the only rule that
    /// could plausibly want the reset is one that also lands on the in-prose link.
    /// THE ESCAPE IS NOW USED TWICE, which is what the old wording promised would happen. The poster tile
    /// became an anchor, sixty underlined titles in a grid read as sixty broken links, and so .tile-body is
    /// named in the allowed list below; the site header then dropped its resting underline, and so
    /// NavMenu.razor.css's ".brand, .nav-links ::deep a" is named beside it. Each is one SELECTOR and not
    /// one file, so another rule in the same sheet resetting the decoration still fails. Each allowance has
    /// a live guard of its OWN -- one Assert.Contains per entry, so the day either rule stops resetting,
    /// that entry fails and the dead exception has to go. An entry with no guard behind it would be an
    /// exception that permits something no longer in the tree while the loop below still reads as clean.
    /// Comments are stripped first, so prose that mentions text-decoration cannot trip it.
    /// THE BAN NOW READS EVERY STYLESHEET, not just app.css. Its own remark used to say "what this cannot
    /// catch: a reset in a component's scoped .razor.css" -- which was a blind spot nobody could reach
    /// until the first two component sheets were written, and then was simply a hole. A scoped
    /// text-decoration: none on an anchor removes the only non-color cue that anchor has, whichever file
    /// it is written in. The POSITIVE half stays app.css-only, because that is where the declaration
    /// belongs: one rule for every anchor in the app, in the file this project owns.
    /// What this still cannot catch: an inline style in markup. That needs the rendered page, which is
    /// the browser gate.
    /// </remarks>
    [Fact]
    public void AnInProseLinkIsDistinguishedByMoreThanItsColor()
    {
        Assert.Matches(@"(?m)^a\s*\{[^}]*text-decoration\s*:\s*underline", WithoutComments(AppCss));

        // Stylesheets() is the glob, and its own by-name assertions live in the motion rule, so a walk
        // that stopped matching cannot leave this one quietly looping over an empty set.
        var sheets = Stylesheets();

        // RE-MEASURED on 2026-12-28 at twenty-five, which is the twenty-four scoped sheets plus app.css.
        // The figure said twenty-three and the walk already returned twenty-four: the games wall's two
        // sheets went in without it being moved, and the game's own page makes twenty-five.
        // RE-MEASURED on 2026-12-29 at twenty-seven: the TV editor's sheet and the editor bar's.
        Assert.True(sheets.Count >= 27,
            "This rule found " + sheets.Count + " stylesheets. There are twenty-seven: app.css, seventeen scoped "
            + "component and page sheets in the web project and nine in the editor. Fewer means the glob stopped finding them.");

        // THE FIRST NAMED EXCEPTION, which is the escape the ban's own note promised. A poster tile IS an
        // anchor and must NOT be underlined: sixty underlined titles in a grid read as sixty broken links.
        // WHAT PUTS IT OUTSIDE F73 IS ITS SHAPE: it is a card with artwork in it, standing in a grid of
        // cards with no sentence around it to be picked out of, so the technique -- which is about a link a
        // reader has to find inside a block of text -- has no subject there. Its own box is the cue and no
        // colour is doing that job. This used to argue from the palette as well, "PosterTile.razor.css keeps
        // its text at --txt and --dim"; that half stopped being true on 2026-12-23, when .tile-own-rating
        // put the owner's own score inside the anchor in var(--accent) -- see
        // TheOwnersOwnScoreIsPaintedWithTheExistingAccentAndNothingElse below, which pins that very
        // declaration. The other half still holds and is the narrower claim: that sheet's color: inherit
        // keeps the ANCHOR off app.css's --accent2. The conclusion is unchanged, and so is the assertion
        // under this comment, which is about text-decoration and not about colour at all.
        // The exception is to the SELECTOR and not to the file: another rule in the tile's sheet resetting
        // text-decoration still fails, because the exception is matched against the declaration's own
        // selector.
        //
        // It is also why the positive half above stays app.css-only: one rule for every anchor in the app,
        // in the file this project owns, and a named opt-out for each anchor that is not in prose.
        //
        // THE SECOND NAMED EXCEPTION IS THE SITE HEADER, and it is the same argument reached from the same
        // place: SHAPE, NOT PALETTE. NavMenu.razor.css paints the wordmark and the four nav links with no
        // resting underline, and what puts them outside F73 is that the bar is a row of standalone
        // controls with no sentence anywhere in it for a reader to pick a link out of -- the technique,
        // which is about a link found INSIDE a block of text, has no subject there any more than it has
        // one in the tile wall. Each control's own box is the cue: the --touch box every link carries, the
        // wordmark's own size and weight, and, for the page the reader is on, the active link's 3px
        // --accent border.
        // THE RESET DOES NOT TRAVEL WITH THE COLOUR LEFT ALONE, and that is why one entry covers both
        // selectors: the same declaration block sets color: var(--txt), 15.03:1 on --panel. Dropping the
        // underline while leaving those anchors on app.css's --accent2 would leave colour as the only
        // thing saying "link", which is precisely the failure this ban exists to stop -- and 6.89:1
        // against the --panel behind it is contrast with the BACKGROUND, not the 3:1 against surrounding
        // text that G183 asks for, so it would not rescue it either.
        // The selector is those two and nothing wider. Written as `a` or `header a` it would silently
        // cover a prose link added to that bar later, which is the one shape F73 really is about.
        //
        // THE THIRD IS THE EDITOR'S BAR, on the header's argument and no wider: three standalone links in a
        // row of their own, with no sentence around them for a reader to pick a link out of. Each one's
        // --touch box is the cue, with the 3px --accent border on the current one, and the same block sets
        // color: var(--txt), so no link is left distinguished by colour alone.
        var allowed = new[] { ".tile-body", ".brand, .nav-links ::deep a", ".editor-bar a" };
        var exceptions = sheets
            .SelectMany(s => Resets(s.Text).Select(selector => (s.Path, Selector: selector)))
            .ToList();

        // T1, AND ONE GUARD PER ENTRY. The carve-out has to have something in it, or the day a named rule
        // stops resetting its decoration this list goes empty and the allowance sits here meaning nothing.
        // Per ENTRY and not one for the set: a single guard would be satisfied by whichever exception
        // still exists, leaving the other free to become a dead carve-out -- an entry permitting something
        // no longer in the tree, which is how a ban quietly stops being one.
        Assert.Contains(exceptions, e => e.Selector == ".tile-body");
        Assert.Contains(exceptions, e => e.Selector == ".brand, .nav-links ::deep a");
        // Held to its sheet as well as its selector, so the same class name elsewhere borrows nothing.
        var bar = Assert.Single(exceptions, e => e.Selector == ".editor-bar a");
        Assert.EndsWith("EditorBar.razor.css", bar.Path, StringComparison.Ordinal);

        foreach (var (path, selector) in exceptions)
            Assert.True(allowed.Contains(selector, StringComparer.Ordinal),
                path + " resets text-decoration to none on \"" + selector + "\". --accent2 against --txt "
                + "is 2.18:1, so an anchor inside running prose would then be distinguished from it by "
                + "color alone, which is SC 1.4.1 Use of Color and technique failure F73. A standalone "
                + "control that happens to be an anchor is distinguished by its own box, so if this one is "
                + "meant, add its selector to the allowed list above, give it a guard of its own beside "
                + "the ones there, and say in the sheet why its own box is the cue -- as .tile-body and "
                + "the header's \".brand, .nav-links ::deep a\" both do. Argue it from SHAPE and not from "
                + "palette: a card in a grid, or a bar of standalone controls, has no sentence around it "
                + "for a reader to pick a link out of, which is the only thing that takes an anchor out "
                + "of F73's reach. An anchor that keeps --accent2 and loses the underline is the failure, "
                + "not the exception.");
    }

    /// <summary>
    /// Every selector in a stylesheet that resets <c>text-decoration</c> to none, so the ban above can name
    /// its exceptions one selector at a time rather than one file at a time.
    /// </summary>
    /// <remarks>
    /// Comments are stripped first, so prose that mentions the declaration cannot trip it. The selector is
    /// taken as the text between the previous <c>}</c>, <c>{</c> or start of file and the brace that opens
    /// the block, trimmed -- which is enough for this project's flat sheets and would need a real parser
    /// for nesting. A selector list keeps its commas, so an exception has to be named exactly as written.
    /// </remarks>
    private static IReadOnlyList<string> Resets(string css)
    {
        var text = WithoutComments(css);

        return [.. Regex.Matches(text, @"([^{}]*)\{[^{}]*text-decoration\s*:\s*none")
            .Select(m => Regex.Replace(m.Groups[1].Value, @"\s+", " ").Trim())];
    }

    /// <remarks>
    /// D3. The token said "SC 2.5.8" beside the value 44px. 44x44 is SC 2.5.5 Target Size (Enhanced),
    /// Level AAA; SC 2.5.8 Target Size (Minimum) is the Level AA criterion this project is held to and it
    /// is 24x24. Citing 2.5.8 for 44 turns a house rule into a conformance claim, and it is the same
    /// conflation the plan already had corrected once - it had simply survived into the CSS, in the one
    /// file the tests read. The token's VALUE is not the defect and does not change.
    /// </remarks>
    [Fact]
    public void TheTouchTokenNamesTheAaaGoalItAimsAtAndTheAaMinimumTheStandardActuallyRequires()
    {
        var root = Root();

        Assert.Matches(@"2\.5\.5[^*]*AAA", root);     // 44px is the AAA goal
        Assert.Matches(@"2\.5\.8[^*]*24", root);      // 24px is what AA asks for
        Assert.DoesNotMatch(@"minimum size of every standalone control, SC 2\.5\.8", root);
    }

    /// <remarks>
    /// D4. The file's closing comment promised "No transition, animation or transform is used here, so no
    /// prefers-reduced-motion block is needed", while the boot spinner two hundred lines above declares a
    /// transform and a transition. The spinner is a legitimate exception - it is gone before the app
    /// renders, and prefers-reduced-motion cannot help a user staring at a blank page - so the comment now
    /// names it, and this turns the promise into something enforced rather than remembered. PosterTile.razor.css
    /// declares tile hovers; a promise is only worth the test behind it.
    /// BOTH GUARD SHAPES ARE ACCEPTED, and an earlier version of this rule accepted only one. It required
    /// the declaration to sit INSIDE a prefers-reduced-motion block, which only the inverted
    /// @media (prefers-reduced-motion: no-preference) form satisfies, so the canonical declaration plus
    /// @media (prefers-reduced-motion: reduce) override failed -- while the failure message told the author
    /// to pair the declaration with a reduced-motion block, which is exactly what it was paired with.
    /// Following the instruction did not make the test pass, and the first tile hover would have hit
    /// it. The two accepted forms are now: the declaration sits inside a prefers-reduced-motion block of
    /// either polarity, or the declaration's own selector is redeclared under
    /// @media (prefers-reduced-motion: reduce) -- the declare-then-override form, which is what most
    /// authors write and what most linters expect, a blanket reset included.
    /// Scope: transition and animation, not transform. A static rotate() is not motion and has nothing for
    /// prefers-reduced-motion to reduce; a rule that flagged it would cry wolf, which is the one thing this
    /// gate must not do. Comments are stripped before the scan, so prose about motion cannot trip it.
    /// THE SET OF FILES THIS READS IS app.css PLUS EVERY *.razor.css UNDER THE WEB PROJECT, found by glob
    /// rather than by a hand-maintained list, so a stylesheet added in a later task is covered the day it
    /// appears rather than the day someone remembers it. The only motion in the project could once only be in
    /// app.css, because no component had a stylesheet; PosterTile.razor.css and PosterGrid.razor.css were the
    /// first two and every later change adds more, which is the hole this remark used to admit to and no longer does.
    /// Guards are collected PER FILE, plus app.css's own: a reduce block in app.css is unscoped and does
    /// reach a component's elements, while one component's scoped reduce block cannot guard another's
    /// selectors, because scoped CSS rewrites each file's selectors with its own attribute. Being stricter
    /// than the real cascade would start rejecting correct CSS, which is rule T5's failure.
    /// What this still cannot catch: an inline style, or a stylesheet that is neither
    /// app.css nor a *.razor.css. Nor can it check that an override actually neutralizes the motion: a
    /// reduce block naming the selector for any reason satisfies the second form, because deciding
    /// otherwise means resolving the cascade, and a scan that guessed at that would start rejecting
    /// correct CSS -- which is the failure this rule once had.
    /// The rule's own logic is proven below against CSS written for the purpose, because the project
    /// declares motion in one place and has no reduced-motion block at all, so this contract alone cannot
    /// prove it.
    /// </remarks>
    [Fact]
    public void TheOnlyMotionIsTheBootSpinnersAndAnythingElseNeedsAReducedMotionBlock()
    {
        var sheets = Stylesheets();
        var names = sheets.Select(s => s.Path).ToList();

        // A PERMANENT assertion that the glob found what it is supposed to, rather than the usual
        // break-it-and-watch-it-fail exercise, which leaves nothing behind: once the deliberate transition
        // is removed, nothing committed proves the discovery still reaches the component stylesheets, and a
        // later path refactor goes green in silence. Named files, because the count alone would survive one
        // being swapped for another.
        // All five of these can now fail, app.css included. It could not until Stylesheets() stopped
        // prepending that literal path beside the AppCss field: the assertion restated its own input, so a
        // comment saying it "fails loudly if app.css ever leaves the set" was describing the positive
        // control below -- Assert.Contains(..., ".loading-progress") -- and not this line. Both hold now,
        // and they hold different things: this one that the FILE is discovered at that path, that one that
        // its CONTENT reached the scan.
        Assert.Contains("wwwroot/css/app.css", names);
        Assert.Contains("Components/PosterTile.razor.css", names);
        Assert.Contains("Components/PosterGrid.razor.css", names);
        Assert.Contains("Layout/MainLayout.razor.css", names);
        Assert.Contains("Layout/NavMenu.razor.css", names);
        Assert.Contains(WebRoot.EditorPrefix + "Components/RecordForm.razor.css", names);
        Assert.Contains(WebRoot.EditorPrefix + "Components/Worklist.razor.css", names);

        var appGuards = SelectorsRedeclaredUnderReduce(AppCss);
        var all = sheets
            .Select(s => (s.Path,
                          Motion: MotionDeclarations(s.Text),
                          Guarded: SelectorsRedeclaredUnderReduce(s.Text).Concat(appGuards)
                                       .ToHashSet(StringComparer.Ordinal)))
            .ToList();

        // Positive control. Every assertion below loops over the motion found, so a discovery walk that
        // stopped matching would make this test green while proving nothing at all - which is the failure
        // mode the scan exists to stop. It also fails loudly if app.css ever leaves the set.
        Assert.Contains(all.SelectMany(s => s.Motion), m => m.Context.Contains(".loading-progress"));

        foreach (var sheet in all)
        foreach (var declaration in sheet.Motion)
            Assert.True(IsGuardedAgainstReducedMotion(declaration, sheet.Guarded),
                        sheet.Path + ": " + Unguarded(declaration));
    }

    /// <summary>
    /// Every stylesheet this project hand-writes: app.css plus every scoped component sheet, by glob.
    /// WebRoot.Files walks from the solution root and excludes obj and bin, so generated bundles are
    /// not in it.
    /// </summary>
    /// <remarks>
    /// app.css is FOUND rather than prepended, and that is the whole difference between
    /// <c>Assert.Contains("wwwroot/css/app.css", names)</c> being a gate and being decoration. This helper
    /// used to concatenate that literal path with the AppCss field by hand, so the assertion restated its
    /// own input and could not fail however the file was renamed or moved. Now the glob has to find it at
    /// that path. The pattern is the bare file name on purpose: "*.css" would pull in any stylesheet a library
    /// later vendors under wwwroot/lib, which this project does not write and must not be held to.
    /// </remarks>
    private static IReadOnlyList<(string Path, string Text)> Stylesheets() =>
        WebRoot.FilesWithEditor("app.css", "*.razor.css").ToList();

    /// <summary>
    /// The episode screen's fieldset reset must not reach the two fieldsets that declare a box of their own.
    /// </summary>
    /// <remarks>
    /// <b>MEASURED IN THE GENERATED BUNDLE AND NOT REASONED FROM THE AUTHORED FILE.</b> Blazor's scope rewrite
    /// appends an attribute to the last compound selector of every rule in a scoped sheet, so the reset
    /// compiled to <c>.episode-screen fieldset[b-...]</c> at (0,2,1) while <c>.episode-stray[b-...]</c> and
    /// <c>.episode-extra[b-...]</c> compiled at (0,2,0). Specificity is read before source order, so the reset
    /// won wherever it sat in the file and both fieldsets lost their border, their padding and their margin --
    /// while <c>.episode-panel</c>, a div the selector cannot match, kept its box. The stray rows rendered as
    /// unbounded abutting blocks beside properly boxed episode panels, with nothing in any computed style to
    /// say why, which is why this is a contract rather than a note.
    /// <para>
    /// The assertion reads the AUTHORED sheet, because that is where the exclusion has to live and what the
    /// next editor of this file sees. Only a rule that zeroes a BOX on a bare <c>fieldset</c> is held to it: a
    /// rule declaring something else on every fieldset -- the min-width that stops a grid track inside one
    /// from refusing to shrink -- is not this hazard and must not be forced to carry the exclusion.
    /// </para>
    /// </remarks>
    [Fact]
    public void TheEpisodeScreensFieldsetResetDoesNotReachAFieldsetThatDeclaresABox()
    {
        var css = WithoutComments(
            WebRoot.ReadSibling("MovieLibrary.Web.Editor", "Components", "EpisodeScreen.razor.css"));

        var rules = Regex.Matches(css, @"(?<sel>[^{}]+)\{(?<body>[^{}]*)\}")
            .Select(m => (Selector: Regex.Replace(m.Groups["sel"].Value, @"\s+", " ").Trim(),
                          Body: m.Groups["body"].Value))
            .ToList();

        // T1: the block scan read the sheet. TWENTY rules, counted again on 2026-12-25 after .episode-toggle
        // went with the four override checkboxes it laid out; it was twenty-one, measured on 2026-12-21.
        // Zero or a handful would mean the match stopped working and everything below passes over nothing.
        Assert.True(rules.Count >= 20,
            $"This rule found {rules.Count} rule(s) in EpisodeScreen.razor.css. There are twenty, so "
            + "fewer means the block scan stopped matching and the checks below read an empty set.");

        // T2: the two fieldsets really do declare a box, or there is no box for a reset to take away and this
        // contract is about nothing.
        foreach (var boxed in new[] { "episode-stray", "episode-extra" })
            Assert.True(
                rules.Any(r => r.Selector.Contains("." + boxed, StringComparison.Ordinal)
                               && Regex.IsMatch(r.Body, @"(?<![-\w])border\s*:\s*1px")),
                $".{boxed} declares no 1px border in EpisodeScreen.razor.css, so this rule is guarding a box "
                + "that is no longer there.");

        // T3: and there is a reset to hold to the exclusion. None would make every loop below vacuous.
        var resets = rules
            .Where(r => Regex.IsMatch(r.Selector, @"(?<![-\w.])fieldset(?![-\w])")
                        && Regex.IsMatch(r.Body, @"(?<![-\w])(border|padding|margin)\s*:"))
            .ToList();

        Assert.True(resets.Count >= 1,
            "No rule in EpisodeScreen.razor.css zeroes a border, a padding or a margin on a bare fieldset, so "
            + "there is nothing here for the exclusion below to be asserted of.");

        foreach (var reset in resets)
            foreach (var boxed in new[] { "episode-stray", "episode-extra" })
                Assert.True(
                    reset.Selector.Contains(":not(." + boxed + ")", StringComparison.Ordinal),
                    "`" + reset.Selector + "` zeroes a box on every fieldset of the episode screen, "
                    + $".{boxed} included, and after the scope rewrite it outranks that class by the "
                    + "attribute appended to the descendant selector's last compound. Whatever the source "
                    + $"order, .{boxed} then loses its border, its padding and its margin while "
                    + ".episode-panel, a div, keeps its box. Exclude it by name.");
    }

    /// <summary>
    /// Every rule aimed INSIDE the game page's description reaches it through <c>::deep</c>.
    /// </summary>
    /// <remarks>
    /// <b>MEASURED IN THE GENERATED BUNDLE AND NOT REASONED FROM THE AUTHORED FILE</b>, which is the same
    /// discipline <c>TheEpisodeScreensFieldsetResetDoesNotReachAFieldsetThatDeclaresABox</c> records and the
    /// same trap in a different shape. Blazor's scope rewrite appends the scope attribute to the LAST
    /// compound selector of every rule in a scoped sheet, so <c>.game-description li</c> compiles to
    /// <c>.game-description li[b-...]</c> -- and those elements come out of a <c>MarkupString</c>, which the
    /// renderer inserts as raw HTML and adds no attribute to. The rule then matches NOTHING: the list loses
    /// its indent, the table loses its collapse and its row headers lose their weight, while the page
    /// renders, the stylesheet loads and every assertion in both suites stays green. The first build of that
    /// sheet had all seven rules written that way, and the defect was visible only in
    /// <c>release/wwwroot/MovieLibrary.Web.styles.css</c>.
    /// <para>
    /// <b>THIS IS THE ONLY PLACE IN THE APP WHERE IT CAN HAPPEN</b>, and that is what makes one named
    /// subject the right scope for the rule rather than a glob: <c>.game-description</c> is the only
    /// container in either project whose children are markup the app did not write. Everything else a scoped
    /// sheet selects is rendered by its own component and carries the attribute.
    /// </para>
    /// <para>
    /// The assertion reads the AUTHORED sheet, because that is where <c>::deep</c> has to live and what the
    /// next editor of the file sees. A rule on the container ITSELF is not held to it -- the container is
    /// this component's own element -- so only a selector with something after the class is checked.
    /// </para>
    /// </remarks>
    [Fact]
    public void EveryRuleInsideTheGamesDescriptionReachesItThroughDeep()
    {
        var css = WithoutComments(WebRoot.Read("Pages", "GameDetail.razor.css"));

        var inside = Regex.Matches(css, @"(?<sel>[^{}]*\.game-description[^{}]*)\{")
            .Select(m => Regex.Replace(m.Groups["sel"].Value, @"\s+", " ").Trim())
            .SelectMany(sel => sel.Split(','))
            .Select(part => part.Trim())
            .Where(part => part.StartsWith(".game-description", StringComparison.Ordinal)
                           && part != ".game-description")
            .ToList();

        Assert.True(inside.Count >= 7,
            "This rule found " + inside.Count + " selector(s) aimed inside the game description. There are "
            + "seven: the last child, the list and its items, the table, its header and data cells together, "
            + "and its header cells again. Fewer means the sheet stopped declaring them and the rule passed "
            + "over nothing.");

        Assert.All(inside, part => Assert.Contains("::deep", part, StringComparison.Ordinal));
    }

    /// <remarks>
    /// The description is scraped text, so the container declares the wrap and the paragraphs and list items
    /// inherit it. Defensive: no published description currently holds a run long enough to overflow, which
    /// is why this is pinned on the sheet and no browser measurement would notice its removal.
    /// </remarks>
    [Fact]
    public void TheGamesDescriptionWrapsAnUnbreakableRun()
    {
        var css = WithoutComments(WebRoot.Read("Pages", "GameDetail.razor.css"));

        Assert.Matches(@"(?m)^\.game-description\s*\{[^}]*overflow-wrap\s*:\s*anywhere", css);
    }

    private const string AnyOverflowDeclaration = @"(?<![-\w])overflow(-x|-y|-block|-inline)?\s*:";

    /// <remarks>
    /// <b>NO RECORD COLUMN MAY SCROLL, AND THE REASON IS NOT TIDINESS.</b> The project's only SC 2.4.11
    /// Focus Not Obscured (Minimum) mitigation is <c>html { scroll-padding-bottom }</c> in app.css, which
    /// governs the ROOT scrollport. ListChoices moves focus on every press and <c>element.focus()</c> scrolls
    /// its destination into view in every scrolling box up the chain, so an <c>overflow</c> on the poster
    /// column or on the component's own root would scroll a chip into view with nothing reserved and land it
    /// under the fixed error bar. Reserving padding on that column instead is not available: every one of
    /// these frames forbids clipping so the star row's tooltip can escape upward. Every value but <c>visible</c> is
    /// refused, including <c>clip</c>, which is not a scroll container and still cuts the tooltip off.
    /// <para>
    /// A GAME'S PAGE IS HELD TO IT TOO, and for the first of those two reasons rather than the second: it
    /// renders no ListChoices, so nothing on it moves focus down a chip row, but it does render the star
    /// strip inside a frame whose tooltip has to escape upward, and the error bar is the shell's and reaches
    /// every page. Its own sheet records both.
    /// </para>
    /// <para>
    /// COMMENTS ARE STRIPPED FIRST, because all five sheets say the word "overflow" in prose -- including
    /// the comments that forbid it -- and a raw match would fail on them. And the pattern must not reach
    /// <c>overflow-wrap</c>: the <c>.list-chip-name</c> rule declares it on the chip name, it is what keeps
    /// a long list name from forcing horizontal scroll in a 15rem column (SC 1.4.10), and a test that
    /// flagged it would invite its deletion. The game page's sheet declares <c>overflow-wrap</c> too, on
    /// its description, that description's table cells and the three byline facts long enough to leave a
    /// 320px row.
    /// </para>
    /// </remarks>
    [Theory]
    [InlineData("Pages", "FilmDetail.razor.css")]
    [InlineData("Pages", "ShowDetail.razor.css")]
    [InlineData("Pages", "EpisodeDetail.razor.css")]
    [InlineData("Pages", "GameDetail.razor.css")]
    [InlineData("Components", "ListChoices.razor.css")]
    public void TheOwnersColumnNeverDeclaresOverflow(string folder, string sheet)
    {
        var css = Regex.Replace(
            WebRoot.Read(folder, sheet), @"/\*.*?\*/", string.Empty, RegexOptions.Singleline);

        Assert.DoesNotMatch(AnyOverflowDeclaration, css);
    }

    /// <remarks>
    /// The motion rule driven against CSS written here, good and bad, because app.css contains one guard
    /// shape and the contract above can only ever prove what this one file happens to contain. The first
    /// case is the pattern the rule used to reject.
    /// </remarks>
    [Fact]
    public void TheMotionRuleAcceptsTheDeclareThenOverrideForm()
    {
        const string css = ".tile { transition: transform .2s ease; }"
                           + "@media (prefers-reduced-motion: reduce) { .tile { transition: none; } }";

        AssertEveryMotionDeclarationIsGuarded(css);
    }

    [Fact]
    public void TheMotionRuleAcceptsTheInvertedNoPreferenceForm()
    {
        const string css = "@media (prefers-reduced-motion: no-preference) "
                           + "{ .tile { transition: transform .2s ease; } }";

        AssertEveryMotionDeclarationIsGuarded(css);
    }

    [Fact]
    public void TheMotionRuleAcceptsABlanketResetUnderReduce()
    {
        // A universal reset under reduce is a common way to write it, and matching selector for selector
        // would reject every declaration in a stylesheet that is in fact fully guarded.
        const string css = ".tile { transition: transform .2s ease; }"
                           + ".card { animation: pulse 1s infinite; }"
                           + "@media (prefers-reduced-motion: reduce) { * { transition: none; } }";

        AssertEveryMotionDeclarationIsGuarded(css);
    }

    [Fact]
    public void TheMotionRuleAcceptsACommaSeparatedOverride()
    {
        const string css = ".tile { transition: transform .2s ease; }"
                           + "@media (prefers-reduced-motion: reduce) { .tile, .card { transition: none; } }";

        AssertEveryMotionDeclarationIsGuarded(css);
    }

    [Theory]
    // Nothing guarding it at all.
    [InlineData(".tile { transition: transform .2s ease; }")]
    // A reduce block, but for another selector: the one the author forgot is the one still moving.
    [InlineData(".tile { transition: transform .2s ease; }"
                + "@media (prefers-reduced-motion: reduce) { .card { transition: none; } }")]
    // Only half of a comma-separated pair is turned off.
    [InlineData(".tile, .card { transition: transform .2s ease; }"
                + "@media (prefers-reduced-motion: reduce) { .tile { transition: none; } }")]
    public void TheMotionRuleStillRejectsMotionNothingTurnsOff(string css)
    {
        var motion = MotionDeclarations(css).First();

        Assert.False(IsGuardedAgainstReducedMotion(motion, SelectorsRedeclaredUnderReduce(css)),
            "accepting both guard shapes is not the same as accepting an unguarded declaration, and this "
            + "one is unguarded: " + Unguarded(motion));
    }

    [Theory]
    [InlineData(".tile:hover { transition: transform .2s ease }")]
    [InlineData(".tile { animation: pulse 1s infinite }")]
    public void TheMotionScanSeesADeclarationWithNoTrailingSemicolon(string css)
    {
        // The semicolon after a block's LAST declaration is optional in CSS, and a scan that yielded only
        // on ';' never saw one that leaves it out -- the likeliest way to write a rule with a single
        // declaration in it. Both of these are real unguarded motion, and both used to go green unseen.
        var motion = Assert.Single(MotionDeclarations(css));

        Assert.False(IsGuardedAgainstReducedMotion(motion, SelectorsRedeclaredUnderReduce(css)),
            "the declaration was found but counted as guarded, which would be a different bug.");
    }

    private static void AssertEveryMotionDeclarationIsGuarded(string css)
    {
        var motion = MotionDeclarations(css);
        var guarded = SelectorsRedeclaredUnderReduce(css);

        Assert.NotEmpty(motion);
        Assert.All(motion, m => Assert.True(IsGuardedAgainstReducedMotion(m, guarded), Unguarded(m)));
    }

    /// <remarks>
    /// The film page's franchise line and its byline are both items of a wrapping flex row, so without this
    /// rule app.css's paragraph basis and measure would put them side by side on a wide screen. bUnit has no
    /// layout to show it. The color and size are the year's quiet pair; without them app.css's paragraph color
    /// draws the franchise in --txt.
    /// <para>
    /// Every stylesheet is read for declarations of color, font, font-size, opacity, flex, flex-basis and
    /// max-width under a selector naming <c>.film-franchise</c>, inside a media block or not, so a later
    /// override fails here and a margin or padding does not. A selector that reaches the element without
    /// naming the class is not looked for.
    /// </para>
    /// </remarks>
    [Fact]
    public void TheFilmPagesFranchiseIsQuietAndTakesALineOfItsOwn()
    {
        var found = Stylesheets()
            .SelectMany(sheet => Declarations(WithoutComments(sheet.Text)).Select(d => (sheet.Path, Rule: d)))
            .Where(d => Regex.IsMatch(d.Rule.Selector, @"\.film-franchise(?![\w-])")
                && Regex.IsMatch(d.Rule.Declaration, @"^(color|font|font-size|opacity|flex|flex-basis|max-width)\s*:"))
            .Select(d => d.Path + " | " + d.Rule.Declaration);

        Assert.Equal(
            ["Pages/FilmDetail.razor.css | flex-basis: 100%",
             "Pages/FilmDetail.razor.css | max-width: none",
             "Pages/FilmDetail.razor.css | color: var(--dim)",
             "Pages/FilmDetail.razor.css | font-size: .85rem"],
            found);
    }

    // One implementation, in WebRoot, because EpisodeScreenTests needs it too and reached for the Razor
    // stripper instead. The local name is kept so the call sites below read as they did.
    private static string WithoutComments(string css) => WebRoot.WithoutCssComments(css);

    private static IReadOnlyList<MotionDeclaration> MotionDeclarations(string css) =>
        Declarations(WithoutComments(css))
            .Where(d => Regex.IsMatch(d.Declaration, @"^(?:transition|animation)[a-z-]*\s*:"))
            .ToList();

    /// <summary>
    /// The selectors a @media (prefers-reduced-motion: reduce) block redeclares. This is what makes the
    /// declare-then-override form checkable: a motion declaration outside the media query is guarded when
    /// its own selector is in here. Selector lists are split on the comma, so a reduce block that turns off
    /// two selectors guards each of them separately, and a universal reset guards everything.
    /// </summary>
    private static IReadOnlySet<string> SelectorsRedeclaredUnderReduce(string css) =>
        Declarations(WithoutComments(css))
            .Where(d => Regex.IsMatch(d.Context, @"prefers-reduced-motion\s*:\s*reduce"))
            .SelectMany(d => SelectorParts(d.Selector))
            .ToHashSet(StringComparer.Ordinal);

    private static IReadOnlyList<string> SelectorParts(string selector) =>
        selector.Split(',')
            .Select(part => Regex.Replace(part, @"\s+", " ").Trim())
            .Where(part => part.Length > 0)
            .ToList();

    private static bool IsGuardedAgainstReducedMotion(MotionDeclaration motion, IReadOnlySet<string> guarded)
    {
        // Form one: inside a prefers-reduced-motion block of either polarity -- the inverted no-preference
        // wrapper, or a reduce block's own `transition: none`.
        if (motion.Context.Contains("prefers-reduced-motion")) return true;

        // The one exception. The boot spinner is gone before the app renders, and prefers-reduced-motion
        // cannot help someone looking at a blank page waiting for a payload.
        if (motion.Context.Contains(".loading-progress")) return true;

        // Form two: declare-then-override. A universal reset covers every selector; otherwise every part
        // of this declaration's own selector list has to be turned off, because the half that is not is
        // the half still moving.
        if (guarded.Contains("*")) return true;

        var parts = SelectorParts(motion.Selector);
        return parts.Count > 0 && parts.All(guarded.Contains);
    }

    private static string Unguarded(MotionDeclaration motion) =>
        $"`{motion.Declaration};` is declared under `{motion.Context}`, which is neither the boot spinner "
        + "nor guarded against prefers-reduced-motion. A user who asks their system to reduce motion must "
        + "get a stylesheet that honours it; the boot spinner is the one exception, because it is gone "
        + "before the app renders. Either drop the motion or guard it, in either of the two forms this "
        + "rule accepts: move the declaration inside @media (prefers-reduced-motion: no-preference), or "
        + $"leave it where it is and redeclare `{motion.Selector}` under "
        + "@media (prefers-reduced-motion: reduce) to turn it off there. Then say which in that "
        + "stylesheet's closing comment.";

    /// <summary>
    /// One declaration, the nested selectors and at-rules it sits under, and the innermost of those on its
    /// own -- which is the selector an override has to name for the declare-then-override form.
    /// </summary>
    private readonly record struct MotionDeclaration(string Context, string Selector, string Declaration);

    /// <summary>
    /// Every declaration in a stylesheet, paired with the context it sits under. Not a CSS parser: it
    /// tracks braces and semicolons only, so a semicolon inside a url() value splits that one value in
    /// two. That is harmless for a scan that only reads the start of a declaration, and it is the reason
    /// this is private to one class rather than offered as a utility.
    /// <para>
    /// A closing brace ends a declaration as well, because the semicolon after the LAST declaration in a
    /// block is optional in CSS. Yielding only on ';' therefore missed every declaration written without
    /// one -- a single-declaration rule with no trailing semicolon was never seen at all, which is the
    /// likeliest way to write one, and the motion scan passed over it with nothing in the output to
    /// suggest it had skipped anything. A more consequential limit than the url() one, which is why it is
    /// fixed behavior with a regression case rather than a documented quirk:
    /// TheMotionScanSeesADeclarationWithNoTrailingSemicolon.
    /// </para>
    /// </summary>
    private static IEnumerable<MotionDeclaration> Declarations(string css)
    {
        var open = new List<string>();
        var start = 0;

        for (var i = 0; i < css.Length; i++)
        {
            switch (css[i])
            {
                case '{':
                    open.Add(css[start..i].Trim());
                    start = i + 1;
                    break;
                case '}':
                    // Before the pop, not after: the pending text belongs to the block that is closing.
                    var last = css[start..i].Trim();
                    if (last.Length > 0) yield return At(open, last);
                    if (open.Count > 0) open.RemoveAt(open.Count - 1);
                    start = i + 1;
                    break;
                case ';':
                    yield return At(open, css[start..i].Trim());
                    start = i + 1;
                    break;
            }
        }
    }

    private static MotionDeclaration At(List<string> open, string declaration) =>
        new(string.Join(" ", open), open.Count == 0 ? "" : open[^1], declaration);


    /// <summary>
    /// The ONE place a focus ring is suppressed, and the file's own statement of why there is no second.
    /// </summary>
    /// <remarks>
    /// SC 2.4.7 Focus Visible, Level AA. app.css declares one <c>#main-content:focus { outline: none; }</c>
    /// under its focus-ring rule -- cited by SELECTOR and not by line, because the two line numbers that
    /// used to be here (:53 for the declaration, :50 for the rule above it) both pointed into the middle of
    /// an unrelated token comment, and the second of them had drifted further when this effort inserted
    /// above it. That one suppression is
    /// legitimate: <c>&lt;main tabindex="-1"&gt;</c> is not keyboard operable, so 2.4.7 has no claim on it,
    /// and the move is one the USER asked for by activating the skip link - a ring round the whole of
    /// &lt;main&gt; would only be noise. The declaration at :334 says in prose that the precedent does NOT
    /// extend to <c>.catalog-state</c>, which IS focused programmatically and where the ring is the only
    /// thing telling a sighted user where their keyboard went. This turns both halves into something
    /// enforced rather than remembered: exactly one suppression, and that sentence still in the file to
    /// point a reader at.
    /// <para>
    /// The scan reads EVERY hand-written stylesheet, not just app.css, because a scoped
    /// <c>outline: none</c> in a component sheet removes the ring from that component's controls just as
    /// effectively. Comments are stripped first, so prose about outlines cannot trip it.
    /// </para>
    /// <para>
    /// What this cannot catch: an inline style in the markup. That needs the rendered page, which is
    /// <c>MovieLibrary.Web.A11y.FocusVisibleTests</c> - it walks the real tab order
    /// with real keypresses, so <c>:focus-visible</c> applies, and reads the outline the browser painted.
    /// </para>
    /// </remarks>
    [Fact]
    public void TheOnlyFocusRingSuppressionIsTheSkipTargetAndTheFileSaysWhyThereIsNoSecond()
    {
        var sheets = Stylesheets();

        // RE-MEASURED on 2026-12-28 at twenty-five, which is the twenty-four scoped sheets plus app.css.
        // The figure said twenty-three and the walk already returned twenty-four: the games wall's two
        // sheets went in without it being moved, and the game's own page makes twenty-five.
        // RE-MEASURED on 2026-12-29 at twenty-seven: the TV editor's sheet and the editor bar's.
        Assert.True(sheets.Count >= 27,
            "This rule found " + sheets.Count + " stylesheets. There are twenty-seven: app.css, seventeen scoped "
            + "component and page sheets in the web project and nine in the editor. Fewer means the glob stopped finding them and a missing suppression could "
            + "sit in one of the sheets this never read.");

        var suppressions = sheets
            .SelectMany(sheet => Declarations(WithoutComments(sheet.Text))
                .Where(IsOutlineSuppression)
                .Select(d => new { sheet.Path, d.Selector, d.Declaration }))
            .ToList();

        // The one other `outline: 0` is the reboot's own button:focus:not(:focus-visible) in app.css's base
        // section. Its selector excludes keyboard focus by construction, so it takes the ring off a button
        // only after a pointer press and never off the tab order; it is named here exactly, so a second
        // exception of any other selector still fails.
        var rebootException = suppressions
            .Where(x => x.Path == "wwwroot/css/app.css" && x.Selector == "button:focus:not(:focus-visible)" && x.Declaration == "outline: 0")
            .ToList();
        Assert.Single(rebootException);

        var only = Assert.Single(suppressions.Except(rebootException).ToList());

        Assert.Equal("wwwroot/css/app.css", only.Path);
        Assert.True(only.Selector == "#main-content:focus",
            "The one permitted focus-ring suppression in this project is `#main-content:focus { outline: "
            + "none; }` in app.css, which is legitimate because <main tabindex=\"-1\"> is not keyboard "
            + "operable and SC 2.4.7 Focus Visible (Level AA) has no claim on it. This one is on `"
            + only.Selector + "` in " + only.Path + ": `" + only.Declaration + ";`. The `.catalog-state` "
            + "note in app.css already states why that precedent does not extend - it is focused "
            + "PROGRAMMATICALLY, by "
            + "the page, because the fetch failed, so the ring is the only thing telling a sighted user "
            + "where their keyboard now is. Read that comment before adding a second.");

        // The failure message above points a reader at a sentence in app.css. If that sentence goes, the
        // message is pointing at nothing, so it is pinned here rather than trusted to survive.
        Assert.Contains("precedent above does not extend to it", AppCss);
    }

    /// <summary>
    /// Whether a declaration turns a focus ring off. <c>outline-offset</c> is deliberately not matched: it
    /// moves a ring, it does not remove one, and <c>outline-offset: 0</c> is a perfectly good value.
    /// </summary>
    /// <remarks>
    /// Anchored at both ends, so <c>outline: 3px solid var(--accent)</c> cannot match on its first token
    /// and <c>outline: none !important</c> cannot escape on its last. The unit group covers
    /// <c>0</c>, <c>0px</c>, <c>0em</c> and <c>0%</c>, which all mean the same thing here.
    /// </remarks>
    private static bool IsOutlineSuppression(MotionDeclaration declaration) =>
        Regex.IsMatch(declaration.Declaration,
            @"^outline(-style|-width)?\s*:\s*(none|0[a-z%]*)(\s*!important)?$");

    /// <summary>
    /// No control's boundary is drawn in the decoration-only token.
    /// </summary>
    /// <remarks>
    /// SC 1.4.11 Non-text Contrast, Level AA - and <b>axe has no rule for it at all</b>, at any tag, so
    /// nothing in the browser gate's scan can see this. app.css's own header states the measurement: <c>--line</c>
    /// is 1.37:1 against <c>--bg</c> and FAILS 1.4.11, so it is for decoration only, and any border that is
    /// a control's sole boundary uses <c>--line-strong</c> at 3.89:1. The file also records that this went
    /// wrong once already: an earlier draft dropped the Try again button's border to <c>--line</c> while it
    /// carried <c>aria-disabled</c>, and with <c>background: transparent</c> that border is the control's
    /// only boundary, so for the whole of a retry the button had none a low-vision reader could find.
    /// The filter panel's search input and facet chips are where it creeps back.
    /// <para>
    /// <b>Two tokens that are NOT violations and must not become ones.</b> <c>.attribution</c>'s
    /// <c>border-top</c> and <c>.poster-placeholder</c>'s <c>border</c> both use <c>--line</c> deliberately:
    /// the first is a grouping cue on a footer, the second is a decorative box whose meaning is carried by
    /// the title beside it, and PosterTile.razor.css argues the second out of 1.4.11's scope in writing.
    /// Neither is a control, so neither is a subject here - and <c>.attribution</c>'s has a second job
    /// now: it is the live positive witness that keeps this scan from failing open on a token rename. See
    /// the comment beside it in the body.
    /// </para>
    /// <para>
    /// <b>The blind spot, recorded rather than hidden.</b> A text scan can only see the SELECTOR, so a
    /// control chosen by class - <c>.try-again</c>, <c>.clear-filters</c>, <c>#blazor-error-ui .dismiss</c> -
    /// is invisible to it unless the rule also carries an interactive state. That is exactly the shape the
    /// one real regression had. The gap is closed in a browser for two of the three, by
    /// <c>MovieLibrary.Web.A11y.ControlBoundaryTests</c>, which reads the computed border of every control
    /// the page actually renders and so does not care how it was selected: <c>.try-again</c> and
    /// <c>.dismiss</c> render there. <c>.clear-filters</c> does not, because that test loads <c>/</c> with no
    /// filter applied, so no browser check reads its border. Today that border comes from the base
    /// <c>button</c> rule, which this scan does see; an override under the class alone would pass both.
    /// </para>
    /// </remarks>
    [Fact]
    public void NoControlsBoundaryIsDrawnInTheDecorationOnlyToken()
    {
        var sheets = Stylesheets();

        // RE-MEASURED on 2026-12-28 at twenty-five, which is the twenty-four scoped sheets plus app.css.
        // The figure said twenty-three and the walk already returned twenty-four: the games wall's two
        // sheets went in without it being moved, and the game's own page makes twenty-five.
        // RE-MEASURED on 2026-12-29 at twenty-seven: the TV editor's sheet and the editor bar's.
        Assert.True(sheets.Count >= 27,
            "This rule found " + sheets.Count + " stylesheets. There are twenty-seven: app.css, seventeen scoped "
            + "component and page sheets in the web project and nine in the editor. Fewer means the glob stopped finding them.");

        var borders = sheets
            .SelectMany(sheet => Declarations(WithoutComments(sheet.Text))
                .Where(d => IsABorderDeclaration(d.Declaration) && NamesAControl(d.Selector))
                .Select(d => new { sheet.Path, d.Selector, d.Declaration }))
            .ToList();

        // Rule T1, by NAME and not by count: a count alone survives one subject being swapped for
        // another, and the whole failure this project keeps finding is a rule whose subjects quietly left.
        Assert.Contains(borders, b => b.Selector == ".pager button");
        Assert.Contains(borders, b => b.Selector.Contains("a.active", StringComparison.Ordinal));
        Assert.Contains(borders, b => b.Selector == ".skip-link:focus");

        Assert.True(borders.Count >= 4,
            "This rule found " + borders.Count + " border declaration(s) on a selector that names a "
            + "control. There are at least four - .pager button, .nav-links ::deep a.active, "
            + ".skip-link:focus and button:hover - so fewer means NamesAControl stopped matching and "
            + "the loop below passes over nothing. Found: "
            + string.Join("; ", borders.Select(b => b.Selector + " { " + b.Declaration + " }")));

        // A LIVE POSITIVE WITNESS for the token predicate, and without it this whole scan fails open on a
        // token rename. MEASURED: rename --line to --edge consistently through app.css and the scoped
        // sheets - a behavior-preserving refactor - and point .try-again's border at the renamed token.
        // UsesTheDecorationToken then matches nothing at all, because it matches the literal string
        // `var(--line)`; the loop below finds zero violations while the floor above is still satisfied,
        // since that floor counts border DECLARATIONS rather than token uses. The result is a green gate
        // over the exact 1.37:1 regression this rule exists to catch. The browser half in
        // ControlBoundaryTests missed the same rename for its own reason and now guards against it too.
        //
        // .attribution's border-top is the witness because it is a real, deliberate, documented and
        // NON-control use of the token - the footer grouping cue argued out of 1.4.11's scope in the
        // remarks above. It cannot be satisfied by a tree in which the token has been renamed away, which
        // is the one property a witness for this failure has to have.
        var witness = sheets
            .SelectMany(sheet => Declarations(WithoutComments(sheet.Text))
                .Where(d => d.Selector == ".attribution" && IsABorderDeclaration(d.Declaration))
                .Select(d => new { sheet.Path, d.Declaration }))
            .ToList();

        Assert.True(witness.Count == 1,
            "This rule found " + witness.Count + " border declaration(s) on `.attribution`, not the one "
            + "app.css carries at :234. That declaration is the live positive witness for the token "
            + "predicate below, so without exactly one of it nothing proves the predicate still matches "
            + "anything in this project. Found: "
            + string.Join("; ", witness.Select(w => w.Path + ": " + w.Declaration)));

        Assert.True(UsesTheDecorationToken(witness[0].Declaration),
            witness[0].Path + ": `.attribution { " + witness[0].Declaration + "; }` is this project's "
            + "one deliberate NON-control use of the decoration token, and UsesTheDecorationToken no "
            + "longer reads it as using one. The predicate therefore matches nothing in the tree as the "
            + "tree now spells it, and the loop below reports a clean pass whatever any control's border "
            + "is set to: the SC 1.4.11 Non-text Contrast (Level AA) scan has stopped running rather "
            + "than started passing. If --line has been renamed, update this predicate and "
            + "MovieLibrary.Web.A11y.ControlBoundaryTests' probe in the same change - both halves of the "
            + "gate miss a rename, and they miss it for different reasons.");

        foreach (var border in borders)
            Assert.True(!UsesTheDecorationToken(border.Declaration),
                border.Path + ": `" + border.Selector + " { " + border.Declaration + "; }` draws a "
                + "control's border in var(--line), which app.css measures at 1.37:1 against --bg and "
                + "records as FAILING SC 1.4.11 Non-text Contrast (Level AA). A border that is a control's "
                + "sole boundary uses var(--line-strong), 3.89:1, which is the token this file reserves "
                + "for exactly that. axe has no non-text-contrast rule, so nothing else in this repository "
                + "will catch it.");
    }

    /// <summary>Whether a declaration sets any part of a border.</summary>
    private static bool IsABorderDeclaration(string declaration) =>
        Regex.IsMatch(declaration, @"^border(-(top|right|bottom|left))?(-color|-width|-style)?\s*:");

    /// <summary>
    /// Whether a declaration's value reads the decoration-only token. The closing parenthesis is part of
    /// the pattern on purpose: <c>var(--line-strong)</c> starts with the same seven characters, and a
    /// prefix match would flag every correct boundary in the project.
    /// </summary>
    private static bool UsesTheDecorationToken(string declaration) =>
        Regex.IsMatch(declaration, @"var\(\s*--line\s*\)");

    /// <summary>
    /// Whether a selector names a control, as far as reading the selector can tell. Element names,
    /// <c>[role=button]</c>, and the interactive pseudo-classes - a rule written for a hover, a focus or a
    /// disabled state is a rule about something a user operates, whatever it is selected by.
    /// </summary>
    /// <remarks>
    /// The leading and trailing character classes stop a bare element name matching inside a longer
    /// identifier: without them <c>.attribution</c> and <c>.nav-links</c> would both look like the element
    /// <c>a</c>. See the class-selector blind spot in the remarks above for what this deliberately cannot
    /// see.
    /// </remarks>
    private static bool NamesAControl(string selector) =>
        Regex.IsMatch(selector,
            @"(?:^|[\s>+~,(])(?:a|button|input|select|textarea|summary)(?:[.#:\[\s>+~,)]|$)")
        || Regex.IsMatch(selector, @"\[role\s*=\s*[""']?button")
        || Regex.IsMatch(selector, @":(?:hover|focus|focus-visible|active|disabled|checked)\b")
        || selector.Contains("[aria-disabled", StringComparison.Ordinal);

    /// <summary>
    /// The three predicates above, over the forms this project actually contains. Rule T4: the rule is
    /// mutated, not the assertion, and a pure function is unit-tested directly - and rule T5: a rule that
    /// rejects the canonical form gets deleted, so every correct shape in the project is pinned as
    /// accepted here before the scan above is allowed to rely on it.
    /// </summary>
    [Theory]
    [InlineData("border: 2px solid var(--line-strong)", true)]
    [InlineData("border-top: 1px solid var(--line)", true)]
    [InlineData("border-color: var(--accent)", true)]
    [InlineData("border-width: 2px", true)]
    [InlineData("border-bottom: 3px solid var(--accent)", true)]
    [InlineData("border-radius: 6px", false)]
    [InlineData("border-top-left-radius: .375rem", false)]
    [InlineData("background: var(--line)", false)]
    [InlineData("outline: 3px solid var(--accent)", false)]
    public void IsABorderDeclarationReadsThePropertyAndNotTheValue(string declaration, bool expected) =>
        Assert.Equal(expected, IsABorderDeclaration(declaration));

    /// <summary>
    /// <c>var(--line-strong)</c> must NOT read as the decoration token: it shares its first seven
    /// characters, and every correct control boundary in the project uses it.
    /// </summary>
    [Theory]
    [InlineData("border: 2px solid var(--line)", true)]
    [InlineData("border-top: 1px solid var( --line )", true)]
    [InlineData("border: 2px solid var(--line-strong)", false)]
    [InlineData("border-color: var(--line-strong)", false)]
    [InlineData("border: 2px solid var(--accent)", false)]
    public void UsesTheDecorationTokenDoesNotMatchTheStrongToken(string declaration, bool expected) =>
        Assert.Equal(expected, UsesTheDecorationToken(declaration));

    /// <summary>
    /// What reading a selector can and cannot tell. The <c>false</c> rows from <c>.try-again</c> down are
    /// the blind spot, asserted rather than hidden: each is a class selector written for a control, this
    /// predicate cannot tell, and <c>MovieLibrary.Web.A11y.ControlBoundaryTests</c> is what covers the ones the
    /// app draws. If a later task teaches the predicate to see them, these rows are what to update.
    /// <c>.nav-toggle</c>'s own control went with the nav drawer; its row stays as one more class selector the
    /// predicate cannot see through.
    /// </summary>
    [Theory]
    [InlineData(".pager button", true)]
    [InlineData("a", true)]
    [InlineData(".nav-links ::deep a.active", true)]
    [InlineData("main p a[href=\"movies\"]", true)]
    [InlineData(".skip-link:focus", true)]
    [InlineData(".try-again:hover", true)]
    [InlineData("[role=\"button\"]", true)]
    [InlineData("input[type=\"search\"]", true)]
    [InlineData(":root :is(a, button):active", true)]
    [InlineData(".attribution", false)]
    [InlineData(".poster-placeholder", false)]
    [InlineData("#blazor-error-ui", false)]
    [InlineData("nav", false)]
    [InlineData(".nav-links", false)]
    [InlineData(".try-again", false)]
    [InlineData(".nav-toggle", false)]
    [InlineData("#blazor-error-ui .dismiss", false)]
    public void NamesAControlSeesElementsAndStatesButNotClasses(string selector, bool expected) =>
        Assert.Equal(expected, NamesAControl(selector));

    /// <summary>
    /// No media query in this project asks which way round the device is.
    /// </summary>
    /// <remarks>
    /// SC 1.3.4 Orientation, Level AA - and this is the cheap half. An orientation media query is the
    /// mechanism by which a stylesheet restricts content to one orientation, usually by hiding the page
    /// and showing a "please rotate your device" panel in its place, and there is no legitimate use of one
    /// in this app: every layout here is driven by the available WIDTH, which is what
    /// <c>(min-width: 48rem)</c> and <c>(max-width: 22.5rem)</c> ask, and a width query says nothing about
    /// which edge is up.
    /// <para>
    /// This is a text scan and so it cannot see an inline style, a utility class or a layout that simply
    /// collapses. <c>MovieLibrary.Web.A11y.OrientationTests</c> rotates the viewport under a booted page
    /// and compares what is on it, which is the half that measures the result.
    /// </para>
    /// </remarks>
    [Fact]
    public void NoStylesheetChangesWhatContentExistsWithTheOrientation()
    {
        var queries = Stylesheets()
            .SelectMany(sheet => Regex.Matches(WithoutComments(sheet.Text), @"@media[^{]*")
                .Select(m => new { sheet.Path, Query = Regex.Replace(m.Value, @"\s+", " ").Trim() }))
            .ToList();

        // Rule T1, and by name rather than by count: the three queries this project has are each pinned,
        // so one of them being deleted or rewritten shows up here instead of quietly shrinking the set the
        // loop below walks. The exact strings also record what each one asks about: the available WIDTH
        // (min-width, max-width), the POINTER (hover: hover) or the color MODE (forced-colors: active).
        // None of those is satisfied or unsatisfied by a rotation, which is the point; the rule below is
        // about the one query that would be, and it is correct on all of them.
        Assert.Contains(queries, q => q.Query == "@media (hover: hover)");
        Assert.Contains(queries, q => q.Query == "@media (forced-colors: active)");
        Assert.Contains(queries, q => q.Query == "@media (min-width: 48rem)");
        Assert.Contains(queries, q => q.Query == "@media (max-width: 22.5rem)");
        Assert.Contains(queries, q => q.Path.StartsWith(WebRoot.EditorPrefix, StringComparison.Ordinal));

        // The fourth thing a query here asks about: the SEGMENTS the viewport is made of, which is a
        // dual-screen phone's hinge. Not a rotation either -- a phone with one screen matches it in no
        // posture at all, and the three rules behind it move a gap and a track boundary rather than
        // hiding, reordering or restricting anything. TheFoldAwareRuleSplitsTheLayoutEvenly... holds them
        // to that.
        Assert.Contains(queries, q => q.Query == "@media (horizontal-viewport-segments: 2)");

        Assert.True(queries.Count >= 46,
            $"This rule found {queries.Count} media queries outside comments. There are 46: 6 in app.css, "
            + "33 in the web project's component sheets and 7 in the editor's (2 in EditorBar, 2 in "
            + "RecordForm, 1 in RecordLookup, 2 in Worklist), and later work only adds. The floor sat at 14 for a long time "
            + "while the real count grew to 37, so it could have lost twenty-three queries without saying "
            + "so; it is now the measured number, which is this file's convention everywhere else. Fewer "
            + "means the discovery stopped working and the loop below passes over nothing. Found: "
            + string.Join("; ", queries.Select(q => q.Path + ": " + q.Query)));

        foreach (var query in queries)
            Assert.True(!query.Query.Contains("orientation", StringComparison.OrdinalIgnoreCase),
                query.Path + ": `" + query.Query + "` branches on the display orientation. SC 1.3.4 "
                + "Orientation (Level AA) says content must not restrict its view and operation to a "
                + "single display orientation, and an orientation media query is how a stylesheet does "
                + "that. Every layout in this project is driven by the available width instead, which is "
                + "what (min-width:) and (max-width:) ask and which says nothing about which edge is up.");
    }

    // ================================================================== the component stylesheets

    private static readonly string TileCss = WebRoot.Read("Components", "PosterTile.razor.css");
    private static readonly string GridCss = WebRoot.Read("Components", "PosterGrid.razor.css");
    private static readonly string FacetCss = WebRoot.Read("Components", "FacetPanel.razor.css");

    /// <remarks>
    /// The clipping properties are banned by name. A two-line clamp holds roughly 30 to 35 characters at
    /// this column width in a semibold face, and real titles go to 49 -- with no link, no title attribute
    /// and no label on the tile, a sighted reader would have no way at all to read the rest, and the
    /// uncertain matches are precisely the records whose titles need reading. Forcing the SC 1.4.12 Text
    /// Spacing overrides makes it strictly worse, because fewer characters then fit on each line.
    /// min-height is required to be in em: the box is reserving two lines of THIS text, so a px floor
    /// stops being two lines the moment the reader changes the size. That is the em unit on its own
    /// merits; it is not what 1.4.12 is about, since a minimum simply grows.
    /// </remarks>
    [Fact]
    public void TheTileTitleWrapsRatherThanClipping()
    {
        var css = WithoutComments(TileCss);

        Assert.DoesNotContain("line-clamp", css);
        Assert.DoesNotContain("text-overflow", css);
        Assert.DoesNotMatch(@"overflow\s*:\s*hidden", css);
        Assert.Matches(@"\.tile-title\s*\{[^}]*min-height\s*:\s*[\d.]+em", css);
        // THIS USED TO ASSERT align-items: start ON .grid, which was the OPPOSITE of what the wall now
        // does. The owner asked on 2026-12-24 for the caption facts to line up across a row, and equal-
        // height rows are the precondition for that, so align-items: start had to go. The assertion is
        // rewritten rather than deleted, because what it was really protecting -- that the wall makes a
        // deliberate choice about row height instead of drifting into one -- is still worth a guard.
        // It now pins the mechanism that replaced it: six row tracks on the li, re-declared as subgrid.
        var grid = WithoutComments(GridCss);
        Assert.DoesNotMatch(@"align-items\s*:\s*start", grid);
        Assert.Matches(@"\.grid\s*>\s*li\s*\{[^}]*grid-row\s*:\s*span\s+6", grid);
        Assert.Matches(@"\.grid\s*>\s*li\s*\{[^}]*grid-template-rows\s*:\s*subgrid", grid);
    }

    /// <remarks>
    /// The franchise takes the year's quiet treatment, which is what "secondary font" means in an app with one
    /// font family. The WHOLE rule is matched, so an opacity, a nowrap or a reserved height added to it fails
    /// here as well as a changed color or size.
    /// <para>
    /// A second rule can undo the first, so every stylesheet is read for two more shapes: any declaration
    /// under a selector naming <c>.tile-franchise</c>, inside a media block or not, and a bare <c>span</c>
    /// selected straight after <c>.tile</c> or <c>.tile-body</c>, as a child or a descendant, setting what the
    /// franchise's treatment depends on. Other selectors that could reach the element are not looked for.
    /// </para>
    /// </remarks>
    /// <summary>
    /// The poster is placed in the wall's first row track and is NOT stretched to it.
    /// </summary>
    /// <remarks>
    /// <para>
    /// WITHOUT align-self: start THE POSTER OVERFLOWS ITS TRACK AND COVERS THE CAPTION. A grid item
    /// defaults to stretch, which takes its height from the row track; the poster is a replaced element
    /// whose height wants to come from its own width via aspect-ratio: 2 / 3, and the track's height
    /// wants to come from the item. Stretch makes that circular, the browser resolves the track without
    /// the ratio-derived height, the track collapses, and the image paints over the title and the meta
    /// row beneath it.
    /// </para>
    /// <para>
    /// ONLY THE BROWSER GATE SAW IT, and only in its one state with a real img: axe reported
    /// color-contrast INCOMPLETE on .tile-title and .tile-cert, "partially obscured by another element".
    /// The placeholder is a span with no intrinsic ratio, so the other 59 tiles and every other scanned
    /// state were clean. This test exists so that deleting the declaration fails in seconds rather than
    /// in a publish-and-scan cycle that nobody runs before tidying a line that looks redundant.
    /// </para>
    /// </remarks>
    /// <summary>
    /// Every byline fact is held on one line except the certification, which may wrap.
    /// </summary>
    /// <remarks>
    /// <para>
    /// NOWRAP ON THE CERTIFICATION IS A REFLOW FAILURE, MEASURED. The byline holds each fact whole so
    /// that "1h 50m" never breaks across lines, which is right for a handful of characters. A
    /// certification is a TMDB string and the longest are whole phrases; held nowrap, the gate's
    /// "Not Rated For Theatrical Exhibition" pushed the document to 614px against a 375px viewport at
    /// 200% text. SC 1.4.10 Reflow, Level AA -- the criterion the nowrap rule itself cites.
    /// </para>
    /// <para>
    /// THE BROWSER GATE ALREADY CATCHES THIS, in CertificationGateTests, and that is the test that found
    /// it. This one exists because that one costs a Release publish and a browser scan, which is not what
    /// anyone runs before deleting a line that looks like an inconsistency. Both legs are asserted: the
    /// general nowrap must stay, or every fact starts breaking, and the exception must stay with it.
    /// </para>
    /// </remarks>
    [Fact]
    public void TheCertificationIsTheOneBylineFactAllowedToWrap()
    {
        var film = WithoutComments(
            Stylesheets().Single(x => x.Path.EndsWith("FilmDetail.razor.css", StringComparison.Ordinal)).Text);

        Assert.Matches(@"\.film-byline\s*>\s*span\s*\{[^}]*white-space\s*:\s*nowrap", film);
        Assert.Matches(@"\.film-byline\s*>\s*\.film-cert\s*\{[^}]*white-space\s*:\s*normal", film);
        Assert.Matches(@"\.film-byline\s*>\s*\.film-cert\s*\{[^}]*overflow-wrap\s*:\s*anywhere", film);
    }

    [Fact]
    public void ThePosterIsPlacedInTheFirstTrackAndNotStretchedToIt()
    {
        var css = WithoutComments(TileCss);

        Assert.Matches(
            @"\.tile-body\s*>\s*img[^{]*\{[^}]*grid-row\s*:\s*1", css);
        Assert.Matches(
            @"\.tile-body\s*>\s*img[^{]*\{[^}]*align-self\s*:\s*start", css);
    }

    [Fact]
    public void TheTileFranchiseWearsTheYearsQuietTreatmentAndNothingElse()
    {
        var css = WithoutComments(TileCss);

        foreach (var name in new[] { "tile-year", "tile-franchise" })
            Assert.Matches(@"\." + name + @"\s*\{\s*color\s*:\s*var\(--dim\)\s*;\s*font-size\s*:\s*\.85rem\s*;\s*\}", css);

        var all = Stylesheets()
            .SelectMany(sheet => Declarations(WithoutComments(sheet.Text)).Select(d => (sheet.Path, Rule: d)))
            .ToList();

        Assert.Equal(
            // grid-row is PLACEMENT, not treatment, and it lives in its own rule precisely so this list
            // can stay exact. The point of the list is that the franchise never acquires a look of its
            // own; a track number says where the fact sits, not how it is dressed. Everything else still
            // fails here the moment it is added.
            ["Components/PosterTile.razor.css | grid-row: 3",
             "Components/PosterTile.razor.css | color: var(--dim)",
             "Components/PosterTile.razor.css | font-size: .85rem"],
            all.Where(d => Regex.IsMatch(d.Rule.Selector, @"\.tile-franchise(?![\w-])"))
               .Select(d => d.Path + " | " + d.Rule.Declaration));

        Assert.DoesNotContain(all, d =>
            Regex.IsMatch(d.Rule.Selector, @"\.tile(-body)?(:[\w-]+)*\s*[>\s]\s*span(?![\w.#:\[-])")
            && Regex.IsMatch(d.Rule.Declaration,
                @"^(color|font|font-size|opacity|white-space|overflow|text-overflow|height|min-height|max-height)\s*:"));
    }

    /// <remarks>
    /// <b>THE OWNER'S OWN SCORE IS THE FIRST CAPTION FACT WITH A RULE OF ITS OWN, and the colour is the
    /// half of this feature a markup test cannot see.</b> <c>PosterTileTests</c> holds the word "Your";
    /// nothing but this holds the gold, so deleting the declaration would leave his score in the caption's
    /// inherited <c>--dim</c>, indistinguishable from TMDB's, with the whole suite green.
    /// <para>
    /// MEASURED AGAINST <c>--bg</c> AND NEVER <c>--panel2</c>: the tile declares no background of its own,
    /// which is the correction this stylesheet's opening comment carries. <c>--accent</c> #f5c518 on
    /// <c>--bg</c> #0b0d12 is 11.92:1, recorded in app.css's token header, and the caption is .85rem =
    /// 13.6px, which is not large text, so the bar is SC 1.4.3's 4.5:1 and it clears it by a wide margin.
    /// SC 1.4.11 Non-text Contrast does not apply: this is text.
    /// </para>
    /// <para>
    /// IT IS THE EXISTING TOKEN AND NOT A NEW ONE. app.css's palette says a new colour token is against its
    /// own doctrine and already calls <c>--accent</c> "the rating yellow", and <c>RatingChoice.razor.css</c>
    /// fills his scored stars with the same token -- a second gold would show the same number in two golds
    /// one page apart (SC 3.2.4). The whole rule is matched, so a <c>white-space</c>, an
    /// <c>opacity</c> or a reserved height added to it fails here too.
    /// </para>
    /// <para>
    /// NO forced-colors RULE TRIES TO KEEP THE GOLD, and that absence is asserted. Letting it flatten to
    /// CanvasText is correct, because the WORD carries the meaning there -- the same ruling the badge block
    /// in this stylesheet already makes for its two variants.
    /// </para>
    /// <para>
    /// <b>THE SIBLING RULE IS PINNED WHOLE TOO, BECAUSE ONE DECLARATION ADDED TO IT KILLS THE GOLD WITHOUT
    /// TOUCHING ANYTHING ELSE THIS TEST READS.</b> <c>.tile-own-rating</c> beats the caption's
    /// <c>--dim</c> only because that colour is INHERITED from <c>.tile-meta</c>, and a declaration on the
    /// element itself beats an inherited value whatever its specificity. Move the colour down to
    /// <c>.tile-meta &gt; span</c> -- an ordinary tidy-up, since <c>.tile-meta</c> already declares one on
    /// the parent -- and it becomes a real contest, which the scoped
    /// <c>.tile-meta &gt; span[b-e4hbk2agnu]</c> wins at (0,2,1) against
    /// <c>.tile-own-rating[b-e4hbk2agnu]</c>'s (0,2,0). His score would then render dim on every RATED tile
    /// in the app, indistinguishable from TMDB's number, with no markup changed and nothing red. The
    /// assertions above cannot see that edit: they read only selectors naming <c>.tile-own-rating</c>. Nor
    /// can the franchise guard above, which matches <c>.tile</c> or <c>.tile-body</c> followed by a bare
    /// <c>span</c> -- "-meta" fails it -- and which bans <c>white-space</c>, the one property that
    /// legitimately belongs here. So the rule is matched WHOLE, the way the year's and the franchise's are
    /// above: a <c>color</c>, an <c>opacity</c> or a reserved height added to it fails here.
    /// </para>
    /// </remarks>
    [Fact]
    public void TheOwnersOwnScoreIsPaintedWithTheExistingAccentAndNothingElse()
    {
        var css = WithoutComments(TileCss);

        Assert.Matches(@"\.tile-own-rating\s*\{\s*color\s*:\s*var\(--accent\)\s*;\s*\}", css);
        Assert.Matches(@"\.tile-meta\s*>\s*span\s*\{\s*white-space\s*:\s*nowrap\s*;\s*\}", css);

        Assert.Equal(
            ["Components/PosterTile.razor.css | color: var(--accent)"],
            Stylesheets()
                .SelectMany(sheet => Declarations(WithoutComments(sheet.Text)).Select(d => (sheet.Path, Rule: d)))
                .Where(d => Regex.IsMatch(d.Rule.Selector, @"\.tile-own-rating(?![\w-])"))
                .Select(d => d.Path + " | " + d.Rule.Declaration));
    }

    /// <remarks>
    /// The greyed state is selected by the attribute, never by :disabled, because the button is never
    /// disabled -- see PosterGrid.Go for why. A :disabled rule here would be dead CSS that quietly
    /// legitimised going back to the attribute. opacity stays at 1: the state is carried by a color that
    /// passes contrast, and --dim on --panel2 is 5.43:1, which choosing aria-disabled makes load-bearing
    /// rather than spare, because the control is still focusable and so outside SC 1.4.3's exemption for
    /// an inactive component.
    /// <para>
    /// background-color is pinned too, and on this rule rather than only on the enabled one. app.css's
    /// <c>:root :is(a, button):active</c> sets a background-color at (0,2,1) and beats the plain
    /// <c>background</c> on <c>.pager button</c>, so without a background-color here a greyed button lit up
    /// on press while doing nothing at all. Not a conformance defect -- --dim on --line is 4.61:1, past
    /// SC 1.4.3's 4.5:1 -- which is exactly why it needs a test rather than a reviewer noticing.
    /// </para>
    /// </remarks>
    [Fact]
    public void TheGreyedPagerButtonIsSelectedByTheAttributeAndKeepsItsOpacity()
    {
        var css = WithoutComments(GridCss);

        Assert.Matches(@"\.pager button\[aria-disabled=""true""\]\s*\{[^}]*color\s*:\s*var\(--dim\)", css);
        Assert.Matches(@"\.pager button\[aria-disabled=""true""\]\s*\{[^}]*opacity\s*:\s*1", css);
        Assert.Matches(
            @"\.pager button\[aria-disabled=""true""\]\s*\{[^}]*background-color\s*:\s*var\(--panel2\)", css);
        Assert.DoesNotContain(":disabled", css);
    }

    /// <remarks>
    /// The buttons read --touch rather than repeating its value, so a change to the token moves them with
    /// it. Deliberately NOT a conformance assertion about the number: 44x44 is SC 2.5.5 Target Size
    /// (Enhanced), Level AAA, and the criterion this project is held to is SC 2.5.8 Target Size (Minimum),
    /// Level AA, at 24x24. The rendered size is measured in a browser; this only pins that the declaration
    /// is there and that nobody wrote 44px twice.
    /// </remarks>
    [Fact]
    public void ThePagerButtonsReadTheTouchTokenRatherThanRepeatingItsValue()
    {
        var css = WithoutComments(GridCss);

        Assert.Matches(@"\.pager button\s*\{[^}]*min-width\s*:\s*var\(--touch\)", css);
        Assert.Matches(@"\.pager button\s*\{[^}]*min-height\s*:\s*var\(--touch\)", css);
        Assert.DoesNotContain("44px", css);
        Assert.Matches(@"\.pager button\s*\{[^}]*border\s*:\s*2px solid var\(--line-strong\)", css);
    }

    /// <remarks>
    /// Two halves, and which is which matters. SC 1.4.10 Reflow requires the content to be presentable at
    /// 320 CSS px with no two-dimensional scrolling; it does NOT require two columns -- one column is the
    /// canonical Reflow outcome and is fully conformant. The two-column floor is a HOUSE RULE about
    /// density -- and since 2026-12-25 the base auto-fill rule is what delivers it, not a hard count.
    /// <para>
    /// This remark used to end "the breakpoint also has to join cleanly to the auto-fill rule, or a third
    /// cramped column appears on a 360px phone", and the rule below pinned repeat(2, 1fr) inside the query
    /// on that basis. MEASURED 2026-12-25, the premise was false: auto-fill gives two columns at 361px
    /// unaided and a third track first fits at 392px, so the declaration was pinning something that was
    /// never needed -- and `1fr` meaning minmax(auto, 1fr) made it the only auto track minimum on the wall.
    /// PosterGrid.razor.css records the readings. What is pinned now is the SHAPE that replaced it: the
    /// query still exists and still carries the narrow gutter, and it declares no track. The absence is the
    /// half worth pinning, because it is what stops the count coming back.
    /// </para>
    /// The COUNT is asserted where a count can be observed, in ReflowTests' browser pass.
    /// </remarks>
    [Fact]
    public void TheNarrowestWidthGetsTwoColumnsWhichIsAHouseRuleAndNotReflow()
    {
        var css = WithoutComments(GridCss);

        Assert.Matches(@"\.grid\s*\{[^}]*grid-template-columns\s*:\s*repeat\(auto-fill,\s*minmax\(7rem,\s*1fr\)\)", css);
        Assert.Matches(@"@media \(max-width:\s*22\.5rem\)\s*\{\s*\.grid\s*\{[^}]*gap\s*:\s*\.5rem", css);
        Assert.DoesNotMatch(
            @"@media \(max-width:\s*22\.5rem\)\s*\{\s*\.grid\s*\{[^}]*grid-template-columns", css);
    }

    [Fact]
    public void TheTileWallKeepsNoListBulletsAndNoDefaultListPadding()
    {
        // list-style: none is what makes role="list" in the markup load-bearing rather than redundant:
        // WebKit drops list semantics from a list styled this way, and again from a grid container.
        var css = WithoutComments(GridCss);

        Assert.Matches(@"\.grid\s*\{[^}]*list-style\s*:\s*none", css);
        Assert.Matches(@"\.grid\s*\{[^}]*padding\s*:\s*0", css);
    }

    // ================================================================ the facet panel's stylesheet

    /// <remarks>
    /// R-O. iOS Safari zooms the page when a field whose COMPUTED font size is under 16px takes focus, and that
    /// zoom breaks reflow. The declaration is max(16px, 1rem) and not 1rem alone, because 1rem is 14px for a
    /// reader who has set a smaller default. Both fields are pinned: the select zooms the same way.
    /// </remarks>
    [Fact]
    public void TheSearchBoxAndTheSelectAreNeverUnderSixteenPixelsSoIosDoesNotZoomOnFocus()
    {
        var css = WithoutComments(FacetCss);

        Assert.Matches(@"input\[type=""search""\],\s*select\s*\{[^}]*font-size\s*:\s*max\(16px,\s*1rem\)", css);
    }

    [Fact]
    public void EveryFacetControlReadsTheTouchTokenAndDrawsItsBoundaryInTheStrongToken()
    {
        var css = WithoutComments(FacetCss);

        // The LABEL is the tap target for a checkbox or a radio, and the field itself for the other two.
        Assert.Matches(@"\.options label\s*\{[^}]*min-width\s*:\s*var\(--touch\)", css);
        Assert.Matches(@"\.options label\s*\{[^}]*min-height\s*:\s*var\(--touch\)", css);
        Assert.Matches(@"input\[type=""search""\],\s*select\s*\{[^}]*min-height\s*:\s*var\(--touch\)", css);
        Assert.Matches(@"input\[type=""search""\],\s*select\s*\{[^}]*border\s*:\s*2px solid var\(--line-strong\)", css);
        Assert.DoesNotContain("44px", css);

        // The native box inside the label is rem, so it grows with the reader's own text size.
        Assert.Matches(@"input\[type=""checkbox""\],\s*input\[type=""radio""\]\s*\{[^}]*width\s*:\s*1\.5rem", css);
    }

    /// <remarks>
    /// The cross-task rule: hover styles live inside @media (hover: hover), because on a touch screen :hover
    /// sticks after the tap and the control stays in its hover state until something else is tapped. Read over
    /// EVERY stylesheet and not only the new one, so the next one added is held to it too. Rule T1: the scan names
    /// the rules it must find, because a parser that stopped seeing :hover would loop over nothing and pass.
    /// </remarks>
    [Fact]
    public void NoHoverRuleSitsOutsideTheHoverMediaQueryInAnyStylesheet()
    {
        var hovers = Stylesheets()
            .SelectMany(sheet => Declarations(WithoutComments(sheet.Text))
                .Where(d => d.Selector.Contains(":hover", StringComparison.Ordinal))
                .Select(d => new { sheet.Path, d.Context, d.Selector }))
            .ToList();

        // The look, and its hover, are the base button rule's now; .try-again and .clear-filters inherit
        // both, and so does every fluent-button -- which is why the selector names it too. Zero-match guard
        // as much as a contract: a rename that lost the base hover would otherwise leave this vacuous.
        Assert.Contains(hovers, h => h.Selector == "button:hover, fluent-button:hover");
        Assert.Contains(hovers, h => h.Path == "Components/FacetPanel.razor.css");

        Assert.All(hovers, h => Assert.True(
            h.Context.Contains("@media (hover: hover)", StringComparison.Ordinal),
            h.Path + ": `" + h.Selector + "` is a hover rule outside @media (hover: hover). On a touch screen "
            + ":hover sticks after the tap."));
    }

    [Fact]
    public void ThePanelsStylesheetIsDiscoveredAndTheBaseButtonRuleCarriesTheTokensTheNoMatchStateInherits()
    {
        Assert.Contains("Components/FacetPanel.razor.css", Stylesheets().Select(s => s.Path));

        var css = WithoutComments(AppCss);

        // .clear-filters no longer declares the look: it inherits it from the bare button rule, which is
        // where the same three tokens .try-again reads now live.
        //
        // THE SELECTOR IS COMPARED, NOT PATTERN-MATCHED, and that is the fix to a real hole. This read
        // `(?<![\w.#-])button\s*\{` against the whole sheet, and the lookbehind only refuses a character
        // welded to the word -- a SPACE is not in that set, so any descendant rule ending in `button {`
        // (`.pager button {`, `.foo button {`) satisfied a guard whose whole subject is the BARE base rule.
        // The tokens would then be pinned on some other rule while the base rule carried none of them, and
        // every button in the app would render the browser's own look with this test green.
        //
        // The base section above also has a bare `button { border-radius: 0 }`, which is the reboot and not
        // the look, so the look is the one bare-button rule that sets a minimum width. Filtering to it would
        // let a third bare rule through unseen, so the rest are pinned too: the only bare button rule that is
        // not the look is that border-radius.
        // THE LOOK'S SELECTOR IS `button, fluent-button` SINCE THE EDITOR'S CONTROLS BECAME FLUENT, and the
        // reboot's is still the bare `button`. Both exact strings are accepted here and nothing else is, so
        // a descendant rule ending in `button {` still cannot stand in for either.
        var bareButtons = Regex.Matches(css, @"([^{}]+)\{([^{}]*)\}")
            .Where(m => Regex.Replace(m.Groups[1].Value, @"\s+", " ").Trim() is "button" or "button, fluent-button")
            .Select(m => m.Groups[2].Value)
            .ToList();
        var baseButton = Assert.Single(bareButtons.Where(body => Regex.IsMatch(body, @"min-width\s*:")).ToList());
        var rebootButton = Assert.Single(bareButtons.Where(body => !Regex.IsMatch(body, @"min-width\s*:")).ToList());
        Assert.Equal("border-radius:0;", Regex.Replace(rebootButton, @"\s+", ""));

        Assert.Matches(@"min-width\s*:\s*var\(--touch\)", baseButton);
        Assert.Matches(@"min-height\s*:\s*var\(--touch\)", baseButton);
        Assert.Matches(@"border\s*:\s*2px solid var\(--line-strong\)", baseButton);
        Assert.Matches(@"\.no-match p\s*\{[^}]*line-height\s*:\s*1\.5", css);
    }

    // ============================================================= the hinge on a dual-screen phone

    /// <summary>
    /// The hinge token is defined ONLY where there is a hinge, and every env() it is built from carries a
    /// fallback.
    /// </summary>
    /// <remarks>
    /// <b>Both halves fail silently, which is why they are asserted rather than reviewed.</b> A --seam in
    /// the main :root block would widen the gap of two layouts on every ordinary phone and monitor, where
    /// the subtraction resolves to 0 and the max() hands back 1.5rem -- no visible change, and the token
    /// would then be a thing the layouts could read unconditionally, which is exactly the shape that makes
    /// a later reader delete the query. An env() with NO fallback is worse than that: it is invalid at
    /// computed-value time, so the declaration it sits in is dropped and --seam is never defined at all.
    /// Measured in Chromium 156, and app.css records the measurement.
    /// <para>
    /// The env() scan covers every stylesheet in both projects rather than app.css alone, because the next
    /// safe-area or segment rule will be written wherever it is needed.
    /// </para>
    /// </remarks>
    [Fact]
    public void TheHingeTokenIsDefinedOnlyInsideTheFoldQueryAndEveryEnvCallCarriesAFallback()
    {
        var fold = Regex.Match(
            WithoutComments(AppCss),
            @"@media\s*\(horizontal-viewport-segments:\s*2\)\s*\{(?<body>(?:[^{}]|\{[^{}]*\})*)\}");

        Assert.True(fold.Success,
            "app.css defines no @media (horizontal-viewport-segments: 2) block. That query is where --seam "
            + "is measured from the two viewport segments, and the two layouts that read it fall back to "
            + "the gap they already had - so a dual-screen phone with this page spanned across both "
            + "screens gets a column cut in half by the hinge and nothing says why.");

        Assert.Matches(
            @":root\s*\{\s*--seam\s*:\s*max\(1\.5rem,\s*calc\(env\(viewport-segment-left 1 0,\s*0px\)"
            + @"\s*-\s*env\(viewport-segment-right 0 0,\s*0px\)\)\)\s*;?\s*\}",
            fold.Groups["body"].Value);

        Assert.DoesNotContain("--seam", Root());

        foreach (var (path, text) in Stylesheets())
            foreach (var call in Regex.Matches(WithoutComments(text), @"env\([^)]*\)").Cast<Match>())
                Assert.True(call.Value.Contains(',', StringComparison.Ordinal),
                    path + ": `" + call.Value + "` names an environment variable with no fallback. Without "
                    + "one the declaration is invalid at computed-value time in a browser that does not "
                    + "know the variable, which drops the whole declaration rather than the one value.");
    }

    /// <summary>
    /// Both fold-aware rules split their layout into two EQUAL columns, read the hinge from the token, come
    /// after the width query they override, and change nothing else.
    /// </summary>
    /// <remarks>
    /// <b>Equal tracks are the whole mechanism.</b> .content is centered with the same gutter on both sides,
    /// so the midpoint of its content box is the midpoint of the viewport, which is the middle of the
    /// hinge; two equal tracks separated by exactly the seam put one track boundary against each edge of
    /// the gap. A 17rem or 14rem first track -- which is what each layout has at the width a spanned dual
    /// screen reports -- puts the hinge through the middle of the second column instead.
    /// <para>
    /// <b>ORDER, because both rules win on nothing but source order.</b> A fold rule and the width rule it
    /// overrides both weigh one class, so a fold rule written above its width query would be beaten by it
    /// at every width a spanned phone actually reports.
    /// </para>
    /// <para>
    /// <b>And nothing is hidden or reordered.</b> SC 1.3.4 Orientation is why the sibling rule above bans
    /// an orientation query outright; a segment query is not one -- a phone with no fold matches it in no
    /// posture -- but the same reasoning applies to what the rule is allowed to DO. The declarations are
    /// held to the two that move the division, so a later display:none or order: 2 fails here.
    /// </para>
    /// </remarks>
    [Theory]
    [InlineData("Pages", "Movies.razor.css", ".movies-layout", "@media (min-width: 64rem)")]
    [InlineData("Pages", "FilmDetail.razor.css", ".film-art", "@media (min-width: 48rem)")]

    // AND THE TWO THE SERIES SIDE GAINED when the owner asked on 2026-12-01 that the two walls and the
    // two record pages stop being two designs. Each is its film-side twin's rule, at its twin's
    // breakpoint, so the fold is handled the same way on all four -- which is the whole reason these
    // rows are in one theory rather than four tests.
    [InlineData("Pages", "Tv.razor.css", ".tv-layout", "@media (min-width: 64rem)")]
    [InlineData("Pages", "Games.razor.css", ".games-layout", "@media (min-width: 64rem)")]
    [InlineData("Pages", "ShowDetail.razor.css", ".show-art", "@media (min-width: 48rem)")]

    // AND THE EPISODE PAGE, which is the third record page and takes the record pages' own breakpoint. A
    // row here is the only thing that makes a new record page's fold rule failable: the sheet-wide rules
    // in this file read every stylesheet by glob, and this one is per-file by design, so a page added
    // without a row of its own is a page this theory reads as covered while never opening.
    [InlineData("Pages", "EpisodeDetail.razor.css", ".episode-art", "@media (min-width: 48rem)")]
    public void TheFoldAwareRuleSplitsTheLayoutEvenlyAfterTheWidthRuleAndHidesNothing(
        string folder, string file, string selector, string overridden)
    {
        var css = WithoutComments(WebRoot.Read(folder, file));
        var fold = Regex.Match(
            css, @"@media\s*\(horizontal-viewport-segments:\s*2\)\s*\{(?<body>(?:[^{}]|\{[^{}]*\})*)\}");

        Assert.True(fold.Success,
            file + " has no @media (horizontal-viewport-segments: 2) rule, so " + selector + " keeps the "
            + "columns it has at this width when the page is spanned across a dual-screen phone and the "
            + "hinge falls inside one of them.");

        var body = fold.Groups["body"].Value;
        Assert.Matches(Regex.Escape(selector) + @"\s*\{", body);
        Assert.Matches(@"grid-template-columns\s*:\s*minmax\(0,\s*1fr\)\s+minmax\(0,\s*1fr\)\s*;", body);
        Assert.Matches(@"column-gap\s*:\s*var\(--seam,\s*1\.5rem\)\s*;", body);

        var declarations = Regex.Matches(body, @"(?<property>[a-z-]+)\s*:").Cast<Match>()
            .Select(m => m.Groups["property"].Value).Where(p => p != "minmax").ToList();

        Assert.Equal(["grid-template-columns", "column-gap"], declarations);

        var widthRule = css.IndexOf(overridden, StringComparison.Ordinal);
        Assert.True(widthRule >= 0, file + " no longer contains " + overridden + ", which the fold rule is "
            + "placed after in order to beat it. If that query was renamed, move the fold rule with it.");

        Assert.True(fold.Index > widthRule,
            file + ": the fold rule is written ABOVE " + overridden + ". Both weigh one class, so the "
            + "later one wins - and a spanned dual screen is wide enough to match that width query, which "
            + "would then put its own first track back and the hinge through a column.");
    }

    /// <summary>
    /// The heart over a poster has a TWO-TONE boundary, and the pair still clears 3:1 against any artwork.
    /// </summary>
    /// <remarks>
    /// SC 1.4.11 Non-text Contrast, Level AA. Every other control in this app sits on a known token, so its
    /// boundary is measured once and the number written beside it. The favorite control on a tile is the one
    /// exception in the whole project: it is absolutely positioned over a POSTER, and a poster can be any
    /// color at all, so no single boundary token can be promised 3:1 against what is behind it.
    /// <para>
    /// What can be promised is a PAIR. Two tones far enough apart cannot BOTH be within 3:1 of the same
    /// color, so one of them is always visible whatever the artwork. This recomputes that floor from the
    /// tokens rather than trusting the ratio written in the stylesheet's comment: the worst case for a pair
    /// is the luminance at the geometric mean of theirs, and the assertion is that both tones still read 3:1
    /// there. A palette change that quietly narrowed the pair would otherwise leave sixty controls with a
    /// boundary nobody can find, and <b>nothing in the browser gate can see it</b> -- axe has no rule for
    /// SC 1.4.11, and no rule at all for a contrast against an image.
    /// </para>
    /// <para>
    /// It also pins the plate as OPAQUE. A scrim -- an rgba fill, a backdrop-filter, an opacity -- would put
    /// the control's own contrast back at the mercy of the artwork underneath, which is exactly what the
    /// two-tone pair exists to escape, and an opacity additionally turns axe's color-contrast check into an
    /// INCOMPLETE, which <c>AxeScan.IncompleteIsAFailure</c> counts as a failure.
    /// </para>
    /// </remarks>
    [Fact]
    public void TheHeartOverAPosterCarriesATwoToneBoundaryThatClearsThreeToOneAgainstAnyArtwork()
    {
        var css = WithoutComments(WebRoot.Read("Components", "FavoriteButton.razor.css"));

        // CONTEXT AND NOT Selector. Declarations() reports the innermost selector, and the forced-colors
        // block at the foot of that file restates these same selectors -- so filtering on Selector would
        // collect the author-mode declarations and the forced-colors ones under one name. Context carries
        // the at-rule, so each read below is of the unconditional rule alone.
        var disc = Declarations(css).Where(d => d.Context == ".tile-fav::before").ToList();
        var glyph = Declarations(css).Where(d => d.Context == ".tile-fav-heart").ToList();
        var pressed = Declarations(css)
            .Where(d => d.Context == ".tile-fav[aria-pressed=\"true\"] .tile-fav-heart").ToList();

        Assert.True(disc.Count > 0 && glyph.Count > 0 && pressed.Count > 0,
            "FavoriteButton.razor.css no longer declares the disc and both glyph states unconditionally. "
            + "The disc is what makes this control measurable at all - it is the only opaque thing between "
            + "the heart and an arbitrary poster - so if those selectors were renamed, rename them here.");

        // THE DISC'S EDGE IS THE ONLY BOUNDARY IN THIS APP THAT MEETS AN ARBITRARY COLOR. A pair of tones
        // guarantees, against the worst colour either can meet, the square root of the pair's own ratio.
        var fill = Tone(disc, "background", "disc");
        var rim = Tone(disc, "border", "disc rim");

        var floor = WorstCaseAgainstAnyColor(Token(rim), Token(fill));
        var ratio = floor.ToString("0.00", System.Globalization.CultureInfo.InvariantCulture);

        Assert.True(floor >= 3.0,
            "The disc is --" + fill + " with a --" + rim + " rim, and the worst artwork colour leaves both "
                + "at " + ratio + ":1 - under the 3:1 SC 1.4.11 Non-text Contrast asks of a control's visual "
                + "boundary. The pair has to be far enough apart that nothing can sit within 3:1 of both: "
                + "(--txt, --bg) is 16.16:1 and floors at 4.02:1, which is why the rim is --txt. A RED rim "
                + "was considered and rejected here - (--fav, --bg) is 5.16:1 and floors at 2.27:1 - and no "
                + "fill choice rescues it, because the floor is a property of the pair's separation alone. "
                + "Nothing in the browser gate can catch this: axe has no rule for 1.4.11, let alone for "
                + "contrast against an image.");

        // AND THE GLYPH IS MEASURED AGAINST THE DISC, never against the poster. That is the whole dividend
        // of having a disc: the state indicator sits on a known tone instead of an arbitrary one.
        var ink = Tone(glyph, "stroke", "glyph at rest");
        var inked = Contrast(Token(ink), Token(fill));

        Assert.True(inked >= 3.0,
            "--" + ink + " on the --" + fill + " disc is "
                + inked.ToString("0.00", System.Globalization.CultureInfo.InvariantCulture)
                + ":1, under the 3:1 SC 1.4.11 asks of the graphic that indicates a control's state.");

        // THE PRESSED STATE IS THE SAME INK IN BOTH SLOTS, and stroke: none is the obvious way to write it.
        // An SVG stroke is CENTRED on the path, so dropping it shrinks the pressed silhouette by half the
        // stroke width and the shape flinches on every toggle. Same stroke, identical outline, and the cue
        // is purely the interior fill.
        Assert.Equal(ink, Tone(pressed, "fill", "pressed glyph"));
        Assert.Equal(ink, Tone(pressed, "stroke", "pressed glyph"));

        // NO paint-order: stroke, AND THIS IS THE TRAP IT LOOKS LIKE A FIX FOR. Paint order stroke paints
        // the stroke first and lets the fill repaint its inner half, halving the rim rather than
        // solidifying it. A review of this control recommended it; it is backwards.
        Assert.DoesNotContain(Declarations(css), d => Regex.IsMatch(d.Declaration, @"^paint-order\s*:"));

        // THE DISC IS SIZED IN PIXELS AND NEVER IN rem. --touch is 44px and the glyph is 22px, so a rem
        // here would be the one dimension tracking the root font size: at 1.5x it is a 48px disc in a 44px
        // box, spilling onto the poster and breaking every focus-ring measurement in the file.
        var width = Assert.Single(disc, d => d.Declaration.StartsWith("width", StringComparison.Ordinal));
        Assert.Matches(@"^width\s*:\s*\d+px$", width.Declaration);

        // AND THE RING TURNS INWARD ONTO THE DISC. app.css's one ring is drawn two pixels OUTSIDE every
        // control, which on this one is artwork. A positive offset here would put the project's only
        // unmeasurable focus ring back, and SC 2.4.7 Focus Visible is Level AA.
        var ring = Assert.Single(
            Declarations(css).ToList(), d => d.Context == ".tile-fav:focus-visible");

        Assert.Matches(@"^outline-offset\s*:\s*-\d", ring.Declaration);

        // AND AN INWARD RING HAS TO BE PAINTED ABOVE THE DISC IT IS AIMED AT, WHICH IS NOT FREE. An
        // element's outline is painted in that element's OWN phase, beneath its absolutely positioned
        // descendants -- so this ring was drawn under the disc and the control shipped a whole redesign
        // with no visible focus indicator. Computed style cannot see it: the outline reads 3px solid
        // var(--accent) throughout, which is why FocusVisibleTests walked this very control and passed.
        // Two declarations answer it and only together. isolation: isolate makes the button a stacking
        // context; z-index: -1 then drops the disc to the one layer inside it that is below the button's
        // own outline. Either alone restores the defect, and a bare z-index: -1 with no context to sit in
        // is worse than the defect -- it puts the disc behind an ancestor's background and the heart
        // loses the backdrop this whole test is about.
        var button = Declarations(css).Where(d => d.Context == ".tile-fav").ToList();

        Assert.True(
            button.Any(d => Regex.IsMatch(d.Declaration, @"^isolation\s*:\s*isolate$"))
            && disc.Any(d => Regex.IsMatch(d.Declaration, @"^z-index\s*:\s*-1$")),
            "The ring is pulled inward onto the disc, so the disc must be painted BELOW it: .tile-fav "
                + "needs isolation: isolate and .tile-fav::before needs z-index: -1. Without both, the "
                + "outline is still computed and still reported by every style-reading test, and no "
                + "reader ever sees it - SC 2.4.7 Focus Visible, Level AA, failed by paint order alone.");
    }

    /// <summary>
    /// An unmarked heart is hidden until pointed at, and every way back to it is declared.
    /// </summary>
    /// <remarks>
    /// <para>
    /// <b>Hiding a control that keeps its place in the tab order is one declaration away from a Level A
    /// failure</b>, so this reads every reveal the stylesheet owes. The hide itself must be
    /// <c>opacity</c>: <c>display</c>, <c>visibility</c> and a zero size each drop the button out of the
    /// tab order or the accessibility tree, which leaves a pointer as the only way to favorite a title --
    /// SC 2.1.1 Keyboard, Level A. The hide must sit inside <c>@media (hover: hover)</c>, because a
    /// device that cannot hover could never reveal it.
    /// </para>
    /// <para>
    /// <b>And the value is 0 or 1 and never between.</b> A partial opacity composites the disc's --txt
    /// rim with the poster behind it, so the rim's colour becomes artwork-dependent and the square-root
    /// floor computed by the two-tone test above stops describing anything on screen. Softening the fade
    /// is the obvious edit and it is the one this assertion exists to stop.
    /// </para>
    /// </remarks>
    [Fact]
    public void AnUnmarkedHeartIsRevealedByEveryPointerAndByFocus()
    {
        var css = WithoutComments(WebRoot.Read("Components", "FavoriteButton.razor.css"));

        // THE HIDE, AND IT IS opacity. Named explicitly rather than by absence, so that a future
        // display: none reads as a failure here instead of as a silently passing test.
        var hide = Assert.Single(
            Declarations(css).ToList(),
            d => Regex.IsMatch(d.Declaration, @"^opacity\s*:\s*0$"));

        Assert.Contains("aria-pressed", hide.Selector, StringComparison.Ordinal);
        Assert.Contains("@media (hover: hover)", hide.Context, StringComparison.Ordinal);
        Assert.DoesNotMatch(@"\.tile-fav[^{]*\{[^}]*(display\s*:\s*none|visibility\s*:\s*hidden)", css);

        // EVERY FRAME THAT CAN REVEAL IT. This component has no selector for "my positioned ancestor",
        // so the five are named by hand in the stylesheet and named again here: a call site with a frame of
        // its own that forgets one renders hearts no mouse can ever bring back. FIVE FRAMES AND SEVEN CALL
        // SITES is not an error in either number -- the three walls all render their hearts inside
        // PosterTile's .tile, so a fourth wall would need nothing added here and the episode page and the
        // game page each did.
        foreach (var frame in
                 new[] { ".tile", ".film-poster-frame", ".show-poster-frame", ".episode-still-frame",
                         ".game-box-frame" })
            Assert.Contains(frame + ":hover .tile-fav", css, StringComparison.Ordinal);

        // FOCUS REVEALS IT, AND IT MUST BE :focus-visible RATHER THAN :focus. The owner asked that an
        // unmarked heart disappear when the pointer moves off, and a press leaves the button FOCUSED:
        // under plain :focus, unmarking a favorite and moving away left the empty heart on screen for
        // good. :focus-visible says no to a mouse press and yes to the keyboard, which is the ask and
        // the reveal both. The regex pins the hyphen so a later edit back to :focus fails here.
        Assert.Matches(@"\.tile-fav:focus-visible\s*\{\s*opacity\s*:\s*1", css);
        Assert.DoesNotMatch(@"\.tile-fav:focus\s*\{", css);

        // AND A TOUCHSCREEN LAPTOP GETS IT BACK. That machine matches (hover: hover), so the hide
        // applies, and a finger has no hover to undo it with: the tap would land on an invisible button
        // over the poster. (hover: none) does not describe it; any-pointer: coarse does.
        Assert.Contains("@media (any-pointer: coarse)", css, StringComparison.Ordinal);

        // AND THE RESTORE WINS ON SOURCE ORDER ALONE, WHICH THE STYLESHEET USED TO DENY. The hide and the
        // restore are the IDENTICAL selector -- .tile-fav[aria-pressed="false"] on both -- so both are
        // (0,2,0), and a media query adds no specificity. The comment there claimed the restore "carries
        // the attribute so it outranks the hide", which was never true of an attribute the hide carries
        // too. Reordering the two blocks is the plausible tidy-up, and it would leave an invisible 44x44
        // button over every poster corner on a touchscreen laptop, silent in every computed style.

        // ONE HOVER BLOCK, AND THAT IS WHAT MAKES THE ORDER ASSERTION BELOW MEAN ANYTHING. It compares the
        // coarse block against IndexOf("@media (hover: hover)") -- the FIRST such block -- so on its own a
        // SECOND (hover: hover) block added after the coarse one and carrying the hide would satisfy it
        // while the control stayed invisible. RatingChoice.razor.css already has two such blocks, so the
        // shape is not hypothetical; it has just not reached this file. Pinning the count to one makes the
        // first block the only block, which is the cheap way to close that without indexing declaration
        // text that could appear more than once.
        Assert.Single(Regex.Matches(css, @"@media\s*\(hover:\s*hover\)"));

        Assert.True(
            css.IndexOf("@media (any-pointer: coarse)", StringComparison.Ordinal)
                > css.IndexOf("@media (hover: hover)", StringComparison.Ordinal),
            "The hide and the restore are the identical selector at (0,2,0) and a media query adds no "
                + "specificity, so the restore wins only because it comes later in the file. Reordering "
                + "the two blocks puts an invisible 44x44 button over every poster corner on a "
                + "touchscreen laptop, with nothing in any computed style to say why.");

        // 0 OR 1 AND NOTHING BETWEEN - see the remarks.
        Assert.All(
            Regex.Matches(css, @"opacity\s*:\s*([^;}]+)").Select(m => m.Groups[1].Value.Trim()),
            value => Assert.True(value is "0" or "1",
                "`opacity: " + value + "` composites the disc's rim with the poster behind it, which is "
                    + "exactly what the two-tone floor cannot survive. The heart is painted or it is not."));
    }

    /// <summary>
    /// The rating tooltip is revealed on hover, on focus, AND on a coarse pointer, and those three routes
    /// are the only visible text the control has.
    /// </summary>
    /// <remarks>
    /// EVERY OTHER WORD IN THAT CONTROL IS CLIPPED. The legend naming the group is
    /// <c>.visually-hidden</c> because the owner asked for the caption above the stars to go, and the
    /// digit beside each star is <c>.visually-hidden</c> because it is the radio's accessible NAME rather
    /// than a label anyone was meant to read. What is left on screen is ten identical stars, so the
    /// tooltip saying "7/10" is the whole of what a sighted reader can get the control to tell them --
    /// SC 3.3.2 Labels or Instructions, Level A, rests on these three declarations and nothing else.
    /// Delete one and the rule it belonged to fails silently: the stars still render, still score, still
    /// pass every markup and DOM assertion in the suite, and simply stop saying which star is which for
    /// one whole class of pointer.
    /// <para>
    /// THE COARSE RULE IS PLAIN <c>:focus</c> AND THAT IS NOT THE SLIP IT LOOKS LIKE. The heart two
    /// tests up is the opposite choice for the opposite reason, and this file asserts both: there,
    /// <c>:focus-visible</c> stops a mouse press pinning a revealed heart open; here, a touch screen
    /// matches neither <c>(hover: hover)</c> nor <c>:focus-visible</c>, so a finger would have no route
    /// to the tip at all. The media query fences it to coarse pointers, so no mouse reaches it and the
    /// heart's ruling stands untouched.
    /// </para>
    /// <para>
    /// <b>AND THE HOVER ROUTE IS IN A BLOCK OF ITS OWN, which it was not and which was a LEVEL A
    /// DEFECT.</b> It used to share <c>@media (hover: hover) and (forced-colors: none)</c> with the two
    /// preview rules, and that second condition is the preview's alone: the preview is a fill-COLOUR cue
    /// that forced colors flattens, while <c>visibility</c> is not a forced property at all. Swept in
    /// with them, the tip was withheld from a forced-colors reader using a MOUSE -- the keyboard route is
    /// <c>:focus-visible</c> and the remaining <c>:focus</c> route is fenced to coarse pointers, so that
    /// reader was left with the ten unlabelled stars this test exists to prevent. The assertion that was
    /// here could not see it: <c>(hover: hover) and (forced-colors: none)</c> CONTAINS
    /// <c>@media (hover: hover)</c>, so a substring check on the context passed over the defect for as
    /// long as it existed. That is why the check below is a DoesNotContain and not a tighter Contains.
    /// </para>
    /// </remarks>
    [Fact]
    public void TheRatingTooltipIsRevealedByHoverByFocusAndByACoarsePointer()
    {
        var css = WithoutComments(WebRoot.Read("Components", "RatingChoice.razor.css"));
        var shown = Declarations(css)
            .Where(d => Regex.IsMatch(d.Declaration, @"^visibility\s*:\s*visible$"))
            .ToList();

        // THE HIDE IS visibility AND NOT display: none, and it is named rather than assumed. A tip set
        // display: none is not laid out, so it has no height to reserve space for and the row's margin-top
        // would be measuring nothing; the reveal would then overlap the poster above it.
        var hidden = Assert.Single(
            Declarations(css).ToList(),
            d => Regex.IsMatch(d.Declaration, @"^visibility\s*:\s*hidden$"));
        Assert.Equal(".rating-tip", hidden.Selector);

        // THE KEYBOARD ROUTE, outside every media query so no device query can withhold it.
        var keyboard = Assert.Single(shown, d => d.Selector.Contains(":focus-visible", StringComparison.Ordinal));
        Assert.DoesNotContain("@media", keyboard.Context, StringComparison.Ordinal);

        // THE POINTER ROUTE, fenced behind (hover: hover) so a tap cannot leave a tip stuck open.
        var pointer = Assert.Single(shown, d => d.Selector.Contains(":hover", StringComparison.Ordinal));
        Assert.Contains("@media (hover: hover)", pointer.Context, StringComparison.Ordinal);

        // AND NOT FENCED BEHIND FORCED COLORS WITH IT, which is a regression case and not a tidiness
        // rule. This rule sat inside `(hover: hover) and (forced-colors: none)` for several builds,
        // alongside the preview rules that belong there, and the assertion above passed the whole time
        // because that context contains `@media (hover: hover)` as a substring. What it cost is in the
        // remarks: a forced-colors reader with a MOUSE had no route to the only visible text this
        // control has, which is this test's own Level A criterion failing for one whole mode.
        Assert.DoesNotContain("forced-colors", pointer.Context, StringComparison.Ordinal);

        // AND THE TOUCH ROUTE: plain :focus, and only where no mouse can reach it.
        var touch = Assert.Single(
            shown,
            d => Regex.IsMatch(d.Selector, @":focus(?!-)") && d.Context.Contains("any-pointer: coarse"));
        Assert.Contains("@media (any-pointer: coarse)", touch.Context, StringComparison.Ordinal);

        Assert.Equal(3, shown.Count);
    }

    /// <summary>
    /// A chip's remove control is hidden only where a pointer can hover, and every way back to it is
    /// declared.
    /// </summary>
    /// <remarks>
    /// <b>The third instance of the house's hide-and-reveal, and a browser cannot see two of its legs.</b>
    /// <c>ListChoicesFocusTests</c> measures what a mouse and a finger get. What no page the gate opens can
    /// show is that the hide is FENCED to <c>(hover: hover)</c> -- a device with a fine pointer and no
    /// hover, which this gate never opens, would otherwise have the x invisible for good, SC 2.1.1
    /// Keyboard, Level A -- and that the restore comes LATER IN THE FILE than the hide, which is the only
    /// reason it wins: both are <c>(0,1,0)</c> and a media query adds no specificity. <b>The heart is in
    /// exactly the same position, which this remark used to deny.</b> It said the heart's restore "carries
    /// <c>[aria-pressed="false"]</c> and outranks its hide on specificity" - but its HIDE carries that
    /// attribute too, so those two are the identical selector at <c>(0,2,0)</c> and source order is the
    /// whole mechanism there as well. <c>AnUnmarkedHeartIsRevealedByEveryPointerAndByFocus</c> now pins
    /// that order for the same reason this test pins this one. A reorder is silent in every computed
    /// style, in both files.
    /// </remarks>
    [Fact]
    public void AChipsRemoveControlIsHiddenOnlyWhereAPointerCanHoverAndIsRevealedByHoverFocusAndAFinger()
    {
        var css = WithoutComments(WebRoot.Read("Components", "ListChoices.razor.css"));

        // THE HIDE, AND IT IS opacity. Named explicitly rather than by absence, so a future display: none
        // reads as a failure here instead of as a silently passing test.
        var hide = Assert.Single(
            Declarations(css).ToList(),
            d => Regex.IsMatch(d.Declaration, @"^opacity\s*:\s*0$"));

        Assert.Contains(".list-chip-remove", hide.Selector, StringComparison.Ordinal);
        Assert.Contains("@media (hover: hover)", hide.Context, StringComparison.Ordinal);
        Assert.DoesNotMatch(
            @"\.list-chip-remove[^{]*\{[^}]*(display\s*:\s*none|visibility\s*:\s*hidden)", css);

        // THE CHIP REVEALS IT, not the button itself: the pointer cannot reach a 44x44 invisible box
        // without having crossed the element that paints it.
        Assert.Contains(".list-chips li:hover .list-chip-remove", css, StringComparison.Ordinal);

        // AND PLAIN :focus, WITH THE HYPHEN PINNED THE OTHER WAY ROUND FROM THE HEART'S. ListChoices moves
        // focus to a NEIGHBOURING chip's remove button on every press; a mouse-initiated move matches no
        // keyboard heuristic, so under :focus-visible the app would put focus on a control at opacity 0 --
        // no glyph and no ring, because opacity composites the outline too. The stylesheet says why at
        // greater length, and RatingChoice makes the same divergence for its own tip.
        Assert.Matches(@"\.list-chip-remove:focus\s*\{\s*opacity\s*:\s*1", css);
        Assert.DoesNotMatch(@"\.list-chip-remove:focus-visible", css);

        Assert.Contains("@media (any-pointer: coarse)", css, StringComparison.Ordinal);

        // ONE HOVER BLOCK, which is what makes the order assertion below bite -- see the heart's test for
        // why the IndexOf form alone could be satisfied by a second block carrying the hide.
        Assert.Single(Regex.Matches(css, @"@media\s*\(hover:\s*hover\)"));

        Assert.True(
            css.IndexOf("@media (any-pointer: coarse)", StringComparison.Ordinal)
                > css.IndexOf("@media (hover: hover)", StringComparison.Ordinal),
            "The restore and the hide are both (0,1,0) and a media query adds no specificity, so the "
                + "restore wins only because it comes later in the file. Reordering the two blocks hides "
                + "every x on a touchscreen laptop, with nothing in any computed style to say why.");

        // 0 OR 1 AND NOTHING BETWEEN. A half-painted control is the obvious softening and is the one thing
        // this rule may never become.
        Assert.All(
            Regex.Matches(css, @"opacity\s*:\s*([^;}]+)").Select(m => m.Groups[1].Value.Trim()),
            value => Assert.True(value is "0" or "1",
                "`opacity: " + value + "` is a half-painted control: the x is painted or it is not."));
    }

    /// <summary>
    /// Exactly three things in this app are revealed by hover or by focus, and the inventory is pinned so
    /// that a fourth cannot appear unnoticed.
    /// </summary>
    /// <remarks>
    /// <b>THIS IS A LOCKSTEP DETECTOR AND NOT A STYLE RULE.</b> SC 1.4.13 Content on Hover or Focus is
    /// Level AA, and <c>MovieLibrary.Web.A11y.FocusVisibleTests</c> carries the project's reasoning about
    /// which of these reveals the criterion governs and why. That reasoning is prose, so nothing makes it
    /// false when the tree changes under it -- and it HAD gone false: it was written when the app had no
    /// reveal at all, and three arrived without a single test failing. This test is the failure that
    /// paragraph needed. It asserts no opinion about whether a reveal conforms; it asserts only that the
    /// set has not changed, and its message sends the reader to the paragraph that must be re-reasoned.
    /// <para>
    /// The scan reads <c>visibility: visible</c> and <c>opacity: 1</c> under a <c>:hover</c> or
    /// <c>:focus</c> selector, which is every mechanism this project uses to reveal something. A reveal
    /// written some third way -- <c>display</c>, <c>clip-path</c>, a custom property -- would escape it,
    /// and that is a known hole rather than a hidden one: the two mechanisms in use are pinned, and the
    /// day a third is chosen this test is where to add it.
    /// </para>
    /// <para>
    /// <b>THREE THINGS, SIX DECLARATIONS AND FOUR FRAMES ARE THREE DIFFERENT NUMBERS, and the one in this
    /// test's name counts REVEALED ELEMENTS.</b> Those are <c>.tile-fav</c>, <c>.list-chip-remove</c> and
    /// <c>.rating-tip</c>; the six pinned strings are the declarations behind them, because the heart is
    /// revealed by two of them and the tip by three. The episode page's marks added
    /// <c>.episode-still-frame:hover .tile-fav</c> to the heart's own selector list on 2026-12-20, which
    /// changed one pinned STRING and moved neither count: a fourth FRAME revealing the heart is not a
    /// fourth THING revealed, and the SC 1.4.13 ruling recorded for <c>.tile-fav</c> covers it with nothing
    /// altered but its reach. A fourth ELEMENT is still the event this test exists to catch, and that one
    /// would move the name too.
    /// </para>
    /// </remarks>
    [Fact]
    public void ExactlyThreeThingsAreRevealedByHoverOrFocus()
    {
        var sheets = Stylesheets();

        // RE-MEASURED on 2026-12-28 at twenty-five, which is the twenty-four scoped sheets plus app.css.
        // The figure said twenty-three and the walk already returned twenty-four: the games wall's two
        // sheets went in without it being moved, and the game's own page makes twenty-five.
        // RE-MEASURED on 2026-12-29 at twenty-seven: the TV editor's sheet and the editor bar's.
        Assert.True(sheets.Count >= 27,
            "This rule found " + sheets.Count + " stylesheets. There are twenty-seven: app.css, seventeen scoped "
            + "component and page sheets in the web project and nine in the editor. Fewer means the glob "
            + "stopped finding them and the inventory below is empty rather than true.");

        var revealed = sheets
            .SelectMany(s => Declarations(WithoutComments(s.Text))
                .Where(d => Regex.IsMatch(d.Selector, @":hover|:focus"))
                .Where(d => Regex.IsMatch(d.Declaration, @"^(?:visibility\s*:\s*visible|opacity\s*:\s*1)$"))
                // RemoveEmptyEntries, AND IT IS NOT OPTIONAL. A selector list spans several lines, so
                // Selector holds a newline and an indent between its parts. String.Split() with no
                // arguments splits on each whitespace CHARACTER and KEEPS the empty strings between
                // them, so a plain Join put THREE spaces after every comma and the expectation below
                // could never match. Collapsing here is what makes the pinned strings read as CSS, and
                // it lets a reindent of the stylesheet -- which carries no meaning -- leave them alone.
                .Select(d => s.Path + " :: " + string.Join(
                    " ", d.Selector.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries))))
            .OrderBy(x => x, StringComparer.Ordinal)
            .ToList();

        var expected = new[]
        {
            "Components/FavoriteButton.razor.css :: .tile-fav:focus-visible",
            "Components/FavoriteButton.razor.css :: .tile:hover .tile-fav, .film-poster-frame:hover "
                + ".tile-fav, .show-poster-frame:hover .tile-fav, .episode-still-frame:hover .tile-fav, "
                + ".game-box-frame:hover .tile-fav",
            "Components/ListChoices.razor.css :: .list-chips li:hover .list-chip-remove, "
                + ".list-chip-remove:focus",
            "Components/RatingChoice.razor.css :: .rating-options input:focus ~ .rating-tip",
            "Components/RatingChoice.razor.css :: .rating-options input:focus-visible ~ .rating-tip",
            "Components/RatingChoice.razor.css :: .rating-options label:hover .rating-tip",
        };

        // THE MESSAGE IS THE POINT OF THIS TEST. An Assert.Equal diff would print the two sets and say
        // nothing about what to do with them; what a developer who has just added a fourth reveal needs
        // is the address of the prose that now has to be re-reasoned.
        static string Show(IReadOnlyList<string> set) => set.Count == 0 ? "none" : string.Join(" | ", set);

        var arrived = revealed.Except(expected, StringComparer.Ordinal).ToList();
        var gone = expected.Except(revealed, StringComparer.Ordinal).ToList();

        // DUPLICATES ARE COUNTED SEPARATELY, because Except is set-based and would not see them. A
        // second rule with the same selector and the same declaration -- which is what a careless re-add
        // looks like, and is exactly the shape the hoist in RatingChoice.razor.css left behind -- leaves
        // both differences empty while the list grows. The Assert.Equal below would still fail, but with
        // a bare collection diff and none of the message this test exists to print. This was the one
        // mutation that bypassed it.
        var duplicated = revealed
            .GroupBy(x => x, StringComparer.Ordinal)
            .Where(g => g.Count() > 1)
            .Select(g => g.Key + " (x" + g.Count() + ")")
            .ToList();

        Assert.True(arrived.Count == 0 && gone.Count == 0 && duplicated.Count == 0,
            "The set of things this app reveals on hover or focus has CHANGED, and SC 1.4.13 Content on "
            + "Hover or Focus is Level AA. Arrived: " + Show(arrived) + ". Gone: " + Show(gone)
            + ". Declared twice: " + Show(duplicated) + ". "
            + "Nothing here says the change is wrong -- this is a lockstep detector, not a style rule. "
            + "Re-reason the SC 1.4.13 paragraph in MovieLibrary.Web.A11y.FocusVisibleTests' remarks: it "
            + "rules, per revealed element, on Dismissable, Hoverable and Persistent, it records the "
            + "heart's live Dismissable failure and the open decision behind it, and it is prose that "
            + "nothing else in either suite makes false. Then update this expectation.");

        Assert.Equal(expected, revealed);
    }

    /// <summary>
    /// The token one declaration paints with, e.g. <c>bg</c> from <c>fill: var(--bg)</c>.
    /// </summary>
    /// <remarks>
    /// A LITERAL COLOR IS REJECTED rather than read. The floor this feeds is computed from app.css's own
    /// palette, so a hex written straight into the component sheet would be measured once here and then
    /// never move when the palette did -- the exact silent drift this rule exists to catch.
    /// </remarks>
    private static string Tone(IReadOnlyList<MotionDeclaration> rule, string property, string what)
    {
        var declaration = Assert.Single(rule, d => Regex.IsMatch(d.Declaration, "^" + property + @"\s*:"));
        var token = Regex.Match(declaration.Declaration, @"var\(--(?<name>[a-z-]+)\)");

        Assert.True(token.Success,
            "The " + what + "'s " + property + " is `" + declaration.Declaration + "`, which names no token.");

        return token.Groups["name"].Value;
    }

    /// <summary>
    /// A token's hex, read from app.css's <c>:root</c> so the pair below is measured from the palette itself.
    /// </summary>
    private static string Token(string name)
    {
        var m = Regex.Match(Root(), @"--" + Regex.Escape(name) + @"\s*:\s*(?<hex>#[0-9a-fA-F]{6})\s*;");
        Assert.True(m.Success, "app.css's :root has no six-digit hex for --" + name + ".");
        return m.Groups["hex"].Value;
    }

    /// <summary>
    /// The contrast both of two tones still have against the WORST color either could be placed on.
    /// </summary>
    /// <remarks>
    /// A color's contrast against one tone rises as it moves away from that tone's luminance, so the hardest
    /// color for a PAIR is the one where the two ratios meet. Writing the two ratios equal and solving gives
    /// a relative luminance at the geometric mean of the tones' own offset luminances, and the shared ratio
    /// there is the floor: anything else behind the control leaves one of the two tones further away and so
    /// easier to see. The 0.05 is WCAG's own term in the contrast formula.
    /// </remarks>
    private static double WorstCaseAgainstAnyColor(string first, string second)
    {
        var low = Math.Min(Luminance(first), Luminance(second)) + 0.05;
        var high = Math.Max(Luminance(first), Luminance(second)) + 0.05;

        return Math.Sqrt(low * high) / low;
    }

    /// <summary>The WCAG contrast ratio between two six-digit hex colors.</summary>
    private static double Contrast(string first, string second)
    {
        var low = Math.Min(Luminance(first), Luminance(second)) + 0.05;
        var high = Math.Max(Luminance(first), Luminance(second)) + 0.05;

        return high / low;
    }

    /// <summary>WCAG relative luminance of a six-digit hex color.</summary>
    private static double Luminance(string hex)
    {
        var channels = new[] { 1, 3, 5 }
            .Select(i => Convert.ToInt32(hex.Substring(i, 2), 16) / 255.0)
            .Select(c => c <= 0.03928 ? c / 12.92 : Math.Pow((c + 0.055) / 1.055, 2.4))
            .ToList();

        return (0.2126 * channels[0]) + (0.7152 * channels[1]) + (0.0722 * channels[2]);
    }

    /// <summary>
    /// Does one rule block carry the whole house button look? Every token is read in each spelling a
    /// browser obeys, because a copy is a copy whichever way it is written: <c>!important</c> after the
    /// value, the border shorthand in any order, the border as three longhands, and
    /// <c>background-color</c> for <c>background</c>. TWO OF THREE IS NOT A COPY -- see the measured
    /// reason in the caller.
    /// </summary>
    private static bool CarriesTheButtonLook(string body)
    {
        var bg = Regex.IsMatch(body, @"(?<![\w-])background(-color)?\s*:\s*transparent\s*(!important)?\s*(;|$)");
        var txt = Regex.IsMatch(body, @"(?<![\w-])color\s*:\s*var\(--txt\)\s*(!important)?\s*(;|$)");

        // The shorthand in any order, then the longhand spelling of the same three values.
        var border =
            Regex.IsMatch(
                body,
                @"(?<![\w-])border\s*:\s*(?=[^;}]*\b2px\b)(?=[^;}]*\bsolid\b)"
                + @"(?=[^;}]*var\(--line-strong\))[^;}]*(;|$)")
            || (Regex.IsMatch(body, @"(?<![\w-])border-width\s*:\s*2px\s*(!important)?\s*(;|$)")
                && Regex.IsMatch(body, @"(?<![\w-])border-style\s*:\s*solid\s*(!important)?\s*(;|$)")
                && Regex.IsMatch(body, @"(?<![\w-])border-color\s*:\s*var\(--line-strong\)\s*(!important)?\s*(;|$)"));

        return bg && txt && border;
    }

    /// <summary>
    /// Rule T4 and T5 over this predicate: every spelling of the copy that a browser would honour is
    /// pinned as accepted, and the near-misses that must stay accepted-as-not-a-copy are pinned as
    /// rejected. The first row is the one real carrier, <c>app.css: button</c>, verbatim.
    /// </summary>
    [Theory]
    [InlineData("background: transparent; color: var(--txt); border: 2px solid var(--line-strong);", true)]
    [InlineData("background: transparent !important; color: var(--txt); border: 2px solid var(--line-strong);", true)]
    [InlineData("background-color: transparent; color: var(--txt); border: 2px solid var(--line-strong);", true)]
    [InlineData("background: transparent; color: var(--txt); border: solid 2px var(--line-strong);", true)]
    [InlineData("background: transparent; color: var(--txt); border: var(--line-strong) solid 2px !important;", true)]
    [InlineData(
        "background: transparent; color: var(--txt); border-width: 2px; border-style: solid;"
        + " border-color: var(--line-strong);",
        true)]
    [InlineData("border: 2px solid var(--line-strong); color: var(--txt); background: transparent", true)]
    [InlineData("background: transparent; color: var(--txt);", false)]
    [InlineData("color: var(--txt); border: 2px solid var(--line-strong);", false)]
    [InlineData("background: transparent; color: var(--txt); border: 2px dotted var(--line-strong);", false)]
    [InlineData("background: transparent; color: var(--txt); border: 3px solid var(--line-strong);", false)]
    [InlineData("background: transparent; color: var(--txt); border: 12px solid var(--line-strong);", false)]
    [InlineData("background: transparent; color: var(--txt); border: 2px solid var(--line);", false)]
    [InlineData("background: transparent; color: var(--txt); border-width: 2px; border-style: solid;", false)]
    [InlineData("background: var(--panel); color: var(--txt); border: 2px solid var(--line-strong);", false)]
    [InlineData("background: transparent; background-color: var(--txt); border: 2px solid var(--line-strong);", false)]
    public void CarriesTheButtonLookReadsEverySpellingOfTheCopyAndNoNearMiss(string body, bool expected) =>
        Assert.Equal(expected, CarriesTheButtonLook(body));

    /// <remarks>
    /// The house button look belongs to the base `button` rule and to nothing else. It was written
    /// five times before, across two projects -- .try-again and .clear-filters, .nav-toggle, the RecordForm
    /// block and .worklist-close in the Editor project -- and the page that declared none of it is how that
    /// was noticed: twelve browser-default buttons one page away. Stylesheets() reads both projects. A sixth
    /// copy is a sixth place to keep true, so this refuses one.
    /// </remarks>
    [Fact]
    public void TheButtonLookIsDeclaredInExactlyOnePlace()
    {
        // Rule-block-wise, not adjacency-wise: a block carries the look when it holds all three
        // declarations in any order with anything between them, and the blocks are counted across
        // every stylesheet, so a second copy inside app.css itself is refused as well as a copy elsewhere.
        //
        // EACH TOKEN IS MATCHED IN EVERY SPELLING A BROWSER OBEYS, which is the fix to three ways a real
        // sixth copy walked past the old patterns. (a) `!important` after the value: `background:
        // transparent !important` failed `\s*(;|$)` and was not a copy to this test, though it is the most
        // aggressive copy there is. (b) The border shorthand reordered: `border: solid 2px
        // var(--line-strong)` is the same computed border and `2px\s+solid` never saw it, so the tokens are
        // now required as a SET inside the one declaration rather than in that sequence. (c) The border
        // written as longhands: three declarations with the same three values, which the shorthand pattern
        // cannot see at all. `background-color` is accepted beside `background` for the same reason.
        //
        // A PARTIAL COPY IS DELIBERATELY NOT FLAGGED, and the reason is measured rather than assumed: a
        // two-of-three rule fires on TEN blocks that are legitimately shaped this way -- among them
        // `input[type="search"], select`, `.list-add-panel .list-name`, `.pager button`, `.page-size
        // select`, `.worklist-row` and `#blazor-error-ui .dismiss` -- because inputs and selects share the
        // house boundary with buttons by design while setting their own background. Two of three is the
        // house, not a copy of the button; all three is the copy.
        var carriers = Stylesheets()
            .SelectMany(s => Regex.Matches(WithoutComments(s.Text), @"([^{}]+)\{([^{}]*)\}")
                .Select(m => (s.Path, Selector: Regex.Replace(m.Groups[1].Value.Trim(), @"\s+", " "), Body: m.Groups[2].Value)))
            .Where(b => CarriesTheButtonLook(b.Body))
            .Select(b => $"{b.Path}: {b.Selector}")
            .Order(StringComparer.Ordinal)
            .ToList();

        // THE SELECTOR IS PART OF THE ASSERTION, and it names two elements now. A fluent-button is not a
        // button, so `button` alone stopped reaching the editor's four controls the moment they became
        // Fluent -- measured as 32px tall with a painted background. Widening this rule was the fix; a copy
        // in the component's own sheet would have been the sixth copy this test exists to refuse. Pinned
        // with the selector spelled out so that dropping fluent-button here fails rather than passing.
        Assert.True(
            carriers is ["wwwroot/css/app.css: button, fluent-button"],
            "The button look (transparent background, var(--txt) color, 2px solid var(--line-strong) border) belongs to the one base `button, fluent-button` rule in wwwroot/css/app.css, but rule blocks carrying all three were: "
            + (carriers.Count == 0 ? "none" : string.Join("; ", carriers)) + ".");
    }

    /// <remarks>
    /// <b>`hidden` only hides while nothing outranks the browser's own rule, and bUnit cannot see CSS.</b>
    /// The add panel declares <c>display: flex</c>, which beats the user agent's <c>[hidden]</c>
    /// <c>display: none</c>. The panel's own <c>.list-add-panel[hidden]</c> rule closes it, and does so
    /// without help; the global <c>[hidden] {display: none !important}</c> in app.css's base section
    /// (a rule taken over from Bootstrap's reboot) closes it as well, redundantly. The component test
    /// asserts the attribute and would pass with the panel permanently visible. This test pins the panel's
    /// own rule, so that the panel does not rest on the global one: delete the rule and the panel is closed only for as long as some
    /// global [hidden] rule exists, with every other test green.
    /// </remarks>
    [Fact]
    public void TheClosedAddPanelDoesNotRestOnTheGlobalHiddenRule()
    {
        var css = WithoutComments(WebRoot.Read("Components", "ListChoices.razor.css"));

        // THE REASON: the panel's own display value is what beats [hidden].
        Assert.Matches(@"\.list-add-panel\s*\{[^}]*display\s*:\s*flex", css);

        // THE REMEDY, and not an !important: a plain rule on the same element and attribute outranks the
        // class alone by specificity, which is all that is needed.
        Assert.Matches(@"\.list-add-panel\[hidden\]\s*\{[^}]*display\s*:\s*none\s*;?\s*\}", css);
    }

    /// <remarks>
    /// A refused name must not be shown by a colour swap or by bold text alone (SC 1.4.1). The box changes
    /// SHAPE: a thicker border in a different style. aria-invalid is what says it to a screen reader, and
    /// is asserted in the component test; this is the half only a stylesheet can hold.
    /// </remarks>
    [Fact]
    public void AnInvalidNameBoxChangesItsBorderAndNotJustItsColour()
    {
        var css = WithoutComments(WebRoot.Read("Components", "ListChoices.razor.css"));

        var rule = Regex.Match(css, @"\.list-name\[aria-invalid=""true""\]\s*\{(?<body>[^}]*)\}");

        Assert.True(rule.Success, "No rule styles the invalid name box.");
        Assert.Matches(@"border-width\s*:\s*[3-9]px", rule.Groups["body"].Value);
        Assert.Matches(@"border-style\s*:\s*(?!solid)\w+", rule.Groups["body"].Value);
        Assert.DoesNotMatch(@"(?<!border-)color\s*:", rule.Groups["body"].Value);
    }

    /// <remarks>
    /// The lists page's own name box is refused by the same two store rules, so it gets the same shape
    /// change: scoped CSS does not travel, so the rule is declared in that page's stylesheet as well.
    /// </remarks>
    [Fact]
    public void AnInvalidNameBoxOnTheListsPageChangesItsBorderAndNotJustItsColour()
    {
        var css = WithoutComments(WebRoot.Read("Pages", "Lists.razor.css"));

        var rule = Regex.Match(css, @"\.list-name\[aria-invalid=""true""\]\s*\{(?<body>[^}]*)\}");

        Assert.True(rule.Success, "No rule styles the invalid name box on the lists page.");
        Assert.Matches(@"border-width\s*:\s*[3-9]px", rule.Groups["body"].Value);
        Assert.Matches(@"border-style\s*:\s*(?!solid)\w+", rule.Groups["body"].Value);
        Assert.DoesNotMatch(@"(?<!border-)color\s*:", rule.Groups["body"].Value);
    }

    /// <remarks>
    /// The two invalid-box rules are duplicated on purpose (scoped CSS does not travel between a page and a
    /// component), so nothing but this keeps them one design. Only the DECLARATIONS are compared: the
    /// selectors differ by design.
    /// </remarks>
    [Fact]
    public void TheTwoInvalidNameBoxRulesDeclareTheSameBorder()
    {
        string Border(string file, string folder)
        {
            var css = WithoutComments(WebRoot.Read(folder, file));
            var body = Regex.Match(css, @"\.list-name\[aria-invalid=""true""\]\s*\{(?<body>[^}]*)\}").Groups["body"].Value;
            var width = Regex.Match(body, @"border-width\s*:\s*(?<v>[^;]+)").Groups["v"].Value.Trim();
            var style = Regex.Match(body, @"border-style\s*:\s*(?<v>[^;]+)").Groups["v"].Value.Trim();
            Assert.True(width.Length > 0 && style.Length > 0, $"{file} declares no border on the invalid name box.");
            return $"{width} {style}";
        }

        Assert.Equal(Border("ListChoices.razor.css", "Components"), Border("Lists.razor.css", "Pages"));
    }

    // ---- The reboot rules app.css took over, so that deleting Bootstrap changed no pixel ----

    /// <summary>
    /// app.css with comments removed and ALL whitespace removed, so a rule is compared by its tokens and
    /// not by how it is wrapped. Each rule is searched for as <c>}</c> followed by the compacted rule, so a rule at
    /// the very start of the text would not be found. None is: the visually-hidden rules open the file and every
    /// rule below follows one of them.
    /// </summary>
    private static string CompactAppCss() =>
        Regex.Replace(WithoutComments(AppCss), @"\s+", "");

    // The text is Bootstrap 5.3.3's own, minus the declarations the comment at the top of the base section
    // says are left out and with the resolved value of the three body tokens it names written in. The reliance groups the browser probe demonstrated are in the committed record,
    // accessibility/bootstrap-removal-measurement.md; a row is not necessarily one of them. Some are copied for parity with no measured
    // difference behind them (the tap highlight inside the body row, [hidden], and the prefixed
    // file-upload button), and the KEPT FOR PARITY list in the base-section comment in app.css is the
    // record of which and why, so this comment names no count. The scroll-behavior row is NOT one of
    // them: the toggle run measured it going smooth -> auto on html.
    public static TheoryData<string, string> RebootGroups => new()
    {
        { "box-sizing on everything", "*,::after,::before{box-sizing:border-box;}" },
        { "body margin, line-height, text-size-adjust and tap highlight",
          "body{margin:0;font-size:1rem;font-weight:400;line-height:1.5;-webkit-text-size-adjust:100%;-webkit-tap-highlight-color:transparent;}" },
        { "heading margins, weight and line-height", "h1,h2,h3,h4,h5,h6{margin-top:0;margin-bottom:.5rem;font-weight:500;line-height:1.2;}" },
        { "h1 fluid size", "h1{font-size:calc(1.375rem+1.5vw);}" },
        { "h2 fluid size", "h2{font-size:calc(1.325rem+.9vw);}" },
        { "heading sizes at 1200px", "@media(min-width:1200px){h1{font-size:2.5rem;}h2{font-size:2rem;}}" },
        { "paragraph margins", "p{margin-top:0;margin-bottom:1rem;}" },
        { "list padding", "ol,ul{padding-left:2rem;}" },
        { "dt weight", "dt{font-weight:700;}" },
        { "dd margins", "dd{margin-bottom:.5rem;margin-left:0;}" },
        { "image and svg alignment", "img,svg{vertical-align:middle;}" },
        { "label display", "label{display:inline-block;}" },
        { "form controls inherit the font", "button,input,optgroup,select,textarea{margin:0;font-family:inherit;font-size:inherit;line-height:inherit;}" },
        { "button and select text-transform", "button,select{text-transform:none;}" },
        { "button radius", "button{border-radius:0;}" },
        { "button outline without keyboard focus", "button:focus:not(:focus-visible){outline:0;}" },
        { "button appearance", "[type=button],[type=reset],[type=submit],button{-webkit-appearance:button;}" },
        { "button cursor", "[type=button]:not(:disabled),[type=reset]:not(:disabled),[type=submit]:not(:disabled),button:not(:disabled){cursor:pointer;}" },
        { "search input appearance and outline offset", "[type=search]{-webkit-appearance:textfield;outline-offset:-2px;}" },
        { "textarea resize", "textarea{resize:vertical;}" },
        { "file input button font", "::file-selector-button{font:inherit;-webkit-appearance:button;}" },
        { "file input button font, prefixed", "::-webkit-file-upload-button{font:inherit;-webkit-appearance:button;}" },
        { "fieldset reset", "fieldset{min-width:0;padding:0;margin:0;border:0;}" },
        { "legend float, width, padding and fluid size", "legend{float:left;width:100%;padding:0;margin-bottom:.5rem;font-size:calc(1.275rem+.3vw);line-height:inherit;}" },
        { "legend size at 1200px", "@media(min-width:1200px){legend{font-size:1.5rem;}}" },
        { "legend successor clears the float", "legend+*{clear:left;}" },
        { "summary marker and cursor", "summary{display:list-item;cursor:pointer;}" },
        { "hidden attribute", "[hidden]{display:none!important;}" },
        { "smooth scroll without a motion preference", "@media(prefers-reduced-motion:no-preference){:root{scroll-behavior:smooth;}}" },
    };

    /// <remarks>
    /// <b>The base section is what let Bootstrap go without moving a pixel.</b> A browser probe over seven
    /// routes found differences when the Bootstrap stylesheet was disabled, and the theory rows are the
    /// rules that answer them, declared in app.css with Bootstrap's own text. Not every row was a
    /// measured difference: see the note above <c>RebootGroups</c> for the parity rows. The row is found by
    /// exact tokens after comments and whitespace are removed, so a changed value fails rather than being
    /// "close enough".
    /// <para>
    /// ORDER IS PART OF THE CONTRACT. Inside one file, source order decides ties of equal specificity, so
    /// every one of these has to sit BEFORE the base <c>button</c> look and the <c>a</c> link rule it
    /// would otherwise outrank, and AFTER the visually-hidden rules that open the file.
    /// </para>
    /// </remarks>
    [Theory]
    [MemberData(nameof(RebootGroups))]
    public void AppCssDeclaresTheRebootRuleItUsedToInherit(string group, string compactRule)
    {
        var css = CompactAppCss();

        var at = css.IndexOf("}" + compactRule, StringComparison.Ordinal);
        Assert.True(at >= 0, $"app.css does not declare the reboot rule for: {group}  ({compactRule})");
        Assert.True(css.IndexOf("}" + compactRule, at + 1, StringComparison.Ordinal) < 0,
            $"app.css declares the reboot rule for '{group}' more than once.");

        var hiddenRulesEnd = css.IndexOf(".visually-hidden-focusable:not(:focus):not(:focus-within):not(caption){position:absolute!important;}", StringComparison.Ordinal);
        // The selector names fluent-button beside button since the editor's controls became Fluent; a
        // custom element is not matched by `button`, and one base rule is still one place.
        var buttonLook = css.IndexOf("}button,fluent-button{display:inline-flex", StringComparison.Ordinal);
        var linkRule = css.IndexOf("}a{color:var(--accent2);text-decoration:underline;}", StringComparison.Ordinal);

        // Zero-match guards: a landmark that is not found must fail here and not make "before" vacuously true.
        Assert.True(hiddenRulesEnd >= 0, "the visually-hidden rules that open app.css were not found");
        Assert.True(buttonLook >= 0, "the base button look was not found in app.css");
        Assert.True(linkRule >= 0, "the base link rule was not found in app.css");

        Assert.True(at > hiddenRulesEnd, $"the reboot rule for '{group}' must come after the visually-hidden rules.");
        Assert.True(at < buttonLook, $"the reboot rule for '{group}' must come before the base button look, or it outranks it.");
        Assert.True(at < linkRule, $"the reboot rule for '{group}' must come before the base link rule, or it outranks it.");
    }

    /// <remarks>
    /// Four of the seven body declarations Bootstrap derived from --bs-* tokens (font-family, color, text-align
    /// and background-color) are deliberately not copied, and the other three are copied with the token's
    /// resolved value written in: the app owns its own font, color and background, and the point of the change was that nothing in app.css and
    /// the components' scoped stylesheets reads a --bs-* variable. A --bs-* reference creeping into a
    /// declaration (comments are stripped first, so the explanation above the base section does not count)
    /// would read a variable that nothing defines any more.
    /// </remarks>
    [Fact]
    public void AppCssReadsNoBootstrapTokenInADeclaration()
    {
        var sheets = WebRoot.FilesWithEditor("*.razor.css").ToList();
        // RE-MEASURED on 2026-12-29 at twenty-six, the same component sheets NoViewportUnitSitsBelowBodyInAny-
        // ComponentStylesheet counts, and its comment says where the four since twenty-two came from.
        Assert.True(sheets.Count >= 26, "Fewer scoped stylesheets than exist were found, so this scan would skip some.");

        var all = new List<(string Path, string Css)> { ("wwwroot/css/app.css", WithoutComments(AppCss)) };
        all.AddRange(sheets.Select(s => (s.Path, WithoutComments(s.Text))));

        Assert.True(all[0].Css.Length > 1000, "app.css came back almost empty, so this scan would match nothing.");
        foreach (var (path, css) in all)
        {
            Assert.False(css.Contains("--bs-"), $"{path} reads a --bs-* variable.");
            Assert.False(css.Contains("bootstrap", StringComparison.OrdinalIgnoreCase), $"{path} mentions bootstrap in a declaration.");
        }
    }

    /// <remarks>
    /// <b>THE EPISODE ROW'S THREE CONSTRAINTS, AND NONE OF THEM FAILS A MARKUP TEST.</b> A row gained an air
    /// date and a runtime on 2026-12-22, which took its children from three to five, and every one of these
    /// is invisible to bUnit: the DOM is identical whichever way the grid is declared.
    /// <list type="bullet">
    /// <item><b>It flows into COLUMNS.</b> Under a fixed track list, auto-placement puts a fourth child on an
    /// implicit second ROW, under the number and the title. Spoken order still follows DOM order so it is no
    /// SC 1.3.2 failure -- which is exactly why nothing else catches it. Flowing into columns also means a
    /// row with neither fact gets no empty tracks and no dead column-gaps behind its "Missing" mark.</item>
    /// <item><b>The gap between rows stays .25rem.</b> Two row links are a 24px line box plus the gap apart,
    /// so 28px centre to centre against the 24px two non-intersecting 24px circles need for SC 2.5.8 Target
    /// Size (Minimum). The file computes that figure and says "at gap: 0 that is exactly 24px, back on the
    /// boundary": there are 4px of margin and spending them fails the criterion.</item>
    /// <item><b>Neither new cell is nowrap.</b> <c>.episode-missing</c> is, and the fold comment names that
    /// nowrap plus the unbreakable episode number as THE FLOOR a row can be squeezed to. SC 1.4.10 Reflow
    /// (320px) and SC 1.4.4 Resize Text (200%) are both live on this page, and a nowrap date is a wider
    /// floor than "Missing".</item>
    /// </list>
    /// </remarks>
    [Fact]
    public void TheEpisodeRowFlowsIntoColumnsAndNeitherNewCellWidensTheReflowFloor()
    {
        var css = WithoutComments(WebRoot.Read("Pages", "ShowDetail.razor.css"));

        var row = Regex.Match(css, @"\.episode-list li\s*\{(?<body>[^}]*)\}");
        Assert.True(row.Success, "ShowDetail.razor.css no longer declares a .episode-list li rule at all.");
        Assert.Matches(@"grid-auto-flow\s*:\s*column\s*;", row.Groups["body"].Value);

        var list = Regex.Match(css, @"\.episode-list\s*\{(?<body>[^}]*)\}");
        Assert.True(list.Success, "ShowDetail.razor.css no longer declares a .episode-list rule at all.");
        Assert.Matches(@"gap\s*:\s*\.25rem\s*;", list.Groups["body"].Value);

        var facts = Regex.Match(css, @"\.episode-air,\s*\.episode-runtime\s*\{(?<body>[^}]*)\}");
        Assert.True(facts.Success,
            "ShowDetail.razor.css no longer declares .episode-air and .episode-runtime together, so this "
            + "test would read no rule at all and pass on nothing.");
        Assert.DoesNotContain("white-space", facts.Groups["body"].Value, StringComparison.Ordinal);
    }
    /// <summary>
    /// The editor bar marks its current link with something other than colour (SC 1.4.1 Use of Color, Level A).
    /// </summary>
    /// <remarks>
    /// No markup test can see this: <c>aria-current</c> stays on the link whether or not anything is drawn for
    /// it. The exception the underline rule makes for this bar also leans on the border, so both the border and
    /// the weight are held, each on the current link's own rule.
    /// </remarks>
    [Fact]
    public void TheEditorBarMarksItsCurrentLinkWithABorderAndAWeightAndNotByColourAlone()
    {
        var css = WithoutComments(
            WebRoot.ReadSibling("MovieLibrary.Web.Editor", "Components", "EditorBar.razor.css"));

        var current = Regex.Match(css, @"\.editor-bar a\[aria-current=""page""\]\s*\{(?<body>[^}]*)\}");
        Assert.True(current.Success, "EditorBar.razor.css declares no rule for the current link.");
        Assert.Matches(@"border-bottom\s*:\s*3px\s+solid\b", current.Groups["body"].Value);
        Assert.Matches(@"font-weight\s*:\s*600\b", current.Groups["body"].Value);
    }

    /// <summary>
    /// Every routed editor page re-declares the narrowed target token, because a scoped sheet cannot reach
    /// another component's markup and the figure is the owner's decision rather than a default.
    /// </summary>
    /// <remarks>
    /// <para><b>WHY THIS IS ONE RULE OVER ALL THE PAGES AND NOT A THIRD PER-PAGE ASSERTION.</b> The Games
    /// page already pins its own declaration, and the comment above that pin states the general reason --
    /// Blazor compiles a component sheet's selectors with the attribute of the component that wrote the
    /// markup, so <c>MovieEditor.razor.css</c>'s <c>.editor-scope</c> becomes <c>.editor-scope[b-...]</c>
    /// and matches nothing on any other page. A per-page pin states that reason for the pages that exist.
    /// It says nothing about the next one.</para>
    /// <para><b>AND A THIRD PAGE IS EXACTLY HOW THIS BROKE.</b> The TV page arrived with an empty sheet, so
    /// its wrapper took app.css's <c>:root</c> value -- the PUBLISHED site's floor, not the editor's -- and
    /// both suites stayed green, because the only pin named the Games sheet by hand. The sibling sheet's own
    /// header had predicted the failure in writing and nothing was watching for it.</para>
    /// <para>So the subject is the set of routed pages, read from the pages themselves. A page added without
    /// the declaration fails here, and a page added with no sheet at all fails on the missing file rather
    /// than passing silently.</para>
    /// </remarks>
    [Fact]
    public void EveryRoutedEditorPageReDeclaresTheEditorsTargetToken()
    {
        var pages = WebRoot.EditorFiles("*.razor")
            .Where(f => Path.GetDirectoryName(f)!.EndsWith("Pages", StringComparison.Ordinal))
            .Where(f => File.ReadAllText(f).Contains("@page", StringComparison.Ordinal))
            .ToList();

        // A floor on the subjects, so a refactor that stopped finding the pages reads as a failure rather
        // than as a rule with nothing to check. Three pages on 2026-12-29: movies, TV and games.
        Assert.True(pages.Count >= 3, $"Expected at least three routed editor pages, found {pages.Count}.");

        foreach (var page in pages)
        {
            var sheet = Path.ChangeExtension(page, ".razor.css");

            Assert.True(
                File.Exists(sheet),
                $"{Path.GetFileName(page)} is a routed editor page with no sheet of its own, so nothing can "
                + "narrow the target token for it and its wrapper takes the published site's floor.");

            Assert.Matches(
                @"\.editor-scope\s*\{[^}]*--touch\s*:\s*24px",
                WebRoot.WithoutCssComments(File.ReadAllText(sheet)));
        }
    }

}
