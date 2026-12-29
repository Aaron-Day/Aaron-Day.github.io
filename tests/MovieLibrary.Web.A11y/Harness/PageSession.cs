using Microsoft.Playwright;
using MovieLibrary.Web.Pages;
using MovieLibrary.Web.Services;

namespace MovieLibrary.Web.A11y.Harness;

/// <summary>
/// One browser context and one page, plus the drivers that put the movies page into each of its states.
/// </summary>
/// <remarks>
/// <b>Every wait is on a known selector or a known string, and never on a fixed sleep.</b> A gate that slept
/// would be slow on a fast machine and wrong on a slow one, and - worse - a scan that ran before the state
/// arrived would report a clean pass on a DOM that was not the one under test. That is the same false pass a
/// static-HTML scanner gives for the boot shell, reached by a different route.
/// </remarks>
public sealed class PageSession : IAsyncDisposable
{
    /// <summary>
    /// The selector every wait-for-boot in this project uses. Public so that the live guard asserting the
    /// boot-failure shell cannot match it reads the same string this waits on. See <see cref="BootedAsync"/>.
    /// </summary>
    public const string BootedSelector = "#app main#main-content h1";

    /// <summary>
    /// The two pagers, each by the NAME its landmark carries.
    /// </summary>
    /// <remarks>
    /// <b>A wall has a pager above the tiles and another below them</b>, so a selector on
    /// <c>nav.pager</c> alone matches two elements -- and a Playwright locator that resolves to two throws
    /// a strict-mode violation rather than picking one. Every press and every reading in the gate says
    /// WHICH pager, and the one above is the default because it is the one a reader meets first.
    /// <para>
    /// The names are the assertion as well as the address: two landmarks both reading "Pagination" would
    /// be indistinguishable in a screen reader's landmark list, so a selector built from the name fails if
    /// that ever regresses.
    /// </para>
    /// </remarks>
    public const string AbovePager = "nav[aria-label='Pagination, above the movies']";

    public const string BelowPager = "nav[aria-label='Pagination, below the movies']";

    /// <summary>The size picker the walls offer, which is in the pager's own toolbar above the tiles.</summary>
    public const string SizePicker = "#page-size";

    /// <summary>The catalog address, as CatalogService requests it, matched for route interception.</summary>
    public const string CatalogPattern = "**/data/movies.json";

    /// <summary>
    /// The series index, and every series' own file: what a scan of the SERIES pages' loading and failure
    /// states has to intercept.
    /// </summary>
    /// <remarks>
    /// <b>These are why the methods below take a pattern.</b> They were hard-wired to
    /// <see cref="CatalogPattern"/>, which is movies.json alone -- so there was no way to put the series
    /// list or a series' own page into its loading or failed state from here, and neither state was ever
    /// scanned in a browser although both render a container, a sentence and a Try again button of their
    /// own. A pattern that covered every data file instead would have been worse: the movies page's own
    /// failure scans assert the exact number of catalog requests, and a wildcard would have counted the
    /// series documents into them.
    /// </remarks>
    public const string ShowsPattern = "**/data/shows.json";

    public const string SeriesPattern = "**/data/tv/*.json";

    /// <summary>
    /// Long enough for a cold WebAssembly boot on a loaded CI runner, short enough that a genuinely stuck
    /// page fails the gate instead of hanging it. Playwright's own default is 30 s; the boot is the slow part.
    /// </summary>
    private const int BootTimeout = 60_000;

    private readonly IBrowserContext context;
    private readonly string baseUrl;
    private int catalogCalls;

    public PageSession(IPage page, IBrowserContext context, string baseUrl)
    {
        Page = page;
        this.context = context;
        this.baseUrl = baseUrl;
    }

    public IPage Page { get; }

    /// <summary>How many times the page asked for the catalog. A subject floor for the state drivers.</summary>
    public int CatalogCalls => catalogCalls;

    /// <summary>The sentences the page renders, read from the page's own constants and never retyped.</summary>
    public static string CouldNotLoad => Movies.CouldNotLoad;

    public static string LoadingVisible => Movies.LoadingVisible;

    public static string LoadingSpoken => Movies.LoadingSpoken;

