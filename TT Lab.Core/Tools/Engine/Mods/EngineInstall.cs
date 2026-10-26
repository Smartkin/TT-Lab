using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using TT_Lab.Discs;
using TT_Lab.Mods;
using TT_Lab.Patching;
using TT_Lab.Tools.Engine.Patches;
using TT_Lab.Tools.Pcsx2;

namespace TT_Lab.Tools.Engine.Mods;

// What installing an engine mod's changes takes (the decomp design's 5.3): its files checked against its manifest's section (Verify) and the
// player's executable patched into the mod's (BuildExecutable). The ModManager's installs and a TT Lab project that depends on an engine mod
// without engine sources of its own (its Build ISO) go through it
public static class EngineInstall
{
    // What the source patch is read up to
    private const long MostSourcePatchBytes = 64L << 20;

    // What's wrong with an engine mod's files, none when they're the ones its section names: a format this TT Lab reads, every file of its SHA-256,
    // the source patch of as many files as it says, and the binary patch made on the retail executable the section names, giving the
    // executable it names. openModFile opens a file of the mod's package by its entry, none when the mod lacks it
    public static IReadOnlyList<string> Verify(string modName, EngineManifest engine, Func<string, Stream?> openModFile)
    {
        var problems = new List<string>();
        var name = $"{modName}'s engine changes";
        if (engine.Format > EngineManifest.CurrentFormat)
        {
            problems.Add($"{name} are of format {engine.Format}, made by a newer TT Lab (this one reads {EngineManifest.CurrentFormat})");
            return problems;
        }

        if (engine.BinaryPatch.Format != EngineManifest.BinaryPatchFormat)
        {
            problems.Add($"{name}' binary patch is of the format {engine.BinaryPatch.Format}, this TT Lab reads {EngineManifest.BinaryPatchFormat}");
            return problems;
        }

        var files = new List<(string Entry, string Sha256)> { (engine.SourcePatch.File, engine.SourcePatch.Sha256), (engine.BinaryPatch.File, engine.BinaryPatch.Sha256) };
        if (engine.AgentLab is { } agentLab)
        {
            files.Add((agentLab.File, agentLab.Sha256));
        }

        foreach (var (entry, sha256) in files)
        {
            using var stream = openModFile(entry);
            if (stream == null)
            {
                problems.Add($"{modName} has no {entry}, which its engine changes name");
                continue;
            }

            if (!string.Equals(Convert.ToHexString(SHA256.HashData(stream)), sha256, StringComparison.OrdinalIgnoreCase))
            {
                problems.Add($"{modName}'s {entry} isn't the one its manifest names (its SHA-256 differs)");
            }
        }

        if (problems.Count > 0)
        {
            return problems;
        }

        using (var patch = openModFile(engine.SourcePatch.File)!)
        {
            try
            {
                var text = ReadText(patch, MostSourcePatchBytes);
                var changed = SourcePatch.Summary(text).Count;
                if (changed != engine.SourcePatch.Files)
                {
                    problems.Add($"{modName}'s {engine.SourcePatch.File} changes {changed} files, its manifest says {engine.SourcePatch.Files}");
                }
            }
            catch (Exception exception) when (exception is SourcePatchException or InvalidDataException or DecoderFallbackException)
            {
                problems.Add($"{modName}'s {engine.SourcePatch.File} isn't a source patch TT Lab reads: {exception.Message}");
            }
        }

        using (var binary = openModFile(engine.BinaryPatch.File)!)
        {
            try
            {
                var info = BinaryPatch.Info(binary);
                if (!string.Equals(info.SourceSha256, engine.RetailExecutable.Sha256, StringComparison.OrdinalIgnoreCase) || info.SourceLength != engine.RetailExecutable.Size)
                {
                    problems.Add($"{modName}'s {engine.BinaryPatch.File} is made on another executable than the {engine.RetailExecutable.Name} its manifest names");
                }

                if (!string.Equals(info.TargetSha256, engine.Executable.Sha256, StringComparison.OrdinalIgnoreCase) || info.TargetLength != engine.Executable.Size)
                {
                    problems.Add($"{modName}'s {engine.BinaryPatch.File} makes another executable than the one its manifest names");
                }
            }
            catch (InvalidDataException exception)
            {
                problems.Add($"{modName}'s {engine.BinaryPatch.File} isn't a binary patch TT Lab reads: {exception.Message}");
            }
        }

        return problems;
    }

    // The mod's executable of the player's: the PAL 1.01 retail executable the changes are made on (its size and SHA-1), the patch applied
    // and what it makes checked by the section's size and SHA-256; an InvalidDataException saying what's wrong for the player
    public static byte[] BuildExecutable(string modName, EngineManifest engine, Stream binaryPatch, ReadOnlySpan<byte> playerExecutable)
    {
        var retail = engine.RetailExecutable;
        if (playerExecutable.Length != retail.Size || !string.Equals(Convert.ToHexString(SHA1.HashData(playerExecutable)), retail.Sha1, StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidDataException($"{modName}'s engine changes install on {DiscRelease.NameOf(engine.Release)} ({Shown(retail.Name)}) only; this disc's " +
                                           $"{retail.Name} {WhatItIs(playerExecutable)}");
        }

        byte[] built;
        using (var target = new MemoryStream())
        {
            try
            {
                BinaryPatch.Apply(playerExecutable, binaryPatch, target);
            }
            catch (InvalidDataException exception)
            {
                throw new InvalidDataException($"{modName}'s engine patch can't be applied: {exception.Message}", exception);
            }

            built = target.ToArray();
        }

        if (built.LongLength != engine.Executable.Size || !string.Equals(Convert.ToHexString(SHA256.HashData(built)), engine.Executable.Sha256, StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidDataException($"{modName}'s engine patch makes another executable than the one it was built of");
        }

        return built;
    }

    // What an executable that isn't the retail one is: another release's (by its CRC), or a changed one
    private static string WhatItIs(ReadOnlySpan<byte> executable)
    {
        if (executable.Length >= 4)
        {
            var crc = GameExecutable.Crc(executable);
            if (GameRelease.All.FirstOrDefault(release => release.Crc == crc) is { } release)
            {
                return release == GameRelease.Pal ? "is PAL 1.01's of other bytes (a modified disc or a bad dump)" : $"is {release.Name}'s";
            }
        }

        return "is of no release TT Lab knows";
    }

    // SLES_525.68 as the release names it, SLES-52568
    private static string Shown(string executable) => executable.Replace('_', '-').Replace(".", string.Empty);

    private static string ReadText(Stream stream, long mostBytes)
    {
        using var bytes = new MemoryStream();
        var buffer = new byte[81920];
        int read;
        while ((read = stream.Read(buffer, 0, buffer.Length)) > 0)
        {
            if (bytes.Length + read > mostBytes)
            {
                throw new InvalidDataException($"it's past {mostBytes >> 20} MB");
            }

            bytes.Write(buffer, 0, read);
        }

        return new UTF8Encoding(false, true).GetString(bytes.GetBuffer(), 0, (int)bytes.Length);
    }
}
