using Newtonsoft.Json;
using System;
using System.Collections.Generic;
using System.IO;
using TT_Lab.AssetData;
using TT_Lab.Assets.Overrides;
using TT_Lab.Attributes;
using TT_Lab.Project;

namespace TT_Lab.Assets;

public class Package : SerializableAsset
{
    internal override string SavePath => Name;
    private protected override string SavePathInPackage => string.Empty;
    // A package's file is in its own folder, its URI names no package above it: the project's own packages' in its assets folder, a mod's in
    // its mod's folder (IProject.PackageRoot)
    private protected override string LoadPath => PackageRootOf(new LabURI($"res://{Name}"));

    [JsonProperty(Required = Required.Always)]
    [Editable]
    public Boolean Enabled { get; set; }
    
    [JsonProperty(Required = Required.Always, ObjectCreationHandling = ObjectCreationHandling.Replace)]
    [Editable(MaxLinkGraphDepth = 2)]
    public List<LabURI> Dependencies { get; private set; } = [];
    
    [JsonProperty(Required = Required.Always)]
    internal String Variant { get; set; } = "";

    public override string IconPath => "Package.png";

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

    public override uint Section { get; }
}