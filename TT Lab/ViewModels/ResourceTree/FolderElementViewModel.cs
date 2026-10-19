using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Avalonia.Controls;
using Avalonia.Data;
using Caliburn.Micro;
using Splat;
using TT_Lab.AssetData;
using TT_Lab.AssetData.Instance;
using TT_Lab.Assets;
using TT_Lab.Assets.Instance;
using TT_Lab.Models;
using TT_Lab.Project;
using TT_Lab.Util;
using TT_Lab.ViewModels.Interfaces;
using TT_Lab.Views;
using Twinsanity.Libraries;

namespace TT_Lab.ViewModels.ResourceTree;

// TODO: Currently we can't determine if the folder belongs to a chunk.
// TODO: Need to fix that for proper context menus
public class FolderElementViewModel : ResourceTreeElementViewModel
{
    public FolderElementViewModel(LabURI asset, ResourceTreeElementViewModel? parent = null) : base(asset, parent)
    {
    }

    public override void Init()
    {
        base.Init();

        if (GetMark().HasFlag(FolderMark.IsChunk))
        {
            return;
        }
        
        BuildChildren((Folder)Asset);
    }

    public override bool IsEnabled => !GetMark().HasFlag(FolderMark.IsPackage) || IsPackageEnabled;

    public bool IsPackageEnabled
    {
        get => AssetManager.Get().GetAsset<Package>(Asset.Package).Enabled;
        set
        {
            var package = AssetManager.Get().GetAsset<Package>(Asset.Package);
            if (value != package.Enabled)
            {
                package.Enabled = value;
                package.Serialize(SerializationFlags.SetDirectoryToAssets);
                NotifyOfPropertyChange(nameof(IsEnabled));
            }
        }
    }

    private FolderMark GetMark()
    {
        return ((Folder)Asset).Mark;
    }
    
    protected override void CreateContextMenu()
    {
        var mark = GetMark();

        if (mark.HasFlag(FolderMark.IsChunk))
        {
            RegisterMenuItem(new MenuItemSettings
            {
                Header = "Build chunk",
                Action = async () => await RebuildChunk()
            });
            RegisterMenuItem(new MenuItemSettings
            {
                Header = "Build with neighbouring chunks",
                Action = RebuildChunkAndLinks
            });
            if (GetFirstChild() is LevelChunk { IsGlobalDefaultChunk: false })
            {
                RegisterMenuItem(new MenuItemSettings
                {
                    Header = "Delete",
                    Action = StartDeletingAsset
                });
            }

            RegisterRelocationItems();
            return;
        }
        
        RegisterMenuItem(new MenuItemSettings
        {
            Header = "Create Asset",
            Action = CreateItem
        });

        if (mark.HasFlag(FolderMark.IsPackage))
        {
            RegisterMenuItem(new MenuItemSettings
            {
                Header = "Open Settings",
                Action = OpenPackageSettings
            });
            
            var binding = new Binding
            {
                Mode = BindingMode.TwoWay,
                Source = this,
                UpdateSourceTrigger = UpdateSourceTrigger.PropertyChanged,
                Path = nameof(IsPackageEnabled),
                // NotifyOnSourceUpdated = true,
                // NotifyOnTargetUpdated = true
            };
        
            RegisterMenuItem(new MenuItemSettings
            {
                Header = "Is Enabled",
                IsCheckable = true,
                IsChecked = binding
            });
            // Packages stay in the project's assets folder
            RegisterRelocationItems(canMove: false);
        }
        else
        {
            RegisterMenuItem(new MenuItemSettings
            {
                Header = "Build contained chunks",
                Action = BuildContainedChunks
            });
        }
        
        if (!mark.HasFlag(FolderMark.Locked))
        {
            base.CreateContextMenu();
        }
    }
    
    private async void BuildContainedChunks()
    {
        if (Children == null)
        {
            return;
        }
        
        Log.WriteLine("Started building contained chunks...");
        foreach (var child in Children)
        {
            if (child is not FolderElementViewModel folder)
            {
                continue;
            }

            if (folder.GetMark().HasFlag(FolderMark.IsChunk))
            {
                await folder.RebuildChunk();
            }
        }
        Log.WriteLine("Finished building contained chunks...");
    }

    private void OpenPackageSettings()
    {
        Locator.Current.GetService<ILabManager>()!.OpenEditor(AssetManager.Get().GetAsset<Package>(Asset.Package));
    }

    // What the folder's kind of folder makes (AssetCreationEntries)
    internal void ListAssetsToCreate(CreateAssetViewModel createAssetViewModel)
    {
        foreach (var entry in AssetCreationEntries.For((Folder)Asset))
        {
            createAssetViewModel.RegisterAssetToCreate(entry);
        }
    }

    private async void CreateItem()
    {
        var assetCreatorDialogue = Locator.Current.GetService<CreateAssetViewModel>()!;
        ListAssetsToCreate(assetCreatorDialogue);
        assetCreatorDialogue.AssignFolder(this);
        var dialogue = new CreateAssetView
        {
            DataContext = assetCreatorDialogue
        };
        await dialogue.ShowDialog(UiUtils.GetMainWindow());
    }

    private IAsset GetFirstChild() => AssetManager.Get().GetAsset(((Folder)Asset).Children[0]);
    
    private async void RebuildChunkAndLinks()
    {
        try
        {
            var projectManager = Locator.Current.GetService<ProjectManager>()!;
            projectManager.WorkableProject = false;
            using var buildTask = Task.Factory.StartNew(() =>
            {
                Locator.Current.GetService<ProjectManager>()!.OpenedProject!.PackChunk(GetFirstChild().URI);
            });
            await buildTask;

            var assetManager = AssetManager.Get();
            var links = ((LevelChunk)GetFirstChild()).ChunkResources.FirstOrDefault(uri => assetManager.GetAsset(uri) is ChunkLinks, LabURI.Empty);
            if (links != LabURI.Empty)
            {
                var assetLinks = assetManager.GetAsset(links);
                var linksData = assetLinks.GetData<ChunkLinksData>();
                foreach (var link in linksData.Links)
                {
                    using var linkTask = Task.Factory.StartNew(() =>
                    {
                        Locator.Current.GetService<ProjectManager>()!.OpenedProject!.PackChunk(link.Path);
                    });
                    await linkTask;
                }
            }
            projectManager.WorkableProject = true;
        }
        catch (Exception e)
        {
            Locator.Current.GetService<ProjectManager>()!.WorkableProject = true;
            Log.WriteLine($"Error when building chunk: {e.Message}");
        }
    }

    private async Task RebuildChunk()
    {
        try
        {
            var projectManager = Locator.Current.GetService<ProjectManager>()!;
            projectManager.WorkableProject = false;
            var buildTask = Task.Factory.StartNew(() =>
            {
                Locator.Current.GetService<ProjectManager>()!.OpenedProject!.PackChunk(GetFirstChild().URI);
            });
            await buildTask;
            projectManager.WorkableProject = true;
        }
        catch (Exception e)
        {
            Locator.Current.GetService<ProjectManager>()!.WorkableProject = true;
            Log.WriteLine($"Error when building chunk: {e.Message}");
        }
    }
}