using MovieLibrary.Core.Games;
using MovieLibrary.Core.Models;

namespace MovieLibrary.Core.Tests;

public class ExpansionLinksTests
{
    private static GameRecord Game(string name, string handle, params string[] categories) => new(
        name, handle, "https://example.test/b.jpg", 2016, 2, 4, [2, 3, 4],
        30, 60, 10, null, 3.5, null, null, [], categories, null, null);

    [Fact]
    public void TheLongestMatchingTitleWinsAndNotTheShortest()
    {
        var games = ExpansionLinks.Applied([
            Game("Azul", "azul"),
            Game("Azul: Summer Pavilion", "azul-summer-pavilion"),
            Game("Azul: Summer Pavilion - Glazed Pavilion Expansion", "azul-glazed-pavilion", "Expansion"),
        ]);

        var glazed = games.Single(g => g.Handle == "azul-glazed-pavilion");
        // "Azul" is also a prefix. Taking it would file the expansion under the wrong parent.
        Assert.Equal("azul-summer-pavilion", glazed.ExpandsHandle);
    }

    [Fact]
    public void AGameThatIsNotAnExpansionIsNeverGivenAParent()
    {
        var games = ExpansionLinks.Applied([
            Game("Azul", "azul"),
            Game("Azul: Summer Pavilion", "azul-summer-pavilion"),
        ]);

        Assert.All(games, g => Assert.Null(g.ExpandsHandle));
    }

    [Fact]
    public void AnExpansionWhoseBaseGameIsNotHeldStaysParentless()
    {
        var games = ExpansionLinks.Applied([
            Game("Pandemic", "pandemic"),
            Game("Smash Up: The Bigger Geekier Box", "smash-up-bigger-geekier-box-expansion", "Expansion"),
        ]);

        // It must remain a top-level tile. Hiding it loses a record the owner holds.
        var box = games.Single(g => g.Handle == "smash-up-bigger-geekier-box-expansion");
        Assert.Null(box.ExpandsHandle);
    }

    [Fact]
    public void ARecordSharingTheExpansionsWholeNameIsNotItsParent()
    {
        // Only Handle is unique, so two records may share a Name.
        var games = ExpansionLinks.Applied([
            Game("Carcassonne", "carcassonne"),
            Game("Carcassonne", "carcassonne-exp", "Expansion"),
        ]);

        Assert.Null(games.Single(g => g.Handle == "carcassonne-exp").ExpandsHandle);
    }

    [Fact]
    public void OneExpansionDoesNotBecomeAnothersParent()
    {
        var games = ExpansionLinks.Applied([
            Game("Clank!", "clank"),
            Game("Clank! Expeditions", "clank-expeditions", "Expansion"),
            Game("Clank! Expeditions: Gold", "clank-expeditions-gold", "Expansion"),
        ]);

        var gold = games.Single(g => g.Handle == "clank-expeditions-gold");
        // Nesting an expansion under an expansion would make the grouped view two levels deep.
        Assert.Equal("clank", gold.ExpandsHandle);
    }

    [Fact]
    public void TheFiveTheRuleCannotReachAreLinkedByHand()
    {
        var games = ExpansionLinks.Applied([
            Game("Clank! A Deck-Building Adventure", "clank-a-deckbuilding-adventure"),
            Game("Clank! Adventuring Party", "clank-adventuring-party", "Expansion"),
            Game("Clank! Expeditions: Gold and Silk", "clank-expeditions-gold-and-silk", "Expansion"),
            Game("Clank!: Sunken Treasures", "clank-sunken-treasures-expansion", "Expansion"),
            Game("Clank!: The Mummy's Curse", "clank-the-mummys-curse-expansion", "Expansion"),
            Game("Tiny Epic Defenders (Second Edition)", "tiny-epic-defenders-2nd-edition"),
            Game("Tiny Epic Defenders: The Dark War Expansion",
                 "tiny-epic-defenders-the-dark-war-expansion", "Expansion"),
        ]);

        string[] clank =
        [
            "clank-adventuring-party",
            "clank-expeditions-gold-and-silk",
            "clank-sunken-treasures-expansion",
            "clank-the-mummys-curse-expansion",
        ];

        Assert.All(clank, handle => Assert.Equal(
            "clank-a-deckbuilding-adventure",
            games.Single(g => g.Handle == handle).ExpandsHandle));
        Assert.Equal(
            "tiny-epic-defenders-2nd-edition",
            games.Single(g => g.Handle == "tiny-epic-defenders-the-dark-war-expansion").ExpandsHandle);
    }

    [Fact]
    public void AHandLinkAppliesToARecordNotCategorisedAsAnExpansion()
    {
        var games = ExpansionLinks.Applied([
            Game("Wingspan", "wingspan"),
            Game("Wingspan: European Expansion", "wingspan-european-expansion"),
        ]);

        Assert.Equal("wingspan", games.Single(g => g.Handle == "wingspan-european-expansion").ExpandsHandle);
    }

    [Fact]
    public void AHandLinkedRecordDoesNotBecomeAnothersParent()
    {
        var games = ExpansionLinks.Applied([
            Game("Wingspan", "wingspan"),
            Game("Wingspan: European Expansion", "wingspan-european-expansion"),
            Game("Wingspan: European Expansion Promos", "wingspan-promos", "Expansion"),
        ]);

        Assert.Equal("wingspan", games.Single(g => g.Handle == "wingspan-promos").ExpandsHandle);
    }

    [Fact]
    public void AHandLinkIsDroppedWhenTheParentItNamesIsNotHeld()
    {
        // Stops a hand link being written when its parent is not in the collection. It does not police a
        // link already on a record: Applied leaves any non-null ExpandsHandle alone, so a parent removed
        // after the link was committed leaves it dangling through every re-run.
        var games = ExpansionLinks.Applied([
            Game("Clank!: Sunken Treasures", "clank-sunken-treasures-expansion", "Expansion"),
        ]);

        Assert.Null(Assert.Single(games).ExpandsHandle);
    }

    [Fact]
    public void AnExpandsHandleAlreadyOnARecordIsLeftAlone()
    {
        // The owner can set this field by hand. A re-run of the resolver must not
        // overwrite what was set.
        var owned = Game("Something: An Expansion", "something-expansion", "Expansion")
            with { ExpandsHandle = "chosen-by-the-owner" };

        var games = ExpansionLinks.Applied([Game("Something", "something"), owned]);

        Assert.Equal(
            "chosen-by-the-owner",
            games.Single(g => g.Handle == "something-expansion").ExpandsHandle);
    }
}
