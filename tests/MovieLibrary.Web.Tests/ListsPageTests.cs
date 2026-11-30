using Bunit;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.JSInterop;
using MovieLibrary.Web.Components;
using MovieLibrary.Web.Pages;
using MovieLibrary.Web.Services;

namespace MovieLibrary.Web.Tests;

/// <summary>
/// The lists page: making one, renaming one, and deleting one with the question that has to come first.
/// </summary>
/// <remarks>
/// <b>Three shapes were refused and this file is where that stays refused.</b> There is no
/// <c>&lt;form&gt;</c> and no <c>EditForm</c> -- there is no server and nothing to post, and a form would
/// give Enter a submit this page would then have to intercept; there is no DIALOG for any of the three
/// actions, because a modal has to trap focus, restore it, handle Escape and be announced, and each of
/// those is a way to lose a reader inside a layer; and there is no live region of the page's own, because
/// the layout owns the one speaking channel.
/// <para>
/// Focus is NOT asserted here. <c>ElementReference.FocusAsync</c> is interop, which bUnit answers with a
/// no-op, so the focus moves this page makes are pinned in the browser gate where a real browser can be
/// asked what holds focus. What is asserted here is everything that is in the markup and in the document.
/// </para>
/// </remarks>
public class ListsPageTests : BunitContext
{
    public ListsPageTests() => JSInterop.Mode = JSRuntimeMode.Loose;

    private PreferenceStore Store => Services.GetRequiredService<PreferenceStore>();

    private FakePreferenceStorage Storage => Services.GetRequiredService<FakePreferenceStorage>();

    private (IRenderedComponent<MovieLibrary.Web.App> Cut, ManualTimeProvider Clock) At(string? document = null)
    {
        var clock = this.AddAnnouncer();

        if (document is not null) Storage.Json = document;

        return (this.RenderAppAt("/lists"), clock);
    }

    /// <summary>Types a name into the make box and presses the button.</summary>
    private static async Task MakeAsync(IRenderedComponent<MovieLibrary.Web.App> cut, string name)
    {
        await cut.Find("#new-list-name").InputAsync(new ChangeEventArgs { Value = name });
        await cut.Find("button.list-make-go").ClickAsync();
    }

    /// <summary>One row's controls by their accessible names, in document order.</summary>
    private static IReadOnlyList<string> RowControls(IRenderedComponent<MovieLibrary.Web.App> cut, int row) =>
        [.. cut.FindAll("ul.list-rows > li")[row].QuerySelectorAll("button")
            .Select(b => b.TextContent.Trim())];

    // ============================================================ the page itself

    /// <remarks>
    /// The heading is the nav link's word (SC 2.4.4, SC 3.2.4), and <c>MarkupContractTests</c> pins the two
    /// against each other for every route. Here it is pinned as the exact string, because this page's
    /// heading is also what the route announcer says when the owner navigates to it.
    /// </remarks>
    [Fact]
    public void TheHeadingIsTheOneWordTheNavLinkUses()
    {
        var (cut, _) = At();

        Assert.Equal("Lists", cut.Find("main h1").TextContent.Trim());
        Assert.Equal("-1", cut.Find("main h1").GetAttribute("tabindex"));
    }

    /// <remarks>
    /// <b>Where this is kept, said before anything can be made.</b> It is the one fact about the page a
    /// reader cannot see for himself -- the lists are in this browser on this device and travel nowhere --
    /// and it is in the page's own state container, which comes before both sections, so it is read before
    /// the first control rather than after the last.
    /// </remarks>
    [Fact]
    public void ItSaysWhereTheListsAreKeptBeforeAnythingCanBeMade()
    {
        var (cut, _) = At();

        Assert.Equal(Lists.WhereItLives, cut.Find(".lists-state p").TextContent.Trim());

        // Before, in the document: the state container precedes the first section's heading.
        var order = cut.FindAll(".lists-state, .page-section").Select(e => e.ClassName!).ToList();
        Assert.StartsWith("lists-state", order[0], StringComparison.Ordinal);
    }

    /// <remarks>
    /// No form, no dialog, and no live region of this page's own: the three shapes the class remarks refuse.
    /// Asserted over the rendered page rather than over the source, so a Bootstrap class or a component
    /// that brought one in would be caught as well.
    /// </remarks>
    [Fact]
    public void ThereIsNoFormNoDialogAndNoLiveRegionOfItsOwn()
    {
        var (cut, _) = At();
        var main = cut.Find("main");

        Assert.Empty(main.QuerySelectorAll("form, dialog"));
        Assert.Empty(main.QuerySelectorAll("[aria-live], [role=alert], [role=status], [role=log]"));
        Assert.Empty(main.QuerySelectorAll("[aria-modal]"));
    }

