using System;
using System.Collections.Generic;
using System.IO;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using TT_Lab.Util;

namespace TT_Lab.Tools.Install;

internal enum ToolOutcome
{
    Installed,
    UpToDate,
    Failed,
    // A component it needs wasn't installed
    NotRun,
    Cancelled
}

// What an install is at: the component, the step and how far along it is (none when that can't be told)
internal sealed record ToolInstallProgress(string Component, string Step, double? Fraction);

// A tool that couldn't be installed, and why
internal sealed class ToolInstallException : Exception
{
    public ToolInstallException(string message, Exception? inner = null) : base(message, inner)
    {
    }
}

// Where tools go and how they're fetched: the user's tools root and the one next to the executable, the HTTP client (User-Agent TT-Lab, the
// handler a test seam), the progress told and the components to install again even when they're up to date
internal sealed class ToolInstallContext : IDisposable
{
    public const string LockFileName = ".tt-lab-install.lock";
    public const string DownloadsFolder = "downloads";

    public ToolInstallContext(string userRoot, string executableRoot, HttpMessageHandler? handler = null, IProgress<ToolInstallProgress>? progress = null)
    {
        UserRoot = Path.GetFullPath(userRoot);
        ExecutableRoot = Path.GetFullPath(executableRoot);
        Progress = progress;
        Http = handler == null ? new HttpClient() : new HttpClient(handler, false);
        Http.DefaultRequestHeaders.UserAgent.ParseAdd("TT-Lab");
    }

    // The test seam: a handler of the tests' in place of the network
    internal static Func<HttpMessageHandler>? HttpHandler { get; set; }

    // UserFolders.Tools and ExternalTools' folder next to the executable
    public static ToolInstallContext Default(IProgress<ToolInstallProgress>? progress = null, IReadOnlySet<string>? reinstall = null)
    {
        return new ToolInstallContext(UserFolders.Tools, ExternalTools.ToolsFolder, HttpHandler?.Invoke(), progress)
        {
            Reinstall = reinstall ?? new HashSet<string>()
        };
    }

    public string UserRoot { get; }

    public string ExecutableRoot { get; }

    public HttpClient Http { get; }

    public IProgress<ToolInstallProgress>? Progress { get; }

    // Component IDs installed again even when they're what's installed
    public IReadOnlySet<string> Reinstall { get; init; } = new HashSet<string>();

    // Between a download's tries
    public TimeSpan RetryDelay { get; init; } = TimeSpan.FromSeconds(2);

    public string FolderOf(ToolRoot root) => root == ToolRoot.User ? UserRoot : ExecutableRoot;

    public void Report(ToolComponent component, string step, double? fraction = null)
    {
        Progress?.Report(new ToolInstallProgress(component.Name, step, fraction));
    }

    // The asset downloaded into the root's downloads folder and checked by its size and SHA-256
    public Task<string> DownloadAsync(ToolComponent component, PinnedAsset asset, CancellationToken cancellationToken)
    {
        return ToolDownloads.DownloadAsync(asset, Path.Combine(FolderOf(component.Root), DownloadsFolder), Http, RetryDelay,
            fraction => Report(component, $"Downloading {asset.Name}", fraction), cancellationToken);
    }

    public void Dispose()
    {
        Http.Dispose();
    }
}
