using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace MovieLibrary.Core.Text;

public static class TitleNormalizer
{
    // Words that mark a cut or a re-release rather than a different film. Shared by both peels below,
    // which read them differently on purpose: a parenthetical needs ONE of these to count as an edition,
    // a bare suffix after a colon needs ALL of its words to be one of these or a filler. A parenthetical
    // is already set apart by its brackets, so "(Director's Cut)" is unambiguous; "Star Wars: A New Hope"
    // shows what the looser rule would do to a real subtitle.
    private static readonly HashSet<string> EditionWords = new(StringComparer.OrdinalIgnoreCase)
        { "unrated", "uncut", "uncensored", "edition", "version", "cut", "remastered",
          "extended", "ultimate", "theatrical", "director", "special", "anniversary",
          "alternate", "ending" };

    /// <summary>Words that carry no meaning of their own inside an edition phrase, so they never block one.</summary>
    private static readonly HashSet<string> PhraseFiller = new(StringComparer.OrdinalIgnoreCase)
        { "the", "a", "an", "and", "of", "in", "s" };

    /// <summary>
    /// A trailing <c>(...)</c> or <c>[...]</c>. Apple's export uses both, sometimes together:
    /// <c>Friday the 13th (Uncut Version) [1980]</c>. Reading only the round pair left the whole of that
    /// title in the search query and in the identity key, which is why the film never resolved.
    /// </summary>
    private static readonly Regex TrailingBracket = new(
        @"\s*(?:\((?<inner>[^()]*)\)|\[(?<inner>[^\[\]]*)\])\s*$", RegexOptions.Compiled);

    /// <summary>
    /// The folded, cleaned and year-stripped forms of a sheet title. A year is recognized ONLY inside a
    /// trailing bracket: a bare trailing year is part of the title and stays in both forms.
    /// </summary>
    /// <remarks>
    /// <b>Do not turn a bare trailing year into a YearHint without reading this.</b> Six cached keys end in a
    /// bare year today: two series, where <c>IdentityKey.SeriesKeyValue</c> folds the year back in on purpose,
    /// and four films where it is incidental -- "blade runner 2049", "wonder woman 1984", "wes craven presents
    /// dracula 2000" and "1917". <c>ForFilm</c> hashes <c>Value</c>, so stripping the year moves all four film
    /// keys, and the cost is not the re-spent request. It is three silent wrongs:
    /// <list type="bullet">
    /// <item><b>"1917" folds to NOTHING.</b> Its moved key misses the cache, and the blank-<c>Cleaned</c> arm
    /// in <c>MoviePipeline</c> sits after that cache lookup, so no search happens at all: the film publishes
    /// permanently unmatched, with no poster and no metadata, and spends no request to say so.</item>
    /// <item><b>The other three re-search under a TRUNCATED title</b>, and two land on a different film:
    /// "blade runner" is id 78, which this library already owns twice, and "wonder woman" is id 297762. A
    /// re-query that returns the wrong id at high confidence is a wrong catalog entry, not a missing one --
    /// the failure nobody checks for.</item>
    /// <item><b>An empty Value brings the identity-key collision one row closer.</b> It still needs a second
    /// empty-Value row at the same runtime and directors, so what guards that collision becomes thin rather
    /// than absent.</item>
    /// </list>
    /// <para>The year rules, the lone-surrogate throw in <c>Fold</c> and that collision are therefore ONE
    /// question and have to be decided together, never one at a time.</para>
    /// <para>
    /// <b>DECIDED 2026-11-30: a bare trailing year stays.</b> The question put was whether keeping it had
    /// cost anything, and the published catalog answers no -- every one of the four films is matched, at
    /// the confidence an ordinary title gets: "1917" to 530915, "Blade Runner 2049" to 335984, "Wonder
    /// Woman 1984" to 464052, each at 0.85, and "Wes Craven Presents: Dracula 2000" to 10577 at 0.70,
    /// which is low for the subtitle and not for the year. Both series keys hold at 1.00. Nothing here is
    /// being tolerated: the rule is doing its job, and the three failures listed above are what changing it
    /// would buy. Reopen it only with new evidence of a title this rule gets wrong.
    /// </para>
    /// </remarks>
    public static NormalizedTitle Normalize(string raw)
    {
        var text = raw?.Trim() ?? string.Empty;
        int? year = null;

        // Peel right-to-left; a title may carry several markers, in either form and either order
        // ("Friday the 13th (Uncut Version) [1980]", "Scary Movie 5: Unrated Version"). A meaningful
        // parenthetical stops the bracket peel but not the suffix peel, so one does not hide the other.
        while (TryPeelBracket(ref text, ref year) || TryPeelEditionSuffix(ref text)) { }

        return new NormalizedTitle(Fold(text), text, year);
    }

    public static string NormalizeDirectors(string raw)
        => string.Join(' ', NameTokens(raw).OrderBy(t => t, StringComparer.Ordinal));

    public static IReadOnlySet<string> NameTokens(string raw)
        => NameParts(raw).ToHashSet(StringComparer.Ordinal);

