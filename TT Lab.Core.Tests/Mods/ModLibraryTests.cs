using TT_Lab.Mods;
using TT_Lab.Mods.Install;

namespace TT_Lab.Tests.Mods;

// A library folder's mods: every .ttmod in it read for its manifest, the files that aren't mods kept with why, copies of a mod's version
// refused, and only what changed read again
public sealed class ModLibraryTests : IDisposable
{
    private readonly string _folder = Path.Combine(Path.GetTempPath(), "TT Lab Tests", Guid.NewGuid().ToString("N"));

    public ModLibraryTests()
    {
        Directory.CreateDirectory(_folder);
    }

    public void Dispose()
    {
        Directory.Delete(_folder, true);
    }

    private string Write(string name, ModManifest manifest)
    {
        var path = Path.Combine(_folder, name);
        using var package = TestMods.Package(manifest);
        File.WriteAllBytes(path, package.ToArray());
        return path;
    }

    private static ModManifest Version(string version) => TestMods.Changed(json => json["Version"] = version);

    [Fact]
    public void ALibraryReadsTheModsOfItsFolder()
    {
        Write("beach-1.2.0.ttmod", TestMods.Manifest());
        Write("beach-1.3.0.TTMOD", Version("1.3.0"));
        Write("a copy.ttmod", Version("1.3.0"));
        File.WriteAllText(Path.Combine(_folder, "broken.ttmod"), "not a zip");
        Write("beach.zip", Version("1.4.0"));

        var library = ModLibrary.Read(_folder);

        Assert.Equal(["a copy.ttmod", "beach-1.2.0.ttmod", "beach-1.3.0.TTMOD", "broken.ttmod"], library.Mods.Select(mod => mod.FileName));
        Assert.Equal([TestMods.Id], library.Ids);
        Assert.Equal(["1.3.0", "1.2.0"], library.VersionsOf(TestMods.Id).Select(mod => mod.Version.ToString()));
        // The first by name is the version's mod, the other a copy
        Assert.Equal("a copy.ttmod", library.Newest(TestMods.Id)!.FileName);
        var copy = library.Mods.Single(mod => mod.FileName == "beach-1.3.0.TTMOD");
        Assert.False(copy.IsValid);
        Assert.Contains("is Beach Remix 1.3.0 like a copy.ttmod, which is the one used", copy.Problem);
        var broken = library.Mods.Single(mod => mod.FileName == "broken.ttmod");
        Assert.False(broken.IsValid);
        Assert.Null(broken.Manifest);
        Assert.Contains("isn't a mod package TT Lab reads", broken.Problem);
        Assert.Same(library.Find(TestMods.Id, SemVer.Parse("1.2.0")), library.Mods.Single(mod => mod.FileName == "beach-1.2.0.ttmod"));
        Assert.Empty(ModLibrary.Read(Path.Combine(_folder, "missing")).Mods);
    }

    [Fact]
    public void ReadingAgainOnlyReadsWhatChanged()
    {
        Write("beach.ttmod", TestMods.Manifest());
        var changing = Write("changing.ttmod", Version("2.0.0"));
        var first = ModLibrary.Read(_folder);

        File.WriteAllText(changing, "not a zip any more");
        File.SetLastWriteTimeUtc(changing, DateTime.UtcNow.AddMinutes(1));
        var second = ModLibrary.Read(_folder, first);

        Assert.Same(first.Mods.Single(mod => mod.FileName == "beach.ttmod"), second.Mods.Single(mod => mod.FileName == "beach.ttmod"));
        Assert.False(second.Mods.Single(mod => mod.FileName == "changing.ttmod").IsValid);
        Assert.Equal(["1.2.0"], second.VersionsOf(TestMods.Id).Select(mod => mod.Version.ToString()));
        // A reading of another folder takes nothing of it
        Assert.NotSame(first.Mods[0], ModLibrary.Read(_folder, ModLibrary.Empty).Mods[0]);
    }

    // Add mods... numbers a second file of a name: the file refused as a copy is the version's once the file it copied is gone, without being
    // read again, and a copy again once that's back
    [Fact]
    public void ACopyIsUsedOnceTheFileItCopiedIsGone()
    {
        Write("beach.ttmod", TestMods.Manifest());
        var used = Write("beach (2).ttmod", TestMods.Manifest());
        var first = ModLibrary.Read(_folder);
        var copy = first.Mods.Single(mod => mod.FileName == "beach.ttmod");
        Assert.False(copy.IsValid);
        Assert.Equal("beach (2).ttmod", first.Newest(TestMods.Id)!.FileName);

        File.Delete(used);
        var second = ModLibrary.Read(_folder, first);

        var left = Assert.Single(second.VersionsOf(TestMods.Id));
        Assert.Equal("beach.ttmod", left.FileName);
        Assert.True(left.IsValid);
        Assert.Same(copy.Manifest, left.Manifest);

        Write("beach (2).ttmod", TestMods.Manifest());
        var third = ModLibrary.Read(_folder, second);

        Assert.Equal("beach (2).ttmod", Assert.Single(third.VersionsOf(TestMods.Id)).FileName);
        Assert.Same(left.Manifest, third.Mods.Single(mod => mod.FileName == "beach.ttmod").Manifest);
        Assert.Contains("like beach (2).ttmod, which is the one used", third.Mods.Single(mod => mod.FileName == "beach.ttmod").Problem);
    }
}
