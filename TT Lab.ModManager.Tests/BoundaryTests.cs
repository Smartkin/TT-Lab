using System.Reflection;
using System.Runtime.InteropServices;
using System.Text.Json;
using TT_Lab.ModManager.ViewModels;

namespace TT_Lab.ModManager.Tests;

// Players run the ModManager without TT Lab: it references the core, never TT Lab's editor or the libraries only the editor uses
public sealed class BoundaryTests
{
    // TT Lab's assembly, and the libraries of its editor, by their names' first parts
    private static readonly string[] EditorOnly =
    [
        "Dock", "AvaloniaEdit", "TextMateSharp", "Silk.NET", "Veldrid", "SoundFlow", "DiscordRPC", "ProDataGrid", "Classic.Avalonia", "Caliburn",
        "Microsoft.Extensions.Hosting"
    ];

    private static Assembly ModManager => typeof(MainViewModel).Assembly;

    private static bool IsEditorOnly(string name)
    {
        return name.Equals("TT Lab", StringComparison.OrdinalIgnoreCase) ||
               EditorOnly.Any(prefix => name.Equals(prefix, StringComparison.OrdinalIgnoreCase) || name.StartsWith(prefix + ".", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void TheModManagerIsAnAppOfTheCore()
    {
        Assert.Equal("TT Lab ModManager", ModManager.GetName().Name);
        Assert.Contains("TT Lab.Core", ModManager.GetReferencedAssemblies().Select(reference => reference.Name));
    }

    [Fact]
    public void NothingTheModManagerReferencesIsTtLabsEditor()
    {
        var runtime = RuntimeEnvironment.GetRuntimeDirectory();
        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var pending = new Stack<Assembly>([ModManager]);
        while (pending.TryPop(out var assembly))
        {
            foreach (var reference in assembly.GetReferencedAssemblies())
            {
                if (reference.Name == null || !names.Add(reference.Name))
                {
                    continue;
                }

                try
                {
                    var referenced = Assembly.Load(reference);
                    if (!referenced.Location.StartsWith(runtime, StringComparison.OrdinalIgnoreCase))
                    {
                        pending.Push(referenced);
                    }
                }
                catch (Exception exception) when (exception is FileNotFoundException or FileLoadException)
                {
                    // Another system's
                }
            }
        }

        Assert.Contains("TT Lab.Core", names);
        Assert.Empty(names.Where(IsEditorOnly).Order(StringComparer.Ordinal));
    }

    // The ModManager's deps.json: what its published build has
    [Fact]
    public void NoLibraryTheModManagerShipsIsTtLabsEditor()
    {
        var depsFile = Path.Combine(AppContext.BaseDirectory, "TT Lab ModManager.deps.json");
        using var deps = JsonDocument.Parse(File.ReadAllText(depsFile));
        var target = deps.RootElement.GetProperty("runtimeTarget").GetProperty("name").GetString()!;
        var libraries = deps.RootElement.GetProperty("targets").GetProperty(target).EnumerateObject().Select(library => library.Name[..library.Name.LastIndexOf('/')]).ToList();

        Assert.Contains("TT Lab.Core", libraries);
        Assert.Empty(libraries.Where(IsEditorOnly).Order(StringComparer.Ordinal));
    }
}
