using System.Collections.Generic;
using System.Linq;
using TT_Lab.Mods.Install;
using TT_Lab.Pc.Mods;

namespace TT_Lab.ModManager.ViewModels;

// What the disc bar offers to install the mods into, the core's target of it and what the window says for it
internal sealed record TargetOption(string Key, string Name, InstallTarget Target)
{
    public static readonly TargetOption Image = new("Image", "Disc image", new ImageTarget())
    {
        Watermark = "Where the modded game's image goes",
        PickText = "Save as...",
        InstallText = "Build image",
        InstallHint = "Installs the mods on the disc into the image",
        WithoutThem = "Build Image makes the image without them"
    };

    public static readonly TargetOption PcPort = new("PcPort", "PC port", new PcTarget())
    {
        Watermark = "The folder the game was converted into with TT Lab Converter",
        PickText = "Folder...",
        InstallText = "Write Mods.zip",
        InstallHint = "Writes what the mods change of the game as Mods.zip into the converted game's folder, where the PC port loads it",
        WithoutThem = "Write Mods.zip makes it without them",
        NoMods = "No mods are enabled: Mods.zip has none, the PC port is the game as it is",
        WhyNotPlay = "PCSX2 plays the disc's image, the PC port is a game of its own"
    };

    public static IReadOnlyList<TargetOption> All { get; } = [Image, PcPort];

    // The output field's text while it's empty, and its button's
    public required string Watermark { get; init; }

    public required string PickText { get; init; }

    public required string InstallText { get; init; }

    public required string InstallHint { get; init; }

    // How an install goes on once mods were turned off
    public required string WithoutThem { get; init; }

    // What's said of an install of no mods, the plan's warning of it when none
    public string? NoMods { get; init; }

    // Why what it makes isn't played from here, none when it is
    public string? WhyNotPlay { get; init; }

    // "The image is being made"
    public string BeingMade => $"{char.ToUpperInvariant(Target.Name[0])}{Target.Name[1..]} is being made";

    // The option the settings keep by its key, the image for a key there's none of
    public static TargetOption Of(string? key) => All.FirstOrDefault(option => option.Key == key) ?? Image;

    public override string ToString() => Name;
}
