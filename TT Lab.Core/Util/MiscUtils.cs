using System;
using System.Runtime;
using System.Runtime.InteropServices;
using Twinsanity.TwinsanityInterchange.Enumerations;

namespace TT_Lab.Util;

internal static class MiscUtils
{
    /// <summary>
    /// The picture of what has no texture: the viewport draws it for parts without a material, and placeholder textures are made of it
    /// </summary>
    public const string BoatGuyPath = "Media/boat_guy.png";

    public static object? ConvertEnum(Type t, object? o)
    {
        return Enum.TryParse(t, o?.ToString(), out var result) ? result : null;
    }

    public static T? ConvertEnum<T>(object? o)
    {
        return (T?)ConvertEnum(typeof(T), o);
    }

    public static void CollectReleasedMemory()
    {
        // Big vertex and texture arrays live on the large object heap which isn't compacted unless asked to, keeping the freed memory committed
        GCSettings.LargeObjectHeapCompactionMode = GCLargeObjectHeapCompactionMode.CompactOnce;
        GC.Collect(GC.MaxGeneration, GCCollectionMode.Forced, true, true);
        // Native resources like bitmaps are only freed by their finalizers
        GC.WaitForPendingFinalizers();
        // After allocation heavy work like importing a project the GC otherwise keeps gigabytes of freed regions committed for a long time
        GC.Collect(GC.MaxGeneration, GCCollectionMode.Aggressive, true, true);

        if (!OperatingSystem.IsLinux())
        {
            return;
        }

        // glibc keeps freed native memory in its per thread arenas instead of returning it to the OS
        try
        {
            MallocTrim(0);
        }
        catch (Exception ex) when (ex is EntryPointNotFoundException or DllNotFoundException)
        {
            // Not glibc (e.g. musl), nothing to trim
        }
    }

    [DllImport("libc", EntryPoint = "malloc_trim")]
    private static extern int MallocTrim(nuint pad);

    public static Enums.InstanceState ChangeFlag(this Enums.InstanceState state, Enums.InstanceState flags, Boolean set)
    {
        if (!set)
        {
            return state.UnsetFlag(flags);
        }
        return state.SetFlag(flags);
    }
    public static Enums.InstanceState SetFlag(this Enums.InstanceState state, Enums.InstanceState flags)
    {
        state |= flags;
        return state;
    }
    public static Enums.InstanceState UnsetFlag(this Enums.InstanceState state, Enums.InstanceState flags)
    {
        state &= ~flags;
        return state;
    }

    public static Enums.TriggerActivatorObjects ChangeFlag(this Enums.TriggerActivatorObjects state, Enums.TriggerActivatorObjects flags, Boolean set)
    {
        if (!set)
        {
            return state.UnsetFlag(flags);
        }
        return state.SetFlag(flags);
    }
    
    public static Enums.TriggerActivatorObjects SetFlag(this Enums.TriggerActivatorObjects state, Enums.TriggerActivatorObjects flags)
    {
        state |= flags;
        return state;
    }
    
    public static Enums.TriggerActivatorObjects UnsetFlag(this Enums.TriggerActivatorObjects state, Enums.TriggerActivatorObjects flags)
    {
        state &= ~flags;
        return state;
    }
}