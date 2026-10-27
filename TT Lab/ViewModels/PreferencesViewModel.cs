using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Threading;
using System.Threading.Tasks;
using Avalonia.Media;
using Caliburn.Micro;
using TT_Lab.Command;
using TT_Lab.Tools.Discord;
using TT_Lab.Tools.Engine;
using TT_Lab.Tools.Pcsx2;
using TT_Lab.Util;
using ICommand = System.Windows.Input.ICommand;

namespace TT_Lab.ViewModels;

internal class PreferencesViewModel : Screen
{
    // The sections' titles, what settings.json keeps the collapsed ones by
    public const string GeneralSection = "General";
    public const string DirectGameLaunchSection = "Direct Game Launch";
    public const string EngineSection = "Engine";
    public const string DiscordSection = "Discord Rich Presence";
    public const string BlenderSection = "Blender";

    private static readonly IBrush PresenceOff = new SolidColorBrush(Color.FromRgb(0x55, 0x55, 0x55));
    private static readonly IBrush PresenceConnecting = new SolidColorBrush(Color.FromRgb(0xE8, 0xC3, 0x3A));
    private static readonly IBrush PresenceConnected = new SolidColorBrush(Color.FromRgb(0x3D, 0xBA, 0x4E));
    private static readonly IBrush PresenceNotConnected = new SolidColorBrush(Color.FromRgb(0xD9, 0x44, 0x3A));

    private readonly DiscordPresence _presence;

    public PreferencesViewModel(DiscordPresence presence)
    {
        _presence = presence;
    }

    protected override Task OnActivatedAsync(CancellationToken cancellationToken)
    {
        _presence.ConnectionChanged += OnPresenceConnectionChanged;
        NotifyOfPropertyChange(nameof(DiscordStatus));
        return base.OnActivatedAsync(cancellationToken);
    }

    protected override Task OnDeactivateAsync(bool close, CancellationToken cancellationToken)
    {
        if (close)
        {
            _presence.ConnectionChanged -= OnPresenceConnectionChanged;
            Preferences.Save();
        }
        
        return base.OnDeactivateAsync(close, cancellationToken);
    }

    private void OnPresenceConnectionChanged() => NotifyOfPropertyChange(nameof(DiscordStatus));

    public bool IsGeneralExpanded
    {
        get => IsExpanded(GeneralSection);
        set => SetExpanded(GeneralSection, value);
    }

    public bool IsDirectGameLaunchExpanded
    {
        get => IsExpanded(DirectGameLaunchSection);
        set => SetExpanded(DirectGameLaunchSection, value);
    }

    public bool IsEngineExpanded
    {
        get => IsExpanded(EngineSection);
        set => SetExpanded(EngineSection, value);
    }

    public bool IsDiscordExpanded
    {
        get => IsExpanded(DiscordSection);
        set => SetExpanded(DiscordSection, value);
    }

    public bool IsBlenderExpanded
    {
        get => IsExpanded(BlenderSection);
        set => SetExpanded(BlenderSection, value);
    }

    private static bool IsExpanded(string section) => !Preferences.GetPreference<List<string>>(UiPreferences.CollapsedPreferenceSections).Contains(section);

    private void SetExpanded(string section, bool expanded, [CallerMemberName] string? property = null)
    {
        if (IsExpanded(section) == expanded)
        {
            return;
        }

        var collapsed = Preferences.GetPreference<List<string>>(UiPreferences.CollapsedPreferenceSections).Where(name => name != section).ToList();
        if (!expanded)
        {
            collapsed.Add(section);
        }

        Preferences.SetPreference(UiPreferences.CollapsedPreferenceSections, collapsed);
        NotifyOfPropertyChange(property);
    }
    
    public ICommand SetProjectsPathCommand => new SelectFolderCommand(null, this, nameof(ProjectsPath));

    public ICommand SetPs2DiscContentPathCommand => new SelectFolderCommand(null, this, nameof(Ps2ContentPath));

    public ICommand SetXboxDiscContentPathCommand => new SelectFolderCommand(null, this, nameof(XboxContentPath));

