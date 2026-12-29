using Microsoft.Playwright;

namespace MovieLibrary.Web.A11y.Harness;

/// <summary>
/// One browser and one server for the whole test run, shared through a single xunit collection -- plus a
/// second browser launched lazily for the coarse-pointer rows, because a touchscreen laptop's pointer
/// features come from a launch flag and cannot be set on a context.
/// </summary>
/// <remarks>
/// <para>
/// One collection for every class in this project, which means the classes do not run in parallel. That is
/// deliberate: these tests measure layout at five viewports and read <c>document.activeElement</c>, and both
/// are cheaper and steadier with one browser answering one page at a time than with a browser per class.
/// The coarse-pointer browser is the one exception and it answers one page at a time as well; serial
/// execution is also what makes <see cref="CoarseBrowserAsync"/>'s unguarded lazy assignment safe.
/// </para>
/// <para>
/// <b>Nothing in here throws when the harness is missing.</b> <see cref="InitializeAsync"/> returns having done
/// nothing, and every test that would have used it was already Skipped by <see cref="Gate.Unavailable"/> at
/// discovery. A fixture that threw would turn the whole collection red on a machine with no browser.
/// </para>
/// </remarks>
public sealed class BrowserGate : IAsyncLifetime
{
    private IPlaywright? playwright;
    private IBrowser? browser;
    private IBrowser? coarseBrowser;
    private IBrowser? clampedBrowser;
    private SiteServer? server;

    /// <summary>The origin the published site is answering on, with no trailing slash.</summary>
    public string BaseUrl { get; private set; } = string.Empty;

    /// <summary>
    /// Brings up whatever this run can have: the site and a browser, a browser alone, or nothing at all.
    /// </summary>
    /// <remarks>
    /// <b>The two halves are independent, and that is what lets the editor scan run on its own.</b>
    /// <see cref="Gate.EditorUnavailable"/> asks for a browser and a dev server and nothing about a published
    /// site, so a run with <c>A11Y_EDITOR_URL</c> set and no <c>A11Y_SITE_ROOT</c> gets a browser, leaves
    /// <see cref="BaseUrl"/> empty, and skips every <see cref="BrowserFactAttribute"/> row - which is correct:
    /// those rows scan the published site, and there is none here to scan.
    /// </remarks>
    public async Task InitializeAsync()
    {
        var noSite = Gate.Unavailable;

        if (noSite is not null && Gate.EditorUnavailable is not null) return;

        if (noSite is null)
        {
            if (Gate.BaseUrl is { } external)
            {
                BaseUrl = external.TrimEnd('/');
            }
            else
            {
                var root = Gate.SiteRoot!;
                Catalog.WriteInto(root);
                server = await SiteServer.StartAsync(root);
                BaseUrl = server.BaseUrl;
            }
        }

        playwright = await Playwright.CreateAsync();
        browser = await LaunchAsync();
    }

    private Task<IBrowser> LaunchAsync(params string[] args) =>
        playwright!.Chromium.LaunchAsync(new BrowserTypeLaunchOptions
        {
            Channel = Gate.Channel,   // null means Playwright's own Chromium
            Headless = true,
            Args = args,
        });

    /// <summary>
    /// A second browser, launched on first use, that reports a touchscreen LAPTOP's pointer features.
    /// </summary>
    /// <remarks>
    /// <b>A launch flag and not a context option, MEASURED.</b> <c>HasTouch</c> reports
    /// <c>(hover: none)</c> and <c>(pointer: coarse)</c> -- a phone -- and no CDP media emulation can put
    /// <c>hover</c> back, because <c>hover</c>, <c>any-hover</c>, <c>pointer</c> and <c>any-pointer</c>
    /// resolve from <c>blink::Settings</c> and not from <c>Emulation.setEmulatedMedia</c>'s media-feature
    /// overrides. The Blink settings are read once at launch.
    /// <para>
    /// <b>ALL FOUR SETTINGS, and the hover pair is why this row went red on CI.</b> The flag used to set
    /// <c>availablePointerTypes</c> alone and leave the hover features to whatever the browser pushed. Local
    /// Edge pushes <c>hover: hover</c>, so the row passed here and nowhere else: under Ubuntu's headless
    /// Chromium it reported <c>hover: none</c> -- a phone -- and the row failed on its own first assertion
    /// rather than passing vacuously, which is what that assertion is for.
    /// </para>
    /// <para>
    /// The values are Blink's own bitmasks: pointer <c>coarse = 2</c> and <c>fine = 4</c>, so
    /// <c>availablePointerTypes=6</c> is both and <c>(any-pointer: coarse)</c> matches; hover
    /// <c>hover = 2</c>, so <c>availableHoverTypes=2</c> and <c>primaryHoverType=2</c> keep
    /// <c>(hover: hover)</c> while <c>primaryPointerType=4</c> keeps the primary pointer a mouse. That is a
    /// touchscreen LAPTOP, which is the machine this project's reveals are written for.
    /// </para>
    /// </remarks>
    private async Task<IBrowser> CoarseBrowserAsync() =>
        coarseBrowser ??= await LaunchAsync(
            "--blink-settings=availablePointerTypes=6,primaryPointerType=4,"
            + "availableHoverTypes=2,primaryHoverType=2");

