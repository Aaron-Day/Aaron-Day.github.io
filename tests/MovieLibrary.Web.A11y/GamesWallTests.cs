using Microsoft.Playwright;
using MovieLibrary.Web.A11y.Harness;
using Xunit.Abstractions;

namespace MovieLibrary.Web.A11y;

/// <summary>
/// The board games wall at the viewport SC 1.4.10 Reflow names, and at the text size SC 1.4.4 asks for.
/// </summary>
/// <remarks>
/// <para>
/// <b>WHY THIS WALL HAS A FILE OF ITS OWN.</b> A games tile's picture is SQUARE where a film's is 2:3, so
/// at the same column width it is a third shorter -- and a shorter tile does not make the reflow risk
/// smaller, it MOVES it, off the picture and onto the caption. The picture cannot overflow: it is
/// <c>width: 100%</c> of its track with an aspect ratio, so a narrower column gives a smaller square. The
/// caption cannot do that. Its facts are words, their widths come from the text and not from the track, and
/// a fact that may not break is exactly as wide as its longest line whatever the column does.
/// </para>
/// <para>
/// <b>And the figures that made this worth measuring were taken WITHOUT A BROWSER.</b> The longest fact a
/// game can carry was computed at 118px against a 112px minimum column, which is a prediction about a
/// layout that did not exist yet -- there was no wall to put the tile on. These tests are that prediction
/// checked against a rendered page, which is the only thing that can confirm or refute it.
/// </para>
/// <para>
/// <b>THE RECORDS HERE ARE THE REAL ONES.</b> <c>Catalog.WriteInto</c> writes this harness's films and
/// series over the published ones and writes NO games document at all, so the games wall is the one wall the
/// gate scans against the catalogue that actually ships. That is the right subject for this question and the
/// reason no fixture is written for it. <b>A measurement here sees one page of that catalogue and not all of
/// it</b>: the first sixty tiles of whatever order the address asks for. Name order is the default, so the
/// longest player range, playtime or community rating in the collection need not be among them. The case that
/// depends on the longest rating sorts by rating to bring it to the first page, and the case about the games
/// with no player ceiling narrows the wall by address to reach them.
/// </para>
/// </remarks>
[Collection(BrowserCollection.Name)]
public class GamesWallTests(BrowserGate gate, ITestOutputHelper output)
{
    /// <summary>The viewport a 1280x1024 starting viewport leaves at 400% zoom. SC 1.4.10 Reflow, Level AA.</summary>
    private const int NormativeWidth = 320;

    private const int NormativeHeight = 256;

    /// <summary>200% of the 16px default root size, which is what SC 1.4.4 Resize Text asks for.</summary>
    private const string DoubledText = "html { font-size: 32px }";

    /// <summary>
    /// The three facts a tile on the flat wall can carry, by the class each is rendered under. A base game's
    /// name, which only the grouped wall adds, is measured in <c>GroupedGamesWallTests</c>.
    /// </summary>
    /// <remarks>
    /// Named rather than discovered, because this file's whole subject is the caption: a tile that stopped
    /// rendering its facts would leave every measurement below taken over nothing, and a scan that merely
    /// looped over what it found would go green saying so.
    /// </remarks>
    private static readonly string[] GameFacts = ["tile-players", "tile-playtime", "tile-community-rating"];

    /// <summary>Every caption fact on the page, parsed into its class, its text and its overflow in CSS px.</summary>
    private sealed record Fact(string Class, string Text, double Width, int Lines, double Column, double Over);

    private async Task<IReadOnlyList<Fact>> CaptionAsync(PageSession session)
    {
        var lines = await session.Page.EvaluateAsync<string[]>(Scripts.CaptionFacts);

        foreach (var line in lines) output.WriteLine("  " + line);

        return lines.Select(Parse).ToList();
    }

    private static Fact Parse(string line)
    {
        var parts = line.Split('|');
        return new Fact(parts[0], parts[1], Number(parts[2]), (int)Number(parts[3]), Number(parts[4]),
                        Number(parts[5]));
    }

    /// <summary>The number after the <c>=</c> in one of the script's fields, in the invariant culture.</summary>
    private static double Number(string field) =>
        double.Parse(field[(field.IndexOf('=', StringComparison.Ordinal) + 1)..],
                     System.Globalization.CultureInfo.InvariantCulture);

