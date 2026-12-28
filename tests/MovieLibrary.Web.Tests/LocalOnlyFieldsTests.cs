using Bunit;
using MovieLibrary.Web.Models;
using MovieLibrary.Web.Services;

namespace MovieLibrary.Web.Tests;

/// <summary>
/// The fields the owner sees in a local build and a visitor to the deployed site does not, on each surface and
/// in both states. <c>dotnet test</c> builds Debug, so the deployed state is asked for by registering it.
/// </summary>
public class LocalOnlyFieldsTests : BunitContext
{
    public LocalOnlyFieldsTests() => JSInterop.Mode = JSRuntimeMode.Loose;

    private IRenderedComponent<MovieLibrary.Web.App> App(string address, bool shown)
    {
        this.AddAnnouncer();
        this.AddLocalOnlyFields(shown);
        return this.RenderAppAt(address);
    }

    /// <summary>The movies page over a catalog of exactly one film, spelled by the test.</summary>
    private IRenderedComponent<MovieLibrary.Web.App> OneFilm(string members, bool shown)
    {
        var json = """[{"k":"one","t":"One Film","rt":101,"ag":"","vote":0,"cast":[],""" + members + "}]";
        var (_, stub) = this.AddAnnouncerAndCatalog(StubCatalog.Json(json));
        stub.Serves(StubCatalog.Meta, AnnouncerTestExtensions.MetaResponder(CatalogOutcome.Ready));
        this.AddLocalOnlyFields(shown);

        var cut = this.RenderAppAt("/movies/one");
        cut.WaitForAssertion(() => Assert.Equal("One Film", cut.Find("main h1").TextContent.Trim()));
        return cut;
    }

    private static string[] Terms(IRenderedComponent<MovieLibrary.Web.App> cut) =>
        [.. cut.FindAll("dl.facts dt").Select(t => t.TextContent.Trim())];

    private static bool HasDetails(IRenderedComponent<MovieLibrary.Web.App> cut) =>
        cut.FindAll("main h2").Any(h => h.TextContent.Trim() == "Details");

    [Theory]
    [InlineData("Category in the library")]
    [InlineData("Collection")]
    [InlineData("Match")]
    public void ALocalBuildDrawsTheFilmRow(string term)
    {
        var cut = App(AnnouncerTestExtensions.FilmAddress, shown: true);
        cut.WaitForAssertion(() => Assert.Contains(term, Terms(cut)));
    }

    [Theory]
    [InlineData("Category in the library")]
    [InlineData("Collection")]
    [InlineData("Match")]
    public void TheDeployedSiteDoesNotDrawTheFilmRow(string term)
    {
        var cut = App(AnnouncerTestExtensions.FilmAddress, shown: false);

        // The rows every build draws are waited for first, so the absence below is read from a loaded page.
        cut.WaitForAssertion(() => Assert.Contains("Bought as part of", Terms(cut)));
        Assert.DoesNotContain(term, Terms(cut));
    }

    /// <summary>An unmatched film with a category and a collection and nothing else a row could come from.</summary>
    private const string NothingPublic = """
        "i":0,"g":[],"dir":[],"mc":0,"certChecked":true,"ag":"Documentary","col":"A Collection"
        """;

    [Fact]
    public void TheDeployedSiteDrawsNoDetailsSectionForAFilmWithNoRowLeft()
    {
        var cut = OneFilm(NothingPublic, shown: false);

        Assert.False(HasDetails(cut), "A Details heading is drawn with no row under it.");
        Assert.Empty(cut.FindAll("dl.facts"));
    }

    [Fact]
    public void ALocalBuildDrawsTheDetailsSectionForThatSameFilm()
    {
        var cut = OneFilm(NothingPublic, shown: true);

        Assert.True(HasDetails(cut));
        Assert.Equal(["Category in the library", "Collection", "Match"], Terms(cut));
    }

