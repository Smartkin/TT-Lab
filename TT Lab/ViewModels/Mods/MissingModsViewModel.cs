using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using ReactiveUI;
using ReactiveUI.SourceGenerators;
using TT_Lab.Hosting;
using TT_Lab.Mods;
using TT_Lab.Project;

namespace TT_Lab.ViewModels.Mods;

// A mod a shared project lacks and the package given for it: whether the package is the mod's, of the version the project lists or another
// one, taken as an update
internal sealed partial class MissingModRow : ReactiveObject
{
    [Reactive]
    private string _path = string.Empty;

    [Reactive(SetModifier = AccessModifier.Private)]
    private string _status = "Not given";

    [Reactive(SetModifier = AccessModifier.Private)]
    private bool _isReady;

    private int _reading;

    internal MissingModRow(ProjectMod mod)
    {
        Mod = mod;
        this.WhenAnyValue(row => row.Path).Subscribe(_ => Checked = CheckAsync());
    }

    // The check of the path given last, done once its package is read
    internal Task Checked { get; private set; } = Task.CompletedTask;

    public ProjectMod Mod { get; }

    public string Title => $"{Mod.Id} {Mod.Version}";

    // The package read, none while none that's the mod's is given
    internal ModPackageFile? Package { get; private set; }

    // Another version of the mod than the project lists
    public bool IsUpdate => IsReady && Package!.Manifest.Version != Mod.Version;

    // The package is read off the UI thread (it's hashed whole); what a path given meanwhile reads is what's shown
    private async Task CheckAsync()
    {
        var reading = ++_reading;
        Package = null;
        IsReady = false;
        this.RaisePropertyChanged(nameof(IsUpdate));
        if (string.IsNullOrWhiteSpace(Path))
        {
            Status = "Not given";
            return;
        }

        Status = "Reading the package...";
        var path = Path.Trim();
        ModPackageFile package;
        try
        {
            package = await Task.Run(() => ModPackageFile.Read(path));
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            if (reading == _reading)
            {
                Status = exception.Message;
            }

            return;
        }

        if (reading != _reading)
        {
            return;
        }

        if (package.Manifest.Id != Mod.Id)
        {
            Status = $"It's {package.Manifest.Name} ({package.Manifest.Id}), not {Mod.Id}";
            return;
        }

        Package = package;
        IsReady = true;
        Status = package.Manifest.Version == Mod.Version
            ? $"The package of {package.Manifest.Name} {package.Manifest.Version}"
            : $"{package.Manifest.Name} {package.Manifest.Version}, taken as an update of {Mod.Version}, which the project lists";
        this.RaisePropertyChanged(nameof(IsUpdate));
    }
}

// What the opening of a shared project missing mods asks for (IProjectHost.AskForModsAsync): the package of every mod its mods folder
// lacks, each checked to be that mod's, another version than the project lists being an update the user confirms. The opening checks what's
// given again before it extracts anything (ProjectMods.ProvideMissingAsync)
internal sealed partial class MissingModsViewModel : ReactiveObject
{
    [Reactive(SetModifier = AccessModifier.Private)]
    private bool _canUse;

    public MissingModsViewModel(MissingModsRequest request)
    {
        Request = request;
        Rows = request.Missing.Select(mod => new MissingModRow(mod)).ToList();
        foreach (var row in Rows)
        {
            row.WhenAnyValue(changed => changed.IsReady).Subscribe(_ => CanUse = Rows.All(each => each.IsReady));
        }
    }

    public MissingModsRequest Request { get; }

    public IReadOnlyList<MissingModRow> Rows { get; }

    public string Message => $"{Request.ProjectName} depends on mods whose files aren't in its mods folder ({System.IO.Path.Combine(Request.ProjectFolder, TT_Lab.Project.Project.ModsFolder)}): " +
                             "a project shared without them. Give the package (.ttmod) of each, TT Lab extracts them there.";

    // The rows of other versions than the project lists, which are confirmed as updates
    public IReadOnlyList<MissingModRow> Updates => Rows.Where(row => row.IsUpdate).ToList();

    // The packages given, every one of them a missing mod's
    public IReadOnlyList<string>? Answer() => CanUse ? Rows.Select(row => row.Package!.Path).ToList() : null;
}
