using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using TT_Lab.Assets;
using GamePlatform = TT_Lab.Project.Project.GamePlatform;

namespace TT_Lab.Project.Build;

/// <summary>
/// A build of a version's files, what a <see cref="BuildStep"/>'s hooks are told of: the project, the version, where its files go, the chunk
/// Play builds on its own (none for a whole build)
/// </summary>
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

    /// <summary>
    /// The project being built
    /// </summary>
    public IProject Project { get; }

    /// <summary>
    /// The version of the game being built
    /// </summary>
    public GamePlatform Platform { get; }

    /// <summary>
    /// The folder the version's files are written into: the project's <c>build/archives</c> for the PS2 version, <c>build/xbox/files</c>
    /// for the Xbox's (the ModManager's folders of its own)
    /// </summary>
    public string FilesFolder { get; }

    /// <summary>
    /// The chunk Play builds on its own (with the chunks it links in runs of their own), null for a whole build
    /// </summary>
    public LevelChunk? Chunk { get; }

    /// <summary>
    /// Cancelled when the build is (the ModManager's install cancelled); a long hook checks it
    /// </summary>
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
