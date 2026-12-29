using Microsoft.Playwright;
using MovieLibrary.Web.A11y.Harness;
using MovieLibrary.Web.Models;
using Xunit.Abstractions;

namespace MovieLibrary.Web.A11y;

/// <summary>
/// A board game's own page in a real browser: its reflow, the marks a reader makes on it, and the one table
/// in the collection.
/// </summary>
/// <remarks>
/// <para>
/// <b>WHY THIS PAGE HAS A FILE OF ITS OWN, when the route scan already lands on it.</b>
/// <c>RouteScanTests</c> scans <c>/games/{handle}</c> on arrival at 1280x1024 with nothing pressed. That
/// leaves out everything this page is new for: the two columns it falls to one at 48rem, the SQUARE box the
/// heart and the score are painted over, a description that arrives as markup through a transform rather
/// than as the page's own words, and the one <c>table</c> anywhere in the collection.
/// </para>
/// <para>
/// <b>THE RECORDS HERE ARE THE REAL ONES</b>, for the reason the games wall's own file gives:
/// <c>Catalog.WriteInto</c> writes this harness's films and series over the published ones and writes no
/// games document at all, so every games address the gate visits is served the catalogue that actually
/// ships. Both handles below are therefore LITERALS - a test may not read the owner's published catalogue to
/// derive one - and a handle he renames fails loudly rather than quietly: the page answers with its
/// not-found state, <c>PageSession.GameAsync</c> times out, and the gate says which address it could not
/// reach.
/// </para>
/// </remarks>
[Collection(BrowserCollection.Name)]
public class GamePageTests(BrowserGate gate, ITestOutputHelper output)
{
    /// <summary>The viewport a 1280x1024 starting viewport leaves at 400% zoom. SC 1.4.10 Reflow, Level AA.</summary>
    private const int NormativeWidth = 320;

    private const int NormativeHeight = 256;

    /// <summary>200% of the 16px default root size, which is what SC 1.4.4 Resize Text asks for.</summary>
    private const string DoubledText = "html { font-size: 32px }";

    /// <summary>
    /// The one published record whose description carries a <c>table</c>, and the only subject on the site
    /// for the table rules in axe's list.
    /// </summary>
    /// <remarks>
    /// <b>Measured, not chosen for convenience:</b> across the published descriptions there is exactly one
    /// <c>table</c>, one <c>tbody</c>, five <c>tr</c> and ten <c>td</c>, and they are all in this record. It
    /// carries no header cells of its own - five label/value rows with the label in the first cell - so
    /// <c>GameProse</c> promotes each row's first cell to <c>th scope="row"</c>. That promotion is the
    /// difference between a conformant table and an SC 1.3.1 failure axe has no rule for on this shape,
    /// which is why the promotion is asserted here directly as well as scanned.
    /// </remarks>
    private const string TableGameUrl = "/games/cards-against-humanity-2012-holiday-pack";

    /// <summary>
    /// The addresses this file reflows. The furnished record and the table record, because only one of them
    /// has a table and only one of them has expansions, links and tags.
    /// </summary>
    public static TheoryData<string> Addresses => new()
    {
        Site.GameUrl,
        TableGameUrl,
    };

    /// <summary>Every element of the page that reaches past the viewport, and the document's own reading.</summary>
    private async Task AssertReflowsAsync(PageSession session, string where, string criterion)
    {
        var widths = await session.Page.EvaluateAsync<int[]>(Scripts.DocumentWidths);
        var overflowing = await session.Page.EvaluateAsync<string[]>(Scripts.Overflowing);

        output.WriteLine($"{where}: scrollWidth {widths[0]}, clientWidth {widths[1]}, "
                         + $"{overflowing.Length} element(s) past the viewport");
        foreach (var element in overflowing.Take(8)) output.WriteLine("  " + element);

        Assert.True(widths[0] <= widths[1],
            $"The game page scrolls horizontally at {where}: scrollWidth {widths[0]} against clientWidth "
            + $"{widths[1]}. {criterion}, Level AA.");

        // The document metric alone misses a child overflowing inside an ancestor that clips it, which the
        // reader still cannot see. Both halves, deliberately the same two the walls take.
        Assert.True(overflowing.Length == 0,
            $"{overflowing.Length} element(s) extend past the viewport at {where}: "
            + string.Join("; ", overflowing.Take(6)) + $". {criterion}, Level AA.");
    }