    public bool AreEasterEggsEnabled
    {
        get => Preferences.GetPreference<bool>(UiPreferences.SillinessEnabled);
        set
        {
            Preferences.SetPreference(UiPreferences.SillinessEnabled, value);
            NotifyOfPropertyChange();
        }
    }

    public string Ps2ContentPath
    {
        get => Preferences.GetPreference<string>(Preferences.Ps2DiscContentPath);
        set
        {
            Preferences.SetPreference(Preferences.Ps2DiscContentPath, value);
            NotifyOfPropertyChange();
        }
    }

    public string XboxContentPath
    {
        get => Preferences.GetPreference<string>(Preferences.XboxDiscContentPath);
        set
        {
            Preferences.SetPreference(Preferences.XboxDiscContentPath, value);
            NotifyOfPropertyChange();
        }
    }

    public string ProjectsPath
    {
        get => Preferences.GetPreference<string>(UiPreferences.ProjectsPath);
        set
        {
            Preferences.SetPreference(UiPreferences.ProjectsPath, value);
            NotifyOfPropertyChange();
        }
    }

    // Direct Game Launch: what the Play button of a chunk's scene plays it with (Tools/Pcsx2), none picked finds them on its own
    public string Pcsx2Path
    {
        get => Preferences.GetPreference<string>(Preferences.Pcsx2Path);
        set
        {
            Preferences.SetPreference(Preferences.Pcsx2Path, value);
            NotifyOfPropertyChange();
        }
    }

    public string Pcsx2DiscImage
    {
        get => Preferences.GetPreference<string>(Preferences.Pcsx2DiscImage);
        set
        {
            Preferences.SetPreference(Preferences.Pcsx2DiscImage, value);
            NotifyOfPropertyChange();
        }
    }

    public bool ReloadGameAfterSaving
    {
        get => Preferences.GetPreference<bool>(Preferences.Pcsx2ReloadOnSave);
        set
        {
            Preferences.SetPreference(Preferences.Pcsx2ReloadOnSave, value);
            NotifyOfPropertyChange();
        }
    }

    public string Pcsx2Arguments
    {
        get => Preferences.GetPreference<string>(Preferences.Pcsx2Arguments);
        set
        {
            Preferences.SetPreference(Preferences.Pcsx2Arguments, value);
            NotifyOfPropertyChange();
        }
    }

    public bool DiscordEnabled
    {
        get => Preferences.GetPreference<bool>(UiPreferences.DiscordRichPresence);
        set
        {
            Preferences.SetPreference(UiPreferences.DiscordRichPresence, value);
            NotifyOfPropertyChange();
        }
    }

    // Dark gray while it's off, yellow connecting, green connected, red while Discord can't be reached
    public IBrush DiscordStatus => _presence.Connection switch
    {
        PresenceConnection.Connecting => PresenceConnecting,
        PresenceConnection.Connected => PresenceConnected,
        PresenceConnection.NotConnected => PresenceNotConnected,
        _ => PresenceOff
    };

    public string FoundPcsx2 => Pcsx2Install.Find("") switch
    {
        { IsFlatpak: true } => $"Found: its Flatpak ({Pcsx2Install.FlatpakId})",
        { } install => $"Found: {install.Executable}",
        null => "Not found, pick its executable"
    };

    public async Task ChoosePcsx2()
    {
        var picked = await UiUtils.GetFileFromDialogueAsync("Pick PCSX2's executable", "PCSX2", OperatingSystem.IsWindows() ? ["*.exe"] : ["*"]);
        if (!string.IsNullOrEmpty(picked))
        {
            Pcsx2Path = picked;
        }
    }

    public void ForgetPcsx2() => Pcsx2Path = "";

    public async Task ChooseDiscImage()
    {
        var picked = await UiUtils.GetFileFromDialogueAsync("Pick a disc image of Crash Twinsanity (PS2)", "Disc images", ["*.iso", "*.bin", "*.chd", "*.cso"]);
        if (!string.IsNullOrEmpty(picked))
        {
            Pcsx2DiscImage = picked;
        }
    }

