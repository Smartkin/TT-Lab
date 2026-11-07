using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading.Tasks;
using TT_Lab.Project;
using TT_Lab.Services;
using TT_Lab.Util;
using Twinsanity.TwinsanityInterchange.Enumerations;

namespace TT_Lab.Assets.Factory;

internal static class AssetFactory
{
    /// <param name="unsaved">The asset isn't written, like a layout's instance until its chunk gets saved: a material Blender made, written
    /// when Blender's file gets saved</param>
    /// <param name="place">Where what TT Lab makes for an asset goes (<see cref="AssetPlacement.ForReadOnlyOwner"/>), else the folder's
    /// (<see cref="AssetPlacement.In"/>: what's made in one of the game's chunks while the game's packages are read-only is an addition of the
    /// project's package, nothing else is made in them)</param>
    public static IAsset? CreateAsset(Type type, Folder folder, string name, string variation, ITwinIdGeneratorService idGenerator, Func<IAsset, AssetCreationStatus>? dataCreator = null,
        Enums.Layouts? layout = null, bool unsaved = false, AssetPlacement.Place? place = null)
    {
        Debug.Assert(type.IsAssignableTo(typeof(IAsset)), $"The type {type.Name} must implement IAsset");
        var newAsset = NewAsset(type, folder, name, variation, idGenerator, layout, place);
        // A chunk's resources are made before it's written, and its file is written once with its metadata in it: what's made of a chunk that
        // fails on the way leaves no file, which wouldn't read
        using var chunkFile = type == typeof(LevelChunk) ? Chunks.ChunkWriteBatch.Begin() : null;
        var dataCreationResult = dataCreator?.Invoke(newAsset);
        if (dataCreationResult is AssetCreationStatus.Failed)
        {
            return null;
        }
        
        CheckName(newAsset);
        AssetManager.Get().AddAsset(newAsset);
        var listed = List(folder, newAsset, place != null);

        // What the asset links to is known from the start, deleting what it links to fixes it
        if (type != typeof(Folder) && layout is null && !unsaved)
        {
            newAsset.Serialize(SerializationFlags.SetDirectoryToAssets | SerializationFlags.SaveData | SerializationFlags.FixReferences);
        }
        else if (type != typeof(Folder) && newAsset is SerializableAsset unsavedAsset)
        {
            // A layout's instance is written when the chunk it was made for gets saved. What Blender made shows once it's written
            unsavedAsset.IsUnsaved = true;
            unsavedAsset.IsHiddenUntilSaved = unsaved && layout is null;
        }

        TellAdded(newAsset, listed);
        return newAsset;
    }

    // The asset of its place with its name, ID and layout, its URI made
    private static IAsset NewAsset(Type type, Folder folder, string name, string variation, ITwinIdGeneratorService idGenerator, Enums.Layouts? layout,
        AssetPlacement.Place? place)
    {
        var (package, extends) = place ?? AssetPlacement.In(folder);
        var newAsset = (IAsset)Activator.CreateInstance(type)!;
        newAsset.InvariantName = name;
        newAsset.Alias = name;
        newAsset.Package = package;
        newAsset.Extends = extends;
        newAsset.Variation = variation;
        newAsset.FolderInPackage = package == folder.Package ? FolderInPackageOf(newAsset, folder) : null;
        newAsset.ID = idGenerator.GenerateTwinId();
        if (layout.HasValue)
        {
            newAsset.LayoutID = (int)layout.Value;
        }

        newAsset.RegenerateLinks();
        return newAsset;
    }

    // What's made under the name of the game's package it extends can't take the files of the project's override of the game's asset there
    private static void CheckName(IAsset asset)
    {
        if (AssetPlacement.WhyNotNamed(asset) is { } why)
        {
            throw new ProjectException(why);
        }
    }

    // The folder listing the asset and what was made for it, none for an addition to one of the game's chunks: chunks' rows show their
    // resources, like the game's own instances. What TT Lab makes for one of the game's assets in the project's package goes into the folders
    // of its place there
    private static (Folder Containing, Folder? Created, Folder? CreatedIn)? List(Folder folder, IAsset asset, bool isPlaced)
    {
        // Its chunk's file keeps it, no folder has it
        if (asset is SerializableAsset { IsEmbedded: true })
        {
            return null;
        }

        if (asset.Extends != null)
        {
            if (!isPlaced)
            {
                return null;
            }

            if (asset.Package != folder.Package)
            {
                folder = AssetManager.Get().GetAsset<Package>(asset.Package).GetPackageFolder();
            }
        }

        var (containing, created, createdIn) = GetContainingFolder(folder, asset);
        // A package's file marks its folder, the folder doesn't list it
        if (asset is not Package)
        {
            containing.AddChild(asset);
        }

        return (containing, created, createdIn);
    }

