using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reactive.Disposables;
using System.Reactive.Disposables.Fluent;
using System.Reactive.Linq;
using Avalonia.Media.Imaging;
using ReactiveUI;
using ReactiveUI.SourceGenerators;
using TT_Lab.AssetData.Global;
using TT_Lab.Assets;
using TT_Lab.Assets.Importing;
using TT_Lab.Util;
using TT_Lab.ViewModels.Editors.PropertyGraph;

namespace TT_Lab.ViewModels.Editors.Global;

/// <summary>
/// A part of a PSM: its texture, the name its material has in the game and where the picture shows it
/// </summary>
internal sealed record PsmPart(int Index, string Name, LabURI Texture, PsmPartPlace Place)
{
    public string Caption => $"{Index + 1}. {Name} ({Place.Width}x{Place.Height})";
}

/// <summary>
/// A PSM's picture, its parts put together the way the game shows them (the core's <see cref="PsmParts"/>, which the PSM's importer and
/// exporter go through too). A picture of tiles gets replaced whole or a tile at a time, Icons.psm's icons one at a time. Replacing puts the
/// pixels into the parts' texture assets and saves them, which no history can undo, like a font's pages
/// </summary>
internal partial class PsmEditorViewModel : DocumentDataViewModel<List<LabURI>>
{
    [Reactive(SetModifier = AccessModifier.Private)]
    private IReadOnlyList<PsmPart> _parts = [];

    [Reactive(SetModifier = AccessModifier.Private)]
    private Bitmap? _picture;

    [Reactive(SetModifier = AccessModifier.Private)]
    private PsmLayout _layout = PsmLayout.Of(string.Empty, []);

    [Reactive(SetModifier = AccessModifier.Private)]
    private string _summary = string.Empty;

    [Reactive]
    private int _selectedIndex = -1;

    private PsmParts _psmParts = PsmParts.Read(string.Empty, []);

    public PsmEditorViewModel(DocumentViewModel document, PropertyNode node) : base(document, node)
    {
    }

    /// <summary>
    /// The parts are tiles of one picture, which gets replaced whole as well
    /// </summary>
    public bool IsPicture => Layout.IsPicture;

    public IReadOnlyList<PsmPartPlace> Places => Layout.Parts;

    /// <summary>
    /// The PSM's own name (the game's icons are Icons), what the picture gets saved as
    /// </summary>
    public string Name => PsmName;

    public PsmPart? SelectedPart => SelectedIndex >= 0 && SelectedIndex < Parts.Count ? Parts[SelectedIndex] : null;

    public bool HasSelection => SelectedPart != null;

    public string SelectionText => SelectedPart is { } part ? $"Part {part.Caption}" : IsPicture ? "Click a tile to pick it" : "Click a picture to pick it";

    // The PSM's own name tells the game's icons apart
    private string PsmName
    {
        get
        {
            for (var node = Property.Parent; node != null; node = node.Parent)
            {
                // Without the variation the disc's path makes part of the name
                if (node.GetValue() is IAsset asset)
                {
                    return asset.InvariantName;
                }
            }

            return string.Empty;
        }
    }

    protected override void OnActivated(CompositeDisposable disposables)
    {
        base.OnActivated(disposables);
        Reload();
        this.WhenAnyValue(x => x.SelectedIndex).Subscribe(_ =>
        {
            this.RaisePropertyChanged(nameof(SelectedPart));
            this.RaisePropertyChanged(nameof(HasSelection));
            this.RaisePropertyChanged(nameof(SelectionText));
        }).DisposeWith(disposables);
    }

    protected override void OnCurrentValueChanged()
    {
        base.OnCurrentValueChanged();
        Reload();
    }

    private void Reload()
    {
        _psmParts = PsmParts.Read(PsmName, CurrentValue ?? []);
        Layout = _psmParts.Layout;
        Parts = _psmParts.Parts.Select(part => new PsmPart(part.Index, part.Name, part.Texture, part.Place)).ToList();
        Picture = ToBitmap(_psmParts.Pixels, Layout.Width, Layout.Height);
        Summary = Describe();
        if (SelectedIndex >= Parts.Count)
        {
            SelectedIndex = -1;
        }

        this.RaisePropertyChanged(nameof(IsPicture));
        this.RaisePropertyChanged(nameof(Places));
        this.RaisePropertyChanged(nameof(SelectedPart));
        this.RaisePropertyChanged(nameof(HasSelection));
        this.RaisePropertyChanged(nameof(SelectionText));
    }

    private string Describe()
    {
        if (Parts.Count == 0)
        {
            return "The PSM has no parts";
        }

        if (!Layout.IsPicture)
        {
            return $"{Parts.Count} pictures of their own, the game draws each on its own (the HUD's icons), so they're replaced one at a time. " +
                   "The game keeps them upside down, they're shown the right way up";
        }

        var first = Layout.Parts[0];
        return Parts.Count == 1
            ? $"A {Layout.Width}x{Layout.Height} picture, kept upside down by the game and shown the right way up"
            : $"A {Layout.Width}x{Layout.Height} picture of {Parts.Count} tiles of {first.Width}x{first.Height}, {Layout.Width / first.Width} across, " +
              "each kept upside down by the game and shown the right way up";
    }

    private static Bitmap? ToBitmap(UInt32[] pixels, int width, int height)
    {
        if (width == 0 || height == 0)
        {
            return null;
        }

        return TextureBitmaps.Create(pixels, width, height);
    }

    /// <summary>
    /// Puts an image in place of the whole picture, resized to it when it's another size, every tile's texture asset gets its part
    /// </summary>
    public bool ReplacePicture(Stream png)
    {
        if (!Layout.IsPicture)
        {
            Log.WriteLine("The PSM's parts are pictures of their own, they're replaced one at a time", Log.LogType.Warning);
            return false;
        }

        return Replace(() => _psmParts.ReplacePicture(png));
    }

    /// <summary>
    /// Puts an image in place of the picked part, resized to it when it's another size
    /// </summary>
    public bool ReplacePart(Stream png)
    {
        return SelectedPart is { } part && Replace(() => _psmParts.ReplacePart(part.Index, png));
    }

    /// <summary>
    /// The picture shown as a PNG, what <see cref="ReplacePicture"/> takes back
    /// </summary>
    public byte[] GetPicturePng() => _psmParts.PicturePng();

    /// <summary>
    /// The picked part the right way up as a PNG, what <see cref="ReplacePart"/> takes back
    /// </summary>
    public byte[]? GetPartPng() => SelectedPart is { } part ? _psmParts.PartPng(part.Index) : null;

    private bool Replace(Action replace)
    {
        try
        {
            replace();
        }
        catch (ImportException exception)
        {
            Log.WriteLine(exception.Message, Log.LogType.Error);
            return false;
        }

        Reload();
        return true;
    }
}