    /// <summary>The film page's own sentences. Different strings from the movies page's, and deliberately so:
    /// the gate tells the two pages apart by the words on screen as well as by the container's class.</summary>
    public static string FilmCouldNotLoad => FilmDetail.CouldNotLoad;

    public static string FilmLoadingVisible => FilmDetail.LoadingVisible;

    public static string NoSuchFilm => FilmDetail.NoSuchFilm;

    /// <summary>The SERIES LIST's own sentences: a third set of strings for the same reason the film page
    /// has a second, and the series PAGE below has a fourth.</summary>
    public static string TvCouldNotLoad => Tv.CouldNotLoad;

    public static string TvLoadingVisible => Tv.LoadingVisible;

    /// <summary>The SERIES page's own sentences.</summary>
    public static string ShowCouldNotLoad => ShowDetail.CouldNotLoad;

    public static string ShowLoadingVisible => ShowDetail.LoadingVisible;

    /// <summary>The EPISODE page's own failure sentence.</summary>
    public static string EpisodeCouldNotLoad => EpisodeDetail.CouldNotLoad;

    public static string NoSuchShow => ShowDetail.NoSuchShow;

    public string UrlFor(string address) => baseUrl + "/" + address.TrimStart('/');

    /// <summary>Loads an address and waits for Blazor to have replaced the boot shell with a real page.</summary>
    public async Task<IResponse?> GotoAsync(string address)
    {
        var response = await Page.GotoAsync(UrlFor(address), new PageGotoOptions { Timeout = BootTimeout });
        await BootedAsync();
        return response;
    }

    /// <summary>
    /// The one signal that Blazor has replaced the boot shell with a real page. <c>main#main-content</c> is
    /// MainLayout's own landmark - <c>MovieLibrary.Web.Tests.ShellTests</c> pins both the element and its id -
    /// and the <c>h1</c> inside it is the rendered page's own heading, so this says the layout AND the page
    /// are up.
    /// </summary>
    /// <remarks>
    /// <b>This used to be <c>#app h1</c>, which cannot survive the boot shell gaining a heading.</b> That
    /// gate worked only because index.html's shell happened to have no heading in it - and giving the shell
    /// a main landmark and an h1 is a real improvement for a reader navigating a failed boot, so the gate
    /// rested on something the project had a reason to change. With a heading in the shell, <c>#app h1</c>
    /// matches before WebAssembly starts: every GotoAsync returns on the parsed document,
    /// <c>.catalog-state</c> is absent so the settle wait waits for nothing, and axe scans the un-booted
    /// shell - which, with a landmark and a heading, may well be clean. Fifteen green scans of a page the
    /// gate never rendered, which is precisely the false pass this project exists to rule out. So the signal
    /// is MainLayout's own landmark, which the shell may never reproduce, and
    /// <c>BootFailureTests.TheBootGateSelectorCannotMatchTheBootFailureShell</c> is the live guard that keeps
    /// it that way.
    /// </remarks>
    public Task BootedAsync() =>
        Page.WaitForSelectorAsync(BootedSelector, new PageWaitForSelectorOptions { Timeout = BootTimeout });

    /// <summary>
    /// Holds the catalog fetch open for ever, which is the Loading state. The handler returns without
    /// resolving the route, so the request stays in flight exactly as a stalled download does.
    /// </summary>
    public Task HangTheCatalogAsync(string pattern = CatalogPattern) =>
        context.RouteAsync(pattern, _ => Interlocked.Increment(ref catalogCalls));

    /// <summary>Fails the catalog fetch, which is the Failed state.</summary>
    public Task FailTheCatalogAsync(string pattern = CatalogPattern) =>
        context.RouteAsync(pattern, async route =>
        {
            Interlocked.Increment(ref catalogCalls);
            await route.AbortAsync("connectionfailed");
        });

    /// <summary>
    /// Fails the FIRST fetch and holds every later one open: the Failed state, and then - after Try again -
    /// the retry-in-flight state, where the button carries aria-disabled and keeps its place.
    /// </summary>
    public Task FailThenHangTheCatalogAsync() =>
        context.RouteAsync(CatalogPattern, async route =>
        {
            if (Interlocked.Increment(ref catalogCalls) == 1) await route.AbortAsync("connectionfailed");
        });

