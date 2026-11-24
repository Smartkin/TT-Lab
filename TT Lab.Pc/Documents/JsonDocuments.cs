using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using TT_Lab.AssetData;
using TT_Lab.AssetData.Graphics;
using TT_Lab.Assets;

namespace TT_Lab.Pc.Documents;

// Assets' data as the port's JSON: the way TT Lab keeps it, with its links in the package's paths
internal static class JsonDocuments
{
    private const string LinkKey = "_uri";
    private const string TypeKey = "$type";

    // The data with its links still TT Lab's ({"_uri": ...}), what its layers put in read through the asset
    public static JObject DataOf(IAsset asset)
    {
        var data = JObject.FromObject(asset.GetData<AbstractAssetData>());
        // What's stored needn't be the shaders' any more, a build writes it of them
        if (asset.GetData<AbstractAssetData>() is MaterialData material)
        {
            data[nameof(MaterialData.ActivatedShaders)] = JToken.FromObject(material.DeriveActivatedShaders());
        }

        LeaveOutEditorValues(data);
        return data;
    }

    // What TT Lab's editors have of a value, in every element and vector of the data: the name a document shows, and a vector's flag only vertex
    // colors set. A value that can be of several classes (a camera's) tells which by the class's own name
    public static void LeaveOutEditorValues(JToken token)
    {
        if (token is JObject json)
        {
            json.Remove("DocumentName");
            if (json["StoresColorWithAlphaBlend"] is JValue { Value: false })
            {
                json.Remove("StoresColorWithAlphaBlend");
            }

            if (json.Property(TypeKey) is { Value: JValue { Value: string type } } property)
            {
                property.Replace(new JProperty("Type", ClassNameOf(type)));
            }
        }

        foreach (var child in token.Children())
        {
            LeaveOutEditorValues(child);
        }
    }

    // Twinsanity.TwinsanityInterchange.Common.CameraSubtypes.CameraPoint, TwinTech
    private static string ClassNameOf(string type)
    {
        var name = type.Split(',')[0].Trim();
        return name[(name.LastIndexOfAny(['.', '+']) + 1)..];
    }

    // Every link of the document, in its order
    public static IEnumerable<LabURI> LinksOf(JToken document) => LinkTokens(document).Select(UriOf);

    // The document with its links as they're written, a copy
    public static JObject WithLinks(JObject document, Func<LabURI, JToken> write)
    {
        var copy = (JObject)document.DeepClone();
        ReplaceLinks(copy, write);
        return copy;
    }

    public static void ReplaceLinks(JObject document, Func<LabURI, JToken> write)
    {
        foreach (var link in LinkTokens(document).ToList())
        {
            link.Replace(write(UriOf(link)));
        }
    }

    private static IEnumerable<JObject> LinkTokens(JToken document)
    {
        return document is JContainer container ? container.DescendantsAndSelf().OfType<JObject>().Where(IsLink) : [];
    }

    private static bool IsLink(JObject token) => token.Count == 1 && token[LinkKey] is JValue { Type: JTokenType.String };

    private static LabURI UriOf(JObject link) => new((string)link[LinkKey]!);

    // Indented with LF endings on every system, UTF-8 without a byte order mark: the same document is the same bytes. Lists of numbers (matrixes, vectors) are
    // on one line
    public static byte[] Bytes(JToken json)
    {
        using var text = new StringWriter { NewLine = "\n" };
        using (var writer = new JsonTextWriter(text) { Formatting = Formatting.Indented, Indentation = 2 })
        {
            Write(writer, json);
        }

        return Encoding.UTF8.GetBytes($"{text}\n");
    }

    private static void Write(JsonTextWriter writer, JToken token)
    {
        switch (token)
        {
            case JObject json:
                writer.WriteStartObject();
                OnOneLine(writer, json.Count > 0 && json.Properties().All(property => IsNumber(property.Value)), () =>
                {
                    foreach (var property in json.Properties())
                    {
                        writer.WritePropertyName(property.Name);
                        Write(writer, property.Value);
                    }

                    writer.WriteEndObject();
                });
                break;
            case JArray array:
                writer.WriteStartArray();
                OnOneLine(writer, array.Count > 0 && array.All(IsNumber), () =>
                {
                    foreach (var item in array)
                    {
                        Write(writer, item);
                    }

                    writer.WriteEndArray();
                });
                break;
            default:
                token.WriteTo(writer);
                break;
        }
    }

    private static void OnOneLine(JsonTextWriter writer, bool isOneLine, Action write)
    {
        var formatting = writer.Formatting;
        if (isOneLine)
        {
            writer.Formatting = Formatting.None;
        }

        write();
        writer.Formatting = formatting;
    }

    // Numbers, and the ones JSON has no number for ("NaN")
    private static bool IsNumber(JToken token) => token.Type is JTokenType.Integer or JTokenType.Float;
}
