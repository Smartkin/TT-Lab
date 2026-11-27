using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using TT_Lab.Discs;
using TT_Lab.Tools.Pcsx2;

namespace TT_Lab.Tools.Xbox;

/// <summary>
/// The recorded cutscenes' fixes in an Xbox release's default.xbe, what an Xbox build with <c>CutScene\*.cts</c> files plays them with: the
/// PS2 releases' fixes (<see cref="CutscenePatch"/>) in x86 (scripts/cutscene_patch: cutscenes_xbox.s, assembled for each release by
/// make_xbox_cutscene_patch.py into the embedded XboxCutscenePatch.json, the bytes it replaces in .text and what they were). The patched
/// section gets its digest again (the SHA-1 of its size and bytes, what the kernel's loader checks); the header's signature can't be made
/// again, so the XBE runs where unsigned code does: xemu with a BIOS that skips the check (Complex 4627), a modified console
/// </summary>
internal static class XboxCutscenePatch
{
    public const string ResourceName = "TT_Lab.Tools.Xbox.XboxCutscenePatch.json";
    public const string Executable = "default.xbe";

    // The XBE header: the base address, the section headers' count and address; a section header's address, raw offset and size, its
    // name's address and its digest
    private const int BaseAddressField = 0x104;
    private const int SectionCountField = 0x11C;
    private const int SectionHeadersField = 0x120;
    private const int SectionHeaderLength = 0x38;
    private const int MostSections = 64;
    private const int DigestField = 0x24;

    private static readonly Lazy<IReadOnlyList<ReleasePatch>> Patches = new(Load);

    internal sealed record PatchedBytes(UInt32 Address, byte[] Retail, byte[] Patched);

    /// <summary>
    /// A release's fixes: its ID and name (<see cref="DiscRelease"/>'s), the certificate's regions and version it's told by, the section the
    /// bytes are in (its address, raw offset and size) and the bytes replaced there
    /// </summary>
    internal sealed record ReleasePatch(string Release, string Name, UInt32 Regions, UInt32 Version, string Section, UInt32 Address, UInt32 Offset, UInt32 Size,
        IReadOnlyList<PatchedBytes> Bytes);

    public static IReadOnlyList<ReleasePatch> Releases => Patches.Value;

    /// <summary>
    /// The fixes of a release by its ID, refused (an <see cref="InvalidDataException"/>) for a release they aren't made for
    /// </summary>
    public static ReleasePatch Of(string release)
    {
        return Releases.FirstOrDefault(patch => patch.Release == release)
               ?? throw new InvalidDataException($"The recorded cutscenes' fixes are only made for {Supported}, not {DiscRelease.NameOf(release)}");
    }

    /// <summary>
    /// The release of an Xbox executable by its certificate, refused (an <see cref="InvalidDataException"/>) for one of no release TT Lab
    /// knows
    /// </summary>
    public static ReleasePatch ReleaseOf(ReadOnlySpan<byte> xbe)
    {
        var certificate = XbeCertificate.Read(xbe);
        var patch = certificate.TitleId == XbeCertificate.TwinsanityTitleId
            ? Releases.FirstOrDefault(known => known.Regions == certificate.Regions && known.Version == certificate.Version)
            : null;
        return patch ?? throw new InvalidDataException($"The Xbox executable ({certificate.TitleName}, title {certificate.TitleId:X8}, regions {certificate.Regions:X}, " +
                                                       $"version {certificate.Version:X8}) isn't a retail one of {Supported}, the recorded cutscenes' fixes can't be put into it");
    }

    /// <summary>
    /// The retail executable with the fixes, its release by the certificate and its section's digest made again. An executable of no known
    /// release, or of other code where the fixes go, is refused (an <see cref="InvalidDataException"/>)
    /// </summary>
    public static byte[] Apply(ReadOnlySpan<byte> retail)
    {
        var patch = ReleaseOf(retail);
        var header = SectionHeaderOf(retail, patch.Section);
        if (Word(retail, header + 4) != patch.Address || Word(retail, header + 0xC) != patch.Offset || Word(retail, header + 0x10) != patch.Size ||
            (long)patch.Offset + patch.Size > retail.Length)
        {
            throw new InvalidDataException($"The executable isn't the {patch.Name} release's, its {patch.Section} isn't where the release has it");
        }

        var patched = retail.ToArray();
        foreach (var bytes in patch.Bytes)
        {
            var at = patched.AsSpan((int)(bytes.Address - patch.Address + patch.Offset), bytes.Retail.Length);
            if (!at.SequenceEqual(bytes.Retail))
            {
                throw new InvalidDataException($"The executable isn't the {patch.Name} release's, it has other code at {bytes.Address:X}");
            }

            bytes.Patched.CopyTo(at);
        }

        DigestOf(patched.AsSpan((int)patch.Offset, (int)patch.Size)).CopyTo(patched.AsSpan(header + DigestField));
        return patched;
    }

