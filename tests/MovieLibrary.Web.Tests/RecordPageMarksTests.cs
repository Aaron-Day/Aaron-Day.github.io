using Bunit;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.Extensions.DependencyInjection;
using MovieLibrary.Web.Components;
using MovieLibrary.Web.Services;

namespace MovieLibrary.Web.Tests;

/// <summary>
/// The owner's own marks on a record page: the same star the wall carries, and his score beside it.
/// </summary>
/// <remarks>
/// <b>Both kinds of record, side by side, because the two pages are supposed to be one page twice.</b>
/// SC 3.2.4 Consistent Identification is about a control that does the same thing being identified the
/// same way, and the cheapest way for that to break is a second implementation on the second page. The two
/// pages share the components, and these tests are what would notice if one of them stopped.
/// </remarks>
public class RecordPageMarksTests : BunitContext
{
    public RecordPageMarksTests() => JSInterop.Mode = JSRuntimeMode.Loose;

    private PreferenceStore Store => Services.GetRequiredService<PreferenceStore>();

    private FakePreferenceStorage Storage => Services.GetRequiredService<FakePreferenceStorage>();

    /// <summary>Two lists the owner made in some earlier visit, as the JSON that visit would have left.</summary>
    private const string TwoLists =
        "{\"v\":1,\"lists\":[{\"id\":\"l1\",\"name\":\"Christmas\"},{\"id\":\"l2\",\"name\":\"Rainy Sunday\"}]}";

    /// <param name="document">
    /// What this browser already holds, seeded BEFORE the first render: the page reads it in
    /// OnParametersSetAsync, so a document set afterwards would arrive too late to be on the page.
    /// </param>
    private (IRenderedComponent<MovieLibrary.Web.App> Cut, ManualTimeProvider Clock) At(
        string address, string? document = null)
    {
        var clock = this.AddAnnouncer();

        if (document is not null) Storage.Json = document;

        return (this.RenderAppAt(address), clock);
    }

    /// <remarks>
    /// <b>ALL THREE OF THE OWNER'S MARKS ARE ON THE ARTWORK NOW, UNDER ONE HIDDEN HEADING.</b> This rule has
    /// been rewritten three times as they moved: first the heart left the "Your library" section for the
    /// poster's upper-right corner, then the score followed it as ten stars under the poster, and the
    /// section was deleted once it covered nothing; then the lists left the foot of the page, where they sat
    /// under a visible "Lists" heading of their own, for the bottom of the same frame. The pieces are
    /// asserted together rather than one at a time -- a control that fell out of the frame and back into
    /// the page body would otherwise pass, and
    /// so would one that vanished from the page entirely, which is what a frame placed inside a posterless
    /// record's <c>@if</c> would do.
    /// <para>
    /// <b>What that gives up is the grouping, and the names are what pay for it.</b> A reader navigating by
    /// heading no longer finds the marks at all: the heart carries "Favorite, Se7en, 1995" as its own
    /// accessible name and the group carries "Your rating out of 10" as a legend read with every option.
    /// A FOURTH control in this frame, or any of these losing its name, is where that stops holding.
    /// </para>
    /// <para>
    /// The frame's class differs per page because the two posters have different caps, so it is a theory
    /// argument rather than one selector: there is no shared class, and inventing one to make this rule
    /// shorter would be a hook that exists only for its test.
    /// </para>
    /// </remarks>
    [Theory]
    [InlineData(AnnouncerTestExtensions.FilmAddress, ".film-poster-frame")]
    [InlineData(AnnouncerTestExtensions.ShowAddress, ".show-poster-frame")]
    public void EveryRecordPagePutsTheHeartOnItsPosterAndTheScoreUnderItsHeading(string address, string frame)
    {
        var (cut, _) = At(address);

        // NO "Your library" SECTION, and that is not the same as no heading: the words came back in Task 4
        // as the poster frame's own hidden h2, covering the heart, the score and the lists. What stays
        // refused is a .page-section called "Your library" -- a heading over a region whose controls have
        // all moved onto the artwork, which is a heading over no content.
        Assert.DoesNotContain(
            "Your library", cut.FindAll(".page-section h2").Select(h => h.TextContent.Trim()));

        // IN THE FRAME, AND ALL THREE DIRECT CHILDREN OF IT. The heart anywhere inside would still be
        // positioned against the frame, so for the heart the containing block is what matters -- but the
        // stars and the lists are in the ordinary flow and would sit a full screen away if they were placed
        // after the frame instead, because .film-art is a two-column grid and a third child of it begins a
        // new row below the whole blurb. Five children exactly, in order: the heading, the artwork, the
        // heart, the score and the lists.
        var art = cut.Find(frame);

        Assert.NotNull(art.QuerySelector(":scope > button.tile-fav"));
        Assert.NotNull(art.QuerySelector(":scope > fieldset.rating"));
        Assert.Equal(
            "Your rating out of 10", art.QuerySelector("fieldset legend")!.TextContent.Trim());

        // NAMED IN ORDER, not counted. The heading is first so it is read before the artwork it labels --
        // free, because the poster is alt="" -- and the heart's, the score's and the lists' own comments
        // explain why they are in the frame rather than after it: .film-art is a two-column grid, so a
        // third child of the GRID starts a new row below the whole blurb.
        Assert.Equal(
            ["h2", "img", "button", "fieldset", "div"],
            art.Children.Select(c => c.LocalName).ToList());

        Assert.NotNull(art.QuerySelector(":scope > div.list-marks"));

        // AND NOWHERE ELSE. The lists had a .page-section and an h2 of their own at the foot of the page;
        // leaving that behind as well would be two places to file a title from, one of which nobody would
        // keep true. The hidden "Your library" heading in this frame is the entry point now.
        Assert.DoesNotContain("Lists", cut.FindAll(".page-section h2").Select(h => h.TextContent.Trim()));

        var heading = art.QuerySelector(":scope > h2")!;

        Assert.Equal("Your library", heading.TextContent.Trim());
        Assert.Contains("visually-hidden", heading.ClassName!, StringComparison.Ordinal);

        // EXACTLY ONE on the page: a second "Your library" outside the frame would be two entry points to
        // the same controls.
        Assert.Single(cut.FindAll("h2"), h => h.TextContent.Trim() == "Your library");

        // AND THE aria-hidden STAYS OFF THE FRAME. The frame holds a focusable control, so an aria-hidden
        // here would put a tabbable button in a subtree no screen reader exposes -- SC 4.1.2, and the one
        // mistake the markup comment warns about by name, because moving the placeholder's own attribute up
        // to the wrapper is the natural instinct.
        Assert.Null(art.GetAttribute("aria-hidden"));
    }

