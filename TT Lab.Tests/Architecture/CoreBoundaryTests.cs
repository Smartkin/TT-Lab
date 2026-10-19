using System.Reflection;
using System.Runtime.InteropServices;
using TT_Lab.Project;

namespace TT_Lab.Tests.Architecture;

// TT Lab.Core is what TT Lab shares with programs without its UI (the ModManager): it references no UI framework, nor anything that does,
// and never TT Lab itself. It embeds only what its own code reads, boat guy and the level select's patch; the shaders, icons and pictures
// are TT Lab's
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
        Assert.NotSame(Core, typeof(App).Assembly);
    }

    [Fact]
    public void NothingTheCoreReferencesIsAUiLibraryOrTtLab()
    {
        var references = ReferencedAssemblies(Core);

        Assert.Contains("TwinTech", references);
        Assert.Empty(references.Where(IsForbidden).Order(StringComparer.Ordinal));
    }

    [Fact]
    public void TheCoreEmbedsBoatGuyAndTheLevelSelectPatchAlone()
    {
        Assert.Equal(["Media/boat_guy.png", "TT_Lab.Tools.Pcsx2.LevelSelectPal.pnach"], Core.GetManifestResourceNames().Order(StringComparer.Ordinal));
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
}
