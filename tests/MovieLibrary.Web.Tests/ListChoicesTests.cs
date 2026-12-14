using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Web;
using Bunit;
using System.Text.RegularExpressions;
using Microsoft.Extensions.DependencyInjection;
using MovieLibrary.Web.Components;
using MovieLibrary.Web.Models;
using MovieLibrary.Web.Services;

namespace MovieLibrary.Web.Tests;

/// <summary>
/// Which of the owner's lists a title is in, and how it gets into one: chips, and a disclosure that adds
/// to a list or makes one.
/// </summary>
/// <remarks>
/// <b>Two shapes were refused and this file is where that stays refused.</b> A
/// <c>&lt;select multiple&gt;</c> is the control the platform makes hardest to use -- a scroll inside a
/// scroll on a touch screen, and Ctrl-click or Ctrl-arrow with a keyboard, where a plain click silently
/// drops every other choice -- and a column of twenty checkboxes is twenty tab stops on every record page
/// whether or not the owner is filing anything.
/// <para>
/// The document is seeded as JSON a previous visit would have written, because that is what the real
/// control reads: a test that called the store's own CreateListAsync would be asserting over a document
/// this build happened to write in the same session, where the risk is a document written months ago.
/// </para>
/// </remarks>
public class ListChoicesTests : BunitContext
{
    private const string Film = "807-110";
    private const int FilmId = 807;
    private const string Series = "the-bureau";

    /// <summary>Two lists, and the film is in the second of them.</summary>
    private const string TwoLists =
        "{\"v\":1,\"lists\":[{\"id\":\"l1\",\"name\":\"Christmas\"},{\"id\":\"l2\",\"name\":\"Rainy Sunday\"}],"
        + "\"films\":{\"807-110\":{\"i\":807,\"lists\":[\"l2\"]}}}";

    /// <summary>Three lists, and the film is in the first and the third.</summary>
    private const string ThreeListsFilmInTwo =
        "{\"v\":1,\"lists\":[{\"id\":\"l1\",\"name\":\"Christmas\"},{\"id\":\"l2\",\"name\":\"Rainy Sunday\"},"
        + "{\"id\":\"l3\",\"name\":\"Rewatch\"}],"
        + "\"films\":{\"807-110\":{\"i\":807,\"lists\":[\"l1\",\"l3\"]}}}";

    /// <summary>Two lists, and the film is in the first only.</summary>
    private const string TwoListsFilmInOne =
        "{\"v\":1,\"lists\":[{\"id\":\"l1\",\"name\":\"Christmas\"},{\"id\":\"l2\",\"name\":\"Rainy Sunday\"}],"
        + "\"films\":{\"807-110\":{\"i\":807,\"lists\":[\"l1\"]}}}";

    /// <summary>Two lists, and the film is in both: the panel has nothing to add it to.</summary>
    private const string TwoListsFilmInBoth =
        "{\"v\":1,\"lists\":[{\"id\":\"l1\",\"name\":\"Christmas\"},{\"id\":\"l2\",\"name\":\"Rainy Sunday\"}],"
        + "\"films\":{\"807-110\":{\"i\":807,\"lists\":[\"l1\",\"l2\"]}}}";

    private readonly FakePreferenceStorage storage;

    public ListChoicesTests()
    {
        this.storage = this.AddPreferences();

        // Every press that removes its own control now moves focus, which is an interop call.
        JSInterop.Mode = JSRuntimeMode.Loose;
    }

    /// <summary>Three lists, and the film is in the first only: two buttons to add it to.</summary>
    private const string ThreeListsFilmInOne =
        "{\"v\":1,\"lists\":[{\"id\":\"l1\",\"name\":\"Christmas\"},{\"id\":\"l2\",\"name\":\"Rainy Sunday\"},"
        + "{\"id\":\"l3\",\"name\":\"Rewatch\"}],"
        + "\"films\":{\"807-110\":{\"i\":807,\"lists\":[\"l1\"]}}}";

    /// <summary>Three lists, and the film is in all of them: a chip with a neighbour on each side.</summary>
    private const string ThreeListsFilmInAll =
        "{\"v\":1,\"lists\":[{\"id\":\"l1\",\"name\":\"Christmas\"},{\"id\":\"l2\",\"name\":\"Rainy Sunday\"},"
        + "{\"id\":\"l3\",\"name\":\"Rewatch\"}],"
        + "\"films\":{\"807-110\":{\"i\":807,\"lists\":[\"l1\",\"l2\",\"l3\"]}}}";

    private const string FocusCall = "Blazor._internal.domWrapper.focus";

    /// <summary>The element reference of every element focus was moved to, in order.</summary>
    private List<string> Focused() =>
    [
        .. JSInterop.Invocations.Where(i => i.Identifier == FocusCall)
            .Select(i => ((ElementReference)i.Arguments[0]!).Id),
    ];

    /// <remarks>
    /// Read BEFORE any press or open: a retained element's attribute reads back empty after a re-render in bUnit,
    /// so the destination is identified by the id it had when it was picked.
    /// </remarks>
    private static string Ref(Bunit.IRenderedComponent<ListChoices> cut, string selector, int at = 0) =>
        cut.FindAll(selector)[at].GetAttribute("blazor:elementreference")!;

    private PreferenceStore Store => Services.GetRequiredService<PreferenceStore>();

    /// <param name="said">Collects what the component hands the page to say politely.</param>
    /// <param name="warned">Collects what it hands the page to say assertively.</param>
    private async Task<IRenderedComponent<ListChoices>> ChoicesAsync(
        string key = Film, TitleKind kind = TitleKind.Film, int tmdbId = FilmId,
        EventCallback refused = default, List<string>? said = null, List<string>? warned = null)
    {
        await Store.LoadAsync();

        return Render<ListChoices>(p => p
            .Add(x => x.Kind, kind)
            .Add(x => x.Key, key)
            .Add(x => x.TmdbId, tmdbId)
            .Add(x => x.Refused, refused)
            .Add(x => x.Said, said is null ? default : EventCallback.Factory.Create<string>(this, said.Add))
            .Add(x => x.Warned, warned is null ? default : EventCallback.Factory.Create<string>(this, warned.Add)));
    }

    private static Task OpenAsync(IRenderedComponent<ListChoices> cut) => cut.Find("button.list-add").ClickAsync();

    private static Task TypeAsync(IRenderedComponent<ListChoices> cut, string text) =>
        cut.Find("input.list-name").InputAsync(new ChangeEventArgs { Value = text });

    // ============================================================ the disclosure

    /// <remarks>
    /// The panel is always in the DOM and hidden while collapsed, so aria-controls can never point at
    /// nothing. MarkupRules exempts a dangling aria-controls only while aria-expanded is false, which
    /// means an expanded control pointing at a missing panel is a failure -- and hidden is also what keeps
    /// the closed panel out of the tab order and out of the accessibility tree.
    /// <para>
    /// <b>What this cannot see is whether `hidden` hides.</b> bUnit renders no CSS. The panel's own
    /// display: flex outranks the browser's [hidden] rule, so something has to close it: the rule in this
    /// component's own stylesheet does, on its own, and
    /// <c>StyleContractTests.TheClosedAddPanelDoesNotRestOnTheGlobalHiddenRule</c> pins it. The global [hidden] { display: none !important } closes it too, redundantly.
    /// </para>
    /// </remarks>
    [Fact]
    public async Task TheAddControlIsADisclosureWhosePanelIsAlwaysPresent()
    {
        storage.Json = ThreeListsFilmInTwo;

        var cut = await ChoicesAsync();
        var add = cut.Find("button.list-add");

        Assert.Equal("false", add.GetAttribute("aria-expanded"));
        Assert.Equal("list-add-panel", add.GetAttribute("aria-controls"));
        Assert.Equal(ListChoices.AddControlName, add.TextContent.Trim());
        Assert.True(cut.Find("#list-add-panel").HasAttribute("hidden"));

        await add.ClickAsync();

        Assert.Equal("true", cut.Find("button.list-add").GetAttribute("aria-expanded"));
        Assert.False(cut.Find("#list-add-panel").HasAttribute("hidden"));
        Assert.Equal(ListChoices.AddControlName, cut.Find("button.list-add").TextContent.Trim());
    }

