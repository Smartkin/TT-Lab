using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Reflection.Metadata;
using System.Reflection.PortableExecutable;
using System.Runtime.Loader;
using System.Runtime.Versioning;

namespace TT_Lab.Plugins;

// What an assembly says of itself, read from its metadata without loading it
internal sealed class AssemblyMetadata
{
    private AssemblyMetadata(string path, string name, Version version, IReadOnlyList<AssemblyName> references, string? targetFramework, IReadOnlyList<string> namespaces)
    {
        Path = path;
        Name = name;
        Version = version;
        References = references;
        TargetFramework = targetFramework;
        Namespaces = namespaces;
    }

    public string Path { get; }

    public string Name { get; }

    public Version Version { get; }

    public IReadOnlyList<AssemblyName> References { get; }

    // TargetFrameworkAttribute's, ".NETCoreApp,Version=v8.0"
    public string? TargetFramework { get; }

    // Of its types that aren't nested
    public IReadOnlyList<string> Namespaces { get; }

    public static AssemblyMetadata Read(string path)
    {
        using var stream = File.OpenRead(path);
        using var pe = new PEReader(stream);
        if (!pe.HasMetadata)
        {
            throw new BadImageFormatException($"{path} isn't a .NET assembly");
        }

        var metadata = pe.GetMetadataReader();
        if (!metadata.IsAssembly)
        {
            throw new BadImageFormatException($"{path} is a module, not an assembly");
        }

        var definition = metadata.GetAssemblyDefinition();
        var references = metadata.AssemblyReferences.Select(handle => metadata.GetAssemblyReference(handle).GetAssemblyName()).ToList();
        string? targetFramework = null;
        foreach (var handle in definition.GetCustomAttributes())
        {
            var attribute = metadata.GetCustomAttribute(handle);
            if (AttributeTypeOf(metadata, attribute) != typeof(TargetFrameworkAttribute).FullName)
            {
                continue;
            }

            var value = metadata.GetBlobReader(attribute.Value);
            if (value.ReadUInt16() == 1)
            {
                targetFramework = value.ReadSerializedString();
            }
        }

        var namespaces = metadata.TypeDefinitions.Select(metadata.GetTypeDefinition).Where(type => !type.IsNested).Select(type => metadata.GetString(type.Namespace))
            .Where(name => name.Length > 0).Distinct(StringComparer.Ordinal).ToList();
        return new AssemblyMetadata(path, metadata.GetString(definition.Name), definition.Version, references, targetFramework, namespaces);
    }

    private static string? AttributeTypeOf(MetadataReader metadata, CustomAttribute attribute)
    {
        EntityHandle type;
        switch (attribute.Constructor.Kind)
        {
            case HandleKind.MemberReference:
                type = metadata.GetMemberReference((MemberReferenceHandle)attribute.Constructor).Parent;
                break;
            case HandleKind.MethodDefinition:
                type = metadata.GetMethodDefinition((MethodDefinitionHandle)attribute.Constructor).GetDeclaringType();
                break;
            default:
                return null;
        }

        return type.Kind switch
        {
            HandleKind.TypeReference => metadata.GetTypeReference((TypeReferenceHandle)type) is var reference
                ? $"{metadata.GetString(reference.Namespace)}.{metadata.GetString(reference.Name)}"
                : null,
            HandleKind.TypeDefinition => metadata.GetTypeDefinition((TypeDefinitionHandle)type) is var definition
                ? $"{metadata.GetString(definition.Namespace)}.{metadata.GetString(definition.Name)}"
                : null,
            _ => null,
        };
    }
}

// The checks of a plugin part before any of its code runs, read from its assemblies' metadata: what .NET it's built for, that its types
// stay out of TT Lab's namespaces, that a core part uses nothing of TT Lab's UI, and that every assembly it references is TT Lab's (of a
// version TT Lab has, TT Lab's own of its major version) or one of its own folders has it (core/; an editor part's core/ then editor/, where
// the plugin's load context looks, PluginLoadContext.PartFolders: it checked editor/ first, the assembly the context wouldn't load). The
// assemblies of its folders it uses are checked the same way, named by their paths in the plugin with '/' on every system
internal static class PluginChecks
{
    // Every TT Lab of a major has its assemblies at the major's version, so a plugin binds to every release of the major
    private static readonly string[] TtLabsOwn = [CoreBoundary.TtLabAssembly, "TT Lab.Core", "TwinTech"];
    private static readonly string[] ReservedNamespaces = ["TT_Lab", "Twinsanity"];

    private static readonly int DotNetMajor = TargetMajor(typeof(PluginChecks).Assembly.GetCustomAttribute<TargetFrameworkAttribute>()?.FrameworkName) ?? 8;
    private static readonly int TtLabMajor = typeof(PluginChecks).Assembly.GetName().Version?.Major ?? 0;

