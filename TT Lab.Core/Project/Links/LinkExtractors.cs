using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Linq;
using TT_Lab.Plugins;

namespace TT_Lab.Project.Links;

/// <summary>
/// What reads links out of holders, by the kind of links: TT Lab's own and what plugins add (the object packs' links of scripts' references,
/// a plugin's data format). A kind registered again is read by the last extractor registered for it
/// </summary>
public static class LinkExtractors
{
    public const string Metadata = "metadata";
    public const string Data = "data";
    public const string Model = "model";
    public const string Script = "script";
    public const string Prefab = "prefab";
    public const string Profile = "profile";
    public const string Override = "override";
    public const string ObjectPack = "object-pack";

    // What a script's reference names (Q35), the kinds of the script's and the object packs' links and names: a reference of a script that
    // doesn't parse, a URI of no reference's place, is the script extractor's own kind
    public const string ScriptChild = "script-child";
    public const string ScriptObject = "script-object";
    public const string ScriptSurface = "script-surface";
    public const string ScriptParticle = "script-particle";

    /// <summary>
    /// The kinds of what scripts and command packs refer to
    /// </summary>
    public static IReadOnlyList<string> ScriptKinds { get; } = [ScriptChild, ScriptObject, ScriptSurface, ScriptParticle];

    /// <summary>
    /// Whether links of the kind are in scripts or command packs: their own kind's, a reference's of no known kind
    /// </summary>
    public static bool IsScriptKind(string kind) => kind == Script || ScriptKinds.Contains(kind);

    /// <summary>
    /// The kind of a script's reference of what it names, the script extractor's own for none
    /// </summary>
    public static string KindOf(Twinsanity.AgentLab.AgentLabReferenceKind? reference)
    {
        return reference switch
        {
            Twinsanity.AgentLab.AgentLabReferenceKind.Behaviour => ScriptChild,
            Twinsanity.AgentLab.AgentLabReferenceKind.Object => ScriptObject,
            Twinsanity.AgentLab.AgentLabReferenceKind.CollisionSurface => ScriptSurface,
            Twinsanity.AgentLab.AgentLabReferenceKind.ParticleSystem => ScriptParticle,
            _ => Script
        };
    }

    /// <summary>
    /// What a script's reference of the kind names, none for a kind of no reference
    /// </summary>
    public static Twinsanity.AgentLab.AgentLabReferenceKind? ReferenceKindOf(string kind)
    {
        return kind switch
        {
            ScriptChild => Twinsanity.AgentLab.AgentLabReferenceKind.Behaviour,
            ScriptObject => Twinsanity.AgentLab.AgentLabReferenceKind.Object,
            ScriptSurface => Twinsanity.AgentLab.AgentLabReferenceKind.CollisionSurface,
            ScriptParticle => Twinsanity.AgentLab.AgentLabReferenceKind.ParticleSystem,
            _ => null
        };
    }

    // Copy on write, the index reads them on its own thread
    private static ImmutableList<KeyValuePair<string, ILinkExtractor>> _registered = ImmutableList<KeyValuePair<string, ILinkExtractor>>.Empty;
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

    public static IReadOnlyList<KeyValuePair<string, ILinkExtractor>> All => _registered;

    // A plugin can't take a kind TT Lab or another plugin has (ExtensionLedger)
    public static void Register(string kind, ILinkExtractor extractor)
    {
        ArgumentException.ThrowIfNullOrEmpty(kind);
        ArgumentNullException.ThrowIfNull(extractor);
        if (!ExtensionLedger.Claim(nameof(LinkExtractors), kind, ExtensionLedger.OwnerOf(extractor), kind))
        {
            return;
        }

        lock (Registering)
        {
            var registered = _registered;
            var index = registered.FindIndex(entry => entry.Key == kind);
            var entry = new KeyValuePair<string, ILinkExtractor>(kind, extractor);
            _registered = index < 0 ? registered.Add(entry) : registered.SetItem(index, entry);
        }
    }

    private static void Remove(string kind)
    {
        lock (Registering)
        {
            _registered = _registered.RemoveAll(entry => entry.Key == kind);
        }
    }

    public static ILinkExtractor? Of(string kind) => _registered.FirstOrDefault(entry => entry.Key == kind).Value;

    /// <summary>
    /// What resolves the names of the kind: the extractor registered for it, else the first giving it besides its own
    /// (<see cref="ILinkExtractor.SourceKinds"/>)
    /// </summary>
    public static ILinkExtractor? ResolverOf(string kind)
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

    // What the extractors are, which the index's file has to have been made by: every kind and its extractor's type, with its assembly's
    // version when that isn't the core's (a plugin's)
    internal static string Fingerprint()
    {
        var core = typeof(LinkExtractors).Assembly;
        return string.Join(";", _registered.Select(entry =>
        {
            var type = entry.Value.GetType();
            return type.Assembly == core ? $"{entry.Key}={type.FullName}" : $"{entry.Key}={type.FullName}@{type.Assembly.ManifestModule.ModuleVersionId:N}";
        }));
    }
}
