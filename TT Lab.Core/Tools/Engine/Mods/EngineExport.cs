using System;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using TT_Lab.Discs;
using TT_Lab.Mods;
using TT_Lab.Mods.Export;
using TT_Lab.Patching;
using TT_Lab.Project;
using TT_Lab.Tools.Engine.Patches;
using Twinsanity.TwinsanityInterchange.Implementations.PS2.Items.RM2.Code.AgentLab;
using GamePlatform = TT_Lab.Project.Project.GamePlatform;

namespace TT_Lab.Tools.Engine.Mods;

// The project's engine changes as a mod carries them (the decomp design's 5.3 and 5.5): Export Mod's ModProviders.EngineChanges. The source
// patch of the engine folder against the pristine tree of its base commit (cumulative: an engine made of another engine mod's changes has them
// in its patch, BasedOn names it), then the normal target built (ninja does nothing when nothing changed) and the binary patch of the built
// executable against the project's own retail one (checked to give the executable back), and engine/agentlab.json as it is. An engine folder
// without changes of its own (none, or the engine mod's it's made of alone) exports no engine section and builds nothing; a file a patch
// can't have (binary, not UTF-8) is refused before anything's done, by WhyNotExportable
internal sealed class EngineExport : IEngineChanges
{
    private static readonly UTF8Encoding Utf8 = new(false);

    public string? WhyNotExportable(IProject project)
    {
        if (EngineFolder.OfProject(project) is not { } folder)
        {
            return null;
        }

        if (folder.TryReadInfo(out var problem) is not { } info)
        {
            return $"The project's engine sources can't go into the mod: {problem}";
        }

        if (info.Setup != EngineSetupState.Complete)
        {
            return "Adding the project's engine sources didn't finish: Project > Finish Adding Engine Sources... finishes it, the mod can't have them meanwhile";
        }

        if (info.Release != DiscRelease.Ps2Pal101)
        {
            return $"The project's engine sources are made on {DiscRelease.NameOf(info.Release)}, engine changes install on {DiscRelease.NameOf(DiscRelease.Ps2Pal101)} alone";
        }

        if (string.IsNullOrEmpty(info.BaseTreeSha256))
        {
            return $"The project's engine sources are of the decomp's {Short(info.BaseCommit)}, whose tree TT Lab has no hash of: players' TT Labs couldn't check the " +
                   "sources their changes are made on";
        }

        if (project is TT_Lab.Project.Project own && own.ReleaseOf(GamePlatform.PS2) is { } release)
        {
            if (release.Id != info.Release)
            {
                return $"The project's PS2 version is {release.Name}, its engine sources are made on {DiscRelease.NameOf(info.Release)}";
            }

            if (!string.Equals(release.ExecutableSha256, info.RetailExecutable.Sha256, StringComparison.OrdinalIgnoreCase))
            {
                return $"The project's engine sources are split from another {info.RetailExecutable.Name} than the one of the release the project records";
            }
        }

        if (info.BasedOn is { } basedOn && WhyNotBase(project, basedOn) is { } reason)
        {
            return reason;
        }

        // The pristine tree is only at hand once it was fetched (adding the engine sources did): without it every file has to be text
        if (SourcePatch.WhyNotText(folder.Root, IgnoreRules.Of(folder.Root), EngineTools.FindTree(EngineTools.Options, info.BaseCommit, null)) is { } binary)
        {
            return $"The project's engine changes can't go into the mod: {binary}";
        }

        if (File.Exists(folder.AgentLabPath))
        {
            var merged = EngineAgentLab.Merge(PS2BehaviourGraph.GetAgentLabDefs(), EngineAgentLab.Load(folder.AgentLabPath));
            if (merged.Problems.Count > 0)
            {
                var first = merged.Problems[0];
                var place = first.Line > 0 ? $"{EngineFolder.FolderName}/{EngineFolder.AgentLabFile}:{first.Line}:{first.Column}" : $"{EngineFolder.FolderName}/{EngineFolder.AgentLabFile}";
                return $"{place} has {(merged.Problems.Count == 1 ? "a problem" : $"{merged.Problems.Count} problems")}: {first.Message}" +
                       (merged.Problems.Count > 1 ? " (the Log lists them all)" : string.Empty);
            }
        }

        return null;
    }

