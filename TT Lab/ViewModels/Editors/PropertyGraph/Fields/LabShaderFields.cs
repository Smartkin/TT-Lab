using System;
using TT_Lab.AssetData.Graphics.Shaders;
using TT_Lab.Attributes;
using Twinsanity.TwinsanityInterchange.Common;

namespace TT_Lab.ViewModels.Editors.PropertyGraph.Fields;

// A shader's integer and floats are shown for what its type reads of them
internal sealed class LabShaderFields : LinkedFieldSet<LabShader>
{
    public LabShaderFields()
    {
        Link(nameof(LabShader.IntParam), nameof(LabShader.ShaderType), new ShaderParams());
        Link(nameof(LabShader.FloatParam), nameof(LabShader.ShaderType), new ShaderParams());
    }

    /// <summary>
    /// What the shader's type reads of its integer and floats (the decomp's cloth, screen copy and wave shaders: their readers and frame
    /// updates), each shown captioned by what it is and the rest hidden
    /// </summary>
    private sealed class ShaderParams : IFieldChange
    {
        private const String TurnsSpeed = "How fast the waves' phases go round, in turns a second";

        public void DataChanged(PropertyNode listeningNode, PropertyNode changedNode)
        {
            if (listeningNode.Target is not LabShader shader)
            {
                return;
            }

            if (listeningNode.Name == nameof(LabShader.IntParam))
            {
                listeningNode.Presentation = ModeOf(shader.ShaderType);
                return;
            }

            var (list, elements) = FloatsOf(shader.ShaderType);
            listeningNode.Presentation = list;
            foreach (var element in listeningNode.Children)
            {
                var index = element.Index ?? 0;
                element.Presentation = index < elements.Length ? elements[index] : NodePresentation.Hidden;
            }
        }

        public void Linked(PropertyNode listeningNode, PropertyNode changedNode) => DataChanged(listeningNode, changedNode);

        private static NodePresentation ModeOf(TwinShader.Type type) => type switch
        {
            TwinShader.Type.UnlitClothDeformation => new NodePresentation(false, "Wave Mode", "0: the waves are the sines of their phases, 1: their cosines " +
                "(the phases going round at the speed); from 2 on the phases move toward random places by the speed and are the waves themselves"),
            TwinShader.Type.UnlitClothDeformation2 => new NodePresentation(false, "Wave Mode", "0: the waves are the sines of their phases, 1: their " +
                "cosines, 2: the cosines times the cosine of a second phase going twice as fast (V's 2.3 times), the speed then in radians a second"),
            _ => NodePresentation.Hidden,
        };

        private static (NodePresentation List, NodePresentation[] Elements) FloatsOf(TwinShader.Type type)
        {
            var hidden = NodePresentation.Hidden;
            return type switch
            {
                TwinShader.Type.UnlitClothDeformation => (new NodePresentation(false, "Waves"),
                [
                    new NodePresentation(false, "Speed", TurnsSpeed + " (from Wave Mode 2 on, how much of the way toward their random places they go a second)"),
                    new NodePresentation(false, "Amplitude", "How far the vertexes move along every axis"), hidden, hidden
                ]),
                TwinShader.Type.UnlitClothDeformation2 => (new NodePresentation(false, "Waves"),
                [
                    new NodePresentation(false, "Speed", TurnsSpeed + " (Wave Mode 2: radians a second)"),
                    new NodePresentation(false, "Amplitude X", "How far the vertexes move along X"),
                    new NodePresentation(false, "Amplitude Y", "How far the vertexes move along Y"),
                    new NodePresentation(false, "Amplitude Z", "How far the vertexes move along Z")
                ]),
                TwinShader.Type.LitReflectionSurface => (new NodePresentation(false, "Reflection"),
                [
                    new NodePresentation(false, "Offset", "How far the copy of the frame the surface draws moves by its normal"), hidden, hidden, hidden
                ]),
                TwinShader.Type.SHADER_17 or TwinShader.Type.ScreenCopy => (new NodePresentation(false, "Screen Copy"),
                [
                    new NodePresentation(false, "Corner Value", "The float the screen copy's VU1 program gets with the screen's corner"), hidden, hidden, hidden
                ]),
                TwinShader.Type.WaveDeformation => (new NodePresentation(false, "Waves"),
                [
                    new NodePresentation(false, "Speed", TurnsSpeed), new NodePresentation(false, "Amplitude", "How far the vertexes move"), hidden, hidden
                ]),
                _ => (hidden, [hidden, hidden, hidden, hidden]),
            };
        }
    }
}