    /// <remarks>
    /// The star's name is the control's name wherever it appears, including on a page that is already about
    /// one title: the same words on the wall and on the page is what makes it one control to a reader, and
    /// a name that shrank to "Favorite" here would be a second control that happens to look the same.
    /// </remarks>
    [Fact]
    public void TheStarOnAFilmPageIsNamedTheWayTheWallNamesIt()
    {
        var (cut, _) = At(AnnouncerTestExtensions.FilmAddress);

        Assert.Equal("Favorite, Se7en, 1995", cut.Find("button.tile-fav").TextContent.Trim());
        Assert.Equal("false", cut.Find("button.tile-fav").GetAttribute("aria-pressed"));
    }

    [Fact]
    public async Task AStarPressedOnAFilmPageIsSavedAgainstThatFilmsKey()
    {
        var (cut, _) = At(AnnouncerTestExtensions.FilmAddress);

        await cut.Find("button.tile-fav").ClickAsync();

        Assert.True(Store.IsFavorite(TitleKind.Film, AnnouncerTestExtensions.FilmKey));
        Assert.Equal("true", cut.Find("button.tile-fav").GetAttribute("aria-pressed"));
    }

    [Fact]
    public async Task AStarPressedOnASeriesPageIsSavedAgainstThatSeriesSlug()
    {
        var (cut, _) = At(AnnouncerTestExtensions.ShowAddress);

        await cut.Find("button.tile-fav").ClickAsync();

        Assert.True(Store.IsFavorite(TitleKind.Series, AnnouncerTestExtensions.ShowSlug));
        Assert.False(Store.IsFavorite(TitleKind.Film, AnnouncerTestExtensions.ShowSlug));
    }

    [Theory]
    [InlineData(AnnouncerTestExtensions.FilmAddress)]
    [InlineData(AnnouncerTestExtensions.ShowAddress)]
    public async Task AScoreChosenOnARecordPageIsSavedForThatRecord(string address)
    {
        var (cut, _) = At(address);

        await cut.FindAll("fieldset input[type=radio]")[6].ClickAsync(new MouseEventArgs());

        Assert.Equal(1, Storage.Writes);
        Assert.Contains("\"rate\":7", Store.Export(), StringComparison.Ordinal);
    }

