using MovieLibrary.Core.Tmdb;

namespace MovieLibrary.Web.Editor.Tmdb;

/// <summary>What <see cref="TokenHolder.Accept"/> made of a paste. An enum, so no value can ride out in a message.</summary>
internal enum TokenVerdict { Accepted, Empty, NotABearerToken }

/// <summary>
/// The TMDB token, held in this tab's memory and nowhere else. Never written to a file, a cookie,
/// localStorage, sessionStorage or IndexedDB; closing the tab forgets it. Registered scoped, so it outlives
/// the row form, which is destroyed whenever the worklist closes the open row.
/// </summary>
/// <remarks>
/// <b>A v3 API key is refused, not supported.</b> <see cref="TmdbAuth.Detect"/> throws only on empty and then
/// returns <see cref="TmdbAuthMode.QueryKey"/> for everything that does not start "eyJ" -- a typo included --
/// and that mode exists so the pipeline can put the secret in the URL as <c>api_key=</c>. This editor sends an
/// Authorization header or it does not send, so the only accepted mode is <see cref="TmdbAuthMode.BearerToken"/>.
/// <para>The value is never put in an id, an aria attribute, a log line or an exception message. The empty
/// case is answered before Detect sees it, because Detect's own exception message names the environment
/// variable and would be the wrong thing to show someone pasting into a field.</para>
/// </remarks>
internal sealed class TokenHolder
{
    private string token = string.Empty;

    /// <summary>Whether a token is held. Never exposes the value.</summary>
    public bool Held => token.Length > 0;

    /// <summary>The header value, for <see cref="EditorTmdbClient"/> alone.</summary>
    internal string Bearer => token;

    public TokenVerdict Accept(string raw)
    {
        var cleaned = Clean(raw);

        if (cleaned.Length == 0) return TokenVerdict.Empty;
        if (TmdbAuth.Detect(cleaned) != TmdbAuthMode.BearerToken) return TokenVerdict.NotABearerToken;

        token = cleaned;
        return TokenVerdict.Accepted;
    }

    public void Forget() => token = string.Empty;

    /// <summary>
    /// The shapes a paste arrives in: surrounding space, the "Bearer " prefix copied with it from a curl
    /// example, and the quotes copied with it from a .env line. Stripped rather than refused, because a
    /// refusal the owner cannot see the cause of is worse than accepting what he plainly meant.
    /// </summary>
    private static string Clean(string raw)
    {
        var text = (raw ?? string.Empty).Trim();

        if (text.StartsWith("Bearer ", StringComparison.OrdinalIgnoreCase))
            text = text["Bearer ".Length..].Trim();

        if (text.Length >= 2 && (text[0] == '"' || text[0] == '\'') && text[^1] == text[0])
            text = text[1..^1].Trim();

        return text;
    }
}
