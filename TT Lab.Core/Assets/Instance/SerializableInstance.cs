using System;
using TT_Lab.Assets.Chunks;
using TT_Lab.Assets.Factory;
using TT_Lab.Assets.Overrides;
using TT_Lab.Project;
using Twinsanity.TwinsanityInterchange.Interfaces;

namespace TT_Lab.Assets.Instance;

internal abstract class SerializableInstance : SerializableAsset
{
    public virtual bool IsInScenery => false;
    private protected override String SavePathInPackage => $"{Chunk}/{Type.Name}{LayoutPath}";
    private String LayoutPath => LayoutID == null ? "" : $"/Layout_{LayoutID}";

    internal override bool IsEmbedded => ChunkElements.IsElement(GetType()) && !IsInternal && !string.IsNullOrEmpty(Chunk) && !LevelChunk.IsDefaultChunk(this.HomePackage(), Chunk);

    private protected override String LoadPath => IsEmbedded ? System.IO.Path.GetDirectoryName(ChunkFilePath)! : base.LoadPath;

    internal override String RetailDataLoadPath => IsEmbedded ? ChunkFilePath : base.RetailDataLoadPath;

    internal override String MetadataFile => IsEmbedded ? InProjectFolder(ChunkFilePath) : base.MetadataFile;

    // The file keeping it, relative to the project's folder like its data file would be: its chunk's, of the chunk's name in the chunk's folder.
    // What's added to a read-only chunk is in the override of the chunk its layer has, under the name of the package the chunk is of
    private String ChunkFilePath
    {
        get
        {
            var chunk = OwnerChunk;
            var folder = (chunk?.URI.GetFilePathInPackage() ?? Chunk.Replace('\\', '/')).Replace('/', System.IO.Path.DirectorySeparatorChar);
            var name = chunk?.Name ?? folder[(folder.LastIndexOf(System.IO.Path.DirectorySeparatorChar) + 1)..];
            return Extends == null
                ? System.IO.Path.Combine(InProject(System.IO.Path.Combine(PackageRootOf(Package), folder)), $"{name}.json")
                : System.IO.Path.Combine(InProject(System.IO.Path.Combine(PackageRootOf(Package), Extends.GetPackageName(), folder)), $"{name}{OverrideFile.Extension}");
        }
    }

    protected SerializableInstance(LabURI package, UInt32 id, String name, String chunk, Int32? layId) : base(id, name, package, false, chunk)
    {
        Chunk = chunk;
        LayoutID = layId;
    }

    protected SerializableInstance()
    {
    }

    public override void ResolveChunkResources(ITwinItemFactory factory, ITwinSection section)
    {
        if (LayoutID != null)
        {
            section = section.GetItem<ITwinSection>((UInt32)LayoutID);
            section = section.GetItem<ITwinSection>(Section);
        }
        base.ResolveChunkResources(factory, section);
    }
}