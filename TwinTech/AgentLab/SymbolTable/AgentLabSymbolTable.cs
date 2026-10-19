using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using Twinsanity.TwinsanityInterchange.Common.AgentLab;
using Twinsanity.TwinsanityInterchange.Interfaces.Items.RM.Code.AgentLab;

namespace Twinsanity.AgentLab.SymbolTable;

public class AgentLabSymbolTable
{
    private readonly Dictionary<string, AgentLabSymbol> _symbols = new();
    private Func<int> constIdGenerator;
    
    public AgentLabSymbolTable Parent { get; init; }
    public List<AgentLabSymbolTable> Children { get; } = new();

    public AgentLabSymbolTable() : this(true)
    {
    }

    // Tables that only hold an action's parameters or an enum's values never look up types, and there's one for each of
    // the thousand actions so defining the primitives in them took most of the time spent building symbol tables
    internal AgentLabSymbolTable(bool withBuiltInPrimitives)
    {
        constIdGenerator = GetIdGenerator();
        if (withBuiltInPrimitives)
        {
            InitBuiltInPrimitives();
        }
    }

    internal int GenerateConstId()
    {
        return constIdGenerator();
    }

    private Func<int> GetIdGenerator()
    {
        var id = 0;
        return () => id++;
    }

    internal IEnumerable<AgentLabSymbol> GetAllSymbols()
    {
        return _symbols.Values;
    }

    internal IEnumerable<T> GetSymbols<T>() where T : AgentLabSymbol
    {
        return _symbols.Values.OfType<T>();
    }

    public void Define(AgentLabSymbol symbol)
    {
        _symbols.Add(symbol.Name, symbol);
    }

    public T Lookup<T>(string name) where T : AgentLabSymbol
    {
        return Lookup(name) as T;
    }

    public AgentLabSymbol Lookup(string name)
    {
        var symbol = _symbols.GetValueOrDefault(name);
        if (symbol == null)
        {
            foreach (var child in Children)
            {
                symbol = child.Lookup(name);
                if (symbol != null)
                {
                    break;
                }
            }
        }
        
        if (symbol == null && Parent != null)
        {
            symbol = Parent.Lookup(name);
        }
        return symbol;
    }

    /// <summary>
    /// Type of Prop(index), Raw(bits) and the other tagged literals, which fit any tagged parameter
    /// </summary>
    public const string TaggedLiteralTypeName = "TaggedLiteral";
    /// <summary>
    /// The type of a {name = value, ...} argument, the fields of a packed parameter
    /// </summary>
    public const string FieldGroupTypeName = "FieldGroup";
    /// <summary>
    /// The type of a reference (a name, a string, a number, none or any) where a parameter or field refers to an object, a collision
    /// surface or a particle system, which only goes there
    /// </summary>
    public const string ReferenceTypeName = "Reference";

    // What a control packet's settings and data take: the compiler sets the packet's properties of these names and its data of the
    // ControlPacketData of these names
    internal static readonly HashSet<string> PacketSettingNames = new()
    {
        nameof(TwinBehaviourControlPacket.Space), nameof(TwinBehaviourControlPacket.Motion), nameof(TwinBehaviourControlPacket.AccelerationFunction),
        nameof(TwinBehaviourControlPacket.Axes), nameof(TwinBehaviourControlPacket.ContinuousRotate), nameof(TwinBehaviourControlPacket.Translates),
        nameof(TwinBehaviourControlPacket.Rotates), nameof(TwinBehaviourControlPacket.TranslationContinues), nameof(TwinBehaviourControlPacket.TracksDestination),
        nameof(TwinBehaviourControlPacket.InterpolatesAngles), nameof(TwinBehaviourControlPacket.YawFaces), nameof(TwinBehaviourControlPacket.PitchFaces),
        nameof(TwinBehaviourControlPacket.OrientsPredicts), nameof(TwinBehaviourControlPacket.KeyIsLocal), nameof(TwinBehaviourControlPacket.UsesInterpolator),
        nameof(TwinBehaviourControlPacket.UsesPhysics), nameof(TwinBehaviourControlPacket.UsesRotator),
        nameof(TwinBehaviourControlPacket.ContinuouslyRotatesInWorldSpace), nameof(TwinBehaviourControlPacket.Stalls)
    };
    internal static readonly HashSet<string> PacketDataNames = new(Enum.GetNames<TwinBehaviourControlPacket.ControlPacketData>());

