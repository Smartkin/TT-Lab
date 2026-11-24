using TT_Lab.Converter.Converting;

namespace TT_Lab.Converter.Tests;

// The game's executable is the one SYSTEM.CNF boots, whatever case the disc's files are in
public sealed class GameBinaryTests : IDisposable
{
    private readonly TestEnvironment _environment = new();
    private readonly List<string> _warnings = [];

    public void Dispose() => _environment.Dispose();

    private string Disc(params (string Name, string Text)[] files)
    {
        var folder = Path.Combine(_environment.Root, "Disc");
        Directory.CreateDirectory(folder);
        foreach (var (name, text) in files)
        {
            File.WriteAllText(Path.Combine(folder, name), text);
        }

        return folder;
    }

    [Theory]
    [InlineData("SYSTEM.CNF", "SLES_525.68", "BOOT2 = cdrom0:\\SLES_525.68;1\r\nVER = 1.01\r\nVMODE = PAL\r\n")]
    [InlineData("System.cnf", "sles_525.68", "BOOT2 = cdrom0:\\SLES_525.68;1\n")]
    [InlineData("system.cnf", "SLUS_209.09", "VER = 2.00\nBOOT2=cdrom0:\\SLUS_209.09\n")]
    public void TheExecutableIsTheOneTheDiscBoots(string system, string executable, string text)
    {
        // No executable of a game's, which is told by its name
        Assert.NotNull(GameBinary.TablesOf(Disc((system, text), (executable, "nothing"), ("OTHER.ELF", "nothing")), _warnings));
        Assert.Contains("couldn't be read", Assert.Single(_warnings));
    }

    [Theory]
    [InlineData("VER = 1.01\n")]
    [InlineData("BOOT2 = cdrom0:\\SLES_525.68;1\n")]
    [InlineData("BOOT2 = \n")]
    public void WithoutItThereAreNoTablesAndItsTold(string text)
    {
        Assert.Null(GameBinary.TablesOf(Disc(("SYSTEM.CNF", text)), _warnings));
        Assert.Contains("Tables.json", Assert.Single(_warnings));
    }

    [Fact]
    public void AProjectWithoutItsDiscHasNone()
    {
        Assert.Null(GameBinary.TablesOf(null, _warnings));
        Assert.Null(GameBinary.TablesOf(Path.Combine(_environment.Root, "Gone"), _warnings));
        Assert.Equal(2, _warnings.Count);
    }
}
