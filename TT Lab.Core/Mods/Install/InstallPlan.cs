using System;
using System.Collections.Generic;
using System.Linq;
using TT_Lab.Discs;
using GamePlatform = TT_Lab.Project.Project.GamePlatform;

namespace TT_Lab.Mods.Install;

// What the player asks to install: the mods of the library they enabled (by ID), their order of them, the versions they pinned (ID to a
// version), and the disc, none until it's given
internal sealed class InstallRequest
{
    public required ModLibrary Library { get; init; }

    public IReadOnlyCollection<string> Enabled { get; init; } = [];

    public IReadOnlyList<string> Order { get; init; } = [];

    public IReadOnlyDictionary<string, string> Pinned { get; init; } = new Dictionary<string, string>();

    public DiscIdentity? Disc { get; init; }

    // The TT Lab the mods are installed with, this core's when none (tests give others)
    public SemVer? TtLab { get; init; }
}

// A mod an install has, the version of the library it takes; Pulled when it's in only because enabled mods depend on it
internal sealed record PlannedMod(LibraryMod Source, bool Pulled)
{
    public ModManifest Manifest => Source.Manifest!;

    public string Id => Source.Id;

    public SemVer Version => Source.Version;
}

// A plugin an install loads: the newest version any of its mods carries, the part of the last of them in the load order (Carrier) and every
// mod carrying that version
internal sealed record PlannedPlugin(string Id, SemVer Version, ModPlugin Part, string Carrier, IReadOnlyList<string> CarriedBy);

// Something wrong with an install, and the IDs of the mods it's about (none: the install's own, like the disc)
internal sealed record PlanProblem(string Message, IReadOnlyList<string> Mods);

// What an install takes, worked out from the manifests alone (4.5's first step): the versions of the mods (the newest of each that every mod
// depending on it takes, compatible with this TT Lab, or the one pinned), the dependencies the enabled mods bring, their load order (after
// what they depend on, else the player's), whether they install on the disc's release and its files, the engine chain and the plugins'
// versions. Problems refuse the install, warnings don't. Installing comes later (ModInstaller): nothing here reads more than manifests
internal sealed class InstallPlan
{
    // What a plan without mods warns of, the disc's image being what's made
    public const string NoMods = "No mods are enabled: the image is the game as it is";

    // A choice of versions that changes the mods' dependencies settles in a few rounds, a pathological library is cut off
    private const int MostRounds = 32;

    private InstallPlan(IReadOnlyList<PlannedMod> mods, EngineChoice engine, IReadOnlyList<PlannedPlugin> plugins, DiscIdentity? disc,
        IReadOnlyList<PlanProblem> problems, IReadOnlyList<PlanProblem> warnings)
    {
        Mods = mods;
        Engine = engine;
        Plugins = plugins;
        Disc = disc;
        Problems = problems;
        Warnings = warnings;
    }

    // In load order
    public IReadOnlyList<PlannedMod> Mods { get; }

    // The mods in only because enabled ones depend on them
    public IReadOnlyList<string> Pulled => Mods.Where(mod => mod.Pulled).Select(mod => mod.Id).ToList();

    public EngineChoice Engine { get; }

    public IReadOnlyList<PlannedPlugin> Plugins { get; }

    public DiscIdentity? Disc { get; }

    public IReadOnlyList<PlanProblem> Problems { get; }

    public IReadOnlyList<PlanProblem> Warnings { get; }

    // Whether the mods can be installed on the disc: one is given, its files are worked out and nothing refuses the install
    public bool CanInstall => WhyNotReady == null;

    // Why the mods can't be installed yet, none when they can
    public string? WhyNotReady
    {
        get
        {
            if (Problems.Count > 0)
            {
                return Problems[0].Message;
            }

            if (Disc == null)
            {
                return "Choose the game's disc to install the mods on";
            }

            return Disc.Fingerprint == null ? "The disc's game files are being checked" : null;
        }
    }

    public IReadOnlyList<PlanProblem> ProblemsOf(string id) => Problems.Where(problem => problem.Mods.Contains(id)).ToList();

    public IReadOnlyList<PlanProblem> WarningsOf(string id) => Warnings.Where(problem => problem.Mods.Contains(id)).ToList();

    public PlannedMod? Find(string id) => Mods.FirstOrDefault(mod => mod.Id == id);

    public static InstallPlan Resolve(InstallRequest request)
    {
        var resolver = new Resolver(request);
        return resolver.Resolve();
    }

