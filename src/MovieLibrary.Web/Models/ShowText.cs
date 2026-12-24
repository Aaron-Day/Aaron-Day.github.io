using System.Globalization;

namespace MovieLibrary.Web.Models;

/// <summary>
/// The text a series' own numbers and names turn into on screen, in ONE place because the list and the show
/// page render the same counts and the series page and the episode page name the same episode.
/// </summary>
/// <remarks>
/// The sibling of <see cref="FilmText"/> and extracted on the same argument: a second copy of a format is a
/// second thing to change, and the two diverging is invisible until a tile and a detail page disagree about
/// the same series in front of the owner.
/// </remarks>
internal static class ShowText
{
    /// <summary>How many NUMBERED seasons: "9 seasons", and "1 season" for the singular.</summary>
    /// <remarks>
    /// <para>
    /// Numbered seasons only, which is <see cref="Core.Models.ShowSummary.SeasonCount"/>'s own definition:
    /// season 0 here is NOT the specials but <c>TvPipeline</c>'s bucket for episodes it could not place, and
    /// counting it would show "6 seasons" for a five-season show. "9 seasons" therefore means nine numbered
    /// ones however many unplaced episodes sit beside them, and <see cref="Unplaced"/> is what names those.
    /// </para>
    /// <para>
    /// A COUNT, so culture-formatted -- unlike a season NUMBER, which is an identifier and must never take
    /// N0, because "Season 1.001" would be nonsense. No published series comes near a separator either way;
    /// the formatting is here so that the rule is visible rather than accidental.
    /// </para>
    /// </remarks>
    public static string Seasons(int seasons)
        => seasons.ToString("N0", CultureInfo.CurrentCulture) + (seasons == 1 ? " season" : " seasons");

    /// <summary>
    /// How many episodes, with no denominator: "24 episodes", and "1 episode" for the singular.
    /// </summary>
    /// <remarks>
    /// <b>The low-confidence form, and the whole point of it is what it does NOT say.</b> Where the match
    /// is uncertain or absent the TMDB total may belong to a different series altogether, so a page that
    /// printed "24 of 61 episodes" would be stating a gap in the owner's library on the authority of a
    /// match nobody trusts. What is certain is how many episodes he has, so that is all this says.
    /// <para>
    /// A quantity the owner compares across the wall, so it is culture-formatted, for the reason
    /// <see cref="Episodes"/> gives at length.
    /// </para>
    /// </remarks>
    public static string Owned(int owned)
        => owned.ToString("N0", CultureInfo.CurrentCulture) + (owned == 1 ? " episode" : " episodes");

    /// <summary>
    /// A season's name for its disclosure control: "Season 3, 24 of 24 episodes", or "Season unknown, 29
    /// of 29 episodes" for the unplaced bucket.
    /// </summary>
    /// <remarks>
    /// <para>
    /// <b>SEASON 0 IS NOT A SEASON AND IS NEVER CALLED "Season 0".</b> It is the build's bucket for
    /// episodes it could not place -- owned rows that matched nothing, or every row of an unmatched series
    /// -- and there are 29 of them on the owner's copy of 24. "Season 0" would read as the one before the
    /// first, and "Specials" would be worse still: that is a different thing, it is what most libraries
    /// call season 0, and this bucket is not it. "Season unknown" says what is actually known, which is
    /// that these are his episodes and nothing could tell which season they belong to.
    /// </para>
    /// <para>
    /// Counted nowhere: <see cref="Core.Models.ShowRecord.NumberedSeasons"/> excludes it, which is why a
    /// page that counted the records it was given said "10 seasons" where the list that links to it said
    /// "9", about the same series, one click apart.
    /// </para>
    /// <para>
    /// <b>The season NUMBER is never culture-formatted and the episode counts always are.</b> The number
    /// identifies the season -- "Season 1.001" would be nonsense -- while the counts are quantities the
    /// owner compares between seasons. Plain interpolation of an <c>int</c> groups in no culture, which is
    /// what makes the first half safe without a format string to get wrong.
    /// </para>
    /// <para>
    /// The counts are IN THE NAME rather than beside the control, because the name is what a screen reader
    /// reads when the reader arrives at a collapsed season and it is what the rotor lists. "Season 3" alone
    /// would make every season sound alike and give no reason to open one.
    /// </para>
    /// </remarks>
    public static string Season(int number, int owned, int total, bool withTotal)
        => (number == 0 ? Unplaced : $"Season {number}") + ", "
         + (withTotal ? Episodes(owned, total) : Owned(owned));

