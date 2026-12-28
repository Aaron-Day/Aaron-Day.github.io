using Microsoft.Playwright;
using MovieLibrary.Web.A11y.Harness;
using Xunit.Abstractions;

namespace MovieLibrary.Web.A11y;

/// <summary>
/// The lists page in a real browser: the focus moves it makes, and a scan of the state they leave behind.
/// </summary>
/// <remarks>
/// <b>Focus is the whole reason this file exists.</b> The page's bUnit tests pin every sentence, every
/// control name and every write, but <c>ElementReference.FocusAsync</c> is interop and bUnit answers it
/// with a no-op -- so the three deliberate moves this page makes are unobserved there: onto the deleting
/// question when it is asked, back onto the Delete button when the question is dismissed, and onto the
/// section's heading when the row the focus was in has just been deleted. Each of those is a case where
/// doing nothing leaves focus on a REMOVED node, which browsers resolve to the document body, from where
/// the reader's next Tab restarts above the skip link.
/// <para>
/// The list is made through the page rather than seeded into storage, so the write path runs in the
/// browser it ships in: the store serializes, <c>localStorage</c> takes it, and a page that threw on the
/// way would reveal <c>#blazor-error-ui</c> -- which the scan would then see.
/// </para>
/// </remarks>
[Collection(BrowserCollection.Name)]
public class ListsPageTests(BrowserGate gate, ITestOutputHelper output)
{
    private const string Made = "Christmas";

    /// <summary>Opens the page and makes one list, which is the state every test here starts from.</summary>
    private async Task<PageSession> WithOneListAsync()
    {
        var session = await gate.OpenAsync();

        await session.GotoAsync("/lists");
        await session.BootedAsync();

        await session.Page.Locator("#new-list-name").FillAsync(Made);
        await session.Page.GetByRole(AriaRole.Button, new PageGetByRoleOptions { Name = "Make this list" })
            .ClickAsync();

        // The row is the evidence the write went through the real browser's storage.
        await session.Page.Locator("ul.list-rows > li").First.WaitForAsync();

        return session;
    }

    private static ILocator Delete(PageSession session) =>
        session.Page.GetByRole(AriaRole.Button, new PageGetByRoleOptions { Name = "Delete " + Made });

    private static ILocator Keep(PageSession session) =>
        session.Page.GetByRole(AriaRole.Button, new PageGetByRoleOptions { Name = "No, keep it - " + Made });

    private static ILocator Confirm(PageSession session) =>
        session.Page.GetByRole(AriaRole.Button, new PageGetByRoleOptions { Name = "Yes, delete it - " + Made });

    /// <remarks>
    /// <b>SC 3.3.4 asks for the confirmation; this is what makes it one a screen reader meets.</b> The
    /// question appears in the row and FOCUS MOVES TO IT, so the reader is told what he is about to do
    /// before Tab reaches either answer -- where a question rendered silently beside the button he just
    /// pressed is read by nobody, and he would answer a question he never heard.
    /// <para>
    /// The scan runs on the state the question leaves: a paragraph that has taken focus, two answers whose
    /// names differ only after their visible words, and a row that now holds four controls at 44px in a
    /// 1280px line. Axe has no non-text-contrast rule, so the boundary is <c>ControlBoundaryTests</c>'
    /// business; what this adds is target-size over the row as it really wraps, and the name uniqueness
    /// that two rows of "Yes, delete it" would break.
    /// </para>
    /// </remarks>
    [BrowserFact]
    public async Task TheDeletingQuestionTakesFocusAndTheStateItLeavesIsClean()
    {
        await using var session = await WithOneListAsync();

        await Delete(session).ClickAsync();

        var question = session.Page.Locator("p.list-confirm");
        await question.WaitForAsync();

        var holdsFocus = await session.Page.EvaluateAsync<bool>(
            "() => document.activeElement === document.querySelector(\"p.list-confirm\")");

        Assert.True(holdsFocus,
            "Asking to delete a list did not move focus onto the question. Focus holds "
            + await session.FocusedDescriptionAsync() + ". SC 3.3.4 Error Prevention is only met if the "
            + "owner is actually told what he is confirming: the question is rendered beside the button he "
            + "pressed, and nothing reads it to him unless focus goes there.");

        // The question says what is in the list and that there is no way back, read off the page.
        var text = (await question.InnerTextAsync()).Trim();
        Assert.StartsWith("Delete " + Made + "?", text, StringComparison.Ordinal);
        Assert.Contains("cannot be undone", text, StringComparison.Ordinal);

        // The rules named here are the ones this state has to have had a subject for, so a markup change
        // that took them out of play cannot leave the scan reading as coverage it no longer is:
        // button-name over the row's four buttons, label over the two name boxes, and target-size, which
        // is this project's only check on SC 2.5.8 and matches through axe's own widget rules.
        var scan = await AxeScan.OfAsync(session.Page, "the lists page, deleting question open", output);
        scan.MustBeClean(["button-name", "label", "target-size", "listitem"]);
    }

