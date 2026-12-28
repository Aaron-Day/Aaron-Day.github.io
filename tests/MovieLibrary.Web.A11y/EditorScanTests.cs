using Microsoft.Playwright;
using MovieLibrary.Web.A11y.Harness;
using Xunit.Abstractions;

namespace MovieLibrary.Web.A11y;

/// <summary>
/// An axe scan of the EDITOR, on demand, against a running dev server.
/// </summary>
/// <remarks>
/// <para>
/// <b>Why this is a class of its own and not two more rows in the route scan.</b> The editor is in the
/// payload in Debug alone -- MovieLibrary.Web references its project under
/// <c>Condition="'$(Configuration)' == 'Debug'"</c> -- and the page asks the host environment on top of that,
/// which a standalone WebAssembly app takes from the dev server's own <c>Blazor-Environment</c> header. So
/// the Release publish the rest of this project scans contains no editor at all, and <c>/editor</c> on a
/// static host renders the not-found page. <c>Site.Addresses()</c> is deliberately NOT extended with it:
/// every address there is scanned against the RELEASE publish this assembly serves in-process, which holds
/// no editor, so the row would scan the not-found page and report it clean. The settle wait is a second
/// reason and no longer the one this paragraph used to give -- it claimed every address is settled by
/// waiting for tiles, which <c>PageSession.SettledAsync</c> has not done since it grew an arm per state
/// container. What is true of the editor is worse than a tile wait: it renders a
/// <c>div.catalog-state</c> of its own and, once a series record is open, a <c>p.episode-state</c>, so it
/// would take a SITE page's arm and wait for a tile grid or an episode byline that is never coming.
/// </para>
/// <para>
/// <b>What it costs, and who pays.</b> Nothing, on every pull request. These rows are
/// <see cref="EditorScanAttribute"/>, which skips unless <c>A11Y_EDITOR_URL</c> names a dev server, and
/// <c>.github/workflows/a11y.yml</c> never sets it -- so the gate's fifteen deployed states are what CI
/// pays for, and this is a local command and only that. It is deliberately NOT wired into the workflow even
/// on dispatch: pointing the variable at CI would mean a Debug build, a backgrounded <c>dotnet run</c>, a
/// readiness wait and a teardown, and that project's own notes call all three flake a gate does not need -
/// which is why the site the gate does scan is served in-process by this assembly instead. The workflow's
/// floor on how much was scanned excludes these scans by name all the same, because a floor that could be
/// satisfied by a screen the job never deploys is not a floor: see
/// <see cref="GateAvailabilityTests.TheScanFloorInTheWorkflowCannotBeSatisfiedByEditorScans"/>.
/// </para>
/// <para>
/// <b>The search box is driven first, and that is a budget decision rather than a flourish.</b> The worklist
/// does not page and does not virtualize -- the owner finds a record by title, and a pager would take the
/// region away from the count -- so the needs-attention band alone renders a few hundred row buttons over
/// the real catalog, and the full band over 1,456. axe's target-size and color-contrast walk every one of
/// them. Narrowing to one title first is the difference between a scan that answers in seconds and one that
/// answers in minutes, and it covers the same elements.
/// </para>
/// <para>
/// <b>Selectors are typed here, not read from the component.</b> The editor assembly is not referenced by
/// this project and must not be: it would put a Debug-only project into the gate's Release build. The ids
/// below are pinned by <c>MovieLibrary.Web.Tests.EditorContractTests</c>, which renders the same components
/// and asserts them, so a renamed control fails there in seconds rather than only here in a timeout.
/// </para>
/// <para>
/// <b>The TMDB lookup panel: what this reaches and what it cannot.</b> The lookup rows run with NO TMDB
/// request, because a search spends the owner's metered budget and a token cannot go in CI. They reach the
/// token field (mask, describedby order, refusal), the focus targets that need no answer (result, held,
/// forgotten, token), the disclosure its inputs sit behind (collapsed on arrival, opened and closed by his own
/// press) and the real <c>focusIfUnmoved</c> helper's acceptance of the guard's selectors.
/// <b>NOT reached, and covered by bUnit alone: the results list, the wait container's focus move, the
/// write-back of his toggle into the field <c>open</c> is bound to, and every
/// failure that needs a TMDB response (401, 429, unreachable, unreadable).</b> No axe scan and no screen
/// reader has ever seen the results markup. A green gate is therefore NOT full coverage of the panel; closing
/// the gap would need an injected fake client in the shipped editor, which has been considered and declined.
/// </para>
/// </remarks>
[Collection(BrowserCollection.Name)]
public class EditorScanTests(BrowserGate gate, ITestOutputHelper output)
{
    /// <summary>
    /// What every state this class scans is called, so the workflow's scan floor can exclude them all with
    /// one token. Scans of the deployed site are what that floor counts.
    /// </summary>
    internal const string StatePrefix = "editor ";

    internal const string WorklistState = StatePrefix + "worklist, narrowed by search";

    internal const string RecordState = StatePrefix + "record open";

    internal const string GamesState = StatePrefix + "games form, one box refused";

    internal const string GamesCorrectionState = StatePrefix + "games form, a game open for correction";

    /// <summary>
    /// The scanned states this class names as CONSTANTS, which the floor test reads rather than a retyped
    /// list, to check that each of them carries <see cref="StatePrefix"/>.
    /// </summary>
    /// <remarks>
    /// <b>NOT every state this class scans, and it does not need to be.</b> It said "Every state this class
    /// scans" over four entries while six states are scanned: the two lookup rows spell their names
    /// <c>StatePrefix + "lookup, ..."</c> at the <c>AxeScan.OfAsync</c> call instead of through a constant,
    /// so they carry the prefix BY CONSTRUCTION and there is nothing about them for a test to check. The
    /// workflow's floor excludes on the prefix and not on this list, so it is unaffected either way. Padding
    /// the list to six would be answering a false summary with busywork; what was wrong was the summary.
    /// </remarks>
    internal static IReadOnlyList<string> States =>
        [WorklistState, RecordState, GamesState, GamesCorrectionState];