    /// <summary>
    /// Whether a value of one type can be given for a parameter of another: ints for floats, numbers and tagged literals for tagged
    /// parameters, the fields of a packed one; a reference only for what refers to something (a reference's own type)
    /// </summary>
    public static bool IsAssignable(string parameterType, string valueType)
    {
        if (parameterType == valueType)
        {
            return true;
        }

        switch (parameterType)
        {
            case nameof(AgentLabToken.TokenType.FloatType):
                return valueType == nameof(AgentLabToken.TokenType.IntegerType);
            case nameof(AgentLabToken.TokenType.PackedType):
                return valueType == FieldGroupTypeName;
            case nameof(AgentLabToken.TokenType.TaggedFloatType):
            case nameof(AgentLabToken.TokenType.TaggedIntType):
            case nameof(AgentLabToken.TokenType.TaggedAngleType):
                return valueType is nameof(AgentLabToken.TokenType.IntegerType) or nameof(AgentLabToken.TokenType.FloatType) or TaggedLiteralTypeName;
            default:
                return false;
        }
    }

    private void InitBuiltInPrimitives()
    {
        static AgentLabBuiltInSymbol CreateBuiltInSymbol(AgentLabToken.TokenType token)
        {
            return new AgentLabBuiltInSymbol(token.ToString());
        }
        
        Define(CreateBuiltInSymbol(AgentLabToken.TokenType.ArrayType));
        Define(CreateBuiltInSymbol(AgentLabToken.TokenType.IntegerType));
        Define(CreateBuiltInSymbol(AgentLabToken.TokenType.FloatType));
        Define(CreateBuiltInSymbol(AgentLabToken.TokenType.BooleanType));
        Define(CreateBuiltInSymbol(AgentLabToken.TokenType.TaggedFloatType));
        Define(CreateBuiltInSymbol(AgentLabToken.TokenType.TaggedIntType));
        Define(CreateBuiltInSymbol(AgentLabToken.TokenType.TaggedAngleType));
        Define(new AgentLabBuiltInSymbol(TaggedLiteralTypeName));
        Define(CreateBuiltInSymbol(AgentLabToken.TokenType.SignedIntegerType));
        Define(CreateBuiltInSymbol(AgentLabToken.TokenType.PackedType));
        Define(new AgentLabBuiltInSymbol(FieldGroupTypeName));
        Define(new AgentLabBuiltInSymbol(ReferenceTypeName));
        Define(CreateBuiltInSymbol(AgentLabToken.TokenType.EnumType));
        Define(CreateBuiltInSymbol(AgentLabToken.TokenType.StringType));
        Define(CreateBuiltInSymbol(AgentLabToken.TokenType.ControlPacket));
        Define(CreateBuiltInSymbol(AgentLabToken.TokenType.State));
        Define(CreateBuiltInSymbol(AgentLabToken.TokenType.Action));
        Define(CreateBuiltInSymbol(AgentLabToken.TokenType.Condition));
        Define(CreateBuiltInSymbol(AgentLabToken.TokenType.Behaviour));
        Define(CreateBuiltInSymbol(AgentLabToken.TokenType.BehaviourLibrary));
        Define(CreateBuiltInSymbol(AgentLabToken.TokenType.Undefined));
    }

