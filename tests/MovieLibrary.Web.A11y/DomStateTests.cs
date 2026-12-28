using System.Globalization;
using Microsoft.Playwright;
using MovieLibrary.Web.A11y.Harness;
using MovieLibrary.Web.Components;
using MovieLibrary.Web.Models;
using Xunit.Abstractions;

namespace MovieLibrary.Web.A11y;

/// <summary>
/// The DOM states a route scan never reaches, each scanned where it is the only place something can be seen.
/// </summary>
/// <remarks>
/// <para>
/// A plain load with the live regions empty and the error bar display: none is ONE state.
/// Tasks 5 and 6 gave the movies page three of its own and filled the third with sixty tiles and a pager, and the
/// film page brings three more - loading, failed, and an address no record answers - so there are now twelve
/// states worth scanning, and each entry below says what it is the only place to catch. A film that LOADED is
/// not among them: that one is an arrival state and RouteScanTests scans it at /movies/{key}.
/// </para>
/// <para>
/// <b>Every scan here runs with no poster path on any record.</b> See Catalog for why that is a budget rule
/// and what it costs - briefly, the img branch of a tile is covered at the DOM level by
/// MovieLibrary.Web.Tests.MarkupContractTests and not by any scan here except
/// <see cref="OneRealPosterGivesAxeAnImgToLookAt"/>, whose single request is answered inside this process.
/// </para>
/// </remarks>
[Collection(BrowserCollection.Name)]
public class DomStateTests(BrowserGate gate, ITestOutputHelper output)
{
    /// <summary>
    /// The rules every state below has a subject for beyond AxeScan's own always-applicable set: the skip
    /// link, which only a booted page has, and the nav's own li elements. Rule T1 from the
    /// applicability side - a rule that went inapplicable stops covering anything while the scan stays
    /// green. The boot-failure shell has neither and so names neither.
    /// </summary>
    private static readonly string[] Booted = ["skip-link", "listitem"];

    /// <summary>
    /// The size <see cref="ReadyAtAChosenPageSizeIsClean"/> picks. One of <c>Paging.Sizes</c>, and not the
    /// default: a scan of a wall still paged at sixty would be the middle-page state over again.
    /// </summary>
    private const int Chosen = 20;

    /// <summary>The pages the gate's catalog makes at a size, by the grid's own ceiling division.</summary>
    private static int PagesAt(int size) => (Catalog.Records + size - 1) / size;

    /// <summary>
    /// State 1: Loading. The only state with the loading sentence on screen and its spoken form in
    /// #status-announcer, and the only one where the state container holds a message with no control in it.
    /// </summary>
    [BrowserFact]
    public async Task LoadingIsClean()
    {
        await using var session = await gate.OpenAsync();
        await session.HangTheCatalogAsync();

        await session.Page.GotoAsync(session.UrlFor("/"));
        await session.BootedAsync();
        await session.StateSentenceAsync(PageSession.LoadingVisible);
        await session.AnnouncedAsync("status-announcer", PageSession.LoadingSpoken);

        Assert.Equal(0, await session.Page.Locator("button.try-again").CountAsync());

        var scan = await AxeScan.OfAsync(session.Page, "loading", output);
        scan.MustBeClean(Booted);
    }

    /// <summary>
    /// State 2: Failed. The only state where the Try again button exists, so the only place axe can look at
    /// its name, its boundary and its contrast; and the only place the focus ring on a programmatically
    /// focused container can be seen at all.
    /// </summary>
    /// <remarks>
    /// The focus move and the alert are MUTUALLY EXCLUSIVE by Task 5's design, and this is where that gets
    /// checked in a browser. On a first load the page has just put focus on #app h1, which the focus helper
    /// treats as a keeper, so the move happens and #alert-region stays EMPTY. Asserting the region holds the
    /// sentence here would be asserting the defect.
    /// </remarks>
    [BrowserFact]
    public async Task FailedIsCleanAndHoldsFocusWithoutAlsoAlerting()
    {
        await using var session = await gate.OpenAsync();
        await session.FailTheCatalogAsync();

        await session.Page.GotoAsync(session.UrlFor("/"));
        await session.BootedAsync();
        await session.StateSentenceAsync(PageSession.CouldNotLoad);
        await session.Page.Locator("button.try-again").WaitForAsync();

        var focused = await session.Page.EvaluateAsync<bool>(
            "() => document.activeElement === document.querySelector(\"div.catalog-state\")");

        Assert.True(focused,
            "The failure did not leave focus on div.catalog-state[tabindex=-1]. It holds " +
            await session.FocusedDescriptionAsync() + ". The focus move is the PRIMARY failure channel on "
            + "this page and the alert is only the fallback, so losing the move means the failure is reported "
            + "by the less reliable route.");

        Assert.Equal(string.Empty, await session.Page.Locator("#alert-region").InnerTextAsync());

        var scan = await AxeScan.OfAsync(session.Page, "failed, focus on the state container", output);
        scan.MustBeClean(Booted);
    }