    /// <remarks>
    /// Dismissing the question re-renders the Delete button in place of the two answers, so the element
    /// focus was on is GONE: without the move back, focus falls to the body and the reader's next Tab
    /// starts at the skip link, three sections above the list he was working in.
    /// </remarks>
    [BrowserFact]
    public async Task KeepingItPutsFocusBackOnTheButtonTheQuestionCameFrom()
    {
        await using var session = await WithOneListAsync();

        await Delete(session).ClickAsync();
        await Keep(session).ClickAsync();
        await Delete(session).WaitForAsync();

        var holdsFocus = await session.Page.EvaluateAsync<bool>(
            "() => document.activeElement === document.querySelector(\"ul.list-rows button:nth-of-type(2)\")");

        Assert.True(holdsFocus,
            "Dismissing the question left focus at " + await session.FocusedDescriptionAsync()
            + " instead of on the row's Delete button. The answers are replaced by that button, so focus "
            + "was on a node that no longer exists -- which browsers resolve to document.body, and the "
            + "next Tab then restarts the page from above the skip link.");
    }

    /// <remarks>
    /// <b>The Delete button the question came from is THIS row's.</b> Each row's button is captured by
    /// list id, so dismissing the question on the MIDDLE of three lists has to return focus to the middle
    /// row's Delete button. Three lists, never two: with two, the row that was asked is also the first or
    /// the last. <b>This passed against the single captured field too</b>, in the same real Edge: the
    /// renderer captures a reference only when the element is created, and dismissing a question creates
    /// only the dismissed row's button. It pins the keyed mechanism; mutating the aim to the last row's id
    /// turns it red. The lists are made through the page, as the rest of this file does.
    /// </remarks>
    [BrowserFact]
    public async Task KeepingItOnTheMiddleRowPutsFocusBackOnThatRowsDeleteButton()
    {
        await using var session = await WithOneListAsync();

        foreach (var name in new[] { "Rainy Sunday", "Rewatch" })
        {
            await session.Page.Locator("#new-list-name").FillAsync(name);
            await session.Page.GetByRole(AriaRole.Button, new PageGetByRoleOptions { Name = "Make this list" })
                .ClickAsync();
            await session.Page.Locator("ul.list-rows > li").Nth(name == "Rainy Sunday" ? 1 : 2).WaitForAsync();
        }

        var rows = session.Page.Locator("ul.list-rows > li");
        Assert.Equal(3, await rows.CountAsync());

        await session.Page.GetByRole(AriaRole.Button, new PageGetByRoleOptions { Name = "Delete Rainy Sunday" })
            .ClickAsync();
        await session.Page.GetByRole(AriaRole.Button,
            new PageGetByRoleOptions { Name = "No, keep it - Rainy Sunday" }).ClickAsync();
        await session.Page.GetByRole(AriaRole.Button, new PageGetByRoleOptions { Name = "Delete Rainy Sunday" })
            .WaitForAsync();

        // Which ROW holds focus, and what that control is called: the two things that were wrong.
        var focus = await session.Page.EvaluateAsync<string>(
            "() => { const a = document.activeElement; const li = a && a.closest(\"ul.list-rows > li\");"
            + " return (li ? Array.prototype.indexOf.call(li.parentElement.children, li) : -1) + \"|\""
            + " + (a ? a.textContent.replace(/\\s+/g, \" \").trim() : \"\"); }");

        Assert.True(focus == "1|Delete Rainy Sunday",
            "Dismissing the question on the middle of three lists left focus at " + focus
            + " (row index, then the control's name) instead of on row 1's \"Delete Rainy Sunday\". "
            + "A Delete button captured once for every row would hand focus to a different row and have "
            + "the reader hear the wrong list's name (SC 2.4.3, SC 4.1.2).");
    }

