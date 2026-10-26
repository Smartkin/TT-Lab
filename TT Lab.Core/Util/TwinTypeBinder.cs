using System;
using Newtonsoft.Json;
using Newtonsoft.Json.Serialization;
using Twinsanity.TwinsanityInterchange.Common.CameraSubtypes;

namespace TT_Lab.Util;

/// <summary>
/// The types asset data's JSON may name with <c>$type</c>: TwinTech's camera subtypes, which a camera keeps (<c>CameraData</c>, the only
/// data whose values are written with their types). Asset data comes from anyone's files (mods, their overrides), and Newtonsoft's own
/// binder loads whatever assembly and type the text names
/// </summary>
internal sealed class TwinTypeBinder : ISerializationBinder
{
    public static readonly TwinTypeBinder Instance = new();

    private static readonly DefaultSerializationBinder Names = new();

    private TwinTypeBinder()
    {
    }

    /// <summary>
    /// Settings asset data is read with: the binder, and lists replaced rather than added to
    /// </summary>
    public static JsonSerializerSettings ReadSettings(JsonSerializerSettings? settings = null)
    {
        settings ??= new JsonSerializerSettings();
        settings.ObjectCreationHandling = ObjectCreationHandling.Replace;
        settings.SerializationBinder = Instance;
        return settings;
    }

    // The type's name whatever its assembly (files name TwinTech's types with its assembly's name, which may change), among TwinTech's
    public Type BindToType(string? assemblyName, string typeName)
    {
        var type = typeof(CameraSubBase).Assembly.GetType(typeName, false);
        if (type == null || type.IsAbstract || !typeof(CameraSubBase).IsAssignableFrom(type))
        {
            throw new JsonSerializationException($"Asset data can't have values of the type {typeName}{(assemblyName == null ? "" : $" of {assemblyName}")}, only TwinTech's camera subtypes");
        }

        return type;
    }

    public void BindToName(Type serializedType, out string? assemblyName, out string? typeName) => Names.BindToName(serializedType, out assemblyName, out typeName);
}
