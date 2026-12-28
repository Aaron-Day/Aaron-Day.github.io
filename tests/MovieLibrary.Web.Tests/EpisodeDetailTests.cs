using Bunit;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.Extensions.DependencyInjection;
using MovieLibrary.Web.Components;
using MovieLibrary.Web.Pages;
using MovieLibrary.Web.Services;

namespace MovieLibrary.Web.Tests;

/// <summary>
/// One episode's page: its five states, the two addresses that reach it, and what it may and may not claim.
/// <para>
/// <b>FIVE STATES AND NOT FOUR.</b> Loading, Failed, Ready with the episode, Ready with a series that does
/// not list it, and Ready with no series at all. The last two share a heading and differ in their sentence,
/// because the RECOVERY differs: a reader whose series exists can step back to it, and a reader whose series
/// does not has nowhere on this site to be sent. Collapsing Failed into either of them would print "Episode
/// not found" beside a Try again button, which is a page saying the address is wrong and offering to fetch
/// it again.
/// </para>
/// <para>
/// Rendered through <c>App</c>, like the rest of this suite: the live regions, the landmarks and the nav
/// live in MainLayout, so a page rendered on its own is missing most of what it is judged against.
/// </para>
/// <para>
/// THE OWNER'S MARKS ARE IN THE FRAME, and only on a PLACED episode. The heart and the ten stars sit at
/// the foot of <c>.episode-still-frame</c>, which is where both record pages put them; a row the build
/// could not place has no identity to save a mark against, so it carries neither. The assertions are in
/// "the owner's own marks" below.
/// </para>
/// </summary>
public class EpisodeDetailTests : BunitContext
{
    /// <summary>The focus helper the Failed state calls, which is the page's only interop.</summary>
    private const string FocusHelper = "movieLibrary.focusIfUnmoved";

    /// <summary>The built-in focus call <c>PageFocus.Outright</c> makes, which the helper above is not.</summary>
    private const string BuiltInFocus = "Blazor._internal.domWrapper.focus";

    public EpisodeDetailTests() => JSInterop.Mode = JSRuntimeMode.Loose;

    private void FocusHelperAnswers(bool moved) =>
        JSInterop.Setup<bool>(FocusHelper, _ => true).SetResult(moved);

    private IRenderedComponent<MovieLibrary.Web.App> At(
        string address, CatalogOutcome catalog = CatalogOutcome.Ready)
    {
        this.AddAnnouncer(catalog);
        return this.RenderAppAt(address);
    }

    /// <summary>
    /// A COLD arrival: the series index is fetched asynchronously, so a render commits while the page is
    /// still loading and the announcement branch is reached.
    /// </summary>
    /// <remarks>
    /// <b>This is the arrival the not-found state really has.</b> A reader who follows a list row to an
    /// episode a re-cut series no longer carries has never fetched the series file, so the page renders
    /// Loading, focus lands on "Loading episode", and the heading changes under a reader standing on it.
    /// A warm arrival -- every arrival from the series page, because <c>CatalogService</c> caches
    /// <c>tv/{slug}.json</c> per slug -- is Ready on its first render and is <see cref="At"/>.
    /// </remarks>
    private (IRenderedComponent<MovieLibrary.Web.App> Cut, ManualTimeProvider Clock) Cold(string address)
    {
        var (clock, stub) = this.AddAnnouncerAndCatalog(
            AnnouncerTestExtensions.Responder(CatalogOutcome.Ready));
        stub.Serves(StubCatalog.Meta, AnnouncerTestExtensions.MetaResponder(CatalogOutcome.Ready));
        stub.Serves(StubCatalog.Shows, AnnouncerTestExtensions.ShowsAfterYielding());

        return (this.RenderAppAt(address), clock);
    }

    /// <summary>
    /// Waits for a cold arrival to have landed AND for the after-render that announces it to have run.
    /// </summary>
    /// <remarks>
    /// The flush is the part that matters, and <c>FilmDetailTests</c> records why at length: markup is
    /// published DURING a render batch while the <c>OnAfterRenderAsync</c> callbacks run at the END of the
    /// same dispatcher work item, so a heading assertion can pass while the announcement has not been
    /// raised, and the clock advance that followed would run over an empty region.
    /// </remarks>
    private static async Task SettledAsync(IRenderedComponent<MovieLibrary.Web.App> cut, string heading)
    {
        cut.WaitForAssertion(() => Assert.Equal(heading, Heading(cut)));
        await cut.InvokeAsync(() => { });
    }

    private Announcer Spoken() => Services.GetRequiredService<Announcer>();

    /// <summary>The owner's saved state, for reading back what a press wrote.</summary>
    private PreferenceStore Store => Services.GetRequiredService<PreferenceStore>();

    /// <summary>The same storage instance the store writes through: <c>Writes</c> and <c>Refuse</c>.</summary>
    private FakePreferenceStorage Storage => Services.GetRequiredService<FakePreferenceStorage>();

    private static string Heading(IRenderedComponent<MovieLibrary.Web.App> cut) =>
        cut.Find("main h1").TextContent.Trim();

    private static string Sentence(IRenderedComponent<MovieLibrary.Web.App> cut) =>
        cut.Find(".episode-state p").TextContent.Trim();

    private static IReadOnlyList<string> Byline(IRenderedComponent<MovieLibrary.Web.App> cut) =>
        cut.FindAll(".episode-byline span").Select(e => e.TextContent.Trim()).ToList();

    private const string Pilot = "/tv/" + AnnouncerTestExtensions.ShowSlug + "/s1e1";

    /// <summary>
    /// The shared series file with one episode's title emptied, which is the shape TMDB returns for an
    /// episode that has not aired. <paramref name="was"/> is the title to blank, matched on its JSON literal.
    /// </summary>
    /// <remarks>
    /// <b>Scripted per test rather than put into the shared fixture</b>, which six suites read: an episode
    /// with no title in it would make the row assertions in <c>ShowDetailTests</c> read a fallback where they
    /// mean to read a record's own text, and the byline and marks assertions here address the Pilot by name.
    /// The remark on <c>AnnouncerTestExtensions.TheBureau</c> records the same decision for the empty season.
    /// <para>
    /// SHOWS.JSON YIELDS, so the arrival is a COLD one and the announcement branch is reached. That is the
    /// arrival an unaired episode really has: nothing links to it from a wall.
    /// </para>
    /// </remarks>
    private (IRenderedComponent<MovieLibrary.Web.App> Cut, ManualTimeProvider Clock) ColdWithBlankTitle(
        string address, string was)
    {
        var (clock, stub) = this.AddAnnouncerAndCatalog(
            AnnouncerTestExtensions.Responder(CatalogOutcome.Ready));
        stub.Serves(StubCatalog.Meta, AnnouncerTestExtensions.MetaResponder(CatalogOutcome.Ready));
        stub.Serves(StubCatalog.Shows, AnnouncerTestExtensions.ShowsAfterYielding());
        stub.Serves(
            StubCatalog.Series(AnnouncerTestExtensions.ShowSlug),
            StubCatalog.Json(Blanked(was)));

        return (this.RenderAppAt(address), clock);
    }

    /// <summary>The shared series file with one title emptied, and it must really have changed it.</summary>
    private static string Blanked(string was)
    {
        var json = AnnouncerTestExtensions.SeriesFiles
            .First(f => f.Slug == AnnouncerTestExtensions.ShowSlug).Json;

        var blanked = json.Replace($"\"t\":\"{was}\"", "\"t\":\"\"", StringComparison.Ordinal);

        // A replacement that matched nothing would leave the title in place and the test would assert the
        // fallback against a record that still has a name -- green for the wrong reason, and invisible.
        Assert.NotEqual(json, blanked);

        return blanked;
    }

    // ============================================================ what the page says about an episode

    /// <remarks>
    /// <b>Every fact is text and every one of them is in the file already.</b> The air date, the runtime,
    /// the still and the overview have been in <c>tv/{slug}.json</c> all along and only the number and the
    /// title were ever rendered.
    /// <para>
    /// THE RUNTIME COMES FROM <c>FilmText.Runtime</c>, which is why it reads "52m" and not "52 min". That
    /// class exists so a second copy of the format cannot diverge, and a page that invented a second
    /// spelling would read differently from every other runtime in the library.
    /// </para>
    /// <para>
    /// THE AIR DATE IS THE ISO STRING, AND THAT IS A CHANGE TO WHAT SHIPPED. This read "27 April 2015"
    /// until 2026-12-22, when the owner asked for <c>yyyy-MM-dd</c> on every surface -- told explicitly that
    /// it overrides the decision recorded in the code and that a screen reader reads "2015-04-27" as runs of
    /// digits and dashes, and he chose it anyway. <c>ShowText.AirDate</c> carries the argument and the cost.
    /// The literal is asserted here and the value now comes straight from the record, so what this pins is
    /// that the page prints the stored characters and nothing reformats them;
    /// <see cref="TheAirDateReadsTheSameWhateverCultureTheBrowserIsIn"/> is what says a reformat cannot
    /// creep back in under a culture this machine never runs.
    /// </para>
    /// <para>
    /// "In your library" IS THE LAST PART, as visible text. The literals are asserted rather than the
    /// page's own constants: a constant compared with itself is the assertion shape that has hidden seven
    /// defects on this branch.
    /// </para>
    /// </remarks>
    [Fact]
    public void ThePageNamesTheEpisodeAndPrintsEveryFactTheFileHolds()
    {
        var cut = At(Pilot);

        Assert.Equal("Pilot", Heading(cut));
        Assert.Equal(["Season 1, episode 1", "2015-04-27", "52m", "In your library"], Byline(cut));
        Assert.Equal("An agent comes home.", cut.Find(".episode-overview").TextContent.Trim());
    }