    /// <summary>
    /// The rules these two states have subjects for over and above the ones every scan in this project
    /// asserts. MEASURED from the scans themselves and not assumed: naming a rule here is a claim about this
    /// markup, and a rule that stopped matching would otherwise leave the scan reading as coverage it is no
    /// longer giving.
    /// </summary>
    /// <remarks>
    /// Both states take the same list because the worklist is still on screen under the open panel: opening
    /// a record adds markup and takes none away.
    /// </remarks>
    private static readonly string[] Applicable =
    [
        "button-name",                   // every row's toggle, Close this record, Add a field, each Remove
        "label",                         // the search box, the sort, every text box, radio and checkbox
        "select-name",                   // the sort
        "listitem",                      // the rows, which are li in a ul that declares role list
        "summary-name",                  // the editor's help disclosure, and the lookup panel's once a row is open
        "form-field-multiple-labels",    // the form's fields, which carry described-by sentences beside them
        "aria-valid-attr-value",         // every aria-controls, aria-labelledby and aria-describedby target
    ];

    /// <summary>
    /// The rules the games form has subjects for over and above the ones every scan in this project asserts.
    /// MEASURED from the scan's own pass list and not copied from the two rows above.
    /// </summary>
    /// <remarks>
    /// <b>TWO OF THOSE ROWS' SEVEN ARE LEFT OUT, AND FOR TWO DIFFERENT REASONS.</b> This summary claimed
    /// four of seven had no subject, and a re-run on 2026-12-28 measured one: <c>summary-name</c>, because
    /// this page renders no disclosure, and naming it would fail the scan rather than tighten it.
    /// <c>listitem</c> DOES have a subject on this address -- NavMenu.razor's own navigation list is on
    /// screen on every editor page -- so it is left out because it is not markup this page writes, and a
    /// games row naming it would be reading as coverage of a list that belongs to the shell. Measured over
    /// both games states: 0 violations, 0 incomplete, 48 rules with a subject, target-size among them.
    /// </remarks>
    private static readonly string[] GamesApplicable =
    [
        "button-name",                   // Choose a folder, and Add this game to the library
        "label",                         // every one of the eighteen boxes, by its own label's for
        "select-name",                   // the base game
        "form-field-multiple-labels",    // the boxes, which carry a hint and sometimes an error beside them
        "aria-valid-attr-value",         // every aria-describedby target, which is the chain this form builds
    ];

    /// <summary>
    /// The rules the games form has subjects for with a game OPEN FOR CORRECTION, which is a list of its own
    /// and not a reuse of the row above. MEASURED from this scan's own pass list.
    /// </summary>
    /// <remarks>
    /// The two games states differ in what is on screen, not only in what is typed: this one adds the
    /// chooser with a game selected in it, a notice paragraph joining a described-by chain with no refusal
    /// beside it, and eighteen boxes carrying values rather than placeholders. The row above has a refusal
    /// and no notice; this one has a notice and no refusal.
    /// </remarks>
    private static readonly string[] GamesCorrectionApplicable =
    [
        "button-name",                   // Open this game for correction, Choose a folder, Save the correction
        "label",                         // the chooser, and every one of the eighteen boxes
        "select-name",                   // the chooser and the base game
        "form-field-multiple-labels",    // the boxes, which carry a hint and, for the handle, a notice
        "aria-valid-attr-value",         // every aria-describedby target, the chooser's and the notice's
    ];

    private const string GamesForm = "div.game-form";

    private const string GamesChoice = "select#game-choice";

    private const string GamesOpen = "button.game-open";

    private const string GamesHandleNotice = "p#game-handle-notice";

    private const string GamesNameBox = "input#game-name";

    private const string GamesHandleBox = "input#game-handle";

    private const string GamesHandleError = "p#game-handle-error";

    private const string QueryBox = "#worklist-query";

    private const string RowButton = "button.worklist-row";

    private const string RowTitle = ".worklist-title";

    private const string ShownSentence = "p.worklist-shown";

    private const string Panel = "div.worklist-panel";

    private const string Form = "div.record-form";

    /// <summary>The shell's one polite region, which the worklist speaks its result count into.</summary>
    private const string Status = "#status-announcer";

    /// <summary>The page's load-state container, whose one sentence says why there is no list.</summary>
    private const string StateSentence = ".catalog-state p";

    /// <summary>
    /// Long enough for a cold Debug WebAssembly boot plus a read of the real catalog, short enough that a
    /// server with no editor on it says so rather than hanging the run.
    /// </summary>
    private const int EditorTimeout = 45_000;

    /// <summary>Whether the shown-count sentence now reads something other than what it read before.</summary>
    private const string ShownChanged =
        $"was => document.querySelector(\"{ShownSentence}\")?.innerText.trim() !== was";

    /// <summary>
    /// Whether the page's one polite region now holds a sentence, and a DIFFERENT one from what was passed.
    /// </summary>
    /// <remarks>
    /// <b>Not "different", and the difference is a false settle this class measured on its first run.</b> The
    /// announcer EMPTIES the region first and writes the new text one settle delay later in a separate
    /// render, deliberately, so that a repeated sentence is still a change a reader hears. A wait on
    /// "different from before" therefore returns on the CLEAR: the region read empty in the test output, the
    /// announcement was still pending, and the scan would have run with a DOM mutation due under axe. Asking
    /// for a non-empty and different sentence is the moment the last scheduled work has actually landed.
    /// </remarks>
    private const string StatusChanged =
        $"was => {{ const t = document.querySelector(\"{Status}\")?.innerText.trim() ?? \"\"; "
        + "return t.length > 0 && t !== was; }";

