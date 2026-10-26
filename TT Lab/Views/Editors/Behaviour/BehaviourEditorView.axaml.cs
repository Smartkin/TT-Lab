using System;
using System.Reactive.Disposables;
using System.Reactive.Disposables.Fluent;
using Avalonia.Controls;
using Avalonia.Input;
using ReactiveUI;
using TT_Lab.ViewModels.Editors.Behaviour;

namespace TT_Lab.Views.Editors.Behaviour;

public partial class BehaviourEditorView : DocumentBaseView<BehaviourEditorViewModel>
{
    public BehaviourEditorView()
    {
        InitializeComponent();
        Splitter.DragCompleted += OnSplitterMoved;
    }

    // Keeps its halves' heights for the editor it shows
    public override bool CanBeRecycled => false;

    protected override void HandleActivation(CompositeDisposable disposables)
    {
        this.WhenAnyValue(view => view.ViewModel!.Mode, view => view.ViewModel!.Split, view => view.ViewModel!.IsInSidePane)
            .Subscribe(_ => LayOut())
            .DisposeWith(disposables);
    }

    // The halves the mode shows, the blueprint's share of the height the split's; inline the code is as tall as its view makes it
    private void LayOut()
    {
        if (ViewModel is not { } editor)
        {
            return;
        }

        var showsBlueprint = editor.ShowsBlueprint;
        var showsCode = editor.ShowsCode;
        BlueprintHalf.IsVisible = showsBlueprint;
        CodeHalf.IsVisible = showsCode;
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
