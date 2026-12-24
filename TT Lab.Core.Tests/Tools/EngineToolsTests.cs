using System.Text;
using TT_Lab.Tests.Support;
using TT_Lab.Tools.Engine;
using TT_Lab.Tools.Engine.Components;
using TT_Lab.Tools.Install;

namespace TT_Lab.Tests.Tools;

// The engine's tools: the pins this TT Lab embeds, where the tools are and whose they are, the components Install the tools installs them
// with, and the decomp's trees, all through FakeEngine (made-up archives served by FakeHttp, uv, git and the toolchain's programs scripted)
public sealed class EngineToolsTests
{
    // scripts/tests/test_fetch_tools.py asserts the same hash of the same tree: the C# and Python tree hashes are one
    public const string MadeUpTreeSha256 = "460c689eee81efe24af24d77f5addba4fabcc7082fff220ed07134b962f356bd";

    public static readonly (string Path, string Text)[] MadeUpTree =
    [
        ("README.md", "# A made-up decomp\n"),
        ("src/game/a.cpp", "int a = 1;\n"),
        ("src/game-b.cpp", "int b;\n"),
        ("include/game/a.h", "extern int a;\n"),
        ("tools/build.py", "print(\"build\")\n")
    ];

    [Fact]
    public void ThePinsFileHasItsShape()
    {
        var pins = EnginePins.Current;

        Assert.Empty(pins.Problems());
        Assert.Matches("^[0-9a-f]{40}$", pins.Decomp.Commit);
        Assert.Matches("^[0-9a-f]{64}$", pins.Decomp.TreeSha256);
        Assert.Equal("Smartkin/twinsanity-reversed", pins.Decomp.Repository);
        Assert.Equal(1, pins.Decomp.ContractVersion);
        Assert.Matches(@"^v\d+\.\d+\.\d+$", pins.Toolchain.Version);
        Assert.All(new[] { pins.Toolchain, pins.Uv }, release =>
        {
            Assert.NotNull(release.Linux);
            Assert.NotNull(release.Windows);
            Assert.All(new[] { release.Linux!, release.Windows! }, asset =>
            {
                Assert.Matches("^[0-9a-f]{64}$", asset.Sha256);
                Assert.DoesNotContain("latest/", asset.Url);
                Assert.StartsWith("https://github.com/", asset.Url);
                Assert.True(asset.Size > 1 << 20);
            });
        });
        Assert.Matches(@"^\d+\.\d+\.\d+$", pins.PythonVersion);
        Assert.Contains("splat64", pins.LockText);
        Assert.DoesNotContain('\r', pins.LockText);
        Assert.Equal(pins.Requirements.Sha256[..12], pins.LockKey);
    }

    [Fact]
    public void PinsOfARollingReleaseOrMissingASystemAreTold()
    {
        var pins = EnginePins.Current;
        var broken = pins with
        {
            Toolchain = pins.Toolchain with { Version = "latest", Windows = null },
            Uv = pins.Uv with { Linux = pins.Uv.Linux! with { Sha256 = "abc" } },
            Decomp = pins.Decomp with { Commit = "497a36c" },
            PythonVersion = "3.14",
            LockText = pins.LockText + "\n"
        };

        var problems = broken.Problems();

        Assert.Contains(problems, problem => problem.Contains("'latest' isn't a tagged release"));
        Assert.Contains(problems, problem => problem.Contains("no archive for Windows"));
        Assert.Contains(problems, problem => problem.Contains("uv's Linux archive"));
        Assert.Contains(problems, problem => problem.Contains("497a36c isn't 40 hex digits"));
        Assert.Contains(problems, problem => problem.Contains("isn't one exact version"));
        Assert.Contains(problems, problem => problem.Contains("isn't the lock pinned"));
    }