    /// <remarks>
    /// And the row itself goes. The heading is the nearest thing that survives a deletion -- it is there
    /// whether any lists are left -- so focus goes to it and the reader can walk what remains, with the
    /// announcer saying which list went.
    /// </remarks>
    [BrowserFact]
    public async Task DeletingAListPutsFocusOnTheHeadingThatSurvivesIt()
    {
        await using var session = await WithOneListAsync();

        await Delete(session).ClickAsync();
        await Confirm(session).ClickAsync();

        await session.Page.WaitForFunctionAsync(
            "() => document.querySelectorAll(\"ul.list-rows > li\").length === 0");

        var holdsFocus = await session.Page.EvaluateAsync<bool>(
            "() => document.activeElement === document.evaluate("
            + "\"//h2[normalize-space()='Your lists']\", document, null, 9, null).singleNodeValue");

        Assert.True(holdsFocus,
            "Deleting a list left focus at " + await session.FocusedDescriptionAsync()
            + " instead of on the Your lists heading. The row the button was in has been removed, so focus "
            + "has to be put somewhere that still exists; the body is where it goes by itself.");

        // The deletion really reached this browser's storage, not just the page's own state.
        var saved = await session.Page.EvaluateAsync<string?>(
            "() => localStorage.getItem(\"movieLibrary.preferences.v1\")");

        Assert.DoesNotContain(Made, saved ?? string.Empty, StringComparison.Ordinal);
    }

    /// <summary>A file of the shape an export writes, read back through the browser's own file input.</summary>
    private const string AnExportedFile =
        "{\"v\":1,\"lists\":[{\"id\":\"imported1\",\"name\":\"From my laptop\"}],"
        + "\"films\":{\"807-110\":{\"i\":807,\"fav\":true,\"rate\":7,\"lists\":[\"imported1\"]}}}";

    /// <summary>Puts a file in the page's file input, as the browser does when the reader picks one.</summary>
    private static Task ChooseAsync(PageSession session, string json) =>
        session.Page.Locator("#import-file").SetInputFilesAsync(new FilePayload
        {
            Name = "aarons-library-2026-11-04.json",
            MimeType = "application/json",
            Buffer = System.Text.Encoding.UTF8.GetBytes(json),
        });

    private static ILocator Button(PageSession session, string name) =>
        session.Page.GetByRole(AriaRole.Button, new PageGetByRoleOptions { Name = name });