    public async Task<EngineManifest?> CreateAsync(IProject project, string stagingFolder, IProgress<string>? progress, CancellationToken cancellationToken)
    {
        if (EngineFolder.OfProject(project) is not { } folder)
        {
            return null;
        }

        if (WhyNotExportable(project) is { } reason)
        {
            throw new EngineSetupException(reason);
        }

        var info = folder.ReadInfo()!;
        progress?.Report($"Getting the decomp's sources of {Short(info.BaseCommit)}");
        var pristine = await EngineTools.PristineTreeAsync(info.BaseCommit, info.BaseTreeSha256, cancellationToken).ConfigureAwait(false);
        progress?.Report("Making the engine's source patch");
        string patch;
        try
        {
            patch = await Task.Run(() => SourcePatch.Create(pristine, folder.Root, IgnoreRules.Of(folder.Root)), cancellationToken).ConfigureAwait(false);
        }
        catch (SourcePatchException exception)
        {
            throw new EngineSetupException($"The project's engine changes can't go into the mod: {exception.Message}", exception);
        }

        var patchBytes = Utf8.GetBytes(patch);
        var patchSha256 = Sha256(patchBytes);
        if (patch.Length == 0)
        {
            Log.WriteLine("The project's engine sources have no changes of their own: the mod has no engine changes");
            return null;
        }

        if (info.BasedOn is { } basedOn && string.Equals(patchSha256, basedOn.SourcePatchSha256, StringComparison.OrdinalIgnoreCase))
        {
            Log.WriteLine($"The project's engine sources are {basedOn.Id} {basedOn.Version}'s alone: the mod has no engine changes of its own, {basedOn.Id}'s are installed with it");
            return null;
        }

        progress?.Report("Building the engine");
        var built = await EngineBuild.RunAsync(folder, EngineTarget.Normal, cancellationToken).ConfigureAwait(false);
        cancellationToken.ThrowIfCancellationRequested();
        if (built.Cancelled)
        {
            throw new OperationCanceledException("The engine's build was cancelled");
        }

        if (!built.Succeeded || built.ExecutablePath is not { } executable)
        {
            throw new EngineSetupException("The engine didn't build, the mod isn't exported: its errors are in the Log");
        }

        progress?.Report("Making the engine's binary patch");
        var retail = ReadRetail(folder, info);
        var target = await File.ReadAllBytesAsync(executable, cancellationToken).ConfigureAwait(false);
        var binary = await Task.Run(() => BinaryPatch.Create(retail, target), cancellationToken).ConfigureAwait(false);
        if (!BinaryPatch.Apply(retail, binary).AsSpan().SequenceEqual(target))
        {
            throw new EngineSetupException("The engine's binary patch doesn't give its executable back, the mod isn't exported");
        }

        var binaryFile = EngineManifest.BinaryPatchFileOf(info.RetailExecutable.Name);
        Write(stagingFolder, EngineManifest.SourcePatchFile, patchBytes);
        Write(stagingFolder, binaryFile, binary);
        EngineFile? agentLab = null;
        if (File.Exists(folder.AgentLabPath))
        {
            var additions = await File.ReadAllBytesAsync(folder.AgentLabPath, cancellationToken).ConfigureAwait(false);
            Write(stagingFolder, EngineManifest.AgentLabFile, additions);
            agentLab = new EngineFile(EngineManifest.AgentLabFile, Sha256(additions));
        }

        var summary = SourcePatch.Summary(patch);
        if (agentLab != null && summary.All(file => file.Path == EngineFolder.AgentLabFile))
        {
            Log.WriteLine($"{EngineFolder.FolderName}/{EngineFolder.AgentLabFile} adds commands and conditions and no C++ of the engine changed: the game has no code for them",
                Log.LogType.Warning);
        }

        Log.WriteLine($"The mod's engine changes: {summary.Count} files of the sources (+{summary.Sum(file => file.Added)} -{summary.Sum(file => file.Removed)} lines), " +
                      $"a binary patch of {binary.Length} bytes making the {target.Length} byte executable of the {retail.Length} byte retail one" +
                      (info.BasedOn is { } on ? $", on {on.Id} {on.Version}'s" : string.Empty));
        return new EngineManifest
        {
            Repository = info.Repository,
            BaseCommit = info.BaseCommit,
            BaseTreeSha256 = info.BaseTreeSha256!,
            ContractVersion = info.ContractVersion,
            Release = info.Release,
            RetailExecutable = info.RetailExecutable,
            Executable = new EngineBuiltExecutable(target.LongLength, Sha256(target)),
            SourcePatch = new EngineSourcePatch(EngineManifest.SourcePatchFile, patchSha256, summary.Count),
            BinaryPatch = new EngineBinaryPatch(binaryFile, EngineManifest.BinaryPatchFormat, Sha256(binary)),
            AgentLab = agentLab,
            BasedOn = info.BasedOn
        };
    }

