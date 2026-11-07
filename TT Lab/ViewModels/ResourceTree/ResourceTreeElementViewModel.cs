using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Input;
using Avalonia.Controls;
using Avalonia.Data;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using Caliburn.Micro;
using Newtonsoft.Json;
using Splat;
using TT_Lab.AssetData;
using TT_Lab.Assets;
using TT_Lab.Assets.Overrides;
using TT_Lab.Command;
using TT_Lab.Commands;
using TT_Lab.Controls;
using TT_Lab.Project;
using TT_Lab.Util;
using TT_Lab.ViewModels.Interfaces;
using Action = System.Action;

namespace TT_Lab.ViewModels.ResourceTree;

internal delegate void DeleteHandler(ResourceTreeElementViewModel deletedViewModel);

/// <summary>
/// An asset's row in the project tree, the plain one: its icon, alias, menu and children. A plugin's asset type gets one through
/// <see cref="ResourceTreeRows.Register{TAsset}"/>
/// </summary>
public class ResourceTreeElementViewModel : PropertyChangedBase
{
    internal event DeleteHandler? OnDeleted;
    
    private protected struct MenuItemSettings
    {
        public MenuItemSettings()
        {
            Header = string.Empty;
            Action = null;
            IsCheckable = false;
            IsChecked = null;
        }

        public string Header { get; set; } = "";
        public Action? Action { get; set; } = null;
        public bool IsCheckable { get; set; } = false;
        public Binding? IsChecked { get; set; } = null;
    }
    
    private readonly IAsset _asset;
    // The row it's listed under, which the tree moves an asset's row to when its file turns up in another folder
    private ResourceTreeElementViewModel? _parent;
    private readonly BindableCollection<MenuItem> _menuOptions = new();
    private BindableCollection<ResourceTreeElementViewModel>? _children;
    private List<ResourceTreeElementViewModel>? _internalChildren;
    private string _newAlias;
    private Boolean _isTargetItem;
    private Boolean _isSelected;
    private Boolean _isExpanded;
    private Boolean _isVisible;
    private Boolean _isRenaming;
    private Boolean _contextMenuCreated;

    /// <summary>
    /// The row of the asset of the URI under the parent row
    /// </summary>
    /// <param name="asset">The asset's URI</param>
    /// <param name="parent">The row it's under, none at the top</param>
    public ResourceTreeElementViewModel(LabURI asset, ResourceTreeElementViewModel? parent = null) : this(AssetManager.Get().GetAsset(asset), parent)
    {
    }

    // A row of what isn't an asset of the project (a group of a chunk's row)
    private protected ResourceTreeElementViewModel(IAsset asset, ResourceTreeElementViewModel? parent)
    {
        _asset = asset;
        _parent = parent;
        _newAlias = Alias;
    }

    internal BindableCollection<ResourceTreeElementViewModel>? Children => _asset.Type == typeof(LevelChunk) ? null : _children;

    internal virtual void Init()
    {
    }

    private protected virtual void Deleted()
    {
        OnDeleted?.Invoke(this);
    }

    private protected void BuildChildren(Folder folder)
    {
        // Folders before the rest, each in the order of their names the folder keeps them in
        var myChildren = folder.Children;
        var children = (from child in myChildren
            let c = AssetManager.Get().GetAsset(child)
            where c is not SerializableAsset { IsHiddenUntilSaved: true }
            select c.GetResourceTreeElement(this)).OrderBy(element => element.Asset is Folder ? 0 : 1);
        _children = new BindableCollection<ResourceTreeElementViewModel>(children);
        _internalChildren = new List<ResourceTreeElementViewModel>(_children);
    }

    // Rows of its own instead of a folder's, none takes them away
    private protected void SetChildren(IReadOnlyList<ResourceTreeElementViewModel>? rows)
    {
        foreach (var row in rows ?? [])
        {
            row._parent = this;
        }

        _children = rows == null ? null : new BindableCollection<ResourceTreeElementViewModel>(rows);
        _internalChildren = rows == null ? null : new List<ResourceTreeElementViewModel>(rows);
        NotifyOfPropertyChange(nameof(Children));
    }

