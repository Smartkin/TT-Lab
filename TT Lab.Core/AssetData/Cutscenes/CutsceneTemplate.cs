using System;
using System.Globalization;
using TT_Lab.Tools.Pcsx2;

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

    // The cutscene screen's fade in and out
    private const String ScreenFade = "0.5";

    /// <summary>
    /// The command showing the cutscene's camera. Kept in one place: on NTSC 1.00 the cutscene camera freezes the chunk (being looked into), a
    /// release may need another way once the cause is known
    /// </summary>
    public static String ShowCutsceneCamera(GameRelease? release = null) => "ToggleCutsceneCamera({shown = 2}, 0.0);";

    /// <summary>
    /// The command giving the follow camera back, reset behind the player
    /// </summary>
    public const String ShowFollowCamera = "ToggleCutsceneCamera({shown = 0, resets = true}, 0.5);";

    /// <summary>
    /// The template's script for a behaviour of the name queuing the cutscene of the name (both written as the script names them), the
    /// cutscene's frames giving its timeout
    /// </summary>
    public static String Script(String behaviour, String cutscene, Int32 frames, GameRelease? release = null)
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
                     packet Timeout {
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
                             Delay = {{timeout}};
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
                             {{ShowCutsceneCamera(release)}}
                             execute Playing;
                         }
                     }

                     [Interrupting]
                     [ControlPacket(Timeout)]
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
