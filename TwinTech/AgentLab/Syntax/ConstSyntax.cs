namespace Twinsanity.AgentLab.Syntax;

/// <summary>
/// A const a behaviour declares: <c>const NAME = value;</c>
/// </summary>
public sealed class ConstSyntax
{
    internal ConstSyntax(string name, TextSpan nameSpan, TextSpan span, string valueText, TextSpan valueSpan)
    {
        Name = name;
        NameSpan = nameSpan;
        Span = span;
        ValueText = valueText;
        ValueSpan = valueSpan;
    }

    /// <summary>
    /// The const's name
    /// </summary>
    public string Name { get; }

    /// <summary>
    /// Where the name is
    /// </summary>
    public TextSpan NameSpan { get; }

    /// <summary>
    /// The declaration, from its const keyword through its ;
    /// </summary>
    public TextSpan Span { get; }

    /// <summary>
    /// The value as it's written
    /// </summary>
    public string ValueText { get; }

    /// <summary>
    /// Where the value is
    /// </summary>
    public TextSpan ValueSpan { get; }

    /// <summary>
    /// The declaration and where it is, for debugging
    /// </summary>
    public override string ToString()
    {
        return $"const {Name} = {ValueText} {Span}";
    }
}
