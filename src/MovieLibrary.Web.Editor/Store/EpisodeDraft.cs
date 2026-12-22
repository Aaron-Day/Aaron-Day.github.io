using MovieLibrary.Core.Models;
using MovieLibrary.Core.Store;

namespace MovieLibrary.Web.Editor.Store;

/// <summary>Why a placement cannot be written, or <see cref="None"/> when it can.</summary>
public enum PlacementRefusal
{
    None,

    /// <summary>
    /// The slot is not one the owner may correct, for one of two separate reasons. The series does not list that
    /// season and episode, which is the pipeline's rule: it never invents an episode, and the reader holds no
    /// catalogue so it cannot check this. Or the season is 0, which the series does list, but season 0 is the
    /// unplaced bucket and not a slot, and the reader independently throws on any season below 1.
    /// </summary>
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
/// Each guard is a rule of the record store's reader, of the pipeline that consumes the store, or of both,
/// and a refusal here is the sentence the owner reads instead of one of two worse endings: a failed save at
/// <see cref="StoreDraft.ToValidatedJson"/>, naming internals the owner never typed, for the reader's rules;
/// or, for the pipeline's, a correction that saves, changes nothing, and says so only in a review-queue line
/// the owner meets with the next job report.
/// <para>
/// <see cref="PlacementRefusal.SlotAlreadyCorrected"/> and <see cref="PlacementRefusal.RowAlreadyPlaced"/>
/// are the reader's. <see cref="PlacementRefusal.NotAStrayRow"/> is the pipeline's, since the reader does
/// not know what is in the bucket. <see cref="PlacementRefusal.NoSuchSlot"/> is both: the pipeline's for
/// whether the series lists the slot, the reader's for season 0.
/// </para>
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
    /// The bucket is matched on the episode's title because the build writes the row's name verbatim into a
    /// season-0 episode's title field, so that title is the row name; for the same reason the comparison is
    /// ordinal.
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
    /// <b>EVIDENCE COMES IN TWO KINDS, and the second is the one a later author will collapse into the
    /// first.</b> A field TMDB has a value for records that value. A field TMDB has NOTHING for records its
    /// name in <see cref="EpisodeTmdb.GaveNothing"/>, which is the commonest overwrite there is: TMDB holding
    /// nothing is the main reason to type a value. The whole rule, per field:
    /// <list type="table">
    /// <item><term>not overwritten</term><description>neither a value nor a listing</description></item>
    /// <item><term>overwritten, value unchanged from <paramref name="current"/>'s</term>
    /// <description>keep what <paramref name="current"/> recorded: its evidence value, OR its listing</description></item>
    /// <item><term>overwritten, new or changed, the record has a value</term>
    /// <description>that value</description></item>
    /// <item><term>overwritten, new or changed, the record's value is null</term>
    /// <description>the field's name, listed</description></item>
    /// </list>
    /// </para>
    /// <para>
    /// <b>The rule is per field and keys off whether THAT FIELD'S VALUE CHANGED, not whether the call set it.</b>
    /// The screen submits the whole form on every save, so a field the owner did not touch arrives again with
    /// the same text. Recapturing it would re-point its baseline at what TMDB says today; the pipeline then
    /// compares two equal values and never reports the drift the owner has not seen, so editing one field
    /// would erase the warning for every other. A field whose value is unchanged and already has evidence
    /// keeps that evidence, and a listing is evidence for this purpose too: a field he filled in because TMDB
    /// was empty must not stop being one of those because he edited a different field. A field that is new or
    /// changed is captured fresh, since the owner has just decided against what TMDB says now.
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

        var forTitle = Evidence(title, current?.Title, was?.Title, Recorded(was, "title"), asTmdbHasIt.T);
        var forAir = Evidence(air, current?.Air, was?.Air, Recorded(was, "air"), asTmdbHasIt.Air);
        var forRuntime = Evidence(runtime, current?.Runtime, was?.Runtime, Recorded(was, "runtime"), asTmdbHasIt.Rt);
        var forOverview = Evidence(overview, current?.Overview, was?.Overview, Recorded(was, "overview"), asTmdbHasIt.Ov);

        var overwrites = title is not null || air is not null || runtime is not null || overview is not null;

