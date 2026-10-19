using TT_Lab.Discs;
using TT_Lab.Mods;
using TT_Lab.Mods.Install;
using GamePlatform = TT_Lab.Project.Project.GamePlatform;

namespace TT_Lab.Tests.Mods;

// Made-up mods of a library to plan installs with: a mod is named by its ID, made for PS2 PAL 1.01 unless said otherwise
internal static class PlanMods
{
    public static readonly ReleaseRecord Pal = new("PS2", DiscRelease.Ps2Pal101, "PS2 PAL 1.01", "SLES_525.68", TestMods.Hash('a'), TestMods.Hash('b'));
    public static readonly ReleaseRecord XboxPal = new("Xbox", DiscRelease.XboxPal, "Xbox PAL", "default.xbe", TestMods.Hash('c'), TestMods.Hash('d'));

    public static readonly SemVer TtLab = new(2, 0, 0);

    public static ModManifest Mod(string id, string version = "1.0.0", IEnumerable<string>? dependencies = null, IReadOnlyList<ReleaseRecord>? releases = null,
        string ttLab = "2.0.0", EngineManifest? engine = null, IReadOnlyList<ModPlugin>? plugins = null)
    {
        return new ModManifest
        {
            Id = id,
            Name = id,
            Version = version,
            TtLab = ttLab,
            Exported = new DateTimeOffset(2026, 10, 20, 0, 0, 0, TimeSpan.Zero),
            Packages = [id],
            Releases = releases ?? [Pal],
            // "b.two ^1.0.0": an ID and its range
            Dependencies = (dependencies ?? []).Select(dependency => dependency.Split(' ', 2)).Select(parts => new ModDependency(parts[0], parts.Length > 1 ? parts[1] : ">=0.0.0")).ToList(),
            Engine = engine,
            Plugins = plugins ?? []
        };
    }

    // The engine changes of a mod built on another's (its ID, version and source patch's hash) or on none, made on the commit
    public static EngineManifest Engine(char sourcePatch, EngineBase? basedOn = null, string commit = "4", string release = DiscRelease.Ps2Pal101, bool agentLab = false)
    {
        return new EngineManifest
        {
            BaseCommit = string.Concat(Enumerable.Repeat(commit, 40))[..40],
            BaseTreeSha256 = TestMods.Hash('d'),
            Release = release,
            RetailExecutable = new EngineRetailExecutable("SLES_525.68", 2152836, new string('e', 40), Pal.ExecutableSha256),
            Executable = new EngineBuiltExecutable(3005824, TestMods.Hash('f')),
            SourcePatch = new EngineSourcePatch(EngineManifest.SourcePatchFile, TestMods.Hash(sourcePatch), 7),
            BinaryPatch = new EngineBinaryPatch("engine/SLES_525.68.ttpatch", EngineManifest.BinaryPatchFormat, TestMods.Hash('2')),
            AgentLab = agentLab ? new EngineFile(EngineManifest.AgentLabFile, TestMods.Hash('3')) : null,
            BasedOn = basedOn
        };
    }

    public static ModPlugin Plugin(string id, string version, char sha256 = '9') => new(id, version, 1, ModPlugin.FolderOf(id), TestMods.Hash(sha256));

    public static LibraryMod InLibrary(ModManifest manifest) => new($"/library/{manifest.Id}-{manifest.Version}.ttmod", manifest, null, 1, DateTime.UnixEpoch);

    public static ModLibrary Library(params ModManifest[] mods) => ModLibrary.Of(mods.Select(InLibrary));

    public static DiscIdentity Disc(ReleaseRecord? release = null, string? fingerprint = "", string? executableSha256 = null)
    {
        var record = release ?? Pal;
        var platform = Enum.Parse<GamePlatform>(record.Platform);
        return new DiscIdentity(new DetectedRelease(platform, record.Id, record.Name, record.Executable, executableSha256 ?? record.ExecutableSha256),
            fingerprint == "" ? record.DiscSha256 : fingerprint);
    }

    public static InstallPlan Plan(ModLibrary library, IEnumerable<string> enabled, IEnumerable<string>? order = null, DiscIdentity? disc = null,
        IReadOnlyDictionary<string, string>? pinned = null)
    {
        return InstallPlan.Resolve(new InstallRequest
        {
            Library = library,
            Enabled = enabled.ToList(),
            Order = (order ?? []).ToList(),
            Disc = disc ?? Disc(),
            Pinned = pinned ?? new Dictionary<string, string>(),
            TtLab = TtLab
        });
    }
}
