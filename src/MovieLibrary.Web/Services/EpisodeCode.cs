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

    /// <summary>The address segment for a placed episode. The inverse of <see cref="Parse"/>.</summary>
    public static string Format(int season, int episode) =>
        string.Create(CultureInfo.InvariantCulture, $"s{season}e{episode}");

    /// <summary>
    /// The address segment for a row the build could not place: a slug of the row's own name, which survives
    /// the bucket being renumbered. <c>Slug.From</c> is the project's one slug rule and the same one
    /// <c>TvPipeline</c> uses for series names -- two slug rules would be two answers to one question.
    /// </summary>
    public static string RowSlug(string rowName)
    {
        var slug = Slug.From(rowName);

        return slug.Length == 0 ? NamelessRow : slug;
    }

    /// <summary>
    /// Where this episode's favourite and rating are stored. The pipe cannot occur in a slug or in a code, so
    /// the two halves cannot be confused however the key is read.
    /// </summary>
    public static string PreferenceKey(string slug, int season, int episode) =>
        $"{slug}|{Format(season, episode)}";
}
