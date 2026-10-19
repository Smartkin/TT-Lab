using System;
using System.IO;
using TT_Lab.Discs;
using GamePlatform = TT_Lab.Project.Project.GamePlatform;

namespace TT_Lab.Project.Build;

// An image about to be made of its staging folder (TT Lab's build/ps2/disc or build/xbox/game, the ModManager's stage). Its files are hard
// links of the disc's and the release cache's: a step puts a file of its own in place of one, it never writes into one
public sealed class ImageRun
{
    internal ImageRun(IProject project, GamePlatform platform, string stagingFolder)
    {
        Project = project;
        Platform = platform;
        StagingFolder = stagingFolder;
    }

    public IProject Project { get; }

    public GamePlatform Platform { get; }

    public string StagingFolder { get; }

    // The file at the path ('/' or '\' between folders, the disc's case found) taken away first, then the source put there
    public void ReplaceFile(string relativePath, string source) => DiscStaging.Replace(StagingFolder, relativePath, source);

    // A file of the step's own written at the path, in place of what was there
    public void WriteFile(string relativePath, Action<Stream> write) => DiscStaging.Write(StagingFolder, relativePath, write);
}
