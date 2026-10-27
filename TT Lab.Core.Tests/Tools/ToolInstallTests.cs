using System.Diagnostics;
using System.Net;
using System.Security.Cryptography;
using TT_Lab.Assets;
using TT_Lab.Tests.Support;
using TT_Lab.Tests.Util;
using TT_Lab.Tools;
using TT_Lab.Tools.Install;
using TT_Lab.Util;

namespace TT_Lab.Tests.Tools;

public sealed class ToolInstallTests : IDisposable
{
    private readonly string _folder = Path.Combine(Path.GetTempPath(), "TT Lab Tests", Guid.NewGuid().ToString("N"));
    private readonly FakeHttp _http = new();
    private readonly List<ToolInstallProgress> _progress = [];

    public ToolInstallTests()
    {
        Directory.CreateDirectory(_folder);
    }

    private string UserRoot => Path.Combine(_folder, "user");

    private string ExecutableRoot => Path.Combine(_folder, "exe");

    public void Dispose()
    {
        _http.Dispose();
        ToolFolders.DeleteTree(_folder);
    }

    private ToolInstallContext Context(params string[] reinstall)
    {
        return new ToolInstallContext(UserRoot, ExecutableRoot, _http, new Synchronous(_progress.Add)) { RetryDelay = TimeSpan.Zero, Reinstall = reinstall.ToHashSet() };
    }

    // A made-up tool: a folder with a program, a link to it and a mode of its own
    private static byte[] ToolArchive(string program = "#!/bin/sh\n")
    {
        return TestArchives.TarGz(
            TestArchives.Folder("tool/"),
            TestArchives.Text("tool/bin/run", program, (UnixFileMode)0x1ED),
            TestArchives.Link("tool/bin/link", "run"),
            TestArchives.Text("tool/share/readme.txt", "made up")).ToArray();
    }

    private PinnedArchiveComponent Component(string id, byte[] archive, string[]? dependsOn = null, string? sha256 = null, long? size = null)
    {
        var url = $"https://example.test/{id}/{id}.tar.gz";
        _http.Serve(url, archive);
        return new PinnedArchiveComponent(id, id, "A made-up tool", "v1.0.0", new PinnedAsset($"{id}.tar.gz", url, size ?? archive.Length, sha256 ?? Sha256(archive)),
            $"{id}/v1.0.0")
        {
            Dependencies = dependsOn ?? [],
            StripSingleTopFolder = true,
            Links = LinkPolicy.Keep
        };
    }

    [Fact]
    public async Task APinnedArchiveIsDownloadedCheckedAndInstalledUnderItsPin()
    {
        var archive = ToolArchive();
        var component = Component("ps2dev", archive);
        using var context = Context();
        Assert.Equal(ToolState.Missing, component.Status(context).State);

        var report = await ToolsInstaller.InstallAsync([component], context, CancellationToken.None);

        Assert.True(report.Succeeded);
        Assert.Equal(ToolOutcome.Installed, report.Results.Single().Outcome);
        var folder = Path.Combine(UserRoot, "ps2dev", "v1.0.0");
        Assert.Equal("#!/bin/sh\n", File.ReadAllText(Path.Combine(folder, "bin", "run")));
        Assert.Equal("made up", File.ReadAllText(Path.Combine(folder, "share", "readme.txt")));
        if (!OperatingSystem.IsWindows())
        {
            Assert.Equal("run", new FileInfo(Path.Combine(folder, "bin", "link")).LinkTarget);
            Assert.True(File.GetUnixFileMode(Path.Combine(folder, "bin", "run")).HasFlag(UnixFileMode.UserExecute));
        }

        Assert.Equal(new ToolFolders.Marker("ps2dev", "v1.0.0", Sha256(archive)), ToolFolders.ReadMarker(folder));
        Assert.Equal(new ToolStatus(ToolState.Installed, "v1.0.0"), component.Status(context));
        Assert.Empty(Directory.GetFiles(Path.Combine(UserRoot, ToolInstallContext.DownloadsFolder)));
        Assert.Contains(_progress, progress => progress.Step == "Downloading ps2dev.tar.gz" && progress.Fraction == 1);
    }

