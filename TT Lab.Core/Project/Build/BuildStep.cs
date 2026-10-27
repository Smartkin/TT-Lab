using TT_Lab.Assets;
using TT_Lab.Assets.Factory;
using GamePlatform = TT_Lab.Project.Project.GamePlatform;

namespace TT_Lab.Project.Build;

/// <summary>
/// A step of builds (<see cref="BuildSteps.Register"/>): TT Lab's run in every build, a plugin's in the builds of the projects needing the
/// plugin (those with assets of its types, the ones marked as needing it and the ones whose mods carry it). Its hooks come in a build's
/// order, each doing nothing by default
/// </summary>
/// <remarks>
/// <para>
/// <see cref="Starting"/> before anything is written; <see cref="ChunkResolved"/> for every chunk once its resources are in its sections and
/// before its files are written; <see cref="FilesWritten"/> once the version's files are all written; <see cref="Finished"/> at the end
/// whether the build worked or not; and <see cref="ImageStaging"/> when an image is made (Build ISO, the ModManager's install), of its tree
/// right before the image maker. Play builds its chunks one run each, so a step sees several runs of a few chunks.
/// </para>
/// <para>
/// Builds run in the background, TT Lab's and the ModManager's alike: no hook touches a UI. A hook that throws fails the build, naming the
/// step and its plugin (<see cref="Finished"/> after a failed build is only logged). The build cache skips chunks whose assets didn't change:
/// what a chunk's files get from a step besides its assets is its <see cref="ChunkFingerprint"/>.
/// </para>
/// </remarks>
/// <example>
/// The sample plugin's step, which lists every chunk's notes once the files are written:
/// <code>
/// public sealed class NotesBuildStep : BuildStep
/// {
///     public override string Id => "smartkin.notes/list";
///     public override string Name => "Notes list";
///
///     public override void FilesWritten(BuildRun run)
///     {
///         var notes = run.Project.AssetManager.GetAllAssetsOf&lt;Note&gt;();
///         File.WriteAllLines(Path.Combine(run.Project.ProjectPath, "build", "notes.txt"), notes.Select(note => note.Alias));
///     }
/// }
/// </code>
/// </example>
public abstract class BuildStep
{
    /// <summary>
    /// A step, which the plugin registers with <see cref="BuildSteps.Register"/>
    /// </summary>
    protected BuildStep()
    {
    }

    /// <summary>
    /// The step's ID, its plugin's ID and a '/' first (<c>smartkin.notes/list</c>)
    /// </summary>
    public abstract string Id { get; }

    /// <summary>
    /// What it does, as the build's messages name it
    /// </summary>
    public abstract string Name { get; }

    /// <summary>
    /// Steps run by it, lower first, then by their plugin's ID (TT Lab's first) and their own; 0 by default
    /// </summary>
    public virtual int Order => 0;

    /// <summary>
    /// A build is starting, before anything is written: throwing stops it before it writes anything
    /// </summary>
    public virtual void Starting(BuildRun run)
    {
    }

    /// <summary>
    /// A chunk's resources are in its sections and its files are about to be written: put what the step adds through
    /// <see cref="ChunkSlots.Put"/> (it goes in at once). Called for every chunk built, in parallel on the chunks' workers: keep no state
    /// between calls that isn't safe from several threads. What it looks up through <see cref="Assets.AssetManager"/> counts for the
    /// chunk's cache entry
    /// </summary>
    public virtual void ChunkResolved(ChunkBuild chunk)
    {
    }

    /// <summary>
    /// What the chunk's files depend on of the step besides its assets (a setting of the plugin's), null for nothing: the chunk is built
    /// again whenever it changes, from null and to null too. Asked as the build decides whether a chunk's files are up to date
    /// </summary>
    /// <param name="chunk">The chunk</param>
    /// <param name="platform">The version being built</param>
    public virtual string? ChunkFingerprint(LevelChunk chunk, GamePlatform platform) => null;

    /// <summary>
    /// The version's files are all written into <see cref="BuildRun.FilesFolder"/> (an image, if any, is made after)
    /// </summary>
    public virtual void FilesWritten(BuildRun run)
    {
    }

    /// <summary>
    /// An image is about to be made of its staging folder: put files of the step's own into it through <see cref="ImageRun.ReplaceFile"/>
    /// and <see cref="ImageRun.WriteFile"/>, never by writing into the folder's files (they're hard links of the disc's)
    /// </summary>
    public virtual void ImageStaging(ImageRun run)
    {
    }

    /// <summary>
    /// The build is over, whether it worked or not
    /// </summary>
    /// <param name="run">The build</param>
    /// <param name="succeeded">Whether it worked</param>
    public virtual void Finished(BuildRun run, bool succeeded)
    {
    }
}
