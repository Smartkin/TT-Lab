using TT_Lab.Discs;
using TT_Lab.Mods;

namespace TT_Lab.ModManager.Tests;

// The settings (Preferences) and the user's folders are the process's: tests using them run one at a time
[CollectionDefinition(Name, DisableParallelization = true)]
public sealed class ModManagerCollection
{
    public const string Name = "ModManager";
}

// A folder of the test's own for the user's folders (the XDG ones on Linux, LOCALAPPDATA on Windows), the ModManager's settings read from its
// file there with every key of the ModManager at its default, and a library of mods made up in it
public sealed class TestEnvironment : IDisposable
{
    internal static readonly ReleaseRecord Pal = new("PS2", DiscRelease.Ps2Pal101, "PS2 PAL 1.01", "SLES_525.68", new string('a', 64), new string('b', 64));

    private static readonly string[] Variables = ["XDG_DATA_HOME", "XDG_STATE_HOME", "XDG_CONFIG_HOME", "LOCALAPPDATA"];

    private readonly Dictionary<string, string?> _previous = new();
    private readonly string _previousSettingsFile = Preferences.FilePath;

    public TestEnvironment()
    {
        Root = Path.Combine(Path.GetTempPath(), "TT Lab Tests", Guid.NewGuid().ToString("N"));
        Library = Path.Combine(Root, "Library");
        Directory.CreateDirectory(Library);
        foreach (var variable in Variables)
        {
            _previous[variable] = Environment.GetEnvironmentVariable(variable);
        }

        Environment.SetEnvironmentVariable("XDG_DATA_HOME", Path.Combine(Root, "data"));
        Environment.SetEnvironmentVariable("XDG_STATE_HOME", Path.Combine(Root, "state"));
        Environment.SetEnvironmentVariable("XDG_CONFIG_HOME", Path.Combine(Root, "config"));
        Environment.SetEnvironmentVariable("LOCALAPPDATA", Path.Combine(Root, "local"));
        ModManagerSettings.Load();
        Preferences.SetPreference(ModManagerSettings.LibraryFolder, Library);
        Preferences.SetPreference(ModManagerSettings.DataFolder, "");
        Preferences.SetPreference(ModManagerSettings.EnabledMods, new List<string>());
        Preferences.SetPreference(ModManagerSettings.ModOrder, new List<string>());
        Preferences.SetPreference(ModManagerSettings.PinnedVersions, new Dictionary<string, string>());
        Preferences.SetPreference(ModManagerSettings.DiscInputs, new Dictionary<string, string>());
        Preferences.SetPreference(ModManagerSettings.OutputImages, new Dictionary<string, string>());
        Preferences.SetPreference(ModManagerSettings.DiscPlatform, "PS2");
        Preferences.SetPreference(ModManagerSettings.InstallTarget, "Image");
        Preferences.SetPreference(ModManagerSettings.PcFolder, "");
        Preferences.SetPreference(ModManagerSettings.Fingerprints, new Dictionary<string, string>());
    }

    public string Root { get; }

    public string Library { get; }

    internal static ModManifest Mod(string id, string version = "1.0.0", IEnumerable<string>? dependencies = null, IReadOnlyList<ReleaseRecord>? releases = null)
    {
        return new ModManifest
        {
            Id = id,
            Name = id,
            Version = version,
            Authors = ["Someone"],
            Exported = new DateTimeOffset(2026, 10, 20, 0, 0, 0, TimeSpan.Zero),
            Packages = [id],
            Releases = releases ?? [Pal],
            // "b.two ^1.0.0": an ID and its range
            Dependencies = (dependencies ?? []).Select(dependency => dependency.Split(' ', 2)).Select(parts => new ModDependency(parts[0], parts.Length > 1 ? parts[1] : ">=0.0.0"))
                .ToList()
        };
    }

    // The mod as a package of the library, its package's file alone
    internal string Write(ModManifest manifest, string? fileName = null)
    {
        var path = Path.Combine(Library, fileName ?? $"{manifest.Id}-{manifest.Version}.ttmod");
        using var file = File.Create(path);
        using var writer = new ModPackageWriter(file, manifest);
        writer.Add(ModPackageLayout.PackageFileOf(manifest.Id), "{}"u8.ToArray());
        writer.Finish();
        return path;
    }

    public void Dispose()
    {
        foreach (var (variable, value) in _previous)
        {
            Environment.SetEnvironmentVariable(variable, value);
        }

        Preferences.FilePath = _previousSettingsFile;
        try
        {
            Directory.Delete(Root, true);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            // The session's log stays open for the process
        }
    }
}
