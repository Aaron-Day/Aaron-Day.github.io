using Bunit;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Forms;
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
/// Focus is NOT asserted here, with one exception that says what it is. <c>ElementReference.FocusAsync</c>
/// is interop, which bUnit answers with a no-op, so the focus moves this page makes are pinned in the
/// browser gate where a real browser can be asked what holds focus; the exception observes which reference
/// was handed to that interop, never where focus ended up. What is asserted here is everything that is in the markup and in the document.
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
        Assert.Contains("nothing is sent anywhere", Lists.WhereItLives, StringComparison.OrdinalIgnoreCase);

        // Before, in the document: the state container precedes the first section's heading.
        var order = cut.FindAll(".lists-state, .page-section").Select(e => e.ClassName!).ToList();
        Assert.StartsWith("lists-state", order[0], StringComparison.Ordinal);
    }

    /// <remarks>
    /// No form, no dialog, and no live region of this page's own: the three shapes the class remarks refuse.
    /// Asserted over the rendered page rather than over the source, so a component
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
        Assert.Null(cut.Find("#new-list-name").GetAttribute("aria-invalid"));

        await cut.Find("button.list-make-go").ClickAsync();
        clock.Advance(Announcer.SettleDelay);

        Assert.Equal(Lists.NeedsAName, cut.Find("#new-list-problem").TextContent.Trim());
        Assert.Equal("new-list-problem", cut.Find("#new-list-name").GetAttribute("aria-describedby"));
        Assert.Equal("true", cut.Find("#new-list-name").GetAttribute("aria-invalid"));
        Assert.Equal(Lists.NeedsAName, cut.Find("#alert-region").TextContent);
        Assert.Empty(Store.Lists);
        Assert.Equal(0, Storage.Writes);
    }

    /// <remarks>
    /// A name already used is refused, ignoring case, and the sentence NAMES the list he already has -- the
    /// reason being that the names are chips and buttons on every record page, where two called Christmas are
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
        Assert.Null(cut.Find("#new-list-name").GetAttribute("aria-invalid"));
    }

    // ============================================================ renaming one

    /// <remarks>
    /// <b>Every control in a row names the list it acts on, with the visible word first.</b> Five rows of a
    /// bare "Rename" are five controls a screen-reader reader hears identically and has nothing to choose
    /// between (SC 4.1.2), and the visible label being contained in the accessible name is what SC 2.5.3
    /// Label in Name asks -- so "Rename" plus a hidden " Christmas" is right where "Christmas rename"
    /// would not be. The name box is labeled the same way, by a wrapping label with hidden words.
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
            Lists.NeedsAName,
            cut.FindAll("ul.list-rows > li")[0].QuerySelector("p.list-problem")!.TextContent.Trim());
        Assert.Null(cut.FindAll("ul.list-rows > li")[1].QuerySelector("p.list-problem"));
        Assert.Equal(["Christmas", "Rainy Sunday"], Store.Lists.Select(l => l.Name));
    }

    /// <remarks>
    /// SC 3.3.1 / 4.1.2 for a ROW's name box, the same lifecycle the make box has: the invalid state
    /// absent at rest, set on a refused rename with the box pointing at the row's own sentence, and both
    /// gone once he types again. The ids are prefixed so they are valid fragments whatever the list's id
    /// is.
    /// <para>
    /// <b>The DESCRIPTION's lifecycle is not the invalid state's, and that is the difference to read for.</b>
    /// The box is described by the row's SIZE at all times -- it is the row's one description-bearing tab
    /// stop, and a reader in forms mode has no other way to hear the count -- so aria-describedby is never
    /// absent. A refusal is PREPENDED to it rather than replacing it: announcement order follows the token
    /// order, aria-invalid is announced on the same focus, and what follows that has to be the explanation
    /// of it rather than "3 titles". Asserting the whole attribute string, not Contains, so a silent
    /// reorder fails here.
    /// </para>
    /// </remarks>
    [Fact]
    public async Task ARefusedRenameMarksTheRowsBoxInvalidAndPointsAtItsSentenceUntilHeTypesAgain()
    {
        var (cut, _) = At(ListWithTwoTitles);
        var box = () => cut.Find("ul.list-rows input");

        Assert.Equal("row-size-l1", box().GetAttribute("aria-describedby"));
        Assert.Equal("row-size-l1", cut.Find("ul.list-rows span.list-size").Id);
        Assert.Null(box().GetAttribute("aria-invalid"));

        await box().InputAsync(new ChangeEventArgs { Value = "   " });
        await cut.Find("ul.list-rows button").ClickAsync();

        var sentence = cut.Find("p.list-problem");
        Assert.Equal("row-problem-l1", sentence.Id);
        Assert.Equal("row-problem-l1 row-size-l1", box().GetAttribute("aria-describedby"));
        Assert.Equal("true", box().GetAttribute("aria-invalid"));

        await box().InputAsync(new ChangeEventArgs { Value = "Yule" });

        Assert.Empty(cut.FindAll("p.list-problem"));
        Assert.Equal("row-size-l1", box().GetAttribute("aria-describedby"));
        Assert.Null(box().GetAttribute("aria-invalid"));
    }

    /// <remarks>
    /// A delete question on the same row hides the refusal sentence, so the box must stop pointing at it
    /// too: Rename stays pressable while the question is up, and a refusal made then must not leave an
    /// aria-describedby naming a paragraph that is not rendered.
    /// </remarks>
    [Fact]
    public async Task ADeleteQuestionOnTheRowLeavesNoDanglingDescriptionOnItsBox()
    {
        var (cut, _) = At(ListWithTwoTitles);

        await cut.FindAll("ul.list-rows button")[1].ClickAsync();
        await cut.Find("ul.list-rows input").InputAsync(new ChangeEventArgs { Value = "   " });
        await cut.FindAll("ul.list-rows button")[0].ClickAsync();

        Assert.NotEmpty(cut.FindAll("p.list-confirm"));
        Assert.Empty(cut.FindAll("p.list-problem"));

        // THE SIZE REFERENCE STAYS AND THE REFUSAL'S IS GONE, which is the whole point of reading the
        // attribute rather than its presence: "row-problem-l1 row-size-l1" here would name a paragraph
        // this state does not render, and an assertion that the attribute is merely non-null would pass
        // on exactly that. The size span is rendered in every row in every state, so this half can never
        // dangle.
        Assert.Equal("row-size-l1", cut.Find("ul.list-rows input").GetAttribute("aria-describedby"));
        Assert.Null(cut.Find("ul.list-rows input").GetAttribute("aria-invalid"));

        // AND THE RULE ITSELF OVER THIS RENDER, because the page-side contract cannot reach this markup.
        // MarkupContractTests.EveryIdReferenceResolvesToAnIdInTheSameRender renders /lists in its route
        // sweep, but a default render of this page has NO LISTS -- "No lists yet." -- so the row, its
        // describedby and both of its ids never exist in the scope that rule walks. The row is the site's
        // first multi-id reference and this is the only place the resolution rule is pointed at it.
        var root = cut.Find("ul.list-rows").Closest("div")!;
        Assert.Empty(MarkupRules.EveryIdReferenceResolves(root));
        Assert.True(MarkupRules.FailableIdReferences(root).Count >= 1,
            "The resolution rule found no failable id reference in this render, so the assertion above "
            + "passed over nothing. The row's name box carries one.");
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

    /// <summary>
    /// The document a delete is worth asking about TWICE OVER: two lists, and only the first has titles in
    /// it - so one row's delete needs confirming and the other's does not.
    /// </summary>
    private const string TwoListsOneWithTitles =
        "{\"v\":1,\"lists\":[{\"id\":\"l1\",\"name\":\"Christmas\"},{\"id\":\"l2\",\"name\":\"Rainy Sunday\"}],"
        + "\"films\":{\"807-110\":{\"i\":807,\"lists\":[\"l1\"]}},"
        + "\"series\":{\"the-bureau\":{\"i\":60000,\"lists\":[\"l1\"]}}}";

    /// <remarks>
    /// How big a list is was computable and never shown: CountIn existed for the delete question alone, so
    /// the owner could only learn a list's size by starting to delete it. A film and a series count the
    /// same here, as one word, because a list holds titles and the row is not the place to break them
    /// down -- and because episodes join lists next, which a two-number row would have to become three.
    /// </remarks>
    [Fact]
    public void EveryRowSaysHowManyTitlesAreInThatList()
    {
        var (cut, _) = At(TwoListsOneWithTitles);

        var sizes = cut.FindAll("ul.list-rows > li")
            .Select(li => li.QuerySelector("span.list-size")!.TextContent.Trim())
            .ToList();

        Assert.Equal(["2 titles", "0 titles"], sizes);
    }

    /// <remarks>
    /// One title is "1 title". The same rule the delete question keeps, kept in the row -- and asserted
    /// through the page rather than through Count, because the row is where it is read.
    /// </remarks>
    [Fact]
    public async Task OneTitleIsSaidInTheSingular()
    {
        var (cut, _) = At();
        await MakeAsync(cut, "Christmas");

        var id = Store.Lists[0].Id;
        await Store.SetMembershipAsync(TitleKind.Film, "807-110", 807, id, member: true);
        cut.FindComponent<MovieLibrary.Web.Pages.Lists>().Render();

        Assert.Equal("1 title", cut.Find("ul.list-rows > li span.list-size").TextContent.Trim());
    }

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

        Assert.Equal(FavoriteButton.CouldNotSave, cut.Find("#alert-region").TextContent);
        Assert.Single(cut.FindAll(".lists-state p"), p => p.TextContent.Trim() == FavoriteButton.CouldNotSave);
        Assert.Empty(cut.FindAll("ul.list-rows"));
    }

    // ============================================================ saving a copy

    /// <summary>A browser that already holds a star, a score and a list, for the export to carry.</summary>
    private const string SomethingToSave =
        "{\"v\":1,\"lists\":[{\"id\":\"l1\",\"name\":\"Christmas\"}],"
        + "\"films\":{\"807-110\":{\"i\":807,\"fav\":true,\"rate\":7,\"lists\":[\"l1\"]}}}";

    /// <summary>The name today's export gets, with the test clock's own date spelled into it.</summary>
    private const string TodaysFile = "aarons-library-2026-11-04.json";

    private FakePreferenceFile Files => Services.GetRequiredService<FakePreferenceFile>();

    /// <remarks>
    /// <b>The description says the one thing about pressing this button that a reader cannot see.</b> What
    /// the file will be called is how he finds it afterwards, and it is not visible in a button that says
    /// "Save a copy". The note is a real paragraph as well as the button's description, because a sentence
    /// only a screen reader hears is a fact a sighted reader is denied.
    /// <para>
    /// Where the data lives is NOT said here any more -- the page says it once, at the top, and this
    /// note says only what is particular to pressing this button: what the file will be called.
    /// </para>
    /// </remarks>
    [Fact]
    public void TheSaveButtonsDescriptionNamesTheFile()
    {
        var (cut, _) = At();

        Assert.Equal("export-note", cut.Find("button.export-go").GetAttribute("aria-describedby"));

        var note = cut.Find("#export-note").TextContent.Trim();

        Assert.Equal(Lists.ExportNoteFor(TodaysFile), note);
        Assert.Contains(TodaysFile, note, StringComparison.Ordinal);
    }

    /// <remarks>
    /// The bytes are the STORE's own export and not a copy assembled by the page, which is what makes the
    /// file importable by the same store on another device; the name carries the date, so two of them sit
    /// in one folder without either being guessed at. The seeded star, score and membership are in the
    /// file, which is the whole of what an export is for.
    /// </remarks>
    [Fact]
    public async Task SavingACopyHandsTheBrowserTodaysNameAndEverythingTheStoreHolds()
    {
        var (cut, _) = At(SomethingToSave);

        await cut.Find("button.export-go").ClickAsync();

        var (name, json) = Assert.Single(Files.Saved);

        Assert.Equal(TodaysFile, name);
        Assert.Equal(Store.Export(), json);
        Assert.Contains("Christmas", json, StringComparison.Ordinal);
        Assert.Contains("\"rate\":7", json, StringComparison.Ordinal);
    }

    /// <remarks>
    /// <b>A blocked download is silent</b>, which is why this one outcome is announced at all: a saved file
    /// is reported by the browser's own download UI, outside this page and in a place a screen reader
    /// already speaks, so success says nothing here. A refusal has nothing else to say it.
    /// </remarks>
    [Fact]
    public async Task ABrowserThatBlocksTheDownloadSaysSoOnScreenAndOutLoud()
    {
        var (cut, clock) = At();
        Files.Refuse = true;

        await cut.Find("button.export-go").ClickAsync();
        clock.Advance(Announcer.SettleDelay);

        Assert.Single(cut.FindAll("main p"), p => p.TextContent.Trim() == Lists.CouldNotSaveTheFile);
        Assert.Equal(Lists.CouldNotSaveTheFile, cut.Find("#alert-region").TextContent);
    }

    // ============================================================ reading a copy back

    /// <remarks>
    /// SC 3.3.2 Labels or Instructions, Level A. Reading a file back is the one thing on this page that
    /// takes two presses in order, and "Check this file" does not say that by itself -- so the instruction
    /// is owed, and this is the test that owes it. It exists because the sentence had NO test at all while
    /// every other string on the page had one, which is how a sentence gets trimmed away by accident.
    /// Comparing the rendered paragraph with the constant alone was not enough, because it is the constant
    /// compared with itself and passes for any sentence; the literal clauses below are what can go red.
    /// </remarks>
    [Fact]
    public void TheImportSaysItTakesTwoStepsBeforeAnythingChanges()
    {
        var (cut, _) = At();

        var section = cut.FindAll(".page-section").Last();

        Assert.Contains(Lists.ImportHow, section.QuerySelectorAll("p").Select(p => p.TextContent.Trim()));
        Assert.Contains("check it", Lists.ImportHow, StringComparison.OrdinalIgnoreCase);
        Assert.Contains(
            "Nothing changes until you press one of the two buttons",
            Lists.ImportHow,
            StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>A file with two films, one series, one list and one membership in it.</summary>
    private const string AFileToRead =
        "{\"v\":1,\"lists\":[{\"id\":\"f1\",\"name\":\"Imported\"}],"
        + "\"films\":{\"807-110\":{\"i\":807,\"fav\":true,\"rate\":9,\"lists\":[\"f1\"]},"
        + "\"601-88\":{\"i\":601,\"rate\":3}},"
        + "\"series\":{\"the-bureau\":{\"i\":2309,\"fav\":true}}}";

    /// <summary>Chooses a file, which on this page is deliberately not the same as reading one.</summary>
    private static void Choose(
        IRenderedComponent<MovieLibrary.Web.App> cut, string text, string name = "library.json") =>
        cut.FindComponent<InputFile>().UploadFiles(InputFileContent.CreateFromText(text, name));

    private static Task CheckAsync(IRenderedComponent<MovieLibrary.Web.App> cut) =>
        cut.Find("button.import-check").ClickAsync();

    /// <summary>The two answers, by their accessible names, or nothing where they are not offered.</summary>
    private static IReadOnlyList<string> Answers(IRenderedComponent<MovieLibrary.Web.App> cut) =>
        [.. cut.FindAll(".import-answers button").Select(b => b.TextContent.Trim())];

    private static string Outcome(IRenderedComponent<MovieLibrary.Web.App> cut) =>
        cut.Find("#import-state").TextContent.Trim();

    /// <remarks>
    /// <b>The outcome is ONE element that is always there</b>, which is what makes it something focus can
    /// be moved to: a paragraph that only existed after the press would not be there for the move, and
    /// replacing the node would destroy the node a screen reader's cursor may be sitting in. It carries no
    /// live-region attribute of any kind -- the layout owns the one speaking channel, and a region here
    /// would read the same sentence twice.
    /// </remarks>
    [Fact]
    public void TheOutcomeIsOneStableParagraphFocusCanReachAndNotALiveRegion()
    {
        var (cut, _) = At();
        var state = cut.Find("#import-state");

        Assert.Equal("P", state.TagName);
        Assert.Equal("-1", state.GetAttribute("tabindex"));
        Assert.Equal(string.Empty, state.TextContent.Trim());
        Assert.Null(state.GetAttribute("aria-live"));
        Assert.Null(state.GetAttribute("role"));
    }

    /// <remarks>
    /// <b>The one other visible label on this page, and the id has to actually land on the input.</b>
    /// <c>InputFile</c> is a component, so the <c>id</c> written in the markup reaches the real
    /// <c>&lt;input&gt;</c> only through its attribute splat -- and a label whose <c>for</c> names nothing
    /// is a control with no accessible name at all (SC 4.1.2, SC 3.3.2). The house pattern everywhere else
    /// is a WRAPPING label with no id: a file input is the exception, because the browser draws it with a
    /// button and text of its own, which a wrapping label would read as part of.
    /// </remarks>
    [Fact]
    public void TheFileInputCarriesTheIdItsVisibleLabelNames()
    {
        var (cut, _) = At();

        var label = cut.Find("main label[for=\"import-file\"]");
        var input = cut.Find("main #import-file");

        Assert.Equal("Choose the file you saved", label.TextContent.Trim());
        Assert.Equal("INPUT", input.TagName);
        Assert.Equal("file", input.GetAttribute("type"));
    }

    /// <remarks>
    /// Choosing a file is INERT, and that is the design rather than an omission: reading on change would
    /// make picking a file an action with an outcome, which is the single-step import this page does not
    /// have. Nothing is said, nothing is counted and neither button exists yet.
    /// </remarks>
    [Fact]
    public void ChoosingAFileReadsNothingAndChangesNothing()
    {
        var (cut, _) = At(SomethingToSave);

        Choose(cut, AFileToRead);

        Assert.Equal(string.Empty, Outcome(cut));
        Assert.Empty(Answers(cut));
        Assert.Equal(0, Storage.Writes);
        Assert.Equal(SomethingToSave, Storage.Json);
    }

    /// <remarks>
    /// The sentence says what to do rather than what went wrong, because nothing has: the reader pressed
    /// the second step first (SC 3.3.3 Error Suggestion).
    /// </remarks>
    [Fact]
    public async Task CheckingWithNoFileChosenSaysWhichStepIsMissing()
    {
        var (cut, _) = At();

        await CheckAsync(cut);

        Assert.Equal(Lists.ChooseAFileFirst, Outcome(cut));
        Assert.Empty(Answers(cut));
    }

    /// <remarks>
    /// <b>This is the step the whole two-step import exists for.</b> Both modes are decisions the owner
    /// cannot take back, and neither can be taken sensibly without knowing what is in the file he picked:
    /// the empty export from the device he never uses looks exactly like the full one until something
    /// counts it (SC 3.3.4 Error Prevention). So the counts come first and the buttons only exist after
    /// them -- and the counts are the FILE's own, which is what the sentence's "holds" claims.
    /// </remarks>
    [Fact]
    public async Task CheckingAFileSaysWhatIsInItAndOnlyThenOffersTheTwoButtons()
    {
        var (cut, _) = At(SomethingToSave);

        Choose(cut, AFileToRead);
        await CheckAsync(cut);

        Assert.Equal("This file holds 2 movies, 1 series, 0 episodes, 0 games and 1 list. Press one of the two buttons "
            + "below, or choose a different file.", Outcome(cut));

        Assert.Equal(
            ["Add these to what is on this device", "Replace the favorites, scores and lists on this device with this file"],
            Answers(cut));

        // Counted, not imported: the device still holds exactly what it held.
        Assert.Equal(0, Storage.Writes);
        Assert.Equal(SomethingToSave, Storage.Json);
    }

    /// <remarks>
    /// Scores this build will not keep are named BEFORE the import rather than after it, because they are
    /// dropped whichever button he presses and finding out afterwards is finding out too late. Said in the
    /// singular for one, because "1 scores are" is wrong twice over.
    /// </remarks>
    [Fact]
    public async Task AFileWithAScoreOffTheScaleSaysItWillBeLeftOut()
    {
        var (cut, _) = At();

        // STARRED as well as badly scored, so the entry survives the sanitise and is counted. With the
        // score as its only content the store prunes the entry altogether -- the file would then hold
        // nothing at all, which is a true sentence about a different file.
        Choose(cut, "{\"v\":1,\"films\":{\"807-110\":{\"i\":807,\"fav\":true,\"rate\":11}}}");
        await CheckAsync(cut);

        Assert.Equal("This file holds 1 movie, 0 series, 0 episodes, 0 games and 0 lists. 1 score in it is not on the 0 to 10 "
            + "scale and will be left out. Press one of the two buttons below, or choose a different file.",
            Outcome(cut));
    }

    /// <remarks>
    /// The three refusals are three different sentences on purpose: a file from another program, a file
    /// from a newer build and a file too big to be an export of this site are three different things for
    /// the reader to do next, and only the middle one means he needs this site updated before the file is
    /// any use to him (SC 3.3.1 Error Identification). Each one says that nothing changed, because the
    /// absence of a change is not something a reader can see.
    /// </remarks>
    [Theory]
    [InlineData("this is not json at all")]
    [InlineData("{\"films\":[]}")]
    public async Task AFileThisPageDidNotWriteIsRefusedAndNothingChanges(string text)
    {
        var (cut, _) = At(SomethingToSave);

        Choose(cut, text, "holiday-photo.json");
        await CheckAsync(cut);

        Assert.Equal(Lists.NotOurFile, Outcome(cut));
        Assert.Empty(Answers(cut));
        Assert.Equal(SomethingToSave, Storage.Json);
    }

    [Fact]
    public async Task AFileFromANewerVersionOfTheSiteIsRefusedAndSaysWhy()
    {
        var (cut, _) = At(SomethingToSave);

        Choose(cut, "{\"v\":99,\"films\":{\"807-110\":{\"i\":807,\"fav\":true}}}");
        await CheckAsync(cut);

        Assert.Equal(Lists.NewerVersion, Outcome(cut));
        Assert.Empty(Answers(cut));
        Assert.Equal(SomethingToSave, Storage.Json);
    }

    /// <remarks>
    /// The cap is <c>OpenReadStream</c>'s, and it is here so that a reader who picks a video rather than
    /// his export is told that nothing was read instead of watching the tab die pulling it into memory.
    /// The sentence names the size, because "too big" without a number is not something he can act on.
    /// </remarks>
    [Fact]
    public async Task AFileBiggerThanThisPageCouldHaveWrittenIsNotRead()
    {
        var (cut, _) = At(SomethingToSave);

        Choose(cut, new string('x', (int)Lists.MaxImportBytes + 1), "a-video.json");
        await CheckAsync(cut);

        Assert.Equal(Lists.TooBig, Outcome(cut));
        Assert.Contains("2 MB", Outcome(cut), StringComparison.Ordinal);
        Assert.Empty(Answers(cut));
        Assert.Equal(SomethingToSave, Storage.Json);
    }

    /// <summary>Presses one of the two answers by its own accessible name.</summary>
    private static Task AnswerAsync(IRenderedComponent<MovieLibrary.Web.App> cut, bool replace) =>
        cut.FindAll(".import-answers button")[replace ? 1 : 0].ClickAsync();

    /// <remarks>
    /// <b>Adding keeps both sides</b>, which is what the button's own name promises: the score that was
    /// here survives, the file's star arrives, and the list the file carried is made. The sentence says
    /// what the file brought rather than a predicted total, because what a merge adds depends on what was
    /// already here and a reported delta that then differed would be worse than no sentence at all.
    /// </remarks>
    [Fact]
    public async Task AddingPutsTheFilesTitlesBesideWhatIsAlreadyHere()
    {
        var (cut, _) = At(SomethingToSave);

        Choose(cut, AFileToRead);
        await CheckAsync(cut);
        await AnswerAsync(cut, replace: false);

        Assert.Equal("Done. The file's 2 movies, 1 series, 0 episodes and 0 games are now on this device, with 1 new list.",
            Outcome(cut));

        // Both lists, and the film is in both of them: the one that was here and the one that arrived.
        Assert.Equal(["Christmas", "Imported"], Store.Lists.Select(l => l.Name));
        Assert.Equal(1, Storage.Writes);
        Assert.Contains("\"601-88\"", Storage.Json!, StringComparison.Ordinal);
    }

    /// <remarks>
    /// Replacing is the destructive mode and the sentence says so in its last three words: a reader who
    /// pressed the wrong one of the two buttons finds out from the outcome rather than from a list that is
    /// quietly shorter. The list that was here is gone with everything else.
    /// </remarks>
    [Fact]
    public async Task ReplacingPutsTheFileInPlaceOfEverythingThatWasHere()
    {
        var (cut, _) = At(SomethingToSave);

        Choose(cut, AFileToRead);
        await CheckAsync(cut);
        await AnswerAsync(cut, replace: true);

        Assert.Equal("Done. This device now holds 2 movies, 1 series, 0 episodes, 0 games and 1 list, and no other favorites, scores or lists.",
            Outcome(cut));

        Assert.Equal(["Imported"], Store.Lists.Select(l => l.Name));
        Assert.DoesNotContain("Christmas", Storage.Json!, StringComparison.Ordinal);
    }

    /// <remarks>
    /// The buttons go with the file they were offered for. A second press would import the same file on
    /// top of itself -- harmless for Replace, and for Add a second union reported as though titles had
    /// arrived that arrived a moment ago -- and the outcome paragraph is what stays on screen, so there is
    /// still a sentence saying what happened.
    /// </remarks>
    [Fact]
    public async Task TheTwoButtonsGoAwayOnceTheFileHasBeenRead()
    {
        var (cut, _) = At();

        Choose(cut, AFileToRead);
        await CheckAsync(cut);
        await AnswerAsync(cut, replace: false);

        Assert.Empty(Answers(cut));
        Assert.StartsWith("Done.", Outcome(cut), StringComparison.Ordinal);
    }

    /// <remarks>
    /// <b>The file stays chosen, because the browser's own input still shows its name.</b> Forgetting it
    /// would mean a reader who presses Check again is told no file is chosen while looking at the one he
    /// picked. Counting it again is the honest answer and costs nothing: importing the same file twice
    /// changes nothing the second time, which <c>PreferenceStoreTests</c> pins on the store.
    /// </remarks>
    [Fact]
    public async Task TheFileStaysChosenAfterAnImportSoCheckingAgainCountsItAgain()
    {
        var (cut, _) = At();

        Choose(cut, AFileToRead);
        await CheckAsync(cut);
        await AnswerAsync(cut, replace: false);
        await CheckAsync(cut);

        Assert.StartsWith("This file holds 2 movies", Outcome(cut), StringComparison.Ordinal);
        Assert.Equal(2, Answers(cut).Count);
    }

    /// <remarks>
    /// Choosing a second file drops the first one's count AND its buttons. Keeping either beside a new
    /// file is how a reader imports one file on the strength of what a different file held.
    /// </remarks>
    [Fact]
    public async Task ChoosingAnotherFileDropsWhatTheLastCheckSaid()
    {
        var (cut, _) = At();

        Choose(cut, AFileToRead);
        await CheckAsync(cut);
        Choose(cut, "{\"v\":1,\"films\":{}}", "another.json");

        Assert.Equal(string.Empty, Outcome(cut));
        Assert.Empty(Answers(cut));
    }

    /// <remarks>
    /// <b>An import is the one edit on this site where a refused write could lose everything</b>: the
    /// document is rewritten wholesale, so a build that kept the file in memory after the browser refused
    /// it would be holding the file while the browser held his library -- and the next successful write
    /// would persist that swap. The store rolls back to the bytes the browser has, and what the page does
    /// is say so, once, in the sentence every refusal on this site uses.
    /// </remarks>
    [Fact]
    public async Task AnImportTheBrowserRefusesToSaveLeavesTheLibraryAsItWas()
    {
        var (cut, clock) = At(SomethingToSave);

        Choose(cut, AFileToRead);
        await CheckAsync(cut);
        Storage.Refuse = true;
        await AnswerAsync(cut, replace: true);
        clock.Advance(Announcer.SettleDelay);

        Assert.Equal(FavoriteButton.CouldNotSave, cut.Find("#alert-region").TextContent);
        Assert.Equal(SomethingToSave, Storage.Json);
        Assert.Equal(["Christmas"], Store.Lists.Select(l => l.Name));
    }

    // ============================================================ the count matches what the reader can open

    /// <summary>
    /// One list with three titles stored: a published film, a published series, and a film whose key no
    /// published file carries. The row can open two of them; the delete takes all three.
    /// </summary>
    private const string ThreeStoredTwoPublished =
        "{\"v\":1,\"lists\":[{\"id\":\"l1\",\"name\":\"Christmas\"}],"
        + "\"films\":{\"807-110\":{\"i\":807,\"lists\":[\"l1\"]},\"gone-9\":{\"i\":9,\"lists\":[\"l1\"]}},"
        + "\"series\":{\"the-bureau\":{\"i\":60000,\"lists\":[\"l1\"]}}}";

    private IRenderedComponent<MovieLibrary.Web.App> AtWithCatalog(
        string document,
        Func<Task<HttpResponseMessage>>? movies = null,
        Func<Task<HttpResponseMessage>>? shows = null)
    {
        var (_, stub) = this.AddAnnouncerAndCatalog(movies ?? AnnouncerTestExtensions.Responder(CatalogOutcome.Ready));
        if (shows is not null) stub.Serves(StubCatalog.Shows, shows);

        Storage.Json = document;

        return this.RenderAppAt("/lists");
    }

    private static string RowSize(IRenderedComponent<MovieLibrary.Web.App> cut) =>
        cut.Find("ul.list-rows span.list-size").TextContent.Trim();

    /// <remarks>
    /// While either file is still coming the span reads a clause and no number, then the published count
    /// replaces it. The span is the SAME NODE with the same id, and the name box's description names it
    /// before and after: a conditional token would be a dangling reference. That the node itself is never
    /// swapped is true by construction (the markup has one span and only its text varies) and is not
    /// assertable through bUnit, which hands out a new wrapper on every lookup.
    /// </remarks>
    [Fact]
    public async Task TheRowReadsAClauseUntilBothFilesAreInAndThenThePublishedCount()
    {
        var gate = new StubCatalog.Gate();
        var cut = AtWithCatalog(
            ThreeStoredTwoPublished,
            gate.Holding(AnnouncerTestExtensions.Responder(CatalogOutcome.Ready)));

        var span = cut.Find("ul.list-rows span.list-size");
        var describedBefore = cut.Find("ul.list-rows input").GetAttribute("aria-describedby");

        Assert.Equal(Lists.Counting, span.TextContent.Trim());
        Assert.Equal("row-size-l1", span.Id);
        Assert.Equal("row-size-l1", describedBefore);
        Assert.DoesNotContain("\u2026", span.TextContent, StringComparison.Ordinal);
        Assert.DoesNotContain("...", span.TextContent, StringComparison.Ordinal);

        gate.Open();
        cut.WaitForAssertion(() => Assert.Equal("2 titles", RowSize(cut)));

        // Node identity is not assertable here (bUnit hands out a new wrapper per Find); what is: one span,
        // the same tag and class, in the same place, and the id and description above unchanged.
        Assert.Single(cut.FindAll("ul.list-rows span.list-size"));
        Assert.Equal("SPAN", cut.Find("ul.list-rows span.list-size").TagName);
        Assert.Equal("row-size-l1", cut.Find("ul.list-rows span.list-size").Id);
        Assert.Equal(describedBefore, cut.Find("ul.list-rows input").GetAttribute("aria-describedby"));
        Assert.Empty(cut.Find("#status-announcer").TextContent);
        Assert.Empty(cut.Find("#alert-region").TextContent);
    }

    /// <remarks>
    /// The two numbers in ONE render: the row says 2 and the confirmation says 3, and the confirmation says
    /// why in the one clause it can truthfully say.
    /// </remarks>
    [Fact]
    public async Task TheRowCountsWhatCanBeOpenedAndTheConfirmationCountsEverythingThatGoes()
    {
        var cut = AtWithCatalog(ThreeStoredTwoPublished);

        Assert.Equal("2 titles", RowSize(cut));

        await cut.FindAll("ul.list-rows button")[1].ClickAsync();

        Assert.Equal(
            "Delete Christmas? 3 titles come out of it, 1 of them not in the library at the moment, "
            + "and this cannot be undone.",
            cut.Find("p.list-confirm").TextContent.Trim());
    }

    /// <summary>
    /// A file with two episode scores in it, and nothing else but a list. Every other pinned import sentence
    /// has a zero where the episodes go, so a build that hard-codes "0 episodes" passes all of them.
    /// </summary>
    private const string AFileOfTwoEpisodes =
        "{\"v\":1,\"lists\":[{\"id\":\"f1\",\"name\":\"Imported\"}],"
        + "\"episodes\":{\"the-bureau|s3e7\":{\"i\":2309,\"rate\":8},"
        + "\"the-bureau|s1e1\":{\"i\":2310,\"fav\":true}}}";

    [Fact]
    public async Task TheImportSentencesCountTheEpisodesInTheFileAndNotJustZero()
    {
        var (cut, _) = At();

        Choose(cut, AFileOfTwoEpisodes);
        await CheckAsync(cut);

        Assert.Equal("This file holds 0 movies, 0 series, 2 episodes, 0 games and 1 list. Press one of the two "
            + "buttons below, or choose a different file.", Outcome(cut));

        await AnswerAsync(cut, replace: false);

        Assert.Equal("Done. The file's 0 movies, 0 series, 2 episodes and 0 games are now on this device, with "
            + "1 new list.", Outcome(cut));
    }

    [Fact]
    public async Task AListHoldingOnlyAnEpisodeOfAPublishedSeriesReadsOneTitleAndDeletesWithNoCaveat()
    {
        var cut = AtWithCatalog(
            "{\"v\":1,\"lists\":[{\"id\":\"l1\",\"name\":\"Christmas\"}],"
            + "\"episodes\":{\"the-bureau|s3e7\":{\"i\":2309,\"lists\":[\"l1\"]}}}");

        Assert.Equal("1 title", RowSize(cut));

        await cut.FindAll("ul.list-rows button")[1].ClickAsync();

        Assert.Equal(Lists.ConfirmFor("Christmas", 1), cut.Find("p.list-confirm").TextContent.Trim());
        Assert.DoesNotContain("not in the library", cut.Find("p.list-confirm").TextContent,
            StringComparison.Ordinal);
    }

    [Fact]
    public async Task WhenTheTwoCountsAgreeTheConfirmationIsExactlyAsItWas()
    {
        var cut = AtWithCatalog(ListWithTwoTitles);

        Assert.Equal("2 titles", RowSize(cut));

        await cut.FindAll("ul.list-rows button")[1].ClickAsync();

        Assert.Equal(Lists.ConfirmFor("Christmas", 2), cut.Find("p.list-confirm").TextContent.Trim());
        Assert.DoesNotContain("library", cut.Find("p.list-confirm").TextContent, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(1, 1, "Delete Christmas? One title comes out of it, which is not in the library at the moment, and this cannot be undone.")]
    [InlineData(5, 2, "Delete Christmas? 5 titles come out of it, 2 of them not in the library at the moment, and this cannot be undone.")]
    [InlineData(5, 0, "Delete Christmas? 5 titles come out of it, and this cannot be undone.")]
    public void TheConfirmationNamesTheDifferenceOnlyWhenThereIsOne(int titles, int missing, string expected) =>
        Assert.Equal(expected, Lists.ConfirmFor("Christmas", titles, missing));

    /// <remarks>
    /// The library could not be loaded: the sentence is in the state container beside where the lists live,
    /// the row shows the stored count (so no clause is needed in the confirmation), and nothing is spoken.
    /// Either file failing is the failed state, because a published subset is not a usable count.
    /// </remarks>
    [Theory]
    [InlineData(CatalogOutcome.Failed, CatalogOutcome.Ready)]
    [InlineData(CatalogOutcome.Ready, CatalogOutcome.Failed)]
    public async Task IfEitherFileFailsTheRowShowsTheStoredCountAndThePageSaysSo(
        CatalogOutcome movies, CatalogOutcome shows)
    {
        var cut = AtWithCatalog(
            ThreeStoredTwoPublished,
            AnnouncerTestExtensions.Responder(movies),
            AnnouncerTestExtensions.ShowsResponder(shows));

        Assert.Equal("3 titles", RowSize(cut));
        Assert.Contains(
            Lists.LibraryUnavailable,
            cut.FindAll(".lists-state p").Select(p => p.TextContent.Trim()));
        Assert.Equal(Lists.WhereItLives, cut.Find(".lists-state p").TextContent.Trim());
        Assert.Empty(cut.FindAll("button.try-again"));
        Assert.Empty(cut.Find("#status-announcer").TextContent);
        Assert.Empty(cut.Find("#alert-region").TextContent);

        await cut.FindAll("ul.list-rows button")[1].ClickAsync();

        Assert.Equal(Lists.ConfirmFor("Christmas", 3), cut.Find("p.list-confirm").TextContent.Trim());
    }

    [Fact]
    public void TheSentenceIsAbsentWhenTheLibraryLoaded()
    {
        var cut = AtWithCatalog(ThreeStoredTwoPublished);

        Assert.DoesNotContain(Lists.LibraryUnavailable, cut.Find(".lists-state").TextContent, StringComparison.Ordinal);
    }

    /// <remarks>
    /// The browser cannot tell a record the owner withheld from a title that left the Sheet, so this page
    /// names neither: its own strings carry no such word and make no claim about why a title is absent.
    /// </remarks>
    [Fact]
    public void NoCopyOnThisPageNamesAReasonATitleIsMissing()
    {
        var word = string.Concat("hid", "den");

        foreach (var text in new[]
        {
            Lists.Counting, Lists.LibraryUnavailable,
            Lists.ConfirmFor("Christmas", 3, 1), Lists.ConfirmFor("Christmas", 1, 1),
        })
        {
            Assert.DoesNotContain(word, text, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("removed", text, StringComparison.OrdinalIgnoreCase);
        }
    }

    // ============================================================ where dismissing the question sends focus

    private const string ThreeLists =
        "{\"v\":1,\"lists\":[{\"id\":\"l1\",\"name\":\"Christmas\"},{\"id\":\"l2\",\"name\":\"Rainy Sunday\"},"
        + "{\"id\":\"l3\",\"name\":\"Rewatch\"}]}";

    /// <summary>The element reference of every element focus was moved to, in order.</summary>
    private List<string> Focused() =>
    [
        .. JSInterop.Invocations.Where(i => i.Identifier == "Blazor._internal.domWrapper.focus")
            .Select(i => ((ElementReference)i.Arguments[0]!).Id),
    ];

    private static string DeleteRef(IRenderedComponent<MovieLibrary.Web.App> cut, int row) =>
        cut.FindAll("ul.list-rows > li")[row].QuerySelector("button:last-of-type")!
            .GetAttribute("blazor:elementreference") ?? string.Empty;

    /// <remarks>
    /// <b>The Delete button is captured once per ROW, and "No, keep it" has to find THIS row's.</b> The
    /// <c>@ref</c> is inside the loop, so a single field would hold whichever row's button was created
    /// last. <b>That was NOT observed to misbehave</b>: the renderer captures a reference only when the
    /// element is created, and dismissing a question creates exactly the dismissed row's button, so the
    /// field happened to agree. This test passes against the single field as well, and says so rather than
    /// claiming otherwise; what it pins is the mechanism that replaced it, which does not depend on that
    /// coincidence. Mutating the aim to another row's id turns it red.
    /// <para>
    /// THREE LISTS AND THE MIDDLE ONE, and never two: with two, the row that was asked is also the first or
    /// the last. bUnit answers <c>FocusAsync</c> with a no-op, so what is asserted is WHICH reference the
    /// page asked the browser to focus; where focus lands is the browser gate's business.
    /// </para>
    /// </remarks>
    [Fact]
    public async Task KeepingItOnAMiddleRowFocusesThatRowsDeleteButtonAndNotTheLastRows()
    {
        var (cut, _) = At(ThreeLists);

        // Read BEFORE the press: a retained element's attribute reads back empty after a re-render in
        // bUnit, and the last row is retained across this one. The middle row's button is NEW afterwards.
        var last = DeleteRef(cut, 2);

        await cut.FindAll("ul.list-rows > li")[1].QuerySelector("button:last-of-type")!.ClickAsync();
        var before = Focused().Count;

        await cut.Find("button:contains('No, keep it - Rainy Sunday')").ClickAsync();

        var middle = DeleteRef(cut, 1);

        Assert.NotEmpty(middle);
        Assert.NotEmpty(last);
        Assert.NotEqual(middle, last);

        var moves = Focused();
        Assert.Equal(before + 1, moves.Count);
        Assert.Equal(middle, moves[^1]);
    }
}
