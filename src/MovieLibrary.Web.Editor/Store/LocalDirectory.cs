using Microsoft.JSInterop;

namespace MovieLibrary.Web.Editor.Store;

/// <summary>
/// The C# side of the one directory grant: a lazily imported JS module, and seven operations over it.
/// </summary>
/// <remarks>
/// <para><b>The module reference may be null and that is not an error.</b> Under bUnit's loose JS mode an
/// unimported module comes back as default, and every markup contract renders this page that way. So the import
/// is attempted once, the result is cached as it is, and a null module means "this browser cannot" -- which is
/// also the honest answer on Firefox and Safari. Nothing here dereferences it unguarded.</para>
/// <para><b>Writing is the one operation that refuses rather than no-ops.</b> A read with no grant is a
/// question with no answer, so null is right. A write with no grant is a correction that was supposed to be
/// saved, so it throws and the page says so: a save that silently does nothing is the worst outcome available.
/// The two refusals share one sentence because bUnit's loose mode hands back a module whose every call returns
/// default, so "no module" and "the module reported failure" are indistinguishable in a test and, to the
/// owner, the same thing: the folder is not usable.</para>
/// </remarks>
public sealed class LocalDirectory(IJSRuntime js) : IAsyncDisposable
{
    internal const string ModulePath = "./_content/MovieLibrary.Web.Editor/localDirectory.js";

    private IJSObjectReference? module;
    private bool imported;

    private async ValueTask<IJSObjectReference?> ModuleAsync()
    {
        if (imported) return module;

        imported = true;

        try
        {
            module = await js.InvokeAsync<IJSObjectReference>("import", ModulePath);
        }
        catch (JSException)
        {
            module = null;
        }
        catch (TaskCanceledException)
        {
            module = null;
        }

        return module;
    }

    public async Task<bool> SupportedAsync() =>
        await ModuleAsync() is { } m && await m.InvokeAsync<bool>("supported");

    public async Task<string?> GrantAsync() =>
        await ModuleAsync() is { } m ? await m.InvokeAsync<string?>("grant") : null;

    /// <summary>The granted folder's name if permission already stands, else null. Never prompts, so it is safe on load.</summary>
    public async Task<string?> StatusAsync() =>
        await ModuleAsync() is { } m ? await m.InvokeAsync<string?>("status") : null;

    /// <summary>Like <see cref="StatusAsync"/> but asks the browser to renew a lapsed permission. Only from a user gesture.</summary>
    public async Task<string?> ReconfirmAsync() =>
        await ModuleAsync() is { } m ? await m.InvokeAsync<string?>("reconfirm") : null;

    /// <summary>
    /// The remembered folder's name whatever its permission state, or null when none is remembered. Never
    /// prompts.
    /// </summary>
    /// <remarks>
    /// <see cref="StatusAsync"/> answers null for a handle whose grant has lapsed, which is what a fresh load
    /// of a browser that was closed since the grant finds: the handle is kept, the permission is not. The two
    /// answers together are what tell "no folder has ever been chosen" from "the folder is known and needs
    /// one click", and only the second can be offered <see cref="ReconfirmAsync"/>.
    /// </remarks>
    public async Task<string?> RememberedAsync() =>
        await ModuleAsync() is { } m ? await m.InvokeAsync<string?>("remembered") : null;

    public async Task<string?> ReadTextAsync(string name)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);

        return await ModuleAsync() is { } m ? await m.InvokeAsync<string?>("readText", name) : null;
    }

    public async Task WriteTextAsync(string name, string text)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        ArgumentNullException.ThrowIfNull(text);

        if (await ModuleAsync() is not { } m)
            throw new InvalidOperationException(
                $"'{name}' was not written. Either no folder has been granted in this browser, or the editor's "
                + "script could not be loaded. Choose a folder first, reload the page, or use the download fallback.");

        if (!await m.InvokeAsync<bool>("writeText", name, text))
            throw new InvalidOperationException(
                $"'{name}' was not written and is unchanged. Either the folder's permission has lapsed, or the "
                + "existing file could not be read -- and what cannot be copied is not overwritten, because the "
                + "save would not be reversible. Choose the folder again, then retry.");
    }

    /// <summary>
    /// Writes one file at a path inside the granted folder, creating the directories it names. For the enrich
    /// cache's payloads, which live under <c>movies/</c>.
    /// </summary>
    /// <remarks>
    /// <b>Its failure is not a save's failure, and the message says so.</b> By the time this is called the
    /// correction is already written; what is lost is a TMDB request the next build will have to spend. The
    /// caller reports both results in one sentence, so this throws with a message that stands as that sentence's
    /// second half and never tells the owner to retry a save that already happened.
    /// </remarks>
    public async Task WritePayloadAsync(string path, string text)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        ArgumentNullException.ThrowIfNull(text);

        if (await ModuleAsync() is not { } m)
            throw new InvalidOperationException(
                $"'{path}' was not written, so the next build will ask TMDB for these details and spend a "
                + "request doing it. The editor's script could not be loaded.");

        if (!await m.InvokeAsync<bool>("writePayload", path, text))
            throw new InvalidOperationException(
                $"'{path}' was not written, so the next build will ask TMDB for these details and spend a "
                + "request doing it. Either the folder's permission has lapsed, or the folder it needs could "
                + "not be created.");
    }

    /// <summary>
    /// The fallback save, for a browser with no folder API. Refuses rather than no-ops, exactly as
    /// <see cref="WriteTextAsync"/> does.
    /// </summary>
    /// <remarks>
    /// <b>This is the one save route a browser without the API has.</b> SupportedAsync answers false both for
    /// a module that reported the API missing AND for an import that failed, so on a failed import the owner
    /// is offered the download control, presses it, and -- with no else here -- nothing happens, nothing is
    /// reported and nothing is announced, on the only way he had left to keep his corrections. The throw is
    /// reachable only from a save click and never from a render, so a page rendered with no module at all
    /// still renders.
    /// </remarks>
    public async Task DownloadAsync(string name, string text)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        ArgumentNullException.ThrowIfNull(text);

        if (await ModuleAsync() is not { } m)
            throw new InvalidOperationException(
                $"'{name}' was not downloaded. The editor's script could not be loaded. Reload the page.");

        await m.InvokeVoidAsync("download", name, text);
    }

    public async ValueTask DisposeAsync()
    {
        if (module is null) return;

        try
        {
            await module.DisposeAsync();
        }
        catch (JSDisconnectedException)
        {
            // The circuit is already gone, which is the ordinary shape of a page being left.
        }
    }
}