    /// <remarks>
    /// <b>The file is read by the real browser here, which is the half bUnit cannot reach.</b> Choosing a
    /// file, <c>OpenReadStream</c> over the browser's own copy of it and the counts that come back are
    /// three interop steps that a fake answers in C#; this is the one place they run.
    /// <para>
    /// FOCUS GOES TO THE OUTCOME, and that is what makes the two-step import something a screen-reader
    /// reader can use at all: the sentence says what is in the file, and both of the buttons that follow
    /// are irreversible (SC 3.3.4). A count rendered silently above them would be read by nobody, and he
    /// would press one of them not knowing whether the file holds his library or nothing. The page owns no
    /// live region -- the layout has the only one -- so the move is the whole mechanism.
    /// </para>
    /// </remarks>
    [BrowserFact]
    public async Task CheckingAFileTakesFocusToTheOutcomeAndTheStateItLeavesIsClean()
    {
        await using var session = await WithOneListAsync();

        await ChooseAsync(session, AnExportedFile);
        await Button(session, "Check this file").ClickAsync();
        await session.Page.Locator(".import-answers button").First.WaitForAsync();

        var holdsFocus = await session.Page.EvaluateAsync<bool>(
            "() => document.activeElement === document.getElementById(\"import-state\")");

        Assert.True(holdsFocus,
            "Checking a file left focus at " + await session.FocusedDescriptionAsync()
            + " instead of on the outcome paragraph. The two buttons it offers cannot be undone, so the "
            + "sentence saying what is in the file has to be read before either of them is reachable: "
            + "nothing else on this page speaks, and a count nobody hears is not a confirmation.");

        var text = (await session.Page.Locator("#import-state").InnerTextAsync()).Trim();

        // The EPISODE count is in the sentence too, and leaving it out of this string is what made this row
        // the only red one in the gate: Lists.razor's Holds() gained it, the web project's own pinned
        // strings were updated with it, and this copy -- the one only a browser run reads -- was not.
        Assert.Contains("1 movie, 0 series, 0 episodes, 0 games and 1 list", text, StringComparison.Ordinal);

        // The rules named are the ones this state has to have had a subject for: button-name over the two
        // answers and the row's own buttons, label over the file input and the two name boxes, and
        // target-size, which is this project's only check on SC 2.5.8. The answers' names are sentences,
        // so this is also the state where they wrap.
        var scan = await AxeScan.OfAsync(session.Page, "the lists page, a file checked", output);
        scan.MustBeClean(["button-name", "label", "target-size", "listitem"]);
    }

    /// <remarks>
    /// And the import itself, through the browser it ships in: the store merges, serializes and hands the
    /// document to <c>localStorage</c>, which is read back here rather than inferred from the page. Focus
    /// goes to the outcome again, because the two buttons that were there have gone with the file.
    /// </remarks>
    [BrowserFact]
    public async Task AddingAFileReachesThisBrowsersStorageAndSaysWhatArrived()
    {
        await using var session = await WithOneListAsync();

        await ChooseAsync(session, AnExportedFile);
        await Button(session, "Check this file").ClickAsync();
        await Button(session, "Add these to what is on this device").ClickAsync();

        await session.Page.WaitForFunctionAsync(
            "() => document.querySelectorAll(\".import-answers button\").length === 0");

        var holdsFocus = await session.Page.EvaluateAsync<bool>(
            "() => document.activeElement === document.getElementById(\"import-state\")");

        Assert.True(holdsFocus,
            "Importing left focus at " + await session.FocusedDescriptionAsync() + " instead of on the "
            + "outcome paragraph. The buttons that were pressed no longer exist, so focus was on a removed "
            + "node -- which browsers resolve to document.body, and the next Tab restarts the page.");

        var text = (await session.Page.Locator("#import-state").InnerTextAsync()).Trim();
        Assert.StartsWith("Done.", text, StringComparison.Ordinal);

        var saved = await session.Page.EvaluateAsync<string?>(
            "() => localStorage.getItem(\"movieLibrary.preferences.v1\")");

        Assert.Contains("From my laptop", saved ?? string.Empty, StringComparison.Ordinal);
        Assert.Contains(Made, saved ?? string.Empty, StringComparison.Ordinal);
    }

