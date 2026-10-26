using System;
using System.IO;
using System.Reactive.Disposables;
using System.Security.Cryptography;
using System.Threading;
using Newtonsoft.Json.Linq;
using TT_Lab.Discs;
using TT_Lab.Mods;

namespace TT_Lab.Tools.Engine;

// How far adding the engine sources got: Splitting until the split and the editor files are done, Complete once the folder builds
internal enum EngineSetupState
{
    Splitting,
    Complete
}

// <project>/engine/engine.json, TT Lab's own file of the engine folder (never an engine change: IgnoreRules leaves it out of source patches):
// the decomp's commit the sources are of and its tree hash (none for a commit TT Lab has no pin of), the development build's contract it
// keeps, the release and its executable the split is made of, the engine mod the folder was made from, the TT Lab that added it and how far
// that got. A newer TT Lab never changes its base commit
internal sealed record EngineInfo
{
    public const string FileName = "engine.json";
    public const int CurrentFormat = 1;

    public int Format { get; init; } = CurrentFormat;

    public string Repository { get; init; } = EngineManifest.DefaultRepository;

    public required string BaseCommit { get; init; }

    public string? BaseTreeSha256 { get; init; }

    public int ContractVersion { get; init; } = 1;

    // A release ID (DiscRelease)
    public string Release { get; init; } = DiscRelease.Ps2Pal101;

    public required EngineRetailExecutable RetailExecutable { get; init; }

    public EngineBase? BasedOn { get; init; }

    public string AddedWith { get; init; } = ModManifest.CurrentTtLab.ToString();

    public EngineSetupState Setup { get; init; } = EngineSetupState.Splitting;

    // An InvalidDataException saying what's wrong with the file, a newer format refused
    public static EngineInfo Read(string path)
    {
        var json = StrictJson.Parse(File.ReadAllText(path), FileName);
        var format = json.Int32("Format");
        if (format > CurrentFormat)
        {
            throw new InvalidDataException($"{FileName} is of format {format}, made by a newer TT Lab (this one reads {CurrentFormat})");
        }

        var retail = json.Object("RetailExecutable");
        var basedOn = json.OptionalObject("BasedOn");
        var setup = json.String("Setup");
        var info = new EngineInfo
        {
            Format = format,
            Repository = json.String("Repository"),
            BaseCommit = json.String("BaseCommit"),
            BaseTreeSha256 = json.OptionalString("BaseTreeSha256"),
            ContractVersion = json.Int32("ContractVersion"),
            Release = json.String("Release"),
            RetailExecutable = new EngineRetailExecutable(retail.String("Name"), retail.Integer("Size"), retail.String("Sha1"), retail.String("Sha256")),
            BasedOn = basedOn == null ? null : new EngineBase(basedOn.String("Id"), basedOn.String("Version"), basedOn.String("SourcePatchSha256")),
            AddedWith = json.String("AddedWith"),
            Setup = Enum.TryParse<EngineSetupState>(setup, false, out var state) && Enum.IsDefined(state)
                ? state
                : throw new InvalidDataException($"{FileName}'s Setup is {setup}, not {EngineSetupState.Splitting} or {EngineSetupState.Complete}")
        };
        retail.End();
        basedOn?.End();
        json.End();
        return info;
    }

    // Written next to it and moved into place, indented with LF: the same info is the same bytes
    public void Write(string path)
    {
        var json = new JObject
        {
            ["Format"] = Format,
            ["Repository"] = Repository,
            ["BaseCommit"] = BaseCommit,
            ["BaseTreeSha256"] = BaseTreeSha256,
            ["ContractVersion"] = ContractVersion,
            ["Release"] = Release,
            ["RetailExecutable"] = new JObject
            {
                ["Name"] = RetailExecutable.Name,
                ["Size"] = RetailExecutable.Size,
                ["Sha1"] = RetailExecutable.Sha1,
                ["Sha256"] = RetailExecutable.Sha256
            },
            ["BasedOn"] = BasedOn == null
                ? JValue.CreateNull()
                : new JObject { ["Id"] = BasedOn.Id, ["Version"] = BasedOn.Version, ["SourcePatchSha256"] = BasedOn.SourcePatchSha256 },
            ["AddedWith"] = AddedWith,
            ["Setup"] = Setup.ToString()
        };
        var temporary = path + ".tmp";
        File.WriteAllBytes(temporary, StrictJson.Bytes(json));
        File.Move(temporary, path, true);
    }
}

// The PAL 1.01 retail executable engine sources are split from: the decomp's split, its symbols and its matching build are made of this file
// alone (Q14: the project's own disc's). Tests give a made-up one (Use)
internal static class RetailExecutables
{
    public const string PalName = "SLES_525.68";

    private static readonly EngineRetailExecutable Retail = new(PalName, 2152836, "d41b8d53f733f930cf03d8ea944bec24429fe57c",
        "7a609bb3ac32c4ef42129088902c4cf8aa05cf9cb62845e121764e32d2cedc1d");

    private static readonly AsyncLocal<EngineRetailExecutable?> Override = new();

    public static EngineRetailExecutable Pal => Override.Value ?? Retail;

    internal static IDisposable Use(EngineRetailExecutable pal)
    {
        var before = Override.Value;
        Override.Value = pal;
        return Disposable.Create(() => Override.Value = before);
    }

    // The file's size and hashes, what engine.json records of it
    public static EngineRetailExecutable Of(string path)
    {
        var bytes = File.ReadAllBytes(path);
        return new EngineRetailExecutable(Path.GetFileName(path), bytes.LongLength, Convert.ToHexString(SHA1.HashData(bytes)).ToLowerInvariant(),
            Convert.ToHexString(SHA256.HashData(bytes)).ToLowerInvariant());
    }

    // Why the file isn't the PAL 1.01 retail executable, none when it is
    public static string? WhyNotPal(string path)
    {
        if (!File.Exists(path))
        {
            return $"there's no {Path.GetFileName(path)}";
        }

        var file = Of(path);
        var pal = Pal;
        return file.Size == pal.Size && string.Equals(file.Sha1, pal.Sha1, StringComparison.OrdinalIgnoreCase)
            ? null
            : $"{Path.GetFileName(path)} isn't the PAL 1.01 retail executable (its SHA-1 is {file.Sha1}, the retail one's {pal.Sha1})";
    }
}
