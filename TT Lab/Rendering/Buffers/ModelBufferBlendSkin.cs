using System;
using TT_Lab.AssetData.Graphics;
using TT_Lab.Rendering.Factories;
using TT_Lab.Rendering.Shaders;

namespace TT_Lab.Rendering.Buffers;

internal class ModelBufferBlendSkin(RenderContext context, BlendSkinModelBufferBuild build, MaterialFactory materialFactory, MaterialData material) : ModelBuffer(context, build.Model, materialFactory, material)
{
    private readonly RenderContext _context = context;

    public override bool Bind(int shader)
    {
        var initialBind = base.Bind(shader);
        if (!initialBind)
        {
            return false;
        }

        var program = _context.CurrentPass.Program;
        program.SetUniform(KnownUniform.ShapeStart, build.ShapeBuild.ShapeStart);
        _context.Gl.Uniform1(program[KnownUniform.ShapeOffset], build.ShapeBuild.ShapesOffsets);
        
        return true;
    }
}