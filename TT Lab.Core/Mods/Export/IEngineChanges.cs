using System;
using System.Threading;
using System.Threading.Tasks;
using TT_Lab.Project;

namespace TT_Lab.Mods.Export;

// What exporting a mod needs of the engine: whether the project's engine changes can go into it, and their files (the engine gives itself
// as ModProviders.EngineChanges)
internal interface IEngineChanges
{
    // Why the project's engine changes can't be exported now, none when they can or there are none
    string? WhyNotExportable(IProject project);

    // Writes the files of the project's engine changes into the staging folder where the package has them (engine/source.patch, the binary
    // patch, engine/agentlab.json) and gives the manifest's section of them, none when the project has no engine changes
    Task<EngineManifest?> CreateAsync(IProject project, string stagingFolder, IProgress<string>? progress, CancellationToken cancellationToken);
}
