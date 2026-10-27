using System;
using System.Collections;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Reactive.Disposables;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using TT_Lab.Tools.Install;
using TT_Lab.Util;

namespace TT_Lab.Tools.Engine;

// Where the engine's tools are and which are the user's own: the user's tools root (UserFolders.Tools, a folder per pin) and the one next to
// the executable (what CI ships, the decomp's tree), the pins, and the preferences' toolchain, Python and decomp clone (TT_LAB_DECOMP over
// the clone's preference, TT_LAB_DECOMP_COMMIT a commit to add engine sources from in place of the pinned one, for TT Lab's development)
internal sealed record EngineToolsOptions
{
    public const string CompilerName = "mips64r5900el-ps2-elf-g++";

    public required string UserRoot { get; init; }

    public required string ExecutableRoot { get; init; }

    public required EnginePins Pins { get; init; }

    public string? OwnToolchain { get; init; }

    public string? OwnPython { get; init; }

    public string? DecompClone { get; init; }

    public bool CloneFromEnvironment { get; init; }

    public string? DecompCommit { get; init; }

    public bool Windows { get; init; } = OperatingSystem.IsWindows();

    // The tests' network and wait between a download's tries, for what isn't fetched through the installer's context
    public HttpMessageHandler? HttpHandler { get; init; }

    public TimeSpan RetryDelay { get; init; } = TimeSpan.FromSeconds(2);

    // PS2DEV: ps2dev's folder, the archive's ps2dev/ with ee, iop and ps2sdk in it
    public string InstalledToolchain => Path.Combine(UserRoot, "ps2dev", Pins.Toolchain.Version);

    public string Toolchain => OwnToolchain ?? InstalledToolchain;

    public string UvFolder => Path.Combine(UserRoot, "uv", Pins.Uv.Version);

    public string UvExecutable => Path.Combine(UvFolder, Windows ? "uv.exe" : "uv");

    // UV_PYTHON_INSTALL_DIR: the Pythons uv installs, a cpython-<version>-<platform> folder each
    public string PythonInstalls => Path.Combine(UserRoot, "python");

    public string UvCache => Path.Combine(UserRoot, "cache", "uv");

    // The venv of the pinned lock, one per lock
    public string Venv => Path.Combine(UserRoot, "venvs", Pins.LockKey);

    public string VenvBin => Path.Combine(Venv, Windows ? "Scripts" : "bin");

    public string VenvPython => Path.Combine(VenvBin, Windows ? "python.exe" : "python");

    // Where toolchain_dlls.py runs, its cache (build/msys2) in it
    public string Msys2Folder => Path.Combine(UserRoot, "msys2-dlls");

    public string ShippedDecomp(string commit) => Path.Combine(ExecutableRoot, "decomp", commit);

    public string UserDecomp(string commit) => Path.Combine(UserRoot, "decomp", commit);

    public string CompilerOf(string ps2dev) => Path.Combine(ps2dev, "ee", "bin", CompilerName + (Windows ? ".exe" : ""));

    // The interpreter of the pinned Python uv installed, none when it isn't there
    public string? ManagedPython
    {
        get
        {
            if (!Directory.Exists(PythonInstalls))
            {
                return null;
            }

            // cpython-3.14.6-linux-x86_64-gnu, never cpython-3.14.6+freethreaded-... or uv's link of the minor version
            return Directory.EnumerateDirectories(PythonInstalls, $"cpython-{Pins.PythonVersion}-*").Order(StringComparer.Ordinal)
                .Select(folder => Windows ? Path.Combine(folder, "python.exe") : Path.Combine(folder, "bin", "python3")).FirstOrDefault(File.Exists);
        }
    }
}

// What the engine is built with: PS2DEV and PS2SDK, the Python that runs the decomp's tools (the venv's or the user's own), the venv's
// programs (ninja) to put first on the PATH, uv for projects whose requirements aren't the pinned lock's
internal sealed record EngineToolset(string Ps2Dev, string Ps2Sdk, string Python, string? VenvBin, string? Uv, bool OwnToolchain, bool OwnPython);

