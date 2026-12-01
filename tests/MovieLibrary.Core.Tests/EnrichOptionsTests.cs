using System.Text.Json;
using MovieLibrary.Enrich.Config;

namespace MovieLibrary.Core.Tests;

public class EnrichOptionsTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "ml-opts-" + Guid.NewGuid());
    private readonly List<string> _envVars = [];

    public void Dispose()
    {
        foreach (var name in _envVars) Environment.SetEnvironmentVariable(name, null);
        if (Directory.Exists(_dir)) Directory.Delete(_dir, true);
    }

    private static EnrichOptions Load(string[] args, params (string Key, string Value)[] env)
        => EnrichOptions.Load(args, env.ToDictionary(e => e.Key, e => e.Value));

    /// <summary>
    /// A default path as these tests expect to find it: beside the solution, absolute.
    /// </summary>
    /// <remarks>
    /// THE WALK IS REPEATED HERE INSTEAD OF CALLING <see cref="RepoRoot.Anchor"/>, which would make every
    /// assertion below compare the production code with itself and pass for any value it returned --
    /// including the bare relative string these tests exist to rule out. Nine lines of duplication buys an
    /// assertion that still means something when RepoRoot is the thing that is wrong.
    /// </remarks>
    private static string Beside(string relative)
    {
        for (var d = new DirectoryInfo(AppContext.BaseDirectory); d is not null; d = d.Parent)
            if (File.Exists(Path.Combine(d.FullName, "MovieLibrary.slnx")))
                return Path.GetFullPath(Path.Combine(d.FullName, relative));

        throw new InvalidOperationException(
            "These tests run from inside the repository, so MovieLibrary.slnx must be at or above "
            + AppContext.BaseDirectory + ". Without it there is no root to anchor a default to.");
    }

    // ---- Load: defaults and precedence -------------------------------------------------

    [Fact]
    public void TheStoreFileDefaultsBesideTheSolutionAndTheFlagMovesIt()
    {
        Assert.Equal(Beside("record-store.json"), Load([]).StoreFile);
        Assert.Equal("elsewhere.json", Load(["--store", "elsewhere.json"]).StoreFile);
        Assert.Equal("elsewhere.json", Load(["--store=elsewhere.json"]).StoreFile);
    }

    [Fact]
    public void ToStringShowsTheStorePathAndStillRedactsTheToken()
    {
        var text = Load(["--store", "mine.json"], ("TMDB_TOKEN", "eyJ.secret.value")).ToString();

        Assert.Contains("StoreFile = mine.json", text, StringComparison.Ordinal);
        Assert.DoesNotContain("eyJ.secret.value", text, StringComparison.Ordinal);
    }

    [Fact]
    public void DefaultsNeedNeitherArgumentsNorEnvironment()
    {
        var o = Load([]);

        Assert.Equal("1gkDwOi5-Gvm48WkYz8noYUb5i6QjfQSDLpEDYV5QlHk", o.SheetId);
        Assert.Equal(EnrichOptions.DefaultSheetId, o.SheetId);
        Assert.Equal(string.Empty, o.Token);
        Assert.Equal(40, o.MaxRequests);
        Assert.Equal(Beside("enrich-cache"), o.CacheRoot);
        Assert.Equal(Beside("src/MovieLibrary.Web/wwwroot/data"), o.OutputRoot);
        Assert.False(o.Fixtures);
        Assert.False(o.ForceRefresh);
    }

    [Fact]
    public void FixtureModeWritesToTheGitignoredDevDataFolderNotTheDeployedOne()
        => Assert.Equal(Beside("dev-data"), Load(["--fixtures"]).OutputRoot);

    [Fact]
    public void AnExplicitOutFolderWinsInBothModes()
    {
        Assert.Equal("elsewhere", Load(["--out", "elsewhere"]).OutputRoot);
        Assert.Equal("elsewhere", Load(["--fixtures", "--out", "elsewhere"]).OutputRoot);
    }

    [Fact]
    public void TheEnvironmentSuppliesTheTokenOutsideFixtureMode()
        => Assert.Equal("eyJ.a.b", Load([], ("TMDB_TOKEN", "eyJ.a.b")).Token);

    [Fact]
    public void FixtureModeDropsAnyTokenItIsHandedSoNoRequestCanAuthenticate()
        // A developer's .env usually holds a real token. Fixture mode must never carry it onward.
        => Assert.Equal(string.Empty, Load(["--fixtures"], ("TMDB_TOKEN", "eyJ.a.b")).Token);

    [Fact]
    public void FlagsOverrideTheEnvironmentForSheetCacheAndBudget()
    {
        var o = Load(["--sheet-id", "flag-sheet", "--cache", "flag-cache", "--max-requests", "7"],
                     ("SHEET_ID", "env-sheet"), ("MAX_REQUESTS_PER_RUN", "99"));

        Assert.Equal("flag-sheet", o.SheetId);
        Assert.Equal("flag-cache", o.CacheRoot);
        Assert.Equal(7, o.MaxRequests);
    }

    [Fact]
    public void TheEnvironmentSuppliesSheetAndBudgetWhenNoFlagIsGiven()
    {
        var o = Load([], ("SHEET_ID", "env-sheet"), ("MAX_REQUESTS_PER_RUN", "99"));

        Assert.Equal("env-sheet", o.SheetId);
        Assert.Equal(99, o.MaxRequests);
    }

    [Theory]
    [InlineData("")]            // an unset Actions variable arrives as an empty string
    [InlineData("forty")]
    [InlineData("4o")]
    public void AnUnreadableBudgetFallsBackToTheSafeDefaultRatherThanFailingTheRun(string raw)
        => Assert.Equal(40, Load([], ("MAX_REQUESTS_PER_RUN", raw)).MaxRequests);

    [Fact]
    public void ZeroIsKeptBecauseTheBudgetTreatsItAsUnlimited()
        => Assert.Equal(0, Load(["--max-requests", "0"]).MaxRequests);

    [Fact]
    public void ForceRefreshComesFromEitherTheFlagOrTheEnvironment()
    {
        Assert.True(Load(["--force-refresh", "--max-requests", "0"]).ForceRefresh);
        Assert.True(Load(["--max-requests", "0"], ("FORCE_REFRESH", "true")).ForceRefresh);
        Assert.False(Load([], ("FORCE_REFRESH", "false")).ForceRefresh);
        Assert.False(Load([]).ForceRefresh);
    }

    /// <summary>
    /// A full refresh of this library needs thousands of requests. Under a budget it re-resolves the first few films
    /// and then replaces the committed index with only those: a forced run never loads the old one, and SaveAsync is a
    /// whole-file replace. There is no flag to force-refresh a subset, so the combination has no use and is refused.
    /// </summary>
    [Theory]
    [InlineData("40")]
    [InlineData("1")]
    public void AForcedRefreshUnderABudgetIsRejectedWhicheverWayTheBudgetArrived(string budget)
    {
        var fromFlag = Assert.Throws<ArgumentException>(() => Load(["--force-refresh", "--max-requests", budget]));
        var fromEnv = Assert.Throws<ArgumentException>(() => Load(["--force-refresh"], ("MAX_REQUESTS_PER_RUN", budget)));

        Assert.Contains("--max-requests 0", fromFlag.Message);      // says how to do what was meant
        Assert.Contains("--max-requests 0", fromEnv.Message);
    }

    [Fact]
    public void TheRefusalCoversTheCiPathWhereNeitherSideIsNamedAtAll()
        // FORCE_REFRESH=true on a manual dispatch, with the budget left at its silent default of 40: the dangerous one.
        => Assert.Contains("--max-requests 0",
               Assert.Throws<ArgumentException>(() => Load([], ("FORCE_REFRESH", "true"))).Message);

    [Fact]
    public void AForcedRefreshWithNoBudgetAtAllIsTheOneLegitimateCombination()
    {
        Assert.True(Load(["--force-refresh", "--max-requests", "0"]).ForceRefresh);
        Assert.True(Load(["--force-refresh", "--max-requests=0"]).ForceRefresh);
        Assert.True(Load(["--force-refresh"], ("MAX_REQUESTS_PER_RUN", "0")).ForceRefresh);
        Assert.Equal(0, Load(["--force-refresh", "--max-requests", "0"]).MaxRequests);
    }

    /// <summary>
    /// The refusal is about truncating the committed cache index, and a fixture run cannot: it makes no requests and
    /// returns before the cache is ever loaded or saved (<c>EnrichRun.RunCoreAsync</c>). Refusing it would be a guard
    /// firing where its own reason does not reach, and would answer a harmless pair of flags with a budget lecture.
    /// </summary>
    [Fact]
    public void AFixtureRunIsNotRefusedForForcingARefreshItCannotSpendAnythingOn()
    {
        var fromFlag = Load(["--fixtures", "--force-refresh"]);                       // the budget defaults to 40
        Assert.True(fromFlag.ForceRefresh);
        Assert.True(fromFlag.Fixtures);
        Assert.True(Load(["--fixtures"], ("FORCE_REFRESH", "true")).ForceRefresh);    // and the environment route
    }

    [Theory]
    [InlineData("--sheet-id")]
    [InlineData("--cache")]
    [InlineData("--out")]
    [InlineData("--max-requests")]
    public void AFlagWithNoValueFallsBackToTheDefaultInsteadOfCrashing(string flag)
    {
        var o = Load([flag]);

        Assert.Equal(EnrichOptions.DefaultSheetId, o.SheetId);
        Assert.Equal(Beside("enrich-cache"), o.CacheRoot);
        Assert.Equal(Beside("src/MovieLibrary.Web/wwwroot/data"), o.OutputRoot);
        Assert.Equal(40, o.MaxRequests);
    }

    // ---- the token never reaches a log; bad budgets and empty values are caught -------------

    [Fact]
    public void ToStringNeverPrintsTheTokenSoALogLineCannotLeakIt()
    {
        const string token = "eyJhbGciOiJIUzI1NiJ9.live-secret-value.signature";
        var o = Load(["--max-requests", "7", "--cache", "my-cache"], ("TMDB_TOKEN", token), ("SHEET_ID", "my-sheet"));

        var text = o.ToString();

        Assert.DoesNotContain(token, text);
        Assert.DoesNotContain("live-secret-value", text);
        Assert.DoesNotContain("eyJ", text);
        Assert.DoesNotContain("live-secret-value", $"{o}");
        Assert.DoesNotContain("live-secret-value", string.Format("{0}", o));
        Assert.DoesNotContain("live-secret-value", (o with { MaxRequests = 1 }).ToString());
        // and it is still useful for debugging: everything else is there
        Assert.Contains("my-sheet", text);
        Assert.Contains("my-cache", text);
        Assert.Contains("7", text);
        Assert.Contains("<redacted>", text);
    }

    [Fact]
    public void SerializingTheOptionsNeverWritesTheTokenEither()
    {
        var o = Load([], ("TMDB_TOKEN", "eyJhbGciOiJIUzI1NiJ9.live-secret-value.signature"), ("SHEET_ID", "my-sheet"));

        var outputs = new[]
        {
            JsonSerializer.Serialize(o),
            JsonSerializer.Serialize<object>(o),
            JsonSerializer.Serialize(o, new JsonSerializerOptions { WriteIndented = true, IncludeFields = true }),
            JsonSerializer.Serialize(o, new JsonSerializerOptions { PropertyNamingPolicy = JsonNamingPolicy.CamelCase }),
        };

        Assert.All(outputs, json =>
        {
            Assert.DoesNotContain("live-secret-value", json);
            Assert.DoesNotContain("token", json, StringComparison.OrdinalIgnoreCase);     // not even the property name
            Assert.Contains("my-sheet", json);                                              // the rest is still written
        });
    }

    [Fact]
    public void ToStringSaysWhenThereIsNoTokenRatherThanPrintingNothing()
    {
        Assert.Contains("<none>", Load(["--fixtures"], ("TMDB_TOKEN", "eyJ.a.b")).ToString());
        Assert.Contains("<none>", Load([]).ToString());
    }

    [Theory]
    [InlineData("--max-requests", "-5")]
    [InlineData("--max-requests=-5", null)]
    [InlineData("--max-requests", "-1")]
    public void ANegativeRequestLimitIsRejectedBecauseTheBudgetWouldReadItAsUnlimited(string first, string? second)
    {
        var ex = Assert.Throws<ArgumentException>(() => Load(second is null ? [first] : [first, second]));

        Assert.Contains("--max-requests 0", ex.Message);       // says how to ask for unlimited on purpose
    }

    [Fact]
    public void ANegativeRequestLimitFromTheEnvironmentIsRejectedToo()
        => Assert.Throws<ArgumentException>(() => Load([], ("MAX_REQUESTS_PER_RUN", "-3")));

    [Fact]
    public void TheEqualsFormOfAFlagIsReadSoAnIntendedZeroIsNotSilentlyFortyInstead()
    {
        var o = Load(["--max-requests=0", "--sheet-id=eq-sheet", "--cache=eq-cache", "--out=eq-out"],
                     ("MAX_REQUESTS_PER_RUN", "99"));

        Assert.Equal(0, o.MaxRequests);
        Assert.Equal("eq-sheet", o.SheetId);
        Assert.Equal("eq-cache", o.CacheRoot);
        Assert.Equal("eq-out", o.OutputRoot);
        Assert.Equal(7, Load(["--max-requests=7"]).MaxRequests);
        Assert.Equal("a=b", Load(["--sheet-id=a=b"]).SheetId);   // only the first = splits
    }

    [Fact]
    public void WhenAFlagIsGivenTwiceTheFirstWinsInEitherForm()
    {
        Assert.Equal(3, Load(["--max-requests", "3", "--max-requests=9"]).MaxRequests);
        Assert.Equal(3, Load(["--max-requests=3", "--max-requests", "9"]).MaxRequests);
    }

    [Theory]
    [InlineData("SHEET_ID")]
    [InlineData("MAX_REQUESTS_PER_RUN")]
    [InlineData("TMDB_TOKEN")]
    [InlineData("FORCE_REFRESH")]
    public void AnEmptyOrBlankEnvironmentVariableIsAbsentNotAnEmptyOverride(string name)
    {
        foreach (var blank in new[] { "", "   " })
        {
            var o = Load([], (name, blank));

            Assert.Equal(EnrichOptions.DefaultSheetId, o.SheetId);     // an unset Actions variable arrives as ""
            Assert.Equal(40, o.MaxRequests);
            Assert.Equal(string.Empty, o.Token);
            Assert.False(o.ForceRefresh);
        }
    }

    [Theory]
    [InlineData("--sheet-id")]
    [InlineData("--cache")]
    [InlineData("--out")]
    public void AnEmptyFlagValueIsAbsentInBothFormsSoTheDefaultAppliesNotAnEmptyPath(string flag)
    {
        foreach (var args in new[] { new[] { flag, "" }, [flag + "="], [flag, "  "] })
        {
            var o = Load(args);

            Assert.Equal(EnrichOptions.DefaultSheetId, o.SheetId);
            Assert.Equal(Beside("enrich-cache"), o.CacheRoot);
            Assert.Equal(Beside("src/MovieLibrary.Web/wwwroot/data"), o.OutputRoot);
        }
    }

    /// <summary>
    /// The rule is unchanged - a prefix of a known flag's name is not that flag - but the consequence is.
    /// These four used to be ignored and the defaults applied; being ignored is exactly what made a near-miss
    /// on a flag's spelling a live run against the owner's budget, so they are refused outright now.
    /// </summary>
    [Fact]
    public void AFlagThatOnlyStartsWithAKnownNameIsNotThatFlagAndIsRefusedAsUnknown()
    {
        var ex = Assert.Throws<ArgumentException>(
            () => Load(["--outdated=zzz", "--cache-old=zzz", "--sheet-identity=zzz", "--max-requests-extra=9"]));

        Assert.Contains("'--outdated=zzz'", ex.Message, StringComparison.Ordinal);
        Assert.Contains("'--cache-old=zzz'", ex.Message, StringComparison.Ordinal);
        Assert.Contains("'--sheet-identity=zzz'", ex.Message, StringComparison.Ordinal);
        Assert.Contains("'--max-requests-extra=9'", ex.Message, StringComparison.Ordinal);
    }

    /// <summary>
    /// <c>--out --fixtures</c> used to pass the guard AND turn fixture mode on. The guard walks positionally
    /// and gave the word to <c>--out</c>; <c>Switch</c> then scanned every argument by name wherever it sat
    /// and found it anyway. So a run the owner wrote as live synthesized a catalog, in silence --
    /// <c>--out --force-refresh</c> is loud only because the budget refusal happens to fire on it.
    /// </summary>
    /// <remarks>
    /// Refused rather than obeyed. Now that nothing reads a consumed word as a flag, the obedient reading is
    /// an output folder literally named <c>--fixtures</c> and a live run against the budget, which is no
    /// better than the old one. The only way to type this is a slip for <c>--out &lt;folder&gt; --fixtures</c>.
    /// </remarks>
    [Theory]
    [InlineData("--out", "--fixtures")]
    // The =-form of the taken word was the worse half: Switch read it wherever it sat, so this one turned
    // fixture mode on just as surely while looking even less like a flag to the guard.
    [InlineData("--out", "--fixtures=true")]
    [InlineData("--cache", "--max-requests=9")]
    [InlineData("--out", "--force-refresh")]
    [InlineData("--out", "--print-keys")]
    [InlineData("--store", "--fixtures")]
    [InlineData("--cache", "--fixtures")]
    [InlineData("--sheet-id", "--fixtures")]
    [InlineData("--max-requests", "--fixtures")]
    [InlineData("--out", "--store")]
    public void AValueFlagGivenAnotherFlagAsItsSeparateWordIsRefused(string valueFlag, string taken)
    {
        var ex = Assert.Throws<ArgumentException>(() => Load([valueFlag, taken], ("TMDB_TOKEN", "eyJ.a.b")));

        Assert.Contains($"'{valueFlag} {taken}'", ex.Message, StringComparison.Ordinal);
        Assert.Contains($"{valueFlag}={taken}", ex.Message, StringComparison.Ordinal);
        Assert.Contains("Nothing was read, spent or written.", ex.Message, StringComparison.Ordinal);
    }

    /// <summary>
    /// The escape hatch, and the proof that the refusal above is about the SEPARATE-WORD form only: the
    /// =-form says it on purpose, so a folder that really is called that is still reachable -- and it is a
    /// folder name, not a fixture run.
    /// </summary>
    [Fact]
    public void TheEqualsFormStillGivesAValueFlagAFlagsNameAsItsValue()
    {
        var o = Load(["--out=--fixtures"], ("TMDB_TOKEN", "eyJ.a.b"));

        Assert.Equal("--fixtures", o.OutputRoot);
        Assert.False(o.Fixtures);
        Assert.False(o.PrintKeys);
        Assert.Equal("eyJ.a.b", o.Token);        // a live run, which is what was asked for
    }

    /// <summary>
    /// A value that merely LOOKS like a flag is still a value: a path may begin with a hyphen, and
    /// <c>RequireKnownArguments</c>' own rule is that a value flag's separate word is its value whatever it
    /// looks like. Only this tool's own flag names are refused, because only those have another reading.
    /// </summary>
    [Theory]
    [InlineData("-weird-folder")]
    [InlineData("--fixture")]
    [InlineData("--printkeys")]
    public void AValueThatOnlyLooksLikeAFlagIsStillTheValue(string value)
    {
        var o = Load(["--cache", value]);

        Assert.Equal(value, o.CacheRoot);
        Assert.False(o.Fixtures);
    }

    [Fact]
    public void AnEmptyFlagValueFallsBackToTheEnvironmentValueNotStraightToTheDefault()
        => Assert.Equal("env-sheet", Load(["--sheet-id="], ("SHEET_ID", "env-sheet")).SheetId);

    // ---- boolean flags: the =true spelling, and nonsense refused ------------------------

    /// <summary>
    /// The value flags take both <c>--flag value</c> and <c>--flag=value</c>, so <c>--fixtures=true</c> is a natural
    /// spelling - and it used to mean no fixture flag at all. That run went live: it read the token, spent the default
    /// 40 real requests and wrote over the deployed data folder instead of dev-data. It is the only way a typo can
    /// spend the owner's budget.
    /// </summary>
    [Theory]
    [InlineData("--fixtures=true")]
    [InlineData("--fixtures=True")]
    [InlineData("--fixtures=TRUE")]
    public void TheEqualsTrueSpellingOfFixturesIsAFixtureRun(string arg)
    {
        var o = Load([arg], ("TMDB_TOKEN", "eyJ.a.b"));

        Assert.True(o.Fixtures);
        Assert.Equal(Beside("dev-data"), o.OutputRoot);        // not the deployed folder
        Assert.Equal(string.Empty, o.Token);           // and it cannot authenticate a request
    }

    [Theory]
    [InlineData("--fixtures=false")]
    [InlineData("--fixtures=FALSE")]
    public void TheEqualsFalseSpellingIsNotAFixtureRun(string arg)
    {
        var o = Load([arg]);

        Assert.False(o.Fixtures);
        Assert.Equal(Beside("src/MovieLibrary.Web/wwwroot/data"), o.OutputRoot);
    }

    [Fact]
    public void TheBareFlagIsStillAFixtureRun() => Assert.True(Load(["--fixtures"]).Fixtures);

    [Fact]
    public void ForceRefreshTakesTheEqualsSpellingToo()
    {
        Assert.True(Load(["--force-refresh=true", "--max-requests=0"]).ForceRefresh);
        Assert.False(Load(["--force-refresh=false"]).ForceRefresh);
    }

    [Theory]
    [InlineData("true")]
    [InlineData("True")]
    [InlineData("TRUE")]
    [InlineData(" true ")]
    public void TheForceRefreshEnvironmentVariableIsReadWhateverItsCase(string raw)
        => Assert.True(Load(["--max-requests=0"], ("FORCE_REFRESH", raw)).ForceRefresh);

    /// <summary>
    /// A value that is neither true nor false is refused, not guessed at. Read as true, <c>--fixtures=0</c> writes
    /// synthetic data where the real catalog goes; read as false, it spends the real budget. Being loud costs a run
    /// that exits before it fetches anything.
    /// </summary>
    [Theory]
    [InlineData("--fixtures=yes")]
    [InlineData("--fixtures=0")]
    [InlineData("--fixtures=1")]
    [InlineData("--fixtures=")]
    [InlineData("--force-refresh=yes")]
    [InlineData("--force-refresh=no")]
    public void ABooleanFlagGivenSomethingThatIsNotTrueOrFalseIsRefused(string arg)
    {
        var ex = Assert.Throws<ArgumentException>(() => Load([arg]));

        Assert.Contains("must be true or false", ex.Message);
        Assert.Contains(arg.Split('=')[0], ex.Message);          // and names which flag it was
    }

    [Fact]
    public void AnUnreadableForceRefreshEnvironmentValueIsRefusedRatherThanReadAsFalse()
    {
        var ex = Assert.Throws<ArgumentException>(() => Load([], ("FORCE_REFRESH", "1")));

        Assert.Contains("FORCE_REFRESH must be true or false, not '1'", ex.Message);
        Assert.Contains("FORCE_REFRESH=true", ex.Message);       // how to write what was meant
    }

    /// <summary>
    /// The flag beats the environment, the same way <c>--sheet-id</c> and <c>--max-requests</c> do. Saying
    /// <c>--force-refresh=false</c> out loud and getting a forced refresh because an Actions variable is still set
    /// would be the worst of both.
    /// </summary>
    [Fact]
    public void AnExplicitBooleanFlagWinsOverTheEnvironment()
    {
        Assert.False(Load(["--force-refresh=false"], ("FORCE_REFRESH", "true")).ForceRefresh);
        Assert.True(Load(["--force-refresh=true", "--max-requests=0"], ("FORCE_REFRESH", "false")).ForceRefresh);
    }

    /// <inheritdoc cref="AFlagThatOnlyStartsWithAKnownNameIsNotThatFlagAndIsRefusedAsUnknown"/>
    [Fact]
    public void AFlagThatOnlyStartsWithABooleanFlagsNameIsNotThatFlagAndIsRefusedAsUnknown()
    {
        var ex = Assert.Throws<ArgumentException>(() => Load(["--fixtures-only=true", "--force-refreshing=true"]));

        Assert.Contains("'--fixtures-only=true'", ex.Message, StringComparison.Ordinal);
        Assert.Contains("'--force-refreshing=true'", ex.Message, StringComparison.Ordinal);
    }

    // ---- the token as it was pasted -----------------------------------------------------

    /// <summary>
    /// The secret is pasted by hand into GitHub's UI, so a <c>Bearer </c> prefix or a pair of quotes comes with it.
    /// Uncleaned, <c>TmdbAuth.Detect</c>'s <c>StartsWith("eyJ")</c> test fails, the v4 token is sent as a v3
    /// <c>api_key</c> query value, and the run dies on request one with a 401 whose advice names the secret but not
    /// what is wrong with it.
    /// </summary>
    [Theory]
    [InlineData("Bearer eyJhbGciOiJIUzI1NiJ9.body.sig")]
    [InlineData("bearer eyJhbGciOiJIUzI1NiJ9.body.sig")]
    [InlineData("BEARER eyJhbGciOiJIUzI1NiJ9.body.sig")]
    [InlineData("\"eyJhbGciOiJIUzI1NiJ9.body.sig\"")]
    [InlineData("'eyJhbGciOiJIUzI1NiJ9.body.sig'")]
    [InlineData("\"Bearer eyJhbGciOiJIUzI1NiJ9.body.sig\"")]
    [InlineData("Bearer  eyJhbGciOiJIUzI1NiJ9.body.sig")]
    [InlineData("  eyJhbGciOiJIUzI1NiJ9.body.sig  ")]
    [InlineData("eyJhbGciOiJIUzI1NiJ9.body.sig\"")]
    public void APastedBearerPrefixOrQuoteIsStrippedFromTheToken(string pasted)
        => Assert.Equal("eyJhbGciOiJIUzI1NiJ9.body.sig", Load([], ("TMDB_TOKEN", pasted)).Token);

    [Theory]
    [InlineData("eyJhbGciOiJIUzI1NiJ9.body.sig")]                 // a v4 read access token
    [InlineData("0123456789abcdef0123456789abcdef")]              // a v3 api key
    public void ACleanlyPastedCredentialIsHandedOnExactlyAsItIs(string pasted)
        => Assert.Equal(pasted, Load([], ("TMDB_TOKEN", pasted)).Token);

    /// <summary>
    /// Nothing but a prefix or quotes is not a credential, and counts as no token at all - which the run then reports
    /// as "TMDB_TOKEN is not set", before fetching anything.
    /// </summary>
    [Theory]
    [InlineData("Bearer ")]
    [InlineData("\"\"")]
    [InlineData("''")]
    public void AValueThatIsNothingButAPrefixOrQuotesCountsAsNoTokenAtAll(string pasted)
        => Assert.Equal(string.Empty, Load([], ("TMDB_TOKEN", pasted)).Token);

    [Fact]
    public void TheWordBearerInsideATokenIsNotTouched()
        // Only a leading "Bearer " goes. A credential is base64url or hex, so this cannot arise - but a rule that
        // rewrote the middle of a secret would be a bad rule.
        => Assert.Equal("eyJ.Bearer.sig", Load([], ("TMDB_TOKEN", "eyJ.Bearer.sig")).Token);

    // ---- ReadEnvironment ---------------------------------------------------------------

    private string EnvFile(params string[] lines)
    {
        Directory.CreateDirectory(_dir);
        var path = Path.Combine(_dir, ".env");
        File.WriteAllLines(path, lines);
        return path;
    }

    private string UniqueName(string stem)
    {
        var name = $"ML_T15_{stem}_{Guid.NewGuid():N}";
        _envVars.Add(name);
        return name;
    }

    [Fact]
    public void ReadsKeyValueLinesFromTheEnvFile()
    {
        var key = UniqueName("PLAIN");
        var values = EnrichOptions.ReadEnvironment(EnvFile($"{key}=plain-value"));

        Assert.Equal("plain-value", values[key]);
    }

    [Fact]
    public void IgnoresBlankLinesCommentsAndLinesWithoutAKey()
    {
        var kept = UniqueName("KEPT");
        var noEquals = UniqueName("NOEQUALS");
        var commented = UniqueName("COMMENTED");
        var values = EnrichOptions.ReadEnvironment(EnvFile(
            "", "   ", "# a comment", $"   # {commented}=never",
            noEquals, "=orphan-value", $"{kept}=yes"));

        Assert.Equal("yes", values[kept]);
        Assert.False(values.ContainsKey(noEquals));
        Assert.DoesNotContain(values.Keys, k => k.Contains(commented, StringComparison.Ordinal));
        Assert.DoesNotContain("orphan-value", values.Values);
    }

    [Fact]
    public void TrimsWhitespaceAndStripsQuotesAroundAValue()
    {
        var a = UniqueName("QUOTED");
        var b = UniqueName("SPACED");
        var values = EnrichOptions.ReadEnvironment(EnvFile($"{a}=\"quoted value\"", $"  {b}  =  spaced  "));

        Assert.Equal("quoted value", values[a]);
        Assert.Equal("spaced", values[b]);
    }

    [Fact]
    public void ValueKeepsEveryEqualsSignAfterTheFirstSoPaddedTokensSurvive()
    {
        var key = UniqueName("PADDED");
        var values = EnrichOptions.ReadEnvironment(EnvFile($"{key}=abc==="));

        Assert.Equal("abc===", values[key]);
    }

    [Fact]
    public void AnEmptyValueIsTreatedAsUnsetNotAsAnEmptyOverride()
    {
        var key = UniqueName("EMPTY");
        var values = EnrichOptions.ReadEnvironment(EnvFile($"{key}=", $"{key}=\"\""));

        Assert.False(values.ContainsKey(key));
    }

    [Fact]
    public void RealEnvironmentVariablesWinSoCiIsNeverShadowedByAStrayFile()
    {
        var key = UniqueName("PRECEDENCE");
        Environment.SetEnvironmentVariable(key, "from-the-process");

        var values = EnrichOptions.ReadEnvironment(EnvFile($"{key}=from-the-file"));

        Assert.Equal("from-the-process", values[key]);
    }

    [Fact]
    public void AMissingEnvFileIsFineAndTheProcessEnvironmentStillComesThrough()
    {
        var key = UniqueName("NOFILE");
        Environment.SetEnvironmentVariable(key, "present");

        var values = EnrichOptions.ReadEnvironment(Path.Combine(_dir, "does-not-exist.env"));

        Assert.Equal("present", values[key]);
    }

    [Fact]
    public void KeysAreCaseInsensitiveLikeWindowsEnvironmentVariables()
    {
        var key = UniqueName("CASE");
        var values = EnrichOptions.ReadEnvironment(EnvFile($"{key}=v"));

        Assert.Equal("v", values[key.ToLowerInvariant()]);
    }

    // ---- --print-keys: a diagnostic that must never be able to spend a request --------------

    [Fact]
    public void PrintKeysIsOffUnlessItIsAskedFor()
    {
        Assert.False(Load([]).PrintKeys);
        Assert.False(Load(["--fixtures"]).PrintKeys);
    }

    [Theory]
    [InlineData("--print-keys")]
    [InlineData("--print-keys=true")]
    [InlineData("--print-keys=TRUE")]
    public void BothSpellingsOfPrintKeysAreAPrintKeysRun(string arg)
    {
        var o = Load([arg], ("TMDB_TOKEN", "eyJ.a.b"));

        Assert.True(o.PrintKeys);
        // The same rule as --fixtures: a run that is not allowed to make a request may not carry the
        // credential for one either. A near-miss on this flag's spelling is otherwise a plausible way to
        // spend the owner's budget while expecting to spend none.
        Assert.Equal(string.Empty, o.Token);
    }

    [Fact]
    public void TheEqualsFalseSpellingOfPrintKeysIsAnOrdinaryRun()
    {
        var o = Load(["--print-keys=false"], ("TMDB_TOKEN", "eyJ.a.b"));

        Assert.False(o.PrintKeys);
        Assert.Equal("eyJ.a.b", o.Token);
    }

    [Fact]
    public void APrintKeysRunStillWritesNothingToTheDeployedDataFolderBecauseItWritesNothingAtAll()
    {
        // It is NOT --fixtures, so OutputRoot keeps its real value; EnrichRun returns before anything is
        // written, which is where that is enforced (EnrichRunPrintKeysTests).
        var o = Load(["--print-keys"]);

        Assert.Equal(Beside("src/MovieLibrary.Web/wwwroot/data"), o.OutputRoot);
        Assert.False(o.Fixtures);
    }

    [Fact]
    public void ToStringSaysWhetherThisIsAPrintKeysRun()
        => Assert.Contains("PrintKeys = True", Load(["--print-keys"]).ToString(), StringComparison.Ordinal);

    // ---- an argument this tool does not know stops the run -----------------------------------

    /// <summary>
    /// Flags are read by name, and anything else used to be ignored. A typo therefore parsed as an ORDINARY
    /// LIVE RUN: the real token, the default 40 requests, and the deployed data folder. The only thing
    /// between that and the owner's paid budget was the missing-token guard, which bites precisely when his
    /// token is set - that is, never when it would matter.
    /// </summary>
    [Theory]
    [InlineData("--fixture")]            // --fixtures
    [InlineData("--printkeys")]          // --print-keys
    [InlineData("--print_keys")]
    [InlineData("--print-key")]
    [InlineData("-fixtures")]            // one hyphen
    [InlineData("--force_refresh")]
    [InlineData("nonsense")]
    [InlineData("")]
    public void AnUnrecognizedArgumentStopsTheRunRatherThanBeingIgnored(string arg)
    {
        var ex = Assert.Throws<ArgumentException>(() => Load([arg], ("TMDB_TOKEN", "eyJ.a.b")));

        Assert.Contains($"'{arg}'", ex.Message, StringComparison.Ordinal);
        Assert.Contains("--print-keys", ex.Message, StringComparison.Ordinal);   // and says what it does take
        Assert.Contains("--fixtures", ex.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void EveryFlagThisToolSupportsIsStillAccepted()
    {
        // The guard's own blind spot, pinned from the other side: a flag left out of the recognized list
        // would parse perfectly and then be refused as the argument that spells it.
        var o = Load(["--fixtures", "--print-keys", "--force-refresh", "--max-requests", "0",
                      "--sheet-id", "s", "--cache", "c", "--out", "o", "--store", "st.json"]);

        Assert.True(o.Fixtures);
        Assert.True(o.PrintKeys);
        Assert.True(o.ForceRefresh);
        Assert.Equal(0, o.MaxRequests);
        Assert.Equal("s", o.SheetId);
        Assert.Equal("c", o.CacheRoot);
        Assert.Equal("o", o.OutputRoot);
        Assert.Equal("st.json", o.StoreFile);
    }

    [Fact]
    public void TheEqualsFormOfEveryValueFlagIsAcceptedToo()
    {
        var o = Load(["--max-requests=3", "--sheet-id=s", "--cache=c", "--out=o", "--store=st.json"]);

        Assert.Equal(3, o.MaxRequests);
        Assert.Equal("st.json", o.StoreFile);
    }

    /// <summary>
    /// A value flag's separate word is its value whatever it looks like, because that is what <c>Flag</c>
    /// does with it. A guard that read a hyphenated value as an argument of its own would refuse a perfectly
    /// good command line - and that is the one failure mode here that costs more than the bug.
    /// </summary>
    [Fact]
    public void TheValueOfAKnownFlagIsNeverReadAsAnArgumentOfItsOwn()
    {
        Assert.Equal("--not-a-flag", Load(["--sheet-id", "--not-a-flag"]).SheetId);
        Assert.Equal("-5", Load(["--out", "-5"]).OutputRoot);
    }

    [Fact]
    public void TheWorkflowsOwnCommandLineIsEmptyAndIsAccepted()
    {
        // .github/workflows/main.yml runs `dotnet run --project src/MovieLibrary.Enrich -c Release`:
        // `-c Release` is a dotnet run option and never reaches args. If that ever changes, this guard is
        // the thing that would break the deploy.
        var o = Load([]);

        Assert.Equal(40, o.MaxRequests);
        Assert.False(o.PrintKeys);
    }
}
