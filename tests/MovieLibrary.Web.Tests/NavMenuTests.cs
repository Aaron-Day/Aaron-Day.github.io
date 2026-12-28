using Bunit;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.DependencyInjection;
using MovieLibrary.Web.Layout;

namespace MovieLibrary.Web.Tests;

public class NavMenuTests : BunitContext
{
    [Fact]
    public void RendersExactlyOneNavLandmarkNamedMain()
    {
        var cut = Render<NavMenu>();

        var nav = Assert.Single(cut.FindAll("nav"));
        // Task 6 adds <nav aria-label="Pagination">, so this one has to be told apart by its name.
        Assert.Equal("Main", nav.GetAttribute("aria-label"));
    }

    [Fact]
    public void RendersOneLinkPerNavItem()
    {
        var cut = Render<NavMenu>();

        // All three routes exist now. A link to a route that does not exist would be a dead link, which
        // is why this stood at one for as long as /tv did not answer -- and why the labels are pinned
        // against each page's own h1 elsewhere, so a label changed in one place and not the other fails
        // there instead of silently passing here.
        var links = cut.FindAll("#nav-links a");

        Assert.Equal(new[] { "Movies", "TV", "Lists" }, links.Select(a => a.TextContent.Trim()));
        Assert.Equal(new[] { "movies", "tv", "lists" }, links.Select(a => a.GetAttribute("href")));
    }

    /// <summary>
    /// Every nav link says the same word as the heading of the page it leads to.
    /// </summary>
    /// <remarks>
    /// SC 2.4.4 Link Purpose (In Context) and SC 3.2.4 Consistent Identification both want these two to
    /// agree, and before this they were literals in separate files with nothing holding them together:
    /// "TV" in the nav and "Television" on the page would have been a green build, and a reader who
    /// followed the link would have had no confirmation they had arrived anywhere in particular.
    /// <para>
    /// The LABEL and the H1, not the label and the route announcer's name -- the announcement is already
    /// pinned to the h1 by <c>RouteAnnouncerTests</c>, so going through it would make this test pass on a
    /// page whose heading had changed with the announcement. Each item's FIRST path is used, which is the
    /// address its href resolves to.
    /// </para>
    /// </remarks>
    [Fact]
    public void EveryNavLinkSaysWhatTheHeadingOfItsPageSays()
    {
        Assert.NotEmpty(NavMenu.Items);

        foreach (var item in NavMenu.Items)
        {
            // A context per item: the app is rendered at a different address each time round, and bUnit
            // seals its service provider on the first resolve.
            using var page = new BunitContext();
            page.JSInterop.Mode = JSRuntimeMode.Loose;
            page.AddAnnouncer();

            var heading = page.RenderAppAt("/" + item.Href).Find("h1").TextContent.Trim();

            Assert.Equal(item.Label, heading);
        }
    }

    /// <summary>
    /// The wall's nav label, its heading and its spoken route name are one word, and that word is
    /// "Movies". SC 2.4.4 Link Purpose and SC 3.2.4 Consistent Identification both want the link and the
    /// page it leads to to say the same thing.
    /// </summary>
    /// <remarks>
    /// The label and the h1 are asserted here; <c>RouteAnnouncerTests</c> holds the spoken name to the h1.
    /// They live in three files -- NavMenu's Items, Movies.razor's h1 and RouteAnnouncer's PageNameFor --
    /// and nothing but tests holds them together.
    /// </remarks>
    [Fact]
    public void TheMoviesWallIsCalledMoviesEverywhereAReaderMeetsIt()
    {
        Assert.Equal("Movies", NavMenu.Items[0].Label);
        Assert.Equal("movies", NavMenu.Items[0].Href);

        using var page = new BunitContext();
        page.JSInterop.Mode = JSRuntimeMode.Loose;
        page.AddAnnouncer();

        Assert.Equal("Movies", page.RenderAppAt("/movies").Find("h1").TextContent.Trim());
    }

    [Fact]
    public void TheBrandLinksToTheRoot()
    {
        var cut = Render<NavMenu>();

        var brand = cut.Find("a.brand");
        Assert.Equal("Aaron's library", brand.TextContent.Trim());
        Assert.Equal("", brand.GetAttribute("href"));   // "" resolves to the base, "/", not to a page called anything
    }

