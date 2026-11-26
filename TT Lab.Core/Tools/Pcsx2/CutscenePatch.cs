using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.Json;
using Twinsanity.TwinsanityInterchange.Common.Cutscenes;

namespace TT_Lab.Tools.Pcsx2;

/// <summary>
/// The recorded cutscenes' fixes in a PS2 release's retail executable, what a build with <c>CutScene\*.cts</c> files plays them with
/// (scripts/cutscene_patch: cutscenes.s, assembled for each release by make_cutscene_patch.py into the embedded CutscenePatch.json, the
/// words it replaces and what they were). QueueObjectVideo's word with bit 24 picks the music (bits 10-19 the track, 20 none, 21 loops, 22
/// plays on after the end), without it the game behaves as retail; 181 is tried every frame until it starts, the context slot is stopped
/// before its request, a request no player takes starts the cutscene silent, DISC ERROR only counts a late part, a part being read is
/// never freed, CancelVideo, a second 180 and QueueVideo end a cutscene at once with its characters given back, pausing during the first
/// part's read doesn't queue it again, and nothing is skippable. The patch keeps the executable's CRC the retail one's (a word of its
/// code balances it), so PCSX2's settings of the game still apply. The decomp's tt-lab branch has the same in C++ (TT_LAB_CUTSCENES)
/// </summary>
internal static class CutscenePatch
{
    public const string ResourceName = "TT_Lab.Tools.Pcsx2.CutscenePatch.json";

    private static readonly Lazy<IReadOnlyDictionary<string, ReleasePatch>> Patches = new(Load);

    internal readonly record struct PatchedWord(UInt32 Address, UInt32 Retail, UInt32 Patched);

    internal sealed record ReleasePatch(UInt32 Crc, IReadOnlyList<PatchedWord> Words);

    /// <summary>
    /// The words replaced in the release's executable
    /// </summary>
    public static ReleasePatch Of(GameRelease release)
    {
        return Patches.Value.TryGetValue(release.Name, out var patch)
            ? patch
            : throw new InvalidDataException($"The recorded cutscenes' fixes are only made for {GameRelease.Supported}, not {release.Name}");
    }

