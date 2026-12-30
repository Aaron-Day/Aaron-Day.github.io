using System.Reflection;
using Bunit;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.DependencyInjection;
using MovieLibrary.Web.Services;

namespace MovieLibrary.Web.Tests;

/// <summary>
/// The real router, the real layout and the real nav, with only the clock replaced. What these pin: when the route
/// text is produced, when it is not, and that it is never written inside the synchronous navigation chain -- so the
/// new page's render and the focus move that accompanies it always precede it, whatever order the LocationChanged
/// handlers ran in. What they cannot pin: how a screen reader orders a focus change against a live-region update.
/// That is the device pass.
/// </summary>
public class RouteAnnouncerTests : BunitContext
{
    private const string FocusBySelector = "Blazor._internal.domWrapper.focusBySelector";

    private readonly ManualTimeProvider clock;
    private readonly Announcer announcer;
    private readonly NavigationManager nav;

    public RouteAnnouncerTests()
    {
        JSInterop.Mode = JSRuntimeMode.Loose;
        clock = this.AddAnnouncer();
        announcer = Services.GetRequiredService<Announcer>();
        nav = Services.GetRequiredService<NavigationManager>();
    }

    // Through AppUnderTest, not a local copy: MarkupContractTests renders the same way, and a service a
    // later page needs has to be registerable in one helper rather than in each test class that renders.
    private IRenderedComponent<App> RenderAt(string path) => this.RenderAppAt(path);

    private void Settle() => clock.Advance(TimeSpan.FromHours(1));

    private static string RouteText(IRenderedComponent<App> cut) => cut.Find("#route-announcer").TextContent;

    [Theory]
    [InlineData("/")]
    [InlineData("/movies")]
    [InlineData("/zzz")]
    public void TheFirstLoadIsSilentBecauseTheBrowserAlreadyAnnouncedIt(string path)
    {
        var cut = RenderAt(path);
        Settle();

        Assert.Equal(string.Empty, RouteText(cut));
        Assert.Equal(string.Empty, announcer.RouteText);
    }

    [Fact]
    public void ArrivingOnAnotherPageAnnouncesItsName()
    {
        var cut = RenderAt("/zzz");

        nav.NavigateTo("/movies");
        Settle();

        cut.WaitForAssertion(() => Assert.Equal("Movies", RouteText(cut)));
    }

    [Fact]
    public void AnUnknownUrlIsAnnouncedAsNotFoundWhichAlsoProvesTheLayoutSurvivesThatNavigation()
    {
        var cut = RenderAt("/movies");

        nav.NavigateTo("/zzz");
        Settle();

        // If the not-found page were rendered through a fresh layout, the announcer would be rebuilt, treat
        // /zzz as a first load and say nothing.
        cut.WaitForAssertion(() => Assert.Equal("Page not found", RouteText(cut)));
    }

    [Fact]
    public void AChangeOfQueryStringOrFragmentAloneAnnouncesNothing()
    {
        var cut = RenderAt("/movies");

        nav.NavigateTo("/movies?q=a", replace: true);
        nav.NavigateTo("/movies?q=ab", replace: true);
        nav.NavigateTo("/movies?q=ab&genre=Drama&page=2", replace: true);
        nav.NavigateTo("/movies?q=ab#results");
        Settle();
        Assert.Equal(string.Empty, RouteText(cut));

        // Positive control, so the silence above cannot be the harness not working.
        nav.NavigateTo("/zzz");
        Settle();
        cut.WaitForAssertion(() => Assert.Equal("Page not found", RouteText(cut)));
    }

    [Theory]
    [InlineData("/Movies")]
    [InlineData("/movies/")]
    [InlineData("/MOVIES/?q=a")]
    public void TheSamePageUnderADifferentCaseOrTrailingSlashIsNotANewPage(string path)
    {
        var cut = RenderAt("/movies");

        nav.NavigateTo(path);
        Settle();

        Assert.Equal(string.Empty, RouteText(cut));
    }

