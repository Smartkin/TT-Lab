using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Splat;
using TT_Lab.Commands;
using TT_Lab.Controls;
using TT_Lab.Project;
using TT_Lab.Tools.Engine.Mods;

namespace TT_Lab.Tools.Engine;

// Project > Add Engine Sources... (Finish Adding Engine Sources... after a setup that didn't finish), Open Engine Sources and Remove Engine
// Sources... (a setup that didn't finish): a PAL 1.01 project's copy of the decomp, which its ISO and Play build; Build > Cancel Engine Build
// while one runs
internal sealed class EngineCommands : ICommandSet
{
    private const string EngineGroup = "Engine";

    // What's asked before the sources are added and removed, tests answer it themselves
    internal static Func<string, string, IReadOnlyList<string>, Task<int?>> Ask { get; set; } = ChoiceDialogue.Ask;

    // Install the tools' dialogue, offered when the engine's tools aren't ready; tests stand in for it
    internal static Func<CommandContext, Task> InstallTools { get; set; } = context => context.Shell?.InstallTools() ?? Task.CompletedTask;

    private static int _settingUp;

    public void Register()
    {
        ShellMenus.Add(new MenuCommand("tt-lab.project.add-engine-sources", ShellMenus.Project, "Add Engine Sources...")
        {
            Group = EngineGroup,
            Order = 180,
            Name = "AddEngineSourcesItem",
            ToolTip = "Copies the decomp's sources into the project's engine folder and splits the project's own PAL 1.01 executable into the asm they build " +
                      "with: Build ISO and Play then build the game's engine of them, and C++ changes are the project's engine changes",
            HeaderOf = context => IsUnfinished(context) ? "Finish Adding Engine Sources..." : "Add Engine Sources...",
            WhyDisabled = context => context.Project switch
            {
                null => string.Empty,
                _ when Volatile.Read(ref _settingUp) > 0 => "The engine sources are being added",
                { } project when IsUnfinished(context) => null,
                { } project => EngineFolder.WhyNotAddable(project) ?? (EngineMods.ChoiceOf(project).Refusal is { } refusal
                    ? $"The project's mods have no one engine to make its engine sources of: {refusal}"
                    : null)
            },
            Run = AddAsync
        });
        ShellMenus.Add(new MenuCommand("tt-lab.project.open-engine-sources", ShellMenus.Project, "Open Engine Sources")
        {
            Group = EngineGroup,
            Order = 190,
            Name = "OpenEngineSourcesItem",
            ToolTip = "Opens the project's engine folder in your code editor (Preferences > Engine), set up for clangd",
            WhyDisabled = context => context.Project switch
            {
                null => string.Empty,
                { } project when EngineFolder.OfProject(project) is not { } folder => "The project has no engine sources: Project > Add Engine Sources... adds them",
                { } project when EngineFolder.Of(project).IsUnfinished => "Adding the project's engine sources didn't finish: Project > Finish Adding Engine Sources... finishes it",
                // A folder whose engine.json doesn't read opens, that's where it's fixed
                _ => null
            },
            Run = context =>
            {
                if (context.Project is { } project)
                {
                    CodeEditorLauncher.OpenFolder(EngineFolder.Of(project).Root);
                }

                return Task.CompletedTask;
            }
        });
        ShellMenus.Add(new MenuCommand("tt-lab.project.remove-engine-sources", ShellMenus.Project, "Remove Engine Sources...")
        {
            Group = EngineGroup,
            Order = 200,
            Name = "RemoveEngineSourcesItem",
            ToolTip = "Deletes the engine folder of a setup that didn't finish, a split that failed or was cancelled",
            WhyDisabled = context => context.Project switch
            {
                null => string.Empty,
                _ when Volatile.Read(ref _settingUp) > 0 => "The engine sources are being added",
                { } project when EngineFolder.OfProject(project)?.UnreadableInfo is { } problem =>
                    $"{problem}: the folder isn't taken for a setup that didn't finish, its C++ changes would go with it",
                _ when !IsUnfinished(context) => string.Empty,
                _ => null
            },
            Run = RemoveAsync
        });
        ShellMenus.Add(new MenuCommand("tt-lab.build.cancel-engine-build", ShellMenus.Build, "Cancel Engine Build")
        {
            Group = EngineGroup,
            Order = 300,
            Name = "CancelEngineBuildItem",
            ToolTip = "Stops the engine's build that's running (Build ISO's or Play's), its compiler and everything it started",
            WhyDisabled = _ => EngineBuild.IsRunning ? null : string.Empty,
            Run = _ =>
            {
                EngineBuild.CancelAll();
                return Task.CompletedTask;
            }
        });
    }

