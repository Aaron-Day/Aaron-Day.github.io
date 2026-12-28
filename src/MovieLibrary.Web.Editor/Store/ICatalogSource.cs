using MovieLibrary.Core.Models;

namespace MovieLibrary.Web.Editor.Store;

/// <summary>What happened to one fetch of the published catalog, as far as the editor needs to know.</summary>
/// <remarks>
/// The editor's own enum and not the web app's <c>CatalogState</c>, which is declared in
/// <c>MovieLibrary.Web</c>: this project cannot name a type from an assembly that references it, and moving
/// <c>CatalogResult</c> into Core would change a type three other pages depend on for the benefit of a
/// Debug-only tool. The adapter maps. There is no Loading member because the service never returns one -- the
/// page holds "no state yet" itself, as <c>Movies.razor</c> does.
/// </remarks>
public enum CatalogState
{
    /// <summary>The fetch produced a catalog, which may legitimately be empty.</summary>
    Ready,

    /// <summary>The fetch did not produce a catalog. The value beside it is a safe default and says nothing about the library.</summary>
    Failed,
}

/// <summary>
/// What the editor needs of the published catalog, declared here because the editor cannot reference the web
/// app -- the reference runs the other way, and only in Debug. The web app implements this over its own
/// CatalogService, so there is still exactly one data path to data/movies.json and one cache behind it.
/// </summary>
public interface ICatalogSource
{
    Task<(CatalogState State, IReadOnlyList<MovieRecord> Movies)> MoviesAsync();

    Task<(CatalogState State, CatalogMeta? Meta)> MetaAsync();

    /// <summary>
    /// Every series in the published catalogue, which is <c>shows.json</c>: the index, with no episodes in
    /// it. The editor needs the list to offer a choice; one series' episodes come from
    /// <see cref="ShowAsync"/> and are fetched only when a series is opened, because the per-series files
    /// run to megabytes between them while the index does not.
    /// </summary>
    /// <remarks>
    /// No episode total is quoted here on purpose. The library's own records disagree about it -- the
    /// published meta, the development copy and this project's notes have each carried a different figure --
    /// and the argument needs none: the index is small, the episodes are not.
    /// </remarks>
    Task<(CatalogState State, IReadOnlyList<ShowSummary> Shows)> ShowsAsync();

    /// <summary>
    /// One series' full record, episodes and all. A null record beside <see cref="CatalogState.Ready"/> means
    /// the index carries no series with that slug; beside <see cref="CatalogState.Failed"/> it says nothing
    /// about the library, because the fetch did not produce one.
    /// </summary>
    Task<(CatalogState State, ShowRecord? Show)> ShowAsync(string slug);

    /// <summary>
    /// Every board game in the published catalogue, which is <c>games.json</c> whole: there is no index and
    /// detail split, so this one fetch is the collection.
    /// </summary>
    /// <remarks>
    /// <b>The games editor needs all of it, and not to show a list.</b> It writes <c>games.json</c> back
    /// whole, so it has to hold every record it is not changing; it needs every handle to tell a new one from
    /// a handle already taken; and it needs every name to offer the base game as a closed list. A fetch that
    /// did not produce a catalogue therefore has to stop the page rather than show an empty form, because a
    /// save over an empty collection would replace the file with one record.
    /// </remarks>
    Task<(CatalogState State, IReadOnlyList<GameRecord> Games)> GamesAsync();
}
