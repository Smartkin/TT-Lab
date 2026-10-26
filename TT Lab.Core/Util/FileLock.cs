using System;
using System.Diagnostics;
using System.IO;
using System.Threading;
using System.Threading.Tasks;

namespace TT_Lab.Util;

// A lock on a file that holds between processes (TT Labs and ModManagers sharing the user's folders) and within one: the file is opened with
// FileShare.None, which Windows refuses every other open of and .NET on Linux takes as an exclusive flock of the open file. The file stays
// once it's let go of: deleting it would let a process still waiting on the old file and another making a new one both hold the lock
internal sealed class FileLock : IDisposable
{
    private const int FirstWaitMilliseconds = 10;
    private const int LongestWaitMilliseconds = 250;

    private FileStream? _stream;

    private FileLock(string lockFile, FileStream stream)
    {
        LockFile = lockFile;
        _stream = stream;
    }

    public string LockFile { get; }

    // Null while another holder, of this process or another, has it. The lock file's folder is made when it isn't there
    public static FileLock? TryAcquire(string lockFile)
    {
        var path = Path.GetFullPath(lockFile);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        try
        {
            return new FileLock(path, new FileStream(path, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None, 1));
        }
        catch (IOException exception) when (IsHeldElsewhere(exception))
        {
            return null;
        }
    }

    // Tried again until the timeout (Timeout.InfiniteTimeSpan never gives up), a TimeoutException then
    public static FileLock Acquire(string lockFile, TimeSpan timeout, CancellationToken cancellationToken = default)
    {
        CheckTimeout(timeout);
        var waited = Stopwatch.StartNew();
        var wait = FirstWaitMilliseconds;
        while (true)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (TryAcquire(lockFile) is { } acquired)
            {
                return acquired;
            }

            cancellationToken.WaitHandle.WaitOne(NextWait(lockFile, timeout, waited, ref wait));
        }
    }

    public static async Task<FileLock> AcquireAsync(string lockFile, TimeSpan timeout, CancellationToken cancellationToken = default)
    {
        CheckTimeout(timeout);
        var waited = Stopwatch.StartNew();
        var wait = FirstWaitMilliseconds;
        while (true)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (TryAcquire(lockFile) is { } acquired)
            {
                return acquired;
            }

            await Task.Delay(NextWait(lockFile, timeout, waited, ref wait), cancellationToken).ConfigureAwait(false);
        }
    }

    public void Dispose()
    {
        Interlocked.Exchange(ref _stream, null)?.Dispose();
    }

    private static void CheckTimeout(TimeSpan timeout)
    {
        if (timeout < TimeSpan.Zero && timeout != Timeout.InfiniteTimeSpan)
        {
            throw new ArgumentOutOfRangeException(nameof(timeout), timeout, "A timeout can't be negative");
        }
    }

    // Waits grow from 10 ms to 250 ms between tries and never go past the timeout
    private static int NextWait(string lockFile, TimeSpan timeout, Stopwatch waited, ref int wait)
    {
        var next = wait;
        wait = Math.Min(wait * 2, LongestWaitMilliseconds);
        if (timeout == Timeout.InfiniteTimeSpan)
        {
            return next;
        }

        var left = timeout - waited.Elapsed;
        if (left <= TimeSpan.Zero)
        {
            throw new TimeoutException($"{Path.GetFullPath(lockFile)} stayed locked by another holder for {timeout.TotalSeconds:0.###} s");
        }

        return (int)Math.Max(1, Math.Min(next, Math.Ceiling(left.TotalMilliseconds)));
    }

    // Windows' sharing and lock violations, and the EWOULDBLOCK of .NET's flock (11 on Linux, 35 on the BSDs): other failures (no folder,
    // no access, a read-only disk) aren't someone holding the lock and go to the caller
    private static bool IsHeldElsewhere(IOException exception)
    {
        if (exception.GetType() != typeof(IOException))
        {
            return false;
        }

        if (OperatingSystem.IsWindows())
        {
            return (exception.HResult & 0xFFFF) is 32 or 33;
        }

        return exception.HResult == (OperatingSystem.IsLinux() ? 11 : 35);
    }
}
