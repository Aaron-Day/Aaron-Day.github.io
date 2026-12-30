using System.Globalization;
using MovieLibrary.Core.Caching;
using MovieLibrary.Core.Models;
using MovieLibrary.Core.Store;

namespace MovieLibrary.Web.Editor.Store;

/// <summary>
/// How many states one field can be in, which the type system decides and not the form.
/// </summary>
/// <remarks>
/// <para>A27 asks for three states on every field -- unset, set to empty, set to a value -- and the store's
/// own types allow three only for the string ones. <see cref="Text"/> is the <c>string?</c> case, where
/// <c>""</c> is a value the reader accepts and so a real third state. <see cref="Integer"/> is <c>int?</c>,
/// which has no empty, so "overridden to empty" is unreachable and a sentence for it would describe a state
/// that cannot happen.</para>
/// <para><b>AND NO FIELD IN THE APP CAN REACH THE THIRD STATE ANY MORE, which is new on 2026-12-25.</b>
/// Reaching it needs a control that can say "overridden" while the box says nothing, and that was the
/// override checkbox. The record form's seven went on 2026-12-24 and the episode screen's four went today,
/// both at the owner's own request -- he only ever sets values -- so on every text field a typed value IS
/// the override and clearing the box clears it. The shape still decides what the FILE can hold, and
/// <c>""</c> is still read, still written back and still understood as "this field has no content": what
/// has gone is the form's way of SAYING it, not the store's way of holding it.</para>
/// <para>There was a third member for the shortlist, whose <c>int[]?</c> had two states because the reader
/// rejects an empty list outright. The record form no longer offers a shortlist and nothing else ever
/// carried one, so the shape went with the field. The store format is unchanged and a hand-written
/// <c>candidates</c> list is still read, still written back and still refused when it is empty.</para>
/// </remarks>
public enum FieldShape
{
    Text,
    Integer,
}

/// <summary>
/// What the reader will accept in one integer field, as a message the owner can act on.
/// </summary>
/// <remarks>
/// Shape alone does not meet SC 3.3.1 (M2). The reader rejects values that ARE whole numbers -- a non-positive
/// id or runtime, a year outside 1870 to 2200 -- and a value that passes a shape-only field layer throws at
/// <see cref="StoreDraft.ToValidatedJson"/> instead, arriving as an operation-level sentence for a field-level
/// error: nothing marked invalid, nothing described, no focus move, and the item in error never identified. So
/// every reader rule attributable to one field lives here, with the reader's own limits.
/// </remarks>
/// <param name="NotAWholeNumber">A42: what is wrong AND what to do, with an example of the right shape.</param>
/// <param name="OutOfRange">The same, for a number the reader would refuse.</param>
public sealed record IntegerRule(string NotAWholeNumber, int Least, int Most, string OutOfRange)
{
    /// <summary>RecordStoreReader.cs:255 -- a TMDB id is positive.</summary>
    /// <remarks>
    /// <b>THE SECOND SENTENCE NAMES THE OPTION THAT IS THERE.</b> It read "To say there is no match at all,
    /// choose a different option under ... instead" while the shortlist was one of those options, because
    /// that option really did publish the record with no match. The shortlist is gone and no option asserts
    /// an absent match any more, so the sentence points at the one that remains and says what it actually
    /// does. Verbatim from the radio's own constant, so a reword cannot leave this naming a label that is
    /// gone -- which is the failure the decision control was built to end.
    /// </remarks>
    public static IntegerRule TmdbId { get; } = new(
        "Enter a whole number, for example 550.", 1, int.MaxValue,
        "Enter a TMDB id of 1 or more. To leave the match to the build instead, choose \""
        + FieldDraft.LeaveMatchAlone + "\" under \"" + FieldDraft.MatchLegend + "\".");

    /// <summary>RecordStoreReader.cs:280 -- cinema starts in the 1870s.</summary>
    public static IntegerRule Year { get; } = new(
        "Enter a whole number, for example 1995.", 1870, 2200,
        "Enter a release year between 1870 and 2200.");

    /// <summary>RecordStoreReader.cs:275 -- a runtime is in whole minutes and is positive.</summary>
    public static IntegerRule Runtime { get; } = new(
        "Enter a whole number, for example 126.", 1, int.MaxValue,
        "Enter a runtime of 1 minute or more.");
}

/// <summary>
/// One field of the form as a value: whether it overrides anything, what has been typed into it, the sentence
/// that says which state it is in, and the problem with it if there is one. No markup and no ids.
/// </summary>
/// <remarks>
/// <para><b>The parts of A27 are one object.</b> The input and the sentence that says which state the field
/// is in are a single state, and splitting them across the component is how the two end up disagreeing. With
/// CSS off the states are still distinguishable, because the sentence says which one it is in words -- never
/// a placeholder (not a value, no contrast guarantee, gone on the first keystroke) and never <c>opacity</c>
/// or a muted class (opacity turns axe's color-contrast INCOMPLETE).</para>
/// <para><b>THERE ARE TWO KINDS OF FIELD IN HERE, AND WHAT TELLS THEM APART IS WHICH CONTROL SAYS
/// "OVERRIDDEN".</b> Almost every field carries no control of its own: having something in it IS the
/// override, so clearing the box removes it, and there is no state in which it is overridden to nothing. The
/// record form's TMDB id is the exception -- the decision control asserts it, which
/// <see cref="GoverningChoice"/> says -- and it is the one field that can be overridden with an empty box.
/// There was a third kind until 2026-12-25, a field with an override checkbox of its own; the episode
/// screen's four were the last of them and they are gone. <see cref="Overridden"/> is the one reading of
/// both, and every other member of this type goes through it.</para>
/// <para><b>The unset sentence names the resolved value and is handed in</b> (M5). "The pipeline decides" says
/// nothing about what it decided, and directors, Apple genre and purchase information appear nowhere else on
/// this screen, so without the value he would be editing three fields blind. The caller composes it from
/// <see cref="MovieRecord"/>, which keeps this type free of the catalog.</para>
/// <para><b>Errors are computed, never stored.</b> <see cref="Problem"/> is a function of the state, so it can
/// never be stale; whether it is SHOWN is the form's decision, and m7 makes that "once the field has been left,
/// or once Save has been pressed" rather than per keystroke.</para>
/// </remarks>
public sealed class FieldDraft
{
    private FieldDraft(string name, string? label, FieldShape shape, string unset, string unit, IntegerRule? rule)
    {
        Name = name;
        Label = label ?? char.ToUpperInvariant(name[0]) + name[1..];
        Shape = shape;
        Unset = unset;
        Unit = unit;
        this.rule = rule ?? IntegerRule.TmdbId;
    }

    private readonly IntegerRule rule;

    /// <summary>The field's name as the owner reads it, in the words an error message quotes it by.</summary>
    /// <remarks>
    /// It was also the second half of the override checkbox's label until 2026-12-25. Nothing renders it
    /// now: <see cref="Label"/> is what the input's caption shows, and this is the lower-case form a
    /// sentence can hold mid-clause.
    /// </remarks>
    public string Name { get; }

    /// <summary>
    /// The value input's own visible caption, and the only name either screen renders for this field.
    /// </summary>
    /// <remarks>
    /// It was deliberately not the checkbox's label while there was one, because two controls sharing an
    /// accessible name is the duplicate the form's own test forbids (A29). With the boxes gone there is one
    /// control a field, so the rule has nothing left to bite on -- and both suites now run that uniqueness
    /// check anyway, which is what keeps it that way.
    /// </remarks>
    public string Label { get; }

    public FieldShape Shape { get; }

    /// <summary>The whole sentence for the unset state, naming the value the site shows (M5).</summary>
    public string Unset { get; }

    /// <summary>What a number in this field is counted in, included in the overridden sentence, or empty.</summary>
    public string Unit { get; }

    /// <summary>
    /// Whether this field overrides the pipeline at all. Clear means the member is omitted.
    /// </summary>
    /// <remarks>
    /// <para><b>DERIVED, AND FROM DIFFERENT THINGS ON DIFFERENT FIELDS.</b> Where the decision control
    /// asserts the override (<see cref="GoverningChoice"/>) this is that control's answer, held in
    /// <see cref="Claimed"/>. Where there is no such control, which is every field in the app but the TMDB
    /// id, the typed value IS the override: set means overridden and cleared means not, exactly as
    /// <c>RecordDraft.Franchise</c> has always worked.</para>
    /// <para><b>TRIMMED, so a box holding nothing but spaces is not an override.</b> The reader and the
    /// pipeline both read a blank value as absent and <see cref="AsText"/> writes the trimmed string, so a
    /// box of spaces counted as an override would write <c>""</c> -- a value by this form's reckoning and
    /// nothing by theirs. The box still HOLDS the spaces: the caret belongs to the owner, which is why
    /// <see cref="Typed"/> is untrimmed and only this reading of it is not.</para>
    /// <para><b>WHAT RETIRED WITH THE CHECKBOX, said rather than left to be discovered.</b> A ticked box over
    /// an empty one wrote <c>""</c> and the reader accepts that, so the pair could publish a field as
    /// deliberately blank -- "the site shows no directors", or an episode with no overview, as an assertion
    /// rather than as an omission. The owner was asked on 2026-12-24 whether he ever wanted that and answered
    /// that he only ever sets values; the record form's boxes went then and the episode screen's four went on
    /// 2026-12-25, so NOTHING in the editor can say it any more. The capability was the checkbox's, not the
    /// shape's: a hand-written <c>""</c> in the store file is still read, still written back and still means
    /// what it meant.</para>
    /// <para><b>AND ONE CONSEQUENCE OF THAT WORTH READING BEFORE IT SURPRISES SOMEBODY.</b> A text field
    /// opened over a stored <c>""</c> is no longer overridden -- its box is empty and an empty box is no
    /// override -- so a save of that record drops the member rather than writing it back. That is the
    /// capability being given up, in the one shape in which it bites an entry that already exists.</para>
    /// </remarks>
    public bool Overridden => GoverningChoice.Length > 0
        ? Claimed
        : Typed.Trim().Length > 0;

