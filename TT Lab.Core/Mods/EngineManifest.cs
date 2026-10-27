using System.Collections.Generic;
using System.Linq;
using Newtonsoft.Json.Linq;

namespace TT_Lab.Mods;

// A mod's engine changes (its manifest's Engine): the decomp's commit they're made on and its tree's hash, the release they install on (an
// ID, the PAL release's executable alone has engine changes), the retail executable and the one built, the source patch of the engine folder
// against the base commit, the binary patch of the built executable against the retail one (Patching.BinaryPatch's TTLXPAT1), the commands
// and conditions the engine adds, and the engine mod they're built on
internal sealed class EngineManifest
{
    public const int CurrentFormat = 1;
    public const string DefaultRepository = "Smartkin/twinsanity-reversed";
    public const string SourcePatchFile = "engine/source.patch";
    public const string AgentLabFile = "engine/agentlab.json";
    public const string BinaryPatchFormat = Patching.BinaryPatch.FormatName;

    public int Format { get; init; } = CurrentFormat;

    public string Repository { get; init; } = DefaultRepository;

    public required string BaseCommit { get; init; }

    public required string BaseTreeSha256 { get; init; }

    public int ContractVersion { get; init; } = 1;

    public required string Release { get; init; }

    public required EngineRetailExecutable RetailExecutable { get; init; }

    public required EngineBuiltExecutable Executable { get; init; }

    public required EngineSourcePatch SourcePatch { get; init; }

    public required EngineBinaryPatch BinaryPatch { get; init; }

    public EngineFile? AgentLab { get; init; }

    public EngineBase? BasedOn { get; init; }

    // engine/<the retail executable>.ttpatch
    public static string BinaryPatchFileOf(string executable) => $"engine/{executable}{Patching.BinaryPatch.Extension}";

    // The files of the engine changes a mod package has
    public IEnumerable<string> Files => AgentLab == null ? [SourcePatch.File, BinaryPatch.File] : [SourcePatch.File, BinaryPatch.File, AgentLab.File];