    [Fact]
    public void PinsReadTheirFormatAndRefuseOthers()
    {
        var json = """
            {
              "Format": 1,
              "Decomp": { "Repository": "a/b", "Commit": "0123456789abcdef0123456789abcdef01234567", "TreeSha256": "x", "ContractVersion": 1, "Files": 2, "Bytes": 3 },
              "KnownCommits": [ { "Repository": "a/b", "Commit": "1123456789abcdef0123456789abcdef01234567", "TreeSha256": "y", "ContractVersion": 1, "Files": 2, "Bytes": 3 } ],
              "Toolchain": { "Version": "v2.0.0", "DiskBytes": 5, "Assets": { "Linux": { "Name": "l.tar.gz", "Url": "https://x/l.tar.gz", "Size": 7, "Sha256": "AB" } } },
              "Uv": { "Version": "0.13.1", "Assets": {} },
              "Python": { "Version": "3.14.6" },
              "Requirements": { "Lock": "decomp-requirements.lock", "Sha256": "s", "RequirementsSha256": "r" }
            }
            """.ReplaceLineEndings("\n");

        var pins = EnginePins.Parse(json, "a\r\nb\r\n");

        Assert.Equal("0123456789abcdef0123456789abcdef01234567", pins.Decomp.Commit);
        Assert.Equal("y", pins.FindCommit("1123456789ABCDEF0123456789ABCDEF01234567")!.TreeSha256);
        Assert.Null(pins.FindCommit("2123456789abcdef0123456789abcdef01234567"));
        Assert.Equal("ab", pins.Toolchain.For(false)!.Sha256);
        Assert.Null(pins.Toolchain.For(true));
        Assert.Equal(5, pins.Toolchain.DiskBytes);
        Assert.Equal("a\nb\n", pins.LockText);
        Assert.Throws<InvalidDataException>(() => EnginePins.Parse(json.Replace("\"Format\": 1", "\"Format\": 2"), ""));
        Assert.Throws<InvalidDataException>(() => EnginePins.Parse(json.Replace("\"Files\": 2, \"Bytes\": 3 },\n  \"KnownCommits\"", "\"Files\": \"2\", \"Bytes\": 3 },\n  \"KnownCommits\""), ""));
        Assert.Throws<InvalidDataException>(() => EnginePins.Parse("{", ""));
    }

    [Fact]
    public void TheTreeHashIsSha256sumsLinesSortedByteByByte()
    {
        var files = MadeUpTree.Select(file => (file.Path, FakeEngine.Sha256(Encoding.UTF8.GetBytes(file.Text)))).ToList();

        Assert.Equal(MadeUpTreeSha256, EngineTools.TreeSha256(files));
        // Whatever order they come in
        files.Reverse();
        Assert.Equal(MadeUpTreeSha256, EngineTools.TreeSha256(files));

        var folder = Path.Combine(Path.GetTempPath(), "TT Lab Tests", $"tree_{Guid.NewGuid():N}");
        try
        {
            foreach (var (path, text) in MadeUpTree)
            {
                Directory.CreateDirectory(Path.GetDirectoryName(Path.Combine(folder, path))!);
                File.WriteAllText(Path.Combine(folder, path), text);
            }

            Assert.Equal(MadeUpTreeSha256, EngineTools.TreeSha256(folder));
            File.WriteAllText(Path.Combine(folder, "README.md"), "# A made-up decomp\r\n");
            Assert.NotEqual(MadeUpTreeSha256, EngineTools.TreeSha256(folder));
        }
        finally
        {
            ToolFolders.DeleteTree(folder);
        }
    }

    // TT_LAB_DECOMP wins over the clone's preference, empty values are none, TT_LAB_DECOMP_COMMIT is read
    [Fact]
    public void TheEnvironmentWinsOverThePreferences()
    {
        var preferences = new Dictionary<string, string>
        {
            [Preferences.EngineToolchainPath] = "/home/me/ps2dev",
            [Preferences.EnginePythonPath] = " ",
            [Preferences.DecompClonePath] = "/home/me/decomp"
        };
        var environment = new Dictionary<string, string?> { [EngineTools.DecompCloneVariable] = "/srv/decomp", [EngineTools.DecompCommitVariable] = "" };

        var options = EngineTools.FromEnvironment(name => environment.GetValueOrDefault(name), name => preferences[name], "/u", "/e", EnginePins.Current, false);

        Assert.Equal("/home/me/ps2dev", options.OwnToolchain);
        Assert.Null(options.OwnPython);
        Assert.Equal("/srv/decomp", options.DecompClone);
        Assert.True(options.CloneFromEnvironment);
        Assert.Null(options.DecompCommit);
        Assert.Equal(Path.Combine("/u", "ps2dev", EnginePins.Current.Toolchain.Version), options.InstalledToolchain);
        Assert.Equal("/home/me/ps2dev", options.Toolchain);

        environment.Clear();
        environment[EngineTools.DecompCommitVariable] = "abcdef1";
        options = EngineTools.FromEnvironment(name => environment.GetValueOrDefault(name), name => preferences[name], "/u", "/e", EnginePins.Current, false);

        Assert.Equal("/home/me/decomp", options.DecompClone);
        Assert.False(options.CloneFromEnvironment);
        Assert.Equal("abcdef1", options.DecompCommit);
    }