    /// <summary>
    /// State 3: Failed, with a retry in flight. The button carries aria-disabled="true", keeps its boundary
    /// and keeps its place in the tab order, and the sentence has gone back to the loading copy.
    /// </summary>
    /// <remarks>
    /// axe does not object to aria-disabled on a button - it is the mechanism WAI-ARIA defines for
    /// "unavailable but still perceivable and focusable" - so a rule firing in this state is a real finding
    /// rather than a false positive. The one that would be meaningful is color-contrast: choosing
    /// aria-disabled over the disabled attribute forfeits SC 1.4.3's exemption for an inactive component,
    /// because the control is still focusable and still receives events.
    /// </remarks>
    [BrowserFact]
    public async Task FailedWithARetryInFlightIsClean()
    {
        await using var session = await gate.OpenAsync();
        await session.FailThenHangTheCatalogAsync();

        await session.Page.GotoAsync(session.UrlFor("/"));
        await session.BootedAsync();
        await session.StateSentenceAsync(PageSession.CouldNotLoad);

        var button = session.Page.Locator("button.try-again");
        await button.ClickAsync();

        await session.Page.WaitForFunctionAsync(
            "() => document.querySelector(\"button.try-again\")?.getAttribute(\"aria-disabled\") === \"true\"");
        await session.StateSentenceAsync(PageSession.LoadingVisible);

        Assert.True(session.CatalogCalls >= 2,
            "The retry never reached the catalog, so this is still the Failed state and not the "
            + "retry-in-flight one. The scan would have been of the wrong DOM.");

        // The boundary, which is what a sighted user has instead of aria-disabled. Not a size assertion.
        var border = await button.EvaluateAsync<string>("el => getComputedStyle(el).borderTopWidth");
        output.WriteLine("try-again border while retrying: " + border);
        Assert.NotEqual("0px", border);

        var scan = await AxeScan.OfAsync(session.Page, "failed, retry in flight", output);
        scan.MustBeClean(Booted);
    }

    /// <summary>
    /// State 4: Ready, page 1. The grid - ul.grid[role=list] with sixty li - the count sentence, and the
    /// pager with Previous at a bound and Next live. The first state in this project's history with sixty of
    /// anything, and the first with target-size subjects well beyond the shell's own.
    /// </summary>
    [BrowserFact]
    public async Task ReadyPageOneIsClean()
    {
        await using var session = await gate.OpenAsync();
        await session.GotoAsync("/");
        await session.GridAsync();

        await ExpectPagerAsync(session, previousAtBound: true, nextAtBound: false);
        Assert.Equal(PageLabel(1, Catalog.Pages), await PageLabelAsync(session));

        var scan = await AxeScan.OfAsync(session.Page, "ready, page 1, 60 tiles", output);
        scan.MustBeClean(Booted);
    }

    /// <summary>
    /// State 5: Ready, a middle page. Both pager buttons live, and the only way in is to press Next - which
    /// also exercises the polite announcement the grid raises for a page change.
    /// </summary>
    [BrowserFact]
    public async Task ReadyOnAMiddlePageIsClean()
    {
        await using var session = await gate.OpenAsync();
        await session.GotoAsync("/");
        await session.GridAsync();

        await NextAsync(session).ClickAsync();
        await session.Page.WaitForFunctionAsync(
            "() => document.querySelector(\".pager span\")?.textContent?.startsWith(\"Page 2 \") === true");
        // Built from the fixture's own numbers, and formatted in en-US ON BOTH SIDES. BrowserGate pins the
        // context's locale to en-US, so the app groups 1,456 that way whatever machine this runs on - but
        // an interpolated {Catalog.Records:N0} formats in the RUNNER's culture, which on ubuntu-latest
        // happens to agree and on a de-DE machine would expect "1.456" and fail a correct app. The app
        // taking its culture from the browser is deliberate behavior that MoviesGridTests covers on its
        // own; the gate pins the browser and must then speak the same language back.
        //
        // EVERY placeholder carries :N0, because PosterGrid formats every number it speaks through
        // Number(v) => v.ToString("N0"). With 1,456 records none of the other three has a thousands separator,
        // so a bare {0} agrees today - and at 60,000 records the app would say "Page 2 of 1,000" while a bare
        // {0} expected "Page 2 of 1000". The comparison is a === inside WaitForFunctionAsync, so that would
        // surface as a 61 second timeout (AnnouncedAsync allows the boot timeout plus ten settle delays) that
        // says nothing about the text, against an app that was correct.
        var spoken = CultureInfo.GetCultureInfo("en-US");

        await session.AnnouncedAsync("status-announcer", string.Format(
            spoken,
            "Page 2 of {0:N0}. Showing {1:N0} to {2:N0} of {3:N0} movies.",
            Catalog.Pages, Catalog.PageSize + 1, Catalog.PageSize * 2, Catalog.Records));

        await ExpectPagerAsync(session, previousAtBound: false, nextAtBound: false);
        await session.GridAsync();

        var scan = await AxeScan.OfAsync(session.Page, "ready, a middle page, both pager buttons live", output);
        scan.MustBeClean(Booted);
    }

    /// <summary>
    /// State 5b: Ready, at a page size the reader chose. The only state with a wall paged at anything but
    /// the default, and the only one where a <c>select</c> sits in the grid's own toolbar.
    /// </summary>
    /// <remarks>
    /// <b>What only a browser can settle here.</b> axe over a native select beside a wrapped checkbox and
    /// four pager buttons -- <c>select-name</c>, <c>label</c> and <c>target-size</c> over controls that are
    /// laid out rather than merely marked up; that the choice really reaches the ADDRESS, which a test
    /// double's navigation manager cannot show; and the polite announcement, which the grid raises from a
    /// parameter hook and which no bUnit test can prove lands in the element a screen reader is listening
    /// to.
    /// <para>
    /// Twenty rather than a hundred, because it is the size that changes the most about the wall: the page
    /// count goes from 25 to 73 and the tiles on screen from sixty to twenty, so a picker that wrote
    /// nothing shows up as a wall that did not change rather than as a green scan over the same page.
    /// </para>
    /// </remarks>
    [BrowserFact]
    public async Task ReadyAtAChosenPageSizeIsClean()
    {
        await using var session = await gate.OpenAsync();
        await session.GotoAsync("/");
        await session.GridAsync();

        // BY ROLE AND NAME, which is the assertion: GetByRole finds nothing if the visible label's for/id
        // does not resolve, however right the markup looks. The locator is then used to drive the control,
        // so the test cannot pass against a select a reader could not name.
        var picker = session.Page.GetByRole(
            AriaRole.Combobox, new PageGetByRoleOptions { Name = "Movies per page" });

        var asked = Chosen.ToString(CultureInfo.InvariantCulture);
        Assert.Equal([asked], await picker.SelectOptionAsync(asked));

        await session.GridAsync(Chosen);

        // The choice is in the address, which is the whole reason it is not in a field: a wall he paged at
        // twenty on his phone is a link he can send himself.
        Assert.Contains("size=" + Chosen, session.Page.Url, StringComparison.Ordinal);
        Assert.Equal(PageLabel(1, PagesAt(Chosen)), await PageLabelAsync(session));

        // Spoken once, through the layout's own polite region. en-US on both sides, as the middle-page
        // state above explains at length.
        var spoken = CultureInfo.GetCultureInfo("en-US");
        await session.AnnouncedAsync("status-announcer", string.Format(
            spoken, "Page 1 of {0:N0}. Showing 1 to {1:N0} of {2:N0} movies.",
            PagesAt(Chosen), Chosen, Catalog.Records));

        await ExpectPagerAsync(session, previousAtBound: true, nextAtBound: false);

        var scan = await AxeScan.OfAsync(session.Page, "ready, 20 titles to a page", output);
        scan.MustBeClean([.. Booted, "select-name", "label", "target-size"]);
    }

