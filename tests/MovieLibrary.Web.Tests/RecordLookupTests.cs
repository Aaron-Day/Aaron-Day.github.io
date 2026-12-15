using System.Net;
using AngleSharp.Dom;
using Bunit;
using Microsoft.Extensions.DependencyInjection;
using MovieLibrary.Core.Matching;
using MovieLibrary.Web.Editor;
using MovieLibrary.Web.Editor.Components;
using MovieLibrary.Web.Editor.Store;
using MovieLibrary.Web.Editor.Tmdb;

namespace MovieLibrary.Web.Tests;

/// <summary>
/// The lookup panel on its own, against a canned network. Every assertion is something a keyboard or a screen
/// reader meets: the token field's opt-outs, the sentences its description resolves to, the radios and the id
/// they write, and where the report goes when a search ends.
/// </summary>
public sealed class RecordLookupTests
{
    private const string K = "550-139";

    private const string Bearer = "eyJhbGciOiJIUzI1NiJ9.eyJhdWQiOiJ0ZXN0In0.c2ln";

    private static readonly MovieLibrary.Core.Models.MovieRecord Movie =
        EditorCatalogTests.Film(550, "Fight Club", 139, 0.5, "David Fincher");

    private static string Id(string rest) => $"row-{K}-{rest}";

    /// <summary>Records every call, so a test can say that Status was never made and Alert was.</summary>
    private sealed class RecordingRegion : IStatusRegion
    {
        public List<string> Statuses { get; } = [];

        public List<string> Alerts { get; } = [];

        public void Status(string text) => Statuses.Add(text);

        public void Alert(string text) => Alerts.Add(text);
    }

