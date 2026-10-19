using System.Globalization;

namespace Twinsanity.AgentLab.AbstractSyntaxTree;

/// <summary>
/// A value written where the game reads an object's ID, a collision surface's ID, a particle system's index or a state's child
/// behaviour: a name, a string (a URI, or a name that isn't an identifier), a number, none or any. The parser makes the states' children,
/// the binder the commands' and conditions' references of the definitions
/// </summary>
internal class ReferenceNode : AgentLabTreeNode
{
    // A state's child behaviour, which has neither none nor any
    public static readonly AgentLabReferenceSpec ChildBehaviour = new(AgentLabReferenceKind.Behaviour);

    public AgentLabToken Token { get; }
    public AgentLabReferenceForm Form { get; }
    // The name, the string without its quotes, the number as it's written, or none or any
    public string Text { get; }
    // The value of a number, negative only for a whole word's
    public long Number { get; }
    public AgentLabReferenceSpec Spec { get; }
    public AgentLabReferenceKind Kind => Spec.Kind;
    // Whether the text is a name to look up: written bare, or a string that isn't a URI
    public bool IsName => Form == AgentLabReferenceForm.Name || (Form == AgentLabReferenceForm.String && !Text.StartsWith(AgentLabReferenceSite.UriPrefix, System.StringComparison.Ordinal));
    // What it compiles to once the check or the compiler has worked it out, null before or without a resolver for a name
    public long? Value { get; set; }

    private ReferenceNode(AgentLabToken token, AgentLabReferenceForm form, string text, long number, AgentLabReferenceSpec spec)
    {
        Token = token;
        Form = form;
        Text = text;
        Number = number;
        Spec = spec;
    }

    // A word: none and any are the special values, any other word a name
    public static ReferenceNode OfWord(AgentLabToken token, AgentLabReferenceSpec spec)
    {
        var word = token.GetValue<string>();
        var form = word switch
        {
            NoneWord => AgentLabReferenceForm.None,
            AnyWord => AgentLabReferenceForm.Any,
            _ => AgentLabReferenceForm.Name
        };
        return new ReferenceNode(token, form, word, 0, spec);
    }

    public static ReferenceNode OfString(AgentLabToken token, AgentLabReferenceSpec spec)
    {
        return new ReferenceNode(token, AgentLabReferenceForm.String, token.GetValue<string>(), 0, spec);
    }

    // An integer token, a hex one its bits as an unsigned word, negative when written with a - before it
    public static ReferenceNode OfNumber(AgentLabToken token, bool negative, AgentLabReferenceSpec spec)
    {
        var value = token.GetValue<int>();
        var magnitude = token.IsHexLiteral ? unchecked((uint)value) : (long)value;
        var text = token.IsHexLiteral ? "0x" + unchecked((uint)value).ToString("X", CultureInfo.InvariantCulture) : value.ToString(CultureInfo.InvariantCulture);
        return new ReferenceNode(token, AgentLabReferenceForm.Number, negative ? "-" + text : text, negative ? -magnitude : magnitude, spec);
    }

    public const string NoneWord = "none";
    public const string AnyWord = "any";

    // As it's written, a string in the quotes its text doesn't have
    public override string ToString() => Form != AgentLabReferenceForm.String ? Text : Text.Contains('"') ? $"'{Text}'" : $"\"{Text}\"";
}
