using System;
using System.Reactive.Disposables;
using System.Reactive.Disposables.Fluent;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Presenters;
using Avalonia.Input;
using Avalonia.Threading;
using AvaloniaEdit;
using ReactiveUI;
using TT_Lab.ViewModels.Editors.Behaviour;

namespace TT_Lab.Views.Editors.Behaviour;

internal partial class BehaviourEditorView : DocumentBaseView<BehaviourEditorViewModel>
{
    private TextEditor? _caretWatched;
    private IDisposable? _presenterWatch;

    public BehaviourEditorView()
    {
        InitializeComponent();
        Splitter.DragCompleted += OnSplitterMoved;
    }

    // Keeps its halves' heights for the editor it shows
    public override bool CanBeRecycled => false;

    // The code half's editor once it's made, null before and inline
    internal TextEditor? CodeEditor => (CodeHalf.Presenter?.Child as CodeEditorView)?.Editor;

    // Laid out for its mode before its first layout pass: activation comes after it, and that pass measured the blueprint's every card in
    // Code mode too
    protected override void OnDataContextChanged(EventArgs e)
    {
        base.OnDataContextChanged(e);
        LayOut();
    }

    protected override void HandleActivation(CompositeDisposable disposables)
    {
        this.WhenAnyValue(view => view.ViewModel!.Mode, view => view.ViewModel!.Split, view => view.ViewModel!.IsInSidePane)
            .Subscribe(_ => LayOut())
            .DisposeWith(disposables);
        if (ViewModel?.Blueprint is not { } blueprint)
        {
            return;
        }

        blueprint.ShowInCodeRequested += ShowInCode;
        blueprint.RevealRequested += Reveal;
        // The caret of the code highlights the state and body it's in: the code editor's view is made once the half gets its content
        CodeHalf.TemplateApplied += OnCodeHalfTemplated;
        FollowCodePresenter();
        Disposable.Create(() =>
        {
            blueprint.ShowInCodeRequested -= ShowInCode;
            blueprint.RevealRequested -= Reveal;
            CodeHalf.TemplateApplied -= OnCodeHalfTemplated;
            _presenterWatch?.Dispose();
            _presenterWatch = null;
            WatchCaret(null);
        }).DisposeWith(disposables);
    }

    private void OnCodeHalfTemplated(object? sender, Avalonia.Controls.Primitives.TemplateAppliedEventArgs e) => FollowCodePresenter();

    private void FollowCodePresenter()
    {
        _presenterWatch?.Dispose();
        _presenterWatch = CodeHalf.Presenter?.GetObservable(ContentPresenter.ChildProperty).Subscribe(_ => WatchCaret(CodeEditor));
    }

    private void WatchCaret(TextEditor? editor)
    {
        if (_caretWatched == editor)
        {
            return;
        }

        if (_caretWatched != null)
        {
            _caretWatched.TextArea.Caret.PositionChanged -= OnCaretMoved;
        }

        _caretWatched = editor;
        if (editor != null)
        {
            editor.TextArea.Caret.PositionChanged += OnCaretMoved;
        }
    }

    private void OnCaretMoved(object? sender, EventArgs e)
    {
        if (_caretWatched is { } editor)
        {
            ViewModel?.Blueprint?.HighlightAt(editor.CaretOffset);
        }
    }

    // The blueprint's Show in code: the code shown, its caret at the error and the focus in it
    private void ShowInCode(int offset)
    {
        if (ViewModel is not { } editor)
        {
            return;
        }

        if (editor.Mode == BehaviourEditorMode.Blueprint)
        {
            editor.Mode = BehaviourEditorMode.Both;
        }

        Dispatcher.UIThread.Post(() =>
        {
            if (CodeEditor is not { } code)
            {
                return;
            }

            code.CaretOffset = Math.Clamp(offset, 0, code.Document.TextLength);
            code.TextArea.Caret.BringCaretToView();
            code.TextArea.Focus();
        }, DispatcherPriority.Loaded);
    }

    // A card or row picked: the code scrolls to it, its caret and the focus staying where they are
    private void Reveal(int offset)
    {
        if (ViewModel is not { ShowsCode: true } || CodeEditor is not { } code)
        {
            return;
        }

        var location = code.Document.GetLocation(Math.Clamp(offset, 0, code.Document.TextLength));
        code.ScrollTo(location.Line, location.Column);
    }

    // The halves the mode shows, the blueprint's share of the height the split's; inline the code is as tall as its view makes it. The code's
    // view is made in every mode, of no height until the view is loaded where it isn't shown: Show in code puts the caret into its text
    private void LayOut()
    {
        if (ViewModel is not { } editor)
        {
            return;
        }

        var showsBlueprint = editor.ShowsBlueprint;
        var showsCode = editor.ShowsCode;
        BlueprintHalf.IsVisible = showsBlueprint;
        CodeHalf.IsVisible = showsCode || !IsLoaded;
        Splitter.IsVisible = showsBlueprint && showsCode;
        var rows = Halves.RowDefinitions;
        rows[0].Height = !showsBlueprint ? new GridLength(0) : new GridLength(showsCode ? editor.Split : 1, GridUnitType.Star);
        rows[2].Height = !showsCode ? new GridLength(0)
            : showsBlueprint ? new GridLength(1 - editor.Split, GridUnitType.Star)
            : editor.IsInSidePane ? new GridLength(1, GridUnitType.Star) : GridLength.Auto;
    }

    private void OnSplitterMoved(object? sender, VectorEventArgs e)
    {
        var blueprint = BlueprintHalf.Bounds.Height;
        var code = CodeHalf.Bounds.Height;
        if (ViewModel is { } editor && blueprint + code > 0)
        {
            editor.Split = blueprint / (blueprint + code);
        }
    }
}