    /// <summary>
    /// The minimum font size <see cref="ClampedBrowserAsync"/> emulates, in CSS px. 20 because it is above
    /// the 16px root this app renders at, so the clamp is unambiguously in force -- a value at or below the
    /// root would leave a test unable to tell an applied clamp from no clamp at all.
    /// </summary>
    public const int MinimumFontSize = 20;

    /// <summary>
    /// A third browser, launched on first use, with the reader's MINIMUM FONT SIZE raised -- the Chrome and
    /// Edge setting, not a zoom and not a text-spacing override.
    /// </summary>
    /// <remarks>
    /// <b>A launch flag for the same reason the coarse pointer needs one: Blink reads the setting once at
    /// launch, and no context option or CDP call sets it.</b> Both flags together, because
    /// <c>minimumFontSize</c> governs absolute sizes and <c>minimumLogicalFontSize</c> the keyword ones.
    /// <para>
    /// <b>What it changes, MEASURED, because it is narrower than it sounds.</b> The clamp raises the
    /// computed font size text is RENDERED at, and <c>getComputedStyle</c> reports the raised value --
    /// but font-relative LENGTHS keep resolving against the SPECIFIED size, so <c>em</c> and <c>rem</c>
    /// margins, paddings and widths do not move at all. Anything whose height is a line box grows; any
    /// reserve written as a length does not. That asymmetry is a defect generator, it is invisible in
    /// every stylesheet assertion this project makes, and it is why this browser exists: see
    /// <c>RatingChoice.razor.css</c>'s reserve comment and
    /// <see cref="MovieLibrary.Web.A11y.RatingReserveTests"/>.
    /// </para>
    /// <para>
    /// A test using it MUST assert the clamp took before measuring anything else. A flag Blink stopped
    /// honouring would leave the row measuring an ordinary page and reporting a clean pass over a check
    /// that never ran, which is the failure <c>TextOverrideTests</c> guards the same way.
    /// </para>
    /// </remarks>
    private async Task<IBrowser> ClampedBrowserAsync() =>
        clampedBrowser ??= await LaunchAsync(
            "--blink-settings=minimumFontSize=" + MinimumFontSize
            + ",minimumLogicalFontSize=" + MinimumFontSize);

