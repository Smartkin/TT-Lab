using TT_Lab.AssetData.Code;
using TT_Lab.AssetData.Global;
using TT_Lab.AssetData.Graphics;
using TT_Lab.Assets;
using TT_Lab.Assets.Code;
using TT_Lab.Assets.Factory;
using TT_Lab.Assets.Global;
using TT_Lab.Assets.Graphics;
using TT_Lab.Assets.Importing;
using TT_Lab.ServiceProviders;
using TT_Lab.Tests.Support;
using Twinsanity.Libraries;
using Twinsanity.TwinsanityInterchange.Interfaces.Items.RM.Code;
using Path = System.IO.Path;

namespace TT_Lab.Tests.Assets;

// TT Lab's importers and exporters: pictures as textures and PSMs' pictures, waves as sound effects, read the way the editors and the Create
// Asset dialogue read them, found by their files' extensions
[Collection(ProjectCollection.Name)]
public sealed class ImportersTests : IDisposable
{
    private readonly TestProject _project = new();

    public ImportersTests()
    {
        _project.BuildProjectTree(Path.Combine(_project.Project.GlobalPackagePS2.Name, "Sounds"));
    }

    public void Dispose() => _project.Dispose();

    private string Picture(string name, int width, int height, Func<int, int, uint>? pixel = null)
    {
        pixel ??= (column, row) => (uint)((column * 16) << 24 | row << 8 | column);
        var path = Path.Combine(_project.Root, name);
        File.WriteAllBytes(path, TextureData.EncodePng(Enumerable.Range(0, width * height).Select(index => pixel(index % width, index / width)).ToArray(), width, height));
        return path;
    }

    // A wave of the channels and rate, with a sampler chunk's loop when one is given
    private string Wave(string name, short channels, uint rate, int samples, (int Start, int End)? loop = null)
    {
        var path = Path.Combine(_project.Root, name);
        var pcm = new byte[samples * channels * 2];
        for (var i = 0; i < samples * channels; i++)
        {
            BitConverter.TryWriteBytes(pcm.AsSpan(i * 2), (short)(Math.Sin(i / 10.0) * 8000));
        }

        using (var writer = new BinaryWriter(File.Create(path)))
        {
            Riff.SaveRiff(writer, pcm, ref channels, ref rate);
            if (loop is { } sampled)
            {
                var (start, end) = sampled;
                writer.Write("smpl"u8);
                writer.Write(60);
                writer.Write(new byte[28]);
                writer.Write(1);
                writer.Write(0);
                writer.Write(new byte[8]);
                writer.Write(start);
                writer.Write(end - 1);
                writer.Write(new byte[8]);
                writer.BaseStream.Position = 4;
                writer.Write((int)writer.BaseStream.Length - 8);
            }
        }

        return path;
    }

    private SoundEffect AddSound(string name) => _project.Add(new SoundEffect(), name);

    private static byte[] DataFileOf(IAsset asset)
    {
        asset.Serialize(SerializationFlags.SaveData);
        return File.ReadAllBytes(asset.FullDataPath);
    }

    [Fact]
    public async Task AnImportedTextureIsWhatTheEditorsReadingMade()
    {
        var file = Picture("picture.png", 16, 8);
        var imported = _project.Add(new Texture(), "Imported");
        var read = _project.Add(new Texture(), "Read");

        await new TextureImporter().CreateAsync(new ImportCreation(imported, file), CancellationToken.None);
        using (var stream = File.OpenRead(file))
        {
            read.SetData(TextureData.FromPng(read, stream));
        }

        Assert.Equal(DataFileOf(read), DataFileOf(imported));
        Assert.Equal((uint)(48 << 24 | 5 << 8 | 3), ((IAsset)imported).GetData<TextureData>().GetPixels()[5 * 16 + 3]);
    }

    [Fact]
    public async Task ReplacingATexturesPictureKeepsTheTexture()
    {
        var texture = _project.Add(new Texture(), "Crate", 0x1234);
        texture.SetData(TextureData.FromPixels(texture, Enumerable.Repeat(0xFF0000FFu, 64).ToArray(), 8, 8));
        texture.Serialize(SerializationFlags.SaveData);
        var (id, uri, path) = (texture.ID, texture.URI, texture.FullDataPath);

        await new TextureImporter().ReplaceAsync(texture, Picture("crate.png", 32, 16, (_, _) => 0xFF00FF00), CancellationToken.None);

        Assert.Equal((id, uri, path), (texture.ID, texture.URI, texture.FullDataPath));
        texture.UnloadData();
        var data = ((IAsset)texture).GetData<TextureData>();
        Assert.Equal((32, 16), (data.Width, data.Height));
        Assert.All(data.GetPixels(), pixel => Assert.Equal(0xFF00FF00u, pixel));
    }