    /// <summary>
    /// What the control that asserts this override currently says: <c>RecordDraft.Decide</c> and
    /// <c>RecordDraft.Choose</c> write it for the governed field.
    /// </summary>
    /// <remarks>
    /// <b>NOT READ AT ALL on a field whose typed value is its override</b>, which is why it is internal: the
    /// two kinds of field are this assembly's business, and a public setter that did nothing on seven fields
    /// out of eight would read as a working control to everyone after us. <see cref="Overridden"/> is the
    /// only reading of it anything has. The factories below still SET it for a field opened over a saved
    /// value, which the governed field needs and the rest simply do not read.
    /// </remarks>
    internal bool Claimed { get; set; }

    /// <summary>Exactly what is in the box, untrimmed: the caret belongs to the owner and not to this type.</summary>
    public string Typed { get; set; } = string.Empty;

    /// <summary>Whether the field has been left at least once, which is half of m7's condition.</summary>
    public bool Left { get; set; }

    /// <summary>
    /// The decision control's option that sets this field's <see cref="Overridden"/>, or empty on a field
    /// whose typed value is its own override. Set for the TMDB id alone.
    /// </summary>
    /// <remarks>
    /// This exists so <see cref="Problem"/> can name the control that actually governs the field. A field
    /// error naming a control that is not beside the field is an instruction he cannot carry out, which is
    /// worse than no error at all: SC 3.3.3 asks the suggestion to be one, not just to exist. It used to be
    /// the thing that told this field's error apart from the "tick that box" one; that message went with the
    /// last of the checkboxes on 2026-12-25, so this is now the only field in the app with an error of this
    /// kind at all.
    /// </remarks>
    public string GoverningChoice { get; private init; } = "";

    /// <summary>
    /// The Match decision control's own legend, quoted in copy so the screen and every error that points at
    /// the control use one name. Deliberately not "Match", which is the legend of the fieldset AROUND it: a
    /// reader entering the radio group hears both, and two nested groups called the same thing name neither.
    /// </summary>
    internal const string MatchLegend = "What decides the match";

    /// <summary>
    /// The Match decision's options, verbatim: rendered as the radio labels and quoted in the copy that
    /// points at them, from here, so a reworded option cannot leave an error naming a label that is gone.
    /// </summary>
    /// <remarks>
    /// <para>THE FIRST WORDS ARE LOAD-BEARING and a test holds them apart. "Override TMDB id" and "Override
    /// candidate ids" -- the two checkboxes these replace -- shared theirs, sat one above the other and meant
    /// opposite things, which is how the owner came to tick one meaning the other. "Use" is shared on purpose
    /// by <see cref="DecideMatchById"/> and the per-candidate "Use 807" options, because those really are the
    /// same kind of thing: both decide the match by an id.</para>
    /// <para><b>THERE WAS A THIRD OPTION until 2026-12-24</b>, "Keep a shortlist, and publish no match". The
    /// owner does not keep shortlists -- he finds the closest match and corrects the fields around it -- so
    /// the option is gone and the group is these two plus whatever ids a hand-written entry still offers.
    /// Losing it changes nothing about WHY this is a radio group: the two checkboxes are still the defect,
    /// and a pair of checkboxes is still what a two-option group must never be collapsed back into.</para>
    /// </remarks>
    internal const string LeaveMatchAlone = "Leave it to the build";

    /// <inheritdoc cref="LeaveMatchAlone"/>
    internal const string DecideMatchById = "Use the TMDB id I enter below";

    /// <summary>
    /// What choosing <see cref="LeaveMatchAlone"/> COSTS and what it does to the field below, said before the
    /// press. The only option that takes text away, and the only one whose request cost is said nowhere else.
    /// </summary>
    /// <remarks>
    /// <para><b>"comes back if you return TO THE OPTION THAT SAVES IT" keeps its antecedent.</b> This is a
    /// promise about recovering typed data, and truncated to "comes back if you return" it does not say return
    /// WHERE: to the option, to the row, or to the form.</para>
    /// <para><b>"THE BOX BELOW" IS ONE BOX AND USED TO BE TWO.</b> The shortlist's own box went with its
    /// option, so the id field is the whole of what a press of this option empties. The sentence counts
    /// because <c>SetAside</c> is what it is a promise about, and that method now keeps one string.</para>
    /// <para><b>THE SEARCH CLAUSE IS IN THE VISIBLE HALF, AND THE RESTATED ONE IS GONE RATHER THAN MOVED.</b>
    /// The whole first sentence -- "The next build matches this record however it would have, and searches
    /// for a match if it needs to." -- went into the disclosure at the foot of the form on one stated ground:
    /// that it restates the radio's own accessible name. That holds for "matches this record however it would
    /// have", which "Leave it to the build" does say again. It does NOT hold for the search, which is a
    /// different fact and says the build may spend a TMDB request on this record, on a project where the TMDB
    /// budget is the owner's own. Nothing in the name carries that and nothing else on the screen says it, so
    /// it is said here, in fourteen words of the density win; the clause the NAME carries was deleted instead
    /// of moved back, and since it was the whole of this option's disclosure row, that row went with it.
    /// (The argument used to rest on a comparison as well: the shortlist option stated its own zero request
    /// cost in visible text, so the two options' costs were stated asymmetrically. That option is gone, so
    /// what is left is the plain reason -- this is where the cost is said, because it is said nowhere.)</para>
    /// <para>So this is the only control on the form whose description was SPLIT and whose moved half then
    /// went away rather than landing in the disclosure, and now the only one with a visible description at
    /// all: the shortlist had the other one.</para>
    /// </remarks>
    internal const string AloneCost =
        "The next build searches for a match for this record if it needs to. Anything typed into the box "
        + "below is set aside, and comes back if you return to the option that saves it.";

    /// <summary>
    /// What the site shows for this field with no correction in it, as text, ready to be typed over. Empty
    /// where the site shows nothing.
    /// </summary>
    /// <remarks>
    /// The same value the <see cref="Unset"/> sentence quotes, which is what
    /// <c>FieldDraftTests</c> holds it to: one of the two drifting from the other would put a sentence
    /// naming one value beside a box filled with another.
    /// </remarks>
    public string Resolved { get; private init; } = "";

    // ============================================================ the same fact as two pieces

    /// <summary>
    /// How this field's value relates to the record, in the words <see cref="Unset"/> already uses for it:
    /// "The site shows", "The site sorts this under", "Saved as". Said before <see cref="ShortValue"/>, and
    /// PER FIELD rather than once as a column heading, because the relation is not the same for all eight --
    /// a heading reading "Shows" over the runtime would be exactly the lie about the file that this field's
    /// own comment in <see cref="RecordDraft"/> forbids, since that runtime is written either way.
    /// </summary>
    /// <remarks>
    /// <para><b>IT IS EMPTY EXACTLY WHERE <see cref="ShortValue"/> IS <see cref="Blank"/>, BECAUSE A RELATION
    /// JOINED TO A BLANK WORD IS NOT A SENTENCE -- AND FOR ONE FIELD IT SAID THE OPPOSITE OF THE FACT.</b>
    /// <see cref="Unset"/> has two arms wherever the pipeline may hold nothing: the TMDB id reads "The site
    /// uses TMDB id 550." where there is a match and "The site has no TMDB match for this record." where
    /// there is not. The wording was lifted from the FIRST arm only, and spoken unconditionally in front of
    /// <see cref="ShortValue"/> it produced "The site uses TMDB id No match." on an unmatched record -- the
    /// worklist's commonest row, since an absent match is why a record is on the worklist at all -- whose
    /// first four words assert the opposite of the thing the row exists for. It also produced "The site shows
    /// None." on the Apple genre and the purchase information wherever the catalog has neither, and "Kept for
    /// this record None kept." in every render of the shortlist, which took no resolved value at all and so
    /// never left this arm -- that field is gone now, and it is the only one of the three cases that went with
    /// it.
    /// So the relation is absent in that arm and the blank word stands alone: "No match." and "None." are each
    /// already a sentence, which is why <see cref="Blank"/> was written in sentences. The blank case still
    /// SPEAKS -- silence there would be the worse defect, and it is why this is an empty relation rather than
    /// an empty paragraph.</para>
    /// <para><b>ONE MEMBER AND NOT TWO.</b> A stored wording beside a spoken one would leave the markup a
    /// choice between them, and rendering the wrong one is the whole of what this arm exists to prevent. The
    /// wording is therefore private and this is the only reading of it anything has.</para>
    /// <para><b>A NEW MEMBER AND NOT A SECOND READING OF <see cref="Resolved"/>, BECAUSE SOMETHING STILL
    /// COPIES Resolved INTO THE BOX.</b> <c>RecordDraft.AnIdForTheGenericOption</c> fills the Match box from
    /// <see cref="Resolved"/> when its option is pressed, so a string written for a reader that reached
    /// Resolved would be typed into the box and written into record-store.json. Resolved stays the bare value
    /// the file can hold; this and <see cref="Blank"/> say how to read it, and neither is ever copied into a
    /// box. (<c>Tick</c> was the other such route and the one this paragraph used to name; it went with the
    /// override checkboxes on 2026-12-25, and the argument is unchanged because one route is enough.)</para>
    /// </remarks>
    public string Relation => Resolved.Length == 0 ? "" : RelationWording;

