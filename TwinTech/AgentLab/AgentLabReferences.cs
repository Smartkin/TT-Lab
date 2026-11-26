using System;
using System.Globalization;
using System.IO;
using Twinsanity.AgentLab.Syntax;
using Twinsanity.TwinsanityInterchange.Common.AgentLab;

namespace Twinsanity.AgentLab;

/// <summary>
/// What a reference of a script names
/// </summary>
public enum AgentLabReferenceKind
{
    /// <summary>
    /// A behaviour graph by its ID: a state's child behaviour
    /// </summary>
    Behaviour,
    /// <summary>
    /// A game object by its ID
    /// </summary>
    Object,
    /// <summary>
    /// A collision surface of the default chunk by its ID, which is its place in the game's table of surfaces
    /// </summary>
    CollisionSurface,
    /// <summary>
    /// A particle system of the default chunk by its index
    /// </summary>
    ParticleSystem,
    /// <summary>
    /// A recorded cutscene by what QueueObjectVideo's word packs of it: its number among its version's and its music's settings
    /// (<see cref="Twinsanity.TwinsanityInterchange.Common.Cutscenes.TwinCutsceneWord"/>)
    /// </summary>
    Cutscene
}

/// <summary>
/// How a reference is written in a script
/// </summary>
public enum AgentLabReferenceForm
{
    /// <summary>
    /// A name written bare, an identifier
    /// </summary>
    Name,
    /// <summary>
    /// A string in either quotes: a URI when it starts with <c>res://</c>, a name otherwise
    /// </summary>
    String,
    /// <summary>
    /// A number, the value itself
    /// </summary>
    Number,
    /// <summary>
    /// <c>none</c>, the value the game reads as nothing
    /// </summary>
    None,
    /// <summary>
    /// <c>any</c>, the value the game reads as every one
    /// </summary>
    Any
}

/// <summary>
/// What a value of a script refers to and how the game reads it: the kind of what it names, the values the game gives a meaning of
/// their own, whether it compares an object's whole ID, whether it makes an instance of the object and, for a slot of a list, the
/// count the game reads the slots below of. The definitions declare it after an <c>int</c> (<c>int&lt;object, none = 0xFF&gt;</c>),
/// their JSON keeps it as an <see cref="AgentLabReferenceDef"/>
/// </summary>
public sealed class AgentLabReferenceSpec
{
    private const string ObjectKindName = "object";
    private const string SurfaceKindName = "surface";
    private const string ParticleKindName = "particle";
    private const string CutsceneKindName = "cutscene";
    private const string BehaviourKindName = "behaviour";

    // None and Any as the definitions wrote them, null for a spec made of numbers
    private readonly string _noneText;
    private readonly string _anyText;

    /// <summary>
    /// What refers to a kind of thing, with its special values and its list's counts
    /// </summary>
    /// <param name="kind">What it names</param>
    /// <param name="none">The value the game reads as nothing, null for none</param>
    /// <param name="any">The value the game reads as every one, null for none</param>
    /// <param name="whole">The game compares an object's whole ID, not its low 15 bits</param>
    /// <param name="countedBy">For a slot of a list: the parameter (<c>parameter.field</c> for a packed one's field) holding how many
    /// of the list's slots the game reads</param>
    /// <param name="hanging">For a slot of RequestFocus's hanging list: the parameter or field counting that list</param>
    /// <param name="spawns">The game makes an instance of the object there</param>
    /// <exception cref="ArgumentException"><paramref name="none"/> and <paramref name="any"/> are the same value, a hanging
    /// list without a list's count, or what's spawned isn't an object</exception>
    public AgentLabReferenceSpec(AgentLabReferenceKind kind, long? none = null, long? any = null, bool whole = false, string countedBy = null, string hanging = null,
        bool spawns = false)
        : this(kind, none, any, whole, countedBy, hanging, spawns, null, null)
    {
    }

