using System.Globalization;
using MovieLibrary.Core.Models;
using MovieLibrary.Core.Store;

namespace MovieLibrary.Web.Editor.Store;

/// <summary>Why a placement cannot be written, or <see cref="None"/> when it can.</summary>
public enum PlacementRefusal
{
    None,

    /// <summary>
    /// The slot is not one the owner may correct, for one of two separate reasons. The published series file does
    /// not list that season and episode; the pipeline never invents an episode, and the reader holds no
    /// catalogue so it cannot check this. Or the season is 0, which the series does list, but season 0 is the
    /// unplaced bucket and not a slot, and the reader independently throws on any season below 1.
    /// </summary>
    /// <remarks>
    /// <b>Known gap, recorded rather than designed around.</b> The pipeline's test is TMDB's list and this one
    /// reads the published file, which also holds numbered sheet rows TMDB never listed. Such a slot passes
    /// here and the build then refuses the correction; <see cref="EpisodeDraft.Displaced"/> says what follows.
    /// </remarks>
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
/// whether the series lists the slot, as nearly as the published file can answer that, and the reader's for
/// season 0.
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
    /// The bucket is matched on the episode's title because that title is what the build put there for the
    /// row; for the same reason the comparison is ordinal.
    /// A correction that disowns an episode (<c>Owned: false</c>) never reads its row, so it does not spend
    /// one, which is the reader's own exemption from the one-purchase rule.
    /// <para>
    /// <b>IT IS THE PARSED NAME AND NOT THE SHEET TITLE, AND THAT IS A KNOWN GAP RATHER THAN A DETAIL.</b>
    /// <c>TvPipeline</c> parses every row with <c>EpisodeTitleParser.Parse</c> and fills the bucket with
    /// <c>o.Name</c>, so a sheet row reading "Season 1, Episode 2: Beta" that ends up unplaced -- returned
    /// by an <c>Owned: false</c> correction, or displaced by a correction conflict -- reaches the owner here
    /// as "Beta". A placement made from this screen can therefore only ever write the plain form, and
    /// <see cref="EpisodeOverride.Row"/>'s own documentation says what that costs: where a numbered and an
    /// unnumbered row share a name, "a plain name finds the UNNUMBERED row first and never reaches the
    /// numbered one, with no note". So in a series holding both, a placement made here can spend the wrong
    /// purchase and no review line reports it.
    /// </para>
    /// <para>
    /// It is recorded rather than fixed because the fix is not this screen's: the numbered form is not in
    /// the published file at all, and only the pipeline could carry it through. The owner can still write
    /// the whole title by hand into the file, which is what <c>Row</c>'s documentation tells him to do.
    /// </para>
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

    /// <summary>
    /// The episode whose purchase this placement would send back to the unplaced bucket, or null when it
    /// would send none: the slot is empty, or the placement is refused.
    /// </summary>
    /// <remarks>
    /// <b>A FILLED SLOT IS NOT A REFUSAL.</b> Where TMDB lists the slot, the pipeline honours a correction aimed
    /// at it by moving the numbered row that held it to the bucket and filing a review line, so no purchase is
    /// lost, and it is how a wrongly numbered sheet row is repaired from the screen. What the owner is owed is
    /// to be told before he presses.
    /// <para>
    /// <b>Known gap, recorded rather than designed around.</b> A numbered sheet row TMDB never listed is
    /// published as an episode too, so this answers for its slot as for any other. The pipeline refuses a
    /// correction aimed at a slot TMDB does not list: nothing is moved, no purchase is placed, and the review
    /// line it files reports the refusal rather than a displacement. For such a slot
    /// <see cref="DisplacementSentence"/> promises something the build will not do. The published file does not
    /// say which of its episodes TMDB listed, so nothing here can tell the two apart.
    /// </para>
    /// </remarks>
    public static EpisodeRecord? Displaced(
        ShowRecord show, IReadOnlyList<EpisodeOverride> existing, string rowName, int season, int episode) =>
        CheckPlacement(show, existing, rowName, season, episode) == PlacementRefusal.None
            ? show.Seasons.Where(s => s.N == season).SelectMany(s => s.Eps)
                .FirstOrDefault(e => e.E == episode && e.O)
            : null;

