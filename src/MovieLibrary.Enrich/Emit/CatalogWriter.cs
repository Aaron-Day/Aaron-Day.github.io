using System.Text.Json;
using System.Text.Json.Serialization;
using MovieLibrary.Core.Models;

namespace MovieLibrary.Enrich.Emit;

public sealed class CatalogWriter(string outputRoot)
{
    private readonly Action<string, string> _move = (temp, final) => File.Move(temp, final, overwrite: true);
    private readonly TimeSpan _retryDelay = TimeSpan.FromMilliseconds(100);

    /// <summary>Test seam: lets a test fail or watch the move phase, which a real disk cannot do portably.</summary>
    internal CatalogWriter(string outputRoot, Action<string, string> move, TimeSpan retryDelay) : this(outputRoot)
    {
        _move = move;
        _retryDelay = retryDelay;
    }

    /// <summary>
    /// True once <see cref="WriteAsync"/> has begun moving staged files into place. Until then nothing is published, so
    /// a failure leaves the previous build exactly as it was; from then on the folder may mix new and stale files. Only
    /// this class can tell those apart, and they send whoever has to clean up to opposite ends of the problem, so it
    /// says which. <c>EnrichRun</c> picks its wording from this; the verdict (do not deploy, exit 1) is the same either
    /// way. One writer per run: it is never reset.
    /// </summary>
    public bool MovesBegan { get; private set; }

    /// <summary>
    /// The served names (<c>tv/{slug}.json</c>) of the orphan series files the last <see cref="WriteAsync"/> deleted.
    /// Empty before a write, after a run that deleted nothing, and after one whose moves failed: a healthy run is quiet.
    /// </summary>
    public IReadOnlyList<string> Pruned { get; private set; } = [];

    /// <summary>
    /// The served names of the orphan series files this <see cref="WriteAsync"/> left on disk: every
    /// <c>tv/*.json</c> a run that published no series declined to touch, and any single file whose delete was
    /// refused. Reported beside <see cref="Pruned"/> so that a prune which did not happen cannot read as a run
    /// with nothing to prune - the two are indistinguishable from <see cref="Pruned"/> alone, and one of them
    /// means a committed folder is still serving a show that appears nowhere.
    /// </summary>
    public IReadOnlyList<string> NotPruned { get; private set; } = [];

    /// <summary>
    /// The attribution sentence was not <see cref="CatalogMeta.TmdbAttribution"/>. It has a type of its own because it
    /// is a developer error, where the <see cref="InvalidDataException"/>s raised here are operator ones: a caller
    /// that blames all of them on the Shows tab sends the owner to fix a title that is not wrong. It cannot derive
    /// from <see cref="InvalidDataException"/>, which is sealed, so callers list it beside that one.
    /// </summary>
    public sealed class AttributionException(string message) : InvalidOperationException(message);

    /// <summary>
    /// Minified: these files are downloaded by every visitor. No <c>NewLine</c> is set, unlike
    /// <c>CacheStore</c> whose indented index is committed: minified output holds no line break at all
    /// (string values escape theirs), so it is byte-identical on Windows and Linux. The default encoder is
    /// kept on purpose: it escapes non-ASCII, apostrophes, ampersands and angle brackets as \uXXXX escapes,
    /// costing about 4% raw and 0.5% gzipped, and keeps TMDB's third-party text inert if a file is ever
    /// inlined into HTML.
    /// </summary>
    private static readonly JsonSerializerOptions Options = new()
    {
        WriteIndented = false,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull
    };

