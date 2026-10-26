using System;
using System.Threading;
using System.Threading.Tasks;
using TT_Lab.Mods.Install;
using TT_Lab.Project;

namespace TT_Lab.ModManager.Services;

// What installs the mods: the core's installer in the app (ModInstaller), tests give their own
internal interface IInstaller
{
    Task<ModInstallResult> RunAsync(ModInstallRequest request, IProgress<InstallProgress> progress, CancellationToken cancel);
}

// The ModManager's installs, one project manager of its own opening the project each one builds
internal sealed class CoreInstaller : IInstaller
{
    private readonly ModInstaller _installer = new(new ProjectManager());

    public Task<ModInstallResult> RunAsync(ModInstallRequest request, IProgress<InstallProgress> progress, CancellationToken cancel)
    {
        return _installer.RunAsync(request, progress, cancel);
    }
}
