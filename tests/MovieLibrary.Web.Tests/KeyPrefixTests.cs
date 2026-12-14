using MovieLibrary.Web.Editor.Store;

namespace MovieLibrary.Web.Tests;

public sealed class KeyPrefixTests
{
    [Fact]
    public void DistinctKeysKeepTheEightCharacterPrefix()
    {
        Assert.Equal(8, KeyPrefix.LengthFor([new string('a', 40), new string('b', 40)]));
    }

    [Fact]
    public void ALongerSharedStartLengthensUntilEveryKeyIsUniqueAndNoFurther()
    {
        var keys = new[] { "0f2a9c8b" + new string('1', 32), "0f2a9c8b1" + new string('2', 31), new string('c', 40) };

        var length = KeyPrefix.LengthFor(keys);

        Assert.Equal(10, length);
        Assert.Equal(keys.Length, keys.Select(k => KeyPrefix.Of(k, length)).Distinct().Count());
        Assert.NotEqual(keys.Length, keys.Select(k => KeyPrefix.Of(k, length - 1)).Distinct().Count());
    }

    [Fact]
    public void AKeyRepeatedInTheStoreIsOneKeyAndDoesNotLengthenAnything()
    {
        Assert.Equal(8, KeyPrefix.LengthFor([new string('a', 40), new string('a', 40)]));
    }
}
