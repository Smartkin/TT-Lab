using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Threading;
using System.Threading.Tasks;
using TT_Lab.Project;
using TT_Lab.Tools.Engine.Mods;
using TT_Lab.Tools.Pcsx2;

namespace TT_Lab.Tools.Engine;

// What a project's PS2 image gets in place of the disc's executable (the decomp design's 4.1): a PAL 1.01 project with engine sources builds
// their normal target (ninja does nothing when nothing changed) and its ELF goes on the disc as SLES_525.68, a project without them that
// depends on an engine mod gets the disc's executable patched into that mod's (EngineMods, integration plan 1.23: build/engine/SLES_525.68,
// written when it changed), a project without either keeps the disc's own. A build that fails or is cancelled stops what asked for it, its
// errors in the Log: no image is made of the retail executable
internal static class EngineExecutable
{
    // Where the retail executable ends, its _end: the game's heap starts there and its pools take the rest of the 32 MB
    public const UInt32 RetailEnd = 0x3DB200;

    private const string EndSymbol = "_end";

    // The files to put in place of the disc's (a path on the disc to the file): the engine's executable as SLES_525.68, built now, for a
    // project with engine sources, the disc's patched into the engine mod's for one depending on an engine mod, none otherwise
    public static async Task<IReadOnlyDictionary<string, string>> ForAsync(IProject project, CancellationToken ct = default)
    {
        if (EngineFolder.OfProject(project) is not { } folder)
        {
            return OfEngineMod(project) is { } patched ? new Dictionary<string, string> { [RetailExecutables.PalName] = patched } : new Dictionary<string, string>();
        }

        if (EngineFolder.WhyNotPalDisc(project) is { } reason)
        {
            throw new EngineSetupException($"The project's engine sources can't go on its disc: {reason}");
        }

        var built = await EngineBuild.RunAsync(folder, EngineTarget.Normal, ct).ConfigureAwait(false);
        if (built.Cancelled)
        {
            throw new EngineSetupException("The engine's build was cancelled, no image is made");
        }

        if (!built.Succeeded || built.ExecutablePath is not { } executable)
        {
            throw new EngineSetupException("The engine didn't build, no image is made: its errors are in the Log");
        }

        ElfFile elf;
        try
        {
            elf = ElfFile.Read(executable);
        }
        catch (Exception exception) when (exception is InvalidDataException or IOException)
        {
            throw new EngineSetupException($"The engine's build made {executable}, which doesn't read as an executable: {exception.Message}", exception);
        }

        if (HeapWarning(elf) is { } warning)
        {
            Log.WriteLine(warning, Log.LogType.Warning);
        }

        return new Dictionary<string, string> { [RetailExecutables.PalName] = executable };
    }

    // The disc's executable patched into the engine mod's the project's mods choose, written into build/engine when it isn't there already:
    // none without an engine mod. The mod's files are checked against its manifest and its changes have to be made on the project's disc's
    // executable
    internal static string? OfEngineMod(IProject project)
    {
        var choice = EngineMods.ChoiceOf(project);
        if (choice.Refusal is { } refusal)
        {
            throw new EngineSetupException($"The project's mods have no one engine for its disc: {refusal}");
        }

        if (EngineMods.ModOf(project) is not { Manifest.Engine: { } engine } mod)
        {
            return null;
        }

        var name = mod.Manifest.Name;
        if (EngineFolder.WhyNotPalDisc(project) is { } reason)
        {
            throw new EngineSetupException($"{name}'s engine changes can't go on the project's disc: {reason}");
        }

        var modFolder = EngineMods.FolderOf(project, mod);
        var problems = EngineInstall.Verify(name, engine, entry => File.Exists(EngineMods.FileOf(modFolder, entry)) ? File.OpenRead(EngineMods.FileOf(modFolder, entry)) : null);
        if (problems.Count > 0)
        {
            throw new EngineSetupException(string.Join("; ", problems));
        }

        var output = Path.Combine(project.ProjectPath, "build", "engine", RetailExecutables.PalName);
        if (File.Exists(output) && new FileInfo(output).Length == engine.Executable.Size &&
            string.Equals(Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(output))), engine.Executable.Sha256, StringComparison.OrdinalIgnoreCase))
        {
            return output;
        }

        var retail = File.ReadAllBytes(EngineFolder.Of(project).DiscExecutable!);
        byte[] built;
        try
        {
            using var patch = File.OpenRead(EngineMods.FileOf(modFolder, engine.BinaryPatch.File));
            built = EngineInstall.BuildExecutable(name, engine, patch, retail);
        }
        catch (InvalidDataException exception)
        {
            throw new EngineSetupException(exception.Message, exception);
        }

        Directory.CreateDirectory(Path.GetDirectoryName(output)!);
        var temporary = output + ".tmp";
        File.WriteAllBytes(temporary, built);
        File.Move(temporary, output, true);
        Log.WriteLine($"The project's disc gets {name} {mod.Manifest.Version}'s engine: {RetailExecutables.PalName} patched");
        return output;
    }

    // Where an executable's memory ends: its _end, else the end of its last loaded segment
    public static UInt32 EndOf(ElfFile elf)
    {
        if (elf.FindSymbol(EndSymbol) is { IsDefined: true } end)
        {
            return end.Value;
        }

        return elf.Segments.Count == 0 ? 0 : elf.Segments.Max(segment => segment.Address + segment.MemorySize);
    }

    // What an executable ending past the retail one's end is warned about: the game's heap starts where the executable ends, so it gets that
    // much smaller; none for one that ends inside the retail one
    public static string? HeapWarning(ElfFile elf)
    {
        var end = EndOf(elf);
        if (end <= RetailEnd)
        {
            return null;
        }

        var taken = end - RetailEnd;
        return FormattableString.Invariant(
            $"The engine's executable ends at 0x{end:X}, 0x{taken:X} bytes past the retail one's 0x{RetailEnd:X}: the game's heap, which starts where the executable ends, gets {taken / 1024.0:0.#} KB smaller");
    }

    // The engine's executable of a project in a path on the disc, for a build that can't wait (Build ISO's thread): run on the thread pool,
    // where nothing the build awaits comes back to the caller's context
    internal static IReadOnlyDictionary<string, string> For(IProject project, CancellationToken ct = default)
    {
        return Task.Run(() => ForAsync(project, ct), CancellationToken.None).GetAwaiter().GetResult();
    }
}
