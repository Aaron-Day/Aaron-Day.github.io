#if DEBUG
using MovieLibrary.Core.Models;
using MovieLibrary.Web.Editor;
using MovieLibrary.Web.Editor.Store;
using MovieLibrary.Web.Models;

// TWO TYPES NOW SHARE A NAME, and the aliases are how this file says which it means. The shell has
// MovieLibrary.Web.Models.CatalogState and the editor has MovieLibrary.Web.Editor.Store.CatalogState: one
// per layer, deliberately, because the editor must not take a dependency on the shell's model. They used to
// be told apart by an accident of spelling -- one was CatalogueState -- which is no way to tell two types
// apart. Mapping between them is this file's whole job, so naming both sides here is the honest shape.
using EditorCatalogState = MovieLibrary.Web.Editor.Store.CatalogState;
using ShellCatalogState = MovieLibrary.Web.Models.CatalogState;

namespace MovieLibrary.Web.Services;

// Debug only, whole file inside #if DEBUG: the editor project is referenced in Debug alone, so in a Release
// build these types would name an assembly that is not there. Both classes delegate, and that is the point:
// the editor gets the same fetch, the same cached task and the same failure semantics the movies page gets,
// because it is literally the same service instance, and the same polite region the shell already owns.

/// <summary>The editor's view of the published catalog, over the one <see cref="CatalogService"/>.</summary>
internal sealed class EditorCatalogSource(CatalogService catalog) : ICatalogSource
{
    public async Task<(EditorCatalogState State, IReadOnlyList<MovieRecord> Movies)> MoviesAsync()
    {
        var result = await catalog.GetMoviesAsync();
        return (Map(result.State), result.Value);
    }

    public async Task<(EditorCatalogState State, CatalogMeta? Meta)> MetaAsync()
    {
        var result = await catalog.GetMetaAsync();
        return (Map(result.State), result.Value);
    }

    public async Task<(EditorCatalogState State, IReadOnlyList<ShowSummary> Shows)> ShowsAsync()
    {
        var result = await catalog.GetShowsAsync();
        return (Map(result.State), result.Value);
    }

    // What a null Show means beside each state is ICatalogSource.ShowAsync's contract, stated there.
    public async Task<(EditorCatalogState State, ShowRecord? Show)> ShowAsync(string slug)
    {
        var result = await catalog.GetShowAsync(slug);
        return (Map(result.State), result.Value);
    }

    public async Task<(EditorCatalogState State, IReadOnlyList<GameRecord> Games)> GamesAsync()
    {
        var result = await catalog.GetGamesAsync();
        return (Map(result.State), result.Value);
    }

    // Loading is never returned by the service (CatalogState says so), so anything that is not Ready is a fetch
    // that did not produce a catalog. Mapping the unexpected to Failed is the safe direction: the editor then
    // says the library could not be loaded, where mapping it to Ready would show an empty worklist.
    private static EditorCatalogState Map(ShellCatalogState state) =>
        state == ShellCatalogState.Ready ? EditorCatalogState.Ready : EditorCatalogState.Failed;
}

/// <summary>The editor's polite region, which is the shell's announcer.</summary>
internal sealed class EditorStatusRegion(Announcer announcer) : IStatusRegion
{
    public void Status(string text) => announcer.Status(text);

    public void Alert(string text) => announcer.Alert(text);
}
#endif
