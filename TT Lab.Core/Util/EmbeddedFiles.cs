using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;

namespace TT_Lab.Util;

/// <summary>
/// Reads the files embedded in an assembly by their path in its project, what TT Lab reads its shaders and pictures with: the files are
/// embedded under their paths as their logical names. Published as a single file, TT Lab's assemblies have no location to read files next
/// to, so what a plugin needs at runtime goes into its assembly too or into its plugin's folder
/// </summary>
/// <example>
/// A plugin's project embedding its files under their paths:
/// <code>
/// &lt;EmbeddedResource Include="Media\**\*" LogicalName="%(RelativeDir)%(Filename)%(Extension)" /&gt;
/// </code>
/// read with <c>new EmbeddedFiles(typeof(NotesCore).Assembly).LoadTextFile("Media/template.txt")</c>.
/// </example>
public sealed class EmbeddedFiles
{
    private readonly Assembly _assembly;
    // Named after their path in the project, with the separators of the OS that built the assembly
    private readonly Dictionary<string, string> _files;

    /// <summary>
    /// The files embedded in the assembly
    /// </summary>
    public EmbeddedFiles(Assembly assembly)
    {
        _assembly = assembly;
        _files = assembly.GetManifestResourceNames().ToDictionary(name => name.Replace('\\', '/'));
    }

    /// <summary>
    /// Whether a file of the path is embedded ('/' or '\' between folders, <c>.</c> and <c>..</c> taken)
    /// </summary>
    public bool Contains(string path) => _files.ContainsKey(Normalize(path));

    /// <summary>
    /// The embedded file of the path, for the caller to dispose
    /// </summary>
    /// <exception cref="FileNotFoundException">No file of the path is embedded</exception>
    public Stream Open(string path)
    {
        var name = Normalize(path);
        if (!_files.TryGetValue(name, out var resource))
        {
            throw new FileNotFoundException($"{_assembly.GetName().Name} has no embedded {name}", name);
        }

        return _assembly.GetManifestResourceStream(resource)!;
    }

    /// <summary>
    /// The embedded file of the path read as text (its encoding detected, UTF-8 by default)
    /// </summary>
    /// <exception cref="FileNotFoundException">No file of the path is embedded</exception>
    public string LoadTextFile(string path)
    {
        using var reader = new StreamReader(Open(path));
        return reader.ReadToEnd();
    }

    /// <summary>
    /// The paths of the files embedded right in the folder (not in its folders), in order
    /// </summary>
    public IEnumerable<string> GetFilesIn(string directory)
    {
        var prefix = Normalize(directory) + '/';
        return _files.Keys.Where(name => name.StartsWith(prefix, StringComparison.Ordinal) && name.IndexOf('/', prefix.Length) < 0).Order();
    }

    // Shaders include each other by relative paths
    private static string Normalize(string path)
    {
        var parts = new List<string>();
        foreach (var part in path.Split('/', '\\'))
        {
            if (part is "" or ".")
            {
                continue;
            }

            if (part == ".." && parts.Count > 0 && parts[^1] != "..")
            {
                parts.RemoveAt(parts.Count - 1);
                continue;
            }

            parts.Add(part);
        }

        return string.Join('/', parts);
    }
}
