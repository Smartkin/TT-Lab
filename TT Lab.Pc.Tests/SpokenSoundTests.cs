using Newtonsoft.Json.Linq;
using TT_Lab.Assets;
using TT_Lab.Assets.Code;
using TT_Lab.Assets.Instance;
using TT_Lab.Tests.Support;

namespace TT_Lab.Pc.Tests;

// Sound effects spoken in the game's languages: each language's is an entry, whatever the others are, and one link leads to all of them
[Collection(ProjectCollection.Name)]
public sealed class SpokenSoundTests : IDisposable
{
    private const string Link = "SoundEffect/{language}/Hello.wav";

    private static readonly JObject TwoLanguages = new() { ["Languages"] = new JArray("English", "French") };

    private readonly PackagedProject _project = new("beach", "hub");

    public void Dispose() => _project.Dispose();

    private LevelChunk Beach => _project.Levels["beach"];

    private LevelChunk Hub => _project.Levels["hub"];

    private (SoundEffect English, SoundEffect French) AddSpoken(string name = "Hello", uint id = 0x40, byte? sample = null, Package? package = null)
    {
        return (_project.AddSound<SoundEffectEN>(name, id, package, sample), _project.AddSound<SoundEffectFR>(name, id, package, sample));
    }

    // An object playing the sounds in both levels, which have every language's
    private void AddParrot(params SoundEffect[] sounds)
    {
        var parrot = _project.AddObject("PARROT", 0x10, data => data.SoundSlots.AddRange(sounds.Select(sound => sound.URI)));
        _project.Place(Beach, parrot);
        _project.Place(Hub, parrot, "Instance 1");
        foreach (var level in _project.Levels.Values)
        {
            level.ItemVersions.AddRange(_project.Test.AssetManager.GetAssets().OfType<SoundEffect>().Where(sound => sound is SoundEffectEN or SoundEffectFR).Select(sound => sound.URI));
        }
    }

    private static string[] Sounds(PcPackage package) => package.Paths(PcKinds.SoundEffect).ToArray();

    private static string? LinkIn(PcPackage package, string level, int slot = 0) => (string?)package.Json((string)package.Table(level)["Objects"]!["16"]!)["SoundSlots"]![slot];

    // A line recorded once and put over every language
    [Fact]
    public void TheSameRecordingInEveryLanguageIsAnEntryOfEach()
    {
        var (english, _) = AddSpoken(sample: 1);
        AddParrot(english);
        var package = _project.Saved(tables: TwoLanguages);
        Assert.Equal(["SoundEffect/English/Hello.wav", "SoundEffect/French/Hello.wav"], Sounds(package));
        Assert.Equal(package.Bytes("SoundEffect/English/Hello.wav"), package.Bytes("SoundEffect/French/Hello.wav"));
        Assert.Equal(Link, LinkIn(package, "earth/beach"));
        var sound = package.Table("earth/beach")["Sounds"]!["64"]!;
        Assert.Equal(("SoundEffect/English/Hello.wav", "SoundEffect/French/Hello.wav"), ((string?)sound["English"], (string?)sound["French"]));
        Assert.Empty(package.Warnings);
    }

    [Fact]
    public void ASoundOfASpokenOnesSamplesIsAnEntryOfItsOwn()
    {
        var grunt = _project.AddSound<SoundEffect>("Grunt", 0x39, sample: 1);
        var (english, _) = AddSpoken(sample: 1);
        AddParrot(grunt, english);
        var package = _project.Saved(tables: TwoLanguages);
        Assert.Equal(["SoundEffect/English/Hello.wav", "SoundEffect/French/Hello.wav", "SoundEffect/Grunt.wav"], Sounds(package));
        Assert.Equal(("SoundEffect/Grunt.wav", Link), (LinkIn(package, "earth/beach"), LinkIn(package, "earth/beach", 1)));
        Assert.Equal("SoundEffect/Grunt.wav", (string?)package.Table("earth/beach")["Sounds"]!["57"]);
    }