    [Fact]
    public void TheActiveLinkIsMarkedForAssistiveTechnologyNotJustPainted()
    {
        Services.GetRequiredService<NavigationManager>().NavigateTo("/movies");
        var cut = Render<NavMenu>();

        var link = cut.Find("#nav-links a");
        Assert.Contains("active", link.ClassList);
        Assert.Equal("page", link.GetAttribute("aria-current"));
    }

    [Fact]
    public void TheLinkIsNotMarkedCurrentOnAnotherRoute()
    {
        Services.GetRequiredService<NavigationManager>().NavigateTo("/somewhere-else");
        var cut = Render<NavMenu>();

        var link = cut.Find("#nav-links a");
        Assert.DoesNotContain("active", link.ClassList);
        Assert.Null(link.GetAttribute("aria-current"));
    }

    [Theory]
    [InlineData("/")]
    [InlineData("/movies")]
    [InlineData("/movies?genre=Drama&page=3")]
    [InlineData("/movies#results")]
    [InlineData("/movies/")]
    [InlineData("/Movies")]   // the router is case-insensitive, so the nav has to be
    [InlineData("/MOVIES?genre=Drama")]
    public void MoviesIsCurrentOnEveryAddressThatServesTheMoviesPage(string path)
    {
        // "/" and "/movies" are one page. NavLink cannot express "either path", so the menu computes it.
        Services.GetRequiredService<NavigationManager>().NavigateTo(path);
        var cut = Render<NavMenu>();

        var link = cut.Find("#nav-links a");
        Assert.Contains("active", link.ClassList);
        Assert.Equal("page", link.GetAttribute("aria-current"));
    }

    [Theory]
    [InlineData("/zzz")]
    [InlineData("/not-found")]
    [InlineData("/moviesx")]
    [InlineData("/movies/123")]   // no detail route exists in Part A, so it is not the Movies page
    public void MoviesIsNotCurrentElsewhere(string path)
    {
        Services.GetRequiredService<NavigationManager>().NavigateTo(path);
        var cut = Render<NavMenu>();

        var link = cut.Find("#nav-links a");
        Assert.DoesNotContain("active", link.ClassList);
        Assert.Null(link.GetAttribute("aria-current"));
    }

    [Fact]
    public void TheCurrentMarkFollowsNavigationWithoutARerenderFromOutside()
    {
        var nav = Services.GetRequiredService<NavigationManager>();
        nav.NavigateTo("/zzz");
        var cut = Render<NavMenu>();
        Assert.Null(cut.Find("#nav-links a").GetAttribute("aria-current"));

        nav.NavigateTo("/");
        cut.WaitForAssertion(() => Assert.Equal("page", cut.Find("#nav-links a").GetAttribute("aria-current")));

        nav.NavigateTo("/zzz");
        cut.WaitForAssertion(() => Assert.Null(cut.Find("#nav-links a").GetAttribute("aria-current")));
    }

    [Fact]
    public void TheLinkCarriesNoNavLinkClassBecauseNothingStylesIt()
    {
        var cut = Render<NavMenu>();

        Assert.DoesNotContain("nav-link", cut.Find("#nav-links a").ClassList);
    }

    [Fact]
    public async Task TheMenuUnsubscribesFromLocationChangesWhenItIsDisposed()
    {
        var nav = Services.GetRequiredService<NavigationManager>();
        var before = LocationChangedSubscribers(nav);

        Render<NavMenu>();
        Assert.Equal(before + 1, LocationChangedSubscribers(nav));

        await DisposeComponentsAsync();
        Assert.Equal(before, LocationChangedSubscribers(nav));
    }

    // NavigationManager exposes no subscriber count. Reading its backing field is brittle, so a framework
    // rename fails this helper loudly instead of letting the leak test pass vacuously.
    private static int LocationChangedSubscribers(NavigationManager nav)
    {
        var field = typeof(NavigationManager).GetField("_locationChanged",
            System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic);
        Assert.True(field is not null, "NavigationManager no longer has _locationChanged; update this helper");
        return (field.GetValue(nav) as Delegate)?.GetInvocationList().Length ?? 0;
    }
}
