using System;
using System.Reactive.Disposables;
using System.Reactive.Disposables.Fluent;
using System.Reactive.Linq;
using Avalonia.Media;
using ReactiveUI;
using TT_Lab.ViewModels.Editors;
using TT_Lab.ViewModels.Editors.Descs;
using TT_Lab.ViewModels.Editors.PropertyGraph;

namespace TtLab.Samples.Notes;

// The editor NoteData.Color names (NoteData.ColorEditor, registered by NotesEditor): a value's editor of a plugin, its view model made by
// the desc, its view (NoteColorFieldView) found like TT Lab's
public sealed record NoteColorEditorDesc : EditorDesc
{
    protected override DocumentNodeViewModel ConstructInternal() => new NoteColorFieldViewModel(Document, Node);
}

// The note's 0xRRGGBB picked with a color picker, each color picked one step of the document's history
public sealed class NoteColorFieldViewModel : DocumentDataViewModel<UInt32>
{
    private Color _shownColor;
    private bool _isShowingValue;

    public NoteColorFieldViewModel(DocumentViewModel document, PropertyNode node) : base(document, node)
    {
        _shownColor = ToShown(CurrentValue);
    }

    public Color ShownColor
    {
        get => _shownColor;
        set => this.RaiseAndSetIfChanged(ref _shownColor, value);
    }

    public static Color ToShown(UInt32 rgb) => Color.FromUInt32(0xFF000000 | rgb);

    protected override void OnActivated(CompositeDisposable disposables)
    {
        base.OnActivated(disposables);
        this.WhenAnyValue(x => x.ShownColor)
            .Skip(1)
            .Where(color => !_isShowingValue && color != ToShown(CurrentValue))
            .Subscribe(color => SetCurrentValue(color.ToUInt32() & 0xFFFFFF))
            .DisposeWith(disposables);
    }

    protected override void OnCurrentValueChanged()
    {
        _isShowingValue = true;
        try
        {
            ShownColor = ToShown(CurrentValue);
        }
        finally
        {
            _isShowingValue = false;
        }
    }
}
