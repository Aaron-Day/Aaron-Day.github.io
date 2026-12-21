using MovieLibrary.Web.A11y.Harness;
using MovieLibrary.Web.Pages;
using Xunit.Abstractions;

namespace MovieLibrary.Web.A11y;

/// <summary>
/// The episode page in a real browser: the click that reaches it, and axe over each shape it takes.
/// </summary>
/// <remarks>
/// The arrival scan (<c>RouteScanTests</c>) already lands on the bare placed episode and on the plain
/// unplaced row, and it is deliberately LEFT as the only scan of the placeholder branch: the furnished
/// episode below is a second address for exactly that reason. See <c>Catalog.Furnished</c>.
/// <para>
/// None of the scans here renders an episode ROW: that is the series page's, and the one scan that puts rows
/// in front of axe is <c>DomStateTests.TheSeriesPageWithItsSeasonsOpenIsClean</c>. What this class does have
/// is the not-found state's link back to the series (<c>a.episode-series-link</c>), which sits in a paragraph
/// of its own for the reason EpisodeDetail.razor gives where it declares it.
/// </para>
/// </remarks>
[Collection(BrowserCollection.Name)]
public class EpisodePageTests(BrowserGate gate, ITestOutputHelper output)
{
    /// <summary>
    /// What a browser adds over the bUnit suite: the row link is reached by a real click through a real
    /// disclosure, which is the one sequence bUnit cannot run. The episodes are inside a closed
    /// <c>details</c>, so a reader has to open the season before the link exists as a target at all.
    /// </summary>
    /// <remarks>
    /// The destination is asserted against the LINK'S OWN TEXT, which is the claim: the page the click lands
    /// on is headed with the name the link carried, so a link that went to the wrong episode fails here.
    /// </remarks>
    [BrowserFact]
    public async Task OpeningASeasonAndClickingAnEpisodeReachesItsPage()
    {
        await using var session = await gate.OpenAsync();
        await session.GotoAsync(Site.ShowUrl);
        await session.SubjectAsync();

        await session.Page.Locator("details.season > summary").First.ClickAsync();

        var link = session.Page.Locator("details.season[open] ul.episode-list a").First;
        await link.WaitForAsync();
        var name = (await link.InnerTextAsync()).Trim();

        Assert.False(string.IsNullOrWhiteSpace(name), "the first episode link has no text to compare against");

        await link.ClickAsync();
        await session.EpisodeAsync();

        Assert.Equal(name, (await session.Page.Locator("h1").InnerTextAsync()).Trim());
    }

    /// <summary>
    /// The unplaced row, named. It is the shape where the artwork, the number and both controls are all
    /// absent, so it is NOT the placed page minus two controls.
    /// </summary>
    /// <remarks>
    /// <b>THE ADDRESS IS ONE RouteScanTests ALREADY SCANS ON ARRIVAL</b> (<c>Site.Addresses</c> yields this
    /// route, filled with the first unplaced row), so what this scan adds is not a page but a claim: the
    /// unplaced sentence is rendered and the shared-name sentence is not, which the arrival scan never asks.
    /// <para>
    /// <b>No image-alt, label or button-name, and each is measured.</b> No img exists on this page at all
    /// (the placeholder is a span and the nav icon an inline svg); the only form controls would be the
    /// rating radios and MarkKey is null for a season-0 row, so neither mark renders; the favorite button is
    /// absent for the same reason, Try again renders only in the failed state, #blazor-error-ui is
    /// display: none and the nav toggle is display: none at this width. Naming one would fail
    /// EveryNamedRuleHadASubject.
    /// </para>
    /// </remarks>
    [BrowserFact]
    public async Task AnUnplacedRowIsClean()
    {
        await using var session = await gate.OpenAsync();
        await session.GotoAsync(Site.UnplacedEpisodeUrl);
        await session.EpisodeAsync();

        // THE SENTENCE THIS STATE EXISTS FOR, pinned in both directions. Its sibling below pins the shared
        // name's PRESENCE and this pins its absence, but the thing that makes this the plain unplaced row is
        // that the unplaced sentence IS there. Without it, a page that rendered neither note would pass.
        Assert.Equal(1, await session.Page.Locator("p.episode-note").Filter(
            new() { HasTextString = EpisodeDetail.UnplacedSentence }).CountAsync());
        Assert.Equal(0, await session.Page.Locator("p.episode-note").Filter(
            new() { HasTextString = EpisodeDetail.SharedNameSentence }).CountAsync());

        var scan = await AxeScan.OfAsync(session.Page, "an unplaced row", output);
        scan.MustBeClean(["skip-link", "link-name", "listitem"]);
    }

