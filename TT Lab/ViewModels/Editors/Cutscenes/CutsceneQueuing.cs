using System;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using GlmSharp;
using TT_Lab.AssetData.Code;
using TT_Lab.AssetData.Code.Behaviour;
using TT_Lab.AssetData.Code.Object;
using TT_Lab.AssetData.Cutscenes;
using TT_Lab.AssetData.Instance;
using TT_Lab.Assets;
using TT_Lab.Assets.Code;
using TT_Lab.Assets.Cutscenes;
using TT_Lab.Assets.Factory;
using TT_Lab.Assets.Instance;
using TT_Lab.Project;
using TT_Lab.ServiceProviders;
using TT_Lab.Tools.Blender;
using TT_Lab.ViewModels.ResourceTree;
using Twinsanity.TwinsanityInterchange.Enumerations;
using Vector3 = Twinsanity.TwinsanityInterchange.Common.Vector3;

namespace TT_Lab.ViewModels.Editors.Cutscenes;

/// <summary>
/// What a cutscene plays on (the plan's Q20, Q22-Q24): a queuing object, offered as the cutscene is made (a new Generic Object with an empty
/// slot 0, in the cutscene's package, or one picked), and its instance in the preview chunk with what starts it: the template behaviour
/// (<see cref="CutsceneTemplate"/>, made once per cutscene) run by a trigger around the instance, set off by the playable character, or as
/// the instance's spawn behaviour at the level's start
/// </summary>
internal static class CutsceneQueuing
{
    public const string AskTitle = "Queuing object";
    public const string NewObject = "Make a new one";
    public const string ExistingObject = "Pick an existing one";
    public const string Later = "Later";
    public const string ByTrigger = "A trigger around it";
    public const string ByLevelStart = "The level's start";
    private const float TriggerReach = 3.0f;

    /// <summary>
    /// The Create Asset dialogue's cutscene: its data, then its queuing object asked about
    /// </summary>
    public static async Task<AssetCreationStatus> CreateCutsceneAsync(AssetCreationContext creation)
    {
        var status = AssetDataFactory.CreateCutsceneData(creation.Asset);
        if (status != AssetCreationStatus.Success)
        {
            return status;
        }

        var data = creation.Asset.GetData<CutsceneData>();
        var answer = await CutsceneDialogues.Ask(AskTitle, $"{creation.Asset.Name} plays on an instance of a game object, whose model slots its actors play through. " +
                                                           "Make a Generic Object for it, pick one the cutscene shares with others, or pick one later in its inspector",
            [NewObject, ExistingObject, Later]);
        if (answer == 0)
        {
            data.QueuingObject = MakeObject(creation.Folder, creation.Asset.Name)?.URI ?? LabURI.Empty;
        }
        else if (answer == 1 && await PickObjectAsync(creation.Asset) is { } picked)
        {
            data.QueuingObject = picked;
        }

        return AssetCreationStatus.Success;
    }

    /// <summary>
    /// A new Generic Object queuing the cutscene of the name: one empty model slot, the cutscene's own (an instance of it draws nothing)
    /// </summary>
    public static IAsset? MakeObject(Folder folder, string cutscene)
    {
        return AssetFactory.CreateAsset(typeof(GameObject), folder, UniqueName(folder, $"{cutscene}_QUEUER"), string.Empty, TwinIdGeneratorServiceProvider.GetGenerator(typeof(GameObject)),
            AssetDataFactory.CreateGameObjectData);
    }

    private static async Task<LabURI?> PickObjectAsync(IAsset cutscene)
    {
        var version = ProjectContext.Current?.VersionOf(cutscene);
        var candidates = AssetManager.Get().GetRelatedAssetsOf<GameObject>(cutscene.Package)
            .Where(gameObject => version == null || ProjectContext.Current!.VersionOf(gameObject) == version).Select(gameObject => gameObject.URI).ToList();
        return await CutsceneDialogues.PickAsset(typeof(GameObject), candidates);
    }

    private static string UniqueName(Folder folder, string name)
    {
        var clean = new StringBuilder();
        foreach (var character in name)
        {
            clean.Append(character is >= 'a' and <= 'z' or >= 'A' and <= 'Z' or >= '0' and <= '9' or '_' ? char.ToUpperInvariant(character) : '_');
        }

        var basis = clean.ToString();
        var taken = AssetManager.Get().GetAssets().Where(asset => asset.Package == folder.Package).Select(asset => asset.Name).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var unique = basis;
        for (var number = 2; taken.Contains(unique); number++)
        {
            unique = $"{basis}_{number}";
        }

        return unique;
    }

    // The folder the asset is listed in, its package's own without one
    private static Folder FolderOf(IAsset asset)
    {
        var assets = AssetManager.Get();
        return assets.GetAllAssetsOf<Folder>().FirstOrDefault(folder => folder.Children.Contains(asset.URI))
               ?? assets.GetAllAssetsOf<Folder>().First(folder => folder.Package == asset.Package);
    }

