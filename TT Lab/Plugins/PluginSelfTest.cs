using System;
using System.IO;
using System.Linq;
using TT_Lab.Util;

namespace TT_Lab.Plugins;

// TT Lab --self-test-plugins <folder>: CI's check of the published single file with plugins. Every assembly TT Lab.Core and TwinTech
// reference is loaded (ReferencedAssemblies: the publish had no Microsoft.Msagl once, which nothing a plugin does loads), then the folder's
// plugins (the folder itself when it's one, else every plugin folder in it) are checked and loaded the way TT Lab loads them: core entry
// points run, editor parts' assemblies loaded and their entry types resolved, never run (no application). Every plugin is a line of standard
// output and the session log; the exit code is 0 only when every assembly loaded, there was a plugin and every one loaded
internal static class PluginSelfTest
{
    public const string Switch = "--self-test-plugins";

    public static int Run(string folder, TextWriter output)
    {
        if (!Directory.Exists(folder))
        {
            output.WriteLine($"{folder} isn't a folder of plugins");
            return 2;
        }

        var missing = ReferencedAssemblies.NotLoading();
        var references = missing.Count == 0
            ? "Every assembly TT Lab.Core and TwinTech reference loads"
            : $"Assemblies TT Lab.Core and TwinTech reference don't load: {string.Join("; ", missing)}";
        output.WriteLine(references);
        Log.WriteLine(references, missing.Count == 0 ? Log.LogType.Info : Log.LogType.Error);

        // The plugins' data goes into a folder of its own, not the user's
        var root = Path.Combine(Path.GetTempPath(), $"tt-lab-self-test-{Guid.NewGuid():N}");
        Directory.CreateDirectory(root);
        try
        {
            var catalog = new PluginCatalog(root, [Path.GetFullPath(folder)], PluginApiRange.Current, checksEditors: true);
            catalog.Discover();
            catalog.LoadCores();
            foreach (var entry in catalog.Plugins.Where(entry => entry is { State: PluginState.Ready or PluginState.Loaded, LoadsEditor: true }))
            {
                try
                {
                    if (!entry.HasCore && !PluginLoader.Claim(entry, out var other))
                    {
                        entry.Skip($"another copy of it is loaded, from {other!.Folder}");
                        continue;
                    }

                    PluginHost.EditorEntryType(entry);
                    entry.State = PluginState.Loaded;
                }
                catch (Exception exception)
                {
                    PluginLoader.Fail(entry, exception);
                }
            }

            foreach (var entry in catalog.Plugins)
            {
                var line = PluginHost.Describe(entry);
                output.WriteLine(line);
                Log.WriteLine(line);
            }

            var loaded = catalog.Plugins.Count > 0 && catalog.Plugins.All(entry => entry.State == PluginState.Loaded && entry.EditorReason == null);
            output.WriteLine(loaded ? $"{catalog.Plugins.Count} plugins loaded" : catalog.Plugins.Count == 0 ? "No plugin was found" : "Not every plugin loaded");
            return loaded && missing.Count == 0 ? 0 : 1;
        }
        finally
        {
            try
            {
                Directory.Delete(root, true);
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
            {
                // A loaded plugin's files can be kept open
            }
        }
    }
}