    // When the project's normal build was made and whether the sources the builds read changed since (what the engine watcher watches), none
    // before the first build
    public static (DateTime Built, bool SourcesChanged)? LastBuild(EngineFolder folder)
    {
        var executable = folder.ExecutablePath(EngineTarget.Normal);
        if (!File.Exists(executable))
        {
            return null;
        }

        var built = File.GetLastWriteTimeUtc(executable);
        var changed = Directory.EnumerateFiles(folder.Root, "*", SearchOption.TopDirectoryOnly)
            .Concat(new[] { "src", "include", "tools" }.Select(name => Path.Combine(folder.Root, name)).Where(Directory.Exists)
                .SelectMany(path => Directory.EnumerateFiles(path, "*", SearchOption.AllDirectories)))
            .Any(file => EngineWatcher.ChangeOf(Path.GetRelativePath(folder.Root, file)) != EngineChanges.None && File.GetLastWriteTimeUtc(file) > built);
        return (built, changed);
    }

    // The engine mod the folder is made of, as the project depends on it: the version and the engine changes it was made of
    private static string? WhyNotBase(IProject project, EngineBase basedOn)
    {
        var mod = project.LoadedMods.FirstOrDefault(loaded => loaded.Id == basedOn.Id);
        if (mod == null)
        {
            return $"The project's engine sources are made of {basedOn.Id} {basedOn.Version}'s engine changes, and the project doesn't depend on {basedOn.Id}";
        }

        if (mod.Manifest.Version != basedOn.Version)
        {
            return $"The project's engine sources are made of {mod.Manifest.Name} {basedOn.Version}'s engine changes, the project depends on {mod.Manifest.Version}: a mod's " +
                   "engine changes are made on one version of the engine mod they're built on";
        }

        return mod.Manifest.Engine is { } engine && string.Equals(engine.SourcePatch.Sha256, basedOn.SourcePatchSha256, StringComparison.OrdinalIgnoreCase)
            ? null
            : $"The project's engine sources are made of other engine changes of {mod.Manifest.Name} {basedOn.Version} than the ones the project has of it";
    }

    // The project's own retail executable the split was made of, checked against engine.json
    private static byte[] ReadRetail(EngineFolder folder, EngineInfo info)
    {
        var path = folder.DiscExecutable ?? throw new EngineSetupException($"The project's PS2 disc has no {RetailExecutables.PalName} to make the engine's binary patch against");
        if (RetailExecutables.WhyNotPal(path) is { } why)
        {
            throw new EngineSetupException($"The disc's {why}: the engine's binary patch is made against the retail one");
        }

        var retail = File.ReadAllBytes(path);
        if (!string.Equals(Sha256(retail), info.RetailExecutable.Sha256, StringComparison.OrdinalIgnoreCase))
        {
            throw new EngineSetupException($"The disc's {RetailExecutables.PalName} isn't the one the engine sources were split from");
        }

        return retail;
    }

    private static void Write(string stagingFolder, string entry, byte[] bytes)
    {
        var path = EngineMods.FileOf(stagingFolder, entry);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllBytes(path, bytes);
    }

    private static string Sha256(byte[] bytes) => Convert.ToHexString(SHA256.HashData(bytes)).ToLowerInvariant();

    private static string Short(string commit) => commit[..Math.Min(12, commit.Length)];
}
