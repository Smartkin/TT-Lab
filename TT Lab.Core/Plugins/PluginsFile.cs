using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using TT_Lab.Util;

namespace TT_Lab.Plugins;

// The plugins folder's plugins.json: the IDs of the plugins disabled and of the ones to delete at the next start (a loaded plugin's files
// are kept open on Windows). Every TT Lab of the computer shares the folder, so a change reads the file again, kept to itself by a lock
// file, and writes it through a temporary file
internal sealed record PluginsFile(IReadOnlyList<string> Disabled, IReadOnlyList<string> Remove)
{
    public const string FileName = "plugins.json";
    private const int CurrentFormat = 1;

    public static PluginsFile Empty { get; } = new([], []);

    public bool IsDisabled(string id) => Disabled.Contains(id, StringComparer.Ordinal);

    public bool IsRemoved(string id) => Remove.Contains(id, StringComparer.Ordinal);

    // None when the file isn't there or doesn't read (logged)
    public static PluginsFile Read(string root)
    {
        var file = Path.Combine(root, FileName);
        if (!File.Exists(file))
        {
            return Empty;
        }

        try
        {
            var json = JObject.Parse(File.ReadAllText(file));
            var format = json.Value<int?>("Format") ?? CurrentFormat;
            if (format > CurrentFormat)
            {
                Log.WriteLine($"{file} is of format {format}, made by a newer TT Lab: its plugins are taken for enabled", Log.LogType.Warning);
                return Empty;
            }

            return new PluginsFile(Ids(json, nameof(Disabled)), Ids(json, nameof(Remove)));
        }
        catch (Exception exception) when (exception is JsonException or IOException or UnauthorizedAccessException or InvalidCastException or FormatException)
        {
            Log.WriteLine($"{file} couldn't be read, its plugins are taken for enabled: {exception.Message}", Log.LogType.Warning);
            return Empty;
        }
    }

    // Reads the file again, changes it and writes it back, another TT Lab kept out meanwhile
    public static PluginsFile Update(string root, Func<PluginsFile, PluginsFile> change)
    {
        Directory.CreateDirectory(root);
        using var held = FileLock.Acquire(Path.Combine(root, FileName + ".lock"), TimeSpan.FromSeconds(10));
        var changed = change(Read(root));
        var json = new JObject
        {
            ["Format"] = CurrentFormat,
            [nameof(Disabled)] = new JArray(changed.Disabled.Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal)),
            [nameof(Remove)] = new JArray(changed.Remove.Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal)),
        };
        var file = Path.Combine(root, FileName);
        var temporary = file + ".tmp";
        File.WriteAllText(temporary, json.ToString(Formatting.Indented));
        File.Move(temporary, file, true);
        return changed;
    }

    private static IReadOnlyList<string> Ids(JObject json, string key)
    {
        return json[key] is JArray array ? array.Select(id => (string?)id).OfType<string>().ToList() : [];
    }
}