    /// <summary>
    /// Both game pages have their game on them and their description rendered, so nothing below is measured
    /// over a page still fetching. Returns how many parts of the page were really drawn.
    /// </summary>
    private async Task ArriveAsync(PageSession session, string address)
    {
        await session.GotoAsync(address);
        await session.GameAsync();

        // Rule T1: .game-art is the page's Ready signal and is all GameAsync waits for, and a page whose
        // description, facts and provenance never rendered would reflow perfectly while showing almost
        // nothing. Both of these are on EVERY game's page - the provenance section unconditionally, the
        // byline because a detail page puts one under its title - so neither is a claim about one record.
        Assert.Equal(1, await session.Page.Locator("p.game-byline").CountAsync());
        Assert.Equal(1, await session.Page.Locator(".game-provenance").CountAsync());
    }

    /// <summary>A game's own page does not scroll in two dimensions at the normative Reflow viewport.</summary>
    /// <remarks>
    /// <b>This is the page's narrowest case and the table is why it is worth taking.</b> A
    /// <c>table</c> is the one block on the site whose minimum width is decided by its own content rather
    /// than by the column it sits in: five label/value rows whose labels are words like <c>Publisher(s)</c>
    /// cannot be narrower than their longest unbreakable cell, and 320px is where that first shows.
    /// </remarks>
    [BrowserTheory]
    [MemberData(nameof(Addresses))]
    public async Task NoHorizontalScrollOnAGamePageAtTheNormativeViewport(string address)
    {
        await using var session = await gate.OpenAsync(NormativeWidth, NormativeHeight);
        await ArriveAsync(session, address);

        await AssertReflowsAsync(session, $"{address} at {NormativeWidth}x{NormativeHeight}", "SC 1.4.10 Reflow");
    }

    /// <summary>
    /// The page still fits its viewport with the reader's text doubled, at the narrowest width this project
    /// measures SC 1.4.4 at.
    /// </summary>
    /// <remarks>
    /// 375x812 and not 320, for the reason <c>TextOverrideTests</c> records at length and the games wall
    /// repeats: Reflow's 320px is a 1280px viewport at 400% at the DEFAULT text size, and SC 1.4.4 is the
    /// author's size doubled, so asking for both at once asks for something no criterion does. The 320px
    /// combination is measured below and printed, never gated.
    /// </remarks>
    [BrowserTheory]
    [MemberData(nameof(Addresses))]
    public async Task NoPartOfAGamePageLeavesTheViewportAtTwoHundredPercentText(string address)
    {
        await using var session = await gate.OpenAsync(375, 812);
        await ArriveAsync(session, address);

        await session.Page.AddStyleTagAsync(new PageAddStyleTagOptions { Content = DoubledText });

        // THE OVERRIDE TOOK. A rule that lost to anything the page sets on the root would have been ignored
        // and every number below would be the ordinary page's.
        var root = await session.Page.EvaluateAsync<string>(
            "() => getComputedStyle(document.documentElement).fontSize");
        Assert.Equal("32px", root);

        await AssertReflowsAsync(session, $"{address} at 375x812 with a {root} root", "SC 1.4.4 Resize Text");
    }

    /// <summary>
    /// The page with SC 1.4.12's text spacing applied, at the narrowest phone.
    /// </summary>
    /// <remarks>
    /// A spacing override adds width to every word boundary, which is what makes a <c>table</c> cell and a
    /// facts-list term the two things on this page most likely to give. Separate from the size override
    /// above because the two criteria ask for different things and a failure must be reported under the
    /// right one.
    /// </remarks>
    [BrowserTheory]
    [MemberData(nameof(Addresses))]
    public async Task NoPartOfAGamePageLeavesTheViewportWithTheTextSpacedOut(string address)
    {
        await using var session = await gate.OpenAsync(320, 812);
        await ArriveAsync(session, address);

        await session.Page.AddStyleTagAsync(
            new PageAddStyleTagOptions { Content = TextOverrideTests.TextSpacing });

        var spacing = await session.Page.EvaluateAsync<string>(
            "() => getComputedStyle(document.querySelector('p.game-byline')).wordSpacing");
        Assert.NotEqual("normal", spacing);

        await AssertReflowsAsync(session, $"{address} at 320x812, word-spacing {spacing}",
                                 "SC 1.4.12 Text Spacing");
    }

