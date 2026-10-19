using System;
using System.Collections.Concurrent;
using System.Reflection;
using TT_Lab.Attributes;
using TT_Lab.Attributes.EditorParamWrappers;

namespace TT_Lab.ViewModels.Editors;

// What the wrapper attributes, which are the core's data, do to the editors of the properties they're on, by the attribute's type (a
// subclass of one does what it does unless it has its own). A plugin registers what its own attributes do
public static class EditorAttributeAppliers
{
    private const BindingFlags ConditionFlags = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;

    private static readonly ConcurrentDictionary<Type, Action<EditorParamWrapperBaseAttribute, DocumentNodeViewModel>> Appliers = new();
    private static readonly ConcurrentDictionary<Type, bool> WarnedAbout = new();

    static EditorAttributeAppliers()
    {
        Register<EditorHiddenAttribute>((_, editor) => editor.IsVisible = false);
        Register<EditorReadOnlyAttribute>((_, editor) => editor.IsReadOnly = true);
        Register<EditorHiddenInAttribute>((attribute, editor) => editor.IsVisible = !IsWithin(editor, attribute.EditorName, attribute.PartialComparison));
        Register<EditorCaptionInAttribute>(ApplyCaptionIn);
        Register<EditorHiddenWhenAttribute>(ApplyHiddenWhen);
        Register<EditorCollectionItemPrefixAttribute>((attribute, editor) => editor.EditorParameters[EditorParams.ItemCaptionPrefix] = attribute.Caption);
    }

    // The last one registered for a type is what it does
    public static void Register<TAttribute>(Action<TAttribute, DocumentNodeViewModel> applier) where TAttribute : EditorParamWrapperBaseAttribute
    {
        ArgumentNullException.ThrowIfNull(applier);
        Appliers[typeof(TAttribute)] = (attribute, editor) => applier((TAttribute)attribute, editor);
    }

    internal static bool Applies(Type attributeType) => Find(attributeType) != null;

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

        applier(attribute, editor);
    }

    private static Action<EditorParamWrapperBaseAttribute, DocumentNodeViewModel>? Find(Type attributeType)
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
}
