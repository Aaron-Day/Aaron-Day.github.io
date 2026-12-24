using MovieLibrary.Core.Models;
using MovieLibrary.Core.Store;
using MovieLibrary.Web.Editor.Store;

namespace MovieLibrary.Web.Tests;

/// <summary>
/// The unset / set-to-empty / set-to-a-value triple as a type, with no markup anywhere near it. Tested first and
/// hardest, because every sentence the form shows and every value it writes comes from here.
/// </summary>
/// <remarks>
/// <b>Every rule the reader applies to one field is checked twice over</b>: once as the message this layer gives
/// and once as the exception the reader would have thrown. Shape-only validation does not meet SC 3.3.1 -- the
/// reader refuses values that ARE whole numbers -- and a field message that merely looks right is a message free
/// to drift away from the rule it is paraphrasing. Pairing the two is what stops that.
/// </remarks>
public sealed class FieldDraftTests
{
    private static readonly string Key = new('a', 40);

    private static MovieRecord Film(int id = 550, string title = "Fight Club", int runtime = 139) =>
        EditorCatalogTests.Film(id, title, runtime, 0.5, "David Fincher");

    /// <summary>What the reader says about a record, so a field message can be held against it.</summary>
    private static RecordStoreException Refused(RecordOverride record)
    {
        var entry = new FilmEntry { IdentityKey = Key, Records = [record] };
        var draft = StoreDraft.From(RecordStore.Empty with { Films = [entry] });

        return Assert.Throws<RecordStoreException>(() => draft.ToValidatedJson());
    }

    [Fact]
    public void AnUntouchedFieldIsNotAnOverrideAndYieldsNothing()
    {
        var draft = RecordDraft.For(Film());

        Assert.All(draft.Fields, f => Assert.False(f.Overridden));
        Assert.All(draft.Fields, f => Assert.Equal(string.Empty, f.Typed));
        Assert.Null(draft.DisplayTitle.AsText);
        Assert.Null(draft.TmdbId.AsNumber);
        Assert.Null(draft.Candidates.AsList);
        Assert.False(draft.AnyProblem);

        // The entry simply omits the member, which is what keeps the store sparse: about 1,456 films are
        // expected to need no entry at all.
        var record = draft.Build(139, null);
        Assert.Null(record.TmdbId);
        Assert.Null(record.Titles);
        Assert.Null(record.Extra);
        Assert.True(draft.OverridesNothing);
    }

    [Fact]
    public void ASavedHiddenFlagSurvivesADraftThatNeverShowsIt()
    {
        // THE WINDOW THIS CLOSES: the store file can hold "hidden" before any control sets it, and the
        // owner hand-edits that file. A draft that did not carry the member would rebuild the record
        // without it, so opening a hand-hidden record and pressing Save would publish it again -- a
        // correction undone by the one tool that exists to make corrections, with nothing said.
        var draft = RecordDraft.For(Film(), new RecordOverride(TmdbId: 550, Hidden: true));

        Assert.True(draft.Hidden);
        Assert.True(draft.Build(139, null).Hidden);

        // And it is not mistaken for an untouched draft: nothing was typed, so a page offering Save only
        // on a change must still see none.
        Assert.False(draft.Touched);
    }

    [Fact]
    public void AnEntryThatOnlyHidesIsAnEntryWorthKeeping()
    {
        // OverridesNothing is what deletes an entry that says nothing, and hiding IS saying something.
        // A hide-only entry that read as empty would be deleted on the next save, un-hiding the record.
        var draft = RecordDraft.For(Film());
        draft.Hidden = true;

        Assert.True(draft.Touched);
        Assert.False(draft.OverridesNothing);
        Assert.True(draft.Build(139, null).Hidden);

        // Both directions, because un-hiding is the half that has to lose the entry: clear it again and
        // the draft is back to correcting nothing.
        draft.Hidden = false;
        Assert.True(draft.OverridesNothing);
    }

    [Fact]
    public void AFranchiseTheOwnerTypedIsCarriedIntoTheRecordTheDraftBuilds()
    {
        // THE DATA LOSS THIS CLOSES. Build names every member it writes, so a member left out of that list
        // is null on every build -- and the editor is the only way a franchise is ever set, because TMDB
        // supplies none. Saving any other field on a film that had one therefore stripped it, whether he
        // typed it here or by hand into record-store.json, and nothing went red.
        var draft = RecordDraft.For(Film(), new RecordOverride(TmdbId: 550, Franchise: "Halloweentown"));

        Assert.Equal("Halloweentown", draft.Franchise);
        Assert.Equal("Halloweentown", draft.Build(139, null).Franchise);

        // Read back out of the file and never typed, so a page offering Save only on a change still sees none.
        Assert.False(draft.Touched);

        // And what the record carries is the box's value now, not the one the draft opened with.
        draft.Franchise = "Hallowe'en";
        Assert.True(draft.Touched);
        Assert.Equal("Hallowe'en", draft.Build(139, null).Franchise);
    }

    [Fact]
    public void AnEntryWhoseOnlyContentIsAFranchiseIsAnEntryWorthKeeping()
    {
        // WORSE THAN LOSING THE FIELD, and the same root cause. OverridesNothing compares the built record
        // with an empty one, so while Build omitted the franchise a franchise-only draft built to all-nulls,
        // compared equal to empty, and RecordEditor removed the WHOLE entry -- note, echo and all -- and
        // reported a successful save.
        var draft = RecordDraft.For(Film());
        draft.Franchise = "Halloweentown";

        Assert.True(draft.Touched);
        Assert.False(draft.OverridesNothing);
        Assert.Equal("Halloweentown", draft.Build(139, null).Franchise);

        // Both directions, because clearing it again is the half that has to lose the entry.
        draft.Franchise = string.Empty;
        Assert.True(draft.OverridesNothing);
    }

    [Fact]
    public void AFranchiseBoxHoldingNothingButSpacesIsAbsentAndNotAnEmptyString()
    {
        // The reader counts a trimmed-empty franchise as absent before it compares with the empty record
        // (RecordStoreReader.SaysNothing) and MoviePipeline publishes null for one, so this path has to
        // agree: a box of spaces is not a correction, and an entry holding only that is still worth deleting.
        var draft = RecordDraft.For(Film());
        draft.Franchise = "   ";

        Assert.Null(draft.Build(139, null).Franchise);
        Assert.True(draft.OverridesNothing);

        // AND IT IS STILL A CHANGE, which is the other half of the rule and the half that trims nothing.
        // Snapshot() appends the franchise UNTRIMMED on purpose -- a box holding only spaces is the owner's
        // live caret -- so a grant that re-reads the store may not rebuild this draft out from under him.
        // Trim it there and this draft reads as untouched while his spaces are on the screen.
        Assert.True(draft.Touched);

        // And a real value is written trimmed, as the file will hold it: the sentence a reader is shown and
        // the bytes the file gets must not be two different strings.
        draft.Franchise = "  Halloweentown  ";
        Assert.Equal("Halloweentown", draft.Build(139, null).Franchise);
        Assert.False(draft.OverridesNothing);
    }

