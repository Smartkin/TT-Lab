using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Reflection;
using TT_Lab.Attributes;
using TT_Lab.Attributes.EditorParamWrappers;
using TT_Lab.ViewModels.Editors.PropertyGraph;

namespace TT_Lab.ViewModels.Editors;

// What the wrapper attributes, which are the core's data, do to the editors of the properties they're on, by the attribute's type (a
// subclass of one does what it does unless it has its own). A plugin registers what its own attributes do
public static class EditorAttributeAppliers
{
    private const BindingFlags ConditionFlags = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;

    private static readonly ConcurrentDictionary<Type, Applier> Appliers = new();
    private static readonly ConcurrentDictionary<Type, bool> WarnedAbout = new();

    static EditorAttributeAppliers()
    {
        Register<EditorHiddenAttribute>((_, editor) => editor.IsVisible = false);
        Register<EditorReadOnlyAttribute>((_, editor) => editor.IsReadOnly = true);
        Register<EditorHiddenInAttribute>((attribute, editor) => editor.IsVisible = !IsWithin(editor, attribute.EditorName, attribute.PartialComparison));
        Register<EditorCaptionInAttribute>(ApplyCaptionIn);
        Register<EditorHiddenWhenAttribute>(ApplyHiddenWhen);
        RegisterParameter<EditorCollectionItemPrefixAttribute>(EditorParams.ItemCaptionPrefix, attribute => attribute.Caption);
    }

    // The last one registered for a type is what it does
    public static void Register<TAttribute>(Action<TAttribute, DocumentNodeViewModel> applier) where TAttribute : EditorParamWrapperBaseAttribute
    {
        ArgumentNullException.ThrowIfNull(applier);
        Appliers[typeof(TAttribute)] = new Applier((attribute, editor) => applier((TAttribute)attribute, editor), null);
    }

    // An attribute giving the editor a parameter, which its editors get with their metadata's (ParametersOf). An applier writing it into the
    // editor's parameters wrote it into the metadata's, which every editor of the property shares and the metadata cache keeps: what a list's
    // elements were captioned without an editor (the Replace links dialogue, DocumentCollectionViewModel.CaptionOf) depended on whether an
    // editor of the list had been made before
    public static void RegisterParameter<TAttribute>(string parameter, Func<TAttribute, object> value) where TAttribute : EditorParamWrapperBaseAttribute
    {
        ArgumentException.ThrowIfNullOrEmpty(parameter);
        ArgumentNullException.ThrowIfNull(value);
        Appliers[typeof(TAttribute)] = new Applier(null, attribute => new KeyValuePair<string, object>(parameter, value((TAttribute)attribute)));
    }

    internal static bool Applies(Type attributeType) => Find(attributeType) != null;

    // The parameters an editor of the property gets: its metadata's, and what its wrappers give over them in a dictionary of their own
    internal static Dictionary<string, object> ParametersOf(EditorMetadata? metadata)
    {
        var parameters = metadata?.EditorParams ?? [];
        Dictionary<string, object>? given = null;
        foreach (var wrapper in metadata?.EditorParamWrappers ?? [])
        {
            if (Find(wrapper.GetType())?.Parameter is not { } parameter)
            {
                continue;
            }

            var (key, value) = parameter(wrapper);
            given ??= new Dictionary<string, object>(parameters);
            given[key] = value;
        }

        return given ?? parameters;
    }

    internal static void Apply(EditorParamWrapperBaseAttribute attribute, DocumentNodeViewModel editor)
    {
        var type = attribute.GetType();
        if (Find(type) is not { } applier)
        {
            if (WarnedAbout.TryAdd(type, true))
            {
                Log.WriteLine($"No editor applies {type.Name}, it does nothing to the editors of the properties it's on", Log.LogType.Warning);
            }

            return;
        }

        // A parameter came with the editor's parameters
        applier.ToEditor?.Invoke(attribute, editor);
    }

    private static Applier? Find(Type attributeType)
    {
        for (var type = attributeType; type != null && type != typeof(EditorParamWrapperBaseAttribute); type = type.BaseType)
        {
            if (Appliers.TryGetValue(type, out var applier))
            {
                return applier;
            }
        }

        return null;
    }

    private static void ApplyCaptionIn(EditorCaptionInAttribute attribute, DocumentNodeViewModel editor)
    {
        if (!IsWithin(editor, attribute.EditorName, true))
        {
            return;
        }

        if (attribute.Caption != null)
        {
            editor.Caption = attribute.Caption;
        }

        if (attribute.Hint != null)
        {
            editor.Hint = attribute.Hint;
        }
    }

    private static void ApplyHiddenWhen(EditorHiddenWhenAttribute attribute, DocumentNodeViewModel editor)
    {
        var target = editor.Property.Target;
        var type = target.GetType();
        var condition = type.GetProperty(attribute.ConditionMember, ConditionFlags)?.GetValue(target)
                        ?? type.GetField(attribute.ConditionMember, ConditionFlags)?.GetValue(target);
        if (condition is true)
        {
            editor.IsVisible = false;
        }
    }

    // Whether a node above the editor's is named so (or has the name in its own)
    private static bool IsWithin(DocumentNodeViewModel editor, string editorName, bool partialComparison)
    {
        if (string.IsNullOrEmpty(editorName))
        {
            return false;
        }

        var currentParent = editor.Property.Parent;
        while (currentParent != null)
        {
            var isWithin = partialComparison
                ? currentParent.Name.Contains(editorName, StringComparison.InvariantCultureIgnoreCase)
                : currentParent.Name == editorName;
            if (isWithin)
            {
                return true;
            }

            currentParent = currentParent.Parent;
        }

        return false;
    }

    // What an attribute of a type does: something to its editor, or a parameter its editor gets
    private sealed record Applier(
        Action<EditorParamWrapperBaseAttribute, DocumentNodeViewModel>? ToEditor,
        Func<EditorParamWrapperBaseAttribute, KeyValuePair<string, object>>? Parameter);
}
