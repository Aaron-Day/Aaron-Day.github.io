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
    public void ADraftBuiltOverAnotherShortlistWasNotBuiltAsThisOne()
    {
        var draft = RecordDraft.For(Film(), new RecordOverride(Candidates: [807, 550]));

        Assert.True(draft.BuiltAs(RecordDraft.For(Film(), new RecordOverride(Candidates: [807, 550]))));
        Assert.False(draft.BuiltAs(RecordDraft.For(Film(), new RecordOverride(Candidates: [807]))));
    }

    [Fact]
    public void AnUntouchedFieldIsNotAnOverrideAndYieldsNothing()
    {
        var draft = RecordDraft.For(Film());

        Assert.All(draft.Fields, f => Assert.False(f.Overridden));
        Assert.All(draft.Fields, f => Assert.Equal(string.Empty, f.Typed));
        Assert.Null(draft.DisplayTitle.AsText);
        Assert.Null(draft.TmdbId.AsNumber);
        Assert.False(draft.AnyProblem);

        // NO SHORTLIST EITHER, and this is the only field whose absence is not a FieldDraft's doing: the
        // form has no control for one, so a record that was not opened with candidates has none to write.
        Assert.Empty(draft.Offered);
        Assert.Null(draft.Build(139, null).Candidates);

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
        // compared equal to empty, and MovieEditor removed the WHOLE entry -- note, echo and all -- and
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

    /// <summary>
    /// What the record form can no longer say, and who can still say it.
    /// </summary>
    /// <remarks>
    /// This test used to be AnOverriddenEmptyFieldIsAnOverrideToEmptyAndNotAnOmission, and it pinned the
    /// capability the override checkbox existed for: a ticked box over an empty input wrote <c>""</c>, which
    /// the reader accepts and the build reads as "this field HAS no content" rather than as "this field is
    /// not corrected". The boxes went on 2026-12-24 because the owner asked for a populated field to mean
    /// overridden, and he was asked the question this turned on first -- whether there was ever a field he
    /// wanted published as deliberately blank -- and answered that he only ever sets values. So the
    /// capability retired with the control. The episode screen kept its four boxes and so kept the empty
    /// assertion until 2026-12-25, when the owner extended the same answer to them; NOTHING in the editor
    /// can publish an empty value now, and what this pins is both halves of that -- the form writes nothing
    /// for an empty box, and a field reopened over a stored empty value writes nothing either.
    /// <para>A box of spaces is not an override either. The value written is the trimmed one, so treating an
    /// untrimmed box as an override would write a correction whose content is nothing, which is the very
    /// assertion the owner says he never makes.</para>
    /// </remarks>
    [Fact]
    public void AnEmptyBoxIsNoOverrideAndNoFieldCanPublishEmptyAnyMore()
    {
        var draft = RecordDraft.For(Film());

        Assert.False(draft.AppleGenre.Overridden);
        Assert.Null(draft.AppleGenre.AsText);

        draft.AppleGenre.Typed = "   ";
        Assert.False(draft.AppleGenre.Overridden);
        Assert.Null(draft.AppleGenre.AsText);
        Assert.Null(draft.Build(139, null).AppleGenre);
        Assert.True(draft.OverridesNothing);
        Assert.Null(draft.ProblemFor(draft.AppleGenre));

        draft.AppleGenre.Typed = "Drama";
        Assert.True(draft.AppleGenre.Overridden);
        Assert.Equal("Drama", draft.Build(139, null).AppleGenre);

        // AND NO FIELD IN THE APP CAN PUBLISH EMPTY ANY MORE, which is what this test's second half used to
        // pin the other way round. The episode screen's four passed ownBox until 2026-12-25 and so opened
        // ticked over a saved "", which is what wrote "" back; the boxes went at the owner's request and the
        // parameter went with them. A field opened over a stored "" now holds an empty box, and an empty box
        // is no override -- so the member is dropped rather than written back, which is the capability being
        // given up stated as the behaviour a save really has.
        var reopened = FieldDraft.Text("overview", "Not overridden.", saved: "", resolved: "Something");
        Assert.False(reopened.Overridden);
        Assert.Null(reopened.AsText);
    }

    /// <summary>
    /// Two states on a text field and no third one anywhere, because the third state needed a control no
    /// screen has any more. The sentences themselves did not change; what changed is which of them is
    /// reachable.
    /// </summary>
    /// <remarks>
    /// This ended with a boxed field reaching "Overridden to empty." until 2026-12-25. The episode screen's
    /// four boxes were the last callers of <c>ownBox</c>, both went with the owner's answer, and
    /// <c>Describe()</c>'s two empty arms went with them rather than being left as branches nobody can
    /// enter. What is pinned here instead is that the sentence is GONE from a text field's reachable set.
    /// </remarks>
    [Fact]
    public void ATextFieldHasTwoStatesAndNoControlCanReachAThird()
    {
        var draft = RecordDraft.For(Film());
        var field = draft.DisplayTitle;

        var unset = field.Describe();
        field.Typed = "Se7en";
        var value = field.Describe();

        string[] two = [unset, value];
        Assert.All(two, s => Assert.False(string.IsNullOrWhiteSpace(s)));
        Assert.Equal(2, two.Distinct(StringComparer.Ordinal).Count());
        Assert.Contains("Se7en", value, StringComparison.Ordinal);

        // Emptying the box returns the field to the first sentence rather than reaching a third: there is no
        // state between "not corrected" and "corrected to this".
        field.Typed = "";
        Assert.Equal(unset, field.Describe());

        // A box of spaces is the other way in and it lands on the same sentence, so no reachable state of a
        // text field says "empty" at all.
        field.Typed = "   ";
        Assert.Equal(unset, field.Describe());
        Assert.All(
            [unset, value, field.Describe()],
            s => Assert.DoesNotContain("empty", s, StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>
    /// An integer field has two states, and the error for a claimed empty box belongs to the one field a
    /// control elsewhere claims.
    /// </summary>
    /// <remarks>
    /// It read "...NeedsABox" and ended on an <c>ownBox</c> field until 2026-12-25. The sentence is not dead
    /// -- pressing the Match option over a record with no id to prefill claims the TMDB id and leaves its box
    /// empty -- so the second half asks the field that can still be in that state instead of inventing one
    /// that cannot.
    /// </remarks>
    [Fact]
    public void AnIntegerFieldHasTwoStatesAndTheClaimedEmptyBoxErrorBelongsToTheGovernedField()
    {
        var draft = RecordDraft.For(Film());
        var field = draft.Year;

        var unset = field.Describe();
        Assert.Null(draft.ProblemFor(field));
        field.Typed = "1999";
        var value = field.Describe();

        // Two states and not three, and now for TWO reasons. "Overridden to empty" was always unreachable on
        // an int?, so no state of this field ever said it; and with no box, an empty one is simply not an
        // override, so the field cannot be claimed and empty at the same time either.
        Assert.Null(draft.ProblemFor(field));
        Assert.All([unset, value], s => Assert.DoesNotContain("empty", s, StringComparison.OrdinalIgnoreCase));
        Assert.Contains("1999", value, StringComparison.Ordinal);

        field.Typed = "";
        Assert.False(field.Overridden);
        Assert.Null(draft.ProblemFor(field));

        // THE ERROR STILL EXISTS, on the field a control elsewhere claims. Blank() has no TMDB match, so the
        // option's prefill has nothing to offer and the box stays empty while the field is claimed -- the
        // state the sentence is for, and the only one left in the app.
        var governed = Blank();
        governed.Decide(RecordDraft.MatchDecision.Id);

        Assert.True(governed.TmdbId.Overridden);
        Assert.Equal("", governed.TmdbId.Typed);
        Assert.Equal("Overridden, but no value is entered yet.", governed.TmdbId.Describe());
        Assert.Equal("Overridden, but no value is entered yet.", governed.TmdbId.Problem);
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
        draft.Decide(RecordDraft.MatchDecision.Id);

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
        draft.Decide(RecordDraft.MatchDecision.Id);
        draft.TmdbId.Typed = " 550 ";

        Assert.Null(draft.ProblemFor(draft.TmdbId));
        Assert.Equal(550, draft.TmdbId.AsNumber);
        Assert.Equal(550, draft.Build(139, null).TmdbId);
    }

    [Fact]
    public void AYearOutsideTheRangeTheReaderAcceptsIsAFieldError()
    {
        // TYPED AND NOT TICKED: a populated box IS the override on this field, so the error needs no
        // control pressed first. That is the whole of Change B as a field sees it.
        var draft = RecordDraft.For(Film());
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
        draft.Decide(RecordDraft.MatchDecision.Id);

        foreach (var typed in new[] { "0", "-5" })
        {
            draft.TmdbId.Typed = typed;
            draft.Runtime.Typed = typed;

            // The suggestion has to be one he can carry out: this field has no override box, so the sentence
            // names the control that is actually there, from the constants its options render from. It used
            // to offer "a different option", which meant the shortlist -- the one option that asserted an
            // absent match. With that gone there is exactly one other option and the sentence names it.
            Assert.Equal(
                "Enter a TMDB id of 1 or more. To leave the match to the build instead, choose \""
                + FieldDraft.LeaveMatchAlone + "\" under \"" + FieldDraft.MatchLegend + "\".",
                draft.ProblemFor(draft.TmdbId));
            Assert.Equal("Enter a runtime of 1 minute or more.", draft.ProblemFor(draft.Runtime));
        }

        Assert.Contains("positive", Refused(new RecordOverride(TmdbId: 0, Runtime: 139)).Message, StringComparison.Ordinal);
        Assert.Contains("positive", Refused(new RecordOverride(TmdbId: 550, Runtime: -5)).Message, StringComparison.Ordinal);
    }

    /// <summary>
    /// The shortlist's rules are the READER'S now, because the form has no field that can break them.
    /// </summary>
    /// <remarks>
    /// This was ACandidateListAcceptsSeveralIdsAndRejectsADuplicate, and it pinned three field errors on an
    /// input the owner typed ids into: a duplicate, an unparsable id, and the comma format. That input went
    /// on 2026-12-24 -- he does not keep shortlists, and said so -- so those three messages went with it.
    /// What CANNOT go is the rules themselves: the format still accepts the member, hand-written entries
    /// still reach the reader, and the reader is now the only thing standing between a mistyped shortlist and
    /// the store. Each rule is asserted here against the reader so that retiring the field did not quietly
    /// retire the check, and so the next person to look for "where is the duplicate rule" finds it.
    /// <para>A list the form passes through is never re-validated by it, which is the point of a pass-through
    /// and is also why it cannot introduce a violation: the ids come out of a file the reader already
    /// accepted and go back unchanged.</para>
    /// </remarks>
    [Fact]
    public void TheShortlistRulesLiveInTheReaderNowAndTheFormCannotBreakThem()
    {
        var draft = RecordDraft.For(Film(), new RecordOverride(Candidates: [807, 808], Runtime: 139));

        // No field for it, so nothing on the form can type one -- the ids travel as values, not as text.
        Assert.DoesNotContain(draft.Fields, f => f.Label.Contains("andidate", StringComparison.Ordinal));
        Assert.Equal([807, 808], draft.Offered);
        Assert.Equal([807, 808], draft.Build(139, null).Candidates!);
        Assert.False(draft.AnyProblem);

        // The three rules the retired field used to state, each still enforced one layer down.
        Assert.Contains("807 twice", Refused(new RecordOverride(Candidates: [807, 807], Runtime: 139)).Message,
            StringComparison.Ordinal);
        Assert.Contains("positive", Refused(new RecordOverride(Candidates: [0], Runtime: 139)).Message,
            StringComparison.Ordinal);
        Assert.Contains("candidates", Refused(new RecordOverride(Candidates: [], Runtime: 139)).Message,
            StringComparison.Ordinal);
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

    /// <summary>
    /// An id and a shortlist mean opposite things, and the form can no longer hold both at once.
    /// </summary>
    /// <remarks>
    /// <b>THIS USED TO BE A GUARD AND IS NOW A STRUCTURAL FACT, which is why the field error it pinned is
    /// gone.</b> While the form had a candidates field the pair was representable in memory -- two
    /// <c>Overridden</c> booleans, either of them settable -- so <c>RecordDraft.ProblemFor</c> refused it as a
    /// field error with a message and a focus move, rather than letting the reader refuse it as an
    /// operation-level sentence about a record the owner cannot see. There is no second field now, and
    /// <c>Build</c> writes the shortlist it carries ONLY where no id is written, so no sequence of presses or
    /// keystrokes produces a record that sets both.
    /// <para>The reader's rule is asserted here rather than assumed, because it is the thing that makes the
    /// condition in <c>Build</c> load-bearing: without it, passing a hand-written shortlist through beside a
    /// freshly chosen id would throw from <c>ToValidatedJson</c> on a save the owner had every reason to
    /// expect to work.</para>
    /// </remarks>
    [Fact]
    public void AnIdAndAShortlistAreNeverWrittenTogetherBecauseTheyMeanOppositeThings()
    {
        // Saved WITH a shortlist, which is the state A31's per-candidate shortcuts exist in: it offers the
        // ids he already saw as values, so no id has to be retyped to decide between them.
        var draft = RecordDraft.For(Film(), new RecordOverride(Candidates: [807, 808], Runtime: 139));
        Assert.Equal([807, 808], draft.Offered);
        Assert.Equal([807, 808], draft.Build(139, null).Candidates!);
        Assert.Null(draft.Build(139, null).TmdbId);

        // The reader's rule, which is what the condition in Build is protecting the owner from meeting.
        Assert.Contains("opposite things",
            Refused(new RecordOverride(TmdbId: 550, Candidates: [807, 808], Runtime: 139)).Message,
            StringComparison.Ordinal);

        // DECIDING AN ID RESOLVES THE SHORTLIST, which is what the retired field did when a press cleared it.
        // Every way of asserting an id is checked, because the list is dropped by Build and not by the press:
        // a path that set the id without going through a press would otherwise write the refused pair.
        foreach (var assertId in new Action[]
                 {
                     () => draft.Choose(807),
                     () => draft.Decide(RecordDraft.MatchDecision.Id),
                     () => { draft.Decide(RecordDraft.MatchDecision.Id); draft.TmdbId.Typed = "550"; },
                 })
        {
            draft.Decide(RecordDraft.MatchDecision.Alone);
            assertId();

            var written = draft.Build(139, null);
            Assert.NotNull(written.TmdbId);
            Assert.Null(written.Candidates);
            Assert.False(draft.AnyProblem);
        }

        // AND GOING BACK HANDS THE SHORTLIST BACK. The ids were never the id field's to lose: they are read
        // from the file once and written from there, so leaving the match to the build restores the record
        // the owner opened rather than a thinner one.
        draft.Decide(RecordDraft.MatchDecision.Alone);
        Assert.Equal([807, 808], draft.Build(139, null).Candidates!);
        Assert.Null(draft.Build(139, null).TmdbId);
        Assert.False(draft.AnyProblem);
    }

    /// <summary>
    /// The two-way decision, which is what the two override checkboxes became. Every press writes the id
    /// field's claim, so the control and the field cannot disagree about which option is checked -- and
    /// exactly one of the readers is true in each state.
    /// </summary>
    /// <remarks>
    /// The states are walked in a cycle rather than from a fresh draft each time, because the defect this
    /// replaces was not a single bad state: it was that two independent booleans let a SEQUENCE of presses
    /// arrive somewhere neither press meant. A per-state test would pass on two booleans as well.
    /// <para>IT WAS A THREE-WAY DECISION UNTIL 2026-12-24. The third option kept a shortlist and decided
    /// nothing; it went because the owner does not keep shortlists. What the cycle still has to prove is that
    /// no press leaves the group with nothing checked, which is now easier to get wrong rather than harder:
    /// with two options, an unchecked group is a 4.1.2 defect in the smallest possible radio group, and the
    /// state a hand-written shortlist record opens in is the one that would produce it.</para>
    /// </remarks>
    [Fact]
    public void EveryMatchDecisionLeavesExactlyOneOptionCheckedAndNoneOfThemIsTheShortlist()
    {
        var draft = RecordDraft.For(Film(), new RecordOverride(Candidates: [807, 808], Runtime: 139));

        void OnlyOne(bool alone, bool ownId, int chosen = 0)
        {
            Assert.Equal(alone, draft.LeftAlone);
            Assert.Equal(ownId, draft.ChoseOwnId);
            Assert.Equal(chosen != 0, draft.Chose(chosen));

            // ONE OPTION CHECKED AND NEVER NONE: the generic id option, the alone option and the two
            // per-candidate radios share one group, and exactly one of them answers for the draft's state.
            Assert.Equal(1, new[] { alone, ownId }.Count(c => c) + draft.Offered.Count(draft.Chose));
            Assert.Null(draft.ProblemFor(draft.TmdbId));
        }

        // A RECORD HOLDING A SHORTLIST OPENS WITH THE ALONE OPTION CHECKED (C3), not with nothing checked.
        OnlyOne(alone: true, ownId: false);
        Assert.Equal(RecordDraft.MatchDecision.Alone, draft.Decided);

        draft.Decide(RecordDraft.MatchDecision.Id);
        draft.TmdbId.Typed = "550";
        OnlyOne(alone: false, ownId: true);
        Assert.Equal(RecordDraft.MatchDecision.Id, draft.Decided);

        // A candidate shortcut is the Id decision with that candidate's value, so its own radio takes the
        // check from the generic option rather than both being checked.
        draft.Choose(808);
        OnlyOne(alone: false, ownId: false, chosen: 808);
        Assert.False(draft.Chose(807));

        // Typing over a chosen candidate moves the check to the generic option, because the value is no
        // longer that candidate's. Nothing about the decision changed.
        draft.TmdbId.Typed = "550";
        OnlyOne(alone: false, ownId: true);

        // And the id's text is gone rather than sitting in a field the decision control does not save -- an
        // error he did not make. What it is set aside into is SetAside's business and the test below's.
        draft.Decide(RecordDraft.MatchDecision.Alone);
        OnlyOne(alone: true, ownId: false);
        Assert.Equal("", draft.TmdbId.Typed);
        Assert.False(draft.AnyProblem);

        // Leaving it alone writes no id, and hands back the shortlist the file came with.
        Assert.Null(draft.Build(139, null).TmdbId);
        Assert.Equal([807, 808], draft.Build(139, null).Candidates!);
    }

    /// <summary>
    /// C1. A shortlist the file already holds survives a save made through a form that has no control for
    /// one, and keeps its entry alive while it does.
    /// </summary>
    /// <remarks>
    /// <b>THIS IS THE DATA LOSS THE SHORTLIST'S RETIREMENT COULD HAVE CAUSED IN SILENCE.</b>
    /// <c>RecordDraft.Build</c> names every member of <c>RecordOverride</c> by hand, so taking the candidates
    /// field off the form without reading the saved list back would have written <c>null</c> for it on every
    /// save: any record already holding candidates would lose them the next time the owner corrected
    /// something else about it, with nothing said and nothing going red. No film record holds any today, but
    /// <c>RecordStore</c> contemplates hand-written entries and the format still accepts the member, so the
    /// list is read and written back as inert pass-through.
    /// <para>The second half is <see cref="RecordDraft.OverridesNothing"/>: a shortlist is a correction the
    /// reader keeps, so a draft holding only one must not compare equal to the empty record -- the page
    /// removes the WHOLE entry for one that does, note and sheet echo included, and reports a success.</para>
    /// </remarks>
    [Fact]
    public void AShortlistTheFileAlreadyHoldsSurvivesASaveThatNeverMentionsIt()
    {
        var draft = RecordDraft.For(Film(), new RecordOverride(Candidates: [807, 808], Runtime: 139));

        // Read back out of the file and never typed, so a page offering Save only on a change still sees none.
        Assert.False(draft.Touched);
        Assert.Equal([807, 808], draft.Build(139, null).Candidates!);
        Assert.False(draft.OverridesNothing);

        // And a correction made somewhere else on the form carries it through unchanged rather than over it.
        draft.Directors.Typed = "David Fincher & Jim Uhls";
        var written = draft.Build(139, null);
        Assert.Equal([807, 808], written.Candidates!);
        Assert.Equal("David Fincher & Jim Uhls", written.Directors);
    }

    /// <summary>
    /// C3. The shortlist the pass-through carries is data the decision machine never consults, so a record
    /// holding one opens with a radio CHECKED.
    /// </summary>
    /// <remarks>
    /// Were the passed-through list to reach <see cref="RecordDraft.Decided"/>, a hand-written shortlist
    /// record would open with no radio checked at all in a two-option group -- a 4.1.2 defect invisible until
    /// someone opened such a record, which on this store means never until it happens. The ids are still
    /// OFFERED as values, which is A31 and is a different thing from a decision: pressing one of them is how
    /// the shortlist gets resolved.
    /// </remarks>
    [Fact]
    public void AShortlistTheFileHoldsLeavesTheDecisionGroupWithARadioChecked()
    {
        var draft = RecordDraft.For(Film(), new RecordOverride(Candidates: [807, 808], Runtime: 139));

        Assert.Equal(RecordDraft.MatchDecision.Alone, draft.Decided);
        Assert.True(draft.LeftAlone);
        Assert.False(draft.ChoseOwnId);
        Assert.False(draft.Chose(807));

        // A31: the ids he has already seen are offered as values, so nothing is retyped to decide between them.
        Assert.Equal([807, 808], draft.Offered);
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

        // Back to the alone option empties the id box; pressing the generic id option then offers back what
        // he typed. Decide(Alone) alone never refills the id, so the assertion has to follow it with this.
        draft.Decide(RecordDraft.MatchDecision.Alone);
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
    /// The one field a value can be typed into without saving it, and the error that says so without naming
    /// a control it has not got.
    /// </summary>
    /// <remarks>
    /// <b>IT IS ONE FIELD NOW AND IT WAS TWO.</b> The TMDB id and the candidate list were both governed by
    /// the decision control, so neither could tell him to tick a box, and each named the option that WOULD
    /// save its value -- SC 3.3.3 asks the suggestion to be one he can carry out, not merely to be present.
    /// The shortlist went on 2026-12-24 and the id is what is left.
    /// <para><b>AND THE SEVEN OTHER FIELDS NO LONGER HAVE THAT ERROR AT ALL.</b> Their boxes went with the
    /// shortlist, so a typed value IS saved and there is nothing to warn about: the state this error
    /// described -- typed, and not saved, because a control elsewhere says so -- is now reachable on the id
    /// alone. The "Tick that box" message was the episode screen's until 2026-12-25 and went with its four
    /// boxes, so the id's is the ONLY error of this kind left in the app and there is no checkbox wording
    /// anywhere for it to be confused with.</para>
    /// </remarks>
    [Fact]
    public void OnlyTheIdCanHoldAValueItWillNotSaveAndItsErrorNamesTheOptionAndNoCheckbox()
    {
        var draft = RecordDraft.For(Film(), null);

        Assert.Equal(FieldDraft.DecideMatchById, draft.TmdbId.GoverningChoice);
        Assert.Equal([draft.TmdbId], draft.Fields.Where(f => f.GoverningChoice.Length > 0));

        // NO FIELD OF THIS FORM TELLS HIM TO TICK ANYTHING, because none of them has anything to tick: a
        // typed value is the override, so every one of these is simply saved.
        foreach (var field in draft.Fields.Where(f => f.GoverningChoice.Length == 0))
        {
            field.Typed = field.Shape == FieldShape.Integer ? "1999" : "whatever";
            Assert.True(field.Overridden);
            Assert.Null(field.Problem);
            field.Typed = string.Empty;
            Assert.False(field.Overridden);
            Assert.Null(field.Problem);
        }

        draft.TmdbId.Typed = "550";
        var onTheId = draft.ProblemFor(draft.TmdbId);
        Assert.NotNull(onTheId);
        Assert.DoesNotContain("Tick", onTheId, StringComparison.Ordinal);

        // AND NOT THE WORD THE BOX WAS NAMED BY EITHER. This read FieldDraft.OverrideLabel -- "Override TMDB
        // id" -- until that member went with the last of the checkboxes on 2026-12-25; the literal stem is
        // written out instead, because the point is that the error names a control the reader can see and
        // "Override" is the word no control on either screen answers to any more.
        Assert.DoesNotContain("Override ", onTheId, StringComparison.Ordinal);
        Assert.Contains(FieldDraft.DecideMatchById, onTheId, StringComparison.Ordinal);
        Assert.Contains(FieldDraft.MatchLegend, onTheId, StringComparison.Ordinal);

        // The two options are told apart by their first words, which is the whole repair: "Override TMDB id"
        // and "Override candidate ids" were not. With one of the three options retired the pair that is left
        // still has to pass it -- a group of two whose options open with one word is the original defect in
        // its smallest form.
        Assert.NotEqual(
            FieldDraft.DecideMatchById.Split(' ')[0], FieldDraft.LeaveMatchAlone.Split(' ')[0],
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

        draft.Runtime.Typed = "119";

        Assert.True(draft.Runtime.Overridden);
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
        passed.Decide(RecordDraft.MatchDecision.Alone);
        Assert.Equal(string.Empty, passed.TmdbId.Typed);
        Assert.True(passed.OverridesNothing);
        Assert.Equal(139, passed.Build(139, null).Runtime);

        // A runtime that differs IS his, so reopening shows it (A31) and it keeps the entry alive on its own.
        var chosen = RecordDraft.For(Film(runtime: 139), new RecordOverride(TmdbId: 550, Runtime: 119));

        Assert.True(chosen.Runtime.Overridden);
        Assert.Equal("119", chosen.Runtime.Typed);

        chosen.Decide(RecordDraft.MatchDecision.Alone);
        Assert.Equal(string.Empty, chosen.TmdbId.Typed);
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

        draft.Runtime.Typed = "139";
        Assert.True(draft.Runtime.Overridden);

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

    // ============================================================ the value a fill starts from

    /// <summary>
    /// The value the site shows is still each field's own, and still the one its sentence names -- but on the
    /// record form nothing types it into the box any more.
    /// </summary>
    /// <remarks>
    /// <b>THIS IS WHAT CHANGE B COST, STATED AS A TEST RATHER THAN LEFT TO BE DISCOVERED.</b> Ticking an
    /// override used to fill an empty box with the value the site shows, so the value he meant to change was
    /// the one he started from. The directors case is what drove it: correcting one name in "A &amp; B &amp;
    /// C" meant retyping all three, and the separator the file wants is the ampersand the sentence shows --
    /// MoviePipeline splits a directors override on it -- so what the fill put in the box round-tripped. With
    /// the checkbox gone there is no tick and so no such moment on these seven fields, and the owner retypes
    /// the list, reading it from the state paragraph beside the box.
    /// <para><b>PRE-FILLING ON LOAD IS NOT THE REPAIR</b>, and is why this is a cost rather than an
    /// oversight: a box that opens holding the site's value is a box holding a value, which is now exactly
    /// what "overridden" means -- every field would read as a correction, <c>OverridesNothing</c> would never
    /// be true, and every save would write all eight members whether or not he touched them.</para>
    /// <para>The two things that survive are what this pins: <c>Resolved</c> still holds the value, so the
    /// sentence beside each box still names it; and the id field still prefills, because its control answers
    /// for it and the alternative is retyping an id the box was just emptied of by an arrow key.</para>
    /// </remarks>
    [Fact]
    public void TheValueTheSiteShowsIsNamedByEveryFieldAndTypedIntoNoBoxButTheIds()
    {
        // TWO directors, because one would never show the separator, and the separator is the half that has
        // to agree with the file: MoviePipeline splits a directors override on the ampersand.
        var two = EditorCatalogTests.Film(550, "Fight Club", 139, 0.5, "David Fincher", "Jim Uhls");
        Assert.Equal("David Fincher & Jim Uhls", RecordDraft.For(two).Directors.Resolved);

        var draft = RecordDraft.For(Film());

        Assert.Equal("550", draft.TmdbId.Resolved);
        Assert.Equal("Fight Club", draft.DisplayTitle.Resolved);
        Assert.Equal("Fight Club", draft.SortTitle.Resolved);
        Assert.Equal("1995", draft.Year.Resolved);
        Assert.Equal("139", draft.Runtime.Resolved);
        Assert.Equal("David Fincher", draft.Directors.Resolved);

        // The sentence beside each box names the same value, which is the half that would otherwise drift: a
        // sentence saying one value over a box holding another. It is now the ONLY place he can read it.
        foreach (var field in draft.Fields.Where(f => f.Resolved.Length > 0))
            Assert.Contains(field.Resolved, field.Unset, StringComparison.Ordinal);

        // AND EVERY BOX IS STILL EMPTY. Nothing on this form fills one, so opening a record corrects nothing.
        Assert.All(draft.Fields, f => Assert.Equal(string.Empty, f.Typed));
        Assert.True(draft.OverridesNothing);

        // EXCEPT THE ID, whose control fills it: the decision is a radio group, an arrow key empties the box
        // on the way past, and SC 3.3.7 does not let a traversal cost him the value.
        draft.Decide(RecordDraft.MatchDecision.Id);
        Assert.Equal("550", draft.TmdbId.Typed);
    }

    // ---------------------------------------------------------------- TWO TESTS RETIRED ON 2026-12-25
    //
    // Both exercised FieldDraft.Tick and nothing else, and Tick went with the last override checkboxes:
    //
    //   AFieldWithNothingToShowTicksToAnEmptyBox -- a tick on a field the site shows nothing for left the
    //     box empty rather than typing a reader's word into it. The surviving prefill is the Match option's,
    //     and AFieldWithNothingToShowHasItsOwnWordForItAndNeverAnEmptyCell below runs it over every field of
    //     a blank draft, which is the same promise against the control that is actually on the screen.
    //
    //   TheFillIsForAnEmptyBoxAloneSoHisOwnTextAndHisOwnEmptySurvive -- re-ticking handed back what HE
    //     typed, and an emptied box stayed "Overridden to empty." Neither half has a control behind it now:
    //     there is no second tick, and no text field can be overridden and empty at once. The id option's
    //     half of the first promise is SetAside's, pinned where that control is tested.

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

        // A PRESS WITH AN EMPTY BOX STILL COUNTS, which is why the override flag stays in the snapshot beside
        // the typed text: on this field the flag is the decision control's answer and not a reading of the
        // box, so "Use the TMDB id I enter below" over a record with no id to prefill changes nothing else.
        var pressed = RecordDraft.For(film with { I = 0 });
        pressed.Decide(RecordDraft.MatchDecision.Id);
        Assert.Equal(string.Empty, pressed.TmdbId.Typed);
        Assert.True(pressed.Touched);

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
    /// information for -- five of the eight fields resolve to nothing, which is the editor's ordinary row.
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
    /// silently drops the other three. The state is the box's own content; the relation is this member and
    /// the negative is <see cref="FieldDraft.Blank"/>. A single wording is wrong for three of the eight,
    /// which is why this is per field and not one column heading: the runtime is not shown, it is written.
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

        // THE FIELD THAT SPOKE NO RELATION IN ANY STATE WAS THE SHORTLIST, and it is gone. It took no
        // resolved value at all, so ShortValue was its Blank word in every render and the relation was empty
        // alongside it in every render. Until 2026-12-24 it read "Kept for this record", which the markup
        // spoke in front of "None kept." 100% of the time -- including after the owner had typed a shortlist
        // into the box beside it. What is left of that lesson is the structural rule below, which is what
        // catches the next field built the same way.

        // THE RULE, STRUCTURALLY: a field speaks a relation exactly when it has a value for the relation to
        // be about, and never where its Blank word is standing alone. This replaced "no field's relation is
        // blank", which is the assertion that let the blank arm through -- and it still catches what that one
        // was for, because a ninth field added with a value and no relation fails it just the same.
        Assert.All(draft.Fields, f => Assert.Equal(f.ShortValue == f.Blank, f.Relation.Length == 0));

        // AND EACH IS WORDING ITS OWN SENTENCE ALREADY USES, which is what stops the eight drifting into
        // eight paraphrases of one relation, and what makes "take it from the sentence" a rule rather than
        // advice.
        //
        // ORDINAL, AND IT USED TO IGNORE CASE. The looseness was there for the shortlist alone, whose
        // sentence put the verb in the middle ("are kept for this record") so that only the words matched
        // and not the capital. That field is gone, so nothing needs the looseness and every remaining
        // relation is in its own sentence verbatim -- tightened and re-run, not assumed.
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
    /// <b>A bare value cannot carry the negative.</b> Four of the eight resolve to nothing in the ordinary
    /// case, and for directors, Apple genre and purchase information the sentence is the only copy of what
    /// the pipeline decided anywhere on this screen -- so an empty cell would DELETE that, which is a worse
    /// outcome than the wrap it was meant to fix. It was five of nine while the shortlist was a field, which
    /// resolved to nothing in EVERY case because it had no resolved value to take.
    /// </remarks>
    [Fact]
    public void AFieldWithNothingToShowHasItsOwnWordForItAndNeverAnEmptyCell()
    {
        var draft = Blank();

        // Each absence gets the word its own sentence means, because they are not the same absence: a record
        // with no match at all, and a field the site simply shows nothing for.
        Assert.Equal("No match.", draft.TmdbId.ShortValue);
        Assert.Equal("None.", draft.Year.ShortValue);
        Assert.Equal("None.", draft.Directors.ShortValue);
        Assert.Equal("None.", draft.AppleGenre.ShortValue);
        Assert.Equal("None.", draft.PurchaseInfo.ShortValue);

        Assert.All(draft.Fields, f => Assert.False(string.IsNullOrWhiteSpace(f.Blank)));
        Assert.All(draft.Fields, f => Assert.False(string.IsNullOrWhiteSpace(f.ShortValue)));

        // AND NONE OF IT IS EVER TYPED INTO THE FILE. A word written for a reader that had been folded into
        // Resolved instead would reach the box through every control that prefills from Resolved, and the
        // next Save would write "None." into record-store.json as the owner's own correction. ONE ROUTE IN
        // REMAINS AND IT RUNS BELOW: the id option on this form. There were two until 2026-12-25 -- the
        // other was Tick, whose fill never read HasOwnBox and so put the same question to every field of
        // this draft -- and Tick went with the last of the override checkboxes. One route is enough to ask
        // the question, because the hazard is Resolved's content and not which control reads it.
        draft.Decide(RecordDraft.MatchDecision.Id);

        Assert.Equal("", draft.TmdbId.Typed);
        Assert.Equal("", draft.Year.Typed);
        Assert.Equal("", draft.Directors.Typed);
        Assert.DoesNotContain(draft.Fields, f => f.Typed.Contains("None", StringComparison.Ordinal));
        Assert.DoesNotContain(draft.Fields, f => f.Typed.Contains("No match", StringComparison.Ordinal));
    }

    /// <summary>
    /// The runtime is SAVED and not shown, and nothing added beside it says otherwise.
    /// </summary>
    /// <remarks>
    /// M3: the record's own published runtime is written whether the box holds anything or not --
    /// RecordDraft's comment on the field calls a sentence claiming otherwise "a lie about the file" -- so
    /// this is the one field of the eight whose relation may not be "The site shows". Its sentence contains no such clause to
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

        // THE UNIT IS ON THE SHOWN VALUE AND NOT ON Resolved, which is the raw value a prefill types into a
        // box: the cell has to read "139 minutes" and a box has to hold a whole number this type will
        // accept. This leg ran Tick on the runtime until 2026-12-25 and asserted the box held "139"; Tick
        // went with the last override checkboxes and no control prefills this field at all now, so what is
        // asserted is the division itself -- the bare number here, the unit added by ShortValue above -- and
        // that the box stays empty, which is the record form's own rule for every field but the id.
        Assert.Equal("139", draft.Runtime.Resolved);
        Assert.Equal("", draft.Runtime.Typed);
        Assert.False(draft.Runtime.Overridden);
        Assert.Null(draft.ProblemFor(draft.Runtime));
    }
}
