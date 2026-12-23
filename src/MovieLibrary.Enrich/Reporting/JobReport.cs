namespace MovieLibrary.Enrich.Reporting;

/// <summary>
/// Everything the job summary prints, by name. A record rather than a long positional list: most of these are ints, and
/// two exchanged ints would compile and print the wrong number in the one place the owner reads.
/// </summary>
/// <param name="Review">
/// The lines a human has to look at, in their three groups. Grouped rather than flat so the summary can label and cap
/// each group on its own: see <see cref="ReviewQueue"/>.
/// </param>
/// <param name="MatchedFilms">Films TMDB identified (<c>I != 0</c>). The denominator for the empty-cast count.</param>
/// <param name="FilmsWithEmptyCast">Matched films whose record has no cast at all.</param>
/// <param name="CastMembersSkipped">Cast members this run's TMDB responses carried that were skipped as unreadable.</param>
/// <param name="CertificationsSkipped">Titles whose content-rating block was in a shape the parser does not read, so were recorded as not checked yet.</param>
/// <param name="Bands">
/// How far the pipeline trusted each film's match. The same rule the site badges films with, so the two cannot disagree.
/// </param>
/// <param name="CacheSaveError">
/// Why the TMDB cache could not be saved, when a published run could not save it. Null on a healthy run. It is not a
/// reason to withhold the catalog (see <c>EnrichRun.RunAgainstTmdbAsync</c>), so it has to be visible instead.
/// </param>
public sealed record JobReport(
    int Films, int Series, int TotalEpisodes, int OwnedEpisodes,
    int RequestsUsed, int MaxRequests, bool StoppedOnBudget, bool Fixtures,
    ReviewQueue Review,
    int MatchedFilms, int FilmsWithEmptyCast, int CastMembersSkipped, int CertificationsSkipped,
    BandCounts Bands,
    string? CacheSaveError = null)
{
    /// <summary>
    /// One line per record the record store hid (the files the prune deleted are <see cref="Removed"/>). The owner's own
    /// decisions, carried out - NOT review items, which is why they are not a fourth
    /// <see cref="ReviewQueue"/> group: that type's Count is the "Needs review" heading, and a deliberate
    /// hide counted there would read as something that went wrong.
    /// </summary>
    /// <remarks>
    /// <b>Required rather than defaulted</b>, following <see cref="ReviewQueue"/>'s own rule: there are two
    /// construction sites, and a default would let a run that hid fifty records report nothing at all.
    /// <para><b>Not every hidden record reaches this list, and the heading's count is not "records you
    /// hid".</b> MEASURED: a hidden row that shares a published key with a visible one loses
    /// <c>CatalogReconciler</c>'s duplicate-key collapse, which ranks hidden last on purpose so the tie keeps
    /// a visible member - so the row is dropped as a duplicate before the hidden partition ever sees it, and
    /// the run reports it in the collapse note ("duplicate key ...: kept X, dropped Y") rather than here. The
    /// site publishes the right thing either way; only the attribution differs. The key is the TMDB id and the
    /// WHOLE-MINUTE runtime (<c>RecordKey</c>), so the case that does this is hiding one cut of a film whose
    /// other cut shares its id and rounds to the same minute - 1:57:10 and 1:57:40 are both 117. A tie whose
    /// members are ALL hidden lands here once: the kept row reaches this list and its siblings are dropped with
    /// the same collapse note.</para>
    /// </remarks>
    public required IReadOnlyList<string> Hidden { get; init; }

    /// <summary>
    /// The orphan <c>tv/*.json</c> files this run could NOT remove (<c>CatalogWriter.NotPruned</c>). Unlike
    /// <see cref="Hidden"/> this is a fault, not a decision carried out: the site is still serving a show no
    /// published series claims. Required for the same reason as <see cref="Hidden"/>.
    /// </summary>
    public required IReadOnlyList<string> Stale { get; init; }

    /// <summary>
    /// The orphan <c>tv/*.json</c> files this run DELETED (<c>CatalogWriter.Pruned</c>), one line each. Not
    /// records and not <see cref="Hidden"/> lines: a Sheet rename or a removed series deletes a file without
    /// anyone hiding anything, so counting these as hidden records would be wrong. They print under their OWN
    /// <c>### Series files removed</c> heading and never under Hidden, which would be the same mislabel one
    /// level up: a run that hid nothing would head a list of deleted files with the word Hidden. Required for
    /// the same reason as <see cref="Hidden"/>.
    /// </summary>
    public required IReadOnlyList<string> Removed { get; init; }
}
