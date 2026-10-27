using System.Globalization;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Text;

namespace TT_Lab.Tests.Architecture;

// A line of the surface and what it's of: a type's declaration (no member), its derivation line or one of its members'
internal sealed record SurfaceEntry(Type Type, MemberInfo? Member, string Line, bool IsDerivation = false)
{
    public bool IsDeclaration => Member == null && !IsDerivation;
}

// An assembly's public surface, what a plugin compiled against it can use: every type a plugin sees (public, nested public or protected in a
// type it can derive from) and its members a plugin sees (public, protected in a type it can derive from), a line each in C#'s words with
// every type named in full. A type's line, then its members' sorted by name, the types sorted by their full names. What a compiled plugin
// binds to is all there: names, parameter and return types (ref, out and in kept), modifiers, constraints, constants' and enum members'
// values and optional parameters' defaults; parameter names and nullable annotations aren't (renaming one breaks no compiled plugin). After a
// type's line its derivation line when plugins can derive from it or implement it (DerivationLine): the type losing that (an abstract member
// only TT Lab sees, sealed, no constructor plugins can call) breaks what derives from it like a removed member, which its line's removal says
internal static class PublicSurface
{
    private const BindingFlags Declared = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly;
    private const BindingFlags Instance = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance;

    private static readonly Dictionary<Type, string> Keywords = new()
    {
        [typeof(void)] = "void",
        [typeof(object)] = "object",
        [typeof(string)] = "string",
        [typeof(bool)] = "bool",
        [typeof(char)] = "char",
        [typeof(byte)] = "byte",
        [typeof(sbyte)] = "sbyte",
        [typeof(short)] = "short",
        [typeof(ushort)] = "ushort",
        [typeof(int)] = "int",
        [typeof(uint)] = "uint",
        [typeof(long)] = "long",
        [typeof(ulong)] = "ulong",
        [typeof(float)] = "float",
        [typeof(double)] = "double",
        [typeof(decimal)] = "decimal",
        [typeof(nint)] = "nint",
        [typeof(nuint)] = "nuint",
    };

    public static List<string> Of(Assembly assembly) => Entries(assembly).Select(entry => entry.Line).ToList();

    // The snapshot's lines with what each is of
    public static List<SurfaceEntry> Entries(Assembly assembly) =>
        SeenTypes(assembly).OrderBy(type => NameOf(type), StringComparer.Ordinal).SelectMany(EntriesOf).ToList();

    // A type's line, its derivation line, then its members'
    public static List<SurfaceEntry> EntriesOf(Type type)
    {
        var entries = new List<SurfaceEntry> { new(type, null, Declaration(type)) };
        if (IsDelegate(type))
        {
            return entries;
        }

        if (PluginsDeriveFrom(type))
        {
            entries.Add(new SurfaceEntry(type, null, DerivationLine(type), IsDerivation: true));
        }

        entries.AddRange(type.GetMembers(Declared)
            .Select(member => Describe(type, member) is { } described ? (described.Name, described.Line, Member: member) : default)
            .Where(member => member.Line != null)
            .OrderBy(member => member.Name, StringComparer.Ordinal)
            .ThenBy(member => member.Line, StringComparer.Ordinal)
            .Select(member => new SurfaceEntry(type, member.Member, member.Line)));
        return entries;
    }

    // The line saying plugins can derive from the type or implement it, made whether they can now or not (the bump check looks for the release's)
    public static string DerivationLine(Type type)
    {
        var own = OwnGenericParameters(type);
        var parameters = own.Length == 0 ? string.Empty : $"<{string.Join(", ", own.Select(parameter => parameter.Name))}>";
        return $"plugins can {(type.IsInterface ? "implement" : "derive from")} {NameOf(type)}{parameters}";
    }

