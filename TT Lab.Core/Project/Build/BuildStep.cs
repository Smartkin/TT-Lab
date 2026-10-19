using TT_Lab.Assets;
using TT_Lab.Assets.Factory;
using GamePlatform = TT_Lab.Project.Project.GamePlatform;

namespace TT_Lab.Project.Build;

// A step of builds (BuildSteps.Register): TT Lab's run in every build, a plugin's in the builds of the projects needing the plugin. The hooks
// come in a build's order: Starting before anything is written (an exception stops the build), ChunkResolved for every chunk once its
// resources are in its sections and before its files are written (in parallel, on the chunk's worker), FilesWritten once the version's files
// are all written, Finished at the end whether it worked or not, and ImageStaging when an image is made, of its tree right before the image
// maker. A hook that throws fails the build naming the step and its plugin
public abstract class BuildStep
{
    // Starts with its plugin's ID and a '/' (smartkin.notes/export)
    public abstract string Id { get; }

    public abstract string Name { get; }

    // Steps run by it, lower first, then by their plugin's ID and their own
    public virtual int Order => 0;

    public virtual void Starting(BuildRun run)
    {
    }

    public virtual void ChunkResolved(ChunkBuild chunk)
    {
    }

    // What the chunk's files depend on of the step besides its assets, none when nothing: a chunk is built again when it changes, from none
    // and to none too (the build cache's step:<id>)
    public virtual string? ChunkFingerprint(LevelChunk chunk, GamePlatform platform) => null;

    public virtual void FilesWritten(BuildRun run)
    {
    }

    public virtual void ImageStaging(ImageRun run)
    {
    }

    public virtual void Finished(BuildRun run, bool succeeded)
    {
    }
}
