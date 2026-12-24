using System.Text.Json.Serialization;

namespace MovieLibrary.Core.Store;

/// <summary>The three titles one record can have. Raw lives on the sheet; these two override what the site shows.</summary>
/// <param name="Display">What the card and the detail page show, replacing <c>MovieRecord.T</c>.</param>
/// <param name="Sort">Where the title sorts, replacing what <see cref="Text.SortTitle"/> would derive.</param>
public sealed record TitleSet(string? Display = null, string? Sort = null);

/// <summary>
/// The sheet row's fields as they were when the entry was written. NEVER consumed for matching -- the
/// identity key does that. It exists so a human can read the file, and so a note can name the row in words
/// rather than as a hash.
/// </summary>
public sealed record SheetEcho(string Title = "", string Runtime = "", string Directors = "");

/// <summary>
/// One published record's corrections. Every member is optional, and an omitted member means "the pipeline
/// decides" -- which is what keeps the store sparse: about 1,456 films are expected to need no entry at all.
/// </summary>
/// <remarks>
/// <para><b>TMDB-derived fields are deliberately absent</b> (poster, backdrop, genres, vote, overview,
/// tagline, cast, collection). If one of those is wrong then the MATCH is wrong, and the fix is
/// <see cref="TmdbId"/>. Two ways to express one correction is two ways for them to disagree, and a store
/// holding a hand-typed overview is a store that goes stale against TMDB with nothing to notice.</para>
/// <para><see cref="Extra"/> is <c>string</c> to <c>string</c> on purpose. Anything the UI must reason about
/// numerically earns a typed field of its own; a map of strings round-trips through a trimmed WebAssembly
/// serializer with no reflection hazard, and the UI cannot sort or filter on a type it does not know exists.</para>
/// </remarks>
/// <param name="TmdbId">The id the owner asserts. Mutually exclusive with <see cref="Candidates"/>.</param>
/// <param name="Candidates">
/// Ids the owner saw and did NOT choose between. The record stays unmatched and badged, and the editor offers
/// the same shortlist next time. This is how ambiguity is surfaced instead of guessed.
/// </param>
/// <param name="Runtime">Minutes. Required on every record of an entry that holds more than one.</param>
/// <param name="PublishedKey">
/// The key the PREVIOUS build published for this record, as the editor read it out of <c>movies.json</c> when
/// it bound this record and saved. Written by the editor, never by the build, and never computed forwards: it
/// is evidence of what happened, which is exactly what the key the editor derives from the store is not.
/// <para><b>Why a derived key is not enough.</b> A matched record publishes <c>{id}-{minutes}</c>, which holds
/// no part of its sheet row, so a key computed from what the store says NOW moves the instant a correction
/// asserts an id -- and two rows that legitimately share an id at different runtimes (two cuts of one film,
/// which <c>CatalogReconciler.RejectConflictingIds</c> keeps apart on purpose) can be made to compute each
/// other's key by correcting a runtime. The binding then takes the stranger.</para>
/// <para><b>Null means "not recorded yet", not "no key".</b> A version 1 file predates this member and a
/// hand-written entry may omit it, so the binding keeps its derived-key pass as well. The stored key matches
/// in the window before the next build runs; the derived key matches after it, when store and published output
/// finally agree. Dropping either one re-opens the hole.</para>
/// </param>
/// <param name="Franchise">
/// The franchise this film belongs to, meant for the wall's default order and the line under its title.
/// <para><b>OWNER-AUTHORED, AND THAT IS WHY IT IS NOT AN OVERRIDE.</b> It replaces no value anything else
/// supplied. TMDB has no franchise field -- it has <c>belongs_to_collection</c>, which was considered and
/// declined as the source, because a collection is TMDB's grouping and this is the owner's. So there is
/// nothing to override: set means set and absent means absent. An editor should therefore offer it as a plain
/// field and not as a checkbox-input-sentence triple, whose sentence names the value being overridden and
/// would have nothing true to say.</para>
/// <para>It is typed by hand, so whatever reads it must count a trimmed-empty value as absent.</para>
/// <para>Films only. A series publishes no franchise, so the reader refuses one on a series record.</para>
/// </param>
/// <param name="Hidden">
/// Leave this record out of the published catalog entirely. The record still matches, still reconciles and
/// still collapses duplicate keys; it is dropped at publish, so hiding the longest-titled row of a tie
/// surfaces the row that currently loses rather than leaving a hole where the record was. The TMDB match
/// stays in the cache, so un-hiding costs no request, and the owner's ratings, favourites and list
/// memberships are keyed by record key and are not touched, so un-hiding restores every one.
/// <para><b>Not nullable, unlike every other member here, and that is deliberate.</b> The others are
/// nullable because omitting one means "the pipeline decides" - there is no sensible default for a TMDB id.
/// Absent here means NOT hidden, which is a real default and the only one under which a version 1 or 2 file
/// keeps meaning what it meant. So <c>false</c>, and no hand migration.</para>
/// </param>
public sealed record RecordOverride(
    int? TmdbId = null,
    int[]? Candidates = null,
    int? Runtime = null,
    TitleSet? Titles = null,
    int? Year = null,
    string? Directors = null,
    string? AppleGenre = null,
    string? PurchaseInfo = null,
    string? PublishedKey = null,
    string? Franchise = null,
    Dictionary<string, string>? Extra = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] bool Hidden = false);

