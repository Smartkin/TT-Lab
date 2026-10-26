using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using Avalonia.Threading;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using TT_Lab.AssetData;
using TT_Lab.Assets;
using TT_Lab.Assets.Overrides;
using TT_Lab.Project;
using TT_Lab.ViewModels.Editors.PropertyGraph;

namespace TT_Lab.ViewModels.Editors;

// What an editor shows of the layers of the game's assets: the values the project's override has of its own, and putting the game's back
public abstract partial class DocumentNodeViewModel
{
    private bool _isChunksOwn;
    private bool _isProjectsOwn;
    private bool _isLayerUpdateQueued;

    // The closest link's data, or the document's root: what the editor's value is a value of
    private PropertyNode LayerAnchor()
    {
        var node = Property;
        while (node.Segment != "[data]" && node.Parent != null)
        {
            node = node.Parent;
        }

        return node;
    }

    // The asset the editor's value is of and its path in the asset's document, the empty path for the asset itself. None in a chunk's view of
    // a shared asset (what the chunk has of its own is its session's) or in a custom editor's parts, which aren't values of the asset's
    // document. Worked out every time: the paths of a list's elements change as elements go in and out before them
    private (IAsset Asset, string Path)? GetLayerTarget()
    {
        if (Document.PropertyGraph.Layers == null)
        {
            return null;
        }

        var anchor = LayerAnchor();
        if (anchor.Target is not IAsset asset || asset is SerializableAsset { OverriddenAsset: not null })
        {
            return null;
        }

        var path = anchor == Property ? string.Empty : Property.Path[(anchor.Path.Length + 1)..];
        return path.Contains("[custom_editor]") ? null : (asset, path);
    }

    // Once the edits in a row are done: what the asset has of its own is worked out again of all of it, a drag changes it every frame
    private void LayersOnChanged(IAsset asset)
    {
        if (_isLayerUpdateQueued || !ReferenceEquals(LayerAnchor().Target, asset))
        {
            return;
        }

        _isLayerUpdateQueued = true;
        Dispatcher.UIThread.Post(() =>
        {
            _isLayerUpdateQueued = false;
            UpdateIsOverridden();
        }, DispatcherPriority.Background);
    }

    /// <summary>
    /// What the value is of a layer's own, none when it's no layer's: the chunk's own value, the project's override of the game's value
    /// (with the game's), or both
    /// </summary>
    internal string? OverrideHint
    {
        get
        {
            var hints = new List<string>();
            if (_isChunksOwn)
            {
                hints.Add("This chunk's own value");
            }

            if (_isProjectsOwn && GetLayerTarget() is { } target && Document.PropertyGraph.Layers is { } layers)
            {
                hints.Add(LayerHint(layers, target.Asset, target.Path));
            }
            else if (SetByMod() is { } mod)
            {
                hints.Add($"Set by {mod.Manifest.Name}");
            }

            return hints.Count == 0 ? null : string.Join("; ", hints);
        }
    }

    private static string LayerHint(LayerSession layers, IAsset asset, string path)
    {
        var project = ProjectName;
        if (path.Length == 0)
        {
            return $"Overridden in {project}";
        }

        if (layers.BaselineValue(asset, path) is { } below)
        {
            return $"Overridden in {project}; {ModBelow(asset, path)?.Manifest.Name ?? "retail"}: {Describe(below)}";
        }

        return path == AssetOverrides.DataProperty ? $"Its data is a file of {project}'s own" : $"Added in {project}";
    }

    // The mod whose layer sets the value the project doesn't have of its own, none for a value of the asset's own file (a mod's asset's
    // values are the mod's, its row says so)
    private LoadedMod? SetByMod()
    {
        if (ProjectContext.Current is not { LoadedMods.Count: > 0 } project || Document.PropertyGraph.Layers is not { } layers ||
            GetLayerTarget() is not { Path.Length: > 0 } target || !layers.IsLayered(target.Asset))
        {
            return null;
        }

        return project.Overrides.SetterOf(target.Asset, target.Path) is { IsWritable: false } layer ? project.LoadedMods.FirstOrDefault(mod => mod.Id == layer.Name) : null;
    }