        // In the order the block lists the fields, and NULL rather than an empty array when no field is
        // recorded as none: the reader refuses a "gaveNothing" with nothing in it, as it refuses an empty
        // "candidates" list, and the store is sparse by house rule.
        var gaveNothing = new (string Name, bool None)[]
        {
            ("title", forTitle.None), ("air", forAir.None),
            ("runtime", forRuntime.None), ("overview", forOverview.None),
        }.Where(f => f.None).Select(f => f.Name).ToArray();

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
                ? new EpisodeTmdb(forTitle.Value, forAir.Value, forRuntime.Value, forOverview.Value,
                                  gaveNothing.Length > 0 ? gaveNothing : null)
                : null);
    }

    /// <summary>What the owner reads when a placement is refused. One sentence: what is wrong, and what to do.</summary>
    /// <remarks>
    /// <para>The sentences live beside the rule rather than in the screen, as the field rules' own messages do.
    /// <see cref="PlacementRefusal"/> carries five names and no owner-facing text, and a refusal with no
    /// sentence is reported as nothing at all.</para>
    /// <para><b>TWO OF THE FIVE HAVE A SENTENCE THE EDITOR'S OWN SCREEN CANNOT PRODUCE, and they are
    /// <see cref="PlacementRefusal.NoSuchSlot"/> AND <see cref="PlacementRefusal.NotAStrayRow"/>.</b> Both are
    /// named here on purpose: an author pruning what looks like a dead arm reads this remark at the place the
    /// arms live, and finding the argument for one of the two is an invitation to delete the other.
    /// No such slot cannot be aimed at, because that screen offers the seasons and episodes the series lists
    /// as two dependent selects, never offers season 0, and renders no Place control at all for a season that
    /// lists no episode. Not a stray row cannot be pressed for, because that screen renders a Place control
    /// only for a row the unplaced bucket holds, and this method reads the bucket by the same title the
    /// screen read the row from. <see cref="CheckPlacement"/> is public, though, and a caller that builds the
    /// row name or the numbers some other way reaches either refusal; leaving one without a sentence would
    /// report it as an empty paragraph.</para>
    /// </remarks>
    public static string Sentence(PlacementRefusal refusal, string rowName) => refusal switch
    {
        PlacementRefusal.None => "",

        PlacementRefusal.NoSuchSlot =>
            $"This series does not list that episode, and season 0 is the unplaced bucket rather than a season, "
            + $"so \"{rowName}\" cannot go there. Choose a season and an episode the series lists.",

        PlacementRefusal.SlotAlreadyCorrected =>
            $"That episode already carries a correction, and the record store keeps one correction per episode. "
            + $"Choose another episode for \"{rowName}\", or change the correction that holds this one.",

        PlacementRefusal.RowAlreadyPlaced =>
            $"Another correction already places \"{rowName}\", and one purchase cannot be two episodes. Change "
            + "that correction rather than adding a second one.",

        PlacementRefusal.NotAStrayRow =>
            $"The build already placed \"{rowName}\", so it is not in the unplaced bucket. Nothing on this "
            + "screen moves an episode the build matched.",

        _ => throw new ArgumentOutOfRangeException(nameof(refusal), refusal, "No sentence for this refusal."),
    };

    /// <summary>What <paramref name="was"/> recorded for one field, when what it recorded is "TMDB had none".</summary>
    private static bool Recorded(EpisodeTmdb? was, string field) => was?.GaveNothingFor(field) == true;

    private static (T? Value, bool None) Evidence<T>(
        T? value, T? currentValue, T? baseline, bool baselineNone, T? tmdbNow) where T : struct =>
        Pick(value is null, EqualityComparer<T?>.Default.Equals(value, currentValue), baseline, baselineNone, tmdbNow);

    private static (string? Value, bool None) Evidence(
        string? value, string? currentValue, string? baseline, bool baselineNone, string? tmdbNow) =>
        Pick(value is null, string.Equals(value, currentValue, StringComparison.Ordinal), baseline, baselineNone, tmdbNow);

    /// <summary>The four rows of the table in <see cref="Overwrite"/>'s remarks, in that order.</summary>
    /// <returns>
    /// The value to record for the field, and whether to record instead that TMDB had no value for it. A
    /// baseline counts as one to keep when it is either a value or a listing, which is what makes an
    /// unchanged field that TMDB never had a value for keep its listing rather than being captured fresh.
    /// </returns>
    private static (T? Value, bool None) Pick<T>(
        bool notOverwritten, bool unchanged, T? baseline, bool baselineNone, T? tmdbNow) =>
        notOverwritten ? (default, false)
        : unchanged && (baseline is not null || baselineNone) ? (baseline, baselineNone)
        : tmdbNow is not null ? (tmdbNow, false)
        : (default, true);
}
