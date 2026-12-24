using System.Globalization;
using MovieLibrary.Core.Caching;
using MovieLibrary.Core.Models;
using MovieLibrary.Core.Store;

namespace MovieLibrary.Web.Editor.Store;

/// <summary>
/// How many states one field can be in, which the type system decides and not the form.
/// </summary>
/// <remarks>
/// A27 asks for three states on every field -- unset, set to empty, set to a value -- and the store's own types
/// allow three for only five of them. <see cref="Text"/> is the <c>string?</c> case, where <c>""</c> is a value
/// the reader accepts and so a real third state. <see cref="Integer"/> is <c>int?</c>, which has no empty, so
/// "overridden to empty" is unreachable and a sentence for it would describe a state that cannot happen.
/// <see cref="Candidates"/> is <c>int[]?</c>, and the reader rejects an empty list outright
/// (RecordStoreReader.cs:262), so it has two states for the same reason.
/// </remarks>
public enum FieldShape
{
    Text,
    Integer,
    Candidates,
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
    public static IntegerRule TmdbId { get; } = new(
        "Enter a whole number, for example 550.", 1, int.MaxValue,
        "Enter a TMDB id of 1 or more. To say there is no match at all, choose a different option under \""
        + FieldDraft.MatchLegend + "\" instead.");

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
/// <para><b>The three parts of A27 are one object.</b> The checkbox ("the pipeline decides" when it is clear),
/// the input, and the sentence are a single state, and splitting them across the component is how two of them
/// end up disagreeing. With CSS off the three states are still distinguishable, because the sentence says which
/// one it is in words -- never a placeholder (not a value, no contrast guarantee, gone on the first keystroke)
/// and never <c>opacity</c> or a muted class (opacity turns axe's color-contrast INCOMPLETE).</para>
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

    /// <summary>The field's name as the owner reads it, and the second half of the checkbox's label.</summary>
    public string Name { get; }

    /// <summary>
    /// The value input's own visible caption, which is deliberately not the checkbox's label: two controls
    /// sharing an accessible name is the duplicate the form's own test forbids (A29).
    /// </summary>
    public string Label { get; }

    public FieldShape Shape { get; }

    /// <summary>The whole sentence for the unset state, naming the value the site shows (M5).</summary>
    public string Unset { get; }

    /// <summary>What a number in this field is counted in, included in the overridden sentence, or empty.</summary>
    public string Unit { get; }

    /// <summary>Whether this field overrides the pipeline at all. Clear means the member is omitted.</summary>
    public bool Overridden { get; set; }

    /// <summary>Exactly what is in the box, untrimmed: the caret belongs to the owner and not to this type.</summary>
    public string Typed { get; set; } = string.Empty;

    /// <summary>Whether the field has been left at least once, which is half of m7's condition.</summary>
    public bool Left { get; set; }

    /// <summary>A27's checkbox label. "Override" first, so a reader hears what the box does before which field.</summary>
    public string OverrideLabel => $"Override {Name}";

    /// <summary>
    /// The decision control's option that sets this field's <see cref="Overridden"/>, or empty when the field
    /// carries its own override checkbox. Set for the two Match fields, which have no checkbox of their own.
    /// </summary>
    /// <remarks>
    /// This exists so <see cref="Problem"/> can name the control that actually governs the field. A field
    /// error that says "tick the box" beside a field with no box is an instruction he cannot carry out, which
    /// is worse than no error at all: SC 3.3.3 asks the suggestion to be one, not just to exist.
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
    /// THE FIRST WORDS ARE LOAD-BEARING and a test holds them apart. "Override TMDB id" and "Override
    /// candidate ids" -- the two checkboxes these replace -- shared theirs, sat one above the other and meant
    /// opposite things, which is how the owner came to tick one meaning the other. "Use" is shared on purpose
    /// by <see cref="DecideMatchById"/> and the per-candidate "Use 807" options, because those really are the
    /// same kind of thing: both decide the match by an id.
    /// </remarks>
    internal const string LeaveMatchAlone = "Leave it to the build";

    /// <inheritdoc cref="LeaveMatchAlone"/>
    internal const string DecideMatchById = "Use the TMDB id I enter below";

    /// <inheritdoc cref="LeaveMatchAlone"/>
    internal const string KeepShortlist = "Keep a shortlist, and publish no match";

