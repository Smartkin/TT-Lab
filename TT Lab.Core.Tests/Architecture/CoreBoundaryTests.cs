using System.Reflection;
using System.Runtime.InteropServices;
using System.Text.Json;
using TT_Lab.Project;

namespace TT_Lab.Tests.Architecture;

// TT Lab.Core is what TT Lab shares with programs without its UI (the ModManager): it references no UI framework, nor anything that does,
// and never TT Lab itself. It embeds only what its own code reads, boat guy, the level select's patch and the engine's pins with the decomp's
// requirements lock; the shaders, icons and pictures are TT Lab's
public sealed class CoreBoundaryTests
{
    private static readonly string[] ForbiddenAssemblyPrefixes =
    [
        "Avalonia", "ReactiveUI", "Caliburn", "Splat", "Dock", "AvaloniaEdit", "TextMateSharp", "Silk.NET", "Veldrid", "SoundFlow", "DiscordRPC",
        "ProDataGrid", "Xaml.Behaviors", "Classic.Avalonia", "Microsoft.Extensions.Hosting"
    ];

    private static Assembly Core => typeof(ProjectManager).Assembly;

    [Fact]
    public void TheCoreIsAnAssemblyOfItsOwn()
    {
        Assert.Equal("TT Lab.Core", Core.GetName().Name);
        // These tests reference the core and TwinTech alone, TT Lab's application is no type of the core's
        Assert.Null(Core.GetType("TT_Lab.App"));
    }

    [Fact]
    public void NothingTheCoreReferencesIsAUiLibraryOrTtLab()
    {
        var references = ReferencedAssemblies(Core);

        Assert.Contains("TwinTech", references);
        Assert.Empty(references.Where(IsForbidden).Order(StringComparer.Ordinal));
    }

    [Fact]
    public void NoPackageTheCoreDependsOnIsAUiLibraryOrTtLab()
    {
        var packages = DependedOnLibraries("TT Lab.Core");

        Assert.Contains("TwinTech", packages);
        Assert.Empty(packages.Where(IsForbidden).Order(StringComparer.Ordinal));
    }

    [Fact]
    public void TheCoreEmbedsWhatItsOwnCodeReadsAlone()
    {
        Assert.Equal(["Media/boat_guy.png", "TT_Lab.Tools.Engine.decomp-requirements.lock", "TT_Lab.Tools.Engine.engine-pins.json",
            "TT_Lab.Tools.Pcsx2.LevelSelectPal.pnach"], Core.GetManifestResourceNames().Order(StringComparer.Ordinal));
    }

    private static bool IsForbidden(string name)
    {
        return name.Equals("TT Lab", StringComparison.OrdinalIgnoreCase) ||
               ForbiddenAssemblyPrefixes.Any(prefix => name.StartsWith(prefix, StringComparison.OrdinalIgnoreCase));
    }

    // The names of what the core references and what those reference in turn. The runtime's own assemblies are named and not followed, they
    // reference nothing but the runtime's, and neither is what isn't there to load (another system's)
    private static HashSet<string> ReferencedAssemblies(Assembly root)
    {
        var runtime = RuntimeEnvironment.GetRuntimeDirectory();
        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { root.GetName().Name! };
        var pending = new Stack<Assembly>([root]);
        while (pending.TryPop(out var assembly))
        {
            foreach (var reference in assembly.GetReferencedAssemblies())
            {
                if (reference.Name == null || !names.Add(reference.Name))
                {
                    continue;
                }

                Assembly referenced;
                try
                {
                    referenced = Assembly.Load(reference);
                }
                catch (Exception e) when (e is FileNotFoundException or FileLoadException)
                {
                    continue;
                }

                if (!referenced.Location.StartsWith(runtime, StringComparison.OrdinalIgnoreCase))
                {
                    pending.Push(referenced);
                }
            }
        }

        names.Remove(root.GetName().Name!);
        return names;
    }

    // The packages and projects the core references and what those depend on in turn, from the tests' deps.json (these tests reference the
    // core and TwinTech alone, so it has them as every program using the core gets them): a package the core's code doesn't use gets no
    // assembly reference, and still goes to every program using the core
    private static HashSet<string> DependedOnLibraries(string root)
    {
        var depsFile = Path.ChangeExtension(typeof(CoreBoundaryTests).Assembly.Location, ".deps.json");
        using var deps = JsonDocument.Parse(File.ReadAllText(depsFile));
        var target = deps.RootElement.GetProperty("runtimeTarget").GetProperty("name").GetString()!;
        var libraries = new Dictionary<string, JsonElement>(StringComparer.OrdinalIgnoreCase);
        foreach (var library in deps.RootElement.GetProperty("targets").GetProperty(target).EnumerateObject())
        {
            libraries[library.Name[..library.Name.LastIndexOf('/')]] = library.Value;
        }

        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var pending = new Stack<string>([root]);
        while (pending.TryPop(out var name))
        {
            if (!libraries.TryGetValue(name, out var library) || !library.TryGetProperty("dependencies", out var dependencies))
            {
                continue;
            }

            foreach (var dependency in dependencies.EnumerateObject())
            {
                if (names.Add(dependency.Name))
                {
                    pending.Push(dependency.Name);
                }
            }
        }

        return names;
    }
}