// The toolset, or what's missing (each problem saying what gets it); warnings either way
internal sealed record EngineToolsResolution(EngineToolset? Toolset, IReadOnlyList<string> Problems, IReadOnlyList<string> Warnings)
{
    public bool IsReady => Toolset != null;
}

// The engine's tools: where they are (Options, read anew on every access like UserFolders), whether they're there and run (ResolveAsync, the
// toolchain's g++ and the user's own Python asked once per program and its write time), the decomp's tree of a commit (PristineTreeAsync,
// checked by its tree hash, fetched from the user's clone or GitHub when it isn't there) and uv's commands (Uv, its environment its own)
internal static class EngineTools
{
    public const string DecompCloneVariable = "TT_LAB_DECOMP";
    public const string DecompCommitVariable = "TT_LAB_DECOMP_COMMIT";
    // What the user's own Python has to be at least, the venv's is the pinned one
    public static readonly Version OldestPython = new(3, 10);
    // What the decomp's tools import, the user's own Python has to have them
    public static readonly IReadOnlyList<string> DecompPackages = ["splat", "spimdisasm", "rabbitizer", "ninja"];
    // The GCC the decomp was made with
    public const int ExpectedGccMajor = 15;

    // The decomp's sources are 404 files of 8 MB, GitHub's archive of them isn't the same bytes every time
    private const long MostTreeArchiveBytes = 256L << 20;
    private static readonly ExtractionLimits TreeLimits = new(20_000, 1L << 30, 200);
    private const int DownloadTries = 3;

    // uv's own variables are its configuration, which would decide what's installed where; the network's stay
    private static readonly HashSet<string> KeptUvVariables = new(StringComparer.OrdinalIgnoreCase) { "UV_NATIVE_TLS", "UV_HTTP_TIMEOUT" };
    private static readonly HashSet<string> PythonVariables = new(StringComparer.OrdinalIgnoreCase)
    {
        "PYTHONPATH", "PYTHONHOME", "PYTHONSTARTUP", "VIRTUAL_ENV", "CONDA_PREFIX"
    };

    // What the user's own Python has: its version and the decomp's packages it can't import
    private static readonly string PythonCheckScript =
        "import json, sys\n" +
        "missing = []\n" +
        $"for name in ({string.Join(", ", DecompPackages.Select(name => $"'{name}'"))}):\n" +
        "    try:\n" +
        "        __import__(name)\n" +
        "    except Exception:\n" +
        "        missing.append(name)\n" +
        "print(json.dumps({'version': list(sys.version_info[:3]), 'missing': missing}))\n";

    private static readonly AsyncLocal<Func<EngineToolsOptions>?> Override = new();
    private static readonly ConcurrentDictionary<string, (DateTime Stamp, ToolCheck Check)> Checks = new();

    private sealed record ToolCheck(string? Problem, string? Warning);

    public static EngineToolsOptions Options => Override.Value?.Invoke() ?? FromEnvironment(Environment.GetEnvironmentVariable, Preferences.GetPreference<string>,
        UserFolders.Tools, ExternalTools.ToolsFolder, EnginePins.Current, OperatingSystem.IsWindows());

    // The tests' seam, kept per async flow
    internal static IDisposable Use(Func<EngineToolsOptions> options)
    {
        var before = Override.Value;
        Override.Value = options;
        return Disposable.Create(() => Override.Value = before);
    }