    /// <summary>
    /// State 6: Ready, the last page. Next at a bound, and a SHORT page - sixteen tiles of 1,456 at a page
    /// size of sixty - which is the only state where the grid is not full.
    /// </summary>
    /// <remarks>
    /// Reached by pressing Next until it stops, because that is the only way in: the page number lives in a
    /// field on Movies.razor and Task 8 is what lifts it into the query string. Twenty-four presses is the
    /// honest cost of testing the path a user takes.
    /// </remarks>
    [BrowserFact]
    public async Task ReadyOnTheLastPageIsClean()
    {
        await using var session = await gate.OpenAsync();
        await session.GotoAsync("/");
        await session.GridAsync();

        var next = NextAsync(session);

        for (var page = 2; page <= Catalog.Pages; page++)
        {
            await next.ClickAsync();
            await session.Page.WaitForFunctionAsync(
                "label => document.querySelector(\".pager span\")?.textContent === label",
                PageLabel(page, Catalog.Pages));
        }

        await session.GridAsync(Catalog.OnTheLastPage);
        await ExpectPagerAsync(session, previousAtBound: false, nextAtBound: true);

        var scan = await AxeScan.OfAsync(
            session.Page, $"ready, the last page, {Catalog.OnTheLastPage} tiles", output);
        scan.MustBeClean(Booted);
    }

    /// <summary>
    /// State 7: Ready at 320px, with the nav's links wrapped onto a row of their own below the brand.
    /// </summary>
    /// <remarks>
    /// <b>This is the suite's only axe scan at 320px</b>, the narrowest width the project supports; every
    /// other scan runs at the gate's default 1280x1024. It is not redundant with state 4, which sees the
    /// same content in the wide layout. The precondition below establishes only that the list starts below
    /// the brand, not that the links share a row: stacked links would pass it too, and NavLayoutTests is what
    /// pins that they do not stack.
    /// </remarks>
    [BrowserFact]
    public async Task ReadyWithTheNavWrappedAt320IsClean()
    {
        await using var session = await gate.OpenAsync(320, 812);
        await session.GotoAsync("/");
        await session.GridAsync();

        var wrapped = await session.Page.EvaluateAsync<bool>(
            "() => document.querySelector(\"#nav-links\").getBoundingClientRect().top"
            + " >= document.querySelector(\"nav .brand\").getBoundingClientRect().bottom");

        Assert.True(wrapped,
            "The nav links are not on a row below the brand at 320px, so this is not the wrapped layout "
            + "and the scan would be of something else.");

        var scan = await AxeScan.OfAsync(session.Page, "ready, nav wrapped at 320x812", output);
        scan.MustBeClean(Booted);
    }

    /// <summary>
    /// State 8: after a client-side navigation, with #route-announcer holding the new page's name.
    /// </summary>
    /// <remarks>
    /// What this state has that a cold load does not is text in #route-announcer when axe runs: the test
    /// asserts the announcer is empty before it navigates. That text is NOT outside every landmark, which
    /// this remark used to say. The div is a child of .page and not of the main, but it carries
    /// aria-live="polite", and axe's isRegion helper counts a polite or assertive live region (as well as
    /// role alert, log or status, and the landmarks) as a region - so the region rule finds the text already
    /// inside one. Nor is this a state where the rule has a subject and the others do not: region is
    /// <c>{selector: "body *"}</c> with no matcher, so it has subjects in EVERY state, which is why it is in
    /// AxeScan.AlwaysApplicable. Both facts are read from the axe-core 4.14.0 bundle.
    /// <para>
    /// <b>This state got harder after Task 5.</b> Movies.razor answers both "/" and "/movies", so navigating
    /// between them changes no page type and the route announcer stays empty. The way in is a page-type
    /// change, and the only real link that makes one is the in-prose "Back to the library" on the not-found
    /// page - so the navigation runs in that direction. Deep-linking to /not-found first is itself a path a
    /// user takes.
    /// </para>
    /// </remarks>
    [BrowserFact]
    public async Task TheRouteAnnouncementStateIsClean()
    {
        await using var session = await gate.OpenAsync();
        await session.GotoAsync("/not-found");

        Assert.Equal(string.Empty, await session.Page.Locator("#route-announcer").InnerTextAsync());

        await session.Page.Locator("main a[href=\"movies\"]").ClickAsync();
        await session.GridAsync();
        await session.AnnouncedAsync("route-announcer", "Movies");

        var scan = await AxeScan.OfAsync(session.Page, "after a client-side navigation", output);
        scan.MustBeClean(Booted);
    }