    /// <summary>Each row the deployed build can draw keeps the section on its own, so the guard names them all.</summary>
    [Theory]
    [InlineData("""
        "i":0,"g":[],"dir":["A Director"],"mc":0,"certChecked":true
        """, "Director")]
    [InlineData("""
        "i":0,"g":[18],"dir":[],"mc":0,"certChecked":true
        """, "Genres")]
    // THE RATING ROW IS REACHED BY A LOOKUP THAT NEVER HAPPENED, not by a token. A token draws no row
    // at all since 2026-12-24 -- it is a byline fact now -- so this case says certChecked false with a
    // real id, which is the one rating state the Details list still renders. Written with a token, this
    // arm would assert that a row the page no longer draws keeps the section open.
    [InlineData("""
        "i":5,"g":[],"dir":[],"mc":0.95,"certChecked":false
        """, "Content rating")]
    [InlineData("""
        "i":0,"g":[],"dir":[],"mc":0,"certChecked":true,"own":"A Set"
        """, "Bought as part of")]
    public void TheDeployedSiteKeepsTheDetailsSectionForAnyOneRow(string members, string term)
    {
        var cut = OneFilm(members.Trim(), shown: false);

        Assert.True(HasDetails(cut));
        Assert.Equal([term], Terms(cut));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void TheSeriesBylineStatesTheMatchInALocalBuildOnly(bool shown)
    {
        var cut = App("/tv/" + AnnouncerTestExtensions.UnmatchedShowSlug, shown);
        cut.WaitForAssertion(() => Assert.NotEmpty(cut.FindAll(".show-byline span")));

        Assert.Equal(shown ? ["Not matched"] : [],
                     cut.FindAll(".show-match").Select(e => e.TextContent.Trim()).ToArray());
    }

    [Theory]
    [InlineData("/movies", true)]
    [InlineData("/movies", false)]
    [InlineData("/tv", true)]
    [InlineData("/tv", false)]
    public void TheWallBadgesItsTilesInALocalBuildOnly(string address, bool shown)
    {
        var cut = App(address, shown);
        cut.WaitForAssertion(() => Assert.NotEmpty(cut.FindAll(".tile-title")));

        Assert.Equal(shown, cut.FindAll(".tile .badge").Count > 0);
    }

    [Theory]
    [InlineData("/movies", true)]
    [InlineData("/movies", false)]
    [InlineData("/tv", true)]
    [InlineData("/tv", false)]
    public void ThePanelOffersTheConfidenceGroupInALocalBuildOnly(string address, bool shown)
    {
        var cut = App(address, shown);
        cut.WaitForAssertion(() => Assert.NotEmpty(cut.FindAll(".tile-title")));

        Assert.Equal(shown, cut.FindAll("legend").Any(l => l.TextContent.Trim() == "Match confidence"));
        Assert.Equal(shown ? 3 : 0, cut.FindAll("input[name=conf]").Count);
    }

    /// <summary>A link carrying a band narrows the wall only where there is a control to undo it.</summary>
    [Theory]
    [InlineData("/movies", true, 1)]
    [InlineData("/movies", false, 3)]
    [InlineData("/tv", true, 1)]
    [InlineData("/tv", false, 4)]
    public void ABandInTheAddressNarrowsTheWallInALocalBuildOnly(string address, bool shown, int tiles)
    {
        var cut = App(address + "?conf=uncertain", shown);

        cut.WaitForAssertion(() => Assert.Equal(tiles, cut.FindAll(".tile-title").Count));
    }

    [Theory]
    [InlineData("uncertain")]
    [InlineData("unmatched")]
    [InlineData("UNMATCHED")]
    public void NoBandIsReadableFromAnAddressOnTheDeployedSite(string conf)
    {
        Assert.NotNull(Band(shown: true));
        Assert.Null(Band(shown: false));

        object? Band(bool shown) =>
            QueryState.Read(
                new LocalOnlyFields(shown), null, conf, null, null, null, null, null, null, FilterState.Default).Band;
    }
}
