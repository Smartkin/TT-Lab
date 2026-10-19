using System;
using TT_Lab.Hosting;

namespace TT_Lab.Assets;

/// <summary>
/// A package's dependency added and saved right away: through the package's tab when one has it open, which shows it, else into its file.
/// Link fields look at their packages again
/// </summary>
internal static class PackageDependencies
{
    public static event Action? Changed;

    public static void Add(Package package, Package dependency)
    {
        if (EditorHost.Current?.TryAddDependency(package.URI, dependency.URI) != true)
        {
            package.AddDependency(dependency.URI);
            package.Serialize();
        }

        Changed?.Invoke();
    }
}