    /// <summary>
    /// A PRINT-ONLY measurement of a game's page at 200% text and Reflow's 320px width, which NO criterion
    /// requires.
    /// </summary>
    /// <remarks>
    /// <b>Nothing here may ever become a conformance assertion</b>, for the reason the two walls' own
    /// reports carry: the viewports stack to roughly 800% effective zoom and neither criterion asks for the
    /// other's condition. It is printed because the number is the useful one, and because this page's table
    /// is the block most likely to be the thing that gives.
    /// </remarks>
    [BrowserFact]
    public async Task ReportAGamePageAtTwoHundredPercentTextAndReflowWidthWhichNoCriterionRequires()
    {
        await using var session = await gate.OpenAsync(NormativeWidth, 812);
        await ArriveAsync(session, TableGameUrl);

        await session.Page.AddStyleTagAsync(new PageAddStyleTagOptions { Content = DoubledText });

        var root = await session.Page.EvaluateAsync<string>(
            "() => getComputedStyle(document.documentElement).fontSize");

        // Rule T1 for a report: the only things asserted are that the override took and that the page was
        // really rendered, because a report printed off a page that applied neither says nothing while
        // reading as though it said something.
        Assert.Equal("32px", root);
        Assert.Equal(1, await session.Page.Locator(".game-description table").CountAsync());

        output.WriteLine($"=== 200% text at {NormativeWidth}px on a game page: NOT A CONFORMANCE VIEWPORT. "
                         + "SC 1.4.10 Reflow's 320px is 1280px at 400% at the DEFAULT text size, and "
                         + "SC 1.4.4 is that size doubled; both at once is neither criterion's "
                         + "requirement. ===");

        var widths = await session.Page.EvaluateAsync<int[]>(Scripts.DocumentWidths);
        var overflowing = await session.Page.EvaluateAsync<string[]>(Scripts.Overflowing);

        output.WriteLine($"  {TableGameUrl}, root {root}: scrollWidth {widths[0]}, clientWidth {widths[1]}, "
                         + $"{overflowing.Length} element(s) past the viewport");
        foreach (var element in overflowing.Distinct().Take(8)) output.WriteLine("  " + element);

        var table = await session.Page.EvaluateAsync<double[]>(TableWidths);
        output.WriteLine($"  the table: {table[0]:F1}px wide inside a {table[1]:F1}px container; "
                         + $"min-content {table[2]:F1}px; columns {table[3]:F1}px and {table[4]:F1}px");
    }

    private const string TableWidths = """
        () => {
          const t = document.querySelector(".game-description table");
          const box = document.querySelector(".game-description");
          const probe = t.cloneNode(true);
          probe.style.width = "min-content";
          probe.style.position = "absolute";
          box.appendChild(probe);
          const min = probe.getBoundingClientRect().width;
          probe.remove();
          const row = t.querySelector("tr");
          const cells = [...row.children].map(c => c.getBoundingClientRect().width);
          return [t.getBoundingClientRect().width, box.getBoundingClientRect().width, min,
                  cells[0] ?? -1, cells[1] ?? -1];
        }
        """;

