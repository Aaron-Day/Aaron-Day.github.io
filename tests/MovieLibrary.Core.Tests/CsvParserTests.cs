using MovieLibrary.Core.Text;

namespace MovieLibrary.Core.Tests;

public class CsvParserTests
{
    [Fact]
    public void ParsesQuotedFieldContainingCommas()
    {
        var rows = CsvParser.Parse("\"Season 1, Episode 1: Truth Be Told\",\"1:06:19\",\"Alias\"\n");
        Assert.Single(rows);
        Assert.Equal("Season 1, Episode 1: Truth Be Told", rows[0][0]);
        Assert.Equal("Alias", rows[0][2]);
    }

    [Fact]
    public void ParsesDoubledQuotesAsLiteralQuote()
        => Assert.Equal("He said \"hi\"", CsvParser.Parse("\"He said \"\"hi\"\"\"\n")[0][0]);

    [Fact]
    public void ParsesEmbeddedNewlineInsideQuotes()
    {
        var rows = CsvParser.Parse("\"line one\nline two\",\"x\"\n");
        Assert.Single(rows);
        Assert.Equal("line one\nline two", rows[0][0]);
    }

    [Fact]
    public void PreservesEmptyTrailingField()
        => Assert.Equal(["a", "b", ""], CsvParser.Parse("\"a\",\"b\",\"\"\n")[0]);

    [Fact]
    public void HandlesCrLfAndIgnoresTrailingBlankLine()
    {
        var rows = CsvParser.Parse("\"a\"\r\n\"b\"\r\n");
        Assert.Equal(2, rows.Count);
        Assert.Equal("a", rows[0][0]);   // no stray carriage return
        Assert.Equal("b", rows[1][0]);
    }

    [Fact]
    public void QuotedEmptySingleFieldIsARowWithOrWithoutATrailingNewline()
    {
        Assert.Single(CsvParser.Parse("\"\"\n"));
        Assert.Single(CsvParser.Parse("\"\""));
    }

    [Fact]
    public void ParsesUnquotedFields()
    {
        // The `default` arm had no coverage at all: Google quotes every field today,
        // but a mutation dropping characters here survived the entire suite.
        var rows = CsvParser.Parse("a,b\n");
        Assert.Single(rows);
        Assert.Equal(["a", "b"], rows[0]);
    }

    [Fact]
    public void SkipsBlankLinesBetweenRows()
        => Assert.Equal(2, CsvParser.Parse("a,b\n\nc,d\n").Count);

    [Fact]
    public void ParsesAFinalRowWithNoTrailingNewline()
    {
        Assert.Equal(["a", "b"], CsvParser.Parse("a,b")[0]);
        Assert.Equal(["a", ""], CsvParser.Parse("a,")[0]);
    }

    [Fact]
    public void PreservesCrLfInsideAQuotedField()
        => Assert.Equal("line one\r\nline two",
                        CsvParser.Parse("\"line one\r\nline two\",\"x\"\n")[0][0]);

    [Fact]
    public void RefusesANullInputByContractAndNotByDereference()
        => Assert.Throws<ArgumentNullException>(() => CsvParser.Parse(null!));

    /// <summary>
    /// A QUOTE THAT IS NEVER CLOSED IS REJECTED. It used to be read as a last field: everything from the
    /// opening quote to the end of the file became one value, newlines and all, so the parser returned a
    /// handful of rows from a 1,600-row export and nothing downstream could tell that from a small sheet.
    /// </summary>
    [Fact]
    public void AnUnclosedQuoteIsRejectedRatherThanSwallowingTheRestOfTheFile()
    {
        var text = "a,b\nc,\"runaway,d\ne,f\n";

        var thrown = Assert.Throws<FormatException>(() => CsvParser.Parse(text));

        // The line is in the message, because the alternative is bisecting the export by hand. The quote
        // opens on line 2 and the scan reads to the end of the file, so the count has to be the position
        // of the opening quote, not of the end.
        Assert.Contains("never closed", thrown.Message, StringComparison.Ordinal);
        Assert.Contains("line 2", thrown.Message, StringComparison.Ordinal);
    }

    /// <summary>
    /// A character after the CLOSING quote is rejected too. `\"abc\"def` silently became abcdef: the
    /// closing quote drops the scan back to the top level, where the rest appends to the same field.
    /// </summary>
    [Theory]
    [InlineData("a,\"abc\"def", "'d' follows")]
    [InlineData("a,\"abc\" ", "' ' follows")]
    public void ACharacterAfterTheClosingQuoteIsRejected(string text, string says)
    {
        var thrown = Assert.Throws<FormatException>(() => CsvParser.Parse(text));

        Assert.Contains(says, thrown.Message, StringComparison.Ordinal);
        Assert.Contains("line 1, field 2", thrown.Message, StringComparison.Ordinal);
    }

    /// <summary>
    /// And everything a well-formed export does is still accepted. This is the half that matters: a
    /// stricter parser that rejected a real sheet would stop every build.
    /// </summary>
    [Fact]
    public void TheShapesARealExportUsesAreStillAccepted()
    {
        var text = "title,note\n"
                   + "\"Lock, Stock and Two Smoking Barrels\",a comma inside quotes\n"
                   + "\"He said \"\"hello\"\"\",a doubled quote is one quote\n"
                   + "\"two\nlines\",a newline inside quotes\n"
                   + ",\"\"\n"
                   + "last,row";

        var rows = CsvParser.Parse(text);

        Assert.Equal(6, rows.Count);
        Assert.Equal("Lock, Stock and Two Smoking Barrels", rows[1][0]);
        Assert.Equal("He said \"hello\"", rows[2][0]);
        Assert.Equal("two\nlines", rows[3][0]);
        Assert.Equal(["", ""], rows[4]);
        Assert.Equal(["last", "row"], rows[5]);
    }
}
