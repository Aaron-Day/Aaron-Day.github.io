using MovieLibrary.Web.Services;

namespace MovieLibrary.Web.Tests;

/// <summary>
/// The owner's saved state, in memory, with the two failures the real browser has.
/// </summary>
/// <remarks>
/// <b>It counts writes, and that is not decoration.</b> The store's rule is that a query answers from memory
/// and the write is what is awaited, so "did this edit reach storage at all" and "did it reach it once" are
/// exactly the assertions that separate a working store from one that keeps everything in RAM and loses it
/// on reload. <see cref="Refuse"/> is the storage that is full or blocked, which is the case the owner has
/// to be TOLD about rather than the one that can be swallowed.
/// </remarks>
internal sealed class FakePreferenceStorage : IPreferenceStorage
{
    public FakePreferenceStorage(string? initial = null) => Json = initial;

    /// <summary>What is "in the browser". Set it directly to stand in for a document written by another build.</summary>
    public string? Json { get; set; }

    public int Reads { get; private set; }

    public int Writes { get; private set; }

    /// <summary>When true, every write fails the way a full or blocked localStorage does.</summary>
    public bool Refuse { get; set; }

    /// <summary>
    /// When set, a write that has passed the refusal check waits on it before it lands: the window in which
    /// a second press can arrive while the first is still in flight.
    /// </summary>
    public TaskCompletionSource? Gate { get; set; }

    private int? refuseFrom;

    /// <summary>
    /// Lets the NEXT write through and refuses every one after it: a make-and-add is two writes, and the
    /// second failing while the first held is a state the single flag cannot reach.
    /// </summary>
    public void RefuseAfterNextWrite() => refuseFrom = Writes + 1;

    /// <summary>When true, ReadNow answers; false is the renderer that cannot read synchronously.</summary>
    public bool InProcess { get; set; }

    public string? ReadNow()
    {
        if (!InProcess) return null;

        Reads++;
        return Json;
    }

    public Task<string?> ReadAsync()
    {
        Reads++;
        return Task.FromResult(Json);
    }

    public async Task WriteAsync(string json)
    {
        Writes++;

        if (Refuse || (refuseFrom is { } from && Writes > from)) throw new PreferenceStorageException(new InvalidOperationException("the stub was asked to refuse"));

        if (Gate is { } gate) await gate.Task;

        Json = json;
    }
}
