using MovieLibrary.Core.Models;
using MovieLibrary.Web.Editor.Store;

namespace MovieLibrary.Web.Tests;

/// <summary>
/// The games draft on its own: what it turns the boxes into, and what it refuses. No rendered component, so
/// everything here is about the conversion rather than about the markup.
/// </summary>
/// <remarks>
/// <b>The handles are passed as a real set and not as a collection expression.</b> A collection expression
/// cannot target <c>IReadOnlySet&lt;T&gt;</c> at all -- List&lt;T&gt; does not implement it, so
/// <c>held: []</c> is CS9174, "not constructible" -- and the comparer matters anyway: a handle is compared
/// ordinally everywhere else in this project, so the set this is given has to be built with that comparer
/// rather than with whatever a literal would default to.
/// </remarks>
public class GameDraftTests
{
    private static IReadOnlySet<string> Held(params string[] handles) =>
        new HashSet<string>(handles, StringComparer.Ordinal);

    /// <summary>A draft with everything the form requires and nothing it does not.</summary>
    private static GameDraft Filled() => new()
    {
        Name = "Azul",
        Handle = "azul",
        ImageUrl = "https://example.test/azul.jpg",
        MinPlayers = "2",
        MaxPlayers = "4",
    };

    [Fact]
    public void ABlankComplexityScoreIsSavedAsAbsentAndNotAsZero()
    {
        var draft = Filled();
        draft.AverageLearningComplexity = "";
        draft.AverageStrategyComplexity = "   ";

        Assert.True(draft.TryBuild(Held(), out var game, out _));

        // Zero is the sentinel the import removed. On a scale whose real values start at 1.00 it would read
        // as the easiest game in the collection rather than as one nobody has scored.
        Assert.Null(game!.AverageLearningComplexity);
        Assert.Null(game.AverageStrategyComplexity);
    }

    [Fact]
    public void ARatingIsStoredOnTheZeroToFiveScaleItWasCollectedOn()
    {
        var draft = Filled();
        draft.AverageRating = "4.1";

        Assert.True(draft.TryBuild(Held(), out var game, out _));

        // The public game page doubles this for display. Storing 8.2 here would put every new game on a
        // different scale from the 290 that already carry one, and nothing would say so.
        Assert.Equal(4.1, game!.AverageRating);
    }

    [Fact]
    public void ARatingAboveTheScaleIsRefusedAndTheMessageNamesTheScaleRatherThanTheBound()
    {
        var draft = Filled();
        draft.AverageRating = "8.2";

        Assert.False(draft.TryBuild(Held(), out var game, out var refusals));

        Assert.Null(game);
        var said = Assert.Single(refusals);
        Assert.Contains("8.2", said, StringComparison.Ordinal);
        Assert.Contains("0 to 5", said, StringComparison.Ordinal);
    }

    [Fact]
    public void AComplexityOfZeroIsRefusedBecauseThatScaleStartsAtOne()
    {
        var draft = Filled();
        draft.AverageLearningComplexity = "0";

        Assert.False(draft.TryBuild(Held(), out var game, out var refusals));

        Assert.Null(game);
        Assert.Contains(refusals, r => r.Contains("easiest game in the collection", StringComparison.Ordinal));
    }