    /// <summary>
    /// Every one of the three facts was really on the page, so nothing below is measured over an empty set.
    /// </summary>
    private void AssertEveryFactWasMeasured(IReadOnlyList<Fact> facts, string where)
    {
        output.WriteLine($"=== {where}: {facts.Count} caption fact(s) measured ===");

        foreach (var want in GameFacts)
        {
            var found = facts.Where(f => f.Class == want).ToList();

            Assert.True(found.Count > 0,
                $"No .{want} is on screen at {where}, so this measurement never saw the fact it is about. "
                + "Either the games tile has stopped rendering it or the published catalogue no longer "
                + "carries one, and in both cases every assertion here would pass over nothing.");

            output.WriteLine(
                $"  widest .{want}: {found.Max(f => f.Width)}px over a {found.Max(f => f.Column)}px column, "
                + $"worst overflow {found.Max(f => f.Over)}px, "
                + $"{found.Count(f => f.Lines > 1)} of {found.Count} wrapped");
        }
    }

    /// <summary>
    /// <b>No caption fact reaches past the column it sits in</b>, at the normative Reflow viewport.
    /// </summary>
    /// <remarks>
    /// This is the measurement the square tile was predicted to need, and it is NOT the same question as the
    /// document scrolling: the grid clips nothing, so a fact wider than its track pushes its own right edge
    /// out of the tile while <c>scrollWidth</c> stays put, and in a left-hand column it never reaches the
    /// viewport edge for the document metric to notice. Both halves are taken -- this one per fact, the
    /// viewport one in the test below -- because neither implies the other.
    /// </remarks>
    [BrowserFact]
    public async Task NoCaptionFactOverflowsItsColumnOnTheGamesWallAtTheNormativeViewport()
    {
        await using var session = await gate.OpenAsync(NormativeWidth, NormativeHeight);
        await session.GotoAsync("/games");
        await session.GridAsync();

        var facts = await CaptionAsync(session);
        AssertEveryFactWasMeasured(facts, $"/games at {NormativeWidth}x{NormativeHeight}");

        // A 1px tolerance for subpixel rounding, for Scripts.Overflowing's reason: a fractional grid track
        // routinely puts a right edge half a pixel past its parent's and crying wolf over it would be worse
        // than the check.
        var past = facts.Where(f => f.Over > 1).ToList();

        Assert.True(past.Count == 0,
            $"{past.Count} caption fact(s) reach past their own column at {NormativeWidth}x"
            + $"{NormativeHeight}: "
            + string.Join("; ", past.Select(f => $".{f.Class} \"{f.Text}\" {f.Width}px over a {f.Column}px "
                                                 + $"column, {f.Over}px past it"))
            + ". SC 1.4.10 Reflow, Level AA. A column is 140px here, wide enough for each games fact on one "
            + "line, so this has found a fact that outgrew its track. Whether the games facts are still "
            + "allowed to break is checked at 392px, where the column is 112px.");
    }