    /// <summary>Serves a catalog body of this harness's choosing.</summary>
    public Task ServeCatalogAsync(string json) =>
        context.RouteAsync(CatalogPattern, async route =>
        {
            Interlocked.Increment(ref catalogCalls);
            await route.FulfillAsync(new RouteFulfillOptions
            {
                Status = 200,
                ContentType = "application/json; charset=utf-8",
                Body = json,
            });
        });

    /// <summary>Stops the catalog being intercepted, so a retry reaches the served file and succeeds.</summary>
    public Task ReleaseTheCatalogAsync() => context.UnrouteAsync(CatalogPattern);

    /// <summary>Waits for the one-sentence state paragraph to hold a sentence.</summary>
    public Task StateSentenceAsync(string sentence) => SentenceAsync(".catalog-state p", sentence);

    /// <summary>Waits for the one-sentence state paragraph on the FILM page to hold a sentence.</summary>
    public Task FilmSentenceAsync(string sentence) => SentenceAsync(".film-state p", sentence);

    /// <summary>Waits for the one-sentence state paragraph on the SERIES page to hold a sentence.</summary>
    public Task ShowSentenceAsync(string sentence) => SentenceAsync(".show-state p", sentence);

    /// <summary>
    /// Waits for the one-sentence state paragraph on the EPISODE page to hold a sentence. Only for the
    /// states that HAVE a sentence: a loaded episode's paragraph is its byline, which
    /// <see cref="EpisodeAsync"/> waits for instead.
    /// </summary>
    public Task EpisodeSentenceAsync(string sentence) => SentenceAsync(".episode-state p", sentence);

    /// <summary>Waits for the one-sentence state paragraph on the SERIES LIST to hold a sentence.</summary>
    public Task TvSentenceAsync(string sentence) => SentenceAsync(".tv-state p", sentence);

    /// <summary>Waits for the one-sentence state paragraph on the GAMES WALL to hold a sentence.</summary>
    public Task GamesSentenceAsync(string sentence) => SentenceAsync(".games-state p", sentence);

    /// <summary>
    /// Waits for the one-sentence state paragraph on a GAME's own page to hold a sentence. Only for the
    /// states that HAVE a sentence: a loaded game's first paragraph is its byline or the line naming what
    /// it expands, which <see cref="GameAsync"/> waits for instead.
    /// </summary>
    public Task GameSentenceAsync(string sentence) => SentenceAsync(".game-state p", sentence);

    /// <summary>
    /// One wait, parameterized by the container, because the SEVEN above differ in nothing else:
    /// <c>StateSentenceAsync</c>, <c>FilmSentenceAsync</c>, <c>ShowSentenceAsync</c>,
    /// <c>EpisodeSentenceAsync</c>, <c>TvSentenceAsync</c>, <c>GamesSentenceAsync</c> and
    /// <c>GameSentenceAsync</c>, one per state
    /// container. The THIRD page is
    /// what moved this out into a parameter -- each page has a state container of its own so the gate can
    /// tell which page it is looking at, and copies of one Playwright wait are how that design turns into
    /// drift -- and the count said "three" from then on, through the fourth and through the fifth being
    /// added directly above it.
    /// </summary>
    private Task SentenceAsync(string selector, string sentence) =>
        Page.Locator(selector)
            .Filter(new LocatorFilterOptions { HasTextString = sentence })
            .WaitForAsync(new LocatorWaitForOptions { Timeout = BootTimeout });

    /// <summary>
    /// Waits for a DETAIL page -- a film or a series -- to have its subject on it.
    /// </summary>
    /// <remarks>
    /// <c>dl.facts</c> is the Details list, which the Ready branch of either page always renders and which
    /// none of their other branches can, so it is the one signal that separates a loaded subject from one
    /// still loading and from an address no record answers. On the series page it is rendered in EVERY
    /// Ready branch, including the series that matched with no episode list, where there are no seasons to
    /// wait for and waiting on them would hang the gate on a page that is perfectly fine.
    /// </remarks>
    public Task SubjectAsync() =>
        Page.Locator("dl.facts").First.WaitForAsync(new LocatorWaitForOptions { Timeout = BootTimeout });

