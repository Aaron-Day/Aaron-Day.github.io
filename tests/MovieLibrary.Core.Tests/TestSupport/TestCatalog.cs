using MovieLibrary.Core.Models;
using MovieLibrary.Enrich.Emit;

namespace MovieLibrary.Core.Tests;

/// <summary>
/// A full-size synthetic catalog (1,457 films, about one in 80 of them unmatched) for assertions about the SHAPE of a
/// catalog rather than any one record. It is the fixture generator's output, built once per call, so a test
/// that needs a catalog asks here instead of inlining its own generation.
/// </summary>
internal static class TestCatalog
{
    public static IReadOnlyList<MovieRecord> Movies()
        => FixtureGenerator.Build(FixtureGeneratorCatalogTests.Library(), []).Item1;
}
