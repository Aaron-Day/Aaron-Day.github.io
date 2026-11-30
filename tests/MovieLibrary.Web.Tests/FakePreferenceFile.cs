using MovieLibrary.Web.Services;

namespace MovieLibrary.Web.Tests;

/// <summary>
/// The export's handoff to the browser, in memory, with the one failure a real browser has.
/// </summary>
/// <remarks>
/// <b>The seam exists so that the page can be tested at all.</b> Saving a file is a Blob, an object URL
/// and a synthetic click on an anchor -- none of which bUnit has and none of which a test could read back
/// -- so the page asks <see cref="IPreferenceFile"/> and this records what it was asked for. What the
/// tests then pin is the two things the page decides: the NAME the file gets and the BYTES that go in it.
/// <para>
/// <see cref="Refuse"/> is a browser that blocked the download, which the real implementation reports as
/// false rather than as a throw: it is the one outcome of an export the owner has to be told about,
/// because a download that never starts says nothing by itself.
/// </para>
/// </remarks>
internal sealed class FakePreferenceFile : IPreferenceFile
{
    private readonly List<(string Name, string Json)> saved = [];

    /// <summary>When true, every save fails the way a browser that blocked the download does.</summary>
    public bool Refuse { get; set; }

    /// <summary>Every file the page asked for, in the order it asked.</summary>
    public IReadOnlyList<(string Name, string Json)> Saved => saved;

    public Task<bool> SaveAsync(string name, string json)
    {
        if (Refuse) return Task.FromResult(false);

        saved.Add((name, json));
        return Task.FromResult(true);
    }
}