    /// <summary>Whether the page's one polite region has anything in it at all.</summary>
    private const string Spoken =
        $"() => (document.querySelector(\"{Status}\")?.innerText.trim().length ?? 0) > 0";

    /// <summary>Whether the filtered list has any rows in it.</summary>
    private const string HasRows =
        $"() => document.querySelectorAll(\"{RowButton}\").length > 0";

    /// <summary>Whether focus is on the open row's panel, which is where the page puts it.</summary>
    private const string FocusIsOnThePanel =
        $"() => !!document.activeElement && document.activeElement.matches(\"{Panel}\")";

    private async Task<PageSession> EditorAsync()
    {
        var session = await gate.OpenAsync(baseUrl: Gate.EditorUrl!.TrimEnd('/'));
        await session.GotoAsync("/editor");
        return session;
    }

    /// <summary>
    /// The editor's second address, which renders a catalog-state container of its own and so settles on the
    /// same arm the record editor does.
    /// </summary>
    private async Task<PageSession> GameEditorAsync()
    {
        var session = await gate.OpenAsync(baseUrl: Gate.EditorUrl!.TrimEnd('/'));
        await session.GotoAsync("/editor/games");
        return session;
    }

    /// <summary>
    /// Proves the page under the browser is the editor with a worklist on it, and says what it is instead
    /// when it is not.
    /// </summary>
    /// <remarks>
    /// Without this the failure for a Release server, a Production environment or an unreadable catalog is a
    /// 45-second wait for a selector, which tells a reader nothing about which of the three it was. The
    /// page's own state sentence names it: a Production host says the editor is local-only, a failed catalog
    /// says the library could not be loaded, and a refused store names the file's problem.
    /// </remarks>
    private async Task WorklistIsOnScreenAsync(PageSession session)
    {
        try
        {
            await session.Page.Locator(QueryBox)
                .WaitForAsync(new LocatorWaitForOptions { Timeout = EditorTimeout });
        }
        catch (TimeoutException)
        {
            // READ WITH ITS OWN SHORT TIMEOUT, AND FALL BACK TO THE HEADING. On a page that is not the editor
            // at all there is no state sentence either, so this read waited the default thirty seconds and then
            // threw a bare TimeoutException naming the selector -- swallowing the message below, which is the
            // one that explains what went wrong. Silence for seventy-five seconds per row was the symptom; the
            // cause was never shown. The heading is on every page this can land on, including Page not found,
            // which is what a base URL with a route already in it produces.
            var said = await SaidByAsync(session, StateSentence) ?? await SaidByAsync(session, PageSession.BootedSelector);

            Assert.Fail(
                $"{Gate.EditorUrlVariable} names {Gate.EditorUrl}, and the page there has no worklist on it, "
                + $"so there is nothing for this scan to look at. The page says: \"{said}\" "
                + $"{Gate.EditorUrlVariable} must name the server's ORIGIN and not a page on it: a value ending "
                + "in /editor is navigated to as /editor/editor, which is Page not found. The editor also needs "
                + "a DEBUG build served by the DEV SERVER - it is not in a Release payload, and a static host "
                + "sends no Blazor-Environment header, so the page's second guard reads Production and renders "
                + "the local-only sentence. Start it with `dotnet run --project src/MovieLibrary.Web "
                + "--launch-profile http`.");
        }
    }

    /// <summary>
    /// What one selector says, or null when it is not on the page. Short on purpose: this runs only on a
    /// failure path that has already waited, and its job is to name the page, not to wait for it again.
    /// </summary>
    private static async Task<string?> SaidByAsync(PageSession session, string selector)
    {
        try
        {
            return (await session.Page.Locator(selector).First.InnerTextAsync(
                new LocatorInnerTextOptions { Timeout = 2_000 })).Trim();
        }
        catch (TimeoutException)
        {
            return null;
        }
    }

