namespace MovieLibrary.Web.Editor.Store;

/// <summary>
/// How an identity key is SHOWN, never what it is. A key is 40 lowercase hex characters (measured: it is
/// <c>Convert.ToHexStringLower</c> of a SHA-1), which a screen reader speaks in full; a prefix that is unique
/// among the keys of one store is enough to find the entry by searching the file. The key's value and its hash
/// input are a frozen contract and are not touched here. Reusable for any sentence that names keys.
/// </summary>
public static class KeyPrefix
{
    /// <summary>The length tried first.</summary>
    public const int Minimum = 8;

    /// <summary>
    /// The shortest length, starting at <see cref="Minimum"/>, at which every DISTINCT key in
    /// <paramref name="keys"/> has a distinct prefix. Worked out from the keys given, so it is a property of
    /// the code and not of probability. Repeats of one key are one key; a length never exceeds the longest key.
    /// </summary>
    public static int LengthFor(IEnumerable<string> keys)
    {
        var distinct = keys.Distinct(StringComparer.Ordinal).ToList();
        var longest = distinct.Count == 0 ? Minimum : distinct.Max(k => k.Length);
        for (var length = Minimum; length < longest; length++)
        {
            if (distinct.Select(k => Of(k, length)).Distinct(StringComparer.Ordinal).Count() == distinct.Count)
                return length;
        }
        return Math.Max(longest, Minimum);
    }

    /// <summary>The first <paramref name="length"/> characters, or the whole key when it is shorter.</summary>
    public static string Of(string key, int length) => key.Length <= length ? key : key[..length];
}