    [Fact]
    public async Task TheMarkerMakesASecondRunSkipTheComponent()
    {
        var archive = ToolArchive();
        var component = Component("uv", archive);
        using (var context = Context())
        {
            await ToolsInstaller.InstallAsync([component], context, CancellationToken.None);
            var again = await ToolsInstaller.InstallAsync([component], context, CancellationToken.None);
            Assert.Equal(ToolOutcome.UpToDate, again.Results.Single().Outcome);
            Assert.Equal(1, _http.Requests);
        }

        using (var context = Context("uv"))
        {
            Assert.Equal(ToolOutcome.Installed, (await ToolsInstaller.InstallAsync([component], context, CancellationToken.None)).Results.Single().Outcome);
            Assert.Equal(2, _http.Requests);
        }

        // A marker of another pin is no install of this one
        var folder = Path.Combine(UserRoot, "uv", "v1.0.0");
        ToolFolders.WriteMarker(folder, new ToolFolders.Marker("uv", "v0.9.0", Sha256(archive)));
        using (var context = Context())
        {
            Assert.Equal(new ToolStatus(ToolState.Missing, "An install that didn't finish"), component.Status(context));
        }
    }

    public static TheoryData<string, Func<byte[], string?>, Func<byte[], long?>, Func<byte[], long?>, string> Refused => new()
    {
        { "another SHA-256", archive => new string('0', 64), _ => null, _ => null, "SHA-256" },
        { "more bytes than its size", _ => null, archive => archive.Length - 10, _ => null, "isn't the file TT Lab installs" },
        { "fewer bytes than its size", _ => null, archive => archive.Length + 10, archive => archive.Length + 10, "ended after" },
        { "a length of another size", _ => null, _ => null, archive => archive.Length + 1, "isn't the file TT Lab installs" }
    };

    [Theory]
    [MemberData(nameof(Refused))]
    public async Task ADownloadOfAnotherFileIsRefusedAndLeavesNothing(string name, Func<byte[], string?> sha256, Func<byte[], long?> size, Func<byte[], long?> contentLength,
        string expected)
    {
        var archive = ToolArchive();
        var component = Component("ps2dev", archive, sha256: sha256(archive), size: size(archive));
        if (contentLength(archive) is { } length)
        {
            _http.Serve(component.Asset!.Url, archive, contentLength: length);
        }

        using var context = Context();
        var result = (await ToolsInstaller.InstallAsync([component], context, CancellationToken.None)).Results.Single();

        Assert.Equal(ToolOutcome.Failed, result.Outcome);
        Assert.True(result.Detail!.Contains(expected), $"{name}: {result.Detail}");
        Assert.Empty(Directory.GetFiles(Path.Combine(UserRoot, ToolInstallContext.DownloadsFolder)));
        Assert.False(Directory.Exists(Path.Combine(UserRoot, "ps2dev")));
    }

    // The new download refused, the install there stays as it was
    [Fact]
    public async Task AnInstallStaysWhenItsReplacementIsRefused()
    {
        var component = Component("uv", ToolArchive());
        using var context = Context("uv");
        await ToolsInstaller.InstallAsync([component], context, CancellationToken.None);
        _http.Serve(component.Asset!.Url, ToolArchive("tampered"));

        var result = (await ToolsInstaller.InstallAsync([component], context, CancellationToken.None)).Results.Single();

        Assert.Equal(ToolOutcome.Failed, result.Outcome);
        Assert.Equal("#!/bin/sh\n", File.ReadAllText(Path.Combine(UserRoot, "uv", "v1.0.0", "bin", "run")));
        Assert.Equal(ToolState.Installed, component.Status(context).State);
    }

    [Fact]
    public async Task DownloadsAreTriedAgainWhenTheNetworkFails()
    {
        var component = Component("uv", ToolArchive());
        using var context = Context();
        _http.BreakNext(component.Asset!.Url, 2);
        Assert.True((await ToolsInstaller.InstallAsync([component], context, CancellationToken.None)).Succeeded);
        Assert.Equal(3, _http.RequestsOf(component.Asset.Url));

        var broken = Component("ps2dev", ToolArchive());
        _http.BreakNext(broken.Asset!.Url, 3);
        Assert.Equal(ToolOutcome.Failed, (await ToolsInstaller.InstallAsync([broken], context, CancellationToken.None)).Results.Single().Outcome);
        Assert.Equal(3, _http.RequestsOf(broken.Asset.Url));

        // A file that isn't there stays so
        var missing = Component("python", ToolArchive());
        _http.FailNext(missing.Asset!.Url, 1, HttpStatusCode.NotFound);
        Assert.Equal(ToolOutcome.Failed, (await ToolsInstaller.InstallAsync([missing], context, CancellationToken.None)).Results.Single().Outcome);
        Assert.Equal(1, _http.RequestsOf(missing.Asset.Url));
        Assert.Empty(Directory.GetFiles(Path.Combine(UserRoot, ToolInstallContext.DownloadsFolder)));
    }