    // The options of an environment and preferences: the environment's clone over the preference's, empty values none
    internal static EngineToolsOptions FromEnvironment(Func<string, string?> variable, Func<string, string> preference, string userRoot, string executableRoot,
        EnginePins pins, bool windows)
    {
        var cloneVariable = NonEmpty(variable(DecompCloneVariable));
        return new EngineToolsOptions
        {
            UserRoot = userRoot,
            ExecutableRoot = executableRoot,
            Pins = pins,
            OwnToolchain = NonEmpty(preference(Preferences.EngineToolchainPath)),
            OwnPython = NonEmpty(preference(Preferences.EnginePythonPath)),
            DecompClone = cloneVariable ?? NonEmpty(preference(Preferences.DecompClonePath)),
            CloneFromEnvironment = cloneVariable != null,
            DecompCommit = NonEmpty(variable(DecompCommitVariable)),
            Windows = windows
        };
    }

    // The commit engine sources are added from, with the tree hash it's checked by: the pinned one, or TT_LAB_DECOMP_COMMIT's for TT Lab's
    // development (checked by its pin when it's a commit TT Lab knows, else not at all, which is logged)
    public static (string Commit, string? TreeSha256) SourcesCommit()
    {
        var options = Options;
        if (options.DecompCommit is not { } commit)
        {
            return (options.Pins.Decomp.Commit, options.Pins.Decomp.TreeSha256);
        }

        var known = options.Pins.FindCommit(commit);
        Log.WriteLine($"{DecompCommitVariable} names the decomp's {commit} in place of the pinned {options.Pins.Decomp.Commit}" +
                      (known == null ? ", whose tree TT Lab can't check" : string.Empty), Log.LogType.Warning);
        return (commit, known?.TreeSha256);
    }

    // The decomp's tree hash: the SHA-256 of sha256sum's lines of every file ("<sha256>  <path>\n", the path from the folder with '/'), sorted
    // by path byte by byte in UTF-8, each file hashed as it is. scripts/fetch_tools.py works it out the same way
    public static string TreeSha256(string folder)
    {
        return TreeSha256(FileListing.OfFolder(folder).Select(file => (file.Path, file.Sha256)));
    }

