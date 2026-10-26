using System;
using System.Collections.Generic;
using System.Collections.Concurrent;
using System.IO;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using TestPlugin.Dependency;
using TT_Lab.Assets;
using TT_Lab.Assets.Factory;
using TT_Lab.Assets.Importing;
using TT_Lab.Assets.Raw;
using TT_Lab.Attributes;
using TT_Lab.Plugins;
using TT_Lab.Project.Build;
using TT_Lab.Project.Links;

namespace TestPlugin.Core;

// The test plugin's entry points: the tests stage it with plugin.json naming one or another

// What a plugin does: registers what it adds, reads its own dependency, keeps settings and follows the projects
public sealed class GoodCore : ICorePlugin
{
    public static string? DependencySays { get; private set; }

    public static int ProjectsOpened { get; private set; }

    public static int ProjectsClosed { get; private set; }

    public static CorePluginContext? Context { get; private set; }

    public void Register(CorePluginContext context)
    {
        Context = context;
        DependencySays = DependencyInfo.Describe();
        context.Settings.Set("loads", context.Settings.Get<int>("loads") + 1);
        LinkExtractors.Register($"{context.Plugin.Id}/notes", new NothingExtractor());
        LinkExtractors.Register($"{context.Plugin.Id}/links", new LinkListExtractor($"{context.Plugin.Id}/links"));
        LinkExtractors.Register($"{context.Plugin.Id}/frozen", new FrozenListExtractor($"{context.Plugin.Id}/frozen"));
        BuildSteps.Register(new NotesStep(context.Plugin.Id));
        AssetImporters.Register(new NoteTextImporter(context.Plugin.Id));
        AssetExporters.Register(new NoteTextExporter(context.Plugin.Id));
        RawItemFormats.Register(new NoteTextFormat(context.Plugin.Id));
        context.ProjectOpened += _ => ProjectsOpened++;
        context.ProjectClosing += _ => ProjectsClosed++;
    }
}

// Registers, then fails: what it registered is taken back
public sealed class ThrowingCore : ICorePlugin
{
    public void Register(CorePluginContext context)
    {
        LinkExtractors.Register($"{context.Plugin.Id}/throwing", new NothingExtractor());
        AssetImporters.Register(new NoteTextImporter(context.Plugin.Id));
        RawItemFormats.Register(new NoteTextFormat(context.Plugin.Id));
        throw new InvalidOperationException("Not today");
    }
}

// Tries to take a key TT Lab has, then registers one of its own
public sealed class RegistersTtLabKey : ICorePlugin
{
    public void Register(CorePluginContext context)
    {
        LinkExtractors.Register(LinkExtractors.Metadata, new NothingExtractor());
        LinkExtractors.Register($"{context.Plugin.Id}/own", new NothingExtractor());
    }
}

// Registers what another plugin registered first
public sealed class TakesTestsCoresKey : ICorePlugin
{
    public void Register(CorePluginContext context)
    {
        LinkExtractors.Register("tests.core/notes", new NothingExtractor());
    }
}

// Registers a key every plugin of this entry registers: the first of them by ID keeps it
public sealed class RegistersSharedKey : ICorePlugin
{
    public void Register(CorePluginContext context)
    {
        LinkExtractors.Register("tests.shared/key", new NothingExtractor());
    }
}

// Does nothing, loading it touches nothing of its dependency
public sealed class QuietCore : ICorePlugin
{
    public void Register(CorePluginContext context)
    {
    }
}

internal sealed class NothingExtractor : ILinkExtractor
{
    public bool Reads(LinkHolder holder) => false;

    public void Extract(LinkHolder holder, LinkSink sink)
    {
    }

    public IEnumerable<LinkLocation> Locate(LinkHolder holder) => [];
}

// A build step: what it was told, in order, with what it was handed, a hook to fail in, a fingerprint of a chunk and a file to write into the
// image's tree when the tests set them
public sealed class NotesStep(string pluginId) : BuildStep
{
    public static ConcurrentQueue<string> Calls { get; } = new();

