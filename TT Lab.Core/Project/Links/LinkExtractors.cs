using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Linq;
using TT_Lab.Plugins;

namespace TT_Lab.Project.Links;

/// <summary>
/// What reads links out of holders (<see cref="ILinkExtractor"/>), by the kind of links: TT Lab's own and what plugins add (a plugin's data
/// format). A kind registered again is read by the last extractor registered for it
/// </summary>
public static class LinkExtractors
{
    /// <summary>
    /// TT Lab's kind of the links in an asset's metadata: a chunk's lists and own values, links kept in its parameters
    /// </summary>
    public const string Metadata = "metadata";

    /// <summary>
    /// TT Lab's kind of the links in an asset's data file kept as JSON (every <c>res://</c> string of a <c>.data</c> file), a plugin's JSON
    /// data's included
    /// </summary>
    public const string Data = "data";

    /// <summary>
    /// TT Lab's kind of the links in a model file's JSON (materials, collision surfaces)
    /// </summary>
    public const string Model = "model";

    /// <summary>
    /// TT Lab's kind of the links in behaviour graphs' and command sequences' scripts, URIs written in them
    /// </summary>
    public const string Script = "script";

    /// <summary>
    /// TT Lab's kind of the links in prefabs' files
    /// </summary>
    public const string Prefab = "prefab";

    /// <summary>
    /// TT Lab's kind of the links in build profiles' files (the chunks they leave out)
    /// </summary>
    public const string Profile = "profile";

    /// <summary>
    /// TT Lab's kind of the files of the project's overrides of the game's and mods' assets
    /// </summary>
    public const string Override = "override";

    /// <summary>
    /// TT Lab's kind of the links in game objects' command packs and chunks' own values of them
    /// </summary>
    public const string ObjectPack = "object-pack";

    /// <summary>
    /// The kind of a script's reference to the behaviour a state runs
    /// </summary>
    // What a script's reference names (Q35), the kinds of the script's and the object packs' links and names: a reference of a script that
    // doesn't parse, a URI of no reference's place, is the script extractor's own kind
    public const string ScriptChild = "script-child";

    /// <summary>
    /// The kind of a script's reference to a game object
    /// </summary>
    public const string ScriptObject = "script-object";

    /// <summary>
    /// The kind of a script's reference to a collision surface
    /// </summary>
    public const string ScriptSurface = "script-surface";

    /// <summary>
    /// The kind of a script's reference to a particle system of the default chunk's particles
    /// </summary>
    public const string ScriptParticle = "script-particle";

    /// <summary>
    /// The kind of a script's reference to a cutscene (QueueObjectVideo's)
    /// </summary>
    public const string ScriptCutscene = "script-cutscene";

    /// <summary>
    /// The kinds of what scripts and command packs refer to
    /// </summary>
    internal static IReadOnlyList<string> ScriptKinds { get; } = [ScriptChild, ScriptObject, ScriptSurface, ScriptParticle, ScriptCutscene];

    /// <summary>
    /// Whether links of the kind are in scripts or command packs: their own kind's, a reference's of no known kind
    /// </summary>
    internal static bool IsScriptKind(string kind) => kind == Script || ScriptKinds.Contains(kind);

    /// <summary>
    /// The kind of a script's reference of what it names, the script extractor's own for none
    /// </summary>
    internal static string KindOf(Twinsanity.AgentLab.AgentLabReferenceKind? reference)
    {
        return reference switch
        {
            Twinsanity.AgentLab.AgentLabReferenceKind.Behaviour => ScriptChild,
            Twinsanity.AgentLab.AgentLabReferenceKind.Object => ScriptObject,
            Twinsanity.AgentLab.AgentLabReferenceKind.CollisionSurface => ScriptSurface,
            Twinsanity.AgentLab.AgentLabReferenceKind.ParticleSystem => ScriptParticle,
            Twinsanity.AgentLab.AgentLabReferenceKind.Cutscene => ScriptCutscene,
            _ => Script
        };
    }

    /// <summary>
    /// What a script's reference of the kind names, none for a kind of no reference
    /// </summary>
    internal static Twinsanity.AgentLab.AgentLabReferenceKind? ReferenceKindOf(string kind)
    {
        return kind switch
        {
            ScriptChild => Twinsanity.AgentLab.AgentLabReferenceKind.Behaviour,
            ScriptObject => Twinsanity.AgentLab.AgentLabReferenceKind.Object,
            ScriptSurface => Twinsanity.AgentLab.AgentLabReferenceKind.CollisionSurface,
            ScriptParticle => Twinsanity.AgentLab.AgentLabReferenceKind.ParticleSystem,
            ScriptCutscene => Twinsanity.AgentLab.AgentLabReferenceKind.Cutscene,
            _ => null
        };
    }

