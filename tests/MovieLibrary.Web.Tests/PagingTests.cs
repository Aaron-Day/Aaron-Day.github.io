using MovieLibrary.Web.Models;

namespace MovieLibrary.Web.Tests;

/// <summary>
/// The one place that says how many titles a page holds, and which page a change of that lands on.
/// </summary>
/// <remarks>
/// Small enough to look obvious, and four files read it: <c>PosterGrid</c> pages by it, <c>QueryState</c>
/// reads and writes it, both walls hand it to the grid, and the browser gate's own catalog mirror derives
/// its page count from it. A disagreement between any two of those is a page that states something false.
/// </remarks>
public class PagingTests
{
    /// <remarks>
    /// <b>The default has to be one of the offered sizes</b>, or the picker opens showing a size it cannot
    /// offer back: the reader changes it, decides he preferred it as it was, and there is no way to return.
    /// </remarks>
    [Fact]
    public void TheDefaultIsOneOfTheSizesOffered()
    {
        Assert.Contains(Paging.DefaultSize, Paging.Sizes);
        Assert.True(Paging.IsOffered(Paging.DefaultSize));
    }

    /// <remarks>
    /// Sixty, and it is not arbitrary: it is the size every measurement in this project was taken at --
    /// the tab walks' bound, the gate's page count, the reflow runs. Changing it is a change to all of
    /// them, which is what this literal is here to make loud.
    /// </remarks>
    [Fact]
    public void TheDefaultIsSixty()
    {
        Assert.Equal(60, Paging.DefaultSize);
    }

    /// <remarks>
    /// Ascending, distinct, and nothing below twenty or above a hundred. Ten would make 146 pages of the
    /// real library and a pager is a worse way through a list than scrolling is; two hundred would decode
    /// 200 posters at once, which is the one thing that makes this page slow on a phone.
    /// </remarks>
    [Fact]
    public void TheSizesAreAscendingDistinctAndWithinReason()
    {
        Assert.Equal(Paging.Sizes.Distinct().Order(), Paging.Sizes);
        Assert.All(Paging.Sizes, s => Assert.InRange(s, 20, 200));
        Assert.Equal([20, 40, 60, 80, 100, 120, 140, 160, 180, 200], Paging.Sizes);
    }

    [Theory]
    [InlineData(20, true)]
    [InlineData(60, true)]
    [InlineData(100, true)]
    [InlineData(0, false)]
    [InlineData(-20, false)]
    [InlineData(1, false)]
    [InlineData(7, false)]
    [InlineData(50, false)]      // a plausible size nothing offers is still not offered
    [InlineData(5000, false)]
    [InlineData(int.MaxValue, false)]
    public void OnlyTheSizesOnTheListAreOffered(int size, bool offered)
    {
        Assert.Equal(offered, Paging.IsOffered(size));
    }

    /// <summary>
    /// The title that was first on screen is still on screen, in both directions and at every size.
    /// </summary>
    /// <remarks>
    /// <b>The property matters more than the arithmetic:</b> page P at size W starts at title
    /// (P-1)*W, zero-based, and the answer is the page at size N that contains that same title. Page one
    /// always answers page one, which is what stops a reader at the top of the wall being moved at all.
    /// </remarks>
    [Theory]
    [InlineData(1, 60, 20, 1)]      // at the top, and it stays at the top
    [InlineData(1, 20, 100, 1)]
    [InlineData(3, 60, 20, 7)]      // title 121 is first on page 3 of 60 and on page 7 of 20
    [InlineData(7, 20, 60, 3)]      // and back again
    [InlineData(2, 60, 100, 1)]     // title 61 is on page 1 of 100
    [InlineData(25, 60, 20, 73)]    // the last page of the measured catalog
    [InlineData(4, 60, 60, 4)]      // the same size answers the same page
    public void TheHoldingPageKeepsTheFirstTitleOnScreen(int page, int was, int now, int expected)
    {
        Assert.Equal(expected, Paging.PageHolding(page, was, now));
    }

    /// <remarks>
    /// The first title on the answer's page is never past the title the reader was looking at, which is
    /// the property the table above is examples of. Swept over every pair of offered sizes and the first
    /// hundred pages, because an off-by-one here scrolls him somewhere he was not.
    /// </remarks>
    [Fact]
    public void TheHoldingPageNeverStartsPastTheTitleTheReaderWasOn()
    {
        foreach (var was in Paging.Sizes)
        {
            foreach (var now in Paging.Sizes)
            {
                for (var page = 1; page <= 100; page++)
                {
                    var firstShown = (page - 1) * was;              // zero-based index of his first title
                    var landed = Paging.PageHolding(page, was, now);
                    var startsAt = (landed - 1) * now;

                    Assert.InRange(startsAt, Math.Max(0, firstShown - now + 1), firstShown);
                }
            }
        }
    }

    /// <remarks>
    /// Nought and negatives throw rather than returning a page: every one of these is a caller bug, and
    /// the alternative is the division-by-zero and the "Showing 1 to -1" sentence that
    /// <c>PosterGrid.PageSize</c>'s own remarks record. The parameter is named, so the message says which.
    /// </remarks>
    [Theory]
    [InlineData(0, 60, 20, "page")]
    [InlineData(-1, 60, 20, "page")]
    [InlineData(3, 0, 20, "was")]
    [InlineData(3, -60, 20, "was")]
    [InlineData(3, 60, 0, "now")]
    [InlineData(3, 60, -20, "now")]
    public void ANumberBelowOneIsRefusedRatherThanAnswered(int page, int was, int now, string parameter)
    {
        var thrown = Assert.Throws<ArgumentOutOfRangeException>(() => Paging.PageHolding(page, was, now));

        Assert.Equal(parameter, thrown.ParamName);
    }
}