/// <summary>One sheet row on the Movies tab, and the one or more records it should publish.</summary>
public sealed record FilmEntry
{
    /// <summary>The row's <c>IdentityKey.ForFilm</c> output: 40 lower-case hex characters. The binding key.</summary>
    public required string IdentityKey { get; init; }

    public SheetEcho Sheet { get; init; } = new();

    /// <summary>The owner's own words. Echoed into the job summary, never parsed.</summary>
    public string? Note { get; init; }

    /// <summary>One or more. More than one expands the row (Halloweentown is four films in one Apple entry).</summary>
    public required IReadOnlyList<RecordOverride> Records { get; init; }
}

/// <summary>
/// What TMDB said about an episode when an overwrite was written over it. Evidence, never consumed for
/// matching.
/// </summary>
/// <remarks>
/// <b>This is what keeps the overwrite honest.</b> The store holds no hand-typed TMDB fields for a FILM, on
/// the stated grounds that a wrong TMDB field means a wrong match and the fix is the id. The owner asked on
/// 2026-12-01 for episode overwrites anyway, with that rule put to him. The cost of a hand-typed value is
/// that it goes stale against TMDB with nothing to notice -- so the value it replaced is recorded here, and
/// <c>TvPipeline</c> compares it with what TMDB returns and writes a review line when the two differ. The
/// alarm is the whole reason this record exists; an overwrite with no evidence is rejected by the reader.
/// </remarks>
/// <param name="GaveNothing">
/// The fields TMDB gave NO value for when the overwrite was written, by name: any of <c>title</c>,
/// <c>air</c>, <c>runtime</c> and <c>overview</c>, and the reader refuses a name that is none of those.
/// Overwriting a field TMDB carries nothing for is the commonest reason to write an overwrite at all, and
/// until this member there was no evidence such an overwrite could record: the block came out empty and the
/// reader refused the save, naming a block the owner never typed. A listing here IS the evidence -- it says
/// TMDB was asked and answered with nothing -- and <c>TvPipeline</c> raises its review line when TMDB later
/// fills that field in, which is the drift this member exists to make visible.
/// <para><b>AN EMPTY STRING IS NOT THIS MARKER AND MUST NOT BECOME ONE.</b> A value field holding <c>""</c>
/// reads as something TMDB said and the owner cannot tell one from the other, which is the same reasoning
/// <c>TvPipeline.Overwritten</c> states for its own wording. The four value fields take no sentinel of any kind.</para>
/// <para>An ARRAY, matching <see cref="RecordOverride.Candidates"/>' style rather than introducing a
/// collection type this file does not already use. Four nullable flags were the alternative and were
/// rejected: four more keys in a file the owner maintains by hand, where one list reads as a sentence.</para>
/// </param>
public sealed record EpisodeTmdb(
    string? Title = null, string? Air = null, int? Runtime = null, string? Overview = null,
    string[]? GaveNothing = null)
{
    /// <summary>Whether <see cref="GaveNothing"/> records that TMDB had no value for <paramref name="field"/>.</summary>
    /// <remarks>
    /// ONE SPELLING OF THE MEMBERSHIP TEST, shared by the reader's rules, the pipeline's alarm and the
    /// editor's capture, because three copies of an ordinal comparison against the same four names are three
    /// chances for one to fold case or misspell a name and claim a field is unlisted when it is not. A method
    /// and not a property: a property would be serialized, and this is a question about the member above
    /// rather than a member of its own.
    /// </remarks>
    /// <param name="field">One of <c>title</c>, <c>air</c>, <c>runtime</c> and <c>overview</c>.</param>
    public bool GaveNothingFor(string field)
        => GaveNothing is { } names && names.Contains(field, StringComparer.Ordinal);
}

