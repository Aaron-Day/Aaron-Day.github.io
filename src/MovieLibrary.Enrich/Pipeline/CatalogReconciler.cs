using System.Globalization;
using MovieLibrary.Core.Identity;
using MovieLibrary.Core.Matching;
using MovieLibrary.Core.Models;
using MovieLibrary.Core.Text;

namespace MovieLibrary.Enrich.Pipeline;

/// <summary>
/// One resolved film plus the facts about how it was resolved that <see cref="MovieRecord"/> does not carry: the sheet
/// row it came from, its identity key, and the title TMDB gave the film it matched. The cross-row rules in
/// <see cref="CatalogReconciler"/> need all of these and the published record needs none of them.
/// </summary>
/// <param name="Record">The record as the row-by-row pass built it.</param>
/// <param name="Row">The sheet row. Its title, runtime and directors head every review line.</param>
/// <param name="SheetTitle">The row's title, folded: what <c>MatchScorer.TitleAgrees</c> compares a TMDB title against.</param>
/// <param name="IdentityKey">Needed to rebuild the <c>u-</c> key if the match is withdrawn.</param>
/// <param name="TmdbTitle">The matched film's title as TMDB gives it; null when unmatched or when its details never loaded.</param>
/// <param name="FromOverride">The owner forced this id from the record store, so no heuristic may withdraw it.</param>
/// <param name="ReviewNote">Why a human should look at this row, without the row prefix; null when no one should.</param>
/// <param name="Position">This record's 1-based place in its store entry; 1 for a row that publishes one record. Needed to rebuild the <c>u-</c> key.</param>
/// <param name="Hidden">
/// The owner marked this record hidden in the record store, so it is dropped before publish. It takes part in
/// every rule above that point: a hidden row's id still speaks in <c>RejectConflictingIds</c>, its purchase
/// info still merges in <c>CollapseDuplicateKeys</c>, and its being hidden is the FIRST key that collapse
/// ranks by, so a tie with any visible member keeps a visible one.
/// </param>
internal sealed record ResolvedFilm(
    MovieRecord Record, SheetRow Row, NormalizedTitle SheetTitle, string IdentityKey,
    string? TmdbTitle, bool FromOverride, string? ReviewNote, int Position = 1, bool Hidden = false)
{
    /// <summary>The note as the review queue shows it: <c>Title (runtime, directors) → note</c>.</summary>
    public string? ReviewLine => ReviewNote is null ? null : Line(Row, ReviewNote);

    public static string Line(SheetRow row, string note) => $"{row.Title} ({row.Runtime}, {row.Directors}) → {note}";
}

/// <summary>
/// The films after the cross-row rules, and every review line those rules wrote, finished and in rule order. The rules'
/// lines are kept apart from the rows' own <see cref="ResolvedFilm.ReviewNote"/>s so the caller can put them FIRST: the
/// job summary shows only the first <c>JobSummary.MaxReviewLinesPerSection</c> lines of a section, the real film queue is
/// already past that, and lines appended at the end would be the ones cut, which would make a collapse silent.
/// <para><see cref="Films"/> is what publishes; <see cref="Hidden"/> is what did not, because the owner hid it.
/// A hidden row reached every rule that compares rows and none that only notes.</para>
/// </summary>
internal sealed record Reconciliation(
    IReadOnlyList<ResolvedFilm> Films, IReadOnlyList<string> Notes, IReadOnlyList<ResolvedFilm> Hidden);

