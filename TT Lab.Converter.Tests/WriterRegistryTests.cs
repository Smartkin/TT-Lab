using TT_Lab.Assets;
using TT_Lab.Converter.Converting;

namespace TT_Lab.Converter.Tests;

// Every asset type TT Lab has is one the converter knows what to do with: a new type without a writer fails here
public sealed class WriterRegistryTests
{
    [Fact]
    public void EveryAssetTypeOfTtLabHasAWriter()
    {
        var core = typeof(IAsset).Assembly;
        var missing = TypeKeys.AssetTypes.Where(type => type.Assembly == core && !AssetWriters.Knows(type)).Select(TypeKeys.KeyOf).ToList();
        Assert.Empty(missing);
    }

    [Fact]
    public void AssetTypesAreFoundByTheirExactType()
    {
        Assert.NotNull(AssetWriters.For(new TT_Lab.Assets.Code.SoundEffectFR()));
        Assert.NotNull(AssetWriters.For(new TT_Lab.Assets.Instance.DefaultParticles()));
        Assert.Null(AssetWriters.For(new PluginStandIn()));
    }

    private sealed class PluginStandIn : SerializableAsset
    {
        public override uint Section => 0;

        public override TT_Lab.AssetData.AbstractAssetData GetData() => throw new NotSupportedException();
    }
}