    /// <summary>What season 0 -- the episodes nothing could place -- is called wherever it is named.</summary>
    internal const string Unplaced = "Season unknown";

    /// <summary>
    /// How much of a series is owned: "45 of 984 episodes", and "1 of 1 episode" for the singular.
    /// </summary>
    /// <remarks>
    /// <para>
    /// <b>THE DENOMINATOR IS ALWAYS THERE, including when it equals the numerator.</b> A complete series
    /// reads "233 of 233 episodes" rather than "233 episodes": the shorter form would make a complete
    /// series and a series of unknown length look the same at a glance, and the wall is scanned rather
    /// than read. It also keeps one format for the owner to learn instead of two.
    /// </para>
    /// <para>
    /// The noun follows the TOTAL and not the owned count, so a one-episode series reads "0 of 1 episode"
    /// and never "0 of 1 episodes".
    /// </para>
    /// <para>
    /// Both are quantities the owner compares across the wall, so both are culture-formatted. The words
    /// are not translated and neither is "of": this is an English-language page, and SC 3.1.2 Language of
    /// Parts is about marking a change of language, not about making one. No published series reaches four
    /// figures today -- the longest is 984 episodes -- so no separator appears under any culture yet, and
    /// the formatting is here so that the first series that does reach it reads correctly rather than
    /// having to be found.
    /// </para>
    /// </remarks>
    public static string Episodes(int owned, int total)
        => owned.ToString("N0", CultureInfo.CurrentCulture)
         + " of " + total.ToString("N0", CultureInfo.CurrentCulture)
         + (total == 1 ? " episode" : " episodes");

    /// <summary>
    /// What an episode is CALLED wherever this app names one: its own title, or a fallback where the record
    /// carries none -- "Episode 7" in a numbered season, <see cref="UnplacedEpisode"/> in the bucket.
    /// </summary>
    /// <remarks>
    /// <para>
    /// <b>A BLANK TITLE IS REACHABLE, AND THE FALLBACK IS AN OWNER DECISION taken 2026-12-22.</b> No episode
    /// in the owner's catalogue has one today, so nothing on screen changes yet; but TMDB returns an empty
    /// name for an episode that has not aired, <c>TvPipeline</c> writes the name straight through, and
    /// <c>RecordStoreReader</c> refuses a blank row name and a blank extra key while having no rule against a
    /// blank title. Without this the series page rendered a link with no accessible name at all (SC 2.4.4
    /// Link Purpose, SC 4.1.2 Name, Role, Value) and the episode page rendered an empty <c>h1</c> and an
    /// empty browser-tab title, with the arrival announcing nothing. The editor's own episode screen and
    /// <see cref="Services.EpisodeCode.RowSlug"/> already guarded for it, which is what left these two
    /// published surfaces the odd ones out.
    /// </para>
    /// <para>
    /// <b>TWO FALLBACKS AND NOT ONE SHARED STRING</b>, because the two cases know different things. A
    /// numbered episode's number identifies it for good, so the fallback uses it. A bucket row's number is
    /// assigned in name order among the strays and RENUMBERS whenever any of them is placed, so "Episode 2"
    /// there would be a different episode's name at the next build -- silently, in the one string a reader
    /// would trust. "Unplaced episode" is what is actually known about such a row. The SERIES name is not a
    /// candidate for either: it would put a confident, wrong title on the link, the heading and the tab.
    /// </para>
    /// <para>
    /// The number is never culture-formatted, which is this file's rule for a season number and holds for the
    /// same reason: it identifies the episode rather than counting anything, and "Episode 1.001" would be
    /// nonsense. Plain interpolation of an <c>int</c> groups in no culture.
    /// </para>
    /// <para>
    /// WHITESPACE COUNTS AS BLANK, and the trimmed title is what is returned. A title of one space would
    /// otherwise pass a length test and render a link whose name is a space -- the same defect wearing a
    /// character. <c>EpisodeScreen.EpisodeName</c> trims on the same argument.
    /// </para>
    /// </remarks>
    public static string EpisodeName(int season, int episode, string title)
        => title.Trim() is { Length: > 0 } named ? named
         : season == 0 ? UnplacedEpisode
         : $"Episode {episode}";

