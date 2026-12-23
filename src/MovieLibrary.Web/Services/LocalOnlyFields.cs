namespace MovieLibrary.Web.Services;

/// <summary>
/// Whether this build draws the fields the owner asked to see only when he runs the app himself: the film
/// page's "Category in the library", "Collection" and "Match" rows, the panel's "Match confidence" filter,
/// and the confidence badge on a tile and on a series page. They are his cataloguing fields and match
/// quality, not diagnostics of a fault.
/// </summary>
/// <remarks>
/// <para>
/// <b>Decided on 2026-12-22: a Debug build shows them and a Release build, which is what is deployed, does
/// not.</b> <c>Program.cs</c> is the one place that says which this build is.
/// </para>
/// <para>
/// <b>A registered value and not a preprocessor directive in the markup.</b> Only one branch of a directive
/// compiles, so the other could not be rendered by any test. A test registers whichever value it is about.
/// </para>
/// <para>
/// <b>Hidden means not rendered</b>, never hidden by an attribute or a style: an <c>aria-hidden</c> subtree
/// holding focusable radios fails SC 4.1.2. The data is still in the published JSON; this is about what
/// the pages draw and, through <see cref="QueryState.Read"/>, about which filter an address can ask for.
/// </para>
/// </remarks>
/// <param name="Shown">True where the fields are drawn.</param>
public sealed record LocalOnlyFields(bool Shown);