    /// <remarks>
    /// The name says a list can be MADE here too: with no lists, or with every list already filed, the
    /// panel holds only the text box, and "Add to a list" alone would promise buttons that are not there.
    /// It does not change with the state -- aria-expanded says which -- and it carries no aria-label or
    /// title that could drift from the visually hidden text.
    /// </remarks>
    [Fact]
    public async Task TheDisclosureNameSaysAListCanBeMadeAndIsTheSameOpenOrClosed()
    {
        storage.Json = TwoListsFilmInBoth;

        var cut = await ChoicesAsync();
        var closed = cut.Find("button.list-add").TextContent.Trim();

        Assert.Contains("make", closed, StringComparison.OrdinalIgnoreCase);
        Assert.Null(cut.Find("button.list-add").GetAttribute("aria-label"));
        Assert.Null(cut.Find("button.list-add").GetAttribute("title"));

        await OpenAsync(cut);

        Assert.Equal(closed, cut.Find("button.list-add").TextContent.Trim());
    }

    /// <remarks>
    /// The panel is a NAMED group, so a reader arriving in it hears what it is for before the first button.
    /// role="group" is not a live region, so the house rule against them is untouched -- and it is
    /// asserted here as well, because a panel that gained one would speak on every render. The same test
    /// holds the other half: the panel is a list of buttons, never a select or a radio group.
    /// </remarks>
    [Fact]
    public async Task ThePanelIsANamedGroupWithNoLiveRegionAndNoSelectOrRadio()
    {
        storage.Json = ThreeListsFilmInTwo;

        var cut = await ChoicesAsync();
        var panel = cut.Find("#list-add-panel");

        Assert.Equal("group", panel.GetAttribute("role"));
        Assert.Equal(ListChoices.AddPanelName, panel.GetAttribute("aria-label"));
        Assert.Empty(cut.FindAll("[aria-live], [role=alert], [role=status], [role=log]"));

        // Never a multi-select and never a radio group: the shapes refused in this class's remarks.
        Assert.Empty(cut.FindAll("select"));
        Assert.Empty(cut.FindAll("input[type=radio]"));
    }

    /// <remarks>
    /// The panel offers the lists this title is NOT in: an "Add to Christmas" for a list it is already in
    /// is a press with no effect, and the chip above already says it is in it. Each button's visible text
    /// IS its accessible name, which is what SC 2.5.3 asks.
    /// </remarks>
    [Fact]
    public async Task ThePanelOffersOnlyTheListsThisTitleIsNotIn()
    {
        storage.Json = ThreeListsFilmInTwo;

        var cut = await ChoicesAsync();
        await OpenAsync(cut);

        Assert.Equal(
            ["Add to Rainy Sunday"],
            cut.FindAll("button.list-add-to").Select(b => b.TextContent.Trim()));
    }

    /// <remarks>
    /// Adding files the title under that list, draws the chip, and hands the page one sentence. The
    /// pressed button is gone afterwards -- the list is no longer one this title is missing from. The
    /// panel STAYS OPEN, so several lists can be added in a row.
    /// </remarks>
    [Fact]
    public async Task AddingFilesTheTitleDrawsTheChipAndSaysSoAndLeavesThePanelOpen()
    {
        storage.Json = ThreeListsFilmInTwo;

        var said = new List<string>();
        var cut = await ChoicesAsync(said: said);
        var before = storage.Writes;

        await OpenAsync(cut);
        await cut.Find("button.list-add-to").ClickAsync();

        Assert.Equal(before + 1, storage.Writes);
        Assert.Equal(["Christmas", "Rainy Sunday", "Rewatch"],
            cut.FindAll("span.list-chip-name").Select(s => s.TextContent.Trim()));
        Assert.Equal(["Added to Rainy Sunday."], said);
        Assert.Empty(cut.FindAll("button.list-add-to"));
        Assert.Equal("true", cut.Find("button.list-add").GetAttribute("aria-expanded"));
        Assert.False(cut.Find("#list-add-panel").HasAttribute("hidden"));
        Assert.True(Store.IsInList(TitleKind.Film, Film, "l2"));
    }

    /// <remarks>
    /// <b>The headline affordance: the panel stays open so several lists can be added in a row.</b> Two
    /// different add buttons are pressed in sequence, the second being the button that was SECOND when the
    /// first was pressed. Each press files under the list it names, writes once and speaks once, and the
    /// panel is still open and now offers nothing. It is also the nearest a bUnit test gets to the
    /// position-diffing defect the key guards, which the source test below holds.
    /// </remarks>
    [Fact]
    public async Task SeveralListsCanBeAddedInARowFromTheOpenPanel()
    {
        storage.Json = "{\"v\":1,\"lists\":[{\"id\":\"l1\",\"name\":\"Christmas\"},{\"id\":\"l2\",\"name\":\"Rainy Sunday\"}],\"films\":{}}";

        var said = new List<string>();
        var cut = await ChoicesAsync(said: said);
        var before = storage.Writes;

        await OpenAsync(cut);
        Assert.Equal(["Add to Christmas", "Add to Rainy Sunday"], cut.FindAll("button.list-add-to").Select(b => b.TextContent.Trim()));

        await cut.Find("button.list-add-to").ClickAsync();

        Assert.Equal(["Add to Rainy Sunday"], cut.FindAll("button.list-add-to").Select(b => b.TextContent.Trim()));

        await cut.Find("button.list-add-to").ClickAsync();

        Assert.Equal(["Added to Christmas.", "Added to Rainy Sunday."], said);
        Assert.Equal(before + 2, storage.Writes);
        Assert.Equal(["Christmas", "Rainy Sunday"], cut.FindAll("span.list-chip-name").Select(s => s.TextContent.Trim()));
        Assert.Empty(cut.FindAll("button.list-add-to"));
        Assert.Equal("true", cut.Find("button.list-add").GetAttribute("aria-expanded"));
        Assert.True(Store.IsInList(TitleKind.Film, Film, "l1"));
        Assert.True(Store.IsInList(TitleKind.Film, Film, "l2"));
    }

    /// <remarks>
    /// <b>The key is read off the source, because no rendered assertion can see it</b> -- bUnit rebuilds
    /// its DOM from markup on every render, so the final DOM is the same keyed or not. Unkeyed, pressing
    /// "Add to A" with A and B showing patches the focused first button into "Add to B" and deletes the
    /// last, so focus sits on a button that silently changed meaning and the next Enter adds a list the
    /// reader never chose. Keyed by the list's id, never its name.
    /// </remarks>
    [Fact]
    public void TheAddButtonsAreKeyedByTheListId()
    {
        var text = WebRoot.Read("Components", "ListChoices.razor");

        // The whole tag, whatever order its attributes are in: [^>] cannot be used, because the tag holds
        // the => of its own handler.
        var tag = Regex.Match(
            text, @"<button\b(?:(?!</button>).)*?class=""list-add-to""(?:(?!</button>).)*</button>", RegexOptions.Singleline);

        Assert.True(tag.Success, "No add button was found.");
        Assert.Contains(@"@key=""id""", tag.Value);
    }

