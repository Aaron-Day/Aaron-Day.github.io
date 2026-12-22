using Bunit;

namespace MovieLibrary.Web.Tests;

public class WaitPolicyTests
{
    [Fact]
    public void TheWaitPolicyIsAppliedToTheAssemblyAndIsLongerThanBunitsOwnDefault()
    {
        // Not a reading-back of the constant: if WaitPolicy.Apply had not run, or were removed, this static
        // would still hold bUnit's own default and this assertion is what would catch it.
        Assert.Equal(WaitPolicy.Timeout, BunitContext.DefaultWaitTimeout);

        // AND THE ASSERTION ABOVE CANNOT FAIL FOR THE REASON THAT MATTERS, on its own. It compares the static
        // against the constant it was assigned from, so it holds just as well if the policy were set to bUnit's
        // own one second and this type changed nothing at all. One second is the default documented in the
        // package's remarks for BunitContext.DefaultWaitTimeout -- an outside fact, which is what makes this
        // second check independent of the first.
        Assert.True(
            WaitPolicy.Timeout > TimeSpan.FromSeconds(1),
            $"The wait policy is {WaitPolicy.Timeout}, which is not longer than bUnit's 1s default, so every "
            + "WaitFor in this suite is back on the timeout the flakes came from.");
    }
}
