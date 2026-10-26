using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Linq;
using System.Reflection;
using Avalonia.Data.Converters;
using TT_Lab.Plugins;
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

    private static readonly object RegistrationLock = new();
    // What's registered of members of enums TT Lab can't give attributes (another assembly's), over their descriptions and the marks above,
    // replaced whole by Register: editors are made on any thread
    private static volatile Dictionary<(Type Type, string Member), (string? Hint, bool? IsNeverRead)> _registered = new();

    static EnumMembers()
    {
        ExtensionLedger.AddRegistry(nameof(EnumMembers), key => Remove(((Type, string))key));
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

        // TT Lab's marks are its own: a plugin can't take them (Register)
        foreach (var key in NeverRead)
        {
            ExtensionLedger.Claim(nameof(EnumMembers), key, null, $"{key.Type.Name}.{key.Member}");
        }
    }

    /// <summary>
    /// What a member of an enum that can't carry attributes (a type of another assembly) means: its hint in place of its
    /// <see cref="DescriptionAttribute"/>, and whether the game never reads it in place of TT Lab's mark. What isn't given stays as it was,
    /// the editors made after it show it
    /// </summary>
    public static void Register(Type type, string member, string? hint = null, bool? neverRead = null)
    {
        ArgumentNullException.ThrowIfNull(type);
        if (!type.IsEnum || !Enum.GetNames(type).Contains(member))
        {
            throw new ArgumentException($"{type.Name} has no member {member}", nameof(member));
        }

        if (hint == null && neverRead == null)
        {
            throw new ArgumentException($"Nothing to register of {type.Name}.{member}: give its hint or whether it's never read", nameof(hint));
        }

        // A plugin's (its enum's, else the plugin whose entry point runs) can't take the place of TT Lab's or another plugin's
        if (!ExtensionLedger.Claim(nameof(EnumMembers), (type, member), ExtensionLedger.OwnerOf(type), $"{type.Name}.{member}"))
        {
            return;
        }

        lock (RegistrationLock)
        {
            var registered = new Dictionary<(Type Type, string Member), (string? Hint, bool? IsNeverRead)>(_registered);
            registered.TryGetValue((type, member), out var before);
            registered[(type, member)] = (hint ?? before.Hint, neverRead ?? before.IsNeverRead);
            _registered = registered;
        }

        DocumentMetadataCache.Clear();
    }

    private static void Remove((Type Type, string Member) key)
    {
        lock (RegistrationLock)
        {
            var registered = new Dictionary<(Type Type, string Member), (string? Hint, bool? IsNeverRead)>(_registered);
            registered.Remove(key);
            _registered = registered;
        }

        DocumentMetadataCache.Clear();
    }

    /// <summary>
    /// What the game does with an enum member: its registered hint, else its <see cref="DescriptionAttribute"/>
    /// </summary>
    internal static string? HintOf(Type type, string member) =>
        _registered.TryGetValue((type, member), out var registered) && registered.Hint != null
            ? registered.Hint
            : type.GetField(member)?.GetCustomAttribute<DescriptionAttribute>()?.Description;

    /// <summary>
    /// Whether the game never reads the flag, its check box is left out
    /// </summary>
    internal static bool IsNeverRead(Type type, string member) =>
        _registered.TryGetValue((type, member), out var registered) && registered.IsNeverRead is { } mark ? mark : NeverRead.Contains((type, member));

    /// <summary>
    /// What the game does with an enum value, for its choice's tooltip
    /// </summary>
    internal static IValueConverter HintConverter { get; } = new FuncValueConverter<object?, string?>(value => value is Enum member ? HintOf(member.GetType(), member.ToString()) : null);
}

// The hint converter as XAML's x:Static takes it, which only finds public members (of a type of any access)
internal static class EnumMemberHints
{
    public static IValueConverter Converter => EnumMembers.HintConverter;
}