    private static ProjectManager? ManagerOf(CommandContext context) => context.Shell?.Manager ?? Locator.Current.GetService<ProjectManager>();

    // engine.json that doesn't read isn't a setup that didn't finish: it's said why and nothing is offered that removes the folder
    private static bool IsUnfinished(CommandContext context) => context.Project is { } project && EngineFolder.OfProject(project) is { IsUnfinished: true };

    private static async Task AddAsync(CommandContext context)
    {
        if (context.Project is not { } project || ManagerOf(context) is not { } manager)
        {
            return;
        }

        var finishing = IsUnfinished(context);
        const string title = "Add Engine Sources";
        var resolution = await EngineTools.ResolveAsync();
        if (!resolution.IsReady)
        {
            var problems = string.Join("\n", resolution.Problems.Select(problem => "• " + problem));
            if (await Ask(title, $"Building engine sources takes tools that aren't ready:\n\n{problems}\n\nTools > Install the tools gets them, Preferences > Engine " +
                                 "names your own.", ["Install the Tools..."]) != 0)
            {
                return;
            }

            await InstallTools(context);
            resolution = await EngineTools.ResolveAsync();
            if (!resolution.IsReady)
            {
                foreach (var problem in resolution.Problems)
                {
                    Log.WriteLine(problem, Log.LogType.Warning);
                }

                return;
            }
        }

        if (!finishing)
        {
            var folder = EngineFolder.Of(project);
            var engineMod = EngineMods.ModOf(project);
            var commit = engineMod?.Manifest.Engine?.BaseCommit ?? EngineTools.SourcesCommit().Commit;
            var whose = engineMod == null
                ? string.Empty
                : $" with {engineMod.Manifest.Name} {engineMod.Manifest.Version}'s engine changes, which the project's own are made on";
            if (await Ask(title, $"TT Lab copies the decomp's sources at {commit[..Math.Min(12, commit.Length)]}{whose} into {folder.Root} and splits this project's own " +
                                 $"{RetailExecutables.PalName} into the asm they build with: nothing of the game is downloaded. It takes a few minutes and about " +
                                 "200 MB with the builds.\n\nBuild ISO and Play then build the game's engine of them, Project > Open Engine Sources opens them in " +
                                 "your code editor and their changes are the project's engine changes.", [title]) != 0)
            {
                return;
            }
        }

        Interlocked.Increment(ref _settingUp);
        try
        {
            using var progress = manager.ShowProgress(finishing ? "Finishing adding engine sources" : "Adding engine sources");
            var steps = new Progress<string>(step => progress.Report(step));
            var cancel = progress.CancellationToken;
            await Task.Run(() => finishing ? EngineSetup.FinishAsync(project, steps, cancel) : EngineSetup.AddAsync(project, steps, cancel), CancellationToken.None);
        }
        catch (OperationCanceledException)
        {
            Log.WriteLine("Adding the engine sources was cancelled: Project > Finish Adding Engine Sources... finishes it, Remove Engine Sources... removes them",
                Log.LogType.Warning);
        }
        catch (EngineToolsMissingException exception)
        {
            foreach (var problem in exception.Problems)
            {
                Log.WriteLine(problem, Log.LogType.Error);
            }
        }
        catch (Exception exception) when (exception is not OutOfMemoryException)
        {
            Log.WriteLine($"The engine sources couldn't be added: {exception.Message}", Log.LogType.Error);
            Log.WriteLine(exception.ToString(), Log.LogType.Debug);
        }
        finally
        {
            Interlocked.Decrement(ref _settingUp);
        }
    }

    private static async Task RemoveAsync(CommandContext context)
    {
        if (context.Project is not { } project || !IsUnfinished(context))
        {
            return;
        }

        if (await Ask("Remove Engine Sources", $"The engine folder {EngineFolder.Of(project).Root} of a setup that didn't finish is deleted, what's in it too.",
                ["Remove Engine Sources"]) != 0)
        {
            return;
        }

        try
        {
            EngineSetup.Remove(project);
        }
        catch (Exception exception) when (exception is System.IO.IOException or UnauthorizedAccessException)
        {
            Log.WriteLine($"The engine folder couldn't be removed: {exception.Message}", Log.LogType.Error);
        }
    }
}
