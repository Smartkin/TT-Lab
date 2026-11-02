using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using System;
using System.Collections.Generic;
using System.IO;
using TT_Lab.AssetResolvers;
using TT_Lab.Assets;
using TT_Lab.Assets.Code;
using TT_Lab.Assets.Factory;
using TT_Lab.Attributes;
using TT_Lab.Attributes.EditorParamWrappers;
using TT_Lab.Blueprints;
using Twinsanity.AgentLab;
using Twinsanity.AgentLab.Syntax;
using Twinsanity.TwinsanityInterchange.Common.AgentLab;
using Twinsanity.TwinsanityInterchange.Interfaces;
using Twinsanity.TwinsanityInterchange.Interfaces.Items.RM.Code.AgentLab;

namespace TT_Lab.AssetData.Code.Behaviour;

internal class BehaviourGraphData : AbstractAssetData, ISidecarData
{
    private static readonly string[] Sidecars = [BlueprintLayoutFile.Extension];
    // A new graph's layout is the template's every time
    private static readonly Lazy<BlueprintLayout> TemplateLayout = new(() => LayoutOf(_behaviourTemplate));

    private int _graphId = -1;
    private TwinBehaviourStarter? _starter;
    private ChunkScripts? _chunkScripts;
        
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
                                                           // written at all. An object, a collision surface or a particle system of the default chunk is written by its name
                                                           // (in quotes when it isn't one word), a URI in quotes when its name finds something else, a number, or none or any where
                                                           // the place has them: Ctrl+Space lists what can be named there, Ctrl+click or F12 opens it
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
    /// A script's blueprint of nodes laid out from nothing, read with the definitions given (the PS2 version's without), an empty one for a
    /// script that doesn't parse
    /// </summary>
    internal static BlueprintLayout LayoutOf(string script, string? definitions = null) =>
        BlueprintAutoLayout.Layout(BlueprintGraph.Of(AgentLabScript.Parse(script, definitions ?? TT_Lab.Project.ProjectAgentLab.GamePs2), place: false));

    /// <summary>
    /// A script's blueprint of cards laid out from nothing, the states alone: what the card canvas lays out
    /// </summary>
    internal static BlueprintLayout CardLayoutOf(string script) => BlueprintAutoLayout.Layout(BlueprintGraphShape.Of(AgentLabScript.Parse(script)));
    
    public BehaviourGraphData(IAsset asset) : base(asset)
    {
        Graph = _behaviourTemplate[..];
    }

    // The scripts of the chunk the graph is unpacked from, whose graphs its states run
    public BehaviourGraphData(IAsset asset, ITwinBehaviourGraph mainScript, TwinBehaviourStarter? starter = null, ChunkScripts? chunkScripts = null) : this(asset)
    {
        SetTwinItem(mainScript);
        SetStarter(starter);
        _chunkScripts = chunkScripts;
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
        // The references by the names the graph finds them by, by their URIs otherwise, a value nothing has as its number. A state's child is
        // the graph of its chunk's own of the ID
        Graph = ScriptDecompiler.Decompile(Owner, GetTwinItem<ITwinBehaviourGraph>(), _starter, _chunkScripts == null ? null : _chunkScripts.GraphNamed);
        _chunkScripts = null;
        // Written with the script: every graph of the game has its .blab
        Blueprint = LayoutOf(Graph, TT_Lab.Project.Project.GetActionDefinitionsFile(Owner));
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
        var result = factory.GenerateBehaviourGraph(ms, Owner);
        // The chunks of a build share the compile and its starter: the starter gets its ID and the graph it runs here, before it's shared, and
        // nothing changes it after. Given them by every chunk putting it in, the game's starters of other IDs ran the graph two past their own for
        // a moment, which a chunk written meanwhile got
        if (result.Contains<TwinBehaviourStarter>())
        {
            var starter = result.Get<TwinBehaviourStarter>();
            starter.SetID(BehaviourGraph.StarterIdOf(Owner, (UInt32)graphId));
            starter.Compile((UInt32)graphId);
        }

        return result;
    }

    internal override ITwinItem? ResolveChunkResources(ITwinItemFactory factory, ITwinSection section, uint id,
        int? layoutId = null)
    {
        _graphId = (int)id;
        var compiledBehaviour = GetCompiledBehaviour(factory);
        GetReferences(factory);
        if (section.ContainsItem(id))
        {
            return null;
        }

        var item = compiledBehaviour.ItemOf<ITwinBehaviourGraph>(Owner);
        item.SetID(id);
        section.AddItem(item);
        return item;
    }

    public override ITwinItem Export(ITwinItemFactory factory)
    {
        return GetCompiledBehaviour(factory).ItemOf<ITwinBehaviourGraph>(Owner);
    }

    /// <summary>
    /// What the graph's script refers to by names and strings, the chunk being built's (<see cref="ChunkResolution.Take"/>): the graphs its
    /// states run, the objects, collision surfaces and particle systems of its commands and conditions
    /// </summary>
    public ScriptReferenceSet GetReferences(ITwinItemFactory factory)
    {
        return factory.Resolution.Take(Owner.URI, GetCompiledBehaviour(factory));
    }

    // The game only has a graph's starter in the chunks where something names it (an object, an instance's spawn script, a template), which
    // puts it there as the compile made it. It has the ID before the graph's but for two of the game's (BehaviourGraph.StarterId)
    public void AddStarter(ITwinItemFactory factory, ITwinSection section)
    {
        var compiledBehaviour = GetCompiledBehaviour(factory);
        if (!compiledBehaviour.Contains<TwinBehaviourStarter>())
        {
            return;
        }

        var starter = compiledBehaviour.Get<TwinBehaviourStarter>();
        if (!section.ContainsItem(starter.GetID()))
        {
            section.AddItem(starter);
        }
    }

    private void SetStarter(TwinBehaviourStarter? starter)
    {
        _starter = starter;
    }
}