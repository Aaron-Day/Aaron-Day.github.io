using MovieLibrary.Web.Pages;

namespace MovieLibrary.Web.Tests;

public class ReaderFacingWordingTests
{
    /// <summary>
    /// The exact words of the detail page's state sentences and headings, and of the refused list name. Each
    /// says "movie", because nothing on the site says "film" to a reader.
    /// </summary>
    /// <remarks>
    /// <b>Literals on purpose.</b> The page tests compare what is rendered with these same constants, so they
    /// pass whatever the constants say. This is the only place the words themselves are asserted.
    /// </remarks>
    [Fact]
    public void TheDetailPageStatesAndTheTakenListNameSayMovieAndNotFilm()
    {
        Assert.Equal(
            "This movie could not be loaded. Check your connection and try again.", FilmDetail.CouldNotLoad);
        Assert.Equal("No movie in the library has this address.", FilmDetail.NoSuchFilm);
        Assert.Equal("Movie unavailable", FilmDetail.UnavailableHeading);
        Assert.Equal("Loading movie…", FilmDetail.LoadingVisible);
        Assert.Equal(
            "You already have a list called Christmas. Each list needs its own name, because the name is how a "
                + "movie or a series says which of your lists it is in.",
            Lists.AlreadyCalled("Christmas"));
    }
}
