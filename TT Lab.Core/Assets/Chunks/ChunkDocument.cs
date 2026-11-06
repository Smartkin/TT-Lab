using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using TT_Lab.Assets.Instance;
using Path = TT_Lab.Assets.Instance.Path;

namespace TT_Lab.Assets.Chunks;

/// <summary>
/// One asset a chunk's file keeps: everything of its metadata that isn't the chunk's or the same for every asset of its kind, and its data
/// as the JSON text the file has
/// </summary>
internal sealed record ChunkElement
{
    /// <summary>
    /// The name of the asset's type, the file's key of its list
    /// </summary>
    public required string Kind { get; init; }

    /// <summary>
    /// The layout of its URI, the list it's in: none for the chunk's links and particles
    /// </summary>
    public int? Layout { get; init; }

    public required string Name { get; init; }

    public required UInt32 Id { get; init; }

    /// <summary>
    /// None for an asset of none, what the game's assets have
    /// </summary>
    public string? Variation { get; init; }

    /// <summary>
    /// None while it's the asset's name
    /// </summary>
    public string? Alias { get; init; }

    /// <summary>
    /// The layout it was moved to in the inspector, none while it's the one of its URI (the links to it go by its URI)
    /// </summary>
    public int? MovedToLayout { get; init; }

    /// <summary>
    /// JSON of its parameters, none without any
    /// </summary>
    public string? Parameters { get; init; }

    /// <summary>
    /// Taken out of its chunk (<see cref="ChunkTakeOut"/>): it stays an asset of the chunk's path, which doesn't list it
    /// </summary>
    public bool IsTakenOut { get; init; }

    /// <summary>
    /// Its data's JSON as the file has it, indented where it is in the file. None for what was never given data
    /// </summary>
    public string? Data { get; init; }

    /// <summary>
    /// What it's found by in the file: its URI's part after the chunk's folder
    /// </summary>
    public string Place => ChunkElements.PlaceOf(Kind, Layout, AssetName);

    /// <summary>
    /// The asset's name with its variation, its URI's last part
    /// </summary>
    public string AssetName => string.IsNullOrEmpty(Variation) ? Name : $"{Name}_{Variation}";
}

/// <summary>
/// The assets a chunk's file keeps by the names of their types, the keys of their lists, and how their URIs are made
/// </summary>
internal static class ChunkElements
{
    // A layout's lists in the order they're written
    private static readonly Type[] Types =
        [typeof(ChunkLinks), typeof(Particles), typeof(Trigger), typeof(Position), typeof(Path), typeof(ObjectInstance), typeof(Camera), typeof(AiPosition), typeof(AiPath)];

    private static readonly Dictionary<string, Type> ByKey = Types.ToDictionary(type => type.Name, StringComparer.Ordinal);

    public static IReadOnlyList<string> Keys { get; } = Types.Select(type => type.Name).ToList();

    public static Type? TypeOf(string key) => ByKey.GetValueOrDefault(key);

    public static bool IsElement(Type type) => Array.IndexOf(Types, type) >= 0;

    public static int OrderOf(string key) => Array.FindIndex(Types, type => type.Name == key);

    /// <summary>
    /// An asset's URI's part after its chunk's folder, the way <see cref="SerializableInstance"/> makes its URI
    /// </summary>
    public static string PlaceOf(string kind, int? layout, string assetName) => layout == null ? $"{kind}/{assetName}" : $"{kind}/Layout_{layout}/{assetName}";

    /// <summary>
    /// The chunk's folder as URIs have it, its URI without its name
    /// </summary>
    public static string FolderOf(string chunkUri) => chunkUri[..chunkUri.LastIndexOf('/')];

    /// <summary>
    /// The layout of a place in a chunk, none for what has no layout
    /// </summary>
    public static int? LayoutOf(string place)
    {
        var parts = place.Split('/');
        return parts.Length == 3 && parts[1].StartsWith("Layout_", StringComparison.Ordinal) && int.TryParse(parts[1].AsSpan("Layout_".Length), out var layout) ? layout : null;
    }