    /// <remarks>
    /// <b>TWO CULTURES, AND EACH IS HERE FOR A DIFFERENT REGRESSION.</b> The page now prints the record's
    /// own characters, which no culture can move -- so what this pins is that nothing reintroduces a parse
    /// and a reformat, and it has to be able to FAIL if one came back.
    /// <list type="bullet">
    /// <item><b>fr-FR moves the MONTH NAME.</b> It is the culture that caught the spelled form: French gives
    /// "27 avril 2015" where invariant and en-US both give "27 April 2015", so a date reformatted on
    /// CurrentCulture in the old pattern fails here and under neither of the cultures this project's two
    /// machines run.</item>
    /// <item><b>th-TH moves the YEAR.</b> Its default calendar is the Thai Buddhist one, so
    /// <c>ToString("yyyy-MM-dd", CurrentCulture)</c> renders 2015 as 2558 -- which is the ONLY way a
    /// reformat in the NEW pattern can show itself at all. Without this case a reintroduced
    /// parse-and-format would be invisible: "yyyy-MM-dd" has literal dashes, not the culture's date
    /// separator, so French and German print it exactly as invariant does.</item>
    /// </list>
    /// The project has already lost a deploy to a culture-dependent format, and
    /// <c>FilmDetailTests.TheMatchScoreReadsTheSameWhateverCultureTheBrowserIsIn</c> is the house pattern
    /// this follows.
    /// <para>
    /// The whole byline is compared rather than the date alone: the season-and-episode sentence and the
    /// runtime are formatted numbers on the same line and would be the next thing to drift.
    /// </para>
    /// </remarks>
    [Theory]
    [InlineData("fr-FR")]
    [InlineData("th-TH")]
    public void TheAirDateReadsTheSameWhateverCultureTheBrowserIsIn(string name)
    {
        using var culture = new CultureScope(name);

        var cut = At(Pilot);

        Assert.Equal(["Season 1, episode 1", "2015-04-27", "52m", "In your library"], Byline(cut));
    }

    /// <remarks>
    /// THE BYLINE IS IN THE STATE CONTAINER, as <c>.film-byline</c> and <c>.show-byline</c> both are. Put
    /// in the facts column instead it would leave the container holding nothing in the Ready state -- an
    /// empty focusable div kept alive for a rule -- and <c>.episode-state</c> would inherit none of
    /// app.css's paragraph rules, including the flex-basis that forces the failure sentence onto its own
    /// line at 320px (SC 1.4.10 Reflow).
    /// </remarks>
    [Fact]
    public void TheBylineIsTheStateContainersOwnParagraph()
    {
        var cut = At(Pilot);

        Assert.Single(cut.FindAll(".episode-state > p.episode-byline"));
        Assert.Empty(cut.FindAll(".episode-facts .episode-byline"));
    }

    /// <remarks>
    /// EVERY ROW IS GUARDED AND NONE OF THEM IS PADDED. Five of <c>EpisodeRecord</c>'s eight members are
    /// nullable and the unplaced row has all five null in practice. "Unknown" in place of a runtime would
    /// be the page stating that the library knows the answer is unknown, when what is true is that the
    /// record has no field for it. The fixture's "The Second" carries none of the five.
    /// </remarks>
    [Fact]
    public void AnEpisodeTheFileHoldsNothingElseAboutPrintsNothingElse()
    {
        var cut = At("/tv/" + AnnouncerTestExtensions.ShowSlug + "/s1e2");

        Assert.Equal("The Second", Heading(cut));
        Assert.Equal(["Season 1, episode 2", "In your library"], Byline(cut));
        Assert.Empty(cut.FindAll(".episode-overview"));
        Assert.Empty(cut.FindAll("img.episode-still"));
    }

    /// <remarks>
    /// The still is set dressing, which is the BACKDROP's ground for <c>alt=""</c> and not the poster's: a
    /// poster is empty-alt because the title is the h1 above it and a description would be the title twice,
    /// and a still is a frame of video, so that argument does not reach it. What does: the record carries
    /// no description of the still, so any alt would be fabricated from the title. The dimensions are the
    /// intrinsic size of a TMDB w300 still, which reserves the box before the CDN answers -- it matters
    /// most under magnification.
    /// </remarks>
    [Fact]
    public void TheStillIsDecorativeAndReservesItsBox()
    {
        var still = At(Pilot).Find("img.episode-still");

        Assert.Equal("", still.GetAttribute("alt"));
        Assert.Equal("300", still.GetAttribute("width"));
        Assert.Equal("169", still.GetAttribute("height"));
        Assert.Equal("lazy", still.GetAttribute("loading"));
        Assert.Equal("async", still.GetAttribute("decoding"));
    }

    /// <remarks>
    /// <b>THE FRAME EXISTS WHETHER OR NOT THERE IS A STILL, AND THAT IS THE WHOLE REASON IT HAS A
    /// PLACEHOLDER.</b> It is the containing block the favourite control is positioned against, so a
    /// frame inside the <c>@if</c> would make that control VANISH on every episode with no artwork and
    /// nothing would say so. The unplaced row is guaranteed to have no still, so the stillless state is
    /// this page's common state rather than its edge case.
    /// <para>
    /// <c>aria-hidden</c> GOES ON THE SPAN AND NEVER ON THE FRAME: on a placed episode the frame holds a
    /// focusable button, and an aria-hidden subtree containing a tabbable control is an SC 4.1.2 failure
    /// that axe catches only on a scan of a record with no still -- which is every record the browser
    /// gate's catalog holds.
    /// </para>
    /// </remarks>
    [Theory]
    [InlineData(Pilot, true)]
    [InlineData("/tv/" + AnnouncerTestExtensions.ShowSlug + "/s1e2", false)]
    public void TheFrameAndItsHiddenHeadingAreThereWithAStillAndWithout(string address, bool hasStill)
    {
        var cut = At(address);

        var frame = Assert.Single(cut.FindAll(".episode-still-frame"));
        Assert.Null(frame.GetAttribute("aria-hidden"));

        // FIRST IN THE FRAME, so it is read before the artwork it labels -- which costs nothing, because
        // the still is alt="". Both record pages carry the same two words at the same level.
        Assert.Equal("h2", frame.FirstElementChild!.LocalName);
        Assert.Equal("Your library", frame.FirstElementChild.TextContent.Trim());
        Assert.Contains("visually-hidden", frame.FirstElementChild.ClassList);

        Assert.Equal(hasStill, cut.FindAll("img.episode-still").Count == 1);

        var placeholder = cut.FindAll(".episode-still-placeholder");
        Assert.Equal(hasStill ? 0 : 1, placeholder.Count);
        if (!hasStill) Assert.Equal("true", placeholder[0].GetAttribute("aria-hidden"));
    }

    /// <remarks>
    /// An episode the owner does not have is reachable from the row that says "Missing", so it renders --
    /// and says so in words, in the slot the owned case uses. SC 1.4.1 forbids carrying the state by colour
    /// alone and SC 1.1.1 forbids leaving it to a glyph; a span that were ABSENT when false would make the
    /// reader infer it from silence, which is why both polarities are here.
    /// </remarks>
    [Fact]
    public void AnEpisodeTheOwnerDoesNotHaveSaysSoInTheByline()
    {
        var cut = At("/tv/" + AnnouncerTestExtensions.ShowSlug + "/s1e3");

        Assert.Equal("The Missing One", Heading(cut));
        Assert.Equal(["Season 1, episode 3", "Not in your library"], Byline(cut));
    }

