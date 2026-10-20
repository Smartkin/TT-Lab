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
