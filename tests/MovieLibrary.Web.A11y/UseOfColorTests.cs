using MovieLibrary.Web.A11y.Harness;
using Xunit.Abstractions;

namespace MovieLibrary.Web.A11y;

/// <summary>
/// What colour does in the RENDERED page: the one link that sits inside running prose keeps a non-colour cue,
/// and the one caption fact with a colour of its own is actually in front of the gate that is said to measure
/// it.
/// </summary>
/// <remarks>
/// <para>
/// <b>SC 1.4.1 Use of Color, Level A</b> - not AA, and the level matters because this is the only Level A
/// criterion in this file. The criterion itself has no numeric threshold; the 3:1 comes from technique G183,
/// and failure F73 is the exact shape: a link distinguished from the text around it by color alone
/// needs 3:1 against that text to pass G183, and <c>--accent2</c> (#4da3ff) against
/// <c>--txt</c> (#e8eaf0) is <b>2.18:1</b>. NotFound's "Back to the library" is that shape, so the
/// underline is the only thing making it conform.
/// </para>
/// <para>
/// <b>What this adds to <c>StyleContractTests.AnInProseLinkIsDistinguishedByMoreThanItsColor</c>.</b> That
/// contract greps app.css for <c>a { text-decoration: underline }</c> and bans
/// <c>text-decoration: none</c> across every hand-written stylesheet. Its own remark names what it cannot
/// catch: an inline style in the markup, which no stylesheet scan reaches. That needs the rendered
/// page, and this is it: a computed <c>text-decoration-line</c> read off the element the criterion is
/// about.
/// </para>
/// <para>
/// Both addresses are walked because both render NotFound.razor by different paths - <c>/not-found</c> by
/// its route, <c>/zzz</c> by the router's own NotFoundPage - and a computed style is cheap enough that
/// covering the second costs nothing.
/// </para>
/// </remarks>
[Collection(BrowserCollection.Name)]
public class UseOfColorTests(BrowserGate gate, ITestOutputHelper output)
{
    /// <summary>The in-prose link, selected through the paragraph so that the shape is part of the query.</summary>
    private const string InProse = "main p a[href=\"movies\"]";

    [BrowserTheory]
    [InlineData("/not-found")]
    [InlineData(Site.UnmatchedUrl)]
    public async Task TheInProseLinkKeepsItsUnderlineInTheRenderedPage(string address)
    {
        await using var session = await gate.OpenAsync();
        await session.GotoAsync(address);

        // THE SUBJECT, before anything is said about it, and in two parts. The link has to be there, and it
        // has to be INSIDE A BLOCK OF PROSE - F73 is about a link a reader has to pick out of surrounding
        // text, and a link that is the whole of its paragraph is distinguished by its own position instead.
        // The day the sentence around it goes, this criterion stops applying here and the assertion below
        // would be covering nothing while still passing.
        var paragraph = session.Page.Locator("main p").Filter(
            new Microsoft.Playwright.LocatorFilterOptions { Has = session.Page.Locator("a[href=\"movies\"]") });

        Assert.Equal(1, await paragraph.CountAsync());

        var prose = (await paragraph.InnerTextAsync()).Trim();
        var label = (await session.Page.Locator(InProse).InnerTextAsync()).Trim();

        Assert.True(prose.Length > label.Length + 10,
            $"The link \"{label}\" is {label.Length} characters of a {prose.Length}-character paragraph "
            + $"(\"{prose}\"), so it is not a link inside a block of prose any more. SC 1.4.1 Use of Color "
            + "and technique failure F73 are about a link a reader has to pick out of the text around it; a "
            + "standalone link is distinguished by its own position. This assertion has stopped covering "
            + "anything - decide deliberately whether the underline still has to be pinned here.");

        var link = await session.Page.EvaluateAsync<string[]>(Scripts.InProseLink, InProse);
        var (what, decoration, color, around) = (link[0], link[1], link[2], link[3]);

        output.WriteLine($"=== {address}: {what} text-decoration-line {decoration}, "
                         + $"{color} on {around} (2.18:1, measured in app.css) ===");

        Assert.DoesNotContain("no element matches", what);

        Assert.True(decoration != "none",
            $"{what} on {address} computes text-decoration-line: none, so the only thing distinguishing it "
            + $"from the prose around it is color - and that is {color} on {around}, which app.css "
            + "measures at 2.18:1, far below the 3:1 technique G183 asks for before color "
            + "alone may do the job (SC 1.4.1 Use of Color, Level A, sets no number itself). Failure F73. app.css declares the underline itself rather "
            + "than leaving it to the browser's default, so that it is this project's own rule; an inline "
            + "style in the markup can still take it away, and that is what this reads the rendered page for.");

        Assert.Contains("underline", decoration);
    }

