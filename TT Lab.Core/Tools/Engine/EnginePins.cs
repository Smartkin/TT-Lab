using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using TT_Lab.Tools.Install;

namespace TT_Lab.Tools.Engine;

// A commit of the decomp's tt-lab branch: its tree hash (EngineTools.TreeSha256 of its files as git archive gives them), the version of the
// development build's contract it keeps (g_TtLabDevVersion), how many files and bytes its tree has
internal sealed record DecompPin(string Repository, string Commit, string TreeSha256, int ContractVersion, int Files, long Bytes);

// A release of a tool and its archive for each system TT Lab runs on, none for a system it has no build for
internal sealed record ReleasePin(string Version, PinnedAsset? Linux, PinnedAsset? Windows, long DiskBytes = 0)
{
    public PinnedAsset? For(bool windows) => windows ? Windows : Linux;
}

// The decomp's requirements.txt locked with uv pip compile --universal --generate-hashes: the lock's file name, its SHA-256 (of its text with
// LF line ends) and the SHA-256 of the requirements.txt it was made from, which a project's engine sources can be compared with
internal sealed record RequirementsPin(string Lock, string Sha256, string RequirementsSha256);

// What this TT Lab installs and builds the engine with (engine-pins.json and decomp-requirements.lock, embedded in the core, which
// scripts/fetch_tools.py and scripts/update_pins.py read too): the decomp's commit (KnownCommits the earlier pins, newest first), ps2dev's
// toolchain release, uv's, the Python uv installs and the lock of the decomp's packages. scripts/update_pins.py writes them
internal sealed record EnginePins
{
    public const string ResourceName = "TT_Lab.Tools.Engine.engine-pins.json";
    public const string LockResourceName = "TT_Lab.Tools.Engine.decomp-requirements.lock";
    public const int CurrentFormat = 1;

    private static readonly Lazy<EnginePins> Embedded = new(ReadEmbedded);

    public int Format { get; init; } = CurrentFormat;

    public required DecompPin Decomp { get; init; }

    public IReadOnlyList<DecompPin> KnownCommits { get; init; } = [];

    public required ReleasePin Toolchain { get; init; }

    public required ReleasePin Uv { get; init; }

    public required string PythonVersion { get; init; }

    public required RequirementsPin Requirements { get; init; }

    // The lock's text with LF line ends: a checkout may have given the embedded file CRLF
    public required string LockText { get; init; }

    // The pins this TT Lab was built with
    public static EnginePins Current => Embedded.Value;

    // The first 12 hex digits of the lock's SHA-256, what the pinned venv's folder is named by
    public string LockKey => Requirements.Sha256[..Math.Min(12, Requirements.Sha256.Length)];

    // The pin of a commit, the current one or a known one
    public DecompPin? FindCommit(string commit)
    {
        return new[] { Decomp }.Concat(KnownCommits).FirstOrDefault(pin => string.Equals(pin.Commit, commit, StringComparison.OrdinalIgnoreCase));
    }

    public static EnginePins Parse(string json, string lockText)
    {
        JObject root;
        try
        {
            using var reader = new JsonTextReader(new StringReader(json)) { DateParseHandling = DateParseHandling.None };
            root = JObject.Load(reader);
        }
        catch (JsonException exception)
        {
            throw new InvalidDataException($"The engine's pins don't read: {exception.Message}", exception);
        }

        var format = Int(root, "Format");
        if (format != CurrentFormat)
        {
            throw new InvalidDataException($"The engine's pins are of format {format}, this TT Lab reads {CurrentFormat}");
        }

        return new EnginePins
        {
            Format = format,
            Decomp = ReadDecomp(Object(root, "Decomp")),
            KnownCommits = (root["KnownCommits"] as JArray ?? new JArray()).Select(item => ReadDecomp(item as JObject ?? throw Problem("KnownCommits", "isn't a list of commits"))).ToList(),
            Toolchain = ReadRelease(Object(root, "Toolchain"), "Toolchain"),
            Uv = ReadRelease(Object(root, "Uv"), "Uv"),
            PythonVersion = String(Object(root, "Python"), "Version"),
            Requirements = new RequirementsPin(String(Object(root, "Requirements"), "Lock"), String(Object(root, "Requirements"), "Sha256"),
                String(Object(root, "Requirements"), "RequirementsSha256")),
            LockText = lockText.Replace("\r\n", "\n")
        };
    }

