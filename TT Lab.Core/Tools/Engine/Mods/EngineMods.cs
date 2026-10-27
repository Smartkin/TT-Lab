using System.IO;
using System.Linq;
using TT_Lab.Mods;
using TT_Lab.Mods.Install;
using TT_Lab.Project;

namespace TT_Lab.Tools.Engine.Mods;

// The engine changes of the mods a project depends on (the decomp design's 5.4, integration plan 1.23): the chain of engine mods the project's
// mods make (EngineChain), whose last mod's changes include the ones it's built on. A project without engine sources builds its PS2 image
// with that mod's executable and checks and builds its PS2 scripts with its AgentLab additions; Add Engine Sources makes the engine folder of
// its changes
internal static class EngineMods
{
    // The engine of the project's mods in their order: none, the chain's last mod, or a refusal naming the mods
    public static EngineChoice ChoiceOf(IProject project) => EngineChain.Choose(project.LoadedMods.Select(mod => mod.Manifest).ToList());

    // The engine mod the project's mods choose as the project has it, none without one (or when they're refused)
    public static LoadedMod? ModOf(IProject project)
    {
        return ChoiceOf(project).Mod is { } manifest ? project.LoadedMods.FirstOrDefault(mod => mod.Id == manifest.Id) : null;
    }

    // A mod's folder on this computer: a project's own mods are kept relative to its folder, a composed project's are whole paths
    public static string FolderOf(IProject project, LoadedMod mod) => Path.GetFullPath(Path.Combine(project.ProjectPath, mod.Root));

    // The file of an entry of a mod's package ('/' between its folders) in the mod's folder
    public static string FileOf(string modFolder, string entry) => Path.Combine(modFolder, entry.Replace('/', Path.DirectorySeparatorChar));
}
