using Bunit;
using Microsoft.JSInterop;
using MovieLibrary.Web.Editor.Store;

namespace MovieLibrary.Web.Tests;

/// <summary>
/// The file-writing layer, driven through bUnit's module interop so no browser is involved. What these pin is
/// the contract the pages rely on: a missing module means "this browser cannot", never an exception.
/// </summary>
public sealed class LocalDirectoryTests
{
    private static BunitContext Context()
    {
        var context = new BunitContext();
        context.JSInterop.Mode = JSRuntimeMode.Loose;
        return context;
    }

    [Fact]
    public async Task WithNoModuleAtAllNothingThrowsAndNothingIsSupported()
    {
        using var context = Context();
        var directory = new LocalDirectory(context.JSInterop.JSRuntime);

        Assert.False(await directory.SupportedAsync());
        Assert.Null(await directory.GrantAsync());
        Assert.Null(await directory.StatusAsync());
        Assert.Null(await directory.ReconfirmAsync());
        Assert.Null(await directory.RememberedAsync());
        Assert.Null(await directory.ReadTextAsync("x"));
    }

    /// <summary>
    /// A refused write has to say so, and say it accurately: this sentence is read aloud and it is the only
    /// thing telling the owner whether his corrections survived. It must not name a cause it cannot know --
    /// writeText answers false for a lapsed permission AND for an existing file it could not read, which is
    /// deliberately not overwritten. Under bUnit's loose mode the module is not null and its call returns
    /// false, so this exercises the module-refused branch rather than the no-module one.
    /// </summary>
    [Fact]
    public async Task ARefusedWriteSaysTheFileIsUnchangedWithoutGuessingWhy()
    {
        using var context = Context();
        var directory = new LocalDirectory(context.JSInterop.JSRuntime);

        var thrown = await Assert.ThrowsAsync<InvalidOperationException>(
            () => directory.WriteTextAsync("record-store.json", "{}"));

        Assert.Contains("record-store.json", thrown.Message, StringComparison.Ordinal);
        Assert.Contains("is unchanged", thrown.Message, StringComparison.Ordinal);
        Assert.Contains("retry", thrown.Message, StringComparison.Ordinal);
    }

    /// <summary>
    /// The branch bUnit cannot reach: a failed dynamic import (a 404 on the static asset, a missing _content
    /// path) raises JSException, which becomes a null module. Under loose mode the import never fails, so this
    /// needs a runtime that does. The write must refuse, and its message must admit both causes.
    /// </summary>
    [Fact]
    public async Task AWriteWhoseScriptCouldNotBeLoadedIsAnExceptionNotASilentNoOp()
    {
        var directory = new LocalDirectory(new FailingImportRuntime());

        var thrown = await Assert.ThrowsAsync<InvalidOperationException>(
            () => directory.WriteTextAsync("record-store.json", "{}"));

        Assert.Contains("record-store.json", thrown.Message, StringComparison.Ordinal);
        Assert.Contains("was not written", thrown.Message, StringComparison.Ordinal);
        Assert.Contains("no folder has been granted", thrown.Message, StringComparison.Ordinal);
        Assert.Contains("could not be loaded", thrown.Message, StringComparison.Ordinal);
    }

    /// <summary>
    /// A runtime whose dynamic import fails, which bUnit's loose mode cannot produce: in loose mode the
    /// import succeeds and hands back a module whose every call returns default, so "no module" and "the
    /// module reported failure" are indistinguishable there. Internal, because the page's save tests need the
    /// same branch and a second copy of it is a second thing to keep in step.
    /// </summary>
    internal sealed class FailingImportRuntime : IJSRuntime
    {
        public ValueTask<TValue> InvokeAsync<TValue>(string identifier, object?[]? args) =>
            identifier == "import"
                ? throw new JSException("Failed to fetch dynamically imported module")
                : throw new NotSupportedException(identifier);

