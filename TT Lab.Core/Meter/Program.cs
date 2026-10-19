using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Diagnostics;
using System.Diagnostics.CodeAnalysis;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.Loader;
using System.Threading;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Diagnostics;
using Microsoft.CodeAnalysis.Text;

namespace CoreMeter;

// Counts the errors of the core split's staging project. Its own build stops after the declarations while any of them has an error
// (csc binds method bodies and initializers only once they're all right), so this compiles it with Roslyn from the arguments the build
// would give the compiler, generators included, and counts every error
internal static class Program
{
    private static int Main(string[] args)
    {
        var listsErrors = args.Contains("--errors");
        var given = args.FirstOrDefault(argument => !argument.StartsWith("--", StringComparison.Ordinal));
        var project = given != null ? Path.GetFullPath(given) : FindStagingProject();
        if (project == null || !File.Exists(project))
        {
            Console.Error.WriteLine("TT Lab.Core.csproj wasn't found, give its path");
            return 2;
        }

        var argumentsFile = Path.Combine(AppContext.BaseDirectory, "staging.rsp");
        File.Delete(argumentsFile);
        if (!WriteCompilerArguments(project, argumentsFile))
        {
            return 2;
        }

        var projectDirectory = Path.GetDirectoryName(project)!;
        var arguments = CSharpCommandLineParser.Default.Parse(File.ReadAllLines(argumentsFile), projectDirectory, sdkDirectory: null);
        foreach (var problem in arguments.Errors)
        {
            Console.Error.WriteLine($"The compiler's arguments: {problem}");
        }

        // A CoreCompile skipped as up to date hands out no arguments, which would count nothing
        if (arguments.SourceFiles.IsEmpty)
        {
            Console.Error.WriteLine("The staging project's meter mode gave the compiler no sources, nothing was counted");
            return 2;
        }

        var errors = new List<Error>();
        var trees = new List<SyntaxTree>();
        foreach (var source in arguments.SourceFiles)
        {
            var path = Path.GetFullPath(source.Path, projectDirectory);
            if (!File.Exists(path))
            {
                errors.Add(new Error(path, 0, 0, "CS2001", "Source file could not be found", true));
                continue;
            }

            using var stream = File.OpenRead(path);
            var text = SourceText.From(stream, arguments.Encoding, arguments.ChecksumAlgorithm);
            trees.Add(CSharpSyntaxTree.ParseText(text, arguments.ParseOptions, path));
        }

        var references = new List<MetadataReference>();
        foreach (var reference in arguments.MetadataReferences)
        {
            var path = Path.GetFullPath(reference.Reference, projectDirectory);
            if (!File.Exists(path))
            {
                errors.Add(new Error("", 0, 0, "CS0006", $"Metadata file '{path}' could not be found", true));
                continue;
            }

            references.Add(MetadataReference.CreateFromFile(path, reference.Properties));
        }

        var configs = new ConfigOptions(AnalyzerConfigSet.Create(arguments.AnalyzerConfigPaths
            .Select(path => Path.GetFullPath(path, projectDirectory))
            .Select(path => AnalyzerConfig.Parse(SourceText.From(File.ReadAllText(path)), path))
            .ToList()));
        var compilation = CSharpCompilation.Create(arguments.CompilationName, trees, references,
            arguments.CompilationOptions.WithSyntaxTreeOptionsProvider(new ConfigSeverities(configs)));
        var additionalTexts = arguments.AdditionalFiles
            .Select(file => (AdditionalText)new FileText(Path.GetFullPath(file.Path, projectDirectory)));
        var driver = CSharpGeneratorDriver.Create(LoadGenerators(arguments, projectDirectory), additionalTexts, arguments.ParseOptions,
            new ConfigOptionsProvider(configs));
        driver.RunGeneratorsAndUpdateCompilation(compilation, out var generated, out var generatorDiagnostics);
        foreach (var failure in generatorDiagnostics.Where(diagnostic => diagnostic.Id is "CS8784" or "CS8785"))
        {
            Console.Error.WriteLine(failure);
        }

        // What csc reports before it stops, the generators' among them
        var declarations = generated.GetParseDiagnostics().Concat(generated.GetDeclarationDiagnostics()).Concat(generatorDiagnostics).ToHashSet();
        errors.AddRange(generated.GetDiagnostics().Concat(generatorDiagnostics)
            .Where(diagnostic => diagnostic.Severity == DiagnosticSeverity.Error)
            .Select(diagnostic => Error.Of(diagnostic, declarations.Contains(diagnostic))));
        Report(errors, Path.GetDirectoryName(projectDirectory)!, listsErrors);
        return 0;
    }