    /// <remarks>
    /// A browser that refuses the write puts the add back: the chip is drawn before the write, so it has to
    /// be taken away, the button has to come back, and the page is told through Refused and handed NO
    /// sentence -- "Added to Rainy Sunday." after a refusal would be a lie.
    /// </remarks>
    [Fact]
    public async Task ARefusedAddPutsTheButtonBackTellsThePageAndSaysNothing()
    {
        storage.Json = ThreeListsFilmInTwo;

        var told = 0;
        var said = new List<string>();
        var cut = await ChoicesAsync(refused: EventCallback.Factory.Create(this, () => told++), said: said);

        await OpenAsync(cut);
        storage.Refuse = true;
        await cut.Find("button.list-add-to").ClickAsync();

        Assert.Equal(1, told);
        Assert.Empty(said);
        Assert.Equal(["Christmas", "Rewatch"], cut.FindAll("span.list-chip-name").Select(s => s.TextContent.Trim()));
        Assert.Equal(["Add to Rainy Sunday"], cut.FindAll("button.list-add-to").Select(b => b.TextContent.Trim()));
    }

    // ============================================================ making a list from here

    /// <remarks>
    /// Making a list from a record page is the whole point of the text box: the owner who wants a list for
    /// the thing in front of him should not have to go to another page and come back. One sentence for the
    /// two facts, because the page status channel keeps only the latest.
    /// </remarks>
    [Fact]
    public async Task MakingAListFromHereFilesTheTitleInItAndSaysBothInOneSentence()
    {
        storage.Json = TwoLists;

        var said = new List<string>();
        var cut = await ChoicesAsync(said: said);

        await OpenAsync(cut);
        await TypeAsync(cut, "Noir");
        await cut.Find("button.list-make-add").ClickAsync();

        Assert.Equal("Noir", Store.Lists[^1].Name);
        Assert.True(Store.IsInList(TitleKind.Film, Film, Store.Lists[^1].Id));
        Assert.Contains("Noir", cut.FindAll("span.list-chip-name").Select(s => s.TextContent.Trim()));
        Assert.Equal([ListChoices.MadeAndAdded("Noir")], said);
        Assert.Equal(string.Empty, cut.Find("input.list-name").GetAttribute("value"));
        Assert.False(cut.Find("#list-add-panel").HasAttribute("hidden"));
    }

    /// <remarks>
    /// The make button says what is made and what is filed in it: "Make this list and add" had no referent
    /// for either. The name box has a VISIBLE label (SC 3.3.2), as the lists page box does.
    /// </remarks>
    [Fact]
    public async Task TheMakeButtonNamesWhatItMakesAndTheBoxHasAVisibleLabel()
    {
        storage.Json = TwoLists;

        var cut = await ChoicesAsync();

        Assert.Equal("Make list and add this title", cut.Find("button.list-make-add").TextContent.Trim());

        var label = cut.Find("label.list-name-label");

        Assert.NotNull(label.QuerySelector("input.list-name"));
        Assert.Equal("Name for a new list", label.QuerySelector("span")!.TextContent.Trim());
        Assert.Null(label.QuerySelector("span")!.GetAttribute("class"));
    }

    /// <remarks>
    /// A blank name and a name already used are the STORE rules, answered the same way whoever asks, and
    /// said in text beside the box (SC 3.3.1, SC 3.3.3) as well as handed to the page: focus is on the
    /// button that was just pressed, so a description that changed under the reader is never read.
    /// <b>The exact sentences are asserted</b>, from the lists page own constants: reading the sentence
    /// out of the DOM and comparing the callback to it would pass for any text. The name is reported
    /// TRIMMED and as typed, and a different capitalisation is still a duplicate, because the store
    /// matches that way.
    /// </remarks>
    [Theory]
    [InlineData("   ", null)]
    [InlineData("Christmas", "Christmas")]
    [InlineData("  christmas  ", "christmas")]
    [InlineData("RAINY SUNDAY ", "RAINY SUNDAY")]
    public async Task ARefusedNameIsSaidBesideTheBoxAndHandedToThePage(string typed, string? reported)
    {
        storage.Json = ThreeListsFilmInTwo;

        var warned = new List<string>();
        var said = new List<string>();
        var cut = await ChoicesAsync(warned: warned, said: said);

        await OpenAsync(cut);

        Assert.Null(cut.Find("input.list-name").GetAttribute("aria-describedby"));
        Assert.Null(cut.Find("input.list-name").GetAttribute("aria-invalid"));

        await TypeAsync(cut, typed);
        await cut.Find("button.list-make-add").ClickAsync();

        var expected = reported is null
            ? MovieLibrary.Web.Pages.Lists.NeedsAName
            : MovieLibrary.Web.Pages.Lists.AlreadyCalled(reported);

        Assert.Equal(expected, cut.Find("#list-add-problem").TextContent.Trim());
        Assert.Equal([expected], warned);
        Assert.Empty(said);
        Assert.Equal("list-add-problem", cut.Find("input.list-name").GetAttribute("aria-describedby"));
        Assert.Equal("true", cut.Find("input.list-name").GetAttribute("aria-invalid"));
        Assert.Equal(3, Store.Lists.Count);
    }

    /// <remarks>
    /// The literal, so the constant cannot be reworded on the lists page without this test noticing that
    /// the record page now says something else: one rule said one way (SC 3.2.4).
    /// </remarks>
    [Fact]
    public async Task TheBlankNameSentenceIsTheListsPageOwnWords()
    {
        storage.Json = TwoLists;

        var warned = new List<string>();
        var cut = await ChoicesAsync(warned: warned);

        await OpenAsync(cut);
        await cut.Find("button.list-make-add").ClickAsync();

        Assert.Equal(["A list needs a name."], warned);
    }

    /// <remarks>
    /// Typing again clears the refusal, its description AND its invalid state: the sentence described the
    /// box as it WAS, and a stale description is worse than none because a screen reader reads it on the
    /// next focus as though it still applied.
    /// </remarks>
    [Fact]
    public async Task TypingAgainClearsTheRefusalTheReferenceToItAndTheInvalidState()
    {
        storage.Json = ThreeListsFilmInTwo;

        var cut = await ChoicesAsync();
        await OpenAsync(cut);
        await cut.Find("button.list-make-add").ClickAsync();

        Assert.Equal("true", cut.Find("input.list-name").GetAttribute("aria-invalid"));

        await TypeAsync(cut, "N");

        Assert.Empty(cut.FindAll("#list-add-problem"));
        Assert.Null(cut.Find("input.list-name").GetAttribute("aria-describedby"));
        Assert.Null(cut.Find("input.list-name").GetAttribute("aria-invalid"));
    }

    /// <remarks>
    /// Closing and reopening the panel must not bring the old sentence back: it described a box the reader
    /// has since left, and its aria-describedby would be read on the next focus as though it still applied.
    /// </remarks>
    [Fact]
    public async Task TogglingThePanelClearsAStaleRefusal()
    {
        storage.Json = ThreeListsFilmInTwo;

        var cut = await ChoicesAsync();
        await OpenAsync(cut);
        await cut.Find("button.list-make-add").ClickAsync();

        Assert.Single(cut.FindAll("#list-add-problem"));

        await OpenAsync(cut);   // close
        await OpenAsync(cut);   // reopen

        Assert.Empty(cut.FindAll("#list-add-problem"));
        Assert.Null(cut.Find("input.list-name").GetAttribute("aria-describedby"));
        Assert.Null(cut.Find("input.list-name").GetAttribute("aria-invalid"));
    }

