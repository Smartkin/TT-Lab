using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using TT_Lab.Util;

namespace TT_Lab.Tools.Install;

// A tool installed from one pinned archive (a zip or a .tar.gz, checked by its size and SHA-256) into a folder of its own under its root,
// named by its pin so two TT Labs' pins sit side by side (ps2dev/v2.0.0): extracted only through SafeExtraction within the limits given, the
// archive's single top folder stripped when asked, its links kept when asked (symbolic links on Linux, copies on Windows), checked (Check)
// and marked installed last. An asset of none is a tool without a build for this system
internal class PinnedArchiveComponent : ToolComponent
{
    public PinnedArchiveComponent(string id, string name, string description, string pin, PinnedAsset? asset, string folder, ToolRoot root = ToolRoot.User)
    {
        Id = id;
        Name = name;
        Description = description;
        Pin = pin;
        Asset = asset;
        Folder = folder;
        Root = root;
    }

    public override string Id { get; }

    public override string Name { get; }

    public override string Description { get; }

    public override string Pin { get; }

    public PinnedAsset? Asset { get; }

    // Under the root, '/' between its folders
    public string Folder { get; }

    public override ToolRoot Root { get; }

    public override long DownloadBytes => Asset?.Size ?? 0;

    public override long DiskBytes => DiskEstimate ?? DownloadBytes;

    public long? DiskEstimate { get; init; }

    public override IReadOnlyList<string> DependsOn => Dependencies;

    public IReadOnlyList<string> Dependencies { get; init; } = [];

    public bool StripSingleTopFolder { get; init; }

    public LinkPolicy Links { get; init; } = LinkPolicy.Refuse;

    public ExtractionLimits Limits { get; init; } = new(200_000, 8L << 30, 200);

    public string FolderIn(ToolInstallContext context) => Path.Combine(context.FolderOf(Root), Folder.Replace('/', Path.DirectorySeparatorChar));

    public override ToolStatus Status(ToolInstallContext context)
    {
        if (Asset == null)
        {
            return new ToolStatus(ToolState.Missing, $"{Name} has no build for this system");
        }

        var folder = FolderIn(context);
        if (IsInstalled(folder))
        {
            return new ToolStatus(ToolState.Installed, Pin);
        }

        return Directory.Exists(folder) ? new ToolStatus(ToolState.Missing, "An install that didn't finish") : new ToolStatus(ToolState.Missing);
    }

    public override async Task<ToolOutcome> InstallAsync(ToolInstallContext context, CancellationToken cancellationToken)
    {
        var asset = Asset ?? throw new ToolInstallException($"{Name} has no build for this system");
        var folder = FolderIn(context);
        if (IsInstalled(folder) && !context.Reinstall.Contains(Id))
        {
            return ToolOutcome.UpToDate;
        }

        var archive = await context.DownloadAsync(this, asset, cancellationToken);
        try
        {
            context.Report(this, $"Unpacking {asset.Name}");
            ToolFolders.Replace(folder, into =>
            {
                Extract(asset, archive, into, cancellationToken);
                Check(into);
                ToolFolders.WriteMarker(into, new ToolFolders.Marker(Id, Pin, asset.Sha256));
            });
        }
        finally
        {
            ToolDownloads.Delete(archive);
        }

        return ToolOutcome.Installed;
    }

    // What the extracted folder has to have (throwing a ToolInstallException), before it takes the install's place
    protected virtual void Check(string folder)
    {
    }

    private void Extract(PinnedAsset asset, string archive, string into, CancellationToken cancellationToken)
    {
        using var stream = new FileStream(archive, FileMode.Open, FileAccess.Read, FileShare.Read);
        if (asset.Name.EndsWith(".zip", StringComparison.OrdinalIgnoreCase))
        {
            SafeExtraction.ExtractZip(stream, into, Limits, Links, StripSingleTopFolder, cancellationToken);
        }
        else if (asset.Name.EndsWith(".tar.gz", StringComparison.OrdinalIgnoreCase) || asset.Name.EndsWith(".tgz", StringComparison.OrdinalIgnoreCase))
        {
            SafeExtraction.ExtractTarGz(stream, into, Limits, Links, StripSingleTopFolder, cancellationToken);
        }
        else
        {
            throw new ToolInstallException($"{asset.Name} is neither a zip nor a .tar.gz");
        }
    }

    private bool IsInstalled(string folder)
    {
        return ToolFolders.ReadMarker(folder) is { } marker && marker.Component == Id && marker.Pin == Pin &&
               string.Equals(marker.Sha256, Asset?.Sha256, StringComparison.OrdinalIgnoreCase);
    }
}
