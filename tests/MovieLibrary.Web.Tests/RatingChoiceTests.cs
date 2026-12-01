using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Web;
using Bunit;
using Microsoft.Extensions.DependencyInjection;
using MovieLibrary.Web.Components;
using MovieLibrary.Web.Models;
using MovieLibrary.Web.Services;

namespace MovieLibrary.Web.Tests;

/// <summary>
/// The owner's own score: ten stars that are ten radios, one tab stop, and a way back to nothing.
/// </summary>
/// <remarks>
/// <para>
/// <b>Three shapes were refused and this file is where that stays refused.</b> A slider
/// (<c>type="range"</c>) has no visible value and asks for a precise drag, which SC 2.5.7 Dragging
/// Movements wants an alternative to; a spinner (<c>type="number"</c>) accepts "7.5" and "banana" and so
/// needs validation, an error and a region to announce it; and ten ungrouped radios would each take
/// focus, turning one control into ten tab stops. The assertions below are what make those shapes fail
/// a test rather than merely disagree with a comment.
/// </para>
/// <para>
/// <b>Every name here is read from the visually-hidden digit and never from the label's text.</b> A label
/// now holds an aria-hidden star, that digit, and an aria-hidden tooltip, so its own text content reads
/// "77/10" -- and the digit alone is what a screen reader announces and what these assertions are about.
/// Reading the label would pass just as well with the digit deleted, which is the Level A failure
/// (SC 4.1.2, empty accessible name) this control is one span away from at all times.
/// </para>
/// </remarks>
public class RatingChoiceTests : BunitContext
{
    private const string Film = "807-110";
    private const int FilmId = 807;

    private readonly FakePreferenceStorage storage;

    public RatingChoiceTests() => this.storage = this.AddPreferences();

    private PreferenceStore Store => Services.GetRequiredService<PreferenceStore>();

    private IRenderedComponent<RatingChoice> Rating(
        string key = Film, TitleKind kind = TitleKind.Film, int tmdbId = FilmId,
        EventCallback refused = default) =>
        Render<RatingChoice>(p => p
            .Add(x => x.Kind, kind)
            .Add(x => x.Key, key)
            .Add(x => x.TmdbId, tmdbId)
            .Add(x => x.Refused, refused));

    private static IReadOnlyList<string> Labels(IRenderedComponent<RatingChoice> cut) =>
        cut.FindAll("label .visually-hidden").Select(l => l.TextContent.Trim()).ToList();

    /// <summary>The digit of the checked star, or null when no star is checked.</summary>
    private static string? Chosen(IRenderedComponent<RatingChoice> cut) =>
        cut.FindAll("input[type=radio]:checked")
            .Select(r => r.ParentElement!.QuerySelector(".visually-hidden")!.TextContent.Trim())
            .SingleOrDefault();

    /// <remarks>
    /// <b>THE LEGEND IS HIDDEN AND MUST STILL BE THERE, which is the reverse of what this asserted and</b>
    /// <b>is the whole point of keeping the test.</b> The owner asked for the text above the stars to go,
    /// so it is clipped; deleting the ELEMENT is a different act with a different cost. A fieldset takes
    /// its accessible name from its first legend child, so a group with no legend announces ten radios
    /// called "1" through "10" with nothing saying what they are or what the scale is. Clipping keeps the
    /// name and removes the text, which is the request met rather than approximated -- and the two
    /// assertions below are deliberately BOTH kept, because "no visible legend" is satisfied just as well
    /// by having no legend at all, and that is the outcome this test exists to refuse.
    /// </remarks>
    [Fact]
    public void TheGroupIsAFieldsetWhoseLegendStillNamesItAndIsNoLongerSeen()
    {
        var cut = Rating();

        Assert.Equal("Your rating out of 10", cut.Find("fieldset legend").TextContent.Trim());
        Assert.Single(cut.FindAll("legend.visually-hidden"));
    }