    private static string? FindStagingProject()
    {
        for (var folder = new DirectoryInfo(AppContext.BaseDirectory); folder != null; folder = folder.Parent)
        {
            var project = Path.Combine(folder.FullName, "TT Lab.Core.csproj");
            if (File.Exists(project))
            {
                return project;
            }
        }

        return null;
    }

    // The staging project's meter mode writes what the build would hand the compiler without compiling
    private static bool WriteCompilerArguments(string project, string argumentsFile)
    {
        var start = new ProcessStartInfo("dotnet")
        {
            ArgumentList =
            {
                "build", project, "-t:Compile", "-p:CoreMeter=true", $"-p:CoreMeterArguments={argumentsFile}", "-nologo", "-v:q", "-clp:NoSummary"
            },
            RedirectStandardOutput = true,
            RedirectStandardError = true
        };
        using var build = Process.Start(start)!;
        var output = build.StandardOutput.ReadToEndAsync();
        var errorOutput = build.StandardError.ReadToEndAsync();
        build.WaitForExit();
        if (build.ExitCode == 0 && File.Exists(argumentsFile))
        {
            return true;
        }

        Console.Error.WriteLine(output.Result);
        Console.Error.WriteLine(errorOutput.Result);
        Console.Error.WriteLine($"The staging project's meter mode failed (exit code {build.ExitCode}), nothing was counted");
        return false;
    }

    private static List<ISourceGenerator> LoadGenerators(CSharpCommandLineArguments arguments, string projectDirectory)
    {
        var loader = new GeneratorLoader();
        // Every reference made first: making one tells the loader where it is, which the ones before it may depend on
        var references = arguments.AnalyzerReferences
            .Select(analyzer => new AnalyzerFileReference(Path.GetFullPath(analyzer.FilePath, projectDirectory), loader))
            .ToList();
        var generators = new List<ISourceGenerator>();
        foreach (var reference in references)
        {
            reference.AnalyzerLoadFailed += (_, failure) => Console.Error.WriteLine($"{reference.FullPath}: {failure.Message}");
            generators.AddRange(reference.GetGenerators(LanguageNames.CSharp));
        }

        return generators;
    }

    private static void Report(List<Error> errors, string root, bool listsErrors)
    {
        string Shown(string path)
        {
            if (path == "")
            {
                return "(the project)";
            }

            return Path.IsPathRooted(path) ? Path.GetRelativePath(root, path).Replace('\\', '/') : path;
        }

        if (listsErrors)
        {
            var ordered = errors.OrderBy(error => Shown(error.Path), StringComparer.Ordinal).ThenBy(error => error.Line).ThenBy(error => error.Column);
            foreach (var error in ordered)
            {
                Console.WriteLine($"{Shown(error.Path)}({error.Line},{error.Column}): error {error.Id}: {error.Message}");
            }

            Console.WriteLine();
        }

        foreach (var file in errors.GroupBy(error => Shown(error.Path)).OrderBy(file => file.Key, StringComparer.Ordinal))
        {
            Console.WriteLine($"{file.Count(),5} {file.Key}");
        }

        var codes = errors.GroupBy(error => error.Id).OrderByDescending(code => code.Count()).ThenBy(code => code.Key, StringComparer.Ordinal);
        Console.WriteLine($"{errors.Count} errors in the staging project ({string.Join(", ", codes.Select(code => $"{code.Count()} {code.Key}"))})");
        Console.WriteLine($"{errors.Count(error => error.InDeclaration)} of them in declarations: its build only reports those while any is left");
    }

    private sealed record Error(string Path, int Line, int Column, string Id, string Message, bool InDeclaration)
    {
        public static Error Of(Diagnostic diagnostic, bool inDeclaration)
        {
            var span = diagnostic.Location.GetMappedLineSpan();
            if (!span.IsValid)
            {
                return new Error("", 0, 0, diagnostic.Id, diagnostic.GetMessage(), inDeclaration);
            }

            return new Error(span.Path, span.StartLinePosition.Line + 1, span.StartLinePosition.Character + 1, diagnostic.Id, diagnostic.GetMessage(),
                inDeclaration);
        }
    }

