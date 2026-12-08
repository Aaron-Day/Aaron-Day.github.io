using Microsoft.Playwright;
using MovieLibrary.Web.A11y.Harness;

namespace MovieLibrary.Web.A11y;

/// <summary>
/// The rating tooltip's reserved strip, measured in a browser whose reader has raised the minimum font
/// size. <b>SC 1.4.13 Content on Hover or Focus, Level AA.</b>
/// </summary>
/// <remarks>
/// <para>
/// <b>What this exists to catch, and it was a live defect.</b> The tip is absolutely positioned above the
/// rating row and <c>RatingChoice.razor.css</c> claims SC 1.4.13's exemption -- the tip owes no dismiss
/// mechanism because it obscures nothing, painting into a strip reserved for it. That reserve was
/// <c>margin-top: 1.6rem</c>, a LENGTH. A minimum-font-size setting raises the size text is rendered at
/// without moving any font-relative length, so the tip grew to 30px against a 25.6px reserve and painted
/// over the poster: about 4.4px at a 20px minimum, 6.4px with a text-spacing override on top. The
/// exemption was conditional on two settings the component cannot see, and nothing in either suite could
/// fail, because every stylesheet assertion reads declarations and this defect is in the arithmetic
/// between two of them.
/// </para>
/// <para>
/// <b>The property is asserted, not the arithmetic.</b> The invariant is that the tip's top edge does not
/// pass the fieldset's -- which is engine-independent and survives any root size, any clamp value and any
/// line-height override, where a pinned pixel figure would have to be re-derived for each. The reserve's
/// height against the tip's is asserted too, as the diagnostic that says WHY when the property fails.
/// Blink is the only engine this gate can drive; Gecko's and WebKit's minimum-size settings are believed
/// to work the same way and that is exactly why the assertion is the property.
/// </para>
/// <para>
/// <b>No hovering.</b> The tip is hidden with <c>visibility: hidden</c>, which keeps its layout box, so
/// <c>getBoundingClientRect</c> reads the real geometry at rest. Driving a hover first would add a
/// pointer move and a timing window to a measurement that does not need either.
/// </para>
/// </remarks>
[Collection(BrowserCollection.Name)]
public class RatingReserveTests(BrowserGate gate)
{
    /// <summary>Every number this rule needs, in one evaluate so they describe one layout.</summary>
    private const string Geometry = """
        () => {
          const fieldset = document.querySelector('fieldset.rating');
          const reserve = document.querySelector('.rating-reserve');
          const tip = document.querySelector('.rating-tip');
          const row = document.querySelector('.rating-options');
          if (!fieldset || !reserve || !tip || !row) return null;
          const r = e => e.getBoundingClientRect();
          return {
            tipFontSize: getComputedStyle(tip).fontSize,
            tipVisibility: getComputedStyle(tip).visibility,
            tipHeight: r(tip).height,
            reserveHeight: r(reserve).height,
            tipTopFromFieldset: r(tip).top - r(fieldset).top,
            rowTopFromFieldset: r(row).top - r(fieldset).top,
          };
        }
        """;

    /// <summary>
    /// Settable properties and a parameterless constructor, which is not a style choice: Playwright's
    /// deserializer builds the instance and assigns members, so a positional record fails the evaluate
    /// with "No parameterless constructor defined". Every field is asserted non-default somewhere below,
    /// so a name that stopped binding cannot read as a clean pass.
    /// </summary>
    private sealed class Shape
    {
        public string TipFontSize { get; set; } = "";

        public string TipVisibility { get; set; } = "";

        public double TipHeight { get; set; }

        public double ReserveHeight { get; set; }

        public double TipTopFromFieldset { get; set; }

        public double RowTopFromFieldset { get; set; }
    }

    private async Task<Shape> MeasureAsync(bool clampedFont)
    {
        await using var session = await gate.OpenAsync(clampedFont: clampedFont);

        await session.GotoAsync(Site.FilmUrl);
        await session.SubjectAsync();

        var shape = await session.Page.EvaluateAsync<Shape?>(Geometry);

        Assert.True(shape is not null,
            "The record page rendered no fieldset.rating, no .rating-reserve, no .rating-tip or no "
            + ".rating-options, so there was no geometry to measure. One of those selectors has moved and "
            + "this rule is now reading nothing.");

        return shape!;
    }