    /// <summary>
    /// State 9: the error bar revealed. Because #blazor-error-ui is display: none, axe skips it on every
    /// other scan, so the Dismiss button's aria-label, the Reload control and the bar's own contrast are
    /// otherwise never checked at all.
    /// </summary>
    /// <remarks>
    /// Revealed with an inline display: block, which is exactly how the Blazor runtime reveals it - and the
    /// reason app.css puts the bar's layout rules on .error-ui-inner, since a stylesheet cannot override an
    /// inline style. The bar is also scanned on the boot-failure path in BootFailureTests, where it is
    /// revealed by a real failure; this state is the booted page with the bar up, which is what a runtime
    /// exception produces.
    /// </remarks>
    [BrowserFact]
    public async Task TheRevealedErrorBarIsClean()
    {
        await using var session = await gate.OpenAsync();
        await session.GotoAsync("/");
        await session.GridAsync();

        Assert.Equal("none",
            await session.Page.EvaluateAsync<string>(Scripts.DisplayOf, "blazor-error-ui"));

        Assert.True(await session.Page.EvaluateAsync<bool>(Scripts.RevealErrorBar));
        await session.Page.Locator("#blazor-error-ui .dismiss").WaitForAsync();

        Assert.Equal("block",
            await session.Page.EvaluateAsync<string>(Scripts.DisplayOf, "blazor-error-ui"));

        var scan = await AxeScan.OfAsync(session.Page, "error bar revealed on a booted page", output);
        scan.MustBeClean(Booted);
    }

    /// <summary>
    /// The one scan with a real img element in it, so that the tile's poster branch is not entirely
    /// unscanned in a browser.
    /// </summary>
    /// <remarks>
    /// ONE record carries a poster path, not sixty, and the request it makes is answered from inside this
    /// process with a 1x1 PNG by the route BrowserGate registers on every context. Dozens of live requests
    /// to image.tmdb.org per scanned state, from CI on a public repository, would make this gate red for
    /// CDN reasons rather than accessibility ones - and answering them locally means this project makes no
    /// external request of any kind, on any path, including the A11Y_BASE_URL path where the catalog
    /// under test is not one this harness wrote. That route is NOT this test's to arrange any more: it used
    /// to be a per-test call made only from here, which is exactly how the hole stayed open.
    /// </remarks>
    [BrowserFact]
    public async Task OneRealPosterGivesAxeAnImgToLookAt()
    {
        await using var session = await gate.OpenAsync();
        await session.ServeCatalogAsync(Catalog.OnePosterAmong(Catalog.PageSize));

        await session.GotoAsync("/");
        await session.GridAsync();

        var images = session.Page.Locator("ul.grid img");
        Assert.Equal(1, await images.CountAsync());
        Assert.Equal(string.Empty, await images.First.GetAttributeAsync("alt"));

        var scan = await AxeScan.OfAsync(session.Page, "ready, one real poster among sixty tiles", output);
        scan.MustBeClean(Booted);
    }

    // ======================================================== the film page's own states

    /// <summary>
    /// State 10: a film still loading. The only film-page state with the loading sentence on screen, and the
    /// only place a browser can check that the page says NOTHING while it loads.
    /// </summary>
    /// <remarks>
    /// The silence is the contract, not an omission. FocusOnNavigate has just put focus on the h1, which in
    /// this state reads "Loading movie…", so a reader has already heard those words; publishing them to
    /// #status-announcer as well would be the same sentence twice for one event. The movies page announces its
    /// own loading state because its heading says "Movies" and not "Loading movies", which is why these two
    /// pages differ here and why both are worth a scan.
    /// </remarks>
    [BrowserFact]
    public async Task AFilmStillLoadingIsCleanAndSaysNothing()
    {
        await using var session = await gate.OpenAsync();
        await session.HangTheCatalogAsync();

        await session.Page.GotoAsync(session.UrlFor(FilmAddress));
        await session.BootedAsync();
        await session.FilmSentenceAsync(PageSession.FilmLoadingVisible);

        Assert.Equal(0, await session.Page.Locator("button.try-again").CountAsync());
        Assert.Equal(string.Empty, await session.Page.Locator("#status-announcer").InnerTextAsync());

        var scan = await AxeScan.OfAsync(session.Page, "a film loading", output);
        scan.MustBeClean(Booted);
    }

    /// <summary>
    /// State 11: a film that could not be loaded. The film page's Try again button, and its failure focus
    /// move onto its own state container - a different element with a different class from the movies page's,
    /// so neither scan covers the other.
    /// </summary>
    [BrowserFact]
    public async Task AFilmThatFailedIsCleanAndHoldsFocusWithoutAlsoAlerting()
    {
        await using var session = await gate.OpenAsync();
        await session.FailTheCatalogAsync();

        await session.Page.GotoAsync(session.UrlFor(FilmAddress));
        await session.BootedAsync();
        await session.FilmSentenceAsync(PageSession.FilmCouldNotLoad);
        await session.Page.Locator("button.try-again").WaitForAsync();

        var focused = await session.Page.EvaluateAsync<bool>(
            "() => document.activeElement === document.querySelector(\"div.film-state\")");

        Assert.True(focused,
            "The failure did not leave focus on div.film-state[tabindex=-1]. It holds " +
            await session.FocusedDescriptionAsync() + ". The focus move is the PRIMARY failure channel and the "
            + "alert is only the fallback, so losing the move means the failure is reported by the less "
            + "reliable route.");

        // Mutually exclusive, exactly as on the movies page: the move happened, so nothing is alerted.
        Assert.Equal(string.Empty, await session.Page.Locator("#alert-region").InnerTextAsync());

        var scan = await AxeScan.OfAsync(session.Page, "a film that failed, focus on the state container", output);
        scan.MustBeClean(Booted);
    }

    /// <summary>
    /// State 12: an address with a key no record carries. The catalog loaded and the page is not broken -
    /// there is simply no such film - so there is no Try again button and no failure: a different state from
    /// State 11 and the one a stale bookmark or a hand-typed URL reaches.
    /// </summary>
    [BrowserFact]
    public async Task AnAddressNoFilmAnswersIsClean()
    {
        await using var session = await gate.OpenAsync();

        await session.GotoAsync("/movies/no-such-key");
        await session.FilmSentenceAsync(PageSession.NoSuchFilm);

        Assert.Equal(0, await session.Page.Locator("button.try-again").CountAsync());
        Assert.Equal(0, await session.Page.Locator("dl.facts").CountAsync());

        var scan = await AxeScan.OfAsync(session.Page, "an address no film answers", output);
        scan.MustBeClean(Booted);
    }

