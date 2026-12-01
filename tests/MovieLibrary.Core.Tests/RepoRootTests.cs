using MovieLibrary.Enrich.Config;

namespace MovieLibrary.Core.Tests;

/// <summary>
/// The walk that decides where a default path points, tested over a built tree rather than over this
/// repository, so a wrong answer fails here instead of depending on where the test host happened to run.
/// </summary>
public class RepoRootTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "ml-root-" + Guid.NewGuid());

    public void Dispose()
    {
        if (Directory.Exists(_dir)) Directory.Delete(_dir, true);
    }

    private string Tree(params string[] segments)
    {
        var path = Path.Combine([_dir, .. segments]);
        Directory.CreateDirectory(path);
        return path;
    }

    private void Marker(string directory) => File.WriteAllText(Path.Combine(directory, RepoRoot.Marker), "");

    [Fact]
    public void TheMarkerIsFoundSeveralLevelsUp()
    {
        // The real shape: src/<project>/bin/Debug/net10.0, which is where a Visual Studio run starts.
        var start = Tree("root", "src", "MovieLibrary.Enrich", "bin", "Debug", "net10.0");
        var root = Path.Combine(_dir, "root");
        Marker(root);

        Assert.Equal(root, RepoRoot.Find(start));
    }

    [Fact]
    public void TheStartDirectoryItselfCounts()
    {
        var root = Tree("root");
        Marker(root);

        Assert.Equal(root, RepoRoot.Find(root));
    }

    [Fact]
    public void TheNEARESTMarkerWinsSoANestedCheckoutDoesNotReachPastItself()
    {
        var outer = Tree("outer");
        var inner = Tree("outer", "vendor", "inner");
        var start = Tree("outer", "vendor", "inner", "bin");
        Marker(outer);
        Marker(inner);

        Assert.Equal(inner, RepoRoot.Find(start));
    }

    [Fact]
    public void NoMarkerAnywhereAboveIsNullAndNotAThrow()
    {
        // A published copy outside any checkout. Null is the answer that lets Anchor leave the path alone.
        Assert.Null(RepoRoot.Find(Tree("nowhere", "deeper")));
    }

    [Fact]
    public void AMissingStartDirectoryIsStillAnswered()
    {
        // DirectoryInfo does not require the directory to exist, and a run whose base directory has been
        // deleted under it should get the same null as any other rootless path.
        Assert.Null(RepoRoot.Find(Path.Combine(_dir, "never-created", "either")));
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    public void AnEmptyStartDirectoryIsRefusedRatherThanWalkedFromNowhere(string bad)
    {
        Assert.Throws<ArgumentException>(() => RepoRoot.Find(bad));
        Assert.Throws<ArgumentException>(() => RepoRoot.Anchor(bad));
    }

    [Fact]
    public void AnchorLeavesAnAbsolutePathAlone()
    {
        var absolute = Path.Combine(_dir, "somewhere", "cache");

        Assert.Equal(absolute, RepoRoot.Anchor(absolute));
    }

    /// <summary>
    /// <see cref="RepoRoot.Anchor"/> walks from the running assembly, which for this test host IS inside
    /// this repository, so the one thing to assert about it here is that it no longer hands back the bare
    /// relative string -- the exact value that sent a run's output into its own build folder.
    /// </summary>
    [Fact]
    public void AnchorResolvesARelativeDefaultToSomethingRootedBesideTheSolution()
    {
        var anchored = RepoRoot.Anchor("enrich-cache");

        Assert.True(Path.IsPathRooted(anchored), "`enrich-cache` was returned as `" + anchored + "`.");
        Assert.NotEqual("enrich-cache", anchored);
        Assert.Equal("enrich-cache", Path.GetFileName(anchored));
        Assert.True(File.Exists(Path.Combine(Path.GetDirectoryName(anchored)!, RepoRoot.Marker)),
            "The anchored path's parent is `" + Path.GetDirectoryName(anchored)
                + "`, which holds no " + RepoRoot.Marker + ".");
    }
}