    /// <remarks>
    /// There is no form, so Enter in the box would otherwise be silence. It makes the list; any other key
    /// does nothing.
    /// </remarks>
    [Fact]
    public async Task EnterInTheNameBoxMakesTheListAndOtherKeysDoNot()
    {
        storage.Json = TwoLists;

        var said = new List<string>();
        var cut = await ChoicesAsync(said: said);

        await OpenAsync(cut);
        await TypeAsync(cut, "Noir");
        await cut.Find("input.list-name").KeyDownAsync(new KeyboardEventArgs { Key = "a" });

        Assert.Equal(2, Store.Lists.Count);

        await cut.Find("input.list-name").KeyDownAsync(new KeyboardEventArgs { Key = "Enter" });

        Assert.Equal("Noir", Store.Lists[^1].Name);
        Assert.Equal([ListChoices.MadeAndAdded("Noir")], said);
        Assert.Empty(cut.FindAll("form"));
    }

    /// <remarks>
    /// A second press right after a success finds the box empty, and would raise "A list needs a name."
    /// behind the made sentence: a refusal of something the reader did not do wrong. It is ignored. Typing
    /// again re-arms the button, so an honestly empty press afterwards is still refused.
    /// </remarks>
    [Fact]
    public async Task APressRightAfterASuccessIsIgnoredAndTypingRearmsTheButton()
    {
        storage.Json = TwoLists;

        var said = new List<string>();
        var warned = new List<string>();
        var cut = await ChoicesAsync(said: said, warned: warned);

        await OpenAsync(cut);
        await TypeAsync(cut, "Noir");
        await cut.Find("button.list-make-add").ClickAsync();
        await cut.Find("button.list-make-add").ClickAsync();

        Assert.Single(said);
        Assert.Empty(warned);
        Assert.Empty(cut.FindAll("#list-add-problem"));
        Assert.Equal(3, Store.Lists.Count);

        await TypeAsync(cut, "x");
        await TypeAsync(cut, "");
        await cut.Find("button.list-make-add").ClickAsync();

        Assert.Equal([ListChoices.MadeAndAdded("Noir")], said);
        Assert.Equal([MovieLibrary.Web.Pages.Lists.NeedsAName], warned);
    }

    /// <remarks>
    /// <b>A deliberate press must always have an outcome.</b> The ignore-guard exists for the accidental
    /// second press straight after a success. Closing and reopening the panel is a deliberate act, so the
    /// press after it is a new one and gets the refusal: without this the reader heard nothing at all, on
    /// a button that is neither disabled nor aria-disabled. The same applies after a refused add, where
    /// the flag is set before the membership write.
    /// </remarks>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AnEmptyPressAfterClosingAndReopeningThePanelIsRefusedAloud(bool membershipRefused)
    {
        storage.Json = TwoLists;

        var said = new List<string>();
        var warned = new List<string>();
        var cut = await ChoicesAsync(said: said, warned: warned);

        await OpenAsync(cut);
        await TypeAsync(cut, "Noir");
        if (membershipRefused) storage.RefuseAfterNextWrite();
        await cut.Find("button.list-make-add").ClickAsync();

        warned.Clear();

        await OpenAsync(cut);
        await OpenAsync(cut);
        await cut.Find("button.list-make-add").ClickAsync();

        Assert.Equal([MovieLibrary.Web.Pages.Lists.NeedsAName], warned);
        Assert.Equal("true", cut.Find("input.list-name").GetAttribute("aria-invalid"));
        Assert.Single(cut.FindAll("#list-add-problem"));
    }

    /// <remarks>
    /// <b>The other double press: the second arrives while the first write is still in flight.</b> The box
    /// is only emptied after the create lands, so the second press would still see "Noir" in it and the
    /// store would answer DuplicateName -- an assertive "You already have a list called Noir" a moment
    /// after the list was made. The write is held open so the second press arrives inside that window.
    /// </remarks>
    [Fact]
    public async Task APressWhileTheFirstIsStillBeingSavedIsIgnored()
    {
        storage.Json = TwoLists;

        var said = new List<string>();
        var warned = new List<string>();
        var cut = await ChoicesAsync(said: said, warned: warned);

        await OpenAsync(cut);
        await TypeAsync(cut, "Noir");

        var gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        storage.Gate = gate;

        var first = cut.Find("button.list-make-add").ClickAsync();

        Assert.False(first.IsCompleted, "The first press is not in flight, so the making guard is not what is under test.");

        await cut.Find("button.list-make-add").ClickAsync();

        gate.SetResult();
        await first;

        Assert.Empty(warned);
        Assert.Empty(cut.FindAll("#list-add-problem"));
        Assert.Equal([ListChoices.MadeAndAdded("Noir")], said);
        Assert.Equal(3, Store.Lists.Count);
    }

    /// <remarks>
    /// With no lists at all there is nothing to add to, and the panel is still worth opening: the box and
    /// its button are how the first list gets made. The chips region renders whatever the owner has, so the
    /// component is one div holding the chips region and the disclosure and nothing else; the sentence
    /// that sent him to another page is gone.
    /// </remarks>
    [Fact]
    public async Task WithNoListsAtAllThePanelStillMakesTheFirstOne()
    {
        var said = new List<string>();
        var cut = await ChoicesAsync(said: said);

        Assert.Equal(ListChoices.NotInAnyList, cut.Find("p.list-chips-none").TextContent.Trim());
        Assert.Empty(cut.FindAll("fieldset"));
        Assert.Empty(cut.FindAll("p.lists-none, a"));

        var root = Assert.Single(cut.Nodes.OfType<AngleSharp.Dom.IElement>());

        Assert.Equal("list-marks", root.ClassName);
        Assert.Equal(["p", "button", "div"], root.Children.Select(c => c.LocalName));

        await OpenAsync(cut);

        Assert.Empty(cut.FindAll("button.list-add-to"));

        await TypeAsync(cut, "First");
        await cut.Find("button.list-make-add").ClickAsync();

        Assert.Equal("First", Store.Lists.Single().Name);
        Assert.Equal(["First"], cut.FindAll("span.list-chip-name").Select(s => s.TextContent.Trim()));
        Assert.Equal([ListChoices.MadeAndAdded("First")], said);
    }

    /// <remarks>
    /// With the title already in every list there are no add buttons, and the make button is still there
    /// and still works: this is the state the disclosure name has to be honest about.
    /// </remarks>
    [Fact]
    public async Task WithTheTitleInEveryListTheMakeButtonIsStillTheWayToAnother()
    {
        storage.Json = TwoListsFilmInBoth;

        var cut = await ChoicesAsync();
        await OpenAsync(cut);

        Assert.Empty(cut.FindAll("button.list-add-to"));

        await TypeAsync(cut, "Noir");
        await cut.Find("button.list-make-add").ClickAsync();

        Assert.Equal(["Christmas", "Rainy Sunday", "Noir"],
            cut.FindAll("span.list-chip-name").Select(s => s.TextContent.Trim()));
    }

    // ============================================================ when the browser or the store refuses

    /// <remarks>
    /// A browser that will not save the new list leaves no list behind (the store undoes it), tells the page
    /// through Refused and says NOTHING else: no "made" sentence and no name refusal, because neither is
    /// true. The typed name stays in the box, so the reader can try again.
    /// </remarks>
    [Fact]
    public async Task AStorageRefusalOnCreateTellsThePageMakesNothingAndKeepsTheName()
    {
        storage.Json = TwoLists;

        var told = 0;
        var said = new List<string>();
        var warned = new List<string>();
        var cut = await ChoicesAsync(
            refused: EventCallback.Factory.Create(this, () => told++), said: said, warned: warned);

        await OpenAsync(cut);
        await TypeAsync(cut, "Noir");
        storage.Refuse = true;
        await cut.Find("button.list-make-add").ClickAsync();

        Assert.Equal(1, told);
        Assert.Empty(said);
        Assert.Empty(warned);
        Assert.Equal(2, Store.Lists.Count);
        Assert.Equal("Noir", cut.Find("input.list-name").GetAttribute("value"));
        Assert.Empty(cut.FindAll("#list-add-problem"));
    }