    [Fact]
    public async Task MissingToolsAreNamed()
    {
        using var engine = new FakeEngine();

        var resolution = await EngineTools.ResolveAsync();

        Assert.False(resolution.IsReady);
        Assert.Contains(resolution.Problems, problem => problem.Contains("The PS2 toolchain isn't installed") && problem.Contains("ps2dev v2.0.0"));
        Assert.Contains(resolution.Problems, problem => problem.Contains("uv isn't installed"));
        Assert.Contains(resolution.Problems, problem => problem.Contains("Python 3.14.6 isn't installed"));
        Assert.Contains(resolution.Problems, problem => problem.Contains("The decomp's Python packages aren't installed"));
        Assert.All(resolution.Problems, problem => Assert.Contains("Tools > Install the tools", problem));
        Assert.Empty(engine.Commands);
    }

    [Fact]
    public async Task InstallingTheToolsMakesThemResolve()
    {
        using var engine = new FakeEngine();
        using var context = engine.Context();

        var report = await ToolsInstaller.InstallAsync(engine.Components, context, CancellationToken.None);

        Assert.True(report.Succeeded, string.Join("; ", report.Results.Select(result => $"{result.Component.Name}: {result.Outcome} {result.Detail}")));
        Assert.Equal([EngineComponents.Decomp, EngineComponents.Toolchain, EngineComponents.Uv, EngineComponents.Python, EngineComponents.DecompPackages],
            report.Results.Select(result => result.Component.Id));
        var resolution = await EngineTools.ResolveAsync();
        Assert.True(resolution.IsReady, string.Join("; ", resolution.Problems));
        var toolset = resolution.Toolset!;
        var options = engine.Options;
        Assert.Equal(Path.Combine(engine.UserRoot, "ps2dev", "v2.0.0"), toolset.Ps2Dev);
        Assert.Equal(Path.Combine(toolset.Ps2Dev, "ps2sdk"), toolset.Ps2Sdk);
        Assert.Equal(options.VenvPython, toolset.Python);
        Assert.Equal(Path.Combine(engine.UserRoot, "venvs", engine.Pins.LockKey, "bin"), toolset.VenvBin);
        Assert.Equal(Path.Combine(engine.UserRoot, "uv", "0.13.1", "uv"), toolset.Uv);
        Assert.False(toolset.OwnToolchain || toolset.OwnPython);
        Assert.Empty(resolution.Warnings);
        // The toolchain's link kept, the decomp's tree there and checked
        Assert.True(File.Exists(Path.Combine(toolset.Ps2Dev, "ee", "bin", EngineToolsOptions.CompilerName)));
        if (!OperatingSystem.IsWindows())
        {
            Assert.Equal($"../ee/bin/{EngineToolsOptions.CompilerName}", new FileInfo(Path.Combine(toolset.Ps2Dev, "bin", "ee-g++")).LinkTarget);
        }

        Assert.Equal(engine.TreeSha256, EngineTools.TreeSha256(options.UserDecomp(FakeEngine.Commit)));
        Assert.Equal(1, engine.Http.RequestsOf($"https://codeload.github.com/{FakeEngine.Repository}/tar.gz/{FakeEngine.Commit}"));

        // uv's commands: its environment its own, the Pythons in the tools root, the packages by their hashes from the lock written into the venv
        var uv = engine.CommandsOf("uv");
        Assert.Equal(3, uv.Count);
        Assert.Equal(["python", "install", "3.14.6", "--no-bin"], uv[0].Arguments);
        Assert.Equal(["venv", "--no-project", "--python", "3.14.6", options.Venv], uv[1].Arguments);
        Assert.Equal(["pip", "sync", "--require-hashes", "--python", options.VenvPython, Path.Combine(options.Venv, DecompPackagesComponent.LockFileName)], uv[2].Arguments);
        Assert.All(uv, command =>
        {
            Assert.Equal("1", command.Environment["UV_NO_CONFIG"]);
            Assert.Equal(Path.Combine(engine.UserRoot, "python"), command.Environment["UV_PYTHON_INSTALL_DIR"]);
            Assert.Equal(Path.Combine(engine.UserRoot, "cache", "uv"), command.Environment["UV_CACHE_DIR"]);
            Assert.Equal("only-managed", command.Environment["UV_PYTHON_PREFERENCE"]);
            Assert.Equal(engine.UserRoot, command.WorkingDirectory);
        });
        Assert.Null(uv[0].Environment["UV_PYTHON_DOWNLOADS"]);
        Assert.Equal("manual", uv[1].Environment["UV_PYTHON_DOWNLOADS"]);
        Assert.Equal("manual", uv[2].Environment["UV_PYTHON_DOWNLOADS"]);
        Assert.Equal(FakeEngine.LockText, File.ReadAllText(Path.Combine(options.Venv, DecompPackagesComponent.LockFileName)));
        Assert.Equal(["--version"], Assert.Single(engine.CommandsOf(EngineToolsOptions.CompilerName)).Arguments);

        // A second install finds everything installed, and so does the next resolution (g++ asked once)
        var commands = engine.Commands.Count;
        var requests = engine.Http.Requests;
        var again = await ToolsInstaller.InstallAsync(engine.Components, context, CancellationToken.None);
        Assert.All(again.Results, result => Assert.Equal(ToolOutcome.UpToDate, result.Outcome));
        Assert.True((await EngineTools.ResolveAsync()).IsReady);
        Assert.Equal(commands, engine.Commands.Count);
        Assert.Equal(requests, engine.Http.Requests);
        Assert.All(engine.Components, component => Assert.Equal(ToolState.Installed, component.Status(context).State));
    }

