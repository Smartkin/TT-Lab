using System;
using System.Collections.Generic;
using Twinsanity.AgentLab;
using Twinsanity.AgentLab.Syntax;

namespace TT_Lab.Assets.Code;

/// <summary>
/// The behaviours a state can run as its child: by name within the requester's package and the packages it depends on, or by URI. What
/// <see cref="ScriptReferences"/> does for every kind, for the callers of the behaviours alone
/// </summary>
internal static class BehaviourReferences
{
    private const string UriPrefix = "res://";

    public static bool IsUri(string reference) => reference.StartsWith(UriPrefix, StringComparison.Ordinal);

    /// <summary>
    /// The graph a reference in the requester's script means, null when there's none in its scope or several of the name. A URI is the graph
    /// it names whatever its scope and version, which the compiler then tells
    /// </summary>
    public static BehaviourGraph? Find(IAsset? requester, string reference)
    {
        if (IsUri(reference))
        {
            var assets = AssetManager.Get();
            var uri = (LabURI)reference;
            return assets.DoesAssetExist(uri) ? assets.GetAsset(uri) as BehaviourGraph : null;
        }

        return ScriptReferences.Lookup(requester, AgentLabReferenceKind.Behaviour, reference, true).Target?.Asset as BehaviourGraph;
    }

    /// <summary>
    /// How the requester's script refers to the graph: its name when that finds it from there (quoted when it isn't an identifier,
    /// <see cref="Twinsanity.AgentLab.Syntax.AgentLabFormat.Reference"/>), its URI otherwise
    /// </summary>
    public static string ReferenceTo(IAsset requester, BehaviourGraph graph)
    {
        var name = graph.InvariantName;
        return AgentLabFormat.CanBeReference(name) && Find(requester, name) == graph ? name : graph.URI;
    }

    /// <summary>
    /// A suggestion for every behaviour the requester's scripts can name
    /// </summary>
    public static IReadOnlyList<AgentLabCompletionItem> GetCompletionItems(IAsset requester) => ScriptReferences.GetCompletionItems(requester, AgentLabReferenceKind.Behaviour);

    public static string PackageName(AssetManager assets, LabURI package) => ScriptReferences.PackageName(assets, package);
}
