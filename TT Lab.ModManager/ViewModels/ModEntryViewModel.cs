using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using TT_Lab.Mods;
using TT_Lab.Mods.Install;

namespace TT_Lab.ModManager.ViewModels;

// A version a mod's row can be pinned to, or none: the newest that fits
internal sealed record VersionChoice(string? Version, string Text)
{
    public override string ToString() => Text;
}

// A row of the library: a mod of the library by its ID (the version the install takes, the others to pin), or a file that isn't a mod
// package TT Lab reads. Its badges say what the plan found of it: another release than the disc's, engine changes, plugins, invalid
internal sealed class ModEntryViewModel : ViewModelBase
{
    private readonly Func<ModEntryViewModel, bool, Task> _setEnabled;
    private readonly Action<ModEntryViewModel, string?> _pin;
    private bool _isEnabled;
    private VersionChoice? _pinnedVersion;
    private IReadOnlyList<string> _badges = [];
    private string? _hint;
    private LibraryMod _shown;

    public ModEntryViewModel(IReadOnlyList<LibraryMod> versions, Func<ModEntryViewModel, bool, Task> setEnabled, Action<ModEntryViewModel, string?> pin)
    {
        _setEnabled = setEnabled;
        _pin = pin;
        Versions = versions;
        _shown = versions[0];
        IsValid = _shown.IsValid;
        // A file that isn't a mod by its path, which no mod's ID can be
        Id = IsValid ? _shown.Id : _shown.Path;
        VersionChoices = IsValid ? [new VersionChoice(null, "Newest that fits"), ..versions.Select(mod => new VersionChoice(mod.Version.ToString(), mod.Version.ToString()))] : [];
        _pinnedVersion = VersionChoices.FirstOrDefault();
    }

    // The mod's versions in the library, the newest first; the one file of an invalid row
    public IReadOnlyList<LibraryMod> Versions { get; }

    public string Id { get; }

    public bool IsValid { get; }

    // The version the install takes, the newest when it takes none
    public LibraryMod Shown
    {
        get => _shown;
        private set
        {
            if (Set(ref _shown, value))
            {
                Raise(nameof(Name));
                Raise(nameof(Version));
                Raise(nameof(Authors));
            }
        }
    }

    public string Name => Shown.Manifest?.Name ?? Shown.FileName;

    public string Version => Shown.Manifest?.Version ?? string.Empty;

    public string Authors => Shown.Manifest == null ? string.Empty : string.Join(", ", Shown.Manifest.Authors);

    public IReadOnlyList<VersionChoice> VersionChoices { get; }

    public bool IsEnabled
    {
        get => _isEnabled;
        set
        {
            if (value != _isEnabled && IsValid)
            {
                _ = _setEnabled(this, value);
            }
        }
    }

    public VersionChoice? PinnedVersion
    {
        get => _pinnedVersion;
        set
        {
            if (value != null && Set(ref _pinnedVersion, value))
            {
                _pin(this, value.Version);
            }
        }
    }

    public IReadOnlyList<string> Badges
    {
        get => _badges;
        private set => Set(ref _badges, value);
    }

    // What the plan says of the mod, its problems first
    public string? Hint
    {
        get => _hint;
        private set => Set(ref _hint, value);
    }

    // Shows what the model has now: whether it's enabled, the version pinned and taken, what the plan found
    internal void Update(ModManagerModel model)
    {
        _isEnabled = IsValid && model.IsEnabled(Id);
        Raise(nameof(IsEnabled));
        if (!IsValid)
        {
            Badges = ["Invalid"];
            Hint = Shown.Problem;
            return;
        }

        var pinned = model.Pinned.GetValueOrDefault(Id);
        _pinnedVersion = VersionChoices.FirstOrDefault(choice => choice.Version == pinned) ?? VersionChoices[0];
        Raise(nameof(PinnedVersion));
        var planned = model.Plan.Find(Id);
        Shown = planned?.Source ?? Versions[0];
        var manifest = Shown.Manifest!;
        var badges = new List<string>();
        var problems = model.Plan.ProblemsOf(Id).Select(problem => problem.Message).ToList();
        if (Compatibility.WhyNot(manifest) is { } incompatible)
        {
            badges.Add("Invalid");
            problems.Insert(0, incompatible);
        }

        if (model.Disc != null && Compatibility.CheckRelease(manifest, model.Disc) is { } mismatch)
        {
            badges.Add(mismatch.Kind == ReleaseMismatchKind.OtherFiles ? "Other files" : "Another release");
            if (planned == null)
            {
                problems.Add(mismatch.Message);
            }
        }

        if (manifest.Engine != null)
        {
            badges.Add("Engine");
        }

        if (manifest.Plugins.Count > 0)
        {
            badges.Add("Plugins");
        }

        if (planned?.Pulled == true)
        {
            badges.Add("Needed");
        }

        Badges = badges;
        var lines = problems.Concat(model.Plan.WarningsOf(Id).Select(warning => warning.Message)).Distinct().ToList();
        Hint = lines.Count == 0 ? $"Installs on {Compatibility.Needs(manifest)}" : string.Join("\n", lines);
    }
}
