using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Rendering;
using MovieLibrary.Core.Models;
using MovieLibrary.Web.Components;
using MovieLibrary.Web.Models;

namespace MovieLibrary.Web.Tests;

/// <summary>
/// The two parameters that make the generic <c>PosterGrid</c> a grid of FILMS, in one place.
/// </summary>
/// <remarks>
/// <c>PosterGrid</c> became generic when the series list needed the same pager, the same clamp and the same
/// announcement: everything below its markup is about paging a list and none of it is about films. What the
/// caller now supplies is the key and the tile, and three harnesses in this project build the component by
/// hand through a <c>RenderTreeBuilder</c>. Spelled once here, because three copies of a render fragment is
/// three chances for one of them to draw a different tile and for a test to pass over markup the app does
/// not ship.
/// </remarks>
internal static class FilmGrid
{
    /// <summary>The published key: distinct across the whole catalog, where <c>I</c> is 0 for every unmatched film.</summary>
    public static readonly Func<MovieRecord, string> Key = film => film.K;

    /// <summary>One tile, as <c>Movies.razor</c> draws one for a film the owner has not scored.</summary>
    /// <remarks>
    /// <b>The owner's own score is the one thing the wall passes that this does not</b>, and that is the
    /// right trade here: the three harnesses using this build <c>PosterGrid</c> by hand to ask about paging,
    /// keys and badges, none of which his score touches, and none of them registers a
    /// <c>PreferenceStore</c> to read it from. A film he has scored is the subject of
    /// <c>PosterTileTests</c>, which renders the tile directly and hands the score in.
    /// </remarks>
    public static readonly RenderFragment<MovieRecord> Tile = film => builder =>
    {
        builder.OpenComponent<PosterTile>(0);
        builder.AddComponentParameter(1, nameof(PosterTile.Tile), TileView.ForFilm(film, own: null));
        builder.CloseComponent();
    };

    /// <summary>
    /// Adds both to a component being built by hand, and returns the next free sequence number.
    /// </summary>
    public static int AddFilmTile(this RenderTreeBuilder builder, int sequence)
    {
        builder.AddComponentParameter(sequence, nameof(PosterGrid<MovieRecord>.KeyOf), Key);
        builder.AddComponentParameter(sequence + 1, nameof(PosterGrid<MovieRecord>.ChildContent), Tile);

        return sequence + 2;
    }
}
