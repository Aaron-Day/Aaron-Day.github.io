using System.Globalization;
using System.Text.RegularExpressions;
using MovieLibrary.Core.Text;

namespace MovieLibrary.Web.Services;

/// <summary>One episode's place in a series: the season and the episode, both as TMDB numbers them.</summary>
public readonly record struct EpisodeSlot(int Season, int Episode);

/// <summary>
/// The grammar of an episode's address: <c>s3e7</c> in a path segment, and a row slug for an episode the
/// build could not place.
/// </summary>
/// <remarks>
/// <b>WHY THE GRAMMAR IS HERE AND NOT IN THE ROUTE TEMPLATE.</b> Blazor's router matches a route parameter
/// to a WHOLE segment and rejects a literal mixed into one, so <c>/tv/{Slug}/s{Season:int}e{Episode:int}</c>
/// is not a legal template. The code arrives as one opaque segment and is read here, which means one place
/// decides what a malformed address does and the page has one behaviour to render for all of them.
/// <para>
/// <b>EVERY REJECTION IS AN ADDRESS SOMEONE CAN REACH.</b> A link rots, a visitor types, a bookmark outlives
/// a rebuild. So <c>Parse</c> returns null rather than throwing and the page answers with the not-found
/// state it already has for an unknown slug.
/// </para>
/// <para>
/// <b>LEADING ZEROS ARE REJECTED ON PURPOSE.</b> <c>s03e07</c> and <c>s3e7</c> would be two addresses for
/// one episode, which splits a bookmark, a share, and -- through <see cref="PreferenceKey"/> -- a rating.
/// The pattern admits only a non-zero first digit, so each episode has exactly one spelling.
/// </para>
/// <para>
/// <b>SEASON 0 IS NOT A SEASON.</b> It is <c>TvPipeline</c>'s bucket for rows it could not place, numbered in
/// name order, so those numbers renumber whenever any stray row is placed. An address built on one would rot
/// silently into a different episode; the bucket has its own route keyed on <see cref="RowSlug"/> instead.
/// </para>
/// </remarks>
public static partial class EpisodeCode
{
    /// <summary>The fallback slug for a row whose name holds nothing a slug can keep.</summary>
    internal const string NamelessRow = "episode";

    // \z and not $: $ also matches before a trailing newline, so "s3e7\n" would parse as a second spelling.
    [GeneratedRegex(@"^s([1-9][0-9]*)e([1-9][0-9]*)\z", RegexOptions.CultureInvariant)]
    private static partial Regex Shape();

    /// <summary>The slot an address names, or null when the segment is not a code this app writes.</summary>
    public static EpisodeSlot? Parse(string? code)
    {
        if (string.IsNullOrEmpty(code)) return null;

        var match = Shape().Match(code);
        if (!match.Success) return null;

        // The pattern admits only digits with no leading zero, so the only way these can fail is a number
        // longer than int -- an address nobody linked to. TryParse rather than Parse so that is a null and
        // not an exception on a page a visitor is looking at.
        return int.TryParse(match.Groups[1].ValueSpan, NumberStyles.None, CultureInfo.InvariantCulture, out var season)
            && int.TryParse(match.Groups[2].ValueSpan, NumberStyles.None, CultureInfo.InvariantCulture, out var episode)
                ? new EpisodeSlot(season, episode)
                : null;
    }

    /// <summary>
    /// The address segment for a placed episode. The inverse of <see cref="Parse"/> for positive numbers only:
    /// <c>Format(0, 1)</c> and <c>Format(-1, 7)</c> give text <c>Parse</c> rejects. No guard, because callers
    /// pass TMDB numbers, which are positive, and a season-0 row takes the <see cref="RowSlug"/> path instead.
    /// </summary>
    public static string Format(int season, int episode) =>
        string.Create(CultureInfo.InvariantCulture, $"s{season}e{episode}");

    /// <summary>
    /// The address segment for a row the build could not place: a slug of the row's own name, which survives
    /// the bucket being renumbered. <c>Slug.From</c> is the project's one slug rule and the same one
    /// <c>TvPipeline</c> uses for series names -- two slug rules would be two answers to one question.
    /// <para>
    /// <b>THE SLUG IS LOSSY, SO DISTINCT NAMES COLLIDE.</b> Case, accents, punctuation and a year's brackets
    /// all fold away: <c>Pilot</c>, <c>pilot</c> and <c>Pilot!</c> share one slug, as do <c>Pilot (2015)</c>
    /// and <c>Pilot 2015</c>, and <c>Cafe</c> with and without an accent on its final e. Slug equality does not imply name
    /// equality, so anything keyed by the row's NAME cannot assume the slug tells two rows apart.
    /// </para>
    /// </summary>
    public static string RowSlug(string rowName)
    {
        var slug = Slug.From(rowName);

        // Slug.From trims hyphens from the name part but re-appends a peeled year unconditionally, so a name
        // that is only a year ("(2015)") comes back as "-2015": nothing survived the fold except the year.
        // A real slug never starts with a hyphen, so that is the signature of a nameless row.
        return slug.Length == 0 || slug[0] == '-' ? NamelessRow : slug;
    }

    /// <summary>
    /// Where this episode's favourite and rating are stored. The key is unambiguous because every caller
    /// passes a <c>Slug.From</c> result, which never holds a pipe, and a code never holds one either; this
    /// method does not check the slug, so a caller passing anything else owns the consequence.
    /// </summary>
    public static string PreferenceKey(string slug, int season, int episode) =>
        $"{slug}|{Format(season, episode)}";

    /// <summary>
    /// The series half of an episode's preference key, or null when the key is not one this app wrote.
    /// </summary>
    /// <remarks>
    /// <b>The one READER of the grammar <see cref="PreferenceKey"/> writes, and it is here so that there is
    /// only one.</b> <c>PreferenceStore.CountInPublished</c> needs the slug out of a key to ask whether the
    /// series is still published; splitting on the pipe at that call site would be a second spelling of this
    /// grammar, and the one that lost would be invisible -- a key that stopped splitting is counted as
    /// unpublished, which is a wrong number on a row rather than anything that fails.
    /// <para>
    /// <b>Null, and never the whole string, for a key with no pipe in it.</b> The import file is
    /// hand-editable and <c>PreferenceStore.Sanitise</c> checks ratings and not keys, so the episodes map can
    /// hold whatever a person typed. A key this method cannot read is one nothing can say anything about; a
    /// caller handed the whole string back would compare that against the published slugs and match
    /// occasionally, which is the one answer worse than refusing.
    /// </para>
    /// </remarks>
    public static string? SeriesOf(string key)
    {
        if (key is null) return null;

        var pipe = key.IndexOf('|');

        // The FIRST pipe, and an empty slug is not a slug: "|s3e7" would otherwise hand back "" to look up.
        return pipe <= 0 ? null : key[..pipe];
    }
}