    private sealed class Resolver
    {
        private readonly InstallRequest _request;
        private readonly SemVer _ttLab;
        private readonly List<PlanProblem> _problems = [];
        private readonly List<PlanProblem> _warnings = [];
        private readonly HashSet<string> _enabled;

        public Resolver(InstallRequest request)
        {
            _request = request;
            _ttLab = request.TtLab ?? ModManifest.CurrentTtLab;
            _enabled = request.Enabled.ToHashSet(StringComparer.Ordinal);
        }

        public InstallPlan Resolve()
        {
            var chosen = ChooseVersions();
            CheckChoices(chosen);
            var manifests = chosen.Values.Where(mod => mod != null).Select(mod => mod!.Manifest!).ToList();
            var arranged = LoadOrder.Arrange(manifests, _request.Order, out var cycle);
            if (cycle != null)
            {
                Problem($"{Names(cycle.Select(id => NameOf(id, chosen)))} depend on each other in a circle, so none of them can come after the others", cycle);
                arranged = manifests.OrderBy(mod => mod.Id, StringComparer.Ordinal).ToList();
            }

            var mods = arranged.Select(manifest => new PlannedMod(chosen[manifest.Id]!, !_enabled.Contains(manifest.Id))).ToList();
            if (_request.Disc is { } disc)
            {
                CheckRelease(mods, disc);
            }

            var engine = EngineChain.Choose(arranged);
            CheckEngine(engine);
            var plugins = ChoosePlugins(mods);
            if (_enabled.Count == 0)
            {
                Warning(NoMods, []);
            }

            return new InstallPlan(mods, engine, plugins, _request.Disc, _problems, _warnings);
        }

        // The version of every mod in play (the enabled ones and what the chosen versions depend on, through others too), the newest that
        // every chosen mod depending on it takes; again with the new choices until they settle (a version taken can depend on other mods).
        // Choices that never settle (versions depending on each other's other versions) are a problem naming the mods that kept changing
        private Dictionary<string, LibraryMod?> ChooseVersions()
        {
            var chosen = new Dictionary<string, LibraryMod?>(StringComparer.Ordinal);
            var changing = new List<string>();
            for (var round = 0; round < MostRounds; round++)
            {
                var inPlay = InPlay(chosen);
                var next = new Dictionary<string, LibraryMod?>(StringComparer.Ordinal);
                foreach (var id in inPlay)
                {
                    var ranges = RangesOn(id, inPlay, chosen);
                    next[id] = Candidates(id).FirstOrDefault(mod => ranges.All(range => range.Range.Contains(mod.Version)));
                }

                changing = next.Where(pair => !chosen.TryGetValue(pair.Key, out var was) || was != pair.Value).Select(pair => pair.Key)
                    .Concat(chosen.Keys.Where(id => !next.ContainsKey(id))).Order(StringComparer.Ordinal).ToList();
                if (changing.Count == 0)
                {
                    return chosen;
                }

                chosen = next;
            }

            Problem($"No versions of {Names(changing.Select(id => NameOf(id, chosen)))} settle: each choice of one changes which versions of the others the " +
                    "mods depending on them take", changing);
            return chosen;
        }

        // The enabled mods and what the versions chosen of them depend on, through others too (the newest version of a mod not chosen yet)
        private List<string> InPlay(IReadOnlyDictionary<string, LibraryMod?> chosen)
        {
            var inPlay = new List<string>();
            var seen = new HashSet<string>(StringComparer.Ordinal);
            var pending = new Queue<string>(_request.Enabled.Distinct().Order(StringComparer.Ordinal));
            while (pending.TryDequeue(out var id))
            {
                if (!seen.Add(id))
                {
                    continue;
                }

                inPlay.Add(id);
                var mod = chosen.TryGetValue(id, out var picked) ? picked : Candidates(id).FirstOrDefault();
                foreach (var dependency in mod?.Manifest!.Dependencies ?? [])
                {
                    pending.Enqueue(dependency.Id);
                }
            }

            return inPlay;
        }

