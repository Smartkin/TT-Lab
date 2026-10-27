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
using TT_Lab.Assets.Code;
using TT_Lab.Assets.Instance;
using TT_Lab.Project.Links;
using TT_Lab.Util;

namespace TT_Lab.ViewModels.Usages;

// The Usages panel: what links to an asset, by the holders keeping the links (assets, prefabs, build profiles) with where each keeps them,
// found through the project's link index. Double clicking a link opens its holder there, a holder is located in the Project Tree
internal sealed partial class UsagesViewModel : Document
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

    // What the panel shows the usages of, none before it's asked
    public LabURI? Target { get; private set; }

    // What of the target the usages shown name (a default chunk's particle system by its names and its index) and what it's called, worked
    // out again by every search: Find again after a save that renamed the scripts and moved the system looks for what they write now, after
    // its changes were discarded for what it was saved as. None for every usage
    private Func<(string Subject, IReadOnlySet<string> SubKeys)>? _lookFor;
    private string? _subject;

    // Lists what links to the asset, the search before it given up. The index may be being built, the panel says how far it is
    public Task FindAsync(LabURI target) => FindAsync(target, null);

    // Lists the scripts and command packs naming one of the default chunk's particle systems, by its name or written as its index: the usages
    // of its particles of the system's keys, its name and keys worked out by every search (UsagesCommands' search of it)
    public Task FindParticleSystemAsync(LabURI particles, Func<(string Name, IReadOnlySet<string> Keys)> system)
    {
        return FindAsync(particles, () =>
        {
            var (name, keys) = system();
            return ($"particle system {name}", keys);
        });
    }

    private async Task FindAsync(LabURI target, Func<(string Subject, IReadOnlySet<string> SubKeys)>? lookFor)
    {
        _search?.Cancel();
        var search = new CancellationTokenSource();
        _search = search;
        Target = target;
        _lookFor = lookFor;
        _subject = null;
        IReadOnlySet<string>? subKeys = null;
        if (lookFor != null)
        {
            (_subject, subKeys) = lookFor();
        }

        Heading = $"Usages of {_subject ?? UsageCaptions.NameOf(target)}";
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
            var usages = (await index.UsagesOf([target], search.Token)).Where(usage => subKeys == null || usage.Location.SubKey is { } key && subKeys.Contains(key)).ToList();
            // What a script that doesn't parse refers to in its commands isn't known, a behaviour it runs is
            var partial = AssetManager.Get().DoesAssetExist(target) && AssetManager.Get().GetAsset(target) is GameObject or CollisionSurface or DefaultParticles
                ? await index.PartialHoldersAsync(cancel: search.Token)
                : [];
            if (_search != search)
            {
                return;
            }

            Show(usages, partial.Count);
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

    // The usages of what was looked for last, looked for again
    public Task RefreshAsync() => Target is { } target ? FindAsync(target, _lookFor) : Task.CompletedTask;

    private void Show(IReadOnlyList<LinkUsage> usages, int partialScripts)
    {
        var scripts = new ScriptLines();
        foreach (var holder in usages.GroupBy(usage => usage.Holder).OrderBy(group => group.Key, StringComparer.Ordinal))
        {
            var asset = LinkHolder.AssetOf(holder.Key);
            var (caption, detail) = UsageCaptions.HolderOf(holder.Key, asset);
            var row = new UsageHolderRow
            {
                Key = holder.Key,
                Asset = asset,
                Caption = caption,
                Detail = detail,
                Icon = asset != null ? AssetIcons.Of(asset) : null,
            };
            row.Locations.AddRange(holder.Select(usage => new UsageRow
            {
                Holder = row, Usage = usage, Caption = UsageCaptions.Of(usage, asset, scripts), Detail = UsageCaptions.DetailOf(usage, asset, scripts)
            }));
            Holders.Add(row);
        }

        var name = _subject ?? (Target is { } target ? UsageCaptions.NameOf(target) : "It");
        Status = usages.Count == 0
            ? $"Nothing links to {name}"
            : $"{(usages.Count == 1 ? "1 link" : $"{usages.Count} links")} in {(Holders.Count == 1 ? "1 asset or file" : $"{Holders.Count} assets and files")}";
        if (partialScripts > 0)
        {
            Status += $". {(partialScripts == 1 ? "1 script doesn't" : $"{partialScripts} scripts don't")} parse: what {(partialScripts == 1 ? "its" : "their")} commands refer to isn't known";
        }
    }

    // The link's holder opened where it keeps the link
    public Task OpenAsync(UsageRow row) => UsageNavigation.OpenAsync(row);

    // The holder's row picked in the Project Tree, or the row of what holds it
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