    /// <remarks>
    /// <b>The one test that proves the export reaches the file system.</b> Saving a copy is a Blob, an
    /// object URL and a click on an anchor the module appends and removes; <c>preferences.spec.mjs</c> runs
    /// that module under node against a fake document, and <c>PreferenceFileTests</c> pins the C# side of
    /// the seam -- but only a real browser can say that the two halves together produce a download, with
    /// the name the page promised in the button's description and the owner's own document in it.
    /// <para>
    /// The date in the name is this machine's, so what is pinned here is the SHAPE and the bytes; the
    /// exact name is <c>ListsPageTests</c>' business, where the clock is the test's own.
    /// </para>
    /// </remarks>
    [BrowserFact]
    public async Task SavingACopyReallyHandsTheBrowserTheOwnersDocument()
    {
        await using var session = await WithOneListAsync();

        var download = await session.Page.RunAndWaitForDownloadAsync(
            () => Button(session, "Save a copy").ClickAsync());

        var promised = (await session.Page.Locator("#export-note").InnerTextAsync()).Trim();

        Assert.Contains(download.SuggestedFilename, promised, StringComparison.Ordinal);
        Assert.StartsWith("aarons-library-", download.SuggestedFilename, StringComparison.Ordinal);
        Assert.EndsWith(".json", download.SuggestedFilename, StringComparison.Ordinal);

        using var reader = new StreamReader(await download.CreateReadStreamAsync());
        var saved = await reader.ReadToEndAsync();

        // The list made a moment ago is in the file, which is the whole point of having one.
        Assert.Contains(Made, saved, StringComparison.Ordinal);

        // And it is the document, not a rendering of the page: the same text this browser has stored.
        var stored = await session.Page.EvaluateAsync<string?>(
            "() => localStorage.getItem(\"movieLibrary.preferences.v1\")");

        Assert.Equal(stored, saved);
    }

    /// <summary>Reads the house look off every button the page is currently rendering.</summary>
    private const string Boxes = """
        () => Array.from(document.querySelectorAll('main button')).map(b => {
            const s = getComputedStyle(b);
            return b.textContent.trim().replace(/\s+/g, ' ')
                + '|' + s.borderTopWidth
                + '|' + s.borderTopStyle
                + '|' + s.borderTopColor
                + '|' + s.borderRightColor
                + '|' + s.borderBottomColor
                + '|' + s.borderLeftColor
                + '|' + Math.round(b.getBoundingClientRect().height);
        })
        """;

    /// <remarks>
    /// <b>The subjects are NAMED, which is the half the single-state version was missing.</b> The
    /// assertions below return only the WRONG buttons, so an empty answer reads identically whether every
    /// boundary is right or no button was found at all -- the rule
    /// <c>ControlBoundaryTests</c> states for itself and this one did not. The count is EXACT rather than
    /// a floor: this page's buttons are fully enumerable per state, so a new one must be ruled on here
    /// rather than measured silently.
    /// </remarks>
    private async Task AssertHouseLookAsync(PageSession session, string state, string[] expected)
    {
        var boxes = await session.Page.EvaluateAsync<string[]>(Boxes);
        var names = boxes.Select(b => b.Split('|')[0]).ToList();

        output.WriteLine(state + ": " + string.Join(", ", names));

        foreach (var want in expected)
            Assert.True(names.Any(n => n.StartsWith(want, StringComparison.Ordinal)),
                "With " + state + ", no button in main reads \"" + want + "\". The buttons found were: "
                + string.Join(", ", names) + ". Either the control moved or this state no longer renders "
                + "it, and the house-look assertions below would then pass over whatever is left.");

        Assert.True(boxes.Length == expected.Length,
            "With " + state + ", main holds " + boxes.Length + " buttons and this rule names "
            + expected.Length + ": " + string.Join(", ", names) + ". A button this list does not name has "
            + "never had its boundary or its target measured. Add it here once its look is ruled on.");

        foreach (var box in boxes)
        {
            var parts = box.Split('|');
            var who = "With " + state + ", the button \"" + parts[0] + "\"";

            Assert.True(parts[1] == "2px",
                who + " has a " + parts[1] + " border, not the 2px the house boundary is.");
            Assert.True(parts[2] == "solid",
                who + " draws its border " + parts[2] + ", not the solid of the house boundary; outset is "
                + "the browser's own.");
            Assert.True(parts[3] != "rgba(0, 0, 0, 0)" && parts[3] != "transparent",
                who + " has a transparent border color (" + parts[3] + "), so its boundary cannot be seen.");
            Assert.True(parts[3] == parts[4] && parts[3] == parts[5] && parts[3] == parts[6],
                who + " has border colors " + parts[3] + ", " + parts[4] + ", " + parts[5] + ", "
                + parts[6] + " (top, right, bottom, left); the house boundary is one color on all sides.");
            Assert.True(
                int.Parse(parts[7], System.Globalization.CultureInfo.InvariantCulture) >= 44,
                who + " is " + parts[7] + "px tall, under the 44 this project's --touch asks for.");
        }
    }