    /// <summary>
    /// The part of a URI after the folder of a chunk, none for a URI of another folder
    /// </summary>
    public static string? PlaceIn(string folderUri, string uri)
    {
        return uri.Length > folderUri.Length + 1 && uri[folderUri.Length] == '/' && uri.StartsWith(folderUri, StringComparison.Ordinal) ? uri[(folderUri.Length + 1)..] : null;
    }

    /// <summary>
    /// JSON of an element at the depth it's written at in the file: the text's own lines moved in by the indentation, line feeds between
    /// them. The strings of TT Lab's JSON have no line ends of their own, they're escaped
    /// </summary>
    public static string Indented(string json, int indentation)
    {
        return json.Replace("\r\n", "\n").Replace("\n", "\n" + new string(' ', indentation));
    }
}

/// <summary>
/// What a chunk's JSON file says: the chunk's own metadata (<see cref="HeadJson"/>, with what's in the file left out of its resources) and the
/// assets it keeps (<see cref="ChunkElements"/>), one <see cref="ChunkElement"/> each
/// </summary>
/// <remarks>
/// <para>
/// The file is taken apart and put together as text, an element's data is the text it has. Saving one asset only writes that asset's text:
/// read through a JSON library, every float of the chunk would be written again as what the library makes of it.
/// </para>
/// <para>
/// The file is the chunk's metadata, then <c>"ChunkLinks"</c> and <c>"Particles"</c>, an element each, and <c>"Layouts"</c>, a list of
/// <c>{"Layout": n, "Trigger": [...], ...}</c>. Not thread-safe: its <see cref="ChunkJsonFile"/> holds a lock around it
/// </remarks>
internal sealed class ChunkDocument
{
    private const string LayoutsKey = "Layouts";
    private const string LayoutKey = "Layout";
    private const string NameKey = "Name";
    private const string IdKey = "ID";
    private const string VariationKey = "Variation";
    private const string AliasKey = "Alias";
    private const string MovedKey = "LayoutID";
    private const string ParametersKey = "Parameters";
    private const string TakenOutKey = "TakenOut";
    private const string DataKey = "Data";
    private const string ResourcesKey = nameof(LevelChunk.ChunkResources);
    private const string UriLink = "_uri";
    private const int MemberIndent = 2;
    private const int LoneElementIndent = 2;
    private const int LayoutElementIndent = 8;

    // Every member of the chunk's object that's its own, as "name": value with the indentation it has in the file
    private List<string> _head = [];
    private readonly List<ChunkElement> _elements = [];
    private readonly Dictionary<string, int> _places = new(StringComparer.Ordinal);
    // The chunk as it was saved last, taken into the head as the file is written: what's saved after it in a batch may be what it lists
    private JObject? _savedChunk;

    public IReadOnlyList<ChunkElement> Elements => _elements;

    /// <summary>
    /// Whether the chunk's metadata or what it lists changed since the file was written (<see cref="NoteWritten"/>)
    /// </summary>
    public bool ChunkChanged { get; private set; }

    public void NoteWritten() => ChunkChanged = false;

    public ChunkElement? Find(string place) => _places.TryGetValue(place, out var index) ? _elements[index] : null;

    /// <summary>
    /// The chunk's own metadata as a JSON object: what the file lists of its resources, not what it keeps
    /// </summary>
    public string HeadJson => $"{{\n  {string.Join(",\n  ", _head)}\n}}";

    /// <summary>
    /// Whether it has the chunk's metadata, what a file of it has to have to read
    /// </summary>
    public bool HasHead => _head.Count > 0 || _savedChunk != null;

    /// <summary>
    /// Puts the element in the place of the one of its place, at the end of its list for a new one
    /// </summary>
    public void Put(ChunkElement element)
    {
        if (_places.TryGetValue(element.Place, out var index))
        {
            _elements[index] = element;
            return;
        }

        _places[element.Place] = _elements.Count;
        _elements.Add(element);
    }

