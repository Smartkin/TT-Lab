using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Newtonsoft.Json.Linq;
using TT_Lab.AssetData.Code;
using TT_Lab.AssetData.Code.Behaviour;
using TT_Lab.Assets.Overrides;
using TT_Lab.Project;
using TT_Lab.Project.Links;

namespace TT_Lab.Assets.Code;

/// <summary>
/// Where a script of an asset is kept
/// </summary>
internal enum ScriptPlace
{
    /// <summary>
    /// A behaviour graph's or command sequence's script, its data file
    /// </summary>
    File,

    /// <summary>
    /// A game object's command pack, its data's <see cref="GameObjectData.BehaviourPack"/>
    /// </summary>
    Pack,

    /// <summary>
    /// A chunk's own value of a game object's command pack, among the values it keeps of the object (<see cref="LevelChunk.Overrides"/>)
    /// </summary>
    ChunkPack,
}

/// <summary>
/// A script of an asset as it is (a game's asset's with its layers' values): where it's kept, its text, whether its file has a byte order mark,
/// the JSON path of the string holding it (in the object's data, in the chunk's metadata) and the object a chunk's own value is of
/// </summary>
internal sealed record ScriptText(IAsset Holder, ScriptPlace Place, string Text, bool Bom = false, string? Path = null, LabURI? Object = null)
{
    /// <summary>
    /// Whether it's a list of commands, a command pack
    /// </summary>
    public bool CommandsOnly => Place != ScriptPlace.File;

    /// <summary>
    /// What its names are found from: its asset, an object's own for its pack, a chunk's for the packs it keeps values of (it reaches what the
    /// object does)
    /// </summary>
    public IAsset Requester => Holder;

    /// <summary>
    /// The definitions it's read with, its asset's version's
    /// </summary>
    public string Definitions => TT_Lab.Project.Project.GetActionDefinitionsFile(Holder);

    public BehaviourScriptLinks.Links Find() => BehaviourScriptLinks.Find(Text, Definitions, CommandsOnly);
}

/// <summary>
/// The scripts the project's assets keep (Q35): a behaviour graph's and a command sequence's in their data files, a game object's command pack
/// in its data and the chunks' own values of objects' command packs, read the way the link index reads them and written back the way the
/// asset keeps them: a user's file in place, a game's asset into the project's override of it, a chunk's value through the chunk
/// </summary>
internal static class ScriptHolders
{
    public const string PackProperty = nameof(GameObjectData.BehaviourPack);

    /// <summary>
    /// A chunk's own value of an object's command pack, its key among the values it keeps of the object
    /// </summary>
    public static readonly string ChunkPackKey = $"{AssetOverrides.DataProperty}.{PackProperty}";

    /// <summary>
    /// Whether the asset can keep scripts
    /// </summary>
    public static bool HoldsScripts(IAsset asset) => !asset.IsInternal && asset is BehaviourGraph or BehaviourCommandsSequence or GameObject or LevelChunk;

    /// <summary>
    /// What the asset's scripts are called in messages
    /// </summary>
    public static string Describe(IAsset holder)
    {
        return holder switch
        {
            GameObject => $"{holder.Alias}'s command pack",
            LevelChunk => $"{holder.Alias}'s own command packs",
            _ => $"{holder.Alias}'s script"
        };
    }

    /// <summary>
    /// The asset's scripts as its files and the asset in memory have them, none of an asset that keeps none (an empty pack is none)
    /// </summary>
    public static List<ScriptText> Read(IAsset holder, FileShare share = FileShare.Read)
    {
        switch (holder)
        {
            case BehaviourGraph or BehaviourCommandsSequence when !holder.IsInternal:
            {
                var path = holder.FullDataPath;
                if (!System.IO.File.Exists(path))
                {
                    return [];
                }

                var (text, bom) = AssetLinks.ReadText(path, share);
                return [new ScriptText(holder, ScriptPlace.File, text, bom)];
            }
            case GameObject when !holder.IsInternal:
                return PackOf(holder, share) is { Length: > 0 } pack ? [new ScriptText(holder, ScriptPlace.Pack, pack, false, PackProperty)] : [];
            case LevelChunk chunk:
                return ChunkPacksOf(chunk);
            default:
                return [];
        }
    }

    // The object's command pack: its data with its layers' values, else its data file's
    private static string? PackOf(IAsset gameObject, FileShare share)
    {
        if (ProjectContext.Current?.Overrides is { } store && store.DataValuesOf(gameObject).Count > 0)
        {
            return store.EffectiveDataDocument(gameObject)?[PackProperty] is JValue { Type: JTokenType.String } value ? (string?)value : null;
        }

        var path = gameObject.FullDataPath;
        if (!System.IO.File.Exists(path))
        {
            return null;
        }

        var text = AssetLinks.ReadText(path, share).Text;
        return JsonLinkSpots.StringAt(text, PackProperty)?.Value;
    }