/// <summary>
/// One episode's correction, keyed by the slot it corrects.
/// </summary>
/// <remarks>
/// <b>THE KEY IS THE SLOT AND THE ROW IS A CLAIM.</b> A TV identity key is per SERIES
/// (<c>IdentityKey.ForSeries</c> hashes the series name alone) while TV sheet rows are per episode, so an
/// episode row has no key of its own. <see cref="Season"/> and <see cref="Episode"/> are TMDB's own numbers
/// and do not renumber; a row NAME can be shared by two rows in one series and changes if an Apple export
/// words it differently, so it is recorded as evidence of which purchase this placement spends and never as
/// the key. The store makes the same split with <c>PublishedKey</c> and <c>SheetEcho</c>.
/// <para>
/// <b><see cref="Row"/> IS LOAD-BEARING.</b> A placement that marks a slot owned without naming the row it
/// consumed leaves the stray row in the bucket AND the slot counted as owned: <c>OwnedEpisodes</c> inflates
/// and one purchase is counted twice. That holds for a bare row, or one that matches nothing. A NUMBERED row
/// aimed at exactly that slot is different: a copy of the row the placement spent is absorbed and counted
/// once, and a different numbered row is bucketed and reported.
/// </para>
/// </remarks>
/// <param name="Row">
/// The sheet row this placement consumes, written as the owner sees it: the whole sheet title
/// ("Season 1, Episode 2: Beta") or just the episode name ("Beta"). They are not interchangeable when a
/// numbered and an unnumbered row share a name: a plain name finds the UNNUMBERED row first and never reaches
/// the numbered one, with no note, so write the whole title to name the numbered row. Null means "owned,
/// with no row to spend" only when <see cref="Owned"/> is true; with <see cref="Owned"/> null as well there is no placement at all.
/// </param>
/// <param name="Owned">
/// True: the owner has this episode. False: he does not, which unclaims the slot AND returns its row to the
/// bucket -- the row is still a purchase of something, and dropping it would lose it. A <see cref="Row"/> given
/// alongside <c>false</c> is NOT READ: the slot is unclaimed and whichever row the passes had put there goes
/// back to the bucket, so naming a row here changes nothing. Null with no <see cref="Row"/> claims nothing: a
/// correction that carries only metadata does not mark its slot owned.
/// </param>
/// <param name="Runtime">
/// Minutes, and POSITIVE: the reader refuses 0 or a negative in the same words it refuses one on a film
/// record. That rule reached this path on 2026-12-22 and not before, so a store written earlier could carry a
/// negative runtime the build published without a word.
/// </param>
/// <param name="Tmdb">Required whenever any of Title, Air, Runtime or Overview is set.</param>
public sealed record EpisodeOverride(
    int Season,
    int Episode,
    string? Row = null,
    bool? Owned = null,
    Dictionary<string, string>? Extra = null,
    string? Title = null,
    string? Air = null,
    int? Runtime = null,
    string? Overview = null,
    EpisodeTmdb? Tmdb = null);

/// <summary>One series on the Shows tab. A series publishes exactly one record, so there is no expansion here.</summary>
public sealed record SeriesEntry
{
    /// <summary>The series' <c>IdentityKey.ForSeries</c> output: 40 lower-case hex characters.</summary>
    public required string IdentityKey { get; init; }

    public SheetEcho Sheet { get; init; } = new();
    public string? Note { get; init; }