    public static string TreeSha256(IEnumerable<(string Path, string Sha256)> files)
    {
        var lines = files.OrderBy(file => file.Path, Utf8Order.Instance).Select(file => $"{file.Sha256.ToLowerInvariant()}  {file.Path}\n");
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(string.Concat(lines)))).ToLowerInvariant();
    }

    // Whether the tools are there and run, the problems naming what gets each
    public static async Task<EngineToolsResolution> ResolveAsync(CancellationToken cancellationToken = default)
    {
        var options = Options;
        var problems = new List<string>();
        var warnings = new List<string>();
        string? ps2dev = null;
        if (options.OwnToolchain is { } ownToolchain)
        {
            if (File.Exists(options.CompilerOf(ownToolchain)))
            {
                ps2dev = ownToolchain;
            }
            else
            {
                problems.Add($"Your PS2 toolchain at {ownToolchain} (Preferences > Engine) has no ee/bin/{Path.GetFileName(options.CompilerOf(ownToolchain))}: " +
                             "it's ps2dev's folder, the one holding ee and ps2sdk");
            }
        }
        else if (IsToolchainInstalled(options))
        {
            ps2dev = options.InstalledToolchain;
        }
        else
        {
            problems.Add($"The PS2 toolchain isn't installed: Tools > Install the tools gets ps2dev {options.Pins.Toolchain.Version}, or Preferences > Engine " +
                         "names your own");
        }

        if (ps2dev != null)
        {
            var check = await CompilerCheckAsync(options, ps2dev, cancellationToken);
            Add(check, problems, warnings);
        }

        string? python = null;
        string? venvBin = null;
        string? uv = null;
        if (options.OwnPython is { } ownPython)
        {
            var check = await PythonCheckAsync(ownPython, cancellationToken);
            Add(check, problems, warnings);
            if (check.Problem == null)
            {
                python = ownPython;
            }
        }
        else
        {
            if (IsUvInstalled(options))
            {
                uv = options.UvExecutable;
            }
            else
            {
                problems.Add($"uv isn't installed: Tools > Install the tools gets uv {options.Pins.Uv.Version}, or Preferences > Engine names your own Python");
            }

            if (options.ManagedPython == null)
            {
                problems.Add($"Python {options.Pins.PythonVersion} isn't installed: Tools > Install the tools gets it");
            }

            if (IsVenvInstalled(options))
            {
                python = options.VenvPython;
                venvBin = options.VenvBin;
            }
            else
            {
                problems.Add("The decomp's Python packages aren't installed: Tools > Install the tools gets them");
            }
        }

        var toolset = problems.Count == 0
            ? new EngineToolset(ps2dev!, Path.Combine(ps2dev!, "ps2sdk"), python!, venvBin, uv, options.OwnToolchain != null, options.OwnPython != null)
            : null;
        return new EngineToolsResolution(toolset, problems, warnings);
    }

    // The decomp's tree of the commit, checked by its tree hash (none for a commit TT Lab has no hash of): next to the executable (CI's), in
    // the user's tools root, else fetched there from the user's clone (git archive) or GitHub, the root locked meanwhile. Nothing is ever
    // run or written in a tree
    public static async Task<string> PristineTreeAsync(string commit, string? expectedTreeSha256, CancellationToken cancellationToken)
    {
        var options = Options;
        if (FindTree(options, commit, expectedTreeSha256) is { } found)
        {
            return found;
        }

        Directory.CreateDirectory(options.UserRoot);
        using (await FileLock.AcquireAsync(Path.Combine(options.UserRoot, ToolInstallContext.LockFileName), Timeout.InfiniteTimeSpan, cancellationToken))
        {
            // Another TT Lab may have fetched it meanwhile
            if (FindTree(options, commit, expectedTreeSha256) is { } fetched)
            {
                return fetched;
            }

            using var context = new ToolInstallContext(options.UserRoot, options.ExecutableRoot, options.HttpHandler ?? ToolInstallContext.HttpHandler?.Invoke())
            {
                RetryDelay = options.RetryDelay
            };
            return await FetchTreeAsync(options, context, commit, expectedTreeSha256, null, cancellationToken);
        }
    }

    // The folder of the commit's tree that has it, none otherwise; a folder of another tree is told and passed over
    internal static string? FindTree(EngineToolsOptions options, string commit, string? expectedTreeSha256)
    {
        foreach (var folder in new[] { options.ShippedDecomp(commit), options.UserDecomp(commit) })
        {
            if (!Directory.Exists(folder))
            {
                continue;
            }

            if (expectedTreeSha256 == null)
            {
                return folder;
            }

            var actual = TreeSha256(folder);
            if (string.Equals(actual, expectedTreeSha256, StringComparison.OrdinalIgnoreCase))
            {
                return folder;
            }

            Log.WriteLine($"{folder} isn't the decomp's {commit} (its tree hash is {actual}, the commit's {expectedTreeSha256}), it's passed over", Log.LogType.Warning);
        }

        return null;
    }

    // The commit's tree into the user's tools root (the caller holds the root's lock): git archive of the clone when one is set, else
    // GitHub's archive of the commit, extracted safely, checked by its tree hash before it takes the folder's place
    internal static async Task<string> FetchTreeAsync(EngineToolsOptions options, ToolInstallContext context, string commit, string? expectedTreeSha256,
        ToolComponent? reporter, CancellationToken cancellationToken)
    {
        if (!Regex.IsMatch(commit, "^[0-9a-fA-F]{7,40}$"))
        {
            throw new ToolInstallException($"{commit} isn't a commit's hash");
        }

        var folder = options.UserDecomp(commit);
        var downloads = Path.Combine(options.UserRoot, ToolInstallContext.DownloadsFolder);
        Directory.CreateDirectory(downloads);
        var archive = Path.Combine(downloads, $"decomp-{commit}.tar.gz");
        var fromClone = options.DecompClone;
        try
        {
            if (fromClone != null)
            {
                Report(context, reporter, $"Taking the decomp's {commit} out of {fromClone}");
                await ArchiveFromCloneAsync(fromClone, commit, archive, cancellationToken);
            }
            else
            {
                Report(context, reporter, $"Downloading the decomp's {commit}");
                await DownloadFromGitHubAsync(context, options.Pins.Decomp.Repository, commit, archive, cancellationToken);
            }

            Report(context, reporter, $"Unpacking the decomp's {commit}");
            ToolFolders.Replace(folder, into =>
            {
                using (var stream = new FileStream(archive, FileMode.Open, FileAccess.Read, FileShare.Read))
                {
                    SafeExtraction.ExtractTarGz(stream, into, TreeLimits, LinkPolicy.Refuse, fromClone == null, cancellationToken);
                }

                var actual = TreeSha256(into);
                if (expectedTreeSha256 == null)
                {
                    Log.WriteLine($"The decomp's {commit} isn't a commit TT Lab knows, its tree ({actual}) isn't checked", Log.LogType.Warning);
                }
                else if (!string.Equals(actual, expectedTreeSha256, StringComparison.OrdinalIgnoreCase))
                {
                    throw new ToolInstallException($"The decomp's {commit} from {fromClone ?? "GitHub"} has the tree hash {actual}, not the {expectedTreeSha256} " +
                                                   "TT Lab pins: it's refused");
                }
            });
        }
        finally
        {
            if (File.Exists(archive))
            {
                ToolDownloads.Delete(archive);
            }
        }

        return folder;
    }

    private static void Report(ToolInstallContext context, ToolComponent? reporter, string step)
    {
        if (reporter != null)
        {
            context.Report(reporter, step);
        }
    }

    private static async Task ArchiveFromCloneAsync(string clone, string commit, string archive, CancellationToken cancellationToken)
    {
        EngineCommandResult result;
        try
        {
            result = await EngineProcesses.RunAsync(new EngineCommand("git", ["-C", clone, "archive", "--format=tar.gz", "-o", archive, commit]), cancellationToken);
        }
        catch (EngineProcessException exception)
        {
            throw new ToolInstallException($"git couldn't be started, which taking the engine's sources out of your decomp clone needs: {exception.Message}", exception);
        }

        if (!result.Succeeded || !File.Exists(archive))
        {
            throw new ToolInstallException($"git couldn't take the decomp's {commit} out of your clone {clone} (has it fetched the commit?): {result.Tail(5)}");
        }
    }

    private static async Task DownloadFromGitHubAsync(ToolInstallContext context, string repository, string commit, string archive, CancellationToken cancellationToken)
    {
        var url = $"https://codeload.github.com/{repository}/tar.gz/{commit}";
        var partial = archive + ".partial";
        for (var attempt = 1; ; attempt++)
        {
            try
            {
                using (var response = await context.Http.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, cancellationToken))
                {
                    if (response.StatusCode == HttpStatusCode.NotFound)
                    {
                        throw new ToolInstallException($"GitHub has no commit {commit} of {repository}: a commit that isn't pushed yet comes from a clone of the " +
                                                       $"decomp, named in Preferences > Engine (or {DecompCloneVariable})");
                    }

                    response.EnsureSuccessStatusCode();
                    await using var content = await response.Content.ReadAsStreamAsync(cancellationToken);
                    await using var file = new FileStream(partial, FileMode.Create, FileAccess.Write, FileShare.None, 1 << 16, true);
                    var buffer = new byte[1 << 16];
                    long received = 0;
                    int read;
                    while ((read = await content.ReadAsync(buffer, cancellationToken)) > 0)
                    {
                        received += read;
                        if (received > MostTreeArchiveBytes)
                        {
                            throw new ToolInstallException($"{url} is more than {MostTreeArchiveBytes} bytes, it isn't the decomp's sources");
                        }

                        await file.WriteAsync(buffer.AsMemory(0, read), cancellationToken);
                    }
                }

                File.Move(partial, archive, true);
                return;
            }
            catch (Exception exception) when (exception is HttpRequestException or IOException or TaskCanceledException && attempt < DownloadTries &&
                                              !cancellationToken.IsCancellationRequested)
            {
                Log.WriteLine($"Downloading the decomp's {commit} failed ({exception.Message}), trying again", Log.LogType.Warning);
                ToolDownloads.Delete(partial);
                await Task.Delay(context.RetryDelay, cancellationToken);
            }
            catch
            {
                if (File.Exists(partial))
                {
                    ToolDownloads.Delete(partial);
                }

                throw;
            }
        }
    }

    // uv run in its own environment: no configuration files and none of the user's uv variables but the network's, its cache and Pythons in
    // the user's tools root, only the Pythons it installs, and downloading one only for python install. Run in the tools root, where no
    // project of uv's is
    public static EngineCommand Uv(EngineToolsOptions options, bool installsPython, params string[] arguments)
    {
        var environment = new Dictionary<string, string?>(options.Windows ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal);
        foreach (DictionaryEntry variable in Environment.GetEnvironmentVariables())
        {
            var name = (string)variable.Key;
            if (name.StartsWith("UV_", StringComparison.OrdinalIgnoreCase) && !KeptUvVariables.Contains(name) || PythonVariables.Contains(name))
            {
                environment[name] = null;
            }
        }

        environment["UV_NO_CONFIG"] = "1";
        environment["UV_CACHE_DIR"] = options.UvCache;
        environment["UV_PYTHON_INSTALL_DIR"] = options.PythonInstalls;
        environment["UV_PYTHON_PREFERENCE"] = "only-managed";
        environment["UV_PYTHON_DOWNLOADS"] = installsPython ? null : "manual";
        return new EngineCommand(options.UvExecutable, arguments) { Environment = environment, WorkingDirectory = options.UserRoot };
    }

    internal static bool IsToolchainInstalled(EngineToolsOptions options)
    {
        return HasMarker(options.InstalledToolchain, Components.EngineComponents.Toolchain, options.Pins.Toolchain.Version) &&
               File.Exists(options.CompilerOf(options.InstalledToolchain));
    }

    internal static bool IsUvInstalled(EngineToolsOptions options)
    {
        return HasMarker(options.UvFolder, Components.EngineComponents.Uv, options.Pins.Uv.Version) && File.Exists(options.UvExecutable);
    }

    internal static bool IsVenvInstalled(EngineToolsOptions options)
    {
        return ToolFolders.ReadMarker(options.Venv) is { } marker && marker.Component == Components.EngineComponents.DecompPackages &&
               string.Equals(marker.Sha256, options.Pins.Requirements.Sha256, StringComparison.OrdinalIgnoreCase) && File.Exists(options.VenvPython);
    }

    internal static bool HasMarker(string folder, string component, string pin)
    {
        return ToolFolders.ReadMarker(folder) is { } marker && marker.Component == component && marker.Pin == pin;
    }

    private static void Add(ToolCheck check, List<string> problems, List<string> warnings)
    {
        if (check.Problem != null)
        {
            problems.Add(check.Problem);
        }

        if (check.Warning != null)
        {
            warnings.Add(check.Warning);
        }
    }

    // g++ --version: it runs (on Windows only with MSYS2's DLLs next to it), and its GCC is the decomp's
    private static async Task<ToolCheck> CompilerCheckAsync(EngineToolsOptions options, string ps2dev, CancellationToken cancellationToken)
    {
        var compiler = options.CompilerOf(ps2dev);
        var key = $"g++\n{compiler}";
        var stamp = File.GetLastWriteTimeUtc(compiler);
        if (Checks.TryGetValue(key, out var known) && known.Stamp == stamp)
        {
            return known.Check;
        }

        var dlls = options.Windows ? " On Windows its programs need MSYS2's DLLs next to them, which Tools > Install the tools puts there." : string.Empty;
        EngineCommandResult result;
        try
        {
            result = await EngineProcesses.RunAsync(new EngineCommand(compiler, ["--version"]), cancellationToken);
        }
        catch (EngineProcessException exception)
        {
            return new ToolCheck($"The toolchain's g++ doesn't start ({exception.Message}).{dlls}", null);
        }

        if (!result.Succeeded)
        {
            return new ToolCheck($"The toolchain's g++ doesn't run (exit code {result.ExitCode}): {result.Tail(3)}.{dlls}", null);
        }

        var version = Regex.Match(result.Output.FirstOrDefault() ?? string.Empty, @"(\d+)\.\d+(\.\d+)?\s*$");
        var check = new ToolCheck(null, version.Success && int.Parse(version.Groups[1].Value) == ExpectedGccMajor
            ? null
            : $"The toolchain's g++ is \"{result.Output.FirstOrDefault()}\", the decomp was made with GCC {ExpectedGccMajor}: its build may differ from the decomp's");
        Checks[key] = (stamp, check);
        return check;
    }

    // The user's own Python: there, at least 3.10 and with the decomp's packages (TT Lab never installs into it). What it lacks is asked again
    // every time, it can be installed meanwhile
    private static async Task<ToolCheck> PythonCheckAsync(string python, CancellationToken cancellationToken)
    {
        if (!File.Exists(python))
        {
            return new ToolCheck($"Your Python {python} (Preferences > Engine) isn't there", null);
        }

        var key = $"python\n{python}";
        var stamp = File.GetLastWriteTimeUtc(python);
        if (Checks.TryGetValue(key, out var known) && known.Stamp == stamp)
        {
            return known.Check;
        }

        EngineCommandResult result;
        try
        {
            result = await EngineProcesses.RunAsync(new EngineCommand(python, ["-I", "-c", PythonCheckScript]), cancellationToken);
        }
        catch (EngineProcessException exception)
        {
            return new ToolCheck($"Your Python {python} doesn't start: {exception.Message}", null);
        }

        var unusable = new ToolCheck($"Your Python {python} isn't one TT Lab can run the decomp's tools with: {result.Tail(3)}", null);
        if (!result.Succeeded)
        {
            return unusable;
        }

        int[] version;
        List<string> missing;
        try
        {
            var answer = JObject.Parse(result.Output.LastOrDefault() ?? string.Empty);
            version = answer["version"]?.Values<int>().ToArray() ?? [];
            missing = answer["missing"]?.Values<string>().OfType<string>().ToList() ?? [];
        }
        catch (Exception exception) when (exception is JsonException or InvalidCastException or FormatException or ArgumentException)
        {
            return unusable;
        }

        if (version.Length < 2 || new Version(version[0], version[1]) < OldestPython)
        {
            return new ToolCheck($"Your Python {python} is {string.Join('.', version)}, the decomp's tools need {OldestPython} or newer", null);
        }

        if (missing.Count > 0)
        {
            return new ToolCheck($"Your Python {python} lacks {string.Join(", ", missing)}: install the decomp's requirements.txt into it " +
                                 "(python -m pip install -r requirements.txt), TT Lab never installs into your own Python", null);
        }

        var check = new ToolCheck(null, null);
        Checks[key] = (stamp, check);
        return check;
    }

    // Forgets what the checks found (the tests')
    internal static void ForgetChecks()
    {
        Checks.Clear();
    }

    private static string? NonEmpty(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();

    // Paths by their UTF-8 bytes, Python's order of str: string.CompareOrdinal goes by UTF-16 units, which puts characters past the BMP elsewhere
    private sealed class Utf8Order : IComparer<string>
    {
        public static readonly Utf8Order Instance = new();

        public int Compare(string? x, string? y)
        {
            return Encoding.UTF8.GetBytes(x ?? string.Empty).AsSpan().SequenceCompareTo(Encoding.UTF8.GetBytes(y ?? string.Empty));
        }
    }
}
