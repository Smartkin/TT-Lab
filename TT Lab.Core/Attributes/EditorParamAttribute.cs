using System;

namespace TT_Lab.Attributes;

/// <summary>
/// A parameter of the property's editor, one of <see cref="EditorParams"/> (or a plugin's editor's own) with its value
/// </summary>
/// <example>
/// <code>
/// [Editable]
/// [EditorParam(EditorParams.BrowseType, typeof(Note))]
/// [EditorParam(EditorParams.IncludeEmpty, true)]
/// public LabURI Next { get; set; } = LabURI.Empty;
/// </code>
/// </example>
/// <param name="param">The parameter's name, an <see cref="EditorParams"/> constant</param>
/// <param name="value">Its value, of the type the parameter takes</param>
[AttributeUsage(AttributeTargets.Property | AttributeTargets.Class, AllowMultiple = true)]
public class EditorParamAttribute(string param, object value) : Attribute
{
    /// <summary>
    /// The parameter's name
    /// </summary>
    public string Param { get; } = param;

    /// <summary>
    /// The parameter's value
    /// </summary>
    public object Value { get; } = value;
}