    [Fact]
    public void AGameWithNoNameOrNoHandleIsRefusedAndTheMessageNamesTheField()
    {
        var draft = Filled();
        draft.Handle = "";

        Assert.False(draft.TryBuild(Held(), out var game, out var refusals));

        Assert.Null(game);
        Assert.Contains(refusals, r => r.Contains("Handle", StringComparison.OrdinalIgnoreCase));

        var nameless = Filled();
        nameless.Name = "  ";

        Assert.False(nameless.TryBuild(Held(), out var second, out var nameRefusals));

        Assert.Null(second);
        Assert.Contains(nameRefusals, r => r.Contains("name", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void AHandleAnotherGameAlreadyUsesIsRefused()
    {
        var draft = Filled();

        Assert.False(draft.TryBuild(Held("azul"), out var game, out var refusals));

        Assert.Null(game);
        // All 308 handles are distinct today, and two records sharing one would make a game unreachable at
        // its own address and point both of them at one box picture.
        Assert.Contains(refusals, r => r.Contains("azul", StringComparison.Ordinal));
    }

    [Theory]
    [InlineData("Azul")]
    [InlineData("azul 2")]
    [InlineData("azul/summer")]
    [InlineData("azul_summer")]
    public void AHandleWithCharactersAnAddressAndAFileNameCannotCarryIsRefused(string handle)
    {
        var draft = Filled();
        draft.Handle = handle;

        Assert.False(draft.TryBuild(Held(), out var game, out var refusals));

        Assert.Null(game);
        Assert.Contains(refusals, r => r.Contains(handle, StringComparison.Ordinal));
    }

    [Fact]
    public void ThePlayerCountsAreDerivedFromTheTwoBoundsAndAreEveryNumberBetweenThem()
    {
        // THE OWNER'S DECISION OF 2026-12-28, which inverts the accessibility ruling's own answer. Measured
        // over all 308 records: PlayerCounts is contiguous on every one and equals exactly Min..Max on all
        // 299 that carry it, zero mismatches and zero gaps, so the list carries nothing the bounds do not.
        // THE COST HE ACCEPTED KNOWINGLY: a game that plays at 2 and at 4 but not at 3 cannot be entered.
        var draft = Filled();

        Assert.True(draft.TryBuild(Held(), out var game, out _));

        Assert.Equal(2, game!.MinPlayers);
        Assert.Equal(4, game.MaxPlayers);
        Assert.Equal([2, 3, 4], game.PlayerCounts);
    }

    [Fact]
    public void AWidePlayerRangeIsDerivedWholeBecauseThreeRealRecordsReachNinetyNine()
    {
        var draft = Filled();
        draft.MinPlayers = "2";
        draft.MaxPlayers = "99";

        Assert.True(draft.TryBuild(Held(), out var game, out _));

        // Martian Dice, SET and Zombie Dice are the three. Typing ninety-eight numbers by hand is the
        // keystroke cost the bounds replace.
        Assert.Equal(98, game!.PlayerCounts.Length);
        Assert.Equal(2, game.PlayerCounts[0]);
        Assert.Equal(99, game.PlayerCounts[^1]);
    }

    [Fact]
    public void BothPlayerBoundsMayBeEmptyTogetherAndThatSavesNoPlayerCountAtAll()
    {
        // Nine booster and expansion packs in the collection carry no player count of their own, so this is
        // a state the form has to be able to reach rather than an omission.
        var draft = Filled();
        draft.MinPlayers = "";
        draft.MaxPlayers = "";

        Assert.True(draft.TryBuild(Held(), out var game, out _));

        Assert.Null(game!.MinPlayers);
        Assert.Null(game.MaxPlayers);
        Assert.Empty(game.PlayerCounts);
    }

    [Fact]
    public void OnePlayerBoundWithoutTheOtherIsRefusedAndTheMessageQuotesTheOneThatIsSet()
    {
        var draft = Filled();
        draft.MinPlayers = "";

        Assert.False(draft.TryBuild(Held(), out var game, out var refusals));

        Assert.Null(game);
        Assert.Contains(refusals, r => r.Contains("\"4\"", StringComparison.Ordinal));
    }

    [Fact]
    public void ASmallestLargerThanTheLargestIsRefusedAndBothFiguresAreQuoted()
    {
        var draft = Filled();
        draft.MinPlayers = "5";
        draft.MaxPlayers = "2";

        Assert.False(draft.TryBuild(Held(), out var game, out var refusals));

        Assert.Null(game);
        var said = Assert.Single(refusals);
        Assert.Contains("\"5\"", said, StringComparison.Ordinal);
        Assert.Contains("\"2\"", said, StringComparison.Ordinal);
    }

    [Fact]
    public void EveryBlankNumberIsSavedAsAbsentAndNotAsZero()
    {
        // All eight integers and all three decimals at once. The import that produced this collection spent
        // a whole class removing the zero sentinels a form like this one can put straight back.
        var draft = Filled();
        draft.MinPlayers = "";
        draft.MaxPlayers = "";

        Assert.True(draft.TryBuild(Held(), out var game, out _));

        Assert.Null(game!.YearPublished);
        Assert.Null(game.MinPlayers);
        Assert.Null(game.MaxPlayers);
        Assert.Null(game.MinPlaytime);
        Assert.Null(game.MaxPlaytime);
        Assert.Null(game.MinAge);
        Assert.Null(game.AverageRating);
        Assert.Null(game.AverageLearningComplexity);
        Assert.Null(game.AverageStrategyComplexity);
        Assert.Null(game.Description);
        Assert.Null(game.RulesUrl);
        Assert.Null(game.OfficialUrl);
        Assert.Null(game.ExpandsHandle);

        // The two that are not nullable, and so cannot be null: an empty list and an empty string are how
        // those absences are already published.
        Assert.Empty(game.Mechanics);
        Assert.Empty(game.Categories);
    }

    [Fact]
    public void MechanicsAndCategoriesAreOneValueToALineWithTheOrderKept()
    {
        var draft = Filled();
        draft.Mechanics = "Worker Placement\n\n  Card Drafting  \nHand Management\n";
        draft.Categories = "Card Game\r\nPost-Apocalyptic";

        Assert.True(draft.TryBuild(Held(), out var game, out _));

        // Trimmed, blank lines dropped, ORDER KEPT, and CRLF normalised: a value with a stray carriage
        // return on the end of it is a second spelling of that value, which for a mechanic is a value of its
        // own that splits the filter in two.
        Assert.Equal(["Worker Placement", "Card Drafting", "Hand Management"], game!.Mechanics);
        Assert.Equal(["Card Game", "Post-Apocalyptic"], game.Categories);
    }

    [Fact]
    public void TheSameValueOnTwoLinesIsRefusedAndTheMessageQuotesIt()
    {
        var draft = Filled();
        draft.Categories = "Card Game\ncard game";

        Assert.False(draft.TryBuild(Held(), out var game, out var refusals));

        Assert.Null(game);
        Assert.Contains(refusals, r => r.Contains("card game", StringComparison.Ordinal));
    }

    [Fact]
    public void ABaseGameTheCollectionDoesNotHoldIsRefusedAndAGameCannotExpandItself()
    {
        var draft = Filled();
        draft.ExpandsHandle = "wingspan";

        Assert.False(draft.TryBuild(Held("other-game"), out var game, out var refusals));
        Assert.Null(game);
        Assert.Contains(refusals, r => r.Contains("wingspan", StringComparison.Ordinal));

        var itself = Filled();
        itself.ExpandsHandle = "azul";

        Assert.False(itself.TryBuild(Held(), out var second, out var own));
        Assert.Null(second);
        Assert.Contains(own, r => r.Contains("expand itself", StringComparison.Ordinal));
    }

    [Fact]
    public void ABaseGameTheCollectionHoldsIsSavedAsTheRecordsOwnLink()
    {
        var draft = Filled();
        draft.Handle = "azul-summer-pavilion";
        draft.ExpandsHandle = "azul";

        Assert.True(draft.TryBuild(Held("azul"), out var game, out _));

        Assert.Equal("azul", game!.ExpandsHandle);
    }

    // ---- The notices: stated, never corrected ----

    private static GameRecord Game(string name, string handle, params string[] categories) =>
        new(name, handle, "", null, null, null, [], null, null, null, null, null, null, null, [], categories,
            null, null);

    [Fact]
    public void ABaseGameWithoutTheExpansionCategoryIsStatedAndNeitherFactIsChanged()
    {
        // ELEVEN RECORDS IN THE COLLECTION ARE DELIBERATELY IN THIS STATE, two of them Clank! titles, so a
        // form that added the category would rewrite a categorisation the owner chose and would do it
        // silently.
        var draft = Filled();
        draft.Handle = "wingspan-european-expansion";
        draft.ExpandsHandle = "wingspan";
        draft.Categories = "Card Game";

        var collection = new[] { Game("Wingspan", "wingspan") };

        var notice = draft.NoticeFor(draft.Expands, collection);

        Assert.NotNull(notice);
        Assert.Contains("Wingspan", notice, StringComparison.Ordinal);
        Assert.Contains(GameDraft.ExpansionCategory, notice, StringComparison.Ordinal);

        // And it is a notice and not a refusal: the save goes through and the categories are untouched.
        Assert.True(draft.TryBuild(Held("wingspan"), out var game, out _));
        Assert.Equal(["Card Game"], game!.Categories);
        Assert.Equal("wingspan", game.ExpandsHandle);
    }

    [Fact]
    public void TheExpansionCategoryWithNoBaseGameIsStatedTheOtherWayRoundAndChangesNothing()
    {
        var draft = Filled();
        draft.Categories = "Expansion";

        var notice = draft.NoticeFor(draft.Expands, Array.Empty<GameRecord>());

        Assert.NotNull(notice);
        Assert.Contains("no base game is chosen", notice, StringComparison.Ordinal);

        Assert.True(draft.TryBuild(Held(), out var game, out _));
        Assert.Null(game!.ExpandsHandle);
        Assert.Equal(["Expansion"], game.Categories);
    }

    [Fact]
    public void ABaseGameThatAgreesWithTheCategorySaysNothing()
    {
        var draft = Filled();
        draft.ExpandsHandle = "wingspan";
        draft.Categories = "Expansion";

        Assert.Null(draft.NoticeFor(draft.Expands, [Game("Wingspan", "wingspan")]));
    }

    [Fact]
    public void AMechanicTheCollectionHasNotSeenIsPointedOutAndStillSaved()
    {
        var collection = new[] { Game("Wingspan", "wingspan") with { Mechanics = ["Card Drafting"] } };

        var draft = Filled();
        draft.Mechanics = "Card Drafting\nWorker Plaacement";

        var notice = draft.NoticeFor(draft.Fields.Single(f => f.Slug == "mechanics"), collection);

        Assert.NotNull(notice);
        Assert.Contains("Worker Plaacement", notice, StringComparison.Ordinal);
        Assert.DoesNotContain("Card Drafting", notice, StringComparison.Ordinal);

        // Allowed, because accepting a value the collection has never seen is the one thing this field
        // exists to be able to do: 36 mechanics and 17 categories already sit on a single record each.
        Assert.True(draft.TryBuild(Held(), out var game, out _));
        Assert.Equal(["Card Drafting", "Worker Plaacement"], game!.Mechanics);
    }

    // ---- The words the owner reads ----

    [Fact]
    public void NoRefusalUsesTheWordInvalidAndEveryOneOfThemSaysWhatToDoNext()
    {
        // Every refusal this type can produce, raised at once, so the rule reads them all rather than the
        // one a test happened to trigger.
        var wrong = new GameDraft
        {
            Name = "",
            Handle = "Azul!",
            YearPublished = "20x6",
            MinPlayers = "nine",
            MaxPlayers = "2",
            MinPlaytime = "0",
            MaxPlaytime = "-5",
            MinAge = "two hundred",
            AverageRating = "8.2",
            AverageLearningComplexity = "0",
            AverageStrategyComplexity = "high",
            Mechanics = "Dice\ndice",
            Categories = "Card Game\nCard Game",
            ExpandsHandle = "nowhere",
        };

        Assert.False(wrong.TryBuild(Held(), out _, out var refusals));

        // T1: the rule has subjects. Thirteen of the fourteen wrong fields refuse -- MaxPlayers reads as a
        // whole number on its own and its partner is what is wrong -- and a loop over nothing passes.
        Assert.True(refusals.Count >= 12,
            $"Only {refusals.Count} refusal(s) were raised, so this rule is reading fewer sentences than it "
            + "looks as though it reads. Every field above is wrong on purpose.");

        foreach (var said in refusals)
        {
            Assert.DoesNotContain("invalid", said, StringComparison.OrdinalIgnoreCase);

            // What went wrong AND what to do about it. Every sentence here ends in an instruction, and the
            // verbs below are the ones those instructions are built from.
            Assert.True(
                said.Contains("Type ", StringComparison.Ordinal)
                || said.Contains("Choose ", StringComparison.Ordinal)
                || said.Contains("Correct ", StringComparison.Ordinal)
                || said.Contains("Delete ", StringComparison.Ordinal)
                || said.Contains("Swap ", StringComparison.Ordinal)
                || said.Contains("Use ", StringComparison.Ordinal)
                || said.Contains("Leave ", StringComparison.Ordinal)
                || said.Contains("leave the box empty", StringComparison.Ordinal),
                "A refusal the owner reads has to say what to do about it as well as what went wrong. This "
                + "one says only what went wrong: " + said);
        }
    }

    [Fact]
    public void TheRefusalsComeBackInTheOrderTheFieldsAreRenderedIn()
    {
        // Which is what makes "focus the first field that is wrong" the same walk the reader's eye makes.
        var wrong = Filled();
        wrong.Name = "";
        wrong.AverageRating = "8.2";

        Assert.False(wrong.TryBuild(Held(), out _, out var refusals));

        Assert.Equal(2, refusals.Count);
        Assert.Contains("name is empty", refusals[0], StringComparison.Ordinal);
        Assert.Contains("8.2", refusals[1], StringComparison.Ordinal);
    }

    [Fact]
    public void TheFormHasEighteenFieldsForARecordWithNineteenMembers()
    {
        var draft = new GameDraft();

        // Eighteen because the player counts are derived rather than typed. A nineteenth would be that list
        // back; a seventeenth would be a member of the published record that cannot be entered at all.
        Assert.Equal(18, draft.Fields.Count);
        Assert.Equal(18, draft.Fields.Select(f => f.Slug).Distinct(StringComparer.Ordinal).Count());
        Assert.Equal(18, draft.Fields.Select(f => f.Label).Distinct(StringComparer.Ordinal).Count());

        // Every field is in exactly one place on the form: a group, or the two rendered on their own.
        var grouped = GameDraft.Groups.SelectMany(draft.Group).ToList();
        Assert.Equal(
            draft.Fields.OrderBy(f => f.Slug, StringComparer.Ordinal),
            grouped.Append(draft.DescriptionField).Append(draft.Expands).OrderBy(f => f.Slug, StringComparer.Ordinal));
    }

    [Fact]
    public void NoFieldOffersASpinButtonAndTheDecimalsAskForADecimalKeyboard()
    {
        var draft = new GameDraft();

        foreach (var field in draft.Fields.Where(f => f.Input == GameInput.Whole))
            Assert.Equal("numeric", field.Mode);

        // decimal and NOT numeric: a digits-only pad cannot type 4.1, which is the value these three want.
        foreach (var slug in new[] { "rating", "learning", "strategy" })
            Assert.Equal("decimal", draft.Fields.Single(f => f.Slug == slug).Mode);

        foreach (var slug in new[] { "image-url", "rules-url", "official-url" })
            Assert.Equal("url", draft.Fields.Single(f => f.Slug == slug).Mode);
    }

    [Fact]
    public void TheDerivedSentenceSaysWhatWillBeSavedInEveryStateOfThePair()
    {
        var draft = Filled();
        Assert.Contains("2 to 4", draft.PlayerCountsSentence, StringComparison.Ordinal);
        Assert.Contains("3 of them", draft.PlayerCountsSentence, StringComparison.Ordinal);

        draft.MinPlayers = "";
        draft.MaxPlayers = "";
        Assert.Contains("no player count at all", draft.PlayerCountsSentence, StringComparison.Ordinal);

        draft.MinPlayers = "4";
        draft.MaxPlayers = "4";
        Assert.Contains("the one player count 4", draft.PlayerCountsSentence, StringComparison.Ordinal);

        draft.MinPlayers = "5";
        draft.MaxPlayers = "2";
        Assert.Contains("larger than the largest", draft.PlayerCountsSentence, StringComparison.Ordinal);
    }

    [Fact]
    public void AnErrorIsNotShownUntilFocusHasLeftTheBoxOrASaveHasBeenPressed()
    {
        // Never per keystroke: a message about a half-typed value is a message about a value nobody has
        // finished entering.
        var draft = Filled();
        draft.Handle = "";

        var handle = draft.Fields.Single(f => f.Slug == "handle");

        Assert.False(draft.Show(handle));

        handle.Left = true;
        Assert.True(draft.Show(handle));

        var second = Filled();
        second.Handle = "";
        second.SaveAttempted = true;
        Assert.True(second.Show(second.Fields.Single(f => f.Slug == "handle")));
    }
}
