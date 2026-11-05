using System;
using System.IO;
using TT_Lab.Util;

namespace TT_Lab.Converter;

// The converter's settings, kept in the core's store (Preferences) in a file of its own (UserFolders.ConverterSettingsFile), like the ModManager's.
// It reads the core's BuildMemoryBudget too, kept in its file
internal static class ConverterSettings
{
    public static readonly string Input = Register("Input", "");
    public static readonly string Output = Register("Output", "");
    public static readonly string ConvertAssets = Register("ConvertAssets", true);
    public static readonly string ConvertMusic = Register("ConvertMusic", true);
    public static readonly string ConvertVideos = Register("ConvertVideos", true);
    public static readonly string KeepUnpacked = Register("KeepUnpacked", false);

    // The settings of the converter's own file, before anything reads them
    public static void Load()
    {
        Preferences.FilePath = UserFolders.ConverterSettingsFile;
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

    private static string Register(string key, object value)
    {
        Preferences.RegisterDefault(key, value);
        return key;
    }
}