    /// <summary>
    /// Writes movies.json, shows.json, tv/{slug}.json and meta.json under the output root.
    /// </summary>
    /// <remarks>
    /// <para><b>What is guaranteed, and what is not.</b> Each file is published atomically: it is written beside its
    /// destination as <c>*.writing</c> and moved into place, so a reader never sees a truncated file. The
    /// <i>staging</i> phase is all-or-nothing: if any file fails to serialize, or the run is canceled, nothing has been
    /// published and the previous catalog is exactly as it was (a first run leaves no files). The <i>move</i> phase is
    /// not atomic across files. It is best-effort ordered, with a bounded retry (see <c>MoveWithRetryAsync</c>), so
    /// that a partial failure leaves no dangling reference: series files move first, then <c>movies.json</c> and
    /// <c>shows.json</c>, and <c>meta.json</c> last. If a move still fails after its retries the index therefore
    /// never names a series file that is not there yet, and <c>meta.json</c> is the commit marker: a build is
    /// complete only when it carries this run's <c>builtUtc</c>. That is all the order guarantees. It does <b>not</b>
    /// make the folder consistent: after a failure in the series phase the old <c>shows.json</c> still carries the
    /// old episode and season counts beside <c>tv/*.json</c> files that are new and may disagree with them, and
    /// after a failure in the index phase <c>movies.json</c> may be new beside an old <c>shows.json</c>. A caller
    /// that sees the exception must not publish the folder. Once everything is staged the moves ignore <c>ct</c>:
    /// finishing beats stopping half way.</para>
    /// <para>Slugs name files, so they are checked here too, before anything is written (<c>TvPipeline</c> checks them
    /// first, before it spends a request): a clash would otherwise surface late, as a failed move after other files
    /// had already been published. A series that was renamed, dropped from the Sheet or HIDDEN leaves a
    /// tv/{slug}.json that nothing references, and the output root is COMMITTED: CI checks the last build's files
    /// out, so the folder is never clean and an orphan would keep serving episodes for a show that appears nowhere.
    /// Orphans are therefore deleted after every file of this run is in place, unless the run publishes no series
    /// at all; see <c>PruneOrphans</c>. Only <c>*.writing</c> files, abandoned by a run that was killed, are
    /// swept before the write.</para>
    /// </remarks>
    /// <exception cref="AttributionException">
    /// <see cref="CatalogMeta.Attribution"/> is not exactly <see cref="CatalogMeta.TmdbAttribution"/>. Nothing is
    /// written.
    /// </exception>
    /// <exception cref="InvalidDataException">
    /// A series slug cannot name a file or repeats another's. Nothing is written.
    /// </exception>
    public async Task WriteAsync(
        IReadOnlyList<MovieRecord> movies,
        IReadOnlyList<ShowRecord> shows,
        CatalogMeta meta,
        CancellationToken ct)
    {
        if (!string.Equals(meta.Attribution, CatalogMeta.TmdbAttribution, StringComparison.Ordinal))
            throw new AttributionException(
                "The attribution sentence is fixed by TMDB's terms and may not be changed. Pass " +
                "CatalogMeta.TmdbAttribution; nothing was written.");

        EnsureSlugsAreUsable(shows);

        // Both describe THIS write. A writer is meant to be used once per run, but a second write that threw
        // before the prune would otherwise still be reporting the first one's deletions.
        Pruned = [];
        NotPruned = [];

        Directory.CreateDirectory(outputRoot);
        Directory.CreateDirectory(Path.Combine(outputRoot, "tv"));

        foreach (var abandoned in Directory.EnumerateFiles(outputRoot, "*" + TempSuffix, SearchOption.AllDirectories))
            File.Delete(abandoned);

        // How many series the LAST build left behind, read before the moves: once they run, tv/ holds this
        // build's files too and the number the prune has to judge against cannot be recovered from the folder.
        // It counts any orphan an earlier build left as well, so it is a floor on what was being served rather
        // than an exact history. That is the safe direction: an over-count can only make the collapse guard in
        // PruneOrphans refuse a prune it should have allowed, never allow one it should have refused.
        var publishedBefore = Directory.EnumerateFiles(Path.Combine(outputRoot, "tv"), "*.json").Count();

        var staged = new List<(string Temp, string Final)>();
        try
        {
            // Staging order is publishing order: series files first, then the index, and meta.json last.
            foreach (var show in shows)
                await StageAsync(Path.Combine("tv", $"{show.Slug}.json"), show, staged, ct);

            await StageAsync("movies.json", movies, staged, ct);

            // ShowSummary and not a projection private to this file: the web app reads these rows, so the
            // shape is a contract between two projects and belongs in Core where both can see it.
            var index = shows.Select(s => new ShowSummary(
                s.I, s.T, s.Slug, s.P, s.FirstYear, s.Ag,
                s.NumberedSeasons(), s.OwnedEpisodes, s.TotalEpisodes, s.Mc, s.Srt,
                Cert: s.Cert, CertChecked: s.CertChecked)).ToList();

            await StageAsync("shows.json", index, staged, ct);

            await StageAsync("meta.json", meta, staged, ct);

            // Nothing above this line is published. From here on a failure can leave some files moved and some not.
            MovesBegan = true;

            while (staged.Count > 0)
            {
                await MoveWithRetryAsync(staged[0].Temp, staged[0].Final);
                staged.RemoveAt(0);
            }

            // ORPHANS LAST, and only once every file this run publishes is in place. The output root is
            // committed and CI checks it out, so a dropped, renamed or hidden series keeps serving its old
            // tv/{slug}.json from the last build unless it is deleted here. After the moves because a run
            // that failed to publish must not delete the build that is still serving.
            //
            // Its own try, because MovesBegan is already true here and a throw would reach the caller as "the
            // catalog may be only partly published". It is not: every file is in place, and only the cleanup
            // failed. So the failure is reported as an orphan check that did not happen, like a refused delete.
            try
            {
                (Pruned, NotPruned) = PruneOrphans(shows, publishedBefore);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                Pruned = [];
                NotPruned = [$"tv/ → could not be listed, so no orphan was checked or removed ({ex.GetType().Name})"];
            }
        }
        finally
        {
            // Best effort, one file at a time: a temp that is still held open makes its delete throw, and that must
            // neither replace the exception already in flight nor stop the deletes after it.
            foreach (var (temp, _) in staged) _ = TryDelete(temp);
        }
    }

