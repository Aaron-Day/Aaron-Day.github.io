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
/// browser it ships in: the store serialises, <c>localStorage</c> takes it, and a page that threw on the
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
}