/// <summary>
/// The rules that need the whole run resolved before they can apply: they compare one row against another, which
/// the row-by-row pass cannot do. A pure post-pass over <see cref="ResolvedFilm"/>s with NO network access, by
/// construction: it holds no client and no budget, because the TMDB request budget is the owner's and a post-pass
/// that spent from it would be a defect.
/// </summary>
/// <remarks>
/// <para>The order is load-bearing, each rule reading the previous one's output. <b>1.</b> A row that took another
/// film's id is rejected, which changes its key. <b>2.</b> Rows that still share a key (decided on the final ids) collapse
/// into one. <b>3.</b> What is left is checked for one film listed twice at different runtimes, which only notes.</para>
/// </remarks>
internal static class CatalogReconciler
{
    /// <summary>
    /// Joins the distinct <c>Own</c> values of a collapsed group. A SEMICOLON and not " / ", and the reason is
    /// measured rather than stylistic: Apple's own bundle names contain " / ". The owner's library holds
    /// <c>"Blade Runner / Blade Runner: The Final Cut. Colección 2 películas"</c> as ONE purchase
    /// (<c>RealCollision.BladeRunnerOwn</c>), so joining that row's value to its sibling's with " / " produced
    /// three slash-separated segments standing for two bundles, and a reader -- this one -- took them for one
    /// bundle name. <c>DuplicateKeyCollapseTests</c> pins both halves: that no purchase name the owner actually
    /// has contains this separator, and that one of them DOES contain the old one, so going back fails a test
    /// rather than quietly re-creating the ambiguity.
    /// <para>
    /// The joined value is FOR READING AND NOTHING ELSE. Nothing splits it today and nothing should: a bundle
    /// name is free text from a spreadsheet and no printable separator is safe forever. Which rows merged is
    /// recorded by the collapse note, which names every dropped title -- that is the machine-readable record,
    /// and this string is the human one.
    /// </para>
    /// </summary>
    internal const string OwnSeparator = "; ";

    public static Reconciliation Reconcile(IReadOnlyList<ResolvedFilm> films)
    {
        var notes = new List<string>();
        var result = RejectConflictingIds(films, notes);
        result = CollapseDuplicateKeys(result, notes);

        // DROPPED HERE: after the rules that compare rows, before the rule that only notes. A hidden row has
        // to reach the two rules above it - it owns an id and a purchase string that the visible rows' outcome
        // depends on - and must NOT reach the one below, which exists to tell the owner that one film looks
        // listed twice. A note about a record that is not published is a line he cannot act on.
        var hidden = result.Where(f => f.Hidden).ToList();
        result = [.. result.Where(f => !f.Hidden)];

        NoteProbableDuplicates(result, notes);
        return new Reconciliation(result, notes, hidden);
    }

    private static string Runtimes(IEnumerable<ResolvedFilm> films)
        => string.Join(", ", films.Select(f => f.Record.Rt).Distinct().Order()
            .Select(rt => rt.ToString(CultureInfo.InvariantCulture)));

    private static string Quoted(IEnumerable<string> titles) => string.Join(", ", titles.Select(t => $"\"{t}\""));

    // ---- Rule 1: a row that took another film's id --------------------------------------------------------

