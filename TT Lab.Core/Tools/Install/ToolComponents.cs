using System;
using System.Collections.Generic;
using System.Linq;

namespace TT_Lab.Tools.Install;

// What Tools > Install the tools offers, in its order: twinstudio's tools, and the engine's components, which register theirs in this static
// constructor; a component registered again under its ID takes the earlier one's place
public static class ToolComponents
{
    private static readonly object Gate = new();
    private static readonly List<ToolComponent> Registered = [.. TwinstudioComponent.All];

    public static IReadOnlyList<ToolComponent> All
    {
        get
        {
            lock (Gate)
            {
                return [.. Registered];
            }
        }
    }

    public static void Register(ToolComponent component)
    {
        ArgumentNullException.ThrowIfNull(component);
        lock (Gate)
        {
            var at = Registered.FindIndex(registered => registered.Id == component.Id);
            if (at >= 0)
            {
                Registered[at] = component;
            }
            else
            {
                Registered.Add(component);
            }
        }
    }

    public static ToolComponent? Find(string id)
    {
        lock (Gate)
        {
            return Registered.FirstOrDefault(component => component.Id == id);
        }
    }
}