    public bool Remove(string place)
    {
        if (!_places.TryGetValue(place, out var index))
        {
            return false;
        }

        _elements.RemoveAt(index);
        IndexPlaces();
        return true;
    }

    private void IndexPlaces()
    {
        _places.Clear();
        for (var i = 0; i < _elements.Count; i++)
        {
            _places[_elements[i].Place] = i;
        }
    }

    /// <summary>
    /// Saves the chunk's metadata, its full list of resources in it: what it lists of the file's elements leaves the list as the file is
    /// written and puts them in the order it has them, what it doesn't list is taken out
    /// </summary>
    public void SaveChunk(JObject metadata) => _savedChunk = metadata;

    private void TakeSavedChunk()
    {
        if (_savedChunk is not { } metadata)
        {
            return;
        }

        _savedChunk = null;
        var folder = ChunkElements.FolderOf(LinkIn(metadata["URI"]) ?? throw new InvalidDataException("A chunk's metadata has no URI"));
        var listed = new JArray();
        var order = new Dictionary<string, int>(StringComparer.Ordinal);
        foreach (var link in metadata[ResourcesKey] as JArray ?? [])
        {
            if (LinkIn(link) is { } uri && ChunkElements.PlaceIn(folder, uri) is { } place && _places.ContainsKey(place))
            {
                order.TryAdd(place, order.Count);
                continue;
            }

            listed.Add(link.DeepClone());
        }

        metadata[ResourcesKey] = listed;
        // A stable sort: what the chunk doesn't list stays after what it does
        var sorted = _elements.Select(element => element with { IsTakenOut = !order.ContainsKey(element.Place) })
            .OrderBy(element => order.GetValueOrDefault(element.Place, int.MaxValue)).ToList();
        var head = ParseText(Canonical(metadata.ToString(Formatting.Indented)))._head;
        ChunkChanged |= !head.SequenceEqual(_head) || !sorted.SequenceEqual(_elements);
        _elements.Clear();
        _elements.AddRange(sorted);
        IndexPlaces();
        _head = head;
    }

    private static string? LinkIn(JToken? token) => token is JObject link ? (string?)link[UriLink] : (string?)(token as JValue);

    private static string Canonical(string json) => json.Replace("\r\n", "\n");

    /// <summary>
    /// The file's text: line feeds, two spaces of indentation, the elements in the order they're kept
    /// </summary>
    public string ToText()
    {
        TakeSavedChunk();
        var members = new List<string>(_head);
        foreach (var group in _elements.Where(element => element.Layout == null).GroupBy(element => element.Kind).OrderBy(group => ChunkElements.OrderOf(group.Key)))
        {
            members.Add(LoneMember(group.Key, group.ToList()));
        }

        var layouts = _elements.Where(element => element.Layout != null).GroupBy(element => element.Layout!.Value).OrderBy(layout => layout.Key).ToList();
        if (layouts.Count > 0)
        {
            members.Add($"\"{LayoutsKey}\": [\n{string.Join(",\n", layouts.Select(LayoutObject))}\n  ]");
        }

        return $"{{\n  {string.Join(",\n  ", members)}\n}}\n";
    }

    // One element is an object, more of a kind without a layout (no chunk the game has) a list
    private static string LoneMember(string kind, List<ChunkElement> elements)
    {
        if (elements.Count == 1)
        {
            return $"\"{kind}\": {ElementText(elements[0], LoneElementIndent)}";
        }

        var pad = new string(' ', LoneElementIndent + MemberIndent);
        return $"\"{kind}\": [\n{string.Join(",\n", elements.Select(element => pad + ElementText(element, LoneElementIndent + MemberIndent)))}\n{new string(' ', LoneElementIndent)}]";
    }