    /// <remarks>
    /// The same section the film page gives the owner's own columns, with the same shape: a definition list,
    /// where the name of a field is the term and its value is the definition. Absent entirely when the
    /// episode has none, rather than an empty heading over nothing.
    /// <para>
    /// <b>THE ORDER AND THE DROPPED BLANKS ARE ASSERTED HERE AND NOT ONLY IN ExtraFieldsTests.</b> The page
    /// calling that helper is the thing this task added, and a page that reverted to <c>f.Episode.Ex</c>
    /// would leave every assertion in the helper's own suite green. The fixture's Pilot carries six entries
    /// of which two render: <c>Tape</c> has an empty VALUE, <c>Spine</c> a value of one SPACE, and the other
    /// two dropped pairs have an empty key and a key of one space. <c>Reel</c> and <c>Cut</c> are out of
    /// Ordinal order, so an unfiltered or unsorted page fails this -- and the spaced pairs are the ones a
    /// filter written on a LENGTH lets through, which is the filter the helper carried before Task 9.
    /// </para>
    /// <para>
    /// <c>@key</c> IS ON THE ROW WRAPPER, as it is on both record pages: Blazor then diffs a row by its own
    /// identity rather than by position, so a row that goes away stops re-labelling every row after it.
    /// </para>
    /// </remarks>
    [Fact]
    public void TheOwnersOwnFieldsAreListedWhenTheEpisodeHasThem()
    {
        var cut = At(Pilot);

        var list = Assert.Single(cut.FindAll("dl.facts"));

        Assert.Equal([("Cut", "Extended"), ("Reel", "2")],
                     list.QuerySelectorAll("div")
                         .Select(row => (row.QuerySelector("dt")!.TextContent.Trim(),
                                         row.QuerySelector("dd")!.TextContent.Trim())));

        // The heading above it, and it is a plain h2 in a plain div -- never a <section>, for the reason
        // the page's Overview block records one branch up.
        var section = cut.FindAll("div.page-section")
                         .Single(s => s.QuerySelector("h2")?.TextContent.Trim() == "Additional information");

        Assert.Same(list.ParentElement, section);

        // AND IT IS THE ART GRID'S NEXT SIBLING, at full width, never a third child of that grid and never
        // inside the facts column. The grid takes exactly two children: a third begins a new row below the
        // whole facts column, which would scatter this h2 away from the list it names. Asserted by
        // POSITION, because a section placed inside either box renders identically to a reader of the text.
        Assert.Same(cut.Find("div.episode-art").NextElementSibling, section);
        Assert.Empty(cut.FindAll(".episode-facts dl.facts"));
    }

    /// <remarks>
    /// An empty heading over nothing is worse than no section: a reader navigating by heading is sent to a
    /// landmark that holds no content. The fixture's "The Second" carries no fields of its own.
    /// </remarks>
    [Fact]
    public void AnEpisodeWithNoFieldsOfItsOwnHasNoSuchSection()
    {
        var cut = At("/tv/" + AnnouncerTestExtensions.ShowSlug + "/s1e2");

        Assert.Empty(cut.FindAll("dl.facts"));
        Assert.DoesNotContain("Additional information",
                              cut.Find("main").TextContent, StringComparison.Ordinal);
    }

    /// <remarks>A link and not a history button, so the way back works on a cold load.</remarks>
    [Fact]
    public void ThePageLinksBackToItsSeries()
    {
        var link = At(Pilot).Find("a.episode-series-link");

        Assert.Equal("tv/" + AnnouncerTestExtensions.ShowSlug, link.GetAttribute("href"));
        Assert.Contains("The Bureau", link.TextContent, StringComparison.Ordinal);
    }

    // ============================================================ the five states

    /// <remarks>
    /// <b>ONE HEADING FOR BOTH NOT-FOUND STATES AND TWO SENTENCES, because the recovery differs.</b> The
    /// heading is a claim about the ADDRESS in both, which is the house form -- <c>ShowDetail.NoSuchShow</c>
    /// and <c>FilmDetail.NoSuchFilm</c> both take it -- and neither offers a Try again: a link that rotted
    /// or a bookmark that outlived a rebuild is not a fetch that failed, and no number of retries resolves
    /// it.
    /// <para>
    /// <b>THE PAGE MAY NOT SAY WHY.</b> All it sees is a published series file with no such slot, which is
    /// equally produced by a re-cut, a TMDB renumbering, a withheld row, a different placement this build,
    /// or a rating saved against a key an older build wrote. Naming one would be a claim the page cannot
    /// stand behind.
    /// </para>
    /// <para>
    /// AND THE BACK-LINK IS OFFERED ONLY WHERE THE SERIES EXISTS. With no series behind the slug that link
    /// is a second not-found page, and offering it would turn one dead end into two.
    /// </para>
    /// </remarks>
    [Theory]
    [InlineData("/tv/the-bureau/s9e9", true)]
    [InlineData("/tv/the-bureau/s0e1", true)]
    [InlineData("/tv/the-bureau/rubbish", true)]
    [InlineData("/tv/the-bureau/unknown/no-such-row", true)]
    [InlineData("/tv/no-such-series/s1e1", false)]
    [InlineData("/tv/no-such-series/unknown/anything", false)]
    public void AnAddressThatNamesNoEpisodeGetsTheNotFoundState(string address, bool seriesExists)
    {
        var cut = At(address);

        Assert.Equal(EpisodeDetail.NotFoundHeading, Heading(cut));
        Assert.Equal("Episode not found", Heading(cut));
        Assert.Equal(
            seriesExists ? EpisodeDetail.NoSuchEpisode : ShowDetail.NoSuchShow,
            Sentence(cut));
        Assert.Empty(cut.FindAll("img.episode-still"));
        Assert.Empty(cut.FindAll(".episode-still-frame"));
        Assert.Empty(cut.FindAll("button.try-again"));
        Assert.Equal(seriesExists ? 1 : 0, cut.FindAll("a.episode-series-link").Count);
    }

    /// <remarks>
    /// <b>THE TRAP, NAMED.</b> <c>series.Value?.T ?? NotFoundHeading</c> is the expression the series page
    /// carries and the obvious thing to copy here, and it is wrong: <c>series.Value</c> is the SERIES, and
    /// it is non-null in exactly this state -- so the page would put "The Bureau" at the top of a page
    /// holding no episode at all. A confident, wrong title where the reader needs the one fact the page
    /// knows.
    /// </remarks>
    [Fact]
    public void TheHeadingOfAPageHoldingNoEpisodeIsNeverTheSeriesName()
    {
        var heading = Heading(At("/tv/the-bureau/s9e9"));

        Assert.False(heading.Contains("The Bureau", StringComparison.Ordinal),
            "The h1 reads \"" + heading + "\", which is the SERIES name, on a page that holds no episode. "
            + "series.Value is the series record and is non-null in the slot-absent state, so copying the "
            + "series page's `series.Value?.T ?? NotFoundHeading` puts a confident, wrong title over a page "
            + "whose one known fact is that this address names no episode.");
        Assert.Equal("Episode not found", heading);
    }

    /// <remarks>
    /// And the FAILURE, which is the one state that does offer the button. "Episode unavailable"
    /// deliberately does not say the episode does not exist: a failed fetch knows nothing at all about
    /// that, and <c>FilmDetail.razor</c> forbids the collapse in writing. A page that let
    /// <c>Found()</c> returning null stand for both would print "Episode not found" beside a Try again.
    /// </remarks>
    [Fact]
    public void AFailedFetchSaysSoAndOffersTryAgain()
    {
        FocusHelperAnswers(true);
        var cut = At(Pilot, CatalogOutcome.Failed);

        Assert.Equal(EpisodeDetail.UnavailableHeading, Heading(cut));
        Assert.Equal("Episode unavailable", Heading(cut));
        Assert.Equal(EpisodeDetail.CouldNotLoad, Sentence(cut));
        Assert.Equal(
            "This episode could not be loaded. Check your connection and try again.", Sentence(cut));
        Assert.NotNull(cut.Find("button.try-again"));

        // Nothing about the episode is claimed, and no back-link either: a failed fetch does not know
        // whether the series exists.
        Assert.Empty(cut.FindAll(".episode-still-frame"));
        Assert.Empty(cut.FindAll("a.episode-series-link"));
    }

    /// <summary>
    /// The series file served AFTER A YIELD, which is what a retry in a browser always is: a real fetch is
    /// never complete on return, so the retry's own loading render happens and arms <c>wasLoading</c>. A
    /// synchronous responder skips that render, and the not-found announcement this suite is here to pin
    /// would then be absent for a reason no browser can reproduce.
    /// </summary>
    private static Func<Task<HttpResponseMessage>> YieldingSeries() => StubCatalog.JsonAfterYielding(
        AnnouncerTestExtensions.SeriesFiles.First(f => f.Slug == AnnouncerTestExtensions.ShowSlug).Json);

    /// <summary>
    /// The page at <paramref name="address"/> with the series file scripted to FAIL first and then answer as
    /// <paramref name="then"/>, which is what a retry needs: responders are consumed in order and the last
    /// one repeats.
    /// </summary>
    private (IRenderedComponent<MovieLibrary.Web.App> Cut, ManualTimeProvider Clock, StubCatalog Stub)
        FailsThen(string address, Func<Task<HttpResponseMessage>> then)
    {
        FocusHelperAnswers(false);
        var (clock, stub) = this.AddAnnouncerAndCatalog(
            AnnouncerTestExtensions.Responder(CatalogOutcome.Ready));
        stub.Serves(StubCatalog.Meta, AnnouncerTestExtensions.MetaResponder(CatalogOutcome.Ready));
        stub.Serves(
            StubCatalog.Series(AnnouncerTestExtensions.ShowSlug),
            AnnouncerTestExtensions.SeriesResponder(AnnouncerTestExtensions.ShowSlug, CatalogOutcome.Failed),
            then);

        return (this.RenderAppAt(address), clock, stub);
    }