    // Copy on write, the index reads them on its own thread
    private static ImmutableList<KeyValuePair<string, ILinkExtractor>> _registered = ImmutableList<KeyValuePair<string, ILinkExtractor>>.Empty;
    // The plugins' kinds by their owners, what the index asks for every call of an extractor without taking the ledger's lock
    private static ImmutableDictionary<string, PluginInfo> _owners = ImmutableDictionary<string, PluginInfo>.Empty.WithComparers(StringComparer.Ordinal);
    private static readonly object Registering = new();

    static LinkExtractors()
    {
        ExtensionLedger.AddRegistry(nameof(LinkExtractors), key => Remove((string)key));
        using var ttLab = ExtensionLedger.AsTtLab();
        Register(Metadata, new MetadataLinkExtractor());
        Register(Data, new JsonDataLinkExtractor());
        Register(Model, new ModelFileLinkExtractor());
        Register(Script, new ScriptLinkExtractor());
        Register(ObjectPack, new ObjectPackLinkExtractor());
        Register(Prefab, new PrefabLinkExtractor());
        Register(Profile, new ProfileLinkExtractor());
        Register(Override, new OverrideLinkExtractor());
    }

    internal static IReadOnlyList<KeyValuePair<string, ILinkExtractor>> All => _registered;

    /// <summary>
    /// Adds the extractor of a kind of links, owned by the plugin registering it (call it from its core part's entry point). A plugin's kind
    /// is its ID and a '/' first (<c>smartkin.notes/links</c>); a plugin can't take a kind TT Lab or another plugin has, which is refused
    /// with a warning naming both. Safe from any thread
    /// </summary>
    /// <param name="kind">The kind of links, what <see cref="LinkLocation.Kind"/> says of what it locates</param>
    /// <param name="extractor">The extractor, an <see cref="ILinkRewriter"/> too to have its holders' links rewritten</param>
    public static void Register(string kind, ILinkExtractor extractor)
    {
        ArgumentException.ThrowIfNullOrEmpty(kind);
        ArgumentNullException.ThrowIfNull(extractor);
        var owner = ExtensionLedger.OwnerOf(extractor);
        if (!ExtensionLedger.Claim(nameof(LinkExtractors), kind, owner, kind))
        {
            return;
        }

        lock (Registering)
        {
            var registered = _registered;
            var index = registered.FindIndex(entry => entry.Key == kind);
            var entry = new KeyValuePair<string, ILinkExtractor>(kind, extractor);
            _registered = index < 0 ? registered.Add(entry) : registered.SetItem(index, entry);
            _owners = owner == null ? _owners.Remove(kind) : _owners.SetItem(kind, owner);
        }
    }

    private static void Remove(string kind)
    {
        lock (Registering)
        {
            _registered = _registered.RemoveAll(entry => entry.Key == kind);
            _owners = _owners.Remove(kind);
        }
    }

    // The plugin whose extractor reads the kind, none for TT Lab's
    internal static PluginInfo? OwnerOf(string kind) => _owners.GetValueOrDefault(kind);

    internal static ILinkExtractor? Of(string kind) => _registered.FirstOrDefault(entry => entry.Key == kind).Value;

    /// <summary>
    /// What resolves the names of the kind: the extractor registered for it, else the first giving it besides its own
    /// (<see cref="ILinkExtractor.SourceKinds"/>)
    /// </summary>
    internal static ILinkExtractor? ResolverOf(string kind)
    {
        var registered = _registered;
        return registered.FirstOrDefault(entry => entry.Key == kind).Value ?? registered.FirstOrDefault(entry => SourceKindsOf(entry.Value).Contains(kind)).Value;
    }

    // A plugin's extractor failing to say its kinds gives none
    private static IReadOnlyCollection<string> SourceKindsOf(ILinkExtractor extractor)
    {
        try
        {
            return extractor.SourceKinds;
        }
        catch (Exception exception)
        {
            Log.WriteLine($"{extractor.GetType().FullName} couldn't tell the kinds of its links: {exception.Message}", Log.LogType.Debug);
            return [];
        }
    }

    // What the extractors are, which the index's file has to have been made by: every kind and its extractor's type, and the plugins owning
    // some by their IDs, versions and builds (PluginFingerprints.OfExtractors)
    internal static string Fingerprint()
    {
        var extractors = string.Join(";", _registered.Select(entry => $"{entry.Key}={entry.Value.GetType().FullName}"));
        return PluginFingerprints.OfExtractors() is { Length: > 0 } plugins ? $"{extractors}|{plugins}" : extractors;
    }
}