    // The packs the chunk has values of its own of, by the place of the object's values in its list
    private static List<ScriptText> ChunkPacksOf(LevelChunk chunk)
    {
        var scripts = new List<ScriptText>();
        var overrides = chunk.Overrides.ToArray();
        for (var i = 0; i < overrides.Length; i++)
        {
            if (overrides[i] is not { } own || !own.Values.TryGetValue(ChunkPackKey, out var value) || value is not JValue { Type: JTokenType.String } pack
                || string.IsNullOrEmpty((string?)pack))
            {
                continue;
            }

            var path = JsonPaths.Property(JsonPaths.Property(JsonPaths.Index(nameof(LevelChunk.Overrides), i), nameof(AssetOverride.Values)), ChunkPackKey);
            scripts.Add(new ScriptText(chunk, ScriptPlace.ChunkPack, (string)pack!, false, path, own.Asset));
        }

        return scripts;
    }

    /// <summary>
    /// Writes the script's new text the way its asset keeps it, through the journal when one's given: a user's script file or object's data
    /// file in place (the rest of its JSON as it was), a game's script or object through the project's override of it (its save), a chunk's
    /// own value through the chunk's save
    /// </summary>
    public static void Write(ScriptText script, string text, FileJournal? journal = null)
    {
        var holder = script.Holder;
        switch (script.Place)
        {
            case ScriptPlace.File:
            {
                var path = holder.FullDataPath;
                // A game's script the project has no data file of yet: its text goes into the project's override of it
                if (!WriteGuard.CanWrite(path) && OverrideWriter.Takes(holder))
                {
                    journal?.KeepSaveOf(holder, true);
                    SetFileScript(holder, text);
                    holder.Serialize(SerializationFlags.SaveData);
                    return;
                }

                AssetLinks.WriteText(path, text, script.Bom, journal);
                if (holder.IsLoaded)
                {
                    holder.UnloadData();
                }

                return;
            }
            case ScriptPlace.Pack:
            {
                var path = holder.FullDataPath;
                if (OverrideWriter.Takes(holder) || !System.IO.File.Exists(path))
                {
                    journal?.KeepSaveOf(holder, true);
                    holder.GetData<GameObjectData>().BehaviourPack = text;
                    holder.Serialize(SerializationFlags.SaveData);
                    return;
                }

                var (json, bom) = AssetLinks.ReadText(path);
                var edited = JsonLinkSpots.ReplaceStringAt(json, PackProperty, text, AssetLinks.QuoteNewtonsoft)
                             ?? throw new IOException($"{holder.Alias}'s data has no command pack any more");
                AssetLinks.WriteText(path, edited, bom, journal);
                if (holder.IsLoaded)
                {
                    holder.UnloadData();
                }

                return;
            }
            case ScriptPlace.ChunkPack:
            {
                var chunk = (LevelChunk)holder;
                var own = chunk.Overrides.FirstOrDefault(own => own.Asset == script.Object && own.Values.ContainsKey(ChunkPackKey))
                          ?? throw new IOException($"{chunk.Alias} has no command pack of its own of {script.Object} any more");
                journal?.KeepSaveOf(chunk, false);
                own.Values[ChunkPackKey] = new JValue(text);
                chunk.Serialize();
                return;
            }
        }
    }

    private static void SetFileScript(IAsset holder, string text)
    {
        switch (holder)
        {
            case BehaviourGraph:
                holder.GetData<BehaviourGraphData>().Graph = text;
                break;
            case BehaviourCommandsSequence:
                holder.GetData<BehaviourCommandsSequenceData>().Code = text;
                break;
            default:
                throw new InvalidOperationException($"{holder.Alias} keeps no script file");
        }
    }

    /// <summary>
    /// What the scripts of the asset name that's the project's: names and strings looked up from the script, URIs the asset they name, none
    /// for what finds nothing or a particle system (the default chunk's particles are named)
    /// </summary>
    public static IEnumerable<LabURI> TargetsOf(ScriptText script)
    {
        var assets = AssetManager.Get();
        foreach (var reference in script.Find().References)
        {
            if (reference.IsUri)
            {
                yield return new LabURI(reference.Text);
            }
            else if (reference.IsName && reference.Kind is { } kind && kind != Twinsanity.AgentLab.AgentLabReferenceKind.ParticleSystem
                     && ScriptReferences.Lookup(script.Requester, kind, reference.Text, true).Target is { } target && assets.DoesAssetExist(target.Asset.URI))
            {
                yield return target.Asset.URI;
            }
        }
    }
}
