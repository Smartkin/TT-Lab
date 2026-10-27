using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Reactive;
using System.Reactive.Linq;
using System.Reflection;
using TT_Lab.Assets;
using TT_Lab.Attributes;
using TT_Lab.ViewModels.Editors.Descs;

namespace TT_Lab.ViewModels.Editors.PropertyGraph;

/// <summary>
/// A value of a document's property graph: a property of the document's model or of a value under it, a list's element, or a link's asset
/// (its node <c>[data]</c> under the link). Editors and viewport objects edit values through their nodes, which makes each change a step of
/// the document's history and tells every editor and object showing it
/// </summary>
/// <remarks>
/// A node's <see cref="Path"/> is its parent's plus its own segment: <c>.Name</c> for a property, <c>[3]</c> for an element, <c>[data]</c>
/// for what a link links to (<c>[data].AssetData.Color</c> under a chunk's resource's link). Nodes are made, changed and read on the UI
/// thread (a viewport's provider reads them on its render thread while it makes its objects). Find nodes by walking down from one you have
/// (<see cref="Find"/>), never keep them past a change of the document's structure: an element put in or taken out moves the nodes after it.
/// </remarks>
public class PropertyNode
{
    private bool _isReadOnly;
    private NodePresentation? _presentation;

    /// <summary>
    /// The node's value changed: set through it, or put back by undo and redo, or a value above it replaced
    /// </summary>
    public event Action? Changed;
    internal event Action? ReadOnlyChanged;

    /// <summary>
    /// The property's name, an element's its index in brackets
    /// </summary>
    public string Name { get; }

    // A node's path is its parent's plus its own segment (".Name", "[index]", "[data]"), worked out when asked and kept until the
    // graph's structure changes: putting an element into a big list moves every element after it, renaming them all made an undo of
    // fifty deletions in a chunk take seconds
    private readonly string _initialPath;
    private string _segment;
    private string? _cachedPath;
    private int _cachedVersion = -1;

    /// <summary>
    /// The node's path in its graph, its parent's path and its own segment
    /// </summary>
    public string Path
    {
        get
        {
            if (Parent == null)
            {
                return _initialPath;
            }

            var version = Graph?.StructureVersion ?? -1;
            if (_cachedPath == null || _cachedVersion != version)
            {
                _cachedPath = Parent.Path + _segment;
                _cachedVersion = version;
            }

            return _cachedPath;
        }
    }

    /// <summary>
    /// What the node adds to its parent's path
    /// </summary>
    internal string Segment => _segment;

    /// <summary>
    /// Whether its editors show the value without letting it be changed (<see cref="Attributes.EditorParamWrappers.EditorReadOnlyAttribute"/>,
    /// a linked field's say); setting it tells the editors
    /// </summary>
    public bool IsReadOnly
    {
        get => _isReadOnly;
        set
        {
            if (_isReadOnly == value)
            {
                return;
            }
            
            _isReadOnly = value;
            ReadOnlyChanged?.Invoke();
        }
    }
    /// <summary>
    /// What a linked field makes of how the node's editor shows (<see cref="NodePresentation"/>), none for the editor's own
    /// </summary>
    internal NodePresentation? Presentation
    {
        get => _presentation;
        set
        {
            if (_presentation == value)
            {
                return;
            }

            _presentation = value;
            Graph?.OnPresentationChanged(this);
        }
    }

    internal PropertyGraph? Graph { get; private set; }
    internal object Target { get; set; }
    internal PropertyMetadata? Metadata { get; }
    /// <summary>
    /// The element's index in its list, null for a property
    /// </summary>
    public int? Index { get; internal set; }

    /// <summary>
    /// The value's declared type
    /// </summary>
    public Type PropertyType { get; }

    /// <summary>
    /// The node it's under, null for the graph's root
    /// </summary>
    public PropertyNode? Parent { get; private set; }

    /// <summary>
    /// The nodes under it: a value's properties, a list's elements in their order, a link's <c>[data]</c>. Read it, change the graph through
    /// the nodes' methods
    /// </summary>
    public List<PropertyNode> Children { get; } = [];

    // How many times the children were made again for a value of another type (a camera subtype picked, or taken away with undo),
    // editors showing them make theirs again when it changes
    internal int ChildrenVersion { get; private set; }
    internal Action<PropertyNode, object?>? SetValueDelegate { get; init; }
    internal Func<PropertyNode, object>? GetValueDelegate { get; init; }

    // Setting the node sets its parent's value (a bit of flags): the parent's change is the one change, a click on a flag was two
    // steps to undo
    internal bool SetsParent { get; init; }