    /// <remarks>
    /// This page's buttons looked like the browser's own until the base rule existed: no boundary and no
    /// 44px box, nothing in common with the retry button or the facet panel's Clear all filters. The
    /// RENDERED box is measured rather than the stylesheet, so a rule that is present but outranked fails
    /// here too.
    /// <para>
    /// <b>IT MEASURED ONE STATE AND THE STATE IT MEASURED HAD NO ROWS IN IT.</b> This opened a fresh
    /// context, went to /lists and measured -- and a fresh context has empty <c>localStorage</c>, so the
    /// page rendered "No lists yet." and no row existed. The probe had therefore never measured a
    /// <b>Rename</b> or a <b>Delete</b> button: the page's most numerous controls, and the only ones that
    /// repeat per row. That is not a gap in some exotic revealed state, it is the page as the owner sees
    /// it every day. <c>Assert.NotEmpty</c> was a floor of one and passed comfortably on the three
    /// buttons that were there.
    /// </para>
    /// <para>
    /// <b>And axe does not cover what was missing.</b> The reasoning used to be that axe's
    /// <c>target-size</c> picks up the action-revealed states, so only the boundary half over-claimed.
    /// axe's rule implements <b>SC 2.5.8 at 24px</b> (measured: <c>{minSize:24}</c> in the bundle, and
    /// <c>AxeBundleTests</c> pins it). The 44 asserted here is a HOUSE rule that axe has never checked.
    /// Both halves were uncovered in every state below, not just the boundary half.
    /// </para>
    /// <para>
    /// <b>Four states, and why not more.</b> S3 and S4 compose -- checking a file never touches the
    /// delete question -- but S2's Delete button is REPLACED by the two answers in S3, so no single sweep
    /// can see every button this page has. The states deliberately left out: a refused rename adds a
    /// paragraph and <c>aria-invalid</c> on an input and changes no button's box; the storage-refused and
    /// export-failed states add paragraphs only; the applied-import state only removes buttons. Measuring
    /// those would be coverage theatre.
    /// </para>
    /// </remarks>
    [BrowserFact]
    public async Task EveryButtonOnThisPageCarriesTheHouseBoundaryAndTarget()
    {
        // S1, the empty page. Its own session, because WithOneListAsync cannot un-make the list.
        await using (var empty = await gate.OpenAsync())
        {
            await empty.GotoAsync("/lists");
            await empty.BootedAsync();

            await AssertHouseLookAsync(empty, "no lists yet",
                ["Make this list", "Save a copy", "Check this file"]);
        }

        // S2, the page with a row in it -- the state this rule never reached.
        await using var session = await WithOneListAsync();

        string[] always = ["Make this list", "Save a copy", "Check this file"];

        await AssertHouseLookAsync(session, "one list, the row at rest",
            [.. always, "Rename " + Made, "Delete " + Made]);

        // S3. Delete is gone in this state, replaced by the two answers, so this sweep is the only place
        // either answer's box is ever measured.
        await Delete(session).ClickAsync();
        await Confirm(session).WaitForAsync();

        await AssertHouseLookAsync(session, "the delete question up",
            [.. always, "Rename " + Made, "Yes, delete it - " + Made, "No, keep it - " + Made]);

        await Keep(session).ClickAsync();
        await Delete(session).WaitForAsync();

        // S4. Both answers are irreversible, so their boxes are the ones it costs most to get wrong.
        await ChooseAsync(session, AnExportedFile);
        await Button(session, "Check this file").ClickAsync();
        await session.Page.Locator(".import-answers button").First.WaitForAsync();

        await AssertHouseLookAsync(session, "a file checked",
            [.. always, "Rename " + Made, "Delete " + Made,
                "Add these to what is on this device",
                "Replace the favorites, scores and lists on this device with this file"]);
    }
}
