using System;
using System.IO;
using TT_Lab.Discs;
using GamePlatform = TT_Lab.Project.Project.GamePlatform;

namespace TT_Lab.Project.Build;

/// <summary>
/// An image about to be made of its staging folder (TT Lab's <c>build/ps2/disc</c> or <c>build/xbox/game</c>, the ModManager's stage), what
/// <see cref="BuildStep.ImageStaging"/> is told of. Its files are hard links of the disc's and the release cache's: a step puts a file of
/// its own in place of one through <see cref="ReplaceFile"/> or <see cref="WriteFile"/>, it never writes into one
/// </summary>
public sealed class ImageRun
{
    internal ImageRun(IProject project, GamePlatform platform, string stagingFolder)
    {
        Project = project;
        Platform = platform;
        StagingFolder = stagingFolder;
    }

    /// <summary>
    /// The project the image is of
    /// </summary>
    public IProject Project { get; }

    /// <summary>
    /// The version of the game the image is of
    /// </summary>
    public GamePlatform Platform { get; }

    /// <summary>
    /// The folder the image is made of, the disc's tree: read it, never write into its files
    /// </summary>
    public string StagingFolder { get; }

    /// <summary>
    /// Puts a copy of the source file at the path, what was there taken away first
    /// </summary>
    /// <param name="relativePath">The path on the disc, '/' or '\' between folders, the disc's case found ignoring case</param>
    /// <param name="source">The file to put there, a full path</param>
    public void ReplaceFile(string relativePath, string source) => DiscStaging.Replace(StagingFolder, relativePath, source);

    /// <summary>
    /// Writes a file of the step's own at the path, in place of what was there
    /// </summary>
    /// <param name="relativePath">The path on the disc, '/' or '\' between folders, the disc's case found ignoring case</param>
    /// <param name="write">Writes the file's content into the stream</param>
    public void WriteFile(string relativePath, Action<Stream> write) => DiscStaging.Write(StagingFolder, relativePath, write);
}
