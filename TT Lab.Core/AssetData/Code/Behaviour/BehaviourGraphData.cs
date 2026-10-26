using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using System;
using System.Collections.Generic;
using System.IO;
using TT_Lab.Assets;
using TT_Lab.Assets.Code;
using TT_Lab.Assets.Code.Resolvers.Compiler;
using TT_Lab.Assets.Factory;
using TT_Lab.Attributes;
using TT_Lab.Attributes.EditorParamWrappers;
using TT_Lab.Blueprints;
using Twinsanity.AgentLab;
using Twinsanity.AgentLab.Resolvers.Decompiler;
using Twinsanity.AgentLab.Resolvers.Interfaces.Decompiler;
using Twinsanity.AgentLab.Syntax;
using Twinsanity.TwinsanityInterchange.Common.AgentLab;
using Twinsanity.TwinsanityInterchange.Interfaces;
using Twinsanity.TwinsanityInterchange.Interfaces.Items.RM.Code.AgentLab;

namespace TT_Lab.AssetData.Code.Behaviour;

public class BehaviourGraphData : AbstractAssetData, ISidecarData
{
    private static readonly string[] Sidecars = [BlueprintLayoutFile.Extension];
    // A new graph's layout is the template's every time
    private static readonly Lazy<BlueprintLayout> TemplateLayout = new(() => LayoutOf(_behaviourTemplate));

    private int _graphId = -1;
    private TwinBehaviourStarter? _starter;
        
    private static string _behaviourTemplate = """
                                               [StartFrom(StartingState)] // Optional, without it the first state is the starting one
                                               [Priority(20)] // Priority of the starter: a behaviour started with a higher priority takes over a running one. Optional, 0 without it
                                               behaviour COM_RENAME_ME { // Any name

                                                   // The starter lets the behaviour start on its own when the object gets an event (spawned, damaged, ...),
                                                   // without it the behaviour only runs when another script executes it. The first assigner is the object itself
                                                   // running this behaviour, more assigners name other agents (HUMAN_PLAYER, ORIGINATOR, GLOBAL_AGENT with the
                                                   // instance's RefListIndex) that commands address by their index
                                                   starter {
                                                       assigner = {
                                                           AssignType = ME;
                                                       }
                                                   }

                                                   state StartingState() { // Any name
                                                       // Every update the conditions of the state's bodies are evaluated. A body passes when its condition's result
                                                       // is above the threshold (below it with <) and among the passing bodies the one with the largest
                                                       // (result - threshold) * weight runs its commands top to bottom, then jumps where its execute says.
                                                       // weight = ...; sets the weight, 1 / threshold without it
                                                       if IsCollidable() > 0.5 {
                                                           window = 0.2; // Only some conditions read it: the event conditions (touched, spun, got a message) pass when the event happened within this many seconds
                                                           // Commands come from the action definitions (Ctrl+Space lists them with their parameters). Some arguments are
                                                           // several fields the game packs into one value, written in braces: any order, {} for none. A field left out is 0, one
                                                           // referring to an object, a collision surface or a particle system its none (else its any). What the game never reads isn't
                                                           // written at all
                                                           DoAnimation({slotCount = 1, blendTimeGiven = true}, 0.2, 0.0, 0.0, 0.0, {slots0 = 0, slots1 = 255, slots2 = 255, slots3 = 255});
                                                           // tfloat, tint and tangle arguments (like the blend time above) take a literal or Prop(n), the instance's float, int
                                                           // or angle property n, read when the command runs. Their low 3 bits hold the tag, so a literal keeps 21 bits of precision
                                                           execute NextState;
                                                       }
                                                       else { // Runs when no other body of the state passes
                                                           execute NextState;
                                                       }
                                                   }

                                                   // What a state can have:
                                                   // state Name(COM_OTHER_BEHAVIOUR) - runs that behaviour as a child while the state lasts. Ctrl+Space between the parentheses lists
                                                   //                                  the behaviours of this package and the packages it depends on, Ctrl+click or F12 on the name opens it
                                                   // [UseObjectSlot(SLOT_NAME)] - the child behaviour is the one the object has in that event slot
                                                   // [ControlPacket(PACKET_NAME)] - moves the object the way the packet says while the state lasts
                                                   // completion { ... } - as the first body: runs when the control packet or child behaviour finishes, its commands and execute apply then
                                                   // [Interrupting] - the conditions keep being evaluated while the child behaviour runs, a passing body ends it
                                                   // restart = true; - in a body jumping to its own state: the state is entered again, restarting its child behaviour and timer

                                                   // A state without bodies ends the behaviour
                                                   state NextState() {
                                                   }

                                                   // The names commands and conditions had before TT Lab 2.0.0 get an error naming them as they are now.
                                                   // Look at the game's scripts for control packets and the rest
                                               }
                                               """;