    [Fact]
    public void WithNoListsItSaysSoAndOffersNoRows()
    {
        var (cut, _) = At();

        Assert.Contains(Lists.NothingYet, cut.FindAll("main p").Select(p => p.TextContent.Trim()));
        Assert.Empty(cut.FindAll("ul.list-rows"));
    }

    // ============================================================ making one

    /// <remarks>
    /// The write is asserted in the document the browser holds, not in the page's own state: a page that
    /// kept the list in a field would show the row and lose it on reload. The box is cleared so that the
    /// next name is typed into an empty field rather than over the last one, and what happened is announced
    /// -- a row appearing at the other end of the page is not something a screen reader reports by itself.
    /// </remarks>
    [Fact]
    public async Task MakingAListSavesItClearsTheBoxAndSaysWhatHappened()
    {
        var (cut, clock) = At();

        await MakeAsync(cut, "Christmas");
        clock.Advance(Announcer.SettleDelay);

        Assert.Equal(["Christmas"], Store.Lists.Select(l => l.Name));
        Assert.Contains("\"name\":\"Christmas\"", Storage.Json!, StringComparison.Ordinal);
        Assert.Equal(string.Empty, cut.Find("#new-list-name").GetAttribute("value"));
        Assert.Equal(Lists.Made("Christmas"), cut.Find("#status-announcer").TextContent);
        Assert.Single(cut.FindAll("ul.list-rows > li"));
    }

    /// <remarks>
    /// SC 3.3.1 Error Identification: the problem is in TEXT beside the field, and the field POINTS at it
    /// with aria-describedby so a reader who comes back to the box is told what is wrong with it. The
    /// reference only exists while the paragraph does -- a dangling idref resolves to nothing -- which is
    /// what <c>MarkupContractTests.EveryIdReferenceResolvesToAnIdInTheSameRender</c> checks for the page
    /// at rest.
    /// </remarks>
    [Fact]
    public async Task AnEmptyNameIsRefusedInTextAndTheBoxPointsAtTheReason()
    {
        var (cut, clock) = At();

        Assert.Null(cut.Find("#new-list-name").GetAttribute("aria-describedby"));

        await cut.Find("button.list-make-go").ClickAsync();
        clock.Advance(Announcer.SettleDelay);

        Assert.Equal(Lists.NeedsAName, cut.Find("#new-list-problem").TextContent.Trim());
        Assert.Equal("new-list-problem", cut.Find("#new-list-name").GetAttribute("aria-describedby"));
        Assert.Equal(Lists.NeedsAName, cut.Find("#alert-region").TextContent);
        Assert.Empty(Store.Lists);
        Assert.Equal(0, Storage.Writes);
    }

    /// <remarks>
    /// A name already used is refused, ignoring case, and the sentence NAMES the list he already has -- the
    /// reason being that the names become checkboxes on every record page, where two called Christmas are
    /// two controls a screen-reader reader cannot tell apart.
    /// </remarks>
    [Fact]
    public async Task ANameAlreadyUsedIsRefusedWhateverItsCapitals()
    {
        var (cut, clock) = At();

        await MakeAsync(cut, "Christmas");
        await MakeAsync(cut, "christmas");
        clock.Advance(Announcer.SettleDelay);

        Assert.Equal(Lists.AlreadyCalled("christmas"), cut.Find("#new-list-problem").TextContent.Trim());
        Assert.Contains("christmas", cut.Find("#alert-region").TextContent, StringComparison.Ordinal);
        Assert.Single(Store.Lists);
    }

    /// <remarks>
    /// Typing clears the problem, because the sentence described the box as it WAS: a screen reader reads a
    /// description on the next focus, and a stale one is read as though it still applied.
    /// </remarks>
    [Fact]
    public async Task TypingAgainClearsTheProblemAndTheReferenceToIt()
    {
        var (cut, _) = At();

        await cut.Find("button.list-make-go").ClickAsync();
        Assert.NotEmpty(cut.FindAll("#new-list-problem"));

        await cut.Find("#new-list-name").InputAsync(new ChangeEventArgs { Value = "C" });

        Assert.Empty(cut.FindAll("#new-list-problem"));
        Assert.Null(cut.Find("#new-list-name").GetAttribute("aria-describedby"));
    }

    // ============================================================ renaming one

    /// <remarks>
    /// <b>Every control in a row names the list it acts on, with the visible word first.</b> Five rows of a
    /// bare "Rename" are five controls a screen-reader reader hears identically and has nothing to choose
    /// between (SC 4.1.2), and the visible label being contained in the accessible name is what SC 2.5.3
    /// Label in Name asks -- so "Rename" plus a hidden " Christmas" is right where "Christmas rename"
    /// would not be. The name box is labelled the same way, by a wrapping label with hidden words.
    /// </remarks>
    [Fact]
    public async Task EveryControlInARowSaysWhichListItActsOn()
    {
        var (cut, _) = At();
        await MakeAsync(cut, "Christmas");

        Assert.Equal(["Rename Christmas", "Delete Christmas"], RowControls(cut, 0));

        var row = cut.FindAll("ul.list-rows > li")[0];
        Assert.Equal("New name for Christmas", row.QuerySelector("label span")!.TextContent.Trim());
        Assert.Null(row.QuerySelector("label")!.GetAttribute("for"));
        Assert.Null(row.QuerySelector("input")!.GetAttribute("id"));
    }