    /// <summary>
    /// <b>The wrap rule itself</b>: at the narrowest column the grid draws, the longest community rating is
    /// wider than its column unbroken, so it has to break to stay inside it.
    /// </summary>
    /// <remarks>
    /// <para>
    /// 392px is the first viewport that fits a third track, so each of the three is at the grid's 7rem
    /// minimum, 112px (<c>PosterGrid.razor.css</c> records the measurement). The other widths this file
    /// gates at have columns wide enough to hold every fact on one line, so <c>white-space: nowrap</c> would
    /// pass them. This one it would not.
    /// </para>
    /// <para>
    /// Sorted by community rating so that the highest ratings, and so the longest rating text, are on the
    /// first page. That is a viewport and an order chosen to meet the worst case, not a claim about every
    /// page of the wall. The two preconditions fail the test if the layout or the published data stops
    /// presenting that case, so it cannot pass over facts that would have fitted anyway.
    /// </para>
    /// </remarks>
    [BrowserFact]
    public async Task ALongCommunityRatingBreaksRatherThanOverflowingTheNarrowestColumn()
    {
        const int threeNarrowColumns = 392;

        await using var session = await gate.OpenAsync(threeNarrowColumns, 844);
        await session.GotoAsync("/games?sort=community");
        await session.GridAsync();

        var facts = await CaptionAsync(session);
        AssertEveryFactWasMeasured(facts, $"/games?sort=community at {threeNarrowColumns}x844");

        var ratings = facts.Where(f => f.Class == "tile-community-rating").ToList();
        var column = ratings.Max(f => f.Column);
        var unbroken = await session.Page.EvaluateAsync<double>(Scripts.WidestUnbroken, ".tile-community-rating");

        output.WriteLine($"  widest .tile-community-rating unbroken: {unbroken}px against a {column}px column");

        Assert.True(unbroken > column + 1,
            $"The widest community rating on this page is {unbroken}px unbroken in a {column}px column, so it "
            + "fits without breaking and this case can no longer tell a wrapping caption from a nowrap one.");

        var past = facts.Where(f => f.Over > 1).ToList();

        Assert.True(past.Count == 0,
            $"{past.Count} caption fact(s) reach past their own column at {threeNarrowColumns}px: "
            + string.Join("; ", past.Select(f => $".{f.Class} \"{f.Text}\" {f.Width}px over a {f.Column}px "
                                                 + $"column, {f.Over}px past it"))
            + ". PosterTile.razor.css has to give a games fact white-space: normal and overflow-wrap: "
            + "anywhere. SC 1.4.10 Reflow, Level AA.");
    }

    /// <summary>One tile's caption as laid out, with the box of its list item and of its caption's row.</summary>
    private sealed record Caption(double Top, double Bottom, double RowTop, double RowHeight, double Content,
                                  double Line, string Players, double PlayersUnbroken, double Column, int Lines,
                                  int PlayersLines);

    /// <summary>Every tile's caption, in the grid's order.</summary>
    private const string Captions = """
        () => [...document.querySelectorAll("ul.grid > li")].map(li => {
          const meta = li.querySelector(".tile-meta");
          const row = meta.getBoundingClientRect();
          const item = li.getBoundingClientRect();
          const facts = [...meta.children];
          const content = Math.max(...facts.map(f => f.getBoundingClientRect().bottom)) - row.top;
          // Lines of TEXT, and not a height: the caption is a wrapping flex box stretched to its row, which
          // spreads its lines, so a taller neighbour would make this tile look as tall as that one.
          const lines = new Set(facts.flatMap(f => {
            const range = document.createRange();
            range.selectNodeContents(f);
            return [...range.getClientRects()].map(r => Math.round(r.top));
          })).size;
          const players = meta.querySelector(".tile-players");
          let unbroken = 0;
          let playersLines = 0;
          if (players) {
            const range = document.createRange();
            range.selectNodeContents(players);
            playersLines = new Set([...range.getClientRects()].map(r => Math.round(r.top))).size;
            const copy = players.cloneNode(true);
            copy.style.position = "absolute";
            copy.style.whiteSpace = "nowrap";
            meta.appendChild(copy);
            unbroken = copy.getBoundingClientRect().width;
            copy.remove();
          }
          return [item.top, item.bottom, row.top, row.height, content,
                  parseFloat(getComputedStyle(meta).lineHeight), players ? players.textContent : "",
                  unbroken, item.width, lines, playersLines].join("|");
        })
        """;

    private static Caption ParseCaption(string line)
    {
        var p = line.Split('|');
        double N(int i) => double.Parse(p[i], System.Globalization.CultureInfo.InvariantCulture);
        return new Caption(N(0), N(1), N(2), N(3), N(4), N(5), p[6], N(7), N(8), (int)N(9), (int)N(10));
    }