    /// <remarks>
    /// <b>ONE TAB STOP, and the shared name is the whole of it.</b> Radios that do not share a name are
    /// not a group: each would take focus on its own, so this one control would add ten stops to a page
    /// that already counts them (the browser gate's tab walk has a budget), and the arrow keys would do
    /// nothing. Read as "one distinct name across ten inputs" so that a missing name cannot pass.
    /// </remarks>
    [Fact]
    public void TheTenRadiosShareOneNameAndSoAreOneGroupAndOneTabStop()
    {
        var radios = Rating().FindAll("input[type=radio]");

        Assert.Equal(10, radios.Count);
        Assert.Single(radios.Select(r => r.GetAttribute("name")).Distinct());
        Assert.DoesNotContain(null, radios.Select(r => r.GetAttribute("name")));
    }

    /// <remarks>
    /// The scale is TMDB's own -- the same units as the score the tile shows -- and the integers are
    /// written out so that a change to the ends of the scale, or a half-point step, fails here. It starts
    /// at 1 and not at <c>MinRating</c>, which is 0: zero and no-rating are ONE state on screen, ten
    /// outlines, so there is no star to stand for zero and clearing writes null instead.
    /// </remarks>
    [Fact]
    public void TheStarsAreEveryWholeNumberFromOneToTenAndNothingElse()
    {
        Assert.Equal(["1", "2", "3", "4", "5", "6", "7", "8", "9", "10"], Labels(Rating()));
    }

    /// <remarks>
    /// <b>NO RATING IS THE GROUP'S EMPTY STATE NOW, and that is a real loss recorded rather than hidden.</b>
    /// The group used to open with a "Not rated" member, so the absence of a score was an announced option
    /// one arrow key from 10. Ten stars and nothing else means nothing is checked, which no screen reader
    /// announces, and the way back is pressing the star that holds the score. This asserts the empty state
    /// exactly, because a group that quietly checked star 1 instead would read as a score the owner never
    /// gave and would save one on the first arrow press.
    /// </remarks>
    [Fact]
    public void AnUnratedTitleHasNoStarChosenAtAll()
    {
        Assert.Empty(Rating().FindAll("input[type=radio]:checked"));
    }

    [Fact]
    public async Task ChoosingAScoreSavesItOnceAndShowsItAsChosen()
    {
        var cut = Rating();

        await cut.FindAll("input[type=radio]")[6].ClickAsync(new MouseEventArgs());   // 1..10

        Assert.Equal(7, Store.RatingOf(TitleKind.Film, Film));
        Assert.Equal(1, storage.Writes);
        Assert.Equal("7", Chosen(cut));
    }

    /// <remarks>
    /// <b>ZERO STAYS A SCORE IN THE DOCUMENT AND STOPS BEING ONE ON SCREEN.</b> The store still keeps 0
    /// and null apart -- <c>PreferenceStoreTests.ZeroIsAScoreAndNotAnAbsence</c> pins that from its side --
    /// and this control no longer offers a way to write 0, because the owner asked for no distinction
    /// between no rating and zero stars. So a 0 saved by an older build must still LOAD, and must draw the
    /// same ten outlines that no rating draws. Collapsing the two in the store instead would rewrite his
    /// document on read, which is the one thing a display rule may not do.
    /// </remarks>
    [Fact]
    public async Task AZeroSavedByAnOlderBuildDrawsTheSameTenOutlinesAsNoRating()
    {
        storage.Json = "{\"v\":1,\"films\":{\"807-110\":{\"i\":807,\"rate\":0}}}";
        await Store.LoadAsync();

        Assert.Equal(0, Store.RatingOf(TitleKind.Film, Film));
        Assert.Empty(Rating().FindAll("input[type=radio]:checked"));
        Assert.Empty(Rating().FindAll("label.is-scored"));
    }

