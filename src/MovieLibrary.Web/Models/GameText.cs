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
    /// <summary>The player counts as one phrase, or null for a game that lists none.</summary>
    /// <remarks>
    /// <b>Read from the published list and never from the two bounds</b>, because the list is what the
    /// players filter reads: a caption must not promise a count the filter would refuse. For the same reason
    /// a list with a gap in it says only its largest count. No published record has a gap, and the editor
    /// derives the list from the two bounds, so only a hand-edited file can reach that branch.
    /// </remarks>
    public static string? Players(int[] counts)
    {
        if (counts.Length == 0) return null;

        var fewest = counts.Min();
        var most = counts.Max();
        var unbroken = counts.Distinct().Count() == most - fewest + 1;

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

    /// <summary>A rating already out of ten, as the caption shows it: "Community 7.4/10".</summary>
    /// <remarks>
    /// Takes what <c>GameFilter.OutOfTen</c> returns and rescales nothing. "Community" says whose number it
    /// is: a film tile's bare "8.4/10" is a different quantity. The format is <see cref="FilmText.Rating"/>'s,
    /// so the two walls agree on a decimal separator.
    /// </remarks>
    public static string CommunityRating(double outOfTen) => "Community " + FilmText.Rating(outOfTen);
}