    /// <summary>
    /// What choosing <see cref="LeaveMatchAlone"/> COSTS and what it does to the two fields, said before the
    /// press. The only option that takes text away, and the only one whose request cost is said nowhere else.
    /// </summary>
    /// <remarks>
    /// <para><see cref="KeepShortlist"/> gets no description of its own on purpose: the paragraph directly
    /// beneath it is visible in reading order, met once there by any reader and skippable by any reader.
    /// Ninety words on a radio would be re-read on every arrival in a group where the key that would cut the
    /// speech off is also the key that changes the selection. It is on NO described-by at all since the Fluent
    /// conversion -- the candidates box is a <c>FluentTextInput</c> and carries none -- which
    /// <c>RecordFormTests</c> asserts on purpose, so SC 3.3.2 is met for that radio by the visible paragraph
    /// alone and halving it would remove half of the only channel the criterion is met through.</para>
    /// <para><b>"comes back if you return TO THE OPTION THAT SAVES IT" keeps its antecedent.</b> This is a
    /// promise about recovering typed data, and truncated to "comes back if you return" it does not say return
    /// WHERE: to the option, to the row, or to the form.</para>
    /// <para><b>THE SEARCH CLAUSE IS BACK IN THE VISIBLE HALF, AND THE RESTATED ONE IS GONE RATHER THAN
    /// MOVED.</b> The whole first sentence -- "The next build matches this record however it would have, and
    /// searches for a match if it needs to." -- went into the disclosure at the foot of the form on one
    /// stated ground: that it restates the radio's own accessible name. That holds for "matches this record
    /// however it would have", which "Leave it to the build" does say again. It does NOT hold for the search,
    /// which is a different fact and says the build may spend a TMDB request on this record. Nothing in the
    /// name carries that and nothing else on the screen said it -- while the option beside it states in
    /// VISIBLE text that it "spends no TMDB request searching for what you have already seen"
    /// (<see cref="DecidesNoMatch"/>). So the two options' costs were stated asymmetrically and the one that
    /// costs a request was the one that had gone quiet, on a project where the TMDB budget is the owner's
    /// own. The cost is said here again, in fourteen words of the density win; the clause the NAME carries
    /// was deleted instead of moved back, and since it was the whole of this option's disclosure row, that
    /// row went with it. So this is the only control on the form whose description was SPLIT and whose moved
    /// half then went away rather than landing in the disclosure -- <see cref="KeepShortlist"/> has a visible
    /// description and no row of its own either, but that description was never split.</para>
    /// </remarks>
    internal const string AloneCost =
        "The next build searches for a match for this record if it needs to. Anything typed into the two "
        + "boxes below is set aside, and comes back if you return to the option that saves it.";

    /// <summary>
    /// What the site shows for this field with no correction in it, as text, ready to be typed over. Empty
    /// where the site shows nothing, and empty for a shortlist, which has no resolved value to show.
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
    /// PER FIELD rather than once as a column heading, because the relation is not the same for all nine --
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
    /// first four words assert the opposite of the thing the row exists for. It also produced "Kept for this
    /// record None kept." on the shortlist in EVERY render, because <see cref="Candidates"/> takes no
    /// resolved value and so never leaves this arm, and "The site shows None." on the Apple genre and the
    /// purchase information wherever the catalog has neither.
    /// So the relation is absent in that arm and the blank word stands alone: "No match.", "None kept." and
    /// "None." are each already a sentence, which is why <see cref="Blank"/> was written in sentences. The
    /// blank case still SPEAKS -- silence there would be the worse defect, and it is why this is an empty
    /// relation rather than an empty paragraph.</para>
    /// <para><b>ONE MEMBER AND NOT TWO.</b> A stored wording beside a spoken one would leave the markup a
    /// choice between them, and rendering the wrong one is the whole of what this arm exists to prevent. The
    /// wording is therefore private and this is the only reading of it anything has.</para>
    /// <para><b>A NEW MEMBER AND NOT A SECOND READING OF <see cref="Resolved"/>, BECAUSE OF <see cref="Tick"/>.</b>
    /// Tick copies Resolved straight into <see cref="Typed"/>, so a string written for a reader that reached
    /// Resolved would be typed into the box and written into record-store.json the next time the owner ticks
    /// an override. Resolved stays the bare value the file can hold; this and <see cref="Blank"/> say how to
    /// read it, and neither is ever copied into a box.</para>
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
    /// <para><b>Because a bare value cannot carry the negative.</b> Five of the nine fields resolve to
    /// nothing in the ordinary case -- a shortlist always, a TMDB id wherever there is no match, and
    /// directors, Apple genre and purchase information wherever the catalog has none -- and for those last
    /// three the <see cref="Unset"/> sentence is the only copy of that fact anywhere on the screen. An empty
    /// cell beside the box would delete "shows no directors" rather than shorten it.</para>
    /// <para><see cref="NoValue"/> for most of them, and its own word where the sentence means something
    /// more particular: a record with no match and a shortlist keeping nothing are different absences.</para>
    /// <para>New rather than folded into <see cref="Resolved"/> for <see cref="Relation"/>'s reason -- Tick
    /// would type "None." into the box and the next Save would write it.</para>
    /// </remarks>
    public string Blank { get; private init; } = NoValue;

