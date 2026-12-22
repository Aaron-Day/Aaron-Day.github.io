using MovieLibrary.Core.Models;
using MovieLibrary.Core.Store;

namespace MovieLibrary.Web.Editor.Store;

/// <summary>Why a placement cannot be written, or <see cref="None"/> when it can.</summary>
public enum PlacementRefusal
{
    None,

    /// <summary>The series does not list that season and episode. The pipeline never invents an episode.</summary>
    NoSuchSlot,

    /// <summary>Another correction already holds that slot. The reader allows one correction per slot.</summary>
    SlotAlreadyCorrected,

    /// <summary>Another correction already spends that row. One purchase cannot be two episodes.</summary>
    RowAlreadyPlaced,

    /// <summary>The row is not in the unplaced bucket (season 0), so the build has already placed it.</summary>
    NotAStrayRow,
}

/// <summary>
/// The rules an episode correction must meet, as pure functions: no renderer, no JS interop, no folder grant.
/// </summary>
/// <remarks>
/// Each guard mirrors a rule the record store's reader enforces, so a refusal here is the sentence the owner
/// reads instead of a failed save at <see cref="StoreDraft.ToValidatedJson"/>.
/// </remarks>
public static class EpisodeDraft
{
    /// <summary>
    /// The first reason a stray row cannot be placed into a slot, or <see cref="PlacementRefusal.None"/>.
    /// </summary>
    /// <remarks>
    /// The order is the order of the members of <see cref="PlacementRefusal"/>, so a row that is both spent and
    /// aimed at a claimed slot reports one reason: a screen shows one sentence. Row names compare ordinally
    /// because nothing else in the store folds case, and folding here would refuse a row the reader accepts.
    /// A correction that disowns an episode (<c>Owned: false</c>) never reads its row, so it does not spend
    /// one, which is the reader's own exemption from the one-purchase rule.
    /// </remarks>
    /// <param name="existing">The corrections the series already has.</param>
    public static PlacementRefusal CheckPlacement(
        ShowRecord show, IReadOnlyList<EpisodeOverride> existing, string rowName, int season, int episode)
    {
        var listed = season > 0
            && show.Seasons.Any(s => s.N == season && s.Eps.Any(e => e.E == episode));
        if (!listed)
            return PlacementRefusal.NoSuchSlot;

        if (existing.Any(o => o.Season == season && o.Episode == episode))
            return PlacementRefusal.SlotAlreadyCorrected;

        if (existing.Any(o => o.Owned != false && string.Equals(o.Row, rowName, StringComparison.Ordinal)))
            return PlacementRefusal.RowAlreadyPlaced;

        var stray = show.Seasons.Any(s => s.N == 0
            && s.Eps.Any(e => string.Equals(e.T, rowName, StringComparison.Ordinal)));
        return stray ? PlacementRefusal.None : PlacementRefusal.NotAStrayRow;
    }

    /// <summary>A correction that only places <paramref name="rowName"/> into a slot.</summary>
    public static EpisodeOverride Placement(string rowName, int season, int episode) =>
        new(season, episode, Row: rowName);

    /// <summary>
    /// The correction for one episode with its overwritten fields, and the evidence the staleness alarm needs.
    /// </summary>
    /// <remarks>
    /// <para>
    /// <b>The evidence is captured from <paramref name="asTmdbHasIt"/> and never typed.</b> A null argument
    /// means that field is not overwritten. The reader needs evidence for each overwritten field, refuses an
    /// evidence block with nothing in it, and so <see cref="EpisodeOverride.Tmdb"/> is null when nothing is
    /// overwritten.
    /// </para>
    /// <para>
    /// <b>The rule is per field and keys off whether THAT FIELD'S VALUE CHANGED, not whether the call set it.</b>
    /// The screen submits the whole form on every save, so a field the owner did not touch arrives again with
    /// the same text. Recapturing it would re-point its baseline at what TMDB says today; the pipeline then
    /// compares two equal values and never reports the drift the owner has not seen, so editing one field
    /// would erase the warning for every other. A field whose value is unchanged and already has evidence
    /// keeps that evidence. A field that is new or changed is captured fresh, since the owner has just decided
    /// against what TMDB says now.
    /// </para>
    /// <para>
    /// <see cref="EpisodeOverride.Extra"/> has no evidence slot, since TMDB has no field for the owner's
    /// own columns, and is copied through. <see cref="EpisodeOverride.Row"/> and
    /// <see cref="EpisodeOverride.Owned"/> are kept from <paramref name="current"/>.
    /// </para>
    /// </remarks>
    public static EpisodeOverride Overwrite(
        EpisodeOverride? current, int season, int episode, EpisodeRecord asTmdbHasIt,
        string? title, string? air, int? runtime, string? overview, Dictionary<string, string>? extra)
    {
        var was = current?.Tmdb;

        var evidenceTitle = Evidence(title, current?.Title, was?.Title, asTmdbHasIt.T);
        var evidenceAir = Evidence(air, current?.Air, was?.Air, asTmdbHasIt.Air);
        var evidenceRuntime = Evidence(runtime, current?.Runtime, was?.Runtime, asTmdbHasIt.Rt);
        var evidenceOverview = Evidence(overview, current?.Overview, was?.Overview, asTmdbHasIt.Ov);

        var overwrites = title is not null || air is not null || runtime is not null || overview is not null;

        return new EpisodeOverride(
            season, episode,
            Row: current?.Row,
            Owned: current?.Owned,
            Extra: extra,
            Title: title,
            Air: air,
            Runtime: runtime,
            Overview: overview,
            Tmdb: overwrites
                ? new EpisodeTmdb(evidenceTitle, evidenceAir, evidenceRuntime, evidenceOverview)
                : null);
    }

    private static T? Evidence<T>(T? value, T? currentValue, T? baseline, T? tmdbNow) where T : struct =>
        Pick(value is null, EqualityComparer<T?>.Default.Equals(value, currentValue), baseline, tmdbNow);

    private static string? Evidence(string? value, string? currentValue, string? baseline, string? tmdbNow) =>
        Pick(value is null, string.Equals(value, currentValue, StringComparison.Ordinal), baseline, tmdbNow);

    private static T? Pick<T>(bool notOverwritten, bool unchanged, T? baseline, T? tmdbNow) =>
        notOverwritten ? default : unchanged && baseline is not null ? baseline : tmdbNow;
}
