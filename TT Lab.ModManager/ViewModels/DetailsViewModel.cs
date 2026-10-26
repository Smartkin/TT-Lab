using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Avalonia.Media.Imaging;
using TT_Lab.Mods;
using TT_Lab.Mods.Install;

namespace TT_Lab.ModManager.ViewModels;

// The Details tab of a library row: what its manifest says (the version the install takes), its dependencies and their state, the releases
// it installs on, its plugins and engine changes, what it has of each version, and its preview; a file that isn't a mod says why. The preview
// is read once, what the plan says of the mod again whenever it changes
internal sealed class DetailsViewModel : ViewModelBase, IDisposable
{
    private const long MostPreviewBytes = 8 << 20;

    private IReadOnlyList<string> _lines = [];
    private string? _problem;

    public DetailsViewModel(LibraryMod mod, ModManagerModel model)
    {
        Mod = mod;
        Title = mod.Manifest == null ? mod.FileName : $"{mod.Manifest.Name} {mod.Manifest.Version}";
        Description = mod.Manifest?.Description;
        Preview = ReadPreview(mod);
        Update(model);
    }

    public LibraryMod Mod { get; }

    public string Title { get; }

    public string? Description { get; }

    public IReadOnlyList<string> Lines
    {
        get => _lines;
        private set => Set(ref _lines, value);
    }

    public string? Problem
    {
        get => _problem;
        private set => Set(ref _problem, value);
    }

    public Bitmap? Preview { get; }

    public void Dispose() => Preview?.Dispose();

    internal void Update(ModManagerModel model)
    {
        if (Mod.Manifest is not { } manifest)
        {
            Problem = Mod.Problem;
            Lines = [$"File: {Mod.Path}"];
            return;
        }

        var lines = new List<string>
        {
            $"ID: {manifest.Id}",
            $"Authors: {(manifest.Authors.Count == 0 ? "not given" : string.Join(", ", manifest.Authors))}",
            $"Installs on: {Compatibility.Needs(manifest)}",
            $"Exported with TT Lab {manifest.TtLab} on {manifest.Exported.UtcDateTime:yyyy-MM-dd}",
            $"File: {Mod.Path}"
        };
        foreach (var dependency in manifest.Dependencies)
        {
            lines.Add($"Needs {dependency.Id} {dependency.Range}: {DependencyState(dependency, model)}");
        }

        lines.AddRange(manifest.Plugins.Select(plugin => $"Carries the plugin {plugin.Id} {plugin.Version}"));
        if (manifest.Engine is { } engine)
        {
            lines.Add($"Changes the game's engine (made on the decomp's {engine.BaseCommit[..Math.Min(10, engine.BaseCommit.Length)]}" +
                      (engine.BasedOn == null ? ")" : $", built on {engine.BasedOn.Id} {engine.BasedOn.Version}'s)"));
        }

        foreach (var (platform, contents) in manifest.Contents)
        {
            lines.Add($"{platform}: {contents.Overrides} changed and {contents.NewAssets} new assets" +
                      (contents.Chunks.Count == 0 ? "" : $", in {string.Join(", ", contents.Chunks)}"));
        }

        Lines = lines;
        var problems = model.Plan.ProblemsOf(manifest.Id).Select(problem => problem.Message).ToList();
        if (Compatibility.WhyNot(manifest) is { } incompatible)
        {
            problems.Insert(0, incompatible);
        }

        Problem = problems.Count == 0 ? null : string.Join("\n", problems.Distinct());
    }

    private static string DependencyState(ModDependency dependency, ModManagerModel model)
    {
        if (model.Plan.Find(dependency.Id) is { } planned)
        {
            return $"{planned.Manifest.Name} {planned.Version} is installed with it";
        }

        var versions = model.Library.VersionsOf(dependency.Id);
        return versions.Count == 0 ? "the library doesn't have it" : $"the library has {string.Join(", ", versions.Select(version => version.Version))}";
    }

    private static Bitmap? ReadPreview(LibraryMod mod)
    {
        if (mod.Manifest?.Preview == null)
        {
            return null;
        }

        try
        {
            using var package = ModPackage.Open(mod.Path);
            using var bytes = new MemoryStream(package.ReadEntry(ModPackageLayout.PreviewEntry, MostPreviewBytes));
            return new Bitmap(bytes);
        }
        catch (Exception exception)
        {
            // A picture Skia can't read is no reason to stop showing the mod
            Log.WriteLine($"{mod.FileName}'s preview couldn't be read: {exception.Message}", Log.LogType.Debug);
            return null;
        }
    }
}