    [Fact]
    public async Task ReinstallingThePackagesMakesTheVenvAnew()
    {
        using var engine = new FakeEngine();
        using (var context = engine.Context())
        {
            await ToolsInstaller.InstallAsync(engine.Components, context, CancellationToken.None);
        }

        var leftover = Path.Combine(engine.Options.Venv, "leftover.txt");
        File.WriteAllText(leftover, "");
        using (var context = engine.Context(reinstall: new HashSet<string> { EngineComponents.DecompPackages, EngineComponents.Python }))
        {
            var report = await ToolsInstaller.InstallAsync([engine.Component(EngineComponents.Python), engine.Component(EngineComponents.DecompPackages)],
                context, CancellationToken.None);
            Assert.All(report.Results, result => Assert.Equal(ToolOutcome.Installed, result.Outcome));
        }

        Assert.False(File.Exists(leftover));
        Assert.Contains("--reinstall", engine.CommandsOf("uv").Last(command => command.Arguments[0] == "python").Arguments);
        Assert.True((await EngineTools.ResolveAsync()).IsReady);
    }

    [Fact]
    public async Task AFailedPackagesInstallLeavesNoVenv()
    {
        using var engine = new FakeEngine();
        engine.Handle(command => command.Arguments is ["pip", "sync", ..], process =>
        {
            process.WriteLine("error: Hash mismatch for `ninja==1.13.2`");
            return Task.FromResult(1);
        });
        using var context = engine.Context();

        var report = await ToolsInstaller.InstallAsync(engine.Components, context, CancellationToken.None);

        var packages = report.Results.Single(result => result.Component.Id == EngineComponents.DecompPackages);
        Assert.Equal(ToolOutcome.Failed, packages.Outcome);
        Assert.Contains("Hash mismatch", packages.Detail);
        Assert.False(Directory.Exists(engine.Options.Venv));
        Assert.Equal(ToolState.Missing, engine.Component(EngineComponents.DecompPackages).Status(context).State);
    }