    /// <summary>
    /// A scanned WALL really does render the owner's own score, so what the gate reads about the gold is a
    /// reading and not a calculation.
    /// </summary>
    /// <remarks>
    /// <b>THIS ROW EXISTS BECAUSE TWO FILES CLAIMED A GATE READING THAT HAD NEVER HAPPENED.</b>
    /// <c>FilmText.OwnRating</c> and <c>PosterTileTests</c> both said "the rule that does run over this text
    /// is <c>color-contrast</c>, which measures the gold at 11.92:1 on <c>--bg</c> and passes it" -- and no
    /// scanned page had ever contained a <c>.tile-own-rating</c> element. His score is a browser-local
    /// preference, the harness seeded one in exactly one place, and that document carried lists only and
    /// loaded a film page rather than a wall; every other scan starts with empty saved state. So
    /// <c>color-contrast</c> had no subject of that kind, the 11.92:1 was arithmetic (correct arithmetic,
    /// recomputed, and recorded in app.css's token header), and the two comments read as citing the browser.
    /// That is the same shape as the "30 of 1,488" defect this branch spent two commits correcting.
    /// <para>
    /// <b>It also closes an asymmetry.</b> The franchise -- the other thing this branch put on a tile -- got
    /// an explicit browser subject check: <c>Catalog.Build</c> seeds one on every third record and
    /// <c>ReflowTests</c> fails if no <c>.tile-franchise</c> is on screen. The one new element with a COLOUR
    /// of its own had nothing. <c>Catalog.RatedPreferences</c> now seeds a score on every third film with the
    /// same stride, and the subject check below is written the way the franchise's is.
    /// </para>
    /// <para>
    /// <b>The subject check is on <c>color-contrast</c>'s own node list and not merely on the DOM.</b>
    /// <c>MustBeClean</c> already asserts that the rule had SOME subject in every scanned state, and on a
    /// page of text the first heading satisfies that -- so it cannot tell a scan that measured the gold from
    /// one that never saw it. <see cref="AxeScan.SubjectsOf"/> hands back what the rule was evaluated
    /// against, which is what makes "measures the gold" checkable. An undecided result would fail too:
    /// <c>color-contrast</c> is one of the three rules whose INCOMPLETE this project treats as a failure, so
    /// a gold axe could not resolve against its background reddens this row rather than passing quietly.
    /// </para>
    /// <para>
    /// SC 1.4.1 itself is still held by bUnit and nothing else, and that has not changed: the WORD "Your" is
    /// what tells his number from TMDB's, no axe rule can see its absence, and
    /// <c>PosterTileTests.HisOwnScoreSaysWhoseScoreItIsAndNotMerelyWhatItIs</c> is where that is written
    /// down. This row is about SC 1.4.3 Contrast (Minimum) and about the honesty of the sentence, not about
    /// 1.4.1.
    /// </para>
    /// </remarks>
    [BrowserFact]
    public async Task AWallScanRendersTheOwnersOwnScoreAndColorContrastMeasuresTheGold()
    {
        await using var session = await gate.OpenAsync();

        await session.SeedSavedStateAsync(Catalog.RatedPreferences());
        await session.GotoAsync("/");
        await session.GridAsync();

        var gold = session.Page.Locator(".tile-own-rating:visible");
        var showing = await gold.CountAsync();
        output.WriteLine($"=== {showing} visible .tile-own-rating element(s) on the movies wall ===");

        var scan = await AxeScan.OfAsync(session.Page, "a movies wall carrying the owner's own score", output);
        var measured = scan.SubjectsOf("color-contrast");

        foreach (var subject in measured.Where(s => s.Contains("tile-own-rating", StringComparison.Ordinal)))
            output.WriteLine("color-contrast was evaluated against " + subject);

        // Only OUR catalog can carry the subject. Under A11Y_BASE_URL the site is someone else's -- the keys
        // this seeding uses are the synthetic catalog's, so they match no film there -- and the published
        // site carries no rating of anyone's until a visitor gives one. Demanding the subject there would
        // report a missing FIXTURE as a regression. The scan below still runs, which is the point of that path.
        if (Gate.BaseUrl is null)
        {
            Assert.True(showing > 0,
                "No .tile-own-rating is on screen on the movies wall, so this scan would not have measured the "
                + "owner's own score at all -- and the comments in FilmText.OwnRating and PosterTileTests "
                + "that cite color-contrast on the gold would be citing a reading that never happened again. "
                + "Catalog.RatedPreferences seeds a score on every third film and PageSession.SeedSavedStateAsync "
                + "writes it before boot; check that both still reach this page.");

            // The words as well as the element, so a caption that rendered the number without saying whose it
            // is cannot satisfy the subject check that the colour argument rests on.
            Assert.Equal(
                "Your " + Catalog.OwnScore + "/10", (await gold.First.InnerTextAsync()).Trim());

            Assert.Contains(measured, s => s.Contains("tile-own-rating", StringComparison.Ordinal));
        }
        else
        {
            output.WriteLine(
                $"{Gate.BaseUrlVariable} is set, so the catalog is not ours and these keys match no film: "
                + "subject check skipped, the scan still ran.");
        }

        scan.MustBeClean("skip-link", "listitem");
    }
}
