using Microsoft.AspNetCore.Components;
using MovieLibrary.Web.Pages;
using MovieLibrary.Web.Services;

namespace MovieLibrary.Web.A11y.Harness;

/// <summary>
/// The addresses a visitor can land on, read from the app rather than typed here.
/// </summary>
/// <remarks>
/// <para>
/// Reflection over <c>RouteAttribute</c> yields nine templates today - <c>/</c>, <c>/lists</c>,
/// <c>/movies</c>, <c>/movies/{Key}</c>, <c>/not-found</c>, <c>/tv</c>, <c>/tv/{Slug}</c>,
/// <c>/tv/{Slug}/{Code}</c> and <c>/tv/{Slug}/unknown/{Row}</c>, all nine real reachable URLs - and
/// <see cref="UnmatchedUrl"/> adds the router's own not-found path, which reaches the not-found page by
/// a different render path. Ten addresses over seven page types. Adding a page extends every route scan in
/// this project with no edit here, as long as any route parameter it carries is one <see cref="Filled"/>
/// knows how to fill.
/// </para>
/// <para>
/// <b>This is not <c>MovieLibrary.Web.Tests.AppUnderTest</c> and cannot be.</b> That helper is internal to the
/// bUnit test assembly, which this project does not reference and should not: it carries bUnit, Jint and a
/// renderer that has no business in a browser gate. The duplication is one LINQ query, and both copies read
/// the same attribute off the same assembly, so a new page cannot be picked up by one and missed by the other.
/// </para>
/// </remarks>
internal static class Site
{
    /// <summary>An address no <c>RouteAttribute</c> matches, so the router renders its not-found page.</summary>
    public const string UnmatchedUrl = "/zzz";

    /// <summary>Every route template in the web assembly, in a stable order.</summary>
    public static IReadOnlyList<string> RouteTemplates() =>
        typeof(Movies).Assembly.GetTypes()
            .SelectMany(t => t.GetCustomAttributes(typeof(RouteAttribute), false).Cast<RouteAttribute>())
            .Select(r => r.Template)
            .Distinct()
            .OrderBy(t => t, StringComparer.Ordinal)
            .ToList();

    /// <summary>
    /// Every address worth scanning: one per route template, with any route parameter filled in, plus the
    /// unmatched URL.
    /// </summary>
    /// <remarks>
    /// <b>This used to DROP every parameterized template</b> (<c>.Where(t =&gt; !t.Contains('{'))</c>), which
    /// was right while there were none and became a silent hole the day <c>/movies/{Key}</c> shipped: the film
    /// page would have been absent from every scan in this project, and no test here would have gone red to
    /// say so. A dropped address cannot be noticed; a wrong one can, so the parameter is filled instead and
    /// <c>RouteScanTests.TheScanHasRealAddressesToScan</c> fails on any template this cannot fill.
    /// </remarks>
    public static IReadOnlyList<string> Addresses() =>
        RouteTemplates()
            .Select(Filled)
            .Append(UnmatchedUrl)
            .ToList();

    /// <summary>
    /// Fills a route parameter with a value the page can actually answer. A key and a slug the gate's own
    /// catalog carries, not typed ones: <c>/movies/1</c> reaches the film page's "no such film" state and
    /// <c>/tv/1</c> the series page's, which are states worth scanning somewhere (DomStateTests scans them)
    /// but not the ones an arrival scan should land on. The slug's record is one of the three
    /// <see cref="Catalog.PublishedShows"/> publishes, and it is the furnished one.
    /// </summary>
    /// <remarks>
    /// <b>THE LIST IS HAND-MAINTAINED AND A PARAMETER LEFT OUT OF IT DOES NOT FAIL HERE.</b> An unfilled
    /// "{Code}" would simply travel into the address as a literal, which the page answers with its
    /// not-found state -- a green scan of a page that was never meant to be scanned in that state.
    /// <c>RouteScanTests.TheScanHasRealAddressesToScan</c> is the guard: it asserts no address still holds
    /// a brace, so a route template with a parameter this cannot fill fails there by name.
    /// <para>
    /// The episode page's two parameters are its two routes: <c>{Code}</c> addresses a placed episode by
    /// its slot and <c>{Row}</c> addresses an unplaced row by a slug of its own name, and both values come
    /// from the gate's own records rather than being typed, so neither can quietly stop resolving.
    /// </para>
    /// </remarks>
    private static string Filled(string template) =>
        template.Replace("{Key}", Catalog.FirstKey, StringComparison.Ordinal)
                .Replace("{Slug}", Catalog.FirstSlug, StringComparison.Ordinal)
                .Replace("{Code}", Catalog.FirstCode, StringComparison.Ordinal)
                .Replace("{Row}", Catalog.FirstRow, StringComparison.Ordinal)
                .Replace("{Handle}", Catalog.FirstGameHandle, StringComparison.Ordinal);