    [Fact]
    public async Task YourOwnToolchainAndPythonResolveWithoutInstalls()
    {
        using var engine = new FakeEngine();
        var toolchain = engine.MakeOwnToolchain();
        var python = engine.MakeOwnPython();
        using var context = engine.Context();

        var resolution = await EngineTools.ResolveAsync();

        Assert.True(resolution.IsReady, string.Join("; ", resolution.Problems));
        Assert.Equal(new EngineToolset(toolchain, Path.Combine(toolchain, "ps2sdk"), python, null, null, true, true), resolution.Toolset);
        var python3 = engine.CommandsOf("python").Single();
        Assert.Equal(["-I", "-c"], python3.Arguments.Take(2));
        Assert.Contains("splat", python3.Arguments[2]);
        // The rows say whose they are, uv isn't needed
        var states = engine.Components.ToDictionary(component => component.Id, component => component.Status(context));
        Assert.Equal(ToolState.Overridden, states[EngineComponents.Toolchain].State);
        Assert.Equal(toolchain, states[EngineComponents.Toolchain].Detail);
        Assert.Equal(ToolState.Overridden, states[EngineComponents.Python].State);
        Assert.Equal(ToolState.Overridden, states[EngineComponents.DecompPackages].State);
        Assert.Equal(ToolState.Overridden, states[EngineComponents.Uv].State);
        Assert.Equal("Not needed", states[EngineComponents.Uv].Label);
        Assert.Equal(ToolState.Missing, states[EngineComponents.Decomp].State);

        // Installing them does nothing
        var report = await ToolsInstaller.InstallAsync(engine.Components.Where(component => component.Id != EngineComponents.Decomp).ToList(), context,
            CancellationToken.None);
        Assert.All(report.Results, result => Assert.Equal(ToolOutcome.UpToDate, result.Outcome));
        Assert.Equal(0, engine.Http.Requests);
    }

    [Fact]
    public async Task YourOwnPythonsMissingPackagesAndOldVersionAreNamed()
    {
        using var engine = new FakeEngine();
        engine.MakeOwnToolchain();
        var python = engine.MakeOwnPython();
        engine.OwnPythonMissing.AddRange(["splat", "ninja"]);

        var missing = await EngineTools.ResolveAsync();

        Assert.False(missing.IsReady);
        Assert.Contains(missing.Problems, problem => problem.Contains(python) && problem.Contains("lacks splat, ninja") && problem.Contains("never installs into"));

        // Asked again: it can have been installed meanwhile
        engine.OwnPythonMissing.Clear();
        engine.OwnPythonVersion = "3.9.1";
        var old = await EngineTools.ResolveAsync();
        Assert.Contains(old.Problems, problem => problem.Contains("is 3.9.1") && problem.Contains("3.10 or newer"));

        File.Delete(python);
        Assert.Contains((await EngineTools.ResolveAsync()).Problems, problem => problem.Contains($"{python} (Preferences > Engine) isn't there"));
    }

    [Fact]
    public async Task AnotherGccIsAWarningAndOneThatDoesntRunAProblem()
    {
        using var engine = new FakeEngine(windows: true);
        engine.MakeOwnToolchain();
        engine.MakeOwnPython();
        engine.GccVersion = "mips64r5900el-ps2-elf-g++ (GCC) 14.2.0";

        var older = await EngineTools.ResolveAsync();

        Assert.True(older.IsReady);
        Assert.Contains(older.Warnings, warning => warning.Contains("14.2.0") && warning.Contains("GCC 15"));

        // Asked once while the compiler stays the same file
        Assert.True((await EngineTools.ResolveAsync()).IsReady);
        Assert.Single(engine.CommandsOf(EngineToolsOptions.CompilerName));

        // Without MSYS2's DLLs Windows doesn't start the toolchain's programs
        File.SetLastWriteTimeUtc(engine.Options.CompilerOf(engine.Options.OwnToolchain!), DateTime.UtcNow.AddMinutes(1));
        engine.Handle(command => command.Arguments is ["--version"], _ => Task.FromResult(unchecked((int)0xC0000135)));
        var broken = await EngineTools.ResolveAsync();
        Assert.False(broken.IsReady);
        Assert.Contains(broken.Problems, problem => problem.Contains("doesn't run") && problem.Contains("MSYS2's DLLs"));
    }

