using MovieLibrary.Core.Tmdb;
namespace MovieLibrary.Enrich.Tmdb;

/// <summary>
/// TMDB answered with JSON this tool cannot read: a member of a different type than the typed models declare, or a
/// search response with no <c>results</c> array. Not a failed request - the request succeeded and the body parsed.
/// </summary>
/// <remarks>
/// <para>
/// These used to escape as whatever the framework happened to throw where the body was read:
/// <see cref="System.Text.Json.JsonException"/> out of <c>Deserialize</c>, <see cref="KeyNotFoundException"/> out of
/// <c>GetProperty("results")</c>, <see cref="InvalidOperationException"/> out of <c>EnumerateArray</c> on something
/// that is not an array. All three reached <c>EnrichRun</c>'s catch-all, which prints a stack trace: the owner of a
/// run that had already spent its requests was given the line number of a <c>Deserialize</c> call instead of being
/// told that TMDB's response had changed.
/// </para>
/// <para>
/// A type of its own and NOT <see cref="InvalidDataException"/>, which is sealed and so cannot be derived from, and
/// which <c>EnrichRun</c> answers in the Series and Publishing phases with "fix the title on the Shows tab" - no
/// title can fix this. It is also not <see cref="HttpRequestException"/>: nothing about the request failed, and the
/// advice for a credential or a rate limit is not the advice for a schema change.
/// </para>
/// </remarks>
public sealed class TmdbShapeException(string message, Exception? inner = null) : Exception(message, inner);
