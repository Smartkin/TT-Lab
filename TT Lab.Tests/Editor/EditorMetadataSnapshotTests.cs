using System.Globalization;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using TT_Lab.Assets;
using TT_Lab.Attributes;
using TT_Lab.Attributes.EditorParamWrappers;
using TT_Lab.ViewModels.Editors.Descs;
using TT_Lab.ViewModels.Editors.PropertyGraph;

namespace TT_Lab.Tests.Editor;

// The editor metadata the inspector gets of the types the core split moves (TT Lab's assets and their data) and of TwinTech's types it
// shows, a line per property: the split moves the attributes to keys and registries, and what they make has to stay this the whole time.
// A plain fact, so registries have to fill themselves without the application. UPDATE_SNAPSHOTS=1 writes the snapshot again
public class EditorMetadataSnapshotTests
{
    private const string SnapshotName = "EditorMetadataSnapshot.txt";

    [Fact]
    public void TheEditorMetadataIsTheSnapshots()
    {
        var lines = Describe();
        var path = SnapshotPath();
        if (Environment.GetEnvironmentVariable("UPDATE_SNAPSHOTS") == "1")
        {
            File.WriteAllText(path, string.Join("\n", lines) + "\n");
        }

        var expected = File.ReadAllText(path).ReplaceLineEndings("\n").TrimEnd('\n').Split('\n');
        if (expected.SequenceEqual(lines))
        {
            return;
        }

        var missing = expected.Except(lines).ToList();
        var added = lines.Except(expected).ToList();
        if (missing.Count == 0 && added.Count == 0)
        {
            var first = expected.Zip(lines).TakeWhile(pair => pair.First == pair.Second).Count();
            Assert.Fail($"The editor metadata has the snapshot's lines in another order, from line {first + 1} on ({SnapshotName}, UPDATE_SNAPSHOTS=1 writes it again)");
        }

        Assert.Fail($"The editor metadata isn't the snapshot's ({SnapshotName}, UPDATE_SNAPSHOTS=1 writes it again)\n" +
                    $"Only in the snapshot ({missing.Count}):\n{string.Join("\n", missing.Take(20))}\n" +
                    $"Only now ({added.Count}):\n{string.Join("\n", added.Take(20))}");
    }

    // The types the snapshot covers and whether the inspector shows every property of them (TwinTech's)
    internal static IEnumerable<(Type Type, bool SearchesAll)> CoveredTypes()
    {
        var moved = typeof(LabURI).Assembly.GetTypes()
            .Where(type => IsMoved(type.Namespace) && !type.ContainsGenericParameters && HasEditorAttributes(type))
            .OrderBy(type => type.FullName, StringComparer.Ordinal)
            .Select(type => (Type: type, SearchesAll: false));
        var foreign = DocumentMetadataCache.ForeignTypes
            .OrderBy(type => type.FullName, StringComparer.Ordinal)
            .Select(type => (Type: type, SearchesAll: true));
        return moved.Concat(foreign);
    }

    private static List<string> Describe()
    {
        var lines = new List<string>();
        foreach (var (type, searchesAll) in CoveredTypes())
        {
            DocumentMetadata metadata;
            try
            {
                // Made anew: an editor writes its list's item caption prefix into the parameters of the metadata it's made of, which the
                // cache keeps for the tests after it
                metadata = new DocumentMetadata(type, searchesAll);
            }
            catch (Exception exception)
            {
                lines.Add($"{type.FullName} ! {exception.GetType().Name}");
                continue;
            }

            lines.Add($"{type.FullName} (type){Describe(metadata)}");
            lines.AddRange(metadata.Properties.Select(property => $"{type.FullName}.{property.PropertyInfo.Name}{Describe(property)}"));
        }

        return lines;
    }

    private static bool IsMoved(string? space)
    {
        return space is "TT_Lab.Assets" or "TT_Lab.AssetData"
               || space != null && (space.StartsWith("TT_Lab.Assets.", StringComparison.Ordinal) || space.StartsWith("TT_Lab.AssetData.", StringComparison.Ordinal));
    }

    private static bool HasEditorAttributes(Type type)
    {
        return IsEditorAttributed(type) || type.GetProperties().Any(IsEditorAttributed);
    }

    private static bool IsEditorAttributed(MemberInfo member)
    {
        return member.IsDefined(typeof(EditableAttribute), true) || member.IsDefined(typeof(EditorParamAttribute), true)
               || member.IsDefined(typeof(EditorParamWrapperBaseAttribute), true) || member.IsDefined(typeof(EditorLinkedFieldAttribute), true)
               || member.IsDefined(typeof(ReadWhenAttribute), true);
    }

    // A read rule ([ReadWhen]) by its own name, the one it had as a field change of its own
    private static string ReactorName(IFieldChange reactor) => reactor is ReadRuleChange change ? change.Rule.GetType().Name : reactor.GetType().Name;