    /// <summary>
    /// The words <see cref="Relation"/> speaks where this field has a value. Private on purpose: see that
    /// member's remarks for why there is no second public reading of it.
    /// </summary>
    private string RelationWording { get; init; } = "";

    /// <summary>
    /// This field's own word for having no value at all, which is never <see cref="string.Empty"/>.
    /// </summary>
    /// <remarks>
    /// <para><b>Because a bare value cannot carry the negative.</b> Four of the record form's eight fields
    /// resolve to nothing in the ordinary case -- a TMDB id wherever there is no match, and directors, Apple
    /// genre and purchase information wherever the catalog has none -- and for those last three the
    /// <see cref="Unset"/> sentence is the only copy of that fact anywhere on the screen. An empty cell beside
    /// the box would delete "shows no directors" rather than shorten it. (It was five of nine while the
    /// shortlist was a field: it resolved to nothing always, because it had no resolved value to take.)</para>
    /// <para><see cref="NoValue"/> for most of them, and its own word where the sentence means something
    /// more particular: a record with no TMDB match at all and a field the site simply shows nothing for are
    /// different absences, and after the shortlist's removal the TMDB id is the one field that says so.</para>
    /// <para>New rather than folded into <see cref="Resolved"/> for <see cref="Relation"/>'s reason -- the
    /// Match option's prefill would type "None." into the box and the next Save would write it.</para>
    /// </remarks>
    public string Blank { get; private init; } = NoValue;

    /// <summary>
    /// The short value to show for this field with no correction in it: <see cref="Resolved"/> with its
    /// <see cref="Unit"/>, or <see cref="Blank"/> where there is none. NEVER EMPTY.
    /// </summary>
    /// <remarks>
    /// The unit is added HERE and not in <see cref="Resolved"/>, which is <see cref="Relation"/>'s reason
    /// once more: the sentence says "139 minutes" and a one-line row has to show that, while "139 minutes"
    /// in a box is not a whole number and this type's own rule would refuse it.
    /// </remarks>
    public string ShortValue => Resolved.Length == 0 ? Blank : Resolved + Unit;

    /// <summary>
    /// The word for no value at all. The same one <c>RecordForm.FranchiseTold</c> already shows for an unset
    /// franchise, so the screen has ONE word for nothing rather than two.
    /// </summary>
    private const string NoValue = "None.";

    /// <remarks>
    /// <b>THERE IS NO <c>ownBox</c> PARAMETER ANY MORE, and its absence is the measurement rather than a
    /// tidy-up.</b> It said "this field carries an override checkbox of its own", which made
    /// <see cref="Overridden"/> wait for that box, and it was a PROMISE that the markup really rendered one:
    /// passed without a box the field would have waited for a control that is not on the screen and saved
    /// nothing in silence. The record form's seven boxes went on 2026-12-24 and the episode screen's four on
    /// 2026-12-25, which left nothing in <c>src/</c> passing it -- a flag no caller sets, kept green by
    /// tests alone, is the dead chain reading as a live one that this file condemns by name further down.
    /// </remarks>
    public static FieldDraft Text(
        string name, string unset, string? saved = null, string? label = null, string resolved = "",
        string relation = "", string blank = NoValue)
    {
        var field = new FieldDraft(name, label, FieldShape.Text, unset, string.Empty, null)
        {
            Resolved = resolved,
            RelationWording = relation,
            Blank = blank,
        };

        // CLAIMED AS WELL AS TYPED, and only the governed field reads the first of the two: the Match box
        // opens claimed over a saved id, which is what keeps the decision radio and the value in step. Every
        // other field is overridden by holding the value, and the flag is never read for it.
        if (saved is not null) { field.Claimed = true; field.Typed = saved; }
        return field;
    }

    /// <inheritdoc cref="Text"/>
    public static FieldDraft Integer(
        string name, string unset, IntegerRule rule, int? saved = null, string unit = "", string? label = null,
        int? resolved = null, string governedBy = "", string relation = "", string blank = NoValue)
    {
        var field = new FieldDraft(name, label, FieldShape.Integer, unset, unit, rule)
        {
            Resolved = resolved is { } number ? Spell(number) : "",
            GoverningChoice = governedBy,
            RelationWording = relation,
            Blank = blank,
        };

        if (saved is { } value) { field.Claimed = true; field.Typed = Spell(value); }
        return field;
    }

    // THERE IS NO Tick METHOD ANY MORE, and that is a removal rather than a move. It wrote Claimed and, on
    // the way in, filled an empty box from Resolved -- because the value he means to change is nearly always
    // the one already there. Its one product caller was EpisodeScreen's override checkboxes, which went on
    // 2026-12-25, and the record form's seven had gone on 2026-12-24; what was left was a public method no
    // screen could reach, kept green by tests that called it directly. That is the dead chain reading as a
    // live one this file condemns by name below, and the condemnation has to apply to this file first.
    //
    // THE PREFILL ITSELF SURVIVES WHERE THERE IS STILL A CONTROL TO DO IT: RecordDraft.Decide writes
    // TmdbId.Claimed and fills the box through AnIdForTheGenericOption, which is the same promise -- an
    // empty box must not ask him to retype what the site already shows -- made by the control that is
    // actually on the screen. Resolved's "never write a reader's word into a box" rule is argued against
    // that route now, on Relation and on Blank above.

    // ============================================================ what the field contributes

    /// <summary>
    /// The string this field writes, or null when it writes nothing. Empty is a VALUE and not an omission: it is
    /// the whole point of A27, and the reader accepts it.
    /// </summary>
    /// <remarks>
    /// <b>WHICH FIELDS CAN STILL WRITE THE EMPTY VALUE IS NOT THIS MEMBER'S QUESTION.</b> It writes whatever
    /// the trimmed box holds for an overridden text field, and <c>""</c> is a legal thing for it to hold --
    /// the reader accepts the member and the build reads it as an assertion that the field has no content.
    /// What changed, on 2026-12-24 for the record form and on 2026-12-25 for the episode screen, is which
    /// fields can BE overridden with an empty box: NONE of them, because on every text field in the app the
    /// typed value is the override and clearing it clears that. This arm therefore cannot produce
    /// <c>""</c> from the editor today, and it is still written the way it is because the store's own reader
    /// accepts the member and a hand-written entry may hold it. See <see cref="Overridden"/> for the owner's
    /// answer that authorised giving the capability up.
    /// </remarks>
    public string? AsText => Shape == FieldShape.Text && Overridden ? Typed.Trim() : null;

    /// <summary>The number this field writes, or null when it writes nothing or what is typed is unusable.</summary>
    public int? AsNumber =>
        Shape == FieldShape.Integer && Overridden && Read() is { } number ? number : null;

    // ============================================================ the sentence and the problem

    /// <summary>
    /// Which state the field is in, in words. A27's third part.
    /// </summary>
    /// <remarks>
    /// <b>WHERE THIS IS RENDERED DIFFERS BY SCREEN.</b> On <c>EpisodeScreen</c> it is referenced by the
    /// input's own <c>aria-describedby</c> and is the only thing that distinguishes the states with CSS off:
    /// each field names its own state paragraph and that paragraph holds this string. It is not so on
    /// <c>RecordForm</c>. That form renders this only inside its <c>@if (!Editable)</c> branch -- the
    /// read-only view, where it is the whole of what a reader gets -- while its editable screen renders
    /// <see cref="ShortValue"/> behind <see cref="Relation"/> instead, which says what the SITE holds and
    /// never which state the box is in. With CSS off that form tells its TWO states apart by the input's own
    /// content -- an empty box is not overridden, a box with text in it is overridden to that text -- which
    /// is what its header and the paragraph beside its input both say now. And nothing there points at this
    /// string with <c>aria-describedby</c>: the attribute came off every Fluent box with the owner's
    /// agreement.
    /// <para>
    /// <b>"Overridden to empty." IS GONE FROM THIS METHOD, which is the third state going with the last of
    /// the checkboxes on 2026-12-25.</b> It had two arms -- an empty box, and a box holding only spaces --
    /// and both are now unreachable for the same reason: on a text field <see cref="Overridden"/> IS
    /// <c>Typed.Trim().Length &gt; 0</c>, so a field that reaches the lines below has something in it and a
    /// field that has not returns its <see cref="Unset"/> sentence above. They are deleted rather than left
    /// as arms nobody can enter, because a branch that cannot be taken reads exactly like one that can.
    /// </para>
    /// </remarks>
    public string Describe()
    {
        if (!Overridden) return Unset;

        // CLAIMED AND EMPTY IS THE GOVERNED FIELD'S STATE AND NOBODY ELSE'S: pressing the Match option over
        // a record with no id to prefill leaves the box empty and the field claimed. Every other field would
        // have returned Unset above, so no Shape test is needed here and the Text arm of this line went with
        // the checkboxes -- a text field cannot be overridden and empty at the same time any more.
        if (Typed.Length == 0) return NothingEntered;

        return Shape switch
        {
            // Trimmed, because the value really written is trimmed: a sentence quoting the untrimmed text
            // would describe something the file will not hold.
            FieldShape.Text => $"Overridden to \"{Typed.Trim()}\".",

            // The value is quoted back as typed when it cannot be read as a number. The sentence says what the
            // field holds and the error beside it says what is wrong with it, so neither repeats the other.
            _ => Read() is { } number
                ? $"Overridden to {Spell(number)}{Unit}."
                : $"Overridden to \"{Typed.Trim()}\".",
        };
    }

