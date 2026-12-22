#if DEBUG
using System.Net;
using MovieLibrary.Web.Services;
using EditorCatalogState = MovieLibrary.Web.Editor.Store.CatalogState;

namespace MovieLibrary.Web.Tests;

/// <summary>
/// The adapter between the web app's catalogue service and the editor's own interface. Its one job is the
/// mapping, so what is pinned here is the direction of it: a fetch that failed must reach the editor as
/// Failed, because Ready with an empty list would show the owner an empty worklist where the truth is that
/// the library could not be loaded.
/// </summary>
public sealed class EditorCatalogSourceTests : IDisposable
{
    private readonly List<StubCatalog> stubs = new();

    private StubCatalog Stub()
    {
        var stub = new StubCatalog();
        stubs.Add(stub);
        return stub;
    }

    /// <summary>A path the test never scripted would reach the adapter as an ordinary Failed; see StubCatalog.</summary>
    public void Dispose()
    {
        foreach (var stub in stubs)
            Assert.True(stub.Unscripted.Count == 0,
                "This test asked the stub for " + string.Join(", ", stub.Unscripted) + ", which it never scripted.");

        GC.SuppressFinalize(this);
    }

    private const string TwoShows =
        """
        [{"i":1973,"t":"A Series","slug":"a-series","firstYear":2001,"ag":"Drama",
          "seasonCount":2,"ownedEpisodes":11,"totalEpisodes":24,"mc":1},
         {"i":1400,"t":"Another Series","slug":"another-series","firstYear":1989,"ag":"Comedy",
          "seasonCount":1,"ownedEpisodes":6,"totalEpisodes":6,"mc":0.9}]
        """;

    private const string OneSeries =
        """
        {"i":1973,"t":"A Series","slug":"a-series","firstYear":2001,"ag":"Drama","ownedEpisodes":11,
         "totalEpisodes":24,"mc":1,
         "seasons":[{"n":1,"owned":5,"total":12,"eps":[{"e":1,"t":"Pilot","o":true}]}]}
        """;

    private EditorCatalogSource Source(StubCatalog stub) => new(stub.Service());

    [Fact]
    public async Task AReadyIndexComesBackReadyWithItsShows()
    {
        var stub = Stub().Serves(StubCatalog.Shows, StubCatalog.Json(TwoShows));

        var (state, shows) = await Source(stub).ShowsAsync();

        Assert.Equal(EditorCatalogState.Ready, state);
        Assert.Equal(["a-series", "another-series"], shows.Select(s => s.Slug));
    }

    [Fact]
    public async Task AFailedIndexComesBackFailedWithAnEmptyListAndNoException()
    {
        var stub = Stub().Serves(StubCatalog.Shows, StubCatalog.Status(HttpStatusCode.InternalServerError));

        var (state, shows) = await Source(stub).ShowsAsync();

        Assert.Equal(EditorCatalogState.Failed, state);
        Assert.Empty(shows);
    }

    [Fact]
    public async Task OneSeriesComesBackReadyWithItsEpisodes()
    {
        var stub = Stub()
            .Serves(StubCatalog.Shows, StubCatalog.Json(TwoShows))
            .Serves(StubCatalog.Series("a-series"), StubCatalog.Json(OneSeries));

        var (state, show) = await Source(stub).ShowAsync("a-series");

        Assert.Equal(EditorCatalogState.Ready, state);
        Assert.Equal("Pilot", show!.Seasons[0].Eps[0].T);
    }

    [Fact]
    public async Task ASeriesWhoseFileCannotBeFetchedComesBackFailedAndNotMissing()
    {
        var stub = Stub()
            .Serves(StubCatalog.Shows, StubCatalog.Json(TwoShows))
            .Serves(StubCatalog.Series("a-series"), StubCatalog.Status(HttpStatusCode.NotFound));

        var (state, show) = await Source(stub).ShowAsync("a-series");

        Assert.Equal(EditorCatalogState.Failed, state);
        Assert.Null(show);
    }

    [Fact]
    public async Task ASeriesWhenTheIndexFailedComesBackFailed()
    {
        var stub = Stub().Serves(StubCatalog.Shows, StubCatalog.Status(HttpStatusCode.InternalServerError));

        var (state, show) = await Source(stub).ShowAsync("a-series");

        Assert.Equal(EditorCatalogState.Failed, state);
        Assert.Null(show);
    }

    [Fact]
    public async Task ASlugTheIndexDoesNotCarryIsReadyAndNull()
    {
        var stub = Stub().Serves(StubCatalog.Shows, StubCatalog.Json(TwoShows));

        var (state, show) = await Source(stub).ShowAsync("no-such-series");

        Assert.Equal(EditorCatalogState.Ready, state);
        Assert.Null(show);
    }

    [Fact]
    public async Task TwoCallsThroughTheSourceCostOneRequest()
    {
        var stub = Stub().Serves(StubCatalog.Shows, StubCatalog.Json(TwoShows));
        var source = Source(stub);

        await source.ShowsAsync();
        await source.ShowsAsync();

        Assert.Equal(1, stub.RequestsFor(StubCatalog.Shows));
    }
}
#endif