    /// <summary>
    /// Narrows the list to one title, read off the first row rather than typed, and returns how many rows
    /// are left.
    /// </summary>
    /// <remarks>
    /// <b>The query comes from the page and never from this file.</b> The dev server serves the real
    /// published catalog, and <c>src/MovieLibrary.Web/wwwroot/data/</c> is a directory no test in this
    /// repository may read; a title typed here would also be a title this scan silently stopped matching the
    /// day the library changed. The first row's own title cannot go stale.
    /// <para>
    /// <b>One fill rather than keystrokes, and that is what makes the settle signal exact.</b> Each
    /// keystroke restarts a 150 ms filter debounce and each filter apply restarts a 750 ms announcement
    /// debounce, so real typing gives one apply and one announcement only while no keystroke gap exceeds
    /// 150 ms -- which a loaded machine does not promise. A fill is one input event, so there is exactly one
    /// apply and exactly one announcement, and the polite region going from empty to a sentence is the
    /// moment the last scheduled work in the component has run. Nothing then mutates under axe. What real
    /// keystrokes do to focus and the caret is <c>SearchBoxTests</c>' subject, on the movies page's box, and
    /// is not what this class is measuring.
    /// </para>
    /// </remarks>
    /// <summary>
    /// Switches the band filter to every record, which is the state both scans start from.
    /// </summary>
    /// <remarks>
    /// <b>NOT the default band, and this is the first thing the scan measured.</b> The worklist opens on
    /// "Needs attention", which is every record the pipeline did not match confidently - and on a library
    /// that has been enriched that set is EMPTY, so the editor arrives with its controls, its counts and no
    /// rows at all. A scan keyed to the default would therefore have covered the search box and nothing it
    /// searches, and worse, its coverage would have risen and fallen with how much work the owner happened
    /// to have outstanding: the same two tests would scan 285 rows one week and none the next, with
    /// <c>listitem</c> quietly going inapplicable in between. Every record is a set that cannot empty while
    /// there is a catalog at all.
    /// <para>
    /// The band change announces its own count after its own debounce, so the region is left holding a
    /// sentence BEFORE the search is typed: that is what makes the search's announcement a change this can
    /// wait on rather than a second arrival at the same text.
    /// </para>
    /// </remarks>
    private async Task ShowEveryRecordAsync(PageSession session)
    {
        await session.Page
            .GetByRole(AriaRole.Radio, new PageGetByRoleOptions { Name = "All records" })
            .CheckAsync();

        var waiting = new PageWaitForFunctionOptions { Timeout = EditorTimeout };

        await session.Page.WaitForFunctionAsync(HasRows, null, waiting);
        await session.Page.WaitForFunctionAsync(Spoken, null, waiting);

        // HasRows is "more than nothing", which a server booted against a truncated or empty catalog also
        // satisfies with a single row. THIS is /editor's proof of life, and a loose floor is the whole point:
        // the library is about 1,485 films, so anything in the hundreds means a real read happened and the
        // figure is not pinned to the catalog's exact size. The element count printed below is a diagnostic
        // and asserts nothing -- it was being treated as the proof, and it is not one.
        var rows = await session.Page.Locator(RowButton).CountAsync();
        Assert.True(rows > 1_000,
            $"The worklist showed {rows} rows. The library is about 1,485 films, so a figure this low means "
            + "the server booted against a truncated or empty catalog and every assertion below it is "
            + "measuring the wrong page.");

        output.WriteLine($"every record: {await session.Page.Locator(RowButton).CountAsync()} rows, "
                         + $"spoken \"{(await session.Page.Locator(Status).InnerTextAsync()).Trim()}\"");
    }

    private async Task<int> NarrowToOneTitleAsync(PageSession session)
    {
        var before = await session.Page.Locator(RowButton).CountAsync();

        Assert.True(before > 0,
            "The editor rendered its search box and no rows at all, so this scan would cover the controls "
            + "and nothing they control. The page says: \""
            + (await session.Page.Locator(StateSentence).First.InnerTextAsync()).Trim() + "\"");

        var shownBefore = (await session.Page.Locator(ShownSentence).InnerTextAsync()).Trim();
        var statusBefore = (await session.Page.Locator(Status).InnerTextAsync()).Trim();
        var title = (await session.Page.Locator(RowButton).First.Locator(RowTitle).InnerTextAsync()).Trim();

        await session.Page.Locator(QueryBox).FillAsync(title);

        var waiting = new PageWaitForFunctionOptions { Timeout = EditorTimeout };

        await session.Page.WaitForFunctionAsync(ShownChanged, shownBefore, waiting);
        await session.Page.WaitForFunctionAsync(StatusChanged, statusBefore, waiting);

        var after = await session.Page.Locator(RowButton).CountAsync();
        var shown = (await session.Page.Locator(ShownSentence).InnerTextAsync()).Trim();
        var spoken = (await session.Page.Locator(Status).InnerTextAsync()).Trim();

        output.WriteLine($"narrowed by \"{title}\": {before} rows -> {after}");
        output.WriteLine($"  shown: {shown}");
        output.WriteLine($"  spoken: {spoken}");

        Assert.Equal(title, await session.Page.Locator(QueryBox).InputValueAsync());

        Assert.True(after > 0 && after <= before,
            $"Narrowing by the first row's own title left {after} of {before} rows, which is not a narrowing "
            + "of the list it was read from. Either the filter stopped matching titles or the row this read "
            + "the title off is not in the filtered set.");

        return after;
    }

    /// <remarks>
    /// The controls the owner meets before anything is open: the search box with its own label, the band
    /// radios inside a named fieldset, the sort select, the two count sentences, and the rows the filter
    /// left -- each a single tab stop whose accessible name is its own text.
    /// </remarks>
    [EditorScan]
    public async Task TheWorklistNarrowedBySearchIsClean()
    {
        await using var session = await EditorAsync();
        await WorklistIsOnScreenAsync(session);
        await ShowEveryRecordAsync(session);
        await NarrowToOneTitleAsync(session);

        var scan = await AxeScan.OfAsync(session.Page, WorklistState, output);
        scan.MustBeClean(Applicable);
    }

    /// <remarks>
    /// <b>Two claims in one row, and the focus one has to be here.</b> bUnit answers
    /// <c>ElementReference.FocusAsync</c> with a no-op, so the move onto the open panel is unobserved in the
    /// editor's own contract tests although it is the whole reason the panel carries
    /// <c>role="group"</c> with a name: without the move the record's title is never spoken on arrival, and
    /// the reader is left in a collapsed list with a region that opened silently somewhere below.
    /// <para>
    /// The scan then covers the form itself -- the decision radios with their described costs, the one
    /// checkbox that hides a record, the text inputs with their state and format sentences, the extra-field
    /// rows and their remove buttons -- which is the densest markup in the app and the only part of it no
    /// deployed scan ever sees. It read "the per-field override checkboxes" until 2026-12-25; those retired
    /// on 2026-12-24, when a populated field became the override and the seven boxes went with them, leaving
    /// the hide checkbox as the form's only one.
    /// </para>
    /// </remarks>
    [EditorScan]
    public async Task OpeningARecordMovesFocusToItsPanelAndThatStateIsClean()
    {
        await using var session = await EditorAsync();
        await WorklistIsOnScreenAsync(session);
        await ShowEveryRecordAsync(session);
        await NarrowToOneTitleAsync(session);

        var row = session.Page.Locator(RowButton).First;
        var opened = (await row.Locator(RowTitle).InnerTextAsync()).Trim();

        await row.ClickAsync();
        await session.Page.Locator(Panel).WaitForAsync(new LocatorWaitForOptions { Timeout = EditorTimeout });
        await session.Page.Locator(Form).WaitForAsync(new LocatorWaitForOptions { Timeout = EditorTimeout });

        output.WriteLine($"opened \"{opened}\", focus holds {await session.FocusedDescriptionAsync()}");

        Assert.True(await session.Page.EvaluateAsync<bool>(FocusIsOnThePanel),
            "Opening a record did not move focus onto its panel. Focus holds "
            + await session.FocusedDescriptionAsync() + ". The panel is the only thing on screen that carries "
            + "the record's name, so without the move nothing announces which record opened and the reader's "
            + "next Tab walks on from the row he pressed.");

        Assert.Equal("true", await row.GetAttributeAsync("aria-expanded"));

        var scan = await AxeScan.OfAsync(session.Page, RecordState, output);
        scan.MustBeClean(Applicable);
    }

