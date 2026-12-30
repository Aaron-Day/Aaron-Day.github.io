using Microsoft.Extensions.DependencyInjection;
using Microsoft.FluentUI.AspNetCore.Components;
using MovieLibrary.Web.Editor.Store;
using MovieLibrary.Web.Editor.Tmdb;

namespace MovieLibrary.Web.Editor;

/// <summary>
/// The editor's one registration point, called from the web app's Program.cs inside a Debug-only block. It
/// exists so that adding a service to the editor never means editing the web app again -- the web app's single
/// call stays the same, and the Release build does not make it at all.
/// </summary>
public static class EditorServices
{
    /// <typeparam name="TCatalog">The web app's implementation of <see cref="ICatalogSource"/>.</typeparam>
    /// <typeparam name="TStatus">The web app's implementation of <see cref="IStatusRegion"/>.</typeparam>
    /// <remarks>
    /// Generic, so that the two things this project cannot reach -- the catalog service and the announcer, both
    /// in the web app -- are demanded at compile time rather than discovered as a DI error on the first render.
    /// </remarks>
    public static IServiceCollection AddMovieEditor<TCatalog, TStatus>(this IServiceCollection services)
        where TCatalog : class, ICatalogSource
        where TStatus : class, IStatusRegion =>
        services
            // SCOPED HERE MEANS THE WHOLE APP SESSION AND NOT ONE REQUEST OR ONE PAGE. A WebAssembly app has
            // one scope for as long as it is loaded, so these outlive every route change. The editor depends
            // on that twice: LocalDirectory keeps the folder grant, and DraftBook keeps unsaved typing, when
            // he moves between the editor's tabs. Transient would drop both with no error anywhere.
            .AddScoped<LocalDirectory>()
            .AddScoped<DraftBook>()
            .AddScoped<ICatalogSource, TCatalog>()
            .AddScoped<IStatusRegion, TStatus>()
            .AddScoped<EditorCatalog>()
            .AddScoped<TokenHolder>()
            .AddScoped<EditorTmdbClient>()
            // FLUENT'S REGISTRATION BELONGS ON THIS CHAIN AND NOWHERE ELSE. DO NOT MOVE IT TO THE WEB APP'S
            // Program.cs beside the other AddScoped lines, however much it looks like it wants to live
            // there. The web app calls this method from inside a `#if DEBUG` block, so registering it here
            // means Program.cs does not change at all and a Release build registers no Fluent service: the
            // configuration guard is already paid for by the one call and there is nothing left to get
            // wrong. In Program.cs the line would need a `#if DEBUG` of its own, which is a second guard
            // someone can delete without deleting the feature. The web project does not reference the Fluent
            // package either, so the move would mean adding the package there, and that is exactly what
            // SourceContractTests.FluentReachesTheEditorAloneAndNeverThePublishedPage forbids.
            .AddFluentUIComponents();
}
