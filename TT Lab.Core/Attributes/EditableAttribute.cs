using System;

namespace TT_Lab.Attributes;

/// <summary>
/// A property the inspector shows and edits: data's properties without it aren't shown. The editor is the property type's (text fields for
/// numbers and text, check boxes, link fields for <see cref="Assets.LabURI"/>s, lists, the properties of a class laid out under it), or the
/// one <see cref="Editor"/> names
/// </summary>
/// <remarks>
/// What else an editor gets comes from the property's other attributes: parameters (<see cref="EditorParamAttribute"/> with
/// <see cref="EditorParams"/>), when it's grayed out (<see cref="ReadWhenAttribute"/>), hidden or read-only
/// (<see cref="EditorParamWrappers"/>). Rows go in the order the properties are declared, a base class's first, after the ones with an
/// <see cref="EditorParams.ExplicitOrder"/>. An edit is a step of the document's history, undone and redone by TT Lab.
/// </remarks>
/// <example>
/// <code>
/// [JsonProperty]
/// [Editable(Caption = "Marker color", Hint = "The note's marker in its chunk's scene", Editor = NoteData.ColorEditor)]
/// public uint Color { get; set; }
/// </code>
/// </example>
[AttributeUsage(AttributeTargets.Property | AttributeTargets.Class)]
public class EditableAttribute : Attribute
{
    /// <summary>
    /// The property is shown and edited, with its type's editor unless <see cref="Editor"/> names another
    /// </summary>
    public EditableAttribute()
    {
    }

    /// <summary>
    /// The name the inspector shows, the property's name in words when empty
    /// </summary>
    public string Caption { get; init; } = string.Empty;

    /// <summary>
    /// The tooltip on the property's name, none when null
    /// </summary>
    public string? Hint { get; init; }

    /// <summary>
    /// The editor the value gets in place of its type's: a key of <see cref="EditorKeys"/> or a plugin's own key, which its editor part
    /// registers with TT Lab's <c>EditorDescRegistry.RegisterEditor</c> (<c>smartkin.notes/color</c>). A key nothing registered (a plugin's
    /// whose editor part isn't loaded) gives the type's editor
    /// </summary>
    public string? Editor { get; init; }

    /// <summary>
    /// The side of its editor the caption goes on, left by default
    /// </summary>
    public EditorOrientation Orientation { get; init; }

    /// <summary>
    /// The value can be of the property's type or of the types deriving from it (each made with its constructor): it's shown while it's
    /// null and its editor offers the types to pick from (a camera's subtype)
    /// </summary>
    public bool IsConstructible { get; init; }

    /// <summary>
    /// How many links deep the document follows from a link of the property, loading the linked assets' data and showing their values under
    /// it: every link by default (a package's dependencies follow 2)
    /// </summary>
    public int MaxLinkGraphDepth { get; init; } = int.MaxValue;

    /// <summary>
    /// The getter makes the value anew from other data every time (the scenery's bounds): editing a part of it sets the whole value. Set on
    /// its own a part changed a copy nothing kept
    /// </summary>
    public bool IsComputed { get; init; }

    /// <summary>
    /// The value has no nodes of its parts, its editor replaces it whole (a shader's animation): copying values copies it as the JSON its
    /// asset keeps it as and pasting puts that in whole. Without nodes it wasn't copied at all
    /// </summary>
    public bool IsCopiedWhole { get; init; }
}