    internal void ClearChildren()
    {
        // Only folders should be capable of this
        if (_internalChildren != null)
        {
            _children = new BindableCollection<ResourceTreeElementViewModel>();
            _internalChildren.ForEach(a => a.ClearChildren());
        }
    }

    internal void LoadChildrenBack()
    {
        if (_internalChildren != null)
        {
            _children = new BindableCollection<ResourceTreeElementViewModel>(_internalChildren);
            _internalChildren.ForEach(a => a.LoadChildrenBack());
        }
    }

    // Folders before assets, each in the order of their names, like the tree gets built
    private static readonly StringComparer NameOrder = StringComparer.OrdinalIgnoreCase;

    private static int InsertionIndex(IReadOnlyList<ResourceTreeElementViewModel> siblings, ResourceTreeElementViewModel child)
    {
        var childIsFolder = child.Asset is Folder;
        for (var i = 0; i < siblings.Count; i++)
        {
            var siblingIsFolder = siblings[i].Asset is Folder;
            if (childIsFolder != siblingIsFolder)
            {
                if (childIsFolder)
                {
                    return i;
                }

                continue;
            }

            if (NameOrder.Compare(siblings[i].Alias, child.Alias) > 0)
            {
                return i;
            }
        }

        return siblings.Count;
    }

    internal void AddNewChild(ResourceTreeElementViewModel child)
    {
        if (_internalChildren == null || _children == null)
        {
            return;
        }
        
        if (_internalChildren.Contains(child))
        {
            return;
        }
        
        _internalChildren.Insert(InsertionIndex(_internalChildren, child), child);
        child._parent = this;
        AddChild(child);
    }

    internal void AddChild(ResourceTreeElementViewModel a)
    {
        if (_internalChildren == null || _children == null)
        {
            return;
        }

        if (!_internalChildren.Contains(a))
        {
            return;
        }
        
        _children.Insert(InsertionIndex(_children, a), a);
    }

    internal void RemoveChild(ResourceTreeElementViewModel child)
    {
        if (_internalChildren == null || _children == null)
        {
            return;
        }
        
        _children.Remove(child);
        _internalChildren.Remove(child);
        if (child._parent == this)
        {
            child._parent = null;
        }
    }

    private protected MenuItem RegisterMenuItem(MenuItemSettings settings = default)
    {
        var newItem = new MenuItem
        {
            Header = settings.Header,
            HorizontalAlignment = HorizontalAlignment.Stretch,
            VerticalAlignment = VerticalAlignment.Center
        };
        
        if (settings.Action != null)
        {
            newItem.Command = new GenerateCommand(settings.Action);
        }

        if (settings is { IsCheckable: true, IsChecked: not null })
        {
            newItem.ToggleType = MenuItemToggleType.CheckBox;
            newItem.Bind(MenuItem.IsCheckedProperty, settings.IsChecked);
        }
        
        _menuOptions.Add(newItem);

        return newItem;
    }

    // The row's own items, before the asset commands every row gets (AssetCommands: TT Lab's own are ProjectTreeCommands)
    private protected virtual void CreateContextMenu()
    {
    }

    internal async void EditInBlender()
    {
        try
        {
            await Tools.Blender.BlenderEditing.EditAsync(Asset);
        }
        catch (Exception exception)
        {
            Log.WriteLine($"Editing {Alias} in Blender failed: {exception.Message}", Log.LogType.Error);
        }
    }

    internal async void UseBlendFile()
    {
        try
        {
            await Tools.Blender.BlenderEditing.UseBlendFileAsync(Asset);
        }
        catch (Exception exception)
        {
            Log.WriteLine($"Using a blend file for {Alias} failed: {exception.Message}", Log.LogType.Error);
        }
    }

    internal async void DuplicateAsset()
    {
        try
        {
            await AssetRelocation.DuplicateAsync(Asset);
        }
        catch (Exception exception)
        {
            Log.WriteLine($"Duplicating {Alias} failed: {exception.Message}", Log.LogType.Error);
        }
    }

