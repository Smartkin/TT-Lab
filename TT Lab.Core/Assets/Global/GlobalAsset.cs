using System;

namespace TT_Lab.Assets.Global;

internal abstract class GlobalAsset : SerializableAsset
{
    private protected override string SavePathInPackage => GlobalPath;
    
    public string GlobalPath { get; set; }

    protected GlobalAsset() { }
    
    protected GlobalAsset(UInt32 id, String name, LabURI package, Boolean needVariant, String variant) : base(id,  name, package, needVariant, variant) {}

    // The game's files outside of chunks have no ID of the game's: their URI's hash is the same whenever the game's files are unpacked, a
    // random one never was
    internal override void RegenerateUri()
    {
        base.RegenerateUri();
        ID = HashOf(URI);
    }
}