    [Fact]
    public async Task CancellingRemovesThePartialDownload()
    {
        var archive = ToolArchive();
        var component = Component("ps2dev", archive);
        _http.ServeHeld(component.Asset!.Url, archive, 100);
        using var context = Context();
        using var cancel = new CancellationTokenSource();

        var install = ToolsInstaller.InstallAsync([component], context, cancel.Token);
        var partial = Path.Combine(UserRoot, ToolInstallContext.DownloadsFolder, "ps2dev.tar.gz.partial");
        await _http.Held.WaitAsync(TimeSpan.FromSeconds(20));
        Assert.True(File.Exists(partial));
        cancel.Cancel();
        var result = (await install).Results.Single();

        Assert.Equal(ToolOutcome.Cancelled, result.Outcome);
        Assert.False(File.Exists(partial));
        Assert.False(Directory.Exists(Path.Combine(UserRoot, "ps2dev")));
    }

    // The refusal is the core's own, a theory's data and parameters are public
    public static TheoryData<string, TestArchives.Entry[], object> Hostile => new()
    {
        { "going up", [TestArchives.Folder("tool/"), TestArchives.Text("tool/../../evil", "x")], ExtractionRefusal.LeavesFolder },
        { "absolute", [TestArchives.Text("/tmp/evil", "x")], ExtractionRefusal.AbsolutePath },
        { "a link out", [TestArchives.Folder("tool/"), TestArchives.Link("tool/out", "../../..")], ExtractionRefusal.LinkLeavesFolder }
    };

    [Theory]
    [MemberData(nameof(Hostile))]
    public async Task AHostileArchiveIsRefusedAndLeavesNoFolder(string name, TestArchives.Entry[] entries, object refusal)
    {
        var archive = TestArchives.TarGz(entries).ToArray();
        var component = Component("ps2dev", archive);
        using var context = Context();

        var result = (await ToolsInstaller.InstallAsync([component], context, CancellationToken.None)).Results.Single();

        Assert.Equal(ToolOutcome.Failed, result.Outcome);
        Assert.True(result.Detail!.Contains("The archive is refused"), $"{name} ({refusal}): {result.Detail}");
        // Nothing of the install or its download, nor of the archive's tricks
        Assert.Empty(Directory.GetFileSystemEntries(Path.Combine(UserRoot, ToolInstallContext.DownloadsFolder)));
        Assert.Empty(Directory.GetFileSystemEntries(Path.Combine(UserRoot, "ps2dev")));
        Assert.False(File.Exists(Path.Combine(_folder, "evil")));
    }

    [Fact]
    public async Task ComponentsGoAfterWhatTheyNeedAndAFailureStopsWhatNeedsIt()
    {
        var a = Component("a", ToolArchive(), ["b"]);
        var b = Component("b", ToolArchive(), sha256: new string('0', 64));
        var c = Component("c", ToolArchive());
        var d = Component("d", ToolArchive(), ["a"]);
        var e = Component("e", ToolArchive(), ["nothing.registered"]);
        using var context = Context();

        var report = await ToolsInstaller.InstallAsync([a, b, c, d, e], context, CancellationToken.None);

        Assert.Equal(["b", "a", "c", "d", "e"], report.Results.Select(result => result.Component.Id));
        Assert.Equal([ToolOutcome.Failed, ToolOutcome.NotRun, ToolOutcome.Installed, ToolOutcome.NotRun, ToolOutcome.NotRun], report.Results.Select(result => result.Outcome));
        Assert.Contains("needs b", report.Results[1].Detail);
        Assert.Contains("needs nothing.registered", report.Results[4].Detail);
        Assert.False(report.Succeeded);

        var fixedB = Component("b", ToolArchive());
        var installed = await ToolsInstaller.InstallAsync([d, a, fixedB], context, CancellationToken.None);
        Assert.Equal(["b", "a", "d"], installed.Results.Select(result => result.Component.Id));
        Assert.True(installed.Succeeded);
        Assert.Equal(["b.tar.gz", "a.tar.gz", "d.tar.gz"], _http.Requested.Skip(2).Select(Path.GetFileName));
        Assert.Throws<ArgumentException>(() => ToolsInstaller.InDependencyOrder([Component("x", [], ["y"]), Component("y", [], ["x"])]));
    }