    /// <summary>
    /// Waits for the EPISODE page to have its episode on it.
    /// </summary>
    /// <remarks>
    /// <c>.episode-byline</c> and not <c>dl.facts</c>: this page renders no Details list, and its one
    /// <c>dl.facts</c> -- Additional information -- is there only for an episode carrying fields of the
    /// owner's own, so on every other episode <see cref="SubjectAsync"/> would wait for a list that is
    /// never coming and fail the gate on a timeout. A signal the subject decides is no signal at all.
    /// The byline is the paragraph the state container holds in the Ready-with-an-episode state
    /// and in no other -- the four states with no episode in them hold a plain sentence instead -- so it is
    /// the one signal that separates a loaded episode from one still loading and from an address no
    /// episode answers.
    /// <para>
    /// WHICH IS ALSO WHY A WRONG ADDRESS FAILS LOUDLY HERE. <c>Site.Filled</c> derives both of the episode
    /// page's parameters from the gate's own records; if one stopped resolving, the page would render its
    /// not-found state, this wait would time out, and the gate would say so -- rather than scanning a
    /// heading and a sentence and reading as a scan of an episode.
    /// </para>
    /// </remarks>
    public Task EpisodeAsync() =>
        Page.Locator(".episode-byline").First.WaitForAsync(new LocatorWaitForOptions { Timeout = BootTimeout });

    /// <summary>
    /// Waits for a GAME's own page to have its game on it.
    /// </summary>
    /// <remarks>
    /// <c>.game-art</c> and not <c>dl.facts</c>, for the reason <see cref="EpisodeAsync"/> gives for not
    /// using it either: this page's Details list is guarded on there being a fact to put in it, and the
    /// published collection holds a record with no age, no playtime, no complexity, no mechanic and no
    /// category, so a game deciding the signal is no signal at all. <c>.game-art</c> is rendered in every
    /// Ready-with-a-game branch and in none of the other three, so it separates a loaded game from one
    /// still loading and from an address no game answers.
    /// <para>
    /// WHICH IS ALSO HOW A STALE HANDLE FAILS LOUDLY. <c>Catalog.FirstGameHandle</c> is a literal, because
    /// the suite may not read the owner's published catalog to derive one; if the owner renamed that
    /// record, the page would render its not-found state, this wait would time out, and the gate would say
    /// so -- rather than scanning a heading and a sentence and reading as a scan of a game.
    /// </para>
    /// </remarks>
    public Task GameAsync() =>
        Page.Locator(".game-art").First.WaitForAsync(new LocatorWaitForOptions { Timeout = BootTimeout });

    /// <summary>
    /// Waits for the address this session loaded to have finished becoming whatever it becomes, so the scan cannot run against a
    /// page in transition. On the movies page and the series list that means a full page of tiles, on a film
    /// page the Details list; everywhere else the heading is the end of it.
    /// </summary>
    /// <remarks>
    /// <b>The pages WITHOUT a tile wall are asked about FIRST, and the order is the whole point.</b> All
    /// five pages render a state container with a state paragraph in it, and the five class names -
    /// <c>.catalog-state</c> for the movies list, <c>.film-state</c> for one film, <c>.tv-state</c> for the
    /// series list, <c>.show-state</c> for one series and <c>.episode-state</c> for one episode - exist
    /// only so that this can tell them apart; they share every styling rule in app.css. A detail page
    /// reaching a tile-grid arm would wait for a grid that is never coming and fail the gate on a
    /// timeout, and a page reaching NO arm would be scanned mid-fetch, with the heading reading "Loading
    /// series" and none of the page rendered: a green scan over a page that was not there, which is the
    /// failure this method exists to prevent and the one nothing else would report.
    /// <para>
    /// The series list waits on the same tile count as the movies page. Both page at
    /// <see cref="Catalog.PageSize"/> and the gate's catalog carries more than that of each, so a full
    /// page is the settled state on either route; <c>CatalogTests</c> pins both fixtures above that
    /// number, so this cannot start waiting for tiles that will never arrive.
    /// </para>
    /// <para>
    /// <b>THE ARMS ARE HAND-MAINTAINED AND A PAGE WITH NO ARM IS THE SILENT FAILURE.</b> The episode page
    /// is the fifth, and it could not reuse the series page's: that arm waits for a <c>dl.facts</c>, and
    /// the episode page renders one only for an episode carrying fields of the owner's own -- not for the
    /// bare first episode the arrival scans land on, and not in any of its four states with no episode in
    /// them -- so sharing <c>.show-state</c> would have failed those scans on a timeout. Sharing nothing
    /// and adding no arm is worse -- the page would be scanned mid-fetch, with its heading reading
    /// "Loading episode" and none of it rendered.
    /// </para>
    /// </remarks>
    public async Task SettledAsync()
    {
        // THE EPISODE PAGE IS TESTED FIRST, and that is not arbitrary: its own container is the only one on
        // its page, but a reader adding an arm below the film page's would have to know that. The order here
        // is most specific first.
        if (await Page.Locator(".episode-state").CountAsync() > 0)
        {
            await EpisodeAsync();
            return;
        }

        if (await Page.Locator(".film-state").CountAsync() > 0)
        {
            await SubjectAsync();
            return;
        }

        if (await Page.Locator(".show-state").CountAsync() > 0)
        {
            await SubjectAsync();
            return;
        }

        // ONE GAME BEFORE THE GAMES WALL. The two class names share no token -- ".game-state" and
        // ".games-state" are different tokens to a class selector, so neither arm can match the other's
        // page and the order is convention rather than correctness. It is kept because the order of this
        // whole method is "most specific first", and a reader adding a sixth container should find the
        // detail pages above the walls.
        if (await Page.Locator(".game-state").CountAsync() > 0)
        {
            await GameAsync();
            return;
        }

        if (await Page.Locator(".tv-state").CountAsync() > 0)
        {
            await GridAsync();
            return;
        }

        if (await Page.Locator(".games-state").CountAsync() > 0)
        {
            await GridAsync();
            return;
        }

        if (await Page.Locator(".catalog-state").CountAsync() > 0) await GridAsync();
    }