    // ---- The TMDB lookup panel (Task 6). Selectors are typed here for the reason the class remark gives. ----

    private const string LookupToken = "input.record-lookup-token";

    private const string LookupQuery = "input.record-lookup-query";

    private const string LookupSearch = "button.record-lookup-search";

    private const string LookupAccept = "button.record-lookup-accept";

    private const string LookupForget = "button.record-lookup-forget";

    private const string LookupResult = "p.record-lookup-result";

    private const string LookupWait = "p.record-lookup-wait";

    private const string LookupHeld = "p.record-lookup-held";

    private const string LookupForgotten = "p.record-lookup-forgotten";

    /// <summary>The disclosure the panel's inputs sit behind, closed when the row opens.</summary>
    private const string LookupInputs = "details.record-lookup-inputs";

    private const string LookupSummary = "details.record-lookup-inputs > summary";

    /// <summary>Whether the disclosure is open, read from the element and not from the attribute's presence.</summary>
    private const string IsOpen = "d => d.open";

    /// <summary>A v3-shaped key: 32 hex characters, which <c>TmdbAuth.Detect</c> refuses in C# with no request.</summary>
    private const string V3Shaped = "0123456789abcdef0123456789abcdef";

    /// <summary>A v4-shaped string. Never sent: every row below that holds it searches with an EMPTY title.</summary>
    private const string V4Shaped = "eyJhbGciOiJIUzI1NiJ9.not-a-real-token.not-a-real-signature";

    /// <summary>The editor with one record open and the lookup panel on screen, still collapsed.</summary>
    private async Task<PageSession> RecordOpenAsync()
    {
        var session = await EditorAsync();
        await WorklistIsOnScreenAsync(session);

        var elements = await session.Page.EvaluateAsync<int>("() => document.querySelectorAll('*').length");
        output.WriteLine($"page holds {elements} elements (the movies route shows about 940, and this route far fewer; a "
                         + "boot-failure shell about 36)");

        await ShowEveryRecordAsync(session);
        await NarrowToOneTitleAsync(session);
        await session.Page.Locator(RowButton).First.ClickAsync();
        await session.Page.Locator(Form).WaitForAsync(new LocatorWaitForOptions { Timeout = EditorTimeout });
        await session.Page.Locator(LookupInputs).WaitForAsync(new LocatorWaitForOptions { Timeout = EditorTimeout });
        return session;
    }

    /// <summary>
    /// The same, with the disclosure opened the way he opens it.
    /// </summary>
    /// <remarks>
    /// <b>THE PANEL'S INPUTS ARE BEHIND A DISCLOSURE AND IT IS CLOSED WHEN THE ROW OPENS</b>, so every row
    /// below has to open it before it waits for anything inside: a wait for a control in a closed details
    /// times out at <see cref="EditorTimeout"/> and would take all four lookup rows with it. The press is the
    /// real one -- the summary, never an <c>open</c> written from script -- so the panel's own
    /// <c>ontoggle</c> write-back is on the path every row here takes, and so is the browser's handling of a
    /// widget this project leaves entirely to the platform.
    /// </remarks>
    private async Task<PageSession> LookupOpenAsync()
    {
        var session = await RecordOpenAsync();

        await session.Page.Locator(LookupSummary).ClickAsync();
        await session.Page.Locator(LookupToken).WaitForAsync(new LocatorWaitForOptions { Timeout = EditorTimeout });
        return session;
    }

    /// <summary>The ids the token field's aria-describedby names, resolved to the text they point at.</summary>
    private static async Task<List<(string Id, string Text)>> DescribedByAsync(PageSession session)
    {
        var chain = await session.Page.EvaluateAsync<string[][]>(
            $"() => (document.querySelector('{LookupToken}').getAttribute('aria-describedby') ?? '')"
            + ".split(' ').filter(i => i.length > 0)"
            + ".map(i => [i, document.getElementById(i)?.textContent ?? '<<no element>>'])");

        return [.. chain.Select(pair => (pair[0], pair[1]))];
    }

    private Task<string> ActiveClassAsync(PageSession session) =>
        session.Page.EvaluateAsync<string>("() => document.activeElement?.className ?? ''");

    private async Task FocusSettlesOnAsync(PageSession session, string selector)
    {
        try
        {
            await session.Page.WaitForFunctionAsync(
                $"() => !!document.activeElement && document.activeElement.matches(\"{selector}\")",
                null, new PageWaitForFunctionOptions { Timeout = 10_000 });
        }
        catch (TimeoutException)
        {
            Assert.Fail($"Focus never reached {selector}. It holds {await session.FocusedDescriptionAsync()}.");
        }
    }

