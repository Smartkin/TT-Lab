using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using TT_Lab.Project;
using TT_Lab.Tools.Install;
using TT_Lab.Tools.Pcsx2;

namespace TT_Lab.Tools.Engine;

// A project's engine sources, <project>/engine: the decomp's tree of the base commit engine.json names (EngineInfo), the retail executable
// the split is made of (SLES_525.68, which the decomp ignores), what the split and the builds make, TT Lab's state of them in build/tt-lab
// (EngineStamps) and the engine's AgentLab additions (agentlab.json). DiscFolder is the project's PS2 disc, which the executable comes from
internal sealed class EngineFolder
{
    public const string FolderName = "engine";
    public const string AgentLabFile = "agentlab.json";

    public EngineFolder(string root, string? discFolder = null)
    {
        Root = Path.GetFullPath(root);
        DiscFolder = string.IsNullOrEmpty(discFolder) ? null : discFolder;
    }

    public string Root { get; }

    public string? DiscFolder { get; }

    public string InfoPath => Path.Combine(Root, EngineInfo.FileName);

    // What TT Lab keeps of the folder's builds, which the decomp's .gitignore ignores with the rest of build/: deleting build/ deletes
    // build/splat.yaml, which the link needs, so the stamps go with what they describe
    public string StateFolder => Path.Combine(Root, "build", "tt-lab");

    public string RetailExecutablePath => Path.Combine(Root, RetailExecutables.PalName);

    public string AgentLabPath => Path.Combine(Root, AgentLabFile);

    public string RequirementsPath => Path.Combine(Root, "requirements.txt");

    // What tools/build.py makes: build/SLES_525.68.elf, the development build's in build/tt-lab-dev
    public string ExecutablePath(EngineTarget target) => target == EngineTarget.Development
        ? Path.Combine(Root, "build", "tt-lab-dev", RetailExecutables.PalName + ".elf")
        : Path.Combine(Root, "build", RetailExecutables.PalName + ".elf");

    public bool Exists => Directory.Exists(Root);

    // The disc's executable the split is made of, none without a disc or one without it
    public string? DiscExecutable => DiscFolder == null ? null : DiscPath.Find(DiscFolder, RetailExecutables.PalName);

    public static EngineFolder Of(IProject project) => new(Path.Combine(project.ProjectPath, FolderName), project.DiscContentPathPS2);

    // The project's engine sources when it has the folder, none otherwise (a composed project, the ModManager's install, has none: its folder is
    // the install's)
    public static EngineFolder? OfProject(IProject? project)
    {
        if (project == null || project.IsComposed)
        {
            return null;
        }

        var folder = Of(project);
        return folder.Exists ? folder : null;
    }

    // engine.json, none when the folder has none; an InvalidDataException or IOException when it doesn't read
    public EngineInfo? ReadInfo() => File.Exists(InfoPath) ? EngineInfo.Read(InfoPath) : null;

    // engine.json as it reads, none with the reason when it doesn't
    public EngineInfo? TryReadInfo(out string? problem)
    {
        problem = null;
        try
        {
            var info = ReadInfo();
            if (info == null)
            {
                problem = $"{Root} has no {EngineInfo.FileName}, it isn't engine sources TT Lab added";
            }

            return info;
        }
        catch (Exception exception) when (exception is InvalidDataException or IOException or UnauthorizedAccessException)
        {
            problem = $"{InfoPath} doesn't read: {exception.Message}";
            return null;
        }
    }

    public bool IsComplete => TryReadInfo(out _) is { Setup: EngineSetupState.Complete };

    // Why engine.json doesn't read while it's there (StrictJson refusing an unknown key, a newer format, a merge's conflict markers), none when it
    // reads or isn't there (a setup that stopped before writing it): such a folder isn't taken for a setup that didn't finish, which Remove
    // deletes with whatever C++ changes it has
    public string? UnreadableInfo => File.Exists(InfoPath) && TryReadInfo(out var problem) == null ? problem : null;

    // A setup that didn't finish: engine.json reads Splitting, or the folder has none
    public bool IsUnfinished => Exists && !IsComplete && UnreadableInfo == null;

    // Why the project can't get engine sources: they're for the PS2 version's PAL 1.01 release, the split is made of the disc's own retail
    // executable, and a project has one engine folder
    public static string? WhyNotAddable(IProject project)
    {
        var folder = Of(project);
        if (folder.Exists)
        {
            if (folder.UnreadableInfo is { } problem)
            {
                return $"{problem}. The engine sources stay as they are until it reads again: Project > Open Engine Sources opens the folder";
            }

            return folder.IsComplete
                ? "The project has engine sources: Project > Open Engine Sources opens them"
                : "Adding the project's engine sources didn't finish: Project > Finish Adding Engine Sources finishes it, Remove Engine Sources... removes them";
        }

        return WhyNotPalDisc(project);
    }

    // Why the project's PS2 disc isn't the PAL 1.01 release engine sources are split from, none when it is
    public static string? WhyNotPalDisc(IProject project)
    {
        var disc = project.DiscContentPathPS2;
        if (string.IsNullOrEmpty(disc) || !Directory.Exists(disc))
        {
            return "Engine sources are for the PS2 version's PAL 1.01 (SLES-52568) release, and the project has no PS2 disc";
        }

        GameRelease release;
        try
        {
            release = GameRelease.Detect(disc);
        }
        catch (Exception exception) when (exception is InvalidDataException or IOException or UnauthorizedAccessException)
        {
            return $"Engine sources are for PAL 1.01 (SLES-52568) projects, and this project's disc isn't a release TT Lab knows: {exception.Message}";
        }

        if (release != GameRelease.Pal)
        {
            return $"Engine sources are for PAL 1.01 (SLES-52568) projects; this project's disc is {release.Name} ({release.Executable.Replace('_', '-').Replace(".", string.Empty)})";
        }

        var executable = DiscPath.Find(disc, RetailExecutables.PalName)!;
        return RetailExecutables.WhyNotPal(executable) is { } reason ? $"The disc's {reason}: engine sources are split from it" : null;
    }

    // The project's engine sources made of an engine mod's changes (its folder, the package extracted): EngineSetup.AddFromModAsync
    public static Task<EngineFolder> CreateFromModAsync(IProject project, string modFolder, IProgress<string>? progress, CancellationToken cancellationToken)
    {
        return EngineSetup.AddFromModAsync(project, modFolder, progress, cancellationToken);
    }

    // Takes the folder away, read-only files and all
    public void Remove()
    {
        ToolFolders.DeleteTree(Root);
    }

    // engine/SLES_525.68 is the retail executable the split was made of: copied again from the disc when it's gone or changed
    internal void RestoreRetailExecutable()
    {
        if (File.Exists(RetailExecutablePath) && RetailExecutables.WhyNotPal(RetailExecutablePath) == null)
        {
            return;
        }

        var source = DiscExecutable ?? throw new EngineSetupException($"{RetailExecutablePath} is gone or changed and the project's PS2 disc has no {RetailExecutables.PalName} to copy again");
        if (RetailExecutables.WhyNotPal(source) is { } reason)
        {
            throw new EngineSetupException($"The disc's {reason}: engine sources are split from the PAL 1.01 retail executable");
        }

        var temporary = RetailExecutablePath + ".tmp";
        File.Copy(source, temporary, true);
        File.Move(temporary, RetailExecutablePath, true);
    }
}

// Why the engine sources can't be added, finished or built, for the user
internal sealed class EngineSetupException : Exception
{
    public EngineSetupException(string message, Exception? inner = null) : base(message, inner)
    {
    }
}
