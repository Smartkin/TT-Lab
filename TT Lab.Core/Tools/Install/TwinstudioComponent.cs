using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using TT_Lab.Assets;
using TT_Lab.Util;

namespace TT_Lab.Tools.Install;

// A twinstudio tool (twinmusic, twinpss) in its folder next to the executable, where CI puts it and ExternalTools finds it: the latest
// release's zip for this system, its size and SHA-256 the ones GitHub gives for the release's asset (a release without them is refused), the
// release's tag its pin. Up to date while the folder's marker has the latest release's tag and the zip's hash
internal sealed class TwinstudioComponent : ToolComponent
{
    public const string LatestReleaseUrl = "https://api.github.com/repos/Smartkin/twinstudio/releases/latest";

    private const long MostReleaseBytes = 4 << 20;

    private TwinstudioComponent(DiscFileTool tool)
    {
        Tool = tool;
    }

    public static TwinstudioComponent Music { get; } = new(DiscFileTool.Music);

    public static TwinstudioComponent Video { get; } = new(DiscFileTool.Video);

    public static IReadOnlyList<TwinstudioComponent> All { get; } = [Music, Video];

    // A tool's zip is a bare executable with a resources folder
    internal static ExtractionLimits Limits { get; } = new(10_000, 1L << 30, 200);

    public DiscFileTool Tool { get; }

    public override string Id => ExternalTools.ToolName(Tool);

    public override string Name => ExternalTools.ToolName(Tool);

    public override string Description => Tool == DiscFileTool.Music ? "twinstudio's tool for the MH/MB music archives" : "twinstudio's tool for the PSS videos";

    public override string Pin => "latest";

    // Of the 0.1.3 release's zips
    public override long DownloadBytes => (Tool, OperatingSystem.IsWindows()) switch
    {
        (DiscFileTool.Music, true) => 726_033,
        (DiscFileTool.Music, false) => 1_873_660,
        (_, true) => 10_491_287,
        _ => 43_416_114
    };

    public override long DiskBytes => DownloadBytes * 2;

    public override ToolRoot Root => ToolRoot.Executable;

    public override ToolStatus Status(ToolInstallContext context)
    {
        if (ExternalTools.ReleaseAssetName(Tool) == null)
        {
            return new ToolStatus(ToolState.Missing, "twinstudio has no build of it for this system");
        }

        var folder = FolderIn(context);
        if (FindExecutable(folder) == null)
        {
            return new ToolStatus(ToolState.Missing);
        }

        return new ToolStatus(ToolState.Installed, ToolFolders.ReadMarker(folder) is { } marker ? $"twinstudio {marker.Pin}" : "Shipped with TT Lab");
    }

    public override async Task<ToolOutcome> InstallAsync(ToolInstallContext context, CancellationToken cancellationToken)
    {
        var assetName = ExternalTools.ReleaseAssetName(Tool) ?? throw new ToolInstallException($"twinstudio has no {Name} for this system, get one from {ExternalTools.ReleasesUrl}");
        context.Report(this, "Asking GitHub for twinstudio's latest release");
        var (tag, asset) = await LatestAsync(context.Http, assetName, cancellationToken);
        var folder = FolderIn(context);
        if (!context.Reinstall.Contains(Id) && FindExecutable(folder) != null && ToolFolders.ReadMarker(folder) is { } marker && marker.Component == Id &&
            marker.Pin == tag && string.Equals(marker.Sha256, asset.Sha256, StringComparison.OrdinalIgnoreCase))
        {
            return ToolOutcome.UpToDate;
        }

        var zip = await context.DownloadAsync(this, asset, cancellationToken);
        try
        {
            context.Report(this, $"Unpacking {asset.Name}");
            using var stream = new FileStream(zip, FileMode.Open, FileAccess.Read, FileShare.Read);
            ToolFolders.Replace(folder, into =>
            {
                Unpack(Tool, stream, into, cancellationToken);
                ToolFolders.WriteMarker(into, new ToolFolders.Marker(Id, tag, asset.Sha256));
            });
        }
        finally
        {
            ToolDownloads.Delete(zip);
        }

        return ToolOutcome.Installed;
    }