    /// <summary>
    /// The cutscene's template behaviour: the one made for it before (named after it), else a new one in its folder
    /// </summary>
    public static IAsset? TemplateOf(Cutscene cutscene, CutsceneData data)
    {
        var assets = AssetManager.Get();
        var name = CutsceneTemplate.BehaviourName(cutscene);
        if (assets.GetRelatedAssetsOf<BehaviourGraph>(cutscene.Package).FirstOrDefault(graph => graph.Package == cutscene.Package && graph.Name == name) is { } made)
        {
            return made;
        }

        var script = CutsceneTemplate.Script(name, CutsceneTemplate.ScriptName(cutscene), Math.Max(data.Frames, 1));
        return AssetFactory.CreateAsset(typeof(BehaviourGraph), FolderOf(cutscene), name, string.Empty, TwinIdGeneratorServiceProvider.GetGenerator(typeof(BehaviourGraph)), asset =>
        {
            asset.SetData(new BehaviourGraphData(asset) { Graph = script, Blueprint = BehaviourGraphData.LayoutOf(script, TT_Lab.Project.Project.GetActionDefinitionsFile(asset)) });
            return AssetCreationStatus.Success;
        });
    }

    /// <summary>
    /// Places the queuing object's instance in the preview chunk at the viewport's cursor (and the trigger starting it there, both in the
    /// trigger's layout: a trigger only finds instances of its own), one step of the chunk's scene the user saves like any edit (its tab
    /// opened when it has none); the cutscene shown at it, the object running the template
    /// </summary>
    public static async Task PlaceInstanceAsync(CutsceneEditorViewModel editor)
    {
        var data = editor.Data;
        var assets = AssetManager.Get();
        if (data.PreviewChunk == LabURI.Empty || !assets.DoesAssetExist(data.PreviewChunk) || assets.GetAsset(data.PreviewChunk) is not LevelChunk chunk)
        {
            await CutsceneDialogues.Ask(AskTitle, "Pick the cutscene's preview chunk in its inspector first: the queuing instance goes there", []);
            return;
        }

        if (data.QueuingObject == LabURI.Empty || !assets.DoesAssetExist(data.QueuingObject))
        {
            var answer = await CutsceneDialogues.Ask(AskTitle, "The cutscene has no queuing object yet: make a Generic Object for it or pick one", [NewObject, ExistingObject]);
            LabURI? queuing = answer switch
            {
                0 => MakeObject(FolderOf(editor.Cutscene), editor.Cutscene.Name)?.URI,
                1 => await PickObjectAsync(editor.Cutscene),
                _ => null
            };
            if (queuing == null)
            {
                return;
            }

            SetLink(editor, nameof(CutsceneData.QueuingObject), queuing, "Picked the cutscene's queuing object");
        }

        var start = await CutsceneDialogues.Ask(AskTitle, "What starts the cutscene: a trigger around the queuing instance that the playable character sets off, or the level's start",
            [ByTrigger, ByLevelStart]);
        if (start == null)
        {
            return;
        }

        var byTrigger = start == 0;
        var template = TemplateOf(editor.Cutscene, data);
        if (template == null)
        {
            Log.WriteLine($"{editor.Cutscene.Name}'s behaviour couldn't be made", Log.LogType.Error);
            return;
        }

        var at = editor.Viewport?.CursorPosition ?? vec3.Zero;
        var gameObject = assets.GetAsset(data.QueuingObject);
        var messageId = FreeMessageId(gameObject.GetData<GameObjectData>());
        // The trigger refers to the instance among its own layout's instances: the build can't find one of another layout. Not the crates'
        // layout (the beach keeps most of its object instances there): the build brings its instances' objects and spawn scripts into no
        // chunk, the queuing object and its template weren't built and the cutscene never played
        var layout = byTrigger ? ViewportViewModel.DefaultLayoutFor(typeof(Trigger), chunk) : ViewportViewModel.ObjectInstanceLayoutFor(gameObject, chunk);
        if (layout == Constants.LEVEL_LAYOUT_6_SECTION && !ViewportViewModel.IsGlobalObject(gameObject))
        {
            layout = Constants.LEVEL_LAYOUT_1_SECTION;
        }
        var instance = MakeInstance(chunk, typeof(ObjectInstance), $"{gameObject.Name}_INSTANCE", layout, asset =>
        {
            var status = AssetDataFactory.CreateObjectInstanceData(asset);
            var instanceData = asset.GetData<ObjectInstanceData>();
            instanceData.ObjectId = gameObject.URI;
            instanceData.TakeValuesOf(gameObject.GetData<GameObjectData>());
            instanceData.Position = new Vector3(at.x, at.y, at.z);
            if (data.PlaysOnce)
            {
                instanceData.StateFlags |= CutsceneFiles.PlaysOnceFlags;
            }

            if (!byTrigger)
            {
                instanceData.SpawnScript = template.URI;
            }

            return status;
        });
        if (instance == null)
        {
            return;
        }

        IAsset? trigger = null;
        if (byTrigger)
        {
            trigger = MakeInstance(chunk, typeof(Trigger), $"{gameObject.Name}_TRIGGER", layout, asset =>
            {
                var status = AssetDataFactory.CreateTriggerData(asset);
                var triggerData = asset.GetData<TriggerData>();
                triggerData.Position = new Vector3(at.x, at.y, at.z);
                triggerData.Scale = new Vector3(TriggerReach, TriggerReach, TriggerReach);
                triggerData.Instances = [instance.URI];
                // The first message to the first character entering, until anything has been inside it
                triggerData.SetHeader(triggerData.Header | 1u << 0xB);
                triggerData.OnEnterOnce = messageId;
                return status;
            });
        }

        await PlaceInChunkAsync(chunk, trigger == null ? [instance] : [instance, trigger], $"Placed {editor.Cutscene.Name}'s queuing instance");

        editor.Document.History.CloseStep();
        using (editor.Document.History.BeginGroup($"Played {editor.Cutscene.Name} at {instance.Alias}"))
        {
            SetValue(editor, nameof(CutsceneData.PreviewInstance), instance.URI);
            if (byTrigger && editor.QueuingDataNode?.FindChild($".{nameof(GameObjectData.TriggerBehaviours)}") is { } messages)
            {
                messages.InsertElement(messages.Children.Count, new ObjectTriggerBehaviourData { TriggerBehaviour = template.URI, MessageID = messageId });
            }
        }

        editor.Document.History.CloseStep();
        WarnFlagSlots(editor.Cutscene, data);
        editor.Viewport?.RebuildScene(editor.SceneRebuilt);
    }

