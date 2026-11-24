using TT_Lab.Assets;

namespace TT_Lab.Pc.Tests;

// Every asset type TT Lab has is one a package knows what to do with: a new type without a kind fails here
public sealed class PcKindTests
{
    [Fact]
    public void EveryAssetTypeOfTtLabHasAKind()
    {
        var core = typeof(IAsset).Assembly;
        var missing = TypeKeys.AssetTypes.Where(type => type.Assembly == core && !PcKinds.Knows(type)).Select(TypeKeys.KeyOf).ToList();
        Assert.Empty(missing);
    }

    [Fact]
    public void AssetTypesAreFoundByTheirExactType()
    {
        Assert.Equal(PcKinds.SoundEffect, PcKinds.KindOf(typeof(TT_Lab.Assets.Code.SoundEffectFR)));
        Assert.Equal("French", PcKinds.LanguageOf(typeof(TT_Lab.Assets.Code.SoundEffectFR)));
        Assert.Null(PcKinds.LanguageOf(typeof(TT_Lab.Assets.Code.SoundEffect)));
        Assert.Equal(PcKinds.DefaultParticles, PcKinds.KindOf(typeof(TT_Lab.Assets.Instance.DefaultParticles)));
        Assert.Null(PcKinds.KindOf(typeof(PluginStandIn)));
        Assert.False(PcKinds.Knows(typeof(PluginStandIn)));
    }

    private sealed class PluginStandIn : SerializableAsset
    {
        public override uint Section => 0;

        public override TT_Lab.AssetData.AbstractAssetData GetData() => throw new NotSupportedException();
    }
}
