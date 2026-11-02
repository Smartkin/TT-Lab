using System.Collections.Generic;

namespace Twinsanity.AgentLab.Syntax;

/// <summary>
/// A behaviour's starter, <c>starter { assigner = { ... } ... }</c>: what lets the behaviour start on its own, its assigners in their order
/// (the first one gets the ID two past the starter's)
/// </summary>
public sealed class StarterSyntax
{
    internal StarterSyntax(TextSpan span, TextSpan openBrace, TextSpan closeBrace, IReadOnlyList<AssignerSyntax> assigners)
    {
        Span = span;
        OpenBrace = openBrace;
        CloseBrace = closeBrace;
        Assigners = assigners;
    }

    /// <summary>
    /// The starter, from its keyword to its closing brace
    /// </summary>
    public TextSpan Span { get; }

    /// <summary>
    /// The brace opening the starter
    /// </summary>
    public TextSpan OpenBrace { get; }

    /// <summary>
    /// The brace closing the starter
    /// </summary>
    public TextSpan CloseBrace { get; }

    /// <summary>
    /// The assigners in their order
    /// </summary>
    public IReadOnlyList<AssignerSyntax> Assigners { get; }

    /// <summary>
    /// The starter and where it is, for debugging
    /// </summary>
    public override string ToString()
    {
        return $"starter of {Assigners.Count} assigners {Span}";
    }
}

/// <summary>
/// An assigner of a starter, <c>assigner = { AssignType = ME; ... }</c>: an agent taking part when the behaviour starts
/// </summary>
public sealed class AssignerSyntax
{
    internal AssignerSyntax(int index, TextSpan span, TextSpan openBrace, TextSpan closeBrace, IReadOnlyList<AssignerFieldSyntax> fields, string text)
    {
        Index = index;
        Span = span;
        OpenBrace = openBrace;
        CloseBrace = closeBrace;
        Fields = fields;
        Text = text;
    }

    /// <summary>
    /// The assigner's place among the starter's, counted from 0
    /// </summary>
    public int Index { get; }

    /// <summary>
    /// The assigner, from its keyword to its closing brace
    /// </summary>
    public TextSpan Span { get; }

    /// <summary>
    /// The brace opening the assigner's fields
    /// </summary>
    public TextSpan OpenBrace { get; }

    /// <summary>
    /// The brace closing the assigner
    /// </summary>
    public TextSpan CloseBrace { get; }

    /// <summary>
    /// Its fields in the order they're written
    /// </summary>
    public IReadOnlyList<AssignerFieldSyntax> Fields { get; }

    /// <summary>
    /// The assigner as it's written
    /// </summary>
    public string Text { get; }

    /// <summary>
    /// The field of the name the compiler takes, the last one written; null when it isn't written
    /// </summary>
    public AssignerFieldSyntax FindField(string name)
    {
        AssignerFieldSyntax found = null;
        foreach (var field in Fields)
        {
            if (field.Name == name)
            {
                found = field;
            }
        }

        return found;
    }

    /// <summary>
    /// The assigner and where it is, for debugging
    /// </summary>
    public override string ToString()
    {
        return $"{Index}: assigner {Span}";
    }
}

/// <summary>
/// A field of an assigner, <c>Name = value;</c>
/// </summary>
public sealed class AssignerFieldSyntax
{
    internal AssignerFieldSyntax(string name, TextSpan nameSpan, string valueText, TextSpan valueSpan, TextSpan span)
    {
        Name = name;
        NameSpan = nameSpan;
        ValueText = valueText;
        ValueSpan = valueSpan;
        Span = span;
    }

    /// <summary>
    /// The field's name (AssignType, RefListIndex, ...)
    /// </summary>
    public string Name { get; }

    /// <summary>
    /// Where the name is
    /// </summary>
    public TextSpan NameSpan { get; }

    /// <summary>
    /// The value as it's written
    /// </summary>
    public string ValueText { get; }

    /// <summary>
    /// Where the value is
    /// </summary>
    public TextSpan ValueSpan { get; }

    /// <summary>
    /// The line, from the name through its ;
    /// </summary>
    public TextSpan Span { get; }

    /// <summary>
    /// The field and where it is, for debugging
    /// </summary>
    public override string ToString()
    {
        return $"{Name} = {ValueText} {Span}";
    }
}