    /// <summary>
    /// The furnished episode: the still, the overview and the owner's own fields, on an episode he does NOT
    /// have. One scan covers all four because they are independent branches, three of them in different
    /// columns and the fourth a full-width sibling of the grid, with no interaction between any of them.
    /// </summary>
    [BrowserFact]
    public async Task TheFurnishedEpisodeWithItsStillAndOverviewIsClean()
    {
        await using var session = await gate.OpenAsync();
        await session.GotoAsync(Site.FurnishedEpisodeUrl);
        await session.EpisodeAsync();

        // The subjects, named (rule T1): a still that did not render, an overview that did not, or an
        // owned episode would each leave this a scan of something the arrival scan already covers.
        Assert.Equal(1, await session.Page.Locator("img.episode-still").CountAsync());
        Assert.Equal(1, await session.Page.Locator("p.episode-overview").CountAsync());
        Assert.Contains("Not in your library", await session.Page.Locator(".episode-byline").InnerTextAsync());

        // AND THE OWNER'S OWN FIELDS, which only this address renders: the list is the fourth subject, and
        // Catalog.EpisodeExtras is what keeps it here. Counted as ROWS and not as the dl, because a page
        // that rendered the heading over an empty list would satisfy the dl.
        Assert.Equal(1, await session.Page.Locator("dl.facts").CountAsync());
        Assert.Equal(Catalog.EpisodeExtras.Count,
                     await session.Page.Locator("dl.facts > div").CountAsync());

        var scan = await AxeScan.OfAsync(session.Page, "a furnished, unowned episode", output);
        scan.MustBeClean(["skip-link", "listitem", "link-name", "image-alt", "label", "button-name"]);
    }

    /// <summary>
    /// The not-found state in a series that EXISTS, which offers the way back. The address list yields only
    /// the two resolving addresses, so this combination is scanned nowhere else.
    /// </summary>
    [BrowserFact]
    public async Task ANotFoundEpisodeInARealSeriesOffersTheWayBackAndIsClean()
    {
        await using var session = await gate.OpenAsync();
        await session.GotoAsync(Site.NoSuchEpisodeUrl);
        await session.EpisodeSentenceAsync(EpisodeDetail.NoSuchEpisode);

        Assert.Equal(1, await session.Page.Locator("a.episode-series-link").CountAsync());

        var scan = await AxeScan.OfAsync(session.Page, "an episode no slot answers, in a real series", output);
        scan.MustBeClean(["skip-link", "link-name", "listitem"]);
    }

    /// <summary>
    /// Two unplaced rows at one address: the page that renders the longest run of prose on the episode
    /// page, which no other scan reaches.
    /// </summary>
    [BrowserFact]
    public async Task AnUnplacedRowSharingItsAddressIsClean()
    {
        await using var session = await gate.OpenAsync();
        await session.GotoAsync(Site.SharedRowUrl);
        await session.EpisodeAsync();

        Assert.Equal(1, await session.Page.Locator("p.episode-note").Filter(
            new() { HasTextString = EpisodeDetail.SharedNameSentence }).CountAsync());

        var scan = await AxeScan.OfAsync(session.Page, "an unplaced row sharing its address", output);
        scan.MustBeClean(["skip-link", "link-name", "listitem"]);
    }
}
