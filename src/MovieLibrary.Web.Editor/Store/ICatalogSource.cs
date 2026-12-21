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
    /// <see cref="ShowAsync"/> and are fetched only when a series is opened, because the owner's 122 series
    /// hold 18,208 episodes between them and about 5 MB of per-series files.
    /// </summary>
    Task<(CatalogState State, IReadOnlyList<ShowSummary> Shows)> ShowsAsync();

    /// <summary>One series' full record, episodes and all.</summary>
    Task<(CatalogState State, ShowRecord? Show)> ShowAsync(string slug);
}
