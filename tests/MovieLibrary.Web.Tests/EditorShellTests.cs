using Bunit;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.WebAssembly.Hosting;
using Microsoft.Extensions.DependencyInjection;
using MovieLibrary.Web.Editor;
using MovieLibrary.Web.Editor.Pages;
using MovieLibrary.Web.Editor.Store;
using MovieLibrary.Web.Layout;

namespace MovieLibrary.Web.Tests;

/// <summary>
/// The editor's shell, rendered directly rather than through the router. Directly, because MovieLibrary.Web
/// references this project only in Debug, so a router-driven test would fail in a Release test run -- and
/// because the four-address contract in MarkupContractTests is the set of addresses the SITE serves, which
/// this page is deliberately not one of.
/// </summary>
public sealed class EditorShellTests
{
    /// <summary>An empty, ready catalog: the page has a source to ask, and nothing in it to list.</summary>
    internal sealed class EmptySource : ICatalogSource
    {
        public Task<(CatalogState State, IReadOnlyList<MovieLibrary.Core.Models.ShowSummary> Shows)> ShowsAsync() =>
            throw new NotSupportedException("This test source serves films only.");

        public Task<(CatalogState State, MovieLibrary.Core.Models.ShowRecord? Show)> ShowAsync(string slug) =>
            throw new NotSupportedException("This test source serves films only.");

        public Task<(CatalogState State, IReadOnlyList<MovieLibrary.Core.Models.GameRecord> Games)> GamesAsync() =>
            Task.FromResult((CatalogState.Ready, (IReadOnlyList<MovieLibrary.Core.Models.GameRecord>)[]));

        public Task<(CatalogState State, IReadOnlyList<MovieLibrary.Core.Models.MovieRecord> Movies)> MoviesAsync() =>
            Task.FromResult((CatalogState.Ready, (IReadOnlyList<MovieLibrary.Core.Models.MovieRecord>)[]));

        public Task<(CatalogState State, MovieLibrary.Core.Models.CatalogMeta? Meta)> MetaAsync() =>
            Task.FromResult((CatalogState.Ready, (MovieLibrary.Core.Models.CatalogMeta?)null));
    }

    internal sealed class SilentRegion : IStatusRegion
    {
        public void Status(string text) { }

        public void Alert(string text) { }
    }

    private static BunitContext Context(string environment)
    {
        var context = new BunitContext();
        context.JSInterop.Mode = JSRuntimeMode.Loose;
        context.Services.AddSingleton<IWebAssemblyHostEnvironment>(EditorPage.Environment(environment));
        context.Services.AddSingleton(TimeProvider.System);
        context.Services.AddMovieEditor<EmptySource, SilentRegion>();
        return context;
    }

    [Fact]
    public void TheFolderGrantIsHeldForTheSessionAndNotForOnePage()
    {
        // The grant costs a browser prompt the owner must answer, and only a press can ask for it again. The
        // registration is the whole of what keeps it across a change of page, and losing it raises no error,
        // so the registration is what is asserted. Scoped in WebAssembly is the app's whole session.
        var services = new ServiceCollection().AddMovieEditor<EmptySource, SilentRegion>();

        var registered = Assert.Single(services, d => d.ServiceType == typeof(LocalDirectory));
        Assert.Equal(ServiceLifetime.Scoped, registered.Lifetime);
    }

    [Fact]
    public void TheMoviesAndTvPagesAreRoutedAtTheirOwnAddressesAndNowhereElse()
    {
        static IEnumerable<string> Routes(Type page) =>
            page.GetCustomAttributes(typeof(RouteAttribute), false)
                .Cast<RouteAttribute>().Select(r => r.Template).Order(StringComparer.Ordinal);

        // "/editor" stays beside the longer spelling so the address already in use keeps working.
        Assert.Equal(["/editor", "/editor/movies"], Routes(typeof(MovieEditor)));
        Assert.Equal(["/editor/tv"], Routes(typeof(TvEditor)));
    }

