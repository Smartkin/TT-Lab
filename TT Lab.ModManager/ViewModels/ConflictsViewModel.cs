using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using TT_Lab.Mods;
using TT_Lab.Mods.Install;

namespace TT_Lab.ModManager.ViewModels;

// A line of the Conflicts tab; a blocking one keeps the mods from being installed together
internal sealed record ConflictLine(string Text, bool IsBlocking);

// The Conflicts tab. Until an install has put the mods the plan has together on the disc, the assets two or more of them change, worked out
// from their packages' entries (their overrides' places); once one has (ModConflicts), every value two mods set and whose applies, the data
// they replace, the changes passed over, the assets of one ID the install gave new IDs, and what keeps them from being installed together:
// chunks at one path
internal sealed class ConflictsViewModel : ViewModelBase
{
    private const string OverridesFolder = "assets/";

    // The assets each package overrides, by its path, length and write time: the plan changes with every mod ticked
    private readonly Dictionary<string, IReadOnlyList<string>> _overridden = new(StringComparer.Ordinal);
    private IReadOnlyList<ConflictLine> _lines = [];
    private string _summary = string.Empty;
    private ModConflictReport? _report;
    private string? _reportOf;

    public IReadOnlyList<ConflictLine> Lines
    {
        get => _lines;
        private set => Set(ref _lines, value);
    }

    public string Summary
    {
        get => _summary;
        private set => Set(ref _summary, value);
    }

    // What an install found of the plan's mods, kept for as long as the plan has the same mods
    public void Show(ModConflictReport report, InstallPlan plan)
    {
        _report = report;
        _reportOf = KeyOf(plan);
        Update(plan);
    }

    public void Update(InstallPlan plan)
    {
        if (_report != null && _reportOf == KeyOf(plan))
        {
            ShowReport(_report);
            return;
        }

        ShowTouched(plan);
    }

    // What keeps them from being installed together first, then what they set over each other's and the assets of one ID given new ones
    private void ShowReport(ModConflictReport report)
    {
        var lines = report.Blocking.Select(line => new ConflictLine(line, true)).Concat(report.Conflicts.Select(conflict => new ConflictLine(conflict.Description, false)))
            .Concat(report.NewIds.Select(given => new ConflictLine(given.Description, false))).ToList();
        Lines = lines;
        Summary = report.Blocks
            ? "These mods can't be installed together:"
            : report.Conflicts.Count == 0 && report.NewIds.Count == 0 ? "The mods change nothing of each other's." : "What the mods do to each other, the last in the load order winning:";
    }

    // The assets more than one mod overrides, by their places in the packages: where they set the same values the later one's apply
    private void ShowTouched(InstallPlan plan)
    {
        var touched = new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase);
        foreach (var mod in plan.Mods)
        {
            foreach (var asset in OverriddenAssets(mod))
            {
                if (!touched.TryGetValue(asset, out var mods))
                {
                    mods = [];
                    touched[asset] = mods;
                }

                mods.Add(mod.Manifest.Name);
            }
        }

        var shared = touched.Where(pair => pair.Value.Count > 1).OrderBy(pair => pair.Key, StringComparer.Ordinal).ToList();
        Lines = shared.Select(pair => new ConflictLine($"{string.Join(" and ", pair.Value)} change {pair.Key}", false)).ToList();
        Summary = plan.Mods.Count < 2 ? string.Empty
            : shared.Count == 0 ? "The mods change none of the same assets."
            : "The mods change the same assets: where they set the same values, the last in the load order wins. Building the image tells which values.";
    }

    // The assets a mod overrides: its own package's overrides are under its package's name of the asset's (assets/<id>/<package>/...)
    private IReadOnlyList<string> OverriddenAssets(PlannedMod mod)
    {
        var key = $"{mod.Source.Path}|{mod.Source.Length}|{mod.Source.LastWriteTimeUtc.Ticks}";
        if (!_overridden.TryGetValue(key, out var assets))
        {
            assets = ReadOverriddenAssets(mod);
            _overridden[key] = assets;
        }

        return assets;
    }

    private static IReadOnlyList<string> ReadOverriddenAssets(PlannedMod mod)
    {
        IReadOnlyList<string> entries;
        try
        {
            using var package = ModPackage.Open(mod.Source.Path);
            entries = package.Entries;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            Log.WriteLine($"{mod.Source.Path} couldn't be read for what it changes: {exception.Message}", Log.LogType.Warning);
            return [];
        }

        var layer = $"{OverridesFolder}{mod.Id}/";
        return entries.Where(entry => entry.StartsWith(layer, StringComparison.Ordinal) && entry.EndsWith(".override", StringComparison.OrdinalIgnoreCase))
            .Select(entry => entry[layer.Length..^".override".Length]).ToList();
    }

    private static string KeyOf(InstallPlan plan) => string.Join("|", plan.Mods.Select(mod => $"{mod.Id}@{mod.Version}@{mod.Source.Path}"));
}