    private const string TempSuffix = ".writing";
    private const int MoveAttempts = 3;

    /// <summary>
    /// A move is sometimes refused for a moment, not for good: an antivirus scan, a search indexer or a dev server
    /// holds a handle. Three attempts with a pause that grows (100 ms, then 200 ms), so a hold shorter than about
    /// 300 ms is waited out and a longer one surfaces. What is retried is decided by <see cref="MayBeTransient"/>.
    /// </summary>
    /// <remarks>
    /// <b>Measured</b> on Windows 11 (10.0.26300), .NET 10, with <c>File.Move(temp, final, overwrite: true)</c> and a
    /// real handle held by the same process. A held <i>destination</i> throws <see cref="UnauthorizedAccessException"/>
    /// (0x80070005) whatever share mode the holder opened it with, <c>FileShare.ReadWrite | FileShare.Delete</c>
    /// included. A held <i>source</i> throws <see cref="IOException"/> (0x80070020, a sharing violation), unless the
    /// holder shared <c>Delete</c>, in which case the move succeeds. Both are retried. A separate process holding the
    /// handle was not tried, and Linux was not measured: there a rename over an open file is expected to succeed, so
    /// neither case arises.
    /// <see cref="UnauthorizedAccessException"/> is also what Windows throws for causes that will not clear: a
    /// read-only destination, or a directory standing where the file should go (both measured). Its type cannot tell
    /// those from a held handle, so they are retried too and surface after the same 300 ms.
    /// </remarks>
    private async Task MoveWithRetryAsync(string temp, string final)
    {
        for (var attempt = 1; ; attempt++)
        {
            try
            {
                _move(temp, final);
                return;
            }
            catch (Exception ex) when (attempt < MoveAttempts && MayBeTransient(ex))
            {
                await Task.Delay(_retryDelay * attempt);
            }
        }
    }

    /// <summary>
    /// <see cref="UnauthorizedAccessException"/> and <see cref="IOException"/>, except the three <see cref="IOException"/>
    /// subtypes that say the path itself is wrong (<see cref="FileNotFoundException"/>,
    /// <see cref="DirectoryNotFoundException"/>, <see cref="PathTooLongException"/>): waiting cannot fix those, so they
    /// surface at once. Nothing else is retried. Other permanent <see cref="IOException"/>s are not told apart: an
    /// over-long file name, for one, arrives as a plain <see cref="IOException"/> (0x8007007B, measured) and costs the
    /// full pause before it surfaces.
    /// </summary>
    private static bool MayBeTransient(Exception ex) => ex switch
    {
        FileNotFoundException or DirectoryNotFoundException or PathTooLongException => false,
        IOException or UnauthorizedAccessException => true,
        _ => false
    };

    /// <summary>True when the file is gone (deleted, or never there); false when a held handle or a permission refused it.</summary>
    private static bool TryDelete(string path)
    {
        try { File.Delete(path); return true; }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { /* the caller decides: left for the next run */ return false; }
    }

