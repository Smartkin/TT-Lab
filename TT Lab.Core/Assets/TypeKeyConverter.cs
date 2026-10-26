using System;
using Newtonsoft.Json;

namespace TT_Lab.Assets;

/// <summary>
/// Writes a type as its key and reads it back through <see cref="TypeKeys"/>, so only types of the registered assemblies
/// </summary>
internal sealed class TypeKeyConverter : JsonConverter<Type>
{
    public override void WriteJson(JsonWriter writer, Type? value, JsonSerializer serializer)
    {
        if (value == null)
        {
            writer.WriteNull();
            return;
        }

        writer.WriteValue(TypeKeys.KeyOf(value));
    }

    public override Type? ReadJson(JsonReader reader, Type objectType, Type? existingValue, bool hasExistingValue, JsonSerializer serializer)
    {
        return reader.TokenType switch
        {
            JsonToken.Null => null,
            JsonToken.String when reader.Value is string key => TypeKeys.Resolve(key) ?? throw new JsonSerializationException($"unknown type {key}"),
            _ => throw new JsonSerializationException($"A type is written as its name, not as {reader.TokenType}")
        };
    }
}
