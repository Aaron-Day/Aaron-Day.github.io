using System.Text.RegularExpressions;

namespace MovieLibrary.Web.Tests;

/// <summary>Finds the web project's files by walking up to the solution file, as the Core tests do for wwwroot.</summary>
internal static class WebRoot
{
    private static readonly Lazy<string> Solution = new(() =>
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "MovieLibrary.slnx")))
            dir = dir.Parent;

        Assert.NotNull(dir);   // a test that silently cannot find the repo proves nothing
        return dir.FullName;
    });

    private static readonly Lazy<string> Project =
        new(() => Path.Combine(Solution.Value, "src", "MovieLibrary.Web"));

    public static string Read(params string[] relativePath) =>
        File.ReadAllText(Path.Combine(new[] { Project.Value }.Concat(relativePath).ToArray()));

    /// <summary>Razor, XML-doc and whole-line <c>//</c> comments removed, so a scan reads code and not prose about it.</summary>
    /// <remarks>
    /// <b>One stripper, not one per test file</b>, on the same argument <c>PageFocus.Keepers</c> is one
    /// array: two scans that must agree about what counts as prose are one edit from not agreeing, and the
    /// one that drifted would fail on a comment rather than on code.
    /// <para>
    /// All three forms are needed, and NOT all for one reason -- a caller reading this as "the same reason"
    /// widens its own scan by accident, which is how the degraded-record scan came to accept a <c>//</c>
    /// comment quoting a badge string. <c>@* *@</c>: <c>PosterTile.razor</c> quotes the badge words it is
    /// scanned for, and the pages carrying a <c>tabindex="-1"</c> justification name
    /// <c>ElementReference.FocusAsync()</c> in Razor comments. <c>///</c>: both focus helpers name that
    /// call in their XML docs. Whole-line <c>//</c>: a page and a component name it too. Every one of those
    /// writes the call WITH its parentheses, which is the accurate way to write a method name. A scan that
    /// read them would fail on the documentation that exists to stop the defect, and the cheap way out --
    /// editing the prose until the regex misses it -- degrades the explanation to suit the checker. That is
    /// the wrong direction: the scan learns about comments, the comments do not learn about the scan.
    /// <b>No count and no caller list here on purpose.</b> Several scans read this method and more will; an
    /// earlier draft of this paragraph said <c>///</c> and <c>//</c> were needed by one scan "alone", which
    /// was false the moment a second scan was made comment-aware -- two commits before the sentence was
    /// written. Each caller states what IT reads.
    /// </para>
    /// <para>
    /// <b><c>//</c> is stripped because a caller arrived</b>: the repo-wide raw-focus-call scan reads every
    /// file, including <c>RecordEditor.razor</c>, whose justification is a <c>//</c> comment where the
    /// others use <c>@* *@</c>. Which comment syntax a file happens to use says nothing about whether the
    /// text is prose, so the earlier narrowness was never a position on meaning, only the absence of a
    /// caller. Only a <i>whole-line</i> <c>//</c> is removed, anchored the way the <c>///</c> rule always
    /// was: a <c>//</c> after code, or inside a string such as <c>https://</c>, is code or data and stays.
    /// The corollary is that a trailing <c>code(); // note</c> comment is NOT stripped, so a scan can still
    /// trip on one; put the note on its own line.
    /// </para>
    /// </remarks>
    public static string WithoutComments(string source) =>
        Regex.Replace(Regex.Replace(source, @"@\*.*?\*@", "", RegexOptions.Singleline),
                      @"(?m)^[ \t]*//.*$", "");

    /// <summary>
    /// The same job for a STYLESHEET, which shares neither comment syntax with the above: CSS has only
    /// <c>/* */</c>, and <see cref="WithoutComments"/> leaves every one of them in place. A scan that reads
    /// a <c>.css</c> file through the wrong stripper is reading comment prose as live declarations, so a
    /// comment that merely NAMES the property the scan forbids fails it.
    /// </summary>
    public static string WithoutCssComments(string css) =>
        Regex.Replace(css, @"/\*.*?\*/", "", RegexOptions.Singleline);

    /// <summary>
    /// A file in another project under <c>src/</c>. Only for contracts about what the web payload drags in
    /// with it: this project's one ProjectReference is cheap because of what is NOT in the project it points
    /// at, which is a fact about that project's file and not about this one.
    /// </summary>
    public static string ReadSibling(string project, params string[] relativePath) =>
        File.ReadAllText(Path.Combine(new[] { Solution.Value, "src", project }.Concat(relativePath).ToArray()));

    /// <summary>The full path of a file in another project under <c>src/</c>, for handing to a process.</summary>
    public static string SiblingPath(string project, params string[] relativePath) =>
        Path.Combine(new[] { Solution.Value, "src", project }.Concat(relativePath).ToArray());

    /// <summary>The full path of a file under the repository root.</summary>
    public static string RepoPath(params string[] relativePath) =>
        Path.Combine(new[] { Solution.Value }.Concat(relativePath).ToArray());

    /// <summary>
    /// Every hand-written file under the web project matching the search patterns, as (path relative to the
    /// project, text) pairs. Build output is excluded: obj\ holds generated .cs that would match anything.
    /// </summary>
    public static IEnumerable<(string Path, string Text)> Files(params string[] patterns) =>
        patterns
            .SelectMany(p => Directory.EnumerateFiles(Project.Value, p, SearchOption.AllDirectories))
            .Where(f => !Segments(f).Contains("obj") && !Segments(f).Contains("bin"))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .OrderBy(f => f, StringComparer.OrdinalIgnoreCase)
            .Select(f => (Path.GetRelativePath(Project.Value, f).Replace(Path.DirectorySeparatorChar, '/'),
                          File.ReadAllText(f)))
            .ToList();

    /// <summary>
    /// The paths of every hand-written file under the editor project matching the patterns, reached the way
    /// ReadSibling reaches a sibling. Build output is excluded for the same reason as in Files.
    /// </summary>
    public static IEnumerable<string> EditorFiles(params string[] patterns)
    {
        var root = EditorRoot.Value;
        return patterns
            .SelectMany(p => Directory.EnumerateFiles(root, p, SearchOption.AllDirectories))
            .Where(f => !Segments(f).Contains("obj") && !Segments(f).Contains("bin"))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .OrderBy(f => f, StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    private static readonly Lazy<string> EditorRoot = new(() => Path.Combine(Solution.Value, "src", "MovieLibrary.Web.Editor"));

    /// <summary>The prefix an editor file's path carries in <see cref="FilesWithEditor"/>, so a failure names its project.</summary>
    public const string EditorPrefix = "MovieLibrary.Web.Editor/";

    /// <summary>
    /// <see cref="Files"/> plus the same patterns under the editor project, in the same (path, text) shape.
    /// Web paths stay relative to the web project and editor paths carry <see cref="EditorPrefix"/>, so a
    /// failing rule says which project to open. EditorFiles is a different shape on purpose (bare absolute
    /// paths, for the tests that open the files themselves) and keeps its callers.
    /// </summary>
    public static IEnumerable<(string Path, string Text)> FilesWithEditor(params string[] patterns) =>
        Files(patterns)
            .Concat(EditorFiles(patterns).Select(f =>
                (EditorPrefix + Path.GetRelativePath(EditorRoot.Value, f)
                                    .Replace(Path.DirectorySeparatorChar, '/'),
                 File.ReadAllText(f))))
            .ToList();

    private static string[] Segments(string path) =>
        path.Split(new[] { Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar });
}
