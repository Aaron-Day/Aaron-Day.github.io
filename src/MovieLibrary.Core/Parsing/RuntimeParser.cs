using System.Globalization;

namespace MovieLibrary.Core.Parsing;

public static class RuntimeParser
{
    /// <summary>
    /// Film runtimes are honest h:mm:ss. The Movies tab is uniformly three-part,
    /// so a two-part film runtime signals corrupt data and is rejected.
    /// </summary>
    public static int FilmMinutes(string raw)
    {
        var (a, b, c) = Split(raw, allowMinutesSeconds: false);
        return Minutes(a * 3600 + b * 60 + c, raw);
    }

    /// <summary>
    /// <see cref="FilmMinutes"/> without the exception, for the callers that treat an unreadable runtime as a
    /// fact about the row rather than as an error. Keeps the try/catch in one place instead of once per caller.
    /// </summary>
    public static bool TryFilmMinutes(string raw, out int minutes)
    {
        try
        {
            minutes = FilmMinutes(raw);
            return true;
        }
        catch (FormatException)
        {
            minutes = 0;
            return false;
        }
    }

    /// <summary>
    /// Episode runtimes arrive as h:mm:ss too, but Google Sheets coerced the
    /// original mm:ss into a duration, so "45:37" became "45:37:00" — 45 hours.
    /// Any value claiming ten or more hours is really minutes and seconds.
    /// The seconds field is irrelevant to the test: real rows carry "44:50:59".
    /// A plain two-part "mm:ss" (e.g. "23:04") is also accepted: Sheets left about
    /// 5% of rows as text instead of coercing them.
    /// </summary>
    /// <remarks>
    /// Known limitation: a value of one to nine hours is ambiguous and is
    /// deliberately NOT resolved by a heuristic. "1:06:19" is a genuine 66-minute
    /// episode, but "6:10:00" is a coerced 6m10s extra, and the two cannot be told
    /// apart from the text alone. A seconds-equals-zero rule was evaluated against
    /// the real export and rejected: it would repair about 810 extras but corrupt
    /// about 425 real episodes. This is safe because the sheet runtime is never
    /// used for episode matching (episodes are matched by season/episode number or
    /// by name, and the stored runtime comes from TMDB); the sheet value only
    /// reaches fixture generation. Do not add a rule here without re-auditing.
    /// </remarks>
    public static int EpisodeMinutes(string raw)
    {
        var (a, b, c) = Split(raw, allowMinutesSeconds: true);
        return a >= 10 ? Minutes(a * 60, raw) : Minutes(a * 3600 + b * 60 + c, raw);
    }

    private static (long h, long m, long s) Split(string raw, bool allowMinutesSeconds)
    {
        var parts = (raw ?? string.Empty).Split(':');

        // Two parts is a plain mm:ss the sheet never coerced (e.g. "23:04").
        // Only the SECONDS field is bounded in the two-part form. The first field is minutes and a
        // 90-minute episode written "90:00" is legible, not corrupt.
        if (allowMinutesSeconds && parts.Length == 2)
        {
            var (m, s) = (Num(parts[0], raw), Num(parts[1], raw));
            if (s > 59) throw Corrupt(raw, "seconds", s);

            return (0, m, s);
        }

        // THE MINUTES AND SECONDS FIELDS ARE CHECKED, and "1:99:00" is the reason. It parsed as 159
        // minutes, because nothing said a minutes field cannot be 99: the arithmetic is total seconds,
        // and 99 minutes of them is perfectly good arithmetic over a value that is not a time. A row
        // like that is corrupt, and quietly turning it into a plausible runtime puts a wrong number in
        // the catalog AND in the film's identity key, where it decides which TMDB record the row matches.
        if (parts.Length == 3)
        {
            var (h, m, s) = (Num(parts[0], raw), Num(parts[1], raw), Num(parts[2], raw));

            // The HOURS field is deliberately not bounded here. EpisodeMinutes reads a three-part value
            // whose hours are really minutes ("45:37:00" is 45m37s, coerced by Sheets), so an hours
            // field of 45 is ordinary; what cannot be ordinary is a minutes or seconds field of 60 or
            // more. Minutes() catches an hours field large enough to matter.
            if (m > 59) throw Corrupt(raw, "minutes", m);
            if (s > 59) throw Corrupt(raw, "seconds", s);

            return (h, m, s);
        }

        // A two-part value is legible mm:ss, not gibberish. For a FILM that is corrupt data rather
        // than an unreadable string, and saying so points at the row instead of at this parser.
        if (parts.Length == 2)
            throw new FormatException(
                $"Movie runtimes must be h:mm:ss; got the two-part '{raw}'. A movie row carrying a " +
                "mm:ss runtime is corrupt - check that row on the Movies tab.");

        throw new FormatException($"Unparseable runtime: '{raw}'");
    }

    /// <summary>
    /// Whole minutes from a total in seconds, REJECTING what will not survive the cast to int.
    /// </summary>
    /// <remarks>
    /// Without this, an hours field of ten digits wraps: the arithmetic is done in <see cref="long"/> and
    /// the cast is not checked, so "9999999999:00:00" came out as a plausible-looking minute count with
    /// no sign that anything had happened -- and for a film that number goes into the identity key. The
    /// bound is int.MaxValue and NOT a runtime a film could have: the longest title in this library is
    /// 1,353 minutes, a boxed set is longer still, and a parser is the wrong place to decide how long a
    /// film is allowed to be. What it can say is that the value is not a number of minutes at all.
    /// </remarks>
    private static int Minutes(long totalSeconds, string? raw)
    {
        var minutes = totalSeconds / 60;

        return minutes <= int.MaxValue
            ? (int)minutes
            : throw new FormatException(
                $"Unreadable runtime '{raw}': it works out at {minutes} minutes, which is not a runtime.");
    }

    private static FormatException Corrupt(string? raw, string field, long value) =>
        new($"Unreadable runtime '{raw}': the {field} field is {value}, and a {field} field cannot be 60 "
            + "or more. Check that row on the sheet.");

    /// <summary>
    /// One field, as a non-negative whole number no larger than <see cref="int.MaxValue"/>.
    /// </summary>
    /// <remarks>
    /// The ceiling is what keeps the arithmetic above honest: hours are multiplied by 3,600, and a field
    /// of nineteen digits parses into a long and then OVERFLOWS that multiplication silently, which can
    /// land back inside int range as a small or negative number. Bounding each field first means the
    /// product cannot leave long, so the only check left is the one Minutes makes.
    /// </remarks>
    private static long Num(string part, string? raw)
        => long.TryParse(part, NumberStyles.None, CultureInfo.InvariantCulture, out var v) && v <= int.MaxValue
            ? v
            : throw new FormatException($"Unparseable runtime: '{raw}'");
}
