namespace Twinsanity.AgentLab.AbstractSyntaxTree;

internal class ConstDeclarationNode : AgentLabTreeNode
{
    public AssignNode Assign { get; set; }
    public override AgentLabToken? NameToken => (Assign?.Left as ConstNode)?.Token;
    
    public ConstDeclarationNode(AssignNode assign)
    {
        Assign = assign;
    }
}