    // What the editorconfig and global config files the build hands the compiler say of a file, worked out once per file: the compilation
    // asks from several threads
    private sealed class ConfigOptions(AnalyzerConfigSet configs)
    {
        private readonly ConcurrentDictionary<string, AnalyzerConfigOptionsResult> _ofFiles = new();

        public AnalyzerConfigOptionsResult Global => configs.GlobalConfigOptions;

        public AnalyzerConfigOptionsResult Of(string path) => _ofFiles.GetOrAdd(path, configs.GetOptionsForSourcePath);
    }

    private sealed class ConfigSeverities(ConfigOptions configs) : SyntaxTreeOptionsProvider
    {
        public override GeneratedKind IsGenerated(SyntaxTree tree, CancellationToken cancellationToken)
        {
            if (!configs.Of(tree.FilePath).AnalyzerOptions.TryGetValue("generated_code", out var value) || !bool.TryParse(value, out var generated))
            {
                return GeneratedKind.Unknown;
            }

            return generated ? GeneratedKind.MarkedGenerated : GeneratedKind.NotGenerated;
        }

        public override bool TryGetDiagnosticValue(SyntaxTree tree, string diagnosticId, CancellationToken cancellationToken, out ReportDiagnostic severity)
        {
            return configs.Of(tree.FilePath).TreeOptions.TryGetValue(diagnosticId, out severity);
        }

        public override bool TryGetGlobalDiagnosticValue(string diagnosticId, CancellationToken cancellationToken, out ReportDiagnostic severity)
        {
            return configs.Global.TreeOptions.TryGetValue(diagnosticId, out severity);
        }
    }

    private sealed class ConfigOptionsProvider(ConfigOptions configs) : AnalyzerConfigOptionsProvider
    {
        public override AnalyzerConfigOptions GlobalOptions { get; } = new Options(configs.Global.AnalyzerOptions);

        public override AnalyzerConfigOptions GetOptions(SyntaxTree tree)
        {
            return new Options(configs.Of(tree.FilePath).AnalyzerOptions);
        }

        public override AnalyzerConfigOptions GetOptions(AdditionalText textFile)
        {
            return new Options(configs.Of(textFile.Path).AnalyzerOptions);
        }

        private sealed class Options(ImmutableDictionary<string, string> values) : AnalyzerConfigOptions
        {
            public override IEnumerable<string> Keys => values.Keys;

            public override bool TryGetValue(string key, [NotNullWhen(true)] out string? value)
            {
                return values.TryGetValue(key, out value);
            }
        }
    }

    private sealed class FileText(string path) : AdditionalText
    {
        public override string Path => path;

        public override SourceText? GetText(CancellationToken cancellationToken = default)
        {
            return File.Exists(path) ? SourceText.From(File.ReadAllText(path)) : null;
        }
    }

    // The generators share the meter's Roslyn, what else they need is among the analyzers the build hands the compiler
    private sealed class GeneratorLoader : IAnalyzerAssemblyLoader
    {
        private readonly ConcurrentDictionary<string, string> _locations = new(StringComparer.OrdinalIgnoreCase);
        private readonly LoadContext _context;

        public GeneratorLoader()
        {
            _context = new LoadContext(this);
        }

        public void AddDependencyLocation(string fullPath)
        {
            _locations.TryAdd(Path.GetFileNameWithoutExtension(fullPath), fullPath);
        }

        public Assembly LoadFromPath(string fullPath)
        {
            AddDependencyLocation(fullPath);
            return _context.LoadFromAssemblyName(AssemblyName.GetAssemblyName(fullPath));
        }

        private sealed class LoadContext(GeneratorLoader loader) : AssemblyLoadContext("Generators")
        {
            protected override Assembly? Load(AssemblyName assemblyName)
            {
                return assemblyName.Name != null && loader._locations.TryGetValue(assemblyName.Name, out var path) ? LoadFromAssemblyPath(path) : null;
            }
        }
    }
}