    /// <summary>
    /// <b>A player count with no ceiling breaks inside its column and its row grows to hold it</b>, at the
    /// narrowest column the grid draws, with SC 1.4.12's text spacing applied.
    /// </summary>
    /// <remarks>
    /// <para>
    /// The caption row is shared: <c>.grid &gt; li</c> spans six tracks and each tile subgrids them, so one
    /// broken fact makes the row taller for every tile beside it. Overflow measured per fact says nothing
    /// about that.
    /// </para>
    /// <para>
    /// No order of the wall brings these games to the first page, so the address narrows to eight or more
    /// players, which holds them. What is read is the line count of the players fact alone, so neither how many
    /// games have no ceiling nor what else is in their captions changes the answer. Text spacing is what makes
    /// the phrase wider than the column; at the default spacing it fits on one line.
    /// </para>
    /// </remarks>
    [BrowserFact]
    public async Task AnUnboundedPlayerCountBreaksAndItsRowGrowsToHoldIt()
    {
        const int threeNarrowColumns = 392;

        await using var session = await gate.OpenAsync(threeNarrowColumns, 844);
        await session.GotoAsync("/games?players=8");

        // Fewer than a full page of games play at eight, so there is no tile count to wait for.
        await session.Page.Locator("ul.grid > li").First.WaitForAsync();
        await session.Page.AddStyleTagAsync(new PageAddStyleTagOptions { Content = TextOverrideTests.TextSpacing });

        var captions = (await session.Page.EvaluateAsync<string[]>(Captions)).Select(ParseCaption).ToList();
        var unbounded = captions.Where(c => c.Players.Contains("or more", StringComparison.Ordinal)).ToList();

        foreach (var c in unbounded)
        {
            output.WriteLine($"\"{c.Players}\": {c.PlayersUnbroken}px unbroken in a {c.Column}px column, "
                             + $"{c.Lines} lines of {c.Line}px in a row of {c.RowHeight}px");
        }

        Assert.True(unbounded.Count > 0 && unbounded.All(c => c.PlayersUnbroken > c.Column + 1),
            "This case needs a game with no player ceiling on the page, whose phrase is wider than its column "
            + $"unbroken. It found {unbounded.Count}, so it can no longer tell a wrapping fact from a nowrap one.");

        Assert.All(unbounded, c => Assert.True(c.PlayersLines == 2,
            $"\"{c.Players}\" is {c.PlayersUnbroken}px in a {c.Column}px column and is drawn on "
            + $"{c.PlayersLines} line(s) rather than broken over two. SC 1.4.12 Text Spacing, Level AA."));

        foreach (var row in captions.GroupBy(c => Math.Round(c.Top)))
        {
            var tallest = row.Max(c => c.Lines * c.Line);

            Assert.All(row, c =>
            {
                Assert.True(Math.Abs(c.RowTop - row.First().RowTop) <= 1
                            && Math.Abs(c.RowHeight - row.First().RowHeight) <= 1,
                    "Two tiles in one row no longer share their caption track.");
                Assert.True(c.RowHeight >= tallest - 1,
                    $"A caption {tallest}px tall sits in a row {c.RowHeight}px tall, so it paints past its track.");
                Assert.True(c.RowTop + c.Content <= c.Bottom + 1, "A caption paints below its own tile.");
            });
        }

        var facts = await CaptionAsync(session);
        Assert.DoesNotContain(facts, f => f.Over > 1);
    }

    /// <summary>
    /// Each tile's title, and how far it reaches past the tile's list item: as the page draws it, or with every
    /// long word held whole.
    /// </summary>
    private const string Titles = """
        held => [...document.querySelectorAll("ul.grid > li")].map(li => {
          const title = li.querySelector(".tile-title");
          title.style.overflowWrap = held ? "normal" : "";
          const range = document.createRange();
          range.selectNodeContents(title);
          const right = Math.max(range.getBoundingClientRect().right, title.getBoundingClientRect().right);
          return Math.round(right - li.getBoundingClientRect().right) + "|" + title.textContent;
        })
        """;