    [Fact]
    public async Task PristineTreesComeFromGitHubCheckedByTheirTreeHash()
    {
        using var engine = new FakeEngine();

        var tree = await EngineTools.PristineTreeAsync(FakeEngine.Commit, engine.TreeSha256, CancellationToken.None);

        Assert.Equal(engine.Options.UserDecomp(FakeEngine.Commit), tree);
        Assert.Equal(engine.PristineFiles.Keys.Order(StringComparer.Ordinal),
            Directory.EnumerateFiles(tree, "*", SearchOption.AllDirectories).Select(file => Path.GetRelativePath(tree, file).Replace('\\', '/')).Order(StringComparer.Ordinal));
        Assert.Equal(engine.PristineFiles["src/game/a.cpp"], File.ReadAllText(Path.Combine(tree, "src", "game", "a.cpp")));
        Assert.Empty(Directory.EnumerateFiles(Path.Combine(engine.UserRoot, ToolInstallContext.DownloadsFolder)));

        // Found again without asking GitHub, and the one shipped next to the executable first
        Assert.Equal(tree, await EngineTools.PristineTreeAsync(FakeEngine.Commit, engine.TreeSha256, CancellationToken.None));
        Assert.Equal(1, engine.Http.Requests);
        var shipped = engine.Options.ShippedDecomp(FakeEngine.Commit);
        CopyFolder(tree, shipped);
        Assert.Equal(shipped, await EngineTools.PristineTreeAsync(FakeEngine.Commit, engine.TreeSha256, CancellationToken.None));
        Assert.Equal(ToolState.Installed, engine.Component(EngineComponents.Decomp).Status(engine.Context()).State);
        Assert.Contains("shipped with TT Lab", engine.Component(EngineComponents.Decomp).Status(engine.Context()).Detail);

        // A tree that isn't the commit's is passed over
        File.AppendAllText(Path.Combine(shipped, "README.md"), "changed\n");
        Assert.Equal(tree, await EngineTools.PristineTreeAsync(FakeEngine.Commit, engine.TreeSha256, CancellationToken.None));
    }

    [Fact]
    public async Task PristineTreesComeFromYourClone()
    {
        using var engine = new FakeEngine();
        var clone = engine.MakeClone();

        var tree = await EngineTools.PristineTreeAsync(FakeEngine.Commit, engine.TreeSha256, CancellationToken.None);

        Assert.Equal(engine.TreeSha256, EngineTools.TreeSha256(tree));
        var git = Assert.Single(engine.CommandsOf("git"));
        Assert.Equal(["-C", clone, "archive", "--format=tar.gz", "-o"], git.Arguments.Take(5));
        Assert.Equal(FakeEngine.Commit, git.Arguments[^1]);
        Assert.Equal(0, engine.Http.Requests);
        Assert.Equal(ToolState.Overridden, engine.Component(EngineComponents.Decomp).Status(engine.Context()).State);

        // A commit the clone hasn't fetched
        var refused = await Assert.ThrowsAsync<ToolInstallException>(() =>
            EngineTools.PristineTreeAsync("fedcba9876543210fedcba9876543210fedcba98", null, CancellationToken.None));
        Assert.Contains("couldn't take the decomp's fedcba9876543210fedcba9876543210fedcba98 out of your clone", refused.Message);
        Assert.Contains("not a valid object name", refused.Message);
    }

    [Fact]
    public async Task ATreeOfAnotherHashIsRefusedAndLeavesNothing()
    {
        using var engine = new FakeEngine();
        var wrong = new string('0', 64);

        var refused = await Assert.ThrowsAsync<ToolInstallException>(() => EngineTools.PristineTreeAsync(FakeEngine.Commit, wrong, CancellationToken.None));

        Assert.Contains(engine.TreeSha256, refused.Message);
        Assert.Contains(wrong, refused.Message);
        Assert.False(Directory.Exists(Path.Combine(engine.UserRoot, "decomp", FakeEngine.Commit)));
        Assert.Empty(Directory.EnumerateFileSystemEntries(Path.Combine(engine.UserRoot, "decomp")));
        Assert.Empty(Directory.EnumerateFiles(Path.Combine(engine.UserRoot, ToolInstallContext.DownloadsFolder)));
    }

