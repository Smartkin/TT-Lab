using System;
using System.Diagnostics;
using System.Linq;
using System.Runtime.CompilerServices;

namespace TT_Lab.Attributes;

/// <summary>
/// The property follows another field through a change (<see cref="IFieldChange"/>), for a type whose properties can't carry it: given to
/// <c>ForeignPropertyAttributes.Register</c> for a property of TwinTech's or of a plugin's core part (which can't name the editor's
/// <see cref="IFieldChange"/>). A plugin's own data types link their fields with a <c>LinkedFieldSet</c>
/// </summary>
/// <example>
/// The test plugin's editor part linking its core part's <c>NoteMark.Stamp</c> to its <c>Label</c>:
/// <code>
/// ForeignPropertyAttributes.Register(typeof(NoteMark), nameof(NoteMark.Stamp), new EditorLinkedFieldAttribute(typeof(StampChange), nameof(NoteMark.Label)));
/// </code>
/// </example>
[AttributeUsage(AttributeTargets.Property, AllowMultiple = true)]
public class EditorLinkedFieldAttribute : Attribute
{
    /// <summary>
    /// The property follows the field through the change
    /// </summary>
    /// <param name="linkDataChangeAction">The change's type, an <see cref="IFieldChange"/> with a constructor taking no parameters</param>
    /// <param name="linkedField">The field it follows, its path from the property's owner</param>
    public EditorLinkedFieldAttribute(Type linkDataChangeAction, string linkedField)
    {
        LinkedField = linkedField;
        ActionChange = linkDataChangeAction;
        Debug.Assert(ActionChange.GetInterfaces().FirstOrDefault(ifc => ifc.FullName == typeof(IFieldChange).FullName) != null, "Data change action type must implement IFieldChange");
    }
    
    /// <summary>
    /// The field it follows, its path from the property's owner
    /// </summary>
    public string LinkedField { get; }

    /// <summary>
    /// The change's type
    /// </summary>
    public Type ActionChange { get; }
}