    /// <summary>
    /// Puts a saved-state document into this context's <c>localStorage</c> BEFORE the app boots, so the first
    /// render already has it. Call it before <see cref="GotoAsync"/>.
    /// </summary>
    /// <remarks>
    /// <b>An init script and not an <c>evaluate</c> after load</b>: the store is read once during boot, so a
    /// document written afterwards would need a reload to be seen, and the scan would otherwise be of a page
    /// that rendered with nothing saved. The key is <c>LocalPreferenceStorage.Key</c> itself rather than a copy of
    /// the string, so a renamed key cannot leave this seeding writing somewhere the app no longer reads.
    /// <para>
    /// The value is serialized a SECOND time on purpose: <paramref name="document"/> is JSON, and what the
    /// script needs in that position is a JavaScript string LITERAL holding it. Quoting it by hand is how an
    /// apostrophe in a list name would end the literal early.
    /// </para>
    /// </remarks>
    public Task SeedSavedStateAsync(string document) =>
        Page.Context.AddInitScriptAsync(
            $"localStorage.setItem({System.Text.Json.JsonSerializer.Serialize(LocalPreferenceStorage.Key)}, "
            + System.Text.Json.JsonSerializer.Serialize(document) + ");");

    /// <summary>Waits for the grid to hold a given number of tiles.</summary>
    public Task GridAsync(int tiles = Catalog.PageSize) =>
        Page.WaitForFunctionAsync(Scripts.TileCountIs, tiles,
            new PageWaitForFunctionOptions { Timeout = BootTimeout });

    /// <summary>
    /// Waits for one of the shell's announcer regions to hold text. An announcement arrives one settle delay
    /// after the render that armed it - see Announcer.SettleDelay - so this is the only honest way to scan a
    /// state in which a live region is non-empty.
    /// </summary>
    public Task AnnouncedAsync(string regionId, string text) =>
        Page.WaitForFunctionAsync(Scripts.RegionHolds, new[] { regionId, text },
            new PageWaitForFunctionOptions
            {
                Timeout = BootTimeout + (int)(Announcer.SettleDelay.TotalMilliseconds * 10),
            });

    /// <summary>The id of whatever holds focus, or the empty string when the body does.</summary>
    public Task<string> FocusedIdAsync() => Page.EvaluateAsync<string>(Scripts.FocusedId);

    /// <summary>A description of whatever holds focus, for a failure message a reader can act on.</summary>
    public Task<string> FocusedDescriptionAsync() => Page.EvaluateAsync<string>(Scripts.DescribeFocus);

    public async ValueTask DisposeAsync() => await context.CloseAsync();
}
