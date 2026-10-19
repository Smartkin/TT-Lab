using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using SkiaSharp;
using TT_Lab.Discs;
using TT_Lab.Libraries;

namespace TT_Lab.ModManager;

// --self-test, what CI runs on the published executable of each system without a display: the native libraries players' machines have to
// load (SkiaSharp and HarfBuzzSharp, which Avalonia draws with, and PS2ImageMaker), a tiny PS2 ISO and an Xbox (XDVDFS) image written and
// read back with the core's readers. 0 when everything works, 1 otherwise, every check on the output
internal static class SelfTest
{
    private static readonly (string Path, byte[] Content)[] Files =
    [
        ("SYSTEM.CNF", Encoding.ASCII.GetBytes("BOOT2 = cdrom0:\\SLES_525.68;1\r\nVER = 1.01\r\nVMODE = PAL\r\n")),
        ("Crash6/Crash.BH", Enumerable.Range(0, 300).Select(i => (byte)i).ToArray()),
        ("Startup/Default.rm2", Enumerable.Range(0, 5000).Select(i => (byte)(i * 7)).ToArray())
    ];

    public static int Run(TextWriter output)
    {
        var folder = Path.Combine(Path.GetTempPath(), $"tt-lab-modmanager-self-test-{Guid.NewGuid():N}");
        var failed = 0;
        try
        {
            var disc = Path.Combine(folder, "disc");
            foreach (var (path, content) in Files)
            {
                var file = Path.Combine(disc, path.Replace('/', Path.DirectorySeparatorChar));
                Directory.CreateDirectory(Path.GetDirectoryName(file)!);
                File.WriteAllBytes(file, content);
            }

            failed += Check(output, "SkiaSharp draws and encodes a PNG", () =>
            {
                using var bitmap = new SKBitmap(8, 8);
                bitmap.Erase(SKColors.Orange);
                using var png = bitmap.Encode(SKEncodedImageFormat.Png, 100);
                return png.Size > 0 ? null : "the PNG is empty";
            });
            failed += Check(output, "HarfBuzzSharp shapes text", () =>
            {
                using var buffer = new HarfBuzzSharp.Buffer();
                buffer.AddUtf8("TT Lab");
                return buffer.Length == 6 ? null : $"the buffer has {buffer.Length} glyphs";
            });
            failed += Check(output, "PS2ImageMaker writes a PS2 ISO the ISO 9660 reader reads back", () =>
            {
                var image = Path.Combine(folder, "ps2.iso");
                MakePs2Image(disc, image);
                return ReadBack(image, "ISO 9660 image");
            });
            failed += Check(output, "XboxImageMaker writes an XDVDFS image the XDVDFS reader reads back", () =>
            {
                var image = Path.Combine(folder, "xbox.iso");
                XboxImageMaker.Make(disc, image);
                return ReadBack(image, "XDVDFS image");
            });
        }
        finally
        {
            try
            {
                Directory.Delete(folder, true);
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
            {
                output.WriteLine($"Couldn't delete {folder}: {exception.Message}");
            }
        }

        output.WriteLine(failed == 0 ? "Self-test passed" : $"Self-test failed: {failed} check{(failed > 1 ? "s" : "")}");
        return failed == 0 ? 0 : 1;
    }

    // A check that says why it failed, or throws
    private static int Check(TextWriter output, string what, Func<string?> check)
    {
        try
        {
            if (check() is { } why)
            {
                output.WriteLine($"FAIL {what}: {why}");
                return 1;
            }

            output.WriteLine($"ok   {what}");
            return 0;
        }
        catch (Exception exception)
        {
            output.WriteLine($"FAIL {what}: {exception.GetType().Name}: {exception.Message}");
            return 1;
        }
    }

    // The native packer's one packing, polled until it's done
    private static void MakePs2Image(string folder, string image)
    {
        var progress = Ps2ImageMaker.StartPacking(folder, image);
        var waited = TimeSpan.Zero;
        while (!progress.Finished && progress.ProgressS != Ps2ImageMaker.ProgressState.Failed)
        {
            if (waited > TimeSpan.FromMinutes(1))
            {
                throw new TimeoutException("PS2ImageMaker didn't finish in a minute");
            }

            Thread.Sleep(50);
            waited += TimeSpan.FromMilliseconds(50);
            progress = Ps2ImageMaker.PollProgress();
        }

        if (progress.ProgressS == Ps2ImageMaker.ProgressState.Failed)
        {
            throw new IOException($"PS2ImageMaker failed at {progress.File}");
        }
    }

    // The image read with the core's readers has the files written into it, whatever their case
    private static string? ReadBack(string image, string kind)
    {
        using var disc = DiscSource.Open(image);
        if (disc.Kind != kind)
        {
            return $"it's read as {disc.Kind}";
        }

        var problems = new List<string>();
        foreach (var (path, content) in Files)
        {
            if (disc.Find(path) is not { } entry)
            {
                problems.Add($"{path} isn't in it");
                continue;
            }

            using var stream = disc.Open(entry);
            using var bytes = new MemoryStream();
            stream.CopyTo(bytes);
            if (!bytes.ToArray().AsSpan().SequenceEqual(content))
            {
                problems.Add($"{path} isn't what was written");
            }
        }

        return problems.Count == 0 ? null : string.Join(", ", problems);
    }
}
