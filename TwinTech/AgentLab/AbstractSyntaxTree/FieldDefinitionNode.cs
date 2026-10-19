using Twinsanity.TwinsanityInterchange.Common.AgentLab;

namespace Twinsanity.AgentLab.AbstractSyntaxTree;

/// <summary>
/// One field of a packed parameter in a definition: <c>int name : width</c>, <c>sint name : width</c> or <c>bool name</c>
/// </summary>
internal class FieldDefinitionNode : AgentLabTreeNode
{
    public AgentLabToken Token { get; }
    public string Name { get; }
    public AgentLabToken.TokenType Type { get; }
    public int Width { get; }
    /// <summary>
    /// A field the game never reads: scripts don't have it, it's written as the 0xCD filler's bits
    /// </summary>
    public bool Unread { get; init; }
    /// <summary>
    /// What an int field refers to (<c>int&lt;object, none = 0xFF&gt; object : 16</c>), null for a plain value
    /// </summary>
    public AgentLabReferenceDef Reference { get; init; }
    public override AgentLabToken? NameToken => Token;

    public FieldDefinitionNode(AgentLabToken name, AgentLabToken type, int width)
    {
        Token = name;
        Name = name.GetValue<string>();
        Type = type.Type;
        Width = width;
    }
}