    /// <summary>
    /// What an XBE's loader checks a section by: the SHA-1 of its raw size (a word) and its raw bytes
    /// </summary>
    public static byte[] DigestOf(ReadOnlySpan<byte> section)
    {
        var bytes = new byte[4 + section.Length];
        BinaryPrimitives.WriteInt32LittleEndian(bytes, section.Length);
        section.CopyTo(bytes.AsSpan(4));
        return SHA1.HashData(bytes);
    }

    /// <summary>
    /// The disc's executable with the fixes, written into the folder as the file it is on the disc when it changed: the path on the disc and
    /// the file
    /// </summary>
    public static (string DiscPath, string File) WriteFor(string discFolder, string outputFolder)
    {
        var executable = DiscPath.Find(discFolder, Executable) ?? throw new FileNotFoundException($"The disc folder {discFolder} has no {Executable}");
        var patched = Apply(File.ReadAllBytes(executable));
        var name = Path.GetFileName(executable);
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
    /// The disc's executable with the fixes when the built files have recorded cutscenes, written into an <c>executable</c> folder next to the
    /// staged game: the path on the disc and the file put there. None when the build has no cutscenes, whose game stays the retail one
    /// </summary>
    public static (string DiscPath, string File)? ForImage(string discFolder, string filesFolder, string stagingFolder)
    {
        if (!CutscenePatch.HasCutscenes(filesFolder))
        {
            return null;
        }

        var written = WriteFor(discFolder, Path.Combine(Path.GetDirectoryName(Path.GetFullPath(stagingFolder))!, "executable"));
        Log.WriteLine($"The disc's {written.DiscPath} gets the recorded cutscenes' fixes");
        return written;
    }

    private static string Supported => string.Join(" and ", Releases.Select(patch => patch.Name));

    // The offset of the named section's header, refused when the headers aren't an XBE's
    private static int SectionHeaderOf(ReadOnlySpan<byte> xbe, string name)
    {
        var baseAddress = Word(xbe, BaseAddressField);
        var count = Word(xbe, SectionCountField);
        var headers = (long)Word(xbe, SectionHeadersField) - baseAddress;
        if (count > MostSections || headers < 0 || headers + count * SectionHeaderLength > xbe.Length)
        {
            throw new InvalidDataException("The Xbox executable's section headers aren't within it");
        }

        for (var index = 0; index < count; index++)
        {
            var header = (int)headers + index * SectionHeaderLength;
            var nameAt = (long)Word(xbe, header + 0x14) - baseAddress;
            if (nameAt < 0 || nameAt >= xbe.Length)
            {
                continue;
            }

            var rest = xbe[(int)nameAt..];
            var end = rest.IndexOf((byte)0);
            if (end >= 0 && Encoding.ASCII.GetString(rest[..end]) == name)
            {
                return header;
            }
        }

        throw new InvalidDataException($"The Xbox executable has no {name} section");
    }

    private static UInt32 Word(ReadOnlySpan<byte> bytes, int offset)
    {
        if (offset < 0 || offset > bytes.Length - 4)
        {
            throw new InvalidDataException("The Xbox executable's headers are cut short");
        }

        return BinaryPrimitives.ReadUInt32LittleEndian(bytes[offset..]);
    }

    private static IReadOnlyList<ReleasePatch> Load()
    {
        using var stream = typeof(XboxCutscenePatch).Assembly.GetManifestResourceStream(ResourceName)
                           ?? throw new InvalidOperationException($"TT Lab.Core has no {ResourceName}");
        using var document = JsonDocument.Parse(stream);
        return document.RootElement.GetProperty("Releases").EnumerateArray()
            .Select(release => new ReleasePatch(release.GetProperty("Release").GetString()!, release.GetProperty("Name").GetString()!,
                Hex(release.GetProperty("Regions")), Hex(release.GetProperty("Version")), release.GetProperty("Section").GetString()!,
                Hex(release.GetProperty("Address")), Hex(release.GetProperty("Offset")), Hex(release.GetProperty("Size")),
                release.GetProperty("Patches").EnumerateArray()
                    .Select(bytes => new PatchedBytes(Hex(bytes[0]), Convert.FromHexString(bytes[1].GetString()!), Convert.FromHexString(bytes[2].GetString()!)))
                    .ToList()))
            .ToList();
    }

    private static UInt32 Hex(JsonElement element) => UInt32.Parse(element.GetString()!, NumberStyles.HexNumber, CultureInfo.InvariantCulture);
}