    [Fact]
    public void PicturesOfSizesTheGameDoesntTakeAreRefused()
    {
        var texture = _project.Add(new Texture(), "Texture");

        Assert.StartsWith("Image is not compatible. Provided image dimensions: 512x8", Assert.Throws<ImportException>(() => TextureImporter.Read(texture, Picture("wide.png", 512, 8))).Message);
        Assert.StartsWith("Image is not compatible. Provided image dimensions: 24x8", Assert.Throws<ImportException>(() => TextureImporter.Read(texture, Picture("odd.png", 24, 8))).Message);
        Assert.StartsWith("Image is not compatible. Provided image dimensions: 4x4", Assert.Throws<ImportException>(() => TextureImporter.Read(texture, Picture("small.png", 4, 4))).Message);
        var text = Path.Combine(_project.Root, "not a picture.png");
        File.WriteAllText(text, "Wumpa");
        Assert.StartsWith("Couldn't read the image", Assert.Throws<ImportException>(() => TextureImporter.Read(texture, text)).Message);
    }

    // The Create Asset dialogue's sound effects are the importer's: the data B10's creation made, and the pitch and loop of the wave
    [Fact]
    public void AnImportedSoundIsTheWavesData()
    {
        var file = Wave("waves.wav", 1, 44100, 2900, (100, 1500));
        var created = (SoundEffect?)AssetFactory.CreateAsset(typeof(SoundEffect), _project.GetFolder(_project.Project.GlobalPackagePS2, "Sounds"), "Waves",
            string.Empty, TwinIdGeneratorServiceProvider.GetGenerator<SoundEffect>(), asset => AssetDataFactory.CreateSoundEffectData(asset, file));
        var read = AddSound("Read");
        read.SetData(new SoundEffectData(read, file));

        Assert.NotNull(created);
        Assert.Equal(File.ReadAllBytes(created.FullDataPath), DataFileOf(read));
        Assert.Equal(ITwinSound.PitchOf(44100), created.Pitch);
        // The loop in whole blocks of the ADPCM
        Assert.Equal((112, 1512), (created.LoopStart, created.LoopEnd));

        var plain = AddSound("Plain");
        SoundEffectImporter.Create(plain, Wave("plain.wav", 2, 22050, 300));
        Assert.Equal((-1, -1), (plain.LoopStart, plain.LoopEnd));
        Assert.True(((IAsset)plain).GetData<SoundEffectData>().IsStereo());
    }

    [Fact]
    public void WavesTheGameCantPlayAreRefusedAsBefore()
    {
        var sound = AddSound("Refused");

        Assert.Equal("Buddy, what kind of audio are you trying to use here? Either mono or stereo.",
            Assert.Throws<ImportException>(() => SoundEffectImporter.Read(sound, Wave("surround.wav", 4, 22050, 10))).Message);
        Assert.Equal("Stereo sounds can not be over 22050 Hz.", Assert.Throws<ImportException>(() => SoundEffectImporter.Read(sound, Wave("loud.wav", 2, 44100, 10))).Message);
        Assert.Equal("Sounds over 48000 Hz are not supported.", Assert.Throws<ImportException>(() => SoundEffectImporter.Read(sound, Wave("fast.wav", 1, 96000, 10))).Message);
        Assert.Equal(AssetCreationStatus.Failed, AssetDataFactory.CreateSoundEffectData(sound, Path.Combine(_project.Root, "surround.wav")));
        var text = Path.Combine(_project.Root, "not a wave.wav");
        File.WriteAllText(text, "RIFF but not really");
        Assert.StartsWith("Couldn't read the wave", Assert.Throws<ImportException>(() => SoundEffectImporter.Read(sound, text)).Message);
        Assert.False(sound.IsLoaded);
    }

    // The sound editor's Replace: the wave's own loop, else all of the new wave for a sound that looped, saved
    [Fact]
    public async Task ReplacingASoundTakesTheWavesPitchAndLoop()
    {
        var sound = AddSound("Looping");
        SoundEffectImporter.Create(sound, Wave("first.wav", 1, 22050, 1000, (0, 980)));
        sound.Serialize(SerializationFlags.SaveData);

        await new SoundEffectImporter().ReplaceAsync(sound, Wave("second.wav", 1, 32000, 500), CancellationToken.None);

        Assert.Equal((0, 476), (sound.LoopStart, sound.LoopEnd));
        Assert.Equal(ITwinSound.PitchOf(32000), sound.Pitch);
        sound.UnloadData();
        Assert.Equal(32000u, ((IAsset)sound).GetData<SoundEffectData>().GetFrequency());

        var once = AddSound("Once");
        SoundEffectImporter.Create(once, Wave("once.wav", 1, 22050, 300));
        SoundEffectImporter.Replace(once, Wave("again.wav", 1, 22050, 300));
        Assert.Equal((-1, -1), (once.LoopStart, once.LoopEnd));
        SoundEffectImporter.Replace(once, Wave("looped.wav", 1, 22050, 300, (30, 200)));
        Assert.Equal((28, 196), (once.LoopStart, once.LoopEnd));
    }

