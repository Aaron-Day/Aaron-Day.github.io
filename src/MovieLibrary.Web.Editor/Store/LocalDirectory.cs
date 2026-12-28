using Microsoft.JSInterop;

namespace MovieLibrary.Web.Editor.Store;

/// <summary>
/// The C# side of the one directory grant: a lazily imported JS module, and the operations over it.
/// </summary>
/// <remarks>
/// <para><b>The module reference may be null and that is not an error.</b> The import is attempted once and
/// the result is cached as it is, so a null module means the script itself could not be loaded. Nothing here
/// dereferences it unguarded.
/// <b>IT DOES NOT MEAN "THIS BROWSER CANNOT".</b> On Firefox and Safari this module imports perfectly well --
/// it is a plain ES module and nothing in it touches the folder API at import time -- and
/// <see cref="SupportedAsync"/> answers false there because <c>supported()</c> inside the script answers
/// false. A failed import and a browser without the API are two different causes, which
/// <see cref="SupportedAsync"/> deliberately collapses into one false -- see <see cref="DownloadAsync"/>, which
/// exists because of that -- and a null module records only the first of them.
/// This paragraph also used to say that bUnit's loose JS mode returns default for an unimported module, which
/// the paragraph below measured and contradicts; that paragraph is the one account of the test runtime and
/// this one makes no claim about it.</para>
/// <para><b>Writing is the one operation that refuses rather than no-ops.</b> A read with no grant is a
/// question with no answer, so null is right. A write with no grant is a correction that was supposed to be
/// saved, so it throws and the page says so: a save that silently does nothing is the worst outcome available.
/// <see cref="WriteTextAsync"/>, <see cref="WritePayloadAsync"/> and <see cref="WriteAtAsync"/> each say one
/// thing when the module could not be loaded and another when the module reported failure, and name the granted
/// folder when the failure is that it is not the repository. bUnit's loose mode hands back a module whose every
/// call returns default, so a test reaches the could-not-load sentence only through a runtime whose import
/// fails.</para>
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
        {
            if (await m.InvokeAsync<string?>("wrongFolder") is { } folder)
                throw new InvalidOperationException(
                    $"'{name}' was not written. {NotTheRepository(folder)} Then retry.");

            throw new InvalidOperationException(
                $"'{name}' was not written and is unchanged. Either the folder's permission has lapsed, or the "
                + "existing file could not be read -- and what cannot be copied is not overwritten, because the "
                + "save would not be reversible. Choose the folder again, then retry.");
        }
    }

    /// <summary>
    /// The sentences for a grant of the wrong folder: which one was granted, and what to choose instead. The
    /// script tells by the solution file at the root, so another clone or worktree of this repository passes.
    /// </summary>
    private static string NotTheRepository(string folder) =>
        $"The granted folder, '{folder}', is not the repository folder: it has no MovieLibrary.slnx. Choose the "
        + "folder that holds MovieLibrary.slnx instead.";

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
        {
            var cause = await m.InvokeAsync<string?>("wrongFolder") is { } folder
                ? NotTheRepository(folder)
                : "Either the folder's permission has lapsed, or the folder it needs could not be created.";

            throw new InvalidOperationException(
                $"'{path}' was not written, so the next build will ask TMDB for these details and spend a "
                + $"request doing it. {cause}");
        }
    }

    /// <summary>
    /// Replaces a file already at a path inside the granted folder, keeping a backup of what was there. It
    /// creates neither the file nor a directory. For the games catalogue, <c>games.json</c>.
    /// </summary>
    /// <remarks>
    /// <b>Not <see cref="WritePayloadAsync"/>, although the signature matches.</b> That method's failure
    /// messages say the next build will spend a TMDB request. The games catalogue has no build step and no
    /// TMDB request: what a failure here leaves unsaved is the owner's own authoring, and the message has to
    /// say so.
    ///
    /// <b>It keeps a backup where the cache payloads do not.</b> A payload can be fetched again; this file
    /// cannot. What cannot be copied is not overwritten, because the save would not be reversible.
    /// </remarks>
    public async Task WriteAtAsync(string path, string text)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        ArgumentNullException.ThrowIfNull(text);

        // A null module means the import failed, whatever has or has not been granted. It is not retried, so a
        // reload is the only way forward, and a reload loses whatever has not been saved.
        if (await ModuleAsync() is not { } m)
            throw new InvalidOperationException(
                $"'{path}' was not written and is unchanged, because the editor's script could not be loaded. "
                + "Reloading the page loads it again but discards what has not been saved, so copy anything you "
                + "have typed first. Then reload, choose the folder, and save again.");

        if (!await m.InvokeAsync<bool>("writeAt", path, text))
        {
            if (await m.InvokeAsync<string?>("wrongFolder") is { } folder)
                throw new InvalidOperationException(
                    $"'{path}' was not written and is unchanged. {NotTheRepository(folder)} Then retry.");

            throw new InvalidOperationException(
                $"'{path}' was not written and is unchanged. The folder's permission may have lapsed, there may "
                + "be no file at that path to replace, the existing file may be unreadable (what cannot be copied "
                + "is not overwritten), or its backup or the new file could not be written. Choose the repository "
                + "folder again, then retry. If it fails again, check that the file is there, that the disk has "
                + "space and that no other program has the file open.");
        }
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
