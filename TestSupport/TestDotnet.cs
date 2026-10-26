using System.Runtime.InteropServices;

namespace TT_Lab.Tests.Support;

// The dotnet executable running the tests, what a test starts another .NET process with (an assembly of its own, MSBuild)
public static class TestDotnet
{
    public static string Host()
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