    /// <summary>
    /// The folded words of a name, in the order they were written, so a caller can tell a surname from a
    /// given name. <see cref="NameTokens"/> is this with the order thrown away.
    /// </summary>
    public static IReadOnlyList<string> NameParts(string raw)
        => [.. Fold(raw).Split(' ', StringSplitOptions.RemoveEmptyEntries).Where(t => t != "and")];

    private static bool TryPeelBracket(ref string text, ref int? year)
    {
        var m = TrailingBracket.Match(text);
        if (!m.Success) return false;

        var inner = m.Groups["inner"].Value.Trim();

        // AN EMPTY BRACKET CARRIES NOTHING, so it is peeled rather than kept. Fold already drops "()" --
        // every non-alphanumeric becomes a space and the runs collapse -- so Value and every identity key
        // built from it are identical either way, and only Cleaned changes: "Foo ()" cleans to "Foo"
        // instead of "Foo ()", which is what reaches TMDB as the search text. No title in the library has
        // one (checked, 1,610 titles), so this moves nothing today and stops "()" being searched for
        // tomorrow.
        if (inner.Length == 0)
        {
            text = text[..m.Index];
            return true;
        }

        if (YearIn(inner) is { } y) year ??= y;
        else if (!IsEdition(inner)) return false;   // a real subtitle, e.g. "Pi (Sequel)" - keep it

        text = text[..m.Index];
        return true;
    }

    /// <summary>
    /// A trailing <c>: Unrated Version</c> or <c>: Extended Director's Cut</c>, which Apple writes without
    /// brackets as often as with them. Every word of the suffix must be an edition word or filler, and at
    /// least one an edition word, so <c>Captain America: The First Avenger</c> keeps its subtitle.
    /// </summary>
    private static bool TryPeelEditionSuffix(ref string text)
    {
        var colon = text.LastIndexOf(':');
        if (colon <= 0) return false;

        var tokens = Fold(text[(colon + 1)..]).Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (tokens.Length == 0
            || !tokens.Any(EditionWords.Contains)
            || !tokens.All(t => EditionWords.Contains(t) || PhraseFiller.Contains(t)))
            return false;

        text = text[..colon].TrimEnd();
        return true;
    }

    private static int? YearIn(string inner)
        => inner.Length == 4
           && int.TryParse(inner, NumberStyles.None, CultureInfo.InvariantCulture, out var y)
           && y is >= 1870 and <= 2200
            ? y : null;

    private static bool IsEdition(string inner) =>
        Fold(inner).Split(' ', StringSplitOptions.RemoveEmptyEntries).Any(EditionWords.Contains);

    private static string Fold(string input)
    {
        var decomposed = Paired(input).Normalize(NormalizationForm.FormD);
        var sb = new StringBuilder(decomposed.Length);

        foreach (var ch in decomposed)
        {
            if (CharUnicodeInfo.GetUnicodeCategory(ch) == UnicodeCategory.NonSpacingMark) continue;
            if (ch == '&') { sb.Append(" and "); continue; }
            sb.Append(char.IsLetterOrDigit(ch) ? char.ToLowerInvariant(ch) : ' ');
        }

        return Regex.Replace(sb.ToString(), @"\s+", " ").Trim();
    }

    /// <summary>
    /// The input with any UNPAIRED surrogate dropped, because <see cref="string.Normalize(NormalizationForm)"/>
    /// throws <see cref="ArgumentException"/> on one and <see cref="Fold"/> is on the path of every title,
    /// every director and every cache key.
    /// </summary>
    /// <remarks>
    /// The throw would take down a whole enrich run over one malformed cell, with an exception naming
    /// neither the title nor the column -- and a run that dies has already spent its requests. A lone
    /// surrogate cannot survive a UTF-8 round trip, so a sheet export will not contain one and no title in
    /// the library does (checked, 1,610 titles); what can produce one is a hand edit, a truncated paste or
    /// a test. DROPPED AND NOT REPLACED with U+FFFD: a replacement character is not a letter or a digit, so
    /// <see cref="Fold"/> would turn it into a space and split the word around it, and dropping keeps the
    /// two halves together. For any string with no unpaired surrogate this returns the input unchanged,
    /// which is what keeps every existing key where it is.
    /// </remarks>
    private static string Paired(string? input)
    {
        if (input is null) return string.Empty;

        // The scan steps OVER a valid pair. Testing each char on its own would see the low half of a legal
        // pair and call it lone, which is right about nothing and would rebuild every string holding an
        // emoji.
        var lone = false;
        for (var i = 0; i < input.Length; i++)
        {
            if (!char.IsSurrogate(input[i])) continue;

            if (char.IsHighSurrogate(input[i]) && i + 1 < input.Length && char.IsLowSurrogate(input[i + 1]))
            {
                i++;
                continue;
            }

            lone = true;
            break;
        }

        if (!lone) return input;

        var sb = new StringBuilder(input.Length);
        for (var i = 0; i < input.Length; i++)
        {
            var ch = input[i];
            if (char.IsHighSurrogate(ch) && i + 1 < input.Length && char.IsLowSurrogate(input[i + 1]))
            {
                sb.Append(ch).Append(input[i + 1]);
                i++;
            }
            else if (!char.IsSurrogate(ch)) sb.Append(ch);
        }

        return sb.ToString();
    }
}
