namespace MovieLibrary.Web.A11y.Harness;

/// <summary>
/// A <see cref="FactAttribute"/> that reports itself Skipped, with the command that would make it run, whenever
/// <see cref="Gate.Unavailable"/> says this machine has no published site or no browser.
/// </summary>
/// <remarks>
/// xunit v2 declares <c>Skip</c> virtual and reads it off the live attribute instance during discovery, so
/// overriding the getter is the only mechanism on this stack that produces a real Skipped result. Rule T3
/// explains why the obvious alternatives do not: <c>Assert.Skip</c> is v3, and the v2 engine reports a thrown
/// <c>SkipException</c> as Failed. An explicit <c>Skip</c> still wins, so a test can be parked by hand.
/// </remarks>
public sealed class BrowserFactAttribute : FactAttribute
{
    private string? parked;

    public override string? Skip
    {
        get => parked ?? Gate.Unavailable;
        set => parked = value;
    }
}

/// <summary><see cref="BrowserFactAttribute"/> for a theory. Same mechanism, same reasons.</summary>
public sealed class BrowserTheoryAttribute : TheoryAttribute
{
    private string? parked;

    public override string? Skip
    {
        get => parked ?? Gate.Unavailable;
        set => parked = value;
    }
}

/// <summary>
/// A <see cref="FactAttribute"/> for a scan of the EDITOR, which reports itself Skipped - with the two
/// commands that would make it run - whenever <see cref="Gate.EditorUnavailable"/> says there is no browser
/// or no dev server with the editor on it.
/// </summary>
/// <remarks>
/// <para>
/// Same mechanism as <see cref="BrowserFactAttribute"/> and the same reasons; what differs is the condition.
/// The editor is not in a Release payload and not at a static host, so it cannot be reached through
/// <see cref="Gate.SiteRootVariable"/> or <see cref="Gate.BaseUrlVariable"/> at all, and a scan keyed to
/// either would fail on every machine that followed their documented meaning rather than skipping.
/// </para>
/// <para>
/// <b>These rows therefore SKIP in CI, and that is the design and not an oversight.</b>
/// <c>.github/workflows/a11y.yml</c> sets <see cref="Gate.SiteRootVariable"/> and never
/// <see cref="Gate.EditorUrlVariable"/>, so no pull request pays for a dev server, a Debug build or a scan of
/// a screen that is not deployed. Rule T2 says a skipped test claims nothing, so this claims nothing there -
/// and <c>GateAvailabilityTests.TheEditorSkipReasonNamesTheCommandsThatRunTheScan</c> is what keeps the skip
/// legible rather than mute.
/// </para>
/// </remarks>
public sealed class EditorScanAttribute : FactAttribute
{
    private string? parked;

    public override string? Skip
    {
        get => parked ?? Gate.EditorUnavailable;
        set => parked = value;
    }
}

/// <summary>
/// A <see cref="BrowserFactAttribute"/> for a MEASUREMENT: a test that prints numbers and asserts nothing about
/// them, opening many browser sessions to do it. It skips unless <c>A11Y_MEASURE</c> is set to <c>1</c>, so a
/// routine gate run does not pay for it.
/// </summary>
/// <remarks>
/// Run them with <c>A11Y_MEASURE=1</c> beside the usual <c>A11Y_SITE_ROOT</c> and <c>A11Y_BROWSER_CHANNEL</c>. A
/// skipped test claims nothing (rule T2), and these claim nothing by design.
/// </remarks>
public sealed class MeasurementFactAttribute : FactAttribute
{
    public const string Variable = "A11Y_MEASURE";

    private string? parked;

    public override string? Skip
    {
        get => parked ?? Gate.Unavailable
            ?? (Environment.GetEnvironmentVariable(Variable) == "1"
                ? null
                : $"A measurement that opens many browser sessions and asserts nothing. Set {Variable}=1 to run it.");
        set => parked = value;
    }
}

/// <summary><see cref="MeasurementFactAttribute"/> for a theory.</summary>
public sealed class MeasurementTheoryAttribute : TheoryAttribute
{
    private string? parked;

    public override string? Skip
    {
        get => parked ?? Gate.Unavailable
            ?? (Environment.GetEnvironmentVariable(MeasurementFactAttribute.Variable) == "1"
                ? null
                : $"A measurement that opens many browser sessions and asserts nothing. Set {MeasurementFactAttribute.Variable}=1 to run it.");
        set => parked = value;
    }
}