    /// <summary>The state sentence AND the error for a claimed override with nothing in the box.</summary>
    /// <remarks>
    /// <b>IT IS THE GOVERNED FIELD'S, AND ONLY THE GOVERNED FIELD'S.</b> It belonged to any ticked box with
    /// no empty value of its own -- the episode runtime most often -- and those boxes went on 2026-12-25.
    /// What keeps it live is the record form's Match decision: choosing "use the id I enter below" over a
    /// record the site has no match for claims the field and fills the box with nothing, so the state is one
    /// press away and <c>RecordFormTests</c> pins it. A reading that calls this dead is reading the
    /// checkboxes only.
    /// </remarks>
    internal const string NothingEntered = "Overridden, but no value is entered yet.";

    /// <summary>
    /// What is wrong with this field, or null. A42's shape throughout: what is wrong and what to do, never
    /// "Invalid", and never carried by color or an icon.
    /// </summary>
    public string? Problem
    {
        get
        {
            // Typed into, override clear. The value would be dropped at save with nothing said, which is the
            // silent loss A57 forbids -- so it is a field error he can act on, in both directions.
            //
            // ONE KIND OF FIELD CAN REACH THE SECOND LINE AND IT USED TO BE TWO. A value typed into a field
            // whose typed value IS its override is already saved, so !Overridden means the box is blank and
            // the branch has already returned null; what is left is the Match field, whose choice is made
            // elsewhere. The other reachable case was a field with a checkbox of its own, and its message
            // -- "Tick that box to save it" -- went with the episode screen's four on 2026-12-25. Nothing
            // here names a control that is not on the screen, which is the whole point of the branch.
            if (!Overridden)
            {
                if (Typed.Trim().Length == 0) return null;

                // The Match field's control is a radio group elsewhere on the form, so the suggestion names
                // the choice that saves it -- SC 3.3.3 asks the suggestion to be one he can carry out.
                // Worded differently from GovernedSentence, which says the same fact permanently: a reader
                // whose described-by list holds both must not hear one sentence twice, and this one ends in
                // a next step.
                return $"\"{GoverningChoice}\" is not the choice under \"{MatchLegend}\", so this value "
                       + "will not be saved. Choose it, or clear this field.";
            }

            if (Shape == FieldShape.Text) return null;
            if (Typed.Length == 0) return NothingEntered;

            if (Read() is not { } number) return rule.NotAWholeNumber;
            return number < rule.Least || number > rule.Most ? rule.OutOfRange : null;
        }
    }

    /// <summary>
    /// What a shortlist costs the next build, in ONE place. Quoted by the outcome after the save
    /// (<c>MovieEditor.Written</c>), and asserted from this constant rather than retyped there.
    /// </summary>
    /// <remarks>
    /// <para>n5's claim was made in a comment and measured nowhere, and the two sentences had already drifted:
    /// one said "and will not search for one", the other "and it will not search for one". One constant and
    /// one assertion in each file is what makes the claim true rather than asserted.</para>
    /// <para><b>IT HAS ONE READER NOW, AND KEEPING IT IS STILL THE POINT.</b> The before-the-press half was
    /// the shortlist option's own description, which went with the option on 2026-12-24, so the two sentences
    /// this constant held together are one sentence. What it still prevents is that sentence drifting from
    /// what the build does: the save can STILL report a shortlist, because a hand-written entry may hold one
    /// and the form writes it back untouched, and <c>EditorSaveTests</c> reads the reported sentence against
    /// this constant rather than against a literal of its own.</para>
    /// </remarks>
    internal const string NoMatchPublished =
        "the next build will publish this record with no TMDB match, and will not search for one";

    /// <summary>
    /// Which choice saves this field's value, said permanently rather than only as an error (SC 3.3.2).
    /// Empty for every field the decision control does not govern, which is every field but the TMDB id.
    /// </summary>
    /// <remarks>
    /// <para><b>The checkbox used to BE this sentence.</b> It sat above the caption, it was always rendered,
    /// and its label named the field, so a reader arriving at the input met the condition on the way past.
    /// Taking the box away without this leaves a box that silently saves nothing until a choice is made, with
    /// nothing on screen or in its description saying so -- and the one string that does say it is
    /// <see cref="Problem"/>, which he reaches only by typing and then blurring. That is an instruction
    /// delivered as an error after the mistake, which is the shape of the defect this whole control fixes.
    /// </para>
    /// <para>Deliberately shorter than and worded differently from <see cref="Problem"/>'s version of the
    /// same fact: a reader whose described-by list holds both must not hear one sentence twice.</para>
    /// <para><b>AND THE SEVEN FIELDS THAT ALSO LOST THEIR BOXES GET NOTHING LIKE IT, which is a ruling and
    /// not an oversight.</b> This sentence exists because the TMDB id really does have a precondition the
    /// screen would otherwise not state: type into that box while the decision control points elsewhere and
    /// the value is not saved. The record form's other fields have no precondition left -- a typed value
    /// always saves -- so there is no hidden gate to instruct about, which is precisely why
    /// <c>RecordDraft.Franchise</c> has never needed an instruction either. A sentence invented for them
    /// would be a claim on the screen with nothing behind it.</para>
    /// </remarks>
    public string GovernedSentence => GoverningChoice.Length == 0
        ? ""
        : $"Saved only while \"{GoverningChoice}\" is the choice under \"{MatchLegend}\".";

    // NumberStyles.Integer allows surrounding space and a leading sign and nothing else, which is what is
    // wanted: " 550 " is 550 because ids get pasted out of a browser's address bar, while "1.5", "12a" and "-"
    // are refused, and "-5" parses so that the reader's own positivity rule can be the message instead of a
    // vaguer one about shape. InvariantCulture, so a reader whose machine groups digits differently is not
    // offered a format the file cannot hold.
    private int? Read() =>
        int.TryParse(Typed, NumberStyles.Integer, CultureInfo.InvariantCulture, out var value) ? value : null;

    private static string Spell(int value) => value.ToString(CultureInfo.InvariantCulture);
}

/// <summary>One of the owner's own extra fields: a name, a value, and an id that outlives both.</summary>
/// <remarks>
/// <b>The id is synthetic and is created with the row</b> (M12). Keying a repeating row on the loop index makes
/// Blazor recreate every input below a removed one, and keying it on the typed name recreates the input on every
/// keystroke: either way focus drops to the body and the caret is lost mid-word. The id is neither.
/// </remarks>
public sealed class ExtraRow(int id)
{
    public int Id { get; } = id;

    public string Name { get; set; } = string.Empty;

    public string Value { get; set; } = string.Empty;

    /// <summary>Whether this row has been left at least once, which is half of m7's condition.</summary>
    public bool Left { get; set; }

    /// <summary>A row with neither half filled in. Omitted in silence and never an error (C4).</summary>
    public bool Empty => Name.Trim().Length == 0 && Value.Trim().Length == 0;

    /// <summary>
    /// The map the entry writes, or null when there is nothing to write.
    /// </summary>
    /// <remarks>
    /// A NEW dictionary every time, in the rows' own order. The order is the one the file was read in, because
    /// the file is committed and read in a diff (m10), and a fresh instance because <see cref="StoreDraft"/> is
    /// immutable only down to the reference: handing the entry's own dictionary to a form that mutates it would
    /// change the draft under the component that is rendering it.
    /// </remarks>
    public static Dictionary<string, string>? Map(IEnumerable<ExtraRow> rows)
    {
        var map = new Dictionary<string, string>(StringComparer.Ordinal);

        foreach (var row in rows.Where(r => !r.Empty))
            map[row.Name.Trim()] = row.Value.Trim();

        return map.Count == 0 ? null : map;
    }
}