    /// <remarks>
    /// <b>THE RETRY'S OWN FOCUS DECISION, which no other test reaches.</b> <c>focusHeadingAfterRetry</c> is
    /// not copied from FilmDetail -- it reads <c>found is not null</c> where that page reads a record's
    /// value -- so it is new logic on this page. An episode: the Try again button the reader was standing on
    /// has gone, focus goes to the heading, and the heading's name is the report, so NOTHING is announced.
    /// The strings are literals: a constant compared with itself holds whatever it contains.
    /// </remarks>
    [Fact]
    public async Task ARetryThatFindsTheEpisodeMovesFocusToTheHeadingAndDoesNotAlsoAnnounce()
    {
        var (cut, clock, _) = FailsThen(
            Pilot, YieldingSeries());
        clock.Advance(Announcer.SettleDelay);
        Assert.Equal(
            "This episode could not be loaded. Check your connection and try again.", Spoken().AlertText);

        await cut.Find("button.try-again").ClickAsync(new());
        cut.WaitForAssertion(() => Assert.Equal("Pilot", Heading(cut)));
        await cut.InvokeAsync(() => { });
        clock.Advance(Announcer.SettleDelay);

        Assert.NotEmpty(JSInterop.Invocations[BuiltInFocus]);
        Assert.Equal("", Spoken().AlertText);
        Assert.Equal("", Spoken().StatusText);
    }

    /// <remarks>
    /// THE OTHER SIDE OF THE SAME CONDITION. A retry that succeeds against a series which does not list the
    /// slot is the address being wrong, not the retry working, so focus does NOT move and the heading is
    /// announced instead: <c>wasLoading</c> is true from the retry's own loading render. A page that moved
    /// focus here would say nothing, and the reader would never learn the episode does not exist.
    /// </remarks>
    [Fact]
    public async Task ARetryThatIsStillNotFoundAnnouncesTheHeadingAndDoesNotMoveFocus()
    {
        var (cut, clock, _) = FailsThen(
            "/tv/the-bureau/s9e9",
            YieldingSeries());
        clock.Advance(Announcer.SettleDelay);
        Assert.Equal(
            "This episode could not be loaded. Check your connection and try again.", Spoken().AlertText);

        await cut.Find("button.try-again").ClickAsync(new());
        cut.WaitForAssertion(() => Assert.Equal("Episode not found", Heading(cut)));
        await cut.InvokeAsync(() => { });
        clock.Advance(Announcer.SettleDelay);

        Assert.Equal("Episode not found", Spoken().StatusText);
        Assert.Equal("", Spoken().AlertText);
        Assert.Empty(JSInterop.Invocations[BuiltInFocus]);
    }

    /// <remarks>
    /// THE RE-ENTRANCY GUARD AND THE ATTRIBUTE THAT STANDS FOR IT. While a retry is in flight the button
    /// carries aria-disabled and not the disabled attribute, so a second click still arrives and must not
    /// start a second fetch.
    /// </remarks>
    [Fact]
    public async Task ASecondClickWhileARetryIsInFlightIsIgnored()
    {
        var (cut, _, stub) = FailsThen(Pilot, StubCatalog.NeverAnswers());
        var path = StubCatalog.Series(AnnouncerTestExtensions.ShowSlug);
        Assert.Equal(1, stub.RequestsFor(path));

        // NOT AWAITED: the retry's fetch never answers, so the handler's task never completes and awaiting
        // the click would hang the test.
        var first = cut.Find("button.try-again").ClickAsync(new());
        Assert.Equal("true", cut.Find("button.try-again").GetAttribute("aria-disabled"));
        Assert.Equal(2, stub.RequestsFor(path));

        await cut.Find("button.try-again").ClickAsync(new());
        Assert.Equal(2, stub.RequestsFor(path));
        Assert.False(first.IsCompleted);
    }

    /// <remarks>
    /// <b>A RETRY THAT LANDS AFTER THE READER HAS MOVED ON MUST NOT WRITE ITS SERIES OVER HIS.</b> The
    /// series fetch fails, he presses Try again, and before it resolves he goes BACK to an episode of
    /// another series -- Back is the only route out that keeps this component alive, because the failed
    /// state renders no back-link and a nav link disposes it. CatalogService caches tv/{slug}.json per slug, so the new
    /// address's fetch finishes while the retry is still held, and the retry's continuation then had
    /// nothing stopping it from assigning the OLD series and recomputing the episode against the NEW route
    /// parameters: one series' episode under another's address, with the back-link pointing at the wrong
    /// one.
    /// <para>
    /// The guard cannot be on <c>fetched</c>, which is what made this worth a test. OnParametersSetAsync
    /// keeps <c>fetched</c> level with the address, so by the time the stale retry lands the two agree and
    /// a <c>fetched</c> check passes. The retry compares against the slug IT was issued for.
    /// </para>
    /// <para>
    /// The expected heading is a literal from the other series' fixture, so a page showing the wrong
    /// episode fails on the words a reader would see.
    /// </para>
    /// </remarks>
    [Fact]
    public async Task ARetryThatLandsAfterTheReaderHasReachedAnotherSeriesIsDiscarded()
    {
        var gate = new StubCatalog.Gate();
        var (cut, _, _) = FailsThen(Pilot, gate.Holding(YieldingSeries()));

        // NOT AWAITED: the retry's fetch is held open, so the handler's task does not complete here.
        var retry = cut.Find("button.try-again").ClickAsync(new());

        cut.Services.GetRequiredService<NavigationManager>()
            .NavigateTo("/tv/" + AnnouncerTestExtensions.UncertainShowSlug + "/s1e1");

        Assert.Equal("Owned One", Heading(cut));

        gate.Open();
        await retry;

        Assert.Equal("Owned One", Heading(cut));
        Assert.Equal(
            "tv/" + AnnouncerTestExtensions.UncertainShowSlug,
            cut.Find("a.episode-series-link").GetAttribute("href"));
    }

    /// <remarks>
    /// The loading copy, with the ellipsis CHARACTER rather than three full stops, which the other two
    /// record pages also carry.
    /// </remarks>
    [Fact]
    public void TheLoadingStateSaysSoAndOffersNoButton()
    {
        var cut = At(Pilot, CatalogOutcome.NeverCompletes);

        Assert.Equal(EpisodeDetail.LoadingVisible, Heading(cut));
        Assert.Equal("Loading episode…", Heading(cut));
        Assert.Equal(EpisodeDetail.LoadingVisible, Sentence(cut));
        Assert.Empty(cut.FindAll("button.try-again"));
    }

    /// <remarks>
    /// ONE STABLE CONTAINER AND ONE PARAGRAPH IN EVERY STATE, never sibling branches that swap nodes:
    /// replacing the node would destroy the one a screen reader's virtual cursor may be sitting on while
    /// the episode loads. The fourth state's paragraph is the episode's own BYLINE rather than a sentence,
    /// which is why the container can be the same element throughout without an empty paragraph anywhere.
    /// </remarks>
    [Theory]
    [InlineData(CatalogOutcome.NeverCompletes)]
    [InlineData(CatalogOutcome.Failed)]
    [InlineData(CatalogOutcome.Ready)]
    public void OneStableContainerHoldsTheStateInEveryState(CatalogOutcome outcome)
    {
        FocusHelperAnswers(true);
        var cut = At(Pilot, outcome);

        var container = Assert.Single(cut.FindAll(".episode-state"));
        Assert.Equal("-1", container.GetAttribute("tabindex"));
        Assert.Single(cut.FindAll(".episode-state > p"));
    }

    /// <remarks>
    /// SC 2.4.2 Page Titled, Level A, with the exact strings. The title is built from the heading, so a
    /// state whose heading changed and whose title did not would be a tab saying one thing and a page
    /// saying another.
    /// </remarks>
    [Theory]
    [InlineData(Pilot, "Pilot - Film and TV library")]
    [InlineData("/tv/the-bureau/s9e9", "Episode not found - Film and TV library")]
    public void TheDocumentTitleIsTheHeadingAndTheSiteName(string address, string expected)
    {
        // The services first and the HeadOutlet second: bUnit seals its provider the moment anything is
        // resolved from it, which rendering does.
        this.AddAnnouncer();
        var head = Render<Microsoft.AspNetCore.Components.Web.HeadOutlet>();

        Assert.NotNull(this.RenderAppAt(address));
        head.WaitForAssertion(() => Assert.Equal(expected, head.Find("title").TextContent));
    }