    /// <summary>
    /// The series page's own address, for a scan that wants THAT page rather than every address. Through
    /// <see cref="Filled"/> and not spelled again, so the gate cannot end up scanning one series here and a
    /// different one in the arrival scan.
    /// </summary>
    public static string ShowUrl => Filled("/tv/{Slug}");

    /// <summary>
    /// The film page's own address, for a test that wants THAT page. Through <see cref="Filled"/> and not
    /// spelled again, for the reason <see cref="ShowUrl"/> gives and because two files had typed it out
    /// separately: a gate that scanned one film here and a different one there would agree with itself only
    /// by accident.
    /// </summary>
    public static string FilmUrl => Filled("/movies/{Key}");

    /// <summary>
    /// One episode's own address, for a test that wants THAT page. Through <see cref="Filled"/> for the
    /// reason <see cref="ShowUrl"/> gives. <c>DomStateTests</c> uses it for the episode page's failure arm.
    /// The page's other route, an unplaced row's, is <see cref="UnplacedEpisodeUrl"/>.
    /// </summary>
    public static string EpisodeUrl => Filled("/tv/{Slug}/{Code}");

    /// <summary>
    /// The unplaced route's address for the row the arrival scan lands on, for a test that wants THAT page
    /// by name. Through <see cref="Filled"/> for <see cref="ShowUrl"/>'s reason.
    /// </summary>
    public static string UnplacedEpisodeUrl => Filled("/tv/{Slug}/unknown/{Row}");

    /// <summary>
    /// One game's own address, for a test that wants THAT page. Through <see cref="Filled"/> for
    /// <see cref="ShowUrl"/>'s reason, and its handle is a literal for the reason
    /// <see cref="Catalog.FirstGameHandle"/> gives.
    /// </summary>
    public static string GameUrl => Filled("/games/{Handle}");

    /// <summary>
    /// The furnished episode's address: the one episode carrying a still and an overview.
    /// </summary>
    /// <remarks>
    /// NOT through <see cref="Filled"/>, which fills <c>{Code}</c> with <c>Catalog.FirstCode</c> by design --
    /// the arrival scan's episode is the bare one on purpose. See <c>Catalog.FurnishedCode</c>.
    /// </remarks>
    public static string FurnishedEpisodeUrl => $"/tv/{Catalog.FirstSlug}/{Catalog.FurnishedCode}";

    /// <summary>
    /// The address of the two unplaced rows that share one: the page that renders the shared-address
    /// sentence. Not through <see cref="Filled"/>, whose <c>{Row}</c> is the FIRST row on purpose.
    /// </summary>
    public static string SharedRowUrl => $"/tv/{Catalog.FirstSlug}/unknown/{Catalog.SharedRow}";

    /// <summary>
    /// An address in a series that EXISTS, naming a slot it does not have: the not-found state that offers
    /// the way back. Season 9 is past the four the furnished series has, and the scan that uses this
    /// asserts the not-found sentence, so a fixture that grew a ninth season fails there by name.
    /// </summary>
    public static string NoSuchEpisodeUrl => $"/tv/{Catalog.FirstSlug}/{EpisodeCode.Format(9, 9)}";

    public static IEnumerable<object[]> AddressData() => Addresses().Select(a => new object[] { a });
}
