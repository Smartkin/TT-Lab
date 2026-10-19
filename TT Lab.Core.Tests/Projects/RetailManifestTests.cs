using TT_Lab.Project;
using TT_Lab.Tests.Support;

namespace TT_Lab.Tests.Projects;

// Unpacking writes a manifest of every file of each of the game's packages, their lengths and SHA-256: unpacking the disc again gives the
// same files, so the manifest tells whether a package is still what the disc gives
[Collection(ProjectCollection.Name)]
public sealed class RetailManifestTests : IDisposable
{
    private readonly TestProject _project = new();

    public RetailManifestTests()
    {
        _project.Project.Serialize();
        Write(RetailPackages.Ps2, "GameObject/CRATE.json", "{\"URI\":\"res://PS2/GameObject/CRATE\"}");
        Write(RetailPackages.Ps2, "GameObject/CRATE.data", "{}");
        Write(RetailPackages.Ps2, "levels/earth/hub/beach/beach.json", "{\"URI\":\"res://PS2/levels/earth/hub/beach/beach\"}");
        Write(RetailPackages.GlobalPs2, "Startup/Default.json", "{}");
    }

    public void Dispose() => _project.Dispose();

    private string FileOf(string package, string path) => Path.Combine(_project.AssetsPath, package, path.Replace('/', Path.DirectorySeparatorChar));

    private void Write(string package, string path, string text)
    {
        var file = FileOf(package, path);
        Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        File.WriteAllText(file, text);
    }

    private Task<RetailManifest.Differences> Verify(string package = RetailPackages.Ps2) => RetailManifest.VerifyAsync(_project.Project, package);

    [Fact]
    public async Task EveryFileIsListedAsItWasWritten()
    {
        RetailManifest.Write(_project.Project, RetailPackages.Names);

        var listed = RetailManifest.Read(RetailManifest.PathOf(_project.Project, RetailPackages.Ps2))!;
        Assert.Equal(["GameObject/CRATE.data", "GameObject/CRATE.json", "PS2.json", "levels/earth/hub/beach/beach.json"], listed.Keys.Order(StringComparer.Ordinal));
        Assert.Equal(new RetailManifest.Entry(2, "44136fa355b3678a1146ad16f7e8649e94fb4fc21fe77e8310c060f61caaff8a"), listed["GameObject/CRATE.data"]);
        Assert.All(RetailPackages.Names, package => Assert.True(File.Exists(RetailManifest.PathOf(_project.Project, package))));
        Assert.True((await Verify()).IsUnchanged);
        Assert.True((await Verify(RetailPackages.GlobalPs2)).IsUnchanged);
    }

    [Fact]
    public async Task AChangedByteIsFound()
    {
        RetailManifest.Write(_project.Project, [RetailPackages.Ps2]);
        Write(RetailPackages.Ps2, "GameObject/CRATE.data", "[]");
        Write(RetailPackages.Ps2, "levels/earth/hub/beach/beach.json", "{}");

        var differences = await Verify();

        Assert.False(differences.IsUnchanged);
        Assert.Equal(["GameObject/CRATE.data", "levels/earth/hub/beach/beach.json"], differences.Changed);
        Assert.Empty(differences.Extra);
        Assert.Empty(differences.Missing);
    }

    [Fact]
    public async Task AnExtraFileIsFound()
    {
        RetailManifest.Write(_project.Project, [RetailPackages.Ps2]);
        Write(RetailPackages.Ps2, "GameObject/WUMPA.json", "{}");

        var differences = await Verify();

        Assert.Equal(["GameObject/WUMPA.json"], differences.Extra);
        Assert.Empty(differences.Changed);
        Assert.Empty(differences.Missing);
    }

    [Fact]
    public async Task AMissingFileIsFound()
    {
        RetailManifest.Write(_project.Project, [RetailPackages.Ps2]);
        File.Delete(FileOf(RetailPackages.Ps2, "GameObject/CRATE.json"));

        var differences = await Verify();

        Assert.Equal(["GameObject/CRATE.json"], differences.Missing);
        Assert.Empty(differences.Changed);
        Assert.Empty(differences.Extra);
    }

    // A package unpacked before there were manifests can't tell
    [Fact]
    public async Task WithoutAManifestNothingIsTold()
    {
        var differences = await Verify();

        Assert.False(differences.HasManifest);
        Assert.False(differences.IsUnchanged);
        Assert.Null(RetailManifest.Read(RetailManifest.PathOf(_project.Project, RetailPackages.Ps2)));
    }

    // One that doesn't read can't tell either
    [Fact]
    public async Task ABrokenManifestTellsNothing()
    {
        File.WriteAllText(RetailManifest.PathOf(_project.Project, RetailPackages.Ps2), "not a manifest");

        Assert.False((await Verify()).HasManifest);
    }

    // The same files give the same manifest, byte for byte
    [Fact]
    public void TheSameFilesGiveTheSameManifest()
    {
        var manifest = RetailManifest.PathOf(_project.Project, RetailPackages.Ps2);
        RetailManifest.Write(_project.Project, [RetailPackages.Ps2]);
        var first = File.ReadAllBytes(manifest);

        RetailManifest.Write(_project.Project, [RetailPackages.Ps2]);

        Assert.Equal(first, File.ReadAllBytes(manifest));
        Assert.False(File.Exists(manifest + ".tmp"));
    }
}
