using System.Diagnostics;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using TT_Lab.Util;

namespace TT_Lab.Tests.Util;

// Two TT Labs, a TT Lab and a ModManager, or two threads of one share the user's folders: one of them holds a lock at a time
public sealed class FileLockTests : IDisposable
{
    private readonly string _folder = Path.Combine(Path.GetTempPath(), "TT Lab Tests", Guid.NewGuid().ToString("N"));

    private string LockFile => Path.Combine(_folder, "locks", ".lock");

    public void Dispose()
    {
        if (Directory.Exists(_folder))
        {
            Directory.Delete(_folder, true);
        }
    }

    [Fact]
    public void ASecondHolderOfTheSameProcessWaitsForTheFirst()
    {
        var first = FileLock.TryAcquire(LockFile);
        Assert.NotNull(first);
        Assert.Null(FileLock.TryAcquire(LockFile));

        first.Dispose();
        first.Dispose();
        using var second = FileLock.TryAcquire(LockFile);
        Assert.NotNull(second);
        Assert.Equal(Path.GetFullPath(LockFile), second.LockFile);
    }

    // Deleting it on release would let a holder waiting on the old file and one making a new file both hold the lock
    [Fact]
    public void TheLockFileStays()
    {
        FileLock.TryAcquire(LockFile)!.Dispose();

        Assert.True(File.Exists(LockFile));
    }

    [Fact]
    public async Task AcquiringGivesUpAfterTheTimeout()
    {
        using var held = FileLock.TryAcquire(LockFile);

        var waited = Stopwatch.StartNew();
        await Assert.ThrowsAsync<TimeoutException>(() => FileLock.AcquireAsync(LockFile, TimeSpan.FromMilliseconds(200), CancellationToken.None));
        Assert.True(waited.Elapsed >= TimeSpan.FromMilliseconds(150), $"Gave up after {waited.Elapsed}");
        Assert.Throws<TimeoutException>(() => FileLock.Acquire(LockFile, TimeSpan.Zero));
        Assert.Throws<ArgumentOutOfRangeException>(() => FileLock.Acquire(LockFile, TimeSpan.FromSeconds(-2)));
    }

    [Fact]
    public async Task AcquiringWaitsForTheHolderToLetGo()
    {
        var held = FileLock.TryAcquire(LockFile)!;

        var waiting = FileLock.AcquireAsync(LockFile, TimeSpan.FromSeconds(30), CancellationToken.None);
        await Task.Delay(200);
        Assert.False(waiting.IsCompleted);
        held.Dispose();

        using var acquired = await waiting.WaitAsync(TimeSpan.FromSeconds(30));
        Assert.NotNull(acquired);
    }

    [Fact]
    public async Task AcquiringStopsWhenCancelled()
    {
        using var held = FileLock.TryAcquire(LockFile);
        using var cancellation = new CancellationTokenSource(TimeSpan.FromMilliseconds(100));

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => FileLock.AcquireAsync(LockFile, Timeout.InfiniteTimeSpan, cancellation.Token));
        Assert.ThrowsAny<OperationCanceledException>(() => FileLock.Acquire(LockFile, Timeout.InfiniteTimeSpan, cancellation.Token));
    }

    [Fact]
    public async Task TheLockHoldsBetweenProcesses()
    {
        using (var child = StartChild("hold"))
        {
            Assert.Equal("held", await ReadLine(child));
            Assert.Null(FileLock.TryAcquire(LockFile));

            var waiting = FileLock.AcquireAsync(LockFile, TimeSpan.FromSeconds(60), CancellationToken.None);
            await Task.Delay(200);
            Assert.False(waiting.IsCompleted);
            await child.StandardInput.WriteLineAsync("let go");
            await child.StandardInput.FlushAsync();
            using var acquired = await waiting.WaitAsync(TimeSpan.FromSeconds(60));
            await Exited(child);

            using var other = StartChild("try");
            Assert.Equal("busy", await ReadLine(other));
            await Exited(other);
        }

        using var last = StartChild("try");
        Assert.Equal("held", await ReadLine(last));
        await Exited(last);
    }

    // The test assembly run again, by dotnet exec: the module initializer runs before its entry point (the test SDK's, which does nothing)
    private Process StartChild(string mode)
    {
        var start = new ProcessStartInfo(DotnetHost())
        {
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false
        };
        start.ArgumentList.Add("exec");
        start.ArgumentList.Add(typeof(FileLockTests).Assembly.Location);
        start.Environment[FileLockChild.LockFileVariable] = LockFile;
        start.Environment[FileLockChild.ModeVariable] = mode;
        return Process.Start(start)!;
    }

    private static async Task<string?> ReadLine(Process child)
    {
        var line = await child.StandardOutput.ReadLineAsync().WaitAsync(TimeSpan.FromSeconds(60));
        if (line is not ("held" or "busy"))
        {
            Assert.Fail($"The child answered {line ?? "nothing"}: {await child.StandardError.ReadToEndAsync()}");
        }

        return line;
    }

    private static async Task Exited(Process child)
    {
        await child.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(60));
        Assert.Equal(0, child.ExitCode);
    }

    private static string DotnetHost()
    {
        var name = OperatingSystem.IsWindows() ? "dotnet.exe" : "dotnet";
        if (Environment.GetEnvironmentVariable("DOTNET_HOST_PATH") is { Length: > 0 } host && File.Exists(host))
        {
            return host;
        }

        if (Environment.ProcessPath is { } process && Path.GetFileName(process).Equals(name, StringComparison.OrdinalIgnoreCase))
        {
            return process;
        }

        // The runtime is shared/Microsoft.NETCore.App/<version> of the dotnet folder
        return Path.GetFullPath(Path.Combine(RuntimeEnvironment.GetRuntimeDirectory(), "..", "..", "..", name));
    }
}

// The other process of FileLockTests: told the lock file, it takes the lock, says whether it got it and, to hold it, keeps it until a line
// comes in (or its input closes, its test gone)
internal static class FileLockChild
{
    public const string LockFileVariable = "TTL_FILE_LOCK_CHILD";
    public const string ModeVariable = "TTL_FILE_LOCK_CHILD_MODE";

#pragma warning disable CA2255
    [ModuleInitializer]
#pragma warning restore CA2255
    internal static void RunIfAsked()
    {
        var lockFile = Environment.GetEnvironmentVariable(LockFileVariable);
        if (string.IsNullOrEmpty(lockFile))
        {
            return;
        }

        var exitCode = 0;
        try
        {
            using var held = FileLock.TryAcquire(lockFile);
            Console.Out.WriteLine(held == null ? "busy" : "held");
            Console.Out.Flush();
            if (held != null && Environment.GetEnvironmentVariable(ModeVariable) == "hold")
            {
                Console.In.ReadLine();
            }
        }
        catch (Exception exception)
        {
            Console.Error.WriteLine(exception);
            exitCode = 2;
        }

        Environment.Exit(exitCode);
    }
}