    /// <remarks>
    /// <b>The list was made and the title was not added.</b> The create write held and the membership write
    /// was refused, so a list now exists and the box has been emptied: "could not save" alone would send
    /// the reader looking for a failure that did not happen to the list. One sentence says both, on the
    /// assertive channel, and the polite "made" sentence is NOT spoken.
    /// </remarks>
    [Fact]
    public async Task ACreateThatHeldWithAnAddThatWasRefusedSaysTheListWasMadeAndTheTitleWasNot()
    {
        storage.Json = TwoLists;

        var told = 0;
        var said = new List<string>();
        var warned = new List<string>();
        var cut = await ChoicesAsync(
            refused: EventCallback.Factory.Create(this, () => told++), said: said, warned: warned);

        await OpenAsync(cut);
        await TypeAsync(cut, "Noir");
        storage.RefuseAfterNextWrite();
        await cut.Find("button.list-make-add").ClickAsync();

        Assert.Equal(1, told);
        Assert.Empty(said);
        Assert.Equal([ListChoices.MadeButNotAdded("Noir")], warned);
        Assert.Equal("Noir", Store.Lists[^1].Name);
        Assert.False(Store.IsInList(TitleKind.Film, Film, Store.Lists[^1].Id));
        Assert.DoesNotContain("Noir", cut.FindAll("span.list-chip-name").Select(s => s.TextContent.Trim()));
        Assert.Equal(string.Empty, cut.Find("input.list-name").GetAttribute("value"));
    }

    /// <remarks>
    /// <b>The store answers with an outcome and a list, and only one pairing is a success.</b>
    /// CreateListAsync returns just Done, EmptyName and DuplicateName today, but a switch that handled two
    /// of them and then dereferenced the list would be a NullReferenceException in a UI handler the day a
    /// third appeared, or the day Done arrived without its list. Anything else is a refusal: the page is
    /// told through Refused, nothing is spoken as a success, and no membership is written. The outcomes are
    /// put to the handler directly because the real store cannot be made to return them.
    /// </remarks>
    [Theory]
    [InlineData(ListEdit.Done)]
    [InlineData(ListEdit.NoSuchList)]
    public async Task AnOutcomeWithoutAListIsARefusalAndNeverATitleFiled(ListEdit result)
    {
        storage.Json = TwoLists;

        var told = 0;
        var said = new List<string>();
        var cut = await ChoicesAsync(refused: EventCallback.Factory.Create(this, () => told++), said: said);
        var writes = storage.Writes;

        await cut.InvokeAsync(() => cut.Instance.FinishMakeAsync(result, null, "Noir"));

        Assert.Equal(1, told);
        Assert.Empty(said);
        Assert.Equal(writes, storage.Writes);
    }

    /// <remarks>
    /// The same, with a list in hand: an outcome that is not Done is not a success whatever came with it,
    /// so the list is never filed into.
    /// </remarks>
    [Fact]
    public async Task AnUnknownOutcomeIsARefusalEvenWithAListAttached()
    {
        storage.Json = TwoLists;

        var told = 0;
        var said = new List<string>();
        var cut = await ChoicesAsync(refused: EventCallback.Factory.Create(this, () => told++), said: said);
        var writes = storage.Writes;

        await cut.InvokeAsync(() => cut.Instance.FinishMakeAsync(ListEdit.NoSuchList, new TitleList("lx", "Noir"), "Noir"));

        Assert.Equal(1, told);
        Assert.Empty(said);
        Assert.Equal(writes, storage.Writes);
        Assert.False(Store.IsInList(TitleKind.Film, Film, "lx"));
    }

    // ============================================================ what it is given

    /// <remarks>
    /// A record page keeps its component instances when the router moves from one title to another, so
    /// memberships read once in <c>OnInitialized</c> would show the previous title chips under the new
    /// title heading. The second title is in NEITHER list, so the stale state would be visible as a chip.
    /// </remarks>
    [Fact]
    public async Task TheSameInstanceGivenADifferentTitleShowsTheNewTitlesMemberships()
    {
        storage.Json = TwoLists;
        var cut = await ChoicesAsync();

        Assert.Equal(["Rainy Sunday"], cut.FindAll("span.list-chip-name").Select(s => s.TextContent.Trim()));

        cut.Render(p => p.Add(x => x.Key, "u-d2f1c6e2").Add(x => x.TmdbId, 0));

        Assert.Empty(cut.FindAll("span.list-chip-name"));
        Assert.Equal(ListChoices.NotInAnyList, cut.Find("p.list-chips-none").TextContent.Trim());
        Assert.Equal(
            ["Add to Christmas", "Add to Rainy Sunday"],
            cut.FindAll("button.list-add-to").Select(b => b.TextContent.Trim()));
    }

    /// <remarks>
    /// A series is filed in the series half of the document, which is the collision the two maps of the
    /// store exist to prevent: nothing stops a slug reading like a published key, and one map would move a
    /// membership from a film to a series without a sound.
    /// </remarks>
    [Fact]
    public async Task ASeriesIsFiledInItsOwnHalfOfTheDocument()
    {
        storage.Json = TwoLists;
        var cut = await ChoicesAsync(Series, TitleKind.Series, 60000);

        await OpenAsync(cut);
        await cut.FindAll("button.list-add-to")[0].ClickAsync();

        Assert.True(Store.IsInList(TitleKind.Series, Series, "l1"));
        Assert.False(Store.IsInList(TitleKind.Film, Series, "l1"));

        // The TMDB id is saved beside the key, as the RecordKey remarks require: a published key is a
        // function of the id and the runtime, so it MOVES, and without the id the membership would become a
        // membership of nothing with nothing on screen saying so.
        Assert.Contains("\"i\":60000", storage.Json!, StringComparison.Ordinal);
    }

    /// <remarks>
    /// <b>It speaks nothing itself.</b> The component hands the page a finished sentence through Said and
    /// the page is what utters it. <c>SourceContractTests</c> scans the component for an injected
    /// announcer; this is the same rule from the rendered side, where an announcer resolved through DI and
    /// called would show up as text in a region, and where the sentence is seen reaching the callback.
    /// </remarks>
    [Fact]
    public async Task TheComponentSpeaksNothingAndHandsTheSentenceToThePage()
    {
        storage.Json = TwoLists;

        // The announcer alone, and NOT AddAnnouncer: that helper registers a store of its own over this
        // test, so the document seeded above would not be the one the control reads and the group would
        // render empty -- a test that passed while asserting nothing.
        Services.AddSingleton(new Announcer(new ManualTimeProvider()));

        var said = new List<string>();
        var cut = await ChoicesAsync(said: said);

        await OpenAsync(cut);
        await cut.Find("button.list-add-to").ClickAsync();

        var announcer = Services.GetRequiredService<Announcer>();

        Assert.Equal(["Added to Christmas."], said);
        Assert.Equal(string.Empty, announcer.StatusText);
        Assert.Equal(string.Empty, announcer.AlertText);
        Assert.Equal(string.Empty, announcer.RouteText);
    }

    // ============================================================ the chips

    /// <remarks>
    /// The lists a title is in are the thing a reader wants first, so they are a LIST of their own rather
    /// than four ticked boxes among twenty. role="list" is declared by hand because the markers are
    /// removed in CSS and Safari with VoiceOver drops list semantics from a markerless list.
    /// </remarks>
    [Fact]
    public async Task TheListsATitleIsInAreChipsInTheOrderTheListsWereMade()
    {
        storage.Json = ThreeListsFilmInTwo;

        var cut = await ChoicesAsync();

        Assert.Equal("list", cut.Find("ul.list-chips").GetAttribute("role"));
        Assert.Equal(
            ["Christmas", "Rewatch"],
            cut.FindAll("ul.list-chips > li span.list-chip-name").Select(s => s.TextContent.Trim()));
    }

