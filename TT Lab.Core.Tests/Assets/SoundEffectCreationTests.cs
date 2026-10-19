using TT_Lab.AssetData.Code;
using TT_Lab.Assets;
using TT_Lab.Assets.Code;
using TT_Lab.Assets.Factory;
using TT_Lab.ServiceProviders;
using TT_Lab.Tests.Support;
using Twinsanity.Libraries;
using Path = System.IO.Path;

namespace TT_Lab.Tests.Assets;

// The core makes a sound effect of the wave file it's given: TT Lab's Create Asset asks which one, a program without a UI names it
[Collection(ProjectCollection.Name)]
public sealed class SoundEffectCreationTests : IDisposable
{
    private readonly TestProject _project = new();
    private readonly Package _package;

    public SoundEffectCreationTests()
    {
        _package = _project.Project.GlobalPackagePS2;
        _project.BuildProjectTree(Path.Combine(_package.Name, "Sounds"));
    }

    public void Dispose() => _project.Dispose();

    private string WriteWave(short channels, uint rate, int samples)
    {
        var path = Path.Combine(_project.Root, $"wave_{channels}_{rate}.wav");
        var pcm = new byte[samples * channels * 2];
        for (var i = 0; i < samples * channels; i++)
        {
            BitConverter.TryWriteBytes(pcm.AsSpan(i * 2), (short)(Math.Sin(i / 10.0) * 8000));
        }

        using var writer = new BinaryWriter(File.Create(path));
        Riff.SaveRiff(writer, pcm, ref channels, ref rate);
        return path;
    }

    private SoundEffect? Create(string name, string wavePath)
    {
        return (SoundEffect?)AssetFactory.CreateAsset(typeof(SoundEffect), _project.GetFolder(_package, "Sounds"), name, string.Empty,
            TwinIdGeneratorServiceProvider.GetGenerator<SoundEffect>(), asset => AssetDataFactory.CreateSoundEffectData(asset, wavePath));
    }

    [Fact]
    public void ASoundIsMadeOfTheWaveFileItIsGiven()
    {
        var sound = Create("Waves", WriteWave(1, 22050, 2900));

        Assert.NotNull(sound);
        Assert.True(File.Exists(sound.FullDataPath));
        var data = ((IAsset)sound).GetData<SoundEffectData>();
        Assert.Equal(22050u, data.GetFrequency());
        Assert.False(data.IsStereo());
        Assert.Equal(2900 * 2, data.GetPcm().Length);
    }

    [Fact]
    public void AStereoWaveOverHalfTheRateMakesNoSound()
    {
        Assert.Null(Create("Loud", WriteWave(2, 44100, 100)));
    }
}