    // The mod whose value is below the project's at the path of the asset's document: the one whose layer sets it, else the mod the asset is
    // one of. None for the game's own value
    private static LoadedMod? ModBelow(IAsset asset, string path)
    {
        if (ProjectContext.Current is not { } project)
        {
            return null;
        }

        return project.Overrides.SetterBelowProject(asset, path) is { } layer ? project.LoadedMods.FirstOrDefault(mod => mod.Id == layer.Name) : project.ModOf(asset.Package);
    }

    // What putting the value below the project's back puts back, retail or a mod's value, as the menu and the history name it
    private string Below()
    {
        if (GetLayerTarget() is { Path.Length: > 0 } target && Document.PropertyGraph.Layers?.IsLayered(target.Asset) == true)
        {
            return ModBelow(target.Asset, target.Path)?.Manifest.Name ?? "retail";
        }

        return GetOverrideTarget() is { View.OverriddenAsset: { } shared } view ? ModBelow(shared, view.Path)?.Manifest.Name ?? "retail" : "retail";
    }

    /// <summary>
    /// What "Revert to retail" is called here: the value it puts back is the game's, or the mod's whose layer sets it ("Revert to &lt;mod&gt;")
    /// </summary>
    internal string RevertHeader => $"Revert to {Below()}";

    /// <summary>
    /// What reverting every value of the game's asset at the editor's top is called: back to the game's, to the mod's (the one mod whose layer
    /// overrides it, or whose asset it is), or to what its mods make it
    /// </summary>
    internal string RevertAssetHeader => LayeredAsset is { } asset ? $"Revert {asset.Alias} to {AssetBelow(asset)}" : "Revert every value to retail";

    private static string AssetBelow(IAsset asset)
    {
        if (ProjectContext.Current is not { } project)
        {
            return "retail";
        }

        var mods = project.Overrides.DeltasOf(asset.URI).Where(layer => !layer.Layer.IsWritable).Select(layer => layer.Layer.Name).Distinct().ToList();
        return mods.Count switch
        {
            > 1 => "its mods' values",
            1 => project.LoadedMods.FirstOrDefault(mod => mod.Id == mods[0])?.Manifest.Name ?? mods[0],
            _ => project.ModOf(asset.Package)?.Manifest.Name ?? "retail",
        };
    }

    private static string ProjectName => ProjectContext.Current?.Name ?? "the project";

    private static string Describe(JToken value)
    {
        var assets = AssetManager.Get();
        var text = value switch
        {
            JObject link when link.Count == 1 && link["_uri"] is JValue { Value: string uri } => assets.DoesAssetExist(new LabURI(uri)) ? assets.GetAsset(new LabURI(uri)).Alias : uri,
            JValue { Type: JTokenType.Null } => "nothing",
            JValue { Type: JTokenType.String } text1 => (string)text1!,
            JArray list => list.Count == 1 ? "a list of 1" : $"a list of {list.Count}",
            _ => value.ToString(Formatting.None),
        };
        return text.Length > 60 ? $"{text[..60]}…" : text;
    }

    // Where the editor's value goes back to the game's: the value the layers below have and how to make what's set of it. A chunk's view of a
    // shared asset goes back to the asset the layers below make with the chunk's own values the game gives it
    private sealed record RetailValue(JToken? Baseline, JToken? Current, Func<object?> MakeBaseline);

    private RetailValue? GetRetailValue()
    {
        if (Document.PropertyGraph.Layers is not { } layers)
        {
            return null;
        }

        if (GetLayerTarget() is { Path.Length: > 0 } target && layers.IsLayered(target.Asset))
        {
            var (asset, path) = target;
            return new RetailValue(layers.BaselineValue(asset, path), layers.CurrentValue(asset, path), () =>
            {
                var (detached, _) = layers.BaselineObjects(asset);
                return layers.BaselinePath(asset, path) is { } baselinePath ? ValueAt(detached, baselinePath) : null;
            });
        }

        if (GetOverrideTarget() is { } view && Document.PropertyGraph.Overrides is { } overrides && view.View.OverriddenAsset is { } shared
            && layers.HasViewBaseline(overrides.Chunk, shared))
        {
            var document = layers.ViewBaseline(overrides.Chunk, shared);
            var current = OverrideDocuments.Package(view.View, view.View.IsLoaded ? view.View.GetData() : null);
            return new RetailValue(JsonPaths.Find(document, view.Path)?.DeepClone(), JsonPaths.Find(current, view.Path)?.DeepClone(),
                () => ValueAt(LayerSession.Detached(view.View, document).Asset, view.Path));
        }

        return null;
    }

