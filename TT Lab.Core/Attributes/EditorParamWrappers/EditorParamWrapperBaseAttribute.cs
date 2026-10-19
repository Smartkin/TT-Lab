using System;

namespace TT_Lab.Attributes.EditorParamWrappers;

// What an attribute of the kind does to an editor is the editor's (EditorAttributeAppliers), the attribute only holds its data
[AttributeUsage(AttributeTargets.Property |  AttributeTargets.Field, AllowMultiple = true)]
public abstract class EditorParamWrapperBaseAttribute : Attribute;