/// <summary>
/// One record being corrected: the eight typed fields, the two members that are NOT fields
/// (<see cref="Hidden"/> and <see cref="Franchise"/>), the shortlist it carries without offering
/// (<see cref="Offered"/>), the owner's extra rows, and the one place that turns all of it back into a
/// <see cref="RecordOverride"/>.
/// </summary>
/// <remarks>
/// <para><b>It is held by <see cref="DraftBook"/> and not by the form</b> (M11). Worklist closes the open row on
/// every debounced query change, so a draft owned by the component would be destroyed 150 ms after one character
/// reached the search box, with no warning and no way back. The book keeps these on the published key, and
/// reopening the row restores this object -- which is also A31's "pre-fill, never re-ask" for the unsaved case.</para>
/// <para><b>Runtime is written on every record and is excluded from the "overrides nothing" judgment</b> (M3).
/// RecordLink.PublishedKeyOf falls back to the sheet echo's runtime, and RuntimeParser.FilmMinutes throws on a
/// bare minute count, so a record saved without a runtime becomes unplaceable. The reader's own test for an
/// empty record is <c>RecordStoreReader.SaysNothing</c>, which compares against <c>new RecordOverride()</c>
/// once a trimmed-empty franchise is set aside (named, not cited by line: this reference rotted once already
/// when the method was extracted and renamed), and an always-written
/// runtime means no record can ever equal that -- hence <see cref="OverridesNothing"/> compares the built record
/// with the runtime the SAVE supplied taken back out and the one he CHOSE left in. What the save supplies is
/// the ROW's own minutes (<see cref="uncorrectedMinutes"/>), which after a build is no longer the same thing as
/// what the catalog publishes. It is <see cref="FieldDraft.AsNumber"/> that tells a typed runtime from an
/// empty box: null exactly when the box is empty. Nulling the
/// runtime unconditionally would read a runtime-only correction as no correction at all -- and the entry that
/// already held one would be deleted, with the page calling it a success.</para>
/// </remarks>
public sealed class RecordDraft
{
    private RecordDraft(MovieRecord movie, RecordOverride? saved, int? rowMinutes)
    {
        var titles = saved?.Titles;
        var uncorrected = rowMinutes ?? movie.Rt;

        TmdbId = FieldDraft.Integer(
            "TMDB id",
            movie.I == 0
                ? "Not overridden. The site has no TMDB match for this record."
                : $"Not overridden. The site uses TMDB id {Spell(movie.I)}.",
            IntegerRule.TmdbId, saved?.TmdbId, resolved: movie.I == 0 ? null : movie.I,
            governedBy: FieldDraft.DecideMatchById,
            relation: "The site uses TMDB id", blank: "No match.");

        DisplayTitle = FieldDraft.Text(
            "display title", $"Not overridden. The site shows \"{movie.T}\".", titles?.Display,
            resolved: movie.T, relation: "The site shows");

        SortTitle = FieldDraft.Text(
            "sort title", $"Not overridden. The site sorts this under \"{movie.Srt ?? movie.T}\".", titles?.Sort,
            resolved: movie.Srt ?? movie.T, relation: "The site sorts this under");

        Year = FieldDraft.Integer(
            "release year",
            movie.Y is { } year
                ? $"Not overridden. The site shows {Spell(year)}."
                : "Not overridden. The site shows no year.",
            IntegerRule.Year, saved?.Year, resolved: movie.Y, relation: "The site shows");

        // M3's exact sentence, because the unchecked state does NOT mean "the pipeline decides" here: the
        // record's own published runtime is written either way, and a sentence saying otherwise would be a lie
        // about the file. See the remarks above for why it has to be written.
        //
        // AND THE PRE-FILL TICKS THE BOX ONLY FOR A RUNTIME HE CHOSE, judged against the ROW's own minutes and
        // never against what the catalog publishes now (n3). Every record the editor writes carries a
        // runtime, so a saved runtime equal to the row's own is the one the save supplied and says nothing:
        // ticking the box for it would show an override he never made. But one build later the catalog
        // PUBLISHES his correction -- MoviePipeline writes over?.Runtime ?? sheetRuntime into Rt and Apply
        // never touches it -- so judging against movie.Rt read his own correction back as the save's own
        // value, left the box clear, and let a bare Save delete the entry. See uncorrectedMinutes.
        Runtime = FieldDraft.Integer(
            "runtime",
            $"Not overridden. Saved as {Spell(movie.Rt)} minutes so this record can still be found after the "
            + "next build.",
            IntegerRule.Runtime, saved?.Runtime == uncorrected ? null : saved?.Runtime,
            unit: " minutes", label: "Runtime in minutes", resolved: uncorrected,

            // "Saved as", FROM THE SENTENCE DIRECTLY ABOVE AND NOT FROM THE OTHER SEVEN. This is the one
            // field of the eight whose relation may not be "The site shows": the runtime is written either
            // way, so a relation saying the site merely shows it is the lie about the file that the comment
            // above forbids, in three words instead of a sentence. Its own sentence contains no such clause
            // to take one from, which is exactly why it reads differently.
            relation: "Saved as");

        Directors = FieldDraft.Text(
            "directors",
            movie.Dir.Length == 0
                ? "Not overridden. The site shows no directors."
                : $"Not overridden. The site shows \"{string.Join(" & ", movie.Dir)}\".",
            saved?.Directors, resolved: string.Join(" & ", movie.Dir), relation: "The site shows");

        AppleGenre = FieldDraft.Text(
            "Apple genre",
            string.IsNullOrWhiteSpace(movie.Ag)
                ? "Not overridden. The site shows no Apple genre."
                : $"Not overridden. The site shows \"{movie.Ag}\".",
            saved?.AppleGenre, resolved: string.IsNullOrWhiteSpace(movie.Ag) ? "" : movie.Ag,
            relation: "The site shows");

        PurchaseInfo = FieldDraft.Text(
            "purchase information",
            string.IsNullOrWhiteSpace(movie.Own)
                ? "Not overridden. The site shows no purchase information."
                : $"Not overridden. The site shows \"{movie.Own}\".",
            saved?.PurchaseInfo, resolved: string.IsNullOrWhiteSpace(movie.Own) ? "" : movie.Own,
            relation: "The site shows");

        // THE SHORTLIST, READ BACK AND NEVER ASKED FOR. The form has no control for one since 2026-12-24, so
        // this is both halves at once: the ids A31 offers as values, and the list Build writes back unchanged
        // (C1). Order preserved, because the file is committed and read in a diff (m10).
        Offered = saved?.Candidates is { Length: > 0 } offered ? [.. offered] : [];

        // The entry's own order, because the file is committed and read in a diff (m10), and copied out
        // key by key rather than handed over: the entry's dictionary is not the form's to mutate.
        if (saved?.Extra is { } extra)
            foreach (var pair in extra)
                Extras.Add(new ExtraRow(nextId++) { Name = pair.Key, Value = pair.Value });

        Fields = [TmdbId, DisplayTitle, SortTitle, Year, Runtime, Directors, AppleGenre, PurchaseInfo];

        // NOT a FieldDraft, and carried here BEFORE any control exists for it. Every other member of this
        // class holds TEXT that may be unparsable, which is what a FieldDraft is for; a flag has no
        // unparsable state. It is pre-filled and written back from the moment the store file can hold it,
        // because the alternative is a save that silently UN-HIDES: the owner can hand-write "hidden": true
        // today, and a draft that did not know the member would rebuild the record without it and drop the
        // one correction he made by hand. The control that sets it comes later; losing the value does not
        // wait for the control.
        Hidden = saved?.Hidden ?? false;

        // NOT a FieldDraft EITHER, and for a reason of its own: see the property's remarks. Pre-filled from
        // the file for the same reason the flag above is -- the owner types this member by hand today, and a
        // draft that did not carry it would rebuild the record without it.
        Franchise = saved?.Franchise ?? string.Empty;

        uncorrectedMinutes = uncorrected;
        loaded = Snapshot();
    }

    /// <summary>What this draft held when it was built, which is what <see cref="Touched"/> compares against.</summary>
    private readonly string loaded;

    /// <summary>
    /// Whether anything in this draft differs from what it was built with: a character typed, an option
    /// pressed, a candidate chosen, an extras row added, removed or filled in.
    /// </summary>
    /// <remarks>
    /// <b>Compared rather than flagged, and that is the whole reason it is trustworthy.</b> A flag set from the
    /// form's own handlers is only ever as complete as the list of handlers someone remembered to touch, and
    /// <see cref="Choose"/> alone writes two properties on the id field while clearing the chooser's held
    /// details. What this answers is used to decide whether the page may REBUILD the drafts behind an open row,
    /// so a path it failed to notice would throw away typing that was never on a screen anywhere else.
    /// <para>
    /// <see cref="FieldDraft.Left"/> is deliberately not in it: being left is where an error is allowed to
    /// appear, not a change to what would be written.
    /// </para>
    /// </remarks>
    public bool Touched => !string.Equals(Snapshot(), loaded, StringComparison.Ordinal);

    /// <summary>
    /// Whether this draft was built holding what <paramref name="other"/> was built holding, whatever has been
    /// typed into either since.
    /// </summary>
    /// <remarks>
    /// The shortlist is compared beside the snapshot: it is in none of the boxes, and <see cref="Build"/> writes
    /// it back, so a draft holding an old one would restore it over the file's.
    /// </remarks>
    public bool BuiltAs(RecordDraft other) =>
        string.Equals(loaded, other.loaded, StringComparison.Ordinal) && Offered.SequenceEqual(other.Offered);

    /// <summary>What the draft holds now, for telling whether anything has been typed since a given moment.</summary>
    public string Holds => Snapshot();

    /// <summary>
    /// Every value a save would read, in one string. The separators are control characters so no name or
    /// typed value can spell one and make two different drafts look alike.
    /// </summary>
    /// <remarks>
    /// The override flag is still in it beside the typed text, and it is not redundant: for seven of the
    /// eight fields it is a reading of that text, but for the TMDB id it is the decision control's own answer,
    /// so pressing "Use the TMDB id I enter below" over an empty box changes this string and nothing else
    /// would notice.
    /// </remarks>
    private string Snapshot() => string.Join(
        '\u001f',
        Fields.Select(f => (f.Overridden ? "1" : "0") + f.Typed)
            .Concat(Extras.Select(r => r.Name + '\u001e' + r.Value))
            // The flag is part of the draft, so it is part of what Touched compares: a save whose only
            // change is this one HAS changed something, and a page reading Touched would otherwise offer
            // nothing to save.
            .Append(Hidden ? "H1" : "H0")
            // UNTRIMMED, and part of this comparison for the flag's reason: a save whose only change is the
            // franchise HAS changed something, and a grant that re-reads the store may not rebuild a draft
            // he has typed a franchise into -- a box holding only spaces included, which is still his caret.
            .Append("F" + Franchise));

