using Bunit;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.JSInterop;
using MovieLibrary.Web.Pages;
using MovieLibrary.Web.Services;

namespace MovieLibrary.Web.Tests;

/// <summary>
/// The film detail page: its four states, what it renders about a film, and what it says.
/// <para>
/// FOUR STATES AND NOT THREE, which is the difference between this page and the movies page. Loading, Ready
/// with a film, Ready with NO film, and Failed. The third is the one worth the extra machinery: a key with
/// no film behind it is a wrong ADDRESS, not a fetch that failed, so it offers no Try again -- no number of
/// retries will resolve it -- and a page that could not tell the two apart would show a reader a button
/// that cannot help.
/// </para>
/// <para>
/// Rendered through <c>App</c>, like the rest of this suite: the live regions, the landmarks and the nav
/// all live in MainLayout, and the announcer's text can only be read where that layout is mounted.
/// </para>
/// <para>
/// WHAT bUNIT CANNOT SHOW. There is no layout and no accessibility tree here, so where focus actually lands
/// is asserted as the interop CALLS that implement it, and whether a reader speaks the container it lands on
/// is a device question. It also cannot show that a message was raised AFTER the render carrying its state
/// rather than before: its renderer commits in the same clock instant as the call. Both limits are the ones
/// <c>MoviesStateTests</c> records for the same machinery, and neither is re-litigated here.
/// </para>
/// </summary>
public class FilmDetailTests : BunitContext
{
    private const string FocusHelper = "movieLibrary.focusIfUnmoved";

    // The helper Blazor's own FocusOnNavigate uses to focus the h1 after a navigation. Declared here for the
    // same reason AppRoutingTests and RouteAnnouncerTests declare it: it is the only observable proof that a
    // navigation's after-render chain has run, which the announcer's re-arm hangs off.
    private const string FocusBySelector = "Blazor._internal.domWrapper.focusBySelector";

    /// <summary>What <c>ElementReference.FocusAsync()</c> invokes, which is the page's other focus call.</summary>
    private const string BuiltInFocus = "Blazor._internal.domWrapper.focus";

    /// <summary>A key that is a real shape and is in no catalog, so the lookup legitimately finds nothing.</summary>
    private const string MissingKey = "999-1";

    public FilmDetailTests() => JSInterop.Mode = JSRuntimeMode.Loose;

    private void FocusHelperAnswers(bool moved) =>
        JSInterop.Setup<bool>(FocusHelper, _ => true).SetResult(moved);

    /// <summary>The film this catalog holds every field for. See AnnouncerTestExtensions.</summary>
    private (IRenderedComponent<MovieLibrary.Web.App> Cut, ManualTimeProvider Clock) RenderFilm(
        string address = AnnouncerTestExtensions.FilmAddress, CatalogOutcome outcome = CatalogOutcome.Ready)
    {
        var clock = this.AddAnnouncer(outcome);
        return (this.RenderAppAt(address), clock);
    }

    /// <summary>
    /// A COLD arrival: the catalog is fetched asynchronously, so a render commits while the page is still
    /// loading and the cold branch of the announcement is reached. See <c>StubCatalog.JsonAfterYielding</c>
    /// for why this is not the same as <see cref="RenderFilm"/>, and for why it is preferred to a Gate where
    /// the test does not need to observe the middle of the fetch.
    /// </summary>
    private (IRenderedComponent<MovieLibrary.Web.App> Cut, ManualTimeProvider Clock) RenderColdFilm(
        string address = AnnouncerTestExtensions.FilmAddress)
    {
        var (clock, stub) = this.AddAnnouncerAndCatalog(
            AnnouncerTestExtensions.ColdResponder(CatalogOutcome.Ready));
        stub.Serves(StubCatalog.Meta, AnnouncerTestExtensions.MetaResponder(CatalogOutcome.Ready));

        return (this.RenderAppAt(address), clock);
    }

    /// <summary>
    /// Wait for a cold arrival to finish: the film's state has landed AND the after-render that announces it
    /// has run.
    /// </summary>
    /// <remarks>
    /// The flush is the part that matters. Markup is published DURING a render batch and the
    /// OnAfterRenderAsync callbacks run at the END of the same dispatcher work item, so a heading assertion
    /// can pass on the test's thread while the announcement has not been raised yet -- and the clock advance
    /// that followed would then run over an empty region. A no-op queued on the renderer's dispatcher cannot
    /// run until that work item has finished, so awaiting one is a flush and not a sleep. Three tests here
    /// failed intermittently, and whichever of a near-identical pair ran second, before this existed.
    /// </remarks>
    private static async Task SettledAsync(IRenderedComponent<MovieLibrary.Web.App> cut, string heading)
    {
        cut.WaitForAssertion(() => Assert.Equal(heading, Heading(cut)));
        await cut.InvokeAsync(() => { });
    }

    private Announcer Spoken() => Services.GetRequiredService<Announcer>();

    private Microsoft.AspNetCore.Components.NavigationManager Nav() =>
        Services.GetRequiredService<Microsoft.AspNetCore.Components.NavigationManager>();

    private static string Heading(IRenderedComponent<MovieLibrary.Web.App> cut) =>
        cut.Find("main h1").TextContent.Trim();

    private static string Sentence(IRenderedComponent<MovieLibrary.Web.App> cut) =>
        cut.Find(".film-state p").TextContent.Trim();

    private static IReadOnlyList<AngleSharp.Dom.IElement> TryAgain(IRenderedComponent<MovieLibrary.Web.App> cut) =>
        cut.FindAll("button.try-again");

    /// <summary>The one page section whose h2 reads this, so a test can assert on what is INSIDE it.</summary>
    /// <remarks>
    /// Single and not First: two sections under one heading is itself a defect, and a test that quietly
    /// took the first of them would hide it.
    /// </remarks>
    private static AngleSharp.Dom.IElement Section(
        IRenderedComponent<MovieLibrary.Web.App> cut, string heading) =>
        cut.FindAll(".page-section")
            .Single(s => s.QuerySelector("h2")?.TextContent.Trim() == heading);

    /// <summary>A dl's pairs as term-and-value, in document order.</summary>
    private static List<(string Term, string Value)> Facts(IRenderedComponent<MovieLibrary.Web.App> cut, int which) =>
        [.. cut.FindAll("dl.facts")[which].QuerySelectorAll("div")
            .Select(row => (row.QuerySelector("dt")!.TextContent.Trim(),
                            row.QuerySelector("dd")!.TextContent.Trim()))];

    // ============================================================ the heading, in every state

    /// <remarks>
    /// The heading and the title are in the first render and outside every state branch, which is the same
    /// claim <c>MoviesStateTests</c> makes for the movies page and for the same two reasons: FocusOnNavigate
    /// fires once after the first render and never retries, and the browser gate's boot signal is
    /// "#app main#main-content h1". A heading that appeared only once the film arrived would cost both.
    /// The tabindex is a feature dependency, not a conformance claim: <c>FocusAsync()</c> does not add it and
    /// fails silently without it, which is how the successful-retry move would break with nothing going red.
    /// </remarks>
    [Theory]
    [InlineData(CatalogOutcome.NeverCompletes, FilmDetail.LoadingVisible)]
    [InlineData(CatalogOutcome.Failed, FilmDetail.UnavailableHeading)]
    [InlineData(CatalogOutcome.Ready, "Se7en")]
    public void TheHeadingIsInTheFirstRenderAndSaysWhatThisStateKnows(CatalogOutcome outcome, string expected)
    {
        var (cut, _) = RenderFilm(outcome: outcome);

        var h1 = cut.Find("main h1");
        Assert.Equal(expected, h1.TextContent.Trim());
        Assert.Equal("-1", h1.GetAttribute("tabindex"));
    }

    [Fact]
    public void AKeyNoFilmHasIsItsOwnHeadingAndNotTheFailureOne()
    {
        var (cut, _) = RenderFilm("/movies/" + MissingKey);

        // Ready with no film. "Movie unavailable" would blame the fetch for an address that is simply wrong,
        // and "Se7en" would be a page naming a film it is not showing.
        Assert.Equal(FilmDetail.NotFoundHeading, Heading(cut));
        Assert.Equal(FilmDetail.NoSuchFilm, Sentence(cut));
    }

