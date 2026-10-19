namespace Twinsanity.AgentLab.Syntax;

/// <summary>
/// The condition an if body calls: <c>Name(parameter)</c>
/// </summary>
public sealed class ConditionSyntax
{
    internal ConditionSyntax(string name, TextSpan nameSpan, string parameterText, TextSpan parameterSpan, TextSpan callSpan, ArgumentSyntax parameter)
    {
        Name = name;
        NameSpan = nameSpan;
        ParameterText = parameterText;
        ParameterSpan = parameterSpan;
        CallSpan = callSpan;
        Parameter = parameter;
    }

    /// <summary>
    /// The condition's name
    /// </summary>
    public string Name { get; }

    /// <summary>
    /// Where the name is
    /// </summary>
    public TextSpan NameSpan { get; }

    /// <summary>
    /// The parameter as it's written, null when the parentheses are empty
    /// </summary>
    public string ParameterText { get; }

    /// <summary>
    /// Where the parameter is, an empty span before the closing parenthesis when there's none
    /// </summary>
    public TextSpan ParameterSpan { get; }

    /// <summary>
    /// The call, from the name to the closing parenthesis
    /// </summary>
    public TextSpan CallSpan { get; }

    /// <summary>
    /// The parameter, what it's written as like a command's argument (a <see cref="ArgumentKind.Reference"/> where the condition reads
    /// an object's ID and the script is read with its definitions); null when the parentheses are empty
    /// </summary>
    public ArgumentSyntax Parameter { get; }

    /// <summary>
    /// The call and where it is, for debugging
    /// </summary>
    public override string ToString()
    {
        return $"{Name}({ParameterText}) {CallSpan}";
    }
}