    /// <remarks>
    /// The box starts at the saved name, so a rename is an edit and not a retype, and after a successful
    /// one the row draws the SAVED name again -- which is what makes a second edit start from what is
    /// really stored rather than from what was typed last time.
    /// </remarks>
    [Fact]
    public async Task RenamingSavesTheNewNameAndSaysSo()
    {
        var (cut, clock) = At();
        await MakeAsync(cut, "Christmas");

        Assert.Equal("Christmas", cut.Find("ul.list-rows input").GetAttribute("value"));

        await cut.Find("ul.list-rows input").InputAsync(new ChangeEventArgs { Value = "  Yule  " });
        await cut.Find("ul.list-rows button").ClickAsync();
        clock.Advance(Announcer.SettleDelay);

        Assert.Equal(["Yule"], Store.Lists.Select(l => l.Name));
        Assert.Equal("Yule", cut.Find("ul.list-rows input").GetAttribute("value"));
        Assert.Equal(Lists.Renamed("Yule"), cut.Find("#status-announcer").TextContent);
    }

    /// <remarks>
    /// A blank rename is refused in text IN THE ROW it was refused in, which is the reason the refusal
    /// carries the row's id: one sentence held for the whole page would appear under every list and five
    /// rows would each report a refusal that happened to one of them.
    /// </remarks>
    [Fact]
    public async Task ABlankRenameIsRefusedInTheRowThatRefusedItAndNowhereElse()
    {
        var (cut, clock) = At();
        await MakeAsync(cut, "Christmas");
        await MakeAsync(cut, "Rainy Sunday");

        await cut.FindAll("ul.list-rows input")[0].InputAsync(new ChangeEventArgs { Value = "   " });
        await cut.FindAll("ul.list-rows > li")[0].QuerySelector("button")!.ClickAsync();
        clock.Advance(Announcer.SettleDelay);

        Assert.Single(cut.FindAll("p.list-problem"));
        Assert.Equal(
            Lists.RenameNeedsAName,
            cut.FindAll("ul.list-rows > li")[0].QuerySelector("p.list-problem")!.TextContent.Trim());
        Assert.Null(cut.FindAll("ul.list-rows > li")[1].QuerySelector("p.list-problem"));
        Assert.Equal(["Christmas", "Rainy Sunday"], Store.Lists.Select(l => l.Name));
    }

    /// <remarks>
    /// A list's own name is not a duplicate of itself, which is the store's rule: correcting the capitals
    /// of a name is a rename and not a refusal, where taking another list's name is refused.
    /// </remarks>
    [Fact]
    public async Task ARenameToAnotherListsNameIsRefusedButToItsOwnNameIsNot()
    {
        var (cut, _) = At();
        await MakeAsync(cut, "Christmas");
        await MakeAsync(cut, "Rainy Sunday");

        await cut.FindAll("ul.list-rows input")[0].InputAsync(new ChangeEventArgs { Value = "Rainy Sunday" });
        await cut.FindAll("ul.list-rows > li")[0].QuerySelector("button")!.ClickAsync();

        Assert.Equal(["Christmas", "Rainy Sunday"], Store.Lists.Select(l => l.Name));

        await cut.FindAll("ul.list-rows input")[0].InputAsync(new ChangeEventArgs { Value = "CHRISTMAS" });
        await cut.FindAll("ul.list-rows > li")[0].QuerySelector("button")!.ClickAsync();

        Assert.Equal(["CHRISTMAS", "Rainy Sunday"], Store.Lists.Select(l => l.Name));
    }

    // ============================================================ deleting one

    /// <summary>The document a delete is worth asking about: one list with two titles in it.</summary>
    private const string ListWithTwoTitles =
        "{\"v\":1,\"lists\":[{\"id\":\"l1\",\"name\":\"Christmas\"}],"
        + "\"films\":{\"807-110\":{\"i\":807,\"lists\":[\"l1\"]}},"
        + "\"series\":{\"the-bureau\":{\"i\":60000,\"lists\":[\"l1\"]}}}";

