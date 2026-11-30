using Bunit;
using Microsoft.JSInterop;
using MovieLibrary.Web.Services;

namespace MovieLibrary.Web.Tests;

/// <summary>
/// The C# side of the export's one seam: which module is imported, what it is asked, and every way the
/// browser can decline.
/// </summary>
/// <remarks>
/// <b>The counterpart of <c>PreferencesScriptTests</c>, which runs the module itself under node.</b> This
/// class owns the half a fake cannot prove -- the import specifier, the argument order, that the module is
/// fetched once rather than once per press, and that a browser which refuses reaches the page as false
/// rather than as an exception over a working page. bUnit's <c>JSInterop</c> is the subject here rather
/// than a workaround, which is the same split <c>PreferenceInteropTests</c> records for localStorage.
/// </remarks>
public class PreferenceFileTests : BunitContext
{
    private const string Json = "{\"v\":1,\"films\":{}}";

    private BrowserPreferenceFile File() => new(JSInterop.JSRuntime);

    /// <remarks>
    /// <b>Pinned as a value.</b> The module ships in the web project's own <c>wwwroot</c>, so the specifier
    /// is base-relative with the <c>./</c> an import needs -- not a <c>_content/</c> path, which is what a
    /// razor class library's asset would be and what this one would silently become if the file were ever
    /// moved into one. A wrong specifier is a 404 that reaches the owner as a button that does nothing.
    /// </remarks>
    [Fact]
    public void TheModuleIsTheSitesOwnFileAndNotALibrariesAsset()
    {
        Assert.Equal("./js/preferences.js", BrowserPreferenceFile.ModulePath);
    }

    [Fact]
    public async Task SavingImportsTheModuleAndHandsItTheNameAndTheDocument()
    {
        var module = JSInterop.SetupModule(BrowserPreferenceFile.ModulePath);
        module.Setup<bool>("save", "library.json", Json).SetResult(true);

        Assert.True(await File().SaveAsync("library.json", Json));

        var call = Assert.Single(module.Invocations["save"]);
        Assert.Equal(["library.json", Json], call.Arguments);
    }

    /// <remarks>
    /// Imported LAZILY and at most once: nothing else on the site needs this module, so a startup import
    /// would cost every visitor a request for a file only the lists page uses -- and a second press must
    /// not fetch it again.
    /// </remarks>
    [Fact]
    public async Task TheModuleIsFetchedOnceHoweverManyCopiesAreSaved()
    {
        var module = JSInterop.SetupModule(BrowserPreferenceFile.ModulePath);
        module.Setup<bool>("save", "one.json", Json).SetResult(true);
        module.Setup<bool>("save", "two.json", Json).SetResult(true);

        var file = File();

        Assert.True(await file.SaveAsync("one.json", Json));
        Assert.True(await file.SaveAsync("two.json", Json));

        Assert.Single(JSInterop.Invocations["import"]);
        Assert.Equal(2, module.Invocations["save"].Count);
    }

    /// <remarks>
    /// A module missing from a half-deployed site, or blocked by a content filter, is FALSE and not a
    /// throw: an exception here would reach the renderer and reveal <c>#blazor-error-ui</c> over a page
    /// that is otherwise working perfectly, for a feature the owner may not even have pressed.
    /// </remarks>
    [Fact]
    public async Task AModuleThatWillNotLoadIsAnAnswerRatherThanAnError()
    {
        var runtime = new RefusingRuntime(new JSException("blocked by the browser"));

        Assert.False(await new BrowserPreferenceFile(runtime).SaveAsync("library.json", Json));
        Assert.Equal([BrowserPreferenceFile.ModulePath], runtime.Imports);
    }

    /// <remarks>
    /// And it is not asked for again. A module that could not be fetched will not appear on the next
    /// press, so a reader pressing a dead button five times would otherwise cost five failed requests --
    /// and the sentence he gets is the same one either way.
    /// </remarks>
    [Fact]
    public async Task AModuleThatWillNotLoadIsNotFetchedAgainOnTheNextPress()
    {
        var runtime = new RefusingRuntime(new JSException("blocked by the browser"));
        var file = new BrowserPreferenceFile(runtime);

        Assert.False(await file.SaveAsync("one.json", Json));
        Assert.False(await file.SaveAsync("two.json", Json));

        Assert.Single(runtime.Imports);
    }

    /// <summary>
    /// A runtime that refuses everything, which is what a blocked or half-deployed module looks like.
    /// </summary>
    /// <remarks>
    /// Hand-written rather than scripted through bUnit: its <c>Setup</c> refuses to return an
    /// <c>IJSObjectReference</c> at all -- <c>SetupModule</c> is the only way to script an import, and
    /// <c>SetupModule</c> cannot be made to fail. The import specifier is recorded, so a test can say both
    /// that the import was attempted and that it was attempted once.
    /// </remarks>
    private sealed class RefusingRuntime(Exception failure) : IJSRuntime
    {
        private readonly List<string> imports = [];

        public IReadOnlyList<string> Imports => imports;

        public ValueTask<TValue> InvokeAsync<TValue>(string identifier, object?[]? args) =>
            InvokeAsync<TValue>(identifier, CancellationToken.None, args);

        public ValueTask<TValue> InvokeAsync<TValue>(
            string identifier, CancellationToken cancellationToken, object?[]? args)
        {
            if (identifier == "import") imports.Add(args?[0] as string ?? string.Empty);

            throw failure;
        }
    }

    /// <remarks>
    /// And a module that loaded and then refused the call is the same answer, for the same reason. It is
    /// also the only outcome of an export the page announces, because a download that never starts says
    /// nothing by itself.
    /// </remarks>
    [Fact]
    public async Task ABrowserThatRefusesTheSaveIsAnAnswerRatherThanAnError()
    {
        var module = JSInterop.SetupModule(BrowserPreferenceFile.ModulePath);
        module.Setup<bool>("save", "library.json", Json)
            .SetException(new JSException("the download was blocked"));

        Assert.False(await File().SaveAsync("library.json", Json));
    }

    /// <remarks>
    /// <b>The guard is narrow on purpose.</b> It names the three ways interop fails that are not this
    /// app's fault; anything else is a defect in this code and has to reach the error boundary, where it
    /// is visible, rather than being reported to the owner as "your browser would not do it".
    /// </remarks>
    [Fact]
    public async Task AFailureThatIsNotTheBrowsersIsNotSwallowed()
    {
        var module = JSInterop.SetupModule(BrowserPreferenceFile.ModulePath);
        module.Setup<bool>("save", "library.json", Json)
            .SetException(new InvalidOperationException("a defect in this build"));

        await Assert.ThrowsAsync<InvalidOperationException>(() => File().SaveAsync("library.json", Json));
    }

    /// <remarks>
    /// A blank name would be a file the browser calls whatever it likes, and a null document would be a
    /// file with the word null in it. Neither is something the owner asked for, and neither can arrive
    /// from the page -- so they are refused here rather than defended against in the module.
    /// </remarks>
    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    public async Task AFileWithNoNameIsRefusedBeforeAnyInterop(string name)
    {
        await Assert.ThrowsAsync<ArgumentException>(() => File().SaveAsync(name, Json));
        Assert.Empty(JSInterop.Invocations);
    }

    [Fact]
    public async Task ADocumentThatIsNullIsRefusedBeforeAnyInterop()
    {
        await Assert.ThrowsAsync<ArgumentNullException>(() => File().SaveAsync("library.json", null!));
        Assert.Empty(JSInterop.Invocations);
    }
}
