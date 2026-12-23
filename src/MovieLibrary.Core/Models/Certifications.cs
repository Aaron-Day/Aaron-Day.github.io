using MovieLibrary.Core.Caching;

namespace MovieLibrary.Core.Models;

/// <summary>
/// The two US certification scales, in scale order.
/// </summary>
/// <remarks>
/// <para>
/// <b>DECLARED IN ORDER AND NEVER SORTED.</b> Genre sorts alphabetically and Decade descending because
/// those sets have no inherent order. A certification scale does, and alphabetising gives
/// "NC-17, PG, PG-13, R", which is meaningless. SC 1.3.1 Info and Relationships: the scale is a
/// relationship between the options, and their sequence is the only place it can live.
/// </para>
/// <para>
/// <b>US ONLY, and no fallback to another country.</b> The library is a US Apple TV export. A
/// certification from another board is a different scale, and presenting it under the same name would be
/// a different fact.
/// </para>
/// <para>
/// A token TMDB returns that appears in neither list is stored as fetched and shown as fetched. It is
/// not mapped, not dropped and not corrected: the page reports what the source says. These lists order
/// the FACET's options; they are not a validation whitelist.
/// </para>
/// </remarks>
public static class Certifications
{
    /// <summary>TMDB's ISO 3166-1 code for the country whose certification this app reads.</summary>
    public const string Country = "US";

    /// <summary>The MPAA scale, least to most restrictive.</summary>
    public static IReadOnlyList<string> Films { get; } = ["G", "PG", "PG-13", "R", "NC-17"];

    /// <summary>The TV Parental Guidelines scale, least to most restrictive.</summary>
    public static IReadOnlyList<string> Series { get; } = ["TV-Y", "TV-Y7", "TV-G", "TV-PG", "TV-14", "TV-MA"];

    /// <summary>
    /// Where a token sits in the scale: its index in <see cref="Films"/>, then in <see cref="Series"/>
    /// after it, and <see cref="int.MaxValue"/> for a token neither names. The two vocabularies share no
    /// token, so one number orders both.
    /// </summary>
    public static int Rank(string token)
    {
        for (var i = 0; i < Films.Count; i++)
            if (string.Equals(Films[i], token, StringComparison.Ordinal)) return i;

        for (var i = 0; i < Series.Count; i++)
            if (string.Equals(Series[i], token, StringComparison.Ordinal)) return Films.Count + i;

        return int.MaxValue;
    }

    /// <summary>
    /// The tokens distinct and in ONE canonical order: scale order, then anything unknown, ordinally.
    /// </summary>
    /// <remarks>
    /// The ordinal tie-break matters only among unknown tokens (known ranks are distinct), and it is what
    /// makes two selections of the same set one address whatever order they were ticked or written in.
    /// </remarks>
    public static string[] Canonical(IEnumerable<string> tokens) =>
        [.. tokens.Distinct(StringComparer.Ordinal).OrderBy(Rank).ThenBy(t => t, StringComparer.Ordinal)];
}

/// <summary>Turns a stored lookup into the pair a published record carries.</summary>
/// <remarks>
/// One function rather than the same two lines in the film pipeline and the series pipeline: the mapping
/// of three states onto two fields is the part that is easy to get subtly wrong, and a second copy is a
/// second place for it to drift.
/// </remarks>
public static class CertificationFields
{
    /// <returns>
    /// <c>Cert</c> and <c>CertChecked</c>. A null lookup gives (null, null) -- never checked. A lookup
    /// that found nothing gives (null, true). A lookup with a value gives (value, true).
    /// </returns>
    public static (string? Cert, bool? CertChecked) From(CertificationLookup? lookup) =>
        lookup is null ? (null, null) : (lookup.Value, true);
}
