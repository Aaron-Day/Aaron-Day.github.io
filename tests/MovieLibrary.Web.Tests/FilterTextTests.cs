using MovieLibrary.Core.Matching;
using MovieLibrary.Web.Models;

namespace MovieLibrary.Web.Tests;

/// <summary>
/// Which sentence a wall showing nothing says. One class because both walls read this one method, and the
/// method is the only place the choice is made.
/// </summary>
/// <remarks>
/// <b>The subject is the DECISION and not the words.</b> A reader who ticks "Favorites only" on a library
/// he has starred nothing in has not mis-filtered: "No movies match these filters." would send him to
/// untick the one thing he did, which is the general sentence being wrong rather than merely vague. These
/// contracts are therefore about which state gets which sentence, and the three strings are asserted
/// through the constants so that rewording the copy does not fail a rule about the logic.
/// </remarks>
public class FilterTextTests
{
    [Fact]
    public void NoFilterAtAllIsTheGeneralSentence() =>
        Assert.Equal(FilterText.NoMatch("movies"), FilterText.NothingShown(FilterState.Default, "movies"));

    [Fact]
    public void FavoritesOnlyAloneSaysHeHasNotStarredAnything() =>
        Assert.Equal(
            FilterText.NoFavorites,
            FilterText.NothingShown(FilterState.Default with { FavoritesOnly = true }, "movies"));

    [Fact]
    public void AListAloneSaysTheListIsEmpty() =>
        Assert.Equal(
            FilterText.EmptyList,
            FilterText.NothingShown(FilterState.Default with { ListId = "L1" }, "movies"));

    /// <remarks>
    /// <b>Both of his facets together is the general sentence.</b> "You have not marked any favorites
    /// yet." would be false of a library where he has starred plenty and none of them is in that list, and
    /// a sentence naming both says less than letting him untick one of the two controls in front of him.
    /// </remarks>
    [Fact]
    public void BothOfHisFacetsTogetherIsTheGeneralSentence() =>
        Assert.Equal(
            FilterText.NoMatch("movies"),
            FilterText.NothingShown(FilterState.Default with { FavoritesOnly = true, ListId = "L1" }, "movies"));

    /// <remarks>
    /// <b>Any catalog facet makes the general sentence the true one</b>, whichever of his own is also on:
    /// zero results under a search does not mean he has no favorites, it means nothing starred matches the
    /// rest of what he asked for. One case per facet, because a condition that tested four of the five
    /// would answer "you have no favorites" to a wall the fifth had emptied.
    /// </remarks>
    [Theory]
    [InlineData("a", null, false, false)]
    [InlineData("", "band", false, false)]
    [InlineData("", null, true, false)]
    [InlineData("", null, false, true)]
    public void AnyCatalogFacetMakesItTheGeneralSentence(string query, string? band, bool genre, bool decade)
    {
        var state = FilterState.Default with
        {
            Query = query,
            Band = band is null ? null : Confidence.Uncertain,
            Genres = genre ? [18] : [],
            Decades = decade ? [1990] : [],
            FavoritesOnly = true,
        };

        Assert.Equal(FilterText.NoMatch("movies"), FilterText.NothingShown(state, "movies"));
    }

    /// <remarks>
    /// <b>A ticked certification is a catalog facet.</b> Until the backfill has run every title is
    /// never-checked, which matches no rating box, so ticking one empties the wall of a library that
    /// holds favorites: "You have not marked any favorites yet." would be false there.
    /// </remarks>
    [Fact]
    public void ATickedRatingOverFavoritesIsTheGeneralSentence() =>
        Assert.Equal(
            FilterText.NoMatch("movies"),
            FilterText.NothingShown(FilterState.Default with { FavoritesOnly = true, Ratings = ["R"] }, "movies"));

    /// <remarks>
    /// The same for the "No content rating on TMDB" bucket over a list: the list is not empty, so "This
    /// list has nothing in it yet." would be false.
    /// </remarks>
    [Fact]
    public void TheNoRatingBucketOverAListIsTheGeneralSentence() =>
        Assert.Equal(
            FilterText.NoMatch("movies"),
            FilterText.NothingShown(FilterState.Default with { ListId = "L1", RatingNone = true }, "movies"));

    /// <remarks>Year unknown is a decade box and is in the same group, so it is the same answer.</remarks>
    [Fact]
    public void YearUnknownIsACatalogFacetToo() =>
        Assert.Equal(
            FilterText.NoMatch("movies"),
            FilterText.NothingShown(FilterState.Default with { YearUnknown = true, FavoritesOnly = true }, "movies"));

    /// <remarks>
    /// A sort narrows nothing, so it cannot change which sentence it is: his own order over his own
    /// favorites is still the favorites sentence.
    /// </remarks>
    [Fact]
    public void ASortIsNotAFacetAndDoesNotChangeTheSentence() =>
        Assert.Equal(
            FilterText.NoFavorites,
            FilterText.NothingShown(
                FilterState.Default with { FavoritesOnly = true, Sort = SortOrder.Rating }, "movies"));

    [Fact]
    public void NothingShownRefusesNoStateRatherThanAnsweringAboutOne() =>
        Assert.Throws<ArgumentNullException>(() => FilterText.NothingShown(null!, "movies"));

    /// <remarks>
    /// The three sentences are DIFFERENT sentences. Two that happened to be the same string would make
    /// every contract above pass while the reader was told the wrong thing.
    /// </remarks>
    [Fact]
    public void TheThreeSentencesAreThreeSentences() =>
        Assert.Equal(3, new[] { FilterText.NoMatch("movies"), FilterText.NoFavorites, FilterText.EmptyList }.Distinct().Count());

    /// <remarks>
    /// Literals, so the words are pinned once per wall: the general sentence says what the wall counts.
    /// </remarks>
    [Theory]
    [InlineData("movies", "No movies match these filters.")]
    [InlineData("series", "No series match these filters.")]
    public void TheGeneralSentenceNamesWhatTheWallCounts(string noun, string expected) =>
        Assert.Equal(expected, FilterText.NothingShown(FilterState.Default, noun));
}
