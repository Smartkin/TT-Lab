namespace TT_Lab.Converter.Tests;

// A folder of the test's own for the user's folders (the XDG ones on Linux, LOCALAPPDATA on Windows) and for what's converted, the converter's
// settings read from its file there with every key at its default
public sealed class TestEnvironment : IDisposable
{
    private static readonly string[] Variables = ["XDG_DATA_HOME", "XDG_STATE_HOME", "XDG_CONFIG_HOME", "LOCALAPPDATA", Converting.VideoConverter.ToolVariable];

    private readonly Dictionary<string, string?> _previous = new();
    private readonly string _previousSettingsFile = Preferences.FilePath;

    public TestEnvironment()
    {
        Root = Path.Combine(Path.GetTempPath(), "TT Lab Tests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(Root);
        foreach (var variable in Variables)
        {
            _previous[variable] = Environment.GetEnvironmentVariable(variable);
        }

        Environment.SetEnvironmentVariable("XDG_DATA_HOME", Path.Combine(Root, "data"));
        Environment.SetEnvironmentVariable("XDG_STATE_HOME", Path.Combine(Root, "state"));
        Environment.SetEnvironmentVariable("XDG_CONFIG_HOME", Path.Combine(Root, "config"));
        Environment.SetEnvironmentVariable("LOCALAPPDATA", Path.Combine(Root, "local"));
        Environment.SetEnvironmentVariable(Converting.VideoConverter.ToolVariable, null);
        ConverterSettings.Load();
        Preferences.SetPreference(ConverterSettings.Input, "");
        Preferences.SetPreference(ConverterSettings.Output, "");
        Preferences.SetPreference(ConverterSettings.ConvertAssets, true);
        Preferences.SetPreference(ConverterSettings.ConvertMusic, true);
        Preferences.SetPreference(ConverterSettings.ConvertVideos, true);
        Preferences.SetPreference(ConverterSettings.KeepUnpacked, false);
    }

    public string Root { get; }

    public string Output => Path.Combine(Root, "Out");

    public string DataFolder => Path.Combine(Root, "data", "tt-lab", "modmanager");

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
