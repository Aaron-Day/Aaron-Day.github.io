namespace MovieLibrary.Enrich.Config;

/// <summary>
/// The repository root, found by walking up from the running assembly rather than trusting the working
/// directory, so the default cache, output and store paths mean the same places however the run was started.
/// </summary>
/// <remarks>
/// <b>WHY THIS EXISTS, MEASURED ON 2026-11-30.</b> Every default path in <see cref="EnrichOptions.Load"/> is
/// a path inside this repository -- <c>enrich-cache</c>, <c>src/MovieLibrary.Web/wwwroot/data</c>,
/// <c>record-store.json</c> -- and each was written as a bare relative string, which means "relative to the
/// process working directory". Started from the repository root that is correct and invisible. Started any
/// other way it is silently wrong, and a run from Visual Studio is started another way: a console project
/// with no launch profile gets its output folder as the working directory. That run read no record store
/// ("0 film entries"), loaded a cache that did not exist, missed on all 1,493 films, burned its whole
/// 40-request budget on the first two or three of them, published 1,486 films with 18 matched into
/// <c>bin/Debug/net10.0/src/MovieLibrary.Web/wwwroot/data/</c>, and wrote a 17-entry index to
/// <c>bin/Debug/net10.0/enrich-cache/</c>. The real catalog and the real 1,711-entry index were untouched,
/// so the site did not change and a second run produced byte-identical results. Nothing failed, nothing
/// warned, and the run's own summary named the path it had not written to.
/// <para>
/// <b>THE WALK STARTS AT THE ASSEMBLY AND NOT AT THE WORKING DIRECTORY</b>, because the working directory is
/// the thing that was wrong. <see cref="AppContext.BaseDirectory"/> is where this code was loaded from, which
/// for any locally built or CI-built run is inside the checkout, so the marker is above it whatever folder
/// the operator happened to be in.
/// </para>
/// <para>
/// <b>ONLY DEFAULTS ARE ANCHORED.</b> A path the operator passed with <c>--cache</c>, <c>--out</c> or
/// <c>--store</c> stays relative to the working directory, which is what every other command-line tool does
/// and what someone typing a path next to a shell prompt means by it. The bug was never that relative paths
/// resolve against the working directory; it was that a DEFAULT nobody typed did.
/// </para>
/// <para>
/// <b>NO MARKER MEANS NO CHANGE.</b> Outside a checkout -- a published copy somewhere else -- there is no
/// repository to anchor to, so <see cref="Anchor"/> hands the relative path straight back and behavior is
/// exactly what it was before this file existed. It does not throw: refusing to run would turn a working
/// deployment into a broken one to guard against a mistake that deployment cannot make.
/// </para>
/// </remarks>
public static class RepoRoot
{
    /// <summary>The file that marks the root. The solution, because it exists in every clone and nowhere else.</summary>
    public const string Marker = "MovieLibrary.slnx";

    /// <summary>The repository root above the running assembly, or null when there is none.</summary>
    public static string? Find() => Find(AppContext.BaseDirectory);

    /// <summary>The nearest directory at or above <paramref name="startDirectory"/> holding <see cref="Marker"/>.</summary>
    public static string? Find(string startDirectory)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(startDirectory);

        for (var d = new DirectoryInfo(startDirectory); d is not null; d = d.Parent)
            if (File.Exists(Path.Combine(d.FullName, Marker)))
                return d.FullName;

        return null;
    }

    /// <summary>
    /// <paramref name="relative"/> resolved against the repository root, or returned unchanged when the
    /// assembly is not inside a checkout.
    /// </summary>
    public static string Anchor(string relative)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(relative);

        // Absolute already: there is nothing to anchor, and combining would be a no-op that only risked
        // surprising a caller who had resolved a path on purpose.
        if (Path.IsPathRooted(relative)) return relative;

        return Find() is { } root ? Path.GetFullPath(Path.Combine(root, relative)) : relative;
    }
}
