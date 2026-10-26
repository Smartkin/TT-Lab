namespace TT_Lab.Rendering.Scene;

internal class Billboard : Renderable
{
    public Billboard(RenderContext context, string name = "") : base(context, name)
    {
    }

    public bool IsHighlighted { get; set; }

    // Its own color in place of its set's (a plugin's marker, ViewportVisuals.Marker), none for the set's. Set before it's drawn
    public GlmSharp.vec4? Tint { get; set; }

    internal BillboardSet? Set { get; set; }

    /// <summary>
    /// Billboards get drawn by their set, which keeps drawing them until they are released
    /// </summary>
    public void Release()
    {
        Set?.RemoveBillboard(this);
        Set = null;
    }
}
