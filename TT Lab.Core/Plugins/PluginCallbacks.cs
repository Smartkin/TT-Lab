using System;
using System.Collections.Concurrent;

namespace TT_Lab.Plugins;

// What a registry does with a plugin's function it calls (an icon, a row, a scene's objects): what it throws is logged once per plugin and
// extension, and the registry goes on without its result. TT Lab's own are called as they are
internal static class PluginCallbacks
{
    private static readonly ConcurrentDictionary<(string Plugin, string Extension), byte> Told = new();

    // What it throws once the caller gave up on it (abandoned: the project it reads closed under it) is the caller's, no failure of the plugin
    public static T Call<T>(PluginInfo? owner, string extension, Func<T> call, Func<T> fallback, Func<bool>? abandoned = null)
    {
        if (owner == null)
        {
            return call();
        }

        try
        {
            return call();
        }
        catch (Exception exception) when (abandoned?.Invoke() != true)
        {
            if (Told.TryAdd((owner.Id, extension), 0))
            {
                Log.WriteLine($"{owner}: {extension} failed: {exception.Message}", Log.LogType.Error);
                Log.WriteLine(exception.ToString(), Log.LogType.Debug);
            }

            return fallback();
        }
    }

    // A function giving nothing: whether it ran to its end, what it did before it threw staying done
    public static bool Run(PluginInfo? owner, string extension, Action call) => Call(owner, extension, () =>
    {
        call();
        return true;
    }, () => false);
}
