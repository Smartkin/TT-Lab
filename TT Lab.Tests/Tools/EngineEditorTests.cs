using System.Diagnostics;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using TT_Lab.Commands;
using TT_Lab.Tests.Support;
using TT_Lab.Tools.Discord;
using TT_Lab.Tools.Engine;
using TT_Lab.ViewModels;
using TT_Lab.Views;

namespace TT_Lab.Tests.Tools;

// The code editor engine sources open in: its command lines split before the paths go in, the presets' programs found where they install
// themselves (code.cmd through cmd.exe with its quoting), your own command lines; Preferences > Engine's editor rows and what's found after
// Install the tools; and Project > Add/Open/Remove Engine Sources through FakeEngine
[Collection(ProjectCollection.Name)]
public sealed class EngineEditorTests : IDisposable
{
    private static readonly string[] EditorKeys = [UiPreferences.CodeEditor, UiPreferences.CodeEditorFolderCommand, UiPreferences.CodeEditorFileCommand];

    private readonly string[] _wasEditor = [.. EditorKeys.Select(Preferences.GetPreference<string>)];
    private readonly Func<ProcessStartInfo, bool> _start = CodeEditorLauncher.Start;
    private readonly Func<CodeEditorLauncher.Places> _places = CodeEditorLauncher.PlacesOfSystem;
    private readonly Func<string, string, IReadOnlyList<string>, Task<int?>> _ask = EngineCommands.Ask;
    private readonly Func<CommandContext, Task> _installTools = EngineCommands.InstallTools;
    private readonly Func<Task> _showInstallTools = PreferencesViewModel.ShowInstallTools;
    private readonly string _root = Path.Combine(Path.GetTempPath(), "TT Lab Tests", $"editor_{Guid.NewGuid():N}");
    private readonly List<ProcessStartInfo> _started = [];

    public EngineEditorTests()
    {
        Directory.CreateDirectory(_root);
        CodeEditorLauncher.Start = info =>
        {
            _started.Add(info);
            return true;
        };
    }

    public void Dispose()
    {
        for (var i = 0; i < EditorKeys.Length; i++)
        {
            Preferences.SetPreference(EditorKeys[i], _wasEditor[i]);
        }

        CodeEditorLauncher.Start = _start;
        CodeEditorLauncher.PlacesOfSystem = _places;
        EngineCommands.Ask = _ask;
        EngineCommands.InstallTools = _installTools;
        PreferencesViewModel.ShowInstallTools = _showInstallTools;
        Directory.Delete(_root, true);
    }

    private string MakeFile(params string[] path)
    {
        var file = Path.Combine([_root, .. path]);
        Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        File.WriteAllText(file, "");
        return file;
    }

    private CodeEditorLauncher.Places Linux(string pathVariable = "", string? home = null) =>
        new(pathVariable, Path.Combine(_root, "local"), [], home ?? Path.Combine(_root, "home"), false, true, Path.Combine(_root, "snap"));

    private CodeEditorLauncher.Places Windows(string pathVariable = "") =>
        new(pathVariable, Path.Combine(_root, "local"), [Path.Combine(_root, "Program Files")], Path.Combine(_root, "home"), true, false, Path.Combine(_root, "snap"));

    private static CodeEditorLauncher.Preset Preset(string name) => CodeEditorLauncher.Presets.Single(preset => preset.Name == name);

    [Fact]
    public void CommandLinesAreSplitBeforeThePathsGoIn()
    {
        Assert.Equal(["code", "/home/me/My Project/engine", "--goto", "/home/me/My Project/engine/src/a b.cpp:12:5"],
            CodeEditorLauncher.Expand(Preset(CodeEditorLauncher.VsCode).FileCommand, "/home/me/My Project/engine", "/home/me/My Project/engine/src/a b.cpp", 12, 5));
        Assert.Equal(["clion", "--line", "3", "--column", "1", "/a b/c.cpp"], CodeEditorLauncher.Expand(Preset(CodeEditorLauncher.CLion).FileCommand, "/a b", "/a b/c.cpp", 3, 0));
        // Quotes keep spaces in an argument, placeholders in the middle of one keep it one
        Assert.Equal(["/opt/my editor/run", "--open=/x y/z.cpp", "-l7", "-c2", "--workspace", "/x y"],
            CodeEditorLauncher.Expand("\"/opt/my editor/run\" --open={file} -l{line} -c{column} --workspace '{folder}'", "/x y", "/x y/z.cpp", 7, 2));
        Assert.Equal(["kate", "--line", "1", "--column", "1", "/f"], CodeEditorLauncher.Expand(Preset(CodeEditorLauncher.Kate).FileCommand, "/f"));
        Assert.Empty(CodeEditorLauncher.Expand("", "/f"));
    }

