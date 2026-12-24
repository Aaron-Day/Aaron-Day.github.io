namespace MovieLibrary.Core.Models;

public sealed record CastMember(string N, string C, string? P);

/// <summary>
/// Field names are abbreviated deliberately: this record repeats 1,457 times
/// in movies.json and the short names save roughly a fifth of the payload.
/// <para><c>I</c> is the TMDB id and is <c>0</c> for every unmatched film, so it identifies nothing on its own.
/// <c>K</c> is what identifies the record (see <c>RecordKey</c>): the key, the route value and the favorites key.</para>
/// </summary>
/// <param name="Srt">
/// Where this title sorts, when that is not where its display title would put it. <b>Null means "sort by
/// <c>T</c>"</b>, which is the overwhelming majority, so the payload grows only for the titles that need it.
/// The pipeline writes it only when <c>SortTitle.From(T)</c> differs from <c>T</c>, or when the record store
/// overrides it. A consumer sorts on <c>Srt ?? T</c> and never on <c>Srt</c> alone.
/// </param>
/// <param name="Ex">
/// The owner's own extra fields, from the record store, copied key-for-key and value-for-value. <b>Null when
/// there are none.</b> Strings only: anything the UI must reason about numerically earns a typed member here
/// instead. Nothing in this project interprets the contents -- the contract is that a key added by hand
/// survives every build in between with no code change.
/// </param>
/// <param name="Rel">
/// The film's TMDB release date, verbatim and already <c>yyyy-MM-dd</c>. <b>Null when the catalogue holds no
/// release date for the SUBJECT OF THE PAGE</b>, which is three different situations and deliberately one field:
/// no cached TMDB record, a <c>release_date</c> whose first four characters are not a year, and a film whose
/// YEAR IS OVERRIDDEN in the record store.
/// <para>
/// <b>It is written from the same read of <c>release_date</c> that <c>Y</c> is</b> (<c>MoviePipeline</c>,
/// <c>BuildRecordAsync</c>), so <c>Y</c> IS this string's first four characters and the byline's year and the
/// detail page's Released row cannot drift. Sourced anywhere else, that guarantee stops holding silently.
/// </para>
/// <para>
/// <b>AN OVERRIDDEN YEAR PUBLISHES NO DATE -- the owner's decision of 2026-12-22, and it is enforced HERE and
/// not in the markup.</b> The override says TMDB matched the wrong edition, so TMDB's release date is the date
/// of a different artefact and the catalogue holds none for this page's subject; an absent row's claim,
/// "nothing to report about when this was released", is then true. <b>Nothing in this record says where
/// <c>Y</c> came from</b>, so a page cannot tell an overridden year from a derived one and the rule cannot be
/// reconstructed downstream. Comparing <c>Y</c> against this string's first four characters would be a
/// DIFFERENT rule: it would also suppress the row wherever <c>Y</c> legitimately came from the sheet's year
/// hint. Nothing marks that a date was withheld.
/// </para>
/// </param>
/// <param name="Cert">The US certification token as TMDB spells it. Null when none is known.</param>
/// <param name="CertChecked">
/// Whether anything has looked, and it only speaks when <c>Cert</c> is null: true means TMDB carries no
/// certification, null means nothing has looked. <b>It is <c>bool?</c> and its only legal values are null and
/// true.</b> False is never written. <c>CatalogWriter</c> serializes with
/// <c>JsonIgnoreCondition.WhenWritingNull</c>, so a plain <c>bool</c> would put <c>"certChecked":false</c> on
/// all ~1,600 published records -- roughly 32KB downloaded by every visitor to say nothing at all. Records
/// published before this feature carry neither member and so read as never checked, which is correct.
/// </param>
/// <param name="Fr">
/// The franchise the owner typed for this film, from <c>RecordOverride.Franchise</c>. <b>Null when he typed
/// none</b>, which today is every film. TMDB supplies no part of it: <c>Col</c> is TMDB's collection, a
/// different member with a different author.
/// </param>
/// <param name="SrtOwn">
/// Whether the owner TYPED <c>Srt</c>, as against the pipeline deriving it by stripping a leading article.
/// <b>It is <c>bool?</c> and its only legal values are null and true.</b> False is never written, for the
/// payload reason <c>CertChecked</c> gives: of 1,475 films 566 have a typed sort title, and
/// <c>"srtOwn":false</c> on the other 909 would be some 14KB downloaded to say nothing.
/// <para>The film page reports a typed sort title and stays silent about a derived one, because a derived one
/// can be inferred from the wall and a typed one ("Conan 1982") cannot.</para>
/// <para><b>A page does a presence test on this and must never reconstruct the distinction by comparing
/// <c>Srt</c> against <c>T</c>.</b> 725 films publish a sort title and 159 of those are derived, so "Srt
/// differs from T" is a different rule.</para>
/// </param>
public sealed record MovieRecord(
    int I, string K, string T, int? Y, int Rt, string? P, string? B,
    int[] G, string Ag, double Vote, string[] Dir,
    string? Ov, string? Tag, CastMember[] Cast,
    string? Col, string? Own, double Mc,
    string? Srt = null, Dictionary<string, string>? Ex = null,
    string? Cert = null, bool? CertChecked = null, string? Rel = null,
    string? Fr = null, bool? SrtOwn = null);
