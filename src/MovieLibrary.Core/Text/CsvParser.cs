using System.Text;

namespace MovieLibrary.Core.Text;

public static class CsvParser
{
    public static IReadOnlyList<string[]> Parse(string text)
    {
        ArgumentNullException.ThrowIfNull(text);

        var rows = new List<string[]>();
        var row = new List<string>();
        var field = new StringBuilder();
        var inQuotes = false;
        var fieldStarted = false;

        // WHERE WE ARE, for the message alone. A parser that rejects a file has to say which line, or the
        // reader is left bisecting a 1,600-row export by hand.
        var line = 1;

        // A quoted field has ENDED and the next character must be a delimiter. Without this, `"abc"def`
        // quietly becomes abcdef: the closing quote drops the parser back to the top level and the rest
        // appends to the same field.
        var closed = false;

        // WHERE THE OPEN QUOTE IS, which is not where the scan stops. An unclosed quote swallows every
        // newline after it, so `line` has already run to the end of the file by the time the flush below
        // notices -- and the end of the file is the one place the reader does not need to be told about.
        var quoteLine = 0;

        // The ONE definition of "this row holds something". A row of a single empty field is the
        // blank line between records and is dropped; a single field that is empty because it was
        // written as "" is real data and is kept, which is what fieldStarted records. This
        // predicate used to be spelled out at both flush sites, and that duplication is what let
        // the two disagree about a started-but-empty final field. Both sites call this now.
        bool RowHasContent() => row.Count > 1 || row[0].Length > 0 || fieldStarted;

        for (var i = 0; i < text.Length; i++)
        {
            var ch = text[i];

            if (inQuotes)
            {
                if (ch == '"')
                {
                    if (i + 1 < text.Length && text[i + 1] == '"') { field.Append('"'); i++; }
                    else { inQuotes = false; closed = true; }
                }
                else { if (ch == '\n') line++; field.Append(ch); }
                continue;
            }

            switch (ch)
            {
                case '"':
                    if (closed) throw Malformed(line, row.Count + 1, ch);
                    inQuotes = true; fieldStarted = true; quoteLine = line; break;
                case ',':
                    row.Add(field.ToString()); field.Clear(); fieldStarted = false; closed = false; break;
                case '\r': break;
                case '\n':
                    row.Add(field.ToString()); field.Clear();
                    if (RowHasContent()) rows.Add([.. row]);
                    row.Clear(); fieldStarted = false; closed = false; line++;
                    break;
                default:
                    if (closed) throw Malformed(line, row.Count + 1, ch);
                    field.Append(ch); fieldStarted = true; break;
            }
        }

        // AN UNCLOSED QUOTE IS NOT A LAST FIELD. Everything from the opening quote to the end of the
        // file has been swallowed into one value, newlines and all, so what comes back is one enormous
        // field and a row count short by however many rows were eaten. Nothing downstream can tell that
        // from a small sheet.
        if (inQuotes)
            throw new FormatException(
                $"Malformed CSV: the quoted field open at line {quoteLine} is never closed. Everything after "
                + "it has been read as part of that one value. Check the quotes on that row.");

        if (field.Length > 0 || row.Count > 0 || fieldStarted)
        {
            row.Add(field.ToString());
            if (RowHasContent()) rows.Add([.. row]);
        }

        return rows;
    }

    private static FormatException Malformed(int line, int field, char found) =>
        new($"Malformed CSV at line {line}, field {field}: '{found}' follows the closing quote. A field "
            + "that starts with a quote ends with one, and a quote inside it is written twice.");
}
