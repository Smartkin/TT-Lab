using System.Collections.Generic;
using TT_Lab.Util;

namespace TT_Lab;

// The settings only TT Lab's editor reads, kept in the core's store and file (Preferences) under the keys they always had. Reading a key
// runs the type initializer, which registers every default first; a value loaded before stays
internal static class UiPreferences
{
    public static readonly string SillinessEnabled = Register("SillinessEnabled", true);
    public static readonly string ProjectsPath = Register("ProjectsPath", ManifestResourceLoader.GetPathInExe(""));
    public static readonly string ViewportSnapping = Register("ViewportSnapping", false);
    public static readonly string ViewportTranslationSnap = Register("ViewportTranslationSnap", 1.0);
    public static readonly string ViewportRotationSnap = Register("ViewportRotationSnap", 15.0);
    public static readonly string ViewportScaleSnap = Register("ViewportScaleSnap", 0.1);
    public static readonly string ViewportGridShown = Register("ViewportGridShown", true);
    // Whether chunks' scenes leave out the scenery's levels of detail past their distances, like the game
    public static readonly string ViewportLodCulling = Register("ViewportLodCulling", false);
    // Folders of the projects opened last, newest first
    public static readonly string RecentProjects = Register("RecentProjects", new List<string>());
    public static readonly string LastBuildProfile = Register("LastBuildProfile", "");
    // Whether the OGI viewers draw the model's skeleton over it
    public static readonly string OgiViewerSkeleton = Register("OgiViewerSkeleton", false);
    // Whether Discord shows what's done in TT Lab (Tools/Discord)
    public static readonly string DiscordRichPresence = Register("DiscordRichPresence", false);
    // Blender's executable, or its Flatpak's ID, that models are edited in (Tools/Blender), found on its own when empty
    public static readonly string BlenderPath = Register("BlenderPath", "");
    // The Preferences window's sections left collapsed, by their titles
    public static readonly string CollapsedPreferenceSections = Register("CollapsedPreferenceSections", new List<string>());
    // The code editor engine sources and the Log's located entries open in (Tools/Engine/CodeEditorLauncher): a preset's name, and the
    // command lines of your own (Custom) for a folder and for a file at a line
    public static readonly string CodeEditor = Register("CodeEditor", "VS Code");
    public static readonly string CodeEditorFolderCommand = Register("CodeEditorFolderCommand", "");
    public static readonly string CodeEditorFileCommand = Register("CodeEditorFileCommand", "");
    // What a behaviour graph's editor shows in its document's side pane, Code, Blueprint or Both, and the blueprint's share of the height in
    // Both (ViewModels/Editors/Behaviour)
    public static readonly string BehaviourEditorMode = Register("BehaviourEditorMode", "Both");
    public static readonly string BehaviourEditorSplit = Register("BehaviourEditorSplit", 0.5);
    // The author Export Mod suggests the first export's mod ID of (author.project), the first author of the mod exported last
    public static readonly string ModAuthor = Register("ModAuthor", "");
    // Whether the blueprint's canvas shows its minimap
    public static readonly string BlueprintMinimap = Register("BlueprintMinimap", true);
    // Whether the blueprint's nodes, frames and notes snap to its grid when they're dragged (Ctrl held moves them freely)
    public static readonly string BlueprintSnap = Register("BlueprintSnap", true);

    private static string Register(string key, object value)
    {
        Preferences.RegisterDefault(key, value);
        return key;
    }
}