    /// <summary>
    /// Only <c>TmdbId</c>, <c>Candidates</c>, <c>Titles</c>, <c>Extra</c> and <c>Hidden</c> are meaningful.
    /// The other members are film-only. <c>ShowRecord</c> has no field an entry could set with them, so the reader
    /// rejects them rather than accepting a value it would silently drop: runtime and year are per-episode, a
    /// series has no directors or purchase info of its own, it publishes no franchise (a blank one counts as
    /// absent), and its Apple genre is read from the series' own Sheet rows. <c>Hidden</c> needs no
    /// exemption to be accepted: the reader names the film-only members it refuses and says nothing about
    /// the rest. An entry whose only content is <see cref="Episodes"/> writes <c>"record": {}</c>, which the
    /// reader accepts because the episode corrections are what the entry overrides.
    /// </summary>
    public required RecordOverride Record { get; init; }

    /// <summary>
    /// This series' episode corrections, keyed by slot. Empty for the great majority of series, and an empty
    /// list is not written: <c>RecordStoreReader.Write</c> omits the key unless there is at least one override,
    /// which is what keeps the file sparse. An absent key reads back as <c>[]</c>.
    /// </summary>
    public IReadOnlyList<EpisodeOverride> Episodes { get; init; } = [];
}

/// <summary>
/// Everything a human has decided about this library that the sheet cannot hold, because an Apple paste
/// overwrites the sheet.
/// </summary>
/// <remarks>
/// <b>Named properties, not a positional record.</b> <see cref="Films"/> and <see cref="Series"/> are the same
/// type, so a positional constructor would let the two be exchanged with nothing at all to notice -- entries
/// would simply bind against the wrong tab. This project has already shipped that defect once, with the two
/// same-typed override maps, which is why <c>ReviewQueue</c> is written the same way.
/// </remarks>
public sealed record RecordStore
{
    /// <summary>What a save writes. A store read at an older version is upgraded to this on load.</summary>
    /// <remarks>
    /// <b>Version 6 added <see cref="RecordOverride.Franchise"/>.</b> Every version 1 to 5 file still reads and is
    /// upgraded on read. The bump is not what keeps an older build from losing a franchise. The reader refuses
    /// unknown members (<c>UnmappedMemberHandling.Disallow</c>) while it deserializes, before it has a version to
    /// check, so an older build stops at any file with a <c>"franchise"</c> line, bump or no bump, with the message
    /// that describes the shape of the file. It never loads that file, so it cannot write it back without the line.
    /// What the bump changes is narrower: a file saved as 6 with no <c>"franchise"</c> line holds nothing the
    /// version 5 build does not know, and that build now refuses it all the same, with the message about the version
    /// range. That is the cost: an older build turns away a file it could otherwise have read.
    /// </remarks>
    public const int CurrentVersion = 6;

    /// <summary>
    /// The oldest version this build still reads. Version 1 has no <see cref="RecordOverride.PublishedKey"/>,
    /// version 2 no <see cref="RecordOverride.Hidden"/>, version 3 no <see cref="SeriesEntry.Episodes"/>,
    /// version 4 no <see cref="EpisodeTmdb.GaveNothing"/> and version 5 no <see cref="RecordOverride.Franchise"/>,
    /// and in every case an omitted member is
    /// indistinguishable from the default the member's own contract already allows - so each upgrade is
    /// nothing but the version number (a version-3 file with no "episodes" array reads as [], and a version-4
    /// file with no "gaveNothing" reads as absent, each the member's own
    /// default), and the reader does it rather than asking anyone to migrate a file by
    /// hand.
    /// </summary>
    public const int OldestReadableVersion = 1;

    /// <summary>A repository with no store, which is the normal state of a fresh clone.</summary>
    public static RecordStore Empty => new() { Version = CurrentVersion, Films = [], Series = [] };

    /// <summary>Not <c>required</c>: a missing version reads as 0, which the reader rejects with the fix spelled out.</summary>
    public int Version { get; init; }

    /// <summary>Not <c>required</c>: a hand-written store may leave a tab out, and that means no entries.</summary>
    public IReadOnlyList<FilmEntry> Films { get; init; } = [];

    public IReadOnlyList<SeriesEntry> Series { get; init; } = [];
}