    [Fact]
    public async Task ACommitGitHubLacksNamesTheCloneSetting()
    {
        using var engine = new FakeEngine();

        var refused = await Assert.ThrowsAsync<ToolInstallException>(() =>
            EngineTools.PristineTreeAsync("fedcba9876543210fedcba9876543210fedcba98", null, CancellationToken.None));

        Assert.Contains("GitHub has no commit fedcba9876543210fedcba9876543210fedcba98", refused.Message);
        Assert.Contains("Preferences > Engine", refused.Message);
        Assert.Contains(EngineTools.DecompCloneVariable, refused.Message);
    }

    [Fact]
    public async Task GitHubsFailuresAreTriedAgain()
    {
        using var engine = new FakeEngine();
        engine.Http.BreakNext($"https://codeload.github.com/{FakeEngine.Repository}/tar.gz/{FakeEngine.Commit}", 2);

        var tree = await EngineTools.PristineTreeAsync(FakeEngine.Commit, engine.TreeSha256, CancellationToken.None);

        Assert.Equal(engine.TreeSha256, EngineTools.TreeSha256(tree));
        Assert.Equal(3, engine.Http.Requests);
    }

    // A commit TT_LAB_DECOMP_COMMIT names in place of the pin is checked by its pin when TT Lab knows it
    [Fact]
    public void TheSourcesCommitIsThePinsUnlessTheDevelopmentVariableNamesAnother()
    {
        using var engine = new FakeEngine();

        Assert.Equal((FakeEngine.Commit, engine.TreeSha256), EngineTools.SourcesCommit());

        engine.Options = engine.Options with { DecompCommit = "fedcba9876543210fedcba9876543210fedcba98" };
        Assert.Equal(("fedcba9876543210fedcba9876543210fedcba98", (string?)null), EngineTools.SourcesCommit());

        engine.Options = engine.Options with
        {
            DecompCommit = "1111111111111111111111111111111111111111",
            Pins = engine.Pins with { KnownCommits = [engine.Pins.Decomp with { Commit = "1111111111111111111111111111111111111111", TreeSha256 = "old" }] }
        };
        Assert.Equal(("1111111111111111111111111111111111111111", "old"), EngineTools.SourcesCommit());
    }

    [Fact]
    public async Task AToolchainOfAnotherPinIsOutdated()
    {
        using var engine = new FakeEngine();
        var older = Path.Combine(engine.UserRoot, "ps2dev", "v1.2.0");
        Directory.CreateDirectory(older);
        ToolFolders.WriteMarker(older, new ToolFolders.Marker(EngineComponents.Toolchain, "v1.2.0", null));
        using var context = engine.Context();

        var status = engine.Component(EngineComponents.Toolchain).Status(context);

        Assert.Equal(ToolState.Outdated, status.State);
        Assert.Contains("v1.2.0 is installed", status.Detail);
        Assert.Contains("v2.0.0", status.Detail);
        var report = await ToolsInstaller.InstallAsync([engine.Component(EngineComponents.Toolchain)], context, CancellationToken.None);
        Assert.True(report.Succeeded);
        Assert.True(Directory.Exists(older));
        Assert.Equal(ToolState.Installed, engine.Component(EngineComponents.Toolchain).Status(context).State);
    }

    // Windows: the zip's uv.exe at its top, .exe programs, the venv's Scripts, MSYS2's DLLs, nothing registered with Windows
    [Fact]
    public async Task TheWindowsToolsInstallUnderTheirNames()
    {
        using var engine = new FakeEngine(windows: true);
        using var context = engine.Context();

        Assert.Equal([EngineComponents.Decomp, EngineComponents.Toolchain, EngineComponents.Msys2Dlls, EngineComponents.Uv, EngineComponents.Python,
            EngineComponents.DecompPackages], engine.Components.Select(component => component.Id));
        var report = await ToolsInstaller.InstallAsync(engine.Components, context, CancellationToken.None);

        Assert.True(report.Succeeded, string.Join("; ", report.Results.Select(result => $"{result.Component.Name}: {result.Outcome} {result.Detail}")));
        // MSYS2's DLLs after the toolchain, the sources and the packages it runs with
        Assert.Equal(EngineComponents.Msys2Dlls, report.Results[^1].Component.Id);
        var resolution = await EngineTools.ResolveAsync();
        Assert.True(resolution.IsReady, string.Join("; ", resolution.Problems));
        Assert.Equal(Path.Combine(engine.UserRoot, "uv", "0.13.1", "uv.exe"), resolution.Toolset!.Uv);
        Assert.Equal(Path.Combine(engine.Options.Venv, "Scripts", "python.exe"), resolution.Toolset.Python);
        Assert.EndsWith(Path.Combine("cpython-3.14.6-windows-x86_64-none", "python.exe"), engine.Options.ManagedPython);
        Assert.Contains("--no-registry", engine.CommandsOf("uv")[0].Arguments);
        var dlls = engine.CommandsOf("python").Single(command => command.Arguments.Any(argument => argument.EndsWith("toolchain_dlls.py")));
        Assert.Equal(resolution.Toolset.Python, dlls.FileName);
        Assert.Equal(engine.Options.InstalledToolchain, dlls.Environment["PS2DEV"]);
        Assert.Equal(engine.Options.Msys2Folder, dlls.WorkingDirectory);
        Assert.Equal(engine.PristineFiles["tools/toolchain_dlls.py"], File.ReadAllText(Path.Combine(engine.Options.Msys2Folder, "tools", "toolchain_dlls.py")));
        Assert.True(File.Exists(Path.Combine(engine.Options.Msys2Folder, "tools", "local_config.py")));
        Assert.Equal(ToolState.Installed, engine.Component(EngineComponents.Msys2Dlls).Status(context).State);
    }

