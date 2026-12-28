namespace MovieLibrary.Web.Models;

/// <summary>
/// The text a film's own numbers turn into on screen, in ONE place because two pages render them now.
/// </summary>
/// <remarks>
/// Extracted from <c>PosterTile</c> when the detail page needed the same strings. It is the same argument
/// <c>PagePath</c> was extracted on: a second copy of a format is a second thing to change, and the two
/// diverging is invisible until a tile and a detail page disagree about the same film in front of the owner.
/// <para>
/// Nothing here is localised, deliberately. The grid's COUNT is culture-formatted on purpose (a shipped
/// acceptance criterion requires "1.456" under de-DE), but a runtime is not a quantity the reader compares --
/// it is a label on one film -- and "1h 50m" interpolated unformatted can never grow a group separator, which
/// is what a 1,353-minute boxed set would otherwise read as.
/// </para>
/// </remarks>
internal static class FilmText
{
    /// <summary>
    /// A runtime as hours and minutes: "1h 50m", "50m", and "2h" on the exact hour rather than "2h 0m".
    /// </summary>
    /// <remarks>
    /// Interpolated, so never N0 -- a 1,353 minute boxed set reads "22h 33m" and never "1,353". The unit
    /// letters are deliberate: "1h 50m" is what every library UI shows, and SC 3.1.4 Abbreviations is
    /// Level AAA, so it conforms at the level this project is held to.
    /// </remarks>
    public static string Runtime(int minutes)
    {
        var hours = minutes / 60;
        var rest = minutes % 60;

        if (hours == 0) return $"{rest}m";

        return rest == 0 ? $"{hours}h" : $"{hours}h {rest}m";
    }

    /// <summary>
    /// A TMDB vote as the text that carries its own scale: "8.4/10".
    /// </summary>
    /// <remarks>
    /// "/10" IS PART OF THE TEXT AND NEVER AN ATTRIBUTE. A bare "8.4" leaves its meaning to position alone,
    /// which is SC 1.3.1 Info and Relationships, and the tile is forbidden a title or an aria-label to carry
    /// it in. The caller still decides WHETHER to render it: Vote is 0d on every unmatched record, and "0.0/10"
    /// would read as a terrible film rather than as an absent measurement.
    /// </remarks>
    /// <para>
    /// <b>Culture-dependent, because that is what the tile already did</b> -- <c>ToString("0.0")</c> and not
    /// the invariant culture, so a German browser keeps reading "8,4/10" exactly as it did before this was
    /// lifted out of the tile. An extraction that quietly changed what a reader sees would be a behavior
    /// change wearing a refactor's clothes. Whether a rating on a /10 scale SHOULD follow the browser's
    /// decimal separator is a real question, and it is a separate decision with its own test, not a side
    /// effect of moving a method.
    /// </para>
    public static string Rating(double vote) => vote.ToString("0.0") + "/10";

