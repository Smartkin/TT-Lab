using System.Collections.Generic;
using GlmSharp;
using TT_Lab.AssetData.Instance;
using TT_Lab.AssetData.Instance.Particle;
using TT_Lab.Extensions;
using TT_Lab.Rendering.Objects;
using TT_Lab.ViewModels;
using TT_Lab.ViewModels.Editors.PropertyGraph;
using TT_Lab.ViewModels.Interfaces;

namespace TT_Lab.Rendering.Providers;

// A chunk's emitters, each an icon where it stands playing the system it names. The default chunk's particles have a provider of their own
// (DefaultParticleDataObjects): the registry asks the most derived class's first
internal sealed class ParticleDataObjects : ViewportObjectProvider<ParticleData>
{
    public override List<ViewportObject> GetViewportObjects(ParticleData data, ViewportContext viewportContext, PropertyNode property)
    {
        var viewportObjects = new List<ViewportObject>();
        if (data.ParticleInstances.Count == 0)
        {
            return viewportObjects;
        }

        var owner = data.GetOwner();
        var pages = data.GetTexturePages();
        var pageBlends = data.GetPageBlends();
        var instIdx = 0;
        foreach (var inst in data.ParticleInstances)
        {
            var visual = viewportContext.EditingContext.CreateParticleBillboard();
            var color = System.Drawing.Color.FromKnownColor(System.Drawing.KnownColor.Blue);
            visual.Diffuse = new vec4(color.R / 255.0f, color.G / 255.0f, color.B / 255.0f,  color.A / 255.0f * 0.5f);

            // Same size as the billboard
            var size = vec3.Ones * 2.0f;
            var offset = -vec3.Ones;
            var editableObject = new EditableObject(viewportContext.RenderContext, visual, $"{owner.FullDataPath}{instIdx}", offset, size);
            color = System.Drawing.Color.FromKnownColor(System.Drawing.KnownColor.LightBlue);
            editableObject.SelectedColor = new vec4(color.R / 255.0f, color.G / 255.0f, color.B / 255.0f,  color.A / 255.0f * 0.25f);
            editableObject.UnselectedColor = visual.Diffuse;
            editableObject.SetPosition(inst.Position.ToGlm());

            var emitter = new ParticleEmitter(viewportContext.RenderContext, $"{owner.FullDataPath}{instIdx} particles", pages, pageBlends, instIdx);
            emitter.Configure(data.FindSystem(inst.Name)?.System, inst);
            editableObject.AddChild(emitter);

            var particleProp = property.Find($"[data].AssetData.{nameof(ParticleData.ParticleInstances)}[{instIdx++}].{nameof(ParticleSystemInstance.Position)}")!;
            var systems = property.Find($"[data].AssetData.{nameof(ParticleData.ParticleSystems)}")!;
            var emitterData = inst;
            viewportObjects.Add(new ViewportObject(editableObject, particleProp.Path, property)
            {
                Position = particleProp,
                Category = ViewportObjectCategory.Particles,
                InspectorFocus = particleProp.Parent,
                DuplicatedElement = particleProp.Parent,
                // The emitter's system can be renamed or edited, or it can be pointed at another one
                RenderDependencies = [particleProp.Parent!, systems],
                Refresh = () =>
                {
                    emitter.Configure(data.FindSystem(emitterData.Name)?.System, emitterData);
                    return true;
                },
            });
        }

        return viewportObjects;
    }
}
