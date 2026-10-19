using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Linq;
using System.Reflection;
using Avalonia.Data.Converters;
using Twinsanity.TwinsanityInterchange.Enumerations;

namespace TT_Lab.ViewModels.Editors.PropertyGraph;

/// <summary>
/// What the game does with the members of its enums: their descriptions, and the flags it never reads
/// </summary>
public static class EnumMembers
{
    // Bits the game never reads, left out of the flags' check boxes: they keep what they have
    private static readonly HashSet<(Type Type, string Member)> NeverRead =
    [
        // Bit 1 only lets a switch back blend that nothing starts, bit 14 nothing reads (FollowCamera taking a camera)
        (typeof(Twinsanity.TwinsanityInterchange.Interfaces.Items.RM.Layout.ITwinCamera.CameraFlags), nameof(Twinsanity.TwinsanityInterchange.Interfaces.Items.RM.Layout.ITwinCamera.CameraFlags.Unused1)),
        (typeof(Twinsanity.TwinsanityInterchange.Interfaces.Items.RM.Layout.ITwinCamera.CameraFlags), nameof(Twinsanity.TwinsanityInterchange.Interfaces.Items.RM.Layout.ITwinCamera.CameraFlags.Unused14)),
        (typeof(Enums.AiPathFlags), nameof(Enums.AiPathFlags.Unused0)),
        (typeof(Enums.AiPathFlags), nameof(Enums.AiPathFlags.Unused1)),
    ];

    static EnumMembers()
    {
        // The tools' tags, set on every surface, and never set past the player's bit 20: none of them read (the decomp's SurfaceFlags)
        foreach (var bit in Enumerable.Range(0, 4).Concat(Enumerable.Range(12, 8)).Concat(Enumerable.Range(21, 11)))
        {
            NeverRead.Add((typeof(Enums.SurfaceCollisionFlags), Enum.GetName((Enums.SurfaceCollisionFlags)(1U << bit))!));
        }

        // Kinds of hit nothing in retail sends and no condition tests
        foreach (var name in Enum.GetNames<Enums.ContactKinds>().Where(name => name.StartsWith("Unused")))
        {
            NeverRead.Add((typeof(Enums.ContactKinds), name));
        }
    }

    /// <summary>
    /// What the game does with an enum member, its <see cref="DescriptionAttribute"/>
    /// </summary>
    public static string? HintOf(Type type, string member) => type.GetField(member)?.GetCustomAttribute<DescriptionAttribute>()?.Description;

    /// <summary>
    /// Whether the game never reads the flag, its check box is left out
    /// </summary>
    public static bool IsNeverRead(Type type, string member) => NeverRead.Contains((type, member));

    /// <summary>
    /// What the game does with an enum value, for its choice's tooltip
    /// </summary>
    public static IValueConverter HintConverter { get; } = new FuncValueConverter<object?, string?>(value => value is Enum member ? HintOf(member.GetType(), member.ToString()) : null);
}