    /// <remarks>
    /// The sentence a refused save puts on a record page is the SAME constant the walls use, in the page's
    /// own state container, and spoken once through the announcer the layout owns. One cause, one sentence,
    /// wherever the owner met it.
    /// </remarks>
    [Theory]
    [InlineData(AnnouncerTestExtensions.FilmAddress, ".film-state p")]
    [InlineData(AnnouncerTestExtensions.ShowAddress, ".show-state p")]
    public async Task ARefusedSaveOnARecordPageSaysSoInBothChannels(string address, string paragraphs)
    {
        var (cut, clock) = At(address);
        Storage.Refuse = true;

        await cut.Find("button.tile-fav").ClickAsync();
        clock.Advance(Announcer.SettleDelay);

        Assert.Equal("false", cut.Find("button.tile-fav").GetAttribute("aria-pressed"));
        Assert.Contains(
            FavoriteButton.CouldNotSave,
            cut.FindAll(paragraphs).Select(p => p.TextContent.Trim()));
        Assert.Equal(FavoriteButton.CouldNotSave, cut.Find("#alert-region").TextContent);
    }

    /// <remarks>
    /// ONCE, however many marks are refused: the alert region accumulates, so an unguarded handler would
    /// hand it the same sentence twice and a reader would hear it twice. The star and the score are two
    /// different controls reporting one cause, which is exactly the case a per-control flag would miss.
    /// </remarks>
    [Fact]
    public async Task TheRefusalIsSaidOnceEvenWhenTheStarAndTheScoreAreBothRefused()
    {
        var (cut, clock) = At(AnnouncerTestExtensions.FilmAddress);
        Storage.Refuse = true;

        await cut.Find("button.tile-fav").ClickAsync();
        await cut.FindAll("fieldset input[type=radio]")[6].ClickAsync(new MouseEventArgs());
        clock.Advance(Announcer.SettleDelay);

        Assert.Equal(FavoriteButton.CouldNotSave, cut.Find("#alert-region").TextContent);
        Assert.Single(cut.FindAll(".film-state p"), p => p.TextContent.Trim() == FavoriteButton.CouldNotSave);
    }

    /// <remarks>
    /// A record page keeps its component instances when the router moves from one title to another, so this
    /// is the navigation that would leave one film's star -- and one film's score -- on another film's page.
    /// The name is read as well as the state, because a stale NAME is the same defect one attribute over:
    /// it would tell a screen-reader reader they were starring Se7en while looking at another film.
    /// </remarks>
    [Fact]
    public async Task MovingFromOneFilmToAnotherShowsTheSecondFilmsMarks()
    {
        var (cut, _) = At(AnnouncerTestExtensions.FilmAddress);

        await cut.Find("button.tile-fav").ClickAsync();
        Assert.Equal("true", cut.Find("button.tile-fav").GetAttribute("aria-pressed"));

        Services.GetRequiredService<NavigationManager>().NavigateTo("/movies/601-88");

        Assert.Equal("false", cut.Find("button.tile-fav").GetAttribute("aria-pressed"));
        Assert.Equal("Favorite, The Peeled Edition, 1982", cut.Find("button.tile-fav").TextContent.Trim());
        Assert.True(Store.IsFavorite(TitleKind.Film, AnnouncerTestExtensions.FilmKey));   // still starred
    }

    // ============================================================ the lists

    /// <remarks>
    /// <b>MEMBERSHIP IS THE THIRD OF THE OWNER'S MARKS ON THE ARTWORK</b>, under the frame's hidden "Your
    /// library" heading with the heart and the score. It used to be a section of its own under a visible
    /// "Lists" heading at the foot of the page; this asserts what the block offers now that it sits in the
    /// poster frame: the add panel under its name, and one button per list to add the title to.
    /// </remarks>
    [Theory]
    [InlineData(AnnouncerTestExtensions.FilmAddress)]
    [InlineData(AnnouncerTestExtensions.ShowAddress)]
    public void EveryRecordPageOffersItsListsOnTheArtwork(string address)
    {
        var (cut, _) = At(address, TwoLists);

        var marks = cut.Find(".list-marks");

        Assert.Equal(
            ListChoices.AddPanelName,
            marks.QuerySelector("div[role=group]")!.GetAttribute("aria-label"));
        Assert.Equal(
            ["Add to Christmas", "Add to Rainy Sunday"],
            marks.QuerySelectorAll("button.list-add-to").Select(b => b.TextContent.Trim()));
    }