    /// <summary>
    /// The script a new behaviour graph starts with
    /// </summary>
    internal static string Template => _behaviourTemplate;

    /// <summary>
    /// The blueprint layout a new behaviour graph starts with, the template's laid out
    /// </summary>
    internal static BlueprintLayout TemplateBlueprint => TemplateLayout.Value;

    /// <summary>
    /// A script's blueprint laid out from nothing, an empty one for a script that doesn't parse
    /// </summary>
    internal static BlueprintLayout LayoutOf(string script) => BlueprintAutoLayout.Layout(BlueprintGraphShape.Of(AgentLabScript.Parse(script)));
    
    public BehaviourGraphData(IAsset asset) : base(asset)
    {
        Graph = _behaviourTemplate[..];
    }

    public BehaviourGraphData(IAsset asset, ITwinBehaviourGraph mainScript, TwinBehaviourStarter? starter = null) : this(asset)
    {
        SetTwinItem(mainScript);
        SetStarter(starter);
    }

    [Editable(Caption = "Behaviour Graph Editor", Orientation = EditorOrientation.Top, Editor = EditorKeys.Behaviour)]
    [EditorParam(EditorParams.ValidateAgentLabCode, true)]
    public String Graph { get; set; }

    // Where the blueprint has the states' cards, frames and notes: the graph's .blab next to its .lab, a game's graph's changes of it in the
    // project's override. None until something lays the graph out (unpacking, a new graph of the template) or the layout is edited, the
    // blueprint then places every state itself and nothing is written. Never part of what's built, the data's fingerprint or its ID
    [Editable(IsConstructible = true, IsCopiedWhole = true)]
    [EditorHidden]
    [JsonIgnore]
    public BlueprintLayout? Blueprint { get; set; }

    IReadOnlyList<string> ISidecarData.SidecarExtensions => Sidecars;

    // Without the places of states the script no longer has, when it parses: the value keeps them, so a rename or a removal undone after a
    // save still has its card where it was
    JObject? ISidecarData.WriteSidecar(string extension)
    {
        return Blueprint is { } layout ? BlueprintLayoutFile.ToJson(BlueprintContinuity.Prune(AgentLabScript.Parse(Graph), layout)) : null;
    }

    void ISidecarData.ReadSidecar(string extension, JObject sidecar) => Blueprint = BlueprintLayoutFile.FromJson(sidecar);

    Type ISidecarData.SidecarRoot(string extension) => typeof(BlueprintLayout);

    protected override void Dispose(Boolean disposing)
    {
        Graph = "";
        Blueprint = null;
    }

    protected override void SaveInternal(string dataPath, JsonSerializerSettings? settings = null)
    {
        using var fs = new FileStream(dataPath, FileMode.Create, FileAccess.Write);
        using var writer = new BinaryWriter(fs);
        writer.Write(Graph.ToCharArray());
    }

    protected override void LoadInternal(String dataPath, JsonSerializerSettings? settings = null)
    {
        using var fs = new FileStream(dataPath, FileMode.Open, FileAccess.Read);
        using var reader = new StreamReader(fs);
        Graph = reader.ReadToEnd();
        // What its .blab has once it's read, else the blueprint places the states
        Blueprint = null;
    }

