using System;
using System.Collections.Generic;
using System.Diagnostics;
using TT_Lab.Tools.Pcsx2;
using TT_Lab.Util;

namespace TT_Lab.ModManager.Services;

// Boots an image, PCSX2 in the app; tests give their own
internal interface IGameLauncher
{
    // Whether there's something to boot it with: Play asks for PCSX2's executable first when there isn't
    bool IsFound { get; }

    void Play(string image);
}

// The settings' PCSX2, else the Flatpak or pcsx2-qt on the path (Pcsx2Install.Find), booting the image's own executable with the settings'
// arguments: no patched executable, host file system or PINE, the image is the game
internal sealed class Pcsx2Launcher : IGameLauncher
{
    public bool IsFound => Find(Arguments) != null;

    public void Play(string image)
    {
        var arguments = Arguments;
        var install = Find(arguments) ?? throw new InvalidOperationException("PCSX2 isn't found: set its executable in the settings, or install it");
        Process.Start(install.StartInfo(null, image, arguments))?.Dispose();
        Log.WriteLine($"Playing {image} in PCSX2");
    }

    private static List<string> Arguments => CommandLineArguments.Split(Preferences.GetPreference<string>(Preferences.Pcsx2Arguments));

    private static Pcsx2Install? Find(List<string> arguments) => Pcsx2Install.Find(Preferences.GetPreference<string>(Preferences.Pcsx2Path), arguments);
}