    [Fact]
    public void TheTwoAddressesOfTheFilmsPageEachAnnounceWhenYouMoveBetweenThem()
    {
        // No redirect exists, so "/" is where a first visit lands and "/movies" is where the nav link goes. The
        // user did navigate and the URL did change, so they hear the name; FocusOnNavigate does not fire for it.
        var cut = RenderAt("/");

        nav.NavigateTo("/movies");
        Settle();

        cut.WaitForAssertion(() => Assert.Equal("Movies", RouteText(cut)));
    }

    [Fact]
    public void MovingToAnotherPageCommitsTheRegionEmptyBeforeTheNewName()
    {
        // The old name said "even though the text is the same as before", which this does not test: the text
        // immediately before the final leg is "Page not found" and the new text is "Movies", so Contains(empty)
        // holds for any change at all. What it does prove is that the region is committed EMPTY in a render of
        // its own before the new name, which is the gap a reader needs. Identical-consecutive coverage belongs
        // at Announcer level, where ARepeatedMessageIsClearedFirst... has it; do not try to recreate it here.
        var cut = RenderAt("/zzz");
        var committed = new List<string>();
        cut.OnMarkupUpdated += (_, _) => committed.Add(RouteText(cut));

        nav.NavigateTo("/movies"); Settle();
        cut.WaitForAssertion(() => Assert.Equal("Movies", RouteText(cut)));
        nav.NavigateTo("/zzz"); Settle();
        cut.WaitForAssertion(() => Assert.Equal("Page not found", RouteText(cut)));
        committed.Clear();
        nav.NavigateTo("/movies"); Settle();
        cut.WaitForAssertion(() => Assert.Equal("Movies", RouteText(cut)));

        Assert.Contains(string.Empty, committed);   // cleared between, never Movies straight over Movies
    }

    // The walk itself lives in AppUnderTest so that MarkupContractTests drives its contracts from the same
    // route set. This stays only as the MemberData hook xunit needs on the test class.
    public static IEnumerable<object[]> RouteTemplates() => AppUnderTest.RouteTemplateData();

    // The table in RouteAnnouncer is typed by hand. A page added without an entry would be announced as
    // "Page not found" on a page that exists, which is a false statement. This turns that into a failing build.
    [Theory]
    [MemberData(nameof(RouteTemplates))]
    public void EveryRouteTheSiteServesIsAnnouncedByTheNameItsOwnHeadingGives(string template)
    {
        var path = AppUnderTest.AddressOf(template);
        var cut = RenderAt(template == "/not-found" ? "/movies" : "/zzz");

        nav.NavigateTo(path);
        Settle();

        // A ROUTE WHOSE NAME IS NOT IN ITS ADDRESS. A film's page is named by the film, which lives in the
        // catalog: the key says "807-110" and the heading says "Se7en", so there is nothing to read off
        // the path. PageNameFor returns null for it and the handler writes the region EMPTY -- never a
        // guess, and never the previous page's name left standing over a film that is still loading. A
        // series and an episode are the same case. The unplaced episode route is the one that LOOKS like an
        // exception and is not: its address does carry the row's name, but as a slug, and RowSlug folds
        // case, punctuation and accents, so "another-stray-row" cannot be turned back into the row's text
        // and may match no row at all.
        //
        // A GAME'S PAGE IS THE SAME CASE and arrived with the "games/" prefix arm. The address carries a
        // HANDLE -- "azul-stained-glass-of-sintra" -- and the heading carries the game's own text, and a
        // handle is lower-cased and hyphenated, so there is nothing to read back off the path. Without that
        // arm every game page would announce "Page not found" while being a page that exists, which is what
        // this assertion holds it to from here on.
        //
        // THIS IS NOT A HOLE IN THIS CONTRACT, which is the thing to check before accepting the branch. The
        // null arm is reached only by an explicit "movies/", "tv/" or "games/" prefix, so a page added with
        // no entry still falls through to "Page not found" and still fails the assertion below. What the
        // branch gives
        // up is this test's cover for the detail page's OWN announcement, and that is covered instead by
        // FilmDetailTests, EpisodeDetailTests and GameDetailTests, which drive the cached and the uncached
        // arrival separately
        // -- the two differ in whether a reader has already heard the name from the focus move, and a
        // reflective walk cannot choose which of them it gets.
        if (template.Contains('{', StringComparison.Ordinal))
        {
            cut.WaitForAssertion(() => Assert.Equal(string.Empty, RouteText(cut)));
            cut.WaitForAssertion(() => Assert.Equal(string.Empty, announcer.RouteText));
            return;
        }

        var heading = cut.Find("main h1").TextContent.Trim();
        cut.WaitForAssertion(() => Assert.Equal(heading, RouteText(cut)));
    }

