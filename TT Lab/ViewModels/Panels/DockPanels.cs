using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Dock.Model.ReactiveUI.Controls;
using TT_Lab.Commands;
using TT_Lab.Plugins;

namespace TT_Lab.ViewModels.Panels;

// Where a panel docks the first time it's shown
public enum DockArea
{
    // With the Scenes and Resources panels
    Documents,
    // The Log's pane, under them
    Bottom,
    // The Project Tree's pane, at the side
    Side,
}

// A panel of the shell: its ID, the title its Window menu entry has, where it docks and its place among the Window menu's panels (lower first)
public sealed record DockPanelInfo(string Id, string Title, DockArea DefaultArea)
{
    public int Order { get; init; } = 1000;
}

// The shell's panels. A registered panel is a DI singleton, has an entry in the Window menu that shows it (in the Window menu's Panels group)
// and docks in its default area when it's shown; layouts may have it (DockFactory.ValidateLayout), the default layout only has TT Lab's own
public static class DockPanels
{
    internal const string MenuGroup = "Panels";

    private static readonly CommandList<RegisteredPanel> Panels = new(nameof(DockPanels), panel => panel.Info.Id, panel => panel.Info.Title);

    // Registered again, the last one is kept. A plugin's panel (its type's) and its Window menu entry are its own, it can't take an ID TT Lab
    // or another plugin has
    public static void Register<TPanel>(DockPanelInfo info) where TPanel : Document
    {
        ArgumentNullException.ThrowIfNull(info);
        ArgumentException.ThrowIfNullOrWhiteSpace(info.Id, nameof(info));
        ArgumentException.ThrowIfNullOrWhiteSpace(info.Title, nameof(info));
        CommandSets.Ensure();
        var owner = ExtensionLedger.OwnerOf(typeof(TPanel));
        if (!Panels.Add(new RegisteredPanel(typeof(TPanel), info), owner))
        {
            return;
        }

        ShellMenus.Add(new MenuCommand(MenuCommandId(info.Id), ShellMenus.Window, info.Title)
        {
            Group = MenuGroup,
            Order = info.Order,
            Run = context =>
            {
                context.ShowPanel(info.Id);
                return Task.CompletedTask;
            },
        }, owner, idKey: false);
    }

    internal static IReadOnlyList<RegisteredPanel> All
    {
        get
        {
            CommandSets.Ensure();
            return Panels.Entries;
        }
    }

    internal static RegisteredPanel? Find(string id) => All.FirstOrDefault(panel => panel.Info.Id == id);

    internal static RegisteredPanel? Of(Type type) => All.FirstOrDefault(panel => panel.PanelType == type);

    internal static bool IsPanel(Type type) => Of(type) != null;

    // Tests take what they registered out again
    internal static bool Remove(string id)
    {
        CommandSets.Ensure();
        var removed = Panels.Remove(id);
        ShellMenus.Remove(MenuCommandId(id));
        return removed;
    }

    private static string MenuCommandId(string panelId) => $"window.panels.{panelId}";
}

internal sealed record RegisteredPanel(Type PanelType, DockPanelInfo Info);