    // Whether a plugin's type deriving from the type (or implementing it) has to implement the member, an abstract one (an interface's without
    // a body, a static one too) its declaring type has: the declaring type itself, an interface inheriting it (a body another interface gives
    // it isn't looked for), a class inheriting it without overriding it. A class implementing an interface implements its members itself:
    // one it leaves to what derives from it is an abstract member of its own
    public static bool LeavesToPlugins(Type type, Type declaring, MemberInfo member)
    {
        var abstracts = MethodsOf(member).Where(method => method.IsAbstract).Select(method => method.GetBaseDefinition()).ToList();
        if (abstracts.Count == 0)
        {
            return false;
        }

        if (Definition(type) == Definition(declaring))
        {
            return true;
        }

        if (declaring.IsInterface)
        {
            return type.IsInterface && type.GetInterfaces().Any(face => Definition(face) == Definition(declaring));
        }

        if (type.IsInterface || !BaseTypes(type).Any(baseType => Definition(baseType) == Definition(declaring)))
        {
            return false;
        }

        return type.GetMethods(Instance).Any(method => method.IsAbstract && abstracts.Any(other => method.GetBaseDefinition().HasSameMetadataDefinitionAs(other)));
    }

    private static IEnumerable<MethodInfo> MethodsOf(MemberInfo member) => member switch
    {
        MethodInfo method => [method],
        PropertyInfo property => new[] { property.GetMethod, property.SetMethod }.OfType<MethodInfo>(),
        EventInfo @event => new[] { @event.AddMethod, @event.RemoveMethod }.OfType<MethodInfo>(),
        _ => [],
    };

    private static Type Definition(Type type) => type.IsGenericType ? type.GetGenericTypeDefinition() : type;

    private static IEnumerable<Type> BaseTypes(Type type)
    {
        for (var baseType = type.BaseType; baseType != null; baseType = baseType.BaseType)
        {
            yield return baseType;
        }
    }

    // A class a plugin can derive from (not sealed or static, a constructor it can call, no abstract member it can't override, its own or
    // inherited), an interface it can implement (no abstract member of its own or of one it inherits that it can't see)
    private static bool PluginsDeriveFrom(Type type)
    {
        if (type.IsInterface)
        {
            return type.GetInterfaces().Prepend(type).SelectMany(face => face.GetMethods(Declared)).Where(method => method.IsAbstract).All(method => method.IsPublic);
        }

        if (type.IsSealed || type.IsValueType || IsDelegate(type))
        {
            return false;
        }

        return type.GetConstructors(Instance).Any(constructor => constructor.IsPublic || constructor.IsFamily || constructor.IsFamilyOrAssembly) &&
               type.GetMethods(Instance).Where(method => method.IsAbstract).All(method => method.IsPublic || method.IsFamily || method.IsFamilyOrAssembly);
    }

    // Every type a plugin sees but Avalonia's XAML loader, which its compiler makes public in every assembly of views (names C# can't write)
    public static IEnumerable<Type> SeenTypes(Assembly assembly) => TypesOf(assembly).Where(type => IsSeen(type) && type.Namespace != "CompiledAvaloniaXaml");

    // The types a plugin meets through a type it sees: its base type, its generic parameters' constraints and the types of its members it
    // sees (parameters, returns, properties, fields, events), arrays, references and generic arguments taken apart
    public static IEnumerable<Type> TypesMetThrough(Type type)
    {
        var met = new List<Type>();
        if (type.BaseType != null)
        {
            met.Add(type.BaseType);
        }

        met.AddRange(OwnGenericParameters(type).SelectMany(parameter => parameter.GetGenericParameterConstraints()));
        if (IsDelegate(type))
        {
            var invoke = type.GetMethod("Invoke")!;
            met.Add(invoke.ReturnType);
            met.AddRange(invoke.GetParameters().Select(parameter => parameter.ParameterType));
            return met.SelectMany(Unwrapped);
        }

        foreach (var member in type.GetMembers(Declared))
        {
            switch (member)
            {
                case MethodBase method when IsSeenAccess(method, type):
                    if (method is MethodInfo info)
                    {
                        met.Add(info.ReturnType);
                        if (info.IsGenericMethodDefinition)
                        {
                            met.AddRange(info.GetGenericArguments().SelectMany(argument => argument.GetGenericParameterConstraints()));
                        }
                    }

                    met.AddRange(method.GetParameters().Select(parameter => parameter.ParameterType));
                    break;
                case PropertyInfo property when IsSeenAccess(property.GetMethod, type) || IsSeenAccess(property.SetMethod, type):
                    met.Add(property.PropertyType);
                    met.AddRange(property.GetIndexParameters().Select(parameter => parameter.ParameterType));
                    break;
                case EventInfo @event when IsSeenAccess(@event.AddMethod, type):
                    met.Add(@event.EventHandlerType!);
                    break;
                case FieldInfo field when IsSeenAccess(field, type):
                    met.Add(field.FieldType);
                    break;
            }
        }

        return met.SelectMany(Unwrapped);
    }

