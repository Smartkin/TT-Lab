using System;
using System.Threading.Tasks;
using TT_Lab.AssetData.Instance.Scenery;
using TT_Lab.Assets.Instance;
using TT_Lab.Commands;
using Twinsanity.TwinsanityInterchange.Common.Lights;

namespace TT_Lab.ViewModels;

// The scene's own commands of its right click menu, their bodies the viewport's. Grayed out with an empty reason: the menu's first line says
// the cursor isn't placed, a header says what the chunk lacks
internal partial class ViewportViewModel
{
    private sealed class MenuCommands : ICommandSet
    {
        public void Register()
        {
            // What the scene makes of the creation entries comes first (CreationMenu), then the chunk's elements
            Add(ViewportMenuModes.Instances, "Elements", 100, "Chunk link", viewport => viewport.CreateChunkLink(),
                headerOf: context => Has(context, typeof(ChunkLinks)) ? "Chunk link" : "Chunk link (the chunk has no links resource)",
                whyDisabled: context => Placing(context) && Has(context, typeof(ChunkLinks)) ? null : string.Empty);
            Add(ViewportMenuModes.Instances, "Elements", 110, "Particle emitter", viewport => viewport.CreateParticleEmitter(),
                headerOf: context => Has(context, typeof(Particles)) ? "Particle emitter" : "Particle emitter (the chunk has no particles resource)",
                whyDisabled: context => Placing(context) && Has(context, typeof(Particles)) ? null : string.Empty);
            AddLight(200, LightType.Point, "Point light");
            AddLight(210, LightType.Spot, "Spot light");
            AddLight(220, LightType.Directional, "Directional light");
            AddLight(230, LightType.Ambient, "Ambient light");
            Add(ViewportMenuModes.Instances, "Selection", 300, "Select every instance (Ctrl+A)", viewport => viewport.SelectAll());

            var order = 100;
            foreach (var shape in Enum.GetValues<PlaceholderShape>())
            {
                Add(ViewportMenuModes.SceneryMeshes, "Placeholders", order, $"{shape} placeholder", viewport => viewport.AddPlaceholder(shape),
                    whyDisabled: context => Placing(context) && context.Viewport.FindScenery() != null ? null : string.Empty);
                Add(ViewportMenuModes.SceneryCollision, "Collision shapes", order, $"{shape} of collision", viewport => viewport.AddCollisionPrimitive(shape),
                    whyDisabled: context => Placing(context) && context.Viewport.CurrentCollisionGeometry() != null ? null : string.Empty);
                order += 10;
            }

            Add(ViewportMenuModes.SceneryMeshes, "Selected meshes", 200, "A copy of the selected mesh here", viewport => viewport.PlaceCopiesOfSelection(),
                headerOf: context => SelectedPlacements(context) is var selected and > 1 ? $"Copies of the {selected} selected meshes here" : "A copy of the selected mesh here",
                whyDisabled: context => Placing(context) && SelectedPlacements(context) > 0 ? null : string.Empty);
            Add(ViewportMenuModes.SceneryMeshes, "Selected meshes", 210, "Collision of the selected mesh", viewport => viewport.GenerateCollisionFromSelection(),
                headerOf: context => SelectedPlacements(context) is var selected and > 1 ? $"Collision of the {selected} selected meshes" : "Collision of the selected mesh",
                whyDisabled: context => SelectedPlacements(context) > 0 && context.Viewport.CurrentCollisionGeometry() != null ? null : string.Empty);
            Add(ViewportMenuModes.SceneryMeshes, "Selection", 300, "Select every mesh (Ctrl+A)", viewport => viewport.SelectAllPlacements(),
                whyDisabled: context => context.Viewport.FindScenery() != null ? null : string.Empty);

            Add(ViewportMenuModes.SceneryCollision, "Triangles", 200, "Triangle lying at the cursor", viewport => viewport.AddFlatTriangle(),
                whyDisabled: context => Placing(context) && context.Viewport.CurrentCollisionGeometry() != null ? null : string.Empty);
            Add(ViewportMenuModes.SceneryCollision, "Triangles", 210, "Draw triangles by clicking three points", viewport => viewport.SetTriangleDrawing(!viewport.IsDrawingTriangle),
                headerOf: context => context.Viewport.IsDrawingTriangle ? "Stop drawing triangles (Esc)" : "Draw triangles by clicking three points",
                whyDisabled: context => context.Viewport.CurrentCollisionGeometry() != null ? null : string.Empty);
            Add(ViewportMenuModes.SceneryCollision, "Selection", 300, "Select every triangle (Ctrl+A)", viewport => viewport.SelectAllTriangles(),
                whyDisabled: context => context.Viewport.CurrentCollisionGeometry() != null ? null : string.Empty);
        }

        private static void AddLight(int order, LightType type, string header)
        {
            Add(ViewportMenuModes.Instances, "Lights", order, header, viewport => viewport.CreateLight(type),
                headerOf: context => Has(context, typeof(Scenery)) ? header : $"{header} (the chunk has no scenery)",
                whyDisabled: context => Placing(context) && Has(context, typeof(Scenery)) ? null : string.Empty);
        }

        // Made where the right click put the cursor
        private static bool Placing(ViewportMenuContext context) => context.IsCursorPlaced;

        private static bool Has(ViewportMenuContext context, Type resource) => context.Viewport.FindResourceData(resource) != null;

        private static int SelectedPlacements(ViewportMenuContext context) => context.Viewport.SelectedPlacements().Count;

        private static void Add(ViewportMenuModes mode, string group, int order, string header, Action<ViewportViewModel> run,
            Func<ViewportMenuContext, string>? headerOf = null, Func<ViewportMenuContext, string?>? whyDisabled = null)
        {
            var id = header.Split(" (")[0].ToLowerInvariant().Replace(' ', '-');
            ViewportCommands.Add(new ViewportCommand($"tt-lab.viewport.{mode.ToString().ToLowerInvariant()}.{id}", header)
            {
                Group = group,
                Order = order,
                Modes = mode,
                HeaderOf = headerOf,
                WhyDisabled = whyDisabled,
                Run = context =>
                {
                    run(context.Viewport);
                    return Task.CompletedTask;
                },
            });
        }
    }
}