    /// <summary>
    /// What a row in the bucket carrying no title of its own is called. See <see cref="EpisodeName"/> for why
    /// it has no number in it and <see cref="Unplaced"/> for what the bucket itself is called.
    /// </summary>
    internal const string UnplacedEpisode = "Unplaced episode";

    /// <summary>
    /// An episode's air date as the pages print it: "2015-04-27". Null where the record holds none.
    /// </summary>
    /// <remarks>
    /// <para>
    /// <b>HERE AND NOT ON THE EPISODE PAGE, because two pages render it now.</b> It was
    /// <c>EpisodeDetail.AirDate</c> while that page was the only one, which is this class's own summary in
    /// the particular and the rule <c>EpisodeDetail.SlotOf</c> and <c>ShowDetail.EmptySeasonInList</c> each
    /// still state for themselves: the moment a second page renders it, this is where it goes. The series
    /// page's episode rows are that second page. Copied rather than moved it would be the defect
    /// <c>ExtraFields</c> was extracted to fix -- two pages each holding their own copy of one rule, one of
    /// which silently did nothing.
    /// </para>
    /// <para>
    /// <b>IT IS THE ISO STRING, AND THAT IS THE OWNER'S DECISION OF 2026-12-22 OVERTURNING WHAT SHIPPED.</b>
    /// This rendered "27 April 2015" until then. He asked for <c>yyyy-MM-dd</c> on every surface, was told
    /// explicitly that it changes the episode page's shipped behaviour and contradicts the decision recorded
    /// here, and chose it anyway. <b>The cost he accepted is real and is not a conformance failure:</b> a
    /// screen reader reads "2015-04-27" as runs of digits and dashes rather than as a date. No success
    /// criterion forbids it -- a sighted reader meets the same string -- so what the choice buys is one date
    /// format across the app, and the film page's Released row prints the same shape for the same reason.
    /// </para>
    /// <para>
    /// <b>NO PARSE, because the stored string IS the output.</b> The old one read <c>yyyy-MM-dd</c> with
    /// <see cref="CultureInfo.InvariantCulture"/> only to format it again, and a value that failed it fell
    /// through as the raw string. With the ISO form as the answer, both arms return the stored characters, so
    /// a parse would be a condition whose result is discarded -- and <b>the alternative, dropping a value that
    /// fails the parse, would hide the owner's own corrections</b>: an episode correction overwrites
    /// <c>air</c> itself (<c>TvPipeline</c>) and <c>RecordStoreReader</c> checks no date format anywhere, so
    /// a hand-typed air date is reachable and is the one thing most certain to be his. Returning the
    /// characters also makes the output culture-proof by construction, which the parse had to be careful
    /// about: CI runs invariant, this project has already lost a deploy to a culture-dependent format, and a
    /// date reformatted under a non-Gregorian calendar would print a different year entirely.
    /// </para>
    /// <para>
    /// <b>NO <c>&lt;time datetime&gt;</c> WRAPPER</b>, and that ruling is untouched by the format change: no
    /// screen reader announces the attribute, so it would be markup that reads as an accessibility measure
    /// and is not one. The callers add no <c>&lt;time&gt;</c> element.
    /// </para>
    /// <para>
    /// WHITESPACE COUNTS AS BLANK AND THE TRIMMED VALUE IS WHAT COMES BACK, which is this file's rule for a
    /// blank episode title and holds for the same reason: an air date of one space passes a length test and
    /// would render an empty span -- in a series row, an empty grid cell and a gap beside it.
    /// </para>
    /// </remarks>
    public static string? AirDate(string? air)
        => air?.Trim() is { Length: > 0 } aired ? aired : null;
}