    public void InitBuiltInTypes()
    {
        // Object behaviour slots
        Define(CreateBuiltInEnumSymbol("ObjectBehaviourSlot", Enum.GetNames<ITwinBehaviourState.ObjectBehaviourSlots>()));
        
        // InstanceType consts
        Define(CreateBuiltInEnumSymbol("InstanceType", Enum.GetNames<ITwinBehaviourCommandsSequence.InstanceType>()));
        
        // Starter consts
        Define(CreateBuiltInConstSymbol("RefListIndex", AgentLabToken.TokenType.IntegerType));
        Define(CreateBuiltInEnumSymbol("AssignType", Enum.GetNames<TwinBehaviourAssigner.AssignTypeID>()));
        Define(CreateBuiltInEnumSymbol("AssignLocality", Enum.GetNames<TwinBehaviourAssigner.AssignLocalityID>()));
        Define(CreateBuiltInEnumSymbol("AssignStatus", Enum.GetNames<TwinBehaviourAssigner.AssignStatusID>()));
        Define(CreateBuiltInEnumSymbol("AssignPreference", Enum.GetNames<TwinBehaviourAssigner.AssignPreferenceID>()));
        
        // ControlPacket data consts, named like the data the compiler writes and the decompiler names (TumbleData, SpinData and
        // TwistData were Tumble, Spin and Twist here, which the compiler had no data of)
        foreach (var data in Enum.GetValues<TwinBehaviourControlPacket.ControlPacketData>())
        {
            Define(CreateBuiltInConstSymbol(data.ToString(), TwinBehaviourControlPacket.IsIntegerPacket(data) ? AgentLabToken.TokenType.IntegerType : AgentLabToken.TokenType.FloatType));
        }
        
        // ControlPacket setting consts
        Define(CreateBuiltInEnumSymbol("Space", Enum.GetNames<TwinBehaviourControlPacket.SpaceType>()));
        Define(CreateBuiltInEnumSymbol("Motion", Enum.GetNames<TwinBehaviourControlPacket.MotionType>()));
        Define(CreateBuiltInEnumSymbol("AccelerationFunction", Enum.GetNames<TwinBehaviourControlPacket.AccelFunction>()));
        Define(CreateBuiltInEnumSymbol("Axes", Enum.GetNames<TwinBehaviourControlPacket.NaturalAxes>()));
        Define(CreateBuiltInEnumSymbol("ContinuousRotate", Enum.GetNames<TwinBehaviourControlPacket.ContinuousRotateType>()));
        Define(CreateBuiltInConstSymbol("Translates", AgentLabToken.TokenType.BooleanType));
        Define(CreateBuiltInConstSymbol("Rotates", AgentLabToken.TokenType.BooleanType));
        Define(CreateBuiltInConstSymbol("TranslationContinues", AgentLabToken.TokenType.BooleanType));
        Define(CreateBuiltInConstSymbol("TracksDestination", AgentLabToken.TokenType.BooleanType));
        Define(CreateBuiltInConstSymbol("InterpolatesAngles", AgentLabToken.TokenType.BooleanType));
        Define(CreateBuiltInConstSymbol("YawFaces", AgentLabToken.TokenType.BooleanType));
        Define(CreateBuiltInConstSymbol("PitchFaces", AgentLabToken.TokenType.BooleanType));
        Define(CreateBuiltInConstSymbol("OrientsPredicts", AgentLabToken.TokenType.BooleanType));
        Define(CreateBuiltInConstSymbol("KeyIsLocal", AgentLabToken.TokenType.BooleanType));
        Define(CreateBuiltInConstSymbol("UsesInterpolator", AgentLabToken.TokenType.BooleanType));
        Define(CreateBuiltInConstSymbol("UsesPhysics", AgentLabToken.TokenType.BooleanType));
        Define(CreateBuiltInConstSymbol("UsesRotator", AgentLabToken.TokenType.BooleanType));
        Define(CreateBuiltInConstSymbol("ContinuouslyRotatesInWorldSpace", AgentLabToken.TokenType.BooleanType));
        Define(CreateBuiltInConstSymbol("Stalls", AgentLabToken.TokenType.BooleanType));
        
        // BuiltIn arrays
        Define(CreateBuiltInArraySymbol("InstanceFloat", 126, AgentLabToken.TokenType.FloatType));
        return;

        AgentLabEnumSymbol CreateBuiltInEnumSymbol(string name, params string[] enumNames)
        {
            var enumSymbol = new AgentLabEnumSymbol(name, Lookup(nameof(AgentLabToken.TokenType.EnumType)), enumNames);
            Children.Add(enumSymbol.Enums);
            return enumSymbol;
        }

        AgentLabArraySymbol CreateBuiltInArraySymbol(string name, int size, AgentLabToken.TokenType storageType)
        {
            return new AgentLabArraySymbol(name, size, Lookup(storageType.ToString()), Lookup(nameof(AgentLabToken.TokenType.ArrayType)));
        }

        AgentLabConstSymbol CreateBuiltInConstSymbol(string name, AgentLabToken.TokenType token)
        {
            return new AgentLabConstSymbol(name, Lookup(token.ToString()), constIdGenerator());
        }
    }

    public override String ToString()
    {
        var resultString = new StringBuilder();
        resultString.Append("Symbols:\n");
        var noConditionsOrActions = _symbols.Values.Where(s => s is not AgentLabActionSymbol and not AgentLabConditionSymbol).ToList();
        foreach (var symbol in noConditionsOrActions)
        {
            resultString.AppendLine($"\t{symbol}");
        }
        return resultString.ToString();
    }
}