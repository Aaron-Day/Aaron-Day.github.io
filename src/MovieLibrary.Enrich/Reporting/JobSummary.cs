using System.Globalization;
using System.Text;

namespace MovieLibrary.Enrich.Reporting;

/// <summary>
/// The Actions job summary: the one page of this tool the owner reads. A healthy run is quiet. Anything that went wrong
/// without stopping the run is on it, and the budget banner is what the deploy gate in <c>.github/workflows/main.yml</c>
/// has to be able to see.
/// </summary>
/// <remarks>
/// The page and the job log carry the same report but not the same text: the page is a fixed-size thing to skim, so its
/// review queue is capped per section, while the log is scrollable and searchable and gets every line. They used to be
/// the same string, so the lines the page dropped existed nowhere at all - not in <c>meta.json</c> (published empty by
/// the owner's decision), not in the log, not in a file.
/// </remarks>
public static class JobSummary
{
    /// <summary>
    /// How many lines of each review section the summary page prints. Per section, never across them: one flat cap over
    /// a films-before-series list meant a long film section printed no series lines at all, on the very run that creates
    /// them. The step summary's own ceiling is 1 MiB, so three sections of this are nothing.
    /// </summary>
    internal const int MaxReviewLinesPerSection = 150;

    private static string N(int value) => value.ToString("N0", CultureInfo.InvariantCulture);

    /// <summary>One run's report, in both of the forms it is emitted in.</summary>
    /// <remarks>
    /// Two strings of the same type, so they are named rather than positional: handing the capped page to the console
    /// is exactly the hole this type exists to close, and it would compile.
    /// </remarks>
    public sealed record SummaryText
    {
        /// <summary>Everything, for stdout: the Actions log holds it in full.</summary>
        public required string Console { get; init; }

        /// <summary>The page, with each review section capped at <see cref="MaxReviewLinesPerSection"/>.</summary>
        public required string StepSummary { get; init; }

        /// <summary>Both forms through the caller's redaction, so neither can carry the token.</summary>
        public SummaryText Redacted(Func<string, string> redact)
            => new() { Console = redact(Console), StepSummary = redact(StepSummary) };
    }

    public static SummaryText Build(JobReport r)
        => new() { Console = Build(r, capped: false), StepSummary = Build(r, capped: true) };

    private static string Build(JobReport r, bool capped)
    {
        var sb = new StringBuilder();
        sb.AppendLine("## Enrichment run").AppendLine();

        if (r.StoppedOnBudget)
            sb.AppendLine("> **INCOMPLETE: the request budget was reached. Do not deploy this catalog.** It was written " +
                          "for local preview only. Series whose seasons were not fetched show their episodes at season 0, " +
                          "and films not yet looked up carry Sheet data alone. The next run picks up where this one stopped. " +
                          "Raise `max-requests` on a manual dispatch (0 = unlimited) to get through the library faster.")
              .AppendLine();

        if (r.Fixtures)
            sb.AppendLine("> **Fixture run.** Every film and series here is synthetic, built from the Sheet alone. " +
                          "It is for building the site locally and is never deployed.")
              .AppendLine();

        if (r.CacheSaveError is not null)
            sb.AppendLine($"> **The TMDB cache was not saved.** {r.CacheSaveError} The catalog itself was published " +
                          "and is sound, so it is not withheld. Check the runner's disk and permissions: the next run " +
                          "pays for those responses again, and under the default budget it stops early and produces an " +
                          "incomplete catalog, which is never deployed.")
              .AppendLine();

        sb.AppendLine($"- Films: **{N(r.Films)}**");

        // The one line that says whether MATCHING went well, which neither the request count nor the review queue can
        // say: a run can spend its whole budget, queue nothing for review, and still have guessed badly. Same bands,
        // same threshold and same words as the badges on the site, so the page and the site cannot disagree.
        sb.AppendLine($"  - Match confidence: **{N(r.Bands.Confident)}** confident, **{N(r.Bands.Uncertain)}** need " +
                      $"review, **{N(r.Bands.Unmatched)}** not matched");
        sb.AppendLine($"- Series: **{N(r.Series)}** ({N(r.TotalEpisodes)} episodes listed, {N(r.OwnedEpisodes)} owned)");
        sb.AppendLine(r.Fixtures
            ? $"- TMDB requests: **{N(r.RequestsUsed)}** (fixture run, none made)"
            : $"- TMDB requests: **{N(r.RequestsUsed)}**" + (r.MaxRequests > 0 ? $" of {N(r.MaxRequests)}" : " (unlimited)"));

        if (r.FilmsWithEmptyCast > 0 || r.CastMembersSkipped > 0 || r.CertificationsSkipped > 0)
        {
            sb.AppendLine().AppendLine("### Check these").AppendLine();
            if (r.FilmsWithEmptyCast > 0)
                sb.AppendLine($"- Films with no cast: **{N(r.FilmsWithEmptyCast)}** of {N(r.MatchedFilms)} matched. " +
                              "A few can be real. If this is most of the library, TMDB probably changed its credits " +
                              "response, and the empty casts would be kept for months.");
            if (r.CastMembersSkipped > 0)
                sb.AppendLine($"- Cast members skipped as unreadable: **{N(r.CastMembersSkipped)}**. One odd entry is " +
                              "skipped so it cannot stop a run; a large number means TMDB changed the shape of a cast entry.");
            if (r.CertificationsSkipped > 0)
                sb.AppendLine($"- Content ratings skipped as unreadable: **{N(r.CertificationsSkipped)}**. One odd block " +
                              "leaves its title as not checked yet so it cannot stop a run; a large number means TMDB changed " +
                              "the shape of the rating block, and the ratings backfill will keep counting those titles as remaining.");
        }

        AppendReview(sb, r.Review, capped);
        AppendHidden(sb, r.Hidden, capped);
        AppendRemoved(sb, r.Removed, capped);
        AppendStale(sb, r.Stale, capped);

        return sb.ToString();
    }

