using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Reflection;
using TT_Lab.Attributes;
using TT_Lab.Attributes.EditorParamWrappers;
using TT_Lab.Plugins;
using TT_Lab.ViewModels.Editors.PropertyGraph;

namespace TT_Lab.ViewModels.Editors;

/// <summary>
/// What the editor attributes (<see cref="EditorParamWrapperBaseAttribute"/>s, which are the core's data) do to the editors of the
/// properties they're on, by the attribute's type (a subclass of one does what it does unless it has its own). A plugin's editor part
/// registers what its core part's attributes do
/// </summary>
/// <remarks>
/// An attribute that changes how its editor looks (hidden, read-only, its caption) is registered with <see cref="Register{TAttribute}"/>;
/// one that gives its editor a parameter (<see cref="EditorParams"/>, a plugin editor's own) with
/// <see cref="RegisterParameter{TAttribute}"/>, never by writing into an editor's parameters: every editor of the property shares those,
/// and what a list's elements are captioned without an editor would depend on whether one had been made.
/// </remarks>
public static class EditorAttributeAppliers
{
    private const BindingFlags ConditionFlags = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;

    private static readonly ConcurrentDictionary<Type, Applier> Appliers = new();
    private static readonly ConcurrentDictionary<Type, bool> WarnedAbout = new();

    static EditorAttributeAppliers()
    {
        ExtensionLedger.AddRegistry(nameof(EditorAttributeAppliers), key => Appliers.TryRemove((Type)key, out _));
        using var ttLab = ExtensionLedger.AsTtLab();
        Register<EditorHiddenAttribute>((_, editor) => editor.IsVisible = false);
        Register<EditorReadOnlyAttribute>((_, editor) => editor.IsReadOnly = true);
        Register<EditorHiddenInAttribute>((attribute, editor) => editor.IsVisible = !IsWithin(editor, attribute.EditorName, attribute.PartialComparison));
        Register<EditorCaptionInAttribute>(ApplyCaptionIn);
        Register<EditorHiddenWhenAttribute>(ApplyHiddenWhen);
        RegisterParameter<EditorCollectionItemPrefixAttribute>(EditorParams.ItemCaptionPrefix, attribute => attribute.Caption);
    }

    /// <summary>
    /// What an attribute of the type does to the editors of the properties it's on (its caption, hint, visibility, read-only state), run on
    /// the UI thread as each editor is made, before its desc's <c>Finish</c>. The last one registered for a type is what it does; a plugin's
    /// (its attribute's or its function's) can't take the place of TT Lab's or another plugin's, which is refused with a warning naming both.
    /// What a plugin's throws is logged once, the editor shown with what it did before
    /// </summary>
    /// <example>
    /// The test plugin's remark, its core part's attribute, captioning and hiding editors:
    /// <code>
    /// EditorAttributeAppliers.Register&lt;NoteRemarkAttribute&gt;((remark, editor) =>
    /// {
    ///     editor.Caption = remark.Caption;
    ///     if (remark.Hint != null)
    ///     {
    ///         editor.Hint = remark.Hint;
    ///     }
    /// });
    /// </code>
    /// </example>
    /// <param name="applier">What the attribute does to an editor</param>
    public static void Register<TAttribute>(Action<TAttribute, DocumentNodeViewModel> applier) where TAttribute : EditorParamWrapperBaseAttribute
    {
        ArgumentNullException.ThrowIfNull(applier);
        var owner = ExtensionLedger.OwnerOf(typeof(TAttribute), applier);
        if (ExtensionLedger.Claim(nameof(EditorAttributeAppliers), typeof(TAttribute), owner, typeof(TAttribute).Name))
        {
            var extension = $"what {typeof(TAttribute).Name} does to an editor";
            Appliers[typeof(TAttribute)] = new Applier((attribute, editor) => PluginCallbacks.Run(owner, extension, () => applier((TAttribute)attribute, editor)), null, owner);
        }
    }

    /// <summary>
    /// An attribute of the type gives the editors of the properties it's on a parameter: every editor of the property gets it with the
    /// property's own parameters (<see cref="DocumentNodeViewModel.GetEditorParameter{T}"/>), and so does what reads the property's
    /// parameters without an editor. A plugin's attribute giving a parameter is registered this way. A plugin's value that throws (or is
    /// null) gives no parameter, logged once
    /// </summary>
    /// <example>
    /// TT Lab's own, a list's elements' caption before their index:
    /// <code>
    /// EditorAttributeAppliers.RegisterParameter&lt;EditorCollectionItemPrefixAttribute&gt;(EditorParams.ItemCaptionPrefix, attribute => attribute.Caption);
    /// </code>
    /// </example>
    /// <param name="parameter">The parameter's name</param>
    /// <param name="value">The parameter's value an attribute gives</param>
    // An applier writing it into the editor's parameters wrote it into the metadata's, which every editor of the property shares and the
    // metadata cache keeps: what a list's elements were captioned without an editor (the Replace links dialogue,
    // DocumentCollectionViewModel.CaptionOf) depended on whether an editor of the list had been made before
    public static void RegisterParameter<TAttribute>(string parameter, Func<TAttribute, object> value) where TAttribute : EditorParamWrapperBaseAttribute
    {
        ArgumentException.ThrowIfNullOrEmpty(parameter);
        ArgumentNullException.ThrowIfNull(value);
        var owner = ExtensionLedger.OwnerOf(typeof(TAttribute), value);
        if (ExtensionLedger.Claim(nameof(EditorAttributeAppliers), typeof(TAttribute), owner, typeof(TAttribute).Name))
        {
            var extension = $"the {parameter} {typeof(TAttribute).Name} gives";
            Appliers[typeof(TAttribute)] = new Applier(null, attribute =>
                PluginCallbacks.Call<object?>(owner, extension, () => value((TAttribute)attribute), () => null) is { } given
                    ? new KeyValuePair<string, object>(parameter, given)
                    : null, owner);
        }
    }

    internal static bool Applies(Type attributeType) => Find(attributeType) != null;

    // The parameters an editor of the property gets: its metadata's, and what its wrappers give over them in a dictionary of their own
    internal static Dictionary<string, object> ParametersOf(EditorMetadata? metadata)
    {
        var parameters = metadata?.EditorParams ?? [];
        Dictionary<string, object>? given = null;
        foreach (var wrapper in metadata?.EditorParamWrappers ?? [])
        {
            if (Find(wrapper.GetType())?.Parameter is not { } parameterOf || parameterOf(wrapper) is not { } parameter)
            {
                continue;
            }

            var (key, value) = parameter;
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

        if (applier.ToEditor == null)
        {
            // A parameter came with the editor's parameters
            return;
        }

        // A plugin writing into the metadata's parameters would give them to every editor of the property (RegisterParameter's case)
        if (applier.Owner != null && ReferenceEquals(editor.EditorParameters, editor.Property.Metadata?.EditorParams))
        {
            editor.EditorParameters = new Dictionary<string, object>(editor.EditorParameters);
        }

        applier.ToEditor(attribute, editor);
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

    // What an attribute of a type does: something to its editor, or a parameter its editor gets (none when a plugin's failed), and the plugin
    // that registered it
    private sealed record Applier(
        Action<EditorParamWrapperBaseAttribute, DocumentNodeViewModel>? ToEditor,
        Func<EditorParamWrapperBaseAttribute, KeyValuePair<string, object>?>? Parameter,
        PluginInfo? Owner);
}