    // Two TT Labs installing at once: the second waits for the first's lock of the root
    [Fact]
    public async Task TheRootIsLockedWhileAComponentIsInstalled()
    {
        var component = Component("ps2dev", ToolArchive());
        using var context = Context();
        Task<ToolInstallReport> install;
        using (FileLock.TryAcquire(Path.Combine(UserRoot, ToolInstallContext.LockFileName))!)
        {
            install = ToolsInstaller.InstallAsync([component], context, CancellationToken.None);
            await Until(() => _progress.Any(progress => progress.Step == "Waiting for another TT Lab installing the tools"));
            await Task.Delay(200);
            Assert.False(install.IsCompleted);
            Assert.Equal(0, _http.Requests);
        }

        Assert.True((await install).Succeeded);
        // The lock is let go of afterwards
        using var after = FileLock.TryAcquire(Path.Combine(UserRoot, ToolInstallContext.LockFileName));
        Assert.NotNull(after);
    }

    // What an install that stopped left: a new folder half made, the old one moved aside
    [Fact]
    public void AnInstallThatStoppedIsCleanedUpAndAFailedOneKeepsTheOld()
    {
        var destination = Path.Combine(UserRoot, "tool");
        Directory.CreateDirectory(destination + ".installing");
        File.WriteAllText(Path.Combine(destination + ".installing", "half"), "x");
        Directory.CreateDirectory(destination + ".old");
        File.WriteAllText(Path.Combine(destination + ".old", "old"), "x");

        Assert.Throws<ToolInstallException>(() => ToolFolders.Replace(destination, into =>
        {
            Directory.CreateDirectory(into);
            throw new ToolInstallException("no");
        }));
        // The old install moved aside was put back, nothing of the new one is left
        Assert.True(File.Exists(Path.Combine(destination, "old")));
        Assert.False(Directory.Exists(destination + ".installing"));
        Assert.False(Directory.Exists(destination + ".old"));

        ToolFolders.Replace(destination, into =>
        {
            Directory.CreateDirectory(into);
            File.WriteAllText(Path.Combine(into, "new"), "x");
        });
        Assert.Equal(["new"], Directory.GetFiles(destination).Select(Path.GetFileName));
        Assert.False(Directory.Exists(destination + ".old"));
    }

    private static string ReleaseJson(string tag, string asset, byte[] zip, bool digest = true)
    {
        var digestJson = digest ? $"\"digest\": \"sha256:{Sha256(zip)}\"," : string.Empty;
        return $$"""
                 { "tag_name": "{{tag}}", "assets": [
                   { "name": "other.zip", "size": 1, "digest": "sha256:{{new string('a', 64)}}", "browser_download_url": "https://example.test/other.zip" },
                   { "name": "{{asset}}", "size": {{zip.Length}}, {{digestJson}} "browser_download_url": "https://example.test/{{tag}}/{{asset}}" } ] }
                 """;
    }

    private static byte[] TwinstudioZip(string executable, string resource = "font")
    {
        return TestArchives.Zip(TestArchives.Text(executable, "\u007fELF"), TestArchives.Text("resources/fonts/font.txt", resource)).ToArray();
    }