    /// <summary>
    /// The clamp is in force, and the ordinary page is not clamped. Both halves, because the first without
    /// the second would pass on a flag Blink had stopped honouring.
    /// </summary>
    [BrowserFact]
    public async Task TheMinimumFontSizeBrowserReallyClampsAndTheOrdinaryOneDoesNot()
    {
        var clamped = await MeasureAsync(clampedFont: true);
        var plain = await MeasureAsync(clampedFont: false);

        Assert.Equal(BrowserGate.MinimumFontSize + "px", clamped.TipFontSize);

        Assert.NotEqual(BrowserGate.MinimumFontSize + "px", plain.TipFontSize);
        Assert.True(
            double.Parse(plain.TipFontSize.Replace("px", ""), System.Globalization.CultureInfo.InvariantCulture)
                < BrowserGate.MinimumFontSize,
            "The unclamped page renders the tip at " + plain.TipFontSize + ", which is already at or above "
            + "the clamp this gate emulates. Every clamp assertion in this class then measures nothing: "
            + "raise BrowserGate.MinimumFontSize above the app's own text size.");
    }

    /// <summary>
    /// <b>The invariant: the tip never rises out of the fieldset, at any text size.</b> Above the fieldset
    /// is the poster, which is the content SC 1.4.13's exemption is about.
    /// </summary>
    [BrowserTheory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task TheTipStaysInsideTheReserveWhateverTheReaderSetsTheMinimumFontSizeTo(bool clampedFont)
    {
        var shape = await MeasureAsync(clampedFont);

        // The box is measurable at rest only because the tip is hidden by visibility. A tip hidden with
        // display or clip-path would report a zero or absent rect and every assertion below would pass
        // over nothing -- so the mechanism is asserted, not assumed.
        Assert.Equal("hidden", shape.TipVisibility);
        Assert.True(shape.TipHeight > 0, "The hidden tip reports no height, so it has no layout box.");

        Assert.True(shape.TipTopFromFieldset >= 0,
            "The rating tip's top edge is " + shape.TipTopFromFieldset.ToString("0.00") + "px from the "
            + "fieldset's, so it paints " + (-shape.TipTopFromFieldset).ToString("0.00") + "px ABOVE the "
            + "fieldset and over the poster. SC 1.4.13 Content on Hover or Focus (Level AA) then owes a "
            + "dismiss mechanism this component has not got. Reserve " + shape.ReserveHeight.ToString("0.00")
            + "px against a tip of " + shape.TipHeight.ToString("0.00") + "px"
            + (clampedFont ? " at a " + BrowserGate.MinimumFontSize + "px minimum font size." : "."));

        // WHY, when the line above fails: the reserve is an element whose height is a line box carrying no
        // font-size of its own, so it is clamped by the same number the tip is. If this fails and the
        // property above holds, the strip has stopped tracking the tip and the daylight is being spent.
        Assert.True(shape.ReserveHeight >= shape.TipHeight,
            "The reserved strip is " + shape.ReserveHeight.ToString("0.00") + "px and the tip is "
            + shape.TipHeight.ToString("0.00") + "px, so the strip no longer covers it. The two are meant "
            + "to be the same line box: check that .rating-reserve declares no font-size of its own and "
            + "shares --tip-line with .rating-tip.");
    }

    /// <summary>
    /// And the reserve is what holds the row down -- not a margin somewhere, and not the legend. If this
    /// goes to zero the two assertions above still pass, with the tip inside a fieldset that starts at the
    /// row: the poster would be obscured and the geometry would look clean.
    /// </summary>
    [BrowserFact]
    public async Task TheReserveIsWhatPushesTheRowDown()
    {
        var shape = await MeasureAsync(clampedFont: false);

        Assert.True(shape.RowTopFromFieldset >= shape.ReserveHeight,
            "The rating row starts " + shape.RowTopFromFieldset.ToString("0.00") + "px into the fieldset "
            + "and the reserve is " + shape.ReserveHeight.ToString("0.00") + "px, so the reserve is not "
            + "what is holding the row clear. A reserve out of flow -- absolutely positioned, or inside "
            + ".rating-options as a flex item -- measures its own height and pushes nothing.");

        Assert.True(shape.TipTopFromFieldset > 0,
            "The tip's top is level with the fieldset's. There is no daylight left between the tip and the "
            + "poster above it, so any rounding or any larger line-height puts it over.");
    }
}