    /// <summary>
    /// Groups the films by non-zero TMDB id. In a group of more than one, a row SPEAKS for the id when its sheet title
    /// agrees with the film's TMDB title (<see cref="MatchScorer.TitleAgrees"/>) or the record store forced it. A row
    /// that does not speak for it is rebuilt as unmatched, but only when some other row does. When no row speaks for the
    /// id nothing in the evidence picks a winner, so nothing is rejected and the group gets one note. When every row
    /// speaks for it the group says nothing: the owner owns two cuts of a film, which is correct.
    /// </summary>
    /// <remarks>
    /// <para>A record store entry is the owner saying "this film is TMDB id X", so it is authoritative twice over. It is
    /// never rejected itself: a forced id exists precisely where the TMDB title cannot fold to the sheet's (<c>Seven</c>
    /// against <c>Se7en</c>), so a forced row would otherwise be the first to go and the owner could never correct a row.
    /// And it speaks for the id even when its own title disagrees, so a row the store did not force that took the same id
    /// and does not agree on title is rejected because the id is spoken for, even if no other row agrees. Only the forced
    /// row is exempt; its group is judged like any other.</para>
    /// <para><b>Accepted casualty.</b> A legitimate second cut is rejected when it shares an id with a store-forced row and
    /// its own title does not fold to TMDB's: a store entry for <c>Superman: The Movie</c> beside a
    /// <c>Superman: The Movie (Special Edition)</c> row that matched the same id on runtime and director alone. The rule
    /// cannot tell that from a wrong match, because the title is the only discriminator it has. The rejection note says a
    /// record store entry holds the id, and the cure is a store entry for the second cut as well: then both speak for it.</para>
    /// <para><b>Confidence is ignored.</b> The rule reads titles, never <c>Mc</c>, so a row accepted at 0.80 on runtime,
    /// director and year with no title agreement would be rejected beside an agreeing sibling. All three rejections on today's
    /// catalog were 0.70 (runtime and director alone), so nothing accepted is lost now; a row that was, would be named in
    /// its rejection note.</para>
    /// <para>The all-agree group is deliberately silent, and so is a store-forced row whose own title disagrees. Every legitimate
    /// two-cut pair is the first, and the second is the owner's own decision: a note for either is a permanent line the owner
    /// can do nothing about, in a review section the job summary caps.</para>
    /// </remarks>
    public static IReadOnlyList<ResolvedFilm> RejectConflictingIds(IReadOnlyList<ResolvedFilm> films, List<string> notes)
    {
        var result = films.ToArray();
        var groups = Enumerable.Range(0, films.Count)
            .Where(i => films[i].Record.I > 0)
            .GroupBy(i => films[i].Record.I)
            .Where(g => g.Count() > 1)
            .OrderBy(g => g.Key);

        foreach (var group in groups)
        {
            var id = group.Key;
            var members = group.ToList();
            var runtimes = Runtimes(members.Select(i => films[i]));

            // Every row in the group holds the same film, so one row's copy of its title stands for all of them: a
            // budget-stopped run can leave a row whose payload never loaded.
            var tmdbTitle = members.Select(i => films[i].TmdbTitle).Where(t => !string.IsNullOrWhiteSpace(t))
                .Order(StringComparer.Ordinal).FirstOrDefault();
            if (tmdbTitle is null)
            {
                notes.Add($"TMDB id {id} → {members.Count} rows share this id, but its title is unavailable " +
                          $"so they could not be checked ({runtimes} min)");
                continue;
            }

            var label = $"{tmdbTitle} ({id})";
            var share = $"{members.Count} rows share this TMDB id";
            var titleAgrees = members.Where(i => MatchScorer.TitleAgrees(tmdbTitle, films[i].SheetTitle)).ToHashSet();
            var speaks = members.Where(i => titleAgrees.Contains(i) || films[i].FromOverride).ToList();
            var rejected = members.Except(speaks).ToList();

            if (speaks.Count == 0)
            {
                notes.Add($"{label} → {share} and none agrees on its title ({runtimes} min); " +
                          "nothing says which is right, so none rejected");
            }
            else if (rejected.Count > 0)
            {
                // The row's own note (Flagged at 0.70, id 9615) is not carried over: it has become false. This one
                // replaces it, and like every line this class writes it goes in Notes, not on the row (see Reconciliation).
                var reason = titleAgrees.Count > 0
                    ? "its title does not match that film and another row's does"
                    : "a record store entry holds this id and this row's title does not match that film";

                foreach (var i in rejected) result[i] = Unmatched(films[i]);

                // Ordered by the line itself, so the notes do not depend on the order the rows arrive in.
                notes.AddRange(rejected
                    .Select(i => ResolvedFilm.Line(films[i].Row,
                        $"rejected TMDB id {id} (\"{tmdbTitle}\"): {reason}, so it is now unmatched"))
                    .Order(StringComparer.Ordinal));
            }
        }

        return result;
    }

