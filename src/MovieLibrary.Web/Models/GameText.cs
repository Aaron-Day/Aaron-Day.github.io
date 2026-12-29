using System.Globalization;

namespace MovieLibrary.Web.Models;

/// <summary>
/// The text a board game's own numbers turn into on screen. The sibling of <see cref="FilmText"/> and
/// <see cref="ShowText"/>, and separate for the same reason: one place for each format.
/// </summary>
/// <remarks>
/// Every string here is read as written and aloud alike, because a tile has no second channel. So a range
/// uses the word "to" and never a dash, and an absent fact is null rather than a zero or a placeholder.
/// </remarks>
internal static class GameText
{
    /// <summary>
    /// A largest player count above this is read as no ceiling having been recorded, and is never printed.
    /// </summary>
    /// <remarks>
    /// MEASURED over the published 308 on 2026-12-28, on the largest entry of <c>PlayerCounts</c>: three
    /// records are above it, all at 99, and eight are at the nearest real value beneath it, which is 30. No
    /// record lies between, so no two equal counts are parted. The three are <c>martian-dice-game</c> and
    /// <c>zombie-dice</c>, fewest 2, and <c>set</c>, whose fewest is 1. The catalogue is a frozen scrape, so
    /// this moves only by a hand edit. 99 is read as "no ceiling recorded" and not as a count.
    /// </remarks>
    public const int LargestCeilingPrinted = 30;

    /// <summary>The player counts as one phrase, or null for a game that lists none.</summary>
    /// <remarks>
    /// <b>Read from the published list and never from the two bounds</b>, because the list is what the
    /// players filter reads: a caption must not promise a count the filter would refuse. For the same reason
    /// a list with a gap in it says only its largest count, and says nothing where that count is above
    /// <see cref="LargestCeilingPrinted"/> and so cannot be printed. No published record has a gap, and the
    /// editor derives the list from the two bounds, so only a hand-edited file can reach either.
    /// <para>
    /// <b>A game with no ceiling and no gap says "N or more players", N being its own fewest count.</b>
    /// Words and not a "+", for the reason a range says "to": a tile has no second channel, and a "+" read
    /// silently leaves an exact and false count. "Or more" is what the players filter means by its largest
    /// option too. A list whose fewest count is itself above <see cref="LargestCeilingPrinted"/> has no number
    /// to give and says nothing.
    /// </para>
    /// <para>
    /// A game's own page is to take this same phrase from here for such a record, and print no larger
    /// number. That page is also the place to say that the source recorded no ceiling, which a caption has
    /// no room to say.
    /// </para>
    /// </remarks>
    public static string? Players(int[] counts)
    {
        if (counts.Length == 0) return null;

        var fewest = counts.Min();
        var most = counts.Max();
        var unbroken = counts.Distinct().Count() == most - fewest + 1;

        // Before every form below, so that none of them can print the number.
        if (most > LargestCeilingPrinted)
            return unbroken && fewest <= LargestCeilingPrinted ? $"{fewest} or more players" : null;

        if (fewest != most && unbroken) return $"{fewest} to {most} players";

        return most == 1 ? "1 player" : $"{most} players";
    }

    /// <summary>The longest playtime, or null when the record has none. The range belongs to a game's own page.</summary>
    public static string? Playtime(int? longest) => longest switch
    {
        null or <= 0 => null,
        1 => "1 minute",
        { } minutes => minutes.ToString(CultureInfo.InvariantCulture) + " minutes",
    };

    /// <summary>What an expansion's tile says when its base game is not on the wall: "Expands Azul".</summary>
    public static string Expands(string baseGame) => "Expands " + baseGame;

    /// <summary>A rating already out of ten, as the caption shows it: "Community 7.4/10".</summary>
    /// <remarks>
    /// Takes what <c>GameFilter.OutOfTen</c> returns and rescales nothing. "Community" says whose number it
    /// is: a film tile's bare "8.4/10" is a different quantity. The format is <see cref="FilmText.Rating"/>'s,
    /// so the two walls agree on a decimal separator.
    /// </remarks>
    public static string CommunityRating(double outOfTen) => "Community " + FilmText.Rating(outOfTen);
}
