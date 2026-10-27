using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Reactive.Disposables;
using System.Threading;
using TT_Lab.Assets.Code.Resolvers;
using Twinsanity.AgentLab;
using Twinsanity.AgentLab.Resolvers.Decompiler;
using Twinsanity.AgentLab.Resolvers.Interfaces;
using Twinsanity.TwinsanityInterchange.Common.AgentLab;
using Twinsanity.TwinsanityInterchange.Interfaces.Items.RM.Code.AgentLab;

namespace TT_Lab.Assets.Code;

/// <summary>
/// The game's scripts as a project keeps them: a behaviour graph, a command sequence or an object's command pack decompiled with their
/// references written the way their asset's script refers to them (<see cref="ScriptReferences"/>), a value nothing has as its number. What
/// a project's creation decompiled to numbers is told once it's done (<see cref="Collect"/>)
/// </summary>
internal static class ScriptDecompiler
{
    private static readonly AsyncLocal<UnresolvedReport?> Report = new();

    /// <summary>
    /// The script of the item for the requester's asset
    /// </summary>
    /// <param name="requester">The script's asset, the object for its command pack</param>
    /// <param name="item">A behaviour graph, a command sequence or a command pack</param>
    /// <param name="starter">A graph's starter, the item before it in the game's files</param>
    /// <param name="ownGraphs">The graph of each ID the script's chunk has, what its states run before what the requester finds of the ID: a
    /// graph being unpacked, whose chunk's graph of an ID the game reuses can be another chunk's variant</param>
    public static string Decompile(IAsset requester, ITwinAgentLab item, TwinBehaviourStarter? starter = null, Func<UInt32, LabURI?>? ownGraphs = null)
    {
        var references = new LabReferenceResolver(requester, ownGraphs);
        // An assigner's index is an instance's RefListIndex, not an object, so nothing gets resolved for it
        IResolver resolver = item is ITwinBehaviourGraph ? new DefaultGraphResolver(new DefaultStarterResolver(starter, null), references) : references;
        var script = AgentLabDecompiler.Decompile(item, resolver);
        var unresolved = references.Unresolved;
        if (unresolved.Count > 0 && Report.Value is { } report)
        {
            report.Add(requester, script, item is ITwinBehaviourCommandPack, unresolved);
        }

        return script;
    }

    /// <summary>
    /// Keeps what the scripts decompiled on this flow (the tasks it starts included) wrote as numbers until it's disposed, which logs a
    /// warning per kind with their counts and a Debug line per reference (its script, line and value)
    /// </summary>
    internal static IDisposable Collect()
    {
        var previous = Report.Value;
        var report = new UnresolvedReport();
        Report.Value = report;
        return Disposable.Create(() =>
        {
            Report.Value = previous;
            report.Log();
        });
    }

    private sealed class UnresolvedReport
    {
        private readonly ConcurrentQueue<(string Script, int Line, string Owner, AgentLabReferenceKind Kind, long Value)> _references = new();

        public void Add(IAsset requester, string script, bool commandsOnly, IReadOnlyList<UnresolvedReference> unresolved)
        {
            // Where each one is written: the numbers of what the script refers to of the kind and value, the next one each time
            var sites = AgentLabReferences.Find(script, TT_Lab.Project.Project.GetActionDefinitionsFile(requester), commandsOnly)
                .Where(site => site.Form == AgentLabReferenceForm.Number).ToList();
            foreach (var reference in unresolved)
            {
                var site = sites.FirstOrDefault(site => site.Kind == reference.Kind && AgentLabReferenceDef.TryParseValue(site.Text, out var number) && number == reference.Value);
                if (site != null)
                {
                    sites.Remove(site);
                }

                var line = site == null ? 0 : script.AsSpan(0, Math.Min(site.Span.Start, script.Length)).Count('\n') + 1;
                _references.Enqueue((requester.Alias, line, site?.Owner ?? "?", reference.Kind, reference.Value));
            }
        }

        public void Log()
        {
            var references = _references.ToList();
            foreach (var group in references.GroupBy(reference => reference.Kind).OrderBy(group => group.Key))
            {
                var count = group.Count();
                TT_Lab.Log.WriteLine($"The game's scripts refer to {count} {(count == 1 ? Singular(group.Key) : Singular(group.Key) + "s")} nothing has: written as numbers, the log file has each",
                    TT_Lab.Log.LogType.Warning);
            }

            foreach (var (script, line, owner, kind, value) in references.OrderBy(reference => reference.Script, StringComparer.Ordinal).ThenBy(reference => reference.Line))
            {
                TT_Lab.Log.WriteLine($"{script}:{line}: {owner} refers to {ScriptReferences.Noun(kind)} {value}, which nothing has", TT_Lab.Log.LogType.Debug);
            }
        }

        private static string Singular(AgentLabReferenceKind kind) => kind == AgentLabReferenceKind.Behaviour ? "child behaviour" : ScriptReferences.Noun(kind);
    }
}