    /// <remarks>
    /// Membership is now the third of the owner's marks on the artwork, under the frame's hidden "Your
    /// library" heading, and with no lists made the block is still present, because a reader who has never
    /// made a list is the reader who most needs a way to make one. What it holds is the sentence saying the
    /// title is in none, and the disclosure whose panel makes the first list -- never an empty group, which
    /// is a tab stop that leads nowhere, and no longer a link away from the record.
    /// </remarks>
    [Theory]
    [InlineData(AnnouncerTestExtensions.FilmAddress)]
    [InlineData(AnnouncerTestExtensions.ShowAddress)]
    public void WithNoListsTheBlockIsStillThereAndCanMakeTheFirstList(string address)
    {
        var (cut, _) = At(address);
        var marks = cut.Find(".list-marks");

        // Anchored at the lists block and not the frame, which holds the score's fieldset: this says "the
        // move did not nest the score inside the lists block", which is worth keeping.
        Assert.Empty(marks.QuerySelectorAll("fieldset"));
        Assert.Equal(ListChoices.NotInAnyList, marks.QuerySelector("p.list-chips-none")!.TextContent.Trim());
        Assert.NotNull(marks.QuerySelector("button.list-add"));
        Assert.NotNull(marks.QuerySelector("#list-add-panel input.list-name"));
    }

    /// <remarks>
    /// Filed under the record's own key -- the published key for a film, the slug for a series -- and under
    /// the LIST'S ID rather than its name, so that renaming a list does not rewrite every title in it.
    /// </remarks>
    [Theory]
    [InlineData(AnnouncerTestExtensions.FilmAddress, TitleKind.Film)]
    [InlineData(AnnouncerTestExtensions.ShowAddress, TitleKind.Series)]
    public async Task AMembershipAddedOnARecordPageIsSavedForThatRecord(string address, TitleKind kind)
    {
        var (cut, _) = At(address, TwoLists);

        var key = kind == TitleKind.Film
            ? AnnouncerTestExtensions.FilmKey
            : AnnouncerTestExtensions.ShowSlug;

        await cut.Find("button.list-add").ClickAsync();
        await cut.FindAll("button.list-add-to")[1].ClickAsync();

        Assert.True(Store.IsInList(kind, key, "l2"));
        Assert.False(Store.IsInList(kind, key, "l1"));
        Assert.Contains("\"l2\"", Store.Export(), StringComparison.Ordinal);
    }

    /// <remarks>
    /// The third control reporting the one cause, and the same guard: the alert region accumulates, so a
    /// page that spoke per control would say the same sentence three times for one full browser.
    /// </remarks>
    [Fact]
    public async Task ARefusedMembershipSaysSoInBothChannelsAndOnlyOnce()
    {
        var (cut, clock) = At(AnnouncerTestExtensions.FilmAddress, TwoLists);
        Storage.Refuse = true;

        await cut.Find("button.tile-fav").ClickAsync();
        await cut.Find("button.list-add").ClickAsync();
        await cut.FindAll("button.list-add-to")[0].ClickAsync();
        clock.Advance(Announcer.SettleDelay);

        Assert.Empty(cut.FindAll("span.list-chip-name"));
        Assert.Equal(FavoriteButton.CouldNotSave, cut.Find("#alert-region").TextContent);
        Assert.Single(cut.FindAll(".film-state p"), p => p.TextContent.Trim() == FavoriteButton.CouldNotSave);
    }

    /// <summary>The owner's two lists, and the record is in the first only, so removing it empties the title.</summary>
    private static string InChristmas(string half, string key) =>
        "{\"v\":1,\"lists\":[{\"id\":\"l1\",\"name\":\"Christmas\"},{\"id\":\"l2\",\"name\":\"Rainy Sunday\"}],"
        + "\"" + half + "\":{\"" + key + "\":{\"i\":1,\"lists\":[\"l1\"]}}}";

    /// <remarks>
    /// <b>The page half of the seam, and the only path by which a removed chip is ever heard.</b>
    /// <c>ListChoices</c> is forbidden an announcer and hands a finished sentence to the page through Said;
    /// the component's own tests prove it raises that callback and nothing here would notice if a page
    /// dropped the attribute or its handler, which would leave every chip silent with the suite green.
    /// The sentence is the last-chip one, so the same press also proves the two facts arrive in one
    /// utterance through the real channel.
    /// </remarks>
    [Theory]
    [InlineData(AnnouncerTestExtensions.FilmAddress, "films", AnnouncerTestExtensions.FilmKey)]
    [InlineData(AnnouncerTestExtensions.ShowAddress, "series", AnnouncerTestExtensions.ShowSlug)]
    public async Task RemovingAChipOnARecordPageIsSpokenOnThePolitelyChannel(string address, string half, string key)
    {
        var (cut, clock) = At(address, InChristmas(half, key));

        await cut.Find("button.list-chip-remove").ClickAsync();
        clock.Advance(Announcer.SettleDelay);

        var spoken = Services.GetRequiredService<Announcer>();

        Assert.Equal(ListChoices.RemovedFrom("Christmas"), spoken.StatusText);
        Assert.Equal(string.Empty, spoken.AlertText);
    }

