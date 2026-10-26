using System.Collections.Generic;
using TT_Lab.Project;

namespace TT_Lab.Mods.Export;

// What exporting a mod needs of the plugins: the plugins whose core parts the project's assets need, and those parts (the plugins' catalog
// gives itself as ModProviders.PluginParts)
internal interface IModPluginParts
{
    // By ID and version, the plugins of the project that have a core part
    IReadOnlyList<(string Id, string Version)> Required(IProject project);

    // The plugin's core part of the version, none when TT Lab has none
    CorePart? Find(string id, string version);
}

// A plugin's core part as a mod carries it in plugins/<id>/: its plugin.json without the editor part, its files and the part's SHA-256
// (Util.FileListing of the two)
internal sealed record CorePart(string Id, string Version, int PluginApi, string Sha256, string PluginJson, IReadOnlyList<CorePartFile> Files);

// A file of a core part: its path in the plugin's folder ('/' between folders) and where it is on this computer
internal sealed record CorePartFile(string Path, string Source);