    public void ForgetDiscImage() => Pcsx2DiscImage = "";

    // Engine: the user's own tools in place of what Tools > Install the tools installs for building the engine (Tools/Engine), none picked
    // uses those; TT_LAB_DECOMP names a clone over the preference's
    public string EngineToolchainPath
    {
        get => Preferences.GetPreference<string>(Preferences.EngineToolchainPath);
        set
        {
            Preferences.SetPreference(Preferences.EngineToolchainPath, value);
            NotifyOfPropertyChange();
            NotifyOfPropertyChange(nameof(FoundEngineToolchain));
        }
    }

    public string EnginePythonPath
    {
        get => Preferences.GetPreference<string>(Preferences.EnginePythonPath);
        set
        {
            Preferences.SetPreference(Preferences.EnginePythonPath, value);
            NotifyOfPropertyChange();
            NotifyOfPropertyChange(nameof(FoundEnginePython));
        }
    }

    public string DecompClonePath
    {
        get => Preferences.GetPreference<string>(Preferences.DecompClonePath);
        set
        {
            Preferences.SetPreference(Preferences.DecompClonePath, value);
            NotifyOfPropertyChange();
            NotifyOfPropertyChange(nameof(DecompCloneNote));
            NotifyOfPropertyChange(nameof(FoundDecompClone));
        }
    }

    public ICommand ChooseEngineToolchainCommand => new SelectFolderCommand(null, this, nameof(EngineToolchainPath));

    public ICommand ChooseDecompCloneCommand => new SelectFolderCommand(null, this, nameof(DecompClonePath));

    public async Task ChooseEnginePython()
    {
        var picked = await UiUtils.GetFileFromDialogueAsync("Pick a Python that has the decomp's packages (a decomp clone's .venv)", "Python",
            OperatingSystem.IsWindows() ? ["*.exe"] : ["*"]);
        if (!string.IsNullOrEmpty(picked))
        {
            EnginePythonPath = picked;
        }
    }

    public void ForgetEngineToolchain() => EngineToolchainPath = "";

    public void ForgetEnginePython() => EnginePythonPath = "";

    public void ForgetDecompClone() => DecompClonePath = "";

    // What's found without one of the user's own, what the empty fields say
    public string FoundEngineToolchain
    {
        get
        {
            var options = EngineTools.Options;
            return EngineTools.IsToolchainInstalled(options)
                ? $"Installed: {options.InstalledToolchain}"
                : $"Not installed: Tools > Install the tools gets ps2dev {options.Pins.Toolchain.Version}";
        }
    }

    public string FoundEnginePython
    {
        get
        {
            var options = EngineTools.Options;
            return EngineTools.IsVenvInstalled(options)
                ? $"Installed: {options.VenvPython}"
                : $"Not installed: Tools > Install the tools gets Python {options.Pins.PythonVersion} and the decomp's packages";
        }
    }

    // Where the sources of the commit TT Lab pins come from without a clone: shipped with TT Lab, installed, else GitHub
    public string FoundDecompClone
    {
        get
        {
            var options = EngineTools.Options;
            var commit = options.Pins.Decomp.Commit;
            var pinned = $"None: the commit TT Lab pins ({commit[..Math.Min(12, commit.Length)]})";
            if (System.IO.Directory.Exists(options.ShippedDecomp(commit)))
            {
                return $"{pinned} is shipped with TT Lab";
            }

            return System.IO.Directory.Exists(options.UserDecomp(commit)) ? $"{pinned} is installed in {options.UserDecomp(commit)}" : $"{pinned} comes from GitHub";
        }
    }

    // TT_LAB_DECOMP's clone, which wins over the one picked here
    public string DecompCloneNote => Environment.GetEnvironmentVariable(EngineTools.DecompCloneVariable) is { Length: > 0 } clone
        ? $"{EngineTools.DecompCloneVariable} names {clone}, which TT Lab takes in place of this"
        : string.Empty;