    private static string LayoutObject(IGrouping<int, ChunkElement> layout)
    {
        var text = new StringBuilder();
        text.Append("    {\n      \"").Append(LayoutKey).Append("\": ").Append(layout.Key);
        foreach (var kind in layout.GroupBy(element => element.Kind).OrderBy(kind => ChunkElements.OrderOf(kind.Key)))
        {
            text.Append(",\n      \"").Append(kind.Key).Append("\": [\n");
            text.AppendJoin(",\n", kind.Select(element => $"        {ElementText(element, LayoutElementIndent)}"));
            text.Append("\n      ]");
        }

        return text.Append("\n    }").ToString();
    }

    private static string ElementText(ChunkElement element, int indentation)
    {
        var pad = new string(' ', indentation);
        var text = new StringBuilder();
        text.Append("{\n").Append(pad).Append("  \"").Append(NameKey).Append("\": ").Append(JsonConvert.ToString(element.Name));
        text.Append(",\n").Append(pad).Append("  \"").Append(IdKey).Append("\": ").Append(element.Id);
        if (element.Variation != null)
        {
            text.Append(",\n").Append(pad).Append("  \"").Append(VariationKey).Append("\": ").Append(JsonConvert.ToString(element.Variation));
        }

        if (element.Alias != null)
        {
            text.Append(",\n").Append(pad).Append("  \"").Append(AliasKey).Append("\": ").Append(JsonConvert.ToString(element.Alias));
        }

        if (element.MovedToLayout != null)
        {
            text.Append(",\n").Append(pad).Append("  \"").Append(MovedKey).Append("\": ").Append(element.MovedToLayout);
        }

        if (element.IsTakenOut)
        {
            text.Append(",\n").Append(pad).Append("  \"").Append(TakenOutKey).Append("\": true");
        }

        if (element.Parameters != null)
        {
            text.Append(",\n").Append(pad).Append("  \"").Append(ParametersKey).Append("\": ").Append(element.Parameters);
        }

        if (element.Data != null)
        {
            text.Append(",\n").Append(pad).Append("  \"").Append(DataKey).Append("\": ").Append(element.Data);
        }

        return text.Append('\n').Append(pad).Append('}').ToString();
    }

    /// <summary>
    /// How far a value of an element is in: what's put into an element is moved there (<see cref="ChunkElements.Indented"/>)
    /// </summary>
    public static int ValueIndentOf(int? layout) => (layout == null ? LoneElementIndent : LayoutElementIndent) + MemberIndent;

    /// <summary>
    /// The document of a chunk's file's text. What isn't JSON the way TT Lab writes it, or an element without its name or ID, is an
    /// <see cref="InvalidDataException"/> saying where; an element's data isn't looked into until it's read
    /// </summary>
    public static ChunkDocument Parse(string text) => ParseText(text);

    private static ChunkDocument ParseText(string text)
    {
        var document = new ChunkDocument();
        var start = JsonScan.SkipSpace(text, 0);
        foreach (var member in JsonScan.Members(text, start))
        {
            if (member.Name == LayoutsKey)
            {
                document.ReadLayouts(text, member);
            }
            else if (ChunkElements.TypeOf(member.Name) != null)
            {
                document.ReadLone(text, member);
            }
            else
            {
                document._head.Add(text[member.Start..member.End]);
            }
        }

        return document;
    }

    private void ReadLone(string text, JsonScan.Member member)
    {
        foreach (var (start, _) in text[member.ValueStart] == '[' ? JsonScan.Items(text, member.ValueStart) : [(member.ValueStart, member.End)])
        {
            Add(ReadElement(text, start, member.Name, null));
        }
    }