    /// <summary>
    /// Deletes the <c>tv/*.json</c> files no published series claims. Returns their served names, and the names
    /// of the orphans it left alone.
    /// </summary>
    /// <remarks>
    /// <b>The keep set is the published slugs, and that alone is not a safety net.</b> With no slugs the keep set
    /// is empty and every file here is an orphan, so the run that publishes no series at all is refused
    /// separately, below -- and so is the run whose series count collapsed to under half of what the last
    /// build published, which the empty check cannot see because a truncated tab arrives with a few rows
    /// rather than none. What keying to the slugs does buy is independence from "files this run wrote": the two
    /// sets are the same today and stop being the same the moment anything else writes into tv/.
    /// <para>Only <c>*.json</c> directly under <c>tv/</c>. Not recursive, so nothing outside the one folder
    /// this writer owns can be reached, and a non-JSON file there is left alone.</para>
    /// <para><b>Case.</b> The keep set ignores case because CI runs on Linux, where <c>Fringe.json</c> and
    /// <c>fringe.json</c> are two files, while on the owner's Windows they are one: an ignore-case set can miss
    /// an orphan whose case drifted, and can never delete the file this run just published. Slug case is already
    /// unified by <c>Slug.From</c>, through <c>TitleNormalizer.Normalize</c>'s <c>char.ToLowerInvariant</c>, so
    /// the miss needs a build older than that. NOT by <see cref="EnsureSlugsAreUsable"/>, which this paragraph
    /// used to cite: that method REJECTS two slugs differing only in case and leaves each slug's own case
    /// alone, so a reader following the old pointer found no lowercasing there and could not tell whether the
    /// conclusion held. It does hold; only the citation was wrong.</para>
    /// <para>Best effort per file, like <see cref="TryDelete"/>: a held handle leaves the orphan for the next
    /// run rather than failing a build whose catalog is already published and sound - and says so in the
    /// returned <c>NotPruned</c>, so the run reports the orphan it could not remove.</para>
    /// <para>A fixture run reaches this too, but <c>EnrichOptions</c> points <c>--fixtures</c> at <c>dev-data</c>
    /// unless <c>--out</c> says otherwise, so a synthetic catalog cannot prune the real folder by default.</para>
    /// </remarks>
    private (List<string> Pruned, List<string> Left) PruneOrphans(IReadOnlyList<ShowRecord> shows, int publishedBefore)
    {
        var files = Directory.EnumerateFiles(Path.Combine(outputRoot, "tv"), "*.json").ToList();

        // A run that publishes NO series at all is the shape a renamed, moved or unshared Shows tab makes, and
        // nothing upstream stops it: EnrichRun refuses a Movies tab with no rows (RequireAFilmLibrary) and has no
        // equivalent for shows, because a library with no television is legitimate and a film library with no
        // films is not. Deleting here would take every series file the last build published, so this run deletes
        // nothing and reports what it left. Zero and not a percentage, for RequireAFilmLibrary's reason: the
        // zero case is the catastrophic one and is free.
        if (shows.Count == 0) return ([], [.. files.Select(f => "tv/" + Path.GetFileName(f))]);

        // AND A COLLAPSE SHORT OF ZERO, which the check above cannot see: a Shows tab that drops from 124 rows
        // to 1 leaves a keep set of one and prunes 123 files. This IS the percentage the paragraph above
        // declined to use, and it is here because zero turned out not to be the only catastrophic shape -- a tab
        // that exported partly, or was read while it was being written, arrives with a few rows and not with
        // none. Fewer than half of what the last build published is the line: a personal library does not lose
        // half its television between two runs, while every truncation shape lands far below it.
        //
        // IT DOES NOT CLEAR ITSELF, and that is deliberate. The files it declines to delete are the same files
        // the next run counts, so a library that really did halve stays refused until the owner deletes them
        // himself -- which the report supports, because every kept file is named with the reason beside it. A
        // guard that stood down on the second run would not be a guard at all: the truncated tab's next export
        // would prune exactly what the first one was stopped from pruning.
        if (shows.Count * 2 < publishedBefore)
            return ([], [.. files.Select(f =>
                $"tv/{Path.GetFileName(f)} → kept: {shows.Count} series published where the last build had " +
                $"{publishedBefore}, so no orphan was removed")]);

        var keep = shows.Select(s => s.Slug + ".json").ToHashSet(StringComparer.OrdinalIgnoreCase);
        var pruned = new List<string>();
        var left = new List<string>();

        foreach (var path in files)
        {
            var name = Path.GetFileName(path);
            if (keep.Contains(name)) continue;
            (TryDelete(path) ? pruned : left).Add("tv/" + name);
        }

        return (pruned, left);
    }

    private static void EnsureSlugsAreUsable(IReadOnlyList<ShowRecord> shows)
    {
        // Case-insensitive: "Alias" and "alias" are one file on Windows and macOS.
        var seen = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        foreach (var show in shows)
        {
            var slug = show.Slug;
            if (string.IsNullOrWhiteSpace(slug) || slug != slug.Trim() || slug is "." or ".."
                || slug.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0 || slug.IndexOfAny(['/', '\\']) >= 0)
                throw new InvalidDataException(
                    $"The series '{show.T}' has the slug '{slug}', which cannot name a file under data/tv. Nothing was written.");

            if (!seen.TryAdd(slug, show.T))
                throw new InvalidDataException(
                    $"The series '{seen[slug]}' and '{show.T}' both have the slug '{slug}', so one would replace the other's " +
                    "data/tv file. Nothing was written.");
        }
    }

    private async Task StageAsync<T>(
        string relativePath, T payload, List<(string Temp, string Final)> staged, CancellationToken ct)
    {
        var final = Path.Combine(outputRoot, relativePath);
        var temp = final + TempSuffix;
        staged.Add((temp, final)); // before the write, so a failure part-way still cleans it up

        await using var stream = new FileStream(temp, FileMode.Create, FileAccess.Write, FileShare.None);
        await JsonSerializer.SerializeAsync(stream, payload, Options, ct);
    }
}
