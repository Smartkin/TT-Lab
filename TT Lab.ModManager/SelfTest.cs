using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using System.Threading;
using SkiaSharp;
using TT_Lab.Discs;
using TT_Lab.Libraries;
using TT_Lab.Mods;
using TT_Lab.Mods.Install;
using TT_Lab.Plugins;

namespace TT_Lab.ModManager;

// --self-test, what CI runs on the published executable of each system without a display: every assembly the core and TwinTech reference (a
// publish left the core's packages out once, TT Lab.ModManager.csproj), the native libraries players' machines have to load (SkiaSharp and
// HarfBuzzSharp, which Avalonia draws with, and PS2ImageMaker), a tiny PS2 ISO and an Xbox (XDVDFS) image written and read back with the
// core's readers, and with --plugins <folder> the core part of every plugin there (a plugin's folder or a folder of them) loaded the way an
// install loads what mods carry: put into a mod's folder, checked by its SHA-256, copied and loaded from the copy. 0 when everything works, 1
// otherwise, every check on the output
internal static class SelfTest
{
    public const string Switch = "--self-test";
    public const string PluginsSwitch = "--plugins";

    // The folder after --plugins, none without one
    public static string? PluginsOf(IReadOnlyList<string> args)
    {
        var index = args.ToList().IndexOf(PluginsSwitch);
        return index >= 0 && index + 1 < args.Count ? args[index + 1] : null;
    }

    private static readonly (string Path, byte[] Content)[] Files =
    [
        ("SYSTEM.CNF", Encoding.ASCII.GetBytes("BOOT2 = cdrom0:\\SLES_525.68;1\r\nVER = 1.01\r\nVMODE = PAL\r\n")),
        ("Crash6/Crash.BH", Enumerable.Range(0, 300).Select(i => (byte)i).ToArray()),
        ("Startup/Default.rm2", Enumerable.Range(0, 5000).Select(i => (byte)(i * 7)).ToArray())
    ];

    public static int Run(TextWriter output, string? plugins = null)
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

            failed += Check(output, "every assembly TT Lab.Core and TwinTech reference loads", () =>
            {
                var missing = new List<string>();
                foreach (var name in new[] { typeof(DiscSource).Assembly, typeof(Twinsanity.Libraries.ADPCM).Assembly }.SelectMany(assembly => assembly.GetReferencedAssemblies()))
                {
                    try
                    {
                        Assembly.Load(name);
                    }
                    catch (Exception exception) when (exception is FileNotFoundException or FileLoadException or BadImageFormatException)
                    {
                        missing.Add($"{name.Name}: {exception.Message.Trim()}");
                    }
                }

                return missing.Count == 0 ? null : string.Join("; ", missing);
            });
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
            if (plugins != null)
            {
                failed += CheckPlugins(output, plugins, folder);
            }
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

    // Every plugin of the folder carried by a mod made up for it and loaded like an install loads it (CarriedParts), into a plugins folder of
    // the self-test's own: a check each, and one that fails when the folder has no plugin
    internal static int CheckPlugins(TextWriter output, string plugins, string folder)
    {
        var found = Directory.Exists(plugins)
            ? File.Exists(Path.Combine(plugins, PluginManifest.FileName))
                ? [plugins]
                : Directory.EnumerateDirectories(plugins).Where(child => File.Exists(Path.Combine(child, PluginManifest.FileName))).Order(StringComparer.Ordinal).ToList()
            : [];
        if (found.Count == 0)
        {
            output.WriteLine($"FAIL {plugins} has no plugin");
            return 1;
        }

        var catalog = ModInstaller.PluginsOf(Path.Combine(folder, "data"));
        var failed = 0;
        foreach (var plugin in found)
        {
            failed += Check(output, $"the core part of {IdOf(plugin)} loads the way a mod carrying it loads it", () =>
            {
                var manifest = PluginManifest.Read(plugin);
                if (manifest.Core == null)
                {
                    return "it has no core part";
                }

                // A mod's folder carrying the part as an export writes it: plugins/<id>/ of the core part's plugin.json and core/
                var mod = Path.Combine(folder, "mods", manifest.Id);
                var part = ModPlugin.FolderOf(manifest.Id);
                var carried = Path.Combine(mod, part.Replace('/', Path.DirectorySeparatorChar));
                Directory.CreateDirectory(carried);
                File.WriteAllBytes(Path.Combine(carried, PluginManifest.FileName), manifest.CorePartBytes());
                PluginPackage.CopyFolder(Path.Combine(plugin, PluginManifest.CoreFolder), Path.Combine(carried, PluginManifest.CoreFolder));
                var entry = CarriedParts.Prepare(catalog, mod, new ModPlugin(manifest.Id, manifest.Version, manifest.PluginApi, part,
                    PluginPackage.CorePartSha256Of(plugin, manifest)), ["the self-test"]);
                return entry.State == PluginState.Loaded ? null : $"{entry.State}: {entry.Reason}";
            });
        }

        return failed;
    }

    // The plugin's ID, its folder's name when its manifest doesn't read (its check says why)
    private static string IdOf(string plugin)
    {
        try
        {
            return PluginManifest.Read(plugin).Id;
        }
        catch (Exception exception) when (exception is InvalidDataException or IOException or UnauthorizedAccessException)
        {
            return Path.GetFileName(plugin);
        }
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