    // They go into the user's own toolchain, which is offered unticked
    [Fact]
    public async Task Msys2DllsAreAskedFirstForYourOwnToolchain()
    {
        using var engine = new FakeEngine(windows: true);
        var toolchain = engine.MakeOwnToolchain();
        engine.MakeOwnPython();
        using var context = engine.Context();
        var dlls = engine.Component(EngineComponents.Msys2Dlls);

        var status = dlls.Status(context);

        Assert.Equal(ToolState.Missing, status.State);
        Assert.True(status.AskFirst);
        Assert.Contains(toolchain, status.Detail);

        var report = await ToolsInstaller.InstallAsync([engine.Component(EngineComponents.Decomp), dlls], context, CancellationToken.None);
        Assert.True(report.Succeeded, string.Join("; ", report.Results.Select(result => $"{result.Component.Name}: {result.Outcome} {result.Detail}")));
        Assert.True(File.Exists(Path.Combine(toolchain, "ee", "bin", Msys2DllsComponent.SentinelDll)));
        Assert.Equal(engine.Options.OwnPython, engine.CommandsOf("python").Last().FileName);
        Assert.Equal(ToolState.Installed, dlls.Status(context).State);
    }

    [Fact]
    public void ToolsInstallOffersTheEnginesComponents()
    {
        var ids = ToolComponents.All.Select(component => component.Id).ToList();

        Assert.Contains("twinmusic", ids);
        Assert.Equal(EngineComponents.Create(OperatingSystem.IsWindows(), () => EngineTools.Options).Select(component => component.Id),
            ids.Where(id => EngineComponents.All.Any(component => component.Id == id)));
        Assert.Equal(OperatingSystem.IsWindows(), ids.Contains(EngineComponents.Msys2Dlls));
    }

    // uv's own variables would decide what's installed where: only the network's stay
    [Fact]
    public void UvsCommandsLeaveTheUsersUvAndPythonVariablesOut()
    {
        using var engine = new FakeEngine();
        var name = $"UV_TT_LAB_TEST_{Guid.NewGuid():N}";
        Environment.SetEnvironmentVariable(name, "1");
        try
        {
            var command = EngineTools.Uv(engine.Options, false, "pip", "list");

            Assert.True(command.Environment.ContainsKey(name));
            Assert.Null(command.Environment[name]);
            Assert.Equal(engine.Options.UvExecutable, command.FileName);
            Assert.Equal(["pip", "list"], command.Arguments);
            if (Environment.GetEnvironmentVariable("VIRTUAL_ENV") != null)
            {
                Assert.Null(command.Environment["VIRTUAL_ENV"]);
            }
        }
        finally
        {
            Environment.SetEnvironmentVariable(name, null);
        }
    }

    private static void CopyFolder(string source, string destination)
    {
        foreach (var file in Directory.EnumerateFiles(source, "*", SearchOption.AllDirectories))
        {
            var target = Path.Combine(destination, Path.GetRelativePath(source, file));
            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            File.Copy(file, target);
        }
    }
}