    /// <remarks>
    /// <b>SC 3.3.4 Error Prevention, Level AA.</b> Deleting a list cannot be undone and cannot be checked,
    /// so it has to be confirmed -- and the question carries what he is deciding about: the list's name,
    /// how many titles come out of it, and that there is no way back. Pressing Delete deletes NOTHING by
    /// itself, which is the half of this a confirmation that only looked right would miss.
    /// </remarks>
    [Fact]
    public async Task DeleteAsksFirstAndTheQuestionSaysWhatIsInTheListAndThatThereIsNoWayBack()
    {
        var (cut, _) = At(ListWithTwoTitles);

        await cut.FindAll("ul.list-rows button")[1].ClickAsync();

        Assert.Equal(Lists.ConfirmFor("Christmas", 2), cut.Find("p.list-confirm").TextContent.Trim());
        Assert.Contains("2 titles", cut.Find("p.list-confirm").TextContent, StringComparison.Ordinal);
        Assert.Contains("cannot be undone", cut.Find("p.list-confirm").TextContent, StringComparison.Ordinal);

        // Nothing has happened yet, and both answers are offered.
        Assert.Single(Store.Lists);
        Assert.Equal(0, Storage.Writes);
        Assert.Equal(
            ["Rename Christmas", "Yes, delete it - Christmas", "No, keep it - Christmas"],
            RowControls(cut, 0));
    }

    /// <remarks>
    /// The count is counted, not guessed: a list with one title says "One title" and an empty one says
    /// "Nothing is in it", because "1 titles" and "0 titles" are both wrong and the sentence is read aloud.
    /// </remarks>
    [Theory]
    [InlineData(0, "Nothing is in it")]
    [InlineData(1, "One title comes out of it")]
    [InlineData(7, "7 titles come out of it")]
    public void TheQuestionCountsWhatIsInTheList(int titles, string expected)
    {
        Assert.Contains(expected, Lists.ConfirmFor("Christmas", titles), StringComparison.Ordinal);
        Assert.StartsWith("Delete Christmas?", Lists.ConfirmFor("Christmas", titles), StringComparison.Ordinal);
    }

    /// <remarks>
    /// Keeping it puts the row back as it was and writes nothing. The question is gone, which matters: left
    /// on screen it would be a decision the owner has already made, offered again.
    /// </remarks>
    [Fact]
    public async Task KeepingItDeletesNothingAndTakesTheQuestionAway()
    {
        var (cut, _) = At(ListWithTwoTitles);

        await cut.FindAll("ul.list-rows button")[1].ClickAsync();
        await cut.FindAll("ul.list-rows button")[2].ClickAsync();

        Assert.Empty(cut.FindAll("p.list-confirm"));
        Assert.Equal(["Rename Christmas", "Delete Christmas"], RowControls(cut, 0));
        Assert.Single(Store.Lists);
        Assert.Equal(0, Storage.Writes);
    }

    /// <remarks>
    /// Deleting takes the list AND every title's membership of it, in one write: memberships left behind
    /// would be a dangling id on every title that was in it, invisible because nothing names that list any
    /// more. What happened is announced, because a vanished row is not something a screen reader reports.
    /// </remarks>
    [Fact]
    public async Task DeletingItTakesTheListAndEveryMembershipOfIt()
    {
        var (cut, clock) = At(ListWithTwoTitles);

        await cut.FindAll("ul.list-rows button")[1].ClickAsync();
        await cut.FindAll("ul.list-rows button")[1].ClickAsync();
        clock.Advance(Announcer.SettleDelay);

        Assert.Empty(Store.Lists);
        Assert.False(Store.IsInList(TitleKind.Film, "807-110", "l1"));
        Assert.False(Store.IsInList(TitleKind.Series, "the-bureau", "l1"));
        Assert.DoesNotContain("l1", Storage.Json!, StringComparison.Ordinal);
        Assert.Equal(Lists.Deleted("Christmas"), cut.Find("#status-announcer").TextContent);
        Assert.Contains(Lists.NothingYet, cut.FindAll("main p").Select(p => p.TextContent.Trim()));
    }

    /// <remarks>
    /// The refusal sentence is the same constant the walls and the record pages use -- one cause, one
    /// sentence, wherever the owner met it -- and it is said once however many writes are refused, because
    /// the alert region accumulates and a full storage refuses every one of them.
    /// </remarks>
    [Fact]
    public async Task ABrowserThatWillNotSaveIsReportedOnceAndNothingIsLostSilently()
    {
        var (cut, clock) = At();
        Storage.Refuse = true;

        await MakeAsync(cut, "Christmas");
        await MakeAsync(cut, "Rainy Sunday");
        clock.Advance(Announcer.SettleDelay);

        Assert.Equal(FavouriteButton.CouldNotSave, cut.Find("#alert-region").TextContent);
        Assert.Single(cut.FindAll(".lists-state p"), p => p.TextContent.Trim() == FavouriteButton.CouldNotSave);
        Assert.Empty(cut.FindAll("ul.list-rows"));
    }
}