    /// <remarks>
    /// <b>THE ORDER THESE PRESSES ARE WRITTEN IN WAS MEASURED, NOT ASSUMED, AND THE FIRST VERSION OF</b>
    /// <b>THIS CONTROL GOT IT BACKWARDS.</b> In Chromium on 2026-11-30, against a probe page that logged
    /// every event: a press that MOVES the selection fires CLICK FIRST and change second -- for the
    /// pointer and for the arrow keys alike -- and a press on the radio already checked fires click
    /// ALONE. The control was built on the opposite order, paired the two events with a flag to tell
    /// which half it was in, and so set that flag after it had already been read: clearing a score took
    /// TWO presses, and a bUnit test that sent change-then-click agreed with the bug. Only click is
    /// handled now, which is why each press here is one click and nothing else.
    /// </remarks>
    [Fact]
    public async Task PressingTheStarThatAlreadyHoldsTheScoreClearsIt()
    {
        var cut = Rating();

        await cut.FindAll("input[type=radio]")[6].ClickAsync(new MouseEventArgs());
        Assert.Equal(7, Store.RatingOf(TitleKind.Film, Film));

        await cut.FindAll("input[type=radio]")[6].ClickAsync(new MouseEventArgs());

        Assert.Null(Store.RatingOf(TitleKind.Film, Film));
        Assert.Empty(cut.FindAll("input[type=radio]:checked"));
    }

    /// <remarks>
    /// <b>CLEARING TAKES ONE PRESS AND THIS IS THE TEST THAT SAYS SO.</b> The defect the flag caused was
    /// not that clearing failed but that it needed a second press, which the test above cannot see: by
    /// its second click the flag had been consumed and the third press would have worked. A score is set,
    /// cleared, set again and cleared again here, counting the writes, so a mechanism that swallows every
    /// other press fails on the arithmetic rather than on the final state.
    /// </remarks>
    [Fact]
    public async Task EveryPressThatClearsTheScoreDoesItOnTheFirstTry()
    {
        var cut = Rating();
        var stars = () => cut.FindAll("input[type=radio]");

        await stars()[6].ClickAsync(new MouseEventArgs());
        await stars()[6].ClickAsync(new MouseEventArgs());
        Assert.Null(Store.RatingOf(TitleKind.Film, Film));

        await stars()[2].ClickAsync(new MouseEventArgs());
        Assert.Equal(3, Store.RatingOf(TitleKind.Film, Film));

        await stars()[2].ClickAsync(new MouseEventArgs());

        Assert.Null(Store.RatingOf(TitleKind.Film, Film));
        Assert.Equal(4, storage.Writes);
    }

    /// <remarks>
    /// <b>THE CHANGE EVENT IS NOT HANDLED, AND THAT IS THE POINT OF THE DESIGN RATHER THAN AN OMISSION.</b>
    /// Every way a radio's selection can move under a user fires click, so click alone keeps the score and
    /// the browser in step and a second handler could only disagree with the first. bUnit REFUSES to raise
    /// an event nothing is listening for, so the absence is asserted as that throw rather than as a no-op
    /// -- the stronger statement, because a handler that existed and merely did nothing would pass a
    /// no-op assertion. This is what stops the pair mechanism being put back on top of this one, and the
    /// score surviving the attempt is the second half of it.
    /// </remarks>
    [Fact]
    public async Task TheChangeEventRidingBehindAPressIsNotHandledAtAll()
    {
        var cut = Rating();
        await cut.FindAll("input[type=radio]")[6].ClickAsync(new MouseEventArgs());

        await Assert.ThrowsAsync<MissingEventHandlerException>(
            () => cut.FindAll("input[type=radio]")[6].ChangeAsync(new ChangeEventArgs()));

        Assert.Equal(7, Store.RatingOf(TitleKind.Film, Film));
        Assert.Equal(1, storage.Writes);
    }

    /// <remarks>
    /// The other half: a press that MOVES the selection must not clear it. The comparison is against the
    /// score as it was BEFORE the press, which is the whole reason one handler is enough.
    /// </remarks>
    [Fact]
    public async Task PressingADifferentStarMovesTheScoreAndDoesNotClearIt()
    {
        var cut = Rating();

        await cut.FindAll("input[type=radio]")[6].ClickAsync(new MouseEventArgs());
        await cut.FindAll("input[type=radio]")[3].ClickAsync(new MouseEventArgs());

        Assert.Equal(4, Store.RatingOf(TitleKind.Film, Film));
        Assert.Equal("4", Chosen(cut));
    }

