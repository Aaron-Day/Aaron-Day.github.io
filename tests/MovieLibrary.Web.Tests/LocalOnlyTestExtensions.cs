using Bunit;
using Microsoft.Extensions.DependencyInjection;
using MovieLibrary.Web.Services;

namespace MovieLibrary.Web.Tests;

/// <summary>Which build's fields a test renders: see <see cref="LocalOnlyFields"/>.</summary>
internal static class LocalOnlyTestExtensions
{
    /// <summary>
    /// Registers the value a component injects. The last registration wins, so a test about the deployed site
    /// calls this with false after the helper that registered the default and before its first render.
    /// </summary>
    public static void AddLocalOnlyFields(this BunitContext context, bool shown = true) =>
        context.Services.AddSingleton(new LocalOnlyFields(shown));
}
