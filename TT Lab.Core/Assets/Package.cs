using Newtonsoft.Json;
using System;
using System.Collections.Generic;
using System.IO;
using TT_Lab.AssetData;
using TT_Lab.Assets.Overrides;
using TT_Lab.Attributes;
using TT_Lab.Project;

namespace TT_Lab.Assets;

/// <summary>
/// A package, <c>res://&lt;name&gt;</c>: a folder of the project's assets and what they're of. The game's (<c>Global PS2</c>, <c>PS2</c>,
/// <c>Global XBOX</c>, <c>XBOX</c>) are unpacked from the discs and read-only, the project's own (named after the project) keeps its
/// overrides of them and what it adds to their chunks, the user's packages hold what they make, and a mod's are read-only like the game's.
/// A package's first dependency is the version of the game it's of (<see cref="Project.IProject.VersionOf"/>). Plugins read packages,
/// TT Lab makes and changes them
/// </summary>
public class Package : SerializableAsset
{
    internal override string SavePath => Name;
    private protected override string SavePathInPackage => string.Empty;
    // A package's file is in its own folder, its URI names no package above it: the project's own packages' in its assets folder, a mod's in
    // its mod's folder (IProject.PackageRoot)
    private protected override string LoadPath => PackageRootOf(new LabURI($"res://{Name}"));

    /// <summary>
    /// Whether the package is built and its assets are offered; a version of the game whose disc the project wasn't made with has its
    /// packages off
    /// </summary>
    [JsonProperty(Required = Required.Always)]
    [Editable]
    public Boolean Enabled { get; set; }

    /// <summary>
    /// The packages whose assets the package's can link to (<see cref="AssetManager.IsOwnOrDependency"/>), the first one the version's
    /// package it was made on. The game's global packages depend on nothing
    /// </summary>
    [JsonProperty(Required = Required.Always, ObjectCreationHandling = ObjectCreationHandling.Replace)]
    [Editable(MaxLinkGraphDepth = 2)]
    public List<LabURI> Dependencies { get; private set; } = [];
    
    [JsonProperty(Required = Required.Always)]
    internal String Variant { get; set; } = "";

    /// <summary>
    /// The package's icon
    /// </summary>
    public override string IconPath => "Package.png";

    /// <summary>
    /// A package for reading one, what TT Lab makes packages with
    /// </summary>
    public Package() : base()
    {
        Enabled = true;
        SkipExport = false;
    }

    internal Package(String name, String? variant = null) : base(0, name, (LabURI)$"res://{name}", !string.IsNullOrEmpty(variant), variant ?? string.Empty)
    {
        Enabled = true;
        SkipExport = false;
    }

    /// <summary>
    /// The package's top folder in the project tree, where its assets' folders are
    /// </summary>
    public Folder GetPackageFolder()
    {
        return AssetManager.Get().GetAsset<Folder>(new LabURI(GetFolderUri()));
    }

    internal string GetFolderUri()
    {
        return $"res://__GLOBAL_FOLDER__/assets/{Name}";
    }

    internal void AddDependency(LabURI uri)
    {
        Dependencies.Add(uri);
    }

    internal void RemoveDependency(LabURI uri)
    {
        Dependencies.Remove(uri);
    }

    /// <summary>
    /// Writes the package's file in its folder (a package is its metadata, it has no data file); a game's package writes the project's
    /// override of it
    /// </summary>
    public override void Serialize(SerializationFlags serializationFlags = SerializationFlags.None)
    {
        // A game's package keeps whether it's enabled in the project's override of it while it's read-only
        if (OverrideWriter.Takes(this))
        {
            OverrideWriter.Save(this, serializationFlags);
            return;
        }

        var path = Path.Combine(ProjectContext.Current!.ProjectPath, LoadPath);
        WriteGuard.CheckReadOnly(path);
        Directory.CreateDirectory(path);
        var file = Path.Combine(path, $"{Name}.json");
        using var legacyWrite = LegacyWrites.Watch(this, file);
        
        var json = JsonConvert.SerializeObject(this, Formatting.Indented);
        using (FileStream fs = new(file, FileMode.Create, FileAccess.Write))
        using (BinaryWriter writer = new(fs))
        {
            writer.Write(json.ToCharArray());
            writer.Flush();
        }

        Project.Links.LinkIndex.Saved(this);
    }

    /// <summary>
    /// Empty data, a new one each time: a package keeps everything in its own file
    /// </summary>
    public override AbstractAssetData GetData()
    {
        return new DummyData(this);
    }

    // The game has no ID of a package: its URI's hash is the same whenever the game's files are unpacked, a random one never was
    internal override void RegenerateUri()
    {
        URI = new LabURI($"res://{Name}");
        ID = HashOf(URI);
    }

    internal override void Import()
    {
    }

    /// <summary>
    /// None, a package is no item of the game's files
    /// </summary>
    public override uint Section { get; }
}