    /// <remarks>
    /// <b>DELETE AND BACKSPACE ARE THE ONLY KEYS THIS CONTROL HANDLES AS KEYS, AND THAT IS A MEASURED</b>
    /// <b>RESULT RATHER THAN A PREFERENCE.</b> In the running app on 2026-11-30 these two fire keydown
    /// and nothing else -- no click, no change -- so a keydown handler is the only thing that can hear
    /// them, and it cannot collide with the click handler because no click follows. Backspace does not
    /// navigate back from inside a radio either, which was checked rather than assumed.
    /// </remarks>
    [Theory]
    [InlineData("Delete")]
    [InlineData("Backspace")]
    public async Task DeleteAndBackspaceClearTheScoreFromTheStarThatHoldsIt(string key)
    {
        var cut = Rating();
        await cut.FindAll("input[type=radio]")[6].ClickAsync(new MouseEventArgs());

        await cut.FindAll("input[type=radio]")[6].KeyDownAsync(new KeyboardEventArgs { Key = key });

        Assert.Null(Store.RatingOf(TitleKind.Film, Film));
        Assert.Empty(cut.FindAll("input[type=radio]:checked"));
    }

    /// <remarks>
    /// <b>SPACE MUST NOT CLEAR, AND THE TEST THAT SAID IT DID WAS THE ONE THAT HID THE BUG.</b> Space on
    /// a radio that is ALREADY CHECKED fires keydown and nothing else in Chromium -- measured in the
    /// running app on 2026-11-30 -- so a keydown handler is the only thing that can hear it, and an
    /// earlier version used that to clear. It did clear, and then the clear un-checked the radio, which
    /// handed the browser the state change it had had nothing to report before, so it fired a click
    /// after all -- and the click found no score and put the star straight back. Space left the score
    /// exactly where it was, in the app, while a bUnit test that raised the keydown alone reported it
    /// working: bUnit raises only the event it is asked for, so a test written as one event can agree
    /// with a bug that a browser firing two would expose. That is why this test asserts Space does
    /// NOTHING, and why the clear is Delete and Backspace.
    /// </remarks>
    [Fact]
    public async Task SpaceOnTheStarHoldingTheScoreLeavesItAlone()
    {
        var cut = Rating();
        await cut.FindAll("input[type=radio]")[6].ClickAsync(new MouseEventArgs { Detail = 1 });

        await cut.FindAll("input[type=radio]")[6].KeyDownAsync(new KeyboardEventArgs { Key = " " });

        Assert.Equal(7, Store.RatingOf(TitleKind.Film, Film));
        Assert.Equal("7", Chosen(cut));
        Assert.Equal(1, storage.Writes);
    }

    /// <remarks>
    /// <b>SPACE ON A STAR THAT IS NOT CHECKED IS HOW A READER PICKS ONE, and it arrives as a CLICK.</b>
    /// Measured the same day: keydown, then a click whose detail is 0 where a pointer press reports 1,
    /// then change. So the key that cannot clear can still choose, and it reaches the same handler the
    /// pointer does -- which is the reason that handler must not look at <c>detail</c> and decide a
    /// click is "only the keyboard".
    /// </remarks>
    [Fact]
    public async Task SpaceOnAStarThatHoldsNoScoreChoosesItLikeAPointerPress()
    {
        var cut = Rating();

        await cut.FindAll("input[type=radio]")[6].KeyDownAsync(new KeyboardEventArgs { Key = " " });
        await cut.FindAll("input[type=radio]")[6].ClickAsync(new MouseEventArgs { Detail = 0 });

        Assert.Equal(7, Store.RatingOf(TitleKind.Film, Film));
        Assert.Equal("7", Chosen(cut));
    }
    /// <remarks>
    /// The keys clear only the star that HOLDS the score, so a key pressed anywhere else in the row
    /// leaves it alone, and the arrow keys -- which this control must not touch, because they are how a
    /// reader moves inside a radio group -- cannot be mistaken for a clear. A handler that cleared on the
    /// key alone would wipe the score the moment a reader pressed Delete on any star.
    /// </remarks>
    [Fact]
    public async Task AKeyOnAStarThatDoesNotHoldTheScoreLeavesTheScoreAlone()
    {
        var cut = Rating();
        await cut.FindAll("input[type=radio]")[6].ClickAsync(new MouseEventArgs());

        await cut.FindAll("input[type=radio]")[2].KeyDownAsync(new KeyboardEventArgs { Key = "Delete" });
        await cut.FindAll("input[type=radio]")[6].KeyDownAsync(new KeyboardEventArgs { Key = "ArrowRight" });
        await cut.FindAll("input[type=radio]")[6].KeyDownAsync(new KeyboardEventArgs { Key = "Enter" });

        Assert.Equal(7, Store.RatingOf(TitleKind.Film, Film));
        Assert.Equal("7", Chosen(cut));
    }
    /// <remarks>
    /// Both shapes are refused by a house rule and both are what a reader would reach for first, so their
    /// absence is asserted rather than left to a comment. A select would be a third candidate; it is not
    /// forbidden, but a group of radios shows every option at once and a select hides eleven of twelve.
    /// </remarks>
    [Fact]
    public void TheScoreIsNeverASliderAndNeverASpinner()
    {
        var cut = Rating();

        Assert.Empty(cut.FindAll("input[type=range], input[type=number]"));
    }

