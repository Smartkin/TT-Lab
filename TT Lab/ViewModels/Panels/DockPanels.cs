using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Dock.Model.ReactiveUI.Controls;
using TT_Lab.Commands;
using TT_Lab.Plugins;

namespace TT_Lab.ViewModels.Panels;

/// <summary>
/// Where a panel docks the first time it's shown (<see cref="DockPanelInfo.DefaultArea"/>)
/// </summary>
public enum DockArea
{
    /// <summary>
    /// With the Scenes and Resources panels
    /// </summary>
    Documents,
    /// <summary>
    /// The Log's pane, under them
    /// </summary>
    Bottom,
    /// <summary>
    /// The Project Tree's pane, at the side
    /// </summary>
    Side,
}

/// <summary>
/// A panel of the shell (<see cref="DockPanels.Register{TPanel}"/>)
/// </summary>
/// <param name="Id">The panel's ID, its plugin's ID and a '/' first (<c>smartkin.notes/panel</c>): what
/// <see cref="Commands.CommandContext.ShowPanel"/> shows it by. The panel's <c>Id</c> has to be the same</param>
/// <param name="Title">The title its Window menu entry has</param>
/// <param name="DefaultArea">Where it docks the first time it's shown</param>
public sealed record DockPanelInfo(string Id, string Title, DockArea DefaultArea)
{
    /// <summary>
    /// Its place among the Window menu's panels, lower first; 1000 by default
    /// </summary>
    public int Order { get; init; } = 1000;
}

/// <summary>
/// The shell's panels. A registered panel is a singleton of TT Lab's container, has an entry in the Window menu that shows it and docks in
/// its default area when it's shown; layouts saved with it have it again, and a layout naming a panel no plugin registers any more is loaded
/// without it. The default layout only has TT Lab's own
/// </summary>
public static class DockPanels
{
    internal const string MenuGroup = "Panels";

    private static readonly CommandList<RegisteredPanel> Panels = new(nameof(DockPanels), panel => panel.Info.Id, panel => panel.Info.Title);

    /// <summary>
    /// Adds a panel, a Dock document of the editor part's (its view a user control of the editor assembly that is ReactiveUI's
    /// <c>IViewFor</c> of it, a <c>ReactiveUserControl</c>, which TT Lab registers and its view locator finds), with its Window menu entry;
    /// registered again, the last one is kept. A plugin's panel and entry are its own, it can't take an ID TT Lab or another plugin has:
    /// that's refused with a warning naming both. Call it from the editor part's entry point, on the UI thread
    /// </summary>
    /// <remarks>
    /// The panel is made by TT Lab's container, its constructor's parameters its services: register it in the context's
    /// <see cref="TT_Lab.Plugins.EditorPluginContext.Services"/> with a factory to hand it the plugin's context (TT Lab registers a panel nothing
    /// registered as a plain singleton).
    /// </remarks>
    /// <example>
    /// The sample plugin's Notes panel, docked with the Project Tree:
    /// <code>
    /// context.Services.AddSingleton(_ => new NotesPanelViewModel(context));
    /// DockPanels.Register&lt;NotesPanelViewModel&gt;(new DockPanelInfo("smartkin.notes/panel", "Notes", DockArea.Side));
    ///
    /// public sealed class NotesPanelViewModel : Document
    /// {
    ///     public NotesPanelViewModel(EditorPluginContext context)
    ///     {
    ///         Id = "smartkin.notes/panel";
    ///         Title = "Notes";
    ///     }
    /// }
    /// </code>
    /// </example>
    /// <typeparam name="TPanel">The panel's view model, a Dock document</typeparam>
    /// <param name="info">Its ID, title and default area</param>
    /// <exception cref="ArgumentException">The panel has no ID or title</exception>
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