    private static IEnumerable<Type> Unwrapped(Type type)
    {
        if (type.HasElementType)
        {
            return Unwrapped(type.GetElementType()!);
        }

        if (type.IsGenericParameter)
        {
            return [];
        }

        if (type.IsGenericType && !type.IsGenericTypeDefinition)
        {
            return type.GetGenericArguments().SelectMany(Unwrapped).Prepend(type.GetGenericTypeDefinition());
        }

        return [type];
    }

    private static IEnumerable<Type> TypesOf(Assembly assembly)
    {
        try
        {
            return assembly.GetTypes();
        }
        catch (ReflectionTypeLoadException exception)
        {
            return exception.Types.OfType<Type>();
        }
    }

    // Public, or nested in a type a plugin sees as public or as protected in a type it can derive from
    public static bool IsSeen(Type type)
    {
        if (!type.IsNested)
        {
            return type.IsPublic;
        }

        var outer = type.DeclaringType!;
        return IsSeen(outer) && (type.IsNestedPublic || ((type.IsNestedFamily || type.IsNestedFamORAssem) && IsDerivable(outer)));
    }

    private static bool IsDerivable(Type type) => !type.IsSealed && !type.IsInterface && !IsDelegate(type);

    private static bool IsDelegate(Type type) => type.IsSubclassOf(typeof(Delegate));

    private static bool IsSeenAccess(MethodBase? method, Type owner) =>
        method != null && (method.IsPublic || ((method.IsFamily || method.IsFamilyOrAssembly) && IsDerivable(owner)));

    private static bool IsSeenAccess(FieldInfo field, Type owner) =>
        field.IsPublic || ((field.IsFamily || field.IsFamilyOrAssembly) && IsDerivable(owner));

    private static string Access(MethodBase method) => method.IsPublic ? "public" : "protected";

    private static (string Name, string Line)? Describe(Type owner, MemberInfo member)
    {
        switch (member)
        {
            case ConstructorInfo constructor when IsSeenAccess(constructor, owner) && !constructor.IsStatic:
                return (".ctor", $"{Access(constructor)} {NameOf(owner)}.ctor({Parameters(constructor)})");
            case MethodInfo method when IsSeenAccess(method, owner) && !IsAccessor(method):
                return (method.Name, $"{Access(method)}{MethodModifiers(method)} {TypeName(method.ReturnType, method.ReturnParameter)} {NameOf(owner)}.{method.Name}" +
                                     $"{GenericParameters(method)}({Parameters(method)}){Constraints(method.IsGenericMethodDefinition ? method.GetGenericArguments() : [])}");
            case PropertyInfo property when Accessors(property, owner) is { Count: > 0 } accessors:
                var shown = accessors[0].Method;
                var indexer = property.GetIndexParameters();
                var name = indexer.Length > 0 ? $"this[{Parameters(indexer)}]" : property.Name;
                return (property.Name, $"{Access(shown)}{MethodModifiers(shown)} {TypeName(property.PropertyType, property.GetMethod?.ReturnParameter)} {NameOf(owner)}.{name} " +
                                       $"{{ {string.Join(" ", accessors.Select(accessor => Accessor(accessor, Access(shown))))} }}");
            case EventInfo @event when IsSeenAccess(@event.AddMethod, owner):
                return (@event.Name, $"{Access(@event.AddMethod!)}{MethodModifiers(@event.AddMethod!)} event {TypeName(@event.EventHandlerType!)} {NameOf(owner)}.{@event.Name}");
            case FieldInfo field when IsSeenAccess(field, owner) && !field.IsSpecialName:
                return (field.Name, FieldLine(owner, field));
            default:
                return null;
        }
    }

