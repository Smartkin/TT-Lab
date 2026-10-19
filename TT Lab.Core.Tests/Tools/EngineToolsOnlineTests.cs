using TT_Lab.Tools.Engine;
using TT_Lab.Tools.Engine.Components;
using TT_Lab.Tools.Install;
using Xunit.Abstractions;

namespace TT_Lab.Tests.Tools;

// The engine's real pins installed over the network into a temporary tools root, then the toolchain's g++ and the decomp's packages run: the
// only check of the Windows toolchain and MSYS2's DLLs from here. Only when TT_LAB_ONLINE_TESTS is 1 (CI's online-tests input), nothing
// otherwise; it needs the pinned decomp commit on GitHub
public sealed class EngineToolsOnlineTests(ITestOutputHelper output)
{
    public const string Variable = "TT_LAB_ONLINE_TESTS";

    [Fact]
    public async Task ThePinnedToolsInstallAndRun()
    {
        if (Environment.GetEnvironmentVariable(Variable) != "1")
        {
            output.WriteLine($"{Variable} isn't 1, nothing is installed");
            return;
        }

        var root = Path.Combine(Path.GetTempPath(), "TT Lab Online Tests", Guid.NewGuid().ToString("N"));
        var options = new EngineToolsOptions { UserRoot = Path.Combine(root, "user"), ExecutableRoot = Path.Combine(root, "exe"), Pins = EnginePins.Current };
        using var use = EngineTools.Use(() => options);
        try
        {
            using var context = new ToolInstallContext(options.UserRoot, options.ExecutableRoot);
            var report = await ToolsInstaller.InstallAsync(EngineComponents.Create(OperatingSystem.IsWindows(), () => options), context, CancellationToken.None);
            foreach (var result in report.Results)
            {
                output.WriteLine($"{result.Component.Name}: {result.Outcome} {result.Detail}");
            }

            Assert.True(report.Succeeded);
            var resolution = await EngineTools.ResolveAsync();
            Assert.True(resolution.IsReady, string.Join("; ", resolution.Problems));
            Assert.Empty(resolution.Warnings);
            var toolset = resolution.Toolset!;

            var gcc = await EngineProcesses.RunAsync(new EngineCommand(options.CompilerOf(toolset.Ps2Dev), ["--version"]), CancellationToken.None);
            output.WriteLine(gcc.Tail());
            Assert.True(gcc.Succeeded);
            var imports = await EngineProcesses.RunAsync(new EngineCommand(toolset.Python, ["-I", "-c", "import splat, spimdisasm, rabbitizer, ninja; print('imported')"]),
                CancellationToken.None);
            output.WriteLine(imports.Tail());
            Assert.Equal("imported", imports.Output.Last());
            Assert.Equal(options.Pins.Decomp.TreeSha256, EngineTools.TreeSha256(options.UserDecomp(options.Pins.Decomp.Commit)));
        }
        finally
        {
            ToolFolders.DeleteTree(root);
        }
    }
}