    /// <remarks>
    /// SC 2.4.2 Page Titled, Level A, and the exact strings rather than the shape -- which is what
    /// <c>MarkupContractTests.EveryRouteSetsADocumentTitleOfItsOwn</c> leaves to a test like this one. The
    /// title is built from the heading, so a state whose heading changed and whose title did not would be a
    /// tab saying one thing and a page saying another.
    /// </remarks>
    [Theory]
    [InlineData(AnnouncerTestExtensions.FilmAddress, "Se7en - Aaron's library")]
    [InlineData("/movies/" + MissingKey, "Movie not found - Aaron's library")]
    public void TheDocumentTitleIsTheHeadingAndTheSiteName(string address, string expected)
    {
        // The services first and the HeadOutlet second: bUnit seals its provider the moment anything is
        // resolved from it, which rendering does, so a registration after the first render throws.
        this.AddAnnouncer();
        var head = Render<Microsoft.AspNetCore.Components.Web.HeadOutlet>();

        Assert.NotNull(this.RenderAppAt(address));
        head.WaitForAssertion(() => Assert.Equal(expected, head.Find("title").TextContent));
    }

    // ============================================================ the one stable container

    /// <remarks>
    /// ONE container and ONE paragraph in every state, never sibling branches that swap nodes: replacing the
    /// node would destroy the one a screen reader's virtual cursor may be sitting on while the film loads,
    /// and this page's whole middle state is a wait.
    /// <para>
    /// The fourth state's paragraph is the film's BYLINE rather than a sentence, which is why the container
    /// can be the same element in all four without an empty paragraph anywhere: a detail page puts the year,
    /// the runtime and the rating under its title regardless.
    /// </para>
    /// </remarks>
    [Theory]
    [InlineData(CatalogOutcome.NeverCompletes)]
    [InlineData(CatalogOutcome.Failed)]
    [InlineData(CatalogOutcome.Ready)]
    public void OneStableContainerHoldsTheStateInEveryState(CatalogOutcome outcome)
    {
        var (cut, _) = RenderFilm(outcome: outcome);

        var container = Assert.Single(cut.FindAll(".film-state"));
        Assert.Equal("-1", container.GetAttribute("tabindex"));
        Assert.Single(cut.FindAll(".film-state > p"));
    }

    /// <remarks>
    /// The byline's parts and their order, which is what a reader meets immediately after the title. No
    /// separator CHARACTER between them: the gap is a flex gap, because a middot is read inconsistently and
    /// moving it into generated content does not hide it from the accessibility tree.
    /// </remarks>
    [Fact]
    public void TheBylineIsTheFilmsOwnNumbersAndCarriesNoSeparatorCharacter()
    {
        var (cut, _) = RenderFilm();

        Assert.Equal(
            new[] { "1995", "1h 50m", "8.4/10" },
            cut.FindAll(".film-byline > span").Select(s => s.TextContent.Trim()));

        // The parent's own text is the spans' text and nothing else: no punctuation anywhere between them.
        Assert.Equal("19951h 50m8.4/10", cut.Find(".film-byline").TextContent.Trim());
    }

    // ============================================================ the artwork

    /// <remarks>
    /// Both images are decorative and both reserve their box. alt="" rather than a description: the title is
    /// the h1 immediately above, and a backdrop is set dressing with no information in it at all. PRESENT and
    /// empty -- a missing alt makes a reader read the file name out, and the two look identical in a browser.
    /// </remarks>
    [Theory]
    [InlineData("img.film-backdrop", "https://image.tmdb.org/t/p/w1280/se7en-wide.jpg", "1280", "720")]
    [InlineData("img.film-poster", "https://image.tmdb.org/t/p/w342/se7en.jpg", "342", "513")]
    public void TheArtworkIsPrunedFromTheAccessibilityTreeAndReservesItsBox(
        string selector, string src, string width, string height)
    {
        var (cut, _) = RenderFilm();
        var img = cut.Find(selector);

        Assert.Equal("", img.GetAttribute("alt"));
        Assert.Equal(src, img.GetAttribute("src"));
        Assert.Equal(width, img.GetAttribute("width"));
        Assert.Equal(height, img.GetAttribute("height"));
    }

    /// <remarks>
    /// A record with no artwork renders NO img for it, and the two cases differ on purpose: the poster falls
    /// back to a placeholder box, because a detail page with a blank column reads as broken, and an absent
    /// backdrop renders nothing at all, because a placeholder for set dressing is set dressing for set
    /// dressing. Never an img with an empty src -- that renders broken-image chrome and some browsers expose
    /// the URL as text -- which is the "simplification" this guards against rather than a case the page meets.
    /// </remarks>
    [Fact]
    public void AFilmWithNoArtworkGetsAPlaceholderPosterAndNoBackdropAtAll()
    {
        var (cut, _) = RenderFilm("/movies/601-88");

        Assert.Empty(cut.FindAll("img.film-poster"));
        Assert.Empty(cut.FindAll("img.film-backdrop"));
        Assert.Single(cut.FindAll("span.film-poster-placeholder"));

        var placeholder = cut.Find("span.film-poster-placeholder");
        Assert.Equal("true", placeholder.GetAttribute("aria-hidden"));
        Assert.Equal("", placeholder.TextContent);
    }

    // ============================================================ the sections

    /// <remarks>
    /// The outline a reader navigates by, in order and at one level. PLAIN div AND h2, never &lt;section&gt;:
    /// a named section becomes a region landmark, and four of them would file these beside Banner, Navigation
    /// and Main in a landmark list, which is not what a landmark list is for. Unnamed, a section maps to
    /// generic and buys nothing. <c>MarkupContractTests.HeadingLevelsNeverSkipALevel</c> is live because of
    /// these, and <c>TheHeadingOrderContractHasTheSubjectsTheDetailPageGaveIt</c> counts them.
    /// <para>
    /// <b>NONE OF THE OWNER'S CONTROLS HAS A VISIBLE .page-section HEADING NOW</b> -- the heart, the stars
    /// and the lists all sit under the poster frame's hidden "Your library" h2.
    /// There used to be a "Your library" section first, holding his score, with Lists under it: the heart
    /// moved onto the poster, then the score followed it there as ten stars, Lists went to the foot of the
    /// page, and then onto the artwork too, taking the last of the visible headings with it. An exact list
    /// in order is the only form of this assertion that would notice a section being added, removed or
    /// moved at all, which is exactly what happened here.
    /// </para>
    /// </remarks>
    [Fact]
    public void TheSectionsAreHeadingsAtOneLevelAndNotLandmarks()
    {
        var (cut, _) = RenderFilm();

        Assert.Equal(
            new[] { "Overview", "Cast", "Details", "Additional information" },
            cut.FindAll(".page-section h2").Select(h => h.TextContent.Trim()));

        Assert.Empty(cut.FindAll("main section"));
        Assert.Empty(cut.FindAll("main h3"));
    }

    /// <remarks>
    /// A section with nothing to put in it is ABSENT and not an empty heading. A heading over nothing tells
    /// someone navigating by heading that content exists which does not. ONE section always appears:
    /// Details, because every record has a match to report. Overview, Cast and Additional information are
    /// the ones this film has nothing for. The owner's own marks are no longer among them: the heart, the
    /// stars and the lists all sit on the artwork under the frame's hidden h2, which is not a .page-section,
    /// so they cannot make or miss one.
    /// </remarks>
    [Fact]
    public void ASectionWithNothingInItIsNotRenderedAtAll()
    {
        var (cut, _) = RenderFilm("/movies/601-88");

        Assert.Equal(
            new[] { "Details" },
            cut.FindAll(".page-section h2").Select(h => h.TextContent.Trim()));
    }

