using System;
using System.Collections.Generic;
using System.Linq;

namespace TT_Lab.Mods.Install;

// The engine an install uses: none of the mods' (the disc's own executable), the engine changes of one mod (Mod, the last of its chain of
// engine mods, which its own changes include), or a refusal naming the mods it's about
internal sealed class EngineChoice
{
    private EngineChoice(ModManifest? mod, IReadOnlyList<ModManifest> chain, string? refusal, IReadOnlyList<string> mods)
    {
        Mod = mod;
        Chain = chain;
        Refusal = refusal;
        Mods = mods;
    }

    public static EngineChoice None { get; } = new(null, [], null, []);

    // The mod whose engine changes are used, none for the disc's own executable or a refusal
    public ModManifest? Mod { get; }

    // The engine mods the used one is built on and it, from the first one up
    public IReadOnlyList<ModManifest> Chain { get; }

    public string? Refusal { get; }

    public bool IsRefused => Refusal != null;

    // The IDs of the mods the refusal is about
    public IReadOnlyList<string> Mods { get; }

    internal static EngineChoice Use(IReadOnlyList<ModManifest> chain) => new(chain[^1], chain, null, []);

    internal static EngineChoice Refuse(string refusal, params string[] mods) => new(null, [], refusal, mods);
}

// Engine mods in an install (Q17, the decomp design's 5.4): an install uses one engine patch, so the enabled mods with engine changes have
// to be one chain of mods each built on the one before (its Engine.BasedOn: the mod's ID, the version and the source patch it was made on,
// which its own changes include), and the last one's is used. Two engine mods not on one chain are refused, so is a chain whose mod is
// enabled in another version, with other engine changes or made on another commit of the decomp
internal static class EngineChain
{
    public static EngineChoice Choose(IReadOnlyList<ModManifest> enabledInLoadOrder)
    {
        var engines = enabledInLoadOrder.Where(mod => mod.Engine != null).ToList();
        if (engines.Count == 0)
        {
            return EngineChoice.None;
        }

        var enabled = new Dictionary<string, ModManifest>(StringComparer.Ordinal);
        foreach (var mod in enabledInLoadOrder)
        {
            enabled.TryAdd(mod.Id, mod);
        }

        var chains = new Dictionary<string, List<ModManifest>>(StringComparer.Ordinal);
        foreach (var engine in engines)
        {
            var chain = ChainOf(engine, enabled, out var refusal);
            if (refusal != null)
            {
                return refusal;
            }

            chains[engine.Id] = chain;
        }

        // The chain of the last engine mod in the load order has every other one: what they're built on comes before them
        var top = engines.FirstOrDefault(engine => engines.All(other => chains[engine.Id].Any(link => link.Id == other.Id)));
        if (top != null)
        {
            return EngineChoice.Use(chains[top.Id]);
        }

        foreach (var first in engines)
        {
            foreach (var second in engines.Where(second => second != first))
            {
                if (chains[first.Id].All(link => link.Id != second.Id) && chains[second.Id].All(link => link.Id != first.Id))
                {
                    return EngineChoice.Refuse($"{first.Name} and {second.Name} both change the game's engine and neither is built on the other: an install takes " +
                                               "one mod's engine changes, which can include the engine mods it's built on", first.Id, second.Id);
                }
            }
        }

        // Engine mods of one chain each have a chain the last one's has
        throw new InvalidOperationException("The engine mods' chains don't come down to one");
    }

    // The engine mods the mod is built on and it, from the first one up, each link checked against what's enabled
    private static List<ModManifest> ChainOf(ModManifest mod, IReadOnlyDictionary<string, ModManifest> enabled, out EngineChoice? refusal)
    {
        var chain = new List<ModManifest> { mod };
        var current = mod;
        refusal = null;
        while (current.Engine!.BasedOn is { } basedOn)
        {
            var name = $"{current.Name}'s engine changes";
            if (!enabled.TryGetValue(basedOn.Id, out var baseMod))
            {
                refusal = EngineChoice.Refuse($"{name} are built on {basedOn.Id} {basedOn.Version}'s, which isn't installed with it", current.Id);
                return chain;
            }

            if (baseMod.Version != basedOn.Version)
            {
                refusal = EngineChoice.Refuse($"{name} are built on {baseMod.Name} {basedOn.Version}'s, {baseMod.Name} {baseMod.Version} is installed with it: " +
                                              $"install the version it's built on, or a version of {current.Name} built on {baseMod.Version}", current.Id, baseMod.Id);
                return chain;
            }

            if (baseMod.Engine == null)
            {
                refusal = EngineChoice.Refuse($"{name} are built on {baseMod.Name} {baseMod.Version}'s, which has none", current.Id, baseMod.Id);
                return chain;
            }

            if (!string.Equals(baseMod.Engine.SourcePatch.Sha256, basedOn.SourcePatchSha256, StringComparison.OrdinalIgnoreCase))
            {
                refusal = EngineChoice.Refuse($"{name} are built on other engine changes of {baseMod.Name} {baseMod.Version} than the ones it has (its source patch " +
                                              "isn't the one they include)", current.Id, baseMod.Id);
                return chain;
            }

            if (!string.Equals(baseMod.Engine.BaseCommit, current.Engine.BaseCommit, StringComparison.OrdinalIgnoreCase))
            {
                refusal = EngineChoice.Refuse($"{name} and {baseMod.Name}'s are made on other commits of the decomp ({Short(current.Engine.BaseCommit)} and " +
                                              $"{Short(baseMod.Engine.BaseCommit)})", current.Id, baseMod.Id);
                return chain;
            }

            if (chain.Any(link => link.Id == baseMod.Id))
            {
                refusal = EngineChoice.Refuse($"{name} are built on each other in a circle", chain.Select(link => link.Id).ToArray());
                return chain;
            }

            chain.Insert(0, baseMod);
            current = baseMod;
        }

        return chain;
    }

    private static string Short(string commit) => commit.Length > 10 ? commit[..10] : commit;
}
