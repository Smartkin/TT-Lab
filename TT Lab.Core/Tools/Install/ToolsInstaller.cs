using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using TT_Lab.Util;

namespace TT_Lab.Tools.Install;

internal sealed record ToolInstallResult(ToolComponent Component, ToolOutcome Outcome, string? Detail = null);

internal sealed record ToolInstallReport(IReadOnlyList<ToolInstallResult> Results)
{
    // Every component installed or up to date
    public bool Succeeded => Results.All(result => result.Outcome is ToolOutcome.Installed or ToolOutcome.UpToDate);
}

// Installs components one at a time, the ones they need first: each with its root's lock held (a file every TT Lab of the user takes, two of
// them installing at once wait for each other), a failure stopping the components needing it while the others go on, every outcome logged
internal static class ToolsInstaller
{
    public static async Task<ToolInstallReport> InstallAsync(IReadOnlyList<ToolComponent> components, ToolInstallContext context, CancellationToken cancellationToken)
    {
        var results = new List<ToolInstallResult>();
        var notInstalled = new HashSet<string>(StringComparer.Ordinal);
        foreach (var component in InDependencyOrder(components))
        {
            if (cancellationToken.IsCancellationRequested)
            {
                results.Add(new ToolInstallResult(component, ToolOutcome.Cancelled));
                notInstalled.Add(component.Id);
                continue;
            }

            var missing = component.DependsOn.FirstOrDefault(id => notInstalled.Contains(id) || components.All(other => other.Id != id) && !IsInstalled(id, context));
            if (missing != null)
            {
                var why = $"it needs {NameOf(missing, components)}, which isn't installed";
                Log.WriteLine($"{component.Name} isn't installed: {why}", Log.LogType.Warning);
                results.Add(new ToolInstallResult(component, ToolOutcome.NotRun, why));
                notInstalled.Add(component.Id);
                continue;
            }

            try
            {
                using (await LockAsync(component, context, cancellationToken))
                {
                    context.Report(component, $"Installing {component.Name}");
                    var outcome = await component.InstallAsync(context, cancellationToken);
                    results.Add(new ToolInstallResult(component, outcome));
                    Log.WriteLine(outcome == ToolOutcome.UpToDate ? $"{component.Name} is up to date" : $"Installed {component.Name} ({component.Status(context).Detail ?? component.Pin})");
                }
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                results.Add(new ToolInstallResult(component, ToolOutcome.Cancelled));
                notInstalled.Add(component.Id);
                Log.WriteLine($"Installing {component.Name} was cancelled", Log.LogType.Warning);
            }
            catch (Exception exception)
            {
                results.Add(new ToolInstallResult(component, ToolOutcome.Failed, exception.Message));
                notInstalled.Add(component.Id);
                Log.WriteLine($"Couldn't install {component.Name}: {exception.Message}", Log.LogType.Error);
            }
        }

        return new ToolInstallReport(results);
    }

    // The components after the ones of the list they need, otherwise in the list's order
    internal static List<ToolComponent> InDependencyOrder(IReadOnlyList<ToolComponent> components)
    {
        var byId = components.ToDictionary(component => component.Id, StringComparer.Ordinal);
        var ordered = new List<ToolComponent>();
        var placed = new HashSet<string>(StringComparer.Ordinal);
        var placing = new HashSet<string>(StringComparer.Ordinal);

        void Place(ToolComponent component)
        {
            if (placed.Contains(component.Id))
            {
                return;
            }

            if (!placing.Add(component.Id))
            {
                throw new ArgumentException($"{component.Name} needs itself through the components it needs", nameof(components));
            }

            foreach (var dependency in component.DependsOn.Where(byId.ContainsKey))
            {
                Place(byId[dependency]);
            }

            placing.Remove(component.Id);
            placed.Add(component.Id);
            ordered.Add(component);
        }

        foreach (var component in components)
        {
            Place(component);
        }

        return ordered;
    }

    private static async Task<FileLock> LockAsync(ToolComponent component, ToolInstallContext context, CancellationToken cancellationToken)
    {
        var lockFile = Path.Combine(context.FolderOf(component.Root), ToolInstallContext.LockFileName);
        if (FileLock.TryAcquire(lockFile) is { } acquired)
        {
            return acquired;
        }

        context.Report(component, "Waiting for another TT Lab installing the tools");
        return await FileLock.AcquireAsync(lockFile, Timeout.InfiniteTimeSpan, cancellationToken);
    }

    private static bool IsInstalled(string id, ToolInstallContext context)
    {
        return ToolComponents.Find(id)?.Status(context).State is ToolState.Installed or ToolState.Overridden;
    }

    private static string NameOf(string id, IReadOnlyList<ToolComponent> components)
    {
        return components.FirstOrDefault(component => component.Id == id)?.Name ?? ToolComponents.Find(id)?.Name ?? id;
    }
}
