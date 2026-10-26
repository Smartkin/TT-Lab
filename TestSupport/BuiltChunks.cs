using System.Collections.Concurrent;
using TT_Lab.Assets;
using TT_Lab.Tools.Pcsx2;

namespace TT_Lab.Tests.Support;

/// <summary>
/// Which chunks a build built: the ones its log doesn't say it kept as the last build left them
/// </summary>
public static class BuiltChunks
{
    /// <summary>
    /// The aliases of the chunks the build built, in the chunks' order
    /// </summary>
    public static List<string> Of(IReadOnlyCollection<LevelChunk> chunks, Action build)
    {
        var kept = new ConcurrentQueue<string>();
        void Listen(string line, Log.LogType type)
        {
            foreach (var chunk in chunks.Where(chunk => line.EndsWith($"{chunk.Alias} didn't change since the last build, keeping it", StringComparison.Ordinal)))
            {
                kept.Enqueue(chunk.Alias);
            }
        }

        Log.LineWritten += Listen;
        try
        {
            build();
        }
        finally
        {
            Log.LineWritten -= Listen;
        }

        return chunks.Select(chunk => chunk.Alias).Except(kept).ToList();
    }

    /// <summary>
    /// The aliases of the chunks Play built, its build of the chunks with the version's default chunk and startup files
    /// (Pcsx2Service.BuildChunks): of the chunks, or of the ones watched (the default chunk among them)
    /// </summary>
    public static List<string> Playing(TT_Lab.Project.Project project, IReadOnlyList<LevelChunk> chunks, IReadOnlyCollection<LevelChunk>? watched = null)
    {
        return Of(watched ?? chunks, () => Pcsx2Service.BuildChunks(project, chunks));
    }

    /// <summary>
    /// The aliases of the chunks built one after another the way building a chunk on its own does (Project.PackChunk)
    /// </summary>
    public static List<string> Packing(TT_Lab.Project.Project project, params LevelChunk[] chunks)
    {
        return Of(chunks, () =>
        {
            foreach (var chunk in chunks)
            {
                project.PackChunk(chunk.URI);
            }
        });
    }
}
