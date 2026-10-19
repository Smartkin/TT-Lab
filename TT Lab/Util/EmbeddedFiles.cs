using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;

namespace TT_Lab.Util;

/// <summary>
/// Reads the files embedded in an assembly by their path in its project
/// </summary>
public sealed class EmbeddedFiles
{
    private readonly Assembly _assembly;
    // Named after their path in the project, with the separators of the OS that built the assembly
    private readonly Dictionary<string, string> _files;

    public EmbeddedFiles(Assembly assembly)
    {
        _assembly = assembly;
        _files = assembly.GetManifestResourceNames().ToDictionary(name => name.Replace('\\', '/'));
    }

    public bool Contains(string path) => _files.ContainsKey(Normalize(path));

    public Stream Open(string path)
    {
        var name = Normalize(path);
        if (!_files.TryGetValue(name, out var resource))
        {
            throw new FileNotFoundException($"{_assembly.GetName().Name} has no embedded {name}", name);
        }

        return _assembly.GetManifestResourceStream(resource)!;
    }

    public string LoadTextFile(string path)
    {
        using var reader = new StreamReader(Open(path));
        return reader.ReadToEnd();
    }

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