    [Fact]
    public void TheOverviewAndTheTaglineAreProseAndNeitherIsAHeading()
    {
        var (cut, _) = RenderFilm();

        Assert.Equal("Seven deadly sins. Seven ways to die.", cut.Find("p.film-tagline").TextContent.Trim());

        // FOUND THROUGH ITS OWN HEADING and not as the first paragraph in a section. It was
        // cut.Find(".page-section p") until the Lists section arrived above Overview with a sentence of its
        // own in it, at which point the first match was that sentence and this test failed on a page that
        // was correct. A section's paragraph belongs to the section its heading names.
        Assert.Equal(
            "Two detectives hunt a killer who uses the seven deadly sins as his motives.",
            Section(cut, "Overview").QuerySelector("p")!.TextContent.Trim());

        // Not emphasis, not a heading, not a blockquote: a studio's sentence is a sentence. <em> would claim
        // a stress the words do not have, and a reader hears that claim.
        Assert.Empty(cut.FindAll("main em, main i, main blockquote"));
    }

    // ============================================================ the cast

    /// <remarks>
    /// role="list" is declared by hand because CSS removes the markers, and Safari with VoiceOver strips
    /// list semantics from a list whose markers are gone -- the same reason PosterGrid declares it. Without
    /// it a reader is not told how many people are in the cast or where in it they are.
    /// </remarks>
    [Fact]
    public void TheCastIsAListAndSaysSoEvenWithItsMarkersRemoved()
    {
        var (cut, _) = RenderFilm();
        var list = cut.Find("ul.film-cast");

        Assert.Equal("list", list.GetAttribute("role"));
        Assert.Equal(3, cut.FindAll("ul.film-cast > li").Count);

        // No label on the list. The count a reader announces is the list's own, and "3 items" in a label
        // would be a number to keep in step with the markup for no benefit.
        Assert.False(list.HasAttribute("aria-label"));
        Assert.False(list.HasAttribute("aria-labelledby"));
    }

    /// <remarks>
    /// "as" IS A REAL TEXT NODE. "Brad Pitt as Mills" reads as a sentence; "Brad Pitt -- Mills" reads as
    /// "Brad Pitt" and then, depending on the reader's punctuation level, either nothing or "dash". The
    /// three members are the three branches: a photo and a character, a character and no photo, and the
    /// EMPTY character string the pipeline writes when it has none -- which must render the person alone and
    /// never "An Extra as".
    /// </remarks>
    [Fact]
    public void EachCastMemberReadsAsASentenceAndNeverAsAnOrphanedAs()
    {
        var (cut, _) = RenderFilm();

        Assert.Equal(
            new[] { "Brad Pitt", "Morgan Freeman", "An Extra" },
            cut.FindAll("ul.film-cast .film-cast-name").Select(e => e.TextContent.Trim()));

        // Two roles for three people, and each begins with the word rather than a separator.
        Assert.Equal(
            new[] { "as Mills", "as Somerset" },
            cut.FindAll("ul.film-cast .film-cast-role").Select(e => e.TextContent.Trim()));
    }

    /// <remarks>
    /// A portrait is decorative for the reason the poster is: the person's name is the text beside it. The
    /// member with no profile path gets the placeholder box rather than an img with an empty src, and the
    /// one with no character gets no photo element of its own kind by accident -- so the counts are asserted
    /// together, because "one img and two placeholders" is the shape and either number alone is not.
    /// </remarks>
    [Fact]
    public void APortraitIsDecorativeAndAMissingOneIsAPlaceholderRatherThanAnEmptyImage()
    {
        var (cut, _) = RenderFilm();
        var photos = cut.FindAll("ul.film-cast img");

        var photo = Assert.Single(photos);
        Assert.Equal("", photo.GetAttribute("alt"));
        Assert.Equal("https://image.tmdb.org/t/p/w185/pitt.jpg", photo.GetAttribute("src"));
        Assert.Equal("185", photo.GetAttribute("width"));
        Assert.Equal("278", photo.GetAttribute("height"));
        Assert.Equal("lazy", photo.GetAttribute("loading"));

        Assert.Equal(2, cut.FindAll("ul.film-cast span.film-portrait-placeholder").Count);
        Assert.All(cut.FindAll("ul.film-cast span.film-portrait-placeholder"),
                   p => Assert.Equal("true", p.GetAttribute("aria-hidden")));
    }

    /// <remarks>
    /// No truncation, in C# or in CSS, and no link. A character name cut short cannot be recovered -- there
    /// is no title attribute, label or link here that could carry the rest -- and a cast member who was a
    /// link would put a stop in the tab order for an address this site does not serve.
    /// </remarks>
    [Fact]
    public void NothingInTheCastIsALinkOrALabelOrATooltip()
    {
        var (cut, _) = RenderFilm();
        var list = cut.Find("ul.film-cast");

        Assert.Empty(list.QuerySelectorAll("a, button, [tabindex], [title], [aria-label], [aria-labelledby]"));
    }

    // ============================================================ the facts

    /// <remarks>
    /// Each pair is wrapped in a div, which is valid inside a dl and is what lets the pair be a grid row
    /// WITHOUT display: contents -- Chrome and Safari both used to drop a display: contents element from the
    /// accessibility tree, taking the dt/dd relationship with it. The rows are asserted as pairs for that
    /// reason: a dl whose terms and values were siblings in a flat list would pass a count of each.
    /// </remarks>
    [Fact]
    public void TheDetailsAreTermAndValuePairsAndEveryPairIsItsOwnGroup()
    {
        var (cut, _) = RenderFilm();

        Assert.Equal(
            [("Director", "David Fincher"),
             ("Genres", "Thriller"),
             ("Content rating", "Not checked yet"),
             ("Category in the library", "Thriller"),
             ("Collection", "The Se7en Collection"),
             ("Bought as part of", "New Line 3-Film Collection"),
             ("Match", "Matched, 95%")],
            Facts(cut, 0));
    }

    /// <summary>
    /// Se7en's page with the given members appended to its record, so a test can say what has or has not
    /// looked it up. The fixture film carries no certification, and the replacement is checked so that one
    /// that matched nothing cannot leave a test asserting about the unscripted record.
    /// </summary>
    private IRenderedComponent<MovieLibrary.Web.App> RenderSe7enWith(string members)
    {
        var (_, stub) = this.AddAnnouncerAndCatalog(AnnouncerTestExtensions.Responder(CatalogOutcome.Ready));
        stub.Serves(StubCatalog.Meta, AnnouncerTestExtensions.MetaResponder(CatalogOutcome.Ready));

        var json = AnnouncerTestExtensions.FilmsJson;
        var scripted = json.Replace("\"mc\":0.95}", "\"mc\":0.95," + members + "}", StringComparison.Ordinal);

        Assert.NotEqual(json, scripted);

        stub.Serves(StubCatalog.Movies, StubCatalog.Json(scripted));

        return this.RenderAppAt(AnnouncerTestExtensions.FilmAddress);
    }

    /// <summary>
    /// The unlisted film's page with the given members appended to its record, in whichever build the test
    /// is about. It is the record with NOTHING else the deployed build draws: no director, no genre ids, no
    /// certification and no id to check one against, and no purchase line.
    /// </summary>
    private IRenderedComponent<MovieLibrary.Web.App> RenderUnlistedWith(string members, bool localOnly)
    {
        var (_, stub) = this.AddAnnouncerAndCatalog(AnnouncerTestExtensions.Responder(CatalogOutcome.Ready));
        stub.Serves(StubCatalog.Meta, AnnouncerTestExtensions.MetaResponder(CatalogOutcome.Ready));
        this.AddLocalOnlyFields(localOnly);

        var json = AnnouncerTestExtensions.FilmsJson;
        var scripted = members.Length == 0 ? json : json.Replace(
            "\"t\":\"An Unlisted Film\",\"rt\":101,",
            "\"t\":\"An Unlisted Film\",\"rt\":101," + members + ",",
            StringComparison.Ordinal);

        // A replacement that matched nothing would leave the record bare and the assertions below would be
        // about the absence case instead -- green for the wrong reason, and invisible.
        if (members.Length > 0) Assert.NotEqual(json, scripted);

        stub.Serves(StubCatalog.Movies, StubCatalog.Json(scripted));

        return this.RenderAppAt("/movies/u-d2f1c6e2");
    }

