using System.Diagnostics;

namespace MovieLibrary.Web.Tests;

/// <summary>
/// Runs one of this suite's node specs against the real script it is about.
/// </summary>
/// <remarks>
/// <b>Shared by every script spec, because the runner is not the interesting part.</b> What each spec
/// proves is in its own .mjs file; this is the twenty lines of process plumbing around it -- redirect both
/// streams, wait with a timeout rather than for ever, kill the tree if it hangs, and put stdout AND stderr
/// into the failure message, since a spec that fails reports the case it failed on stderr and the cases it
/// passed on stdout. A copy of this per spec is how the second one ends up without the timeout.
/// </remarks>
internal static class NodeSpec
{
    /// <summary>
    /// Runs <paramref name="spec"/> with <paramref name="script"/> as its one argument and fails the test
    /// unless node exits 0. Both paths are asserted to exist first, because a spec that cannot find its
    /// subject would otherwise exit non-zero for a reason that has nothing to do with the script.
    /// </summary>
    public static async Task RunAsync(string spec, string script)
    {
        Assert.True(File.Exists(spec), $"the spec is missing: {spec}");
        Assert.True(File.Exists(script), $"the script is missing: {script}");

        var info = new ProcessStartInfo(Node.Path!)
        {
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true,
        };
        info.ArgumentList.Add(spec);
        info.ArgumentList.Add(script);

        using var process = Process.Start(info)!;
        var output = process.StandardOutput.ReadToEndAsync();
        var errors = process.StandardError.ReadToEndAsync();

        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(60));
        try
        {
            await process.WaitForExitAsync(timeout.Token);
        }
        catch (OperationCanceledException)
        {
            process.Kill(entireProcessTree: true);
            Assert.Fail($"the node spec did not finish within 60 seconds: {spec}");
        }

        Assert.True(process.ExitCode == 0,
            $"node exited {process.ExitCode}.{Environment.NewLine}stdout:{Environment.NewLine}{await output}"
            + $"{Environment.NewLine}stderr:{Environment.NewLine}{await errors}");
    }
}
