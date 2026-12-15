using Microsoft.AspNetCore.Components;
using Microsoft.JSInterop;

namespace MovieLibrary.Web.Editor.Services;

/// <summary>
/// Where the editor puts focus, and the one place that swallows a focus move's failure. The editor's
/// counterpart of <c>MovieLibrary.Web.Services.PageFocus</c>.
/// </summary>
/// <remarks>
/// A SECOND IMPLEMENTATION BECAUSE THE FIRST CANNOT BE REACHED, and not because sharing was not considered.
/// This project references Core only, and <c>MovieLibrary.Web</c> references this project in Debug, so a
/// reference from here to the web project would be circular. Moving <c>PageFocus</c> into Core would put
/// <c>Microsoft.JSInterop</c> and <c>Microsoft.AspNetCore.Components</c> into every visitor's payload, which
/// <c>SourceContractTests.TheCoreProjectCarriesNoReferencesOfItsOwn</c> forbids. So there are two, and the
/// member names and shapes match on purpose: two copies that must agree are easier to keep in step when they
/// read the same.
/// <para>
/// What keeps them in step is a test and not a convention: <see cref="Keepers"/> is compared by value with
/// <c>PageFocus.Keepers</c> in <c>SourceContractTests</c>. A failure there means a reader would be handed focus
/// on one route and refused it on the next, with nothing on screen saying which page was the odd one.
/// </para>
/// <para>
/// <see cref="InvalidOperationException"/> is in the filter of <see cref="Move"/> for a DIFFERENT reason from
/// the other three. A <see cref="JSException"/>, a <see cref="TaskCanceledException"/> and an
/// <see cref="ObjectDisposedException"/> come back FROM the browser. This one is thrown BEFORE interop ever
/// happens, synchronously and in C#, by <c>ElementReference.FocusAsync</c> on a default reference -- one whose
/// <c>@ref</c> never bound because the element was not rendered.
/// </para>
/// </remarks>
internal static class EditorFocus
{
    /// <summary>The selectors a page is allowed to move focus away from, in the order the helper tries them.</summary>
    public static readonly string[] Keepers = ["#main-content", "#app h1"];

    /// <summary>
    /// Moves focus to <paramref name="element"/> unless the user has moved focus themselves, and says
    /// whether it happened.
    /// </summary>
    /// <remarks>
    /// The guard cannot be written in C#: there is no way to read <c>document.activeElement</c> from Blazor,
    /// and <c>ElementReference.FocusAsync()</c> focuses unconditionally. index.html defines the helper.
    /// </remarks>
    public static Task<bool> IfUnmoved(IJSRuntime js, ElementReference element)
    {
        ArgumentNullException.ThrowIfNull(js);

        return Move(() => js.InvokeAsync<bool>("movieLibrary.focusIfUnmoved", element, Keepers).AsTask());
    }

    /// <summary>
    /// Moves focus to <paramref name="element"/> unless the user has moved focus somewhere that is neither a
    /// keeper nor one of <paramref name="alsoKeep"/>, and says whether it happened.
    /// </summary>
    /// <remarks>
    /// For a report that answers a control the user just pressed. After pressing Search, focus is ON the Search
    /// button, so <see cref="IfUnmoved"/> refuses and the result is never announced; <see cref="Outright"/>
    /// would instead yank focus back from someone who tabbed away during a queued wait. This is the middle: the
    /// press itself does not count as having moved away, anything else still does.
    /// <para><b>Pass a class, never a generated id.</b> The helper runs <c>active.matches(selector)</c>, which
    /// throws on a malformed selector; editor ids are built from a row's key, and <see cref="Move"/> would
    /// swallow the resulting JSException as a refused move. A class has neither hazard.</para>
    /// <para><see cref="Keepers"/> is NOT modified. It is compared by value with <c>PageFocus.Keepers</c> in
    /// <c>SourceContractTests</c>, so this builds a new array for the call and leaves the field alone.</para>
    /// </remarks>
    public static Task<bool> IfUnmovedFrom(IJSRuntime js, ElementReference element, params string[] alsoKeep)
    {
        ArgumentNullException.ThrowIfNull(js);

        string[] keepers = [.. Keepers, .. alsoKeep ?? []];

        return Move(() => js.InvokeAsync<bool>("movieLibrary.focusIfUnmoved", element, keepers).AsTask());
    }

    /// <summary>Moves focus to <paramref name="element"/> whatever holds it now, and says whether it happened.</summary>
    public static Task<bool> Outright(ElementReference element)
        => Move(async () => { await element.FocusAsync(); return true; });

    /// <summary>Runs one focus move and says whether it happened, swallowing the ways it can fail.</summary>
    /// <remarks>
    /// Every focus move in the editor goes through here. An escape from one would reveal the host page's
    /// error bar, which carries an assertive role of its own: two assertive sources for one event, which this
    /// project forbids outright. A caller's <c>if (disposed) return;</c> narrows the window for the disposal
    /// race but does not close it, which is why <see cref="ObjectDisposedException"/> is in the list rather
    /// than being prevented. Every caller can in principle hold a default reference, which is why
    /// <see cref="InvalidOperationException"/> is widened here rather than each caller guarding its target.
    /// </remarks>
    private static async Task<bool> Move(Func<Task<bool>> move)
    {
        try
        {
            return await move();
        }
        catch (Exception ex) when (ex is JSException or TaskCanceledException or ObjectDisposedException
                                  or InvalidOperationException)
        {
            return false;
        }
    }
}
