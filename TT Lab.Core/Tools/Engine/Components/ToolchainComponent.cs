using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using TT_Lab.Tools.Install;
using TT_Lab.Util;

namespace TT_Lab.Tools.Engine.Components;

// ps2dev's toolchain at its pinned tag (never the rolling "latest" prerelease, whose assets get replaced in place): the archive's ps2dev/
// folder into <user>/ps2dev/<tag>, PS2DEV, its relative links kept (copies on Windows), installed as a PinnedArchiveComponent of the pins the
// options have when asked. The preferences' own toolchain stands in for it
internal sealed class ToolchainComponent : ToolComponent
{
    private readonly Func<EngineToolsOptions> _options;

    public ToolchainComponent(Func<EngineToolsOptions> options)
    {
        _options = options;
    }

    public override string Id => EngineComponents.Toolchain;

    public override string Name => "PS2 toolchain";

    public override string Description => "ps2dev's GCC and PS2SDK, what the engine's C++ is compiled and linked with";

    public override string Pin => _options().Pins.Toolchain.Version;

    public override long DownloadBytes => Archive.Of(_options()).DownloadBytes;

    public override long DiskBytes => Archive.Of(_options()).DiskBytes;

    public override ToolRoot Root => ToolRoot.User;

    public override ToolStatus Status(ToolInstallContext context)
    {
        var options = _options.In(context);
        if (options.OwnToolchain is { } own)
        {
            return new ToolStatus(ToolState.Overridden, File.Exists(options.CompilerOf(own)) ? own : $"{own}, which has no ee/bin/{EngineToolsOptions.CompilerName}");
        }

        var archive = Archive.Of(options);
        return archive.Status(context).OrOutdated(archive, context, "builds with");
    }

    public override Task<ToolOutcome> InstallAsync(ToolInstallContext context, CancellationToken cancellationToken)
    {
        var options = _options.In(context);
        return options.OwnToolchain != null ? Task.FromResult(ToolOutcome.UpToDate) : Archive.Of(options).InstallAsync(context, cancellationToken);
    }

    private sealed class Archive : PinnedArchiveComponent
    {
        private readonly bool _windows;

        private Archive(EngineToolsOptions options)
            : base(EngineComponents.Toolchain, "PS2 toolchain", string.Empty, options.Pins.Toolchain.Version, options.Pins.Toolchain.For(options.Windows),
                $"ps2dev/{options.Pins.Toolchain.Version}")
        {
            _windows = options.Windows;
            StripSingleTopFolder = true;
            Links = LinkPolicy.Keep;
            DiskEstimate = options.Pins.Toolchain.DiskBytes;
        }

        public static Archive Of(EngineToolsOptions options) => new(options);

        protected override void Check(string folder)
        {
            var compiler = Path.Combine(folder, "ee", "bin", EngineToolsOptions.CompilerName + (_windows ? ".exe" : string.Empty));
            if (!File.Exists(compiler))
            {
                throw new ToolInstallException($"{Asset?.Name} has no ps2dev/ee/bin/{Path.GetFileName(compiler)}: it isn't ps2dev's toolchain");
            }
        }
    }
}
