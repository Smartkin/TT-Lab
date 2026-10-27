using System;
using System.IO;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace TT_Lab.Plugins;

/// <summary>
/// A plugin's settings by key, kept as JSON in <c>.data/&lt;id&gt;/settings.json</c> of the user's plugins folder and saved whenever one
/// changes. Any thread may read and set them; a file that doesn't read is logged and taken for none
/// </summary>
public sealed class PluginSettings
{
    internal const string FileName = "settings.json";

    private readonly object _lock = new();
    private readonly string _file;
    private JObject? _values;

    internal PluginSettings(string file)
    {
        _file = file;
    }

    /// <summary>
    /// The setting of the key as a <typeparamref name="T"/> (read from its JSON with Newtonsoft)
    /// </summary>
    /// <param name="key">The setting's key</param>
    /// <param name="defaultValue">What it is while it isn't set, null or doesn't read as a <typeparamref name="T"/> (which is logged)</param>
    /// <exception cref="ArgumentException">The key is null or empty</exception>
    public T? Get<T>(string key, T? defaultValue = default)
    {
        ArgumentException.ThrowIfNullOrEmpty(key);
        lock (_lock)
        {
            if (!Values().TryGetValue(key, out var value) || value.Type == JTokenType.Null)
            {
                return defaultValue;
            }

            try
            {
                return value.ToObject<T>();
            }
            catch (Exception exception) when (exception is JsonException or ArgumentException or FormatException or InvalidCastException)
            {
                Log.WriteLine($"The setting {key} of {_file} isn't a {typeof(T).Name}, it's taken for none: {exception.Message}", Log.LogType.Warning);
                return defaultValue;
            }
        }
    }

    /// <summary>
    /// Sets the setting of the key, saving the file when it's another value than it had
    /// </summary>
    /// <param name="key">The setting's key</param>
    /// <param name="value">The value, written as JSON with Newtonsoft</param>
    /// <exception cref="ArgumentException">The key is null or empty</exception>
    public void Set<T>(string key, T value)
    {
        ArgumentException.ThrowIfNullOrEmpty(key);
        lock (_lock)
        {
            var token = value == null ? JValue.CreateNull() : JToken.FromObject(value);
            var values = Values();
            if (values.TryGetValue(key, out var current) && JToken.DeepEquals(current, token))
            {
                return;
            }

            values[key] = token;
            Save(values);
        }
    }

    private JObject Values()
    {
        if (_values != null)
        {
            return _values;
        }

        _values = new JObject();
        if (!File.Exists(_file))
        {
            return _values;
        }

        try
        {
            _values = JObject.Parse(File.ReadAllText(_file));
        }
        catch (Exception exception) when (exception is JsonException or IOException or UnauthorizedAccessException)
        {
            Log.WriteLine($"{_file} couldn't be read, the plugin's settings start over: {exception.Message}", Log.LogType.Warning);
        }

        return _values;
    }

    private void Save(JObject values)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(_file)!);
        var temporary = _file + ".tmp";
        File.WriteAllText(temporary, values.ToString(Formatting.Indented));
        File.Move(temporary, _file, true);
    }
}