    internal async void MoveTo()
    {
        try
        {
            await AssetRelocation.MoveToAsync(Asset);
        }
        catch (Exception exception)
        {
            Log.WriteLine($"Moving {Alias} failed: {exception.Message}", Log.LogType.Error);
        }
    }

    internal virtual void CreateEditor()
    {
        var mainShell = Locator.Current.GetService<ILabManager>()!;
        mainShell.OpenEditor(Asset);
    }

    internal async Task CreateContextMenuAction()
    {
        _menuOptions.Clear();
        
        await Dispatcher.UIThread.InvokeAsync(() =>
        {
            CreateContextMenu();
            // Whatever the row's kind adds of its own, the asset commands follow
            var commands = AssetCommands.MenuItemsFor(new AssetCommandContext(Asset, AssetCommandPlaces.ProjectTree, row: this));
            if (_menuOptions.Count > 0 && commands.Count > 0)
            {
                _menuOptions.Add(new MenuItem { Header = "-" });
            }

            foreach (var item in commands)
            {
                item.HorizontalAlignment = HorizontalAlignment.Stretch;
                item.VerticalAlignment = VerticalAlignment.Center;
                _menuOptions.Add(item);
            }
        }, DispatcherPriority.Background);
    }

    internal void StopRenaming()
    {
        if (!_isRenaming)
        {
            return;
        }
        
        _isRenaming = false;
        NotifyOfPropertyChange(nameof(IsRenaming));
        NotifyOfPropertyChange(nameof(IsNotRenaming));
    }

    internal void SaveRenaming(KeyEventArgs key)
    {
        if (key.Key != Key.Enter)
        {
            return;
        }
        
        _isRenaming = false;
        NotifyOfPropertyChange(nameof(IsRenaming));
        NotifyOfPropertyChange(nameof(IsNotRenaming));
        if (string.IsNullOrEmpty(NewAlias))
        {
            NewAlias = Alias;
            return;
        }

        if (!NameRules.IsAscii(NewAlias))
        {
            Log.WriteLine($"{Alias} isn't renamed to {NewAlias}: a name {NameRules.AsciiOnly}", Log.LogType.Warning);
            NewAlias = Alias;
            return;
        }

        // A folder is its directory, renaming it moves what's in it and gives the links to that the new place. Only its alias changed
        // before, the next look at the disk took it out and read the directory of the old name back
        if (Asset is Folder folder)
        {
            RenameFolder(folder, NewAlias);
            return;
        }

        Alias = NewAlias;
        Asset.Serialize(SerializationFlags.SetDirectoryToAssets);
        // What the Blenders linked to it know it by
        Editors.DocumentViewModel.TellChanged(Asset);
    }

    private async void RenameFolder(Folder folder, string name)
    {
        try
        {
            if (!await AssetRelocation.RenameAsync(folder, name))
            {
                NewAlias = Alias;
            }
        }
        catch (Exception exception)
        {
            NewAlias = Alias;
            Log.WriteLine($"Renaming {Alias} failed: {exception.Message}", Log.LogType.Error);
        }
    }
 
    internal void PerformAssetRename()
    {
        _isRenaming = true;
        NotifyOfPropertyChange(nameof(IsRenaming));
        NotifyOfPropertyChange(nameof(IsNotRenaming));
    }
internal async void StartDeletingAsset()
    {
        var result = new OpenDialogueCommand.DialogueResult();
        var showCommandDialogue = new DeleteAssetDialogue(result, this);
        await showCommandDialogue.ShowDialog(UiUtils.GetMainWindow());
        if (result.Result == null)
        {
            return;
        }
        var receivedAnswer = MiscUtils.ConvertEnum<DeleteAssetDialogue.DeleteAnswerResult>(result.Result);
        if (receivedAnswer == DeleteAssetDialogue.DeleteAnswerResult.No)
        {
            return;
        }
        
        await DeleteAsync();
    }

