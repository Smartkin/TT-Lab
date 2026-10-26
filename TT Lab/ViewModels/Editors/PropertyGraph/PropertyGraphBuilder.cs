using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.Linq;
using System.Reflection;
using TT_Lab.AssetData;
using TT_Lab.Assets;
using TT_Lab.Assets.Overrides;

namespace TT_Lab.ViewModels.Editors.PropertyGraph;

internal static class PropertyGraphBuilder
{
    /// <param name="assetRead">Told about every asset the graph reads the data of, once each, before it's read</param>
    /// <param name="overrides">The views of a chunk's document made again over the same data, with what it edited in them</param>
    public static PropertyGraph Build(IDocumentModel document, Action<IAsset>? assetRead = null, ChunkOverrideSession? overrides = null)
    {
        // A chunk's document edits the assets it shares with other chunks through its views of them, every document the game's assets
        // through the project's overrides of them
        var graphTracker = new PropertyGraphTracker
        {
            Overrides = document is LevelChunk chunk ? overrides ?? new ChunkOverrideSession(chunk) : null,
            Layers = new LayerSession(),
            AssetRead = assetRead
        };
        var rootNode = BuildNode(document, null, "Root", graphTracker);
        return new PropertyGraph(rootNode, graphTracker);
    }

    public static void RebuildCollection(PropertyNode node)
    {
        BuildCollection(node, node.GetValue()!, node.Path, node.Graph!.Tracker);
    }

    public static void RebuildLink(PropertyNode node)
    {
        node.Children.Clear();
        BuildLink(node, node.Path, node.Graph!.Tracker);
    }

    // Whether values of the type get nodes of their own for what's in them
    public static bool CanHaveChildren(Type? type) => type != null && !IsLeaf(type) && !IsLink(type);

    public static PropertyNode BuildNode(object target, PropertyMetadata? property, string path, PropertyGraphTracker tracker, Type? innerType = null, int? index = null)
    {
        var name = innerType?.Name ?? property?.PropertyInfo.Name ?? target.GetType().Name;
        var node = new PropertyNode(name, path, target, property, specifiedType: innerType, index: index);
        var type = innerType ?? property?.PropertyInfo.PropertyType ?? target.GetType();

        if (IsEnumFlags(type))
        {
            BuildEnumFlagsCollection(node, node.GetValue()!, path);
            return node;
        }

        if (IsLeaf(type))
        {
            return node;
        }

        if (IsLink(type))
        {
            BuildLink(node, path, tracker);
            return node;
        }

        if (IsIndexableCollection(type))
        {
            BuildCollection(node, node.GetValue()!, path, tracker);
            return node;
        }

        if (property?.Editable?.IsComputed == true)
        {
            BuildComputedParts(node, path);
            return node;
        }

        BuildObject(node, node.GetValue()!, path, tracker);
        return node;
    }

    // A value its getter makes anew every time (the scenery's bounds, the vectors of their middle and half size): its parts are read from the
    // value the getter gives and set by setting the whole value, like a bit of flags, and parts of parts the same way down to the plain
    // ones. The whole value is what changes, what the history keeps
    private static void BuildComputedParts(PropertyNode node, string path)
    {
        if (node.GetValue() is not { } value)
        {
            return;
        }

        foreach (var part in DocumentMetadataCache.Get(value.GetType()).Properties)
        {
            var name = part.PropertyInfo.Name;
            var partNode = new PropertyNode(name, $"{path}.{name}", value, part)
            {
                SetsParent = true,
                GetValueDelegate = partNode => part.PropertyInfo.GetValue(partNode.Parent!.GetValue())!,
                SetValueDelegate = (partNode, partValue) =>
                {
                    // The getter's value is a copy already
                    var whole = partNode.Parent!.GetValue()!;
                    part.PropertyInfo.SetValue(whole, partValue);
                    partNode.Parent.SetValue(whole);
                },
            };
            node.AddChild(partNode);
            if (!IsLeaf(part.PropertyInfo.PropertyType))
            {
                BuildComputedParts(partNode, $"{path}.{name}");
            }
        }
    }