    [Fact]
    public async Task TwinstudioInstallsTheLatestReleaseCheckedByTheDigestGitHubGives()
    {
        if (ExternalTools.ReleaseAssetName(DiscFileTool.Music) is not { } asset)
        {
            return;
        }

        var executable = OperatingSystem.IsWindows() ? "twinmusic.exe" : "twinmusic";
        var zip = TwinstudioZip(executable);
        _http.ServeJson(TwinstudioComponent.LatestReleaseUrl, ReleaseJson("0.1.3", asset, zip)).Serve($"https://example.test/0.1.3/{asset}", zip);
        using var context = Context();
        Assert.Equal(ToolState.Missing, TwinstudioComponent.Music.Status(context).State);

        Assert.True((await ToolsInstaller.InstallAsync([TwinstudioComponent.Music], context, CancellationToken.None)).Succeeded);

        var folder = Path.Combine(ExecutableRoot, "twinmusic");
        Assert.True(File.Exists(Path.Combine(folder, "resources", "fonts", "font.txt")));
        if (!OperatingSystem.IsWindows())
        {
            Assert.True(File.GetUnixFileMode(Path.Combine(folder, executable)).HasFlag(UnixFileMode.UserExecute));
        }

        Assert.Equal(new ToolStatus(ToolState.Installed, "twinstudio 0.1.3"), TwinstudioComponent.Music.Status(context));
        Assert.Equal(ToolOutcome.UpToDate, (await ToolsInstaller.InstallAsync([TwinstudioComponent.Music], context, CancellationToken.None)).Results.Single().Outcome);
        Assert.Equal(2, _http.RequestsOf(TwinstudioComponent.LatestReleaseUrl));
        Assert.Equal(1, _http.RequestsOf($"https://example.test/0.1.3/{asset}"));

        // A newer release takes the old one's place
        var newer = TwinstudioZip(executable, "newer");
        _http.ServeJson(TwinstudioComponent.LatestReleaseUrl, ReleaseJson("0.1.4", asset, newer)).Serve($"https://example.test/0.1.4/{asset}", newer);
        Assert.Equal(ToolOutcome.Installed, (await ToolsInstaller.InstallAsync([TwinstudioComponent.Music], context, CancellationToken.None)).Results.Single().Outcome);
        Assert.Equal("newer", File.ReadAllText(Path.Combine(folder, "resources", "fonts", "font.txt")));
        Assert.Equal("twinstudio 0.1.4", TwinstudioComponent.Music.Status(context).Detail);

        // A folder of the executable without a marker is what CI shipped
        File.Delete(Path.Combine(folder, ToolFolders.MarkerFileName));
        Assert.Equal(new ToolStatus(ToolState.Installed, "Shipped with TT Lab"), TwinstudioComponent.Music.Status(context));
    }

    [Fact]
    public async Task ATwinstudioReleaseWithoutADigestOrTheExecutableIsRefused()
    {
        if (ExternalTools.ReleaseAssetName(DiscFileTool.Video) is not { } asset)
        {
            return;
        }

        var executable = OperatingSystem.IsWindows() ? "twinpss.exe" : "twinpss";
        var zip = TwinstudioZip(executable);
        using var context = Context();
        _http.ServeJson(TwinstudioComponent.LatestReleaseUrl, ReleaseJson("0.2.0", asset, zip, digest: false)).Serve($"https://example.test/0.2.0/{asset}", zip);
        var noDigest = (await ToolsInstaller.InstallAsync([TwinstudioComponent.Video], context, CancellationToken.None)).Results.Single();
        Assert.Equal(ToolOutcome.Failed, noDigest.Outcome);
        Assert.Contains("gives no SHA-256", noDigest.Detail);
        Assert.Equal(0, _http.RequestsOf($"https://example.test/0.2.0/{asset}"));

        _http.ServeJson(TwinstudioComponent.LatestReleaseUrl, ReleaseJson("0.2.0", asset, zip));
        Assert.True((await ToolsInstaller.InstallAsync([TwinstudioComponent.Video], context, CancellationToken.None)).Succeeded);
        var withoutExecutable = TestArchives.Zip(TestArchives.Text("readme.txt", "x")).ToArray();
        _http.ServeJson(TwinstudioComponent.LatestReleaseUrl, ReleaseJson("0.2.1", asset, withoutExecutable)).Serve($"https://example.test/0.2.1/{asset}", withoutExecutable);
        var broken = (await ToolsInstaller.InstallAsync([TwinstudioComponent.Video], context, CancellationToken.None)).Results.Single();
        Assert.Equal(ToolOutcome.Failed, broken.Outcome);
        Assert.Contains("has no twinpss executable", broken.Detail);
        // The release before it stays
        Assert.Equal("twinstudio 0.2.0", TwinstudioComponent.Video.Status(context).Detail);
        Assert.Equal(["downloads", "twinpss"], Directory.GetDirectories(ExecutableRoot).Select(Path.GetFileName).Order(StringComparer.Ordinal));
        Assert.Empty(Directory.GetFileSystemEntries(Path.Combine(ExecutableRoot, ToolInstallContext.DownloadsFolder)));
    }