    /// <summary>
    /// <b>A long word in a title breaks inside its tile</b> with SC 1.4.12's text spacing applied, at the
    /// narrowest column the grid draws. At 320px the columns are wider and every word fits.
    /// </summary>
    [BrowserFact]
    public async Task NoTitleReachesPastItsTileWithTheTextSpacedOut()
    {
        const int width = 392;

        await using var session = await gate.OpenAsync(width, 844);
        await session.GotoAsync("/games?players=8");
        await session.Page.Locator("ul.grid > li").First.WaitForAsync();
        await session.Page.AddStyleTagAsync(new PageAddStyleTagOptions { Content = TextOverrideTests.TextSpacing });

        static List<string> Past(string[] titles) =>
            [.. titles.Where(t => int.Parse(t[..t.IndexOf('|')], System.Globalization.CultureInfo.InvariantCulture) > 1)];

        var held = Past(await session.Page.EvaluateAsync<string[]>(Titles, true));
        var all = await session.Page.EvaluateAsync<string[]>(Titles, false);
        var past = Past(all);

        output.WriteLine($"{width}px: {all.Length} titles, {held.Count} past their tile with words held whole, "
                         + $"{past.Count} as drawn");

        Assert.True(held.Count > 0,
            $"No title at {width}px has a word wider than its tile, so this can no longer tell a title that "
            + "breaks from one that does not.");
        Assert.True(past.Count == 0,
            $"{past.Count} of {all.Length} title(s) reach past their tile at {width}px (px past|title): "
            + string.Join("; ", past.Take(6)) + ". SC 1.4.12 Text Spacing, Level AA.");
    }

    /// <summary>The games wall does not scroll in two dimensions at the normative Reflow viewport.</summary>
    /// <remarks>
    /// The same two readings the films wall's own theory takes, and deliberately the same two: a second
    /// reflow harness is how two pages come to disagree about what overflow means.
    /// </remarks>
    [BrowserFact]
    public async Task NoHorizontalScrollOnTheGamesWallAtTheNormativeViewport()
    {
        await using var session = await gate.OpenAsync(NormativeWidth, NormativeHeight);
        await session.GotoAsync("/games");
        await session.GridAsync();

        var widths = await session.Page.EvaluateAsync<int[]>(Scripts.DocumentWidths);
        var overflowing = await session.Page.EvaluateAsync<string[]>(Scripts.Overflowing);
        var columns = await session.Page.EvaluateAsync<int>(Scripts.GridColumns);

        output.WriteLine($"/games at {NormativeWidth}x{NormativeHeight}: scrollWidth {widths[0]}, "
                         + $"clientWidth {widths[1]}, {columns} grid column(s), "
                         + $"{overflowing.Length} element(s) past the viewport");
        foreach (var element in overflowing) output.WriteLine("  " + element);

        Assert.True(widths[0] <= widths[1],
            $"The games wall scrolls horizontally at {NormativeWidth}x{NormativeHeight}: scrollWidth "
            + $"{widths[0]} against clientWidth {widths[1]}. SC 1.4.10 Reflow, Level AA.");

        Assert.True(overflowing.Length == 0,
            $"{overflowing.Length} element(s) extend past the viewport on the games wall at "
            + $"{NormativeWidth}x{NormativeHeight}: " + string.Join("; ", overflowing.Take(6))
            + ". SC 1.4.10 Reflow, Level AA.");
    }