    private static void BuildEnumFlagsCollection(PropertyNode node, object enumFlags, string path)
    {
        var enumValues = Enum.GetValues(node.PropertyType);
        var shiftIdx = 0;
        foreach (var enumValue in enumValues)
        {
            var childPath = $"{path}.{enumValue}";
            var child = new PropertyNode($"{enumValue}", childPath, enumFlags, node.Metadata?.ForParts(), index: shiftIdx)
            {
                SetsParent = true,
                SetValueDelegate = (property, value) =>
                {
                    var currentValue = Convert.ToUInt64(property.Target);
                    var shiftValue = (UInt64)(1UL << (property.Index!));
                    var setOrUnset = (bool)value!;
                    if (setOrUnset)
                    {
                        currentValue |= shiftValue;
                    }
                    else
                    {
                        currentValue &= ~shiftValue;
                    }

                    // The flags stay their enum, a bare number would make the history start over as a change of type
                    var converted = Enum.ToObject(property.Parent!.PropertyType, currentValue);
                    property.Parent?.SetValue(converted);
                },
                GetValueDelegate = (property) =>
                {
                    var currentValue = Convert.ToUInt64(property.Target);
                    var shiftValue = (UInt64)(1UL << (property.Index!));
                    return (currentValue & shiftValue) != 0;
                }
            };
            node.AddChild(child);
            shiftIdx++;
        }
    }

    private static void BuildLink(PropertyNode node, string path, PropertyGraphTracker tracker)
    {
        var uri = node.GetValue<LabURI>();
        if (uri == LabURI.Empty || uri == null)
        {
            return;
        }

        var setBranchLimit = false;
        if (node.Metadata?.Editable?.MaxLinkGraphDepth is not null && node.Metadata?.Editable?.MaxLinkGraphDepth != -1)
        {
            tracker.SetMaxDepth((int)node.Metadata?.Editable?.MaxLinkGraphDepth!);
            setBranchLimit = true;
        }
        
        var asset = AssetManager.Get().GetAsset(uri);
        tracker.Read(asset);
        asset.GetData<AbstractAssetData>(); // Load the asset data
        if (tracker.Overrides is { } overrides && overrides.IsShared(asset))
        {
            asset = overrides.GetView(asset);
        }

        var childPath = $"{path}[data]";
        var child = new PropertyNode(asset.Type.Name, childPath, asset, specifiedType: asset.Type)
        {
            SetValueDelegate = (property, value) =>
            {
                property.Target = value;
                RebuildLink(property);
            }
        };
        node.AddChild(child);
        tracker.AddDataNode(asset, child);

        // Links cut short used to stay entered, and later links to the same asset got no properties
        try
        {
            if (!tracker.Enter(uri))
            {
                return;
            }

            try
            {
                if (!tracker.DepthExceeded())
                {
                    BuildObject(child, asset, childPath, tracker);
                }
            }
            finally
            {
                tracker.Exit(uri);
            }
        }
        finally
        {
            if (setBranchLimit)
            {
                tracker.SetMaxDepth(-1);
            }
        }
    }

    private static void BuildCollection(PropertyNode node, object collection, string path, PropertyGraphTracker tracker)
    {
        if (collection is not IList list)
        {
            return;
        }

        for (var i = 0; i < list.Count; ++i)
        {
            if (node.Children.Count > i)
            {
                node.Children[i].SetSegment($"[{i}]");
                node.Children[i].Index = i;
                continue;
            }
            
            var item = list[i];
            if (item == null)
            {
                continue;
            }

            var childPath = $"{path}[{i}]";
            var nodeMetadata = node.Metadata;
            if (nodeMetadata != null)
            {
                nodeMetadata = nodeMetadata.ForParts();
            }
            
            var child = BuildNode(collection, nodeMetadata, childPath, tracker, innerType: item.GetType(), index: i);
            node.AddChild(child);
        }
    }

