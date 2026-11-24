using System.Text;
using Newtonsoft.Json.Linq;
using TT_Lab.AssetData.Global;
using TT_Lab.Assets;
using TT_Lab.Assets.Code;
using TT_Lab.Assets.Global;
using TT_Lab.Assets.Instance;
using TT_Lab.Project;
using TT_Lab.Tests.Support;
using Twinsanity.Libraries;

namespace TT_Lab.Pc.Tests;

// The disc's own files at their paths on it: texts, the front end's sounds
[Collection(ProjectCollection.Name)]
public sealed class DiscFileTests : IDisposable
{
    private readonly PackagedProject _project = new("beach", "hub");

    public void Dispose() => _project.Dispose();

    private TextFile AddText(string name, string text, string folder = "Language/Code", string variation = "", Package? package = null)
    {
        var file = _project.Test.Add(new TextFile { GlobalPath = folder, Variation = variation }, name, 0, package ?? _project.Global);
        file.SetData(new TextFileData(file, text));
        return file;
    }

    // The bytes a build writes: a character is one, whatever another program saved the file as
    [Fact]
    public void ATextIsABytePerCharacter()
    {
        var file = AddText("French", "D\u00e9but~");
        _project.Save();
        using (RetailWrites.AllowAll())
        {
            File.WriteAllText(file.FullDataPath, "D\u00e9j\u00e0~", new UTF8Encoding(true));
        }

        Assert.Equal("D\u00e9j\u00e0~", Encoding.Latin1.GetString(_project.Make().Bytes("Language/Code/French.txt")));
    }

    // Files are found by their names, which two can't share
    [Theory]
    [InlineData("English", "other")]
    [InlineData("english", "")]
    public void ASecondFileOfANameIsAProblem(string name, string variation)
    {
        AddText("English", "the first");
        AddText(name, "the second", variation: variation);
        _project.Save();
        var package = _project.Make();
        Assert.Single(package.Problems, problem => problem.Contains("Language/Code/"));
        Assert.Single(package.Entries.Keys, path => path.Equals("Language/Code/English.txt", StringComparison.OrdinalIgnoreCase));
    }

    // What the startup plays is the startup's, whatever a level has of its own and whether or not the default chunk has it
    [Theory]
    [InlineData(false, false, 196)]
    [InlineData(true, false, 196)]
    [InlineData(true, true, 112)]
    public void TheFrontEndsSoundsAreTheStartups(bool isInTheDefaultChunk, bool isDefaults, int loopEnd)
    {
        var sound = _project.AddSound<SoundEffect>("Click", 0x30);
        _project.Place(_project.Levels["hub"], _project.AddObject("CRAB", 0x10, data => data.SoundSlots.Add(sound.URI)));
        if (isInTheDefaultChunk)
        {
            _project.Default.ChunkResources.Add(sound.URI);
        }

        _project.SetOwn(isDefaults ? _project.Default : _project.Levels["hub"], sound, "LoopEnd", 112);
        var library = _project.Test.Add(new UiSoundLibrary { GlobalPath = "Startup" }, "Frontend", 0, _project.Global);
        var data = new UiSoundLibraryData(library);
        foreach (var property in typeof(UiSoundLibraryData).GetProperties().Where(property => property.PropertyType == typeof(List<LabURI>)))
        {
            property.SetValue(data, new List<LabURI> { sound.URI });
        }

        library.SetData(data);
        var package = _project.Saved();
        var link = package.Json("Startup/Frontend.json").Descendants().OfType<JValue>().Select(value => value.Value as string).First(value => value?.EndsWith(".wav", StringComparison.Ordinal) == true);
        Assert.Equal(loopEnd, LoopEndOf(package, link!));
        // The hub has its own where the startup hasn't got the sound
        Assert.Equal(isInTheDefaultChunk ? loopEnd : 112, LoopEndOf(package, (string)package.Table("earth/hub")["Sounds"]!["48"]!));
    }

    private static int LoopEndOf(PcPackage package, string path)
    {
        using var reader = new BinaryReader(new MemoryStream(package.Bytes(path)));
        byte[] samples = [];
        short channels = 0;
        uint rate = 0;
        Riff.LoadRiff(reader, ref samples, ref channels, ref rate, out _, out var loop);
        return loop;
    }
}
