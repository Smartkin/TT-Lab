namespace Twinsanity.AgentLab.Syntax;

/// <summary>
/// A field a packed argument gives: <c>name = value</c>
/// </summary>
public sealed class FieldSyntax
{
    internal FieldSyntax(string name, TextSpan nameSpan, TextSpan span, ArgumentSyntax value)
    {
        Name = name;
        NameSpan = nameSpan;
        Span = span;
        Value = value;
    }

    /// <summary>
    /// The field's name
    /// </summary>
    public string Name { get; }

    /// <summary>
    /// Where the name is
    /// </summary>
    public TextSpan NameSpan { get; }

    /// <summary>
    /// The field, from its name through its value
    /// </summary>
    public TextSpan Span { get; }

    /// <summary>
    /// The value given, a <see cref="ArgumentKind.Reference"/> where the field refers to something and the script is read with its
    /// definitions
    /// </summary>
    public ArgumentSyntax Value { get; }

    /// <summary>
    /// The field and where it is, for debugging
    /// </summary>
    public override string ToString()
    {
        return $"{Name} = {Value.Text} {Span}";
    }
}
