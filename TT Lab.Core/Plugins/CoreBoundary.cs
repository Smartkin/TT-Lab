using System;
using System.Collections.Generic;
using System.Linq;

namespace TT_Lab.Plugins;

// What programs of the core alone (the ModManager) don't have: UI frameworks, what references them, and TT Lab itself. The core references
// none of them (CoreBoundaryTests), and neither may a plugin's core part, which the ModManager loads
internal static class CoreBoundary
{
    public const string TtLabAssembly = "TT Lab";

    public static IReadOnlyList<string> ForbiddenAssemblyPrefixes { get; } =
    [
        "Avalonia", "ReactiveUI", "Caliburn", "Splat", "Dock", "AvaloniaEdit", "TextMateSharp", "Silk.NET", "Veldrid", "SoundFlow", "DiscordRPC",
        "ProDataGrid", "Xaml.Behaviors", "Classic.Avalonia", "Microsoft.Extensions.Hosting"
    ];

    public static bool IsForbidden(string assemblyName)
    {
        return assemblyName.Equals(TtLabAssembly, StringComparison.OrdinalIgnoreCase) ||
               ForbiddenAssemblyPrefixes.Any(prefix => assemblyName.StartsWith(prefix, StringComparison.OrdinalIgnoreCase));
    }
}