    /// <summary>
    /// The runtime this record has with NO correction in it: the row's own minutes, taken from the entry's
    /// sheet echo where there is one and from the published record otherwise. A runtime equal to this says
    /// nothing, whether it was typed or read back out of the file.
    /// </summary>
    /// <remarks>
    /// Both halves read this one value -- the pre-fill above and <see cref="OverridesNothing"/> -- and them
    /// disagreeing about it has been a defect twice. First the box opened clear for a saved 139 while a typed
    /// 139 kept alive an entry that corrects nothing (m1). Then, one build after a runtime-only correction,
    /// <c>MovieRecord.Rt</c> WAS that correction, so both halves read it as the value the save supplies: the
    /// box opened clear, the record was judged to override nothing, and a bare Save deleted the entry and
    /// called it a success. The entry's echo is what tells them apart -- <c>Place</c> writes it once from the
    /// then-published minutes and never rewrites an existing entry's, and for a hand-written entry it is the
    /// sheet's own text. <c>Build</c> still takes the published minutes as a parameter, because that is the
    /// runtime a save WRITES; this is the runtime it is judged against.
    /// </remarks>
    private readonly int uncorrectedMinutes;

    /// <summary>A draft of <paramref name="movie"/>, pre-filled from <paramref name="saved"/> when there is one.</summary>
    /// <param name="rowMinutes">
    /// The row's own runtime in minutes, where something other than the published record still knows it:
    /// the entry's sheet echo. Null takes <c>movie.Rt</c>, which is right for a row with no entry and
    /// wrong for one whose correction a build has since published -- see <see cref="uncorrectedMinutes"/>.
    /// </param>
    public static RecordDraft For(MovieRecord movie, RecordOverride? saved = null, int? rowMinutes = null)
    {
        ArgumentNullException.ThrowIfNull(movie);

        return new RecordDraft(movie, saved, rowMinutes);
    }

    private int nextId;

    /// <summary>
    /// Leave this record out of the published catalog. Settable, because a form writes to it directly:
    /// there is nothing to parse and so nothing to refuse.
    /// </summary>
    public bool Hidden { get; set; }

    /// <summary>
    /// The franchise the owner typed for this film, exactly as it stands in the box. Settable, because a
    /// plain input writes to it directly: there is nothing to parse and so nothing to refuse.
    /// </summary>
    /// <remarks>
    /// <para><b>A PLAIN STRING AND NOT A <see cref="FieldDraft"/>, BECAUSE IT OVERRIDES NOTHING.</b> Every
    /// other value on this form replaces one the pipeline supplies, which is what the input and the state
    /// paragraph beside it are for. TMDB has no franchise field -- it has
    /// <c>belongs_to_collection</c>, which the owner considered and declined as the source, because a
    /// collection is TMDB's grouping and this is his. So there is no value on the other side of an override:
    /// an unset sentence would have no resolved value to name. Set means set and absent means absent.</para>
    /// <para><b>THE PARAGRAPH IS THE WHOLE OF THE DIFFERENCE NOW, and this said otherwise until it was
    /// corrected.</b> It named "the checkbox, the input and the state sentence" as what an override is made
    /// of, argued that a checkbox here "would offer a choice between a value and nothing that an empty box
    /// already expresses", and told the reader not to "tidy it into the triple ... where everything else is
    /// a triple". None of that distinguishes this field any more: the other eight lost their checkboxes on
    /// 2026-12-24 and are overridden by holding a value, so nothing on that form is a triple and the
    /// checkbox argument now applies to the franchise and to the eight alike. What is left is the half that
    /// was always load-bearing -- each of the eight has a published value to name beside it and this has
    /// none -- so a sentence put here would be a claim with nothing behind it. <b>Do not "tidy" one
    /// in.</b></para>
    /// <para>Untrimmed, like <see cref="FieldDraft.Typed"/> and for the same reason -- the caret belongs to
    /// the owner. <see cref="Build"/> is where it is trimmed, and a box holding nothing but spaces is
    /// written as absent rather than as <c>""</c>, which is what the reader and the pipeline both do
    /// with one.</para>
    /// <para>Films only. A series has no such field and the store reader refuses one on a series record;
    /// this form corrects films.</para>
    /// </remarks>
    public string Franchise { get; set; } = string.Empty;

    public FieldDraft TmdbId { get; }
    public FieldDraft DisplayTitle { get; }
    public FieldDraft SortTitle { get; }
    public FieldDraft Year { get; }
    public FieldDraft Runtime { get; }
    public FieldDraft Directors { get; }
    public FieldDraft AppleGenre { get; }
    public FieldDraft PurchaseInfo { get; }

    /// <summary>The eight fields in the order they are rendered, which is the order A43 looks for the first error in.</summary>
    public IReadOnlyList<FieldDraft> Fields { get; }

    public List<ExtraRow> Extras { get; } = [];

    /// <summary>
    /// The candidate ids the file already holds for this record: A31 offers them as values rather than asking
    /// him to retype one, and <see cref="Build"/> writes them back where he decides no id.
    /// </summary>
    /// <remarks>
    /// <para><b>ONE MEMBER FOR BOTH JOBS, because they are one fact.</b> The form has no control that can
    /// write a shortlist since 2026-12-24 -- the owner does not keep them -- so the only way a record has one
    /// is that somebody wrote it into <c>record-store.json</c> by hand. That list is what the per-candidate
    /// radios offer and it is what a save must not quietly drop (C1). A second copy of it would be a second
    /// thing to keep in step.</para>
    /// <para><b>IT IS NOT PART OF THE DECISION (C3).</b> <see cref="Decided"/> reads the id field alone, so a
    /// record holding candidates opens with "Leave it to the build" checked rather than with no radio checked
    /// at all, which in a two-option group would be a 4.1.2 defect nobody would meet until they opened such a
    /// record. What these ids ARE part of is <see cref="IsOffered"/>, which only decides whether a value needs
    /// setting aside -- a different question from which option is chosen.</para>
    /// </remarks>
    public IReadOnlyList<int> Offered { get; }

    /// <summary>
    /// The ids the lookup panel is currently showing as search results. Written by
    /// <c>RecordLookup.razor</c>, on the one arm where a search succeeded, and cleared by that same component
    /// on every other outcome and when the row closes.
    /// <para><b>Its lifetime is the point, and it is shorter than this object's.</b> The draft is kept per
    /// published key for the life of the page, while the radios go with the panel, so "the panel showed these
    /// a moment ago" is NOT the same as "a radio exists for these now". Whenever the rendered results go, this
    /// must go with them, or <see cref="IsOffered"/> swears a radio can hand back an id that no radio holds.
    /// The damage is not a missing prefill but a wrong one: <see cref="SetAside"/> declines to save the id he
    /// typed, <see cref="AnIdForTheGenericOption"/> then returns an OLDER <c>setAsideId</c>, and that is what
    /// lands in the box -- he types 807 and gets 603, saved as an override at <c>confidence = 1d</c> that no
    /// later rule may withdraw.</para>
    /// </summary>
    /// <remarks>
    /// <para><b>Why it exists.</b> The panel gives each result a radio of its own, as the chooser already
    /// does for <see cref="Offered"/>, and radios select as the arrow key traverses them. So arrowing across
    /// two results runs <see cref="Choose"/> twice, and without this list the second call sets aside the FIRST
    /// RESULT'S id as though he had typed it -- the id he really typed is gone by the second step. SC 3.3.7.</para>
    /// <para><b>What reads it: <see cref="IsOffered"/>, and through it both of that method's callers.</b>
    /// <see cref="SetAside"/> is one. <see cref="AnIdForTheGenericOption"/> is the other, and the exclusion
    /// belongs there for the reason its own remark gives -- a value a radio already exists for would check
    /// that radio instead of the one he pressed.</para>
    /// <para><b>What deliberately does not: <see cref="ChoseOwnId"/>.</b> A result id sits in the GENERIC id
    /// box, because the panel's radios are their own group, so that radio is the only control holding the
    /// value and it has to stay checked. Widening <c>ChoseOwnId</c> to read this compiles and breaks nothing
    /// else, which is why <c>AResultIdStillCountsAsHisOwnId</c> exists to fail when someone tries.</para>
    /// </remarks>
    public IReadOnlyList<int> Found { get; set; } = [];

    /// <summary>
    /// The details fetched for the id currently chosen from the search results, ready to be written into the
    /// enrich cache, or null when none were fetched or the fetch failed.
    /// </summary>
    /// <remarks>
    /// <b>It belongs to the CHOICE, so it dies with the choice.</b> <see cref="Choose"/> clears it, as does a
    /// decision that leaves no id chosen, and the lookup panel's fetch refills it only if the id it fetched is
    /// still the one chosen. A payload held for an id no radio holds is the same defect
    /// <see cref="Found"/> had: the save would write a cache payload for a film he is no longer pointing at,
    /// under a file name taken from the id he is, and the pipeline would serve it for 150 days.
    /// <para>Null is the ordinary state. A match he typed by hand under the generic option never fetched
    /// anything, and the save must say nothing about a payload in that case rather than report a failure.</para>
    /// <para>Typing in the id box does not clear it, because that edit is a field write and not a decision.
    /// Whoever writes the payload must therefore check that its film id is the id being saved.</para>
    /// </remarks>
    public StoredMovie? Details { get; set; }

    /// <summary>
    /// The payload a save may write: <see cref="Details"/> where the film it holds is the film the id field
    /// WRITES, and null otherwise. Typing in the id box does not clear <see cref="Details"/>, so a draft can
    /// hold 550's payload while saving 807; writing it would publish the wrong film's runtime, genres, overview
    /// and cast for the whole refresh window. Compared against the number the id field writes and never against
    /// the id the lookup chose, because the field is what reaches the store.
    /// </summary>
    public StoredMovie? DetailsToCache =>
        Details is { Movie: { } film } held && TmdbId.AsNumber == film.Id ? held : null;