    /// <remarks>
    /// The name is a real text node in the item, so the chip reads as a thing with a name and not only as a
    /// control. The button's name comes from its hidden text and from nothing else: an aria-label or a
    /// title added later would be a second name that can drift from the first.
    /// </remarks>
    [Fact]
    public async Task EveryChipNamesItsListOutsideTheButtonAndTheButtonSaysWhatItRemovesFrom()
    {
        storage.Json = ThreeListsFilmInTwo;

        var cut = await ChoicesAsync();
        var chip = cut.FindAll("ul.list-chips > li")[0];
        var button = chip.QuerySelector("button.list-chip-remove")!;

        Assert.Equal("Christmas", chip.QuerySelector("span.list-chip-name")!.TextContent.Trim());
        Assert.Equal("Remove from Christmas", button.TextContent.Trim());
        Assert.Equal("true", chip.QuerySelector("button svg")!.GetAttribute("aria-hidden"));
        Assert.Null(chip.QuerySelector("a, [tabindex]"));
        Assert.Null(button.GetAttribute("aria-label"));
        Assert.Null(button.GetAttribute("title"));
    }

    /// <remarks>
    /// Without a name a reader hears "list, 2 items" and cannot tell the lists this title is in from the
    /// lists the owner has. It must also differ from the add panel name, because both groups are on the
    /// page together and a reader moving between them has to hear which is which.
    /// </remarks>
    [Fact]
    public async Task TheChipListHasAnAccessibleNameThatIsNotThePanels()
    {
        storage.Json = ThreeListsFilmInTwo;

        var cut = await ChoicesAsync();

        var label = cut.Find("ul.list-chips").GetAttribute("aria-label");

        Assert.Equal("Lists this title has been added to", label);
        Assert.NotEqual(cut.Find("#list-add-panel").GetAttribute("aria-label"), label);
    }

    /// <remarks>
    /// The chips region renders whatever the owner has, including nothing: the sentence that says the title
    /// is in no list is the same one whether he has no lists or has some and has not used them here, and
    /// the old paragraph sending him to another page is gone with the checkboxes.
    /// </remarks>
    [Fact]
    public async Task AnOwnerWithNoListsGetsTheNotInAnyListSentenceAndNoChipList()
    {
        var cut = await ChoicesAsync();

        Assert.Empty(cut.FindAll("ul.list-chips"));
        Assert.Equal(ListChoices.NotInAnyList, cut.Find("p.list-chips-none").TextContent.Trim());
        Assert.DoesNotContain("You have no lists", cut.Markup, StringComparison.Ordinal);
    }

    /// <remarks>
    /// Removing is the chip's own press and it reuses ToggleAsync. The OTHER memberships survive, which is
    /// the half a test that only counted chips would miss.
    /// </remarks>
    [Fact]
    public async Task RemovingAChipTakesTheTitleOutOfThatListAndLeavesTheOthers()
    {
        storage.Json = ThreeListsFilmInTwo;

        var cut = await ChoicesAsync();

        await cut.FindAll("button.list-chip-remove")[0].ClickAsync();

        Assert.Equal(["Rewatch"], cut.FindAll("span.list-chip-name").Select(s => s.TextContent.Trim()));
        Assert.Equal(["l3"], Store.For(TitleKind.Film, Film).ListIds);
    }

    /// <remarks>
    /// A RESULT PIN and not a key test. After the first of two chips is removed, the survivor's remove
    /// button still names the survivor's own list, so a press cannot name one list and act on another. It
    /// stays separate from the removal test above only for that label check. It CANNOT fail when the key is
    /// removed: bUnit re-parses the markup on every render, so the final DOM is identical keyed or not.
    /// <see cref="TheChipItemIsKeyedByTheListId"/> is what guards the key.
    /// </remarks>
    [Fact]
    public async Task TheSurvivingChipKeepsItsOwnRemoveLabelAfterTheFirstIsRemoved()
    {
        storage.Json = ThreeListsFilmInTwo;

        var cut = await ChoicesAsync();

        await cut.FindAll("button.list-chip-remove")[0].ClickAsync();

        var only = cut.FindAll("ul.list-chips > li");

        Assert.Single(only);
        Assert.Equal("Remove from Rewatch", only[0].QuerySelector("button")!.TextContent.Trim());
        Assert.Equal("Rewatch", only[0].QuerySelector("span.list-chip-name")!.TextContent.Trim());
    }

    /// <remarks>
    /// <b>The key is read off the source, because no rendered assertion can see it.</b> Unkeyed, Blazor
    /// diffs by position: removing the first of two chips patches the first item to show the second chip's
    /// content and deletes the last, so the button the reader just pressed survives as a DIFFERENT button
    /// and a second press removes a list the reader never chose. bUnit rebuilds its DOM from markup on every
    /// render, so the text, the labels and even element references come out the same keyed or not. The key
    /// is on the list's id, never its name: two lists may share a name, and renaming must not re-create the
    /// chip.
    /// </remarks>
    [Fact]
    public void TheChipItemIsKeyedByTheListId()
    {
        var text = WebRoot.Read("Components", "ListChoices.razor");

        Assert.Matches(@"<li\s+@key=""id""\s*>", text);
    }

    /// <remarks>
    /// A browser that refuses to save puts the chip back, because the chip is drawn before the write. The
    /// page is told through Refused, and it is told NOTHING through Said: a refused removal that spoke
    /// "Removed from Christmas" would be a lie, and the guard that prevents it is only held by asserting
    /// the silence.
    /// </remarks>
    [Fact]
    public async Task ARefusedRemovalPutsTheChipBackTellsThePageAndSaysNothing()
    {
        storage.Json = ThreeListsFilmInTwo;

        var told = false;
        var said = new List<string>();
        var cut = await ChoicesAsync(refused: EventCallback.Factory.Create(this, () => told = true), said: said);

        storage.Refuse = true;
        await cut.FindAll("button.list-chip-remove")[0].ClickAsync();

        Assert.True(told);
        Assert.Empty(said);
        Assert.Equal(
            ["Christmas", "Rewatch"],
            cut.FindAll("span.list-chip-name").Select(s => s.TextContent.Trim()));
    }

    /// <remarks>
    /// With the title in no list there is a SENTENCE and no empty list: "list, 0 items" is a control that
    /// leads nowhere. It takes tabindex -1 so that whoever removes the last chip has somewhere to send
    /// focus once the list is gone.
    /// </remarks>
    [Fact]
    public async Task InNoListsThereIsASentenceAndNoEmptyList()
    {
        storage.Json = TwoLists;

        var cut = await ChoicesAsync(key: "999-99", tmdbId: 999);

        Assert.Empty(cut.FindAll("ul.list-chips"));

        var none = cut.Find("p.list-chips-none");

        Assert.Equal(ListChoices.NotInAnyList, none.TextContent.Trim());
        Assert.Equal("-1", none.GetAttribute("tabindex"));
    }

    /// <remarks>
    /// What the PAGE is handed is a finished sentence, one call per press: the status channel is
    /// latest-wins, so two would leave only the second.
    /// </remarks>
    [Fact]
    public async Task RemovingHandsThePageOneSentenceNamingTheList()
    {
        storage.Json = ThreeListsFilmInTwo;

        var said = new List<string>();
        var cut = await ChoicesAsync(said: said);

        await cut.FindAll("button.list-chip-remove")[0].ClickAsync();

        Assert.Equal(["Removed from Christmas."], said);
    }

