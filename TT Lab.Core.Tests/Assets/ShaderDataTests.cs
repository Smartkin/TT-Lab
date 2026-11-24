using System.Reflection;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using TT_Lab.AssetData.Graphics.Shaders;
using TT_Lab.Attributes;
using Twinsanity.TwinsanityInterchange.Common;
using Twinsanity.TwinsanityInterchange.Common.ShaderAnimation;

namespace TT_Lab.Tests.Assets;

public class ShaderDataTests
{
    private static Vector4 FromBits(uint x, uint y, uint z, uint w)
    {
        var vector = new Vector4();
        vector.SetBinaryX(x);
        vector.SetBinaryY(y);
        vector.SetBinaryZ(z);
        vector.SetBinaryW(w);
        return vector;
    }

    private static uint[] Bits(Vector4 vector) => [vector.GetBinaryX(), vector.GetBinaryY(), vector.GetBinaryZ(), vector.GetBinaryW()];

    // The HUD's clock material keeps bytes in its vectors, NaNs JSON turned into the same one and the clock came out upside down
    [Fact]
    public void ShaderVectorsKeepTheirBits()
    {
        var shader = new LabShader
        {
            LeftoverVector = FromBits(0xFFFF00FF, 0xFFFF50FF, 0xFFFFFFFF, 0xD1D2FFFF),
            ShaderColor = FromBits(0x3F800000, 0x7F800001, 0x80000000, 0x42800000),
            UvScroll = FromBits(0x00000001, 0x00000101, 0x00000001, 0x00050040)
        };

        var copy = JsonConvert.DeserializeObject<LabShader>(JsonConvert.SerializeObject(shader))!;

        Assert.Equal(Bits(shader.LeftoverVector), Bits(copy.LeftoverVector));
        Assert.Equal(Bits(shader.ShaderColor), Bits(copy.ShaderColor));
        Assert.Equal(Bits(shader.UvScroll), Bits(copy.UvScroll));
    }

    private static readonly string[] Blending =
        [nameof(LabShader.AlphaRegSettingsIndex), nameof(LabShader.UseCustomAlphaRegSettings), nameof(LabShader.SpecOfColA), nameof(LabShader.SpecOfColB), nameof(LabShader.SpecOfAlphaC),
         nameof(LabShader.SpecOfColD), nameof(LabShader.FixedAlphaValue)];

    private static readonly string[] AlphaTesting =
        [nameof(LabShader.ATestMethod), nameof(LabShader.AlphaValueToBeComparedTo), nameof(LabShader.ProcessMethodWhenAlphaTestFailed)];

    // What the inspector grays out of a shader isn't read of its JSON either, whatever its settings
    [Fact]
    public void WhatsGrayedOutIsUnread()
    {
        var random = new Random(5);
        for (var i = 0; i < 300; i++)
        {
            var shader = new LabShader
            {
                ShaderType = random.Next(3) == 0 ? TwinShader.Type.UnlitSkydome : TwinShader.Type.StandardLit, ABlending = TwinShader.AlphaBlending.ON,
                DAlphaTest = (TwinShader.DestinationAlphaTest)random.Next(2), UseCustomAlphaRegSettings = random.Next(2) == 1, SpecOfAlphaC = (TwinShader.AlphaSpecMethod)random.Next(3),
                XScrollSettings = (TwinShader.XScrollFormula)random.Next(5), YScrollSettings = (TwinShader.YScrollFormula)random.Next(5),
                AnimationDrivesColor = random.Next(2) == 1, Animation = random.Next(2) == 1 ? new TwinShaderAnimation() : null
            };
            var unread = LabShader.UnreadOf(JObject.FromObject(shader));
            foreach (var property in typeof(LabShader).GetProperties().Where(property => property.IsDefined(typeof(ReadWhenAttribute))))
            {
                var isRead = property.GetCustomAttributes<ReadWhenAttribute>().All(when => ((IReadRule)Activator.CreateInstance(when.Rule, true)!).IsRead(shader, null));
                Assert.Equal(isRead, !unread.Contains(property.Name));
            }
        }
    }

    // Tests and blending that are off take none of their values, the tools' leftovers are never read
    [Fact]
    public void WhatsSwitchedOffIsUnread()
    {
        var shader = new LabShader { ABlending = TwinShader.AlphaBlending.OFF, ATest = TwinShader.AlphaTest.OFF };
        Assert.Subset(Unread(shader), Blending.Concat(AlphaTesting).ToHashSet());

        shader.ATest = TwinShader.AlphaTest.ON;
        Assert.Empty(AlphaTesting.Intersect(Unread(shader)));
        // The GS blends anti-aliased edges
        shader.AntiAliasing = true;
        Assert.DoesNotContain(nameof(LabShader.AlphaRegSettingsIndex), Unread(shader));
        shader.AntiAliasing = false;
        shader.ABlending = TwinShader.AlphaBlending.ON;
        Assert.Equal([nameof(LabShader.FixedAlphaValue), nameof(LabShader.SpecOfAlphaC), nameof(LabShader.SpecOfColA), nameof(LabShader.SpecOfColB), nameof(LabShader.SpecOfColD)],
            Blending.Intersect(Unread(shader)).Order());
        shader.UseCustomAlphaRegSettings = true;
        shader.SpecOfAlphaC = TwinShader.AlphaSpecMethod.FIX;
        Assert.Equal([nameof(LabShader.AlphaRegSettingsIndex)], Blending.Intersect(Unread(shader)));
        Assert.Subset(Unread(shader), new HashSet<string> { nameof(LabShader.LeftoverVector), nameof(LabShader.UnusedFlag), nameof(LabShader.UnusedValue) });
    }

    private static HashSet<string> Unread(LabShader shader) => LabShader.UnreadOf(JObject.FromObject(shader)).ToHashSet();
}