    private AgentLabReferenceSpec(AgentLabReferenceKind kind, long? none, long? any, bool whole, string countedBy, string hanging, bool spawns, string noneText,
        string anyText)
    {
        if (none != null && none == any)
        {
            throw new ArgumentException($"none and any can't be the same value, {none}", nameof(any));
        }

        if (hanging != null && countedBy == null)
        {
            throw new ArgumentException("A hanging list's slots are only read while the list's count isn't 0, they need the list's count", nameof(hanging));
        }

        if (spawns && kind != AgentLabReferenceKind.Object)
        {
            throw new ArgumentException($"Only an object is spawned, not a {KindName(kind)}", nameof(spawns));
        }

        Kind = kind;
        None = none;
        Any = any;
        Whole = whole;
        CountedBy = countedBy;
        Hanging = hanging;
        Spawns = spawns;
        _noneText = noneText;
        _anyText = anyText;
    }

    /// <summary>
    /// What the value names
    /// </summary>
    public AgentLabReferenceKind Kind { get; }

    /// <summary>
    /// The value the game reads as nothing (no filter, no instance, no particle system), written <c>none</c>; null when it has none
    /// </summary>
    public long? None { get; }

    /// <summary>
    /// The value the game reads as every one (any object, any surface), written <c>any</c>; null when it has none
    /// </summary>
    public long? Any { get; }

    /// <summary>
    /// Whether the game compares an object's whole ID, not its low 15 bits
    /// </summary>
    public bool Whole { get; }

    /// <summary>
    /// Whether the game makes an instance of the object there (SpawnResidentAgent, AttachSpring's end, CreateCrateContents, Shoot): a
    /// chunk running the script has to have the object, which a build brings into it; the other places only compare an object's ID
    /// </summary>
    public bool Spawns { get; }

    /// <summary>
    /// What a packed field of the reference is when a script leaves it out of its braces: <see cref="None"/>, else
    /// <see cref="Any"/>, else 0
    /// </summary>
    public long LeftOut => None ?? Any ?? 0;

    /// <summary>
    /// The bits of the value the game compares: an object's low 15 bits where the game masks its ID, every bit otherwise
    /// </summary>
    public uint Mask => Kind == AgentLabReferenceKind.Object && !Whole ? 0x7FFFu : 0xFFFFFFFFu;

    /// <summary>
    /// For a slot of a list: the command's parameter holding how many of the list's slots the game reads, <c>parameter.field</c>
    /// for a field of a packed one; null for a value of its own. The list's slots are the command's references counted by it, in
    /// the order of the parameters and their fields
    /// </summary>
    public string CountedBy { get; }

    /// <summary>
    /// For a slot of RequestFocus's hanging list: the parameter or field counting that list, whose slots are the command's
    /// references naming it in order and are read below it while <see cref="CountedBy"/>'s count isn't 0; null otherwise
    /// </summary>
    public string Hanging { get; }

    /// <summary>
    /// Whether the reference is a slot of a list: the game reads it only while its place is below the list's count
    /// </summary>
    public bool IsCounted => CountedBy != null;

    // None and Any as the definitions wrote them, for a spec made of numbers decimal up to 9 and hex past it; null where there's none
    internal string NoneText => _noneText ?? Format(None);
    internal string AnyText => _anyText ?? Format(Any);

    /// <summary>
    /// What the definitions say: their <see cref="AgentLabReferenceDef"/>'s kind and values
    /// </summary>
    /// <exception cref="InvalidDataException">The kind isn't one the definitions name, a value isn't a number, none and any are
    /// the same, <c>whole</c> or <c>spawns</c> isn't an object's or a hanging list has no list's count</exception>
    public static AgentLabReferenceSpec Of(AgentLabReferenceDef definition)
    {
        ArgumentNullException.ThrowIfNull(definition);
        if (!TryParseKind(definition.Kind, out var kind))
        {
            throw new InvalidDataException($"A reference names {Describe(definition.Kind)}, not object, surface, particle or cutscene");
        }

        var none = ValueOf(definition.None, "none");
        var any = ValueOf(definition.Any, "any");
        if (definition.Whole && kind != AgentLabReferenceKind.Object)
        {
            throw new InvalidDataException($"Only an object's ID is compared whole, not a {definition.Kind}'s");
        }

        if (definition.Spawns && kind != AgentLabReferenceKind.Object)
        {
            throw new InvalidDataException($"Only an object is spawned, not a {definition.Kind}");
        }

        try
        {
            return new AgentLabReferenceSpec(kind, none, any, definition.Whole, NullIfEmpty(definition.CountedBy), NullIfEmpty(definition.Hanging),
                definition.Spawns, NullIfEmpty(definition.None), NullIfEmpty(definition.Any));
        }
        catch (ArgumentException exception)
        {
            throw new InvalidDataException(exception.Message, exception);
        }
    }