    private void ReadLayouts(string text, JsonScan.Member layouts)
    {
        foreach (var (start, _) in JsonScan.Items(text, layouts.ValueStart))
        {
            var members = JsonScan.Members(text, start).ToList();
            var layout = members.FirstOrDefault(member => member.Name == LayoutKey);
            if (layout.Name == null || !int.TryParse(text.AsSpan(layout.ValueStart, layout.End - layout.ValueStart), out var number))
            {
                throw new InvalidDataException($"A chunk's layout at line {JsonScan.LineOf(text, start)} doesn't say which it is");
            }

            foreach (var list in members.Where(member => member.Name != LayoutKey))
            {
                if (ChunkElements.TypeOf(list.Name) == null)
                {
                    throw new InvalidDataException($"A chunk's layout at line {JsonScan.LineOf(text, list.Start)} has {list.Name}, which isn't a kind of asset a chunk's file keeps");
                }

                foreach (var (item, _) in JsonScan.Items(text, list.ValueStart))
                {
                    Add(ReadElement(text, item, list.Name, number));
                }
            }
        }
    }

    // A place given twice is the file's mistake: the second of a URI would take the first one's asset
    private void Add(ChunkElement element)
    {
        if (_places.ContainsKey(element.Place))
        {
            throw new InvalidDataException($"A chunk's file has {element.Place} twice");
        }

        Put(element);
    }

    private static ChunkElement ReadElement(string text, int start, string kind, int? layout)
    {
        string? name = null;
        UInt32? id = null;
        string? variation = null;
        string? alias = null;
        int? moved = null;
        string? parameters = null;
        string? data = null;
        var takenOut = false;
        foreach (var member in JsonScan.Members(text, start))
        {
            var value = member.ValueStart..member.End;
            switch (member.Name)
            {
                case NameKey:
                    name = JsonScan.StringAt(text, member);
                    break;
                case IdKey:
                    id = UInt32.TryParse(text.AsSpan(value), out var number) ? number : null;
                    break;
                case VariationKey:
                    variation = JsonScan.StringAt(text, member);
                    break;
                case AliasKey:
                    alias = JsonScan.StringAt(text, member);
                    break;
                case MovedKey:
                    moved = int.TryParse(text.AsSpan(value), out var layoutMoved) ? layoutMoved : null;
                    break;
                case TakenOutKey:
                    takenOut = text.AsSpan(value).SequenceEqual("true");
                    break;
                case ParametersKey:
                    parameters = text[value];
                    break;
                case DataKey:
                    data = text[value];
                    break;
            }
        }

        if (string.IsNullOrEmpty(name) || id == null)
        {
            throw new InvalidDataException($"A chunk's {kind} at line {JsonScan.LineOf(text, start)} doesn't have its name and ID");
        }

        if (name.IndexOfAny(['/', '\\']) >= 0 || name is "." or ".." || variation?.IndexOfAny(['/', '\\']) >= 0)
        {
            throw new InvalidDataException($"A chunk's {kind} at line {JsonScan.LineOf(text, start)} is named {name}, which isn't an asset's name");
        }

        return new ChunkElement
        {
            Kind = kind,
            Layout = layout,
            Name = name,
            Id = id.Value,
            Variation = variation,
            Alias = alias,
            MovedToLayout = moved,
            Parameters = parameters,
            IsTakenOut = takenOut,
            Data = data
        };
    }

    // Where a JSON text has its members and elements, without reading their values
    internal static class JsonScan
    {
        public readonly record struct Member(string Name, int Start, int ValueStart, int End);

        public static int SkipSpace(string text, int position)
        {
            while (position < text.Length)
            {
                var character = text[position];
                if (character is ' ' or '\n' or '\r' or '\t' or '\uFEFF')
                {
                    position++;
                }
                else if (character == '/' && position + 1 < text.Length && text[position + 1] == '/')
                {
                    var end = text.IndexOf('\n', position);
                    position = end < 0 ? text.Length : end + 1;
                }
                else if (character == '/' && position + 1 < text.Length && text[position + 1] == '*')
                {
                    var end = text.IndexOf("*/", position + 2, StringComparison.Ordinal);
                    position = end < 0 ? text.Length : end + 2;
                }
                else
                {
                    break;
                }
            }

            return position;
        }