    /// <remarks>
    /// Removing the LAST chip says only what was removed: the paragraph it moves focus to says the rest on
    /// arrival, so the two channels stay independent and losing either still informs.
    /// </remarks>
    [Fact]
    public async Task RemovingTheLastChipSaysOnlyWhatWasRemovedBecauseTheParagraphSaysTheRest()
    {
        storage.Json = TwoListsFilmInOne;

        var said = new List<string>();
        var cut = await ChoicesAsync(said: said);

        await cut.Find("button.list-chip-remove").ClickAsync();

        Assert.Equal(["Removed from Christmas."], said);
        Assert.Empty(cut.FindAll("ul.list-chips"));
        Assert.Equal(ListChoices.NotInAnyList, cut.Find("p.list-chips-none").TextContent.Trim());
    }

    // ================================================================ where focus goes

    /// <remarks>
    /// MOMENT 1. The pressed chip is destroyed by its own press, so focus goes to the remove button that
    /// now stands where it stood: the next chip, and for the last one the previous.
    /// </remarks>
    [Fact]
    public async Task RemovingAChipMovesFocusToTheRemoveButtonThatTakesItsPlace()
    {
        storage.Json = ThreeListsFilmInTwo;
        var cut = await ChoicesAsync();

        var second = Ref(cut, "button.list-chip-remove", 1);

        await cut.FindAll("button.list-chip-remove")[0].ClickAsync();

        Assert.Equal([second], Focused());
        Assert.Equal("Rewatch", cut.Find("span.list-chip-name").TextContent.Trim());
    }

    /// <remarks>With a neighbour on each side the NEXT one wins, which two chips cannot tell apart.</remarks>
    [Fact]
    public async Task RemovingAMiddleChipMovesFocusToTheNextOneNotThePrevious()
    {
        storage.Json = ThreeListsFilmInAll;
        var cut = await ChoicesAsync();
        var third = Ref(cut, "button.list-chip-remove", 2);

        await cut.FindAll("button.list-chip-remove")[1].ClickAsync();

        Assert.Equal([third], Focused());
    }

    [Fact]
    public async Task RemovingTheLastOfSeveralChipsMovesFocusToThePreviousOne()
    {
        storage.Json = ThreeListsFilmInTwo;
        var cut = await ChoicesAsync();

        var first = Ref(cut, "button.list-chip-remove", 0);

        await cut.FindAll("button.list-chip-remove")[1].ClickAsync();

        Assert.Equal([first], Focused());
        Assert.Equal("Christmas", cut.Find("span.list-chip-name").TextContent.Trim());
    }

    /// <remarks>MOMENT 2. The paragraph whose tabindex is -1 for exactly this.</remarks>
    [Fact]
    public async Task RemovingTheLastChipMovesFocusToTheNotInAnyListParagraph()
    {
        storage.Json = TwoListsFilmInOne;
        var cut = await ChoicesAsync();

        await cut.Find("button.list-chip-remove").ClickAsync();

        Assert.Equal([Ref(cut, "p.list-chips-none")], Focused());
    }

    /// <remarks>
    /// MOMENT 3, the remove half. A refused write restores the pressed control and an assertive sentence is
    /// already on its way, which a focus move would interrupt: nothing moves.
    /// <para>
    /// <b>THE FILM IS IN TWO LISTS ON PURPOSE, and the seed is what makes this test worth having.</b> On a
    /// film in exactly ONE list, a mutant that drops the <c>kept</c> guard aims at a destination that is not
    /// on the page, so the test "fails" by throwing -- which proves only that something blew up, not that
    /// focus stayed put. With two chips the rollback restores both, the mutant aims at a chip that really is
    /// there, focus really moves, and <c>Assert.Empty</c> fails as an ASSERTION. Those are not the same
    /// grade of evidence.
    /// </para>
    /// <para>
    /// <b>And it is one press, not two.</b> One test asserting Empty after an add AND a remove passes if
    /// either press alone is correct, so the two halves are two tests.
    /// </para>
    /// </remarks>
    [Fact]
    public async Task ARefusedRemoveMovesNoFocus()
    {
        storage.Json = ThreeListsFilmInTwo;
        var cut = await ChoicesAsync();

        storage.Refuse = true;
        await cut.FindAll("button.list-chip-remove")[0].ClickAsync();

        Assert.Empty(Focused());

        // The rollback really did restore it, which is what makes the destination a mutant would aim at a
        // real element and the assertion above a measurement of focus rather than of a crash.
        Assert.Equal(2, cut.FindAll("button.list-chip-remove").Count);
    }

    /// <remarks>MOMENT 3, the add half. Same reasoning, same seed: the refused button comes back.</remarks>
    [Fact]
    public async Task ARefusedAddMovesNoFocus()
    {
        storage.Json = ThreeListsFilmInTwo;
        var cut = await ChoicesAsync();
        await OpenAsync(cut);

        storage.Refuse = true;
        await cut.Find("button.list-add-to").ClickAsync();

        Assert.Empty(Focused());
        Assert.Single(cut.FindAll("button.list-add-to"));
    }

    /// <remarks>
    /// MOMENT 4. Not the disclosure, which sits before the panel and would collapse it on a second press.
    /// The add button now standing where the pressed one stood, and the previous one for the last.
    /// </remarks>
    [Fact]
    public async Task AddingMovesFocusToTheAddButtonThatTakesItsPlace()
    {
        storage.Json = ThreeListsFilmInOne;
        var cut = await ChoicesAsync();
        var second = Ref(cut, "button.list-add-to", 1);
        await OpenAsync(cut);

        await cut.FindAll("button.list-add-to")[0].ClickAsync();

        Assert.Equal([second], Focused());
        Assert.Equal("Add to Rewatch", cut.Find("button.list-add-to").TextContent.Trim());
    }

    [Fact]
    public async Task AddingTheLastOfSeveralMovesFocusToThePreviousAddButton()
    {
        storage.Json = ThreeListsFilmInOne;
        var cut = await ChoicesAsync();
        var first = Ref(cut, "button.list-add-to", 0);
        await OpenAsync(cut);

        await cut.FindAll("button.list-add-to")[1].ClickAsync();

        Assert.Equal([first], Focused());
        Assert.Equal("Add to Rainy Sunday", cut.Find("button.list-add-to").TextContent.Trim());
    }

    [Fact]
    public async Task AddingTheLastAddableListMovesFocusToTheNameBox()
    {
        storage.Json = TwoListsFilmInOne;
        var cut = await ChoicesAsync();
        var box = Ref(cut, "input.list-name");
        await OpenAsync(cut);

        await cut.Find("button.list-add-to").ClickAsync();

        Assert.Equal([box], Focused());
        Assert.Equal("true", cut.Find("button.list-add").GetAttribute("aria-expanded"));
    }

    /// <remarks>
    /// The panel is always rendered and only hidden, so its elements always have references and a focus
    /// call on one does nothing, silently. Nothing may be queued into a closed panel.
    /// </remarks>
    [Fact]
    public async Task NothingIsFocusedInsideAPanelThatIsClosed()
    {
        storage.Json = TwoListsFilmInOne;
        var cut = await ChoicesAsync();

        await cut.Find("button.list-add-to").ClickAsync();

        Assert.Empty(Focused());
    }

    /// <remarks>
    /// MOMENTS 5 AND 6. The make button survives its own press and the refusal is described on the box and
    /// spoken, so focus stays put on a refusal, on a success and on the made-but-not-added partial.
    /// </remarks>
    [Fact]
    public async Task MakingAListMovesNoFocusWhetherItWasRefusedOrSucceeded()
    {
        storage.Json = TwoLists;
        var cut = await ChoicesAsync();
        await OpenAsync(cut);

        await cut.Find("button.list-make-add").ClickAsync();
        await TypeAsync(cut, "Christmas");
        await cut.Find("button.list-make-add").ClickAsync();
        await TypeAsync(cut, "Fresh");
        await cut.Find("button.list-make-add").ClickAsync();

        Assert.Contains("Fresh", cut.FindAll("span.list-chip-name").Select(n => n.TextContent.Trim()));
        Assert.Empty(Focused());
    }

