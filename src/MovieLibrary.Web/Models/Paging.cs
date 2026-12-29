namespace MovieLibrary.Web.Models;

/// <summary>
/// How many titles a wall puts on one page, and which sizes the reader is offered.
/// </summary>
/// <remarks>
/// <b>ONE place for the number, because four files need it and a second copy is one edit from
/// disagreeing.</b> <c>PosterGrid</c> pages by it, <c>QueryState</c> reads and writes it, both walls hand
/// it to the grid, and the browser gate's own catalog mirror derives its page count from it.
/// <para>
/// <b>Why the reader is offered a choice at all.</b> Sixty posters is a long page on a phone and a short
/// one on a desktop, and the owner reads this library on both. A size is not a filter -- it changes
/// nothing about WHICH titles match -- so it is not in <see cref="FilterState"/>; it travels in the
/// address beside the page number, which is the other thing about where in the result the reader is.
/// </para>
/// <para>
/// <b>The sizes run from twenty to two hundred, all of them multiples of twenty.</b> Ten would make 148
/// pages of the real library, and a pager is a worse way to move through a list than scrolling is. Two
/// hundred used to be refused here, and the reason given was that it would be 200 posters decoded at once.
/// THAT REASON WAS WRONG: PosterTile carries loading="lazy" and decoding="async" with an explicit width
/// and height, so a poster outside the viewport is never fetched, let alone decoded, and the images a page
/// really costs are the ones the reader scrolls to -- the same at any size. What the largest size costs is
/// tab stops and render instead. At TabWalk.ControlsPerTile = 2 a page of 200 is 400 stops for a keyboard
/// reader to cross, and Blazor renders and re-diffs every tile on the page at each filter keystroke. Both
/// are bounded, which is why 200 is offered and no size above it is: the whole catalogue on one page would
/// be 2,948 stops.
/// Sixty stays the default because it is what every measurement in this project was taken at -- the tab
/// walks' bound, the gate's page count, the reflow runs.
/// </para>
/// </remarks>
public static class Paging
{
    /// <summary>What a wall shows when the address asks for nothing.</summary>
    public const int DefaultSize = 60;

    /// <summary>The sizes the picker offers, smallest first. The default is one of them.</summary>
    public static IReadOnlyList<int> Sizes { get; } = [20, 40, 60, 80, 100, 120, 140, 160, 180, 200];

    /// <summary>
    /// Whether a number is a size the picker offers. A size that is not on the list cannot be chosen
    /// back, so an address asking for one is treated as asking for nothing.
    /// </summary>
    public static bool IsOffered(int size) => Sizes.Contains(size);

    /// <summary>
    /// The page that still holds the title the reader can see, after the size changes under them.
    /// </summary>
    /// <remarks>
    /// <b>Not page one.</b> Changing the size is a change of how much is on screen, not of where in the
    /// result the reader is, and sending them back to the top of a 2,000-title wall because they wanted
    /// bigger pages would be a worse answer than the one they asked for. The title that was first on
    /// screen stays on screen, which is the smallest promise that means anything here.
    /// </remarks>
    /// <param name="page">The one-based page the reader is on now.</param>
    /// <param name="was">The size that page was measured in.</param>
    /// <param name="now">The size being chosen.</param>
    public static int PageHolding(int page, int was, int now)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(page, 1);
        ArgumentOutOfRangeException.ThrowIfLessThan(was, 1);
        ArgumentOutOfRangeException.ThrowIfLessThan(now, 1);

        var firstShown = (page - 1) * was;      // zero-based index of the first title on that page
        return firstShown / now + 1;
    }
}
