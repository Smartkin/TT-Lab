using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using TT_Lab.Assets;
using TT_Lab.Assets.Overrides;
using TT_Lab.Assets.Replace;
using TT_Lab.Controls;
using TT_Lab.Project;
using TT_Lab.Project.Links;
using TT_Lab.ViewModels.Usages;

namespace TT_Lab.Commands;

// Replace everywhere next to Find usages (the project tree's rows, Chunk Resources' rows, the asset header's More menu, a link's menu) and
// Edit > Undo Replace, which takes the last replace back while nothing changed what it wrote
internal sealed class ReplaceEverywhereCommands : ICommandSet
{
    public const string ReplaceId = "tt-lab.links.replace-everywhere";
    public const string ReplaceLinkedId = "tt-lab.links.replace-linked-everywhere";
    public const string UndoId = "tt-lab.edit.undo-replace";

    // What's picked and ticked, and what's told when it can't be done: the tests answer them
    internal static Func<LabURI, Task<ReplaceEverywhereChoice?>> Ask { get; set; } = ReplaceEverywhereDialogue.Ask;
    internal static Func<string, string, Task> Tell { get; set; } = async (title, message) => await ChoiceDialogue.Ask(title, message, []);

    public void Register()
    {
        AssetCommands.Add(new AssetCommand(ReplaceId, "Replace everywhere...")
        {
            Group = UsagesCommands.LinksGroup,
            Order = 710,
            ToolTip = "Replaces every link to it with another asset of its kind: pick it and tick the links, the files change right away (Edit > Undo Replace takes it back)",
            AppliesTo = context => UsagesCommands.TargetOf(context.Asset) != null,
            Run = context => ReplaceAsync(UsagesCommands.TargetOf(context.Asset)!.URI),
        });
        PropertyCommands.Add(new PropertyCommand(ReplaceLinkedId, "Replace everywhere...")
        {
            Group = UsagesCommands.LinksGroup,
            Order = 410,
            ToolTip = "Replaces every link to the linked asset with another asset of its kind (Edit > Undo Replace takes it back)",
            AppliesTo = context => UsagesCommands.LinkedBy(context.Property.GetValue()) != null,
            HeaderOf = context => $"Replace {UsagesCommands.LinkedBy(context.Property.GetValue())!.Alias} everywhere...",
            Run = context => ReplaceAsync(UsagesCommands.LinkedBy(context.Property.GetValue())!.URI),
        });
        ShellMenus.Add(new MenuCommand(UndoId, ShellMenus.Edit, "Undo Replace")
        {
            Group = "Replace",
            Order = 100,
            Name = "UndoReplaceItem",
            ToolTip = "Takes the last Replace everywhere back: the files it wrote get their bytes back, while nothing changed them since",
            HeaderOf = context => context.Project is { } project && ReplaceJournal.Load(project) is { } last ? $"Undo Replace of {UsageCaptions.NameOf(last.Target)}" : "Undo Replace",
            WhyDisabled = context => context.Project is { } project ? ReplaceJournal.WhyNotUndoable(project) : string.Empty,
            Run = context => context.Project is { } project ? UndoAsync(project) : Task.CompletedTask,
        });
    }

    private static async Task ReplaceAsync(LabURI target)
    {
        if (await Ask(target) is not { Ticked.Count: > 0 } choice)
        {
            return;
        }

        // Refused, it's told why (an ArgumentException when the replacement went while the dialogue was open)
        try
        {
            var result = await ReplaceExecutor.RunAsync(choice.Plan, choice.Ticked);
            if (result.Left.Count > 0)
            {
                var reasons = result.Left.Select(left => $"{HolderName(left.Usage.Holder)}: {left.Reason}").Distinct().Take(5);
                await Tell("Replace everywhere", $"{result.Replaced} links were replaced, {result.Left.Count} left as they were:\n{string.Join("\n", reasons)}");
            }
        }
        catch (Exception exception) when (exception is IOException or InvalidOperationException or UnauthorizedAccessException or ReadOnlyPackageException
                                              or ArgumentException)
        {
            Log.WriteLine(exception.Message, Log.LogType.Error);
            await Tell("Can't replace", exception.Message);
        }
    }

    private static string HolderName(string key) => UsageCaptions.HolderOf(key, LinkHolder.AssetOf(key)).Caption;

    private static async Task UndoAsync(IProject project)
    {
        try
        {
            await ReplaceJournal.UndoAsync(project);
        }
        catch (Exception exception) when (exception is IOException or InvalidOperationException or UnauthorizedAccessException)
        {
            Log.WriteLine(exception.Message, Log.LogType.Error);
            await Tell("Can't undo the replace", exception.Message);
        }
    }
}
