using System;

namespace TT_Lab.Attributes.EditorParamWrappers;

/// <summary>
/// An attribute changing a property's editor: the attribute only holds its data, what it does to an editor is what TT Lab's editor part
/// registers for its type (<c>EditorAttributeAppliers</c>). A plugin's core part declares its own attributes deriving from it, its editor
/// part registers what they do
/// </summary>
/// <remarks>
/// An attribute giving the editor a parameter is registered with <c>EditorAttributeAppliers.RegisterParameter</c>: every editor of the
/// property gets its parameters in a dictionary of its own. One registered with <c>Register</c> that writes into the editor's parameters
/// works on a copy and changes nothing else.
/// </remarks>
/// <example>
/// The test plugin's attribute, its data alone:
/// <code>
/// public sealed class NoteRemarkAttribute(string caption) : EditorParamWrapperBaseAttribute
/// {
///     public string Caption => caption;
///     public string? Hint { get; init; }
/// }
/// </code>
/// </example>
[AttributeUsage(AttributeTargets.Property |  AttributeTargets.Field, AllowMultiple = true)]
public abstract class EditorParamWrapperBaseAttribute : Attribute
{
    /// <summary>
    /// An editor attribute, whose data the deriving attribute holds
    /// </summary>
    protected EditorParamWrapperBaseAttribute()
    {
    }
}
