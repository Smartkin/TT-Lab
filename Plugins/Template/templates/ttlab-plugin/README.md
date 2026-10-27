# TTLAB_PLUGIN_NAME

A plugin of TT Lab, ID `TTLAB_PLUGIN_ID`, made with `dotnet new ttlab-plugin`. It's built against TT Lab TTLAB_SDK_VERSION's plugin SDK.

## Building

Put `TTLab.PluginSdk.Core.TTLAB_SDK_VERSION.nupkg` and `TTLab.PluginSdk.Editor.TTLAB_SDK_VERSION.nupkg` (TT Lab's build artifact
TT-Lab-PluginSdk) into `sdk/`, which `nuget.config` makes a package source, then:

```
dotnet build
```

A build lays the plugin out in `plugin/` of its project's `bin/<configuration>/net8.0/`, the editor part's project's the whole plugin (a
plugin without an editor part has its core part's): `plugin.json`, written of the settings in `Directory.Build.props` (ID, name, version,
authors, description) and the parts' entry types (`TtLabPluginEntry` in the projects), the core part in `core/` and the editor part in
`editor/`, each with its own dependencies. TT Lab's own assemblies, and the libraries TT Lab has, are never copied there: the plugin runs
with TT Lab's.

## Trying it in TT Lab

TT Lab loads the plugins of the folders `TT_LAB_PLUGIN_DEV` names (a plugin's folder or a folder of them by its full path, separated like
`PATH`) as it starts, before the ones installed in its plugins folder. The launch profile `TT Lab` starts the TT Lab that
`TT_LAB_EXECUTABLE` names with the plugin's built folder there. Tools > Plugins... lists what the plugin adds, or why it isn't loaded.

## Installing it

`dotnet build -t:PackTtLabPlugin` of the project whose `plugin/` is the whole plugin (`TTLAB_PLUGIN_NAME.Editor`, or
`TTLAB_PLUGIN_NAME.Core` for a plugin without an editor part) makes `TTLAB_PLUGIN_ID-<version>.zip` next to the plugin's folder, which
Tools > Plugins... > Install from file installs.

## Its parts

- The core part (`TTLAB_PLUGIN_NAME.Core`) is what TT Lab and the ModManager load: asset types, build steps, importers and exporters,
  raw item formats, link extractors. It uses TT Lab.Core and TwinTech, never TT Lab's editor or a UI library, which the ModManager doesn't
  have. Its asset types are what projects need the plugin for: a project with one records the plugin, and mods of the project carry the
  core part.
- The editor part (`TTLAB_PLUGIN_NAME.Editor`) is what TT Lab's editor loads: tree rows, icons, creation entries, editors, commands,
  menus, panels and viewport objects.
- What a plugin registers is its own: it can't take what TT Lab or another plugin registered, and its IDs start with its own ID and a `/`.
- The plugin API (`TtLabPluginApi`, the SDK's) decides which TT Labs load the plugin.
