using System.Text.Json;
using System.Text.Json.Serialization;

namespace MovieLibrary.Web.Models;

/// <summary>
/// One title's saved state: whether the owner has starred it, his own score, and which of his lists it is in.
/// </summary>
/// <remarks>
/// <para>
/// <b><see cref="Rating"/> is nullable and 0 is a REAL score.</b> TMDB's own scale starts at 0 and the owner
/// chose those units so his number and theirs are comparable, which leaves no value free to mean "unrated".
/// A rating of zero and no rating at all are different claims -- "I watched this and it was nothing" against
/// "I have not said" -- and a sort by his score has to be able to put the second one somewhere else entirely.
/// </para>
/// <para>
/// <b><see cref="Lists"/> holds list IDS and never names.</b> Renaming a list must not rewrite every entry
/// that mentions it, and two lists may not share a name only because nothing stopped them.
/// </para>
/// <para>
/// <b><see cref="TmdbId"/> is the fallback, and it is here because <c>RecordKey</c>'s own remarks demand it:
/// "anything saved per film should store <c>I</c> beside <c>K</c>".</b> A published key is a function of the
/// TMDB id and the sheet's runtime, so it MOVES -- Apple re-encodes a file and the runtime shifts a minute,
/// or the title is edited and the match lands on the same id by a different route. Without the id beside it,
/// every favorite on that title would silently become a favorite of nothing, and nothing on screen would
/// say so. 0 means there is no fallback: an unmatched record, whose key is a content hash, or a board game,
/// which has no TMDB id at all.
/// </para>
/// </remarks>
public sealed record TitlePreference(
    [property: JsonPropertyName("i")] int TmdbId = 0,
    [property: JsonPropertyName("fav")] bool Favorite = false,
    [property: JsonPropertyName("rate")] int? Rating = null,
    [property: JsonPropertyName("lists")] string[]? Lists = null)
{
    /// <summary>The bounds of <see cref="Rating"/>, inclusive, which are TMDB's own.</summary>
    public const int MinRating = 0;

    public const int MaxRating = 10;

    /// <summary>The list ids this title is in, never null, in the order they were saved.</summary>
    [JsonIgnore]
    public IReadOnlyList<string> ListIds => Lists ?? [];

    /// <summary>
    /// Whether this entry says anything at all. An entry that says nothing is DELETED rather than written,
    /// so unstarring the last title leaves no record of it instead of a file full of empty objects.
    /// </summary>
    [JsonIgnore]
    public bool IsEmpty => !Favorite && Rating is null && ListIds.Count == 0;
}

/// <summary>One of the owner's named lists. The <see cref="Id"/> is what entries point at; the name is his.</summary>
/// <remarks>
/// The id is generated once and never derived from the name, because a name derivation would re-key the list
/// the first time he corrected a typo in it -- the same defect <c>RecordKey</c>'s remarks record for slugs,
/// one layer up.
/// </remarks>
public sealed record TitleList(
    [property: JsonPropertyName("id")] string Id,
    [property: JsonPropertyName("name")] string Name);

/// <summary>
/// Everything the owner has saved in this browser: his lists, and one entry per title that has any state.
/// </summary>
/// <remarks>
/// <para>
/// <b>A map per kind and not one.</b> A film is keyed by its published key (<c>RecordKey</c>), a series by its
/// slug and a board game by its handle, and those spaces are not disjoint -- nothing stops a slug reading like a key. One map would make
/// a collision between them silent, and the collision would move a favorite from a film to a series.
/// </para>
/// <para>
/// <b><see cref="Version"/> is written and read.</b> This document lives in a visitor's own browser for
/// years and the app ships from a branch that moves weekly, so a reader that assumed the current shape
/// would throw on a document written by an older build -- and the only recovery a visitor would have is
/// clearing site data, which destroys exactly what this file exists to keep.
/// </para>
/// <para>
/// A plain mutable dictionary, deliberately: this is the document shape, serialized straight to JSON, and
/// the store above it owns every change to it.
/// </para>
/// </remarks>
public sealed class PreferenceDocument
{
    /// <summary>The shape this build writes. Bump it only with a migration beside it.</summary>
    public const int CurrentVersion = 1;

