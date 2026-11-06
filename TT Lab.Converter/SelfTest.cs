using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using SkiaSharp;
using TT_Lab.Converter.Converting;
using TT_Lab.Util;

namespace TT_Lab.Converter;

// --self-test, what CI runs on the published executable of each system without a display: every assembly the core and TwinTech reference, SkiaSharp
// encoding a PNG, a second of noise encoded as an OGG and read back through its headers, and twinpss found. 0 when everything works, 1 otherwise,
// every check on the output
internal static class SelfTest
{
    public static int Run(TextWriter output, string? twinpss = null)
    {
        var failed = 0;
        failed += Check(output, "every assembly TT Lab.Core and TwinTech reference loads",
            () => ReferencedAssemblies.NotLoading() is { Count: > 0 } missing ? string.Join("; ", missing) : null);
        failed += Check(output, "SkiaSharp draws and encodes a PNG", () =>
        {
            using var bitmap = new SKBitmap(8, 8);
            bitmap.Erase(SKColors.Orange);
            using var png = bitmap.Encode(SKEncodedImageFormat.Png, 100);
            return png.Size > 0 ? null : "the PNG is empty";
        });
        failed += Check(output, "an OGG encodes a second of noise and reads back through its headers", () =>
        {
            const int rate = 32000;
            var random = new Random(1);
            var noise = Enumerable.Range(0, rate).Select(_ => (short)random.Next(short.MinValue, short.MaxValue)).ToArray();
            var header = OggFiles.Read(OggFiles.Encode([noise, noise], rate, 100, 1100, 1));
            return header is { Channels: 2, SampleRate: rate, Samples: rate } && header.Comments.GetValueOrDefault(OggFiles.LoopLengthTag) == "1000"
                ? null
                : $"it reads back as {header.Channels} channels of {header.SampleRate} Hz, {header.Samples} samples";
        });
        failed += Check(output, "twinpss is there", () => TwinpssProblem(output, twinpss));
        output.WriteLine(failed == 0 ? "Self-test passed" : $"Self-test failed: {failed} check{(failed > 1 ? "s" : "")}");
        return failed == 0 ? 0 : 1;
    }

    // Found is what the program needs of it to start: a release of it without --export (which CI fetches until there's one that has it) is told
    private static string? TwinpssProblem(TextWriter output, string? twinpss)
    {
        var tool = VideoConverter.FindTool(twinpss);
        if (tool == null || !File.Exists(tool))
        {
            return tool == null ? "tools/twinpss has none" : $"{tool} isn't there";
        }

        if (VideoConverter.WhyNotAsync(tool).GetAwaiter().GetResult() is { } why)
        {
            output.WriteLine($"note {why}");
        }

        return null;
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
}
