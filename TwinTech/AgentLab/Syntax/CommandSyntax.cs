using System.Collections.Generic;

namespace Twinsanity.AgentLab.Syntax;

/// <summary>
/// What an argument is written as
/// </summary>
public enum ArgumentKind
{
    /// <summary>
    /// A number, signed or not (-0.0, 0x3F800000, 2)
    /// </summary>
    Number,

    /// <summary>
    /// true or false
    /// </summary>
    Bool,

    /// <summary>
    /// A string in quotes
    /// </summary>
    String,

    /// <summary>
    /// A name: a const's, an enum value's (where the definitions say something is referred to, read with them, a
    /// <see cref="Reference"/>)
    /// </summary>
    Const,

    /// <summary>
    /// A tagged literal: Prop(n), Raw(bits), Float(x), Int(x) or Angle(degrees)
    /// </summary>
    Tagged,

    /// <summary>
    /// The fields of a packed parameter, <c>{name = value, ...}</c>
    /// </summary>
    Fields,

    /// <summary>
    /// Anything else: an operation, an array's element
    /// </summary>
    Expression,

    /// <summary>
    /// A value where the definitions say a command or condition reads an object's ID, a collision surface's ID or a particle system's
    /// index, read with them (<see cref="AgentLabScript.Parse"/>): a name, a string, an integer (with its sign), none or any, where the
    /// compiler takes it for a reference
    /// </summary>
    Reference
}

/// <summary>
/// An argument of a command, a condition's parameter or a field's value
/// </summary>
public sealed class ArgumentSyntax
{
    internal ArgumentSyntax(ArgumentKind kind, TextSpan span, string text, AgentLabReferenceSite reference, IReadOnlyList<FieldSyntax> fields)
    {
        Kind = kind;
        Span = span;
        Text = text;
        Reference = reference;
        Fields = fields;
    }

    /// <summary>
    /// What the argument is written as
    /// </summary>
    public ArgumentKind Kind { get; }

    /// <summary>
    /// Where the argument is, the parentheses it's written in included
    /// </summary>
    public TextSpan Span { get; }

    /// <summary>
    /// The argument as it's written
    /// </summary>
    public string Text { get; }

    /// <summary>
    /// What a <see cref="ArgumentKind.Reference"/> refers to, null for any other argument
    /// </summary>
    public AgentLabReferenceKind? ReferenceKind => Reference?.Kind;

    /// <summary>
    /// The reference a <see cref="ArgumentKind.Reference"/> is (its form, what its place refers to and the command or condition it's
    /// given to), the one <see cref="AgentLabScript.References"/> has; null for any other argument
    /// </summary>
    public AgentLabReferenceSite Reference { get; }

    /// <summary>
    /// The fields <see cref="ArgumentKind.Fields"/> gives in the order they're written, none for any other argument
    /// </summary>
    public IReadOnlyList<FieldSyntax> Fields { get; }

    /// <summary>
    /// The argument and where it is, for debugging
    /// </summary>
    public override string ToString()
    {
        return $"{Kind} {Text} {Span}";
    }
}

/// <summary>
/// A command: <c>Name(arguments);</c>
/// </summary>
public sealed class CommandSyntax
{
    internal CommandSyntax(string name, TextSpan nameSpan, TextSpan span, string text, IReadOnlyList<ArgumentSyntax> arguments)
    {
        Name = name;
        NameSpan = nameSpan;
        Span = span;
        Text = text;
        Arguments = arguments;
    }

    /// <summary>
    /// The command's name
    /// </summary>
    public string Name { get; }

    /// <summary>
    /// Where the name is
    /// </summary>
    public TextSpan NameSpan { get; }

    /// <summary>
    /// The command, from its name through its ;
    /// </summary>
    public TextSpan Span { get; }

    /// <summary>
    /// The command as it's written, through its ;
    /// </summary>
    public string Text { get; }

    /// <summary>
    /// The arguments in their order
    /// </summary>
    public IReadOnlyList<ArgumentSyntax> Arguments { get; }

    /// <summary>
    /// The command and where it is, for debugging
    /// </summary>
    public override string ToString()
    {
        return $"{Text} {Span}";
    }
}