    [Fact]
    public void EachEditorPageNamesItselfInItsOwnHeading()
    {
        // THE HEADING IS THE PAGE'S REPORT OF ITSELF. FocusOnNavigate lands on it, so after a change of page
        // the first thing spoken is this string -- which is why the three must differ and why each must say
        // which library it edits rather than what the component is called.
        //
        // THE THREE LITERALS ARE THE WHOLE GUARANTEE, distinctness included: they are three different strings,
        // so two headings cannot come to match without one of these failing.
        Assert.Equal("Movie editor", MovieEditor.Heading);
        Assert.Equal("TV editor", TvEditor.Heading);
        Assert.Equal("Game editor", GameEditor.Heading);
    }

    [Fact]
    public async Task EachEditorPageRendersItsHeadingAsAFocusableH1()
    {
        foreach (var environment in new[] { "Development", "Production" })
        {
            await using var context = Context(environment);

            foreach (var (heading, cut) in new (string, IRenderedComponent<IComponent>)[]
                     {
                         (MovieEditor.Heading, context.Render<MovieEditor>()),
                         (TvEditor.Heading, context.Render<TvEditor>()),
                         (GameEditor.Heading, context.Render<GameEditor>()),
                     })
            {
                var h1 = Assert.Single(cut.FindAll("h1"));
                Assert.Equal(heading, h1.TextContent.Trim());
                Assert.Equal("-1", h1.GetAttribute("tabindex"));
            }
        }
    }

    [Fact]
    public async Task TheEpisodeScreenIsOnTheTvPageAndNotOnTheMoviesPage()
    {
        await using var context = Context("Development");

        Assert.Single(context.Render<TvEditor>().FindAll("div.episode-screen"));
        Assert.Empty(context.Render<MovieEditor>().FindAll("div.episode-screen"));
    }

    [Fact]
    public async Task OutsideDevelopmentTheTvPageRendersOneSentenceAndNoEpisodeScreen()
    {
        await using var context = Context("Production");

        var cut = context.Render<TvEditor>();

        Assert.Equal(TvEditor.NotLocalSentence, Assert.Single(cut.FindAll("p")).TextContent.Trim());
        Assert.Empty(cut.FindAll("button"));
    }

    [Fact]
    public void TheRouteSetTheSiteServesDoesNotGrow()
    {
        // AppUnderTest.RouteTemplates() reads typeof(Movies).Assembly, so this page is invisible to it by
        // construction. If this fails, a route has appeared in the MovieLibrary.Web assembly itself, and the
        // four-address contract is about to assert something about a different set of addresses than the one
        // it was written for. That is not the same claim as the editor having been compiled into the web
        // assembly: a route added for any other reason fails here too. The claim that no editor assembly
        // reaches a published payload is pinned by EditorContractTests, over the web project's csproj.
        Assert.DoesNotContain("/editor", AppUnderTest.RouteTemplates());
    }

    [Fact]
    public async Task OutsideDevelopmentThePageRendersOneSentenceAndNoEditor()
    {
        await using var context = Context("Production");

        var cut = context.Render<MovieEditor>();

        Assert.Equal(MovieEditor.NotLocalSentence, cut.Find("p").TextContent.Trim());
        Assert.Empty(cut.FindAll("ul"));
    }

    // The other half of the guard. OutsideDevelopmentThePageRendersOneSentenceAndNoEditor proves the page
    // refuses when it is not local; without this, a Local that is always false would pass that test and the
    // page would never open on the owner's own machine at all.
    [Fact]
    public async Task InDevelopmentThePageShowsItsOwnContentAndNotTheRefusal()
    {
        await using var context = Context("Development");

        var cut = context.Render<MovieEditor>();

        Assert.DoesNotContain(MovieEditor.NotLocalSentence, cut.Markup, StringComparison.Ordinal);
        // THE API-ABSENT ARM. bUnit's loose JS answers default for "supported", so this scope is a browser with
        // no folder picker -- where no store can ever be read and an instruction to grant a folder would be
        // unfollowable (M9). The other two arms are exercised in MovieEditorTests, whose harness answers true.
        Assert.Equal(MovieEditor.NoStoreReadNoApiSentence, cut.Find(".catalog-state p").TextContent.Trim());

        // And no retry, because pressing it could never change this state: root needs the API.
        Assert.Empty(cut.FindAll("button.try-again"));
    }