    // Why the part can't load, none when it can
    public static string? WhyNotPart(string pluginFolder, PluginPart part, bool isCore)
    {
        var partName = isCore ? "core" : "editor";
        IReadOnlyList<string> folders = isCore ? [PluginManifest.CoreFolder] : PluginLoadContext.PartFolders;
        var main = Path.Combine(pluginFolder, part.Assembly.Replace('/', Path.DirectorySeparatorChar));
        if (!File.Exists(main))
        {
            return $"its {partName} part's assembly {part.Assembly} isn't there";
        }

        var checkedFiles = new HashSet<string>(StringComparer.Ordinal);
        var pending = new Queue<(string File, AssemblyName? Needed)>([(Path.GetFullPath(main), null)]);
        while (pending.TryDequeue(out var next))
        {
            if (!checkedFiles.Add(next.File))
            {
                continue;
            }

            AssemblyMetadata assembly;
            try
            {
                assembly = AssemblyMetadata.Read(next.File);
            }
            catch (Exception exception) when (exception is BadImageFormatException or IOException or UnauthorizedAccessException or InvalidOperationException)
            {
                return $"its {partName} part's {InPlugin(pluginFolder, next.File)} isn't a .NET assembly that reads: {exception.Message}";
            }

            if (next.Needed?.Version is { } needed && assembly.Version < needed)
            {
                return $"it needs {assembly.Name} {needed}, its {InPlugin(pluginFolder, next.File)} is {assembly.Version}";
            }

            if (WhyNotFramework(assembly) is { } framework)
            {
                return framework;
            }

            if (assembly.Namespaces.FirstOrDefault(IsReserved) is { } reserved)
            {
                return $"{assembly.Name} has types in TT Lab's namespaces ({reserved}): a plugin's types are in namespaces of its own";
            }

            foreach (var reference in assembly.References)
            {
                var name = reference.Name ?? string.Empty;
                if (isCore && CoreBoundary.IsForbidden(name))
                {
                    return $"its core part uses {name}, a UI or TT Lab assembly the ModManager doesn't have: what uses it goes into its editor part";
                }

                if (Shared(name) is { } shared)
                {
                    if (WhyNotShared(reference, shared) is { } whyNot)
                    {
                        return whyNot;
                    }

                    continue;
                }

                var own = folders.Select(folder => Path.Combine(pluginFolder, folder, name + ".dll")).FirstOrDefault(File.Exists);
                if (own == null)
                {
                    return $"it needs {name} {reference.Version}, which neither TT Lab nor the plugin has";
                }

                pending.Enqueue((Path.GetFullPath(own), reference));
            }
        }

        return null;
    }

    // A file's path in the plugin the way its manifest writes them
    private static string InPlugin(string pluginFolder, string file) => Path.GetRelativePath(pluginFolder, file).Replace(Path.DirectorySeparatorChar, '/');

    // TT Lab's assembly of the name, which the plugin's context takes before its own; none when TT Lab has none
    private static Assembly? Shared(string name)
    {
        if (string.IsNullOrEmpty(name))
        {
            return null;
        }

        try
        {
            return AssemblyLoadContext.Default.LoadFromAssemblyName(new AssemblyName(name));
        }
        catch (Exception exception) when (exception is FileNotFoundException or FileLoadException or BadImageFormatException)
        {
            return null;
        }
    }

    // The default context binds a reference to its assembly only when that's at least the version referenced: a plugin built against a
    // newer one doesn't run. TT Lab's own assemblies keep the major's version, a plugin of another major is another TT Lab's
    private static string? WhyNotShared(AssemblyName reference, Assembly shared)
    {
        var name = reference.Name!;
        var have = shared.GetName().Version ?? new Version(0, 0);
        var needed = reference.Version ?? new Version(0, 0);
        if (TtLabsOwn.Contains(name, StringComparer.OrdinalIgnoreCase))
        {
            return needed.Major == TtLabMajor ? null : $"it was built against {name} {needed}, a plugin of TT Lab {needed.Major}: this is TT Lab {TtLabMajor}";
        }

        if (needed <= have)
        {
            return null;
        }

        return needed.Major > have.Major
            ? $"it needs a newer major of {name} ({needed}) than TT Lab has ({have})"
            : $"it needs {name} {needed}, newer than TT Lab's {have}";
    }

    private static string? WhyNotFramework(AssemblyMetadata assembly)
    {
        if (assembly.TargetFramework is not { } framework || !framework.StartsWith(".NETCoreApp,", StringComparison.Ordinal))
        {
            return null;
        }

        return TargetMajor(framework) is { } major && major > DotNetMajor
            ? $"{assembly.Name} is built for .NET {major}, newer than this TT Lab's .NET {DotNetMajor}"
            : null;
    }

    private static int? TargetMajor(string? framework)
    {
        var version = framework?.Split(',').Select(part => part.Trim()).FirstOrDefault(part => part.StartsWith("Version=v", StringComparison.Ordinal));
        return version != null && Version.TryParse(version["Version=v".Length..], out var parsed) ? parsed.Major : null;
    }

    // A namespace or a type's full name in TT Lab's namespaces, which TT Lab's types and type keys keep to themselves (TypeKeys too)
    internal static bool IsReserved(string name) =>
        ReservedNamespaces.Any(reserved => name == reserved || name.StartsWith(reserved + ".", StringComparison.Ordinal));
}