    /// <summary>
    /// The inputs are collapsed when the row opens, and his press is what opens and closes them.
    /// </summary>
    /// <remarks>
    /// <para><b>No other row here can say this</b>, because every one of them opens the disclosure before it
    /// measures anything: a regression to "open by default" would pass all four of them in silence, and the
    /// whole point of the change is the height the collapsed state saves. So this row opens a record and
    /// measures nothing else first.</para>
    /// <para>The four controls are in the DOM and HIDDEN, which is how a closed details hides its contents --
    /// out of the tab order and out of the accessibility tree, which is also why the record-state scan above
    /// no longer covers them and why one scan below is taken with the panel open.</para>
    /// <para><b>What this cannot reach.</b> That <c>ontoggle</c> writes his toggle back into the component's
    /// own field is NOT observable from here. Blazor emits no DOM edit for a bound value that has not
    /// changed, so a panel whose field disagrees with the DOM looks identical in the browser until something
    /// tries to FORCE it open -- and the only force that can arrive while it is closed is an async 401, which
    /// needs a real TMDB answer and so cannot be driven in this gate at all. <c>RecordLookupTests</c> pins it.
    /// </para>
    /// </remarks>
    [EditorScan]
    public async Task TheLookupInputsAreCollapsedWhenTheRowOpensAndHisPressOpensThem()
    {
        await using var session = await RecordOpenAsync();
        var page = session.Page;

        Assert.False(await page.Locator(LookupInputs).EvaluateAsync<bool>(IsOpen),
            "The lookup panel's inputs were already open when the record opened. Closed is the default the "
            + "ruling asks for: the panel does nothing until a TMDB token is pasted, and open it was the "
            + "largest single item in the form.");

        Assert.True(await page.Locator(LookupSummary).IsVisibleAsync(),
            "The disclosure rendered with no summary on screen, so there is nothing to open it with.");

        foreach (var control in new[] { LookupToken, LookupAccept, LookupQuery, LookupSearch })
            Assert.False(await page.Locator(control).IsVisibleAsync(),
                $"{control} is visible while the disclosure is closed, so it is still a tab stop and still in "
                + "the accessibility tree. A closed details hides everything but its summary.");

        output.WriteLine($"collapsed: summary \"{(await page.Locator(LookupSummary).InnerTextAsync()).Trim()}\"");

        await page.Locator(LookupSummary).ClickAsync();
        await page.Locator(LookupToken).WaitForAsync(new LocatorWaitForOptions { Timeout = EditorTimeout });
        Assert.True(await page.Locator(LookupInputs).EvaluateAsync<bool>(IsOpen));

        // AND IT CLOSES AGAIN UNDER A SECOND PRESS. The component writes that toggle back into the field
        // `open` is bound to, and a field left reading true while the DOM closed would make the very next
        // render reopen the panel under him -- which is what this wait would then see.
        await page.Locator(LookupSummary).ClickAsync();
        await page.Locator(LookupToken).WaitForAsync(
            new LocatorWaitForOptions { State = WaitForSelectorState.Hidden, Timeout = EditorTimeout });
        Assert.False(await page.Locator(LookupInputs).EvaluateAsync<bool>(IsOpen));
    }

    /// <remarks>
    /// The mask, the not-held state and the describedby chain, in real Edge. The mask is the decision that
    /// fails silently and dangerously: an unhonoured <c>-webkit-text-security</c> leaves the token on screen
    /// while the owner believes it hidden.
    /// <para>
    /// <b>AND THIS IS THE SCAN TAKEN WITH THE DISCLOSURE OPEN.</b> A closed details is hidden from axe, so
    /// without one row scanning the panel OPEN the editor's two open-record scans would silently stop
    /// covering this markup -- the token field's <c>aria-describedby</c> chain included, which is the one
    /// working programmatic description chain in the whole editor and is asserted a few lines above. The
    /// assertion is what stops this becoming a clean scan of a collapsed panel.
    /// </para>
    /// </remarks>
    [EditorScan]
    public async Task TheTokenFieldIsMaskedDescribedInOrderAndTheNotHeldStateIsClean()
    {
        await using var session = await LookupOpenAsync();

        var mask = await session.Page.Locator(LookupToken)
            .EvaluateAsync<string>("e => getComputedStyle(e).webkitTextSecurity");
        output.WriteLine($"token field -webkit-text-security: {mask}");
        Assert.Equal("disc", mask);
        Assert.Equal("text", await session.Page.Locator(LookupToken).GetAttributeAsync("type"));

        var chain = await DescribedByAsync(session);
        output.WriteLine("describedby: " + string.Join(" | ", chain.Select(c => $"{c.Id} => {c.Text}")));

        Assert.Equal(2, chain.Count);
        Assert.EndsWith("-lookup-token-format", chain[0].Id);
        Assert.EndsWith("-lookup-token-memory", chain[1].Id);
        Assert.StartsWith("The long v4 token", chain[0].Text);
        Assert.StartsWith("Held in this browser tab's memory only", chain[1].Text);
        Assert.Null(await session.Page.Locator(LookupToken).GetAttributeAsync("aria-invalid"));

        Assert.True(await session.Page.Locator(LookupInputs).EvaluateAsync<bool>(IsOpen),
            "The lookup panel's disclosure was closed when this state was scanned, so axe saw its summary and "
            + "nothing else. This is the only scan in the project that covers the panel's inputs at all.");

        var scan = await AxeScan.OfAsync(session.Page, StatePrefix + "lookup, token not held", output);
        scan.MustBeClean(Applicable);
    }