    /// <summary>
    /// <c>RecordDraft.Build</c> names every member of <see cref="RecordOverride"/> by hand, and a member
    /// left out of that list is not a compile error: it takes its default on every build, on every save,
    /// with nothing anywhere going red. THIS IS THE GUARD THAT METHOD'S SUMMARY COULD ONLY ASK FOR IN
    /// WORDS -- and asking in words is what failed, because an earlier task added <c>Franchise</c> to that
    /// record and <c>Build</c> was never visited. Three of its twelve members arrived after it was first
    /// written -- PublishedKey, Hidden and Franchise -- and Franchise arrived on this branch, so a
    /// thirteenth is a live prospect and not a hypothetical.
    /// </summary>
    /// <remarks>
    /// Over the PRIMARY CONSTRUCTOR and not over the properties: the constructor is what <c>Build</c> calls,
    /// its parameter list is what has to be matched, and a positional record hands its parameters back in
    /// declaration order, so this pins the order the file reads in as well. The message carries the
    /// instruction because a bare collection diff would say only that two lists of names differ -- the whole
    /// point of this test is that the next member's author is sent to <c>Build</c>, rather than left to work
    /// out for himself why a test about a list of names has gone red.
    /// </remarks>
    [Fact]
    public void AMemberAddedToRecordOverrideCannotBeLeftOutOfBuildUnnoticed()
    {
        string[] named =
        [
            "TmdbId", "Candidates", "Runtime", "Titles", "Year", "Directors", "AppleGenre",
            "PurchaseInfo", "PublishedKey", "Franchise", "Extra", "Hidden",
        ];

        var members = typeof(RecordOverride).GetConstructors().Single()
            .GetParameters().Select(p => p.Name!).ToArray();

        Assert.True(
            members.SequenceEqual(named, StringComparer.Ordinal),
            "RecordOverride's primary constructor now reads [" + string.Join(", ", members)
            + "] and this test names [" + string.Join(", ", named)
            + "]. ADD THE NEW MEMBER TO RecordDraft.Build IN FieldDraft.cs FIRST. Build names every member "
            + "of that record by hand and nothing else relates the two, so one left out takes its default "
            + "on every build with no error anywhere -- that is how the franchise came to be stripped from "
            + "every film saved through the editor, and how a franchise-only entry came to be deleted "
            + "whole. Then add the member's name to the list here, in the record's own order.");
    }

    [Fact]
    public void AnOverriddenEmptyFieldIsAnOverrideToEmptyAndNotAnOmission()
    {
        var draft = RecordDraft.For(Film());
        draft.AppleGenre.Overridden = true;

        Assert.Equal(string.Empty, draft.AppleGenre.AsText);
        Assert.NotNull(draft.AppleGenre.AsText);
        Assert.Equal(string.Empty, draft.Build(139, null).AppleGenre);
        Assert.False(draft.OverridesNothing);
        Assert.Null(draft.ProblemFor(draft.AppleGenre));
    }

    [Fact]
    public void TheThreeStatesOfATextFieldEachHaveTheirOwnSentence()
    {
        var draft = RecordDraft.For(Film());
        var field = draft.DisplayTitle;

        var unset = field.Describe();
        field.Overridden = true;
        var empty = field.Describe();
        field.Typed = "Se7en";
        var value = field.Describe();

        string[] three = [unset, empty, value];
        Assert.All(three, s => Assert.False(string.IsNullOrWhiteSpace(s)));
        Assert.Equal(3, three.Distinct(StringComparer.Ordinal).Count());
        Assert.Contains("Se7en", value, StringComparison.Ordinal);
    }