    /// <remarks>
    /// A focus call that throws would reveal the error bar, a second assertive source: the move goes
    /// through PageFocus.Outright, which swallows it, and the sentence is still spoken.
    /// </remarks>
    [Fact]
    public async Task AFocusCallThatThrowsIsSwallowedAndTheSentenceIsStillSpoken()
    {
        storage.Json = TwoListsFilmInOne;
        JSInterop.SetupVoid(FocusCall, _ => true).SetException(new Microsoft.JSInterop.JSException("gone"));
        var said = new List<string>();
        var cut = await ChoicesAsync(said: said);

        await cut.Find("button.list-chip-remove").ClickAsync();

        Assert.Equal(["Removed from Christmas."], said);
    }

    /// <remarks>
    /// A press followed at once by a route change must not move focus on the render that now shows a
    /// different title. The intent is pending while Said runs, so the change is made from inside it.
    /// </remarks>
    [Fact]
    public async Task AFocusIntentDoesNotSurviveARouteToAnotherTitle()
    {
        storage.Json = TwoListsFilmInOne;
        await Store.LoadAsync();
        Bunit.IRenderedComponent<ListChoices>? cut = null;

        cut = Render<ListChoices>(p => p
            .Add(x => x.Kind, TitleKind.Film)
            .Add(x => x.Key, Film)
            .Add(x => x.TmdbId, FilmId)
            .Add(x => x.Said, EventCallback.Factory.Create<string>(this, _ =>
                cut!.Render(q => q.Add(x => x.Key, "999-99").Add(x => x.TmdbId, 999)))));

        await cut.Find("button.list-chip-remove").ClickAsync();

        Assert.Empty(Focused());
    }
    // ======================================= a list deleted elsewhere while the panel is on screen

    /// <remarks>
    /// <b>THE STALE CASE, and it is reachable.</b> A list this title is in can be deleted from the lists
    /// page while a record page's panel is on screen, and nothing re-renders this component for it: the
    /// store raises no change event, so the chip for the gone list is still drawn and still pressable.
    /// <para>
    /// The press used to aim <c>Focus.NoneNote</c> -- <c>Neighbour</c> returns null for "not in the list at
    /// all" exactly as it does for "it was the only one" -- at a paragraph that is NOT rendered, because
    /// other chips remain. That is a default <c>ElementReference</c>, whose <c>FocusAsync</c> throws
    /// <c>InvalidOperationException</c> synchronously, which <c>PageFocus.Move</c>'s interop-shaped net
    /// does not catch, so the error bar appears: a second assertive source for one event.
    /// </para>
    /// </remarks>
    [Fact]
    public async Task RemovingAChipWhoseListWasDeletedElsewhereMovesFocusToASurvivingChip()
    {
        storage.Json = ThreeListsFilmInTwo;
        var cut = await ChoicesAsync();

        var surviving = Ref(cut, "button.list-chip-remove", 1);

        Assert.Equal(ListEdit.Done, await Store.DeleteListAsync("l1"));

        await cut.FindAll("button.list-chip-remove")[0].ClickAsync();

        Assert.Equal([surviving], Focused());

        // The paragraph is the destination only when NO chip is left, which is the whole of the fix: here
        // one chip survives, so the paragraph is not rendered and must not have been aimed at.
        Assert.Empty(cut.FindAll("p.list-chips-none"));
    }

    /// <remarks>
    /// The same press speaks, and politely. Every press owes the reader BOTH a move and a sentence, and the
    /// licence for a lost sentence rests on the empty-state paragraph being a second channel -- which does
    /// not exist while chips remain. Name-free, because the store no longer knows the name.
    /// </remarks>
    [Fact]
    public async Task RemovingAChipWhoseListWasDeletedElsewhereSaysSoPolitelyAndWithoutTheName()
    {
        storage.Json = ThreeListsFilmInTwo;
        var said = new List<string>();
        var warned = new List<string>();
        var cut = await ChoicesAsync(said: said, warned: warned);

        Assert.Equal(ListEdit.Done, await Store.DeleteListAsync("l1"));

        await cut.FindAll("button.list-chip-remove")[0].ClickAsync();

        Assert.Equal([ListChoices.ListWasDeleted], said);
        Assert.Empty(warned);
    }

    /// <remarks>
    /// <b>The ADD path has the same precondition and a worse ending.</b>
    /// <c>PreferenceStore.SetMembershipAsync</c>'s existence guard fires only when <c>member</c> is true, so
    /// a stale REMOVE passes straight through while a stale ADD throws <c>ArgumentException</c> -- and
    /// synchronously, from a method that is not async, so it lands in <c>TryToggleAsync</c>'s try, whose
    /// filter is <c>PreferenceStorageException</c> alone. It escapes, the error bar appears, and the
    /// optimistic <c>member.Add</c> has already run with the rollback skipped.
    /// <para>
    /// The fix detects it before the write, on <c>name is null</c>, which is an exact detector: a rendered
    /// control's list id is always in the store at render time, so a null name at press time means the list
    /// left in between.
    /// </para>
    /// </remarks>
    [Fact]
    public async Task AddingToAListDeletedElsewhereMovesFocusSpeaksAndWritesNothing()
    {
        storage.Json = ThreeListsFilmInOne;
        var said = new List<string>();
        var warned = new List<string>();
        var cut = await ChoicesAsync(said: said, warned: warned);

        var surviving = Ref(cut, "button.list-add-to", 1);
        await OpenAsync(cut);

        Assert.Equal(ListEdit.Done, await Store.DeleteListAsync("l2"));

        await cut.FindAll("button.list-add-to")[0].ClickAsync();

        Assert.Equal([surviving], Focused());
        Assert.Equal([ListChoices.ListWasDeletedNothingAdded], said);
        Assert.Empty(warned);

        // No dangling membership of a list that no longer exists. The component's own `member` set is
        // private and a dangling id in it is invisible through the markup -- Chips and Addable both
        // intersect Preferences.Lists -- so what is asserted here is the record the store actually holds,
        // which is also the only copy that outlives the page.
        Assert.DoesNotContain("l2", Store.For(TitleKind.Film, Film).ListIds);
        Assert.Equal(["Add to Rewatch"], cut.FindAll("button.list-add-to").Select(b => b.TextContent.Trim()));
    }

    /// <remarks>
    /// <b>A re-supply of the SAME title must not discard a live focus intent.</b> The clear in
    /// <c>OnParametersSet</c> is there for ONE case -- a press followed at once by a route change to a
    /// different title -- and an unconditional one also fires on any re-supply of the same parameters, so a
    /// parent calling StateHasChanged between the press and the render would silently kill the focus move
    /// with nothing on screen to say so. Today's call order happens not to do that; the next parent change
    /// is free to, which is why the choice is pinned here rather than left to the call order.
    /// </remarks>
    [Fact]
    public async Task AFocusIntentSurvivesTheSameTitleBeingSuppliedAgain()
    {
        storage.Json = ThreeListsFilmInTwo;
        await Store.LoadAsync();
        Bunit.IRenderedComponent<ListChoices>? cut = null;

        cut = Render<ListChoices>(p => p
            .Add(x => x.Kind, TitleKind.Film)
            .Add(x => x.Key, Film)
            .Add(x => x.TmdbId, FilmId)
            .Add(x => x.Said, EventCallback.Factory.Create<string>(this, _ =>
                cut!.Render(q => q.Add(x => x.Key, Film).Add(x => x.TmdbId, FilmId)))));

        var surviving = Ref(cut, "button.list-chip-remove", 1);

        await cut.FindAll("button.list-chip-remove")[0].ClickAsync();

        Assert.Equal([surviving], Focused());
    }
}
