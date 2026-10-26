using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace TT_Lab.Tools.Engine;

// engine/build/tt-lab/state.json: what the split and configure.py were last run with, each written once its step succeeded. Ninja keeps the
// compile and the link up to date itself (depfiles); these cover what it can't see: the split's inputs, and the files configure.py lists
// and the paths it writes into build.ninja (the toolchain's, the Python's, the folder's own: a moved project configures again, the asm holds no
// absolute paths and isn't split again)
internal sealed record EngineStamps
{
    public const string FileName = "state.json";

    // What the split reads, which tools/split.py says to split again for (symbol_addrs.txt changed)
    public static readonly IReadOnlyList<string> SplitInputs =
        [RetailExecutables.PalName, "symbol_addrs.txt", "splat.yaml", "tools/split.py", "tools/make_splat.py", "tools/fix_asm.py"];

    // What configure.py is made of, besides the sources it lists
    public static readonly IReadOnlyList<string> ConfigureInputs = ["configure.py", "tools/local_config.py", "tools/toolchain_dlls.py"];

    public string? Split { get; init; }

    public string? Configure { get; init; }

    public static string PathOf(EngineFolder folder) => Path.Combine(folder.StateFolder, FileName);

    // None of either when the file isn't there or doesn't read: both steps run again
    public static EngineStamps Read(EngineFolder folder)
    {
        try
        {
            var json = JObject.Parse(File.ReadAllText(PathOf(folder)));
            return new EngineStamps
            {
                Split = json["Split"]?.Type == JTokenType.String ? (string?)json["Split"] : null,
                Configure = json["Configure"]?.Type == JTokenType.String ? (string?)json["Configure"] : null
            };
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or JsonException)
        {
            return new EngineStamps();
        }
    }

    public void Write(EngineFolder folder)
    {
        Directory.CreateDirectory(folder.StateFolder);
        var path = PathOf(folder);
        var temporary = path + ".tmp";
        File.WriteAllText(temporary, new JObject { ["Split"] = Split, ["Configure"] = Configure }.ToString(Formatting.Indented));
        File.Move(temporary, path, true);
    }

    // The split's inputs' hashes and splat's version (the venv's dist-info, else the Python's path)
    public static string SplitStamp(EngineFolder folder, EngineToolset toolset)
    {
        var lines = SplitInputs.Select(file => $"{file}\t{FileSha256(Path.Combine(folder.Root, file))}").Append($"splat\t{SplatOf(toolset)}");
        return Stamp(lines);
    }

    // The sources configure.py compiles (src/**/*.cpp, the platform layer's ps2 side alone, like its own rule), its tools' hashes, build.ninja's
    // as configure left it, the toolchain, the Python and the folder
    public static string ConfigureStamp(EngineFolder folder, EngineToolset toolset)
    {
        var lines = SourcesOf(folder).Select(source => $"src\t{source}")
            .Concat(ConfigureInputs.Select(file => $"{file}\t{FileSha256(Path.Combine(folder.Root, file))}"))
            .Append($"build.ninja\t{FileSha256(Path.Combine(folder.Root, "build.ninja"))}")
            .Append($"PS2DEV\t{toolset.Ps2Dev}")
            .Append($"PS2SDK\t{toolset.Ps2Sdk}")
            .Append($"python\t{toolset.Python}")
            .Append($"folder\t{folder.Root}");
        return Stamp(lines);
    }

    // configure.py's sources, '/' between folders, in ordinal order: every src/**/*.cpp but the platform layer's other sides
    internal static IReadOnlyList<string> SourcesOf(EngineFolder folder)
    {
        var src = Path.Combine(folder.Root, "src");
        if (!Directory.Exists(src))
        {
            return [];
        }

        return Directory.EnumerateFiles(src, "*.cpp", SearchOption.AllDirectories)
            .Select(file => Path.GetRelativePath(src, file).Replace('\\', '/'))
            .Where(path => path.Split('/') is not ["platform", var side, ..] || side == "ps2")
            .Select(path => "src/" + path)
            .Order(StringComparer.Ordinal)
            .ToList();
    }

    private static string SplatOf(EngineToolset toolset)
    {
        var bin = Path.GetDirectoryName(toolset.Python) ?? string.Empty;
        var prefix = toolset.VenvBin != null ? Path.GetDirectoryName(toolset.VenvBin) : Path.GetDirectoryName(bin);
        if (prefix != null)
        {
            foreach (var packages in new[] { Path.Combine(prefix, "Lib", "site-packages") }.Concat(Directory.Exists(Path.Combine(prefix, "lib"))
                         ? Directory.EnumerateDirectories(Path.Combine(prefix, "lib"), "python*").Select(lib => Path.Combine(lib, "site-packages"))
                         : []))
            {
                if (Directory.Exists(packages) && Directory.EnumerateDirectories(packages, "splat64-*.dist-info").Order(StringComparer.Ordinal).FirstOrDefault() is { } found)
                {
                    return Path.GetFileName(found);
                }
            }
        }

        return $"python {toolset.Python}";
    }

    private static string FileSha256(string path)
    {
        if (!File.Exists(path))
        {
            return "-";
        }

        using var stream = File.OpenRead(path);
        return Convert.ToHexString(SHA256.HashData(stream)).ToLowerInvariant();
    }

    private static string Stamp(IEnumerable<string> lines)
    {
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(string.Join('\n', lines)))).ToLowerInvariant();
    }
}