    /// <remarks>
    /// <b>THE DATE IS THE CATALOGUE'S OWN STRING AND IT IS "1995-09-22", not "22 September 1995".</b> The
    /// owner chose <c>yyyy-MM-dd</c> for every surface on 2026-12-22, and this row and the episode byline
    /// print the same shape -- <c>ShowText.AirDate</c> carries the argument. The dt says "Released", so the
    /// dd is the bare value: the house pattern for this dl, which "Content rating" settles in the same words.
    /// <para>
    /// <b>AFTER Content rating AND BEFORE the library's own category</b>, which is the slot the series page
    /// gives "First aired" (SC 3.2.4 Consistent Identification), and it keeps the TMDB-derived descriptors
    /// together with Match last as the qualifier on all of them. The whole list is asserted in order rather
    /// than the one row, because a row inserted in the wrong place fails no assertion about itself.
    /// </para>
    /// <para>
    /// The year is now on the page twice -- the byline above carries 1995 -- and the owner accepted that.
    /// They cannot disagree: the pipeline writes <c>Y</c> from the first four characters of this very
    /// string, which <c>MoviePipelineTests</c> pins on the other side.
    /// </para>
    /// </remarks>
    [Fact]
    public void TheFullDateLeadsTheBylineAndThereIsNoReleasedRow()
    {
        var cut = RenderSe7enWith("\"rel\":\"1995-09-22\"");

        Assert.Equal(
            [("Director", "David Fincher"),
             ("Genres", "Thriller"),
             ("Content rating", "Not checked yet"),
             ("Category in the library", "Thriller"),
             ("Collection", "The Se7en Collection"),
             ("Bought as part of", "New Line 3-Film Collection"),
             ("Match", "Matched, 95%")],
            Facts(cut, 0));

        // THE DATE IS THE BYLINE'S FIRST FACT AND THE PAGE STATES IT ONCE. It used to be here as a year
        // and again below as a row, which the markup apologised for in a comment; the owner asked for the
        // full date at the top and the row removed, so there is nothing left to disagree with.
        Assert.Equal("1995-09-22", cut.FindAll(".film-byline > span").First().TextContent.Trim());
        Assert.DoesNotContain("Released", Facts(cut, 0).Select(f => f.Term));
        Assert.DoesNotContain("1995-09-22", Facts(cut, 0).Select(f => f.Value));
    }

    /// <summary>
    /// A film whose year the owner overrode shows that year, and never a date.
    /// </summary>
    /// <remarks>
    /// THE GRINCH, AND THE REASON THE BYLINE HAS A FALLBACK AT ALL. The owner's Ultimate Edition is
    /// published as 2018 while TMDB's record for that id is 1966-12-18, an edition he does not own.
    /// MoviePipeline writes no Rel at all in that case -- the rule lives there and NOT in the markup,
    /// because nothing in the record says where Y came from and comparing Y to the date's first four
    /// characters would be a different rule that also fired on a year from the sheet's hint. So the page
    /// simply shows the year when there is no date, and this pins that it shows the OWNER'S year.
    /// </remarks>
    [Fact]
    public void AnOverriddenYearShowsAsAYearBecauseThePipelinePublishesNoDate()
    {
        var cut = RenderSe7enWith("\"y\":2018,\"rel\":null");

        var facts = cut.FindAll(".film-byline > span").Select(x => x.TextContent.Trim()).ToArray();
        Assert.Equal("2018", facts[0]);
        Assert.DoesNotContain(facts, f => f.Contains('-'));
    }

    /// <remarks>
    /// <b>NO ROW AT ALL, AND THAT COVERS THE OVERRIDDEN YEAR TOO.</b> A record with no <c>rel</c> gets no
    /// Released row and nothing saying a date was withheld -- not "Unknown", not an empty dd. Three
    /// different situations arrive here as one absent field, and the page cannot tell them apart BY DESIGN:
    /// a film with no cached TMDB record, one whose release date has no year in its first four characters,
    /// and one whose YEAR IS OVERRIDDEN in the record store. The last is the owner's decision of
    /// 2026-12-22 and is enforced in <c>MoviePipeline</c>, because the published record keeps no note of
    /// where <c>Y</c> came from; <c>MoviePipelineStoreTests</c> is where that half is pinned. Reconstructing
    /// it here by comparing <c>f.Y</c> against the date's first four characters would be a DIFFERENT rule
    /// and would also suppress the row for a year that legitimately came from the sheet's hint.
    /// </remarks>
    [Fact]
    public void AFilmTheCatalogueHoldsNoReleaseDateForGetsNoReleasedRowAndNoPlaceholder()
    {
        var (cut, _) = RenderFilm();

        Assert.DoesNotContain("Released", Facts(cut, 0).Select(f => f.Term));
        Assert.DoesNotContain("Released", Text(cut), StringComparison.Ordinal);
        Assert.DoesNotContain("", cut.FindAll("dl.facts dd").Select(d => d.TextContent.Trim()));
    }

    /// <remarks>
    /// <b>THE NO-SHIP CASE, AND IT FAILS NOTHING ELSE IN THIS SUITE.</b> The Details section is guarded as
    /// well as its rows, because in the deployed build no row is unconditional: Category, Collection and
    /// Match are not drawn at all (<c>LocalOnlyFields</c>), and the owner's Directors column makes "no
    /// director in the sheet" an ordinary case rather than a hypothetical. A film left holding nothing but
    /// its release date therefore renders the section ONLY if the release date is in the guard as well as
    /// in the row. Without it the deployed build drops the heading and the fact together, with nothing on
    /// screen looking wrong and no other test going red.
    /// <para>
    /// The guard takes the ROW'S OWN EXPRESSION, character for character, so the two cannot drift into
    /// disagreeing -- which would give the other failure: <c>&lt;h2&gt;Details&lt;/h2&gt;</c> over an empty
    /// <c>dl</c>, a structure contract the page does not keep.
    /// </para>
    /// <para>
    /// The false arm is what stops the true one passing on a page that draws the section unconditionally.
    /// </para>
    /// </remarks>
    [Theory]
    [InlineData("\"rel\":\"1988-06-10\"", false)]
    [InlineData("\"own\":\"A Box Set\"", true)]
    [InlineData("", false)]
    public void TheReleaseDateAloneDrawsNoDetailsSectionNowThatItIsInTheByline(string members, bool drawn)
    {
        var cut = RenderUnlistedWith(members, localOnly: false);

        var lists = cut.FindAll("dl.facts").Count;
        var headings = cut.FindAll(".page-section h2").Count(h => h.TextContent.Trim() == "Details");

        Assert.True(lists == (drawn ? 1 : 0) && headings == lists,
            $"{headings} Details heading(s) over {lists} facts list(s). " + (drawn
                ? "A film holding a fact the deployed build DOES draw must render the section. This arm is "
                + "what stops the others passing on a page that has stopped drawing the section at all."
                : "A film with no fact the deployed build draws must render NO section. The release date "
                + "is no longer one of them -- it moved into the byline -- so a clause left behind for it "
                + "in the guard would hold the heading open over an empty list."));

        // AND THE DATE IS NOT LOST WITH THE ROW. This is the other half of the same worry: the old test
        // guarded against dropping the heading and the fact together, and the answer now is that the
        // section goes while the fact stays, one line higher up the page.
        if (members.Contains("rel", StringComparison.Ordinal))
            Assert.Equal(
                "1988-06-10", cut.FindAll(".film-byline > span").First().TextContent.Trim());

        if (!drawn) return;

        // EXACTLY one row, and it is the purchase line: a heading over an empty list is the other half of
        // the same defect, and a count alone cannot tell the two apart. The row this used to name was
        // Released, which no longer exists -- the arm that still draws the section had to become a fact
        // the deployed build actually renders.
        Assert.Equal([("Bought as part of", "A Box Set")], Facts(cut, 0));
    }

    /// <summary>Everything the page says, flattened, for an assertion about a word being absent.</summary>
    private static string Text(IRenderedComponent<MovieLibrary.Web.App> cut) =>
        cut.Find("main").TextContent;

