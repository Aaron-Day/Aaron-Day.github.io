namespace MovieLibrary.Web.Tests;

/// <summary>
/// Runs the real <c>preferences.js</c> under node against a fake document.
/// </summary>
/// <remarks>
/// <b>This is the only test that executes the export's last four steps.</b> Handing the browser a file is
/// a Blob, an object URL, a click on an anchor that has to BE in the document, and a revoke that has to
/// come after the click -- four interop calls, every one of which bUnit answers with a no-op, so
/// <c>ListsPageTests</c> can prove what the page asked for and not one thing about what the browser was
/// then told. A source-level rule would catch a deletion; this catches a mutation, because it runs the
/// module. <c>PreferenceFileTests</c> covers the C# side of the same seam.
/// </remarks>
public sealed class PreferencesScriptTests
{
    [NodeFact]
    public Task TheSaveLogicHoldsWhenTheRealScriptIsRun() => NodeSpec.RunAsync(
        WebRoot.RepoPath("tests", "MovieLibrary.Web.Tests", "Scripts", "preferences.spec.mjs"),
        WebRoot.RepoPath("src", "MovieLibrary.Web", "wwwroot", "js", "preferences.js"));
}
