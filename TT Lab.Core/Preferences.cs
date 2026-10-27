using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using System.Threading;
using TT_Lab.Util;

namespace TT_Lab;

/// <summary>
/// Stores information about user's preferences and settings
/// </summary>
// One store and one file for every program using the core: the core's keys are here, a program registers the defaults of its own keys
// (TT Lab's are UiPreferences') and they're kept in the same file
internal static class Preferences
{
    /// <summary>
    /// This method is static so don't forget to unsubscribe from it anywhere where you subscribe to it otherwise memory leaks will happen
    /// </summary>
    public static event EventHandler<PreferenceChangedArgs>? PreferenceChanged;

    private static readonly object SettingsLock = new();
    private static readonly Dictionary<string, object> Settings = new();
    // The keys changed since the settings were last loaded or saved, which saving puts over what the file has
    private static readonly HashSet<string> Changed = new();

    // List of Named settings
    public const string Ps2DiscContentPath = "PS2DiscContentPath";
    public const string XboxDiscContentPath = "XboxDiscContentPath";
    // Megabytes of memory builds keep TT Lab within, chunks only build in parallel while there's room for more
    public const string BuildMemoryBudget = "BuildMemoryBudget";
    // PCSX2's executable, or its Flatpak's ID, found on its own when empty
    public const string Pcsx2Path = "Pcsx2Path";
    // The disc image PCSX2 boots a chunk with, the project's own when empty
    public const string Pcsx2DiscImage = "Pcsx2DiscImage";
    public const string Pcsx2ReloadOnSave = "Pcsx2ReloadOnSave";
    // Arguments PCSX2 gets besides TT Lab's own, one line split like a shell's
    public const string Pcsx2Arguments = "Pcsx2Arguments";
    // The engine's tools of the user's own in place of what Tools > Install the tools installs (Tools/Engine): the PS2 toolchain's folder (what
    // PS2DEV names, holding ee/bin), a Python that has the decomp's packages, and a clone of the decomp the engine's sources come from
    // (TT_LAB_DECOMP wins over it). Empty for none
    public const string EngineToolchainPath = "EngineToolchainPath";
    public const string EnginePythonPath = "EnginePythonPath";
    public const string DecompClonePath = "DecompClonePath";

    static Preferences()
    {
        var exePath = ManifestResourceLoader.GetPathInExe("");
        RegisterDefault(Ps2DiscContentPath, exePath);
        RegisterDefault(XboxDiscContentPath, exePath);
        RegisterDefault(BuildMemoryBudget, 2048.0);
        RegisterDefault(Pcsx2Path, "");
        RegisterDefault(Pcsx2DiscImage, "");
        RegisterDefault(Pcsx2ReloadOnSave, true);
        RegisterDefault(Pcsx2Arguments, "");
        RegisterDefault(EngineToolchainPath, "");
        RegisterDefault(EnginePythonPath, "");
        RegisterDefault(DecompClonePath, "");
    }

    // settings.json next to the executable, another program using the core names its own file before loading them
    public static string FilePath { get; set; } = ManifestResourceLoader.GetPathInExe("settings.json");

    // A program's keys get registered when they're first read, which can be after the settings were loaded: the loaded value stays
    public static void RegisterDefault(string key, object value)
    {
        lock (SettingsLock)
        {
            Settings.TryAdd(key, value);
        }
    }

    // Tests take the keys they made up out again, or a later save would keep them in the file
    internal static void Forget(string key)
    {
        lock (SettingsLock)
        {
            Settings.Remove(key);
            Changed.Remove(key);
        }
    }