    /// <summary>The owner's own score as the caption shows it: "Your 8/10".</summary>
    /// <remarks>
    /// <b>"Your" IS PART OF THE TEXT AND IS CONFORMANCE RATHER THAN COPY.</b> This number is painted
    /// <c>var(--accent)</c> and <see cref="Rating"/>'s keeps the caption's inherited <c>--dim</c>, so without
    /// the word the COLOUR would be the only visual means telling two different quantities apart across a
    /// wall of sixty tiles -- SC 1.4.1 Use of Color, Level A, below the AA bar this project is held to. The
    /// word is the cue that survives a reader who cannot distinguish the hues, a monochrome display, and
    /// <c>forced-colors: active</c>, where both tokens flatten to the same system colour and the gold is
    /// gone outright. <b>No axe RULE can catch its absence</b> -- and no linter and no stylesheet contract
    /// either -- so the protection is assertions on the rendered words and nothing else. There are several
    /// of them, and in more than one file: <c>PosterTileTests</c> holds the literal on the hand-built tile,
    /// <c>FavoritesOnTheWallsTests</c> holds it again on each rendered wall, and since 2026-12-24 the
    /// browser gate holds it too -- not through a rule but through the subject check the next paragraph
    /// names, which reads the caption's exact words before it says anything about their colour. So pruning
    /// any one of them as redundant still leaves the word held.
    /// <c>PosterTileTests.HisOwnScoreSaysWhoseScoreItIsAndNotMerelyWhatItIs</c> is the one that writes the
    /// reason down and is where a reader should be sent. The gate's silence is stated
    /// precisely, because the loose version ("axe has no 1.4.1 rule") is wrong and this repository's own
    /// tests already know it: axe-core 4.14.0 carries exactly ONE rule tagged <c>wcag141</c>,
    /// <c>link-in-text-block</c>, and it asks only whether a link inside a block of text is distinguished by
    /// more than its colour -- nothing in it can see two caption numbers told apart by colour alone. The
    /// rule that DOES run over this text is <c>color-contrast</c>, and it passes the gold: 11.92:1 on
    /// <c>--bg</c>, as app.css's token header records.
    /// <para>
    /// <b>THAT LAST SENTENCE IS A GATE READING NOW, AND IT SAYS SO BECAUSE IT USED TO BE A CALCULATION WEARING
    /// A BROWSER'S CLOTHES.</b> Until 2026-12-24 no scanned page had ever held a <c>.tile-own-rating</c>
    /// element at all: his score is browser-local, so it reaches a page only from saved state, the A11y
    /// harness seeded a saved document in exactly one place, and that document carried lists and loaded a film
    /// page rather than a wall -- every other scan starts with empty storage. <c>color-contrast</c> therefore
    /// had no subject of this kind, and this paragraph cited a browser that had never looked. It has now:
    /// <c>UseOfColorTests.AWallScanRendersTheOwnersOwnScoreAndColorContrastMeasuresTheGold</c> seeds a score
    /// on every third film, asserts a visible <c>.tile-own-rating</c> on the movies wall, and asserts that
    /// <c>color-contrast</c> was evaluated against THAT ELEMENT rather than merely having some subject
    /// somewhere on the page. The 11.92:1 is still app.css's own arithmetic and not a number axe prints; what
    /// the gate adds is that axe computed the ratio against the real rendered background and neither violated
    /// nor returned undecided -- and an undecided result is a failure here, so a gold it could not resolve
    /// would redden that row.
    /// </para>
    /// <para>
    /// "/10" is here for the reason <see cref="Rating"/> already records for TMDB's, and "Your" rather than
    /// "My" because <c>PreferenceStore</c> is browser-local: the score a reader sees on the public deploy is
    /// their own, and the app speaking as the owner would be false for a visitor.
    /// <c>RatingChoice.razor</c>'s legend already names this number "Your rating out of 10", so the two
    /// agree (SC 3.2.4 Consistent Identification). The SHORT form and not a longer one: the reflow gate
    /// records the first caption overflow at 17 characters, "Your rating 10/10" is exactly 17, and
    /// "Your 10/10" is 10.
    /// </para>
    /// <para>
    /// PLAINLY INTERPOLATED, so never a format string. An <c>int</c> in 0..10 can never grow a group
    /// separator and plain interpolation groups in no culture, which is the same answer
    /// <c>ShowText.Season</c> gives for a season number. TMDB's own format stays culture-dependent and is
    /// not touched.
    /// </para>
    /// </remarks>
    public static string OwnRating(int score) => $"Your {score}/10";

    /// <summary>A certification as the caption shows it: "Rated PG-13".</summary>
    /// <remarks>
    /// <b>"Rated" IS PART OF THE TEXT AND NEVER AN ATTRIBUTE</b>, for the reason <see cref="Rating"/>
    /// already records for "/10": a bare "R" in a row of unlabelled caption facts leaves its meaning to
    /// position alone, which is SC 1.3.1 Info and Relationships, and the tile is forbidden a title or an
    /// aria-label to carry it in. The token itself is not expanded -- SC 3.1.4 Abbreviations is Level AAA
    /// and this project is held to AA, the same answer the runtime's unit letters get. Every token is
    /// joined the same way, verbatim, with no casing and no vocabulary lookup: the page reports what TMDB
    /// said.
    /// </remarks>
    public static string Certification(string token) => "Rated " + token;

    /// <summary>The words a matched title nothing has looked at carries in its Content rating row.</summary>
    public const string NotCheckedYet = "Not checked yet";

    /// <summary>
    /// What a detail page's Content rating row says, or null when the row is absent. ONE decision for both
    /// pages, so the three states cannot be decided three ways.
    /// </summary>
    /// <remarks>
    /// <para>
    /// A token is returned verbatim. Otherwise a title with a real id (<paramref name="id"/> above zero)
    /// that nothing has looked at gets <see cref="NotCheckedYet"/>, and every other title gets null: one
    /// TMDB was asked about and carries nothing for (silence is the true answer), and one with no id, which
    /// can never be checked and for which "yet" would promise a lookup that will never come.
    /// </para>
    /// <para>
    /// <b>NEVER LOOKED AT IS <c>wasChecked is not true</c>, NOT <c>is null</c>.</b> The flag records
    /// whether a lookup happened, so anything but true means it did not. The writer only ever emits null or
    /// true, but the field is a <c>bool?</c> (the spec's section 2 says a bool defaulting to false, which is
    /// not what ships), and under <c>is null</c> a stored false would fall through to no row and assert a
    /// completed lookup nobody ran. A whitespace token counts as no token for the same reason the tile and
    /// the filter say so: rendering it would be an empty dd.
    /// </para>
    /// </remarks>
    public static string? ContentRating(string? cert, bool? wasChecked, int id) =>
        !string.IsNullOrWhiteSpace(cert) ? cert
        : id > 0 && wasChecked is not true ? NotCheckedYet
        : null;
}