    // The rows change in place: making the folder's rows again gave every folder under it new lists its rows in the tree didn't show,
    // and a row moved to the folder its file is in got taken out of the one it was made in, it stayed in the tree
    internal async Task<bool> DeleteAsync()
    {
        Log.WriteLine($"Deleting asset {Alias}...");
        if (!await AssetDeletion.DeleteAsync(Asset))
        {
            return false;
        }

        _internalChildren?.Clear();
        _children?.Clear();
        _parent?.RemoveChild(this);
        Deleted();
        return true;
    }

    internal List<ResourceTreeElementViewModel>? GetInternalChildren()
    {
        return Children != null ? _internalChildren : null;
    }

    internal Boolean IsTargetItem
    {
        get => _isTargetItem;
        set
        {
            if (value != _isTargetItem)
            {
                _isTargetItem = value;
                NotifyOfPropertyChange();
            }
        }
    }

    internal Boolean IsRenaming => _isRenaming;

    internal Boolean IsNotRenaming => !_isRenaming;

    internal Bitmap IconPath => AssetIcons.Of(Asset);

    internal Boolean IsSelected
    {
        get => _isSelected;
        set
        {
            if (value != _isSelected)
            {
                _isSelected = value;
                NotifyOfPropertyChange();
            }
        }
    }

    internal Boolean IsExpanded
    {
        get => _isExpanded;
        set
        {
            if (value != _isExpanded)
            {
                _isExpanded = value;
                NotifyOfPropertyChange();
            }

            if (_isExpanded && _parent != null)
            {
                _parent.IsExpanded = true;
            }
        }
    }

    // Puts back whether it was open without opening what it's in: a folder can stay open in one that got closed
    internal void RestoreExpanded(bool isExpanded)
    {
        if (isExpanded != _isExpanded)
        {
            _isExpanded = isExpanded;
            NotifyOfPropertyChange(nameof(IsExpanded));
        }
    }

    internal BindableCollection<MenuItem> MenuOptions => _menuOptions;
    
    /// <summary>
    /// The row it's under, none at the top
    /// </summary>
    public ResourceTreeElementViewModel? Parent => _parent;

    internal Boolean IsVisible
    {
        get => _isVisible;
        set
        {
            if (value != _isVisible)
            {
                _isVisible = value;
                NotifyOfPropertyChange();
            }

            if (_isVisible && _parent != null)
            {
                _parent._isVisible = true;
            }
        }
    }

    /// <summary>
    /// A Blender linked to TT Lab draws it (Tools.Blender.LinkMarks)
    /// </summary>
    internal bool IsLinkedToBlender => Tools.Blender.LinkMarks.IsLinked(_asset.URI);

    // What the marks of the project's overrides are of: a chunk's folder's row marks its chunk
    private protected virtual IAsset MarkedAsset => _asset;

    /// <summary>
    /// The asset is in one of the game's packages while they're read-only: what's changed of it goes into the project's override of it
    /// </summary>
    internal bool IsReadOnlyPackageAsset => PackageAccess.IsReadOnly(_asset.Package);

    /// <summary>
    /// A read-only package's own row, which shows a lock
    /// </summary>
    internal virtual bool ShowsLock => false;

    // The mod of the project the asset is in a package of, none for the game's and the project's own
    private LoadedMod? Mod => ProjectContext.Current?.ModOf(_asset.Package);

    /// <summary>
    /// What the lock says: Mod on a mod's package, Read-only on the game's
    /// </summary>
    internal string LockText => Mod != null ? "Mod" : "Read-only";

    /// <summary>
    /// The project's override of the asset has something of its own: values, a data file of other bytes, a chunk's own values
    /// </summary>
    internal bool IsOverridden => OverrideMarks.Of(MarkedAsset) != OverrideKinds.None;

    /// <summary>
    /// A chunk's instance the chunk doesn't list, shown grayed in its chunk's Taken out group
    /// </summary>
    internal bool IsTakenOut => ChunkTakeOut.IsTakenOut(_asset);