    /// <summary>
    /// Whether "Revert to retail" is offered: a value of a game's asset the project overrides, or of a chunk's view of a shared asset the game
    /// gives values. An element the project added is offered grayed out
    /// </summary>
    internal bool CanRevertToRetail => GetRetailValue() is { } retail && (retail.Baseline != null || (retail.Current != null && Property.Index != null));

    /// <summary>
    /// Why the value can't go back to the game's, none when it can: an element the project added (taken out instead), a value that is the
    /// game's (nothing to say)
    /// </summary>
    internal string? WhyNotRevertToRetail()
    {
        if (GetRetailValue() is not { } retail)
        {
            return string.Empty;
        }

        if (retail.Baseline == null)
        {
            return $"Added in {ProjectName}, remove it to revert";
        }

        return JsonValuesSame(retail.Baseline, retail.Current) ? string.Empty : null;
    }

    /// <summary>
    /// Puts the game's value back, everything under it, one step of the document's history
    /// </summary>
    internal void RevertToRetail()
    {
        if (GetRetailValue() is not { Baseline: not null } retail || JsonValuesSame(retail.Baseline, retail.Current))
        {
            return;
        }

        // What the asset made of the layers below doesn't have (a dictionary's key) isn't set to nothing
        var baseline = retail.MakeBaseline();
        if (baseline == null && retail.Baseline.Type != JTokenType.Null)
        {
            return;
        }

        using (Document.History.BeginGroup($"Reverted {UndoHistory.NameOf(Property)} to {Below()}"))
        {
            Revert(Property, baseline);
        }
    }

    /// <summary>
    /// Whether the editor is a game's asset's top the project overrides, whose header puts every value of the game's back
    /// </summary>
    internal bool CanRevertAssetToRetail => IsAssetRoot && GetLayerTarget() is { Path.Length: 0 } target && Document.PropertyGraph.Layers!.IsLayered(target.Asset);

    /// <summary>
    /// The game's asset at the editor's top, the one its values go back to the game's of
    /// </summary>
    internal IAsset? LayeredAsset => CanRevertAssetToRetail ? GetLayerTarget()!.Value.Asset : null;

    /// <summary>
    /// Why the asset's values can't go back to the game's, none when they can: it has none of its own, or only its data's file is the
    /// project's (no values to put back, reverting its override takes the file away)
    /// </summary>
    internal string? WhyNotRevertAssetToRetail()
    {
        if (LayeredAsset is not { } asset || Document.PropertyGraph.Layers?.OwnValues(asset) is not { IsEmpty: false } own)
        {
            return string.Empty;
        }

        return own.Values.Count == 0 && own.Exact.All(path => path == AssetOverrides.DataProperty)
            ? $"Its data is a file of {ProjectName}'s own, which has no values to put back"
            : null;
    }

    /// <summary>
    /// Puts back the game's values of everything the asset's editors show, one step of the document's history
    /// </summary>
    internal void RevertAssetToRetail()
    {
        if (LayeredAsset is not { } asset || Document.PropertyGraph.Layers is not { } layers || layers.OwnValues(asset).IsEmpty)
        {
            return;
        }

        using (Document.History.BeginGroup($"Reverted {asset.Alias} to {AssetBelow(asset)}"))
        {
            // A value set can set others after it (an object's type fits its lists to it), which go back again: of the game's asset made
            // anew, what's put in of the last one is the document's now. What has no editor's node stays the project's
            for (var pass = 0; pass < 3 && !layers.OwnValues(asset).IsEmpty; pass++)
            {
                Revert(Property, layers.BaselineObjects(asset).Asset);
            }
        }
    }

    // The value at the path of the asset's document in an asset made of one: its data under AssetData, list elements by their index
    private static object? ValueAt(IAsset asset, string path)
    {
        object? value = asset;
        foreach (var segment in AssetOverrides.Segments(path))
        {
            if (value == null)
            {
                return null;
            }

            if (segment.StartsWith('['))
            {
                value = int.TryParse(segment[1..^1], out var index) && value is IList list && index < list.Count ? list[index] : null;
                continue;
            }

            var name = segment[1..];
            value = value is IDictionary dictionary ? dictionary.Contains(name) ? dictionary[name] : null : value.GetType().GetProperty(name)?.GetValue(value);
        }