    /// <summary>What the owner reads while the aimed slot is one <see cref="Displaced"/> answers for.</summary>
    /// <remarks>
    /// The episode is named by season, number AND title, which is what "Title (year)" does for a film. The
    /// numbers are what the two selects show and are what is unique within a series. The title is what he
    /// recognises, and what tells him whether the sheet numbered a row wrongly; it repeats within a series
    /// and can be blank, so it never stands alone. The series and its year are already the screen's heading.
    /// </remarks>
    public static string DisplacementSentence(string rowName, int season, EpisodeRecord holder)
    {
        var title = holder.T.Trim();
        var slot = string.Create(CultureInfo.InvariantCulture, $"Season {season} episode {holder.E}");
        var name = title.Length > 0 ? $"{slot}, \"{title}\"," : slot;

        return $"{name} is already filled by a purchase. Placing \"{rowName}\" into it sends that purchase "
            + "back to the unplaced purchases at the next build.";
    }

    /// <summary>A correction that only places <paramref name="rowName"/> into a slot.</summary>
    public static EpisodeOverride Placement(string rowName, int season, int episode) =>
        new(season, episode, Row: rowName);

    /// <summary>
    /// The correction for one episode with its overwritten fields, and the evidence the staleness alarm needs.
    /// </summary>
    /// <param name="published">
    /// The episode as <c>tv/{slug}.json</c> publishes it. TMDB's own answer for a field no correction stands
    /// over, and the owner's own text read back for one that does -- see the remarks, which are mostly about
    /// that distinction.
    /// </param>
    /// <remarks>
    /// <para>
    /// <b>The evidence is captured and never typed.</b> A null field argument means that field is not
    /// overwritten. The reader needs evidence for each overwritten field, refuses an evidence block with
    /// nothing in it, and so <see cref="EpisodeOverride.Tmdb"/> is null when nothing is overwritten.
    /// </para>
    /// <para>
    /// <b>EVIDENCE COMES IN TWO KINDS, and the second is the one a later author will collapse into the
    /// first.</b> A field TMDB has a value for records that value. A field TMDB has NOTHING for records its
    /// name in <see cref="EpisodeTmdb.GaveNothing"/>, which is the commonest overwrite there is: TMDB holding
    /// nothing is the main reason to type a value.
    /// </para>
    /// <para>
    /// <b><paramref name="published"/> IS TMDB'S ANSWER ONLY FOR A FIELD NO CORRECTION STANDS OVER, and that
    /// is the shape of this whole method.</b> <c>TvPipeline.Overwritten</c> publishes
    /// <c>T = fix.Title ?? built.T</c> and the same for the air date, the runtime and the overview, so one
    /// build after a correction the published value for THAT field is the owner's own text handed back.
    /// Recording it as evidence would file his words as TMDB's: the alarm would compare his words against
    /// TMDB's and report drift that never happened, on every build, for as long as the correction stands.
    /// Worse for a field recorded as one TMDB gave nothing for, since replacing that listing with a value
    /// destroys the only fact the Filled half of the alarm reads -- the half that tells him TMDB has since
    /// supplied the field he typed because it was empty. So a field <paramref name="current"/> ALREADY
    /// OVERWRITES keeps the evidence <paramref name="current"/> holds for it, value or listing, and only a
    /// field with no correction on file is captured from <paramref name="published"/>. The whole rule, per
    /// field:
    /// <list type="table">
    /// <item><term>not overwritten by this save</term><description>neither a value nor a listing</description></item>
    /// <item><term>overwritten, and <paramref name="current"/> overwrote it too</term>
    /// <description>keep what <paramref name="current"/> recorded: its evidence value, OR its listing</description></item>
    /// <item><term>overwritten for the first time, <paramref name="published"/> has a value</term>
    /// <description>that value</description></item>
    /// <item><term>overwritten for the first time, <paramref name="published"/>'s value is null</term>
    /// <description>the field's name, listed</description></item>
    /// </list>
    /// </para>
    /// <para>
    /// <b>Which of the two sources a field's evidence comes from keys off whether THAT FIELD WAS ALREADY
    /// OVERWRITTEN</b>, and not off whether its text changed this time. The screen submits the whole form on
    /// every save, so every ticked field arrives set whether or not the owner touched it; capturing on that
    /// would erase the warning for every field but the one he edited. Keying off the TEXT was the rule until
    /// 2026-12-22, and it captured too readily for the same reason this one does not: a field whose text he
    /// CHANGES has no fresh baseline available either, because the only record this method can see already
    /// holds his previous text for it.
    /// </para>
    /// <para>
    /// <b>Known gap, recorded rather than designed around.</b> Nothing here can take a fresh baseline for a
    /// field a correction already stands over, because the editor cannot see TMDB. One sequence still files
    /// his own words: clear the override box, save, tick it again and save, all before the next build runs.
    /// The first save drops that field's evidence along with the correction, so the second finds no
    /// correction on file and captures from <paramref name="published"/> -- which holds his own text until
    /// that build republishes the field without it. The sequence stops being available as soon as a build
    /// runs, but the baseline it filed stays: this method keeps a corrected field's evidence, so no later
    /// save replaces it, and recovering TMDB's value means clearing the override, letting a build run, and
    /// ticking it again. The film side has a second source for this and the episode side has none --
    /// <c>RecordDraft.uncorrectedMinutes</c> reads the entry's sheet echo, and no published field of an
    /// episode carries what TMDB said before the correction.
    /// </para>
    /// <para>
    /// <see cref="EpisodeOverride.Extra"/> has no evidence slot, since TMDB has no field for the owner's
    /// own columns, and is copied through. <see cref="EpisodeOverride.Row"/> and
    /// <see cref="EpisodeOverride.Owned"/> are kept from <paramref name="current"/>.
    /// </para>
    /// </remarks>
    public static EpisodeOverride Overwrite(
        EpisodeOverride? current, int season, int episode, EpisodeRecord published,
        string? title, string? air, int? runtime, string? overview, Dictionary<string, string>? extra)
    {
        var was = current?.Tmdb;

        var forTitle = Evidence(title, current?.Title, was?.Title, Recorded(was, "title"), published.T);
        var forAir = Evidence(air, current?.Air, was?.Air, Recorded(was, "air"), published.Air);
        var forRuntime = Evidence(runtime, current?.Runtime, was?.Runtime, Recorded(was, "runtime"), published.Rt);
        var forOverview = Evidence(overview, current?.Overview, was?.Overview, Recorded(was, "overview"), published.Ov);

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
    /// <para><b>THREE OF THE FIVE HAVE A SENTENCE THE EDITOR'S OWN SCREEN CANNOT PRODUCE, and they are
    /// <see cref="PlacementRefusal.NoSuchSlot"/>, <see cref="PlacementRefusal.SlotAlreadyCorrected"/> AND
    /// <see cref="PlacementRefusal.NotAStrayRow"/>.</b> All are named here on purpose: an author pruning what
    /// looks like a dead arm reads this remark at the place the arms live, and finding the argument for one is
    /// an invitation to delete the others.
    /// No such slot and an already corrected one cannot be aimed at, because that screen offers as two
    /// dependent selects only listed episodes that carry no correction, never offers season 0, and ignores its
    /// Place control until an episode is chosen. Not a stray row cannot be pressed for, because that screen renders a Place control
    /// only for a row the unplaced bucket holds, and this method reads the bucket by the same title the
    /// screen read the row from. <see cref="CheckPlacement"/> is public, though, and a caller that builds the
    /// row name or the numbers some other way reaches any of them; leaving one without a sentence would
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

    /// <remarks>
    /// Two overloads and not one, because <c>T?</c> on an UNCONSTRAINED type parameter is not
    /// <c>Nullable&lt;T&gt;</c>: the runtime needs <c>where T : struct</c> to be passed as an <c>int?</c> at
    /// all, and the three text fields cannot satisfy it. <see cref="Pick"/> is where the rule lives, so the
    /// two cannot answer differently.
    /// </remarks>
    private static (T? Value, bool None) Evidence<T>(
        T? value, T? currentValue, T? baseline, bool baselineNone, T? published) where T : struct =>
        Pick(value is null, currentValue is not null, baseline, baselineNone, published);

    private static (string? Value, bool None) Evidence(
        string? value, string? currentValue, string? baseline, bool baselineNone, string? published) =>
        Pick(value is null, currentValue is not null, baseline, baselineNone, Said(published));

    /// <summary>
    /// What TMDB actually said for a text field, or null where it said nothing -- and a BLANK is nothing.
    /// </summary>
    /// <remarks>
    /// <b>Without this, a blank title could never be recorded as a field TMDB gave no value for.</b>
    /// <c>EpisodeRecord.T</c> is not nullable, so the published title arrives as <c>""</c> rather than as
    /// null and <see cref="Pick"/>'s last arm -- the one that records the listing -- was unreachable for the
    /// title whatever TMDB held. TMDB returns an empty name for an unaired episode, and this screen plainly
    /// expects one: its own Unset, EpisodeName and SaveName all branch on a blank title. The result was
    /// <c>"tmdb": { "title": "" }</c>, and <see cref="EpisodeTmdb"/>'s own documentation says what is wrong
    /// with that: an empty value field "reads as something TMDB said and the owner cannot tell one from the
    /// other". The editor's episode screen is the only writer of that block, so the rule belongs here.
    /// <para>
    /// Whitespace counts as blank for the same reason, and the value RECORDED is TMDB's own text untrimmed:
    /// this decides whether TMDB said anything, not what it said. The air date and the overview go through
    /// it too -- they are nullable and so could already reach the listing, but <c>""</c> reaches it from
    /// neither, and one rule for the three text fields is one rule to read.
    /// </para>
    /// </remarks>
    private static string? Said(string? published) =>
        published is not null && published.Trim().Length > 0 ? published : null;

    /// <summary>The four rows of the table in <see cref="Overwrite"/>'s remarks, in that order.</summary>
    /// <param name="alreadyOverwritten">
    /// Whether the correction on file overwrites this field. It is the same test
    /// <c>TvPipeline.Overwritten</c> applies when it decides whether to publish the owner's value over
    /// TMDB's, which is why it is also the test for whether the published value is TMDB's to capture.
    /// </param>
    /// <returns>
    /// The value to record for the field, and whether to record instead that TMDB had no value for it. A
    /// baseline counts as one to keep when it is either a value or a listing, which is what makes a field
    /// TMDB never had a value for keep its listing rather than gaining a value TMDB never gave.
    /// <para>
    /// The second arm's <c>baseline is not null || baselineNone</c> cannot be false where
    /// <paramref name="alreadyOverwritten"/> is true: <c>RecordStoreReader</c> refuses an overwritten field
    /// whose evidence block records neither a value nor a listing for it, and every store this reaches came
    /// through that reader or through <c>StoreDraft.ToValidatedJson</c>, which is the same rules. It is kept
    /// because falling through to a published value the owner wrote is the defect this rule exists to stop,
    /// and an arm that holds only while another type keeps a rule is one to state rather than to assume.
    /// </para>
    /// </returns>
    private static (T? Value, bool None) Pick<T>(
        bool notOverwritten, bool alreadyOverwritten, T? baseline, bool baselineNone, T? published) =>
        notOverwritten ? (default, false)
        : alreadyOverwritten && (baseline is not null || baselineNone) ? (baseline, baselineNone)
        : published is not null ? (published, false)
        : (default, true);
}