    [Fact]
    public async Task TheHeadingIsThereInEveryEnvironmentAndIsFocusable()
    {
        foreach (var environment in new[] { "Development", "Production" })
        {
            await using var context = Context(environment);

            var cut = context.Render<MovieEditor>();
            var headings = cut.FindAll("h1");

            Assert.Single(headings);
            Assert.Equal(MovieEditor.Heading, headings[0].TextContent.Trim());
            Assert.Equal("-1", headings[0].GetAttribute("tabindex"));
        }
    }

    /// <summary>One editor page, rendered with the app standing at <paramref name="address"/>.</summary>
    private static IRenderedComponent<IComponent> At(BunitContext context, Type page, string address)
    {
        context.Services.GetRequiredService<NavigationManager>().NavigateTo(address);

        return page == typeof(MovieEditor) ? context.Render<MovieEditor>()
            : page == typeof(TvEditor) ? context.Render<TvEditor>()
            : context.Render<GameEditor>();
    }

    // Every address an editor page answers to, including the two that are one page, and a query string
    // and other casing, which the router accepts and the mark therefore has to.
    [Theory]
    [InlineData(typeof(MovieEditor), "editor", "Movie")]
    [InlineData(typeof(MovieEditor), "editor/movies", "Movie")]
    [InlineData(typeof(TvEditor), "editor/tv", "TV")]
    [InlineData(typeof(TvEditor), "Editor/TV/?show=a#top", "TV")]
    [InlineData(typeof(GameEditor), "editor/games", "Game")]
    public async Task TheEditorBarLinksToAllThreeEditorsAndMarksTheOneYouAreOn(Type page, string address, string here)
    {
        await using var context = Context("Development");

        var bar = At(context, page, address).Find("nav[aria-label='Editor']");
        var links = bar.QuerySelectorAll("a");

        // SINGULAR BECAUSE EACH LINK IS NAMED BY ITS PAGE'S HEADING, asserted next: a name has to contain its
        // visible label, and "Movies" is not contained in "Movie editor", nor "Games" in "Game editor". The
        // headings are the names so that a list of every link on the page does not give these and the site
        // header's Movies, TV and Games the same three strings.
        Assert.Equal(["Movie", "TV", "Game"], links.Select(a => a.TextContent.Trim()));

        // The spoken name is the heading of the page the link leads to, so the two cannot come to differ.
        Assert.Equal(
            [MovieEditor.Heading, TvEditor.Heading, GameEditor.Heading],
            links.Select(a => a.GetAttribute("aria-label")));

        // And each contains its visible label: SC 2.5.3 Label in Name.
        Assert.All(links, a => Assert.Contains(a.TextContent.Trim(), a.GetAttribute("aria-label")!,
            StringComparison.Ordinal));

        Assert.Equal(
            ["/editor/movies", "/editor/tv", "/editor/games"],
            links.Select(a => a.GetAttribute("href")));

        var current = Assert.Single(links, a => a.GetAttribute("aria-current") is not null);
        Assert.Equal(here, current.TextContent.Trim());
        Assert.Equal("page", current.GetAttribute("aria-current"));

        // WebKit drops list semantics once the bullets are gone, unless the role is written out.
        Assert.Equal("list", bar.QuerySelector("ul")!.GetAttribute("role"));
    }

    // THE SITE HEADER IS ALREADY ABOVE THESE PAGES, with a navigation of its own. A second one above the h1
    // would stack two bars with words in common, the upper one leading out of the editor. Under the heading,
    // with a name of its own, position and name tell them apart, and a reader whose focus lands on the h1
    // reaches this one with a plain Tab.
    [Theory]
    [InlineData(typeof(MovieEditor), "editor/movies")]
    [InlineData(typeof(TvEditor), "editor/tv")]
    [InlineData(typeof(GameEditor), "editor/games")]
    public async Task TheEditorBarComesAfterTheHeadingAndInsideTheEditorScope(Type page, string address)
    {
        await using var context = Context("Development");

        var children = At(context, page, address).Find("div.editor-scope").Children.ToArray();

        Assert.Equal("H1", children[0].TagName);
        Assert.Equal("NAV", children[1].TagName);
        Assert.Equal("Editor", children[1].GetAttribute("aria-label"));
    }