    [JsonPropertyName("v")]
    public int Version { get; set; } = CurrentVersion;

    [JsonPropertyName("lists")]
    public List<TitleList> Lists { get; set; } = [];

    [JsonPropertyName("films")]
    public Dictionary<string, TitlePreference> Films { get; set; } = new(StringComparer.Ordinal);

    [JsonPropertyName("series")]
    public Dictionary<string, TitlePreference> Series { get; set; } = new(StringComparer.Ordinal);

    /// <summary>
    /// One entry per EPISODE that has any state, keyed by <c>EpisodeCode.PreferenceKey</c>.
    /// </summary>
    /// <remarks>
    /// <b><see cref="CurrentVersion"/> DOES NOT MOVE FOR THIS.</b> A document written before this property
    /// existed simply has no <c>episodes</c> member, which deserializes to an empty dictionary: there is
    /// nothing to migrate and nothing a reader can get wrong. Bumping the version would make every document
    /// in the owner's browser read as "written by a newer build" on the way back down a release, which is
    /// the one failure this file's version exists to prevent.
    /// </remarks>
    [JsonPropertyName("episodes")]
    public Dictionary<string, TitlePreference> Episodes { get; set; } = new(StringComparer.Ordinal);

    /// <summary>One entry per board game that has any state, keyed by its <c>Handle</c>.</summary>
    /// <remarks>
    /// <b><see cref="CurrentVersion"/> does not move for this either</b>, for <see cref="Episodes"/>'s reason:
    /// a document written without it reads as holding no games. A build from before this member ignores it,
    /// so an import there brings no games and reports none, and its next write leaves them out.
    /// </remarks>
    [JsonPropertyName("games")]
    public Dictionary<string, TitlePreference> Games { get; set; } = new(StringComparer.Ordinal);

    /// <summary>
    /// Every member of the document this build has no property for, held so that it is written back.
    /// </summary>
    /// <remarks>
    /// A later build can add a map without moving <see cref="CurrentVersion"/>, as two have been. Without this,
    /// the first edit made here would write the document back without it.
    /// </remarks>
    [JsonExtensionData]
    public Dictionary<string, JsonElement>? Unrecognized { get; set; }

    /// <summary>
    /// How many titles the reader last chose to see on a wall, or null if they have never chosen.
    /// </summary>
    /// <remarks>
    /// <b>Null is not the default size, and the difference is load-bearing.</b> Null means "never chose",
    /// which is what lets the address take precedence without ambiguity; a stored 60 means they chose 60.
    /// <para>
    /// ONE value for every wall, not one per wall. A reader who wants to see more at a time wants that
    /// everywhere, and a per-wall member would mean the same choice made three times. "Everywhere" is every
    /// wall in this browser and not every device: an import leaves this member as the receiving browser has
    /// it (see <c>PreferenceStore.ImportAsync</c>).
    /// </para>
    /// <para>
    /// <b>CurrentVersion does NOT move for this.</b> An added member is simply absent from a document
    /// written before it, and absent reads as null, which is exactly the "never chose" state.
    /// </para>
    /// </remarks>
    [JsonPropertyName("size")]
    public int? PageSize { get; set; }

    /// <summary>
    /// The view the reader last chose for the games wall, as its address token, or null if they have never
    /// chosen.
    /// </summary>
    /// <remarks>
    /// <b>Null is not the default view</b>, for <see cref="PageSize"/>'s reason: a reader who chose the
    /// default chose it. Like the size it is a fact about the screen rather than the library, so an import
    /// leaves it as the receiving browser has it, and <see cref="CurrentVersion"/> does not move for it.
    /// <para>
    /// A STRING and not the enum. A token this build does not know then reads as "never chose"; an enum
    /// would fail the whole document to parse, and the reader's lists with it.
    /// </para>
    /// </remarks>
    [JsonPropertyName("view")]
    public string? GamesView { get; set; }
}
