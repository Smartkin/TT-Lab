using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using Twinsanity.AgentLab;
using Twinsanity.AgentLab.Syntax;

namespace TT_Lab.Assets.Code;

/// <summary>
/// Where a script refers to what it names (Q35): the child behaviour of each state and the objects, collision surfaces and particle systems
/// of its commands and conditions, found the way the compiler binds them with the script's definitions (<see cref="AgentLabReferences.Find(string, string, bool, out AgentLabSyntaxError)"/>).
/// A script that doesn't parse has only what the lexer finds of it (a state's child, <c>state S(COM_X)</c> or <c>state S("res://...")</c>,
/// and any other string that's a URI, of a kind nobody can tell) and is partial: its commands' references aren't known
/// </summary>
internal static class BehaviourScriptLinks
{
    // A state's child behaviour, which has neither none nor any (TwinTech's ReferenceNode.ChildBehaviour)
    private static readonly AgentLabReferenceSpec ChildSpec = new(AgentLabReferenceKind.Behaviour);

    /// <param name="Start">Offset of the reference: the name, the string's opening quote, the number's sign</param>
    /// <param name="End">Offset past it</param>
    /// <param name="Text">The name, the string's text, the number as it's written</param>
    /// <param name="Kind">What it names, none for a string a script that doesn't parse has outside a state's head (or that isn't where a
    /// reference goes)</param>
    /// <param name="Form">How it's written</param>
    /// <param name="Spec">What the place it's written in refers to (its kind, none and any, whether the game masks an object's ID), none for a
    /// string of no reference's place</param>
    internal readonly record struct Reference(int Start, int End, string Text, AgentLabReferenceKind? Kind, AgentLabReferenceForm Form, AgentLabReferenceSpec? Spec = null)
    {
        /// <summary>
        /// A name the script's scope finds what it names by: bare, or a string that isn't a URI
        /// </summary>
        public bool IsName => Form == AgentLabReferenceForm.Name || Form == AgentLabReferenceForm.String && !IsUri;

        public bool IsUri => Form == AgentLabReferenceForm.String && BehaviourReferences.IsUri(Text);

        /// <summary>
        /// A state's child behaviour
        /// </summary>
        public bool IsChild => Kind == AgentLabReferenceKind.Behaviour;

        public TextSpan Span => TextSpan.FromBounds(Start, End);
    }

    /// <summary>
    /// A script's references in the order they're written, and whether the script didn't parse (only the lexer's children and URIs then)
    /// </summary>
    internal sealed record Links(IReadOnlyList<Reference> References, bool IsPartial);

    /// <param name="script">The script's text</param>
    /// <param name="definitions">The definitions it's read with (<see cref="TT_Lab.Project.Project.GetActionDefinitionsFile"/>), none for its
    /// children alone</param>
    /// <param name="commandsOnly">Whether it's a list of commands, an object's command pack</param>
    public static Links Find(string script, string? definitions, bool commandsOnly = false)
    {
        var sites = AgentLabReferences.Find(script, definitions, commandsOnly, out var error);
        if (error != null)
        {
            return new Links(FindLexically(script), true);
        }

        var references = sites.Select(site => new Reference(site.Span.Start, site.Span.End, site.Text, site.Kind, site.Form, site.Spec)).ToList();
        // A URI in a string of no reference's place (what 1.x's GlobalObjectId kept, which the compiler refuses) is still one, of no kind
        var sitesFound = references.ToList();
        foreach (var (token, start, end) in Lex(script))
        {
            if (token.Type == AgentLabToken.TokenType.String && BehaviourReferences.IsUri(token.ToString() ?? string.Empty)
                                                             && !sitesFound.Exists(site => site.Start <= start && end <= site.End))
            {
                references.Add(new Reference(start, end, token.ToString()!, null, AgentLabReferenceForm.String));
            }
        }

        return new Links(references.OrderBy(reference => reference.Start).ToList(), false);
    }

    /// <summary>
    /// What the lexer alone finds: every state's child behaviour (a name or a string) and any other string that's a URI
    /// </summary>
    public static List<Reference> FindLexically(string script)
    {
        var tokens = Lex(script);
        var references = new List<Reference>();
        var children = new HashSet<int>();
        for (var i = 0; i + 4 < tokens.Count; i++)
        {
            if (tokens[i].Token.Type != AgentLabToken.TokenType.State || tokens[i + 1].Token.Type != AgentLabToken.TokenType.Identifier
                || tokens[i + 2].Token.Type != AgentLabToken.TokenType.LeftParen || tokens[i + 4].Token.Type != AgentLabToken.TokenType.RightParen)
            {
                continue;
            }

            var child = tokens[i + 3];
            if (child.Token.Type is not (AgentLabToken.TokenType.Identifier or AgentLabToken.TokenType.String))
            {
                continue;
            }

            children.Add(i + 3);
            var form = child.Token.Type == AgentLabToken.TokenType.Identifier ? AgentLabReferenceForm.Name : AgentLabReferenceForm.String;
            references.Add(new Reference(child.Start, child.End, child.Token.ToString() ?? string.Empty, AgentLabReferenceKind.Behaviour, form, ChildSpec));
        }

        for (var i = 0; i < tokens.Count; i++)
        {
            var (token, start, end) = tokens[i];
            if (token.Type == AgentLabToken.TokenType.String && !children.Contains(i) && BehaviourReferences.IsUri(token.ToString() ?? string.Empty))
            {
                references.Add(new Reference(start, end, token.ToString()!, null, AgentLabReferenceForm.String));
            }
        }

        return references.OrderBy(reference => reference.Start).ToList();
    }

    /// <summary>
    /// The script with the references' text replaced
    /// </summary>
    public static string Replace(string script, IEnumerable<(Reference Reference, string Text)> replacements)
    {
        var builder = new StringBuilder(script);
        foreach (var (reference, text) in replacements.OrderByDescending(replacement => replacement.Reference.Start))
        {
            builder.Remove(reference.Start, reference.End - reference.Start).Insert(reference.Start, text);
        }

        return builder.ToString();
    }

    /// <summary>
    /// How the requester's script names the graph, its URI in quotes when asked or when its name doesn't find it from there, a name that
    /// isn't an identifier in quotes (the one writing rule, <see cref="AgentLabFormat.Reference"/>)
    /// </summary>
    public static string Write(IAsset requester, BehaviourGraph graph, bool asUri)
    {
        return AgentLabFormat.Reference(asUri ? graph.URI.ToString() : BehaviourReferences.ReferenceTo(requester, graph));
    }

    /// <summary>
    /// How the requester's script refers to what a reference of any kind found (<see cref="ScriptReferences.Write"/>)
    /// </summary>
    public static string Write(IAsset requester, ScriptTarget target, bool asUri = false) => ScriptReferences.Write(requester, target, asUri);

    public static string Quote(string uri) => AgentLabFormat.Reference(uri);

    // Every token with where it is in the text, a string's quotes included; a lexer stuck on a character it doesn't know stops there
    private static List<(AgentLabToken Token, int Start, int End)> Lex(string script)
    {
        var tokens = new List<(AgentLabToken, int, int)>();
        using var lexer = new AgentLabLexer(script);
        var last = -1;
        while (true)
        {
            var token = lexer.GetNextToken();
            if (token.Type == AgentLabToken.TokenType.Eof || token.Start <= last)
            {
                break;
            }

            last = token.Start;
            tokens.Add((token, Math.Clamp(token.Start, 0, script.Length), Math.Clamp(token.End, 0, script.Length)));
        }

        return tokens;
    }
}
