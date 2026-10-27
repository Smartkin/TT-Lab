using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using Microsoft.Extensions.DependencyInjection;
using ReactiveUI;
using Splat;
using TT_Lab.Project;
using TT_Lab.Rendering.Providers;
using TT_Lab.ViewModels.Editors.PropertyGraph;

namespace TT_Lab.Plugins;

// TT Lab's plugins, loaded as it starts (App, before the host is built: panels need the container): the catalog of the user's plugins
// discovers and checks them, their core parts load in the order of their IDs, then their editor parts: each assembly into its plugin's
// context, its entry point run with the plugin as the owner of what it registers, its viewport object providers and linked field sets
// found, its view models and views registered like TT Lab's, the services it adds put into TT Lab's container once its entry point
// returned. An editor part failing fails its plugin, everything the plugin registered taken back
internal static class PluginHost
{
    // The editor parts loaded, with their contexts: their project events follow the manager
    private static readonly List<(PluginEntry Entry, EditorPluginContext Context)> EditorContexts = [];

    public static PluginCatalog Start(IServiceCollection services, PluginCatalog? catalog = null)
    {
        catalog ??= PluginCatalog.ForUser();
        catalog.Discover();
        catalog.LoadCores();
        foreach (var entry in catalog.Plugins.Where(entry => entry is { State: PluginState.Ready or PluginState.Loaded, LoadsEditor: true })
                     .OrderBy(entry => entry.Id, StringComparer.Ordinal))
        {
            LoadEditor(entry, services, catalog.Root);
        }

        foreach (var entry in catalog.Plugins)
        {
            Log.WriteLine(Describe(entry), entry.State is PluginState.Skipped or PluginState.Failed ? Log.LogType.Warning : Log.LogType.Info);
        }

        PluginCatalog.Current = catalog;
        return catalog;
    }

    // The plugins' project events follow the manager once it's made: the core parts', then the editor parts'
    public static void FollowProjects(ProjectManager manager)
    {
        PluginCatalog.Current?.FollowProjects(manager);
        manager.ProjectReady += project =>
        {
            foreach (var context in LoadedEditorContexts())
            {
                context.RaiseProjectOpened(project);
            }
        };
        manager.ProjectClosing += () =>
        {
            if (manager.OpenedProject is not { } project)
            {
                return;
            }

            foreach (var context in LoadedEditorContexts())
            {
                context.RaiseProjectClosing(project);
            }
        };
    }

    // Of the editor parts still loaded: not of a plugin that failed since or that the process let go of (the tests')
    private static List<EditorPluginContext> LoadedEditorContexts()
    {
        lock (EditorContexts)
        {
            return EditorContexts.Where(loaded => loaded.Entry.State == PluginState.Loaded && ReferenceEquals(PluginLoader.Find(loaded.Entry.Id), loaded.Entry))
                .Select(loaded => loaded.Context).ToList();
        }
    }

    internal static bool LoadEditor(PluginEntry entry, IServiceCollection services, string root)
    {
        var info = entry.Info!;
        if (!entry.HasCore && !PluginLoader.Claim(entry, out var other))
        {
            entry.Skip($"another copy of it is loaded, from {other!.Folder}");
            return false;
        }

        var watch = Stopwatch.StartNew();
        try
        {
            var assembly = PluginLoader.LoadEditorAssembly(entry);
            var collected = new ServiceCollection();
            var settings = entry.CoreContext?.Settings ?? new PluginSettings(Path.Combine(root, PluginCatalog.DataFolder, info.Id, PluginSettings.FileName));
            var context = new EditorPluginContext(info, collected, settings);
            using (ExtensionLedger.EnterScope(info))
            {
                var plugin = PluginLoader.MakeEntry<IEditorPlugin>(assembly, entry.Manifest!.Editor!.Entry, "editor");
                plugin.Register(context);
                ViewportObjectProviders.RegisterFrom(assembly);
                LinkedFields.RegisterFrom(assembly);
                collected.AddViewModels(assembly);
            }

            foreach (var service in collected)
            {
                services.Add(service);
            }

            Locator.CurrentMutable.RegisterViewsForViewModels(assembly);
            entry.State = PluginState.Loaded;
            lock (EditorContexts)
            {
                EditorContexts.Add((entry, context));
            }

            return true;
        }
        catch (Exception exception)
        {
            PluginLoader.Fail(entry, exception);
            return false;
        }
        finally
        {
            entry.LoadTime += watch.Elapsed;
            Log.WriteLine($"{info}: its editor part took {watch.ElapsedMilliseconds} ms to load", Log.LogType.Debug);
        }
    }

    // A line of the catalog: what the plugin is and whether it's loaded, else why not
    internal static string Describe(PluginEntry entry)
    {
        var what = entry.Manifest is { } manifest ? $"{manifest.Name} ({manifest.Id} {manifest.Version}, plugin API {manifest.PluginApi})" : entry.Id;
        var state = entry.State switch
        {
            PluginState.Loaded when entry.EditorReason != null => $"loaded but for its editor part, {entry.EditorReason}",
            PluginState.Loaded => "loaded",
            PluginState.Ready => "not loaded",
            _ => $"{entry.State.ToString().ToLowerInvariant()}, {entry.Reason}",
        };
        return $"Plugin {what} from {entry.Folder}: {state}";
    }

    // The editor part's entry type resolved without running it (the self-test)
    internal static Type EditorEntryType(PluginEntry entry)
    {
        var assembly = PluginLoader.LoadEditorAssembly(entry);
        return PluginLoader.EntryType<IEditorPlugin>(assembly, entry.Manifest!.Editor!.Entry, "editor");
    }
}
