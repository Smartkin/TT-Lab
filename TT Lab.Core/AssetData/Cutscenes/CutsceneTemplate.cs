using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using TT_Lab.AssetData.Code;
using TT_Lab.AssetData.Code.Behaviour;
using TT_Lab.AssetData.Instance;
using TT_Lab.Assets;
using TT_Lab.Assets.Code;
using TT_Lab.Assets.Cutscenes;
using Twinsanity.AgentLab.Syntax;

namespace TT_Lab.AssetData.Cutscenes;

/// <summary>
/// The behaviour a cutscene's queuing object gets when the editor makes it (the plan's Q22, after the demo's COM_CTS_CUTSCENE_DEMO): it ends
/// at once when the instance's persistent flag is set (the game sets it at a cutscene's natural end; an instance without a flag never has it,
/// so the check only counts with Plays once), else starts the cutscene screen, queues the cutscene, asks for it to start (the patched game
/// tries again every frame until its file is read and its music prepared) and shows its camera in one body, waits for it to finish while a
/// timeout of its length and 10 seconds cancels one that never started, then gives the follow camera back behind the player and ends the
/// cutscene screen. It's the user's to change from then on
/// </summary>
internal static class CutsceneTemplate
{
    /// <summary>
    /// The seconds past the cutscene's length the script waits before it cancels a cutscene that never finished
    /// </summary>
    public const Double TimeoutSlack = 10.0;

    /// <summary>
    /// The seconds the timeout has to leave past the cutscene's length (its file read and its music prepared before it starts) before the
    /// editor and the build warn that it cancels the cutscene
    /// </summary>
    public const Double TimeoutMargin = 5.0;

    // The packet the template waits with and its value of the seconds
    internal const String TimeoutPacket = "Timeout";
    private const String TimeoutDelay = "Delay";

    // The cutscene screen's fade in and out
    private const String ScreenFade = "0.5";

    /// <summary>
    /// What the template behaviour made for the cutscene is named, an identifier of the cutscene's name
    /// </summary>
    public static String BehaviourName(Cutscene cutscene) => $"COM_CTS_{Identifier(cutscene.Name)}";

    /// <summary>
    /// How a script names the cutscene: its name when that's an identifier, else its URI
    /// </summary>
    public static String ScriptName(Cutscene cutscene) => Identifier(cutscene.Name) == cutscene.Name ? cutscene.Name : $"\"{cutscene.URI}\"";

    private static String Identifier(String name)
    {
        var clean = new String(name.Select(character => Char.IsAsciiLetterOrDigit(character) || character == '_' ? character : '_').ToArray());
        return clean.Length > 0 && Char.IsAsciiDigit(clean[0]) ? $"_{clean}" : clean;
    }

    /// <summary>
    /// The template's timeout is the cutscene's length when it was made and stays the user's: none while it leaves the cutscene
    /// <see cref="TimeoutMargin"/> seconds past its length, else what it cancels. Only while the queuing object (a trigger message) or the
    /// queuing instance (its spawn behaviour) runs the template made for the cutscene and that still waits with its Timeout packet
    /// </summary>
    public static String? TimeoutWarning(Cutscene cutscene, CutsceneData data)
    {
        var assets = AssetManager.Get();
        var run = new List<LabURI>();
        if (data.QueuingObject != LabURI.Empty && assets.DoesAssetExist(data.QueuingObject) && assets.GetAsset(data.QueuingObject) is GameObject queuing)
        {
            run.AddRange(((IAsset)queuing).GetData<GameObjectData>().TriggerBehaviours.Select(message => message.TriggerBehaviour));
        }

        if (data.PreviewInstance != LabURI.Empty && assets.DoesAssetExist(data.PreviewInstance) && assets.GetAsset(data.PreviewInstance) is Assets.Instance.ObjectInstance instance)
        {
            run.Add(((IAsset)instance).GetData<ObjectInstanceData>().SpawnScript);
        }

        var name = BehaviourName(cutscene);
        var seconds = data.Frames / (Double)CutsceneData.FramesPerSecond;
        foreach (var uri in run.Distinct())
        {
            if (uri == LabURI.Empty || !assets.DoesAssetExist(uri) || assets.GetAsset(uri) is not BehaviourGraph graph || graph.Name != name ||
                TimeoutOf(((IAsset)graph).GetData<BehaviourGraphData>().Graph) is not { } timeout || seconds <= timeout - TimeoutMargin)
            {
                continue;
            }

            var needed = (seconds + TimeoutSlack).ToString("0.0", CultureInfo.InvariantCulture);
            return $"{cutscene.Name} lasts {seconds.ToString("0.0", CultureInfo.InvariantCulture)} s and {name}'s {TimeoutPacket} packet cancels it after " +
                   $"{timeout.ToString("0.0", CultureInfo.InvariantCulture)} s: give the packet's {TimeoutDelay} {needed} s";
        }

        return null;
    }