        // Past the value starting at the position
        private static int SkipValue(string text, int position)
        {
            if (position >= text.Length)
            {
                throw new InvalidDataException("A chunk's file ends where a value should be");
            }

            switch (text[position])
            {
                case '"':
                    return SkipString(text, position);
                case '{' or '[':
                {
                    var depth = 0;
                    for (var at = position; at < text.Length; at++)
                    {
                        switch (text[at])
                        {
                            case '"':
                                at = SkipString(text, at) - 1;
                                break;
                            case '{' or '[':
                                depth++;
                                break;
                            case '}' or ']':
                                if (--depth == 0)
                                {
                                    return at + 1;
                                }

                                break;
                        }
                    }

                    throw new InvalidDataException($"A chunk's file's value at line {LineOf(text, position)} doesn't end");
                }
                default:
                {
                    var at = position;
                    while (at < text.Length && text[at] is not (',' or '}' or ']' or ' ' or '\n' or '\r' or '\t'))
                    {
                        at++;
                    }

                    if (at == position)
                    {
                        throw new InvalidDataException($"A chunk's file has no value at line {LineOf(text, position)}");
                    }

                    return at;
                }
            }
        }

        private static int SkipString(string text, int position)
        {
            for (var at = position + 1; at < text.Length; at++)
            {
                if (text[at] == '\\')
                {
                    at++;
                }
                else if (text[at] == '"')
                {
                    return at + 1;
                }
            }

            throw new InvalidDataException($"A chunk's file's text at line {LineOf(text, position)} doesn't end");
        }

        public static IEnumerable<Member> Members(string text, int position)
        {
            if (position >= text.Length || text[position] != '{')
            {
                throw new InvalidDataException($"A chunk's file has no object at line {LineOf(text, position)}");
            }

            position = SkipSpace(text, position + 1);
            while (position < text.Length && text[position] != '}')
            {
                if (text[position] != '"')
                {
                    throw new InvalidDataException($"A chunk's file has no member's name at line {LineOf(text, position)}");
                }

                var start = position;
                var nameEnd = SkipString(text, position);
                position = SkipSpace(text, nameEnd);
                if (position >= text.Length || text[position] != ':')
                {
                    throw new InvalidDataException($"A chunk's file has a member without a value at line {LineOf(text, start)}");
                }

                var valueStart = SkipSpace(text, position + 1);
                var end = SkipValue(text, valueStart);
                yield return new Member(Unquoted(text, start, nameEnd), start, valueStart, end);
                position = SkipSpace(text, end);
                if (position < text.Length && text[position] == ',')
                {
                    position = SkipSpace(text, position + 1);
                }
            }

            if (position >= text.Length)
            {
                throw new InvalidDataException("A chunk's file ends in an object");
            }
        }

        public static IEnumerable<(int Start, int End)> Items(string text, int position)
        {
            if (position >= text.Length || text[position] != '[')
            {
                throw new InvalidDataException($"A chunk's file has no list at line {LineOf(text, position)}");
            }

            position = SkipSpace(text, position + 1);
            while (position < text.Length && text[position] != ']')
            {
                var end = SkipValue(text, position);
                yield return (position, end);
                position = SkipSpace(text, end);
                if (position < text.Length && text[position] == ',')
                {
                    position = SkipSpace(text, position + 1);
                }
            }

            if (position >= text.Length)
            {
                throw new InvalidDataException("A chunk's file ends in a list");
            }
        }

        public static string? StringAt(string text, Member member)
        {
            return text[member.ValueStart] == '"' ? Unquoted(text, member.ValueStart, member.End) : null;
        }

        private static string Unquoted(string text, int start, int end)
        {
            var inner = text.AsSpan(start + 1, end - start - 2);
            return inner.Contains('\\') ? JsonConvert.DeserializeObject<string>(text[start..end])! : inner.ToString();
        }

        public static int LineOf(string text, int position)
        {
            var line = 1;
            for (var at = 0; at < position && at < text.Length; at++)
            {
                if (text[at] == '\n')
                {
                    line++;
                }
            }

            return line;
        }
    }
}