        return value;
    }

    // Sets the node to the value through the graph, what's under it part by part where it's the same kind of value (a list element by element,
    // an object value by value: set whole, what's under it would be the old one's), plain values, links and values of another kind whole
    private static void Revert(PropertyNode node, object? baseline)
    {
        var current = node.GetValue();
        // Data that isn't kept as JSON isn't in the asset's document, a file of the project's own replaces it
        if (baseline == null && current is AbstractAssetData)
        {
            return;
        }

        if (!HasPartsToRevert(node, current, baseline))
        {
            if (CanSet(node) && !IsSame(current, baseline))
            {
                node.SetValue(baseline);
            }

            return;
        }

        if (current is IList && baseline is IList baselineList)
        {
            RevertList(node, baselineList);
            return;
        }

        foreach (var child in node.Children.ToList())
        {
            if (child.Index == null && !child.SetsParent && child.Segment.StartsWith('.') && child.Metadata?.PropertyInfo is { } property
                && property.GetIndexParameters().Length == 0 && property.DeclaringType?.IsInstanceOfType(baseline) == true)
            {
                Revert(child, property.GetValue(baseline));
            }
        }
    }

    // A list goes back element by element: what the project added taken out, what it took out put back where it was, what it changed
    // reverted in place. A fixed one keeps its length
    private static void RevertList(PropertyNode node, IList baseline)
    {
        var list = (IList)node.GetValue()!;
        if (list.IsFixedSize)
        {
            for (var i = 0; i < Math.Min(list.Count, baseline.Count) && i < node.Children.Count; i++)
            {
                Revert(node.Children[i], baseline[i]);
            }

            return;
        }

        var keys = list.Cast<object?>().Select(KeyOf).ToList();
        var baselineKeys = baseline.Cast<object?>().Select(KeyOf).ToList();
        for (var i = 0; i < baseline.Count; i++)
        {
            if (i < keys.Count && keys[i] == baselineKeys[i])
            {
                continue;
            }

            var later = keys.IndexOf(baselineKeys[i], Math.Min(i + 1, keys.Count));
            if (later > i)
            {
                for (var k = later - 1; k >= i; k--)
                {
                    node.RemoveElement(node.Children[k]);
                    keys.RemoveAt(k);
                }

                continue;
            }

            var takenOut = i < keys.Count && baselineKeys.IndexOf(keys[i], i + 1) > i;
            if (i < keys.Count && !takenOut)
            {
                Revert(node.Children[i], baseline[i]);
                keys[i] = baselineKeys[i];
                continue;
            }

            if (baseline[i] is { } element && node.InsertElement(i, element) != null)
            {
                keys.Insert(i, baselineKeys[i]);
            }
        }

        while (keys.Count > baseline.Count && node.Children.Count > 0)
        {
            node.RemoveElement(node.Children[^1]);
            keys.RemoveAt(keys.Count - 1);
        }
    }

    // Set whole: plain values, links, enums (flags too), a value of another kind or none, what has no nodes of its parts, a custom editor's
    // and one made anew by its getter
    private static bool HasPartsToRevert(PropertyNode node, object? current, object? baseline)
    {
        if (current == null || baseline == null || current.GetType() != baseline.GetType() || current is LabURI || PropertyGraphBuilder.IsLeaf(current.GetType()))
        {
            return false;
        }

        return node.Children.Count > 0 && node.FindChild("[custom_editor]") == null && node.Metadata?.Editable?.IsComputed != true;
    }

    private static bool CanSet(PropertyNode node) => node.SetValueDelegate != null || node.Index != null || node.Metadata?.PropertyInfo.SetMethod != null;

    private static string KeyOf(object? value) => value == null ? "null" : JToken.FromObject(value).ToString(Formatting.None);

    private static bool IsSame(object? current, object? baseline)
    {
        return PropertyNode.IsSameValue(current, baseline) || (current != null && baseline != null && current.GetType() == baseline.GetType() && KeyOf(current) == KeyOf(baseline));
    }

    private static bool JsonValuesSame(JToken? first, JToken? second) => JsonValues.Same(first, second);
}
