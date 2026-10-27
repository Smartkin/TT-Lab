using System;
using System.Reactive;
using System.Reactive.Disposables;
using System.Reactive.Disposables.Fluent;
using System.Reactive.Linq;
using System.Reactive.Subjects;
using ReactiveUI;
using ReactiveUI.SourceGenerators;
using TT_Lab.ViewModels.Editors.PropertyGraph;

namespace TT_Lab.ViewModels.Editors;

/// <summary>
/// An editor of a value of the type: what it shows (<see cref="CurrentValue"/>, followed as the node changes, undo and other editors
/// included) and how it sets it (<see cref="SetCurrentValue"/>, a step of the document's history). A plugin's value editor derives from it
/// and its desc (<see cref="Descs.EditorDesc"/>) makes it
/// </summary>
/// <remarks>
/// Everything of it runs on the UI thread. It hears its node only while it's shown, and shows the node's value again when it's shown again.
/// TT Lab's view locator shows it with its view (a <c>DocumentBaseView</c> of it) when its class's name ends in ViewModel.
/// </remarks>
/// <example>
/// The sample plugin's color editor, a color picker showing a note's <c>0xRRGGBB</c>:
/// <code>
/// public sealed class NoteColorFieldViewModel : DocumentDataViewModel&lt;uint&gt;
/// {
///     private Color _shownColor;
///
///     public NoteColorFieldViewModel(DocumentViewModel document, PropertyNode node) : base(document, node)
///     {
///         _shownColor = Color.FromUInt32(0xFF000000 | CurrentValue);
///     }
///
///     public Color ShownColor
///     {
///         get => _shownColor;
///         set => this.RaiseAndSetIfChanged(ref _shownColor, value);
///     }
///
///     protected override void OnActivated(CompositeDisposable disposables)
///     {
///         base.OnActivated(disposables);
///         this.WhenAnyValue(x => x.ShownColor).Skip(1)
///             .Where(color => color != Color.FromUInt32(0xFF000000 | CurrentValue))
///             .Subscribe(color => SetCurrentValue(color.ToUInt32() &amp; 0xFFFFFF))
///             .DisposeWith(disposables);
///     }
///
///     protected override void OnCurrentValueChanged() => ShownColor = Color.FromUInt32(0xFF000000 | CurrentValue);
/// }
/// </code>
/// </example>
/// <typeparam name="T">The value's type, the property's</typeparam>
public class DocumentDataViewModel<T> : DocumentNodeViewModel
{
    private T? _currentValue;
    private ReactiveCommand<T?, Unit>? _setValueCommand;

    /// <summary>
    /// Sets the value through the node (a step of the document's history) and shows it, what <see cref="SetCurrentValue"/> runs; bind a
    /// view's command to it
    /// </summary>
    // Made when first used, most editors of a long list never get to change anything
    public ReactiveCommand<T?, Unit> SetValueCommand => _setValueCommand ??= ReactiveCommand.CreateFromObservable<T?, Unit>(value =>
    {
        Property.SetValue(value);
        ShowCurrentValue();
        return Observable.Empty<Unit>();
    });

    /// <summary>
    /// An editor of the node in the document, showing its value
    /// </summary>
    /// <param name="document">The document, the desc's <see cref="Descs.EditorDesc.Document"/></param>
    /// <param name="node">The property's node, the desc's <see cref="Descs.EditorDesc.Node"/></param>
    /// <param name="dependencies">Editors of other nodes this one is made of, shown with it</param>
    protected DocumentDataViewModel(DocumentViewModel document, PropertyNode node, params DocumentNodeViewModel[] dependencies) : base(document, node, dependencies)
    {
        _currentValue = GetCurrentValue();
    }

    /// <summary>
    /// The value the editor shows, the node's as it last changed
    /// </summary>
    public T? CurrentValue
    {
        get => _currentValue;
        private set => this.RaiseAndSetIfChanged(ref _currentValue, value);
    }

    /// <summary>
    /// Shows the node's value again (<see cref="CurrentValue"/>, then <see cref="OnCurrentValueChanged"/>)
    /// </summary>
    // Only shows the node's value again. Setting what it read back changed nothing while getters give back the value they keep, but a
    // value made anew every time (the scenery's bounds) never equals the last one: it set itself again until the stack ran out
    protected sealed override void PropertyOnChanged()
    {
        base.PropertyOnChanged();

        ShowCurrentValue();
    }

    /// <summary>
    /// The editor is shown: it shows the node's value again when it changed while it was hidden. Call the base when overriding it, and set up
    /// what lasts while it's shown with the disposables
    /// </summary>
    // Editors only hear their node while they're shown: one shown again (a list's row scrolled back into view, a chunk's inspector switched
    // back to) showed the value it had when it was hidden
    protected override void OnActivated(CompositeDisposable disposables)
    {
        base.OnActivated(disposables);
        if (!PropertyNode.IsSameValue(_currentValue, GetCurrentValue()))
        {
            ShowCurrentValue();
        }
    }

    private void ShowCurrentValue()
    {
        CurrentValue = GetCurrentValue();
        OnCurrentValueChanged();
    }

    /// <summary>
    /// <see cref="CurrentValue"/> changed (the node changed, by an edit, undo or another editor): show what's made of it. Nothing by default
    /// </summary>
    protected virtual void OnCurrentValueChanged()
    {
    }

    /// <summary>
    /// The value to show, the node's by default
    /// </summary>
    protected virtual T? GetCurrentValue()
    {
        return Property.GetValue<T>();
    }

    /// <summary>
    /// Sets the value (<see cref="SetValueCommand"/>): through the node, a step of the document's history (changes of one value in a row,
    /// a drag or typing, are one step)
    /// </summary>
    protected virtual void SetCurrentValue(T? value)
    {
        SetValueCommand.Execute(value);
    }
}