    /// <summary>
    /// How the definitions name a kind after an int and their JSON's <c>Kind</c>: object, surface, particle, cutscene, and behaviour for a
    /// state's child behaviour, which no definition refers to
    /// </summary>
    public static string KindName(AgentLabReferenceKind kind)
    {
        return kind switch
        {
            AgentLabReferenceKind.Object => ObjectKindName,
            AgentLabReferenceKind.CollisionSurface => SurfaceKindName,
            AgentLabReferenceKind.ParticleSystem => ParticleKindName,
            AgentLabReferenceKind.Cutscene => CutsceneKindName,
            _ => BehaviourKindName
        };
    }

    /// <summary>
    /// The kind a definition names: object, surface, particle or cutscene
    /// </summary>
    public static bool TryParseKind(string name, out AgentLabReferenceKind kind)
    {
        switch (name)
        {
            case ObjectKindName:
                kind = AgentLabReferenceKind.Object;
                return true;
            case SurfaceKindName:
                kind = AgentLabReferenceKind.CollisionSurface;
                return true;
            case ParticleKindName:
                kind = AgentLabReferenceKind.ParticleSystem;
                return true;
            case CutsceneKindName:
                kind = AgentLabReferenceKind.Cutscene;
                return true;
            default:
                kind = default;
                return false;
        }
    }

    /// <summary>
    /// The reference as the definitions declare it after an int, <c>&lt;object, none = 0xFF, whole&gt;</c>: its definition's
    /// <see cref="AgentLabReferenceDef.ToString"/>, the numbers as the definitions wrote them, or for a spec made of numbers decimal
    /// up to 9 and hex past it
    /// </summary>
    public override string ToString()
    {
        return new AgentLabReferenceDef
        {
            Kind = KindName(Kind),
            None = NoneText,
            Any = AnyText,
            Whole = Whole,
            Spawns = Spawns,
            CountedBy = CountedBy,
            Hanging = Hanging
        }.ToString();
    }

    private static long? ValueOf(string text, string option)
    {
        if (string.IsNullOrEmpty(text))
        {
            return null;
        }

        if (!AgentLabReferenceDef.TryParseValue(text, out var value))
        {
            throw new InvalidDataException($"A reference's {option} is {text}, not a number");
        }

        return value;
    }

    private static string NullIfEmpty(string text) => string.IsNullOrEmpty(text) ? null : text;

    private static string Describe(string kind) => string.IsNullOrEmpty(kind) ? "no kind" : kind;

    private static string Format(long? value)
    {
        if (value == null)
        {
            return null;
        }

        return value < 10 ? value.Value.ToString(CultureInfo.InvariantCulture) : "0x" + value.Value.ToString("X", CultureInfo.InvariantCulture);
    }
}

/// <summary>
/// A reference written in a script: what it names, how it's written and where, and what it's an argument of
/// </summary>
public sealed class AgentLabReferenceSite
{
    /// <summary>
    /// What a string naming an asset by its URI starts with
    /// </summary>
    public const string UriPrefix = "res://";

