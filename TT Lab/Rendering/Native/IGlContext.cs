using Silk.NET.Core.Contexts;

namespace TT_Lab.Rendering.Native;

internal interface IGlContext : IGLContext
{
    new bool MakeCurrent();
}