    /// <summary>
    /// State 13: the series LIST with its index fetch failed. A different container, a different sentence
    /// and a different Try again from the movies page's, and until the harness could intercept shows.json
    /// there was no way to reach this state in a browser at all.
    /// </summary>
    [BrowserFact]
    public async Task TheSeriesListThatFailedIsClean()
    {
        await using var session = await gate.OpenAsync();
        await session.FailTheCatalogAsync(PageSession.ShowsPattern);

        await session.GotoAsync("/tv");
        await session.TvSentenceAsync(PageSession.TvCouldNotLoad);
        await session.Page.Locator("button.try-again").WaitForAsync();

        Assert.Equal(0, await session.Page.Locator("ul.grid").CountAsync());

        var scan = await AxeScan.OfAsync(session.Page, "the series list that failed", output);
        scan.MustBeClean(Booted);
    }

    /// <summary>
    /// State 14: a series still loading. Silent, exactly as a film still loading is and for the same
    /// reason: the h1 reads "Loading series" and FocusOnNavigate has just put focus on it, so publishing
    /// the same words to #status-announcer would be one event said twice.
    /// </summary>
    [BrowserFact]
    public async Task ASeriesStillLoadingIsCleanAndSaysNothing()
    {
        await using var session = await gate.OpenAsync();
        await session.HangTheCatalogAsync(PageSession.SeriesPattern);

        await session.Page.GotoAsync(session.UrlFor(ShowAddress));
        await session.BootedAsync();
        await session.ShowSentenceAsync(PageSession.ShowLoadingVisible);

        Assert.Equal(0, await session.Page.Locator("button.try-again").CountAsync());
        Assert.Equal(0, await session.Page.Locator("details.season").CountAsync());

        var scan = await AxeScan.OfAsync(session.Page, "a series loading", output);
        scan.MustBeClean(Booted);
    }

    /// <summary>
    /// State 15: a series that could not be loaded, with focus left on its own state container - a fourth
    /// element with a fourth class, so none of the three scans above covers it.
    /// </summary>
    [BrowserFact]
    public async Task ASeriesThatFailedIsCleanAndHoldsFocusWithoutAlsoAlerting()
    {
        await using var session = await gate.OpenAsync();
        await session.FailTheCatalogAsync(PageSession.SeriesPattern);

        await session.Page.GotoAsync(session.UrlFor(ShowAddress));
        await session.BootedAsync();
        await session.ShowSentenceAsync(PageSession.ShowCouldNotLoad);
        await session.Page.Locator("button.try-again").WaitForAsync();

        var focused = await session.Page.EvaluateAsync<bool>(
            "() => document.activeElement === document.querySelector(\"div.show-state\")");

        Assert.True(focused,
            "The failure did not leave focus on div.show-state[tabindex=-1]. It holds " +
            await session.FocusedDescriptionAsync() + ". The focus move is the PRIMARY failure channel and "
            + "the alert is only the fallback, so losing the move means the failure is reported by the less "
            + "reliable route.");

        Assert.Equal(string.Empty, await session.Page.Locator("#alert-region").InnerTextAsync());

        var scan = await AxeScan.OfAsync(session.Page, "a series that failed, focus on the state container", output);
        scan.MustBeClean(Booted);
    }

    /// <summary>
    /// State 16: the episode page's failure, with focus left on its own state container - a fifth element
    /// with a fifth class, so none of the FOUR scans above covers it: the movies list (State 2), a film
    /// (State 11), the series list (State 13) and a series (State 15) each cover only their own. The
    /// episode page was the one record page with no browser-level proof that the move reaches a real
    /// element.
    /// </summary>
    [BrowserFact]
    public async Task AnEpisodeThatFailedIsCleanAndHoldsFocusWithoutAlsoAlerting()
    {
        await using var session = await gate.OpenAsync();
        await session.FailTheCatalogAsync(PageSession.SeriesPattern);

        await session.Page.GotoAsync(session.UrlFor(Site.EpisodeUrl));
        await session.BootedAsync();
        await session.EpisodeSentenceAsync(PageSession.EpisodeCouldNotLoad);
        await session.Page.Locator("button.try-again").WaitForAsync();

        var focused = await session.Page.EvaluateAsync<bool>(
            "() => document.activeElement === document.querySelector(\"div.episode-state\")");

        Assert.True(focused,
            "The failure did not leave focus on div.episode-state[tabindex=-1]. It holds " +
            await session.FocusedDescriptionAsync() + ". The focus move is the PRIMARY failure channel and "
            + "the alert is only the fallback, so losing the move means the failure is reported by the less "
            + "reliable route.");

        Assert.Equal(string.Empty, await session.Page.Locator("#alert-region").InnerTextAsync());

        var scan = await AxeScan.OfAsync(session.Page, "an episode that failed, focus on the state container", output);
        scan.MustBeClean(Booted);
    }

    /// <summary>
    /// State 17: an address with a slug no series carries. The index loaded and there is simply no such
    /// series, so there is no Try again - the same distinction the film page makes, and the state a stale
    /// bookmark reaches after the owner removes a series from the sheet.
    /// </summary>
    [BrowserFact]
    public async Task AnAddressNoSeriesAnswersIsClean()
    {
        await using var session = await gate.OpenAsync();

        await session.GotoAsync("/tv/no-such-slug");
        await session.ShowSentenceAsync(PageSession.NoSuchShow);

        Assert.Equal(0, await session.Page.Locator("button.try-again").CountAsync());
        Assert.Equal(0, await session.Page.Locator("dl.facts").CountAsync());

        var scan = await AxeScan.OfAsync(session.Page, "an address no series answers", output);
        scan.MustBeClean(Booted);
    }

