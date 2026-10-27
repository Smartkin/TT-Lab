using System;
using System.Reactive.Disposables;
using System.Threading;

namespace TT_Lab.Project;

/// <summary>
/// The writes into the game's packages that unpacking them makes: creating a project, the game's packages a project lacks unpacked again
/// and fresh unpacks (<see cref="ProjectManager.UnpackRetail"/>). Every write on a flow within <see cref="AllowAll"/>, and in the tasks it
/// starts, is one of the unpack's
/// </summary>
internal static class RetailWrites
{
    private static readonly AsyncLocal<int> Unpacking = new();

    /// <summary>
    /// Whether the flow unpacks the game's packages, which writes them
    /// </summary>
    public static bool AreAllowed => Unpacking.Value > 0;

    /// <summary>
    /// The flow unpacks the game's packages until it's disposed
    /// </summary>
    public static IDisposable AllowAll()
    {
        var previous = Unpacking.Value;
        Unpacking.Value = previous + 1;
        return Disposable.Create(() => Unpacking.Value = previous);
    }
}