    private static List<string> ContentRatingTerms(IRenderedComponent<MovieLibrary.Web.App> cut) =>
        [.. cut.FindAll("dl.facts dt").Select(t => t.TextContent.Trim()).Where(t => t == "Content rating")];

    private static string ContentRatingValue(IRenderedComponent<MovieLibrary.Web.App> cut) =>
        Facts(cut, 0).Single(f => f.Term == "Content rating").Value;

    /// <remarks>
    /// The dt carries the category so the dd is the bare token -- the house pattern for this dl, and
    /// "Rated PG-13" after a dt that already says so would be the category twice. "Content rating" and
    /// never "Rating": three different numbers about one film are in play. Verbatim, so lower case and an
    /// off-scale token come out as TMDB spelled them.
    /// </remarks>
    [Theory]
    [InlineData("PG-13")]
    [InlineData("R")]
    [InlineData("NR")]
    [InlineData("nc-17")]
    public void ARatedFilmStatesItsCertificationInTheBylineAndDrawsNoRowForIt(string token)
    {
        var cut = RenderSe7enWith($"\"cert\":\"{token}\",\"certChecked\":true");

        // IT CARRIES THE WORD "Rated". The byline is a line of unlabelled facts, so a bare "R" between a
        // runtime and a score would have nothing to say what it measures -- the dt that used to do that
        // job went with the row. The token itself is passed through verbatim, lower case and all.
        Assert.Contains(
            "Rated " + token,
            cut.FindAll(".film-byline > span").Select(x => x.TextContent.Trim()));

        // AND THE ROW IS GONE FOR A FILM THAT HAS ONE. Only "not checked yet" still draws a row; leaving
        // the token in both places would state the same fact twice on one page.
        Assert.DoesNotContain("Content rating", Facts(cut, 0).Select(f => f.Term));
    }

    /// <remarks>
    /// The one row in this list present with no value, and the ground is that an ABSENT row would be a
    /// false statement here: absence means "nothing to report", true of a title TMDB was asked about and
    /// untrue of one nobody asked about. The default Se7en record is matched and carries neither member.
    /// </remarks>
    [Fact]
    public void AMatchedFilmNothingHasLookedAtSaysSo()
    {
        var (cut, _) = RenderFilm();

        Assert.Equal("Not checked yet", ContentRatingValue(cut));
    }

    /// <remarks>
    /// A stored false is NOT a completed lookup. The writer emits null or true only, but the field is a
    /// bool?, and a predicate written <c>is null</c> would send this to no row, asserting a lookup nobody
    /// ran.
    /// </remarks>
    [Fact]
    public void AStoredFalseIsStillNeverChecked()
    {
        var cut = RenderSe7enWith("\"certChecked\":false");

        Assert.Equal("Not checked yet", ContentRatingValue(cut));
    }

    /// <remarks>
    /// "Not rated" and "Unrated" are certification values and this film has none, so silence is the true
    /// answer. Asserted on the dt elements and the dd texts, never on the whole page's markup.
    /// </remarks>
    [Fact]
    public void AFilmTmdbCarriesNoCertificationForGetsNoRowAtAll()
    {
        var cut = RenderSe7enWith("\"certChecked\":true");

        Assert.Empty(ContentRatingTerms(cut));
        Assert.DoesNotContain("Not checked yet", cut.FindAll("dl.facts dd").Select(d => d.TextContent.Trim()));
    }

    /// <remarks>
    /// An unmatched record has no TMDB id, so it can never be checked and "Not checked yet" would promise a
    /// lookup that will never happen. The record is the fixture's third film, never looked at and carrying
    /// no id; its Match row still explains it.
    /// </remarks>
    [Fact]
    public void AnUnmatchedFilmGetsNoRatingRowBecauseItCanNeverBeChecked()
    {
        var (cut, _) = RenderFilm("/movies/u-d2f1c6e2");

        Assert.Empty(ContentRatingTerms(cut));
        Assert.DoesNotContain("Not checked yet", cut.FindAll("dl.facts dd").Select(d => d.TextContent.Trim()));
        Assert.Equal("Not matched", Facts(cut, 0).Single(f => f.Term == "Match").Value);
    }

    /// <remarks>
    /// A whitespace token is no token, decided once for the page, the tile and the filter. It must neither
    /// render an empty dd nor fall into two states: with the flag unset it is never checked, and with the
    /// flag true it is checked-with-none.
    /// </remarks>
    [Theory]
    [InlineData("\"cert\":\" \"", true)]
    [InlineData("\"cert\":\" \",\"certChecked\":false", true)]
    [InlineData("\"cert\":\" \",\"certChecked\":true", false)]
    public void AWhitespaceTokenIsNoTokenAndNeverAnEmptyValue(string members, bool saysNotCheckedYet)
    {
        var cut = RenderSe7enWith(members);

        if (saysNotCheckedYet)
        {
            Assert.Equal("Not checked yet", ContentRatingValue(cut));
        }
        else
        {
            Assert.Empty(ContentRatingTerms(cut));
        }

        Assert.DoesNotContain("", cut.FindAll("dl.facts dd").Select(d => d.TextContent.Trim()));
    }

    /// <remarks>
    /// Every pair is a div holding its dt and the dd right after it, and the div is a child of the dl: the
    /// two-column grid lives on that wrapper, so a bare dt and dd would be stray grid items. The never-checked
    /// state carries no class, no live region and nothing but its words: a state carried by styling alone
    /// would be colour-only, and a row that appears with the page must not be announced.
    /// </remarks>
    // BOTH CASES ARE NOW THE NEVER-CHECKED STATE, because that is the only state this row still draws:
    // a real token moved to the byline on 2026-12-24. The first case reaches it by saying nothing at all
    // and the second by a stored false, which are the two ways a lookup can be absent -- so the pair
    // still covers what it covered, the row's structure, rather than one case silently drawing nothing.
    [Theory]
    [InlineData("\"cert\":null")]
    [InlineData("\"certChecked\":false")]
    public void TheRowIsOneWrapperHoldingItsTermAndValueWithNothingStyledOrAnnounced(string members)
    {
        var cut = RenderSe7enWith(members);

        var dt = cut.FindAll("dl.facts dt").Single(t => t.TextContent.Trim() == "Content rating");
        var row = dt.ParentElement!;

        Assert.Equal("DIV", row.TagName);
        Assert.Equal("facts", row.ParentElement!.ClassName);
        Assert.Equal("DD", dt.NextElementSibling!.TagName);
        Assert.Equal(2, row.Children.Length);
        Assert.Null(row.GetAttribute("class"));
        Assert.Null(dt.NextElementSibling.GetAttribute("class"));
        // A query rooted at an element does not inspect that element, so the wrapper is matched itself.
        const string Forbidden = "[aria-live],[aria-atomic],[aria-relevant],[role=status],[role=alert],[role=log],[aria-label],abbr,[title]";
        Assert.False(row.Matches(Forbidden), "the wrapper div carries a live region, a label or a title");
        Assert.Empty(row.QuerySelectorAll(Forbidden));
    }

    /// <remarks>
    /// After Genres and before the library's own category: the TMDB-derived descriptors sit together and
    /// Match stays last as the qualifier for everything above it.
    /// </remarks>
    [Fact]
    public void TheRowSitsAfterGenresAndBeforeTheLibrarysOwnCategory()
    {
        var (cut, _) = RenderFilm();

        var terms = Facts(cut, 0).Select(f => f.Term).ToList();

        Assert.Equal(terms.IndexOf("Genres") + 1, terms.IndexOf("Content rating"));
        Assert.Equal(terms.IndexOf("Content rating") + 1, terms.IndexOf("Category in the library"));
        Assert.Equal("Match", terms[^1]);
    }

    /// <remarks>
    /// A row with nothing behind it is ABSENT and never padded with "Unknown": a value of "Unknown" is the
    /// page stating that the library knows the answer is unknown, when the truth is that the catalog has
    /// no field for it. The Match row is the one that always appears, because every record has a match to
    /// report -- including "no match at all", which is the band the whole page exists to surface.
    /// </remarks>
    [Fact]
    public void AFactWithNothingBehindItIsAbsentRatherThanPaddedWithAPlaceholder()
    {
        var (cut, _) = RenderFilm("/movies/u-d2f1c6e2");

        Assert.Equal([("Category in the library", "Documentary"), ("Match", "Not matched")], Facts(cut, 0));
    }