    /// <summary>
    /// State 18: a wall with a favorite MARKED. The one state in the app that renders
    /// <c>aria-pressed="true"</c>, and the only one where a control's own appearance carries meaning.
    /// </summary>
    /// <remarks>
    /// <b>Three things are only checkable here and none of them is axe's job alone.</b> First, the pressed
    /// value is a STRING in the DOM: a bool-valued attribute would be present-and-empty when true and
    /// ABSENT when false, and ARIA reads both of those as undefined -- the same house rule the pager's
    /// aria-disabled is under, two screens up. Second, sixty of these sit on one page, so the scan is over
    /// a full grid rather than one tile: target-size, name uniqueness and nested-interactive all fail at
    /// scale or not at all, and a star absolutely positioned over its poster would overlap the tile beneath
    /// and make axe report target-size as INCOMPLETE, which <c>AxeScan.IncompleteIsAFailure</c> treats as a
    /// failure. Third, the press is a real click in a real browser, so the whole write path runs: the store
    /// edits its document, localStorage takes it, and a page that threw on the way would leave
    /// #blazor-error-ui revealed -- which the scan would then see.
    /// <para>
    /// Nothing is announced and nothing is asserted about the announcer, deliberately: aria-pressed on the
    /// control the reader just activated IS the report, and a region would say the same fact twice.
    /// </para>
    /// </remarks>
    [BrowserFact]
    public async Task AWallWithAFavoriteMarkedIsClean()
    {
        await using var session = await gate.OpenAsync();
        await session.GotoAsync("/");
        await session.GridAsync();

        var stars = session.Page.Locator("button.tile-fav");

        // A floor first: the scan below would be clean over a wall with no stars on it at all.
        Assert.Equal(Catalog.PageSize, await stars.CountAsync());

        var first = stars.First;
        Assert.Equal("false", await first.GetAttributeAsync("aria-pressed"));

        await first.ClickAsync();
        await session.Page.WaitForFunctionAsync(
            "() => document.querySelector(\"button.tile-fav\")?.getAttribute(\"aria-pressed\") === \"true\"");

        // The name does not move with the state, which is what makes the control findable by voice in both
        // states (SC 2.5.3) and what stops the state being said twice in two different ways.
        var named = await first.InnerTextAsync();
        Assert.StartsWith("Favorite, ", named.Trim(), StringComparison.Ordinal);

        var scan = await AxeScan.OfAsync(session.Page, "ready, one favorite marked", output);
        scan.MustBeClean(Booted);
    }

    /// <summary>
    /// State 19: a record page with both marks made - the star pressed and a SCORE chosen. The only state
    /// in the app that renders a radio group, and the only one with a checked radio in it.
    /// </summary>
    /// <remarks>
    /// <b>A grouped radio set is a thing axe can only judge in a browser.</b> The ten inputs share one
    /// name attribute, which is what makes them one group and one tab stop; lose the shared name and they
    /// are ten ungrouped radios, each its own stop, each announced without the group's legend. The DOM
    /// assertions below check the grouping and the legend directly because axe reports none of that: a page
    /// of ungrouped, individually-labeled radios is axe-clean and unusable with a screen reader.
    /// <para>
    /// The labels are WRAPPING, with no id and no for attribute, which is the house pattern the facet panel
    /// set - so each input's accessible name comes from its own label's text and nothing in the group
    /// depends on ids being unique across a page that also carries a cast list and a facts table. Choosing
    /// by ROLE and NAME here is the assertion for that: GetByRole finds nothing if the name does not
    /// resolve, however correct the markup looks.
    /// </para>
    /// <para>
    /// Both marks are made in one state on purpose. They sit in one section, so a scan with only one of
    /// them made would miss the combination - a pressed button beside a checked radio, both carrying their
    /// own boundary against the same panel - and target-size and contrast are exactly the rules that fail
    /// on a combination rather than on either control alone.
    /// </para>
    /// </remarks>
    [BrowserFact]
    public async Task ARecordPageWithBothMarksMadeIsClean()
    {
        await using var session = await gate.OpenAsync();

        await session.GotoAsync(FilmAddress);
        await session.SubjectAsync();

        var group = session.Page.Locator("fieldset.rating");
        var options = group.Locator("input[type=radio]");

        // Floors first: the scan below would be clean over a record page with no marks section at all, and
        // the group assertions would pass vacuously over a group that rendered no options.
        Assert.Equal(1, await group.CountAsync());
        Assert.Equal(TitlePreference.MaxRating, await options.CountAsync());
        Assert.NotEqual(string.Empty, (await group.Locator("legend").TextContentAsync())!.Trim());

        // AND THE LEGEND STILL NAMES THE GROUP THOUGH NOTHING ON SCREEN SHOWS IT. The owner asked for the
        // text above the stars to go, so the legend carries visually-hidden: it is clipped to a 1px box
        // rather than deleted, because a fieldset takes its accessible name from its first legend child
        // and a group without one announces ten radios called "1" through "10" with nothing saying what
        // they are. Asserting the ELEMENT's text would not catch the loss -- a legend that is present and
        // ignored reads the same that way -- so this asks the browser's own accessibility tree for a
        // group BY that name. It is the one assertion that fails if clipping a legend costs the name,
        // which is the whole risk the change was weighed against.
        var named = session.Page.GetByRole(
            AriaRole.Group, new PageGetByRoleOptions { Name = "Your rating out of 10", Exact = true });
        Assert.Equal(1, await named.CountAsync());

        // ONE GROUP: every option shares the one name. This is the stop count, and TabWalk's bound for a
        // record page is derived on the assumption that it holds.
        var names = await options.EvaluateAllAsync<string[]>("els => els.map(e => e.name)");
        Assert.Single(names.Distinct(StringComparer.Ordinal));

        // AND NOTHING IS CHECKED BEFORE ANYTHING IS CHOSEN, which is the REVERSE of what this asserted
        // while the group opened with a "Not rated" member. Ten stars and nothing else means no rating is
        // the group's EMPTY state: a checked option here would be a score the owner never gave, and it
        // would be saved the first time they pressed an arrow key. The way back to no score is no longer
        // an option in the group -- it is pressing the star that holds the score, or Delete on it.
        Assert.Equal(0, await options.Locator(":checked").CountAsync());

        var seven = session.Page.GetByRole(
            AriaRole.Radio, new PageGetByRoleOptions { Name = "7", Exact = true });

        await seven.CheckAsync();

        // Waited for in the DOM rather than trusted from the click: the choice runs through the store and
        // the group re-renders from the SAVED score, so this is the assertion that the write came back.
        await session.Page.WaitForFunctionAsync(Scripts.RatingChosenIs, "7");

        var star = session.Page.Locator("button.tile-fav");
        Assert.Equal(1, await star.CountAsync());
        Assert.Equal("false", await star.GetAttributeAsync("aria-pressed"));

        await star.ClickAsync();
        await session.Page.WaitForFunctionAsync(
            "() => document.querySelector(\"button.tile-fav\")?.getAttribute(\"aria-pressed\") === \"true\"");

        var scan = await AxeScan.OfAsync(session.Page, "a record page with both marks made", output);
        scan.MustBeClean(Booted);
    }