    private static void BuildObject(PropertyNode node, object? target, string path, PropertyGraphTracker tracker)
    {
        if (target == null)
        {
            return;
        }
        
        var metadata = DocumentMetadataCache.Get(target.GetType());
        if (metadata.Editable != null)
        {
            var customEditorNode =
                new PropertyNode($"CustomEditor_{path}", $"{path}[custom_editor]", target, new PropertyMetadata
                {
                    Editable = metadata.Editable,
                    EditorDescType = metadata.EditorDescType,
                    EditorParams = metadata.EditorParams,
                    EditorParamWrappers = metadata.EditorParamWrappers,
                    FieldReactors = metadata.FieldReactors,
                    PropertyInfo = node.Metadata!.PropertyInfo,
                }, target.GetType())
                {
                    GetValueDelegate = propertyNode => propertyNode.Target,
                    // What the custom editor makes anew is its parent's value (a picture or a sound replacing the asset's data): set
                    // as its own, the parent's property was set on the value itself and threw
                    SetValueDelegate = (propertyNode, value) => propertyNode.Parent!.SetValue(value),
                    SetsParent = true
                };
            node.AddChild(customEditorNode);
            return;
        }
        foreach (var prop in metadata.Properties)
        {
            var value = prop.PropertyInfo.GetValue(target);
            if ((value == null && prop.Editable?.IsConstructible != true) || IsExcludedType(prop.PropertyInfo.PropertyType))
            {
                continue;
            }
            
            var childPath = $"{path}.{prop.PropertyInfo.Name}";
            var child = BuildNode(target, prop, childPath, tracker);
            node.AddChild(child);
        }
    }

    internal static bool IsLeaf(Type type)
    {
        return type.IsPrimitive || type.IsEnum || type == typeof(string) || type == typeof(decimal);
    }

    private static bool IsExcludedType(Type type)
    {
        return type == typeof(DummyData);
    }

    private static bool IsEnumFlags(Type type)
    {
        return type.IsEnum && type.GetCustomAttribute<FlagsAttribute>() != null;
    }

    internal static bool IsIndexableCollection(Type type)
    {
        return type.IsArray || typeof(IList).IsAssignableFrom(type);
    }

    private static bool IsLink(Type type)
    {
        return type == typeof(LabURI);
    }
}

internal class PropertyGraphTracker
{
    public ChunkOverrideSession? Overrides { get; init; }

    /// <summary>
    /// What the document's editors show of the game's assets' layers, every document has one
    /// </summary>
    public LayerSession? Layers { get; init; }

    public Action<IAsset>? AssetRead { get; init; }

    private readonly HashSet<LabURI> _read = [];

    public void Read(IAsset asset)
    {
        if (AssetRead != null && _read.Add(asset.URI))
        {
            AssetRead(asset);
        }
    }

    // Every link's data node by the asset it shows (a chunk's view of a shared one): one asset is a node under each of its links. Nodes
    // taken out of the graph stay until they're asked for
    private readonly Dictionary<IAsset, List<PropertyNode>> _dataNodes = new(ReferenceEqualityComparer.Instance);

    internal void AddDataNode(IAsset asset, PropertyNode node)
    {
        if (!_dataNodes.TryGetValue(asset, out var nodes))
        {
            nodes = [];
            _dataNodes[asset] = nodes;
        }

        nodes.Add(node);
    }

    internal IReadOnlyList<PropertyNode> DataNodesOf(IAsset asset, Func<PropertyNode, bool> isInGraph)
    {
        if (!_dataNodes.TryGetValue(asset, out var nodes))
        {
            return [];
        }

        nodes.RemoveAll(node => !isInGraph(node));
        return nodes.ToList();
    }

    private readonly HashSet<LabURI> _currentVisits = [];
    private readonly HashSet<LabURI> _trackedUris = [];
    private int _maxDepth = -1;
    private int _currentDepth = 0;

    public IReadOnlyList<LabURI> ExploredUris => _trackedUris.ToList();

    // Entering an asset already on the way to the link doesn't go deeper, it isn't exited either
    public bool Enter(LabURI uri)
    {
        _trackedUris.Add(uri);
        if (!_currentVisits.Add(uri))
        {
            return false;
        }

        _currentDepth++;
        return true;
    }
    
    public void Exit(LabURI uri)
    {
        _currentDepth--;
        _currentVisits.Remove(uri);
    }

    public void SetMaxDepth(int maxDepth)
    {
        _maxDepth = maxDepth;
    }

    public bool DepthExceeded()
    {
        return _maxDepth != -1 && _currentDepth >= _maxDepth;
    }

    public bool IsInPath(LabURI uri)
    {
        return _currentVisits.Contains(uri);
    }
}