        // The ranges the chosen mods in play depending on the mod take it in, and the exact version an engine built on its engine needs
        // (Engine.BasedOn: the chain refuses another one)
        private static List<(string Dependent, VersionRange Range, bool IsEngineBase)> RangesOn(string id, IReadOnlyCollection<string> inPlay,
            IReadOnlyDictionary<string, LibraryMod?> chosen)
        {
            var ranges = new List<(string, VersionRange, bool)>();
            foreach (var other in inPlay)
            {
                if (chosen.GetValueOrDefault(other) is not { } dependent)
                {
                    continue;
                }

                foreach (var dependency in dependent.Manifest!.Dependencies.Where(dependency => dependency.Id == id))
                {
                    if (VersionRange.TryParse(dependency.Range, out var range))
                    {
                        ranges.Add((other, range, false));
                    }
                }

                if (dependent.Manifest.Engine?.BasedOn is { } basedOn && basedOn.Id == id && SemVer.TryParse(basedOn.Version, out var version))
                {
                    ranges.Add((other, VersionRange.Exact(version), true));
                }
            }

            return ranges;
        }

        // The versions of the library this TT Lab installs, the newest first; only the pinned one when one is
        private IEnumerable<LibraryMod> Candidates(string id)
        {
            var versions = _request.Library.VersionsOf(id).Where(mod => Compatibility.WhyNot(mod.Manifest!, _ttLab) == null);
            return _request.Pinned.TryGetValue(id, out var pinned) && SemVer.TryParse(pinned, out var version) ? versions.Where(mod => mod.Version == version) : versions;
        }

        // Why a mod in play has no version: not in the library, none this TT Lab installs, the pinned one missing, none every mod depending
        // on it takes
        private void CheckChoices(Dictionary<string, LibraryMod?> chosen)
        {
            foreach (var (id, mod) in chosen.OrderBy(pair => pair.Key, StringComparer.Ordinal))
            {
                if (mod != null)
                {
                    continue;
                }

                var ranges = RangesOn(id, chosen.Keys, chosen);
                var dependents = ranges.Select(range => range.Dependent).Distinct().ToList();
                var needs = string.Join(" and ", ranges.Select(range => range.IsEngineBase
                    ? $"{NameOf(range.Dependent, chosen)}'s engine changes are built on its {range.Range}"
                    : $"{NameOf(range.Dependent, chosen)} needs {range.Range}"));
                var versions = _request.Library.VersionsOf(id);
                if (versions.Count == 0)
                {
                    Problem(dependents.Count == 0 ? $"{id} is enabled, but the library doesn't have it any more" : $"The library has no {id}: {needs} of it", [id, ..dependents]);
                    continue;
                }

                var name = versions[0].Manifest!.Name;
                var compatible = versions.Where(version => Compatibility.WhyNot(version.Manifest!, _ttLab) == null).ToList();
                if (compatible.Count == 0)
                {
                    Problem($"{name} can't be installed: {Compatibility.WhyNot(versions[0].Manifest!, _ttLab)}", [id, ..dependents]);
                    continue;
                }

                var has = $"the library has {string.Join(", ", versions.Select(version => version.Version))}";
                if (_request.Pinned.TryGetValue(id, out var pinned))
                {
                    var pinnedVersion = SemVer.TryParse(pinned, out var parsed) ? compatible.FirstOrDefault(version => version.Version == parsed) : null;
                    Problem(pinnedVersion == null
                        ? $"{name} is pinned to {pinned}, which isn't in the library or can't be installed ({has})"
                        : $"{name} is pinned to {pinned}, but {needs}", [id, ..dependents]);
                    continue;
                }

                Problem($"No version of {name} is what every mod depending on it takes: {needs}, {has}", [id, ..dependents]);
            }
        }

        // Every mod installs on the disc's release, and on its files once they're worked out: told once for the mods of each reason
        private void CheckRelease(IReadOnlyList<PlannedMod> mods, DiscIdentity disc)
        {
            var mismatches = mods.Select(mod => (Mod: mod, Mismatch: Compatibility.CheckRelease(mod.Manifest, disc))).Where(pair => pair.Mismatch != null).ToList();
            foreach (var group in mismatches.GroupBy(pair => pair.Mismatch!.Kind == ReleaseMismatchKind.OtherFiles ? "files" : pair.Mod.Id))
            {
                var ids = group.Select(pair => pair.Mod.Id).ToList();
                if (group.Key == "files" && ids.Count > 1)
                {
                    Problem($"The disc's game files differ from the release {Names(group.Select(pair => pair.Mod.Manifest.Name))} were made from, " +
                            $"{disc.Release.Name} (a modified disc or a bad dump)", ids);
                    continue;
                }

                foreach (var (_, mismatch) in group)
                {
                    Problem(mismatch!.Message, ids);
                }
            }
        }