    /// <summary>
    /// State 20: a record page with the add-to-a-list panel OPEN. A disclosure, and a
    /// DOM state axe has never seen: a named group holding a visible label, a text
    /// box and a button, none of which is on screen while the panel is closed.
    /// </summary>
    /// <remarks>
    /// The closed half is asserted against a real browser because it is the one thing bUnit cannot see: the
    /// panel is hidden by the <c>hidden</c> attribute, its own <c>display: flex</c> would outrank the
    /// browser's rule, and only a stylesheet rule keeps it closed. A panel that was open all along would
    /// still pass the scan below, so the visibility is checked on both sides of the press.
    /// </remarks>
    [BrowserFact]
    public async Task ARecordPageWithTheAddPanelOpenIsClean()
    {
        await using var session = await gate.OpenAsync();

        await session.GotoAsync(FilmAddress);
        await session.SubjectAsync();

        var toggle = session.Page.Locator("button.list-add");
        var panel = session.Page.Locator("#list-add-panel");

        Assert.Equal(1, await toggle.CountAsync());
        Assert.Equal("false", await toggle.GetAttributeAsync("aria-expanded"));
        // IsVisibleAsync is false for a missing element too, so the panel's PRESENCE is asserted on its own:
        // aria-controls must never point at nothing, and "hidden" must not be confused with "absent".
        Assert.Equal(1, await panel.CountAsync());
        Assert.False(await panel.IsVisibleAsync(), "The closed add panel is visible: nothing is hiding it.");

        await toggle.ClickAsync();

        Assert.Equal("true", await toggle.GetAttributeAsync("aria-expanded"));
        Assert.True(await panel.IsVisibleAsync(), "The open add panel is not visible.");
        Assert.Equal(1, await session.Page.GetByRole(
            AriaRole.Group, new PageGetByRoleOptions { Name = ListChoices.AddPanelName, Exact = true }).CountAsync());
        Assert.Equal(1, await panel.GetByLabel("Name for a new list").CountAsync());

        var scan = await AxeScan.OfAsync(session.Page, "a record page with the add panel open", output);
        scan.MustBeClean(Booted);
    }

    /// <summary>
    /// State 21: the series page with its seasons OPEN. The one state in which axe can see an episode row
    /// at all -- every season starts closed, a closed disclosure's contents are hidden, and the row link,
    /// the row number and the Missing mark are therefore evaluated by no scan in this project.
    /// </summary>
    /// <remarks>
    /// <b>EVERY season, and not the first.</b> Owned comes from the front of the fixture
    /// (Catalog.cs, BuildSeasons), so seasons 1 to 3 of the furnished series are complete: a scan that
    /// opened the first <c>details.season</c> would put rows in front of axe with no Missing mark among
    /// them, which is the one thing in a row that exists to be read rather than looked at. The marks are
    /// asserted below rather than counted off a season index, so a fixture that moves the gap fails here
    /// by name.
    /// <para>
    /// It is a SERIES-page state and it is here rather than with the episode page's scans for that reason.
    /// The episode page's own task is what made it reachable -- the click-through test opens a season --
    /// but what it scans is <c>/tv/{slug}</c>.
    /// </para>
    /// <para>
    /// <b>link-in-text-block is not named, and the rule had no subject when it was measured HERE.</b> This
    /// is the only scan in the project that puts an episode row in front of axe, so it is where the claim
    /// belongs, and the claim was re-measured on this state rather than carried over: a detailed run of this
    /// row reported 49 passes and 42 inapplicable rules, with link-in-text-block among the inapplicable and
    /// link-name, listitem and target-size among the applicable. The row is a
    /// grid (ShowDetail.razor.css, <c>.episode-list li</c>), so the link's nearest block ancestor is the
    /// title cell that holds nothing but the link: a link alone in its block is not a link in a block of
    /// text, and the rule had no subject here. It would begin to apply the day <c>.episode-list li</c>
    /// stopped being a grid, and the first sign would be this scan reporting on it.
    /// </para>
    /// </remarks>
    [BrowserFact]
    public async Task TheSeriesPageWithItsSeasonsOpenIsClean()
    {
        await using var session = await gate.OpenAsync();
        await session.GotoAsync(ShowAddress);
        await session.SubjectAsync();

        var summaries = session.Page.Locator("details.season > summary");
        var seasons = await summaries.CountAsync();

        Assert.True(seasons >= 2, $"{seasons} season(s) on the series page; CatalogTests pins two or more.");

        for (var s = 0; s < seasons; s++) await summaries.Nth(s).ClickAsync();

        await session.Page.Locator("details.season[open] ul.episode-list a").First.WaitForAsync();

        // The subjects this state exists for, named and not counted (rule T1): a scan over an open season
        // with no rows in it reports on the same closed page the arrival scan already covers.
        var episodeLinks = await session.Page.Locator("ul.episode-list a").CountAsync();
        Assert.True(episodeLinks > 1, $"{episodeLinks} episode link(s) with every season open; the scan needs "
                                      + "more than one to say anything about the spacing between rows.");
        Assert.True(await session.Page.Locator("span.episode-missing").CountAsync() > 0,
            "no Missing mark is visible with every season open, so the mark is still evaluated by no scan.");

        var scan = await AxeScan.OfAsync(session.Page, "the series page, seasons open", output);
        scan.MustBeClean(Booted);
    }