    private static bool IsAccessor(MethodInfo method) => method.IsSpecialName && (method.Name.StartsWith("get_") || method.Name.StartsWith("set_") ||
                                                                                   method.Name.StartsWith("add_") || method.Name.StartsWith("remove_"));

    private static List<(string Kind, MethodInfo Method)> Accessors(PropertyInfo property, Type owner)
    {
        var accessors = new List<(string Kind, MethodInfo Method)>();
        if (IsSeenAccess(property.GetMethod, owner))
        {
            accessors.Add(("get", property.GetMethod!));
        }

        if (IsSeenAccess(property.SetMethod, owner))
        {
            var init = property.SetMethod!.ReturnParameter.GetRequiredCustomModifiers().Contains(typeof(IsExternalInit));
            accessors.Add((init ? "init" : "set", property.SetMethod!));
        }

        return accessors;
    }

    private static string Accessor((string Kind, MethodInfo Method) accessor, string propertyAccess)
    {
        var access = Access(accessor.Method);
        return access == propertyAccess ? $"{accessor.Kind};" : $"{access} {accessor.Kind};";
    }

    private static string FieldLine(Type owner, FieldInfo field)
    {
        var access = field.IsPublic ? "public" : "protected";
        if (owner.IsEnum)
        {
            return $"{access} {NameOf(owner)}.{field.Name} = {Constant(field.GetRawConstantValue())}";
        }

        if (field.IsLiteral)
        {
            return $"{access} const {TypeName(field.FieldType)} {NameOf(owner)}.{field.Name} = {Constant(field.GetRawConstantValue())}";
        }

        var modifiers = (field.IsStatic ? " static" : string.Empty) + (field.IsInitOnly ? " readonly" : string.Empty);
        return $"{access}{modifiers} {TypeName(field.FieldType)} {NameOf(owner)}.{field.Name}";
    }

    private static string MethodModifiers(MethodBase method)
    {
        if (method.IsStatic)
        {
            return method.IsAbstract ? " static abstract" : method.IsVirtual ? " static virtual" : " static";
        }

        if (method.DeclaringType!.IsInterface)
        {
            return method.IsAbstract ? string.Empty : " virtual";
        }

        if (method is MethodInfo info && info.GetBaseDefinition().DeclaringType != info.DeclaringType)
        {
            return method.IsFinal ? " sealed override" : " override";
        }

        if (method.IsAbstract)
        {
            return " abstract";
        }

        return method.IsVirtual && !method.IsFinal ? " virtual" : string.Empty;
    }

    // A type's declaration naming only the interfaces it brings itself, the way it's written in C#: not those its base class or another of
    // its interfaces brings, nor a record's IEquatable of itself, which the compiler gives it (Plugins/API.md)
    public static string OwnDeclaration(Type type) => Declaration(type, everyInterface: false);