    /// <remarks>
    /// The saved score is on the FIRST render, for the reason <c>FavoriteButtonTests</c> gives about sixty
    /// stars: a control that read storage after its first paint would change state with nothing the reader
    /// did behind it.
    /// </remarks>
    [Fact]
    public async Task ASavedScoreIsAlreadyChosenOnTheFirstRender()
    {
        storage.Json = "{\"v\":1,\"films\":{\"807-110\":{\"i\":807,\"rate\":9}}}";
        await Store.LoadAsync();

        Assert.Equal("9", Chosen(Rating()));
    }

    /// <remarks>
    /// A record page keeps its component instances when the router moves from one title to another -- the
    /// route is one template -- so a score read once in <c>OnInitialized</c> would show the previous
    /// title's score under the new title's heading.
    /// </remarks>
    [Fact]
    public async Task TheSameInstanceGivenADifferentTitleShowsTheNewTitlesScore()
    {
        storage.Json = "{\"v\":1,\"films\":{\"807-110\":{\"i\":807,\"rate\":9}}}";
        await Store.LoadAsync();

        var cut = Rating();
        Assert.Equal("9", Chosen(cut));

        cut.Render(p => p.Add(x => x.Key, "u-d2f1c6e2").Add(x => x.TmdbId, 0));

        Assert.Null(Chosen(cut));
    }

    /// <remarks>
    /// A refused write puts the group back to the score the browser actually holds and tells the page, which
    /// is the same contract the star is under: a control showing a score nothing remembers is the silent
    /// loss this path exists to prevent. The score it goes back to is the PREVIOUS one, not null -- which is
    /// why the fixture scores first and is refused second.
    /// </remarks>
    [Fact]
    public async Task ARefusedWriteTakesTheScoreBackAndTellsThePage()
    {
        var told = 0;
        var cut = Rating(refused: EventCallback.Factory.Create(this, () => told++));

        await cut.FindAll("input[type=radio]")[6].ClickAsync(new MouseEventArgs());
        storage.Refuse = true;

        await cut.FindAll("input[type=radio]")[2].ClickAsync(new MouseEventArgs());

        Assert.Equal("7", Chosen(cut));
        Assert.Equal(7, Store.RatingOf(TitleKind.Film, Film));
        Assert.Equal(1, told);
    }

    /// <remarks>
    /// The ends of the scale come from the model rather than from this file, so a change to either end
    /// fails the option list above instead of quietly widening the group.
    /// </remarks>
    [Fact]
    public void TheScaleTheControlOffersIsTheScaleTheDocumentAllows()
    {
        Assert.Equal(0, TitlePreference.MinRating);
        Assert.Equal(10, TitlePreference.MaxRating);
        Assert.Equal(TitlePreference.MaxRating, Rating().FindAll("input[type=radio]").Count);
    }
}
