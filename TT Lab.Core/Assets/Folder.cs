using System;
using System.Collections.Generic;
using System.IO;
using TT_Lab.AssetData;
using TT_Lab.Assets.Factory;
using TT_Lab.Assets.Overrides;
using TT_Lab.Project;
using Twinsanity.TwinsanityInterchange.Interfaces;

namespace TT_Lab.Assets;

[Flags]
internal enum FolderMark
{
    Normal = 0x1,
    InChunk = 0x2,
    Locked = 0x4,
    ChunksOnly = 0x8,
    DefaultOnly = 0x10,
    IsPackage =  0x20,
    IsChunk = 0x40,
    // The disc's files, shown for the twinstudio tools to open
    Disc = 0x80,
    // A package's folder from outside the project's assets folder (a mod's, a composed project's), shown in it: never synced with the
    // project's folders, made in, renamed, moved or deleted
    Mod = 0x100,
}
    
/// <summary>
/// A folder of the project tree, a directory of a package (<c>res://__GLOBAL_FOLDER__/&lt;path&gt;</c>): TT Lab makes them of the
/// project's directories as it opens the project and follows the directories as they change. Folders are never files of their own and
/// have no data
/// </summary>
public class Folder : SerializableAsset
{
    /// <summary>
    /// None, a folder is no item of the game's files
    /// </summary>
    public override UInt32 Section => uint.MaxValue;
    internal FolderMark Mark { get; set; } = FolderMark.Normal;

    /// <summary>
    /// The URIs of the assets and folders in it, kept by TT Lab as they come and go: read it, never change it
    /// </summary>
    public List<LabURI> Children { get; set; } = [];

    /// <summary>
    /// The folder it's in, <see cref="LabURI.Empty"/> for a top folder
    /// </summary>
    public LabURI Parent { get; set; } = LabURI.Empty;

    /// <summary>
    /// The icon of its kind: a package's folder, a chunk's folder or a plain one
    /// </summary>
    public override string IconPath => GetIconPath();

    /// <summary>
    /// A folder for reading one, what TT Lab makes folders with
    /// </summary>
    public Folder()
    {
        SkipExport = true;
    }

    internal Folder(string name)
    {
        InvariantName = name;
        Alias = InvariantName;
    }

    internal void AddChild(LabURI uri)
    {
        Children.Add(uri);
    }

    internal void AddChild(IAsset asset)
    {
        Children.Add(asset.URI);
    }

    /// <summary>
    /// Nothing: folders are the project's directories, never files of their own
    /// </summary>
    public override void Serialize(SerializationFlags serializationFlags = SerializationFlags.None)
    {
    }

    internal override void Delete()
    {
        if (Mark.HasFlag(FolderMark.Mod))
        {
            throw new ReadOnlyPackageException($"{Alias} is a folder of {PackageAccess.Describe(Package)}, which is read-only", Package);
        }

        var projectPath = ProjectContext.Current!.ProjectPath;
        var directory = Path.Combine(projectPath, GetPath().TrimStart('/'));
        WriteGuard.CheckReadOnly(directory);
        AssetManager.Get().RemoveAsset(this);
        if (Directory.Exists(directory))
        {
            Directory.Delete(directory, true);
        }
    }

    /// <summary>
    /// Its path in the project tree, the aliases of its parents and its own each after a '/' (<c>/Notes Mod/Levels/beach</c>)
    /// </summary>
    public string GetPath()
    {
        var result = "";
        if (Parent == LabURI.Empty)
        {
            return $"{result}/{Alias}";
        }
        
        var parentFolder = AssetManager.Get().GetAsset<Folder>(Parent);
        result += parentFolder.GetPath();

        return $"{result}/{Alias}";
    }

    internal const string LevelsFolderName = "levels";

    // Chunks only go in the levels folder at the root of a package and the folders under it, the build writes that tree as the game's
    // Levels folder. The folders from the levels folder down to this one, null when it isn't in one
    internal List<string>? GetPathInLevels()
    {
        var assetManager = AssetManager.Get();
        var path = new List<string>();
        var folder = this;
        while (!folder.Mark.HasFlag(FolderMark.IsPackage))
        {
            if (folder.Mark.HasFlag(FolderMark.IsChunk) || folder.Parent == LabURI.Empty || !assetManager.DoesAssetExist(folder.Parent))
            {
                return null;
            }

            path.Insert(0, folder.Alias);
            folder = assetManager.GetAsset<Folder>(folder.Parent);
        }

        return path.Count > 0 && path[0] == LevelsFolderName ? path : null;
    }

    /// <summary>
    /// The asset of the type and name in the folder or the folders in it (<see cref="FindChild{T}"/>), which there has to be
    /// </summary>
    /// <typeparam name="T">The asset's type or one it derives from</typeparam>
    /// <param name="name">Its name, <see cref="IAsset.Name"/></param>
    /// <exception cref="Exception">The folder has no such asset</exception>
    public T FindAndGetChild<T>(string name) where T : IAsset
    {
        return AssetManager.Get().GetAsset<T>(FindChild<T>(name));
    }

    /// <summary>
    /// The URI of the first asset of the type and name among the folder's children, else in the folders in it, each folder's children in
    /// their order
    /// </summary>
    /// <typeparam name="T">The asset's type or one it derives from</typeparam>
    /// <param name="name">Its name, <see cref="IAsset.Name"/></param>
    /// <returns>The URI, <see cref="LabURI.Empty"/> when there's none</returns>
    public LabURI FindChild<T>(string name) where T : IAsset
    {
        var result = LabURI.Empty;
        var assetManager = AssetManager.Get();
        foreach (var child in Children)
        {
            var asset = assetManager.GetAsset(child);
            if (asset.Name != name || asset is not T)
            {
                continue;
            }
            
            result = child;
            break;
        }

        if (result != LabURI.Empty)
        {
            return result;
        }
        
        foreach (var child in Children)
        {
            if (assetManager.GetAsset(child) is not Folder childFolder)
            {
                continue;
            }

            result = childFolder.FindChild<T>(name);
            if (result != LabURI.Empty)
            {
                break;
            }
        }

        return result;
        
    }

    /// <summary>
    /// The URI of the first asset of the name in the folder or the folders in it, of any type (<see cref="FindChild{T}"/>)
    /// </summary>
    /// <param name="name">Its name, <see cref="IAsset.Name"/></param>
    /// <returns>The URI, <see cref="LabURI.Empty"/> when there's none</returns>
    public LabURI FindChild(string name)
    {
        return FindChild<IAsset>(name);
    }

    internal override void RegenerateUri()
    {
        URI = new LabURI($"res://__GLOBAL_FOLDER__{GetPath()}");
    }

    /// <summary>
    /// Empty data, a new one each time: a folder has none
    /// </summary>
    public override AbstractAssetData GetData()
    {
        return new DummyData(this);
    }

    /// <summary>
    /// Resolves every asset in it into the section, a folder among a chunk's resources being what it holds
    /// </summary>
    public override void ResolveChunkResources(ITwinItemFactory factory, ITwinSection section)
    {
        var assetManager = AssetManager.Get();
        foreach (var item in Children)
        {
            assetManager.GetAsset(item).ResolveChunkResources(factory, section);
        }
    }

    private string GetIconPath()
    {
        if (Mark.HasFlag(FolderMark.IsChunk))
        {
            return "Scene.png";
        }

        if (Mark.HasFlag(FolderMark.IsPackage))
        {
            return "Package.png";
        }

        return "Folder.png";
    }
}