    /// <summary>
    /// The seconds the script's Timeout packet waits, none when it has none (or no value of them that reads)
    /// </summary>
    internal static Double? TimeoutOf(String? script)
    {
        if (String.IsNullOrEmpty(script))
        {
            return null;
        }

        var packet = AgentLabScript.Parse(script).Behaviour?.ControlPackets.FirstOrDefault(each => each.Name == TimeoutPacket);
        var delay = packet?.Data.LastOrDefault(value => value.Name == TimeoutDelay)?.ValueText;
        return Double.TryParse(delay, NumberStyles.Float, CultureInfo.InvariantCulture, out var value) ? value : null;
    }

    /// <summary>
    /// The command showing the cutscene's camera (NTSC 1.00 freezes with it, the build refuses cutscenes of that release)
    /// </summary>
    public const String ShowCutsceneCamera = "ToggleCutsceneCamera({shown = 2}, 0.0);";

    /// <summary>
    /// The command giving the follow camera back, reset behind the player
    /// </summary>
    public const String ShowFollowCamera = "ToggleCutsceneCamera({shown = 0, resets = true}, 0.5);";

    /// <summary>
    /// The template's script for a behaviour of the name queuing the cutscene of the name (both written as the script names them), the
    /// cutscene's frames giving its timeout
    /// </summary>
    public static String Script(String behaviour, String cutscene, Int32 frames)
    {
        var timeout = (frames / (Double)CutsceneData.FramesPerSecond + TimeoutSlack).ToString("0.0###", CultureInfo.InvariantCulture);
        return $$"""
                 // Plays the cutscene {{cutscene}} on the instance it runs on, made by the cutscene editor: change it as you like
                 [StartFrom(Start)]
                 [Priority(50)]
                 behaviour {{behaviour}} {

                     starter {
                         assigner = {
                             AssignType = ME;
                         }
                     }

                     // Cancels a cutscene that never finished: its length and {{TimeoutSlack.ToString("0", CultureInfo.InvariantCulture)}} seconds
                     packet {{TimeoutPacket}} {
                         settings {
                             Space = WORLD_SPACE;
                             Motion = NO_MOTION;
                             ContinuousRotate = NO_CONT_ROTATION;
                             AccelerationFunction = NO_ACCEL;
                             Translates = false;
                             Rotates = false;
                             TranslationContinues = false;
                             TracksDestination = false;
                             InterpolatesAngles = false;
                             YawFaces = false;
                             PitchFaces = false;
                             OrientsPredicts = false;
                             KeyIsLocal = false;
                             UsesRotator = false;
                             UsesInterpolator = false;
                             UsesPhysics = false;
                             ContinuouslyRotatesInWorldSpace = false;
                             Axes = NO_NATURAL;
                             Stalls = false;
                         }
                         data {
                             {{TimeoutDelay}} = {{timeout}};
                         }
                     }

                     // Plays once: the game sets the instance's persistent flag at the cutscene's end, an instance without one plays it every time
                     state Start() {
                         if IsLoadZoneStateSet() > 0.5 {
                             execute Done;
                         }
                         else {
                             CutsceneStart({{ScreenFade}});
                             QueueObjectVideo({{cutscene}});
                             StartObjectVideo();
                             {{ShowCutsceneCamera}}
                             execute Playing;
                         }
                     }

                     [Interrupting]
                     [ControlPacket({{TimeoutPacket}})]
                     state Playing() {
                         completion {
                             CancelVideo();
                             execute Finish;
                         }
                         if CutsceneFinished() > 0.5 {
                             execute Finish;
                         }
                     }

                     state Finish() {
                         else {
                             {{ShowFollowCamera}}
                             CutsceneEnd({{ScreenFade}});
                             execute Done;
                         }
                     }

                     state Done() {
                     }
                 }
                 """;
    }
}