    /// <summary>
    /// Whether a folder of built files (or Play's) has recorded cutscenes, <c>CutScene\*.cts</c> in any case
    /// </summary>
    public static bool HasCutscenes(string folder)
    {
        if (!Directory.Exists(folder))
        {
            return false;
        }

        return Directory.EnumerateDirectories(folder)
            .Where(directory => string.Equals(Path.GetFileName(directory), TwinCutscene.Folder, StringComparison.OrdinalIgnoreCase))
            .SelectMany(directory => Directory.EnumerateFiles(directory))
            .Any(file => string.Equals(Path.GetExtension(file), ".cts", StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>
    /// The release of a retail executable, by its CRC, refused (an <see cref="InvalidDataException"/>) for one of no release TT Lab knows
    /// </summary>
    public static GameRelease ReleaseOf(ReadOnlySpan<byte> executable)
    {
        var crc = GameExecutable.Crc(executable);
        return GameRelease.All.FirstOrDefault(release => release.Crc == crc)
               ?? throw new InvalidDataException($"The executable (CRC {crc:X8}) isn't a retail one of {GameRelease.Supported}, the recorded cutscenes' fixes can't be put into it");
    }

    /// <summary>
    /// The release's retail executable with the fixes, of the same CRC. An executable of another CRC or other words where the fixes go is
    /// refused (an <see cref="InvalidDataException"/>)
    /// </summary>
    public static byte[] Apply(GameRelease release, ReadOnlySpan<byte> retail)
    {
        if (release.IsDevelopmentBuild)
        {
            throw new ArgumentException("The development build has the cutscenes' fixes built in", nameof(release));
        }

        var patch = Of(release);
        var crc = GameExecutable.Crc(retail);
        if (crc != release.Crc)
        {
            throw new InvalidDataException($"The executable isn't the {release.Name} release's (CRC {crc:X8}, it's {release.Crc:X8}), the recorded cutscenes' fixes can't be put into it");
        }

        var patched = retail.ToArray();
        foreach (var word in patch.Words)
        {
            var at = patched.AsSpan(GameExecutable.FileOffset(patched, word.Address), 4);
            if (BinaryPrimitives.ReadUInt32LittleEndian(at) != word.Retail)
            {
                throw new InvalidDataException($"The executable isn't the {release.Name} release's, it has other code at {word.Address:X}");
            }

            BinaryPrimitives.WriteUInt32LittleEndian(at, word.Patched);
        }

        if (GameExecutable.Crc(patched) != crc)
        {
            throw new InvalidDataException($"The recorded cutscenes' fixes of {release.Name} don't keep its CRC");
        }

        return patched;
    }

    /// <summary>
    /// The disc's executable with the fixes (its release by the CRC), written into the folder as the file it is on the disc when it changed:
    /// the path on the disc and the file, a replacement of the staged disc's. Builds without recorded cutscenes put nothing in its place
    /// </summary>
    public static (string DiscPath, string File) WriteFor(string discFolder, string outputFolder)
    {
        var systemCnf = DiscPath.Find(discFolder, "SYSTEM.CNF") ?? throw new FileNotFoundException($"The disc folder {discFolder} has no SYSTEM.CNF");
        var (name, _) = GameRelease.ReadSystemCnf(File.ReadAllText(systemCnf));
        var executable = DiscPath.Find(discFolder, name) ?? throw new FileNotFoundException($"The disc folder {discFolder} has no {name}");
        var retail = File.ReadAllBytes(executable);
        var patched = Apply(ReleaseOf(retail), retail);
        var output = Path.Combine(outputFolder, name);
        if (!File.Exists(output) || !File.ReadAllBytes(output).AsSpan().SequenceEqual(patched))
        {
            // A new file: the last one may be hard linked into the staged disc
            Directory.CreateDirectory(outputFolder);
            var temporary = output + ".tmp";
            File.WriteAllBytes(temporary, patched);
            File.Move(temporary, output, true);
        }

        return (name, output);
    }

    /// <summary>
    /// What a PS2 image puts in place of the disc's files (a path on the disc to the file): the replacements given, and when the built files
    /// have recorded cutscenes and nothing replaces the disc's executable (the engine's or an engine mod's has the fixes of its own commit),
    /// the disc's executable with the fixes, written into an <c>executable</c> folder next to the staged disc
    /// </summary>
    public static IReadOnlyDictionary<string, string> ForImage(string discFolder, string filesFolder, string stagingFolder, IReadOnlyDictionary<string, string>? replacements)
    {
        replacements ??= new Dictionary<string, string>();
        if (!HasCutscenes(filesFolder))
        {
            return replacements;
        }

        var systemCnf = DiscPath.Find(discFolder, "SYSTEM.CNF") ?? throw new FileNotFoundException($"The disc folder {discFolder} has no SYSTEM.CNF");
        var (name, _) = GameRelease.ReadSystemCnf(File.ReadAllText(systemCnf));
        if (replacements.Keys.Any(path => string.Equals(path.Replace('\\', '/').TrimStart('/'), name, StringComparison.OrdinalIgnoreCase)))
        {
            return replacements;
        }

        var (discPath, file) = WriteFor(discFolder, Path.Combine(Path.GetDirectoryName(Path.GetFullPath(stagingFolder))!, "executable"));
        Log.WriteLine($"The disc's {discPath} gets the recorded cutscenes' fixes");
        return new Dictionary<string, string>(replacements) { [discPath] = file };
    }

    private static IReadOnlyDictionary<string, ReleasePatch> Load()
    {
        using var stream = typeof(CutscenePatch).Assembly.GetManifestResourceStream(ResourceName)
                           ?? throw new InvalidOperationException($"TT Lab.Core has no {ResourceName}");
        using var document = JsonDocument.Parse(stream);
        var patches = new Dictionary<string, ReleasePatch>();
        foreach (var release in document.RootElement.GetProperty("Releases").EnumerateArray())
        {
            var words = release.GetProperty("Words").EnumerateArray()
                .Select(word => new PatchedWord(Hex(word[0]), Hex(word[1]), Hex(word[2])))
                .ToList();
            patches[release.GetProperty("Release").GetString()!] = new ReleasePatch(Hex(release.GetProperty("Crc")), words);
        }

        return patches;
    }

    private static UInt32 Hex(JsonElement element) => UInt32.Parse(element.GetString()!, NumberStyles.HexNumber, CultureInfo.InvariantCulture);
}
