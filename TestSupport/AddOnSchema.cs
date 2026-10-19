using System.Text.Json.Nodes;

namespace TT_Lab.Tests.Support;

/// <summary>
/// The Blender add-on's schema.json, what it knows of TT Lab model files' nodes and the game's enums
/// </summary>
public static class AddOnSchema
{
    public static JsonObject Schema { get; } = Load();

    /// <summary>
    /// Keys the add-on knows for a type of the given kinds of elements, null when it doesn't know the type
    /// </summary>
    public static HashSet<string>? KnownKeys(string type, params string[] kinds)
    {
        var types = Schema["types"]!.AsObject();
        foreach (var kind in kinds)
        {
            if (types[kind]![type] is JsonArray keys)
            {
                return keys.Select(key => key!.GetValue<string>()).ToHashSet();
            }
        }

        return null;
    }

    private static JsonObject Load()
    {
        for (var directory = new DirectoryInfo(AppContext.BaseDirectory); directory != null; directory = directory.Parent)
        {
            var path = Path.Combine(directory.FullName, "TT Lab", "BlenderTools", "twin_tech_tools", "schema.json");
            if (File.Exists(path))
            {
                return JsonNode.Parse(File.ReadAllText(path))!.AsObject();
            }
        }

        throw new FileNotFoundException("The Blender add-on's schema.json wasn't found above the tests");
    }
}