    /// <summary>
    /// The review queue, as three labeled sections under one heading. Each carries its own count and its own
    /// truncation notice, so a truncated section can only ever hide its own tail.
    /// </summary>
    private static void AppendReview(StringBuilder sb, ReviewQueue queue, bool capped)
    {
        if (queue.Count == 0) return;

        sb.AppendLine().AppendLine($"### Needs review ({N(queue.Count)})").AppendLine();
        sb.AppendLine("Paste the correct TMDB id into `record-store.json` to fix one permanently.").AppendLine();

        if (capped)
            sb.AppendLine($"Each section below shows at most {N(MaxReviewLinesPerSection)} lines. **The complete list " +
                          "is in this job's log**, which is scrollable and searchable; it is nowhere else, so read it " +
                          "there before the run ages out.")
              .AppendLine();

        // Order matters and is the owner's: his own failed corrections, then films, then series. It is only the
        // ORDER here - the groups themselves are named, so they cannot be exchanged by accident.
        Section(sb, "Record store", queue.OverrideNotes, capped);
        Section(sb, "Films", queue.Films, capped);
        Section(sb, "Series", queue.Series, capped);
    }

    /// <summary>
    /// What the record store hid, under its own heading. Capped like a review section and for the same reason;
    /// <see cref="Section"/> is reused so the cap, the count and the truncation notice cannot drift from it.
    /// The count appears on the heading and again on the section line, as it does under "Needs review".
    /// </summary>
    private static void AppendHidden(StringBuilder sb, IReadOnlyList<string> hidden, bool capped)
    {
        if (hidden.Count == 0) return;

        sb.AppendLine().AppendLine($"### Hidden ({N(hidden.Count)})").AppendLine();
        sb.AppendLine("These were left out of the catalog on purpose. Clear `hidden` in `record-store.json` to " +
                      "publish one again; its TMDB match is still cached, so un-hiding costs no request.")
          .AppendLine();

        Section(sb, "Records", hidden, capped);
    }

