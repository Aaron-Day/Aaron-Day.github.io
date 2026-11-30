using Bunit;
using Microsoft.Extensions.DependencyInjection;
using MovieLibrary.Web.Services;

namespace MovieLibrary.Web.Tests;

/// <summary>
/// The owner's saved state, registered the way the app registers it, for a test that renders UI.
/// </summary>
/// <remarks>
/// <b>One instance, reachable from the test.</b> The store is the thing under test in
/// <c>PreferenceStoreTests</c> and a DEPENDENCY here, so what a UI test needs is the storage BEHIND it: to
/// seed a document before the first render, to set <see cref="FakePreferenceStorage.Refuse"/>, and to count
/// writes afterwards. Registering the fake as itself as well as as the interface is what makes those the
/// same object rather than two.
/// <para>
/// Separate from <c>AnnouncerTestExtensions</c>'s registrations only in the file it lives in: that helper
/// calls this one, so every test that renders a page gets a store without asking, and a test that renders a
/// component on its own asks for it here. There is exactly one way to register it either way.
/// </para>
/// </remarks>
internal static class PreferenceTestExtensions
{
    /// <summary>
    /// Registers an empty in-memory store and hands back the storage behind it.
    /// </summary>
    /// <param name="document">
    /// What this browser already holds, as the JSON a previous visit would have written. Null is a first
    /// visit, which is what nearly every test wants.
    /// </param>
    public static FakePreferenceStorage AddPreferences(this BunitContext context, string? document = null)
    {
        ArgumentNullException.ThrowIfNull(context);

        var storage = new FakePreferenceStorage(document);

        // Singletons rather than scoped: bUnit resolves everything from one provider, so the two coincide,
        // and a captured instance is the point -- the test and the store have to see the same storage.
        context.Services.AddSingleton(storage);
        context.Services.AddSingleton<IPreferenceStorage>(storage);
        context.Services.AddScoped<PreferenceStore>();

        // The export's file seam, registered here rather than in each test for the reason the store is: the
        // lists page INJECTS it, so a page rendered without one fails at DI with a message about a service
        // the test was not about. As itself as well as as the interface, so a test can read what the page
        // asked to be saved -- Services.GetRequiredService<FakePreferenceFile>().
        var file = new FakePreferenceFile();
        context.Services.AddSingleton(file);
        context.Services.AddSingleton<IPreferenceFile>(file);

        return storage;
    }
}