    /// <summary>Whether Save has been pressed on this draft, which is the other half of m7's condition.</summary>
    public bool SaveAttempted { get; set; }

    // ============================================================ the problems

    /// <summary>
    /// What is wrong with one field, which for every field this form renders is that field's own rule.
    /// </summary>
    /// <remarks>
    /// <para><b>IT HELD ONE RULE THAT BELONGED TO NO SINGLE FIELD, and that rule went with the shortlist.</b>
    /// A record may not assert a TMDB id and a candidate list at once -- they mean opposite things, an id is a
    /// decision and candidates are the absence of one -- and the reader refuses the pair
    /// (RecordStoreReader.cs:478). While this form had a candidates field the pair was representable in
    /// memory, so refusing it here made it a field error with a message and a focus move rather than an
    /// operation-level sentence about a record he cannot see. The form has no candidates field now, and
    /// <see cref="Build"/> writes the shortlist it carries ONLY where no id is written, so the pair cannot be
    /// built at all and there is nothing left for this method to refuse.</para>
    /// <para>It stays as the one place the markup asks about a field's problem, rather than the markup asking
    /// the field directly: that is where a record-level rule would go if one ever came back, and the form's
    /// error paragraph, <see cref="AnyProblem"/> and <see cref="ShowProblem(FieldDraft)"/> all read through
    /// it.</para>
    /// </remarks>
    public string? ProblemFor(FieldDraft field)
    {
        ArgumentNullException.ThrowIfNull(field);

        return field.Problem;
    }

    /// <summary>What is wrong with one extras row, reported on its NAME input (C4).</summary>
    /// <remarks>
    /// <c>RecordOverride.Extra</c> is a <c>Dictionary</c>, so two rows with one name throw
    /// <c>ArgumentException</c> from a path no save handler catches, reaching the host page's error bar -- which
    /// carries an assertive role of its own -- on a save that reports nothing actionable. The reader cannot
    /// check it either, because a JSON object cannot express a duplicate key. So it is refused here, on the
    /// LATER row, which is the one he just typed.
    /// </remarks>
    public string? ProblemFor(ExtraRow row)
    {
        ArgumentNullException.ThrowIfNull(row);

        if (row.Empty) return null;

        if (row.Name.Trim().Length == 0)
            return "Give this field a name, or clear its value. The name is what the site would show.";

        foreach (var earlier in Extras)
        {
            if (ReferenceEquals(earlier, row)) break;
            if (!earlier.Empty && string.Equals(earlier.Name.Trim(), row.Name.Trim(), StringComparison.Ordinal))
                return $"Another field above is already called \"{row.Name.Trim()}\". Give each extra field its "
                       + "own name.";
        }

        return null;
    }

    /// <summary>Whether anything at all is wrong, which is what blocks a save (A43).</summary>
    public bool AnyProblem =>
        Fields.Any(f => ProblemFor(f) is not null) || Extras.Any(r => ProblemFor(r) is not null);

    /// <summary>
    /// Whether a field's error is SHOWN yet. m7: on blur and on Save, never per keystroke -- an error
    /// paragraph appearing and vanishing under the box on every character is noise he cannot stop, and a
    /// freshly ticked override would otherwise announce an error he has not made yet.
    /// </summary>
    /// <remarks>
    /// This governed an <c>aria-invalid</c> on the box as well until that attribute came off the form's
    /// Fluent boxes on 2026-12-24, for the reason written beside the markup: it sat on a roleless host in
    /// front of a shadow input and the 5.1.0 element has no such property, so it announced nothing. The
    /// paragraph is the whole of what this predicate governs now.
    /// </remarks>
    public bool ShowProblem(FieldDraft field) =>
        (SaveAttempted || field.Left) && ProblemFor(field) is not null;

    public bool ShowProblem(ExtraRow row) =>
        (SaveAttempted || row.Left) && ProblemFor(row) is not null;

    // ============================================================ the extras rows and the chooser

    /// <summary>Adds a row and hands it back, so the caller can put focus in it (A30).</summary>
    public ExtraRow AddExtra()
    {
        var row = new ExtraRow(nextId++);
        Extras.Add(row);
        return row;
    }

    /// <summary>The row focus goes to after <paramref name="row"/> is removed, or null for the Add button (A30).</summary>
    public ExtraRow? RemoveExtra(ExtraRow row)
    {
        ArgumentNullException.ThrowIfNull(row);

        var at = Extras.IndexOf(row);
        if (at < 0) return null;

        Extras.RemoveAt(at);
        return at < Extras.Count ? Extras[at] : null;
    }

    /// <summary>Whether the decision control's radio for <paramref name="id"/> is the one checked.</summary>
    public bool Chose(int id) => Decided == MatchDecision.Id && TmdbId.AsNumber == id;

    /// <summary>
    /// Whether <see cref="FieldDraft.DecideMatchById"/> -- the option that stands for whatever he types rather
    /// than for an offered candidate -- is the radio that is checked.
    /// </summary>
    /// <remarks>
    /// It is the id decision MINUS the offered candidates, each of which has a radio of its own: without that
    /// subtraction, choosing "Use 807" would leave two radios in one group checked, which is not a state the
    /// platform can even show. Typing over a chosen candidate's id moves the check here, which is accurate --
    /// the value is no longer that candidate's.
    /// </remarks>
    public bool ChoseOwnId => Decided == MatchDecision.Id && !Offered.Any(Chose);

    /// <summary>Whether the build is left to match this record itself, which is the untouched state.</summary>
    public bool LeftAlone => Decided == MatchDecision.Alone;

    // ============================================================ the match decision

    /// <summary>
    /// What the owner has decided about the match. ONE choice and not a set of booleans, which is the whole
    /// point: the options mean mutually exclusive things and an enum cannot hold two of them.
    /// </summary>
    /// <remarks>
    /// There was a third member, <c>Shortlist</c>, for the option that kept a list of ids and decided nothing.
    /// It meant the opposite of <see cref="Id"/> -- an id is a decision, a shortlist is the absence of one --
    /// and keeping that exclusion out of the owner's head was this enum's first job. The option is gone and so
    /// is the member; what remains is still a choice and still not a checkbox, for the reason the option
    /// constants' own remarks give.
    /// </remarks>
    public enum MatchDecision
    {
        /// <summary>The id field not overridden: the build matches this record however it would have.</summary>
        Alone,

        /// <summary>The id decides the match.</summary>
        Id,
    }

    /// <summary>
    /// The decision the Match field currently expresses, derived from its <c>Overridden</c> reading and stored
    /// nowhere, so there is no second piece of state to drift. Every radio's checked state in the decision
    /// control is a reading of this one property.
    /// </summary>
    /// <remarks>
    /// <para><b>NOT NULLABLE ANY MORE, AND THAT IS THE SHORTLIST'S DOING.</b> This used to report null for the
    /// one state no press could reach -- both Match fields overridden at once -- because null leaves every
    /// radio in the group unchecked, which made every one of them a live press that could clear the state.
    /// With one governed field there is no pair to be in, so the property is total and the group always has
    /// exactly one radio checked. A nullable reading would now be a state nothing can produce, offered to
    /// markup that would render an unchecked two-option group for it.</para>
    /// <para><b>A SHORTLIST THE FILE HOLDS IS NOT CONSULTED HERE (C3), deliberately.</b>
    /// <see cref="Offered"/> carries one through a save untouched, and if that list reached this property a
    /// hand-written shortlist record would open with no radio checked at all -- a 4.1.2 defect in a group of
    /// two, invisible until somebody opened such a record. The pass-through is data; this is the decision.</para>
    /// </remarks>
    public MatchDecision Decided => TmdbId.Overridden ? MatchDecision.Id : MatchDecision.Alone;

    /// <summary>
    /// Make a decision. Writes the id field's claim every time, so the control and the field cannot disagree
    /// about which option is checked.
    /// </summary>
    /// <remarks>
    /// The text is cleared off the field when it stops being overridden, for the reason <see cref="Choose"/>
    /// gives: a value sitting in a field the decision control does not save is a value that would be dropped,
    /// which this type reports as a field error -- and it would be an error he did not make. What it is set
    /// aside into first is <see cref="SetAside"/>'s business.
    /// </remarks>
    public void Decide(MatchDecision decision)
    {
        switch (decision)
        {
            case MatchDecision.Id:
                // READ BEFORE ANYTHING IS WRITTEN. Whether one of the offered candidates currently owns the
                // value is what makes this press mean "a box of my own" rather than nothing at all.
                var candidateOwnsIt = Offered.Any(Chose);

                SetAside();
                TmdbId.Claimed = true;

                // THE PRESS HAS TO CHANGE THE MODEL, or the browser's own check move stands with nothing
                // behind it. Pressing this option while "Use 807" is the checked radio would otherwise set
                // a boolean that is already set: the render tree would be identical, Blazor would emit no
                // DOM edit, and the group would show this option checked while Chose(807) still read true.
                // A reader hears the announcement for one option and a later re-read reports another.
                //
                // AND NOT OTHERWISE. A box already holding an id of his own means this option is already the
                // checked one, so its press fires nothing and this line is unreachable. Writing
                // unconditionally would overwrite that id with a prefill, which is the loss SetAside exists
                // to prevent.
                if (candidateOwnsIt || TmdbId.Typed.Trim().Length == 0)
                    TmdbId.Typed = AnIdForTheGenericOption();

                return;

            default:
                Details = null;   // no id is chosen any more, so nothing is held for one
                SetAside();
                TmdbId.Claimed = false;
                TmdbId.Typed = string.Empty;
                return;
        }
    }

