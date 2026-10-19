namespace TT_Lab.Attributes.EditorParamWrappers;

// Hidden while the property's owner's member of the name (a property or field, public or not) is true
public class EditorHiddenWhenAttribute(string conditionMember) : EditorParamWrapperBaseAttribute
{
    public string ConditionMember => conditionMember;
}
