namespace MovieLibrary.Web.Models;

/// <summary>
/// What a wall says when the filters leave nothing, in ONE place because both walls now say it.
/// </summary>
/// <remarks>
/// <b>Three sentences and not one, because "No movies match these filters." is wrong for two of the
/// states.</b> A reader who ticks Favorites only on a library he has never starred anything in has not
/// mis-filtered: there is nothing to find, and a sentence about filters sends him to untick a box that is
/// the only thing he did. The same holds for a list he made a moment ago and has put nothing in. Each
/// sentence says which of the three it is, so the next thing to do is obvious from the words (SC 3.3.1
/// Error Identification is about inputs, but the argument is the same: a state the reader can do something
/// about has to say which state it is).
/// <para>
/// <b>Only the general sentence names what the wall counts</b>, so it alone takes the wall's plural noun:
/// "movies" on one wall and "series" on the other. The other two are about his favorites and his list, and
/// read the same on both.
/// </para>
/// <para>
/// <b>Only when the owner's own facet is the ONLY thing narrowing the list.</b> With a search or a genre
/// also on, zero results does not mean he has no favorites -- it means nothing starred matches the rest
/// of what he asked for -- so the general sentence is the true one. <see cref="NothingShown"/> is where
/// that is decided, once, for both walls.
/// </para>
/// </remarks>
internal static class FilterText
{
    /// <summary>The general case: something was filtered out, and the filters are what to look at.</summary>
    public static string NoMatch(string nounPlural) => $"No {nounPlural} match these filters.";

    /// <summary>Favorites only, over a library with no favorite in it.</summary>
    public const string NoFavorites = "You have not marked any favorites yet.";

    /// <summary>One list, and nothing is in it.</summary>
    public const string EmptyList = "This list has nothing in it yet.";

    /// <summary>
    /// Which of the three sentences a wall showing nothing should use.
    /// </summary>
    /// <remarks>
    /// The catalog's own facets are read as a group: any of them being on means the general sentence,
    /// whichever of the owner's facets is also on. Favorites and a list TOGETHER are the general sentence
    /// too -- "you have no favorites" would be false of a library where he has starred plenty and none of
    /// them is in that list, and naming both in one sentence says less than letting him untick one.
    /// </remarks>
    public static string NothingShown(FilterState state, string nounPlural)
    {
        ArgumentNullException.ThrowIfNull(state);

        if (state.HasCatalogFacet) return NoMatch(nounPlural);

        return (state.FavoritesOnly, state.ListId) switch
        {
            (true, null) => NoFavorites,
            (false, not null) => EmptyList,
            _ => NoMatch(nounPlural),
        };
    }
}
