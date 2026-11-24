using System;
using System.Collections.Generic;
using System.IO;
using Newtonsoft.Json;
using TT_Lab.Plugins;
using TT_Lab.Util;

namespace TT_Lab.ModManager;

// The ModManager's settings, kept in the core's store (Preferences) in a file of its own (UserFolders.ModManagerSettingsFile), never TT Lab's
// settings.json, which can be next to its executable. Reading a key runs the type initializer, which registers every default first; a value
// loaded before stays. It also reads the core's BuildMemoryBudget, Pcsx2Path and Pcsx2Arguments, kept in its file too
internal static class ModManagerSettings
{
    // Where the mods to install are, every .ttmod in it
    public static readonly string LibraryFolder = Register("LibraryFolder", DefaultLibraryFolder);

    // Where the release caches and the extracted mods go, UserFolders.ModManagerData when empty
    public static readonly string DataFolder = Register("DataFolder", "");

    // The IDs of the mods the player enabled, and their order (the load order's, which dependencies go before)
    public static readonly string EnabledMods = Register("EnabledMods", new List<string>());
    public static readonly string ModOrder = Register("ModOrder", new List<string>());

    // A mod's ID to the version the player pinned, the newest that fits otherwise
    public static readonly string PinnedVersions = Register("PinnedVersions", new Dictionary<string, string>());

    // By version of the game (PS2, Xbox): the disc's image or folder given, the image written; and the one shown last
    public static readonly string DiscInputs = Register("DiscInputs", new Dictionary<string, string>());
    public static readonly string OutputImages = Register("OutputImages", new Dictionary<string, string>());
    public static readonly string DiscPlatform = Register("DiscPlatform", "PS2");

    // What the mods are installed into (a TargetOption's key), and the folder of the converted game the PC port's are
    public static readonly string InstallTarget = Register("InstallTarget", "Image");
    public static readonly string PcFolder = Register("PcFolder", "");

    // The discs' fingerprints worked out, by what they were worked out of (an image's path, length and write time, a folder's files'), the
    // newest last: hashing a disc takes a while
    public static readonly string Fingerprints = Register("Fingerprints", new Dictionary<string, string>());

    public static string DefaultLibraryFolder => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "TT Lab Mods");

    // The plugins mods carry that the player allowed to run (by the plugin's ID, version and the part's SHA-256), the ModManager's own: TT
    // Lab's consents are a modder's, in TT Lab's plugins folder. In the user's ModManager folder whatever the data folder is
    public static PluginConsentStore Consents => new(Path.Combine(UserFolders.ModManagerData, PluginConsentStore.FileName));

    // The data folder the settings name, the user's ModManager folder when they name none
    public static string DataFolderPath
    {
        get
        {
            var folder = Preferences.GetPreference<string>(DataFolder);
            return string.IsNullOrWhiteSpace(folder) ? UserFolders.ModManagerData : folder;
        }
    }

    // The settings of the ModManager's own file, before anything reads them
    public static void Load()
    {
        Preferences.FilePath = UserFolders.ModManagerSettingsFile;
        Preferences.Load();
    }

    public static void Save()
    {
        try
        {
            Preferences.Save();
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            Log.WriteLine($"The settings couldn't be saved to {Preferences.FilePath}: {exception.Message}", Log.LogType.Error);
        }
    }

    // A copy of the list the settings have, an empty one when the file has something else under the key (edited by hand)
    public static List<string> List(string key)
    {
        try
        {
            return new List<string>(Preferences.GetPreference<List<string>>(key) ?? []);
        }
        catch (Exception exception) when (exception is JsonException or InvalidCastException or ArgumentException)
        {
            Log.WriteLine($"The setting {key} isn't a list, it's taken for an empty one: {exception.Message}", Log.LogType.Warning);
            return [];
        }
    }

    public static Dictionary<string, string> Map(string key)
    {
        try
        {
            return new Dictionary<string, string>(Preferences.GetPreference<Dictionary<string, string>>(key) ?? [], StringComparer.Ordinal);
        }
        catch (Exception exception) when (exception is JsonException or InvalidCastException or ArgumentException)
        {
            Log.WriteLine($"The setting {key} isn't a map of names, it's taken for an empty one: {exception.Message}", Log.LogType.Warning);
            return new Dictionary<string, string>(StringComparer.Ordinal);
        }
    }

    private static string Register(string key, object value)
    {
        Preferences.RegisterDefault(key, value);
        return key;
    }
}
