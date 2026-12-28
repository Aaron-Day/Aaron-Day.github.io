namespace MovieLibrary.Web.Editor.Components;

/// <summary>
/// Which records the worklist offers. The default is the ones that need a decision, not all 1,475.
/// </summary>
/// <remarks>
/// The count is the published film catalogue's, because that is what this list is over: the editor reads
/// <c>movies.json</c> through the shell's own <c>CatalogService</c>, so <see cref="WorklistBand.All"/> is
/// every film the site holds and nothing besides. It read 1,488 until a count of
/// <c>src/MovieLibrary.Web/wwwroot/data/movies.json</c> made it 1,475, which is the figure
/// <c>TileView.ForFilm</c>'s own paragraph records measuring. Nothing asserts it and it moves with the sheet.
/// </remarks>
public enum WorklistBand
{
    /// <summary>The unmatched and the uncertain records together: the ones the editor exists for.</summary>
    NeedAttention,

    Unmatched,

    Uncertain,

    /// <summary>Only the records whose store entry says hidden: the next build leaves these out.</summary>
    Hidden,

    /// <summary>Every record, so any of the library is reachable and not only the worklist.</summary>
    All,
}

/// <summary>How the list is ordered.</summary>
public enum WorklistSort
{
    /// <summary>Unmatched first, then the lowest-scoring matches: the worst stay permanently on top.</summary>
    WorstFirst,

    Title,
}

/// <summary>The worklist's filter, handed to the page so it can know what the visitor is looking at.</summary>
public sealed record WorklistFilter(string Query, WorklistBand Band, WorklistSort Sort)
{
    public static WorklistFilter Default { get; } = new(string.Empty, WorklistBand.NeedAttention, WorklistSort.WorstFirst);
}
