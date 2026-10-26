using System;
using TT_Lab.Plugins;
using TT_Lab.Util;

namespace TT_Lab.Commands;

// A feature's shell menu commands, context menu commands and dock panels, registered once before anything reads or adds to the registries:
// TT Lab's sets are found in its assembly (a class with a constructor without parameters each), so a feature's entries are in its own
// *Commands.cs file and nothing else gets edited to add one
internal interface ICommandSet
{
    void Register();
}

// TT Lab's command sets, registered once before any registry of commands or panels is read or added to: every registry's members call
// Ensure first. Not from the registries' static constructors: a set adds to several registries, and two threads first using two of them
// would each wait for the other's type to initialize while one of them held the scan
internal static class CommandSets
{
    private static readonly object Gate = new();
    private static volatile bool _registered;
    private static bool _registering;

    public static void Ensure()
    {
        if (_registered)
        {
            return;
        }

        lock (Gate)
        {
            // A set adding to a registry comes back here on the thread registering it
            if (_registered || _registering)
            {
                return;
            }

            _registering = true;
            // TT Lab's own, whatever runs first: a plugin's entry point adding a command fills the registries
            using var ttLab = ExtensionLedger.AsTtLab();
            try
            {
                foreach (var set in new RegistryEntries<ICommandSet>().Search(typeof(ICommandSet).Assembly))
                {
                    try
                    {
                        set.Register();
                    }
                    catch (Exception exception)
                    {
                        Log.WriteLine($"{set.GetType().FullName} didn't register all of its commands: {exception.Message}", Log.LogType.Error);
                    }
                }
            }
            finally
            {
                _registering = false;
                _registered = true;
            }
        }
    }
}