    /// <summary>
    /// Series files this run DELETED. Its own heading and not a section under Hidden, because a run that hid
    /// nothing and merely lost a row from the Shows tab would otherwise print a "Hidden" heading over files
    /// nothing hid - which is the same mislabel as counting them as records, one level up.
    /// </summary>
    private static void AppendRemoved(StringBuilder sb, IReadOnlyList<string> removed, bool capped)
    {
        if (removed.Count == 0) return;

        sb.AppendLine().AppendLine($"### Series files removed ({N(removed.Count)})").AppendLine();
        sb.AppendLine("These series files were deleted because no published series claims them any more. Hiding " +
                      "a series does this, because a hidden series is not among the ones published and so no " +
                      "published slug keeps its file; renaming or removing one on the Shows tab does it the same " +
                      "way. There is no flag to clear for a file.")
          .AppendLine();

        Section(sb, "Files", removed, capped);
    }

    /// <summary>
    /// Orphan series files the run did not remove. Its own section, not part of Hidden: a deleted orphan is the
    /// owner's decision carried out, but one still on disk is a fault, and "clear hidden" is wrong advice for it.
    /// </summary>
    /// <remarks>
    /// The copy names every cause because the WRITER CANNOT TELL THEM APART. <c>PruneOrphans</c> stands down on
    /// <c>shows.Count == 0</c>, and a Shows tab that lost its rows and a library whose every series is hidden
    /// reach it as the same state - the second is this branch's own feature, so "check the tab" alone would be
    /// useless advice that reprinted every run for ever. Distinguishing them would mean passing the hidden count
    /// into <c>WriteAsync</c>; naming both and giving the manual delete as the way out is the cheaper honest
    /// answer, and the only one that ends the section.
    /// </remarks>
    private static void AppendStale(StringBuilder sb, IReadOnlyList<string> stale, bool capped)
    {
        if (stale.Count == 0) return;

        sb.AppendLine().AppendLine($"### Stale series files ({N(stale.Count)})").AppendLine();
        sb.AppendLine("No published series claims these and this run did not remove them, so the site is still " +
                      "serving them - except a line naming the FOLDER rather than a file, which means the folder " +
                      "could not be listed at all, so this run checked for orphans and found nothing out. A run " +
                      "that publishes no series at all leaves every one alone on purpose, " +
                      "rather than emptying the folder - which happens both when the Sheet's 'Shows' tab has lost " +
                      "its rows AND when every series it lists is hidden. Check the tab first; if the library " +
                      "really has no published series, delete these files yourself, because no run will. " +
                      "Otherwise one file was in use or read-only: a lock clears by itself and the next run " +
                      "retries it, a read-only file does not.")
          .AppendLine();

        Section(sb, "Files", stale, capped);
    }

    /// <summary>One section, printed only when it has lines so a healthy run stays quiet.</summary>
    private static void Section(StringBuilder sb, string label, IReadOnlyList<string> lines, bool capped)
    {
        if (lines.Count == 0) return;

        sb.AppendLine($"**{label} ({N(lines.Count)})**").AppendLine();

        var shown = capped ? Math.Min(lines.Count, MaxReviewLinesPerSection) : lines.Count;
        for (var i = 0; i < shown; i++) sb.AppendLine($"- {lines[i]}");
        if (shown < lines.Count) sb.AppendLine($"- ...and {N(lines.Count - shown)} more, in this job's log");

        sb.AppendLine();
    }

    /// <summary>What a run that ended in a fatal error leaves on the summary page, where the owner will look first.</summary>
    /// <remarks>A failure is a handful of lines, so there is nothing to cap: the page and the log say the same thing.</remarks>
    public static SummaryText BuildFailure(string headline, string advice)
    {
        var text = new StringBuilder()
            .AppendLine("## Enrichment run FAILED").AppendLine()
            .AppendLine(headline).AppendLine()
            .AppendLine(advice)
            .ToString();

        return new SummaryText { Console = text, StepSummary = text };
    }

    /// <summary>
    /// Prints the whole report, and appends the capped page to the Actions step summary when running there; harmless
    /// locally.
    /// </summary>
    public static async Task EmitAsync(SummaryText text, TextWriter console, string? stepSummaryPath, CancellationToken ct)
    {
        console.WriteLine(text.Console);

        if (!string.IsNullOrWhiteSpace(stepSummaryPath))
            await File.AppendAllTextAsync(stepSummaryPath, text.StepSummary, ct);
    }
}