    // What makes pins unusable: a commit that isn't 40 hex digits, hashes that aren't 64, a system without its archive, a rolling release
    // (ps2dev's "latest", whose assets get replaced in place), a Python that isn't one exact version, a lock that isn't the one pinned
    public IReadOnlyList<string> Problems()
    {
        var problems = new List<string>();
        foreach (var pin in new[] { Decomp }.Concat(KnownCommits))
        {
            if (!IsHex(pin.Commit, 40))
            {
                problems.Add($"The decomp's commit {pin.Commit} isn't 40 hex digits");
            }

            if (!IsHex(pin.TreeSha256, 64))
            {
                problems.Add($"The decomp's {pin.Commit} has no tree hash of 64 hex digits");
            }

            if (pin.ContractVersion < 1 || pin.Files < 1 || pin.Bytes < 1)
            {
                problems.Add($"The decomp's {pin.Commit} has no contract version or no files");
            }
        }

        foreach (var (name, release) in new[] { ("ps2dev", Toolchain), ("uv", Uv) })
        {
            if (string.IsNullOrWhiteSpace(release.Version) || release.Version.Contains("latest", StringComparison.OrdinalIgnoreCase))
            {
                problems.Add($"{name}'s pin '{release.Version}' isn't a tagged release");
            }

            foreach (var (system, asset) in new[] { ("Linux", release.Linux), ("Windows", release.Windows) })
            {
                if (asset == null)
                {
                    problems.Add($"{name} {release.Version} has no archive for {system}");
                    continue;
                }

                if (!IsHex(asset.Sha256, 64) || asset.Size <= 0 || !asset.Url.StartsWith("https://", StringComparison.Ordinal) ||
                    asset.Url.Contains("/latest/", StringComparison.OrdinalIgnoreCase) || asset.Name.IndexOfAny(['/', '\\']) >= 0)
                {
                    problems.Add($"{name}'s {system} archive {asset.Name} isn't pinned by its address, size and SHA-256");
                }
            }
        }

        if (!Regex.IsMatch(PythonVersion, @"^\d+\.\d+\.\d+$"))
        {
            problems.Add($"Python's pin '{PythonVersion}' isn't one exact version");
        }

        if (!IsHex(Requirements.Sha256, 64) || !IsHex(Requirements.RequirementsSha256, 64))
        {
            problems.Add("The requirements lock has no SHA-256 of 64 hex digits");
        }
        else if (!string.Equals(Sha256(LockText), Requirements.Sha256, StringComparison.OrdinalIgnoreCase))
        {
            problems.Add($"{Requirements.Lock} isn't the lock pinned (its SHA-256 is {Sha256(LockText)})");
        }

        return problems;
    }

    internal static string Sha256(string text) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(text))).ToLowerInvariant();

    private static EnginePins ReadEmbedded()
    {
        var assembly = typeof(EnginePins).Assembly;
        return Parse(ReadResource(assembly, ResourceName), ReadResource(assembly, LockResourceName));
    }

    private static string ReadResource(System.Reflection.Assembly assembly, string name)
    {
        using var stream = assembly.GetManifestResourceStream(name) ?? throw new InvalidOperationException($"TT Lab has no {name}");
        using var reader = new StreamReader(stream, Encoding.UTF8);
        return reader.ReadToEnd();
    }

    private static DecompPin ReadDecomp(JObject pin)
    {
        return new DecompPin(String(pin, "Repository"), String(pin, "Commit"), String(pin, "TreeSha256"), Int(pin, "ContractVersion"), Int(pin, "Files"),
            Long(pin, "Bytes"));
    }

    private static ReleasePin ReadRelease(JObject release, string name)
    {
        var assets = release["Assets"] as JObject ?? throw Problem(name, "has no Assets");
        return new ReleasePin(String(release, "Version"), ReadAsset(assets["Linux"] as JObject), ReadAsset(assets["Windows"] as JObject),
            release["DiskBytes"] == null ? 0 : Long(release, "DiskBytes"));
    }

    private static PinnedAsset? ReadAsset(JObject? asset)
    {
        return asset == null ? null : new PinnedAsset(String(asset, "Name"), String(asset, "Url"), Long(asset, "Size"), String(asset, "Sha256").ToLowerInvariant());
    }

    private static bool IsHex(string text, int length) => text.Length == length && text.All(char.IsAsciiHexDigit);

    private static JObject Object(JObject parent, string key) => parent[key] as JObject ?? throw Problem(key, "is missing");

    private static string String(JObject parent, string key) =>
        parent[key] is JValue { Type: JTokenType.String } value ? (string)value! : throw Problem(key, "isn't a string");

    private static int Int(JObject parent, string key) =>
        parent[key] is JValue { Type: JTokenType.Integer } value ? (int)value : throw Problem(key, "isn't a whole number");

    private static long Long(JObject parent, string key) =>
        parent[key] is JValue { Type: JTokenType.Integer } value ? (long)value : throw Problem(key, "isn't a whole number");

    private static InvalidDataException Problem(string key, string what) => new($"The engine's pins' {key} {what}");
}