        // An engine of the chain installs on the disc's PS2 release and its executable; the commands and conditions it adds are the install's
        // (the composed project's ProjectAgentLab takes the chosen engine mod's engine/agentlab.json)
        private void CheckEngine(EngineChoice engine)
        {
            if (engine.Refusal != null)
            {
                Problem(engine.Refusal, engine.Mods);
                return;
            }

            if (engine.Mod is not { Engine: { } changes } mod)
            {
                return;
            }

            if (_request.Disc is not { } disc)
            {
                return;
            }

            if (disc.Release.Platform != GamePlatform.PS2)
            {
                Warning($"{mod.Name}'s engine changes are the PS2 version's, an image of the {disc.Release.Platform} version leaves them out", [mod.Id]);
                return;
            }

            if (changes.Release != disc.Release.Id)
            {
                Problem($"{mod.Name}'s engine changes install on {DiscRelease.NameOf(changes.Release)}, the disc is {disc.Release.Name}", [mod.Id]);
            }
            else if (!string.Equals(changes.RetailExecutable.Sha256, disc.Release.ExecutableSha256, StringComparison.OrdinalIgnoreCase))
            {
                Problem($"{mod.Name}'s engine changes are made on another {changes.RetailExecutable.Name} than the disc's", [mod.Id]);
            }
        }

        // Of every plugin the mods carry, the newest version, the last carrier's part in the load order. An install loads one version of a
        // plugin, which the mods carrying older ones of its major take (a plugin's minor versions read what the ones before them wrote), not
        // the ones of another major
        private List<PlannedPlugin> ChoosePlugins(IReadOnlyList<PlannedMod> mods)
        {
            var plugins = new List<PlannedPlugin>();
            var carried = mods.SelectMany(mod => mod.Manifest.Plugins.Select(plugin => (Mod: mod, Plugin: plugin, Version: SemVer.TryParse(plugin.Version, out var version) ? version : null)))
                .Where(entry => entry.Version != null)
                .GroupBy(entry => entry.Plugin.Id, StringComparer.Ordinal)
                .OrderBy(group => group.Key, StringComparer.Ordinal);
            foreach (var group in carried)
            {
                var newest = group.Max(entry => entry.Version)!;
                var carriers = group.Where(entry => entry.Version == newest).ToList();
                var last = carriers[^1];
                if (carriers.Select(entry => entry.Plugin.Sha256).Distinct(StringComparer.OrdinalIgnoreCase).Count() > 1)
                {
                    Warning($"{Names(carriers.Select(entry => entry.Mod.Manifest.Name))} carry other parts of the plugin {group.Key} {newest}: {last.Mod.Manifest.Name}'s is used",
                        carriers.Select(entry => entry.Mod.Id).ToList());
                }

                var otherMajors = group.Where(entry => !VersionRange.Caret(entry.Version!).Contains(newest)).ToList();
                if (otherMajors.Count > 0)
                {
                    Problem($"{Names(otherMajors.Select(entry => $"{entry.Mod.Manifest.Name} carries {entry.Version}"))} of the plugin {group.Key}, and {last.Mod.Manifest.Name} {newest}: " +
                            "an install loads one version of a plugin, the newest, which doesn't run what an older major's mods need", group.Select(entry => entry.Mod.Id).ToList());
                }

                plugins.Add(new PlannedPlugin(group.Key, newest, last.Plugin, last.Mod.Id, carriers.Select(entry => entry.Mod.Id).ToList()));
            }

            return plugins;
        }

        private string NameOf(string id, IReadOnlyDictionary<string, LibraryMod?> chosen)
        {
            return chosen.GetValueOrDefault(id)?.Manifest?.Name ?? _request.Library.Newest(id)?.Manifest?.Name ?? id;
        }

        private static string Names(IEnumerable<string> names)
        {
            var list = names.ToList();
            return list.Count <= 1 ? string.Concat(list) : $"{string.Join(", ", list.Take(list.Count - 1))} and {list[^1]}";
        }

        private void Problem(string message, IReadOnlyList<string> mods) => _problems.Add(new PlanProblem(message, mods.Distinct().ToList()));

        private void Warning(string message, IReadOnlyList<string> mods) => _warnings.Add(new PlanProblem(message, mods.Distinct().ToList()));
    }
}