    /// <summary>
    /// What the project added to one of the game's or a mod's chunks: an asset of its own package extending the chunk's
    /// </summary>
    internal bool IsAddition => AddedTo != null;

    private LevelChunk? AddedTo => _asset is { Extends: not null, IsInternal: false } && ProjectContext.Current?.BasePackage?.URI == _asset.Package ? LevelChunk.Owning(_asset) : null;

    /// <summary>
    /// A row of the project's package's listing of what it changed of the other packages (<see cref="OverridesListing"/>), the listing's own
    /// for an asset the tree has a row of elsewhere
    /// </summary>
    internal virtual bool IsOverrideListing => false;

    /// <summary>
    /// The row's tooltip: what the game's packages being read-only and the project's overrides make of the asset
    /// </summary>
    internal string? RowTip
    {
        get
        {
            var project = ProjectContext.Current?.Name;
            var lines = new List<string>();
            if (IsReadOnlyPackageAsset)
            {
                lines.Add(Mod is { } mod
                    ? $"Mod {mod.Manifest.Name} {mod.Manifest.Version} (read-only): edits become overrides in {project}"
                    : $"Retail (read-only): edits become overrides in {project}");
            }

            if (ModsChanging(MarkedAsset) is { Count: > 0 } mods)
            {
                lines.Add($"Changed by {string.Join(" and ", mods)}");
            }

            if (OverrideMarks.Of(MarkedAsset) is var kinds and not OverrideKinds.None)
            {
                lines.Add($"Overridden in {project}: {OverrideMarks.Describe(kinds)}");
            }

            if (AddedTo is { } addedTo)
            {
                lines.Add($"Added to {addedTo.Alias} in {project}");
            }

            if (IsTakenOut && LevelChunk.Owning(_asset) is { } chunk)
            {
                lines.Add($"Taken out of {chunk.Alias}: Put back puts it among its resources again");
            }

            return lines.Count == 0 ? null : string.Join("\n", lines);
        }
    }

    // The mods whose layers override the asset, by their names
    private static IReadOnlyList<string> ModsChanging(IAsset asset)
    {
        if (ProjectContext.Current is not { LoadedMods.Count: > 0 } project)
        {
            return [];
        }

        return project.Overrides.DeltasOf(asset.URI).Where(layer => !layer.Layer.IsWritable)
            .Select(layer => project.LoadedMods.FirstOrDefault(mod => mod.Id == layer.Layer.Name)?.Manifest.Name ?? layer.Layer.Name).Distinct().ToList();
    }

    // What the project's overrides make of the row changed (OverrideStore.LayerChanged, through the tree's controller): its name too, which
    // reverting puts back
    internal virtual void RefreshMarks()
    {
        NotifyOfPropertyChange(nameof(Alias));
        NotifyOfPropertyChange(nameof(IsAddition));
        NotifyOfPropertyChange(nameof(IsReadOnlyPackageAsset));
        NotifyOfPropertyChange(nameof(ShowsLock));
        NotifyOfPropertyChange(nameof(LockText));
        NotifyOfPropertyChange(nameof(IsOverridden));
        NotifyOfPropertyChange(nameof(IsTakenOut));
        NotifyOfPropertyChange(nameof(IsEnabled));
        NotifyOfPropertyChange(nameof(RowTip));
    }

    internal String Alias
    {
        get => _asset.Alias;
        set
        {
            if (value != _asset.Alias)
            {
                _asset.Alias = value;
                NotifyOfPropertyChange();
            }
        }
    }

    internal String NewAlias
    {
        get => _newAlias;
        set
        {
            if (value != _newAlias)
            {
                _newAlias = value;
                NotifyOfPropertyChange();
            }
        }
    }
    
    internal virtual Boolean IsEnabled => !IsTakenOut;

    /// <summary>
    /// The asset whose row it is
    /// </summary>
    public IAsset Asset => _asset;

    internal T GetAsset<T>() where T : IAsset
    {
        return (T)_asset;
    }
}