    /// <summary>
    /// The row as it would have been had it never matched: <c>BuildRecordAsync</c>'s path for a null id. Everything
    /// TMDB supplied is cleared, and everything the sheet supplied (<c>T</c>, <c>Rt</c>, <c>Ag</c>, <c>Dir</c>, <c>Own</c>) stays.
    /// The year falls back to the one the sheet title hints at, as it does there.
    /// <para>Every field the match supplied is cleared here. This path has leaked such a value before, so a new published
    /// field that a match supplies must be added to this list. <c>Fr</c> and <c>SrtOwn</c> are not on it, deliberately:
    /// both report what the owner typed into the record store, whose entry is bound to the row and not to the film the
    /// row was wrongly matched to, so they stay, as <c>Srt</c> and <c>Ex</c> do.</para>
    /// </summary>
    private static ResolvedFilm Unmatched(ResolvedFilm film) => film with
    {
        Record = film.Record with
        {
            I = 0,
            K = RecordKey.ForFilm(null, film.Record.Rt, film.IdentityKey, film.Position),
            Y = film.SheetTitle.YearHint,
            P = null,
            B = null,
            G = [],
            Vote = 0d,
            Ov = null,
            Tag = null,
            Cast = [],
            Col = null,
            Mc = 0d,
            Cert = null,        // another film's rating, and CertChecked = true would tell the backfill never to look again
            CertChecked = null,
            // Another film's RELEASE DATE, and the Y above has just fallen back to the sheet's hint -- so leaving it
            // would put a date on the film page that does not even agree with the year beside it. MovieRecord.Rel's
            // contract is that Y is its first four characters, and this is one of the two places that keeps it.
            Rel = null,
        },
        TmdbTitle = null,
        ReviewNote = null,
    };

    // ---- Rule 2: rows that still share a key ----------------------------------------------------------------

    /// <summary>
    /// Groups the films by key. A group of more than one becomes ONE film: the row with the longest sheet title (it
    /// names the edition), ties broken ordinally, with <c>Own</c> replaced by the group's distinct non-blank values,
    /// ordered ordinally and joined with <see cref="OwnSeparator"/>. Purchase info is the one thing merged: it is what the
    /// sheet records about how the owner bought each edition, so none of it is lost.
    /// </summary>
    /// <remarks>
    /// Collapsing rather than disambiguating (a <c>-2</c> on the loser) is deliberate: that would make a record's key
    /// depend on whether a sibling exists, so deleting one sheet row would re-key the other and break any saved link
    /// to it. Here every surviving key stays a pure function of its own row. Every choice reads only the rows' own
    /// fields, never their order, so the same sheet always collapses the same way.
    /// <para><b>What is not carried.</b> The survivor keeps its own Apple genre (<c>Ag</c>) and every other field of its row.
    /// A genre on a dropped row that differs is lost: the two real Blade Runner rows are filed under "Action &amp; Adventure"
    /// and "Sci-Fi &amp; Fantasy", and the survivor keeps the second. <c>Ag</c> is deliberately NOT merged like <c>Own</c>,
    /// because it can feed genre filtering and a compound value would corrupt a facet. The collapse note names the genre
    /// that was not carried, so the loss is visible.</para>
    /// </remarks>
    public static IReadOnlyList<ResolvedFilm> CollapseDuplicateKeys(IReadOnlyList<ResolvedFilm> films, List<string> notes)
    {
        var groups = Enumerable.Range(0, films.Count)
            .GroupBy(i => films[i].Record.K, StringComparer.Ordinal)
            .Where(g => g.Count() > 1)
            .OrderBy(g => g.Key, StringComparer.Ordinal)
            .ToList();
        if (groups.Count == 0) return films;

        var result = films.ToArray();
        var dropped = new HashSet<int>();

        foreach (var group in groups)
        {
            var members = group.Select(i => (Index: i, Film: films[i])).ToList();
            var ranked = members
                // HIDDEN LAST, and this is the first key rather than a tie-break: a tie with any visible
                // member must keep a visible one, or hiding the longest-titled row would leave a hole where
                // the record was instead of surfacing the row that currently loses. All hidden is unchanged -
                // the kept row is hidden too and the drop after these rules removes it.
                .OrderBy(m => m.Film.Hidden)
                .ThenByDescending(m => m.Film.Record.T.Length)
                .ThenBy(m => m.Film.Record.T, StringComparer.Ordinal)
                // Everything below is reachable only when the titles are byte-identical, and it exists for one reason: a sort
                // that ties falls back to the order it was given, which is the sheet's order. Each step breaks a tie the
                // one before it leaves, down to what shows in a review line, so the survivor, and everything printed about
                // it, is the same whichever way the rows arrive. DuplicateKeyCollapseTests permutes every one of them.
                .ThenBy(m => m.Film.Record.Ag, StringComparer.Ordinal)
                .ThenBy(m => string.Join("&", m.Film.Record.Dir), StringComparer.Ordinal)
                .ThenByDescending(m => m.Film.Record.Mc)
                .ThenBy(m => m.Film.Row.Runtime, StringComparer.Ordinal)
                .ThenBy(m => m.Film.Row.Directors, StringComparer.Ordinal)
                .ThenBy(m => m.Film.ReviewNote, StringComparer.Ordinal)
                .ToList();

            var kept = ranked[0];
            var own = MergeOwn(members.Select(m => m.Film.Record.Own));
            result[kept.Index] = kept.Film with { Record = kept.Film.Record with { Own = own } };

            var gone = ranked.Skip(1).ToList();
            foreach (var m in gone) dropped.Add(m.Index);

            var lostGenres = gone.Select(m => m.Film.Record.Ag).Where(g => !string.Equals(g, kept.Film.Record.Ag, StringComparison.Ordinal))
                .Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal).ToList();

            notes.Add(ResolvedFilm.Line(kept.Film.Row,
                $"duplicate key {group.Key}: kept \"{kept.Film.Record.T}\", " +
                $"dropped {Quoted(gone.Select(m => m.Film.Record.T).Order(StringComparer.Ordinal))}" +
                (string.Equals(own, kept.Film.Record.Own, StringComparison.Ordinal) ? "" : "; purchase info merged into Own") +
                (lostGenres.Count == 0 ? "" : $"; genre kept as \"{kept.Film.Record.Ag}\" (not carried: {Quoted(lostGenres)})")));
        }