    /// <remarks>
    /// The positive control for the branch above, and the reason the branch is not just "skip the hard
    /// one": arriving on a film page must CLEAR the name of the page the reader came from. Without the
    /// clear, #route-announcer would still read "Movies" while a film page was loading -- stale in browse
    /// mode, and the one state where a reader is most likely to go looking for where they are.
    /// </remarks>
    [Fact]
    public void ArrivingOnAFilmClearsThePreviousPagesNameRatherThanLeavingItStanding()
    {
        var cut = RenderAt("/zzz");

        nav.NavigateTo("/movies");
        Settle();
        cut.WaitForAssertion(() => Assert.Equal("Movies", RouteText(cut)));

        nav.NavigateTo(AnnouncerTestExtensions.FilmAddress);
        Settle();
        cut.WaitForAssertion(() => Assert.Equal(string.Empty, RouteText(cut)));

        // And leaving one puts the next page's name back, so the clear is not a region this page breaks on
        // its way through.
        nav.NavigateTo("/movies");
        Settle();
        cut.WaitForAssertion(() => Assert.Equal("Movies", RouteText(cut)));
    }

    /// <remarks>
    /// One film's address replaced by another's is a page change the announcer must still notice, even
    /// though both are the same route template and both clear the region. It is the same shape as the two
    /// addresses of the movies page, from the other side: if PagePath ever stopped including the key, this
    /// would be a filter change and the second film would be announced as nothing at all -- which is also
    /// what would happen if the detail page itself stopped resetting on a new key.
    /// </remarks>
    [Fact]
    public void MovingFromOneFilmToAnotherIsAPageChangeAndNotAFilterChange()
    {
        var cut = RenderAt("/movies");

        nav.NavigateTo(AnnouncerTestExtensions.FilmAddress);
        Settle();
        cut.WaitForAssertion(() => Assert.Equal(string.Empty, RouteText(cut)));

        nav.NavigateTo("/movies/601-88");
        Settle();

        // The heading is the proof the navigation was taken as a page change at all: the component is
        // REUSED across these two addresses, so a page that ignored the new key would still say "Se7en".
        cut.WaitForAssertion(() => Assert.Equal("The Peeled Edition", cut.Find("main h1").TextContent.Trim()));
        Assert.Equal(string.Empty, RouteText(cut));
    }

    [Fact]
    public void TheNameIsNotWrittenSynchronouslyWithTheNavigationThatAlreadyAskedForTheFocusMove()
    {
        // What this proves is asynchrony, not an ordering between speech events: by the time the navigation call
        // returns the router has rendered and FocusOnNavigate has asked for the h1, and the route text is still
        // empty, so the write cannot be part of that synchronous chain. Whether a reader then speaks the focus
        // change before the region is a device question these tests cannot reach.
        var cut = RenderAt("/zzz");
        Assert.Single(JSInterop.Invocations[FocusBySelector]);

        nav.NavigateTo("/movies");

        // By now the router has rendered the new page and FocusOnNavigate has asked for the h1. The text has
        // not appeared yet; it follows the settle delay, so a speech queue sees the focus change first.
        Assert.Equal(2, JSInterop.Invocations[FocusBySelector].Count);
        Assert.Equal(string.Empty, RouteText(cut));

        Settle();
        cut.WaitForAssertion(() => Assert.Equal("Movies", RouteText(cut)));
    }