    private static string Declaration(Type type, bool everyInterface = true)
    {
        var access = type.IsPublic || type.IsNestedPublic ? "public" : "protected";
        if (IsDelegate(type))
        {
            var invoke = type.GetMethod("Invoke")!;
            return $"{access} delegate {TypeName(invoke.ReturnType, invoke.ReturnParameter)} {NameOf(type)}{GenericParameters(type)}({Parameters(invoke)})" +
                   Constraints(OwnGenericParameters(type));
        }

        string kind;
        if (type.IsEnum)
        {
            kind = $"enum {NameOf(type)} : {TypeName(Enum.GetUnderlyingType(type))}";
        }
        else if (type.IsInterface)
        {
            kind = $"interface {NameOf(type)}{GenericParameters(type)}";
        }
        else if (type.IsValueType)
        {
            var readOnly = type.IsDefined(typeof(IsReadOnlyAttribute), false) ? "readonly " : string.Empty;
            var byRefLike = type.IsByRefLike ? "ref " : string.Empty;
            kind = $"{readOnly}{byRefLike}{(IsRecord(type) ? "record struct" : "struct")} {NameOf(type)}{GenericParameters(type)}";
        }
        else
        {
            var modifiers = type is { IsAbstract: true, IsSealed: true } ? "static " : type.IsAbstract ? "abstract " : type.IsSealed ? "sealed " : string.Empty;
            kind = $"{modifiers}{(IsRecord(type) ? "record" : "class")} {NameOf(type)}{GenericParameters(type)}";
        }

        var bases = new List<string>();
        if (type.BaseType is { } baseType && baseType != typeof(object) && baseType != typeof(ValueType) && baseType != typeof(Enum))
        {
            bases.Add(TypeName(baseType));
        }

        if (!type.IsEnum)
        {
            var faces = type.GetInterfaces().Where(face => face.IsPublic || face.IsNestedPublic || IsSeen(face)).ToList();
            if (!everyInterface)
            {
                var brought = (type.BaseType?.GetInterfaces() ?? []).Concat(faces.SelectMany(face => face.GetInterfaces())).ToHashSet();
                faces = faces.Where(face => !brought.Contains(face) && !(IsRecord(type) && IsEquatableOf(face, type))).ToList();
            }

            bases.AddRange(faces.Select(face => TypeName(face)).OrderBy(name => name, StringComparer.Ordinal));
        }

        return $"{access} {kind}{(bases.Count > 0 ? " : " + string.Join(", ", bases) : string.Empty)}{Constraints(OwnGenericParameters(type))}";
    }

    private static bool IsEquatableOf(Type face, Type type) =>
        face.IsGenericType && face.GetGenericTypeDefinition() == typeof(IEquatable<>) && face.GetGenericArguments()[0] is var argument &&
        (argument == type || (argument.IsGenericType && argument.GetGenericTypeDefinition() == type));

    // The compiler gives a record the method a 'with' clones it with
    private static bool IsRecord(Type type) => type.GetMethod("<Clone>$", BindingFlags.Public | BindingFlags.Instance) != null ||
                                               (type.IsValueType && type.GetMethod("PrintMembers", BindingFlags.NonPublic | BindingFlags.Instance) != null);

    // A nested generic type's parameters are its own after its outer types'
    private static Type[] OwnGenericParameters(Type type)
    {
        if (!type.IsGenericTypeDefinition)
        {
            return [];
        }

        var outer = type.DeclaringType?.GetGenericArguments().Length ?? 0;
        return type.GetGenericArguments()[outer..];
    }

    private static string GenericParameters(Type type)
    {
        var own = OwnGenericParameters(type);
        return own.Length == 0 ? string.Empty : $"<{string.Join(", ", own.Select(Variance))}>";
    }

    private static string Variance(Type parameter)
    {
        var variance = parameter.GenericParameterAttributes & GenericParameterAttributes.VarianceMask;
        return (variance == GenericParameterAttributes.Covariant ? "out " : variance == GenericParameterAttributes.Contravariant ? "in " : string.Empty) + parameter.Name;
    }

    private static string GenericParameters(MethodInfo method) =>
        method.IsGenericMethodDefinition ? $"<{string.Join(", ", method.GetGenericArguments().Select(argument => argument.Name))}>" : string.Empty;

    private static string Constraints(Type[] parameters)
    {
        var clauses = new StringBuilder();
        foreach (var parameter in parameters)
        {
            var constraints = new List<string>();
            var attributes = parameter.GenericParameterAttributes;
            if ((attributes & GenericParameterAttributes.NotNullableValueTypeConstraint) != 0)
            {
                constraints.Add("struct");
            }
            else if ((attributes & GenericParameterAttributes.ReferenceTypeConstraint) != 0)
            {
                constraints.Add("class");
            }

            constraints.AddRange(parameter.GetGenericParameterConstraints().Where(constraint => constraint != typeof(ValueType))
                .Select(constraint => TypeName(constraint)).OrderBy(name => name, StringComparer.Ordinal));
            if ((attributes & GenericParameterAttributes.DefaultConstructorConstraint) != 0 && (attributes & GenericParameterAttributes.NotNullableValueTypeConstraint) == 0)
            {
                constraints.Add("new()");
            }

            if (constraints.Count > 0)
            {
                clauses.Append($" where {parameter.Name} : {string.Join(", ", constraints)}");
            }
        }

        return clauses.ToString();
    }

