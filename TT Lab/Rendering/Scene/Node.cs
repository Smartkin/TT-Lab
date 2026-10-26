namespace TT_Lab.Rendering.Scene;

internal class Node : Renderable
{
    public Node(RenderContext context, Renderable? parent = null, string name = "") : base(context, name)
    {
        parent?.AddChild(this);
    }
}