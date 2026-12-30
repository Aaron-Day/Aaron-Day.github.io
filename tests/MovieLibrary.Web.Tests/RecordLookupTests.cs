using System.Net;
using AngleSharp.Dom;
using Bunit;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.Extensions.DependencyInjection;
using MovieLibrary.Core.Matching;
using MovieLibrary.Core.Throttling;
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

    private const string Guard = "movieLibrary.focusIfUnmoved";

    /// <summary>What <c>ElementReference.FocusAsync()</c> invokes, which is how a repair is made outright.</summary>
    private const string BuiltIn = "Blazor._internal.domWrapper.focus";

    /// <summary>
    /// What the guard is told is still "here" for a search started with the BUTTON: the page's keepers, the
    /// button itself, and the panel's own two report containers. The query box is deliberately absent -- see
    /// <see cref="KeepersFromQueryBox"/>.
    /// </summary>
    private static readonly string[] KeepersFromButton =
    [
        "#main-content", "#app h1",
        ".record-lookup-search", ".record-lookup-wait", ".record-lookup-result",
    ];

    /// <summary>
    /// The same plus the query box, for a search started by pressing Enter IN the query box. The two sets
    /// differ by exactly that one selector, and which one a search gets is the whole point: focus sitting in
    /// the query box means "he pressed here" after Enter and "he walked back to edit the title" after the
    /// button, and an arriving result must take focus in the first case and leave it alone in the second.
    /// </summary>
    private static readonly string[] KeepersFromQueryBox = [.. KeepersFromButton, ".record-lookup-query"];

    /// <summary>
    /// The reference the component itself captured for a node, by the name of its <c>@ref</c> field. bUnit's
    /// markup stamp (<c>blazor:elementreference</c>) is EMPTY for any node present in the first render, which
    /// is every node but the held and forgotten sentences, so it cannot trace a focus call to a node for the
    /// rest. This pins which box each focus call goes to; it does not independently pin that the field is
    /// bound to the right element in the markup (the browser gate does that).
    /// </summary>
    private static string RefOf(IRenderedComponent<RecordLookup> cut, string field)
    {
        var info = typeof(RecordLookup).GetField(field, System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance);
        Assert.NotNull(info);
        var id = ((ElementReference)info.GetValue(cut.Instance)!).Id;
        Assert.False(string.IsNullOrEmpty(id), $"{field} was never captured.");
        return id;
    }

    /// <summary>
    /// Polls an assertion on the recorded focus calls. bUnit's WaitForAssertion re-checks only when the
    /// component RENDERS, and a focus call is made AFTER the last render, so waiting on it that way passes or
    /// times out by luck.
    /// </summary>
    private static async Task Eventually(Action assertion)
    {
        var until = DateTime.UtcNow.AddSeconds(5);
        while (true)
        {
            try
            {
                assertion();
                return;
            }
            catch (Xunit.Sdk.XunitException) when (DateTime.UtcNow < until)
            {
                await Task.Delay(10);
            }
        }
    }

    private static readonly KeyboardEventArgs EnterKey = new() { Key = "Enter" };

    /// <summary>Records every call, so a test can say that Status was never made and Alert was.</summary>
    private sealed class RecordingRegion : IStatusRegion
    {
        public List<string> Statuses { get; } = [];

        public List<string> Alerts { get; } = [];

        public void Status(string text) => Statuses.Add(text);

        public void Alert(string text) => Alerts.Add(text);
    }

    /// <summary>
    /// Answers every request with <c>make</c>, and records how many were sent and the path of each, so a test can
    /// see that a choice made exactly ONE details request and which film it asked for. <c>gateAfter</c> lets the
    /// first requests through and holds the rest on the gate: a details fetch is the SECOND request, and the
    /// search before it must not wait.
    /// </summary>
    private sealed class Handler(Func<HttpResponseMessage> make, TaskCompletionSource? gate = null, int gateAfter = 0)
        : HttpMessageHandler
    {
        public int Sent { get; private set; }

        public List<string> Paths { get; } = [];

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            Sent++;
            Paths.Add(request.RequestUri!.PathAndQuery.TrimStart('/'));
            if (gate is not null && Sent > gateAfter) await gate.Task.WaitAsync(ct);
            ct.ThrowIfCancellationRequested();
            return make();
        }
    }

    /// <summary>The next canned response each time it is asked, in order: a search, then a details fetch.</summary>
    private static Func<HttpResponseMessage> Queue(params HttpResponseMessage[] answers)
    {
        var waiting = new Queue<HttpResponseMessage>(answers);
        return () => waiting.Dequeue();
    }

    private static HttpResponseMessage Refused(HttpStatusCode code) => new(code);

    private const string FightClubDetails = """
        {"id":550,"title":"Fight Club","runtime":139,"vote_average":8.4,"credits":{"cast":[]}}
        """;

    /// <summary>Id 807, so it answers the second result TwoFilms returns. The details tests in EditorTmdbTests hold their own.</summary>
    private const string SecondFilmDetails = """
        {"id":807,"title":"Se7en","runtime":127,"vote_average":8.3,"credits":{"cast":[]}}
        """;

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
                       TaskCompletionSource? gate = null, SlidingWindowRateLimiter? limiter = null, int gateAfter = 0,
                       ManualTimeProvider? clock = null)
        {
            Context.JSInterop.Mode = JSRuntimeMode.Loose;
            Context.JSInterop.Setup<bool>("movieLibrary.focusIfUnmoved", _ => true).SetResult(moveHappens);

            Network = new Handler(answer ?? (() => Json(TwoFilms)), gate, gateAfter);
            if (held) Tokens.Accept(Bearer);

            Context.Services.AddSingleton<IStatusRegion>(Region);
            Context.Services.AddSingleton(Tokens);
            client = limiter is null
                ? new EditorTmdbClient(Tokens, Network)
                : new EditorTmdbClient(Tokens, Network, limiter, clock);
            Context.Services.AddSingleton(client);
        }

        /// <summary>Every guarded move made so far, in order: the node it was aimed at and the keepers it was handed.</summary>
        public IReadOnlyList<(string Id, string[] Keepers)> Guarded =>
            [.. Context.JSInterop.Invocations.Where(c => c.Identifier == Guard)
                .Select(c => (((ElementReference)c.Arguments[0]!).Id, (string[])c.Arguments[1]!))];

        /// <summary>Every unconditional focus made so far, in order: the node each was aimed at.</summary>
        public IReadOnlyList<string> Outright =>
            [.. Context.JSInterop.Invocations.Where(c => c.Identifier == BuiltIn)
                .Select(c => ((ElementReference)c.Arguments[0]!).Id)];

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

    private static void Choose(IRenderedComponent<RecordLookup> cut, int index)
    {
        // The radio carries a change handler and nothing else, so a click has no handler for bUnit to reach: it
        // throws MissingEventHandlerException, and in the browser it would bubble to nothing. The change IS the
        // one event a press delivers to this component.
        cut.FindAll("fieldset.record-lookup-results input[type=radio]")[index].Change(true);
    }

    private static void WaitForRadios(IRenderedComponent<RecordLookup> cut, int count) =>
        cut.WaitForAssertion(() => Assert.Equal(count, cut.FindAll("fieldset.record-lookup-results input[type=radio]").Count));

    [Fact]
    public async Task ChoosingAResultFetchesThatFilmsDetails()
    {
        await using var h = new Harness(Queue(Json(TwoFilms), Json(FightClubDetails)), held: true);
        var cut = h.Render();
        Search(cut);
        WaitForRadios(cut, 2);

        Choose(cut, 0);

        cut.WaitForAssertion(() => Assert.Equal(550, h.Draft.Details?.Movie?.Id));
        Assert.Equal(2, h.Network.Sent);
        Assert.StartsWith("3/movie/550", h.Network.Paths[1]);
    }

    /// <summary>
    /// The defect this task exists not to ship. A failed details fetch at a radio must not move focus and must
    /// not raise anything to the region the layout owns: he is sitting on the control he just used, and the
    /// payload is an optimization he did not ask for. The guard answers "refused", which is exactly what the
    /// radio's absence from the keeper set makes it do in a browser.
    /// </summary>
    [Fact]
    public async Task AFailedDetailsFetchNeitherMovesFocusNorRaisesAnAlert()
    {
        await using var h = new Harness(Queue(Json(TwoFilms), Refused(HttpStatusCode.TooManyRequests)),
                                        held: true, moveHappens: false);
        var cut = h.Render();
        Search(cut);
        WaitForRadios(cut, 2);
        await Eventually(() => Assert.Single(h.Guarded));   // the search's own report has settled
        var movesBefore = h.Guarded.Count;
        var outrightBefore = h.Outright.Count;

        Choose(cut, 0);
        cut.WaitForAssertion(() => Assert.StartsWith("TMDB asked for fewer requests", Result(cut)));
        await Task.Delay(100);   // a focus call is made AFTER the render the text arrived in

        Assert.Equal(movesBefore, h.Guarded.Count);       // no guarded move was even attempted
        Assert.Equal(outrightBefore, h.Outright.Count);   // and no unconditional one either
        Assert.Empty(h.Region.Alerts);                    // nothing reached the region the layout owns
    }

    /// <summary>The success arm is silent too: the checked state is the announcement, as it was before the fetch.</summary>
    [Fact]
    public async Task ASuccessfulDetailsFetchNeitherMovesFocusNorRaisesAnAlert()
    {
        await using var h = new Harness(Queue(Json(TwoFilms), Json(FightClubDetails)), held: true);
        var cut = h.Render();
        Search(cut);
        WaitForRadios(cut, 2);
        await Eventually(() => Assert.Single(h.Guarded));
        var movesBefore = h.Guarded.Count;
        var outrightBefore = h.Outright.Count;

        Choose(cut, 0);
        cut.WaitForAssertion(() => Assert.NotNull(h.Draft.Details));
        await Task.Delay(100);

        Assert.Equal(movesBefore, h.Guarded.Count);
        Assert.Equal(outrightBefore, h.Outright.Count);
        Assert.Empty(h.Region.Alerts);
        Assert.Empty(h.Region.Statuses);
    }

    /// <summary>SC 3.3.7 Redundant Entry: a failed fetch must not cost him the choice he just made.</summary>
    [Fact]
    public async Task AFailedDetailsFetchLeavesTheChoiceAndTheFilledIdIntact()
    {
        await using var h = new Harness(Queue(Json(TwoFilms), Refused(HttpStatusCode.TooManyRequests)), held: true);
        var cut = h.Render();
        Search(cut);
        WaitForRadios(cut, 2);

        Choose(cut, 0);
        cut.WaitForAssertion(() => Assert.StartsWith("TMDB asked for fewer requests", Result(cut)));

        Assert.Equal("550", h.Draft.TmdbId.Typed);
        Assert.True(h.Draft.TmdbId.Overridden);
        Assert.Null(h.Draft.Details);
        Assert.True(cut.FindAll("fieldset.record-lookup-results input[type=radio]")[0].HasAttribute("checked"));
    }

    /// <summary>
    /// One in-flight request at a time. The first choice's fetch is held on the gate; a second choice made
    /// meanwhile must start no request. The film the payload is for is then no longer the one chosen, so it is
    /// not kept either: a payload for an id no radio holds is the stale-Found defect again.
    /// </summary>
    [Fact]
    public async Task ChoosingAResultWhileAFetchIsInFlightStartsNoSecondRequest()
    {
        var gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        await using var h = new Harness(Queue(Json(TwoFilms), Json(FightClubDetails)), held: true,
                                        gate: gate, gateAfter: 1);
        var cut = h.Render();
        Search(cut);
        WaitForRadios(cut, 2);

        Choose(cut, 0);
        await Eventually(() => Assert.Equal(2, h.Network.Sent));
        Choose(cut, 1);
        gate.SetResult();

        cut.WaitForAssertion(() => Assert.Empty(cut.Find("p.record-lookup-wait").TextContent));
        Assert.Equal(2, h.Network.Sent);
        Assert.Equal("807", h.Draft.TmdbId.Typed);
        Assert.Null(h.Draft.Details);

        // The EXACT sentence, not merely a non-empty paragraph: asserting non-emptiness would pass against any
        // mutation that writes any string at all, which is the shape of a test that proves nothing. Without it
        // this is the one state in the panel that reports on no channel.
        Assert.Equal(
            "Another movie's details were still being fetched, so the details for id 807 were not fetched "
            + "and the next build will ask TMDB for them. Your choice stands and the correction can still be saved.",
            cut.Find("p.record-lookup-result").TextContent);
    }

    /// <summary>
    /// The other half of the identity guard, which the success case cannot reach: a fetch that FAILS after he
    /// has moved to another result must not write its failure sentence either. Moving the Chose check below the
    /// resultText assignment passes every other test in this file, because every other one has the fetch
    /// succeed or has him stay put.
    /// </summary>
    [Fact]
    public async Task AFetchThatFailsAfterHeMovedOnWritesNoSentenceForTheFilmHeLeft()
    {
        var gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        await using var h = new Harness(Queue(Json(TwoFilms), Refused(HttpStatusCode.Unauthorized)),
                                        held: true, gate: gate, gateAfter: 1);
        var cut = h.Render();
        Search(cut);
        WaitForRadios(cut, 2);

        Choose(cut, 0);
        await Eventually(() => Assert.Equal(2, h.Network.Sent));
        Choose(cut, 1);
        gate.SetResult();

        cut.WaitForAssertion(() => Assert.Empty(cut.Find("p.record-lookup-wait").TextContent));

        // What is there is the sentence for the film he is ON, and 550 is named nowhere in it.
        var said = cut.Find("p.record-lookup-result").TextContent;
        Assert.Equal(RecordLookup.NotFetchedBusy(807), said);
        Assert.DoesNotContain("550", said);
        Assert.Null(h.Draft.Details);
    }

    /// <summary>Choosing a second result replaces the first one's payload rather than leaving it behind.</summary>
    [Fact]
    public async Task ChoosingASecondResultReplacesTheHeldPayload()
    {
        await using var h = new Harness(
            Queue(Json(TwoFilms), Json(FightClubDetails), Json(SecondFilmDetails)), held: true);
        var cut = h.Render();
        Search(cut);
        WaitForRadios(cut, 2);

        Choose(cut, 0);
        cut.WaitForAssertion(() => Assert.Equal(550, h.Draft.Details?.Movie?.Id));
        Choose(cut, 1);

        cut.WaitForAssertion(() => Assert.Equal(807, h.Draft.Details?.Movie?.Id));
    }

    /// <summary>
    /// A payload held for an id no radio holds is the stale-Found defect again: the save would write a cache
    /// payload for a film he is no longer pointing at. The generic option lives in RecordForm, not here, so
    /// this exercises the draft method that option calls.
    /// </summary>
    /// <remarks>
    /// It used to call <c>Choose(null)</c>, which was the shortlist option. That option went on 2026-12-24
    /// and <c>Choose</c> takes an <c>int</c> now, so the clearing press is <c>Decide(Alone)</c> -- the same
    /// press it always was for a reader who never kept a shortlist, and still the one that drops the payload.
    /// </remarks>
    [Fact]
    public async Task ClearingTheChoiceClearsTheHeldPayload()
    {
        await using var h = new Harness(Queue(Json(TwoFilms), Json(FightClubDetails)), held: true);
        var cut = h.Render();
        Search(cut);
        WaitForRadios(cut, 2);
        Choose(cut, 0);
        cut.WaitForAssertion(() => Assert.NotNull(h.Draft.Details));

        h.Draft.Decide(RecordDraft.MatchDecision.Alone);

        Assert.Null(h.Draft.Details);
    }

    [Fact]
    public async Task ChoosingWithNoTokenFetchesNothingAndSaysSo()
    {
        await using var h = new Harness(Queue(Json(TwoFilms)), held: true);
        var cut = h.Render();
        Search(cut);
        WaitForRadios(cut, 2);
        h.Tokens.Forget();

        Choose(cut, 0);

        cut.WaitForAssertion(() => Assert.StartsWith("There is no TMDB token", Result(cut)));
        Assert.Equal(1, h.Network.Sent);
        Assert.Null(h.Draft.Details);
        Assert.Equal("550", h.Draft.TmdbId.Typed);
    }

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
        Assert.Equal(
            $"{Id("lookup-token-error")} {Id("lookup-token-format")} {Id("lookup-token-memory")}",
            token.GetAttribute("aria-describedby"));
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

        // The Empty verdict reads its reason first as well, and is marked invalid.
        var token = cut.Find($"[id='{Id("lookup-token")}']");
        Assert.Equal(
            $"{Id("lookup-token-error")} {Id("lookup-token-format")} {Id("lookup-token-memory")}",
            token.GetAttribute("aria-describedby"));
        Assert.Equal("true", token.GetAttribute("aria-invalid"));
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
        var back = cut.Find($"[id='{Id("lookup-token")}']");
        Assert.True(back.HasAttribute("value"), "the field must render an explicit empty value");
        Assert.Equal(string.Empty, back.GetAttribute("value"));
        Assert.DoesNotContain(Bearer, cut.Markup);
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
            "2 results for \u201CFight Club\u201D. Choose one to put its TMDB id in the field below and fetch that "
            + "movie's full details from TMDB, which spends one request.", Result(cut)));

        Assert.Equal([550, 807], h.Draft.Found);
        Assert.Empty(cut.FindAll("fieldset.record-chooser"));
        Assert.Equal("Results for \u201CFight Club\u201D", cut.Find("fieldset.record-lookup-results > legend").TextContent);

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
    public async Task ARefusedTokenComesBackAsTheFieldAndTheGuardedMoveAimedAtItIsTheReport()
    {
        await using var h = new Harness(() => new HttpResponseMessage(HttpStatusCode.Unauthorized), held: true);
        var cut = h.Render();

        Search(cut);

        cut.WaitForAssertion(() => Assert.StartsWith(
            "TMDB refused this token.", cut.Find($"[id='{Id("lookup-token-error")}']").TextContent));
        Assert.False(h.Tokens.Held);
        Assert.Equal("true", cut.Find($"[id='{Id("lookup-token")}']").GetAttribute("aria-invalid"));

        // A move was ATTEMPTED, at the token field, and it happened, so nothing else is said.
        await Eventually(() => Assert.Single(h.Guarded));
        var (id, keepers) = h.Guarded[0];
        Assert.Equal(RefOf(cut, "tokenInput"), id);
        Assert.Equal(KeepersFromButton, keepers);
        Assert.Empty(h.Region.Alerts);
        Assert.Empty(h.Outright);
    }

    [Fact]
    public async Task ARefusedTokenWhoseMoveWasRefusedIsAlertedWithItsOwnReason()
    {
        await using var h = new Harness(() => new HttpResponseMessage(HttpStatusCode.Unauthorized),
                                        held: true, moveHappens: false);
        var cut = h.Render();

        Search(cut);

        await Eventually(() => Assert.Single(h.Region.Alerts));
        Assert.Equal(RecordLookup.Refused, h.Region.Alerts[0]);
        Assert.Empty(h.Region.Statuses);
    }

    [Fact]
    public async Task AFailureWhoseFocusMoveWasRefusedIsAlertedAndAlertIsTheOnlyRegionCall()
    {
        await using var h = new Harness(() => new HttpResponseMessage(HttpStatusCode.TooManyRequests),
                                        held: true, moveHappens: false);
        var cut = h.Render();

        Search(cut);

        await Eventually(() => Assert.Single(h.Region.Alerts));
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
    public async Task AResultThatArrivesAfterHeLeftIsSilentButTheGuardWasAskedAboutTheResultContainer()
    {
        await using var h = new Harness(held: true, moveHappens: false);
        var cut = h.Render();

        Search(cut);

        cut.WaitForAssertion(() => Assert.Equal(2, cut.FindAll("input[type=radio]").Count));
        await Eventually(() => Assert.Single(h.Guarded));
        Assert.Equal(RefOf(cut, "resultBox"), h.Guarded[0].Id);
        Assert.Empty(h.Outright);
        Assert.Empty(h.Region.Alerts);
        Assert.Empty(h.Region.Statuses);
    }

    /// <remarks>
    /// The pair to the test below, and the two only differ by HOW the search started. Enter pressed in the
    /// query box leaves focus there because that is where he pressed, so the arriving result must be allowed
    /// to move off it; the button press leaves focus on the button, and focus in the query box afterwards
    /// means he walked back to edit the title while the search was in flight, which a queued search gives him
    /// ten seconds to do. A selector cannot tell those apart, so the keeper set is chosen by the entry point.
    /// A single set for both was the first fix here and it reintroduced the focus theft it was meant to stop.
    /// </remarks>
    /// <remarks>
    /// Found means "ids a radio already exists for", so it must die with the radios. One successful search
    /// then one failure leaves no radios in the DOM, and a Found still naming them makes IsOffered swear a
    /// radio can hand back an id no radio holds. The harm is not a missing prefill but a WRONG one: SetAside
    /// declines to save the id he typed and AnIdForTheGenericOption hands an older setAsideId into the box.
    /// Only the Ok-with-zero-results arm was covered before, which is why this went unnoticed through the
    /// whole branch.
    /// </remarks>
    [Fact]
    public async Task AFailedSearchLeavesNoFoundIdsBehindTheVanishedRadios()
    {
        var answers = new Queue<HttpResponseMessage>(
        [
            Json(TwoFilms),
            new HttpResponseMessage(HttpStatusCode.TooManyRequests),
        ]);

        await using var h = new Harness(() => answers.Dequeue(), held: true);
        var cut = h.Render();

        Search(cut);
        cut.WaitForAssertion(() => Assert.Equal(2, cut.FindAll("input[type=radio]").Count));
        Assert.NotEmpty(h.Draft.Found);

        Search(cut);
        cut.WaitForAssertion(() => Assert.Empty(cut.FindAll("input[type=radio]")));
        Assert.Empty(h.Draft.Found);
    }

    /// <summary>
    /// The draft outlives the panel -- MovieEditor keeps one per published key for the life of the page --
    /// so closing the row leaves Found naming radios that went with the panel.
    /// </summary>
    [Fact]
    public async Task ClosingTheRowLeavesNoFoundIdsBehind()
    {
        await using var h = new Harness(held: true);
        var cut = h.Render();

        Search(cut);
        cut.WaitForAssertion(() => Assert.Equal(2, cut.FindAll("input[type=radio]").Count));
        Assert.NotEmpty(h.Draft.Found);

        cut.Instance.Dispose();

        Assert.Empty(h.Draft.Found);
    }

    /// <remarks>
    /// The origin is captured once per search, AFTER the in-flight guard. Written at the entry points instead,
    /// an IGNORED press would retarget the search already in flight: press the button, the limiter queues, he
    /// walks back to the query box and presses Enter, that press does nothing -- and the first search's result
    /// would then treat the query box as "still here" and take focus out of the title he is retyping. That is
    /// the theft the two keeper sets exist to prevent, reached by sequencing rather than by the selector.
    /// </remarks>
    [Fact]
    public async Task AnIgnoredEnterDoesNotRetargetTheSearchAlreadyInFlight()
    {
        var limiter = new SlidingWindowRateLimiter(1, TimeSpan.FromMilliseconds(600));
        await using var h = new Harness(held: true, limiter: limiter);
        var cut = h.Render();
        limiter.Record(DateTimeOffset.UtcNow);

        Search(cut);                                             // started with the BUTTON, and queued
        cut.Find("input.record-lookup-query").KeyDown(EnterKey);  // ignored: a search is already in flight

        await Eventually(() => Assert.Equal(2, h.Guarded.Count));
        Assert.All(h.Guarded, g => Assert.Equal(KeepersFromButton, g.Keepers));
        Assert.DoesNotContain(".record-lookup-query", h.Guarded[^1].Keepers);
    }

    /// <remarks>
    /// A47. The region keeps the last assertive message until it is replaced or cancelled, so a failure the
    /// owner has already answered would still be standing there. The withdrawal is tied to the press that
    /// supersedes it and to the row closing, NOT to a timer or a render: SC 2.2.1 forbids a message that
    /// dismisses itself, and a render-time clear would withdraw it while he was still reading.
    /// </remarks>
    [Fact]
    public async Task AnAlertIsWithdrawnByTheNextSearchAndByTheRowClosing()
    {
        await using var h = new Harness(() => new HttpResponseMessage(HttpStatusCode.ServiceUnavailable),
                                        held: true, moveHappens: false);
        var cut = h.Render();

        Search(cut);
        await Eventually(() => Assert.Single(h.Region.Alerts));

        // The next press withdraws it before saying anything new.
        Search(cut);
        await Eventually(() => Assert.Equal(3, h.Region.Alerts.Count));
        Assert.Equal(string.Empty, h.Region.Alerts[1]);               // withdrawn first
        Assert.Equal(h.Region.Alerts[0], h.Region.Alerts[2]);         // then the new one, same reason

        // And the row closing withdraws whatever is outstanding.
        cut.Instance.Dispose();
        Assert.Equal(string.Empty, h.Region.Alerts[^1]);
    }

    /// <summary>
    /// The other half, and the one that stops the withdrawal becoming noise: a panel that never raised an
    /// alert must not cancel the region on every press. The worklist is the only other writer and a stray
    /// cancel would silence ITS debounced count.
    /// </summary>
    [Fact]
    public async Task APanelThatNeverAlertedNeverCancelsTheRegion()
    {
        await using var h = new Harness(held: true);
        var cut = h.Render();

        Search(cut);
        cut.WaitForAssertion(() => Assert.Equal(2, cut.FindAll("input[type=radio]").Count));

        Search(cut);
        cut.Instance.Dispose();

        Assert.Empty(h.Region.Alerts);
    }

    [Fact]
    public async Task ASearchStartedWithEnterInTheQueryBoxCountsTheQueryBoxAsStillHere()
    {
        await using var h = new Harness(held: true);
        var cut = h.Render();

        cut.Find("input.record-lookup-query").KeyDown(EnterKey);
        cut.WaitForAssertion(() => Assert.Equal(2, cut.FindAll("input[type=radio]").Count));

        await Eventually(() => Assert.Single(h.Guarded));
        var (id, keepers) = h.Guarded[0];
        Assert.Equal(RefOf(cut, "resultBox"), id);
        Assert.Equal(KeepersFromQueryBox, keepers);
        Assert.Contains(".record-lookup-query", keepers);
    }

    [Fact]
    public async Task TheGuardedMoveIsHandedExactlyTheButtonTheTwoReportContainersAndNotTheQueryBox()
    {
        await using var h = new Harness(held: true);
        var cut = h.Render();

        Search(cut);
        cut.WaitForAssertion(() => Assert.Equal(2, cut.FindAll("input[type=radio]").Count));

        await Eventually(() => Assert.Single(h.Guarded));
        var (id, keepers) = h.Guarded[0];
        Assert.Equal(RefOf(cut, "resultBox"), id);
        Assert.Equal(KeepersFromButton, keepers);

        // Every panel keeper is a class that matches a node here, and no blanket class is left to widen it.
        foreach (var keeper in keepers.Skip(2)) Assert.Single(cut.FindAll(keeper));
        Assert.Empty(cut.FindAll(".record-lookup-control"));
    }

    [Fact]
    public async Task AQueuedSearchFocusesTheWaitContainerAndTheResultThatFollowsMovesOffItAndIsNotSilent()
    {
        // One request per 600 ms and one already spent, so this search really queues. (The spent request is
        // made through the limiter and not a first search, because a first search would add its own guarded
        // call to resultBox and shift the Guarded[0]/Guarded[1] indices this test asserts, breaking the
        // Assert.Single checkpoint. An earlier comment here blamed bUnit de-duplicating identical guarded
        // calls; that is probably not true -- Invocations keeps a list per identifier with no de-duplication
        // -- and it was never measured, so the honest reason is the index shift, which is reason enough.)
        var limiter = new SlidingWindowRateLimiter(1, TimeSpan.FromMilliseconds(600));
        var clock = new ManualTimeProvider();
        await using var h = new Harness(held: true, limiter: limiter, clock: clock);
        h.Draft.Found = [1];
        var cut = h.Render();

        // The permit is spent on the CLIENT'S clock, and the window is stepped across below rather than slept
        // through. With the wall clock this test only queued if under 600 ms of real time passed between
        // spending the permit and the search reaching the limiter -- measured, not assumed: standing in for a
        // loaded machine with a 700 ms sleep failed it 3 runs out of 3, the wait container never appearing,
        // which is the shape this test was twice seen failing in.
        limiter.Record(clock.GetUtcNow());

        Search(cut);

        // Waiting: the wait container is the report.
        cut.WaitForAssertion(() => Assert.StartsWith("Waiting ", cut.Find("p.record-lookup-wait").TextContent));
        await Eventually(() => Assert.Single(h.Guarded));
        Assert.Equal(RefOf(cut, "waitBox"), h.Guarded[0].Id);
        Assert.Equal(KeepersFromButton, h.Guarded[0].Keepers);
        Assert.Empty(cut.FindAll("fieldset.record-lookup-results"));

        // Step across the window the queued search is waiting out, rather than spending 600 ms of real time on it.
        clock.Advance(TimeSpan.FromMilliseconds(600));

        // The result arrives while the wait container still holds focus. The guard is told the wait
        // container is a place focus may be moved FROM, which is what keeps the arrival from being silent.
        await Eventually(() => Assert.Equal(2, h.Guarded.Count));
        Assert.Equal(RefOf(cut, "resultBox"), h.Guarded[1].Id);
        Assert.Equal(KeepersFromButton, h.Guarded[1].Keepers);
        Assert.Contains(".record-lookup-wait", h.Guarded[1].Keepers);
        Assert.Equal(2, cut.FindAll("input[type=radio]").Count);
        Assert.Equal("", cut.Find("p.record-lookup-wait").TextContent);
        Assert.Empty(h.Region.Alerts);
        Assert.Empty(h.Outright);
    }

    [Fact]
    public async Task AcceptingATokenFocusesTheHeldSentenceAndASwapWithForgetWouldFailThis()
    {
        await using var h = new Harness();
        var cut = h.Render();

        PasteAndAccept(cut, Bearer);

        await Eventually(() => Assert.Single(h.Outright));
        Assert.Equal(RefOf(cut, "heldBox"), h.Outright[0]);
        Assert.Equal("-1", cut.Find("p.record-lookup-held").GetAttribute("tabindex"));
        Assert.StartsWith("A TMDB token is held", cut.Find("p.record-lookup-held").TextContent);
        Assert.Empty(h.Guarded);
        Assert.Empty(h.Region.Statuses);
    }

    [Fact]
    public async Task ForgettingFocusesTheSentenceThatSaysTheTokenIsForgotten()
    {
        await using var h = new Harness(held: true);
        var cut = h.Render();

        cut.Find("button.record-lookup-forget").Click();

        await Eventually(() => Assert.Single(h.Outright));
        var forgotten = cut.Find("p.record-lookup-forgotten");
        Assert.Equal(RecordLookup.ForgottenSentence, forgotten.TextContent);
        Assert.Equal("-1", forgotten.GetAttribute("tabindex"));
        Assert.Equal(RefOf(cut, "forgottenBox"), h.Outright[0]);
        Assert.Empty(h.Guarded);
        Assert.Empty(h.Region.Alerts);
    }

    [Fact]
    public async Task ARefusedPressOfAcceptFocusesTheTokenFieldOutright()
    {
        await using var h = new Harness();
        var cut = h.Render();

        PasteAndAccept(cut, "  ");

        await Eventually(() => Assert.Single(h.Outright));
        Assert.Equal(RefOf(cut, "tokenInput"), h.Outright[0]);
        Assert.Empty(h.Guarded);
    }

    [Fact]
    public async Task ForgetAndAcceptSayNothingFalseAfterAFailedSearch()
    {
        // The search fails and his move is refused: ONE alert, about the search. A later Forget or a refused
        // Accept never takes the guarded branch, so they raise nothing and invent no reason.
        await using var h = new Harness(() => new HttpResponseMessage(HttpStatusCode.TooManyRequests),
                                        held: true, moveHappens: false);
        var cut = h.Render();
        Search(cut);
        await Eventually(() => Assert.Single(h.Region.Alerts));
        var guarded = h.Guarded.Count;

        cut.Find("button.record-lookup-forget").Click();
        await Eventually(() => Assert.Single(h.Outright));
        cut.Find($"[id='{Id("lookup-token")}']").Input("  ");
        cut.Find("button.record-lookup-accept").Click();
        await Eventually(() => Assert.Equal(2, h.Outright.Count));

        Assert.Single(h.Region.Alerts);
        Assert.DoesNotContain(h.Region.Alerts, a => a.Contains("refused this token"));
        Assert.Equal(guarded, h.Guarded.Count);
    }

    [Fact]
    public async Task EnterInTheQueryBoxRunsTheSearchAndOtherKeysDoNot()
    {
        await using var h = new Harness(held: true);
        var cut = h.Render();
        var box = cut.Find($"[id='{Id("lookup-query")}']");

        box.KeyDown(new KeyboardEventArgs { Key = "a" });
        Assert.Equal(0, h.Network.Sent);

        box.KeyDown(EnterKey);

        cut.WaitForAssertion(() => Assert.Equal(2, cut.FindAll("input[type=radio]").Count));
        Assert.Equal(1, h.Network.Sent);
    }

    [Fact]
    public async Task EnterInTheTokenFieldRunsAcceptAndOtherKeysDoNot()
    {
        await using var h = new Harness();
        var cut = h.Render();
        var token = cut.Find($"[id='{Id("lookup-token")}']");
        token.Input(Bearer);

        token.KeyDown(new KeyboardEventArgs { Key = "a" });
        Assert.False(h.Tokens.Held);

        token.KeyDown(EnterKey);

        Assert.True(h.Tokens.Held);
        Assert.Single(cut.FindAll("button.record-lookup-forget"));
    }

    [Fact]
    public async Task EditingTheTokenClearsInvalidButTheReasonStaysDescribed()
    {
        await using var h = new Harness();
        var cut = h.Render();
        PasteAndAccept(cut, "8f3a2b1c4d5e6f708192a3b4c5d6e7f8");
        Assert.Equal("true", cut.Find($"[id='{Id("lookup-token")}']").GetAttribute("aria-invalid"));

        cut.Find($"[id='{Id("lookup-token")}']").Input("eyJ");

        var token = cut.Find($"[id='{Id("lookup-token")}']");
        Assert.False(token.HasAttribute("aria-invalid"));
        Assert.StartsWith(Id("lookup-token-error"), token.GetAttribute("aria-describedby"));
    }

    [Fact]
    public async Task AFailedSearchLeavesNoStaleResultsOrLegendAndSoDoesAnEmptyQuery()
    {
        var calls = 0;
        await using var h = new Harness(
            () => ++calls == 1 ? Json(TwoFilms) : new HttpResponseMessage(HttpStatusCode.TooManyRequests), held: true);
        var cut = h.Render();
        Search(cut);
        cut.WaitForAssertion(() => Assert.Equal(2, cut.FindAll("input[type=radio]").Count));

        Search(cut);

        cut.WaitForAssertion(() => Assert.StartsWith("TMDB asked for fewer", Result(cut)));
        Assert.Empty(cut.FindAll("fieldset.record-lookup-results"));
        Assert.Empty(cut.FindAll("input[type=radio]"));

        // And an empty query.
        calls = 0;
        Search(cut);
        cut.WaitForAssertion(() => Assert.Equal(2, cut.FindAll("input[type=radio]").Count));
        cut.Find($"[id='{Id("lookup-query")}']").Input("  ");
        Search(cut);
        cut.WaitForAssertion(() => Assert.Equal(RecordLookup.NoQuery, Result(cut)));
        Assert.Empty(cut.FindAll("fieldset.record-lookup-results"));
    }

    // ---- The disclosure: the INPUTS collapse and the reports never do ----

    private const string Inputs = "details.record-lookup-inputs";

    private static IElement Disclosure(IRenderedComponent<RecordLookup> cut) => cut.Find(Inputs);

    private static bool IsOpen(IRenderedComponent<RecordLookup> cut) => Disclosure(cut).HasAttribute("open");

    /// <summary>
    /// Stands in for the event the BROWSER raises for an <c>open</c> the component itself just wrote, which
    /// bUnit does not raise because it patches markup and runs no details element.
    /// </summary>
    /// <remarks>
    /// MEASURED IN CHROMIUM 156 (the engine behind the Edge the browser gate drives), on a page holding one
    /// details element, counting toggle events after each write:
    /// <c>setAttribute("open", "")</c> on a closed element fires exactly ONE toggle; the same call again,
    /// with the attribute already there, fires NONE; <c>removeAttribute("open")</c> fires one when it
    /// removes something and none when the attribute was already absent; and <c>el.open = true</c> fires one.
    /// So Blazor's attribute patch raises a toggle whenever it really changes the attribute -- which is why
    /// the component accounts for one at the moment it opens the panel, and only then. Firing it here is what
    /// makes the sequences below the browser's own and not bUnit's.
    /// </remarks>
    private static void TheBrowsersOwnToggle(IRenderedComponent<RecordLookup> cut) => Disclosure(cut).Toggle();

    /// <summary>
    /// The shape of the panel: one disclosure immediately after the legend, holding every control, with the
    /// two report containers and the results group as siblings AFTER it.
    /// </summary>
    /// <remarks>
    /// <para><b>Why not the obvious shape.</b> Wrapping the whole panel is unsafe. A search is asynchronous
    /// and the limiter gives him ten seconds to walk away mid-flight, so he can press Search, collapse the
    /// panel, and have the render that follows aim <see cref="EditorFocus.IfUnmovedFrom"/> at a node inside a
    /// CLOSED details. The guard refuses that move, and the SUCCESS arm has no fallback -- <c>Raise</c> fires
    /// only when the outcome was a failure -- so a search that worked would report on no channel at all.</para>
    /// <para><b>And the results group is outside for a second reason.</b> Closed with the radios inside it,
    /// <see cref="RecordDraft.Found"/> would hold ids that no REACHABLE radio holds, which is the prefill
    /// corruption that property's own remarks describe: he types 807 and the box comes back 603, saved as an
    /// override at full confidence. Hidden-but-in-DOM is a state that invariant was never written for.</para>
    /// </remarks>
    [Fact]
    public async Task TheInputsAreInADisclosureAfterTheLegendAndTheReportsAreSiblingsAfterIt()
    {
        await using var h = new Harness(held: true);
        var cut = h.Render();

        var panel = cut.Find("fieldset.record-lookup");

        // The exact children of the group, in order: its name, the collapsed inputs, then the two containers
        // the focus architecture reports through. A wrapping element around the whole panel fails here.
        Assert.Equal(["legend", "details", "p", "p"], panel.Children.Select(c => c.LocalName));
        Assert.Same(panel.QuerySelector("legend"), Disclosure(cut).PreviousElementSibling);
        Assert.Equal("record-lookup-wait", panel.Children[2].ClassName);
        Assert.Equal("record-lookup-result", panel.Children[3].ClassName);

        // Every control is behind it, including the two the held state renders.
        foreach (var control in new[]
                 {
                     "button.record-lookup-forget", "p.record-lookup-held",
                     $"[id='{Id("lookup-query")}']", "button.record-lookup-search",
                 })
            Assert.NotNull(cut.Find(control).Closest(Inputs));

        Search(cut);
        WaitForRadios(cut, 2);

        // The radios arrive OUTSIDE it, as the group's last child.
        Assert.Equal(["legend", "details", "p", "p", "fieldset"], panel.Children.Select(c => c.LocalName));
        Assert.Null(cut.Find("fieldset.record-lookup-results").Closest("details"));
    }

    /// <summary>
    /// Closed when the row opens, and the platform widget is the whole of it: no ARIA, no key handler and
    /// no <c>aria-controls</c>, exactly as the form's own disclosure and the editor's are written.
    /// </summary>
    [Fact]
    public async Task TheDisclosureStartsClosedAndCarriesNoAriaOfItsOwn()
    {
        await using var h = new Harness();
        var cut = h.Render();
        var disclosure = Disclosure(cut);

        Assert.False(disclosure.HasAttribute("open"));

        var summary = Assert.Single(disclosure.QuerySelectorAll("summary"));
        Assert.Same(disclosure.FirstElementChild, summary);
        Assert.False(string.IsNullOrWhiteSpace(summary.TextContent));

        foreach (var aria in new[] { "role", "aria-expanded", "aria-controls", "aria-label", "aria-labelledby" })
        {
            Assert.False(disclosure.HasAttribute(aria), "The disclosure carries " + aria + ".");
            Assert.False(summary.HasAttribute(aria), "Its summary carries " + aria + ".");
        }
    }

    /// <summary>
    /// The group keeps its own name and the summary says what is inside it, which are two different things.
    /// </summary>
    /// <remarks>
    /// <see cref="FieldDraft.MatchLegend"/> states the rule this follows: a reader entering the group hears
    /// both, and two nested groups called the same thing name neither. The legend is the half that stays,
    /// because <c>fieldset.record-lookup</c> still holds the two report containers and the results group
    /// after the inputs collapse -- and because every fieldset this form renders is held to having a legend.
    /// </remarks>
    [Fact]
    public async Task TheSummarySaysWhatIsInsideItAndRepeatsNoWordOfTheLegend()
    {
        await using var h = new Harness();
        var cut = h.Render();

        Assert.Equal(RecordLookup.LegendText, cut.Find("fieldset.record-lookup > legend").TextContent.Trim());
        Assert.Equal(RecordLookup.InputsSummary, cut.Find($"{Inputs} > summary").TextContent.Trim());

        foreach (var word in RecordLookup.LegendText.Split(' ').Where(w => w.Length > 2))
            Assert.DoesNotContain(word, RecordLookup.InputsSummary, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// His own toggle is written back into the field that drives <c>open</c>.
    /// </summary>
    /// <remarks>
    /// WITHOUT THIS THE PANEL STOPS OPENING ITSELF, silently and permanently. Blazor emits no DOM edit for an
    /// attribute whose bound value has not changed, so a user who collapsed a panel the field still reads
    /// <c>true</c> for leaves every later "open on a report" writing <c>true</c> over <c>true</c> and
    /// changing nothing. The first collapse would be the last.
    /// </remarks>
    [Fact]
    public async Task HisOwnToggleIsWrittenBackIntoTheFieldThatDrivesOpen()
    {
        await using var h = new Harness();
        var cut = h.Render();

        Disclosure(cut).Toggle();
        Assert.True(IsOpen(cut));

        Disclosure(cut).Toggle();
        Assert.False(IsOpen(cut));

        Disclosure(cut).Toggle();
        Assert.True(IsOpen(cut));
    }

    /// <summary>
    /// The report that cannot be heard any other way: a 401 arrives asynchronously, takes the held token
    /// away and aims its focus move at the token field, which is inside the disclosure.
    /// </summary>
    /// <remarks>
    /// Without the force the panel is still closed when that move lands, so the guard refuses it and
    /// <c>Raise</c> speaks "Paste the v4 read access token again" while pointing at a control he cannot see
    /// -- the defect the form's folder button already has a ruling against.
    /// </remarks>
    [Fact]
    public async Task AnAsyncRefusalOpensThePanelItsFieldIsInside()
    {
        await using var h = new Harness(() => new HttpResponseMessage(HttpStatusCode.Unauthorized), held: true);
        var cut = h.Render();

        Assert.False(IsOpen(cut));

        Search(cut);

        cut.WaitForAssertion(() => Assert.True(IsOpen(cut)));
        Assert.NotNull(cut.Find($"[id='{Id("lookup-token")}']").Closest(Inputs));
        Assert.StartsWith("TMDB refused this token.", cut.Find($"[id='{Id("lookup-token-error")}']").TextContent);
    }

    /// <summary>
    /// The other three targets that live inside the disclosure force it open too, so the four are uniform.
    /// </summary>
    /// <remarks>
    /// <b>Three of the four cannot arise from a closed panel in a browser</b> -- Accept and Forget are
    /// presses on buttons that are themselves inside it -- and that is exactly why they are pinned here
    /// rather than left to reasoning: what makes the four uniform is that they share one helper, and a
    /// handler moved off it would still pass every other test in this file. bUnit dispatches an event to a
    /// node a browser would not let him reach, which is what makes the press below expressible at all.
    /// </remarks>
    [Fact]
    public async Task AcceptAndForgetOpenThePanelTheirOwnSentencesAreInside()
    {
        await using var h = new Harness();
        var cut = h.Render();

        // Refused: Target.Token, the field's own error.
        PasteAndAccept(cut, "8f3a2b1c4d5e6f708192a3b4c5d6e7f8");
        Assert.True(IsOpen(cut));

        // Accepted: Target.Held, the sentence that replaces the field.
        TheBrowsersOwnToggle(cut);
        Disclosure(cut).Toggle();
        Assert.False(IsOpen(cut));
        PasteAndAccept(cut, Bearer);
        Assert.True(IsOpen(cut));
        Assert.NotNull(cut.Find("p.record-lookup-held").Closest(Inputs));

        // Forgotten: Target.Forgotten, the sentence that says so.
        TheBrowsersOwnToggle(cut);
        Disclosure(cut).Toggle();
        Assert.False(IsOpen(cut));
        cut.Find("button.record-lookup-forget").Click();
        Assert.True(IsOpen(cut));
        Assert.NotNull(cut.Find("p.record-lookup-forgotten").Closest(Inputs));
    }

    /// <summary>
    /// The toggle the component's OWN open causes is not read as his press, and exactly one is accounted for.
    /// </summary>
    /// <remarks>
    /// <para><b>Without this the panel oscillates and never settles.</b> The browser raises a toggle for the
    /// <c>open</c> Blazor's patch adds (measured -- see <see cref="TheBrowsersOwnToggle"/>), so a handler that
    /// only flipped would answer the open it caused by closing the panel, answer that close by opening it, and
    /// go round for ever, with focus sitting on a field that disappears under it.</para>
    /// <para><b>And exactly one, which is the other half.</b> A write that does not change the attribute
    /// raises nothing, so accounting for a toggle that is never coming would swallow HIS next press -- the
    /// same "stops opening itself" failure from the other end. The second press below is what pins that: the
    /// panel really does close when he asks it to, after it opened itself.</para>
    /// </remarks>
    [Fact]
    public async Task TheToggleTheComponentsOwnOpenCausesIsNotReadAsHisPress()
    {
        await using var h = new Harness();
        var cut = h.Render();

        PasteAndAccept(cut, "8f3a2b1c4d5e6f708192a3b4c5d6e7f8");
        Assert.True(IsOpen(cut));

        TheBrowsersOwnToggle(cut);
        Assert.True(IsOpen(cut));

        // A SECOND report while it is ALREADY open changes no attribute, so no toggle follows it and none may
        // be accounted for. One that was would swallow his press below instead, and the panel would stop
        // answering him from here on.
        PasteAndAccept(cut, "8f3a2b1c4d5e6f708192a3b4c5d6e7f8");
        Assert.True(IsOpen(cut));

        Disclosure(cut).Toggle();
        Assert.False(IsOpen(cut));
    }

    // ---- The scoped stylesheet, read from the file ----
    //
    // WHAT BINDS THIS SHEET IS A SHORT LIST, and the summary's own row is on none of it. WebRoot.Files
    // enumerates under the WEB project, so the whole-project style contracts never see this file;
    // WorklistTests carries the editor-wide target-size, viewport, motion and hover floors, and its
    // target-size floor asks only that `min-height: var(--touch)` appear SOMEWHERE across the editor's
    // sheets, which the text-input rule here already satisfies. So the declaration that gives the
    // disclosure's row its height is bound by nothing but the assertion below: delete it and every other
    // test in this repository stays green while the row shrinks to one line of text.

    /// <summary>The sheet with its prose removed, so a comment cannot satisfy or break a rule about a rule.</summary>
    private static string Stylesheet() =>
        System.Text.RegularExpressions.Regex.Replace(
            File.ReadAllText(WebRoot.EditorFiles("RecordLookup.razor.css").Single()),
            @"/\*.*?\*/", "", System.Text.RegularExpressions.RegexOptions.Singleline);

    /// <summary>
    /// The summary's row clears the touch floor on both axes, is pressed through <c>:active</c>, and takes
    /// the one global focus ring rather than painting its own.
    /// </summary>
    /// <remarks>
    /// <para>The padding is copied VERBATIM from <c>.record-help > summary</c>, whose own block records the
    /// measurement. It was <c>max(.25rem, calc((var(--touch) - 1.5rem) / 2))</c> until 2026-12-25 -- the
    /// padding made up whatever the 1.5rem text box left short of <c>--touch</c>, and the floor took over at
    /// a large root. The editor narrowed <c>--touch</c> to 24 that day, which put the crossing root at 12 and
    /// left the calc inert at every root this project renders at, so both sheets collapsed to the floor
    /// alone. THE NAME OF THIS TEST STILL HOLDS: a fixed <c>.25rem</c> a side over 1.5rem of text is 2rem,
    /// which is 32 at a 16px root and clears the 24 the token now asks for. The assertion is on the literal
    /// because the unit is the part that bites -- an <c>em</c> here would be read against this element's own
    /// font size, which is the thing a root change scales -- and it is an exact match so that reinstating a
    /// calc, or writing a pixel figure, fails here rather than passing review.</para>
    /// <para>The inline axis needs no declaration and so has none to assert: a summary is a block-level box
    /// and spans the group's width. What IS asserted is that nothing in this sheet sets a width on it.</para>
    /// <para><b>No outline, and that is a claim about the whole file.</b> A native summary written in this
    /// component's own markup carries the scope attribute and matches <c>:focus-visible</c>, so app.css's one
    /// global ring reaches it for free. The exception that file names is for shadow-delegating custom
    /// elements, which cannot be reached by a document rule at all, and it must not be widened to an element
    /// that does not need it.</para>
    /// </remarks>
    [Fact]
    public void TheSummarysRowMeetsTheTouchFloorIsPressedByActiveAndPaintsNoRingOfItsOwn()
    {
        var css = Stylesheet();

        Assert.Matches(
            @"\.record-lookup-inputs > summary\s*\{[^}]*padding-block:\s*\.25rem\s*;", css);
        Assert.DoesNotMatch(@"summary[^{}]*\{[^}]*(?<!min-)width\s*:", css);

        // Pressed feedback, because app.css's base section makes the tap highlight transparent.
        Assert.Matches(@"\.record-lookup-inputs > summary:active\s*\{[^}]*background-color:\s*var\(--line\)", css);

        // AND NEVER :hover. The hover block at the foot of this sheet holds exactly one rule, and
        // WorklistTests strips `@media (hover: hover)` with a pattern that allows exactly one rule inside, so
        // a second one there leaves a :hover it then reports as unguarded.
        Assert.DoesNotContain("summary:hover", css, StringComparison.Ordinal);

        Assert.DoesNotContain("outline", css, StringComparison.Ordinal);
    }
}
