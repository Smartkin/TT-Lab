using GlmSharp;
using TT_Lab.AssetData.Instance;
using TT_Lab.Extensions;

namespace TT_Lab.Tests.Assets;

// A link's object matrix is its chunk matrix's inverse: the inspector keeps them so, values put together of layers (a mod changing only the
// chunk matrix of a link another mod moved) needn't, and the build writes the inverse in place of an object matrix that isn't one
public sealed class ChunkLinkMatrixTests
{
    [Fact]
    public void TheBuildWritesTheChunkMatricesInverse()
    {
        var chunk = mat4.Translate(120.5f, -3, 48) * mat4.RotateY(0.7f);
        var link = new ChunkLink { ChunkMatrix = chunk.ToTwin(), ObjectMatrix = mat4.Translate(1, 2, 3).ToTwin() };

        var written = link.WrittenObjectMatrix(out var isOwn).ToGlm();

        Assert.False(isOwn);
        Assert.True((written * chunk - mat4.Identity).Values1D.All(value => MathF.Abs(value) < 1e-4f));
        // The game's pairs are inverses but for rounding: theirs are written
        var rounded = chunk.Inverse;
        rounded.m30 += 2e-5f;
        link.ObjectMatrix = rounded.ToTwin();
        Assert.Same(link.ObjectMatrix, link.WrittenObjectMatrix(out isOwn));
        Assert.True(isOwn);
    }
}
