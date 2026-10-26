using System;
using System.Buffers.Binary;
using System.IO;
using System.Text;

namespace TT_Lab.Discs;

// An Xbox executable's (default.xbe's) certificate: the game's title ID and name, the regions it plays in and its version, what tells the
// Xbox releases of a game apart. The header ("XBEH") has the image's base address at 0x104 and the certificate's at 0x118, the certificate
// its title ID at 8, the title's name (40 UTF-16 characters) at 0xC, the regions at 0xA0, the disc's number at 0xA8 and the version at 0xAC
internal sealed record XbeCertificate(UInt32 TitleId, string TitleName, UInt32 Regions, UInt32 DiscNumber, UInt32 Version)
{
    // Crash Twinsanity's
    public const UInt32 TwinsanityTitleId = 0x56550036;

    private const int CertificateLength = 0xB0;
    private const int MostHeaderBytes = 1 << 20;

    public static XbeCertificate Read(Stream xbe)
    {
        var header = new byte[Math.Min(MostHeaderBytes, Math.Max(0, xbe.CanSeek ? xbe.Length - xbe.Position : MostHeaderBytes))];
        var read = xbe.ReadAtLeast(header, header.Length, false);
        return Read(header.AsSpan(0, read));
    }

    public static XbeCertificate Read(ReadOnlySpan<byte> header)
    {
        if (header.Length < 0x11C || !header.StartsWith("XBEH"u8))
        {
            throw new InvalidDataException("The executable isn't an Xbox executable (XBE)");
        }

        var baseAddress = BinaryPrimitives.ReadUInt32LittleEndian(header[0x104..]);
        var certificateAddress = BinaryPrimitives.ReadUInt32LittleEndian(header[0x118..]);
        var offset = (long)certificateAddress - baseAddress;
        if (certificateAddress < baseAddress || offset > header.Length - CertificateLength)
        {
            throw new InvalidDataException("The Xbox executable's certificate isn't within its headers");
        }

        var certificate = header.Slice((int)offset, CertificateLength);
        var name = Encoding.Unicode.GetString(certificate.Slice(0xC, 80));
        var end = name.IndexOf('\0');
        return new XbeCertificate(BinaryPrimitives.ReadUInt32LittleEndian(certificate[8..]), end >= 0 ? name[..end] : name,
            BinaryPrimitives.ReadUInt32LittleEndian(certificate[0xA0..]), BinaryPrimitives.ReadUInt32LittleEndian(certificate[0xA8..]),
            BinaryPrimitives.ReadUInt32LittleEndian(certificate[0xAC..]));
    }
}