    internal JObject ToJson()
    {
        return new JObject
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
            ["Executable"] = new JObject { ["Size"] = Executable.Size, ["Sha256"] = Executable.Sha256 },
            ["SourcePatch"] = new JObject { ["File"] = SourcePatch.File, ["Sha256"] = SourcePatch.Sha256, ["Files"] = SourcePatch.Files },
            ["BinaryPatch"] = new JObject { ["File"] = BinaryPatch.File, ["Format"] = BinaryPatch.Format, ["Sha256"] = BinaryPatch.Sha256 },
            ["AgentLab"] = AgentLab == null ? JValue.CreateNull() : (JToken)new JObject { ["File"] = AgentLab.File, ["Sha256"] = AgentLab.Sha256 },
            ["BasedOn"] = BasedOn == null
                ? JValue.CreateNull()
                : (JToken)new JObject { ["Id"] = BasedOn.Id, ["Version"] = BasedOn.Version, ["SourcePatchSha256"] = BasedOn.SourcePatchSha256 }
        };
    }

    internal static EngineManifest FromJson(StrictJson json)
    {
        var format = json.Int32("Format");
        if (format > CurrentFormat)
        {
            throw new System.IO.InvalidDataException($"{json.Where} is of format {format}, made by a newer TT Lab (this one reads {CurrentFormat})");
        }

        var retail = json.Object("RetailExecutable");
        var executable = json.Object("Executable");
        var sourcePatch = json.Object("SourcePatch");
        var binaryPatch = json.Object("BinaryPatch");
        var agentLab = json.OptionalObject("AgentLab");
        var basedOn = json.OptionalObject("BasedOn");
        var manifest = new EngineManifest
        {
            Format = format,
            Repository = json.String("Repository"),
            BaseCommit = json.String("BaseCommit"),
            BaseTreeSha256 = json.String("BaseTreeSha256"),
            ContractVersion = json.Int32("ContractVersion"),
            Release = json.String("Release"),
            RetailExecutable = new EngineRetailExecutable(retail.String("Name"), retail.Integer("Size"), retail.String("Sha1"), retail.String("Sha256")),
            Executable = new EngineBuiltExecutable(executable.Integer("Size"), executable.String("Sha256")),
            SourcePatch = new EngineSourcePatch(sourcePatch.String("File"), sourcePatch.String("Sha256"), sourcePatch.Int32("Files")),
            BinaryPatch = new EngineBinaryPatch(binaryPatch.String("File"), binaryPatch.String("Format"), binaryPatch.String("Sha256")),
            AgentLab = agentLab == null ? null : new EngineFile(agentLab.String("File"), agentLab.String("Sha256")),
            BasedOn = basedOn == null ? null : new EngineBase(basedOn.String("Id"), basedOn.String("Version"), basedOn.String("SourcePatchSha256"))
        };
        foreach (var part in new[] { retail, executable, sourcePatch, binaryPatch, agentLab, basedOn })
        {
            part?.End();
        }

        json.End();
        return manifest;
    }

    // What's wrong with it in a mod of the ID, its releases and the mods it depends on
    internal IEnumerable<string> Problems(string modId, IReadOnlyList<ReleaseRecord> releases, IReadOnlyList<ModDependency> dependencies)
    {
        const string where = "The engine changes";
        if (Format is < 1 or > CurrentFormat)
        {
            yield return $"{where} are of format {Format}, this TT Lab reads {CurrentFormat}";
        }

        if (Repository.Split('/') is not [{ Length: > 0 } owner, { Length: > 0 } name] || !ReleaseRecord.IsFileName(owner) || !ReleaseRecord.IsFileName(name))
        {
            yield return $"{where}' repository {Repository} isn't owner/name";
        }

        if (!ReleaseRecord.IsLowercaseHex(BaseCommit, 40))
        {
            yield return $"{where}' base commit isn't 40 lowercase hex digits";
        }

        if (!ReleaseRecord.IsSha256(BaseTreeSha256))
        {
            yield return $"{where}' base tree SHA-256 isn't 64 lowercase hex digits";
        }

        if (ContractVersion < 1)
        {
            yield return $"{where}' contract version {ContractVersion} isn't one";
        }

        if (!releases.Any(release => release.Platform == "PS2" && release.Id == Release))
        {
            yield return $"{where} install on {Release}, which isn't a PS2 release of the mod";
        }

        if (!ReleaseRecord.IsFileName(RetailExecutable.Name) || RetailExecutable.Size <= 0 || !ReleaseRecord.IsLowercaseHex(RetailExecutable.Sha1, 40) ||
            !ReleaseRecord.IsSha256(RetailExecutable.Sha256))
        {
            yield return $"{where}' retail executable needs its file name, size, SHA-1 and SHA-256 (lowercase hex)";
        }

        if (Executable.Size <= 0 || !ReleaseRecord.IsSha256(Executable.Sha256))
        {
            yield return $"{where}' executable needs its size and SHA-256 (lowercase hex)";
        }

        if (SourcePatch.File != SourcePatchFile || !ReleaseRecord.IsSha256(SourcePatch.Sha256) || SourcePatch.Files < 0)
        {
            yield return $"{where}' source patch is {SourcePatchFile} with its SHA-256 and count of files";
        }

        var patchFile = BinaryPatchFileOf(ReleaseRecord.IsFileName(RetailExecutable.Name) ? RetailExecutable.Name : "<retail executable>");
        if (BinaryPatch.File != patchFile || BinaryPatch.Format != BinaryPatchFormat || !ReleaseRecord.IsSha256(BinaryPatch.Sha256))
        {
            yield return $"{where}' binary patch is {patchFile} of the format {BinaryPatchFormat} with its SHA-256";
        }

        if (AgentLab != null && (AgentLab.File != AgentLabFile || !ReleaseRecord.IsSha256(AgentLab.Sha256)))
        {
            yield return $"{where}' AgentLab definitions are {AgentLabFile} with its SHA-256";
        }

        if (BasedOn != null)
        {
            if (ModId.WhyNot(BasedOn.Id) is { } whyNotId)
            {
                yield return $"{where} are built on a mod whose ID isn't one: {whyNotId}";
            }
            else if (BasedOn.Id == modId || dependencies.All(dependency => dependency.Id != BasedOn.Id))
            {
                yield return $"{where} are built on {BasedOn.Id}, which the mod doesn't depend on";
            }

            if (SemVer.WhyNot(BasedOn.Version) is { } whyNotVersion)
            {
                yield return $"{where} are built on a version that isn't one: {whyNotVersion}";
            }

            if (!ReleaseRecord.IsSha256(BasedOn.SourcePatchSha256))
            {
                yield return $"{where}' base mod's source patch SHA-256 isn't 64 lowercase hex digits";
            }
        }
    }
}

internal sealed record EngineRetailExecutable(string Name, long Size, string Sha1, string Sha256);

internal sealed record EngineBuiltExecutable(long Size, string Sha256);

// Files is how many files of the engine folder the patch changes
internal sealed record EngineSourcePatch(string File, string Sha256, int Files);

internal sealed record EngineBinaryPatch(string File, string Format, string Sha256);

internal sealed record EngineFile(string File, string Sha256);

// The engine mod the changes are made on: its source patch, which theirs includes
internal sealed record EngineBase(string Id, string Version, string SourcePatchSha256);