    /// <summary>
    /// A game's page with BOTH MARKS MADE - the heart pressed and a score chosen - scanned by axe.
    /// </summary>
    /// <remarks>
    /// <para>
    /// <b>The arrival scan sees neither mark, and this is the third surface that carries them.</b> The film
    /// page's own version of this state is scanned in <c>DomStateTests</c>; what is new here is where the two
    /// controls sit. The heart is painted over a SQUARE box whose picture is fitted whole inside it, so on a
    /// record whose artwork is not square the disc's corner lands on the frame's own tint rather than on the
    /// picture - a different background for axe's contrast rule to resolve than either poster frame offers.
    /// The rating group sits in <c>.game-art</c> rather than in a poster column, which is a different grid
    /// and a different ancestor for a reset to reach it through.
    /// </para>
    /// <para>
    /// Both marks in one state on purpose, as the film page's row does it: target-size and contrast are
    /// exactly the rules that fail on the combination of a pressed button beside a checked radio rather than
    /// on either control alone.
    /// </para>
    /// </remarks>
    [BrowserFact]
    public async Task AGamePageWithBothMarksMadeIsCleanToAxe()
    {
        await using var session = await gate.OpenAsync();
        await ArriveAsync(session, Site.GameUrl);

        var group = session.Page.Locator("fieldset.rating");
        var options = group.Locator("input[type=radio]");

        // Floors first: the scan would be clean over a page with no marks section at all, and the group
        // assertions would pass vacuously over a group that rendered no options.
        Assert.Equal(1, await group.CountAsync());
        Assert.Equal(0, await options.Locator(":checked").CountAsync());

        // THE SCALE THE GROUP OFFERS IS THE SCALE ITS NAME CLAIMS, which is this project's rule that a page
        // must not state something false, applied to the one number the reader is given. Three readings and
        // no two of them from the same place: the radios actually rendered, the integer parsed out of the
        // ACCESSIBLE NAME the browser computed, and the constant the loop runs to. RatingChoice.razor spells
        // the legend as the literal "Your rating out of 10" while rendering `1..TitlePreference.MaxRating`,
        // so a change to that constant alone moves the options and leaves the sentence behind -- and a check
        // that compared the rendered count with the constant would pass over exactly that, both of its sides
        // having moved together.
        var offered = await options.CountAsync();
        var named = await session.Page.GetByRole(AriaRole.Group,
            new PageGetByRoleOptions { Name = "Your rating", Exact = false }).First
            .GetAttributeAsync("aria-label")
            ?? await session.Page.Locator("fieldset.rating > legend").InnerTextAsync();

        var claimed = int.Parse(
            System.Text.RegularExpressions.Regex.Match(named, @"\d+$").Value,
            System.Globalization.CultureInfo.InvariantCulture);

        Assert.Equal(TitlePreference.MaxRating, offered);
        Assert.Equal(offered, claimed);

        // ONE GROUP: every option shares the one name, which is what makes the ten radios one tab stop and
        // is the assumption TabWalk's derived bound counts them under.
        var names = await options.EvaluateAllAsync<string[]>("els => els.map(e => e.name)");
        Assert.Single(names.Distinct(StringComparer.Ordinal));

        // AND THE GROUP IS STILL NAMED THOUGH NOTHING ON SCREEN SHOWS IT: the legend carries
        // visually-hidden, so this asks the browser's own accessibility tree for a group BY that name
        // rather than reading the element's text, which a present-and-ignored legend would satisfy.
        Assert.Equal(1, await session.Page.GetByRole(
            AriaRole.Group, new PageGetByRoleOptions { Name = "Your rating out of 10", Exact = true })
            .CountAsync());

        await session.Page.GetByRole(AriaRole.Radio, new PageGetByRoleOptions { Name = "7", Exact = true })
            .CheckAsync();

        // Waited for in the DOM rather than trusted from the click: the choice runs through the store and
        // the group re-renders from the SAVED score, so this is the assertion that the write came back.
        await session.Page.WaitForFunctionAsync(Scripts.RatingChosenIs, "7");

        var heart = session.Page.Locator("button.tile-fav");
        Assert.Equal(1, await heart.CountAsync());
        Assert.Equal("false", await heart.GetAttributeAsync("aria-pressed"));

        await heart.ClickAsync();
        await session.Page.WaitForFunctionAsync(
            "() => document.querySelector(\"button.tile-fav\")?.getAttribute(\"aria-pressed\") === \"true\"");

        var scan = await AxeScan.OfAsync(session.Page, "a game page with both marks made", output);
        scan.MustBeClean(["skip-link", "listitem", "label"]);
    }