    /// <summary>
    /// A fresh browser context sized to one viewport, wrapped in the helpers the state drivers need. Every
    /// test opens its own: a context carries the route interceptions that produce the Loading and Failed
    /// states, and those must not leak into the next test.
    /// </summary>
    /// <param name="coarsePointer">
    /// Opens the context in a browser where <c>any-pointer: coarse</c> matches AND <c>hover: hover</c> still
    /// does -- the touchscreen LAPTOP, which is the query this project's controls ask. NOT <c>IsMobile</c>
    /// and NOT <c>HasTouch</c>: both set <c>hover: none</c> as well, which is a PHONE, and these reveals
    /// exist for the machine with a finger and a mouse. Under a phone the hide never applies, so the
    /// coarse-pointer restore could be deleted with every assertion still passing.
    /// <see cref="Scripts.PointerFacts"/> is how a test proves which machine it got, and the finger row
    /// asserts both features. Default false, so every existing caller still gets the mouse it was written for.
    /// </param>
    /// <param name="baseUrl">
    /// An origin to resolve this session's addresses against, in place of <see cref="BaseUrl"/>. The editor
    /// scan passes the dev server it was pointed at; everything else leaves it null and gets the published
    /// site this fixture is serving.
    /// </param>
    public async Task<PageSession> OpenAsync(
        int width = 1280, int height = 1024, bool coarsePointer = false, bool clampedFont = false,
        string? baseUrl = null)
    {
        // Not both: each is a separate browser process, and a test asking for both is asking for a machine
        // that does not exist here rather than getting one silently picked for it.
        Assert.False(coarsePointer && clampedFont,
            "coarsePointer and clampedFont are separate browsers. Ask for one.");

        var host = coarsePointer ? await CoarseBrowserAsync()
            : clampedFont ? await ClampedBrowserAsync()
            : browser!;

        var context = await host.NewContextAsync(new BrowserNewContextOptions
        {
            ViewportSize = new ViewportSize { Width = width, Height = height },

            // The app declares color-scheme: dark and its contrast is measured against the dark palette. A
            // context defaulting to light would have axe evaluate colors the site never shows.
            ColorScheme = ColorScheme.Dark,

            // Blazor WebAssembly takes its culture from the browser, which this project decided is correct
            // behavior and not a bug to stamp out - so the gate pins the browser rather than the app. Any
            // assertion on a grouped number ("1,456") would otherwise depend on the runner's own locale.
            Locale = "en-US",
        });

        await StubPostersAsync(context);

        return new PageSession(await context.NewPageAsync(), context, baseUrl ?? BaseUrl);
    }

    /// <summary>Answers every poster request from inside this process with a 1x1 PNG.</summary>
    /// <remarks>
    /// <b>Registered on EVERY context, which is a budget rule and not a convenience.</b> It used to be a
    /// per-test call with one caller, and that left a hole on a path this project documents: Gate's own skip
    /// message offers A11Y_BASE_URL as a way to scan a server already running the published site, and on
    /// that path <c>Catalog.WriteInto</c> never runs - this class writes the synthetic catalog only when
    /// it is serving the site itself. A published catalog carrying real poster paths would therefore have
    /// had every Ready-state scan render img elements pointing at <c>https://image.tmdb.org/t/p/w342...</c>,
    /// and <c>loading="lazy"</c> caps that at the tiles above the fold rather than at zero: dozens of CDN
    /// reads per scanned state across about ten scans, from CI, on a public repository. They spend none of
    /// the owner's TMDB request budget, but a slow or flaky CDN would make an accessibility gate red for a
    /// reason that has nothing to do with accessibility, and Harness/Catalog.cs states that as a rule.
    /// Registering the route here means NO code path in this project can reach the CDN, whatever catalog
    /// it finds.
    /// <para>
    /// axe's image-alt does not need the bytes to arrive, only the element, so a 1x1 PNG is enough for the
    /// scans that deliberately give a record artwork: the film's poster and the furnished episode's still.
    /// </para>
    /// </remarks>
    private static Task StubPostersAsync(IBrowserContext context) =>
        context.RouteAsync("https://image.tmdb.org/**", async route =>
            await route.FulfillAsync(new RouteFulfillOptions
            {
                Status = 200,
                ContentType = "image/png",
                BodyBytes = OnePixelPng,
            }));

    private static byte[] OnePixelPng => Convert.FromBase64String(
        "iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAYAAAAfFcSJAAAADUlEQVR42mNk+A8AAQUBAScY42YAAAAASUVORK5CYII=");

    public async Task DisposeAsync()
    {
        // THE COARSE BROWSER GOES LAST, and the order is the whole point: it is the newest and least
        // load-bearing of these, so a throw while closing it cannot strand the primary browser, the
        // Playwright instance or the server undisposed.
        if (browser is not null) await browser.CloseAsync();
        if (server is not null) await server.DisposeAsync();
        if (coarseBrowser is not null) await coarseBrowser.CloseAsync();
        if (clampedBrowser is not null) await clampedBrowser.CloseAsync();
        playwright?.Dispose();
    }
}

/// <summary>
/// The single collection every class in this project belongs to. See <see cref="BrowserGate"/> for why there
/// is only one.
/// </summary>
[CollectionDefinition(Name)]
public sealed class BrowserCollection : ICollectionFixture<BrowserGate>
{
    public const string Name = "browser";
}