    /// <remarks>
    /// <b>THE OWNER'S FALLBACK OF 2026-12-22, ON ALL THREE SURFACES THIS ONE STRING FEEDS.</b> A record with
    /// a blank title emptied the h1, emptied the browser-tab title and made the arrival announce nothing --
    /// three failures from one expression, because the h1, the <c>PageTitle</c> and <c>Announcer.Status</c>
    /// all read <c>Heading</c>. No episode in the owner's catalogue is blank today; TMDB returns an empty
    /// name for an episode that has not aired, the pipeline writes the name straight through, and nothing
    /// between them refuses it.
    /// <para>
    /// It is "Episode 4" and NOT "Episode not found": the episode was found, and the page may not claim the
    /// opposite of what it knows. Not the series name either -- that would be a confident, wrong title.
    /// </para>
    /// </remarks>
    [Fact]
    public async Task AnEpisodeWithNoTitleIsStillNamedOnTheHeadingAndInTheAnnouncement()
    {
        var (cut, clock) = ColdWithBlankTitle("/tv/" + AnnouncerTestExtensions.ShowSlug + "/s1e4", "The Fourth");

        await SettledAsync(cut, "Episode 4");
        clock.Advance(Announcer.SettleDelay);

        Assert.Equal("Episode 4", Heading(cut));
        Assert.Equal("Episode 4", Spoken().StatusText);
        Assert.Equal("", Spoken().AlertText);

        // AND THE PAGE IS THE EPISODE'S, not the not-found state: the byline is there and the sentence is not.
        Assert.Contains("Season 1, episode 4", Byline(cut));
        Assert.DoesNotContain(EpisodeDetail.NoSuchEpisode, cut.Markup, StringComparison.Ordinal);
    }

    /// <remarks>
    /// <b>The bucket's half, and it carries NO NUMBER.</b> A row's number in season 0 is assigned in name
    /// order among the strays and renumbers whenever any of them is placed, so "Episode 1" on this page would
    /// be a different row's name at the next build -- silently, in the one string a reader would trust. The
    /// address is the slug of the row's own name, and <c>EpisodeCode.RowSlug</c> already answers "episode"
    /// for a blank one, which is how this page is reachable at all.
    /// </remarks>
    [Fact]
    public async Task AnUnplacedRowWithNoTitleIsNamedByItsStateAndNeverByItsBucketNumber()
    {
        var (cut, clock) = ColdWithBlankTitle(
            "/tv/" + AnnouncerTestExtensions.ShowSlug + "/unknown/episode", "A Row That Matched Nothing");

        await SettledAsync(cut, "Unplaced episode");
        clock.Advance(Announcer.SettleDelay);

        Assert.Equal("Unplaced episode", Heading(cut));
        Assert.Equal("Unplaced episode", Spoken().StatusText);

        // The row's own bucket number is 1 in this fixture, and it appears nowhere in the name.
        Assert.DoesNotContain("1", Heading(cut), StringComparison.Ordinal);

        // It IS the unplaced page: the sentence that says why there is no number here is on it.
        Assert.Contains(EpisodeDetail.UnplacedSentence, cut.Markup, StringComparison.Ordinal);
    }

    /// <remarks>
    /// The tab, which is the surface a reader never sees change and is the one most easily left behind: a
    /// title of " - Film and TV library" names nothing at all and fails SC 2.4.2 Page Titled.
    /// </remarks>
    [Fact]
    public void TheDocumentTitleCarriesTheFallbackToo()
    {
        var (clock, stub) = this.AddAnnouncerAndCatalog(
            AnnouncerTestExtensions.Responder(CatalogOutcome.Ready));
        Assert.NotNull(clock);
        stub.Serves(StubCatalog.Meta, AnnouncerTestExtensions.MetaResponder(CatalogOutcome.Ready));
        stub.Serves(StubCatalog.Series(AnnouncerTestExtensions.ShowSlug), StubCatalog.Json(Blanked("The Fourth")));

        var head = Render<Microsoft.AspNetCore.Components.Web.HeadOutlet>();

        Assert.NotNull(this.RenderAppAt("/tv/" + AnnouncerTestExtensions.ShowSlug + "/s1e4"));
        head.WaitForAssertion(
            () => Assert.Equal("Episode 4 - Film and TV library", head.Find("title").TextContent));
    }

    // ============================================================ the trust condition, and the bucket

    /// <remarks>
    /// <b>The trust condition the series page already applies to its list, seen from the other side.</b> A
    /// series whose match scored below <c>MatchScorer.AcceptThreshold</c> may carry a DIFFERENT series'
    /// episode list, so the series page lists only the episodes the owner has. A page for an unowned
    /// episode of such a series would print TMDB's facts on the authority of a match nobody trusts, so
    /// there is no such page -- and it is the not-found state and not a failure, because no retry changes
    /// what the match scored.
    /// <para>
    /// "a-doubtful-series" is mc 0.55 with season 1 holding e:1 "Owned One" owned and e:2 "Never Had This"
    /// unowned, so one address either side of the condition is in front of it.
    /// </para>
    /// </remarks>
    [Fact]
    public void AnUntrustedSeriesHasPagesForWhatTheOwnerHasAndNothingElse()
    {
        var owned = At("/tv/" + AnnouncerTestExtensions.UncertainShowSlug + "/s1e1");

        Assert.Equal("Owned One", Heading(owned));
        Assert.Contains("In your library", Byline(owned));

        using var other = new BunitContext();
        other.JSInterop.Mode = JSRuntimeMode.Loose;
        other.AddAnnouncer();

        var unowned = other.RenderAppAt("/tv/" + AnnouncerTestExtensions.UncertainShowSlug + "/s1e2");

        Assert.Equal("Episode not found", Heading(unowned));
        Assert.Equal(EpisodeDetail.NoSuchEpisode, Sentence(unowned));
    }

    /// <remarks>
    /// A TRUSTED series' unowned episode DOES have a page, which is the other half of the condition and the
    /// test that fails if the guard is dropped to "owned only". Without it the condition above is met by a
    /// page that refuses every unowned episode in the library.
    /// </remarks>
    [Fact]
    public void ATrustedSeriesHasPagesForEpisodesTheOwnerDoesNotHave()
    {
        var cut = At("/tv/" + AnnouncerTestExtensions.ShowSlug + "/s1e3");

        Assert.Equal("The Missing One", Heading(cut));
        Assert.Single(cut.FindAll(".episode-still-frame"));
    }

    /// <remarks>
    /// <b>An unplaced row is addressed by a slug of its own NAME</b>, because the bucket's numbers are
    /// assigned in name order among the strays and renumber whenever any of them is placed: an address
    /// built on one would rot silently into a different episode. The page says so, because the reader can
    /// see there is no number and no rating here and nothing else would tell him why.
    /// <para>
    /// There is no slot part in the byline at all -- season 0 is not a season, and "Season 0, episode 2"
    /// would read as the one before the first.
    /// </para>
    /// </remarks>
    [Fact]
    public void AnUnplacedRowHasAPageThatSaysWhyItHasNoNumber()
    {
        var cut = At("/tv/" + AnnouncerTestExtensions.ShowSlug + "/unknown/a-row-that-matched-nothing");

        Assert.Equal("A Row That Matched Nothing", Heading(cut));
        Assert.Contains(EpisodeDetail.UnplacedSentence, cut.Markup, StringComparison.Ordinal);
        Assert.Equal(["In your library"], Byline(cut));
        Assert.Single(cut.FindAll(".episode-still-frame"));
    }

    /// <remarks>
    /// <b>Two strays can have addresses that cannot be told apart, and only ONE of them can ever be
    /// placed</b>: the store's claim is the row NAME and the reader rejects two overrides claiming one row.
    /// So the page a reader lands on says the address is shared, which is the only warning available before
    /// he tries to correct the wrong one.
    /// <para>
    /// <b>The sentence does not say "the same name", because that is false of nearly every collision.</b>
    /// <c>RowSlug</c> folds case, punctuation, accents and a year's brackets, so "Pilot (2015)" and
    /// "Pilot 2015" share an address while differing in name. The fixture's pair is exactly that shape --
    /// one row with a final exclamation mark and one without -- and the collision is ASSERTED here rather
    /// than assumed, because a fixture whose two rows stopped colliding would leave this green over a page
    /// that never rendered the sentence.
    /// </para>
    /// <para>
    /// AND THE FIRST MATCH IN READING ORDER WINS, which is why the names differ: the page resolves the row
    /// through the same <c>EpisodeOrder.Sorted</c> the series page lists the bucket by, so "first" means
    /// the first as the reader sees them and not the first the build happened to write.
    /// </para>
    /// </remarks>
    [Fact]
    public void AnUnplacedRowWhoseAddressIsSharedSaysSoOnThePage()
    {
        Assert.Equal(EpisodeCode.RowSlug("Another Stray Row"), EpisodeCode.RowSlug("Another Stray Row!"));

        var cut = At("/tv/" + AnnouncerTestExtensions.ShowSlug + "/unknown/another-stray-row");

        Assert.Equal("Another Stray Row", Heading(cut));
        Assert.Contains(EpisodeDetail.SharedNameSentence, cut.Markup, StringComparison.Ordinal);
    }

    /// <remarks>
    /// And a stray whose address nothing else shares does NOT carry the warning. Without this the sentence
    /// could be unconditional and the test above would not notice.
    /// </remarks>
    [Fact]
    public void AnUnplacedRowWhoseAddressIsItsOwnCarriesNoSharedAddressWarning()
    {
        var cut = At("/tv/" + AnnouncerTestExtensions.ShowSlug + "/unknown/a-row-that-matched-nothing");

        // The positive control: this is the unplaced page, so the silence below is about a page that exists.
        Assert.Equal("A Row That Matched Nothing", Heading(cut));
        Assert.Contains("it has no number here", cut.Markup, StringComparison.Ordinal);
        Assert.DoesNotContain(EpisodeDetail.SharedNameSentence, cut.Markup, StringComparison.Ordinal);
    }

