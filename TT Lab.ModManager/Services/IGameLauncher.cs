using System;
using System.Diagnostics;
using TT_Lab.Tools.Pcsx2;
using TT_Lab.Util;

namespace TT_Lab.ModManager.Services;

// Boots an image, PCSX2 in the app; tests give their own
public interface IGameLauncher
{
    void Play(string image);
}

// The settings' PCSX2, else the Flatpak or pcsx2-qt on the path (Pcsx2Install.Find), booting the image's own executable with the settings'
// arguments: no patched executable, host file system or PINE, the image is the game
public sealed class Pcsx2Launcher : IGameLauncher
{
    public void Play(string image)
    {
        var arguments = CommandLineArguments.Split(Preferences.GetPreference<string>(Preferences.Pcsx2Arguments));
        var install = Pcsx2Install.Find(Preferences.GetPreference<string>(Preferences.Pcsx2Path), arguments)
                      ?? throw new InvalidOperationException("PCSX2 isn't found: set its executable in the settings, or install it");
        Process.Start(install.StartInfo(null, image, arguments))?.Dispose();
        Log.WriteLine($"Playing {image} in PCSX2");
    }
}
