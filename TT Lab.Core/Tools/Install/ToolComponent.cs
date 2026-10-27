using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

namespace TT_Lab.Tools.Install;

internal enum ToolState
{
    Installed,
    Missing,
    // The user's own, set in the preferences
    Overridden,
    // Installed, but not the pin this TT Lab wants
    Outdated
}

// Where a tool goes: the user's tools root (UserFolders.Tools, shared by every TT Lab installed, a folder per pin) or the tools folder next
// to the executable (what CI ships: twinstudio)
internal enum ToolRoot
{
    User,
    Executable
}

// A tool's state and a line about it (its version, whose it is when it's the user's own, why it can't be installed here). Label is what the
// dialogue says of the state in place of its own word (an engine tool the user's own Python makes unneeded), AskFirst a missing tool offered
// unticked because installing it writes into something of the user's own (MSYS2's DLLs into their toolchain)
internal sealed record ToolStatus(ToolState State, string? Detail = null)
{
    public string? Label { get; init; }

    public bool AskFirst { get; init; }
}

// What Tools > Install the tools installs, one row of its dialogue each: a name, what it's for, its pin (a version, a commit, "latest"), the
// sizes to download and on disk, the components it needs installed first, the root it goes into. ToolsInstaller installs it with that
// root locked; InstallAsync says whether it installed it or it was up to date already
internal abstract class ToolComponent
{
    public abstract string Id { get; }

    public abstract string Name { get; }

    public abstract string Description { get; }

    public abstract string Pin { get; }

    public virtual long DownloadBytes => 0;

    public virtual long DiskBytes => 0;

    // By ID
    public virtual IReadOnlyList<string> DependsOn => [];

    public abstract ToolRoot Root { get; }

    public abstract ToolStatus Status(ToolInstallContext context);

    public abstract Task<ToolOutcome> InstallAsync(ToolInstallContext context, CancellationToken cancellationToken);

    public override string ToString() => Name;
}