    /// <remarks>
    /// A v3-shaped string is refused in C#, with no request. Focus must land on the token field through the
    /// REAL <c>@ref</c> (bUnit leaves the reference empty for a first-render node), and the error id comes
    /// FIRST in the chain: the reason, then the two sentences he has already heard.
    /// </remarks>
    [EditorScan]
    public async Task ARefusedTokenFocusesTheFieldPutsTheReasonFirstAndIsClean()
    {
        await using var session = await LookupOpenAsync();

        await session.Page.Locator(LookupToken).FillAsync(V3Shaped);
        await session.Page.Locator(LookupAccept).ClickAsync();
        await FocusSettlesOnAsync(session, LookupToken);

        var chain = await DescribedByAsync(session);
        output.WriteLine("describedby: " + string.Join(" | ", chain.Select(c => $"{c.Id} => {c.Text}")));

        Assert.Equal(3, chain.Count);
        Assert.EndsWith("-lookup-token-error", chain[0].Id);
        Assert.EndsWith("-lookup-token-format", chain[1].Id);
        Assert.EndsWith("-lookup-token-memory", chain[2].Id);
        Assert.StartsWith("That looks like a v3 API key", chain[0].Text);
        Assert.Equal("true", await session.Page.Locator(LookupToken).GetAttributeAsync("aria-invalid"));

        var scan = await AxeScan.OfAsync(session.Page, StatePrefix + "lookup, token refused", output);
        scan.MustBeClean(Applicable);
    }

    /// <remarks>
    /// Reaches three of the panel's six focus targets with no TMDB request (the fourth, the token field, is
    /// the row above), and pins what bUnit cannot: that
    /// each <c>@ref</c> is bound to the element the code believes it is, and that the real
    /// <c>focusIfUnmoved</c> accepts <c>.record-lookup-search</c>, <c>.record-lookup-query</c> and
    /// <c>.record-lookup-result</c> through <c>active.matches</c>. Three searches end before the network, and
    /// the accept and forget presses make none of their own: an
    /// empty title (refused in C#), a title with no token (<c>LookupStatus.NoToken</c>, answered before any
    /// send) and the accept and forget presses.
    /// </remarks>
    [EditorScan]
    public async Task EveryFocusTargetThatNeedsNoTmdbAnswerLandsOnItsOwnElement()
    {
        await using var session = await LookupOpenAsync();
        var page = session.Page;

        // resultBox, from the Search BUTTON: focus is on the button, which must be a keeper.
        await page.Locator(LookupQuery).FillAsync(string.Empty);
        await page.Locator(LookupSearch).ClickAsync();
        await FocusSettlesOnAsync(session, LookupResult);
        Assert.Contains("Type a movie title first", await page.Locator(LookupResult).InnerTextAsync());

        // resultBox, from the query box with Enter: the query box is a keeper for THAT search only.
        await page.Locator(LookupQuery).FocusAsync();
        await page.Keyboard.PressAsync("Enter");
        await FocusSettlesOnAsync(session, LookupResult);

        // The no-token failure: a real title, no token, so the client answers NoToken without a send.
        await page.Locator(LookupQuery).FillAsync("Heat");
        await page.Locator(LookupSearch).ClickAsync();
        await page.WaitForFunctionAsync(
            $"() => document.querySelector(\"{LookupResult}\").innerText.includes('no TMDB token')",
            null, new PageWaitForFunctionOptions { Timeout = 10_000 });
        await FocusSettlesOnAsync(session, LookupResult);

        // The refusal path above proved tokenInput; here, heldBox then forgottenBox.
        await page.Locator(LookupToken).FillAsync(V4Shaped);
        await page.Locator(LookupAccept).ClickAsync();
        await FocusSettlesOnAsync(session, LookupHeld);
        Assert.False(await page.EvaluateAsync<bool>(
            $"() => document.querySelector('{LookupToken}') !== null"), "The field should be gone while held.");

        await page.Locator(LookupForget).ClickAsync();
        await FocusSettlesOnAsync(session, LookupForgotten);

        output.WriteLine($"final focus: {await session.FocusedDescriptionAsync()}");
    }

    /// <remarks>
    /// Whether the wait container's focus move is reachable: NO. It needs a held token and a limiter that is
    /// not idle, and a held token searching sends a request. So this row measures the half it can: the node
    /// exists with the class the guard names, and the real helper accepts each of the four selectors when
    /// focus sits on a node matching it, and refuses one that matches nothing. The selectors are COPIES typed
    /// here, so this pins the helper and the markup and not the component's own array, which bUnit pins.
    /// </remarks>
    [EditorScan]
    public async Task TheRealGuardAcceptsEachSelectorTheLookupPanelHandsIt()
    {
        await using var session = await LookupOpenAsync();
        var page = session.Page;

        string[] keepers = [".record-lookup-search", ".record-lookup-query", ".record-lookup-wait", ".record-lookup-result"];

        foreach (var selector in keepers)
        {
            var matched = await page.EvaluateAsync<int>($"() => document.querySelectorAll('{selector}').length");
            Assert.Equal(1, matched);

            // Park focus on the node, then ask the helper to move to the token field with ONLY this keeper.
            var accepted = await page.EvaluateAsync<bool>(
                "([sel, tok]) => { const node = document.querySelector(sel); node.focus(); "
                + "if (document.activeElement !== node) return null; "
                + "return window.movieLibrary.focusIfUnmoved(document.querySelector(tok), [sel]); }",
                new[] { selector, LookupToken });

            output.WriteLine($"{selector}: helper accepted = {accepted}");
            Assert.True(accepted, $"The real focusIfUnmoved did not treat focus on {selector} as unmoved.");
        }

        // Control: a keeper that matches nothing here must REFUSE from the same parked position.
        var refused = await page.EvaluateAsync<bool>(
            "([tok]) => { document.querySelector('.record-lookup-search').focus(); "
            + "return window.movieLibrary.focusIfUnmoved(document.querySelector(tok), ['.no-such-keeper']); }",
            new[] { LookupToken });
        Assert.False(refused, "A keeper that matches nothing must refuse, or the other rows prove nothing.");
    }

