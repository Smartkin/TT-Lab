namespace TT_Lab.Attributes.EditorParamWrappers;

/// <summary>
/// Hidden while the property's owner's member of the name (a <see cref="bool"/> property or field, public or not) is true, as the editor
/// is made (a default chunk's sky)
/// </summary>
/// <param name="conditionMember">The member's name, <c>nameof</c> it</param>
public class EditorHiddenWhenAttribute(string conditionMember) : EditorParamWrapperBaseAttribute
{
    /// <summary>
    /// The member's name
    /// </summary>
    public string ConditionMember => conditionMember;
}