    // The one link leads to every language's, so all of them are that level's
    [Fact]
    public void ALevelsOwnValueOfOneLanguageIsAVersionOfAllOfThem()
    {
        var (english, _) = AddSpoken();
        AddParrot(english);
        _project.SetOwn(Hub, english, "LoopEnd", 112);
        var package = _project.Saved(tables: TwoLanguages);
        Assert.Equal(["SoundEffect/English/Hello.wav", "SoundEffect/English/Hello_earth_hub.wav", "SoundEffect/French/Hello.wav", "SoundEffect/French/Hello_earth_hub.wav"],
            Sounds(package));
        Assert.Equal((Link, "SoundEffect/{language}/Hello_earth_hub.wav"), (LinkIn(package, "earth/beach"), LinkIn(package, "earth/hub")));
        Assert.Equal("SoundEffect/French/Hello_earth_hub.wav", (string?)package.Table("earth/hub")["Sounds"]!["64"]!["French"]);
        Assert.Equal(package.Bytes("SoundEffect/French/Hello.wav"), package.Bytes("SoundEffect/French/Hello_earth_hub.wav"));
        Assert.NotEqual(package.Bytes("SoundEffect/English/Hello.wav"), package.Bytes("SoundEffect/English/Hello_earth_hub.wav"));
    }

    [Fact]
    public void ALanguageASoundIsntSpokenInIsToldAbout()
    {
        var english = _project.AddSound<SoundEffectEN>("Hello", 0x40);
        AddParrot(english);
        var package = _project.Saved(tables: TwoLanguages);
        Assert.Equal(["SoundEffect/English/Hello.wav"], Sounds(package));
        Assert.Equal(Link, LinkIn(package, "earth/beach"));
        Assert.Contains(package.Warnings, warning => warning.Contains(english.URI) && warning.Contains("French"));
    }

    // Two of a language with an ID are two sounds
    [Fact]
    public void ASecondSoundOfALanguageWithTheIdIsAnother()
    {
        var (english, _) = AddSpoken();
        var other = _project.AddSound<SoundEffectEN>("Howdy", 0x40);
        AddParrot(english);
        var package = _project.Saved();
        Assert.Equal(["SoundEffect/English/Hello.wav", "SoundEffect/English/Howdy.wav", "SoundEffect/French/Hello.wav"], Sounds(package));
        var entries = package.Json(PcFormat.IndexEntry)["Entries"]!.Children<JProperty>();
        Assert.Equal("SoundEffect/English/Howdy.wav", entries.Single(entry => entry.Value["Uris"]?[other.URI.ToString()] != null).Name);
    }

    [Fact]
    public void AModsSpokenSoundsAreUnderItsPackagesFolder()
    {
        var mod = new TestMod(_project.Test, "MyMod");
        var (english, _) = AddSpoken("Howdy", 0x8040, package: mod.Package());
        AddParrot(english);
        var package = _project.Saved(tables: TwoLanguages);
        Assert.Equal(["MyMod/SoundEffect/English/Howdy.wav", "MyMod/SoundEffect/French/Howdy.wav"],
            package.Entries.Keys.Where(path => path.EndsWith(".wav", StringComparison.Ordinal)).Order(StringComparer.Ordinal));
        Assert.Equal("MyMod/SoundEffect/{language}/Howdy.wav", LinkIn(package, "earth/beach"));
    }

    [Fact]
    public void OverABaseEveryLanguageKeepsItsPath()
    {
        var (english, french) = AddSpoken();
        AddParrot(english);
        var first = _project.Saved(tables: TwoLanguages);
        foreach (var sound in new[] { english, french })
        {
            _project.SetSamples(sound, 9);
        }

        var package = _project.Saved(first.AsBase(), TwoLanguages);
        Assert.Equal(Sounds(first), Sounds(package));
        Assert.Equal(package.Bytes("SoundEffect/English/Hello.wav"), package.Bytes("SoundEffect/French/Hello.wav"));
        Assert.NotEqual(first.Bytes("SoundEffect/English/Hello.wav"), package.Bytes("SoundEffect/English/Hello.wav"));
        Assert.Equal(first.Entries["GameObject/PARROT.json"], package.Entries["GameObject/PARROT.json"]);
        Assert.Equal(first.Levels["earth/beach"], package.Levels["earth/beach"]);
    }

