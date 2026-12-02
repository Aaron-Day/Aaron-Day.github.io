using Microsoft.AspNetCore.Components;
using Bunit;
using Microsoft.Extensions.DependencyInjection;
using MovieLibrary.Web.Components;
using MovieLibrary.Web.Services;

namespace MovieLibrary.Web.Tests;

/// <summary>
/// Which of the owner's lists a title is in: a checkbox each, or a sentence when he has none.
/// </summary>
/// <remarks>
/// <b>Two shapes were refused and this file is where that stays refused.</b> A
/// <c>&lt;select multiple&gt;</c> is the control the platform makes hardest to use -- a scroll inside a
/// scroll on a touch screen, and Ctrl-click or Ctrl-arrow with a keyboard, where a plain click silently
/// drops every other choice -- and an EMPTY FIELDSET is a group a reader can tab into and do nothing with.
/// The assertions below are what make either shape fail a test rather than merely disagree with a comment.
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

    private readonly FakePreferenceStorage storage;

    public ListChoicesTests() => this.storage = this.AddPreferences();

    private PreferenceStore Store => Services.GetRequiredService<PreferenceStore>();

    private async Task<IRenderedComponent<ListChoices>> ChoicesAsync(
        string key = Film, TitleKind kind = TitleKind.Film, int tmdbId = FilmId,
        EventCallback refused = default, EventCallback<string> said = default)
    {
        await Store.LoadAsync();

        return Render<ListChoices>(p => p
            .Add(x => x.Kind, kind)
            .Add(x => x.Key, key)
            .Add(x => x.TmdbId, tmdbId)
            .Add(x => x.Refused, refused)
            .Add(x => x.Said, said));
    }

    private static IReadOnlyList<string> Options(IRenderedComponent<ListChoices> cut) =>
        cut.FindAll("label").Select(l => l.TextContent.Trim()).ToList();

    // ============================================================ with no lists

    /// <remarks>
    /// <b>No group at all, and that is the decision this test holds.</b> An empty fieldset is a tab stop
    /// that leads to nothing: a reader arrives in a group, hears its name, and finds no options. The
    /// sentence takes its place and names the page where lists are made, so the reader who wanted a list
    /// learns where to get one instead of meeting a dead control.
    /// </remarks>
    [Fact]
    public async Task WithNoListsThereIsNoGroupAndASentenceSaysWhereListsAreMade()
    {
        var cut = await ChoicesAsync();

        Assert.Empty(cut.FindAll("fieldset"));
        Assert.Empty(cut.FindAll("input"));

        var sentence = cut.Find("p");
        var link = sentence.QuerySelector("a")!;

        Assert.Equal("lists", link.GetAttribute("href"));

        // IN PROSE, not a bare link: SC 1.4.1 and failure F73 are about a link a reader picks out of
        // surrounding text, and app.css underlines every a for that reason. A link that was the whole
        // paragraph would be distinguished by its position instead, and the underline rule would stop
        // covering anything here.
        Assert.True(sentence.TextContent.Trim().Length > link.TextContent.Trim().Length + 10,
            "The no-lists sentence is now the link and nothing else: " + sentence.TextContent.Trim());
    }

    // ============================================================ with lists

    /// <remarks>
    /// The legend is the group's accessible name and a screen reader reads it with every option, so it says
    /// what the SET is for rather than repeating the heading. Hidden, because the page's own h2 above it
    /// says Lists in the same words and two visible labels for one group is repetition.
    /// </remarks>
    [Fact]
    public async Task TheGroupIsAFieldsetWhoseLegendSaysWhatTheSetIsFor()
    {
        storage.Json = TwoLists;
        var cut = await ChoicesAsync();

        var legend = cut.Find("fieldset legend");

        Assert.Equal("Lists this title is in", legend.TextContent.Trim());
        Assert.Contains("visually-hidden", legend.GetAttribute("class") ?? string.Empty, StringComparison.Ordinal);
    }

    /// <remarks>
    /// One checkbox per list, in the order the owner made them, each named by the list's own name. NEVER a
    /// multi-select: see the class remarks. The names are the owner's words, so they are read off the
    /// seeded document rather than written out as expectations of what a list is called.
    /// </remarks>
    [Fact]
    public async Task EveryListIsOneCheckboxNamedByItsOwnNameAndInTheOrderTheyWereMade()
    {
        storage.Json = TwoLists;
        var cut = await ChoicesAsync();

        Assert.Equal(["Christmas", "Rainy Sunday"], Options(cut));
        Assert.Equal(2, cut.FindAll("input[type=checkbox]").Count);
        Assert.Empty(cut.FindAll("select"));
        Assert.Empty(cut.FindAll("input[type=radio]"));
    }

    /// <remarks>
    /// <b>The house pattern, and the reason it is pinned per control rather than once.</b> Each input is
    /// INSIDE its own label, so no id and no for= appear -- the facet panel's checkboxes are built the same
    /// way. Generated ids would be the one thing on a record page that has to stay unique across a cast
    /// list and a facts table, and the failure of a clash is silent: the label points at the wrong control
    /// and a reader clicking the words gets the other list.
    /// </remarks>
    [Fact]
    public async Task EveryCheckboxIsWrappedByItsOwnLabelWithNoIdAndNoForAttribute()
    {
        storage.Json = TwoLists;
        var cut = await ChoicesAsync();

        var labels = cut.FindAll("label");
        Assert.Equal(2, labels.Count);

        foreach (var label in labels)
        {
            Assert.Null(label.GetAttribute("for"));
            Assert.NotNull(label.QuerySelector("input[type=checkbox]"));
        }

        foreach (var box in cut.FindAll("input[type=checkbox]"))
            Assert.Null(box.GetAttribute("id"));
    }

    /// <remarks>
    /// The saved memberships are on the FIRST render, for the reason the star's own tests give: a control
    /// that read storage after its first paint would change state with nothing the reader did behind it.
    /// </remarks>
    [Fact]
    public async Task TheSavedMembershipsAreAlreadyCheckedOnTheFirstRender()
    {
        storage.Json = TwoLists;
        var cut = await ChoicesAsync();

        var boxes = cut.FindAll("input[type=checkbox]");

        Assert.False(boxes[0].HasAttribute("checked"));
        Assert.True(boxes[1].HasAttribute("checked"));
    }

    /// <remarks>
    /// A record page keeps its component instances when the router moves from one title to another, so
    /// memberships read once in <c>OnInitialized</c> would show the previous title's under the new title's
    /// heading. The second title is in NEITHER list, so the stale state would be visible as a checked box.
    /// </remarks>
    [Fact]
    public async Task TheSameInstanceGivenADifferentTitleShowsTheNewTitlesMemberships()
    {
        storage.Json = TwoLists;
        var cut = await ChoicesAsync();

        Assert.True(cut.FindAll("input[type=checkbox]")[1].HasAttribute("checked"));

        cut.Render(p => p.Add(x => x.Key, "u-d2f1c6e2").Add(x => x.TmdbId, 0));

        Assert.DoesNotContain(cut.FindAll("input[type=checkbox]"), b => b.HasAttribute("checked"));
    }

    // ============================================================ what reaches storage

    /// <remarks>
    /// The write is what separates a working control from one that keeps the change in RAM and loses it on
    /// reload, so it is asserted in the document the browser holds and not in the component's own state.
    /// The id and never the NAME: renaming a list must not rewrite every entry that mentions it.
    /// </remarks>
    [Fact]
    public async Task CheckingABoxFilesTheTitleUnderThatListsIdAndSavesOnce()
    {
        storage.Json = TwoLists;
        var cut = await ChoicesAsync();

        var before = storage.Writes;
        await cut.FindAll("input[type=checkbox]")[0].ChangeAsync(new ChangeEventArgs { Value = true });

        Assert.Equal(before + 1, storage.Writes);
        Assert.Contains("\"l1\"", storage.Json!, StringComparison.Ordinal);
        Assert.True(Store.IsInList(TitleKind.Film, Film, "l1"));
        Assert.True(Store.IsInList(TitleKind.Film, Film, "l2"));
    }

    /// <remarks>
    /// Taking a title out is the other half, and it is the half that a set-only implementation passes
    /// without doing: the entry has to come back without that id while keeping the other one.
    /// </remarks>
    [Fact]
    public async Task UncheckingABoxTakesTheTitleOutOfThatListAndLeavesTheOthers()
    {
        storage.Json = TwoLists;
        var cut = await ChoicesAsync();

        await cut.FindAll("input[type=checkbox]")[0].ChangeAsync(new ChangeEventArgs { Value = true });
        await cut.FindAll("input[type=checkbox]")[1].ChangeAsync(new ChangeEventArgs { Value = false });

        Assert.True(Store.IsInList(TitleKind.Film, Film, "l1"));
        Assert.False(Store.IsInList(TitleKind.Film, Film, "l2"));
    }

    /// <remarks>
    /// A series is filed in the series half of the document, which is the collision this store's two maps
    /// exist to prevent: nothing stops a slug reading like a published key, and one map would move a
    /// membership from a film to a series without a sound.
    /// </remarks>
    [Fact]
    public async Task ASeriesIsFiledInItsOwnHalfOfTheDocument()
    {
        storage.Json = TwoLists;
        var cut = await ChoicesAsync(Series, TitleKind.Series, 60000);

        await cut.FindAll("input[type=checkbox]")[0].ChangeAsync(new ChangeEventArgs { Value = true });

        Assert.True(Store.IsInList(TitleKind.Series, Series, "l1"));
        Assert.False(Store.IsInList(TitleKind.Film, Series, "l1"));

        // The TMDB id is saved beside the key, as RecordKey's own remarks require: a published key is a
        // function of the id and the runtime, so it MOVES, and without the id the membership would become a
        // membership of nothing with nothing on screen saying so.
        Assert.Contains("\"i\":60000", storage.Json!, StringComparison.Ordinal);
    }

    /// <remarks>
    /// A refused write puts the box back and tells the page, which is the contract both other marks are
    /// under: a checked box the browser does not remember is the silent loss this path exists to prevent.
    /// Both directions, because a revert that only handled "was unchecked" would leave a removal showing as
    /// gone while the document still held it.
    /// </remarks>
    [Fact]
    public async Task ARefusedWriteTakesTheBoxBackAndTellsThePage()
    {
        var told = 0;
        storage.Json = TwoLists;

        var cut = await ChoicesAsync(refused: EventCallback.Factory.Create(this, () => told++));
        storage.Refuse = true;

        await cut.FindAll("input[type=checkbox]")[0].ChangeAsync(new ChangeEventArgs { Value = true });

        Assert.Equal(1, told);
        Assert.False(cut.FindAll("input[type=checkbox]")[0].HasAttribute("checked"));

        await cut.FindAll("input[type=checkbox]")[1].ChangeAsync(new ChangeEventArgs { Value = false });

        Assert.Equal(2, told);
        Assert.True(cut.FindAll("input[type=checkbox]")[1].HasAttribute("checked"));
    }

    /// <remarks>
    /// <b>It speaks nothing.</b> A checkbox reports its own new state, so an utterance would be the same
    /// fact a second time -- and on a record page the one region is already carrying the heading, the route
    /// announcement and the refusal sentence. <c>SourceContractTests</c> scans the component for an
    /// injected announcer; this is the same rule from the rendered side, where an announcer resolved
    /// through DI and called would show up as text in a region.
    /// </remarks>
    [Fact]
    public async Task NothingIsAnnouncedWhenAMembershipChanges()
    {
        storage.Json = TwoLists;

        // The announcer alone, and NOT AddAnnouncer: that helper registers a store of its own over this
        // test's, so the document seeded above would not be the one the control reads and the group would
        // render empty -- a test that passed while asserting nothing.
        Services.AddSingleton(new Announcer(new ManualTimeProvider()));

        var cut = await ChoicesAsync();
        await cut.FindAll("input[type=checkbox]")[0].ChangeAsync(new ChangeEventArgs { Value = true });

        var announcer = Services.GetRequiredService<Announcer>();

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
    /// lists the owner has. It must also differ from the fieldset legend, because both groups are on the
    /// page until the add panel replaces the fieldset.
    /// </remarks>
    [Fact]
    public async Task TheChipListHasAnAccessibleNameThatIsNotTheFieldsetsLegend()
    {
        storage.Json = ThreeListsFilmInTwo;

        var cut = await ChoicesAsync();

        var label = cut.Find("ul.list-chips").GetAttribute("aria-label");

        Assert.Equal("Lists this title has been added to", label);
        Assert.NotEqual(cut.Find("fieldset legend").TextContent.Trim(), label);
    }

    /// <remarks>
    /// An owner with no lists hears the sentence that says where lists are made and nothing before it:
    /// "Not in any of your lists" is true and useless there.
    /// </remarks>
    [Fact]
    public async Task AnOwnerWithNoListsGetsNoChipsBlockAtAll()
    {
        var cut = await ChoicesAsync();

        Assert.Empty(cut.FindAll("ul.list-chips"));
        Assert.Empty(cut.FindAll("p.list-chips-none"));
        Assert.DoesNotContain(ListChoices.NotInAnyList, cut.Markup, StringComparison.Ordinal);
        Assert.Contains("You have no lists", cut.Find("p.lists-none").TextContent, StringComparison.Ordinal);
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
        var cut = await ChoicesAsync(
            refused: EventCallback.Factory.Create(this, () => told = true),
            said: EventCallback.Factory.Create<string>(this, said.Add));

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
        var cut = await ChoicesAsync(said: EventCallback.Factory.Create<string>(this, said.Add));

        await cut.FindAll("button.list-chip-remove")[0].ClickAsync();

        Assert.Equal(["Removed from Christmas."], said);
    }

    /// <remarks>
    /// Removing the LAST chip says both facts in the same breath -- that it was removed, and that the title
    /// is now in none -- and in ONE call, because a second call would replace the first.
    /// </remarks>
    [Fact]
    public async Task RemovingTheLastChipSaysTheTitleIsNowInNoListInTheSameSentence()
    {
        storage.Json = TwoListsFilmInOne;

        var said = new List<string>();
        var cut = await ChoicesAsync(said: EventCallback.Factory.Create<string>(this, said.Add));

        await cut.Find("button.list-chip-remove").ClickAsync();

        Assert.Equal(["Removed from Christmas. Not in any of your lists."], said);
        Assert.Empty(cut.FindAll("ul.list-chips"));
        Assert.Equal(ListChoices.NotInAnyList, cut.Find("p.list-chips-none").TextContent.Trim());
    }
}