    /// <remarks>
    /// The band's own words, from <c>ConfidenceBand</c> and never retyped, so the page, the tile's badge and
    /// the build summary the owner reads cannot drift apart. An unmatched record's score is 0 and means
    /// nothing -- the pipeline writes 0 whatever the best candidate scored -- so it is not shown; the other
    /// two carry it, because "Needs review" without a number gives the owner nothing to judge by.
    /// </remarks>
    [Theory]
    [InlineData(AnnouncerTestExtensions.FilmAddress, "Matched, 95%")]
    [InlineData("/movies/601-88", "Needs review, 55%")]
    [InlineData("/movies/u-d2f1c6e2", "Not matched")]
    public void TheMatchRowCarriesTheBandsOwnWords(string address, string expected)
    {
        var (cut, _) = RenderFilm(address);

        Assert.Equal(expected, Facts(cut, 0).Single(f => f.Term == "Match").Value);
    }

    /// <remarks>
    /// THE SCORE IS THE SAME STRING IN EVERY CULTURE, and this is the test the deploy needed and did not
    /// have. The page used <c>Mc.ToString("P0")</c>, which asks the culture for its per-cent pattern, and the
    /// patterns differ by a space: en-US gives "95%", the INVARIANT culture and French and German give
    /// "95 %". A machine with no LANG set runs under the invariant culture, which is what a GitHub Actions
    /// runner is, so three tests that pinned the string a Windows box renders passed here and failed the
    /// deploy. The fix writes the sign itself and leaves the NUMBER to the culture, where digits and any
    /// grouping belong.
    /// <para>
    /// The empty name is the invariant culture, and it is the case that actually broke: the others are here
    /// because a reader whose browser is French is a real reader, and this site is lang="en" throughout, so a
    /// French space before the sign would be one French convention among English words.
    /// </para>
    /// </remarks>
    [Theory]
    [InlineData("")]
    [InlineData("en-US")]
    [InlineData("fr-FR")]
    [InlineData("de-DE")]
    public void TheMatchScoreReadsTheSameWhateverCultureTheBrowserIsIn(string culture)
    {
        using var scope = new CultureScope(culture);

        var (cut, _) = RenderFilm();

        Assert.Equal("Matched, 95%", Facts(cut, 0).Single(f => f.Term == "Match").Value);
    }

    /// <remarks>
    /// The owner's own fields are a CONTRACT: a key added by hand to the record store survives every build
    /// in between with no code change, and nothing in this project interprets the contents. So this asserts
    /// only the things the page decides -- the order, and which rows exist.
    /// <para>
    /// ORDINAL ORDER AND NOT THE DICTIONARY'S. <c>Dictionary&lt;,&gt;</c> enumerates in an order no
    /// documentation promises, and rows that moved between two loads of the same film would be SC 3.2.3
    /// Consistent Navigation's problem in miniature. The fixture's keys are deliberately out of order so
    /// that a page which sorted nothing would fail this rather than pass it by luck.
    /// </para>
    /// <para>
    /// A BLANK KEY OR A BLANK VALUE IS DROPPED, AND BLANK MEANS WHITESPACE. A dt with no text is a term a
    /// reader is told exists and cannot read, and a dd with no text is the same from the other side; both
    /// pass every automated check and say nothing. The fixture carries an empty value, an empty key and a
    /// value of ONE SPACE -- and the spaced one is the only one a filter written on a LENGTH lets through,
    /// so without it this assertion holds under the filter the page used to have.
    /// </para>
    /// </remarks>
    [Fact]
    public void TheOwnersOwnFieldsAreSortedAndTheBlankOnesAreDropped()
    {
        var (cut, _) = RenderFilm();

        Assert.Equal([("Case", "keep case"), ("Shelf", "B3")], Facts(cut, 1));
    }

    [Fact]
    public void AFilmWithNoExtraFieldsRendersNoAdditionalInformationSection()
    {
        var (cut, _) = RenderFilm("/movies/601-88");

        Assert.Single(cut.FindAll("dl.facts"));
        Assert.DoesNotContain("Additional information",
                              cut.Find("main").TextContent, StringComparison.Ordinal);
    }

    // ============================================================ the franchise, and the typed sort title

    /// <remarks>
    /// Its own paragraph, first in the state container and so directly under the h1, and NOT a fourth span
    /// in the byline: that row is unlabelled numeric facts separated only by a gap, where a proper noun
    /// reads as one more measurement. The byline is asserted whole beside it for that reason.
    /// </remarks>
    [Fact]
    public void AFranchiseIsItsOwnLineUnderTheTitleAndNotOneOfTheBylinesFacts()
    {
        var cut = RenderSe7enWith("\"fr\":\"Seven Sins\"");

        var line = cut.Find(".film-state > :first-child");
        Assert.Equal("P", line.TagName);
        Assert.Equal("film-franchise", line.ClassName);

        // THE WORD IS REAL TEXT, NOT A STYLE. It reads "Franchise Seven Sins" with no colon, and the
        // label is its own span so the weight that picks it out is the only thing the span does -- a
        // reader who cannot see the weight still hears the word, which is why it is not a ::before.
        Assert.Equal("Franchise Seven Sins", line.TextContent.Trim());
        Assert.Equal("Franchise", line.QuerySelector(".film-franchise-name")!.TextContent.Trim());
        Assert.DoesNotContain(":", line.TextContent);
        Assert.Equal("film-byline", line.NextElementSibling!.ClassName);
        Assert.Equal(
            new[] { "1995", "1h 50m", "8.4/10" },
            cut.FindAll(".film-byline > span").Select(s => s.TextContent.Trim()));
    }

    /// <remarks>
    /// The empty arm is the film with no franchise at all. The blank one is spaces in the published JSON. The
    /// pipeline trims the franchise and publishes null when nothing is left, so a store value of spaces never
    /// reaches the page; hand-edited published JSON could still carry one, and without the guard it would draw
    /// an empty paragraph that takes a row of its own.
    /// </remarks>
    [Theory]
    [InlineData("\"fr\":null")]
    [InlineData("\"fr\":\"  \"")]
    public void AFilmWithNoFranchiseOrABlankOneDrawsNoLineForIt(string members)
    {
        var cut = RenderSe7enWith(members);

        Assert.Empty(cut.FindAll(".film-franchise"));
        Assert.Equal("film-byline", cut.Find(".film-state > :first-child").ClassName);
    }

    /// <remarks>
    /// The whole list in order, because a row in the wrong place fails no assertion about itself. The dd is
    /// the bare string, and in this local build Match stays last as the qualifier on everything above it.
    /// </remarks>
    [Fact]
    public void ATypedSortTitleIsARowAfterThePurchaseAndBeforeMatch()
    {
        var cut = RenderSe7enWith("\"srt\":\"Se7en 1\",\"srtOwn\":true");

        Assert.Equal(
            [("Director", "David Fincher"),
             ("Genres", "Thriller"),
             ("Content rating", "Not checked yet"),
             ("Category in the library", "Thriller"),
             ("Collection", "The Se7en Collection"),
             ("Bought as part of", "New Line 3-Film Collection"),
             ("Sorts as", "Se7en 1"),
             ("Match", "Matched, 95%")],
            Facts(cut, 0));
    }

    /// <remarks>
    /// The sort title here differs from the title, which is what a derived one looks like: the pipeline
    /// stripped an article and nobody typed anything. Both builds, because the row and the section guard
    /// each carry the condition: the local build always draws the section, so it reads the row's copy, and
    /// the deployed build has nothing else to draw for this film, so it reads the guard's copy too.
    /// </remarks>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void ADerivedSortTitleIsNotReported(bool localOnly)
    {
        var cut = RenderUnlistedWith("\"srt\":\"Unlisted Film\"", localOnly);

        if (localOnly)
        {
            Assert.Equal([("Category in the library", "Documentary"), ("Match", "Not matched")], Facts(cut, 0));
        }
        else
        {
            Assert.Empty(cut.FindAll("dl.facts"));
            Assert.DoesNotContain(
                "Details", cut.FindAll(".page-section h2").Select(h => h.TextContent.Trim()));
        }
    }