        return [.. result.Where((_, i) => !dropped.Contains(i))];
    }

    private static string? MergeOwn(IEnumerable<string?> owns)
    {
        var distinct = owns
            .Where(o => !string.IsNullOrWhiteSpace(o))
            .Distinct(StringComparer.Ordinal)
            .Order(StringComparer.Ordinal)
            .ToList();

        return distinct.Count == 0 ? null : string.Join(OwnSeparator, distinct);
    }

    // ---- Rule 3: one film listed twice at different runtimes ------------------------------------------------

    /// <summary>
    /// Notes, for each TMDB id, every set of two or more rows whose RAW sheet titles are ordinally equal and whose keys
    /// differ. It changes nothing: both rows publish under their own key, and the owner decides whether he owns one copy
    /// or two. The raw title is the discriminator and the folded one cannot be, because <c>TitleNormalizer</c> strips an
    /// edition suffix, so <c>American Pie 2</c> and <c>American Pie 2 (Unrated)</c> fold to one value while every real
    /// two-cut pair differs in its raw title. It is not widened to a runtime tolerance: that would also merge a genuine
    /// pair of cuts a minute apart, and showing one card for two films the owner owns is the worse failure.
    /// </summary>
    public static void NoteProbableDuplicates(IReadOnlyList<ResolvedFilm> films, List<string> notes)
    {
        foreach (var byId in films.Where(f => f.Record.I > 0).GroupBy(f => f.Record.I).OrderBy(g => g.Key))
        foreach (var same in byId.GroupBy(f => f.Row.Title, StringComparer.Ordinal).OrderBy(g => g.Key, StringComparer.Ordinal))
        {
            var rows = same.ToList();
            if (rows.Select(f => f.Record.K).Distinct(StringComparer.Ordinal).Count() < 2) continue;

            notes.Add($"{same.Key} ({byId.Key}) → same title and id at {Runtimes(rows)} min; probably one film listed twice");
        }
    }
}