    /// <remarks>
    /// <b>THE COPY, AS LITERALS.</b> The tests above compare the page with the constants, which holds
    /// whatever a constant says. The shared-address sentence is the one the ruling corrected: "has the same
    /// name" is false of nearly every collision, because <c>RowSlug</c> folds case, accents and brackets, and
    /// a revert to that wording would pass every assertion that names the constant.
    /// </remarks>
    [Fact]
    public void TheThreeSentencesSayWhatTheyAreMeantToSay()
    {
        Assert.Equal("No episode in this series has this address.", EpisodeDetail.NoSuchEpisode);
        Assert.Equal(
            "The build could not place this episode in a season, so it has no number here and no rating of its own.",
            EpisodeDetail.UnplacedSentence);
        Assert.Equal(
            "Another unplaced row in this series has an address that cannot be told apart from this one, so "
            + "this page may be either of them. Only one of the two can be placed; the build reports the other "
            + "in its review queue.",
            EpisodeDetail.SharedNameSentence);
        Assert.DoesNotContain("same name", EpisodeDetail.SharedNameSentence, StringComparison.Ordinal);
    }

    /// <remarks>
    /// A PLACED episode carries neither sentence: both are about the bucket, and an episode with a number
    /// has a stable address and a key of its own.
    /// </remarks>
    [Fact]
    public void APlacedEpisodeCarriesNeitherBucketSentence()
    {
        var cut = At(Pilot);
        var markup = cut.Markup;

        // The positive control: an episode was rendered, so the absences below are about a real page.
        Assert.Equal("Pilot", Heading(cut));
        Assert.DoesNotContain(EpisodeDetail.UnplacedSentence, markup, StringComparison.Ordinal);
        Assert.DoesNotContain(EpisodeDetail.SharedNameSentence, markup, StringComparison.Ordinal);
    }

    // ============================================================ the owner's own marks

    /// <remarks>
    /// <b>BOTH MARKS ARE INSIDE THE FRAME AND BOTH ARE DIRECT CHILDREN OF IT, which is the whole
    /// placement.</b> For the HEART the containing block is what matters -- it is <c>position: absolute</c>
    /// and anywhere inside the frame would position it the same -- but the STARS are ordinary in-flow
    /// content, so placing either after the frame instead would put them in the first column of
    /// <c>.episode-art</c>'s SECOND row, a screen below the facts column. The children are named in order
    /// rather than counted: a control that fell out of the frame into the page body would otherwise pass,
    /// and so would one that vanished from the page entirely.
    /// <para>
    /// <b>WITH A STILL AND WITHOUT, because the stillless case is this page's common one.</b> Most
    /// episodes in the live catalog carry no artwork, and a frame placed inside the <c>@if</c> would take
    /// both controls with it on every one of them with nothing saying so. The second row is the episode
    /// whose record holds no <c>s</c>.
    /// </para>
    /// <para>
    /// <b>And the <c>aria-hidden</c> stays OFF the frame</b>, because the frame now holds a focusable
    /// button: an aria-hidden subtree containing a tabbable control is SC 4.1.2, and moving the
    /// placeholder's own attribute up to the wrapper is the natural instinct.
    /// </para>
    /// </remarks>
    [Theory]
    [InlineData(Pilot, "img")]
    [InlineData("/tv/" + AnnouncerTestExtensions.ShowSlug + "/s1e2", "span")]
    public void APlacedEpisodeCarriesTheHeartAndTheStarsInsideItsFrame(string address, string artwork)
    {
        var cut = At(address);
        var frame = cut.Find(".episode-still-frame");

        Assert.Equal(
            ["h2", artwork, "button", "fieldset"],
            frame.Children.Select(c => c.LocalName).ToList());

        Assert.NotNull(frame.QuerySelector(":scope > button.tile-fav"));
        Assert.NotNull(frame.QuerySelector(":scope > fieldset.rating"));
        Assert.Null(frame.GetAttribute("aria-hidden"));

        // THE SELECTORS ARE THE COMPONENTS' OWN. The heart renders class="tile-fav" on the walls and on
        // both record pages, and the group renders <fieldset class="rating"> with a .rating-options row --
        // there is no ".favorite" and no ".rating-stars" anywhere in this app, and a test written against
        // either would pass over a page with no marks on it at all.
        Assert.NotNull(frame.QuerySelector("fieldset.rating .rating-options"));

        // TEN, because the loop runs 1..TitlePreference.MaxRating and the store pins MaxRating at 10. The
        // number is a literal: ten is what a reader counts on screen, and reading it off the constant the
        // control loops over would be the same expression on both sides of the assertion.
        Assert.Equal(10, frame.QuerySelectorAll("fieldset.rating input[type=radio]").Length);

        // THE LEGEND IS THE GROUP'S ACCESSIBLE NAME and a screen reader reads it with every option, which
        // is why the options carry only their digit. Clipped, not deleted: see RatingChoice's own comment.
        Assert.Equal("Your rating out of 10", frame.QuerySelector("fieldset.rating legend")!.TextContent.Trim());
    }

    /// <remarks>
    /// <b>THE HEART'S NAME CARRIES NO YEAR HERE, AND THAT IS CORRECT RATHER THAN MISSING.</b> The only year
    /// this page can reach is the SERIES' first year, so passing it would name this control
    /// "Favorite, Pilot, 2015" for an episode that may have aired years later -- a claim the page cannot
    /// stand behind, in the one string a screen reader uses to tell one control from another. The walls
    /// need the year because sixty controls all called "Favorite" are useless in a controls list; a page
    /// about ONE episode holds exactly one of these.
    /// <para>
    /// The name is a LITERAL and not <c>FavoriteButton.Name</c>: an expected side that calls the code under
    /// test is the assertion shape that has hidden seven defects on this branch.
    /// </para>
    /// </remarks>
    [Fact]
    public void TheHeartOnAnEpisodePageIsNamedWithoutAYear()
    {
        var cut = At(Pilot);
        var heart = cut.Find("button.tile-fav");

        Assert.Equal("Favorite, Pilot", heart.TextContent.Trim());

        // aria-pressed AS A STRING, both values rendered: Blazor emits a bool-valued attribute by presence,
        // so a bool here would make the unstarred state an ordinary button with no state in its name.
        Assert.Equal("false", heart.GetAttribute("aria-pressed"));
    }

    /// <remarks>
    /// <b>A row the build could not place carries NEITHER mark, and the reason is the key rather than the
    /// layout.</b> The bucket's numbers are assigned in name order among the strays and RENUMBER whenever
    /// any of them is placed, so a favourite saved against one would come back on a different row at the
    /// next build -- silently, and in the one direction nothing on the page could report. The frame is
    /// still there, because the frame is the artwork's box as well as the controls'.
    /// <para>
    /// <b>AND NEITHER DOES THE HIDDEN HEADING OVER THEM, since 2026-12-22.</b> "Your library" was
    /// unconditional while both controls were gated, so every unplaced row offered a reader navigating by
    /// heading an entry point to a section that was empty -- the rotor promised something the page did not
    /// have. A heading labelling nothing is worse than no heading. The FRAME still has no aria-hidden:
    /// putting one there would be the SC 4.1.2 failure the frame's own comment warns about, on the placed
    /// rows where it does hold a button.
    /// </para>
    /// </remarks>
    [Fact]
    public void AnUnplacedRowCarriesNeitherMarkAndNoHeadingOverTheGapTheyLeave()
    {
        var cut = At("/tv/" + AnnouncerTestExtensions.ShowSlug + "/unknown/a-row-that-matched-nothing");

        // The positive control: this is the unplaced page, rendered, so the absences below are about a page
        // that exists rather than about a page that never came up.
        Assert.Equal("A Row That Matched Nothing", Heading(cut));
        var frame = Assert.Single(cut.FindAll(".episode-still-frame"));
        Assert.Null(frame.GetAttribute("aria-hidden"));

        Assert.Empty(cut.FindAll("button.tile-fav"));
        Assert.Empty(cut.FindAll("fieldset.rating"));

        // The heading is gone with them, and the whole page is checked and not just the frame: moved
        // somewhere else on the page it would still be a heading over nothing.
        Assert.DoesNotContain(
            "Your library", cut.FindAll("h2").Select(h => h.TextContent.Trim()));

        // THE PLACED ROW IS THE OTHER HALF, and it is TheFrameAndItsHiddenHeadingAreThereWithAStillAndWithout
        // above, whose two cases are both placed: it asserts the h2 is the frame's FIRST child, with those
        // words, on an episode with a still and on one without. A gate written as "never" fails there. It is
        // not re-asserted here because a second render in one test would register the announcer twice into a
        // provider bUnit has already sealed.
    }