    // Outside development every page is its heading and one sentence. A bar there would be three links to
    // three more refusals.
    [Theory]
    [InlineData(typeof(MovieEditor), "editor/movies")]
    [InlineData(typeof(TvEditor), "editor/tv")]
    [InlineData(typeof(GameEditor), "editor/games")]
    public async Task OutsideDevelopmentThereIsNoEditorBar(Type page, string address)
    {
        await using var context = Context("Production");

        Assert.Empty(At(context, page, address).FindAll("nav"));
    }

    // LOAD-BEARING AND NOT AN OMISSION IN THE SITE HEADER. The editor's bar marks the page the reader is on,
    // so a header link that also claimed it would put two "current page" links in one document. Lighting the
    // header's TV link on the TV editor would look like a fix and is the thing this stops.
    [Theory]
    [InlineData("editor")]
    [InlineData("editor/movies")]
    [InlineData("editor/tv")]
    [InlineData("editor/games")]
    public async Task NoSiteHeaderLinkIsCurrentOnAnEditorAddress(string address)
    {
        await using var context = new BunitContext();
        context.Services.GetRequiredService<NavigationManager>().NavigateTo(address);

        var links = context.Render<NavMenu>().FindAll("a");

        // The wordmark and the four walls, counted here and not from NavMenu.Items, which is what renders them.
        // The count also keeps the rule below from passing over no links at all.
        Assert.Equal(5, links.Count);
        Assert.All(links, a => Assert.False(a.HasAttribute("aria-current")));
    }

    [Fact]
    public void NoFileInTheEditorDeclaresALiveRegionOrNavigates()
    {
        // The same rules SourceContractTests applies to MovieLibrary.Web, applied to the new project, because
        // the editor "is exempt from nothing". SourceContractTests now walks the editor's .razor files too
        // (WebRoot.FilesWithEditor), so this is not the only thing holding them. It stays because it is
        // not subsumed: it also covers the editor's .cs files, and it checks role="status" and the Core
        // band literals, which the contract walk does not.
        var files = WebRoot.EditorFiles("*.razor", "*.cs").ToList();

        // RE-MEASURED on 2026-12-21 at twenty-one. Fourteen was the count the day this was written and the
        // editor has grown twice since, so the floor sat seven files below the tree: seven files could have
        // dropped out of the glob with every assertion below still green.
        // RE-MEASURED on 2026-12-29 at twenty-six.
        Assert.True(files.Count >= 26,
            "This rule found " + files.Count + " editor source files. There are twenty-six: ten .razor and "
            + "sixteen .cs. Fewer means the glob stopped finding them, not that the editor shrank, and a "
            + "rule that loops over nothing passes without checking anything.");

        foreach (var file in files)
        {
            var text = File.ReadAllText(file);
            Assert.DoesNotContain("aria-live", text, StringComparison.Ordinal);
            Assert.DoesNotContain("role=\"alert\"", text, StringComparison.Ordinal);
            Assert.DoesNotContain("role=\"status\"", text, StringComparison.Ordinal);
            Assert.DoesNotContain("NavigateTo(", text, StringComparison.Ordinal);
            Assert.DoesNotContain("<footer", text, StringComparison.Ordinal);

            // A12, as a test and not a shell command that proves it once: the band's words are Core's, in
            // every file of this project, comments included. Case-insensitive on purpose: a lower-case copy
            // slips past a case-sensitive check while the drift it exists to stop is already there -- a count
            // sentence reading one way beside a badge reading another is two names for one band.
            foreach (var literal in new[] { "Not matched", "Needs review" })
            {
                Assert.DoesNotContain(literal, text, StringComparison.OrdinalIgnoreCase);
            }
        }
    }
}