    public override void Import(LabURI package, String? variant, Int32? layoutId)
    {
        var graph = GetTwinItem<ITwinBehaviourGraph>();
        // An assigner's index is an instance's RefListIndex, not an object, so nothing gets resolved for it
        var resolver = new DefaultGraphResolver(new DefaultStarterResolver(_starter, null), new ImportedChildren(Owner));
        Graph = AgentLabDecompiler.Decompile(graph, resolver);
        // Written with the script: every graph of the game has its .blab
        Blueprint = LayoutOf(Graph);
    }

    // The behaviours a graph's states run as written by TT Lab: by its name when the name finds it from the graph, by its URI otherwise,
    // its number when the graph's scope has no behaviour of the ID. Objects, collision surfaces and particle systems are numbers until
    // TT Lab names them too
    private sealed class ImportedChildren : IReferenceNameResolver
    {
        private readonly IAsset _graph;

        public ImportedChildren(IAsset graph)
        {
            _graph = graph;
        }

        public string? NameOf(AgentLabReferenceKind kind, long value)
        {
            if (kind != AgentLabReferenceKind.Behaviour)
            {
                return null;
            }

            var uri = AssetManager.Get().GetUriByTwinId<BehaviourGraph>(_graph, (uint)value);
            return uri == LabURI.Empty ? null : BehaviourReferences.ReferenceTo(_graph, AssetManager.Get().GetAsset<BehaviourGraph>(uri));
        }
    }

    // A build compiles a behaviour for every chunk using it and again when writing objects' slots. Compiling only depends on the
    // script and its ID, so the chunks of a build share the results
    public AgentLabCompiler.CompilerResult GetCompiledBehaviour(ITwinItemFactory factory)
    {
        var graphId = _graphId >= 0 ? _graphId : (int)Owner.ExportTwinID;
        return factory.CompiledBehaviours.GetOrAdd((Owner.URI, graphId, Graph), _ => Compile(factory, graphId));
    }

    private AgentLabCompiler.CompilerResult Compile(ITwinItemFactory factory, int graphId)
    {
        using var ms = new MemoryStream();
        using var binaryWriter = new BinaryWriter(ms);
        binaryWriter.Write(graphId);
        using var writer = new StreamWriter(ms);
        writer.Write(Graph);
        writer.Flush();

        ms.Position = 0;
        return factory.GenerateBehaviourGraph(ms, Owner);
    }

    public override ITwinItem? ResolveChunkResources(ITwinItemFactory factory, ITwinSection section, uint id,
        int? layoutId = null)
    {
        _graphId = (int)id;
        var compiledBehaviour = GetCompiledBehaviour(factory);
        factory.Resolution.GraphReferences[Owner.URI] = GetReferences(factory);
        if (section.ContainsItem(id))
        {
            return null;
        }

        var item = compiledBehaviour.Get<ITwinBehaviourGraph>();
        item.SetID(id);
        section.AddItem(item);
        return item;
    }

    public override ITwinItem Export(ITwinItemFactory factory)
    {
        return GetCompiledBehaviour(factory).Get<ITwinBehaviourGraph>();
    }

    /// <summary>
    /// The objects and graphs the graph's code refers to: the graphs its states run (scripts name no objects yet)
    /// </summary>
    public (IReadOnlyList<LabURI> Objects, IReadOnlyList<LabURI> Graphs) GetReferences(ITwinItemFactory factory)
    {
        var resolver = (LabCompilerResolver)GetCompiledBehaviour(factory).CompilerOptions.Resolver;
        return ([], resolver.ResolvedGraphs);
    }

    // The game only has a graph's starter in the chunks with objects referencing it, so the objects put it there
    public void AddStarter(ITwinItemFactory factory, ITwinSection section, UInt32 graphId)
    {
        var compiledBehaviour = GetCompiledBehaviour(factory);
        if (!compiledBehaviour.Contains<TwinBehaviourStarter>() || section.ContainsItem(graphId - 1))
        {
            return;
        }

        var starter = compiledBehaviour.Get<TwinBehaviourStarter>();
        starter.SetID(graphId - 1);
        // Writes the ID into the starter's header
        starter.Compile();
        section.AddItem(starter);
    }

    private void SetStarter(TwinBehaviourStarter? starter)
    {
        _starter = starter;
    }
}