    private static string Describe(EditorMetadata metadata)
    {
        var text = new StringBuilder();
        var editable = metadata.Editable;
        if (editable != null)
        {
            text.Append(" editable");
        }

        text.Append(" desc=").Append(metadata.EditorDescType?.Name ?? "-");
        text.Append(" orientation=").Append(EditorDesc.OrientationOf(editable));
        if (!string.IsNullOrEmpty(editable?.Caption))
        {
            text.Append(" caption=\"").Append(editable.Caption).Append('"');
        }

        if (editable?.Hint != null)
        {
            text.Append(" hint=").Append(Hash(editable.Hint));
        }

        if (editable?.IsConstructible == true)
        {
            text.Append(" constructible");
        }

        if (editable?.IsComputed == true)
        {
            text.Append(" computed");
        }

        if (editable?.IsCopiedWhole == true)
        {
            text.Append(" whole");
        }

        if (editable != null && editable.MaxLinkGraphDepth != int.MaxValue)
        {
            text.Append(" depth=").Append(editable.MaxLinkGraphDepth.ToString(CultureInfo.InvariantCulture));
        }

        if (metadata is PropertyMetadata property)
        {
            if (property.ContainedTypeConstructor != null)
            {
                text.Append(" elements");
            }

            if (property.TypeConstructors.Count > 0)
            {
                text.Append(" constructors=[").AppendJoin(",", property.TypeConstructors.Keys.Select(type => type.Name).Order(StringComparer.Ordinal)).Append(']');
            }
        }

        if (metadata.EditorParams.Count > 0)
        {
            text.Append(" params={").AppendJoin(", ", metadata.EditorParams.OrderBy(pair => pair.Key, StringComparer.Ordinal)
                .Select(pair => $"{pair.Key}={FormatParam(pair.Key, pair.Value)}")).Append('}');
        }

        if (metadata.EditorParamWrappers.Length > 0)
        {
            text.Append(" wrappers=[").AppendJoin(", ", metadata.EditorParamWrappers.Select(FormatWrapper).Order(StringComparer.Ordinal)).Append(']');
        }

        if (metadata.FieldReactors.Count > 0)
        {
            text.Append(" reactors={").AppendJoin(", ", metadata.FieldReactors.OrderBy(pair => pair.Key, StringComparer.Ordinal)
                .Select(pair => $"{pair.Key}:[{string.Join(",", pair.Value.Select(ReactorName).Order(StringComparer.Ordinal))}]")).Append('}');
        }

        return text.ToString();
    }

    private static string FormatParam(string key, object? value)
    {
        return value switch
        {
            // A list's elements' editor by its key is the one it was by its desc's type
            string editor when key == EditorParams.ElementEditor => EditorDescRegistry.TypeOf(editor)?.Name ?? $"unknown key \"{editor}\"",
            Array array => $"{array.GetType().GetElementType()!.Name}[{string.Join(",", array.Cast<object?>().Select(FormatValue))}]",
            IFormattable and not Enum => $"{value.GetType().Name}:{FormatValue(value)}",
            _ => FormatValue(value),
        };
    }

    private static string FormatValue(object? value)
    {
        return value switch
        {
            null => "null",
            string text => $"\"{text}\"",
            Type type => type.Name,
            Enum member => member.ToString(),
            bool flag => flag ? "true" : "false",
            IFormattable formattable => formattable.ToString(null, CultureInfo.InvariantCulture),
            _ => $"{value.GetType().Name}:{value}",
        };
    }

    private static string FormatWrapper(EditorParamWrapperBaseAttribute wrapper)
    {
        var type = wrapper.GetType();
        var name = type.Name.EndsWith("Attribute", StringComparison.Ordinal) ? type.Name[..^"Attribute".Length] : type.Name;
        var data = type.GetProperties(BindingFlags.Public | BindingFlags.Instance)
            .Where(property => property.DeclaringType != typeof(Attribute))
            .OrderBy(property => property.Name, StringComparer.Ordinal)
            .Select(property => (property.Name, Value: property.GetValue(wrapper)))
            .Select(pair => $"{pair.Name}={(pair.Name == "Hint" && pair.Value is string hint ? Hash(hint) : FormatValue(pair.Value))}")
            .ToList();
        return data.Count == 0 ? name : $"{name}({string.Join(", ", data)})";
    }

    private static string Hash(string text)
    {
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(text)))[..8].ToLowerInvariant();
    }

    private static string SnapshotPath()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory != null && !File.Exists(Path.Combine(directory.FullName, "TT Lab.sln")))
        {
            directory = directory.Parent;
        }

        return Path.Combine(directory!.FullName, "TT Lab.Tests", "Editor", SnapshotName);
    }
}
