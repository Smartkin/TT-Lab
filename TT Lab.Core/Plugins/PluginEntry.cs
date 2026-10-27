using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;

namespace TT_Lab.Plugins;

internal enum PluginState
{
    // Checked and waiting to be loaded
    Ready,
    // Its parts loaded (an editor part out of range or refused leaves its core part loaded, EditorReason says why)
    Loaded,
    Disabled,
    // The checks refused it before any of its code ran
    Skipped,
    // Loading it or its entry point threw, what it registered is taken back
    Failed,
}

// A plugin the catalog found: where it is, its manifest, whether it's loaded and why not
internal sealed class PluginEntry
{
    internal PluginEntry(string folder, PluginSource source)
    {
        Folder = folder;
        Source = source;
    }

    public string Folder { get; }

    public PluginSource Source { get; }

    // The mods carrying it by name, for a part of a mod's (Source Mod)
    public IReadOnlyList<string> CarriedBy { get; internal set; } = [];

    // None when its plugin.json doesn't read
    public PluginManifest? Manifest { get; internal set; }

    // Once its manifest read and is valid
    public PluginInfo? Info { get; internal set; }

    public string Id => Manifest?.Id ?? Path.GetFileName(Folder);

    public string Name => Manifest?.Name ?? Id;

    public PluginState State { get; internal set; }

    // Why it isn't loaded
    public string? Reason { get; internal set; }

    // Why its editor part isn't loaded while its core part is
    public string? EditorReason { get; internal set; }

    public bool HasCore => Manifest?.Core != null;

    public bool HasEditor => Manifest?.Editor != null;

    // Whether its editor part passed the checks, the host loads it
    public bool LoadsEditor => HasEditor && EditorReason == null;

    public Assembly? CoreAssembly { get; internal set; }

    public Assembly? EditorAssembly { get; internal set; }

    public CorePluginContext? CoreContext { get; internal set; }

    public TimeSpan LoadTime { get; internal set; }

    internal PluginLoadContext? Context { get; set; }

    internal void Skip(string reason)
    {
        State = PluginState.Skipped;
        Reason = reason;
    }

    public override string ToString() => Info?.ToString() ?? Id;
}