    internal PropertyNode(string name, string path, object target, PropertyMetadata? metadata = null, Type? specifiedType = null, int? index = null)
    {
        Name = name;
        _initialPath = path;
        _segment = LastSegment(path);
        Target = target;
        Metadata = metadata;
        PropertyType = specifiedType ?? metadata?.PropertyInfo.PropertyType ?? target.GetType();
        Index = index;
    }

    internal void SetGraph(PropertyGraph graph)
    {
        Graph = graph;
    }

    // The last ".Name" or "[index]" of a path
    private static string LastSegment(string path)
    {
        var start = Math.Max(path.LastIndexOf('.'), path.LastIndexOf('['));
        return start <= 0 ? path : path[start..];
    }

    // An element moved to another place of its list
    internal void SetSegment(string segment)
    {
        _segment = segment;
        _cachedPath = null;
    }

    /// <summary>
    /// The child that adds the segment to this node's path, elements by their index first
    /// </summary>
    public PropertyNode? FindChild(string segment)
    {
        if (segment.Length > 2 && segment[0] == '[' && char.IsDigit(segment[1]) && int.TryParse(segment.AsSpan(1, segment.Length - 2), out var index)
            && index >= 0 && index < Children.Count && Children[index]._segment == segment)
        {
            return Children[index];
        }

        foreach (var child in Children)
        {
            if (child._segment == segment)
            {
                return child;
            }
        }

        return null;
    }

    internal void InitPropertyLinks()
    {
        foreach (var childNode in Children)
        {
            childNode.InitPropertyLinks();
        }
        
        var links = Metadata?.FieldReactors;
        if (links == null)
        {
            return;
        }
        
        if (Parent == null)
        {
            return;
        }

        foreach (var (prop, reactors) in links)
        {
            var linkedProp = Parent.Find(prop);
            if (linkedProp == null)
            {
                Log.WriteLine($"Linked property {prop} not found!", Log.LogType.Warning);
                continue;
            }

            // Nodes get indexed again when what's around them changes
            if (_fieldReactorHandlers.ContainsKey(linkedProp))
            {
                continue;
            }

            _fieldReactorHandlers.Add(linkedProp, () => LinkedPropOnChanged(linkedProp, reactors));
            linkedProp.Changed += _fieldReactorHandlers[linkedProp];
            foreach (var reactor in reactors)
            {
                reactor.Linked(this, linkedProp);
            }
        }
    }

    private void LinkedPropOnChanged(PropertyNode prop, List<IFieldChange> reactors)
    {
        // A field pasted over gets the copied value, an object's type pasted along with its lists doesn't fit them to the type
        if (Graph?.IsReplaying == true || Graph?.IsPastedOver(this) == true)
        {
            foreach (var reactor in reactors)
            {
                reactor.Linked(this, prop);
            }

            return;
        }

        Graph?.BeginConsequences();
        try
        {
            foreach (var reactor in reactors)
            {
                reactor.DataChanged(this, prop);
            }
        }
        finally
        {
            Graph?.EndConsequences();
        }
    }

    /// <summary>
    /// The node at the path below this one, <see cref="Find"/>
    /// </summary>
    public PropertyNode? this[string path] => Find(path);

    /// <summary>
    /// The node at the path below this one: property names with dots between them, <c>[index]</c> for elements and <c>[data]</c> for a link's
    /// asset (<c>Position</c>, <c>Links[0]</c>, <c>[data].AssetData.Color</c>)
    /// </summary>
    /// <returns>The node, null when there's none at the path</returns>
    public PropertyNode? Find(string path)
    {
        var doIndexing = path.StartsWith('[');
        Debug.Assert(Graph != null, "PropertyGraph must not be null!");
        return Graph[$"{Path}{(doIndexing ? "" : ".")}{path}"];
    }

    internal void AddChild(PropertyNode child)
    {
        child.Parent = this;
        Children.Add(child);
    }

    /// <summary>
    /// How many elements the game takes in the list (<see cref="DocumentCollectionViewModel.MaxCount"/>), none when it takes any number.
    /// Adding stops there, undo and redo still put back what they took out
    /// </summary>
    public int? MaxElements => Metadata?.EditorParams is { } parameters && parameters.TryGetValue(DocumentCollectionViewModel.MaxCount, out var max) ? Convert.ToInt32(max) : null;

    /// <summary>
    /// Whether the list has as many elements as the game takes (<see cref="MaxElements"/>)
    /// </summary>
    public bool IsFull => MaxElements is { } max && Children.Count >= max;

