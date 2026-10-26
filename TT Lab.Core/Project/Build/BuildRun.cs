using System;
using System.Collections.Generic;
using System.IO;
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

    // The files the build wrote or kept, by their full paths: a build of the version's files (Project.BuildFiles) takes the rest out of its
    // folder. The same file in another case is another on Linux, which the game's archive would get twice
    private readonly HashSet<string> _files = new(OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal);

    internal void Wrote(IEnumerable<string> files)
    {
        lock (_files)
        {
            foreach (var file in files)
            {
                _files.Add(Path.GetFullPath(file));
            }
        }
    }

    internal bool HasWritten(string file)
    {
        lock (_files)
        {
            return _files.Contains(Path.GetFullPath(file));
        }
    }
}
