using System.Diagnostics;
using TT_Lab.Tools.Engine;

namespace TT_Lab.Tests.Tools;

// The engine tools' processes on this system: output and errors a line each, the exit code, variables set and taken out, a program that isn't
// there refused, and a cancelled wait killing what runs
public sealed class EngineProcessesTests
{
    private static EngineCommand Shell(string script, IReadOnlyDictionary<string, string?>? environment = null)
    {
        var command = OperatingSystem.IsWindows() ? new EngineCommand("cmd.exe", ["/d", "/c", script]) : new EngineCommand("/bin/sh", ["-c", script]);
        return command with { Environment = environment ?? new Dictionary<string, string?>() };
    }

    [Fact]
    public async Task AProgramsLinesAndExitCodeAreKept()
    {
        var script = OperatingSystem.IsWindows() ? "echo out& echo err 1>&2& exit /b 3" : "echo out; echo err >&2; exit 3";
        var told = new List<string>();

        var result = await EngineProcesses.RunAsync(Shell(script), CancellationToken.None, line =>
        {
            lock (told)
            {
                told.Add(line);
            }
        });

        Assert.Equal(3, result.ExitCode);
        Assert.False(result.Succeeded);
        Assert.Equal(["err", "out"], result.Output.Select(line => line.Trim()).Order());
        Assert.Equal(2, told.Count);
        Assert.Contains("out", result.Tail());
    }

    [Fact]
    public async Task VariablesAreSetAndTakenOut()
    {
        var name = $"TT_LAB_ENGINE_TEST_{Guid.NewGuid():N}";
        Environment.SetEnvironmentVariable(name, "inherited");
        try
        {
            var script = OperatingSystem.IsWindows() ? $"echo [%TT_LAB_ENGINE_SET%] [%{name}%]" : $"echo \"[$TT_LAB_ENGINE_SET] [${name}]\"";
            var result = await EngineProcesses.RunAsync(Shell(script, new Dictionary<string, string?> { ["TT_LAB_ENGINE_SET"] = "a b", [name] = null }),
                CancellationToken.None);

            Assert.True(result.Succeeded);
            Assert.StartsWith("[a b] [", result.Output.Single());
            Assert.DoesNotContain("inherited", result.Output.Single());
        }
        finally
        {
            Environment.SetEnvironmentVariable(name, null);
        }
    }

    [Fact]
    public void AProgramThatIsntThereIsRefused()
    {
        var missing = Path.Combine(Path.GetTempPath(), $"no_such_program_{Guid.NewGuid():N}");

        var refused = Assert.Throws<EngineProcessException>(() => EngineProcesses.Start(new EngineCommand(missing, []), _ => { }));

        Assert.Contains(missing, refused.Message);
    }

    // The program and what it started: a shell waiting for a child it printed the PID of, both gone once the wait is cancelled
    [Fact]
    public async Task ACancelledWaitKillsTheProgram()
    {
        using var cancel = new CancellationTokenSource();
        var pids = new List<int>();
        var watch = Stopwatch.StartNew();

        var running = EngineProcesses.RunAsync(EngineBuildTests.LongRunningChild(), cancel.Token, line =>
        {
            if (int.TryParse(line.Trim(), out var pid))
            {
                lock (pids)
                {
                    pids.Add(pid);
                }
            }
        });
        await EngineBuildTests.WaitUntil(() => pids.Count > 0);
        Assert.False(EngineBuildTests.IsGone(pids[0]));
        cancel.Cancel();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => running);

        await EngineBuildTests.WaitUntil(() => EngineBuildTests.IsGone(pids[0]));
        Assert.True(watch.Elapsed < TimeSpan.FromSeconds(30), $"The wait took {watch.Elapsed}");
    }
}