    /// <summary>
    /// What giving the queuing instance a persistent flag (Plays once) does to the chunk's other flags, nothing when it shifts none
    /// </summary>
    public static void WarnFlagSlots(Cutscene cutscene, CutsceneData data)
    {
        if (CutsceneFiles.FlagSlotWarning(data, cutscene.Name) is { } shifted)
        {
            Log.WriteLine(shifted, Log.LogType.Warning);
        }
    }

    private static void SetLink(CutsceneEditorViewModel editor, string name, LabURI uri, string description)
    {
        editor.Document.History.CloseStep();
        using (editor.Document.History.BeginGroup(description))
        {
            SetValue(editor, name, uri);
        }

        editor.Document.History.CloseStep();
    }

    private static void SetValue(CutsceneEditorViewModel editor, string name, object value) => editor.DataNode.FindChild($".{name}")!.SetValue(value);

    // The lowest trigger message the object runs nothing on, from 1
    private static ushort FreeMessageId(GameObjectData gameObject)
    {
        var used = gameObject.TriggerBehaviours.Select(message => message.MessageID).ToHashSet();
        ushort id = 1;
        while (used.Contains(id))
        {
            id++;
        }

        return id;
    }

    // A new instance of the chunk's layout, not among its resources yet, written once the chunk is saved: named apart from the chunk's own
    private static IAsset? MakeInstance(LevelChunk chunk, Type type, string name, int layout, Func<IAsset, AssetCreationStatus> createData)
    {
        var taken = AssetManager.Get().GetAssets().Where(asset => asset.Package == chunk.Package && asset.AdditionalPath == chunk.AdditionalPath)
            .Select(asset => asset.Name).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var unique = name;
        for (var number = 2; taken.Contains(unique); number++)
        {
            unique = $"{name}_{number}";
        }

        name = unique;
        return AssetFactory.CreateAsset(type, chunk.GetChunkFolder(), name, string.Empty, TwinIdGeneratorServiceProvider.GetGeneratorForChunk(type, chunk, (Enums.Layouts)layout), asset =>
        {
            var instance = (SerializableInstance)asset;
            instance.Chunk = chunk.AdditionalPath!;
            instance.AdditionalPath = chunk.AdditionalPath;
            instance.RegenerateLinks();
            return createData(asset);
        }, (Enums.Layouts)layout);
    }

    // Into the chunk's resources as one step of its scene's document, which the user saves (or undoes) like any edit of it: the scene's tab
    // opened first when there's none, nothing unsaved stays in a document no tab shows. It saved the chunk, with the scene's other unsaved
    // edits, before the placement's step had ended (it ends once the scene has made the instances' objects): the tab was dirty right after,
    // and undoing the placement looked like the saved chunk while its file had the instances
    private static async Task PlaceInChunkAsync(LevelChunk chunk, IAsset[] instances, string description)
    {
        if (!LinkedDocuments.IsInTab(chunk))
        {
            await CutsceneDialogues.OpenChunk(chunk);
        }

        var place = await LinkedDocuments.ForAsync(chunk);
        var document = place.Document;
        var resources = place.Asset.FindChild($".{nameof(LevelChunk.ChunkResources)}");
        if (resources == null)
        {
            Log.WriteLine($"{chunk.Alias} has no resources to put the queuing instance into", Log.LogType.Error);
            return;
        }

        if (document.Viewport is { IsChunkViewport: true } viewport)
        {
            viewport.PlaceInstances(instances.Select(instance => (instance, (vec3?)null)).ToList(), description);
        }
        else
        {
            document.History.CloseStep();
            using (document.History.BeginGroup(description))
            {
                foreach (var instance in instances)
                {
                    resources.AddElement()!.SetValue(instance.URI);
                }
            }

            document.History.CloseStep();
        }
    }
}