    /// <summary>
    /// A reference of the script
    /// </summary>
    /// <param name="spec">What it refers to</param>
    /// <param name="form">How it's written</param>
    /// <param name="text">The name, the string without its quotes, the number as it's written, or none or any</param>
    /// <param name="span">Where it is in the script, a string's quotes included</param>
    /// <param name="owner">The command or condition it's an argument of, or the state whose child behaviour it is</param>
    /// <param name="parameter">The parameter it's given for, null for a child behaviour</param>
    /// <param name="field">The packed field it's given for, null for a whole parameter, a condition's parameter or a child behaviour</param>
    public AgentLabReferenceSite(AgentLabReferenceSpec spec, AgentLabReferenceForm form, string text, TextSpan span, string owner, string parameter = null, string field = null)
    {
        Spec = spec ?? throw new ArgumentNullException(nameof(spec));
        Form = form;
        Text = text ?? throw new ArgumentNullException(nameof(text));
        Span = span;
        Owner = owner;
        Parameter = parameter;
        Field = field;
    }

    /// <summary>
    /// What the reference names
    /// </summary>
    public AgentLabReferenceKind Kind => Spec.Kind;

    /// <summary>
    /// How it's written
    /// </summary>
    public AgentLabReferenceForm Form { get; }

    /// <summary>
    /// The name, the string without its quotes, the number as it's written, or none or any
    /// </summary>
    public string Text { get; }

    /// <summary>
    /// Where the reference is in the script, a string's quotes included
    /// </summary>
    public TextSpan Span { get; }

    /// <summary>
    /// What the place it's written in refers to
    /// </summary>
    public AgentLabReferenceSpec Spec { get; }

    /// <summary>
    /// The command or condition the reference is an argument of, or the state whose child behaviour it is
    /// </summary>
    public string Owner { get; }

    /// <summary>
    /// The parameter it's given for, null for a child behaviour
    /// </summary>
    public string Parameter { get; }

    /// <summary>
    /// The packed field it's given for, null for a whole parameter, a condition's parameter or a child behaviour
    /// </summary>
    public string Field { get; }

    /// <summary>
    /// Whether it names what it refers to by its name: written bare, or a string that isn't a URI
    /// </summary>
    public bool IsName => Form == AgentLabReferenceForm.Name || (Form == AgentLabReferenceForm.String && !IsUri);

    /// <summary>
    /// Whether it's a string naming an asset by its URI
    /// </summary>
    public bool IsUri => Form == AgentLabReferenceForm.String && Text.StartsWith(UriPrefix, StringComparison.Ordinal);

    /// <summary>
    /// The reference, where it is and what it's given for, for debugging
    /// </summary>
    public override string ToString()
    {
        var place = Parameter == null ? Owner : Field == null ? $"{Owner}.{Parameter}" : $"{Owner}.{Parameter}.{Field}";
        return $"{Form} {Text} {Span} in {place} {Spec}";
    }
}

/// <summary>
/// What a reference written as a name or a URI compiles to: its value, or why it can't be one, and what may be wrong with it
/// </summary>
public sealed class AgentLabReferenceLookup
{
    private AgentLabReferenceLookup(long value, string error, string warning)
    {
        Value = value;
        Error = error;
        Warning = warning;
    }

    /// <summary>
    /// The value the reference compiles to, 0 when nothing was found
    /// </summary>
    public long Value { get; }

    /// <summary>
    /// Why the reference compiles to nothing (it names nothing, several things or something of another kind or version), null when
    /// it was found
    /// </summary>
    public string Error { get; }

    /// <summary>
    /// What may be wrong with a reference that was found (a URI out of the script's scope), null for nothing
    /// </summary>
    public string Warning { get; }

    /// <summary>
    /// Whether the reference was found
    /// </summary>
    public bool IsFound => Error == null;

    /// <summary>
    /// The reference compiles to the value
    /// </summary>
    public static AgentLabReferenceLookup Found(long value, string warning = null)
    {
        return new AgentLabReferenceLookup(value, null, warning);
    }

    /// <summary>
    /// The reference compiles to nothing, for the reason given
    /// </summary>
    public static AgentLabReferenceLookup NotFound(string error)
    {
        return new AgentLabReferenceLookup(0, error ?? throw new ArgumentNullException(nameof(error)), null);
    }

    /// <summary>
    /// The value or the error, and the warning, for debugging
    /// </summary>
    public override string ToString()
    {
        var found = IsFound ? Value.ToString(CultureInfo.InvariantCulture) : Error;
        return Warning == null ? found : $"{found} ({Warning})";
    }
}