    /// <summary>
    /// The caption still fits its column with the reader's text doubled, at the narrowest width SC 1.4.4 is
    /// measured at.
    /// </summary>
    /// <remarks>
    /// 375x812 and not 320, for the reason <c>TextOverrideTests</c> records at length: SC 1.4.10 Reflow's
    /// 320px is a 1280px viewport at 400% at the DEFAULT text size, and SC 1.4.4 is the author's size
    /// doubled, so asking for both at once asks for something no criterion does. The 320px combination is
    /// measured below and printed, never gated.
    /// </remarks>
    [BrowserFact]
    public async Task NoCaptionFactOverflowsItsColumnOnTheGamesWallAtTwoHundredPercentText()
    {
        await using var session = await gate.OpenAsync(375, 812);
        await session.GotoAsync("/games");
        await session.GridAsync();

        await session.Page.AddStyleTagAsync(new PageAddStyleTagOptions { Content = DoubledText });
        await session.GridAsync();

        // THE OVERRIDE TOOK. A rule that lost to anything the page sets on the root would have been ignored
        // and every number below would be the ordinary page's.
        var root = await session.Page.EvaluateAsync<string>(
            "() => getComputedStyle(document.documentElement).fontSize");
        Assert.Equal("32px", root);

        var facts = await CaptionAsync(session);
        AssertEveryFactWasMeasured(facts, $"/games at 375x812 with a {root} root");

        var past = facts.Where(f => f.Over > 1).ToList();

        Assert.True(past.Count == 0,
            $"{past.Count} caption fact(s) reach past their own column at 375x812 with a {root} root: "
            + string.Join("; ", past.Select(f => $".{f.Class} \"{f.Text}\" {f.Width}px over a {f.Column}px "
                                                 + $"column, {f.Over}px past it"))
            + ". SC 1.4.4 Resize Text, Level AA.");

        var widths = await session.Page.EvaluateAsync<int[]>(Scripts.DocumentWidths);
        var overflowing = await session.Page.EvaluateAsync<string[]>(Scripts.Overflowing);

        output.WriteLine($"/games at 375x812, root {root}: scrollWidth {widths[0]}, clientWidth {widths[1]}, "
                         + $"{overflowing.Length} element(s) past the viewport");
        foreach (var element in overflowing.Take(8)) output.WriteLine("  " + element);

        Assert.True(widths[0] <= widths[1],
            $"The games wall scrolls horizontally at 375x812 with a {root} root: scrollWidth {widths[0]} "
            + $"against clientWidth {widths[1]}. SC 1.4.4 Resize Text, Level AA.");

        Assert.True(overflowing.Length == 0,
            $"{overflowing.Length} element(s) extend past the viewport at 200% text and 375x812: "
            + string.Join("; ", overflowing.Take(6)) + ". SC 1.4.4 Resize Text, Level AA.");
    }

    /// <summary>
    /// A PRINT-ONLY measurement of the caption at 200% text and Reflow's 320px width, which NO criterion
    /// requires.
    /// </summary>
    /// <remarks>
    /// <b>Nothing here may ever become a conformance assertion</b>, for the reason the films wall's own
    /// report carries: the two viewports stack to roughly 800% effective zoom and neither criterion asks
    /// for the other's condition. It is printed because the number is the useful one -- it says which part
    /// of the caption gives way first and by how much -- and because this is the combination the square tile
    /// was predicted to be worst at.
    /// </remarks>
    [BrowserFact]
    public async Task ReportTheGamesCaptionAtTwoHundredPercentTextAndReflowWidthWhichNoCriterionRequires()
    {
        await using var session = await gate.OpenAsync(NormativeWidth, 812);
        await session.GotoAsync("/games");
        await session.GridAsync();

        await session.Page.AddStyleTagAsync(new PageAddStyleTagOptions { Content = DoubledText });
        await session.GridAsync();

        var root = await session.Page.EvaluateAsync<string>(
            "() => getComputedStyle(document.documentElement).fontSize");

        // Rule T1 for a report: the only things asserted are that the override took and that the wall was
        // really rendered, because a report printed off a page that never applied either says nothing while
        // reading as though it said something.
        Assert.Equal("32px", root);
        Assert.Equal(Catalog.PageSize, await session.Page.Locator("ul.grid > li").CountAsync());

        output.WriteLine("=== 200% text at 320px on the games wall: NOT A CONFORMANCE VIEWPORT. SC 1.4.10 "
                         + "Reflow's 320px is 1280px at 400% at the DEFAULT text size, and SC 1.4.4 is that "
                         + "size doubled; both at once is neither criterion's requirement. ===");

        var facts = await CaptionAsync(session);
        AssertEveryFactWasMeasured(facts, $"/games at {NormativeWidth}x812 with a {root} root");

        var past = facts.Where(f => f.Over > 1).ToList();
        var widths = await session.Page.EvaluateAsync<int[]>(Scripts.DocumentWidths);
        var overflowing = await session.Page.EvaluateAsync<string[]>(Scripts.Overflowing);

        output.WriteLine($"  root {root}, scrollWidth {widths[0]}, clientWidth {widths[1]}, "
                         + $"{overflowing.Length} element(s) past the viewport, "
                         + $"{past.Count} caption fact(s) past their column");
        foreach (var fact in past.Take(8))
        {
            output.WriteLine($"  .{fact.Class} \"{fact.Text}\" {fact.Width}px over {fact.Column}px, "
                             + $"{fact.Over}px past it");
        }

        foreach (var element in overflowing.Distinct().Take(8)) output.WriteLine("  " + element);
    }
}