    [Fact]
    public void AnIntegerFieldHasTwoStatesAndATickedOverrideWithNothingTypedIsItsOwnError()
    {
        var draft = RecordDraft.For(Film());
        var field = draft.Year;

        var unset = field.Describe();
        field.Overridden = true;
        var ticked = field.Describe();
        var tickedProblem = draft.ProblemFor(field);
        field.Typed = "1999";
        var value = field.Describe();

        // Two states and not three. "Overridden to empty" is unreachable on an int?, so no state of this field
        // says it: a sentence for it would describe something that cannot happen.
        Assert.Equal("Overridden, but no value is entered yet.", ticked);
        Assert.Equal("Overridden, but no value is entered yet.", tickedProblem);
        Assert.Null(draft.ProblemFor(field));
        Assert.All([unset, ticked, value], s => Assert.DoesNotContain("empty", s, StringComparison.OrdinalIgnoreCase));
        Assert.Contains("1999", value, StringComparison.Ordinal);

        // The text field next to it does have that third state, so the difference is the type and not an oversight.
        draft.DisplayTitle.Overridden = true;
        Assert.Contains("empty", draft.DisplayTitle.Describe(), StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void AnUnsetFieldsSentenceNamesTheResolvedValue()
    {
        var movie = Film() with { Ag = "Drama", Own = "Bought 12/04/2019", Srt = "Seven" };
        var draft = RecordDraft.For(movie);

        // The three that appear NOWHERE else on screen: the row toggle shows the band, the title, the year and
        // the runtime, so without the value in these sentences he is editing three fields blind.
        Assert.Contains("David Fincher", draft.Directors.Describe(), StringComparison.Ordinal);
        Assert.Contains("Drama", draft.AppleGenre.Describe(), StringComparison.Ordinal);
        Assert.Contains("Bought 12/04/2019", draft.PurchaseInfo.Describe(), StringComparison.Ordinal);

        Assert.Contains("Fight Club", draft.DisplayTitle.Describe(), StringComparison.Ordinal);
        Assert.Contains("Seven", draft.SortTitle.Describe(), StringComparison.Ordinal);
        Assert.Contains("550", draft.TmdbId.Describe(), StringComparison.Ordinal);
        Assert.Contains("1995", draft.Year.Describe(), StringComparison.Ordinal);

        // M3: the runtime is written whether the box is ticked or not, so the unset sentence says what will
        // actually be in the file rather than claiming the pipeline decides.
        Assert.Equal(
            "Not overridden. Saved as 139 minutes so this record can still be found after the next build.",
            draft.Runtime.Describe());
        Assert.Equal(139, draft.Build(139, null).Runtime);
    }

    [Fact]
    public void AnIntegerFieldRejectsWhatIsNotAWholeNumber()
    {
        var draft = RecordDraft.For(Film());
        draft.TmdbId.Overridden = true;

        foreach (var typed in new[] { "12a", "1.5", "-", " " })
        {
            draft.TmdbId.Typed = typed;
            var problem = draft.ProblemFor(draft.TmdbId);

            Assert.Equal("Enter a whole number, for example 550.", problem);
            Assert.Null(draft.TmdbId.AsNumber);
        }

        draft.TmdbId.Typed = "550";
        Assert.Null(draft.ProblemFor(draft.TmdbId));
        Assert.Equal(550, draft.TmdbId.AsNumber);
    }

    [Fact]
    public void AnIntegerFieldAcceptsSurroundingSpace()
    {
        var draft = RecordDraft.For(Film());
        draft.TmdbId.Overridden = true;
        draft.TmdbId.Typed = " 550 ";

        Assert.Null(draft.ProblemFor(draft.TmdbId));
        Assert.Equal(550, draft.TmdbId.AsNumber);
        Assert.Equal(550, draft.Build(139, null).TmdbId);
    }

    [Fact]
    public void AYearOutsideTheRangeTheReaderAcceptsIsAFieldError()
    {
        var draft = RecordDraft.For(Film());
        draft.Year.Overridden = true;
        draft.Year.Typed = "1500";

        Assert.Equal("Enter a release year between 1870 and 2200.", draft.ProblemFor(draft.Year));

        // 1500 is a whole number, so a shape-only field layer would have passed it to the reader, which refuses
        // it -- as an operation-level sentence about a record he cannot see rather than a described field error.
        Assert.Contains("1500", Refused(new RecordOverride(Year: 1500, Runtime: 139)).Message, StringComparison.Ordinal);

        draft.Year.Typed = "1995";
        Assert.Null(draft.ProblemFor(draft.Year));
    }

    [Fact]
    public void ANonPositiveIdOrRuntimeIsAFieldError()
    {
        var draft = RecordDraft.For(Film());
        draft.TmdbId.Overridden = true;
        draft.Runtime.Overridden = true;

        foreach (var typed in new[] { "0", "-5" })
        {
            draft.TmdbId.Typed = typed;
            draft.Runtime.Typed = typed;

            // The suggestion has to be one he can carry out: this field's override box is gone, so the
            // sentence names the control that is actually there, from the constant its legend renders from.
            Assert.Equal(
                "Enter a TMDB id of 1 or more. To say there is no match at all, choose a different option "
                + "under \"" + FieldDraft.MatchLegend + "\" instead.",
                draft.ProblemFor(draft.TmdbId));
            Assert.Equal("Enter a runtime of 1 minute or more.", draft.ProblemFor(draft.Runtime));
        }

        Assert.Contains("positive", Refused(new RecordOverride(TmdbId: 0, Runtime: 139)).Message, StringComparison.Ordinal);
        Assert.Contains("positive", Refused(new RecordOverride(TmdbId: 550, Runtime: -5)).Message, StringComparison.Ordinal);
    }

    [Fact]
    public void ACandidateListAcceptsSeveralIdsAndRejectsADuplicate()
    {
        var draft = RecordDraft.For(Film());
        draft.Candidates.Overridden = true;
        draft.Candidates.Typed = "807, 808";

        Assert.Null(draft.ProblemFor(draft.Candidates));
        Assert.Equal([807, 808], draft.Candidates.AsList!);
        Assert.Equal([807, 808], draft.Build(139, null).Candidates!);

        draft.Candidates.Typed = "807, 807";
        Assert.Equal(
            "Candidate 807 is listed twice. Each id appears once; remove the repeat.",
            draft.ProblemFor(draft.Candidates));

        // The reader would refuse it anyway, so the field is saying the same rule and not a second idea of it.
        Assert.Contains("807 twice", Refused(new RecordOverride(Candidates: [807, 807], Runtime: 139)).Message,
            StringComparison.Ordinal);

        draft.Candidates.Typed = "807, eight";
        Assert.Equal("Separate ids with commas, for example 807, 808.", draft.ProblemFor(draft.Candidates));
    }

    [Fact]
    public void ABlankExtraFieldNameWithAValueIsAFieldError()
    {
        var draft = RecordDraft.For(Film());
        var row = draft.AddExtra();

        // A row with neither half filled in is omitted in silence: A30 hands him one, and demanding he fill it
        // in or press Remove would be an error he did not make.
        Assert.True(row.Empty);
        Assert.Null(draft.ProblemFor(row));
        Assert.Null(draft.Build(139, null).Extra);

        row.Value = "1996";
        Assert.Equal(
            "Give this field a name, or clear its value. The name is what the site would show.",
            draft.ProblemFor(row));
        Assert.Contains("blank", Refused(new RecordOverride(TmdbId: 550, Runtime: 139,
            Extra: new Dictionary<string, string> { [" "] = "1996" })).Message, StringComparison.Ordinal);

        row.Name = "first release";
        Assert.Null(draft.ProblemFor(row));
        Assert.Equal(new Dictionary<string, string> { ["first release"] = "1996" }, draft.Build(139, null).Extra);
    }

    [Fact]
    public void TwoExtraFieldsWithTheSameNameIsAFieldError()
    {
        var draft = RecordDraft.For(Film());
        var first = draft.AddExtra();
        var second = draft.AddExtra();
        first.Name = "collection";
        first.Value = "Criterion";
        second.Name = "collection";
        second.Value = "Arrow";

        // On the LATER row, which is the one he just typed, and not on the row that was already right.
        Assert.Null(draft.ProblemFor(first));
        Assert.Equal(
            "Another field above is already called \"collection\". Give each extra field its own name.",
            draft.ProblemFor(second));
        Assert.True(draft.AnyProblem);

        // THE REASON THIS IS A FIELD ERROR AND NOT THE READER'S JOB: a JSON object cannot express a duplicate
        // key, so the reader has nothing to check, and the map itself throws from a path no save handler
        // catches -- which reaches the host page's error bar, an assertive source of its own, on a save that
        // reports nothing he could act on.
        var map = new Dictionary<string, string> { ["collection"] = "Criterion" };
        Assert.Throws<ArgumentException>(() => map.Add("collection", "Arrow"));

        second.Name = "edition";
        Assert.Null(draft.ProblemFor(second));
        Assert.False(draft.AnyProblem);
    }

    [Fact]
    public void AnIdAndACandidateListCannotBothBeOverridden()
    {
        // Saved WITH a shortlist, which is the state A31's per-candidate shortcuts exist in: it offers the ids
        // he already saw as values, so the field opens pre-filled and the shortlist option is the checked one.
        var draft = RecordDraft.For(Film(), new RecordOverride(Candidates: [807, 808], Runtime: 139));
        Assert.True(draft.Undecided);
        Assert.Equal(RecordDraft.MatchDecision.Shortlist, draft.Decided);

        // SET BY HAND, because this is the one state the decision control cannot produce. Reaching it needs
        // code that writes an Overridden directly, which is what this guard is for.
        draft.TmdbId.Overridden = true;
        draft.TmdbId.Typed = "550";

        var problem = draft.ProblemFor(draft.Candidates);
        Assert.NotNull(problem);
        Assert.Contains("opposite things", problem, StringComparison.Ordinal);
        Assert.True(draft.AnyProblem);

        // NO DECISION, so no radio in the group is checked and all three of them are a live press. Reporting
        // this as Id instead would check the radio whose press fires nothing, leaving the error that says to
        // choose an option naming the one control that cannot act on it.
        Assert.Null(draft.Decided);
        Assert.False(draft.LeftAlone);
        Assert.False(draft.ChoseOwnId);
        Assert.False(draft.Undecided);
        Assert.False(draft.Chose(807));

        // The reader's rule, asserted rather than assumed, so the field message and the rule cannot drift apart.
        Assert.Contains("opposite things",
            Refused(new RecordOverride(TmdbId: 550, Candidates: [807, 808], Runtime: 139)).Message,
            StringComparison.Ordinal);

        // A31's chooser writes both fields at once, which is what makes the exclusion structural rather than a
        // rule to be remembered: choosing an id clears the shortlist, and keeping the shortlist clears the id.
        draft.Choose(807);
        Assert.False(draft.AnyProblem);
        Assert.True(draft.Chose(807));
        Assert.False(draft.Undecided);

        draft.Choose(null);
        Assert.False(draft.AnyProblem);
        Assert.True(draft.Undecided);
        Assert.Equal([807, 808], draft.Build(139, null).Candidates!);
    }

    /// <summary>
    /// The three-way decision, which is what the two override checkboxes became. Every press writes BOTH
    /// booleans, so the pair the test above has to set by hand is not reachable by pressing things -- and
    /// exactly one of the four readers is true in each of the three states.
    /// </summary>
    /// <remarks>
    /// The states are walked in a cycle rather than from a fresh draft each time, because the defect this
    /// replaces was not a single bad state: it was that two independent booleans let a SEQUENCE of presses
    /// arrive somewhere neither press meant. A per-state test would pass on two booleans as well.
    /// </remarks>
    [Fact]
    public void EveryMatchDecisionWritesBothFieldsSoNoSequenceOfPressesCanSetThePair()
    {
        var draft = RecordDraft.For(Film(), new RecordOverride(Candidates: [807, 808], Runtime: 139));

        void OnlyOne(bool alone, bool ownId, bool shortlist, int chosen = 0)
        {
            Assert.Equal(alone, draft.LeftAlone);
            Assert.Equal(ownId, draft.ChoseOwnId);
            Assert.Equal(shortlist, draft.Undecided);
            Assert.Equal(chosen != 0, draft.Chose(chosen));
            Assert.False(draft.TmdbId.Overridden && draft.Candidates.Overridden);
            Assert.NotNull(draft.Decided);
            Assert.DoesNotContain(
                "opposite", draft.ProblemFor(draft.Candidates) ?? "", StringComparison.Ordinal);
        }

        draft.Decide(RecordDraft.MatchDecision.Id);
        draft.TmdbId.Typed = "550";
        OnlyOne(alone: false, ownId: true, shortlist: false);
        Assert.Equal(RecordDraft.MatchDecision.Id, draft.Decided);

        // The shortlist comes back FILLED from what was offered, which is A31's "never re-ask", and the id's
        // text is gone rather than sitting in a field whose override is clear -- an error he did not make.
        draft.Decide(RecordDraft.MatchDecision.Shortlist);
        OnlyOne(alone: false, ownId: false, shortlist: true);
        Assert.Equal("807, 808", draft.Candidates.Typed);
        Assert.Equal("", draft.TmdbId.Typed);

        // A candidate shortcut is the Id decision with that candidate's value, so its own radio takes the
        // check from the generic option rather than both being checked.
        draft.Choose(808);
        OnlyOne(alone: false, ownId: false, shortlist: false, chosen: 808);
        Assert.False(draft.Chose(807));
        Assert.Equal("", draft.Candidates.Typed);

        // Typing over a chosen candidate moves the check to the generic option, because the value is no
        // longer that candidate's. Nothing about the decision changed.
        draft.TmdbId.Typed = "550";
        OnlyOne(alone: false, ownId: true, shortlist: false);

        draft.Decide(RecordDraft.MatchDecision.Alone);
        OnlyOne(alone: true, ownId: false, shortlist: false);
        Assert.Equal("", draft.TmdbId.Typed);
        Assert.Equal("", draft.Candidates.Typed);
        Assert.False(draft.AnyProblem);

        // And leaving it alone really does write nothing, rather than an entry that says nothing.
        Assert.Null(draft.Build(139, null).TmdbId);
        Assert.Null(draft.Build(139, null).Candidates);
    }

    /// <summary>
    /// A TMDB search result has a radio of its own, exactly as an offered candidate does, and radios select as
    /// the arrow key traverses them. Arrowing across two results therefore runs <c>Choose</c> twice: the first
    /// sets aside the id he typed, and without <c>Found</c> the second sets aside the FIRST RESULT'S id as
    /// though he had typed it, so the 550 is gone and the press that offers it back offers a result instead.
    /// </summary>
    [Fact]
    public void ArrowingAcrossTwoResultsKeepsTheIdHeTyped()
    {
        // Built the way the neighbouring chooser tests build theirs: RecordDraft.For(Film()), then the
        // decision control and the box, as a person would reach this state. There is no shared helper.
        // 603 and NOT 550. Film() resolves to id 550 and TmdbId is built with resolved: movie.I, so a typed
        // "550" is the same string AnIdForTheGenericOption falls back to when setAsideId is empty -- and the
        // assertion would then pass even if SetAside had saved nothing at all. The typed id has to differ from
        // the record's own for the preserve half of this test to mean anything.
        var draft = RecordDraft.For(Film());
        draft.Decide(RecordDraft.MatchDecision.Id);
        draft.TmdbId.Typed = "603";
        draft.Found = [807, 1893];

        draft.Choose(807);   // the first arrow lands here
        draft.Choose(1893);  // the second

        // Back to the shortlist option empties the id box; pressing the generic id option then offers back
        // what he typed. Choose(null) alone never refills the id, so the assertion has to follow it with this.
        draft.Choose(null);
        draft.Decide(RecordDraft.MatchDecision.Id);

        Assert.Equal("603", draft.TmdbId.Typed);
    }

    /// <summary>
    /// The other half of <c>Found</c>'s decision, and the half nothing was holding. <c>Found</c> feeds
    /// <c>IsOffered</c> -- and so <c>SetAside</c> and the generic option's prefill -- and NOTHING else.
    /// <c>ChoseOwnId</c> must keep reading <c>Offered</c> alone.
    /// </summary>
    /// <remarks>
    /// A result id lives in the GENERIC id box: the lookup panel's radios are a separate group, so the only
    /// control in the chooser holding that value is the generic one, and its radio has to stay checked.
    /// Folding <c>Found</c> into <c>ChoseOwnId</c> compiles, breaks no other test -- measured, which is why
    /// this one exists -- and leaves the chosen value belonging to no checked option at all.
    /// </remarks>
    [Fact]
    public void AResultIdStillCountsAsHisOwnId()
    {
        var draft = RecordDraft.For(Film());
        draft.Decide(RecordDraft.MatchDecision.Id);
        draft.Found = [807];
        draft.Choose(807);

        Assert.True(draft.ChoseOwnId,
            "A TMDB result id sits in the generic id box, so that radio must stay checked. ChoseOwnId reads "
            + "Offered alone on purpose; adding Found to it would uncheck the only control holding the value.");
    }

    /// <summary>
    /// The two Match fields carry no override checkbox, so their "typed but not saved" error cannot tell him
    /// to tick one. It names the decision option that WOULD save the value, which is the only instruction he
    /// can carry out: SC 3.3.3 asks the suggestion to be one, not merely to be present.
    /// </summary>
    [Fact]
    public void TheMatchFieldsErrorsNameTheDecisionOptionAndNeverACheckboxTheyDoNotHave()
    {
        var draft = RecordDraft.For(Film(), null);

        Assert.Equal(FieldDraft.DecideMatchById, draft.TmdbId.GoverningChoice);
        Assert.Equal(FieldDraft.KeepShortlist, draft.Candidates.GoverningChoice);

        // Every other field still has a box of its own, and still says so.
        foreach (var field in draft.Fields.Where(f => f.GoverningChoice.Length == 0))
        {
            field.Typed = "whatever";
            Assert.Contains("Tick that box", field.Problem!, StringComparison.Ordinal);
            Assert.Contains(field.OverrideLabel, field.Problem!, StringComparison.Ordinal);
            field.Typed = string.Empty;
        }

        draft.TmdbId.Typed = "550";
        var onTheId = draft.ProblemFor(draft.TmdbId);
        Assert.NotNull(onTheId);
        Assert.DoesNotContain("Tick", onTheId, StringComparison.Ordinal);
        Assert.DoesNotContain(draft.TmdbId.OverrideLabel, onTheId, StringComparison.Ordinal);
        Assert.Contains(FieldDraft.DecideMatchById, onTheId, StringComparison.Ordinal);
        Assert.Contains(FieldDraft.MatchLegend, onTheId, StringComparison.Ordinal);

        draft.Candidates.Typed = "807, 808";
        var onTheList = draft.ProblemFor(draft.Candidates);
        Assert.NotNull(onTheList);
        Assert.Contains(FieldDraft.KeepShortlist, onTheList, StringComparison.Ordinal);
        Assert.DoesNotContain("Tick", onTheList, StringComparison.Ordinal);

        // The two options are told apart by their first words, which is the whole repair: "Override TMDB id"
        // and "Override candidate ids" were not.
        Assert.NotEqual(
            FieldDraft.DecideMatchById.Split(' ')[0], FieldDraft.KeepShortlist.Split(' ')[0],
            StringComparer.Ordinal);
        Assert.NotEqual(
            FieldDraft.LeaveMatchAlone.Split(' ')[0], FieldDraft.KeepShortlist.Split(' ')[0],
            StringComparer.Ordinal);

        // Choosing the option the error names is what clears it, so the instruction is literally true.
        draft.Decide(RecordDraft.MatchDecision.Id);
        Assert.Null(draft.ProblemFor(draft.TmdbId));
    }

    /// <summary>
    /// A runtime he typed himself is a correction like any other, and the reader keeps it: a record whose only
    /// override is a runtime is one <c>RecordStoreReader.RequireUsableRecord</c> accepts and
    /// <c>MoviePipeline.ResolveAsync</c> reads, for the card's runtime AND for the published key.
    /// </summary>
    /// <remarks>
    /// M3 asks for the runtime the save writes AUTOMATICALLY to be ignored, and that is the direction the
    /// first test here pins. Nulling the runtime unconditionally also ignores the one he typed, so a save
    /// whose only correction is the runtime reads as correcting nothing: with no existing entry the page tells
    /// him he made no correction, and with one it DELETES the entry and calls that a success.
    /// </remarks>
    [Fact]
    public void ARuntimeHeTypedIsACorrectionAndNotNothing()
    {
        var draft = RecordDraft.For(Film(runtime: 126));

        // M3's own direction, kept: the runtime the save writes for him is not a correction.
        Assert.True(draft.OverridesNothing);
        Assert.Equal(126, draft.Build(126, null).Runtime);

        draft.Runtime.Overridden = true;
        draft.Runtime.Typed = "119";

        Assert.False(draft.OverridesNothing);
        Assert.Equal(119, draft.Build(126, null).Runtime);
        Assert.Null(draft.ProblemFor(draft.Runtime));

        // The reader's own answer, asserted rather than assumed: the record it would keep is the record the
        // form just judged empty.
        var entry = new FilmEntry { IdentityKey = Key, Records = [draft.Build(126, null)] };
        var json = StoreDraft.From(RecordStore.Empty with { Films = [entry] }).ToValidatedJson();
        var back = RecordStoreReader.Read(json, "the store this test just wrote");

        Assert.Equal(119, Assert.Single(Assert.Single(back.Films).Records).Runtime);
    }

    /// <summary>
    /// The other side of the same fact, and the reason the judgment can trust the field at all: a saved runtime
    /// equal to the record's own published minutes is the one the SAVE wrote, so the box opens clear and the
    /// entry it sits in is still an entry that corrects nothing.
    /// </summary>
    [Fact]
    public void ASavedRuntimeThatIsOnlyWhatTheSaveWritesIsNotShownAsAnOverride()
    {
        var passed = RecordDraft.For(Film(runtime: 139), new RecordOverride(TmdbId: 550, Runtime: 139));

        Assert.False(passed.Runtime.Overridden);
        Assert.Equal(string.Empty, passed.Runtime.Typed);

        // Clearing the one real correction empties the record, so the page removes the entry rather than
        // leaving a line in a committed file that says only what the next build would have said anyway.
        passed.TmdbId.Overridden = false;
        passed.TmdbId.Typed = string.Empty;
        Assert.True(passed.OverridesNothing);
        Assert.Equal(139, passed.Build(139, null).Runtime);

        // A runtime that differs IS his, so reopening shows it (A31) and it keeps the entry alive on its own.
        var chosen = RecordDraft.For(Film(runtime: 139), new RecordOverride(TmdbId: 550, Runtime: 119));

        Assert.True(chosen.Runtime.Overridden);
        Assert.Equal("119", chosen.Runtime.Typed);

        chosen.TmdbId.Overridden = false;
        chosen.TmdbId.Typed = string.Empty;
        Assert.False(chosen.OverridesNothing);
        Assert.Equal(119, chosen.Build(139, null).Runtime);
    }

    /// <summary>
    /// m1. The two halves of the M3 fix have to agree about one value, and they did not. The pre-fill
    /// distrusts a saved runtime equal to the record's own published minutes -- it is the one every save writes
    /// for him -- while the judgment trusted the tick. So ticking Override runtime and typing the minutes the
    /// record already publishes committed an entry whose whole content is the runtime the next build would
    /// have used anyway: a line in a committed file that says nothing, reported as a correction. The asymmetry
    /// showed itself one press later, because reopening the row showed the box clear again and a second Save
    /// then deleted the entry.
    /// </summary>
    [Fact]
    public void ATypedRuntimeEqualToThePublishedMinutesIsJudgedTheWayThePreFillJudgesIt()
    {
        var draft = RecordDraft.For(Film(runtime: 139));

        draft.Runtime.Overridden = true;
        draft.Runtime.Typed = "139";

        // The value is still WRITTEN -- it has to be, or the record becomes unplaceable -- and it is still a
        // legal thing to have typed. What it is not is a correction.
        Assert.Equal(139, draft.Build(139, null).Runtime);
        Assert.Null(draft.ProblemFor(draft.Runtime));
        Assert.True(draft.OverridesNothing);

        // The same value, saved and read back by the pre-fill: the half that was already right, held against
        // the half that was not.
        Assert.False(RecordDraft.For(Film(runtime: 139), draft.Build(139, null)).Runtime.Overridden);

        // A minute either way is his, which is the direction the two tests above pin.
        draft.Runtime.Typed = "138";
        Assert.False(draft.OverridesNothing);
    }

    /// <summary>
    /// I4, at the layer that decides it. One build after a runtime-only correction the catalog PUBLISHES
    /// that runtime -- MoviePipeline writes <c>over?.Runtime ?? sheetRuntime</c> into <c>Rt</c> -- so the
    /// record's own published minutes are no longer an account of the row's own. Judged against them, the
    /// correction read as the value every save supplies: the box opened clear, the record was judged to
    /// override nothing, and the page removed the entry that held it. The row's minutes come from the entry's
    /// echo instead, and BOTH halves read that one value.
    /// </summary>
    [Fact]
    public void ASavedRuntimeIsJudgedAgainstTheRowsOwnMinutesAndNotTheOnesTheBuildNowPublishes()
    {
        // The post-build state: the catalog publishes 119, the echo beside the entry still says 139.
        var draft = RecordDraft.For(Film(runtime: 119), new RecordOverride(Runtime: 119), rowMinutes: 139);

        Assert.True(draft.Runtime.Overridden);
        Assert.Equal("119", draft.Runtime.Typed);
        Assert.False(draft.OverridesNothing);

        // And the record is still written with a runtime, so nothing becomes unplaceable by surviving.
        Assert.Equal(119, draft.Build(119, null).Runtime);

        // The two halves judge one value, as m1 requires: the row's own 139 corrects nothing, typed or saved.
        draft.Runtime.Typed = "139";
        Assert.True(draft.OverridesNothing);
        Assert.False(RecordDraft.For(Film(runtime: 119), draft.Build(119, null), rowMinutes: 139).Runtime.Overridden);
    }

    // ============================================================ the value a tick starts from

    /// <summary>
    /// Ticking an override fills an empty box with the value the site shows, so the value he means to change
    /// is the one he starts from.
    /// </summary>
    /// <remarks>
    /// The directors case is the one that drove it: correcting one name in "A &amp; B &amp; C" meant retyping
    /// all three, and the separator the file wants is the ampersand the sentence shows -- MoviePipeline splits
    /// a directors override on it -- so what the fill puts in the box round-trips.
    /// </remarks>
    [Fact]
    public void TickingAnOverrideFillsTheBoxWithWhatTheSiteShows()
    {
        // TWO directors, because one would never show the separator, and the separator is the half that has
        // to agree with the file: MoviePipeline splits a directors override on the ampersand.
        var two = EditorCatalogTests.Film(550, "Fight Club", 139, 0.5, "David Fincher", "Jim Uhls");
        Assert.Equal("David Fincher & Jim Uhls", RecordDraft.For(two).Directors.Resolved);

        var draft = RecordDraft.For(Film());

        foreach (var field in draft.Fields) field.Tick(true);

        Assert.Equal("550", draft.TmdbId.Typed);
        Assert.Equal("Fight Club", draft.DisplayTitle.Typed);
        Assert.Equal("Fight Club", draft.SortTitle.Typed);
        Assert.Equal("1995", draft.Year.Typed);
        Assert.Equal("139", draft.Runtime.Typed);
        Assert.Equal("David Fincher", draft.Directors.Typed);

        // The shortlist has no resolved value to show: a record either has candidates kept for it, which
        // pre-fill as themselves, or it has none and there is nothing a tick could put in the box.
        Assert.Equal("", draft.Candidates.Typed);

        // And the sentence beside each box named the same value all along, which is the half that would
        // otherwise drift: a sentence saying one value over a box holding another.
        foreach (var field in draft.Fields.Where(f => f.Resolved.Length > 0))
            Assert.Contains(field.Resolved, field.Unset, StringComparison.Ordinal);
    }

    /// <summary>
    /// A field the site shows nothing for ticks to an empty box, which is the state A27's "nothing is entered
    /// yet" sentence is for.
    /// </summary>
    [Fact]
    public void AFieldWithNothingToShowTicksToAnEmptyBox()
    {
        var draft = RecordDraft.For(Film() with { Y = null, Dir = [], Ag = "", Own = null });

        draft.Year.Tick(true);
        draft.Directors.Tick(true);
        draft.AppleGenre.Tick(true);

        Assert.Equal("", draft.Year.Typed);
        Assert.Equal(FieldDraft.NothingEntered, draft.Year.Describe());
        Assert.Equal("", draft.Directors.Typed);
        Assert.Equal("Overridden to empty.", draft.Directors.Describe());
        Assert.Equal("", draft.AppleGenre.Typed);
    }

    /// <summary>
    /// Re-ticking a box he has typed into hands back what HE typed, and clearing a box is still a value.
    /// </summary>
    /// <remarks>
    /// The fill is for an empty box only. Replacing his text with the pipeline's on a second tick would throw
    /// away the correction he was in the middle of making, and refilling a box he deliberately emptied would
    /// make "Overridden to empty." -- which is the whole point of A27 for a text field -- unreachable.
    /// </remarks>
    [Fact]
    public void TheFillIsForAnEmptyBoxAloneSoHisOwnTextAndHisOwnEmptySurvive()
    {
        var draft = RecordDraft.For(Film());

        draft.DisplayTitle.Tick(true);
        draft.DisplayTitle.Typed = "Fight Club (1999)";
        draft.DisplayTitle.Tick(false);
        draft.DisplayTitle.Tick(true);

        Assert.Equal("Fight Club (1999)", draft.DisplayTitle.Typed);

        draft.SortTitle.Tick(true);
        draft.SortTitle.Typed = "";
        Assert.Equal("Overridden to empty.", draft.SortTitle.Describe());
        Assert.Equal("", draft.SortTitle.Typed);
    }

    /// <summary>
    /// A draft is untouched until something in it changes, which is what lets the page rebuild one from the
    /// file without asking.
    /// </summary>
    /// <remarks>
    /// Compared rather than flagged: <see cref="RecordDraft.Choose"/> alone writes four properties across two
    /// fields, and a handler nobody remembered to flag would make the page throw away typing it believed was
    /// not there.
    /// </remarks>
    [Fact]
    public void ADraftIsTouchedByAnythingASaveWouldRead()
    {
        var film = Film();

        Assert.False(RecordDraft.For(film).Touched);

        // Pre-filled from the file and still untouched: what it was BUILT with is the baseline.
        var saved = RecordDraft.For(film, new RecordOverride(TmdbId: 807, Runtime: 139));
        Assert.False(saved.Touched);

        var ticked = RecordDraft.For(film);
        ticked.Year.Tick(true);
        Assert.True(ticked.Touched);

        var typed = RecordDraft.For(film);
        typed.DisplayTitle.Typed = "Se7en";
        Assert.True(typed.Touched);

        var chosen = RecordDraft.For(film, new RecordOverride(Candidates: [807, 808], Runtime: 139));
        Assert.False(chosen.Touched);
        chosen.Choose(807);
        Assert.True(chosen.Touched);

        var extra = RecordDraft.For(film);
        extra.AddExtra();
        Assert.True(extra.Touched);

        // Being LEFT is not a change to what would be written: it is where an error is allowed to appear.
        var left = RecordDraft.For(film);
        left.Year.Left = true;
        Assert.False(left.Touched);
    }

    // ============================================================ the sentence as a relation and a value

    /// <summary>
    /// A record the pipeline matched to nothing and holds no year, directors, Apple genre or purchase
    /// information for -- five of the nine fields resolve to nothing, which is the editor's ordinary row.
    /// </summary>
    /// <remarks>
    /// Shared by the two tests that need it so the two cannot drift apart: one asserts that each absence has
    /// its own word and never an empty cell, and
    /// <see cref="EveryFieldSaysHowItsValueRelatesToTheRecord"/> runs its relation leg over this state as
    /// well as over a matched film. That leg had the matched film as its only subject, so it could not fail
    /// in the state where its own invariant was false.
    /// </remarks>
    private static RecordDraft Blank() =>
        RecordDraft.For(Film() with { I = 0, Y = null, Dir = [], Ag = "", Own = null });

    /// <summary>
    /// Each field says how its value relates to the record, in the words its own sentence already used.
    /// </summary>
    /// <remarks>
    /// <b>Why the relation has to be carried deliberately.</b> Each state sentence does four jobs at once --
    /// the value, the state, the relation and the negative -- so showing the bare value keeps the first and
    /// silently drops the other three. The state is the checkbox's own; the relation is this member and the
    /// negative is <see cref="FieldDraft.Blank"/>. A single wording is wrong for three of the nine, which is
    /// why this is per field and not one column heading: the runtime is not shown, it is written.
    /// </remarks>
    [Fact]
    public void EveryFieldSaysHowItsValueRelatesToTheRecord()
    {
        var movie = Film() with { Ag = "Drama", Own = "Bought 12/04/2019", Srt = "Seven" };
        var draft = RecordDraft.For(movie);

        Assert.Equal("The site uses TMDB id", draft.TmdbId.Relation);
        Assert.Equal("The site shows", draft.DisplayTitle.Relation);
        Assert.Equal("The site sorts this under", draft.SortTitle.Relation);
        Assert.Equal("The site shows", draft.Year.Relation);
        Assert.Equal("Saved as", draft.Runtime.Relation);
        Assert.Equal("The site shows", draft.Directors.Relation);
        Assert.Equal("The site shows", draft.AppleGenre.Relation);
        Assert.Equal("The site shows", draft.PurchaseInfo.Relation);

        // THE SHORTLIST SPEAKS NO RELATION, IN THIS STATE OR ANY OTHER, and that is the field rather than an
        // omission: FieldDraft.Candidates takes no resolved value at all, so ShortValue is its Blank word in
        // every render and the relation is empty alongside it in every render. Until 2026-12-24 this read
        // "Kept for this record", which the markup spoke in front of "None kept." 100% of the time --
        // including after the owner had typed a shortlist into the box beside it.
        Assert.Equal("", draft.Candidates.Relation);
        Assert.Equal("None kept.", draft.Candidates.ShortValue);

        // THE RULE, STRUCTURALLY: a field speaks a relation exactly when it has a value for the relation to
        // be about, and never where its Blank word is standing alone. This replaced "no field's relation is
        // blank", which is the assertion that let the blank arm through -- and it still catches what that one
        // was for, because a tenth field added with a value and no relation fails it just the same.
        Assert.All(draft.Fields, f => Assert.Equal(f.ShortValue == f.Blank, f.Relation.Length == 0));

        // AND EACH IS WORDING ITS OWN SENTENCE ALREADY USES, which is what stops the nine drifting into nine
        // paraphrases of one relation, and what makes "take it from the sentence" a rule rather than advice.
        //
        // ORDINAL, AND IT USED TO IGNORE CASE. The looseness was there for the shortlist alone, whose
        // sentence puts the verb in the middle ("are kept for this record") so that only the words matched
        // and not the capital. The shortlist speaks no relation at all now, so nothing needs the looseness
        // and every remaining relation is in its own sentence verbatim -- tightened and re-run, not assumed.
        //
        // OVER BOTH FIXTURES, AND THAT IS THE WHOLE POINT OF THIS LEG. It ran against a matched film alone,
        // which is the one state where it was true -- so it passed in that state and could not fail in the
        // state where it was false. Unset has two arms: the TMDB id's is "Not overridden. The site uses TMDB
        // id 550." where there is a match and "Not overridden. The site has no TMDB match for this record."
        // where there is not, and the wording "The site uses TMDB id" is in the first and not the second.
        // That was the live defect this leg is named for and did not catch. Relation is empty in that arm
        // now, and the empty string is in every sentence, so what the rule reads is "whatever is SPOKEN is
        // wording the field's own sentence uses" -- which holds in both arms and fails the moment the
        // wording is spoken unconditionally again.
        static void EachRelationIsWordingItsOwnSentenceUses(RecordDraft subject) =>
            Assert.All(
                subject.Fields, f => Assert.Contains(f.Relation, f.Unset, StringComparison.Ordinal));

        EachRelationIsWordingItsOwnSentenceUses(draft);
        EachRelationIsWordingItsOwnSentenceUses(Blank());
    }

    /// <summary>
    /// What a split row shows is the bare value, with the unit where there is one and nothing else.
    /// </summary>
    /// <remarks>
    /// The quotation marks, the "Not overridden." and the rest of the sentence are what turned a 50 to 60
    /// character sentence into two and three wrapped lines inside a 32 to 42 character column. Keeping any
    /// of them here would keep the wrap this is for.
    /// </remarks>
    [Fact]
    public void TheShownValueIsTheBareValueAndNotTheSentenceAroundIt()
    {
        var movie = Film() with { Ag = "Drama", Own = "Bought 12/04/2019", Srt = "Seven" };
        var draft = RecordDraft.For(movie);

        Assert.Equal("550", draft.TmdbId.ShortValue);
        Assert.Equal("Fight Club", draft.DisplayTitle.ShortValue);
        Assert.Equal("Seven", draft.SortTitle.ShortValue);
        Assert.Equal("1995", draft.Year.ShortValue);
        Assert.Equal("139 minutes", draft.Runtime.ShortValue);
        Assert.Equal("David Fincher", draft.Directors.ShortValue);
        Assert.Equal("Drama", draft.AppleGenre.ShortValue);
        Assert.Equal("Bought 12/04/2019", draft.PurchaseInfo.ShortValue);

        Assert.All(
            draft.Fields,
            f => Assert.DoesNotContain("Not overridden", f.ShortValue, StringComparison.Ordinal));
        Assert.All(draft.Fields, f => Assert.DoesNotContain("\"", f.ShortValue, StringComparison.Ordinal));

        // And every one of them still opens with the value the file itself would hold, so the cell and the
        // box cannot name two different things.
        foreach (var field in draft.Fields.Where(f => f.Resolved.Length > 0))
            Assert.StartsWith(field.Resolved, field.ShortValue, StringComparison.Ordinal);
    }

    /// <summary>
    /// A field the pipeline has nothing for shows a word for that, never an empty cell.
    /// </summary>
    /// <remarks>
    /// <b>A bare value cannot carry the negative.</b> Five of the nine resolve to nothing in the ordinary
    /// case, and for directors, Apple genre and purchase information the sentence is the only copy of what
    /// the pipeline decided anywhere on this screen -- so an empty cell would DELETE that, which is a worse
    /// outcome than the wrap it was meant to fix.
    /// </remarks>
    [Fact]
    public void AFieldWithNothingToShowHasItsOwnWordForItAndNeverAnEmptyCell()
    {
        var draft = Blank();

        // Each absence gets the word its own sentence means, because they are not the same absence: a record
        // with no match, a shortlist that keeps nothing, and a field the site simply shows nothing for.
        Assert.Equal("No match.", draft.TmdbId.ShortValue);
        Assert.Equal("None kept.", draft.Candidates.ShortValue);
        Assert.Equal("None.", draft.Year.ShortValue);
        Assert.Equal("None.", draft.Directors.ShortValue);
        Assert.Equal("None.", draft.AppleGenre.ShortValue);
        Assert.Equal("None.", draft.PurchaseInfo.ShortValue);

        Assert.All(draft.Fields, f => Assert.False(string.IsNullOrWhiteSpace(f.Blank)));
        Assert.All(draft.Fields, f => Assert.False(string.IsNullOrWhiteSpace(f.ShortValue)));

        // AND NONE OF IT IS EVER TYPED INTO THE FILE. Tick fills an empty box from Resolved, so a word
        // written for a reader that had been folded into Resolved instead would be in the box, and the next
        // Save would write "None." into record-store.json as the owner's own correction.
        foreach (var field in draft.Fields) field.Tick(true);

        Assert.Equal("", draft.TmdbId.Typed);
        Assert.Equal("", draft.Candidates.Typed);
        Assert.Equal("", draft.Year.Typed);
        Assert.Equal("", draft.Directors.Typed);
        Assert.DoesNotContain(draft.Fields, f => f.Typed.Contains("None", StringComparison.Ordinal));
        Assert.DoesNotContain(draft.Fields, f => f.Typed.Contains("No match", StringComparison.Ordinal));
    }

    /// <summary>
    /// The runtime is SAVED and not shown, and nothing added beside it says otherwise.
    /// </summary>
    /// <remarks>
    /// M3: the record's own published runtime is written whether the box is ticked or not -- RecordDraft's
    /// comment on the field calls a sentence claiming otherwise "a lie about the file" -- so this is the one
    /// field of the nine whose relation may not be "The site shows". Its sentence contains no such clause to
    /// take one from, which is the check below.
    /// </remarks>
    [Fact]
    public void TheRuntimeIsSavedRatherThanShownAndNothingBesideItSaysOtherwise()
    {
        var draft = RecordDraft.For(Film());

        Assert.Equal("Saved as", draft.Runtime.Relation);
        Assert.Equal("139 minutes", draft.Runtime.ShortValue);
        Assert.DoesNotContain("show", draft.Runtime.Relation, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("show", draft.Runtime.Unset, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("show", draft.Runtime.ShortValue, StringComparison.OrdinalIgnoreCase);

        // ADDED ALONGSIDE THE SENTENCE AND NOT INSTEAD OF IT. Describe() is also the whole read-only view,
        // rendered as prose where nothing is editable, so rewriting it would empty that view.
        Assert.Equal(
            "Not overridden. Saved as 139 minutes so this record can still be found after the next build.",
            draft.Runtime.Describe());

        // THE UNIT IS ON THE SHOWN VALUE AND NOT ON Resolved, which is what a tick types into the box: the
        // cell has to read "139 minutes" and the box has to hold a whole number this type will accept.
        Assert.Equal("139", draft.Runtime.Resolved);
        draft.Runtime.Tick(true);
        Assert.Equal("139", draft.Runtime.Typed);
        Assert.Null(draft.ProblemFor(draft.Runtime));
    }
}