    /// <remarks>
    /// The page re-renders the component with the same title when it is handed the sentence, so a focus
    /// intent cleared on EVERY parameter set would be wiped before it was used. This is the one test that
    /// goes through a real page and so is the one that sees it: the last focus move is the paragraph.
    /// </remarks>
    [Theory]
    [InlineData(AnnouncerTestExtensions.FilmAddress, "films", AnnouncerTestExtensions.FilmKey)]
    [InlineData(AnnouncerTestExtensions.ShowAddress, "series", AnnouncerTestExtensions.ShowSlug)]
    public async Task RemovingTheLastChipOnARecordPageMovesFocusToTheParagraphThatReplacesIt(
        string address, string half, string key)
    {
        var (cut, clock) = At(address, InChristmas(half, key));

        await cut.Find("button.list-chip-remove").ClickAsync();
        clock.Advance(Announcer.SettleDelay);

        var moves = JSInterop.Invocations
            .Where(i => i.Identifier == "Blazor._internal.domWrapper.focus")
            .Select(i => ((ElementReference)i.Arguments[0]!).Id)
            .ToList();

        // BEFORE the index, so a lost intent fails as a focus measurement and not as an
        // ArgumentOutOfRangeException out of moves[^1]. This is the only test that drives the intent
        // through a real page, and the component's own comment cites it as holding that claim, so a
        // crash here would read as a broken test rather than as the regression it is.
        Assert.NotEmpty(moves);

        Assert.Equal(cut.Find("p.list-chips-none").GetAttribute("blazor:elementreference"), moves[^1]);
    }

    /// <remarks>
    /// The component instance is reused when the router moves between series, and delivered announcer text
    /// never expires, so the first series' removal sentence would sit in the polite region under the second
    /// series' heading. The page clears what it was handed when it takes a new slug, as the movies page does.
    /// </remarks>
    [Fact]
    public async Task AListSentenceFromOneSeriesDoesNotSurviveIntoTheNext()
    {
        var (cut, clock) = At(AnnouncerTestExtensions.ShowAddress, InChristmas("series", AnnouncerTestExtensions.ShowSlug));
        var spoken = Services.GetRequiredService<Announcer>();

        await cut.Find("button.list-chip-remove").ClickAsync();
        clock.Advance(Announcer.SettleDelay);
        Assert.Equal(ListChoices.RemovedFrom("Christmas"), spoken.StatusText);

        Services.GetRequiredService<NavigationManager>().NavigateTo("/tv/" + AnnouncerTestExtensions.BareShowSlug);
        await cut.InvokeAsync(() => { });
        clock.Advance(Announcer.SettleDelay);

        Assert.Equal(string.Empty, spoken.StatusText);
    }

    /// <remarks>
    /// A COLD arrival: the page arms "Loading series", then the series lands. The loading line is taken
    /// back once, and from then on the page's own re-renders leave the region alone -- so a chip pressed
    /// afterwards is still heard. Both halves are here because they are the two edges of the
    /// loadingAnnounced flag: never reset, and the page would wipe the sentence it was just handed.
    /// </remarks>
    [Fact]
    public async Task ALoadingLineIsTakenBackOnceAndTheNextSentenceSurvivesTheRerender()
    {
        var (clock, stub) = this.AddAnnouncerAndCatalog(AnnouncerTestExtensions.ColdResponder(CatalogOutcome.Ready));
        var json = AnnouncerTestExtensions.SeriesFiles.Single(f => f.Slug == AnnouncerTestExtensions.ShowSlug).Json;
        stub.Serves(StubCatalog.Series(AnnouncerTestExtensions.ShowSlug), StubCatalog.JsonAfterYielding(json));
        Storage.Json = InChristmas("series", AnnouncerTestExtensions.ShowSlug);

        var cut = this.RenderAppAt(AnnouncerTestExtensions.ShowAddress);
        var spoken = Services.GetRequiredService<Announcer>();

        cut.WaitForElement("button.list-chip-remove");
        await cut.InvokeAsync(() => { });
        clock.Advance(Announcer.SettleDelay);
        Assert.Equal(string.Empty, spoken.StatusText);

        await cut.Find("button.list-chip-remove").ClickAsync();
        clock.Advance(Announcer.SettleDelay);

        Assert.Equal(ListChoices.RemovedFrom("Christmas"), spoken.StatusText);
    }