    // Small stand-ins for the game's tiles of 128x256: a picture of 8 of them
    private PSM AddPsm(string name, int width, int height, int parts)
    {
        var ptcs = new List<LabURI>();
        for (var i = 0; i < parts; i++)
        {
            var part = i;
            var texture = _project.Add(new Texture(), $"{name} texture {i}");
            texture.SetData(TextureData.FromPixels(texture, Enumerable.Range(0, width * height).Select(pixel => 0xFF000000 | (uint)(part << 16) | (uint)pixel).ToArray(), width, height));
            var ptc = _project.Add(new PTC { GlobalPath = "Language/Loading" }, $"{name} part {i}");
            ptc.SetData(new PTCData(ptc) { TextureID = texture.URI });
            ptcs.Add(ptc.URI);
        }

        var psm = _project.Add(new PSM { GlobalPath = "Language/Loading" }, name);
        psm.SetData(new PSMData(psm) { PTCs = ptcs });
        return psm;
    }

    private uint[] TexturePixels(PSM psm, int part) => _project.AssetManager.GetAssetData<TextureData>(_project.AssetManager.GetAssetData<PTCData>(((IAsset)psm).GetData<PSMData>().PTCs[part]).TextureID).GetPixels();

    [Fact]
    public async Task APsmsPictureGoesOutAndBackTheSame()
    {
        var psm = AddPsm("Loading1", 4, 8, 8);
        var before = Enumerable.Range(0, 8).Select(part => TexturePixels(psm, part)).ToList();
        var exporter = Assert.Single(AssetExporters.For(psm));
        var file = Path.Combine(_project.Root, $"Loading1{exporter.Extension}");

        await exporter.ExportAsync(psm, file, CancellationToken.None);
        await new PsmImporter().ReplaceAsync(psm, file, CancellationToken.None);

        var exported = TextureData.DecodePng(new MemoryStream(File.ReadAllBytes(file)));
        Assert.Equal((16, 16), (exported.Width, exported.Height));
        Assert.Equal(before, Enumerable.Range(0, 8).Select(part => TexturePixels(psm, part)));

        // Another picture, of another size, is resized to it
        await new PsmImporter().ReplaceAsync(psm, Picture("other.png", 32, 8, (_, _) => 0xFF336699), CancellationToken.None);
        Assert.All(Enumerable.Range(0, 8), part => Assert.All(TexturePixels(psm, part), pixel => Assert.Equal(0xFF336699u, pixel)));
        await exporter.ExportAsync(psm, file, CancellationToken.None);
        Assert.All(TextureData.DecodePng(new MemoryStream(File.ReadAllBytes(file))).Pixels, pixel => Assert.Equal(0xFF336699u, pixel));
    }

    [Fact]
    public async Task TheIconsArentReplacedAsOnePicture()
    {
        var icons = AddPsm("Icons", 8, 8, 3);

        var refused = await Assert.ThrowsAsync<ImportException>(() => new PsmImporter().ReplaceAsync(icons, Picture("icons.png", 32, 16), CancellationToken.None));

        Assert.Equal("The PSM's parts are pictures of their own, they're replaced one at a time", refused.Message);
        Assert.Equal(0xFF000000u, TexturePixels(icons, 0)[0]);
    }

    [Fact]
    public void ImportersAreFoundByTheirFilesExtensions()
    {
        Assert.Equal([TextureImporter.ImporterId], AssetImporters.For("crate.PNG", typeof(Texture)).Select(importer => importer.Id));
        Assert.Equal([TextureImporter.ImporterId], AssetImporters.For("crate.jpeg", typeof(Texture)).Select(importer => importer.Id));
        Assert.Equal([PsmImporter.ImporterId], AssetImporters.For("loading.bmp", typeof(PSM)).Select(importer => importer.Id));
        // A language's sound effects are sound effects
        Assert.Equal([SoundEffectImporter.ImporterId], AssetImporters.For("crash.wav", typeof(SoundEffectIT)).Select(importer => importer.Id));
        Assert.Empty(AssetImporters.For("crash.wav", typeof(Texture)));
        Assert.Empty(AssetImporters.For("crate.tga", typeof(Texture)));
        Assert.Equal([TextureImporter.ImporterId, PsmImporter.ImporterId], AssetImporters.For("picture.png").Select(importer => importer.Id));
        Assert.True(AssetImporters.Find(SoundEffectImporter.ImporterId) is { CanCreate: true, CanReplace: true });
        Assert.True(AssetImporters.Find(PsmImporter.ImporterId) is { CanCreate: false, CanReplace: true });
        Assert.Equal(["tt-lab.export.texture"], AssetExporters.For(new Texture()).Select(exporter => exporter.Id));
        Assert.Empty(AssetExporters.For(new SoundEffect()));
    }
}