    // A release zip into a folder that isn't there yet: its executable has to be in it, and is made runnable (zips made on Windows have no
    // modes)
    internal static void Unpack(DiscFileTool tool, Stream zip, string into, CancellationToken cancellationToken = default)
    {
        SafeExtraction.ExtractZip(zip, into, Limits, LinkPolicy.Refuse, false, cancellationToken);
        var executable = FindExecutable(tool, into) ?? throw new ToolInstallException($"The zip has no {ExternalTools.ToolName(tool)} executable");
        if (!OperatingSystem.IsWindows())
        {
            File.SetUnixFileMode(executable, File.GetUnixFileMode(executable) | UnixFileMode.UserExecute | UnixFileMode.GroupExecute | UnixFileMode.OtherExecute);
        }
    }

    private string FolderIn(ToolInstallContext context) => Path.Combine(context.ExecutableRoot, Name);

    private string? FindExecutable(string folder) => FindExecutable(Tool, folder);

    private static string? FindExecutable(DiscFileTool tool, string folder)
    {
        var name = ExternalTools.ToolName(tool);
        string[] candidates = OperatingSystem.IsWindows() ? [$"{name}.exe"] : [name, $"{name}.exe"];
        return candidates.Select(candidate => Path.Combine(folder, candidate)).FirstOrDefault(File.Exists);
    }

    // The latest release's tag and the asset's address, size and SHA-256 (its digest, "sha256:...")
    private static async Task<(string Tag, PinnedAsset Asset)> LatestAsync(HttpClient http, string assetName, CancellationToken cancellationToken)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, LatestReleaseUrl);
        request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/vnd.github+json"));
        using var response = await http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cancellationToken);
        response.EnsureSuccessStatusCode();
        await using var content = await response.Content.ReadAsStreamAsync(cancellationToken);
        using var bounded = new MemoryStream();
        var buffer = new byte[1 << 14];
        int read;
        while ((read = await content.ReadAsync(buffer, cancellationToken)) > 0)
        {
            if (bounded.Length + read > MostReleaseBytes)
            {
                throw new ToolInstallException("GitHub's answer about twinstudio's latest release is longer than a release's");
            }

            bounded.Write(buffer, 0, read);
        }

        try
        {
            using var release = JsonDocument.Parse(bounded.ToArray());
            var tag = release.RootElement.GetProperty("tag_name").GetString() ?? throw new ToolInstallException("twinstudio's latest release has no tag");
            foreach (var asset in release.RootElement.GetProperty("assets").EnumerateArray())
            {
                if (asset.GetProperty("name").GetString() != assetName)
                {
                    continue;
                }

                var digest = asset.TryGetProperty("digest", out var value) && value.ValueKind == JsonValueKind.String ? value.GetString()! : string.Empty;
                if (!digest.StartsWith("sha256:", StringComparison.Ordinal) || digest.Length != 7 + 64 || !digest[7..].All(Uri.IsHexDigit))
                {
                    throw new ToolInstallException($"twinstudio {tag} gives no SHA-256 of {assetName}, which TT Lab checks every download by");
                }

                return (tag, new PinnedAsset(assetName, asset.GetProperty("browser_download_url").GetString()!, asset.GetProperty("size").GetInt64(), digest[7..].ToLowerInvariant()));
            }

            throw new ToolInstallException($"twinstudio {tag} has no {assetName}");
        }
        catch (Exception exception) when (exception is JsonException or KeyNotFoundException or InvalidOperationException or FormatException)
        {
            throw new ToolInstallException($"GitHub's answer about twinstudio's latest release doesn't read: {exception.Message}", exception);
        }
    }
}
