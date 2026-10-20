using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Avalonia.Threading;
using Dock.Model.ReactiveUI.Controls;
using ReactiveUI;
using ReactiveUI.SourceGenerators;
using Splat;
using TT_Lab.Assets;
using TT_Lab.Project.Links;
using TT_Lab.Util;

namespace TT_Lab.ViewModels.Usages;

/// <summary>
/// The Usages panel: what links to an asset, by the holders keeping the links (assets, prefabs, build profiles) with where each keeps them,
/// found through the project's link index. Double clicking a link opens its holder there, a holder is located in the Project Tree
/// </summary>
public sealed partial class UsagesViewModel : Document
{
    public const string PanelId = "Usages";
    private const string Idle = "Find the usages of an asset from its menu, its editor's More menu or the menu of a link to it";

    [Reactive(SetModifier = AccessModifier.Private)]
    private string _heading = string.Empty;

    [Reactive(SetModifier = AccessModifier.Private)]
    private string _status = Idle;

    [Reactive(SetModifier = AccessModifier.Private)]
    private bool _isSearching;

    private CancellationTokenSource? _search;

    public UsagesViewModel()
    {
        Id = PanelId;
        Title = "Usages";
    }

    public ObservableCollection<UsageHolderRow> Holders { get; } = [];

    /// <summary>
    /// What the panel shows the usages of, none before it's asked
    /// </summary>
    public LabURI? Target { get; private set; }

    /// <summary>
    /// Lists what links to the asset, the search before it given up. The index may be being built, the panel says how far it is
    /// </summary>
    public async Task FindAsync(LabURI target)
    {
        _search?.Cancel();
        var search = new CancellationTokenSource();
        _search = search;
        Target = target;
        Heading = $"Usages of {UsageCaptions.NameOf(target)}";
        Holders.Clear();
        if (LinkIndex.Current is not { } index)
        {
            Status = "No project is open";
            return;
        }

        IsSearching = true;
        Status = "Looking for its usages...";
        void Progressed(LinkIndexProgress progress)
        {
            if (!progress.IsReady)
            {
                Dispatcher.UIThread.Post(() =>
                {
                    if (_search == search)
                    {
                        Status = $"Reading what the project's assets link to: {progress.Done} of {progress.Total}";
                    }
                });
            }
        }

        index.ProgressChanged += Progressed;
        try
        {
            var usages = await index.UsagesOf([target], search.Token);
            if (_search != search)
            {
                return;
            }

            Show(usages);
        }
        catch (OperationCanceledException) when (_search != search || search.IsCancellationRequested)
        {
        }
        catch (OperationCanceledException)
        {
            Status = "The project closed";
        }
        finally
        {
            index.ProgressChanged -= Progressed;
            if (_search == search)
            {
                IsSearching = false;
            }
        }
    }

    /// <summary>
    /// The usages of what was looked for last, looked for again
    /// </summary>
    public Task RefreshAsync() => Target is { } target ? FindAsync(target) : Task.CompletedTask;

    private void Show(IReadOnlyList<LinkUsage> usages)
    {
        var assets = AssetManager.Get();
        foreach (var holder in usages.GroupBy(usage => usage.Holder).OrderBy(group => group.Key, StringComparer.Ordinal))
        {
            var asset = !LinkHolder.IsFileKey(holder.Key) && assets.DoesAssetExist(new LabURI(holder.Key)) ? assets.GetAsset(new LabURI(holder.Key)) : null;
            var (caption, detail) = UsageCaptions.HolderOf(holder.Key, asset);
            var row = new UsageHolderRow
            {
                Key = holder.Key,
                Asset = asset,
                Caption = caption,
                Detail = detail,
                Icon = asset != null ? AssetIcons.Of(asset) : null,
            };
            row.Locations.AddRange(holder.Select(usage => new UsageRow { Holder = row, Usage = usage, Caption = UsageCaptions.Of(usage, asset), Detail = UsageCaptions.DetailOf(usage) }));
            Holders.Add(row);
        }

        var name = Target is { } target ? UsageCaptions.NameOf(target) : "It";
        Status = usages.Count == 0
            ? $"Nothing links to {name}"
            : $"{(usages.Count == 1 ? "1 link" : $"{usages.Count} links")} in {(Holders.Count == 1 ? "1 asset or file" : $"{Holders.Count} assets and files")}";
    }

    /// <summary>
    /// The link's holder opened where it keeps the link
    /// </summary>
    public Task OpenAsync(UsageRow row) => UsageNavigation.OpenAsync(row);

    /// <summary>
    /// The holder's row picked in the Project Tree, or the row of what holds it
    /// </summary>
    public void Locate(UsageHolderRow holder)
    {
        if (holder.Asset is not { } asset || Locator.Current.GetService<ProjectTreeViewModel>() is not { } tree)
        {
            return;
        }

        (Locator.Current.GetService<Interfaces.ILabManager>() as ShellViewModel)?.DockFactory.ShowPanel(tree);
        tree.Locate(asset);
    }
}