    /// <summary>
    /// Puts a new element, made with its type's constructor taking no parameters, at the end of the list: a step of the document's history
    /// </summary>
    /// <returns>The element's node, null when the node isn't a list whose elements can be made</returns>
    public PropertyNode? AddElement()
    {
        if (GetValue() is not IList list || Metadata?.ContainedTypeConstructor == null)
        {
            return null;
        }

        var addedValue = Metadata.ContainedTypeConstructor();
        list.Add(addedValue);
        
        var childPath = $"{Path}[{Children.Count}]";
        var nodeMetadata = Metadata;
        if (nodeMetadata != null)
        {
            nodeMetadata = nodeMetadata.ForParts();
        }
        var index = Children.Count;
        var node = PropertyGraphBuilder.BuildNode(list, nodeMetadata, childPath, Graph!.Tracker, innerType: addedValue.GetType(), index: index);
        AddChild(node);
        Graph.Index(node);
        RaiseStructureChange(PropertyChangeKind.Insert, index, addedValue);
        return node;
    }

    /// <summary>
    /// Puts the value into the list at the index, the elements after it move along with their nodes: a step of the document's history
    /// </summary>
    /// <returns>The element's node, null when the node isn't a list that can grow</returns>
    public PropertyNode? InsertElement(int index, object value)
    {
        if (GetValue() is not IList list || list.IsFixedSize)
        {
            return null;
        }

        list.Insert(index, value);
        var nodeMetadata = Metadata;
        if (nodeMetadata != null)
        {
            nodeMetadata = nodeMetadata.ForParts();
        }

        var node = PropertyGraphBuilder.BuildNode(list, nodeMetadata, $"{Path}[{index}]", Graph!.Tracker, innerType: value.GetType(), index: index);
        node.Parent = this;
        Children.Insert(index, node);
        PropertyGraphBuilder.RebuildCollection(this);
        Graph.Index(node);
        RaiseStructureChange(PropertyChangeKind.Insert, index, value);
        return node;
    }

    /// <summary>
    /// Takes the element out of the list by its place (the list can have equal elements before it): a step of the document's history
    /// </summary>
    /// <param name="value">The element's node, one of <see cref="Children"/></param>
    public void RemoveElement(PropertyNode value)
    {
        var index = Children.IndexOf(value);
        if (GetValue() is not IList list || index < 0)
        {
            return;
        }
        
        var removed = value.GetValue();
        list.RemoveAt(index);
        Children.RemoveAt(index);
        PropertyGraphBuilder.RebuildCollection(this);
        Graph!.Deindex(value);
        RaiseStructureChange(PropertyChangeKind.Remove, index, removed);
    }

    /// <summary>
    /// The node's value as the type, its default for null
    /// </summary>
    /// <exception cref="InvalidCastException">The value isn't a <typeparamref name="T"/></exception>
    public T? GetValue<T>()
    {
        var value = GetValue();
        if (value == null)
        {
            return default;
        }
        
        return (T)value;
    }

    /// <summary>
    /// The node's value as the model has it now
    /// </summary>
    public object? GetValue()
    {
        if (GetValueDelegate != null)
        {
            return GetValueDelegate(this);
        }
        
        if (Index.HasValue && Target is IList list)
        {
            return list[Index.Value];
        }
        
        if (Metadata == null)
        {
            return Target;
        }
        
        return Metadata.PropertyInfo.GetValue(Target);
    }

    // NaNs of other bits are other values, shaders keep bits of the tools' memory in theirs and undo couldn't put them back
    internal static bool IsSameValue(object? a, object? b) => (a, b) switch
    {
        (null, null) => true,
        (Single x, Single y) => BitConverter.SingleToInt32Bits(x) == BitConverter.SingleToInt32Bits(y),
        (Double x, Double y) => BitConverter.DoubleToInt64Bits(x) == BitConverter.DoubleToInt64Bits(y),
        _ => a?.Equals(b) == true,
    };

    /// <summary>
    /// Sets the value, on the UI thread: a step of the document's history (changes of one value in a row, typing or a drag, are one step),
    /// the editors and viewport objects showing it told, the fields following it changed with it. The same value (floats by their bits) does
    /// nothing
    /// </summary>
    public void SetValue(object? value)
    {
        var oldValue = GetValue();
        if (IsSameValue(oldValue, value))
        {
            return;
        }
        
        if (SetValueDelegate != null)
        {
            SetValueDelegate(this, value);
            if (SetsParent)
            {
                return;
            }

            UpdateChildrenTarget(value);
            RaiseGraphChange(oldValue, GetValue());
            return;
        }
        
        if (Index.HasValue && Target is IList list)
        {
            list[Index.Value] = value;
            if (PropertyType.IsAssignableTo(typeof(LabURI)))
            {
                PropertyGraphBuilder.RebuildLink(this);
                Graph?.Index(this);
            }
            else if (NeedsNewChildren(oldValue, value))
            {
                RebuildChildren();
            }
            else
            {
                foreach (var childNode in Children)
                {
                    childNode.Target = value!;
                }
            }

            RaiseGraphChange(oldValue, value);
            RaiseDescendantsChanged();
            return;
        }
        
        if (Metadata == null)
        {
            return;
        }
        
        Metadata.PropertyInfo.SetValue(Target, value);
        if (PropertyType.IsAssignableTo(typeof(LabURI)))
        {
            PropertyGraphBuilder.RebuildLink(this);
            Graph?.Index(this);
        }
        else if (NeedsNewChildren(oldValue, value))
        {
            RebuildChildren();
        }
        else
        {
            UpdateChildrenTarget(value);
        }

        RaiseGraphChange(oldValue, value);
        RaiseDescendantsChanged();
    }

