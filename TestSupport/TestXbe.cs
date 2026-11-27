using System.Buffers.Binary;
using System.Text;
using TT_Lab.Discs;
using TT_Lab.Tools.Xbox;

namespace TT_Lab.Tests.Support;

/// <summary>
/// Made-up Xbox executables (default.xbe): headers of a certificate and one section, .text, whose digest is its bytes'
/// </summary>
internal static class TestXbe
{
    private const uint BaseAddress = 0x10000;
    private const int Certificate = 0x200;
    private const int SectionHeaders = 0x400;
    private const int SectionName = 0x480;
    private const int HeadersLength = 0x1000;

    /// <summary>
    /// Where the section's digest is in the executables made here
    /// </summary>
    public const int DigestOffset = SectionHeaders + 0x24;

    /// <summary>
    /// An executable of the certificate with a .text at the address, raw offset and size given, of the bytes given (at its addresses),
    /// 0xCC elsewhere
    /// </summary>
    public static byte[] Make(uint regions, uint version, uint textAddress, uint textOffset, uint textSize, IEnumerable<(uint Address, byte[] Bytes)>? code = null,
        uint titleId = XbeCertificate.TwinsanityTitleId)
    {
        var bytes = new byte[Math.Max(HeadersLength, textOffset + textSize)];
        bytes.AsSpan(HeadersLength).Fill(0xCC);
        "XBEH"u8.CopyTo(bytes);
        Word(bytes, 0x104, BaseAddress);
        Word(bytes, 0x108, HeadersLength);
        Word(bytes, 0x118, BaseAddress + Certificate);
        Word(bytes, 0x11C, 1);
        Word(bytes, 0x120, BaseAddress + SectionHeaders);
        Word(bytes, Certificate, 0x1D0);
        Word(bytes, Certificate + 8, titleId);
        Encoding.Unicode.GetBytes("Crash Twinsanity").CopyTo(bytes, Certificate + 0xC);
        Word(bytes, Certificate + 0xA0, regions);
        Word(bytes, Certificate + 0xAC, version);
        Word(bytes, SectionHeaders, 0x16);
        Word(bytes, SectionHeaders + 4, textAddress);
        Word(bytes, SectionHeaders + 8, textSize);
        Word(bytes, SectionHeaders + 0xC, textOffset);
        Word(bytes, SectionHeaders + 0x10, textSize);
        Word(bytes, SectionHeaders + 0x14, BaseAddress + SectionName);
        ".text\0"u8.CopyTo(bytes.AsSpan(SectionName));
        foreach (var (address, content) in code ?? [])
        {
            content.CopyTo(bytes.AsSpan((int)(address - textAddress + textOffset)));
        }

        XboxCutscenePatch.DigestOf(bytes.AsSpan((int)textOffset, (int)textSize)).CopyTo(bytes.AsSpan(DigestOffset));
        return bytes;
    }

    /// <summary>
    /// A release's executable as far as the recorded cutscenes' fixes (XboxCutscenePatch) read it: its certificate, its .text where the
    /// release has it and the release's bytes where the fixes go
    /// </summary>
    public static byte[] CutsceneRetail(string release)
    {
        var patch = XboxCutscenePatch.Of(release);
        return Make(patch.Regions, patch.Version, patch.Address, patch.Offset, patch.Size, patch.Bytes.Select(bytes => (bytes.Address, bytes.Retail)));
    }

    /// <summary>
    /// The digest an executable made here has in its section's header
    /// </summary>
    public static byte[] DigestOf(byte[] xbe) => xbe.AsSpan(DigestOffset, 20).ToArray();

    private static void Word(byte[] bytes, int offset, uint value) => BinaryPrimitives.WriteUInt32LittleEndian(bytes.AsSpan(offset), value);
}