    // The file is read again as it's written: another program sharing it (or another TT Lab) may have written it since it was loaded,
    // and what it has stays but for the keys changed here since then, the keys it lacks are added
    public static void Save()
    {
        lock (SettingsLock)
        {
            var folder = Path.GetDirectoryName(FilePath);
            if (!string.IsNullOrEmpty(folder))
            {
                Directory.CreateDirectory(folder);
            }

            using (var file = Open(FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None))
            {
                var saved = ReadSaved(file);
                foreach (var (key, value) in Settings)
                {
                    if (Changed.Contains(key) || !saved.ContainsKey(key))
                    {
                        saved[key] = value is null ? JValue.CreateNull() : JToken.FromObject(value);
                    }
                }

                var bytes = Encoding.UTF8.GetBytes(saved.ToString(Formatting.Indented));
                file.SetLength(0);
                file.Write(bytes);
                file.Flush(true);
            }

            Changed.Clear();
        }
    }

    public static void Load()
    {
        lock (SettingsLock)
        {
            if (!File.Exists(FilePath))
            {
                return;
            }

            using var settings = Open(FileMode.Open, FileAccess.Read, FileShare.Read);
            using StreamReader reader = new(settings);
            try
            {
                JsonConvert.PopulateObject(reader.ReadToEnd(), Settings);
            }
            catch (Exception)
            {
                // ignored
            }

            Changed.Clear();
        }
    }

    public static void SetPreference(string prefName, Boolean value)
    {
        lock (SettingsLock)
        {
            if ((Boolean)Settings[prefName] == value)
            {
                return;
            }

            Settings[prefName] = value;
            Changed.Add(prefName);
        }

        PreferenceChanged?.Invoke(null, new PreferenceChangedArgs { PreferenceName = prefName });
    }

    public static void SetPreference(string prefName, Double value)
    {
        lock (SettingsLock)
        {
            if (Settings[prefName] is IConvertible current && current.ToDouble(CultureInfo.InvariantCulture) == value)
            {
                return;
            }

            Settings[prefName] = value;
            Changed.Add(prefName);
        }

        PreferenceChanged?.Invoke(null, new PreferenceChangedArgs { PreferenceName = prefName });
    }

    public static void SetPreference<T>(string prefName, T value) where T : class
    {
        lock (SettingsLock)
        {
            if (Settings[prefName] == value)
            {
                return;
            }

            Settings[prefName] = value;
            Changed.Add(prefName);
        }

        PreferenceChanged?.Invoke(null, new PreferenceChangedArgs { PreferenceName = prefName });
    }

    public static T GetPreference<T>(string prefName)
    {
        lock (SettingsLock)
        {
            var value = Settings[prefName];
            var retT = typeof(T);
            if (retT.IsEnum)
            {
                return MiscUtils.ConvertEnum<T>(value)!;
            }
            // Numbers read from the settings file are whatever JSON made of them, a whole number becomes a long
            if (retT.IsPrimitive && value is IConvertible convertible)
            {
                return (T)convertible.ToType(retT, CultureInfo.InvariantCulture);
            }
            // Lists read from the settings file stay JSON until they're asked for
            if (value is JToken token)
            {
                return token.ToObject<T>()!;
            }
            return (T)value;
        }
    }

    // Every program sharing the file keeps it to itself while it saves (and writers out while it loads): they go one after the other
    private static FileStream Open(FileMode mode, FileAccess access, FileShare share)
    {
        for (var attempt = 0; ; attempt++)
        {
            try
            {
                return new FileStream(FilePath, mode, access, share);
            }
            catch (IOException exception) when (attempt < 20 && exception is not (FileNotFoundException or DirectoryNotFoundException))
            {
                Thread.Sleep(25);
            }
        }
    }

    // Its strings as they are: a string that looks like a date would be written back in another form
    private static JObject ReadSaved(Stream file)
    {
        if (file.Length == 0)
        {
            return new JObject();
        }

        try
        {
            using var reader = new JsonTextReader(new StreamReader(file, Encoding.UTF8, true, 1024, leaveOpen: true))
            {
                DateParseHandling = DateParseHandling.None
            };
            return JToken.ReadFrom(reader) as JObject ?? new JObject();
        }
        catch (JsonException)
        {
            return new JObject();
        }
    }

    internal class PreferenceChangedArgs : EventArgs
    {
        public string PreferenceName { get; set; } = "";
    }
}