    /// <remarks>
    /// <b>The page half of the refusal seam, on BOTH pages.</b> <c>ListChoices</c> hands a refused name to
    /// the page through Warned and has no announcer; a page that dropped the attribute or its handler would
    /// leave the refusal visible beside the box and unspoken, with every component test green. The
    /// ASSERTIVE channel is asserted and the polite one is asserted silent: the reader is not on the box
    /// the sentence describes, having pressed a button, so a sentence that only appeared in a status
    /// region would be read late, if at all.
    /// </remarks>
    [Theory]
    [InlineData(AnnouncerTestExtensions.FilmAddress)]
    [InlineData(AnnouncerTestExtensions.ShowAddress)]
    public async Task ARefusedListNameOnARecordPageIsSpokenOnTheAssertiveChannel(string address)
    {
        var (cut, clock) = At(address, TwoLists);

        await cut.Find("button.list-add").ClickAsync();
        await cut.Find("button.list-make-add").ClickAsync();
        clock.Advance(Announcer.SettleDelay);

        var spoken = Services.GetRequiredService<Announcer>();

        Assert.Equal(MovieLibrary.Web.Pages.Lists.NeedsAName, spoken.AlertText);
        Assert.Equal(string.Empty, spoken.StatusText);
    }

    /// <remarks>
    /// And the polite half of the same panel, so the two handlers cannot be swapped without a test noticing:
    /// a list made from the record is a statement of fact and waits its turn.
    /// </remarks>
    [Theory]
    [InlineData(AnnouncerTestExtensions.FilmAddress)]
    [InlineData(AnnouncerTestExtensions.ShowAddress)]
    public async Task AListMadeOnARecordPageIsSpokenOnThePoliteChannel(string address)
    {
        var (cut, clock) = At(address, TwoLists);

        await cut.Find("button.list-add").ClickAsync();
        await cut.Find("input.list-name").InputAsync(new ChangeEventArgs { Value = "Noir" });
        await cut.Find("button.list-make-add").ClickAsync();
        clock.Advance(Announcer.SettleDelay);

        var spoken = Services.GetRequiredService<Announcer>();

        Assert.Equal(ListChoices.MadeAndAdded("Noir"), spoken.StatusText);
        Assert.Equal(string.Empty, spoken.AlertText);
    }

    /// <remarks>
    /// <b>Two callbacks, one utterance, in an order the reader can use.</b> A list made whose membership
    /// write is refused fires <c>Refused</c> and <c>Warned</c> inside one handler. The assertive channel
    /// accumulates, so the two sentences are delivered together after the settle delay -- and that rests
    /// on a single call site, so a channel that became latest-wins would lose the cause while every
    /// component test stayed green. The fact comes first ("was made, but this title was not added") and the
    /// generic storage sentence second: thirty-odd words of prose must not precede the news.
    /// </remarks>
    [Theory]
    [InlineData(AnnouncerTestExtensions.FilmAddress)]
    [InlineData(AnnouncerTestExtensions.ShowAddress)]
    public async Task AListMadeButNotFiledIsSpokenAsBothSentencesWithTheFactFirst(string address)
    {
        var (cut, clock) = At(address, TwoLists);

        await cut.Find("button.list-add").ClickAsync();
        await cut.Find("input.list-name").InputAsync(new ChangeEventArgs { Value = "Noir" });
        Storage.RefuseAfterNextWrite();
        await cut.Find("button.list-make-add").ClickAsync();
        clock.Advance(Announcer.SettleDelay);

        var spoken = Services.GetRequiredService<Announcer>();
        var fact = spoken.AlertText.IndexOf(ListChoices.MadeButNotAdded("Noir"), StringComparison.Ordinal);
        var cause = spoken.AlertText.IndexOf(FavoriteButton.CouldNotSave, StringComparison.Ordinal);

        Assert.True(fact >= 0, spoken.AlertText);
        Assert.True(cause >= 0, spoken.AlertText);
        Assert.True(fact < cause, spoken.AlertText);
        Assert.Equal(string.Empty, spoken.StatusText);
    }
}