    private sealed class Handler(Func<HttpResponseMessage> make, TaskCompletionSource? gate = null) : HttpMessageHandler
    {
        public int Sent { get; private set; }

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            Sent++;
            if (gate is not null) await gate.Task.WaitAsync(ct);
            ct.ThrowIfCancellationRequested();
            return make();
        }
    }

    private static HttpResponseMessage Json(string body) =>
        new(HttpStatusCode.OK) { Content = new StringContent(body) };

    private const string TwoFilms = """
        {"total_results":2,"results":[
          {"id":550,"title":"Fight Club","release_date":"1999-10-15","poster_path":"/a.jpg","original_title":"Fight Club"},
          {"id":807,"title":"Se7en","release_date":"1995-09-22","original_title":"Seven"}]}
        """;

    private sealed class Harness : IAsyncDisposable
    {
        public BunitContext Context { get; } = new();

        public RecordingRegion Region { get; } = new();

        public TokenHolder Tokens { get; } = new();

        public Handler Network { get; }

        private readonly EditorTmdbClient client;

        public RecordDraft Draft { get; } = RecordDraft.For(Movie, null);

        /// <param name="moveHappens">What the focus guard answers, because bUnit's loose mode answers false.</param>
        public Harness(Func<HttpResponseMessage>? answer = null, bool held = false, bool moveHappens = true,
                       TaskCompletionSource? gate = null)
        {
            Context.JSInterop.Mode = JSRuntimeMode.Loose;
            Context.JSInterop.Setup<bool>("movieLibrary.focusIfUnmoved", _ => true).SetResult(moveHappens);

            Network = new Handler(answer ?? (() => Json(TwoFilms)), gate);
            if (held) Tokens.Accept(Bearer);

            Context.Services.AddSingleton<IStatusRegion>(Region);
            Context.Services.AddSingleton(Tokens);
            client = new EditorTmdbClient(Tokens, Network);
            Context.Services.AddSingleton(client);
        }

        public IRenderedComponent<RecordLookup> Render() =>
            Context.Render<RecordLookup>(p => p
                .Add(c => c.Row, new WorklistRow(Movie, new string('a', 40), Confidence.Uncertain, "x", null))
                .Add(c => c.Draft, Draft));

        public async ValueTask DisposeAsync()
        {
            await Context.DisposeAsync();
            client.Dispose();
        }
    }

    private static void Search(IRenderedComponent<RecordLookup> cut) => cut.Find("button.record-lookup-search").Click();

    private static string Result(IRenderedComponent<RecordLookup> cut) =>
        cut.Find("p.record-lookup-result").TextContent;

    private static void PasteAndAccept(IRenderedComponent<RecordLookup> cut, string pasted)
    {
        cut.Find($"[id='{Id("lookup-token")}']").Input(pasted);
        cut.Find("button.record-lookup-accept").Click();
    }

    [Fact]
    public async Task TheTokenFieldIsPlainTextWithEveryVendorOptOutAndNoPasswordWord()
    {
        await using var h = new Harness();
        var cut = h.Render();
        var token = cut.Find($"[id='{Id("lookup-token")}']");

        Assert.Equal("text", token.GetAttribute("type"));
        Assert.Equal("off", token.GetAttribute("autocomplete"));
        Assert.Equal("false", token.GetAttribute("spellcheck"));
        Assert.Equal("off", token.GetAttribute("autocapitalize"));
        Assert.Equal("off", token.GetAttribute("autocorrect"));
        Assert.True(token.HasAttribute("data-1p-ignore"));
        Assert.Equal("true", token.GetAttribute("data-lpignore"));
        Assert.True(token.HasAttribute("data-bwignore"));
        Assert.Equal("other", token.GetAttribute("data-form-type"));

        Assert.Empty(cut.FindAll("input[type=password]"));

        // The words are in no id, name or label anywhere in the panel.
        foreach (var element in cut.FindAll("[id],[name],label"))
        {
            var text = element.Id + " " + element.GetAttribute("name") + " "
                       + (element.LocalName == "label" ? element.TextContent : "");
            Assert.DoesNotContain("pass", text, StringComparison.OrdinalIgnoreCase);
        }

        Assert.Equal("TMDB read access token", cut.Find($"label[for='{Id("lookup-token")}']").TextContent);
    }

    [Fact]
    public async Task TheTokenFieldIsDescribedByTheTwoSentencesInOrder()
    {
        await using var h = new Harness();
        var cut = h.Render();

        var ids = cut.Find($"[id='{Id("lookup-token")}']").GetAttribute("aria-describedby")!.Split(' ');
        var said = ids.Select(i => cut.Find($"[id='{i}']").TextContent.Trim()).ToArray();

        Assert.Equal(
        [
            "The long v4 token that starts eyJ, from your TMDB account's API settings.",
            "Held in this browser tab's memory only. It is never saved to a file, a cookie or browser storage, "
            + "and closing the tab forgets it. It is sent only to TMDB.",
        ], said);
    }

    [Fact]
    public async Task AV3ShapedPasteIsMarkedInvalidAndNamesTheV4Token()
    {
        await using var h = new Harness();
        var cut = h.Render();

        PasteAndAccept(cut, "8f3a2b1c4d5e6f708192a3b4c5d6e7f8");

        var token = cut.Find($"[id='{Id("lookup-token")}']");
        Assert.Equal("true", token.GetAttribute("aria-invalid"));
        Assert.EndsWith(Id("lookup-token-error"), token.GetAttribute("aria-describedby"));
        Assert.StartsWith("That looks like a v3 API key.", cut.Find($"[id='{Id("lookup-token-error")}']").TextContent);
        Assert.False(h.Tokens.Held);
    }

    [Fact]
    public async Task AnEmptyPasteSaysToPasteFirst()
    {
        await using var h = new Harness();
        var cut = h.Render();

        PasteAndAccept(cut, "  ");

        Assert.Equal("Paste the token first.", cut.Find($"[id='{Id("lookup-token-error")}']").TextContent);
    }

    [Fact]
    public async Task AnAcceptedTokenIsHeldTheFieldGoesAndTheValueIsNotLeftInTheMarkup()
    {
        await using var h = new Harness();
        var cut = h.Render();

        PasteAndAccept(cut, Bearer);

        Assert.True(h.Tokens.Held);
        Assert.Empty(cut.FindAll($"[id='{Id("lookup-token")}']"));
        Assert.Contains("held in this browser tab's memory", cut.Markup);
        Assert.DoesNotContain(Bearer, cut.Markup);
        Assert.Single(cut.FindAll("button.record-lookup-forget"));

        // Forget brings the field back, empty.
        cut.Find("button.record-lookup-forget").Click();
        Assert.False(h.Tokens.Held);
        Assert.Equal("", cut.Find($"[id='{Id("lookup-token")}']").GetAttribute("value") ?? "");
    }

    [Fact]
    public async Task TheQueryIsSeededOnceFromTheTitleAndNeverReseeded()
    {
        await using var h = new Harness();
        var cut = h.Render();
        var box = cut.Find($"[id='{Id("lookup-query")}']");

        Assert.Equal("Fight Club", box.GetAttribute("value"));
        Assert.Equal("text", box.GetAttribute("type"));
        Assert.Equal("off", box.GetAttribute("autocomplete"));
        Assert.Equal("search", box.GetAttribute("enterkeyhint"));

        box.Input("Seven");
        cut.Render();   // any further render must not put the title back

        Assert.Equal("Seven", cut.Find($"[id='{Id("lookup-query")}']").GetAttribute("value"));
    }

    [Fact]
    public async Task SearchingWithNoTokenSaysSoAndSendsNothing()
    {
        await using var h = new Harness();
        var cut = h.Render();

        Search(cut);

        cut.WaitForAssertion(() => Assert.StartsWith("There is no TMDB token yet.", Result(cut)));
        Assert.Equal(0, h.Network.Sent);
    }

    [Fact]
    public async Task ResultsAreRadiosOutsideTheChooserAndSetFoundAndTheSayingContainerSaysSo()
    {
        await using var h = new Harness(held: true);
        var cut = h.Render();

        Search(cut);

        cut.WaitForAssertion(() => Assert.Equal(
            "2 results for \u201CFight Club\u201D. Choose one to put its TMDB id in the field below.", Result(cut)));

        Assert.Equal([550, 807], h.Draft.Found);
        Assert.Empty(cut.FindAll("fieldset.record-chooser"));
        Assert.Equal("Results for \"Fight Club\"", cut.Find("fieldset.record-lookup-results > legend").TextContent);

        var radios = cut.FindAll("fieldset.record-lookup-results input[type=radio]");
        Assert.Equal(2, radios.Count);
        Assert.All(radios, r => Assert.Equal(Id("found"), r.GetAttribute("name")));
        Assert.Contains("TMDB id 550", cut.Markup);
        Assert.Contains("original title Seven", cut.Markup);

        // A poster at w92 with explicit dimensions for the one that has one; an aria-hidden span otherwise.
        var img = cut.Find("img");
        Assert.Equal("", img.GetAttribute("alt"));
        Assert.Equal("https://image.tmdb.org/t/p/w92/a.jpg", img.GetAttribute("src"));
        Assert.True(img.HasAttribute("width") && img.HasAttribute("height"));
        Assert.Equal("true", cut.Find("span.record-lookup-nobill").GetAttribute("aria-hidden"));

        Assert.Empty(h.Region.Statuses);   // the page's one polite region is not this panel's to call
    }

    [Fact]
    public async Task ChoosingAResultWritesItsIdAndArrowingAcrossTwoDoesNotSetTheFirstAside()
    {
        await using var h = new Harness(held: true);
        var cut = h.Render();
        Search(cut);
        cut.WaitForAssertion(() => Assert.Equal(2, cut.FindAll("input[type=radio]").Count));

        cut.Find($"[id='{Id("found-550")}']").Change(true);
        Assert.Equal("550", h.Draft.TmdbId.Typed);
        Assert.True(h.Draft.Chose(550));

        cut.Find($"[id='{Id("found-807")}']").Change(true);
        Assert.Equal("807", h.Draft.TmdbId.Typed);
        Assert.True(h.Draft.Chose(807));

        // Back to the first: with Found set, 550 was never set aside as though he had typed it, so choosing
        // it again is a plain choice and the checked radio follows.
        cut.Find($"[id='{Id("found-550")}']").Change(true);
        Assert.Equal("550", h.Draft.TmdbId.Typed);
        Assert.True(cut.Find($"[id='{Id("found-550")}']").HasAttribute("checked"));
        Assert.False(cut.Find($"[id='{Id("found-807")}']").HasAttribute("checked"));
    }

    [Fact]
    public async Task NoResultsIsASentenceAndNotAnErrorAndClearsFound()
    {
        await using var h = new Harness(() => Json("""{"total_results":0,"results":[]}"""), held: true);
        h.Draft.Found = [1, 2];
        var cut = h.Render();

        Search(cut);

        cut.WaitForAssertion(() => Assert.Equal(
            "No results for \u201CFight Club\u201D. Check the spelling or try fewer words.", Result(cut)));
        Assert.Empty(h.Draft.Found);
        Assert.Empty(cut.FindAll("fieldset.record-lookup-results"));
        Assert.Empty(h.Region.Alerts);
    }

    [Fact]
    public async Task AFullPageOfAMuchBiggerSetSaysHowManyThereAre()
    {
        await using var h = new Harness(() => Json(TwoFilms.Replace("\"total_results\":2", "\"total_results\":134")), held: true);
        var cut = h.Render();

        Search(cut);

        cut.WaitForAssertion(() => Assert.Contains(
            "Showing the first 2 of 134 results. Narrow the title to see others.", Result(cut)));
    }

    [Fact]
    public async Task TheSearchButtonIsAriaDisabledWhileSearchingNeverDisabledAndTheSecondPressIsIgnored()
    {
        var gate = new TaskCompletionSource();
        await using var h = new Harness(held: true, gate: gate);
        var cut = h.Render();

        Search(cut);

        var button = cut.Find("button.record-lookup-search");
        Assert.Equal("true", button.GetAttribute("aria-disabled"));
        Assert.False(button.HasAttribute("disabled"));

        Search(cut);
        Assert.Equal(1, h.Network.Sent);

        gate.SetResult();
        cut.WaitForAssertion(() => Assert.False(cut.Find("button.record-lookup-search").HasAttribute("aria-disabled")));
    }

    [Fact]
    public async Task ARefusedTokenComesBackAsTheFieldWithTheReasonAndNothingElseIsSaid()
    {
        await using var h = new Harness(() => new HttpResponseMessage(HttpStatusCode.Unauthorized), held: true);
        var cut = h.Render();

        Search(cut);

        cut.WaitForAssertion(() => Assert.StartsWith(
            "TMDB refused this token.", cut.Find($"[id='{Id("lookup-token-error")}']").TextContent));
        Assert.False(h.Tokens.Held);
        Assert.Equal("true", cut.Find($"[id='{Id("lookup-token")}']").GetAttribute("aria-invalid"));
        Assert.Empty(h.Region.Alerts);   // the guarded move happened, so the move was the report
    }

    [Fact]
    public async Task AFailureWhoseFocusMoveWasRefusedIsAlertedAndAlertIsTheOnlyRegionCall()
    {
        await using var h = new Harness(() => new HttpResponseMessage(HttpStatusCode.TooManyRequests),
                                        held: true, moveHappens: false);
        var cut = h.Render();

        Search(cut);

        cut.WaitForAssertion(() => Assert.Single(h.Region.Alerts));
        Assert.Equal(Result(cut), h.Region.Alerts[0]);
        Assert.Empty(h.Region.Statuses);
    }

    [Fact]
    public async Task AFailureWhoseFocusMoveHappenedIsNotAlertedAlso()
    {
        await using var h = new Harness(() => new HttpResponseMessage(HttpStatusCode.InternalServerError), held: true);
        var cut = h.Render();

        Search(cut);

        cut.WaitForAssertion(() => Assert.StartsWith("TMDB could not be reached", Result(cut)));
        Assert.Empty(h.Region.Alerts);
    }

    [Fact]
    public async Task AResultThatArrivesAfterHeLeftIsSilent()
    {
        await using var h = new Harness(held: true, moveHappens: false);
        var cut = h.Render();

        Search(cut);

        cut.WaitForAssertion(() => Assert.Equal(2, cut.FindAll("input[type=radio]").Count));
        Assert.Empty(h.Region.Alerts);
        Assert.Empty(h.Region.Statuses);
    }

    [Fact]
    public async Task TheGuardedMoveIsHandedTheControlClassAndTheResultContainer()
    {
        await using var h = new Harness(held: true);
        var cut = h.Render();

        Search(cut);
        cut.WaitForAssertion(() => Assert.Equal(2, cut.FindAll("input[type=radio]").Count));

        var move = h.Context.JSInterop.Invocations["movieLibrary.focusIfUnmoved"].Last();
        Assert.Equal(new[] { "#main-content", "#app h1", ".record-lookup-control" }, (string[])move.Arguments[1]!);
        Assert.All(cut.FindAll("button, input"), e => Assert.Contains("record-lookup-control", e.ClassName!));
    }
}