    // Install the tools' dialogue, tests stand in for it
    internal static Func<Task> ShowInstallTools { get; set; } = () => Controls.InstallToolsDialogue.Show(new InstallToolsViewModel());

    // What's found changes with what got installed
    public async Task InstallTheTools()
    {
        await ShowInstallTools();
        NotifyOfPropertyChange(nameof(FoundEngineToolchain));
        NotifyOfPropertyChange(nameof(FoundEnginePython));
        NotifyOfPropertyChange(nameof(FoundDecompClone));
    }

    // The code editor engine sources and the Log's located entries open in: a preset, or your own command lines
    public IReadOnlyList<string> CodeEditors { get; } = CodeEditorLauncher.Presets.Select(preset => preset.Name).ToList();

    public string CodeEditor
    {
        get => CodeEditorLauncher.Current.Name;
        set
        {
            if (value == null || value == CodeEditor)
            {
                return;
            }

            Preferences.SetPreference(UiPreferences.CodeEditor, value);
            NotifyOfPropertyChange();
            NotifyOfPropertyChange(nameof(IsCustomCodeEditor));
            NotifyOfPropertyChange(nameof(CodeEditorFolderCommand));
            NotifyOfPropertyChange(nameof(CodeEditorFileCommand));
            NotifyOfPropertyChange(nameof(FoundCodeEditor));
        }
    }

    public bool IsCustomCodeEditor => CodeEditor == CodeEditorLauncher.Custom;

    // A preset's command lines are shown as they are, your own are the preferences'
    public string CodeEditorFolderCommand
    {
        get => CodeEditorLauncher.CommandsOf(CodeEditorLauncher.Current).Folder;
        set
        {
            if (!IsCustomCodeEditor)
            {
                return;
            }

            Preferences.SetPreference(UiPreferences.CodeEditorFolderCommand, value ?? "");
            NotifyOfPropertyChange();
            NotifyOfPropertyChange(nameof(FoundCodeEditor));
        }
    }

    public string CodeEditorFileCommand
    {
        get => CodeEditorLauncher.CommandsOf(CodeEditorLauncher.Current).File;
        set
        {
            if (!IsCustomCodeEditor)
            {
                return;
            }

            Preferences.SetPreference(UiPreferences.CodeEditorFileCommand, value ?? "");
            NotifyOfPropertyChange();
        }
    }

    public string FoundCodeEditor => CodeEditorLauncher.FoundText(CodeEditorLauncher.Current);

    // Blender: what Edit in Blender opens models in (Tools/Blender), none picked finds it on its own
    public string BlenderPath
    {
        get => Preferences.GetPreference<string>(UiPreferences.BlenderPath);
        set
        {
            Preferences.SetPreference(UiPreferences.BlenderPath, value);
            NotifyOfPropertyChange();
            NotifyOfPropertyChange(nameof(FoundBlender));
        }
    }

    public string FoundBlender => Tools.Blender.BlenderInstall.Find("") switch
    {
        { IsFlatpak: true } => $"Found: its Flatpak ({Tools.Blender.BlenderInstall.FlatpakId})",
        { } install => $"Found: {install.Executable}",
        null => "Not found, pick its executable"
    };

    private string _blenderAddon = string.Empty;

    // How installing the add-on went
    public string BlenderAddon
    {
        get => _blenderAddon;
        private set
        {
            _blenderAddon = value;
            NotifyOfPropertyChange();
        }
    }

    public async Task ChooseBlender()
    {
        var picked = await UiUtils.GetFileFromDialogueAsync("Pick Blender's executable", "Blender", OperatingSystem.IsWindows() ? ["*.exe"] : ["*"]);
        if (!string.IsNullOrEmpty(picked))
        {
            BlenderPath = picked;
        }
    }

    public void ForgetBlender() => BlenderPath = "";

    public async Task InstallBlenderAddon()
    {
        BlenderAddon = "Installing...";
        BlenderAddon = await Tools.Blender.BlenderAddonInstaller.InstallIntoPreferredBlender() ?? "Installed";
    }
}