    /// <remarks>
    /// The section is guarded as well as the row, so a film whose only fact is a typed sort title loses the
    /// heading and the row together if the guard does not name it.
    /// </remarks>
    [Fact]
    public void TheDeployedBuildDrawsTheDetailsSectionWhenATypedSortTitleIsTheOnlyFact()
    {
        var cut = RenderUnlistedWith("\"srt\":\"Unlisted 2\",\"srtOwn\":true", localOnly: false);

        Assert.Equal("Details", Assert.Single(cut.FindAll(".page-section h2")).TextContent.Trim());
        Assert.Equal([("Sorts as", "Unlisted 2")], Facts(cut, 0));
    }

    /// <remarks>
    /// <b>The sibling of <see cref="AFilmWithNoFranchiseOrABlankOneDrawsNoLineForIt"/>, and the two rows now
    /// guard the same hazard the same way.</b> The "Sorts as" row used to test <c>Srt</c> with
    /// <c>{ Length: &gt; 0 }</c>, which a string of spaces passes, so hand-edited published JSON would have
    /// drawn the heading over an empty dd -- exactly what the franchise test above exists to prevent, one
    /// screen apart in the same file. The pipeline cannot publish this shape: <c>MoviePipeline.Apply</c>
    /// trims <c>titles.sort</c> and writes null for <c>Srt</c> and <c>SrtOwn</c> together, so the guard is
    /// defensive and has no subject in any built catalogue.
    /// <para>
    /// The deployed build, because there the sort title is this film's ONLY remaining fact -- so a blank has
    /// to take the Details heading down with the row, which reads the section guard's copy of the condition
    /// as well as the row's.
    /// </para>
    /// </remarks>
    [Fact]
    public void ABlankTypedSortTitleDrawsNeitherTheRowNorTheSection()
    {
        var cut = RenderUnlistedWith("\"srt\":\"  \",\"srtOwn\":true", localOnly: false);

        Assert.Empty(cut.FindAll("dl.facts"));
        Assert.DoesNotContain("Details", cut.FindAll(".page-section h2").Select(h => h.TextContent.Trim()));
    }

    [Fact]
    public void InTheDeployedBuildTheSortTitleIsTheLastRow()
    {
        var cut = RenderUnlistedWith(
            "\"own\":\"A 2-Film Set\",\"srt\":\"Unlisted 2\",\"srtOwn\":true", localOnly: false);

        Assert.Equal([("Bought as part of", "A 2-Film Set"), ("Sorts as", "Unlisted 2")], Facts(cut, 0));
    }

    // ============================================================ the failure, and the retry

    /// <remarks>
    /// ONE constant for the visible paragraph and for the alert, so the seen and the spoken copies cannot
    /// drift. Asserted as the same STRING and not as two literals that happen to match today.
    /// </remarks>
    [Fact]
    public void AFailedFetchSaysTheSameWordsOnScreenAndAloud()
    {
        FocusHelperAnswers(false);
        var (cut, clock) = RenderFilm(outcome: CatalogOutcome.Failed);

        clock.Advance(Announcer.SettleDelay);

        Assert.Equal(FilmDetail.CouldNotLoad, Sentence(cut));
        Assert.Equal(Sentence(cut), Spoken().AlertText);
        Assert.Single(TryAgain(cut));
    }

    /// <remarks>
    /// THE FOCUS MOVE IS THE PRIMARY CHANNEL AND THE ALERT IS THE FALLBACK, which is one report for one
    /// failure. A reader lands on the container and hears its text as it lands, so raising the alert as well
    /// would say the same sentence twice -- once from the focus move and again a settle delay later when the
    /// assertive region interrupts with identical words. Driven from both answers of the helper, because the
    /// branch is which channel ran and not whether either did.
    /// </remarks>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void TheFailureIsReportedOnceByWhicheverChannelRan(bool focusMoves)
    {
        FocusHelperAnswers(focusMoves);
        var (cut, clock) = RenderFilm(outcome: CatalogOutcome.Failed);

        clock.Advance(Announcer.SettleDelay);

        Assert.NotNull(cut);
        Assert.Single(JSInterop.Invocations[FocusHelper]);
        Assert.Equal(focusMoves ? "" : FilmDetail.CouldNotLoad, Spoken().AlertText);
    }

    /// <remarks>
    /// The keepers are the shared list, not a copy: a page that kept its own would hand focus to a reader on
    /// one route and refuse it on the next with nothing on screen to say which was the odd one.
    /// <c>MoviesFilterTests</c> pins the same pair reaching the same helper from the movies page.
    /// </remarks>
    [Fact]
    public void TheFocusMoveAsksTheSharedKeeperListAndNotACopyOfIt()
    {
        FocusHelperAnswers(true);
        var (cut, _) = RenderFilm(outcome: CatalogOutcome.Failed);

        Assert.NotNull(cut);
        var call = Assert.Single(JSInterop.Invocations[FocusHelper]);
        Assert.Equal(new[] { "#main-content", "#app h1" }, call.Arguments[1]);
    }

    /// <remarks>
    /// THE BUTTON IS THE DIFFERENCE BETWEEN A FAILURE AND A WRONG ADDRESS, and it is the whole reason
    /// <c>CatalogService.GetFilmAsync</c> reports Ready-with-null rather than folding it into Failed. A
    /// retry over an address no number of fetches will resolve is a button that cannot help, and a reader
    /// who presses it learns nothing except that it did nothing.
    /// </remarks>
    [Theory]
    [InlineData("/movies/" + MissingKey, 0)]
    [InlineData(AnnouncerTestExtensions.FilmAddress, 0)]
    public void OnlyAFailedFetchOffersARetry(string address, int buttons)
    {
        var (cut, _) = RenderFilm(address);

        Assert.Equal(buttons, TryAgain(cut).Count);
    }

    /// <remarks>
    /// aria-disabled, never the disabled ATTRIBUTE: disabling the focused element blurs it and drops focus
    /// to &lt;body&gt;, which is the same defect the focus move on failure exists to fix, at the other end.
    /// The click still arrives while a retry is in flight and is ignored in C# instead.
    /// </remarks>
    [Fact]
    public void TheRetryButtonIsNeverTheDisabledAttribute()
    {
        FocusHelperAnswers(true);
        var (cut, _) = RenderFilm(outcome: CatalogOutcome.Failed);

        var button = cut.Find("button.try-again");
        Assert.False(button.HasAttribute("disabled"));
        Assert.Null(button.GetAttribute("aria-disabled"));   // not retrying yet
    }

    // ============================================================ what the page says, and when

    /// <remarks>
    /// THE NAME IS SAID ONLY WHERE A READER HAS NOT ALREADY HEARD IT, and these two tests are the pair that
    /// makes that condition falsifiable. On a COLD arrival the fetch is genuinely in flight, a render
    /// commits while the heading still reads "Loading movie", FocusOnNavigate has already landed on it, and
    /// the polite region is the only channel that will ever name the film.
    /// </remarks>
    [Fact]
    public async Task AColdArrivalSaysTheFilmsNameBecauseTheHeadingSaidLoadingWhenFocusLanded()
    {
        var (cut, clock) = RenderColdFilm();

        await SettledAsync(cut, "Se7en");
        clock.Advance(Announcer.SettleDelay);

        Assert.Equal("Se7en", Spoken().StatusText);
        Assert.Equal("", Spoken().AlertText);
    }

