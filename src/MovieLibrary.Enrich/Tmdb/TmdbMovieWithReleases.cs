using System.Text.Json;
using MovieLibrary.Core.Caching;
using MovieLibrary.Core.Tmdb;

namespace MovieLibrary.Enrich.Tmdb;

/// <summary>
/// A candidate's details and its raw <c>release_dates</c> block, held until the match is chosen. The block is kept as
/// an unparsed <see cref="JsonElement"/> so that a malformed one on a film that LOSES is never read, and so never
/// throws <see cref="TmdbShapeException"/> at a run it has no business stopping.
/// </summary>
/// <param name="Id">The TMDB id, for the message a fault names.</param>
/// <param name="ReleaseDates">The cloned block, or null when the body had no <c>release_dates</c> property at all.</param>
public sealed record TmdbMovieWithReleases(int Id, TmdbMovie Movie, JsonElement? ReleaseDates)
{
    /// <summary>
    /// The certification, parsed now; callers go through <see cref="TmdbClient.CertificationOf"/>, which counts a fault
    /// instead of throwing it. Null when there was no block (never checked); otherwise a lookup, whose value is
    /// null when TMDB carries none (checked, none).
    /// </summary>
    /// <exception cref="TmdbShapeException">The block has the wrong shape: see <see cref="TmdbClient.UsCertification"/>.</exception>
    internal CertificationLookup? Certification()
        => ReleaseDates is { } block ? TmdbClient.UsCertification(block, Id) : null;
}
