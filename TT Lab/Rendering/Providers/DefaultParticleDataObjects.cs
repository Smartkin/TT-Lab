using System;
using System.Collections.Generic;
using GlmSharp;
using TT_Lab.AssetData.Instance;
using TT_Lab.AssetData.Instance.Particle;
using TT_Lab.Rendering.Objects;
using TT_Lab.ViewModels;
using TT_Lab.ViewModels.Editors.PropertyGraph;
using TT_Lab.ViewModels.Interfaces;

namespace TT_Lab.Rendering.Providers;

// The default chunk's particles have no emitters and nothing else to show: every system plays on a grid in front of the camera to be looked
// at. The registry asks this provider before ParticleData's, its model being the more derived class
internal sealed class DefaultParticleDataObjects : ViewportObjectProvider<DefaultParticleData>
{
    private const float PreviewSpacing = 10.0f;

    public override List<ViewportObject> GetViewportObjects(DefaultParticleData data, ViewportContext viewportContext, PropertyNode property)
    {
        var viewportObjects = new List<ViewportObject>();
        var systems = property.Find($"[data].AssetData.{nameof(ParticleData.ParticleSystems)}");
        if (systems == null)
        {
            return viewportObjects;
        }

        var owner = data.GetOwner();
        var pages = data.GetTexturePages();
        var pageBlends = data.GetPageBlends();
        var columns = Math.Max((int)MathF.Ceiling(MathF.Sqrt(data.ParticleSystems.Count)), 1);
        var still = new ParticleSystemInstance();
        for (var i = 0; i < data.ParticleSystems.Count && i < systems.Children.Count; i++)
        {
            var visual = viewportContext.EditingContext.CreateParticleBillboard();
            var color = System.Drawing.Color.FromKnownColor(System.Drawing.KnownColor.Blue);
            visual.Diffuse = new vec4(color.R / 255.0f, color.G / 255.0f, color.B / 255.0f, color.A / 255.0f * 0.5f);
            var editableObject = new EditableObject(viewportContext.RenderContext, visual, $"{owner.FullDataPath}_SYSTEM_{i}", -vec3.Ones, vec3.Ones * 2.0f);
            color = System.Drawing.Color.FromKnownColor(System.Drawing.KnownColor.LightBlue);
            editableObject.SelectedColor = new vec4(color.R / 255.0f, color.G / 255.0f, color.B / 255.0f, color.A / 255.0f * 0.25f);
            editableObject.UnselectedColor = visual.Diffuse;
            editableObject.SetPosition(new vec3((i % columns - (columns - 1) / 2.0f) * PreviewSpacing, 0.0f, -(i / columns + 1) * PreviewSpacing));

            var emitter = new ParticleEmitter(viewportContext.RenderContext, $"{owner.FullDataPath}_SYSTEM_{i}_PARTICLES", pages, pageBlends, i);
            emitter.Configure(data.ParticleSystems[i], still, true);
            editableObject.AddChild(emitter);

            var system = systems.Children[i];
            viewportObjects.Add(new ViewportObject(editableObject, system.Path, property)
            {
                Category = ViewportObjectCategory.Particles,
                InspectorFocus = system,
                DuplicatedElement = system,
                RenderDependencies = [system],
                Refresh = () =>
                {
                    emitter.Configure(system.GetValue() as ParticleSystem, still, true);
                    return true;
                },
            });
        }

        return viewportObjects;
    }
}