        public ValueTask<TValue> InvokeAsync<TValue>(string identifier, CancellationToken cancellationToken, object?[]? args) =>
            InvokeAsync<TValue>(identifier, args);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task SupportIsWhateverTheModuleSays(bool supported)
    {
        using var context = Context();
        context.JSInterop.SetupModule(LocalDirectory.ModulePath).Setup<bool>("supported").SetResult(supported);
        var directory = new LocalDirectory(context.JSInterop.JSRuntime);

        Assert.Equal(supported, await directory.SupportedAsync());
    }

    /// <summary>
    /// The remembered name is whatever the module says, and it is a SEPARATE question from the granted one:
    /// a browser keeps the directory handle and not the permission, so the state every session after the
    /// first starts in is status() null with remembered() naming the folder. The page offers a renewal on
    /// exactly that pair.
    /// </summary>
    [Fact]
    public async Task TheRememberedFolderIsAnsweredEvenWhereNoneIsGranted()
    {
        using var context = Context();
        var module = context.JSInterop.SetupModule(LocalDirectory.ModulePath);
        module.Setup<string?>("status").SetResult(null);
        module.Setup<string?>("remembered").SetResult("MovieLibrary");
        var directory = new LocalDirectory(context.JSInterop.JSRuntime);

        Assert.Null(await directory.StatusAsync());
        Assert.Equal("MovieLibrary", await directory.RememberedAsync());
    }

    [Fact]
    public async Task ARefusedGrantIsNullAndNotAnException()
    {
        using var context = Context();
        context.JSInterop.SetupModule(LocalDirectory.ModulePath).Setup<string?>("grant").SetResult(null);
        var directory = new LocalDirectory(context.JSInterop.JSRuntime);

        Assert.Null(await directory.GrantAsync());
    }

    [Fact]
    public async Task AMissingFileReadsAsNullRatherThanEmpty()
    {
        using var context = Context();
        context.JSInterop.SetupModule(LocalDirectory.ModulePath).Setup<string?>("readText", "record-store.json").SetResult(null);
        var directory = new LocalDirectory(context.JSInterop.JSRuntime);

        Assert.Null(await directory.ReadTextAsync("record-store.json"));
    }

    [Fact]
    public async Task AWriteCrossesTheBoundaryOnceWithBothArguments()
    {
        using var context = Context();
        var module = context.JSInterop.SetupModule(LocalDirectory.ModulePath);
        module.Setup<bool>("writeText", "record-store.json", "{}").SetResult(true);
        var directory = new LocalDirectory(context.JSInterop.JSRuntime);

        await directory.WriteTextAsync("record-store.json", "{}");

        var call = Assert.Single(module.Invocations);
        Assert.Equal("writeText", call.Identifier);
        Assert.Equal(["record-store.json", "{}"], call.Arguments.Cast<string>());
    }

    [Fact]
    public async Task AWriteTheModuleReportsAsFailedIsAnExceptionNotASilentNoOp()
    {
        using var context = Context();
        context.JSInterop.SetupModule(LocalDirectory.ModulePath)
            .Setup<bool>("writeText", "record-store.json", "{}").SetResult(false);
        var directory = new LocalDirectory(context.JSInterop.JSRuntime);

        await Assert.ThrowsAsync<InvalidOperationException>(
            () => directory.WriteTextAsync("record-store.json", "{}"));
    }

    [Fact]
    public async Task APayloadWriteCrossesTheBoundaryOnceWithItsPathAndText()
    {
        using var context = Context();
        var module = context.JSInterop.SetupModule(LocalDirectory.ModulePath);
        module.Setup<bool>("writePayload", "enrich-cache/movies/603.json", "{}").SetResult(true);
        var directory = new LocalDirectory(context.JSInterop.JSRuntime);

        await directory.WritePayloadAsync("enrich-cache/movies/603.json", "{}");

        var call = Assert.Single(module.Invocations);
        Assert.Equal("writePayload", call.Identifier);
        Assert.Equal(["enrich-cache/movies/603.json", "{}"], call.Arguments.Cast<string>());
    }

