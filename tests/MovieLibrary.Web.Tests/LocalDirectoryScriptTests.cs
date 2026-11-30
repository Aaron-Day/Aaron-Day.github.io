namespace MovieLibrary.Web.Tests;

/// <summary>
/// Runs the real <c>localDirectory.js</c> under node against a fake directory handle. The source-level tests in
/// LocalDirectoryTests catch a deletion; this is the one that catches a mutation, because it executes the guard
/// and the backup rather than looking for their text.
/// </summary>
public sealed class LocalDirectoryScriptTests
{
    [NodeFact]
    public Task TheWriteLogicHoldsWhenTheRealScriptIsRun() => NodeSpec.RunAsync(
        WebRoot.RepoPath("tests", "MovieLibrary.Web.Tests", "Scripts", "localDirectory.spec.mjs"),
        WebRoot.SiblingPath("MovieLibrary.Web.Editor", "wwwroot", "localDirectory.js"));
}