    // The tree shows the new asset, or the first folder made for it. What Blender made shows once it's written (SerializableAsset.ShowInTree)
    private static void TellAdded(IAsset asset, (Folder Containing, Folder? Created, Folder? CreatedIn)? listed)
    {
        if (listed is var (containing, created, createdIn) && (created ?? asset) is not SerializableAsset { IsHiddenUntilSaved: true })
        {
            ProjectFolders.TellAdded(createdIn ?? containing, created ?? asset);
        }
    }

    // An asset made in a folder of its package has its files in it, unless its type decides where they go (chunks, instances, packages,
    // global files) or the folder is where they'd go anyway: the package's own folder or its type's. Every asset went into its type's
    // folder, the tree then found it there
    private static string? FolderInPackageOf(IAsset asset, Folder folder)
    {
        var savePath = asset.GetType().GetProperty("SavePathInPackage", BindingFlags.Instance | BindingFlags.NonPublic);
        if (asset is Folder || savePath?.DeclaringType != typeof(SerializableAsset))
        {
            return null;
        }

        var assetManager = AssetManager.Get();
        var names = new List<string>();
        for (var current = folder; !current.Mark.HasFlag(FolderMark.IsPackage); current = assetManager.GetAsset<Folder>(current.Parent))
        {
            if (current.Parent == LabURI.Empty || !assetManager.DoesAssetExist(current.Parent))
            {
                return null;
            }

            names.Insert(0, current.Alias);
        }

        var path = string.Join('/', names);
        return path.Length == 0 || path == asset.GetType().Name ? null : path;
    }
    
    // A new asset is listed in the folder of the directory its file is written to, the same way the project tree gets built from the
    // disk: chunks get a folder of their own, a layout's instances the folders of their type and layout in their chunk's. Instances
    // used to be listed in the chunk's folder, and the tree following the file system took them out of the project as missing files
    private static (Folder Containing, Folder? Created, Folder? CreatedIn) GetContainingFolder(Folder folder, IAsset asset)
    {
        if (asset is Package package)
        {
            var packageFolder = new Folder(package.Name)
            {
                Parent = folder.URI,
                Package = package.URI,
                Mark = FolderMark.IsPackage | FolderMark.Locked
            };
            AssetManager.Get().AddAsset(packageFolder);
            folder.AddChild(packageFolder);
            return (packageFolder, packageFolder, folder);
        }

        if (asset is LevelChunk)
        {
            var chunkFolder = new Folder(asset.Name)
            {
                Parent = folder.URI,
                Package = folder.Package,
                Mark = FolderMark.Normal | FolderMark.IsChunk
            };
            AssetManager.Get().AddAsset(chunkFolder);
            folder.AddChild(chunkFolder);
            return (chunkFolder, chunkFolder, folder);
        }

        var projectPath = ProjectContext.Current?.ProjectPath;
        if (asset is Folder || asset is not SerializableAsset serializable || projectPath == null)
        {
            return (folder, null, null);
        }

        var relative = Path.GetRelativePath(Path.Combine(projectPath, folder.GetPath().TrimStart('/')), serializable.FullPath);
        if (relative == "." || relative.StartsWith("..") || Path.IsPathRooted(relative))
        {
            return (folder, null, null);
        }

        // The directories are made right away, the tree drops folders whose directory it can't find
        DirectoryCase.Create(serializable.FullPath);
        var assetManager = AssetManager.Get();
        var current = folder;
        Folder? created = null;
        Folder? createdIn = null;
        foreach (var name in relative.Split([Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar], StringSplitOptions.RemoveEmptyEntries))
        {
            var existing = current.Children.Where(assetManager.DoesAssetExist).Select(assetManager.GetAsset).OfType<Folder>().FirstOrDefault(child => child.Alias == name);
            if (existing == null)
            {
                existing = new Folder(name)
                {
                    Parent = current.URI,
                    Package = current.Package,
                    Mark = FolderMark.Normal
                };
                assetManager.AddAsset(existing);
                current.AddChild(existing);
                if (created == null)
                {
                    created = existing;
                    createdIn = current;
                }
            }

            current = existing;
        }

        return (current, created, createdIn);
    }
    
    public static async Task<IAsset?> CreateAsset(Type type, Folder folder, string name, string variation, ITwinIdGeneratorService idGenerator, Func<IAsset, Task<AssetCreationStatus>>? dataCreator = null, Enums.Layouts? layout = null)
    {
        Debug.Assert(type.IsAssignableTo(typeof(IAsset)), $"The type {type.Name} must implement IAsset");
        var newAsset = NewAsset(type, folder, name, variation, idGenerator, layout, null);
        if (dataCreator != null)
        {
            var dataCreationResult = await dataCreator.Invoke(newAsset);
            if (dataCreationResult is AssetCreationStatus.Failed)
            {
                return null;
            }
        }

        CheckName(newAsset);
        AssetManager.Get().AddAsset(newAsset);
        var listed = List(folder, newAsset, false);
        newAsset.Serialize(SerializationFlags.SetDirectoryToAssets | SerializationFlags.SaveData | SerializationFlags.FixReferences);
        TellAdded(newAsset, listed);
        return newAsset;
    }
}