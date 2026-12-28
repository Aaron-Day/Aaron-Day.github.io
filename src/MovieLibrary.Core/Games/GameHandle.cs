namespace MovieLibrary.Core.Games;

/// <summary>
/// What a game's handle may be made of, and the words for it. The one copy of that rule.
/// </summary>
/// <remarks>
/// <b>IT WAS TWO COPIES AND THEY DISAGREED.</b> The editor refused anything but lower-case letters, digits
/// and hyphens; the import tool's own guard accepted <c>char.IsAsciiLetterOrDigit</c>, upper case included.
/// So "Azul" was a handle one writer would publish and the other would refuse to let the owner type, and a
/// handle is a file-name stem on a case-insensitive filesystem -- <c>Azul.webp</c> and <c>azul.webp</c> are
/// one file on the machine this editor runs on, so two records differing only in case would silently share
/// one box picture while reading as two distinct addresses. The editor's rule is the stricter one and the one
/// all 308 published handles already match, so it is the rule, and it lives here because Core is what both
/// writers reference.
/// <para>
/// <b>MEASURED, NOT CHOSEN.</b> Every handle in the published collection matches this exactly. The handle is
/// the slug a game's own page is addressed by AND the stem of its two image file names, so a space, a slash
/// or a capital in one would break an address and a file path at once.
/// </para>
/// <para>
/// <b>Emptiness is here and the reason for refusing it is not.</b> A caller that can say something better
/// about an empty box than about a malformed one -- the editor says "The handle is empty" and names an
/// example -- asks about emptiness first and reaches <see cref="IsWellFormed"/> with a value in hand. The
/// length check stays all the same, so a caller that does not care gets one answer for both.
/// </para>
/// </remarks>
public static class GameHandle
{
    /// <summary>The characters a handle may hold, in the words both writers use when they refuse one.</summary>
    public const string Shape = "lower-case letters, digits and hyphens";

    /// <summary>Whether <paramref name="handle"/> is a handle at all: non-empty and <see cref="Shape"/> only.</summary>
    public static bool IsWellFormed(string? handle) =>
        handle is { Length: > 0 }
        && handle.All(c => char.IsAsciiLetterLower(c) || char.IsAsciiDigit(c) || c == '-');
}