    // The run, chunk or image of every call
    public static ConcurrentQueue<object> Contexts { get; } = new();

    public static string? FailIn { get; set; }

    public static ConcurrentDictionary<string, string> ChunkFingerprints { get; } = new();

    public static string? WritesInImage { get; set; }

    public override string Id => $"{pluginId}/notes";

    public override string Name => "Notes";

    public override void Starting(BuildRun run) => Called($"Starting {run.Platform}", run);

    public override void ChunkResolved(ChunkBuild chunk) => Called($"ChunkResolved {chunk.Chunk.Alias}", chunk);

    public override string? ChunkFingerprint(LevelChunk chunk, TT_Lab.Project.Project.GamePlatform platform) => ChunkFingerprints.GetValueOrDefault(chunk.Alias);

    public override void FilesWritten(BuildRun run) => Called("FilesWritten", run);

    public override void ImageStaging(ImageRun run)
    {
        Called($"ImageStaging {run.Platform}", run);
        if (WritesInImage != null)
        {
            run.WriteFile(WritesInImage, stream => stream.Write("note"u8));
        }
    }

    public override void Finished(BuildRun run, bool succeeded) => Called($"Finished {succeeded}", run);

    private static void Called(string call, object context)
    {
        Calls.Enqueue(call);
        Contexts.Enqueue(context);
        if (FailIn != null && call.StartsWith(FailIn))
        {
            throw new InvalidOperationException($"{call} failed on purpose");
        }
    }
}

// A text file as a note, the note's text as one
public sealed class NoteTextImporter(string pluginId) : AssetImporter
{
    public override string Id => $"{pluginId}/note-text";

    public override string Name => "Note text";

    public override IReadOnlyList<string> Extensions { get; } = [".txt"];

    public override Type AssetType => typeof(TestNote);

    public override bool CanCreate => true;

    public override bool CanReplace => true;

    public override async Task CreateAsync(ImportCreation creation, CancellationToken cancellationToken)
    {
        creation.Asset.SetData(new TestNoteData(creation.Asset) { Text = await File.ReadAllTextAsync(creation.File, cancellationToken) });
    }

    public override async Task ReplaceAsync(IAsset asset, string file, CancellationToken cancellationToken)
    {
        asset.SetData(new TestNoteData(asset) { Text = await File.ReadAllTextAsync(file, cancellationToken) });
        asset.Serialize(SerializationFlags.SaveData | SerializationFlags.PreserveData);
    }
}

public sealed class NoteTextExporter(string pluginId) : AssetExporter
{
    public override string Id => $"{pluginId}/note-text";

    public override string Name => "Note text";

    public override string Extension => ".txt";

    public override bool AppliesTo(IAsset asset) => asset is TestNote;

    public override Task ExportAsync(IAsset asset, string file, CancellationToken cancellationToken)
    {
        return File.WriteAllTextAsync(file, asset.GetData<TestNoteData>().Text, cancellationToken);
    }
}

// The scenery's unused item 3, where notes go (TestNote), read as a note's text: what a raw item of the slot shows in the inspector
public sealed class NoteTextFormat(string pluginId) : RawItemFormat
{
    public override string Id => $"{pluginId}/note-text";

    public override string Name => "Note text";

    public override bool Reads(ChunkSlot slot, TT_Lab.Project.Project.GamePlatform platform) =>
        slot == ChunkSlot.SceneryUnused(Twinsanity.TwinsanityInterchange.Enumerations.Constants.SCENERY_UNUSED_3_ITEM);

    public override object Decode(ReadOnlySpan<byte> bytes, TT_Lab.Project.Project.GamePlatform platform) => new NoteText { Text = Encoding.UTF8.GetString(bytes) };

    public override byte[] Encode(object model, TT_Lab.Project.Project.GamePlatform platform) => Encoding.UTF8.GetBytes(((NoteText)model).Text);
}

public sealed class NoteText
{
    [Editable]
    public string Text { get; set; } = string.Empty;
}
