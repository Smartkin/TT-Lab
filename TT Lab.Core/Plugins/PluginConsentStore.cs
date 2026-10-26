using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using TT_Lab.Mods;
using TT_Lab.Util;

namespace TT_Lab.Plugins;

// A consent the user gave to run the core part of a plugin mods carry: the plugin's ID and version, the SHA-256 of the part the consent is
// bound to (another part of the version asks again), the mods that carried it then and when it was given
internal sealed record AllowedPlugin(string Id, string Version, string CorePartSha256, IReadOnlyList<string> CarriedBy, DateTimeOffset Allowed);

// The consents remembered to run the core parts of the plugins mods carry, by plugin ID, version and the part's SHA-256 (consents.json:
// TT Lab's in the plugins folder, the ModManager's in its own folder). Every program of the computer can share a file, so a change reads it
// again, kept to itself by a lock file, and writes it through a temporary file; a file that doesn't read remembers nothing, so everything is
// asked again
internal sealed class PluginConsentStore
{
    public const string FileName = "consents.json";
    private const int CurrentFormat = 1;

    public PluginConsentStore(string file)
    {
        File = Path.GetFullPath(file);
    }

    public string File { get; }

    public IReadOnlyList<AllowedPlugin> Allowed => Read();

    public bool IsAllowed(PluginConsent consent)
    {
        return Read().Any(allowed => Matches(allowed, consent.Id, consent.Version, consent.CorePartSha256));
    }

    // Remembers the consent, in place of one of the same plugin, version and part
    public void Allow(PluginConsent consent)
    {
        Update(allowed => allowed.Where(other => !Matches(other, consent.Id, consent.Version, consent.CorePartSha256))
            .Append(new AllowedPlugin(consent.Id, consent.Version, consent.CorePartSha256.ToLowerInvariant(), consent.CarriedBy.ToList(), Now())).ToList());
    }

    // Forgets the plugin's consents, every consent without an ID: their parts are asked about again
    public void Forget(string? id = null)
    {
        Update(allowed => id == null ? [] : allowed.Where(other => other.Id != id).ToList());
    }

    private static bool Matches(AllowedPlugin allowed, string id, string version, string sha256)
    {
        return allowed.Id == id && allowed.Version == version && string.Equals(allowed.CorePartSha256, sha256, StringComparison.OrdinalIgnoreCase);
    }

    private static DateTimeOffset Now()
    {
        var now = DateTimeOffset.UtcNow;
        return new DateTimeOffset(now.Ticks - now.Ticks % TimeSpan.TicksPerSecond, TimeSpan.Zero);
    }

    private IReadOnlyList<AllowedPlugin> Read()
    {
        if (!System.IO.File.Exists(File))
        {
            return [];
        }

        try
        {
            // Dates and the mods' names kept as the text they are
            using var reader = new JsonTextReader(new StringReader(System.IO.File.ReadAllText(File))) { DateParseHandling = DateParseHandling.None };
            var json = JObject.Load(reader);
            var format = json.Value<int?>("Format") ?? CurrentFormat;
            if (format > CurrentFormat)
            {
                Log.WriteLine($"{File} is of format {format}, made by a newer TT Lab: no consent to run a mod's plugin is taken from it", Log.LogType.Warning);
                return [];
            }

            return json["Allowed"] is JArray allowed ? allowed.OfType<JObject>().Select(ReadAllowed).OfType<AllowedPlugin>().ToList() : [];
        }
        catch (Exception exception) when (exception is JsonException or IOException or UnauthorizedAccessException or InvalidCastException or FormatException)
        {
            Log.WriteLine($"{File} couldn't be read, mods' plugins are asked about again: {exception.Message}", Log.LogType.Warning);
            return [];
        }
    }

    private static AllowedPlugin? ReadAllowed(JObject json)
    {
        if (json.Value<string>("Id") is not { } id || json.Value<string>("Version") is not { } version || json.Value<string>("CorePartSha256") is not { } sha256)
        {
            return null;
        }

        var carriedBy = json["CarriedBy"] is JArray mods ? mods.Select(mod => (string?)mod).OfType<string>().ToList() : [];
        var when = DateTimeOffset.TryParse(json.Value<string>("Allowed"), CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var parsed) ? parsed : DateTimeOffset.MinValue;
        return new AllowedPlugin(id, version, sha256, carriedBy, when);
    }

    private void Update(Func<IReadOnlyList<AllowedPlugin>, IReadOnlyList<AllowedPlugin>> change)
    {
        var folder = Path.GetDirectoryName(File)!;
        Directory.CreateDirectory(folder);
        using var held = FileLock.Acquire(File + ".lock", TimeSpan.FromSeconds(10));
        var changed = change(Read());
        var json = new JObject
        {
            ["Format"] = CurrentFormat,
            ["Allowed"] = new JArray(changed.OrderBy(allowed => allowed.Id, StringComparer.Ordinal).ThenBy(allowed => allowed.Version, StringComparer.Ordinal).Select(allowed => new JObject
            {
                ["Id"] = allowed.Id,
                ["Version"] = allowed.Version,
                ["CorePartSha256"] = allowed.CorePartSha256,
                ["CarriedBy"] = new JArray(allowed.CarriedBy),
                ["Allowed"] = allowed.Allowed.ToString("yyyy-MM-ddTHH:mm:ssZ", CultureInfo.InvariantCulture),
            })),
        };
        var temporary = File + ".tmp";
        System.IO.File.WriteAllText(temporary, json.ToString(Formatting.Indented));
        System.IO.File.Move(temporary, File, true);
    }
}
