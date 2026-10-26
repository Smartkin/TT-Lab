using System;
using GlmSharp;
using TT_Lab.Rendering.Objects;

namespace TT_Lab.Rendering.Scene;

internal class Scene : Renderable
{
    public Camera Camera { get; }
    
    public Scene(RenderContext context, string name = "") : base(context, name)
    {
        Camera = new Camera(context);
    }

    public void UpdateResolution(vec2 resolution)
    {
        Camera.SetResolution(resolution);
    }

    private protected override void RenderSelf(float delta)
    {
        Camera.Render(delta);
    }
}