    [Fact]
    public async Task AFailedPayloadWriteNeverTellsTheOwnerToRetryASaveThatAlreadyHappened()
    {
        using var context = Context();
        context.JSInterop.SetupModule(LocalDirectory.ModulePath)
            .Setup<bool>("writePayload", "enrich-cache/movies/603.json", "{}").SetResult(false);
        var directory = new LocalDirectory(context.JSInterop.JSRuntime);

        var thrown = await Assert.ThrowsAsync<InvalidOperationException>(
            () => directory.WritePayloadAsync("enrich-cache/movies/603.json", "{}"));

        Assert.Contains("enrich-cache/movies/603.json", thrown.Message, StringComparison.Ordinal);
        Assert.Contains("next build", thrown.Message, StringComparison.Ordinal);
        Assert.DoesNotContain("retry", thrown.Message, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task APayloadWriteWhoseScriptCouldNotBeLoadedIsAnException()
    {
        var directory = new LocalDirectory(new FailingImportRuntime());

        var thrown = await Assert.ThrowsAsync<InvalidOperationException>(
            () => directory.WritePayloadAsync("enrich-cache/movies/603.json", "{}"));

        Assert.Contains("could not be loaded", thrown.Message, StringComparison.Ordinal);
        Assert.Contains("next build", thrown.Message, StringComparison.Ordinal);
    }

    private const string GamesPath = "src/MovieLibrary.Web/wwwroot/data/games.json";

    [Fact]
    public async Task AGamesSaveCrossesTheBoundaryOnceWithItsPathAndText()
    {
        using var context = Context();
        var module = context.JSInterop.SetupModule(LocalDirectory.ModulePath);
        module.Setup<bool>("writeAt", GamesPath, "[]").SetResult(true);
        var directory = new LocalDirectory(context.JSInterop.JSRuntime);

        await directory.WriteAtAsync(GamesPath, "[]");

        var call = Assert.Single(module.Invocations);
        Assert.Equal("writeAt", call.Identifier);
        Assert.Equal([GamesPath, "[]"], call.Arguments.Cast<string>());
    }

    [Fact]
    public async Task ARefusedGamesSaveSaysTheFileIsUnchangedAndNeverMentionsTmdb()
    {
        using var context = Context();
        context.JSInterop.SetupModule(LocalDirectory.ModulePath)
            .Setup<bool>("writeAt", GamesPath, "[]").SetResult(false);
        var directory = new LocalDirectory(context.JSInterop.JSRuntime);

        var thrown = await Assert.ThrowsAsync<InvalidOperationException>(
            () => directory.WriteAtAsync(GamesPath, "[]"));

        Assert.Contains(GamesPath, thrown.Message, StringComparison.Ordinal);
        Assert.Contains("is unchanged", thrown.Message, StringComparison.Ordinal);
        Assert.Contains("retry", thrown.Message, StringComparison.Ordinal);
        // The payload save's message promises a TMDB request will be respent. There is no such cost here.
        Assert.DoesNotContain("TMDB", thrown.Message, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("build", thrown.Message, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task AGamesSaveWhoseScriptCouldNotBeLoadedSaysSoAndWarnsBeforeAReload()
    {
        var directory = new LocalDirectory(new FailingImportRuntime());

        var thrown = await Assert.ThrowsAsync<InvalidOperationException>(
            () => directory.WriteAtAsync(GamesPath, "[]"));

        Assert.Contains(GamesPath, thrown.Message, StringComparison.Ordinal);
        Assert.Contains("is unchanged", thrown.Message, StringComparison.Ordinal);
        Assert.Contains("could not be loaded", thrown.Message, StringComparison.Ordinal);
        // A reload is the only way to import the script again, and it discards what has not been saved.
        Assert.Contains("copy anything you have typed", thrown.Message, StringComparison.Ordinal);
        Assert.DoesNotContain("TMDB", thrown.Message, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("build", thrown.Message, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// A grant of the wrong folder is a cause the script can name, so every write says which folder was granted
    /// and what to choose instead.
    /// </summary>
    [Theory]
    [InlineData("writeText")]
    [InlineData("writePayload")]
    [InlineData("writeAt")]
    public async Task AWriteRefusedForTheWrongFolderNamesItAndWhatToChoose(string operation)
    {
        using var context = Context();
        var module = context.JSInterop.SetupModule(LocalDirectory.ModulePath);
        module.Setup<bool>(operation, "f.json", "{}").SetResult(false);
        module.Setup<string?>("wrongFolder").SetResult("Downloads");
        var directory = new LocalDirectory(context.JSInterop.JSRuntime);

        var thrown = await Assert.ThrowsAsync<InvalidOperationException>(() => operation switch
        {
            "writeText" => directory.WriteTextAsync("f.json", "{}"),
            "writePayload" => directory.WritePayloadAsync("f.json", "{}"),
            _ => directory.WriteAtAsync("f.json", "{}"),
        });

        Assert.Contains("'Downloads', is not the repository folder", thrown.Message, StringComparison.Ordinal);
        Assert.Contains("Choose the folder that holds MovieLibrary.slnx", thrown.Message, StringComparison.Ordinal);
        Assert.DoesNotContain("permission", thrown.Message, StringComparison.Ordinal);
    }

    /// <summary>
    /// A58. The backup happens inside the module's one writeText call, so no C# invocation order can show it.
    /// What can be shown is the order of the statements: the backup file is opened before the temporary file
    /// is, and the rename is last.
    /// </summary>
    [Fact]
    public void TheScriptBacksUpBeforeItWritesAndRenamesLast()
    {
        var script = WebRoot.ReadSibling("MovieLibrary.Web.Editor", "wwwroot", "localDirectory.js");
        var write = script[script.IndexOf("async function writeIn", StringComparison.Ordinal)..];

        var backup = write.IndexOf("name + \".bak\"", StringComparison.Ordinal);
        var temporary = write.IndexOf("name + \".tmp\"", StringComparison.Ordinal);
        var rename = write.IndexOf(".move(name)", StringComparison.Ordinal);

        Assert.True(backup >= 0 && temporary >= 0 && rename >= 0, "the three steps must all be present");
        Assert.True(backup < temporary && temporary < rename, "backup, then temporary file, then rename");
    }

    // The backup is only a safety net if a write that cannot make one refuses to happen. Reading the file can
    // fail for reasons other than the file being absent, and those two answers must not collapse into one: on
    // absence there is nothing to lose, but on a failed read the write would overwrite a file it could not copy
    // and the save would stop being reversible. Source-order, like the test above -- the suite mocks the module
    // and never runs this script, so a guard removed here would otherwise go unnoticed until it cost real data.
    [Fact]
    public void TheScriptWillNotOverwriteAFileItCouldNotBackUp()
    {
        var script = WebRoot.ReadSibling("MovieLibrary.Web.Editor", "wwwroot", "localDirectory.js");
        var write = script[script.IndexOf("async function writeIn", StringComparison.Ordinal)..];

        var refusal = write.IndexOf("!seen.read && !seen.missing", StringComparison.Ordinal);
        var backup = write.IndexOf("name + \".bak\"", StringComparison.Ordinal);

        Assert.True(refusal >= 0, "the write must tell a failed read apart from an absent file");
        Assert.True(refusal < backup, "the refusal comes before anything is written");
        Assert.Contains("error?.name === \"NotFoundError\"", script, StringComparison.Ordinal);
    }

    [Fact]
    public async Task TheDownloadFallbackGoesThroughTheModuleToo()
    {
        using var context = Context();
        var module = context.JSInterop.SetupModule(LocalDirectory.ModulePath);
        module.SetupVoid("download", "record-store.json", "{}").SetVoidResult();
        var directory = new LocalDirectory(context.JSInterop.JSRuntime);

        await directory.DownloadAsync("record-store.json", "{}");

        var call = Assert.Single(module.Invocations);
        Assert.Equal("download", call.Identifier);
        Assert.Equal(["record-store.json", "{}"], call.Arguments.Cast<string>());
    }
}
