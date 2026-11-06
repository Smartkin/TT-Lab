using TT_Lab.Util;

namespace TT_Lab.Tests.Util;

// Where TT Lab and the ModManager keep what's the user's, on either system, and what the environment moves
public sealed class UserFoldersTests
{
    private const string LocalAppData = "C:\\Users\\me\\AppData\\Local";

    [Fact]
    public void LinuxFoldersAreUnderTheXdgFolders()
    {
        var folders = Linux(new()
        {
            ["XDG_DATA_HOME"] = "/data", ["XDG_STATE_HOME"] = "/state/", ["XDG_CONFIG_HOME"] = "/config",
            // The other system's
            ["LOCALAPPDATA"] = LocalAppData
        });

        Assert.Equal(new UserFolders.Folders("/data/tt-lab", "/state/tt-lab/logs", "/data/tt-lab/tools", "/data/tt-lab/plugins", "/data/tt-lab/modmanager",
            "/config/tt-lab/modmanager.json", "/config/tt-lab/converter.json"), folders);
    }

    [Fact]
    public void LinuxFoldersAreUnderTheHomeWithoutTheXdgVariables()
    {
        var folders = Linux(new());

        Assert.Equal(new UserFolders.Folders("/home/me/.local/share/tt-lab", "/home/me/.local/state/tt-lab/logs", "/home/me/.local/share/tt-lab/tools",
            "/home/me/.local/share/tt-lab/plugins", "/home/me/.local/share/tt-lab/modmanager", "/home/me/.config/tt-lab/modmanager.json",
            "/home/me/.config/tt-lab/converter.json"), folders);
    }

    // TT Lab changes its current directory, a relative folder would move with it: the XDG specification ignores them
    [Fact]
    public void EmptyAndRelativeFoldersAreIgnored()
    {
        var folders = Linux(new()
        {
            ["XDG_DATA_HOME"] = "data", ["XDG_STATE_HOME"] = "", ["XDG_CONFIG_HOME"] = "./config", ["TT_LAB_TOOLS"] = "tools", ["TT_LAB_PLUGINS"] = ""
        });
        Assert.Equal(Linux(new()), folders);

        var windows = Windows(new() { ["LOCALAPPDATA"] = "AppData\\Local", ["TT_LAB_TOOLS"] = "\\tools", ["TT_LAB_PLUGINS"] = "D:plugins" });
        Assert.Equal(Windows(new()), windows);
    }

    [Fact]
    public void ToolsAndPluginsGoWhereTheirVariablesSay()
    {
        var folders = Linux(new() { ["TT_LAB_TOOLS"] = "/scratch/tools/", ["TT_LAB_PLUGINS"] = "/scratch/plugins" });
        Assert.Equal("/scratch/tools", folders.Tools);
        Assert.Equal("/scratch/plugins", folders.Plugins);
        Assert.Equal("/home/me/.local/share/tt-lab", folders.Data);

        var windows = Windows(new() { ["TT_LAB_TOOLS"] = "D:\\tools\\", ["TT_LAB_PLUGINS"] = "\\\\server\\share\\plugins" });
        Assert.Equal("D:\\tools", windows.Tools);
        Assert.Equal("\\\\server\\share\\plugins", windows.Plugins);
    }

    [Fact]
    public void WindowsFoldersAreUnderLocalAppData()
    {
        var folders = Windows(new()
        {
            ["LOCALAPPDATA"] = "C:\\Users\\me\\AppData\\Local\\",
            // The other system's
            ["XDG_DATA_HOME"] = "/data", ["XDG_STATE_HOME"] = "/state", ["XDG_CONFIG_HOME"] = "/config"
        });

        Assert.Equal(new UserFolders.Folders("C:\\Users\\me\\AppData\\Local\\TT Lab", "C:\\Users\\me\\AppData\\Local\\TT Lab\\Logs",
            "C:\\Users\\me\\AppData\\Local\\TT Lab\\tools", "C:\\Users\\me\\AppData\\Local\\TT Lab\\plugins", "C:\\Users\\me\\AppData\\Local\\TT Lab\\ModManager",
            "C:\\Users\\me\\AppData\\Local\\TT Lab\\ModManager\\settings.json", "C:\\Users\\me\\AppData\\Local\\TT Lab\\Converter\\settings.json"), folders);
    }

    [Fact]
    public void WindowsFoldersAreUnderTheKnownFolderWithoutLocalAppData()
    {
        var folders = UserFolders.For(_ => null, true, () => "C:\\Users\\me", () => "E:\\Profiles\\me\\Local");

        Assert.Equal("E:\\Profiles\\me\\Local\\TT Lab", folders.Data);
        Assert.Equal("E:\\Profiles\\me\\Local\\TT Lab\\Logs", folders.Logs);
    }

    // The same folders as TT Lab had them before they were the user folders'
    [Fact]
    public void TheLogsAreWhereTheyWere()
    {
        string before;
        if (OperatingSystem.IsWindows())
        {
            before = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "TT Lab", "Logs");
        }
        else
        {
            var stateHome = Environment.GetEnvironmentVariable("XDG_STATE_HOME");
            if (string.IsNullOrEmpty(stateHome) || !Path.IsPathRooted(stateHome))
            {
                stateHome = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".local", "state");
            }

            before = Path.Combine(stateHome, "tt-lab", "logs");
        }

        Assert.Equal(Path.TrimEndingDirectorySeparator(before), UserFolders.Logs);
        Assert.Equal(UserFolders.Logs, Log.LogsDirectory);
    }

    private static UserFolders.Folders Linux(Dictionary<string, string> environment)
    {
        return UserFolders.For(name => environment.GetValueOrDefault(name), false, () => "/home/me", () => throw new InvalidOperationException("Linux has none"));
    }

    private static UserFolders.Folders Windows(Dictionary<string, string> environment)
    {
        return UserFolders.For(name => environment.GetValueOrDefault(name), true, () => "C:\\Users\\me", () => LocalAppData);
    }
}

// What changes the process's environment runs with nothing else
[CollectionDefinition(Name, DisableParallelization = true)]
public sealed class EnvironmentCollection
{
    public const string Name = "Environment";
}

[Collection(EnvironmentCollection.Name)]
public sealed class UserFoldersEnvironmentTests
{
    [Fact]
    public void TheEnvironmentIsReadOnEveryAccess()
    {
        var before = Environment.GetEnvironmentVariable("TT_LAB_TOOLS");
        var first = Path.Combine(Path.GetTempPath(), "TT Lab Tests", "tools one");
        var second = Path.Combine(Path.GetTempPath(), "TT Lab Tests", "tools two");
        try
        {
            Environment.SetEnvironmentVariable("TT_LAB_TOOLS", first);
            Assert.Equal(first, UserFolders.Tools);
            Environment.SetEnvironmentVariable("TT_LAB_TOOLS", second);
            Assert.Equal(second, UserFolders.Tools);
            Environment.SetEnvironmentVariable("TT_LAB_TOOLS", null);
            Assert.Equal(Path.Combine(UserFolders.Data, "tools"), UserFolders.Tools);
        }
        finally
        {
            Environment.SetEnvironmentVariable("TT_LAB_TOOLS", before);
        }
    }
}