    [Fact]
    public void NavigatingBetweenTheTwoAddressesOfOnePageMovesNoFocusAndTheNameIsStillNotWrittenAtOnce()
    {
        // Same shape as above, for the one navigation FocusOnNavigate does not fire for. Nothing else moves
        // focus either, and the route text is still empty when the navigation call returns.
        var cut = RenderAt("/");

        nav.NavigateTo("/movies");

        Assert.Single(JSInterop.Invocations[FocusBySelector]);
        JSInterop.VerifyNotInvoke("Blazor._internal.domWrapper.focus");
        Assert.Equal(string.Empty, RouteText(cut));

        Settle();
        cut.WaitForAssertion(() => Assert.Equal("Movies", RouteText(cut)));
    }

#if DEBUG
    /// <summary>
    /// The announcer's editor entries are typed by hand in RouteAnnouncer, whose name table is private, so the
    /// equality with each page's heading is asserted the way every other name here is: by arriving at the
    /// route and reading what the region says. Compared with the page's own constant and never a repeated
    /// literal, which could drift together with the table's and prove nothing. Debug only, because in Release
    /// the web project does not reference the editor, these addresses are not routed and the announcer has no
    /// entry for them -- the test not compiling is the correct outcome there.
    /// </summary>
    [Theory]
    [InlineData("/editor", typeof(MovieLibrary.Web.Editor.Pages.MovieEditor))]
    [InlineData("/editor/movies", typeof(MovieLibrary.Web.Editor.Pages.MovieEditor))]
    [InlineData("/editor/tv", typeof(MovieLibrary.Web.Editor.Pages.TvEditor))]
    public async Task TheEditorIsAnnouncedByTheNameOfItsHeadingCharacterForCharacter(string address, Type page)
    {
        var heading = (string)page
            .GetField("Heading", BindingFlags.NonPublic | BindingFlags.Static)!
            .GetRawConstantValue()!;
        var cut = RenderAt("/zzz");

        nav.NavigateTo(address);
        Settle();

        cut.WaitForAssertion(() => Assert.Equal(heading, RouteText(cut)));

        // The editor's LocalDirectory is async-disposable only, and this class is disposed synchronously by
        // xunit, which the container refuses. Disposed here, asynchronously, so the refusal never arises.
        await DisposeAsync();
    }

    /// <summary>
    /// The twin of the rule above for the games page, which the editor serves beside the two above. A new
    /// route with no entry in that private table is announced as "Page not found" on a page that exists, and
    /// nothing else in either suite would notice.
    /// </summary>
    [Fact]
    public async Task TheGameEditorIsAnnouncedByTheNameOfItsHeadingCharacterForCharacter()
    {
        var cut = RenderAt("/zzz");

        nav.NavigateTo("/editor/games");
        Settle();

        cut.WaitForAssertion(() => Assert.Equal(MovieLibrary.Web.Editor.Pages.GameEditor.Heading, RouteText(cut)));
        Assert.Equal("Game editor", RouteText(cut));

        // And the deeper address is not swallowed by the editor's own: the two are told apart, so arriving at
        // the games page never announces the movie editor's name.
        Assert.NotEqual(MovieLibrary.Web.Editor.Pages.MovieEditor.Heading, RouteText(cut));

        await DisposeAsync();
    }
#endif

    [Fact]
    public async Task TheRouteAnnouncerStopsListeningWhenTheLayoutGoes()
    {
        RenderAt("/movies");
        await DisposeComponentsAsync();

        nav.NavigateTo("/zzz");
        Settle();

        Assert.Equal(string.Empty, announcer.RouteText);
    }
}