    /// <summary>
    /// Sets a value of other values than the ones under the node (an asset's whole data read again from a file): what's under it is made
    /// again for it, the old children would read lists of other lengths. The history hears of it like of any change. An asset's data
    /// replaced is let go of without disposing it, like reading a file again does: data made of the same file shares its internal assets
    /// (a scenery's collision, named after what it's made of), which disposing the old data deleted
    /// </summary>
    internal void ReplaceValue(object? value)
    {
        var oldValue = GetValue();
        if (ReferenceEquals(oldValue, value) || Metadata == null)
        {
            return;
        }

        if (Target is IAsset asset && value is AssetData.AbstractAssetData)
        {
            asset.UnloadData();
        }

        Metadata.PropertyInfo.SetValue(Target, value);
        RebuildChildren();
        RaiseGraphChange(oldValue, value);
        RaiseDescendantsChanged();
    }

    /// <summary>
    /// The value got changed outside the document's editors (a chunk's view following its asset): what's under it is made again for it and
    /// its editors show it. Nothing the graph's history hears of
    /// </summary>
    internal void FollowValue()
    {
        if (PropertyType.IsAssignableTo(typeof(LabURI)))
        {
            PropertyGraphBuilder.RebuildLink(this);
            Graph?.Index(this);
        }
        else if (Children.Count > 0 || PropertyGraphBuilder.CanHaveChildren(GetValue()?.GetType()))
        {
            RebuildChildren();
        }

        Changed?.Invoke();
        RaiseDescendantsChanged();
    }

    // The values under a replaced one are the new value's now, their editors show them again (flags' check boxes after an undo)
    private void RaiseDescendantsChanged()
    {
        foreach (var child in Children)
        {
            child.Changed?.Invoke();
            child.RaiseDescendantsChanged();
        }
    }

    // A value of another type (or none where there was one) has other values in it, the old children would show the old ones
    private bool NeedsNewChildren(object? oldValue, object? newValue)
    {
        if (oldValue?.GetType() == newValue?.GetType())
        {
            return false;
        }

        return PropertyGraphBuilder.CanHaveChildren(oldValue?.GetType()) || PropertyGraphBuilder.CanHaveChildren(newValue?.GetType());
    }

    private void RebuildChildren()
    {
        foreach (var child in Children)
        {
            Graph?.Deindex(child);
        }

        Children.Clear();
        var value = GetValue();
        if (value != null && Graph != null)
        {
            var built = PropertyGraphBuilder.BuildNode(Target, Metadata, Path, Graph.Tracker, value.GetType(), Index);
            // Every child under this node before any gets linked: a linked field is found among its siblings, and before they were
            // looked for under the node they were built in, which isn't in the graph
            var children = built.Children.ToList();
            foreach (var child in children)
            {
                AddChild(child);
            }

            foreach (var child in children)
            {
                Graph.Index(child);
            }
        }

        ChildrenVersion++;
    }

    private void UpdateChildrenTarget(object? newTarget)
    {
        if (newTarget == null)
        {
            return;
        }

        foreach (var childNode in Children)
        {
            if (newTarget.GetType().IsAssignableTo(typeof(LabURI)))
            {
                childNode.Target = AssetManager.Get().GetAsset((LabURI)newTarget);
            }
            else
            {
                childNode.Target = newTarget;
            }

            childNode.UpdateChildrenTarget(childNode.GetValue());
        }
    }

    private readonly Dictionary<PropertyNode, Action> _fieldReactorHandlers = [];

    private void RaiseGraphChange(object? oldValue, object? newValue)
    {
        Debug.Assert(Graph != null, "PropertyGraph must not be null!");
        Graph.NotifyChange(this, oldValue, newValue);
        Changed?.Invoke();
    }

    private void RaiseStructureChange(PropertyChangeKind kind, int index, object? element)
    {
        Debug.Assert(Graph != null, "PropertyGraph must not be null!");
        Graph.NotifyChange(this, kind == PropertyChangeKind.Remove ? element : null, kind == PropertyChangeKind.Insert ? element : null, kind, index);
        Changed?.Invoke();
    }
}