    /// <summary>
    /// The short value to show for this field with no correction in it: <see cref="Resolved"/> with its
    /// <see cref="Unit"/>, or <see cref="Blank"/> where there is none. NEVER EMPTY.
    /// </summary>
    /// <remarks>
    /// The unit is added HERE and not in <see cref="Resolved"/>, which is <see cref="Tick"/>'s reason once
    /// more: the sentence says "139 minutes" and a one-line row has to show that, while "139 minutes" in the
    /// runtime box is not a whole number and this type's own rule would refuse it.
    /// </remarks>
    public string ShortValue => Resolved.Length == 0 ? Blank : Resolved + Unit;

    /// <summary>
    /// The word for no value at all. The same one <c>RecordForm.FranchiseTold</c> already shows for an unset
    /// franchise, so the screen has ONE word for nothing rather than two.
    /// </summary>
    private const string NoValue = "None.";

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
        if (saved is not null) { field.Overridden = true; field.Typed = saved; }
        return field;
    }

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

        if (saved is { } value) { field.Overridden = true; field.Typed = Spell(value); }
        return field;
    }

    public static FieldDraft Candidates(
        string name, string unset, int[]? saved = null, string? label = null, string governedBy = "",
        string relation = "", string blank = NoValue)
    {
        var field = new FieldDraft(name, label, FieldShape.Candidates, unset, string.Empty, null)
        {
            GoverningChoice = governedBy,
            RelationWording = relation,
            Blank = blank,
        };
        if (saved is { Length: > 0 }) { field.Overridden = true; field.Typed = Join(saved); }
        return field;
    }

    /// <summary>
    /// Ticks or clears the override box, and on the way IN fills an empty box with
    /// <see cref="Resolved"/>.
    /// </summary>
    /// <remarks>
    /// <b>Because the value he means to change is nearly always the one already there.</b> An empty box asked
    /// him to retype a directors list to correct one name in it, and the value was only ever in a sentence
    /// beside the box -- never a placeholder, which is not a value and vanishes on the first keystroke.
    /// <para>
    /// ONLY WHILE THE BOX IS EMPTY, so re-ticking a box he has typed into hands back what he typed rather than
    /// the pipeline's value, and clearing it is still a value: "Overridden to empty." is what A27 is for, and
    /// unticking leaves the text alone exactly as it did before.
    /// </para>
    /// <para>
    /// A prefilled value that is never edited writes an override equal to what the site already shows, and the
    /// save judges such a record to correct NOTHING and removes its entry, reporting that the file already
    /// says this. That is the honest answer -- an entry that changes nothing is a line in a committed file
    /// that says nothing -- and it is why the fill is the resolved value rather than a guess at one.
    /// </para>
    /// </remarks>
    public void Tick(bool on)
    {
        Overridden = on;
        if (on && Typed.Length == 0) Typed = Resolved;
    }

    // ============================================================ what the field contributes

    /// <summary>
    /// The string this field writes, or null when it writes nothing. Empty is a VALUE and not an omission: it is
    /// the whole point of A27, and the reader accepts it.
    /// </summary>
    public string? AsText => Shape == FieldShape.Text && Overridden ? Typed.Trim() : null;

    /// <summary>The number this field writes, or null when it writes nothing or what is typed is unusable.</summary>
    public int? AsNumber =>
        Shape == FieldShape.Integer && Overridden && Read() is { } number ? number : null;

    /// <summary>The ids this field writes, or null. Never an empty array: the reader refuses one.</summary>
    public int[]? AsList =>
        Shape == FieldShape.Candidates && Overridden && ReadList() is { Length: > 0 } ids ? ids : null;

    // ============================================================ the sentence and the problem

    /// <summary>
    /// Which state the field is in, in words. A27's third part.
    /// </summary>
    /// <remarks>
    /// <b>WHERE THIS IS RENDERED NOW DIFFERS BY SCREEN, and the summary stated only one screen's answer as
    /// though it were both.</b> It read "referenced by the input's own <c>aria-describedby</c>, and the only
    /// thing that distinguishes the states with CSS off". That is still true on <c>EpisodeScreen</c>, whose
    /// boxes are native inputs: each names its own state paragraph and that paragraph holds this string.
    /// It is no longer true on <c>RecordForm</c>. That form renders this only inside its
    /// <c>@if (!Editable)</c> branch -- the read-only view, where it is the whole of what a reader gets --
    /// while its editable screen renders <see cref="ShortValue"/> behind <see cref="Relation"/> instead,
    /// which says what the SITE holds and never which state the box is in. With CSS off that form tells the
    /// three states apart by the checkbox's own checked state and the input between it and the paragraph,
    /// which is why its header forbids moving the box out of that tile without putting the state back into
    /// words. And nothing there points at this string with <c>aria-describedby</c>: the attribute came off
    /// every Fluent box with the owner's agreement.
    /// </remarks>
    public string Describe()
    {
        if (!Overridden) return Unset;
        if (Typed.Length == 0) return Shape == FieldShape.Text ? "Overridden to empty." : NothingEntered;

        return Shape switch
        {
            // Trimmed, because the value really written is trimmed: a sentence quoting the untrimmed text
            // would describe something the file will not hold.
            FieldShape.Text => Typed.Trim().Length == 0
                ? "Overridden to empty."
                : $"Overridden to \"{Typed.Trim()}\".",

            // The value is quoted back as typed when it cannot be read as a number. The sentence says what the
            // field holds and the error beside it says what is wrong with it, so neither repeats the other.
            FieldShape.Integer => Read() is { } number
                ? $"Overridden to {Spell(number)}{Unit}."
                : $"Overridden to \"{Typed.Trim()}\".",

            _ => ReadList() is { Length: > 0 } ids
                ? $"Overridden to candidates {Join(ids)}."
                : $"Overridden to \"{Typed.Trim()}\".",
        };
    }

    /// <summary>The state sentence AND the error for a ticked override on a field that has no empty.</summary>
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
            if (!Overridden)
            {
                if (Typed.Trim().Length == 0) return null;

                if (GoverningChoice.Length == 0)
                    return $"This value is not saved while \"{OverrideLabel}\" is clear. Tick that box to "
                           + "save it, or clear this field.";

                // The two Match fields have no box to tick, so the suggestion names the choice that saves
                // them -- SC 3.3.3 asks the suggestion to be one he can carry out. Worded differently from
                // GovernedSentence, which says the same fact permanently: a reader whose described-by list
                // holds both must not hear one sentence twice, and this one ends in a next step.
                return $"\"{GoverningChoice}\" is not the choice under \"{MatchLegend}\", so this value "
                       + "will not be saved. Choose it, or clear this field.";
            }

            if (Shape == FieldShape.Text) return null;
            if (Typed.Length == 0) return NothingEntered;

            if (Shape == FieldShape.Integer)
            {
                if (Read() is not { } number) return rule.NotAWholeNumber;
                return number < rule.Least || number > rule.Most ? rule.OutOfRange : null;
            }

            if (ReadList() is not { } ids) return ListShape;
            if (ids.Length == 0) return ListShape;
            if (ids.Any(id => id <= 0)) return "Every candidate id is 1 or more. Remove the one that is not.";

            // The reader would refuse a repeat anyway (RecordStoreReader.cs:269). Saying so in the field is
            // kinder than saying it at save, and it is the same rule rather than a second idea of the rule.
            var repeated = ids.GroupBy(id => id).FirstOrDefault(g => g.Count() > 1);
            return repeated is null
                ? null
                : $"Candidate {Spell(repeated.Key)} is listed twice. Each id appears once; remove the repeat.";
        }
    }

    /// <summary>m4's format instruction doubles as the error: the format he needs is the same either way.</summary>
    internal const string ListShape = "Separate ids with commas, for example 807, 808.";

    /// <summary>
    /// What a shortlist costs the next build, in ONE place. Quoted by the warning before the press
    /// (<see cref="DecidesNoMatch"/>) and by the outcome after the save (<c>RecordEditor.Written</c>), so
    /// what he reads beforehand and what he reads afterwards really are the same words and one is
    /// recognizable as the other's confirmation (n5).
    /// </summary>
    /// <remarks>
    /// n5's claim was made in a comment and measured nowhere, and the two sentences had already drifted: one
    /// said "and will not search for one", the other "and it will not search for one". One constant and one
    /// assertion in each file is what makes the claim true rather than asserted.
    /// </remarks>
    internal const string NoMatchPublished =
        "the next build will publish this record with no TMDB match, and will not search for one";

    /// <summary>
    /// Which choice saves this field's value, said permanently rather than only as an error (SC 3.3.2).
    /// Empty for every field that still has an override box of its own.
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
    /// </remarks>
    public string GovernedSentence => GoverningChoice.Length == 0
        ? ""
        : $"Saved only while \"{GoverningChoice}\" is the choice under \"{MatchLegend}\".";

    /// <summary>
    /// What choosing <see cref="KeepShortlist"/> DOES, said BEFORE the press. SC 3.3.2, Level A.
    /// </summary>
    /// <remarks>
    /// <para><b>Its own id, not one of the two that exist.</b> Not the state sentence, which stops saying this
    /// the moment the shortlist is chosen -- <see cref="Describe"/> switches to "Overridden to candidates ..."
    /// -- so the warning would vanish exactly when he is about to save; and that paragraph has one job and is
    /// the FIRST a reader meets in the field (A27, M5). This clause read "it is ids[0] with one job" until
    /// 2026-12-24, when the last ids[0] in the editor stopped existing: aria-describedby came off every Fluent
    /// box, so "first" means first in document order now and not first in a list. Not
    /// <see cref="ListShape"/> either, because that doubles as this field's ERROR, and a consequence
    /// delivered as an error is the wrong shape (A42).</para>
    /// <para><b>"publish this record with no TMDB match" is deliberately the clause the outcome sentence uses
    /// too</b> (RecordEditor.Written, n5), so what he reads before the press and what he reads after the save
    /// are the same words and one is recognizable as the other's confirmation. It names the id option
    /// verbatim, from the same constant the radio's label is rendered from, rather than positionally -- "the
    /// option above" survives no reordering -- and carries neither band literal (M13).</para>
    /// <para><b>Found by use, not by review.</b> The owner ticked the shortlist's override box meaning the id's
    /// -- the two sat one above the other and shared their first word -- on his first real correction, in about
    /// ninety seconds. Everything that followed was a valid save. This sentence was the first half of the
    /// answer and survived the second: the two boxes are gone and the choice is one radio group now, so the
    /// pair cannot be confused for each other, but a reader still deserves to know what the choice COSTS
    /// before making it, and nothing about a radio group says "and will not search for one".</para>
    /// </remarks>
    internal const string DecidesNoMatch =
        "A shortlist is not a decision: " + NoMatchPublished + ". It is for a record you have looked up and "
        + "found more than one believable id for and do not want to decide between now: the build writes the "
        + "shortlist into its review notes to come back to, and spends no TMDB request searching for what "
        + $"you have already seen. To decide the match instead, choose \"{DecideMatchById}\" under "
        + $"\"{MatchLegend}\".";

    // NumberStyles.Integer allows surrounding space and a leading sign and nothing else, which is what is
    // wanted: " 550 " is 550 because ids get pasted out of a browser's address bar, while "1.5", "12a" and "-"
    // are refused, and "-5" parses so that the reader's own positivity rule can be the message instead of a
    // vaguer one about shape. InvariantCulture, so a reader whose machine groups digits differently is not
    // offered a format the file cannot hold.
    private int? Read() =>
        int.TryParse(Typed, NumberStyles.Integer, CultureInfo.InvariantCulture, out var value) ? value : null;

    private int[]? ReadList()
    {
        var parts = Typed.Split(',');
        var ids = new int[parts.Length];

        for (var i = 0; i < parts.Length; i++)
        {
            if (!int.TryParse(parts[i], NumberStyles.Integer, CultureInfo.InvariantCulture, out var id)) return null;
            ids[i] = id;
        }

        return ids;
    }

    private static string Spell(int value) => value.ToString(CultureInfo.InvariantCulture);

    private static string Join(IEnumerable<int> ids) => string.Join(", ", ids.Select(Spell));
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
/// One record being corrected: the nine typed fields, the two members that are NOT fields
/// (<see cref="Hidden"/> and <see cref="Franchise"/>), the owner's extra rows, and the one place that turns
/// all of it back into a <see cref="RecordOverride"/>.
/// </summary>
/// <remarks>
/// <para><b>It is held by the page and not by the form</b> (M11). Worklist closes the open row on every debounced
/// query change, so a draft owned by the component would be destroyed 150 ms after one character reached the
/// search box, with no warning and no way back. The page keeps these in a dictionary on the published key, and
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

        Candidates = FieldDraft.Candidates(
            "candidate ids",
            "Not overridden. No candidate ids are kept for this record.",
            saved?.Candidates, label: "Candidate TMDB ids", governedBy: FieldDraft.KeepShortlist,
            relation: "Kept for this record", blank: "None kept.");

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

            // "Saved as", FROM THE SENTENCE DIRECTLY ABOVE AND NOT FROM THE OTHER EIGHT. This is the one
            // field of the nine whose relation may not be "The site shows": the runtime is written either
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

        Offered = saved?.Candidates is { Length: > 0 } offered ? [.. offered] : [];

        // The entry's own order, because the file is committed and read in a diff (m10), and copied out
        // key by key rather than handed over: the entry's dictionary is not the form's to mutate.
        if (saved?.Extra is { } extra)
            foreach (var pair in extra)
                Extras.Add(new ExtraRow(nextId++) { Name = pair.Key, Value = pair.Value });

        Fields = [TmdbId, Candidates, DisplayTitle, SortTitle, Year, Runtime, Directors, AppleGenre, PurchaseInfo];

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
    /// Whether anything in this draft differs from what it was built with: a box ticked or cleared, a
    /// character typed, a candidate chosen, an extras row added, removed or filled in.
    /// </summary>
    /// <remarks>
    /// <b>Compared rather than flagged, and that is the whole reason it is trustworthy.</b> A flag set from the
    /// form's own handlers is only ever as complete as the list of handlers someone remembered to touch, and
    /// <see cref="Choose"/> alone writes four properties across two fields. What this answers is used to
    /// decide whether the page may REBUILD the drafts behind an open row, so a path it failed to notice would
    /// throw away typing that was never on a screen anywhere else.
    /// <para>
    /// <see cref="FieldDraft.Left"/> is deliberately not in it: being left is where an error is allowed to
    /// appear, not a change to what would be written.
    /// </para>
    /// </remarks>
    public bool Touched => !string.Equals(Snapshot(), loaded, StringComparison.Ordinal);

    /// <summary>
    /// Every value a save would read, in one string. The separators are control characters so no name or
    /// typed value can spell one and make two different drafts look alike.
    /// </summary>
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
    /// other value on this form replaces one the pipeline supplies, which is what the checkbox, the input
    /// and the state sentence are all for. TMDB has no franchise field -- it has
    /// <c>belongs_to_collection</c>, which the owner considered and declined as the source, because a
    /// collection is TMDB's grouping and this is his. So there is no value on the other side of an override:
    /// an unset sentence would have no resolved value to name, and a checkbox would offer a choice between a
    /// value and nothing that an empty box already expresses. Set means set and absent means absent.</para>
    /// <para><b>Do not "tidy" it into the triple.</b> It is the first plain field in a form where everything
    /// else is a triple, and that asymmetry is the accurate one; giving it a checkbox and a sentence would
    /// put a control and a claim on this screen with nothing behind either.</para>
    /// <para>Untrimmed, like <see cref="FieldDraft.Typed"/> and for the same reason -- the caret belongs to
    /// the owner. <see cref="Build"/> is where it is trimmed, and a box holding nothing but spaces is
    /// written as absent rather than as <c>""</c>, which is what the reader and the pipeline both do
    /// with one.</para>
    /// <para>Films only. A series has no such field and the store reader refuses one on a series record;
    /// this form corrects films.</para>
    /// </remarks>
    public string Franchise { get; set; } = string.Empty;

    public FieldDraft TmdbId { get; }
    public FieldDraft Candidates { get; }
    public FieldDraft DisplayTitle { get; }
    public FieldDraft SortTitle { get; }
    public FieldDraft Year { get; }
    public FieldDraft Runtime { get; }
    public FieldDraft Directors { get; }
    public FieldDraft AppleGenre { get; }
    public FieldDraft PurchaseInfo { get; }

    /// <summary>The nine fields in the order they are rendered, which is the order A43 looks for the first error in.</summary>
    public IReadOnlyList<FieldDraft> Fields { get; }

    public List<ExtraRow> Extras { get; } = [];

    /// <summary>The candidate ids already in the store, which A31 offers as values rather than asking him to retype.</summary>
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
    /// What is wrong with one field. The field's own rule, plus the one rule that belongs to no single field.
    /// </summary>
    /// <remarks>
    /// The decision control makes the id/candidates exclusion structural -- <see cref="Decide"/> writes both
    /// booleans on every press and no field carries its own toggle -- so the pair is no longer reachable by
    /// pressing things. It is still reachable in memory, and the reader refuses it
    /// (RecordStoreReader.cs:250); refusing it here as well makes it a field error with a described message
    /// and a focus move, rather than an operation-level sentence about a record he cannot see. The message
    /// names the decision control, which is the only thing that can now resolve it, and
    /// <see cref="Decided"/> reports null in this state precisely so that every option in that control is a
    /// live press.
    /// </remarks>
    public string? ProblemFor(FieldDraft field)
    {
        ArgumentNullException.ThrowIfNull(field);

        if (ReferenceEquals(field, Candidates) && Candidates.Overridden && TmdbId.Overridden)
            return "A TMDB id is set as well, and the two mean opposite things: an id is a decision, candidates "
                   + $"are the absence of one. Choose one option under \"{FieldDraft.MatchLegend}\".";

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

    /// <summary>Whether the shortlist option is the radio that is checked.</summary>
    public bool Undecided => Decided == MatchDecision.Shortlist;

    /// <summary>Whether the build is left to match this record itself, which is the untouched state.</summary>
    public bool LeftAlone => Decided == MatchDecision.Alone;

    // ============================================================ the match decision

    /// <summary>
    /// What the owner has decided about the match. ONE choice and not two booleans, which is the whole point:
    /// <see cref="MatchDecision.Id"/> and <see cref="MatchDecision.Shortlist"/> mean opposite things -- an id
    /// is a decision, a shortlist is the absence of one -- and an enum cannot hold both.
    /// </summary>
    public enum MatchDecision
    {
        /// <summary>Neither field overridden: the build matches this record however it would have.</summary>
        Alone,

        /// <summary>The id decides the match.</summary>
        Id,

        /// <summary>A shortlist is kept and nothing is decided.</summary>
        Shortlist,
    }

    /// <summary>
    /// The decision the two Match fields currently express, derived from their two <c>Overridden</c> booleans
    /// and stored nowhere, so there is no third piece of state to drift. Every radio's checked state in the
    /// decision control is a reading of this one property.
    /// </summary>
    /// <remarks>
    /// <para>Both-overridden has no member, and <see cref="Decide"/> is what makes it unreachable from the UI.
    /// It remains representable in MEMORY -- a caller can still set either <c>Overridden</c> directly -- so
    /// <see cref="ProblemFor"/> keeps refusing the pair and <c>RecordStoreReader</c> keeps refusing it on the
    /// way in.</para>
    /// <para><b>NULL for the pair, and that is not a detail.</b> Null leaves every radio in the group
    /// unchecked, so every one of them is a change event and ANY of the three presses clears the state. Were
    /// this to report the pair as <see cref="MatchDecision.Id"/> instead, that radio would already be checked,
    /// pressing it would fire nothing, and the field error telling him to choose an option would name the one
    /// control that cannot act -- an error with no way out of it. An unchecked group is also the honest
    /// reading: no ONE of these three is what the draft says.</para>
    /// </remarks>
    public MatchDecision? Decided =>
        TmdbId.Overridden && Candidates.Overridden ? null
        : TmdbId.Overridden ? MatchDecision.Id
        : Candidates.Overridden ? MatchDecision.Shortlist
        : MatchDecision.Alone;

    /// <summary>
    /// Make a decision. Writes BOTH booleans every time, so no sequence of presses can leave the pair set --
    /// which is what moves the id/candidates exclusion out of the owner's head and into the type.
    /// </summary>
    /// <remarks>
    /// The text is cleared off whichever field stops being overridden, for the reason
    /// <see cref="Choose"/> gives: a value sitting in a field whose override is clear is a value that would
    /// not be saved, which this type reports as a field error -- and it would be an error he did not make.
    /// Choosing <see cref="MatchDecision.Shortlist"/> fills the shortlist from <see cref="Offered"/> when
    /// there is one to fill it from, which is <see cref="Choose"/>'s behaviour and A31's "never re-ask";
    /// with nothing offered it leaves the field empty for him to type, and the field's own NothingEntered
    /// error then asks for it.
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
                TmdbId.Overridden = true;
                Candidates.Overridden = false;
                Candidates.Typed = string.Empty;

                // THE PRESS HAS TO CHANGE THE MODEL, or the browser's own check move stands with nothing
                // behind it. Pressing this option while "Use 807" is the checked radio would otherwise set
                // a boolean that is already set: the render tree would be identical, Blazor would emit no
                // DOM edit, and the group would show this option checked while Chose(807) still read true.
                // A reader hears the announcement for one option and a later re-read reports another.
                //
                // AND NOT OTHERWISE. A box already holding an id of his own means this option is already the
                // checked one, so its press fires nothing and this line is unreachable -- except in the
                // both-overridden state, where no radio is checked and every one of them does fire. Writing
                // unconditionally would overwrite that id with a prefill, which is the loss SetAside exists
                // to prevent, in the one state that cannot be escaped any other way.
                if (candidateOwnsIt || TmdbId.Typed.Trim().Length == 0)
                    TmdbId.Typed = AnIdForTheGenericOption();

                return;

            case MatchDecision.Shortlist:
                Choose(null);
                return;

            default:
                Details = null;   // no id is chosen any more, so nothing is held for one
                SetAside();
                TmdbId.Overridden = false;
                TmdbId.Typed = string.Empty;
                Candidates.Overridden = false;
                Candidates.Typed = string.Empty;
                return;
        }
    }

    // ============================================================ what a press must not destroy

    private string setAsideId = "";
    private string setAsideShortlist = "";

    /// <summary>
    /// Keeps what is in the two Match boxes before a press empties one of them.
    /// </summary>
    /// <remarks>
    /// <para><b>SC 3.3.7 Redundant Entry, and it is arrow keys that make it bite.</b> A radio group selects
    /// as it traverses, so a keyboard reader who arrows down the options to READ them runs every handler on
    /// the way past -- and <see cref="MatchDecision.Alone"/> empties both boxes. Arrowing back is not an
    /// undo: <see cref="Choose"/> refills the shortlist from <see cref="Offered"/>, which on a record's
    /// first correction is empty, so a shortlist he had just typed would be gone with nothing to recover it
    /// from. The override checkbox this control replaces never did that -- see <see cref="FieldDraft.Tick"/>,
    /// whose remarks make leaving the text alone load-bearing.</para>
    /// <para><b>Not a third piece of decision state.</b> <see cref="Decided"/> still derives from the two
    /// booleans and nothing reads these two strings to decide anything; they hold text so it can be offered
    /// back, which is why <c>Touched</c> -- a snapshot of Overridden and Typed -- is unaffected by them.</para>
    /// </remarks>
    private void SetAside()
    {
        // An id a RADIO ALREADY EXISTS FOR is never set aside: it is one press away and was never typed.
        // Keeping it would overwrite the id he really did type -- arrow past "Use 807" once and the 550 he
        // entered would be replaced by an 807 the group can hand back for free. IsOffered answers for both
        // kinds of radio, the saved candidates in Offered and the search results in Found.
        if (TmdbId.Typed.Trim().Length > 0 && !IsOffered(TmdbId.Typed)) setAsideId = TmdbId.Typed;
        if (Candidates.Typed.Trim().Length > 0) setAsideShortlist = Candidates.Typed;
    }

    /// <summary>
    /// What the generic id option puts in an empty box: what he typed before a press took it away, else the
    /// value the site already shows, else nothing.
    /// </summary>
    /// <remarks>
    /// Prefilling at all is <see cref="FieldDraft.Tick"/>'s rule and the reason is its reason -- the value he
    /// means to change is nearly always the one already there, and an empty box asks him to retype it. The
    /// exclusion is this control's own: a value one of the OFFERED ids, or one of the search results in Found, already has a radio for would check
    /// that radio instead of the one he pressed, so it is not offered here.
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
    /// A31's chooser: null keeps the whole shortlist, an id decides. It writes the two fields rather than
    /// adding a third piece of state, so the exclusion is structural and the checked radio is the announcement.
    /// </summary>
    /// <remarks>
    /// Both boxes are cleared of their text as well as their tick, because a value left behind in a field whose
    /// override is clear is a value that would not be saved -- which this type reports as a field error, and
    /// which would be an error he did not make.
    /// </remarks>
    public void Choose(int? id)
    {
        // Both arms, before SetAside runs: a choose that fails midway must not leave the previous film's
        // payload behind.
        Details = null;
        SetAside();

        if (id is { } chosen)
        {
            TmdbId.Overridden = true;
            TmdbId.Typed = Spell(chosen);
            Candidates.Overridden = false;
            Candidates.Typed = string.Empty;
            return;
        }

        TmdbId.Overridden = false;
        TmdbId.Typed = string.Empty;
        Candidates.Overridden = true;

        // WHAT HE TYPED BEFORE A PRESS TOOK IT AWAY COMES FIRST, and the offered ids only stand in when
        // there is nothing to give back. The other order would overwrite a shortlist he had edited by hand
        // with the one the file already held, every time he passed this option with an arrow key.
        Candidates.Typed = setAsideShortlist.Trim().Length > 0
            ? setAsideShortlist
            : string.Join(", ", Offered.Select(Spell));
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
        Candidates: Candidates.AsList,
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
