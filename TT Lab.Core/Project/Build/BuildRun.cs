using System.Collections.Generic;
using System.Threading;
using TT_Lab.Assets;
using GamePlatform = TT_Lab.Project.Project.GamePlatform;

namespace TT_Lab.Project.Build;

// A build of a version's files: the project, the version, where its files go (build/archives, build/xbox/files), the chunk Play builds on its
// own (none for a whole build) and the steps it runs
public sealed class BuildRun
{
    internal BuildRun(IProject project, GamePlatform platform, string filesFolder, IReadOnlyList<BuildStep> steps, LevelChunk? chunk = null,
        CancellationToken cancellationToken = default)
    {
        Project = project;
        Platform = platform;
        FilesFolder = filesFolder;
        Steps = steps;
        Chunk = chunk;
        CancellationToken = cancellationToken;
    }

    public IProject Project { get; }

    public GamePlatform Platform { get; }

    public string FilesFolder { get; }

    public LevelChunk? Chunk { get; }

    public CancellationToken CancellationToken { get; }

    internal IReadOnlyList<BuildStep> Steps { get; }
}
