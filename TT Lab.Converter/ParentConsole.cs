using System;
using System.Runtime.InteropServices;

namespace TT_Lab.Converter;

// A WinExe has no console of its own: the terminal it was started from gets its output by attaching to it, before anything uses the console.
// Windows' shells don't wait for a GUI program, a script waits with start /wait or a pipe
internal static class ParentConsole
{
    private const uint AttachParentProcess = 0xFFFFFFFF;

    public static void Attach()
    {
        if (OperatingSystem.IsWindows())
        {
            AttachConsole(AttachParentProcess);
        }
    }

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool AttachConsole(uint processId);
}
