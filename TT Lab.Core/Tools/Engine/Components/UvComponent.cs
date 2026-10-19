using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using TT_Lab.Tools.Install;

namespace TT_Lab.Tools.Engine.Components;

// uv at its pinned release into <user>/uv/<version>, what installs the Python and the decomp's packages (the Linux archive has its programs in
// a folder of its own, the Windows zip at its top), installed as a PinnedArchiveComponent of the pins the options have when asked. The user's
// own Python needs none
public sealed class UvComponent : ToolComponent
{
    private readonly Func<EngineToolsOptions> _options;

    public UvComponent(Func<EngineToolsOptions> options)
    {
        _options = options;
    }

    public override string Id => EngineComponents.Uv;

    public override string Name => "uv";

    public override string Description => "Astral's Python manager, which installs the Python and the packages the decomp's tools run with";

    public override string Pin => _options().Pins.Uv.Version;

    public override long DownloadBytes => Archive.Of(_options()).DownloadBytes;

    public override long DiskBytes => Archive.Of(_options()).DiskBytes;

    public override ToolRoot Root => ToolRoot.User;

    public override ToolStatus Status(ToolInstallContext context)
    {
        var options = _options.In(context);
        if (options.OwnPython != null)
        {
            return new ToolStatus(ToolState.Overridden, "Your own Python (Preferences > Engine) runs the decomp's tools") { Label = "Not needed" };
        }

        var archive = Archive.Of(options);
        var status = archive.Status(context);
        if (status.State == ToolState.Missing && archive.Asset != null && EngineComponents.OtherPinInstalled(archive.FolderIn(context), Id) is { } other)
        {
            return new ToolStatus(ToolState.Outdated, $"{other} is installed, this TT Lab uses {archive.Pin}");
        }

        return status;
    }

    public override Task<ToolOutcome> InstallAsync(ToolInstallContext context, CancellationToken cancellationToken)
    {
        var options = _options.In(context);
        return options.OwnPython != null ? Task.FromResult(ToolOutcome.UpToDate) : Archive.Of(options).InstallAsync(context, cancellationToken);
    }

    private sealed class Archive : PinnedArchiveComponent
    {
        private readonly bool _windows;

        private Archive(EngineToolsOptions options)
            : base(EngineComponents.Uv, "uv", string.Empty, options.Pins.Uv.Version, options.Pins.Uv.For(options.Windows), $"uv/{options.Pins.Uv.Version}")
        {
            _windows = options.Windows;
            StripSingleTopFolder = !options.Windows;
            // Its programs unpacked are about two and a half times the archive
            DiskEstimate = (options.Pins.Uv.For(options.Windows)?.Size ?? 0) * 5 / 2;
        }

        public static Archive Of(EngineToolsOptions options) => new(options);

        protected override void Check(string folder)
        {
            var uv = Path.Combine(folder, _windows ? "uv.exe" : "uv");
            if (!File.Exists(uv))
            {
                throw new ToolInstallException($"{Asset?.Name} has no {Path.GetFileName(uv)}");
            }
        }
    }
}