    /// <remarks>
    /// <b>THE HEART'S NAME IS "Favorite, " PLUS THE TITLE, so a blank title left it with nothing to tell it
    /// from any other control</b> -- on the one page where it is the owner's only mark, which makes SC 4.1.2
    /// Name, Role, Value the criterion and not a nicety. It takes the owner's fallback of 2026-12-22, the
    /// same words the heading above it carries, which is the NUMBERED form here: the control is rendered only
    /// where the mark key is non-null, and that is only a placed episode.
    /// </remarks>
    [Fact]
    public void TheHeartOnAnEpisodeWithNoTitleIsStillNamedByTheEpisode()
    {
        var (_, stub) = this.AddAnnouncerAndCatalog(
            AnnouncerTestExtensions.Responder(CatalogOutcome.Ready));
        stub.Serves(StubCatalog.Meta, AnnouncerTestExtensions.MetaResponder(CatalogOutcome.Ready));
        stub.Serves(StubCatalog.Series(AnnouncerTestExtensions.ShowSlug), StubCatalog.Json(Blanked("The Fourth")));

        var cut = this.RenderAppAt("/tv/" + AnnouncerTestExtensions.ShowSlug + "/s1e4");

        // The visually-hidden span IS the name: the component forbids aria-label, title and id, and its own
        // comment records why -- real text cannot drift out of step with an attribute nobody can see.
        Assert.Equal(
            "Favorite, Episode 4",
            cut.Find("button.tile-fav span.visually-hidden").TextContent.Trim());
    }

    /// <remarks>
    /// <b>The key is the series slug, a pipe and the slot, and the expected side SPELLS IT OUT.</b> Building
    /// it with <c>EpisodeCode.PreferenceKey</c> here would put the code under test on both sides of the
    /// assertion, which is exactly how a key that stopped being written at all would still pass.
    /// <para>
    /// The slug half comes from the ADDRESS and not from the record, and the two are different fields:
    /// <c>ShowRecord</c> carries a <c>Slug</c> and so does the <c>ShowSummary</c> in the index, and nothing
    /// in this app compares them. <c>PreferenceStore.CountInPublished</c> asks <c>EpisodeCode.SeriesOf</c>
    /// whether a key's series is still published and compares the answer with shows.json's own slugs, so
    /// the index spelling is the one every reader of this mark uses. The route slug IS that spelling:
    /// <c>CatalogService.GetShowAsync</c> matches the index on an exact ordinal comparison before it
    /// fetches anything. <see cref="AStarIsSavedUnderTheAddressSlugWhenTheRecordSpellsItsOwnDifferently"/>
    /// is the one that can tell the two apart.
    /// </para>
    /// </remarks>
    [Fact]
    public async Task AStarPressedOnAnEpisodePageIsSavedAgainstTheSeriesSlugAndTheSlot()
    {
        var cut = At(Pilot);

        await cut.Find("button.tile-fav").ClickAsync();

        Assert.Equal(1, Storage.Writes);
        Assert.Equal("true", cut.Find("button.tile-fav").GetAttribute("aria-pressed"));
        Assert.Contains("\"the-bureau|s1e1\"", Store.Export(), StringComparison.Ordinal);
        Assert.Contains("\"fav\":true", Store.Export(), StringComparison.Ordinal);
    }

    /// <remarks>
    /// <b>THE ONE FIXTURE THAT CAN TELL THE TWO SPELLINGS APART ON THIS PAGE, and without it a mutation
    /// swapping them survives.</b> The Bureau spells its record's slug and its address the same way, as
    /// every other address this class renders does, so either field passes everywhere else here. The
    /// rewrite below leaves the index saying "the-bureau" -- it has to, or the route would resolve to
    /// nothing -- while the record served at that address spells its own slug differently.
    /// <para>
    /// <b>IT IS AD HOC, AND NOT BECAUSE NOTHING ELSE DIVERGES.</b> Two shared fixtures already disagree
    /// with the index on purpose: <c>a-doubtful-series</c>'s record says "doubtful-series-record-spelling"
    /// and <c>an-unlisted-series</c>'s says "unlisted-series-record-spelling", and
    /// <c>ShowDetailTests</c> proves the series page and the bucket rows against exactly those two. Neither
    /// carries this claim: an episode page on <c>a-doubtful-series</c> would rest on the trust condition as
    /// well as on the spelling, since that series is in the uncertain band, and a failure would not say
    /// which of the two broke; <c>an-unlisted-series</c> holds a season-0 bucket and nothing else, and the
    /// bucket arm builds its key from the row's own name rather than from a season and an episode number,
    /// which is a different key and a different rule. A FIFTH shared series would instead move counts the
    /// walls and the index assert -- <c>showCount</c>, the one-row-per-confidence-band list, the tile
    /// totals. So the one render that needs the divergence makes it locally.
    /// </para>
    /// <para>
    /// <b>This test pins TWO claims against that one fixture: the star's saved key and the back-link.</b>
    /// The star is the first; the back-link assertion at the end is a separate claim, not part of the star,
    /// so a failure there is the series link and not the saved key. They share the test because the fixture
    /// is the expensive part (it rewrites the served record and renders the whole app), and the divergent
    /// slug is what both claims need.
    /// </para>
    /// <para>
    /// The address wins. A mark keyed off the record would be saved under a string the lists page can never
    /// match, because that page builds its published set from shows.json and asks
    /// <c>EpisodeCode.SeriesOf</c> against it: the row would count the episode as unpublished and read
    /// "0 titles" over a list the owner had filled. That is the defect the episode arm of
    /// <c>CountInPublished</c> was added to fix, reached by another route.
    /// </para>
    /// </remarks>
    [Fact]
    public async Task AStarIsSavedUnderTheAddressSlugWhenTheRecordSpellsItsOwnDifferently()
    {
        FocusHelperAnswers(false);
        var (_, stub) = this.AddAnnouncerAndCatalog(
            AnnouncerTestExtensions.Responder(CatalogOutcome.Ready));
        stub.Serves(StubCatalog.Meta, AnnouncerTestExtensions.MetaResponder(CatalogOutcome.Ready));
        stub.Serves(
            StubCatalog.Series(AnnouncerTestExtensions.ShowSlug),
            StubCatalog.Json(AnnouncerTestExtensions.SeriesFiles
                .First(f => f.Slug == AnnouncerTestExtensions.ShowSlug).Json
                .Replace("\"slug\":\"the-bureau\"", "\"slug\":\"a-different-spelling\"", StringComparison.Ordinal)));

        var cut = this.RenderAppAt(Pilot);

        await cut.Find("button.tile-fav").ClickAsync();

        // Literals on both counts: the address spelling is saved and the record spelling appears nowhere.
        Assert.Contains("\"the-bureau|s1e1\"", Store.Export(), StringComparison.Ordinal);
        Assert.DoesNotContain("a-different-spelling", Store.Export(), StringComparison.Ordinal);

        // THE BACK-LINK IS THE SAME QUESTION WITH A WORSE ANSWER, and this is the only fixture that can
        // ask it. CatalogService.GetShowAsync matches the INDEX on an exact ordinal comparison, so an
        // address built on the record's own slug matches no entry at all and the link lands on the
        // series-not-found state. The assertion in ThePageLinksBackToItsSeries cannot see this: it compares
        // against ShowSlug, and The Bureau's record spells that the same in both fields, so the assertion
        // passes whichever of the two the link is built from.
        Assert.Equal(
            "tv/" + AnnouncerTestExtensions.ShowSlug,
            cut.Find("a.episode-series-link").GetAttribute("href"));
    }

    /// <remarks>
    /// The score lands in the same entry, in the <c>episodes</c> map rather than in <c>series</c>: the two
    /// key spaces are not disjoint, and one map would let a collision move a mark from an episode to a
    /// series in silence.
    /// </remarks>
    [Fact]
    public async Task AScoreChosenOnAnEpisodePageIsSavedForThatEpisode()
    {
        var cut = At(Pilot);

        await cut.FindAll("fieldset.rating input[type=radio]")[6].ClickAsync(new MouseEventArgs());

        Assert.Equal(1, Storage.Writes);

        var saved = Store.Export();

        Assert.Contains("\"the-bureau|s1e1\"", saved, StringComparison.Ordinal);
        Assert.Contains("\"rate\":7", saved, StringComparison.Ordinal);
    }