    // twinstudio's next to the executable, then the engine's in the user's tools root, shared by every TT Lab installed
    [Fact]
    public void TheToolsAreTwinstudiosThenTheEngines()
    {
        Assert.Equal(["twinmusic", "twinpss"], ToolComponents.All.Take(2).Select(component => component.Id));
        Assert.Same(TwinstudioComponent.Video, ToolComponents.Find("twinpss"));
        Assert.All(ToolComponents.All.Take(2), component => Assert.Equal(ToolRoot.Executable, component.Root));
        Assert.Equal(TT_Lab.Tools.Engine.Components.EngineComponents.All.Select(component => component.Id), ToolComponents.All.Skip(2).Select(component => component.Id));
        Assert.All(ToolComponents.All.Skip(2), component => Assert.Equal(ToolRoot.User, component.Root));
    }

    private static async Task Until(Func<bool> condition)
    {
        var waited = Stopwatch.StartNew();
        while (!condition())
        {
            Assert.True(waited.Elapsed < TimeSpan.FromSeconds(20), "waited 20 s");
            await Task.Delay(10);
        }
    }

    private static string Sha256(byte[] bytes) => Convert.ToHexString(SHA256.HashData(bytes)).ToLowerInvariant();

    private sealed class Synchronous(Action<ToolInstallProgress> report) : IProgress<ToolInstallProgress>
    {
        public void Report(ToolInstallProgress value)
        {
            lock (this)
            {
                report(value);
            }
        }
    }
}

// ExternalTools' install goes through the installer, with the folder next to the executable and the network the tests' seams
[Collection(EnvironmentCollection.Name)]
public sealed class ExternalToolsInstallTests
{
    [Fact]
    public async Task ExternalToolsInstallsTheLatestTwinstudioThroughTheInstaller()
    {
        if (ExternalTools.ReleaseAssetName(DiscFileTool.Music) is not { } music || ExternalTools.ReleaseAssetName(DiscFileTool.Video) is not { } video)
        {
            return;
        }

        var folder = Path.Combine(Path.GetTempPath(), "TT Lab Tests", Guid.NewGuid().ToString("N"));
        using var http = new FakeHttp();
        var musicZip = TestArchives.Zip(TestArchives.Text(OperatingSystem.IsWindows() ? "twinmusic.exe" : "twinmusic", "x")).ToArray();
        var videoZip = TestArchives.Zip(TestArchives.Text(OperatingSystem.IsWindows() ? "twinpss.exe" : "twinpss", "y")).ToArray();
        http.ServeJson(TwinstudioComponent.LatestReleaseUrl,
            $$"""
              { "tag_name": "0.1.3", "assets": [
                { "name": "{{music}}", "size": {{musicZip.Length}}, "digest": "sha256:{{Convert.ToHexString(SHA256.HashData(musicZip)).ToLowerInvariant()}}", "browser_download_url": "https://example.test/{{music}}" },
                { "name": "{{video}}", "size": {{videoZip.Length}}, "digest": "sha256:{{Convert.ToHexString(SHA256.HashData(videoZip)).ToLowerInvariant()}}", "browser_download_url": "https://example.test/{{video}}" } ] }
              """).Serve($"https://example.test/{music}", musicZip).Serve($"https://example.test/{video}", videoZip);
        var previousFolder = ExternalTools.ToolsFolder;
        var previousHandler = ToolInstallContext.HttpHandler;
        ExternalTools.ToolsFolder = folder;
        ToolInstallContext.HttpHandler = () => http;
        try
        {
            Assert.True(await ExternalTools.InstallAsync());
            Assert.NotNull(ExternalTools.FindExecutable(DiscFileTool.Music));
            Assert.NotNull(ExternalTools.FindExecutable(DiscFileTool.Video));
            Assert.True(File.Exists(Path.Combine(folder, ToolInstallContext.LockFileName)));
            // Up to date: the release asked again, nothing downloaded
            Assert.True(await ExternalTools.InstallAsync());
            Assert.Equal(1, http.RequestsOf($"https://example.test/{video}"));
        }
        finally
        {
            ExternalTools.ToolsFolder = previousFolder;
            ToolInstallContext.HttpHandler = previousHandler;
            ToolFolders.DeleteTree(folder);
        }
    }
}