    // Two of the game's of the same content, one of them changed in a language
    [Fact]
    public void OverABaseOneOfTwoAlikeIsChangedAlone()
    {
        var (english, _) = AddSpoken(sample: 1);
        var (other, _) = AddSpoken("Salut", 0x41, 1);
        AddParrot(english, other);
        var first = _project.Saved(tables: TwoLanguages);
        other.LoopEnd = 140;
        var package = _project.Saved(first.AsBase(), TwoLanguages);
        Assert.Equal(["SoundEffect/English/Salut.wav"],
            package.Entries.Where(entry => entry.Key != PcFormat.IndexEntry && first.Entries.GetValueOrDefault(entry.Key) != entry.Value).Select(entry => entry.Key));
        Assert.Equal(first.Levels["earth/beach"], package.Levels["earth/beach"]);
    }

    // A mod's copy of what's spoken, which it changes too
    [Fact]
    public void OverABaseASoundOfASpokenOnesSamplesIsAnEntryOfItsOwn()
    {
        var (english, _) = AddSpoken(sample: 1);
        AddParrot(english);
        var first = _project.Saved(tables: TwoLanguages);
        var mod = new TestMod(_project.Test, "MyMod");
        var copy = _project.AddSound<SoundEffect>("Copy", 0x39, mod.Package(), 1);
        _project.SetSamples(english, 9);
        var package = _project.Saved(first.AsBase(), TwoLanguages);
        Assert.Equal(first.Bytes("SoundEffect/English/Hello.wav"), package.Bytes("MyMod/SoundEffect/Copy.wav"));
        Assert.NotEqual(first.Bytes("SoundEffect/English/Hello.wav"), package.Bytes("SoundEffect/English/Hello.wav"));
        Assert.NotNull(copy);
    }

    // A folder of a mod's named like a language
    [Fact]
    public void ASpokenSoundIsNamedSoThatEveryLanguageIsFree()
    {
        var mod = new TestMod(_project.Test, "MyMod");
        var (english, _) = AddSpoken("Howdy", 0x8040, package: mod.Package());
        AddParrot(english);
        var other = _project.AddSound<SoundEffect>("Howdy", 0x8041, mod.Package());
        _project.Test.AssetManager.RemoveAsset(other);
        other.FolderInPackage = "SoundEffect/French";
        other.RegenerateUri();
        _project.Test.AssetManager.AddAsset(other);
        var package = _project.Saved(tables: TwoLanguages);
        Assert.Equal(["MyMod/SoundEffect/English/Howdy_earth_beach.wav", "MyMod/SoundEffect/French/Howdy.wav", "MyMod/SoundEffect/French/Howdy_earth_beach.wav"],
            package.Entries.Keys.Where(path => path.EndsWith(".wav", StringComparison.Ordinal)).Order(StringComparer.Ordinal));
        Assert.Equal("MyMod/SoundEffect/{language}/Howdy_earth_beach.wav", LinkIn(package, "earth/beach"));
    }

    // What a mod makes of a level's alone goes under the mods' folder, every language's
    [Fact]
    public void OverABaseALevelsOwnGoesUnderTheModsFolder()
    {
        var (english, _) = AddSpoken();
        AddParrot(english);
        var first = _project.Saved(tables: TwoLanguages);
        _project.SetOwn(Hub, english, "LoopEnd", 112);
        var package = _project.Saved(first.AsBase(), TwoLanguages);
        Assert.Equal(["Mods/SoundEffect/English/Hello_earth_hub.wav", "Mods/SoundEffect/French/Hello_earth_hub.wav"],
            package.Entries.Keys.Except(first.Entries.Keys).Where(path => path.EndsWith(".wav", StringComparison.Ordinal)).Order(StringComparer.Ordinal));
        Assert.Equal("Mods/SoundEffect/{language}/Hello_earth_hub.wav", LinkIn(package, "earth/hub"));
        Assert.Equal(Link, LinkIn(package, "earth/beach"));
        Assert.Equal("Mods/SoundEffect/French/Hello_earth_hub.wav", (string?)package.Table("earth/hub")["Sounds"]!["64"]!["French"]);
    }
}