    private static string Parameters(MethodBase method) => Parameters(method.GetParameters());

    private static string Parameters(ParameterInfo[] parameters) => string.Join(", ", parameters.Select(Parameter));

    private static string Parameter(ParameterInfo parameter)
    {
        var type = parameter.ParameterType;
        var prefix = string.Empty;
        if (type.IsByRef)
        {
            prefix = parameter.IsOut ? "out " : parameter.IsIn || parameter.GetRequiredCustomModifiers().Contains(typeof(InAttribute)) ? "in " : "ref ";
            type = type.GetElementType()!;
        }

        var defaultValue = parameter.HasDefaultValue ? $" = {Constant(parameter.RawDefaultValue)}" : string.Empty;
        return $"{prefix}{TypeName(type)}{defaultValue}";
    }

    private static string Constant(object? value) => value switch
    {
        null => "null",
        string text => $"\"{text}\"",
        char character => $"'{character}'",
        bool boolean => boolean ? "true" : "false",
        float single => single.ToString("R", CultureInfo.InvariantCulture),
        double number => number.ToString("R", CultureInfo.InvariantCulture),
        IFormattable formattable => formattable.ToString(null, CultureInfo.InvariantCulture),
        _ => value.ToString() ?? "null",
    };

    // A type's full name with nested types after a '.', without its generic parameters' count
    public static string NameOf(Type type)
    {
        var name = type.IsGenericType ? type.Name[..(type.Name.IndexOf('`') is var tick and >= 0 ? tick : type.Name.Length)] : type.Name;
        if (type.IsNested)
        {
            return $"{NameOf(type.DeclaringType!)}.{name}";
        }

        return string.IsNullOrEmpty(type.Namespace) ? name : $"{type.Namespace}.{name}";
    }

    public static string TypeName(Type type, ParameterInfo? returnParameter = null)
    {
        if (type.IsByRef)
        {
            var readOnly = returnParameter?.GetRequiredCustomModifiers().Contains(typeof(InAttribute)) == true ? "ref readonly " : "ref ";
            return readOnly + TypeName(type.GetElementType()!);
        }

        if (type.IsGenericParameter)
        {
            return type.Name;
        }

        if (type.IsArray)
        {
            return $"{TypeName(type.GetElementType()!)}[{new string(',', type.GetArrayRank() - 1)}]";
        }

        if (type.IsPointer)
        {
            return $"{TypeName(type.GetElementType()!)}*";
        }

        if (Keywords.TryGetValue(type, out var keyword))
        {
            return keyword;
        }

        if (Nullable.GetUnderlyingType(type) is { } underlying)
        {
            return $"{TypeName(underlying)}?";
        }

        if (!type.IsGenericType)
        {
            return NameOf(type);
        }

        // Each of the type and its outer types with its own arguments
        var arguments = type.GetGenericArguments();
        var parts = new List<string>();
        var used = 0;
        foreach (var level in Nesting(type))
        {
            var count = (level.IsGenericType ? level.GetGenericArguments().Length : 0) - used;
            var name = level.IsGenericType ? level.Name[..(level.Name.IndexOf('`') is var tick and >= 0 ? tick : level.Name.Length)] : level.Name;
            parts.Add(count > 0 ? $"{name}<{string.Join(", ", arguments[used..(used + count)].Select(argument => TypeName(argument)))}>" : name);
            used += Math.Max(count, 0);
        }

        var outermost = Nesting(type).First();
        var prefix = string.IsNullOrEmpty(outermost.Namespace) ? string.Empty : outermost.Namespace + ".";
        return prefix + string.Join(".", parts);
    }

    private static List<Type> Nesting(Type type)
    {
        var chain = new List<Type>();
        for (var level = type.IsGenericType ? type.GetGenericTypeDefinition() : type; level != null; level = level.DeclaringType)
        {
            chain.Insert(0, level);
        }

        return chain;
    }
}