    // ============================================================ what a press must not destroy

    private string setAsideId = "";

    /// <summary>
    /// Keeps what is in the Match box before a press empties it.
    /// </summary>
    /// <remarks>
    /// <para><b>SC 3.3.7 Redundant Entry, and it is arrow keys that make it bite.</b> A radio group selects
    /// as it traverses, so a keyboard reader who arrows down the options to READ them runs every handler on
    /// the way past -- and <see cref="MatchDecision.Alone"/> empties the box. Arrowing back is not an undo
    /// unless the text was kept: an id he had just typed would otherwise be gone with nothing to recover it
    /// from. The override checkbox this control replaced never did that: unticking left the text where it
    /// was, which is why the hazard arrived with the radio group and not before it. (That checkbox and its
    /// <c>Tick</c> handler are gone -- the last of them on 2026-12-25 -- so the comparison is history now
    /// rather than a cross-reference, and it is kept because it is WHY this method exists.)</para>
    /// <para><b>Not a second piece of decision state.</b> <see cref="Decided"/> derives from the id field
    /// alone and nothing reads this string to decide anything; it holds text so it can be offered back, which
    /// is why <c>Touched</c> -- a snapshot of Overridden and Typed -- is unaffected by it.</para>
    /// <para>It was two strings while the shortlist existed, and the shortlist's half was the one with teeth:
    /// <see cref="Choose"/> refilled that box from <see cref="Offered"/>, which on a record's first correction
    /// is empty, so arrowing past the option really did lose a list he had typed. The id's half has a weaker
    /// fallback that is not nothing -- the value the site already shows -- and this is what gives it priority
    /// over that.</para>
    /// </remarks>
    private void SetAside()
    {
        // An id a RADIO ALREADY EXISTS FOR is never set aside: it is one press away and was never typed.
        // Keeping it would overwrite the id he really did type -- arrow past "Use 807" once and the 550 he
        // entered would be replaced by an 807 the group can hand back for free. IsOffered answers for both
        // kinds of radio, the saved candidates in Offered and the search results in Found.
        if (TmdbId.Typed.Trim().Length > 0 && !IsOffered(TmdbId.Typed)) setAsideId = TmdbId.Typed;
    }

    /// <summary>
    /// What the generic id option puts in an empty box: what he typed before a press took it away, else the
    /// value the site already shows, else nothing.
    /// </summary>
    /// <remarks>
    /// Prefilling at all was the override checkbox's rule and the reason is its reason -- the value he means
    /// to change is nearly always the one already there, and an empty box asks him to retype it. With the
    /// last of those boxes gone on 2026-12-25 this is the ONLY prefill left in the editor, and
    /// <c>FieldDraft.Relation</c> and <c>FieldDraft.Blank</c> now argue their own existence against this
    /// route rather than against that one. The exclusion is this control's own: a value one of the OFFERED
    /// ids, or one of the search results in Found, already has a radio for would check that radio instead of
    /// the one he pressed, so it is not offered here.
    /// </remarks>
    private string AnIdForTheGenericOption()
    {
        foreach (var text in new[] { setAsideId, TmdbId.Resolved })
            if (text.Trim().Length > 0 && !IsOffered(text))
                return text;

        return string.Empty;
    }

    private bool IsOffered(string text) =>
        int.TryParse(text.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var id)
        && (Offered.Contains(id) || Found.Contains(id));

    /// <summary>
    /// A31's chooser: an id decides the match, and the radio that carries it is the announcement. It writes
    /// the id field rather than adding a second piece of state, so the checked radio and the value cannot
    /// disagree.
    /// </summary>
    /// <remarks>
    /// <para>It takes an <c>int</c> and not an <c>int?</c> now. Null used to mean "keep the whole shortlist",
    /// which was the one call that wrote the OTHER field; with no shortlist to keep there is nothing for a
    /// null to mean, and an arm that cannot be reached is an arm a reader has to work out the deadness of.
    /// Leaving the match to the build is <see cref="Decide"/> with <see cref="MatchDecision.Alone"/>, which
    /// is what it always was.</para>
    /// <para>The id is set aside first, because this is reachable by arrowing across the per-candidate radios
    /// and a value overwritten on the way past is the redundant entry SC 3.3.7 forbids.</para>
    /// </remarks>
    public void Choose(int id)
    {
        // Before SetAside runs: a choose that fails midway must not leave the previous film's payload behind.
        Details = null;
        SetAside();

        TmdbId.Claimed = true;
        TmdbId.Typed = Spell(id);
    }

    // ============================================================ what gets written

    /// <summary>
    /// The record this draft would write. EVERY MEMBER OF <see cref="RecordOverride"/> IS NAMED BELOW, and
    /// one left out takes its default on every build -- null for the eleven nullable members, and
    /// <c>false</c> for <see cref="RecordOverride.Hidden"/>, which is a non-nullable <c>bool</c> and carries
    /// a paragraph of its own on that record saying why. That is how the franchise was stripped from every
    /// film saved through this form, and how a franchise-only entry came to compare equal to an empty
    /// record and be deleted whole by <see cref="OverridesNothing"/>. Adding a member to that record means
    /// adding it here, and FieldDraftTests' AMemberAddedToRecordOverrideCannotBeLeftOutOfBuildUnnoticed is
    /// what goes red until someone does: it reads that record's primary constructor, so the omission is
    /// caught by a test rather than left to this sentence to prevent.
    /// <paramref name="publishedMinutes"/> is the record's own
    /// <c>MovieRecord.Rt</c> and is used whenever the runtime field overrides nothing, so a runtime is always
    /// present: see the remarks on this type for why that is not a convenience.
    /// </summary>
    /// <param name="publishedKey">
    /// The record's own <c>MovieRecord.K</c> -- the key the PREVIOUS build published for it, straight out of
    /// movies.json. Not a form field and never typed: it is evidence of what happened, and the whole reason
    /// the member exists is that a key derived from the store moves when a correction asserts an id.
    /// <para>Null only from <see cref="OverridesNothing"/>, which asks what this draft CORRECTS. The key
    /// corrects nothing, so counting it there would make every draft look like a correction and no entry
    /// would ever be removed.</para>
    /// </param>
    public RecordOverride Build(int publishedMinutes, string? publishedKey) => new(
        TmdbId: TmdbId.AsNumber,

        // C1. THE FORM CANNOT WRITE A SHORTLIST AND MUST NOT DELETE ONE. No control on it has produced
        // candidates since 2026-12-24, but the format still holds them and the owner hand-edits the file, so
        // the list this draft was built with is written straight back: taking the field away without this line
        // would have written null here on every save, and any record already holding candidates would have
        // lost them the next time he corrected something else about it, with nothing said anywhere.
        //
        // AND IT GIVES WAY TO AN ID, which is not a loss but the decision itself. The reader refuses a record
        // that sets both (RecordStoreReader.cs:478) -- they mean opposite things, an id is a decision and
        // candidates are the absence of one -- so a shortlist written beside an asserted id would make the
        // save throw where he cannot see it. Choosing one of the ids a shortlist offers IS resolving that
        // shortlist, which is what the old control did when it cleared the field, and what the save's own
        // outcome sentence tells him to do.
        Candidates: TmdbId.AsNumber is null && Offered.Count > 0 ? [.. Offered] : null,

        Runtime: Runtime.AsNumber ?? publishedMinutes,
        Titles: DisplayTitle.AsText is null && SortTitle.AsText is null
            ? null
            : new TitleSet(DisplayTitle.AsText, SortTitle.AsText),
        Year: Year.AsNumber,
        Directors: Directors.AsText,
        AppleGenre: AppleGenre.AsText,
        PurchaseInfo: PurchaseInfo.AsText,
        PublishedKey: publishedKey,

        // TRIMMED HERE, AND ABSENT WHERE IT TRIMS TO NOTHING, which is what the reader and the pipeline both
        // make of a blank one: RecordStoreReader.SaysNothing sets a trimmed-empty franchise aside before it
        // compares with the empty record, and MoviePipeline publishes null for one. A box of spaces saved as
        // "" would be a value by this form's reckoning and nothing by theirs.
        Franchise: Franchise.Trim() is { Length: > 0 } named ? named : null,
        Extra: ExtraRow.Map(Extras),
        Hidden: Hidden);

    /// <summary>
    /// Whether this draft corrects nothing, which is the page's cue to remove the entry rather than write one
    /// that says nothing. The reader's own test, with the runtime the save writes for him taken back out and
    /// the runtime he CHOSE left in (M3): a runtime-only override is a correction the reader keeps.
    /// </summary>
    /// <remarks>
    /// "Chose" and not "typed", which is m1's correction. The runtime the save supplies is the row's own
    /// minutes, so a value equal to those says the same nothing however it got into the box -- and
    /// <see cref="For"/> refuses to tick the box for it when it comes back out of the file. The two halves
    /// judge one value and must judge it alike, and that value is <see cref="uncorrectedMinutes"/> and not
    /// what the catalog publishes today: a build publishes a runtime correction into <c>Rt</c>, after which
    /// measuring against <c>Rt</c> deletes the very entry that holds it.
    /// </remarks>
    public bool OverridesNothing =>
        (Build(1, null) with { Runtime = Runtime.AsNumber == uncorrectedMinutes ? null : Runtime.AsNumber })
        == new RecordOverride();
    private static string Spell(int value) => value.ToString(CultureInfo.InvariantCulture);
}