    /// <summary>
    /// <b>THE ONE TABLE IN THE COLLECTION GIVES EVERY ROW A HEADER CELL</b>, and the page carries no heading
    /// the scrape put there and no anchor it put there.
    /// </summary>
    /// <remarks>
    /// <para>
    /// <b>axe cannot catch the thing this is mostly about, and the gate has now measured that rather than
    /// assumed it.</b> <c>th-has-data-cells</c> needs a header to reason from, so it says nothing about a
    /// label/value table rendered as ten bare <c>td</c>; and <c>td-has-header</c> - the one rule whose name
    /// promises exactly this check - came back INAPPLICABLE on this very table, because it only looks at
    /// tables big enough to be a data grid and this one is two columns wide. A scrape rendered as bare
    /// <c>td</c> would therefore scan CLEAN while failing SC 1.3.1 Info and Relationships, which is why the
    /// promotion is asserted against the rendered DOM and why naming <c>td-has-header</c> below would fail
    /// this test instead of covering anything. What the scan beside it covers is the five table rules that
    /// DO fire once the header cells exist.
    /// </para>
    /// <para>
    /// <b>The two absences are the other half of the transform and they are asserted on the pages that
    /// carry them.</b> <c>GameProse</c> rewrites the scrape's <c>h4</c> to a bold paragraph, so it stays a
    /// visual subheading and leaves the page's outline and the rotor's heading list alone; and it drops the
    /// anchor around five link texts, keeping the words. Both are measured on the two records that have them
    /// -- the table record carries three of the five anchors, the furnished record carries one of the two
    /// <c>h4</c>s -- so neither assertion is a guard without a subject.
    /// </para>
    /// </remarks>
    [BrowserFact]
    public async Task TheOneTableInTheCollectionGivesEveryRowAHeaderCellAndTheScrapeAddsNoHeadingOrLink()
    {
        await using var session = await gate.OpenAsync();
        await ArriveAsync(session, TableGameUrl);

        var description = session.Page.Locator(".game-description");

        Assert.Equal(1, await description.Locator("table").CountAsync());
        Assert.Equal(5, await description.Locator("tr").CountAsync());

        // FIVE HEADER CELLS AND FIVE DATA CELLS, which is the promotion. Ten bare td is the shape this
        // exists to fail, and it is the shape the data actually ships in.
        Assert.Equal(5, await description.Locator("th[scope=row]").CountAsync());
        Assert.Equal(5, await description.Locator("td").CountAsync());

        // Each header cell says something, so the promotion did not move the tag off the cell that holds
        // the label. A row whose th were empty would satisfy the counts above and name nothing.
        var headers = await description.Locator("th[scope=row]")
            .EvaluateAllAsync<string[]>("els => els.map(e => e.textContent.trim())");
        output.WriteLine("the table's row headers: " + string.Join(" | ", headers));
        Assert.All(headers, header => Assert.NotEqual(string.Empty, header));

        // AND NOTHING THE SCRAPE PUT IN THE PROSE IS A HEADING OR A LINK. This record carries three of the
        // collection's five anchors, so the first assertion has a live subject here; the second is asserted
        // over the whole page because an h4 anywhere in it would join the rotor's heading list.
        Assert.Equal(0, await description.Locator("a").CountAsync());
        Assert.Equal(0, await session.Page.Locator("main h4").CountAsync());

        var scan = await AxeScan.OfAsync(session.Page, "a game page carrying the collection's one table", output);
        scan.MustBeClean(["skip-link", "listitem", "th-has-data-cells", "scope-attr-valid",
            "empty-table-header", "table-duplicate-name", "td-headers-attr"]);
    }

    /// <summary>
    /// The furnished record's description is MARKUP and not the characters of its tags, and the one
    /// <c>h4</c> in it is a bold paragraph.
    /// </summary>
    /// <remarks>
    /// The decision this pins is the one the plan left open: Blazor HTML-encodes by default, so rendering
    /// the scrape "as text" would put the literal characters <c>&lt;p&gt;</c>, <c>&lt;br /&gt;</c>,
    /// <c>&amp;amp;</c> and <c>&amp;quot;</c> on screen for most of the collection. It would fail this: a
    /// page that encoded its description renders no <c>strong</c> and no <c>p</c> inside
    /// <c>.game-description</c> at all, and its text node holds the angle brackets.
    /// </remarks>
    [BrowserFact]
    public async Task TheDescriptionArrivesAsMarkupAndTheScrapesSubheadingIsABoldParagraph()
    {
        await using var session = await gate.OpenAsync();
        await ArriveAsync(session, Site.GameUrl);

        var description = session.Page.Locator(".game-description");

        Assert.True(await description.Locator("p").CountAsync() > 1,
            "The description holds at most one paragraph element, so either the transform stopped producing "
            + "them or the page is rendering the scrape's tags as text.");

        var text = (await description.InnerTextAsync()).Trim();
        output.WriteLine($"{Site.GameUrl} description: {text.Length} characters, "
                         + $"{await description.Locator("p").CountAsync()} paragraph(s), "
                         + $"{await description.Locator("strong").CountAsync()} strong");

        Assert.DoesNotContain("<p>", text, StringComparison.Ordinal);
        Assert.DoesNotContain("&amp;", text, StringComparison.Ordinal);
        Assert.DoesNotContain("&quot;", text, StringComparison.Ordinal);

        // THE h4 REWRITE, on the record that has one. It is a strong inside a p, and it is NOT a heading.
        Assert.True(await description.Locator("p > strong").CountAsync() > 0,
            "No bold paragraph is in this description, so the h4 rewrite has no subject here and the "
            + "assertion below would pass over a page that never met one.");
        Assert.Equal(0, await description.Locator("h1, h2, h3, h4, h5, h6").CountAsync());
    }
}
