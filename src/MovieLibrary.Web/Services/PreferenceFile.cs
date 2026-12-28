using Microsoft.JSInterop;

namespace MovieLibrary.Web.Services;

/// <summary>Hands the owner his own document as a file to keep. One seam, so the page needs no browser.</summary>
/// <remarks>
/// An interface for one implementation, for the same reason <see cref="IPreferenceStorage"/> is one: the
/// lists page's own tests would otherwise need a JS runtime to assert that pressing Export asks for the
/// right file NAME with the right bytes in it, which is the whole of what the page is responsible for.
/// </remarks>
public interface IPreferenceFile
{
    /// <summary>
    /// Asks the browser to save <paramref name="json"/> as a file called <paramref name="name"/>.
    /// </summary>
    /// <returns>
    /// False where the browser would not do it -- a module that failed to load, interop that went away --
    /// so the page can say so rather than leaving the owner waiting for a file that is not coming.
    /// </returns>
    Task<bool> SaveAsync(string name, string json);
}

/// <summary>
/// <see cref="IPreferenceFile"/> over <c>wwwroot/js/preferences.js</c>.
/// </summary>
/// <remarks>
/// <para>
/// <b>The module is imported LAZILY and at most once.</b> Nothing on the movies wall or either record page
/// needs it, so importing it at startup would cost every visitor a request for a file only the lists page
/// uses -- and the import is awaited, which the first render of a page must not be. The same shape the
/// editor's <c>LocalDirectory</c> uses, and for the same reasons it records there.
/// </para>
/// <para>
/// <b>A failed import is reported as false and never thrown.</b> The module can be missing from a
/// half-deployed site or blocked by a content filter, and a throw would reach the renderer and reveal
/// <c>#blazor-error-ui</c> over a page that is otherwise working perfectly.
/// </para>
/// </remarks>
public sealed class BrowserPreferenceFile(IJSRuntime js) : IPreferenceFile
{
    /// <summary>
    /// Base-relative, with the leading <c>./</c> the import specifier needs, and NOT under _content:
    /// this module ships in the web project's own wwwroot rather than in a razor class library.
    /// </summary>
    internal const string ModulePath = "./js/preferences.js";

    private IJSObjectReference? module;
    private bool imported;

    public async Task<bool> SaveAsync(string name, string json)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        ArgumentNullException.ThrowIfNull(json);

        if (await ModuleAsync() is not { } m) return false;

        try
        {
            return await m.InvokeAsync<bool>("save", name, json);
        }
        catch (Exception ex) when (Recoverable(ex))
        {
            return false;
        }
    }

    private async ValueTask<IJSObjectReference?> ModuleAsync()
    {
        if (imported) return module;

        imported = true;

        try
        {
            module = await js.InvokeAsync<IJSObjectReference>("import", ModulePath);
        }
        catch (Exception ex) when (Recoverable(ex))
        {
            module = null;
        }

        return module;
    }

    /// <summary>
    /// The ways interop fails that are not this app's fault: the module missing or refused (JSException),
    /// the runtime going away mid-call, and the renderer disposing while a call is in flight.
    /// </summary>
    private static bool Recoverable(Exception ex) =>
        ex is JSException or TaskCanceledException or ObjectDisposedException;
}
