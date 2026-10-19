using System.Collections.Generic;
using Twinsanity.TwinsanityInterchange.Common.AgentLab;

namespace Twinsanity.AgentLab.AbstractSyntaxTree;

internal class ParamDefinitionNode : AgentLabTreeNode
{
    public AgentLabToken Token { get; }
    public string Name { get; }
    public TypeNode Type { get; }
    /// <summary>
    /// The fields of a packed parameter, null for a plain one
    /// </summary>
    public List<FieldDefinitionNode> Fields { get; }
    /// <summary>
    /// A parameter the game never reads: scripts don't have it, it's written as the 0xCD filler
    /// </summary>
    public bool Unread { get; set; }
    /// <summary>
    /// The fields scripts gave it before (its old layout), which they get an error naming the new ones for; null without any
    /// </summary>
    public List<FieldDefinitionNode> OldFields { get; set; }
    /// <summary>
    /// What a plain int parameter refers to (<c>int&lt;surface, any = -1&gt;</c>), null for a plain value or a packed parameter, whose
    /// fields have their own
    /// </summary>
    public AgentLabReferenceDef Reference { get; set; }
    public override AgentLabToken? NameToken => Token;
    
    public ParamDefinitionNode(AgentLabToken token, TypeNode type)
    {
        Token = token;
        Name = token.GetValue<string>();
        Type = type;
    }

    public ParamDefinitionNode(AgentLabToken token, List<FieldDefinitionNode> fields)
    {
        Token = token;
        Name = token.GetValue<string>();
        Type = new TypeNode(new AgentLabToken(AgentLabToken.TokenType.PackedType, "packed"));
        Fields = fields;
    }
}