    /// <summary>The film page address these states use: the one record Catalog furnishes for it.</summary>
    private static string FilmAddress => Site.FilmUrl;

    private static string ShowAddress => Site.ShowUrl;

    /// <summary>
    /// The pager label exactly as PosterGrid speaks it, and the reason this is a helper rather than a
    /// concatenation at each call site. PosterGrid.PageLabelFor is
    /// <c>$"Page {Number(page)} of {Number(PageCount)}"</c> and Number is <c>ToString("N0")</c>, so BOTH
    /// numbers carry group separators. A bare <c>"Page 1 of " + Catalog.Pages</c> agrees only while the
    /// page count stays under a thousand: raise Catalog.Records to 60,000 and the app says
    /// "Page 1 of 1,000" while the concatenation expects "Page 1 of 1000", so the test fails an app that is
    /// correct. en-US because the browser context is pinned to it, as the announcement expectation above is.
    /// </summary>
    private static string PageLabel(int page, int of) =>
        string.Format(CultureInfo.GetCultureInfo("en-US"), "Page {0:N0} of {1:N0}", page, of);

    private static Task<string> PageLabelAsync(PageSession session) =>
        session.Page.Locator(PageSession.AbovePager + " span").InnerTextAsync();

    /// <summary>
    /// The Next button in the pager ABOVE the tiles. Scoped, because a wall has two pagers and a locator
    /// resolving to two elements is a strict-mode violation rather than a choice. That the one below does
    /// the same thing is PosterGridTests' claim, over the component that renders both from one fragment;
    /// what the gate adds is that both are PRESENT and agree, which <see cref="ExpectPagerAsync"/> pins.
    /// </summary>
    private static ILocator NextAsync(PageSession session) =>
        session.Page.Locator(PageSession.AbovePager)
            .GetByRole(AriaRole.Button, new LocatorGetByRoleOptions { Name = "Next" });

    /// <summary>
    /// Both pager buttons, their aria-disabled values, and a floor under the whole thing: the pager has to
    /// have TWO buttons for any of this to mean anything.
    /// </summary>
    private static async Task ExpectPagerAsync(PageSession session, bool previousAtBound, bool nextAtBound)
    {
        // FOUR buttons and two pagers: the wall is paged from above the tiles and from below them.
        Assert.Equal(4, await session.Page.Locator("nav.pager button").CountAsync());

        foreach (var pager in new[] { PageSession.AbovePager, PageSession.BelowPager })
        {
            await ExpectOnePagerAsync(session, pager, previousAtBound, nextAtBound);
        }
    }

    /// <summary>
    /// One pager's two buttons and their bounds. Both pagers are put through this, because a pager showing
    /// a live Next while the other shows it greyed would be telling the reader two different things about
    /// where he is -- and they are rendered from one fragment precisely so that cannot happen.
    /// </summary>
    private static async Task ExpectOnePagerAsync(
        PageSession session, string pager, bool previousAtBound, bool nextAtBound)
    {
        var buttons = session.Page.Locator(pager + " button");
        Assert.Equal(2, await buttons.CountAsync());

        var scope = session.Page.Locator(pager);
        var previous = scope.GetByRole(AriaRole.Button, new LocatorGetByRoleOptions { Name = "Previous" });
        var next = scope.GetByRole(AriaRole.Button, new LocatorGetByRoleOptions { Name = "Next" });

        // Rendered from a string and never from a bool: a bool attribute is present-and-empty when true and
        // absent when false, and ARIA reads BOTH of those as undefined. So the absent case is asserted as
        // null rather than as "false", which is what the markup actually does.
        Assert.Equal(previousAtBound ? "true" : null, await previous.GetAttributeAsync("aria-disabled"));
        Assert.Equal(nextAtBound ? "true" : null, await next.GetAttributeAsync("aria-disabled"));

        // NEITHER BUTTON IS EVER REALLY DISABLED, whatever bound it is at, and it is still focusable. That
        // is the whole of PosterGrid's house rule: the disabled ATTRIBUTE on the focused element takes it out
        // of the tab order, focus falls back to the document body, and the user's next Tab restarts from
        // above the skip link - twice a visit for someone paging through 25 pages by keyboard.
        // Asserted against the DOM and NOT with Playwright's Locator.IsDisabledAsync, which reports an
        // aria-disabled button as disabled. That is Playwright's actionability heuristic rather than the
        // DOM, so the obvious assertion was testing the test framework; it is also why nothing in this
        // project may call ClickAsync on a button sitting at its bound - the call would wait for the button
        // to become "enabled" and time out on markup that is correct.
        Assert.True(await StaysFocusableAsync(session, pager, "Previous"));
        Assert.True(await StaysFocusableAsync(session, pager, "Next"));
    }

    /// <summary>
    /// Whether a pager button carries no real disabled state and can still take focus.
    /// </summary>
    private static Task<bool> StaysFocusableAsync(PageSession session, string pager, string label) =>
        session.Page.EvaluateAsync<bool>(Scripts.TakesFocusAndIsNotDisabled, new { pager, label });
}