    // A .cmd's arguments go through cmd.exe, which takes one command line of its own quoting: the program's metacharacters escaped, the
    // arguments quoted and escaped twice (cmd reads them once, the batch file's %* again)
    [Fact]
    public void CodeCmdGoesThroughCmdWithItsQuoting()
    {
        Assert.Equal(@"C:\Program^ Files\code.cmd ^^^""C:\My^^^ Project\engine^^^"" ^^^""--goto^^^"" ^^^""C:\a^^^&b\x^^^ y.cpp:3:1^^^""",
            CodeEditorLauncher.CmdLine(@"C:\Program Files\code.cmd", [@"C:\My Project\engine", "--goto", @"C:\a&b\x y.cpp:3:1"]));
        // A quote inside, backslashes before it and at the end doubled
        Assert.Equal(@"run.cmd ^^^""a\\\^^^""b\\^^^""", CodeEditorLauncher.CmdLine("run.cmd", [@"a\""b\"]));

        var info = CodeEditorLauncher.StartInfo(new CodeEditorLauncher.EditorProgram(@"C:\Program Files\code.cmd", null), ["/folder"], "/folder");
        Assert.EndsWith("cmd.exe", info.FileName, StringComparison.OrdinalIgnoreCase);
        Assert.Equal(@"/d /s /c ""C:\Program^ Files\code.cmd ^^^""/folder^^^""""", info.Arguments);
        Assert.Empty(info.ArgumentList);
    }

    [Fact]
    public void ThePresetsAreFoundWhereTheyInstallThemselves()
    {
        var vscode = Preset(CodeEditorLauncher.VsCode);
        Assert.Null(CodeEditorLauncher.Find(vscode, "code", Windows()));
        var onPath = MakeFile("bin", "code.cmd");
        var found = CodeEditorLauncher.Find(vscode, "code", Windows(Path.GetDirectoryName(onPath)!))!;
        Assert.Equal(onPath, found.Executable);
        Assert.True(found.ThroughCmd);
        var installed = MakeFile("local", "Programs", "Microsoft VS Code", "Code.exe");
        found = CodeEditorLauncher.Find(vscode, "code", Windows(Path.GetDirectoryName(onPath)!))!;
        Assert.Equal(installed, found.Executable);
        Assert.False(found.ThroughCmd);

        // Linux: on the PATH, its Snap, its Flatpak
        Assert.Null(CodeEditorLauncher.Find(vscode, "code", Linux()));
        var flatpak = Path.Combine(_root, "home", ".local", "share", "flatpak", "app", "com.visualstudio.code");
        Directory.CreateDirectory(flatpak);
        found = CodeEditorLauncher.Find(vscode, "code", Linux())!;
        Assert.Equal("com.visualstudio.code", found.FlatpakId);
        var info = CodeEditorLauncher.StartInfo(found, ["/my engine"], "/my engine");
        Assert.Equal("flatpak", info.FileName);
        Assert.Equal(["run", "--filesystem=/my engine", "com.visualstudio.code", "/my engine"], info.ArgumentList);
        var snap = MakeFile("snap", "code");
        Assert.Equal(snap, CodeEditorLauncher.Find(vscode, "code", Linux())!.Executable);
        var code = MakeFile("usr", "bin", "code");
        Assert.Equal(code, CodeEditorLauncher.Find(vscode, "code", Linux(Path.GetDirectoryName(code)!))!.Executable);

        // Your own: a path, else a name on the PATH or as it is
        var custom = Preset(CodeEditorLauncher.Custom);
        Assert.Null(CodeEditorLauncher.Find(custom, Path.Combine(_root, "nothing"), Linux()));
        Assert.Equal(code, CodeEditorLauncher.Find(custom, code, Linux())!.Executable);
        Assert.Equal("zed", CodeEditorLauncher.Find(custom, "zed", Linux())!.Executable);
    }

    [Fact]
    public void OpeningGoesByThePreferencesAndWarnsWhenTheEditorIsntFound()
    {
        var code = MakeFile("usr", "bin", "code");
        CodeEditorLauncher.PlacesOfSystem = () => Linux(Path.GetDirectoryName(code)!);
        Preferences.SetPreference(UiPreferences.CodeEditor, CodeEditorLauncher.VsCode);

        Assert.True(CodeEditorLauncher.OpenFile("/p/engine/src/a.cpp", 12, 5, "/p/engine"));
        var started = Assert.Single(_started);
        Assert.Equal(code, started.FileName);
        Assert.Equal(["/p/engine", "--goto", "/p/engine/src/a.cpp:12:5"], started.ArgumentList);

        var editor = MakeFile("my editor", "run");
        Preferences.SetPreference(UiPreferences.CodeEditor, CodeEditorLauncher.Custom);
        Preferences.SetPreference(UiPreferences.CodeEditorFolderCommand, $"\"{editor}\" --workspace {{folder}}");
        Assert.True(CodeEditorLauncher.OpenFolder("/p/engine"));
        Assert.Equal(editor, _started[1].FileName);
        Assert.Equal(["--workspace", "/p/engine"], _started[1].ArgumentList);

        // No editor: a warning naming the preference, nothing started
        CodeEditorLauncher.PlacesOfSystem = () => Linux();
        Preferences.SetPreference(UiPreferences.CodeEditor, CodeEditorLauncher.VsCodium);
        var warnings = new List<string>();
        Action<string, Log.LogType> listener = (line, type) =>
        {
            if (type == Log.LogType.Warning)
            {
                warnings.Add(line);
            }
        };
        Log.LineWritten += listener;
        try
        {
            Assert.False(CodeEditorLauncher.OpenFolder("/p/engine"));
        }
        finally
        {
            Log.LineWritten -= listener;
        }

        Assert.Equal(2, _started.Count);
        Assert.Contains(warnings, line => line.Contains("VSCodium wasn't found") && line.Contains("Preferences > Engine"));
        Assert.Equal("VSCodium wasn't found: install it, or pick another editor", CodeEditorLauncher.FoundText(Preset(CodeEditorLauncher.VsCodium)));
    }

    private static void Pump()
    {
        for (var i = 0; i < 10; i++)
        {
            Dispatcher.UIThread.RunJobs();
        }
    }

    private static DiscordPresence Presence() =>
        new(() => new PresenceInputs(ProjectPhase.None, null, null, false, true), () => new FakePresenceClient(), action => action(), () => DateTime.UtcNow);

    // The editor rows: a preset's command lines shown as they are, your own typed in once Custom is picked; what's found of the tools says
    // what Install the tools put there once it's done
    [AvaloniaFact]
    public async Task PreferencesHaveTheEditorAndSayWhatInstallingFound()
    {
        using var engine = new FakeEngine();
        var code = MakeFile("usr", "bin", "code");
        CodeEditorLauncher.PlacesOfSystem = () => Linux(Path.GetDirectoryName(code)!);
        Preferences.SetPreference(UiPreferences.CodeEditor, CodeEditorLauncher.VsCode);
        var viewModel = new PreferencesViewModel(Presence());
        var view = new PreferencesView { DataContext = viewModel };
        view.Show();
        Pump();

        var editor = view.FindControl<ComboBox>("CodeEditor")!;
        var folderCommand = view.FindControl<TextBox>("CodeEditorFolderCommand")!;
        Assert.Equal(CodeEditorLauncher.VsCode, editor.SelectedItem);
        Assert.Equal("code {folder}", folderCommand.Text);
        Assert.True(folderCommand.IsReadOnly);
        Assert.Equal($"Found: {code}", viewModel.FoundCodeEditor);

        editor.SelectedItem = CodeEditorLauncher.Custom;
        Pump();
        Assert.Equal(CodeEditorLauncher.Custom, Preferences.GetPreference<string>(UiPreferences.CodeEditor));
        Assert.False(folderCommand.IsReadOnly);
        folderCommand.Text = "zed {folder}";
        Pump();
        Assert.Equal("zed {folder}", Preferences.GetPreference<string>(UiPreferences.CodeEditorFolderCommand));

        // Install the tools: what's found follows
        Assert.StartsWith("Not installed", viewModel.FoundEngineToolchain);
        Assert.EndsWith("comes from GitHub", viewModel.FoundDecompClone);
        var changed = new List<string?>();
        viewModel.PropertyChanged += (_, e) => changed.Add(e.PropertyName);
        PreferencesViewModel.ShowInstallTools = () => engine.InstallAllAsync();
        await viewModel.InstallTheTools();

        Assert.Contains(nameof(PreferencesViewModel.FoundEngineToolchain), changed);
        Assert.Contains(nameof(PreferencesViewModel.FoundEnginePython), changed);
        Assert.Contains(nameof(PreferencesViewModel.FoundDecompClone), changed);
        Assert.StartsWith("Installed", viewModel.FoundEngineToolchain);
        Assert.StartsWith("Installed", viewModel.FoundEnginePython);
        Assert.Contains("is installed in", viewModel.FoundDecompClone);
        view.Close();
    }

    // Project > Add Engine Sources asks first (the tools when they aren't ready), adds them with the project's progress, then Open opens them;
    // a split that failed makes it Finish, and Remove takes the folder away
    [AvaloniaFact]
    public async Task TheProjectMenuAddsOpensFinishesAndRemovesEngineSources()
    {
        using var engine = new FakeEngine();
        using var project = new TestProject(legacy: false);
        project.Project.DiscContentPathPS2 = engine.MakeDisc();
        using var shell = new TestShell(project.Manager, project.Tree);
        var context = new CommandContext(shell.Shell);
        var add = ShellMenus.All.Single(entry => entry.Id == "tt-lab.project.add-engine-sources");
        var open = ShellMenus.All.Single(entry => entry.Id == "tt-lab.project.open-engine-sources");
        var remove = ShellMenus.All.Single(entry => entry.Id == "tt-lab.project.remove-engine-sources");
        Assert.Null(add.WhyDisabled!(context));
        Assert.Equal("The project has no engine sources: Project > Add Engine Sources... adds them", open.WhyDisabled!(context));
        Assert.Equal(string.Empty, remove.WhyDisabled!(context));

        // The tools aren't ready: Install the tools first, then the question of adding them
        var asked = new List<string>();
        EngineCommands.Ask = (_, message, answers) =>
        {
            asked.Add(answers[0]);
            return Task.FromResult<int?>(0);
        };
        EngineCommands.InstallTools = _ =>
        {
            engine.MakeOwnToolchain();
            engine.MakeOwnPython();
            return Task.CompletedTask;
        };
        engine.SplitExitCode = 1;
        await add.Run(context);

        Assert.Equal(["Install the Tools...", "Add Engine Sources"], asked);
        Assert.False(EngineFolder.Of(project.Project).IsComplete);
        Assert.Equal("Finish Adding Engine Sources...", add.HeaderOf!(context));
        Assert.Null(add.WhyDisabled!(context));
        Assert.Null(remove.WhyDisabled!(context));
        Assert.Contains("didn't finish", open.WhyDisabled!(context));

        engine.SplitExitCode = 0;
        await add.Run(context);

        Assert.True(EngineFolder.Of(project.Project).IsComplete);
        Assert.Equal(["Install the Tools...", "Add Engine Sources"], asked);
        Assert.Equal("Add Engine Sources...", add.HeaderOf!(context));
        Assert.Equal("The project has engine sources: Project > Open Engine Sources opens them", add.WhyDisabled!(context));
        Assert.Null(open.WhyDisabled!(context));
        Assert.Equal(string.Empty, remove.WhyDisabled!(context));

        var code = MakeFile("usr", "bin", "code");
        CodeEditorLauncher.PlacesOfSystem = () => Linux(Path.GetDirectoryName(code)!);
        Preferences.SetPreference(UiPreferences.CodeEditor, CodeEditorLauncher.VsCode);
        await open.Run(context);
        Assert.Equal([EngineFolder.Of(project.Project).Root], Assert.Single(_started).ArgumentList);

        // A folder left Splitting is removed after asking
        File.WriteAllText(EngineFolder.Of(project.Project).InfoPath,
            File.ReadAllText(EngineFolder.Of(project.Project).InfoPath).Replace("\"Complete\"", "\"Splitting\""));
        await remove.Run(context);
        Assert.False(EngineFolder.Of(project.Project).Exists);
    }

    // engine.json that doesn't read (a newer format, a merge's conflict markers) isn't a setup that didn't finish: Add says why, the folder opens
    // to fix it and nothing offers to remove it with its C++ changes (chunk 7b's low)
    [AvaloniaFact]
    public async Task AnEngineJsonThatDoesntReadIsNeverRemoved()
    {
        using var engine = new FakeEngine();
        engine.MakeOwnToolchain();
        engine.MakeOwnPython();
        using var project = new TestProject(legacy: false);
        project.Project.DiscContentPathPS2 = engine.MakeDisc();
        var folder = await EngineSetup.AddAsync(project.Project, null, CancellationToken.None);
        File.WriteAllText(folder.InfoPath, "<<<<<<< HEAD\n" + File.ReadAllText(folder.InfoPath));
        using var shell = new TestShell(project.Manager, project.Tree);
        var context = new CommandContext(shell.Shell);
        var add = ShellMenus.All.Single(entry => entry.Id == "tt-lab.project.add-engine-sources");
        var open = ShellMenus.All.Single(entry => entry.Id == "tt-lab.project.open-engine-sources");
        var remove = ShellMenus.All.Single(entry => entry.Id == "tt-lab.project.remove-engine-sources");

        Assert.Equal("Add Engine Sources...", add.HeaderOf!(context));
        Assert.Contains("doesn't read", add.WhyDisabled!(context));
        Assert.Null(open.WhyDisabled!(context));
        Assert.Contains("doesn't read", remove.WhyDisabled!(context));
        EngineCommands.Ask = (_, _, _) => Task.FromResult<int?>(0);
        await remove.Run(context);
        Assert.True(folder.Exists);

        // Without engine.json at all it's a setup that stopped before writing it, which Remove takes away
        File.Delete(folder.InfoPath);
        Assert.Equal("Finish Adding Engine Sources...", add.HeaderOf!(context));
        Assert.Null(remove.WhyDisabled!(context));
    }

    // Build > Cancel Engine Build is offered while a build runs and stops it
    [AvaloniaFact]
    public async Task CancelEngineBuildStopsTheBuildThatRuns()
    {
        using var engine = new FakeEngine();
        engine.MakeOwnToolchain();
        engine.MakeOwnPython();
        using var project = new TestProject(legacy: false);
        project.Project.DiscContentPathPS2 = engine.MakeDisc();
        var folder = await EngineSetup.AddAsync(project.Project, null, CancellationToken.None);
        using var shell = new TestShell(project.Manager, project.Tree);
        var context = new CommandContext(shell.Shell);
        var cancel = ShellMenus.All.Single(entry => entry.Id == "tt-lab.build.cancel-engine-build");
        Assert.Equal(string.Empty, cancel.WhyDisabled!(context));

        engine.HoldsBuild = true;
        var building = Task.Run(() => EngineBuild.RunAsync(folder, EngineTarget.Normal));
        for (var i = 0; i < 300 && !EngineBuild.IsRunning; i++)
        {
            await Task.Delay(20);
        }

        for (var i = 0; i < 300 && !engine.CommandsOf("python").Any(command => command.Arguments.Contains("tools/build.py")); i++)
        {
            await Task.Delay(20);
        }

        Assert.Null(cancel.WhyDisabled!(context));
        await cancel.Run(context);
        var result = await building;

        Assert.True(result.Cancelled);
        Assert.Equal(string.Empty, cancel.WhyDisabled!(context));
    }
}