    /// <remarks>
    /// The middle of the cold arrival, which the test above cannot show because by the time its render call
    /// returns the fetch has finished. A held fetch is the only way to read the page WHILE it is loading,
    /// and what matters there is that nothing has been said yet: an announcement raised before the state
    /// arrived would be the loading copy spoken over the focus move that had just read the same words off
    /// the heading.
    /// </remarks>
    [Fact]
    public void NothingIsSaidWhileTheFilmIsStillLoading()
    {
        var gate = new StubCatalog.Gate();
        var (clock, stub) = this.AddAnnouncerAndCatalog(
            gate.Holding(AnnouncerTestExtensions.Responder(CatalogOutcome.Ready)));
        stub.Serves(StubCatalog.Meta, AnnouncerTestExtensions.MetaResponder(CatalogOutcome.Ready));

        var cut = this.RenderAppAt(AnnouncerTestExtensions.FilmAddress);

        Assert.Equal(FilmDetail.LoadingVisible, Heading(cut));
        Assert.Equal(FilmDetail.LoadingVisible, Sentence(cut));
        Assert.Empty(TryAgain(cut));

        clock.Advance(Announcer.SettleDelay);
        Assert.Equal("", Spoken().StatusText);
        Assert.Equal("", Spoken().AlertText);

        gate.Open();
    }

    /// <remarks>
    /// The other half, and the common case: arriving from a tile on the movies page, where the catalog is
    /// already in memory. The page is Ready on its FIRST render, so FocusOnNavigate lands on a heading that
    /// already holds the film's name and a reader hears it from the focus move. Announcing as well would be
    /// the same words twice for one event -- rule R3, which forbids announcing the text of whatever focus
    /// has just moved to.
    /// <para>
    /// This is also the test that would fail if the guard were removed, which is the point of writing it:
    /// the cold case above passes either way.
    /// </para>
    /// </remarks>
    [Fact]
    public void AWarmArrivalSaysNothingBecauseTheFocusMoveAlreadyReadTheName()
    {
        var (cut, clock) = RenderFilm();

        Assert.Equal("Se7en", Heading(cut));
        clock.Advance(Announcer.SettleDelay);

        Assert.Equal("", Spoken().StatusText);
        Assert.Equal("", Spoken().AlertText);
    }

    /// <remarks>
    /// A SUCCESSFUL RETRY MOVES FOCUS AND SAYS NOTHING. The Try again button the reader was standing on has
    /// gone, so focus would otherwise drop to &lt;body&gt;; landing on the heading, which now holds the
    /// film's name, reports the success in the words on screen. An announcement after it would be the same
    /// name twice, which is the R3 case again and is why the focus move claims the report.
    /// </remarks>
    [Fact]
    public async Task ASuccessfulRetryMovesFocusToTheHeadingAndDoesNotAlsoAnnounce()
    {
        FocusHelperAnswers(false);
        var (clock, stub) = this.AddAnnouncerAndCatalog(
            StubCatalog.Throws(new HttpRequestException("the stub was asked to fail")),
            AnnouncerTestExtensions.Responder(CatalogOutcome.Ready));
        stub.Serves(StubCatalog.Meta, AnnouncerTestExtensions.MetaResponder(CatalogOutcome.Ready));

        var cut = this.RenderAppAt(AnnouncerTestExtensions.FilmAddress);
        clock.Advance(Announcer.SettleDelay);
        Assert.Equal(FilmDetail.CouldNotLoad, Spoken().AlertText);

        await cut.Find("button.try-again").ClickAsync(new());
        cut.WaitForAssertion(() => Assert.Equal("Se7en", Heading(cut)));
        clock.Advance(Announcer.SettleDelay);

        // The heading, outright: the control that had focus no longer exists, so there is nothing to ask
        // the keeper list about. FocusAsync() goes through a different interop identifier from the helper.
        Assert.NotEmpty(JSInterop.Invocations[BuiltInFocus]);

        // R5: the failure has ended as far as the reader is concerned, and nothing new is said.
        Assert.Equal("", Spoken().AlertText);
        Assert.Equal("", Spoken().StatusText);
    }

    // ============================================================ one film replaced by another

    /// <remarks>
    /// THE ROUTER REUSES THIS COMPONENT when one film's address replaces another's, which is why the fetch
    /// is in <c>OnParametersSetAsync</c> and not in <c>OnInitializedAsync</c>: with it in OnInitialized the
    /// second film would never be looked up and the page would show the first for ever. There is no link
    /// between two films on the page yet, so this is reached by navigation -- and by a back button, which is
    /// the same thing and is how a reader will actually meet it.
    /// </remarks>
    [Fact]
    public void ReplacingOneFilmsAddressWithAnothersLooksUpTheOtherFilm()
    {
        var (cut, _) = RenderFilm();
        var nav = Services.GetRequiredService<Microsoft.AspNetCore.Components.NavigationManager>();

        Assert.Equal("Se7en", Heading(cut));

        nav.NavigateTo("/movies/601-88");
        cut.WaitForAssertion(() => Assert.Equal("The Peeled Edition", Heading(cut)));

        // And the new film's own facts, not the old one's: a page that re-read only the heading would pass
        // the assertion above while leaving Se7en's cast and collection on screen.
        Assert.Empty(cut.FindAll("ul.film-cast"));
        Assert.DoesNotContain("The Se7en Collection", cut.Find("main").TextContent, StringComparison.Ordinal);
    }

    /// <remarks>
    /// A second film is a second thing the reader needs telling about, so the announcement guard resets with
    /// the key. Without the reset the first film would claim the report for every film after it.
    /// </remarks>
    [Fact]
    public async Task ASecondFilmGetsItsOwnAnnouncementRatherThanInheritingTheFirstsSilence()
    {
        var (cut, clock) = RenderColdFilm();
        await SettledAsync(cut, "Se7en");
        clock.Advance(Announcer.SettleDelay);
        Assert.Equal("Se7en", Spoken().StatusText);

        // The catalog is in memory now, so the second film arrives warm -- which is exactly the case the
        // guard silences. What must NOT survive is the first film's name standing in the region over the
        // second film's page.
        Nav().NavigateTo("/movies/601-88");
        await SettledAsync(cut, "The Peeled Edition");
        clock.Advance(Announcer.SettleDelay);

        Assert.Equal("", Spoken().StatusText);
    }

    // ============================================================ what the page leaves behind

    /// <remarks>
    /// R7: clear what this page set, and raise nothing new. Without it a film's name sits in
    /// #status-announcer, readable in browse mode, long after the reader has left the film -- the announcer
    /// is a scoped singleton and MainLayout survives navigation.
    /// <para>
    /// #route-announcer is deliberately NOT cleared, and this is the test that would fail if it were:
    /// RouteAnnouncer writes the next page's name during the same navigation, and a clear from this page's
    /// Dispose would land after it on any order where the component is disposed last, dropping the name of
    /// the page the reader has just arrived at.
    /// </para>
    /// </remarks>
    [Fact]
    public async Task LeavingAFilmClearsWhatItSaidAndLeavesTheNextPagesNameAlone()
    {
        var (cut, clock) = RenderColdFilm();
        await SettledAsync(cut, "Se7en");
        clock.Advance(Announcer.SettleDelay);
        Assert.Equal("Se7en", Spoken().StatusText);

        var focusesBeforeLeaving = JSInterop.Invocations[FocusBySelector].Count;
        Nav().NavigateTo("/movies");

        // Wait for the navigation's after-render chain, not just for the publish. The route name is published
        // synchronously by RouteAnnouncer's LocationChanged handler, so it is already armed here -- but
        // RenderCommitted re-arms a pending message to now + SettleDelay, and renders commit on the renderer's
        // thread while Advance runs on this one. A re-arm landing DURING the advance, after it has moved the
        // clock, pushes the delivery past the window and leaves RouteText empty, which is the "expected Movies,
        // actual empty" failure seen under full-suite load and never in isolation. ClearObserved caps the
        // re-arm at one per message, so letting that one happen first makes the advance deterministic.
        cut.WaitForAssertion(
            () => Assert.True(JSInterop.Invocations[FocusBySelector].Count > focusesBeforeLeaving));

        clock.Advance(Announcer.SettleDelay);

        Assert.Equal("", Spoken().AlertText);
        Assert.Equal("Movies", Spoken().RouteText);
        Assert.DoesNotContain("Se7en", Spoken().StatusText, StringComparison.Ordinal);
    }
}
