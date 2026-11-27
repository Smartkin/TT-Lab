using System.Collections.Generic;
using Avalonia.Media;
using Avalonia.Media.Immutable;
using TT_Lab.Blueprints;
using Twinsanity.AgentLab;

namespace TT_Lab.ViewModels.Editors.Behaviour.Blueprint;

// How a pin's kind is drawn
internal enum BlueprintPinShape
{
    // The flow: an arrow
    Arrow,
    // A command, condition, packet or assigner
    Square,
    // A value
    Circle
}

/// <summary>
/// The colours of a blueprint of nodes on TT Lab's dark look: a pin's by its type (the nodes design's table, every pair told apart, the
/// command's sky blue from the object reference's blue and the int's cyan from the enums' teal especially) and a node's header by its kind
/// </summary>
internal static class BlueprintLook
{
    public static readonly Color Flow = Color.FromRgb(0xF2, 0xF2, 0xF2);
    public static readonly Color Command = Color.FromRgb(0x7C, 0xCB, 0xFF);
    public static readonly Color Condition = Color.FromRgb(0xC7, 0x9B, 0xFF);
    public static readonly Color Packet = Color.FromRgb(0xFF, 0x92, 0x33);
    public static readonly Color Assigner = Color.FromRgb(0xF0, 0xC0, 0x30);
    public static readonly Color Float = Color.FromRgb(0x4C, 0xC9, 0x4C);
    public static readonly Color Int = Color.FromRgb(0x2E, 0xF2, 0xE0);
    public static readonly Color Bool = Color.FromRgb(0xE8, 0x4A, 0x4A);
    public static readonly Color Angle = Color.FromRgb(0xB8, 0xF0, 0x40);
    public static readonly Color Hex = Color.FromRgb(0x8C, 0x8C, 0x99);
    public static readonly Color Enum = Color.FromRgb(0x1A, 0x9C, 0x8C);
    public static readonly Color ObjectReference = Color.FromRgb(0x3C, 0x6C, 0xF0);
    public static readonly Color SurfaceReference = Color.FromRgb(0xA0, 0x68, 0x3A);
    public static readonly Color ParticleReference = Color.FromRgb(0xF2, 0x7A, 0xC8);
    public static readonly Color CutsceneReference = Color.FromRgb(0x3A, 0xC0, 0xA8);
    public static readonly Color BehaviourReference = Color.FromRgb(0xC8, 0x36, 0xE2);
    public static readonly Color Text = Color.FromRgb(0xB8, 0xAE, 0x9C);

    // What every node's body is drawn on
    public static readonly Color NodeBody = Color.FromRgb(0x26, 0x26, 0x2E);

    public static readonly IBrush NodeBodyBrush = new ImmutableSolidColorBrush(NodeBody);

    private static readonly Dictionary<Color, IBrush> Brushes = new();

    public static Color ColourOf(BlueprintPinType type)
    {
        return type.Kind switch
        {
            BlueprintPinKind.Flow => Flow,
            BlueprintPinKind.Command => Command,
            BlueprintPinKind.Condition => Condition,
            BlueprintPinKind.Packet => Packet,
            BlueprintPinKind.Assigner => Assigner,
            BlueprintPinKind.Float => Float,
            BlueprintPinKind.Int => Int,
            BlueprintPinKind.Bool => Bool,
            BlueprintPinKind.Angle => Angle,
            BlueprintPinKind.Hex => Hex,
            BlueprintPinKind.Enum => Enum,
            BlueprintPinKind.Reference => type.Name switch
            {
                nameof(AgentLabReferenceKind.Object) => ObjectReference,
                nameof(AgentLabReferenceKind.CollisionSurface) => SurfaceReference,
                nameof(AgentLabReferenceKind.ParticleSystem) => ParticleReference,
                nameof(AgentLabReferenceKind.Cutscene) => CutsceneReference,
                _ => BehaviourReference
            },
            _ => Text
        };
    }

    public static IBrush BrushOf(BlueprintPinType type) => BrushOf(ColourOf(type));

    public static BlueprintPinShape ShapeOf(BlueprintPinType type)
    {
        return type.Kind == BlueprintPinKind.Flow ? BlueprintPinShape.Arrow : type.IsStructural ? BlueprintPinShape.Square : BlueprintPinShape.Circle;
    }

    // What the header of a const of an enum is tinted with: the enums' teal, as dark as the other headers
    public static readonly Color EnumConstHeader = Color.FromRgb(0x14, 0x52, 0x4A);

    // A node's header, tinted by its kind, a const of an enum by its enum's colour
    public static IBrush HeaderOf(BlueprintNode node)
    {
        return node.ConstEnum != null ? BrushOf(EnumConstHeader) : HeaderOf(node.Kind, node.IsLoose);
    }

    public static IBrush HeaderOf(BlueprintNodeKind kind, bool isLoose)
    {
        if (isLoose)
        {
            return BrushOf(Color.FromRgb(0x3A, 0x3A, 0x40));
        }

        return BrushOf(kind switch
        {
            BlueprintNodeKind.Behaviour => Color.FromRgb(0x2E, 0x5A, 0x3A),
            BlueprintNodeKind.State => Color.FromRgb(0x34, 0x46, 0x5F),
            BlueprintNodeKind.Condition => Color.FromRgb(0x4E, 0x3A, 0x6E),
            BlueprintNodeKind.Command => Color.FromRgb(0x24, 0x4C, 0x66),
            BlueprintNodeKind.Packet => Color.FromRgb(0x6A, 0x42, 0x20),
            BlueprintNodeKind.Assigner => Color.FromRgb(0x5E, 0x50, 0x1E),
            _ => Color.FromRgb(0x3E, 0x44, 0x40)
        });
    }

    // What a pin's type is called in its tooltip: an enum's by its name, a reference's by what it refers to
    public static string NameOf(BlueprintPinType type)
    {
        return type.Kind switch
        {
            BlueprintPinKind.Enum => $"Enum {type.Name}",
            BlueprintPinKind.Reference => type.Name switch
            {
                nameof(AgentLabReferenceKind.Object) => "Object reference",
                nameof(AgentLabReferenceKind.CollisionSurface) => "Collision surface reference",
                nameof(AgentLabReferenceKind.ParticleSystem) => "Particle system reference",
                nameof(AgentLabReferenceKind.Cutscene) => "Cutscene reference",
                _ => "Behaviour reference"
            },
            BlueprintPinKind.Packet => "Control packet",
            BlueprintPinKind.Hex => "Hex word",
            _ => type.Kind.ToString()
        };
    }

    private static IBrush BrushOf(Color colour)
    {
        lock (Brushes)
        {
            if (!Brushes.TryGetValue(colour, out var brush))
            {
                Brushes[colour] = brush = new ImmutableSolidColorBrush(colour);
            }

            return brush;
        }
    }
}