    /// <remarks>
    /// <b>BOTH CONTROLS ARE WIRED, AND THIS IS THE ROW THAT SAYS SO FOR EACH OF THEM.</b> The callback is
    /// named <c>Refused</c> on both components; a control left unwired puts itself back to the state the
    /// browser really holds and reports it in NO channel -- no alert, no sentence -- which is a change the
    /// owner watched happen and nothing told him about. The sentence is the same constant every other
    /// control that writes this document uses, so he meets one sentence for one cause.
    /// <para>
    /// Both channels, because the page owns neither region: the visible paragraph is in the state container
    /// and the spoken copy goes to the assertive region MainLayout declares.
    /// </para>
    /// </remarks>
    [Theory]
    [InlineData("heart")]
    [InlineData("star")]
    public async Task ARefusedMarkOnAnEpisodePageSaysSoInBothChannels(string control)
    {
        var cut = At(Pilot);
        var clock = Services.GetRequiredService<ManualTimeProvider>();

        Storage.Refuse = true;

        if (control == "heart") await cut.Find("button.tile-fav").ClickAsync();
        else await cut.FindAll("fieldset.rating input[type=radio]")[6].ClickAsync(new MouseEventArgs());

        clock.Advance(Announcer.SettleDelay);

        Assert.Contains(
            FavoriteButton.CouldNotSave,
            cut.FindAll(".episode-state p").Select(x => x.TextContent.Trim()));

        Assert.Equal(FavoriteButton.CouldNotSave, cut.Find("#alert-region").TextContent);
    }

    /// <remarks>
    /// ONCE, however many marks are refused. The assertive region ACCUMULATES, so an unguarded handler
    /// hands it the same thirty words twice and a reader hears them twice; the heart and the stars are two
    /// controls reporting one cause, which is the case a per-control flag would miss.
    /// </remarks>
    [Fact]
    public async Task TheRefusalIsSaidOnceEvenWhenBothOfTheEpisodesMarksAreRefused()
    {
        var cut = At(Pilot);
        var clock = Services.GetRequiredService<ManualTimeProvider>();

        Storage.Refuse = true;

        await cut.Find("button.tile-fav").ClickAsync();
        await cut.FindAll("fieldset.rating input[type=radio]")[6].ClickAsync(new MouseEventArgs());
        clock.Advance(Announcer.SettleDelay);

        Assert.Equal(FavoriteButton.CouldNotSave, cut.Find("#alert-region").TextContent);
        Assert.Single(
            cut.FindAll(".episode-state p"), x => x.TextContent.Trim() == FavoriteButton.CouldNotSave);
    }

    /// <remarks>
    /// <b>AND A PAGE NOTHING HAS BEEN REFUSED ON DOES NOT CARRY THE SENTENCE.</b> Without this the
    /// paragraph could be unconditional and every row above would still pass.
    /// </remarks>
    [Fact]
    public void AnEpisodePageSaysNothingAboutStorageUntilAWriteIsRefused()
    {
        var cut = At(Pilot);

        Assert.Equal("Pilot", Heading(cut));
        Assert.NotNull(cut.Find("button.tile-fav"));
        Assert.DoesNotContain(FavoriteButton.CouldNotSave, cut.Markup, StringComparison.Ordinal);
    }

    // ============================================================ what the page says, and when

    /// <remarks>
    /// <b>THE COLD ARRIVAL IS WHY THE ANNOUNCEMENT EXISTS, AND THE NOT-FOUND CASE NEEDS IT MOST.</b> The
    /// heading read "Loading episode" when <c>FocusOnNavigate</c> landed on it, and nothing re-reads a
    /// focused element whose text has changed underneath it -- so a reader standing on that heading while
    /// it silently becomes "Episode not found" is told nothing at all. The series page's Ready arm only
    /// CLEARS the region, which is why this page copies the film page's instead.
    /// <para>
    /// This is the expected arrival for the not-found state, not an unusual one: a list row counts an
    /// episode as present whenever its SERIES is published, so a reader who follows one to an episode a
    /// re-cut series no longer carries gets here having never fetched the series file.
    /// </para>
    /// <para>
    /// Status and not Alert: an arrival is not a failure, and the polite region never interrupts.
    /// </para>
    /// </remarks>
    [Theory]
    [InlineData("/tv/the-bureau/s9e9", "Episode not found")]
    [InlineData("/tv/no-such-series/s1e1", "Episode not found")]
    [InlineData(Pilot, "Pilot")]
    public async Task AColdArrivalSaysTheHeadingBecauseTheHeadingSaidLoadingWhenFocusLanded(
        string address, string expected)
    {
        var (cut, clock) = Cold(address);

        await SettledAsync(cut, expected);
        clock.Advance(Announcer.SettleDelay);

        Assert.Equal(expected, Spoken().StatusText);
        Assert.Equal("", Spoken().AlertText);
    }

    /// <remarks>
    /// THE OTHER HALF, AND THE COMMON CASE: every arrival from the series page, because
    /// <c>CatalogService</c> caches <c>tv/{slug}.json</c> per slug. The page is Ready on its FIRST render,
    /// so <c>FocusOnNavigate</c> lands on a heading that already holds the episode's name and the reader
    /// hears it from the focus move; announcing as well would be the same words twice for one event.
    /// <para>
    /// This is the test that fails if the <c>wasLoading</c> guard is removed. The cold case above passes
    /// either way.
    /// </para>
    /// </remarks>
    [Theory]
    [InlineData(Pilot, "Pilot")]
    [InlineData("/tv/the-bureau/s9e9", "Episode not found")]
    public void AWarmArrivalSaysNothingBecauseTheFocusMoveAlreadyReadTheHeading(string address, string expected)
    {
        var clock = this.AddAnnouncer();
        var cut = this.RenderAppAt(address);

        // The positive control: the page reached the state it is meant to be silent about.
        Assert.Equal(expected, Heading(cut));
        clock.Advance(Announcer.SettleDelay);

        Assert.Equal("", Spoken().StatusText);
        Assert.Equal("", Spoken().AlertText);
    }

    /// <remarks>
    /// Nothing is said while the episode is still loading. An announcement raised then would be the loading
    /// copy spoken over the focus move that had just read the same words off the heading.
    /// </remarks>
    [Fact]
    public void NothingIsSaidWhileTheEpisodeIsStillLoading()
    {
        var clock = this.AddAnnouncer(CatalogOutcome.NeverCompletes);
        var cut = this.RenderAppAt(Pilot);

        Assert.Equal(EpisodeDetail.LoadingVisible, Heading(cut));

        clock.Advance(Announcer.SettleDelay);
        Assert.Equal("", Spoken().StatusText);
        Assert.Equal("", Spoken().AlertText);
    }

    /// <remarks>
    /// THE FAILURE IS REPORTED ONCE, by whichever channel did it. The focus move is the primary one,
    /// because a screen reader reads the contents of a focused unnamed <c>tabindex="-1"</c> container and
    /// this container's whole text IS the failure sentence; the alert is the fallback, raised only where
    /// the move did not happen. Raising both speaks the sentence twice.
    /// </remarks>
    [Theory]
    [InlineData(true, "")]
    [InlineData(false, "This episode could not be loaded. Check your connection and try again.")]
    public void AFailureIsReportedByTheFocusMoveOrByTheAlertAndNeverByBoth(bool moved, string alert)
    {
        FocusHelperAnswers(moved);
        var clock = this.AddAnnouncer(CatalogOutcome.Failed);
        var cut = this.RenderAppAt(Pilot);

        Assert.Equal(EpisodeDetail.UnavailableHeading, Heading(cut));
        clock.Advance(Announcer.SettleDelay);

        Assert.Equal(alert, Spoken().AlertText);
        Assert.Equal("", Spoken().StatusText);
    }

    /// <remarks>
    /// <b>Why the page resolves in <c>OnParametersSetAsync</c> and not in <c>OnInitializedAsync</c>.</b>
    /// Blazor reuses this component when the router moves from one episode's address to another, and the
    /// series fetch is CACHED, so a page guarded on the slug alone would keep the first episode's facts
    /// under the second episode's address -- a page that is wrong about the owner's library and looks
    /// entirely healthy.
    /// </remarks>
    [Fact]
    public void MovingFromOneEpisodeToAnotherInTheSameSeriesRendersTheSecond()
    {
        var cut = At(Pilot);
        Assert.Equal("Pilot", Heading(cut));

        Services.GetRequiredService<NavigationManager>()
            .NavigateTo("/tv/" + AnnouncerTestExtensions.ShowSlug + "/s2e1");

        Assert.Equal("Return", Heading(cut));
        Assert.Equal(["Season 2, episode 1", "In your library"], Byline(cut));

        // And on to an address the same series does not list, which is the same reuse with the other
        // outcome: a page that resolved once would still be showing "Return".
        Services.GetRequiredService<NavigationManager>()
            .NavigateTo("/tv/" + AnnouncerTestExtensions.ShowSlug + "/s2e9");

        Assert.Equal("Episode not found", Heading(cut));
        Assert.Empty(cut.FindAll(".episode-still-frame"));
    }

    /// <remarks>
    /// And from an episode of one series to an episode of ANOTHER, which is the slug changing as well: the
    /// second series has to be fetched, and a page that compared only the whole address would never have
    /// re-fetched it.
    /// </remarks>
    [Fact]
    public void MovingToAnEpisodeOfAnotherSeriesFetchesTheSecondSeries()
    {
        var cut = At(Pilot);
        Assert.Equal("Pilot", Heading(cut));

        Services.GetRequiredService<NavigationManager>()
            .NavigateTo("/tv/" + AnnouncerTestExtensions.UncertainShowSlug + "/s1e1");

        Assert.Equal("Owned One", Heading(cut));
    }
}
