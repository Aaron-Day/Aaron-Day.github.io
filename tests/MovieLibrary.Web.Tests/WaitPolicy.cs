using System.Runtime.CompilerServices;
using Bunit;

namespace MovieLibrary.Web.Tests;

/// <summary>
/// How long a bUnit "WaitFor" may wait in this suite, set once for the whole assembly.
/// </summary>
/// <remarks>
/// <b>Why this exists.</b> The suite holds 198 "WaitFor" calls and not one of them passed a timeout, so every
/// one ran on bUnit's default of one second (documented on <c>BunitContext.DefaultWaitTimeout</c>). Three
/// tests in the page-state family have been seen to fail once and then pass on the next three runs, which is
/// the signature of a machine that stalled rather than a component that is wrong. Giving those three a
/// timeout of their own would have left the other 195 on the hazard that produced them, and the next test
/// written would have inherited it too.
/// <para><b>Why a module initializer and not a base class.</b> <c>DefaultWaitTimeout</c> is STATIC. A base
/// test context setting it in its constructor would therefore be setting a process-wide value from whichever
/// test happened to build the first context -- the policy would read as per-context while behaving globally,
/// and a class that built no context would run under whatever its neighbours had already set. A module
/// initializer runs once, before any test in the assembly, and leaves all 198 call sites and all 39 context
/// constructions exactly as they were.</para>
/// <para><b>Ten seconds is a margin, NOT a budget.</b> A wait returns the moment its condition holds, so on a
/// green run this costs nothing: no passing test waits a millisecond longer than it already did. What changes
/// is the failing case, where an assertion that will never pass now takes ten seconds to say so instead of
/// one. That is the whole cost and it is paid only on a red build. A wait that genuinely needs anything close
/// to ten seconds is a defect in the component under test, and raising this number again would be the wrong
/// answer to it.</para>
/// </remarks>
internal static class WaitPolicy
{
    /// <summary>See this type's remarks: a margin against a stalled machine, not a performance budget.</summary>
    internal static readonly TimeSpan Timeout = TimeSpan.FromSeconds(10);

    [ModuleInitializer]
    internal static void Apply() => BunitContext.DefaultWaitTimeout = Timeout;
}
