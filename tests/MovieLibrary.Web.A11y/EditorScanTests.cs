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
/// <c>RouteScanTests</c> settles every address by waiting for tiles, which the editor has none of, so the
/// address would hang to the boot timeout rather than scan.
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

    /// <summary>Every state this class scans. The floor test reads this rather than a retyped list.</summary>
    internal static IReadOnlyList<string> States => [WorklistState, RecordState];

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
        "summary-name",                  // the editor's one disclosure, which answers where the control is
        "form-field-multiple-labels",    // the form's fields, which carry described-by sentences beside them
        "aria-valid-attr-value",         // every aria-controls, aria-labelledby and aria-describedby target
    ];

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
            var sentence = await session.Page.Locator(StateSentence).First.InnerTextAsync();

            Assert.Fail(
                $"{Gate.EditorUrlVariable} names {Gate.EditorUrl}, and the page there has no worklist on it, "
                + "so there is nothing for this scan to look at. The page's own state sentence says: \""
                + sentence.Trim() + "\" The editor needs a DEBUG build served by the DEV SERVER - it is not "
                + "in a Release payload, and a static host sends no Blazor-Environment header, so the page's "
                + "second guard reads Production and renders the local-only sentence. Start it with `dotnet "
                + "run --project src/MovieLibrary.Web --launch-profile http`.");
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
    /// keystrokes do to focus and the caret is <c>SearchBoxTests</c>' subject, on the films page's box, and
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
    /// The scan then covers the form itself -- the decision radios with their described costs, the per-field
    /// override checkboxes, the text inputs with their state and format sentences, the extra-field rows and
    /// their remove buttons -- which is the densest markup in the app and the only part of it no deployed
    /// scan ever sees.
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
}
