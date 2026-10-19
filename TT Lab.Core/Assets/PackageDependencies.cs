using System;
using TT_Lab.Assets.Overrides;
using TT_Lab.Hosting;

namespace TT_Lab.Assets;

/// <summary>
/// A package's dependency added and saved right away: through the package's tab when one has it open, which shows it, else into its file.
/// Link fields look at their packages again
/// </summary>
internal static class PackageDependencies
{
    public static event Action? Changed;

    /// <exception cref="ReadOnlyPackageException">The package is one of the game's while they're read-only: their dependencies stay theirs, what
    /// the project's overrides of their assets link to is kept in the project's own package</exception>
    public static void Add(Package package, Package dependency)
    {
        if (PackageAccess.IsReadOnly(package.URI))
        {
            throw new ReadOnlyPackageException($"{package.Name} is one of the game's packages, which are read-only: it can't depend on {dependency.Name}. " +
                                               "What the project's overrides of its assets link to is kept in the project's own package", package.URI);
        }

        if (EditorHost.Current?.TryAddDependency(package.URI, dependency.URI) != true)
        {
            package.AddDependency(dependency.URI);
            package.Serialize();
        }

        Changed?.Invoke();
    }
}
