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

    /// <summary>
    /// Whether the source recorded no largest player count, so that <see cref="Players"/> printed none.
    /// </summary>
    /// <remarks>
    /// <b>For a game's own page and nowhere else.</b> A caption has no room to say it and a tile has no
    /// second channel to say it in, so the fact that the collection holds three records whose largest count
    /// is a stand-in rather than a number is stated once, on the page of the game it is true of, beside the
    /// snapshot clause. The page states it only where <see cref="Players"/> also returned a phrase, so the
    /// sentence it belongs to can point at a count that is really on screen.
    /// </remarks>
    public static bool NoCeilingRecorded(int[] counts) =>
        counts.Length > 0 && counts.Max() > LargestCeilingPrinted;

    /// <summary>The longest playtime, or null when the record has none. The range belongs to a game's own page.</summary>
    public static string? Playtime(int? longest) => longest switch
    {
        null or <= 0 => null,
        1 => "1 minute",
        { } minutes => minutes.ToString(CultureInfo.InvariantCulture) + " minutes",
    };

    /// <summary>The playing time as a game's own page shows it: the whole range the tile abbreviates.</summary>
    /// <remarks>
    /// <para>
    /// <b>This is the range <see cref="Playtime"/>'s own summary promises the page.</b> A tile shows the
    /// longest alone, because two numbers and a word do not fit a 112px column; a page has room for both.
    /// </para>
    /// <para>
    /// <b>A shortest with no longest says "15 minutes or more", in the words the unbounded player count
    /// already uses.</b> MEASURED on 2026-12-28: one record is in that shape,
    /// <c>exploding-kittens-imploding-kittens</c>, and its tile shows no playtime at all because
    /// <see cref="Playtime"/> reads the longest. Printing a bare "15 minutes" there would state a longest
    /// time the source does not have, which is the rule <see cref="Players"/> keeps for <c>0 players</c>;
    /// "or more" says exactly what a recorded shortest and no longest means, and matches the phrase one
    /// facet over (SC 3.2.4 Consistent Identification).
    /// </para>
    /// <para>
    /// A shortest LARGER than the longest is contradictory, so the longest alone is printed and the
    /// shortest dropped: the editor refuses that pair, and only a hand-edited file can reach it. Equal
    /// bounds print one number, never "45 to 45 minutes".
    /// </para>
    /// </remarks>
    public static string? PlaytimeRange(int? shortest, int? longest)
    {
        if (Playtime(longest) is not { } most)
            return Playtime(shortest) is { } onlyFewest ? onlyFewest + " or more" : null;

        // A LIFTED COMPARISON AND NOT longest.Value, which the compiler cannot see is safe here (the only
        // input Playtime answers a string for is a positive number) and refuses outright under
        // TreatWarningsAsErrors. `fewest >= longest` over an int? is false when longest is null, which is
        // the arm above and already returned.
        if (shortest is not { } fewest || fewest <= 0 || fewest >= longest) return most;

        return $"{fewest.ToString(CultureInfo.InvariantCulture)} to {most}";
    }

    /// <summary>The suggested youngest age as a game's own page shows it: "8 and over".</summary>
    /// <remarks>
    /// <b>"and over" and not a bare number</b>, for the reason the players filter's largest option says "or
    /// more": the record holds a floor, and a bare "8" beside a term reading "Minimum age" leaves a reader
    /// to work out which side of it is included. The published values run 5 to 18, so the singular never
    /// arises and is not written for.
    /// </remarks>
    public static string? MinimumAge(int? youngest) =>
        youngest is > 0 ? youngest.Value.ToString(CultureInfo.InvariantCulture) + " and over" : null;

    /// <summary>
    /// The top of the complexity scale, which both scores are recorded on and neither is rescaled off.
    /// </summary>
    /// <remarks>
    /// MEASURED over the published 308 on 2026-12-28: both scores are present on exactly the same 110
    /// records, learning runs 1.00 to 4.50 and strategy 1.00 to 4.25. The editor's own help text for both
    /// boxes says "Between 1 and 5", and <c>GameRecord</c> records that the scale genuinely starts at 1.00,
    /// which is why a stored 0 is read as silence rather than as the easiest game in the collection.
    /// <para>
    /// <b>This is NOT the community rating's scale and must never be confused with it.</b> That one is also
    /// stored 1 to 5 and is DOUBLED for display by <c>GameFilter.OutOfTen</c>, which is its single rescale
    /// site. A complexity score is shown on the scale it was collected on, so nothing here doubles.
    /// </para>
    /// </remarks>
    public const int ComplexityCeiling = 5;

    /// <summary>A complexity score as the page shows it, with its scale in the text: "2.5 out of 5".</summary>
    /// <remarks>
    /// <b>The scale is part of the string</b>, for the reason <see cref="FilmText.Rating"/> gives for "/10":
    /// a bare 2.5 in a definition list leaves its meaning to a term that does not carry it. The format is
    /// <see cref="FilmText.Rating"/>'s "0.0", culture-dependent as that one is, so one decimal separator
    /// serves every number this site prints. Absent is null and renders no row at all: 198 of the published
    /// 308 carry neither score.
    /// </remarks>
    public static string? Complexity(double? score) =>
        score is { } value and > 0
            ? value.ToString("0.0") + " out of " + ComplexityCeiling.ToString(CultureInfo.InvariantCulture)
            : null;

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