    /// <remarks>
    /// <b>Scanned with an error on screen, which is the state the form spends its working life in.</b> The
    /// empty form is the easy half: no described-by target is conditional, nothing is marked wrong and the
    /// contrast walk sees labels and hints alone. A refused box adds the paragraph that joins the chain
    /// after the fact, the aria-invalid that has to come and go with it, and the one piece of text on the
    /// page rendered in a weight of its own -- and it is the state no deployed scan will ever see, because
    /// this page is not in the Release payload at all.
    /// <para>
    /// The handle box is the one refused because its refusal needs no other field: a value of the wrong
    /// shape is wrong on its own, so the scan does not depend on the order the refusals come back in.
    /// </para>
    /// </remarks>
    [EditorScan]
    public async Task TheGamesFormWithARefusedBoxIsClean()
    {
        await using var session = await GameEditorAsync();

        await session.Page.Locator(GamesForm)
            .WaitForAsync(new LocatorWaitForOptions { Timeout = EditorTimeout });

        var boxes = await session.Page.Locator($"{GamesForm} input, {GamesForm} textarea, {GamesForm} select")
            .CountAsync();

        Assert.True(boxes == 18,
            $"The form rendered {boxes} controls where eighteen are expected, so either this scan is reading "
            + "a form that did not finish rendering or a field has been added or taken away without this row "
            + "being re-measured.");

        // Typed and then left, which is the only moment a refusal appears: never per keystroke.
        await session.Page.Locator(GamesHandleBox).FillAsync("Not A Handle");
        await session.Page.Locator(GamesNameBox).ClickAsync();

        await session.Page.Locator(GamesHandleError)
            .WaitForAsync(new LocatorWaitForOptions { Timeout = EditorTimeout });

        output.WriteLine("refused: " + (await session.Page.Locator(GamesHandleError).InnerTextAsync()).Trim());
        output.WriteLine("focus holds " + await session.FocusedDescriptionAsync());

        var scan = await AxeScan.OfAsync(session.Page, GamesState, output);
        scan.MustBeClean(GamesApplicable);

        // The chain itself, named element by element, because MustBeClean can only say the rule had SOME
        // subject and aria-valid-attr-value is satisfied by the first described-by on the page.
        var targets = scan.SubjectsOf("aria-valid-attr-value");
        Assert.Contains(targets, t => t.Contains("game-handle", StringComparison.Ordinal));
        Assert.Contains(targets, t => t.Contains("game-min-players", StringComparison.Ordinal));
    }

    /// <remarks>
    /// <b>Scanned with a game OPEN FOR CORRECTION and its handle changed, which is the state the edit path
    /// spends its working life in and the one no deployed scan can ever see.</b> It is not the row above with
    /// different text in the boxes: it adds the chooser with a game selected in it, the eighteen boxes
    /// carrying real values, a save control whose name is a different sentence, and a NOTICE paragraph that
    /// joins a described-by chain with no refusal beside it. The row above is the mirror image, a refusal
    /// with no notice, so neither stands in for the other.
    /// <para>
    /// The handle is the box changed, because its notice needs no other field: it says what a changed handle
    /// costs and is raised by the change alone, so the scan does not depend on the order refusals come back
    /// in. The game opened is read off the chooser's own first option rather than typed, so this row carries
    /// no second copy of a record's identity.
    /// </para>
    /// </remarks>
    [EditorScan]
    public async Task TheGamesFormWithAGameOpenForCorrectionIsClean()
    {
        await using var session = await GameEditorAsync();

        await session.Page.Locator(GamesForm)
            .WaitForAsync(new LocatorWaitForOptions { Timeout = EditorTimeout });

        var handle = await session.Page.Locator($"{GamesChoice} option").Nth(1).GetAttributeAsync("value");

        Assert.False(string.IsNullOrEmpty(handle),
            "The chooser's first game option carries no handle, so there is nothing for this row to open and "
            + "the scan would run over the empty form the row above already covers.");

        await session.Page.Locator(GamesChoice).SelectOptionAsync(handle!);
        await session.Page.Locator(GamesOpen).ClickAsync();

        // The press is what loads, so the wait is on the form holding the record rather than on the chooser.
        await session.Page.WaitForFunctionAsync(
            $"() => (document.querySelector(\"{GamesNameBox}\")?.value.length ?? 0) > 0",
            null, new PageWaitForFunctionOptions { Timeout = EditorTimeout });

        // Typed and then left, which is the only moment a notice appears: never per keystroke.
        await session.Page.Locator(GamesHandleBox).FillAsync(handle + "-corrected");
        await session.Page.Locator(GamesNameBox).ClickAsync();

        await session.Page.Locator(GamesHandleNotice)
            .WaitForAsync(new LocatorWaitForOptions { Timeout = EditorTimeout });

        output.WriteLine("open: " + await session.Page.Locator(StateSentence).InnerTextAsync());
        output.WriteLine("notice: " + (await session.Page.Locator(GamesHandleNotice).InnerTextAsync()).Trim());
        output.WriteLine("focus holds " + await session.FocusedDescriptionAsync());

        var scan = await AxeScan.OfAsync(session.Page, GamesCorrectionState, output);
        scan.MustBeClean(GamesCorrectionApplicable);

        // The chain itself, named element by element, because MustBeClean can only say the rule had SOME
        // subject and aria-valid-attr-value is satisfied by the first described-by on the page.
        var targets = scan.SubjectsOf("aria-valid-attr-value");
        Assert.Contains(targets, t => t.Contains("game-choice", StringComparison.Ordinal));
        Assert.Contains(targets, t => t.Contains("game-handle", StringComparison.Ordinal));
    }
}
