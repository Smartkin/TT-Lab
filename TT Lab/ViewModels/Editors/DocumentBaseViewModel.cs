using Avalonia.Media;
using Avalonia.Media.Immutable;
using ReactiveUI;
using ReactiveUI.Validation.Abstractions;
using ReactiveUI.Validation.Contexts;

namespace TT_Lab.ViewModels.Editors;

/// <summary>
/// What every editor of a document is (<see cref="DocumentNodeViewModel"/> derives from it): whether it's shown and whether it's read-only.
/// Editors are made, shown and changed on the UI thread
/// </summary>
/// <remarks>
/// Documents easily have thousands of editors: keep an editor cheap to make, compute what's derived from other properties instead of
/// observing it, and set validation up only where something is validated.
/// </remarks>
// Creating the editors of a long list used to freeze the editor for seconds
public abstract class DocumentBaseViewModel : ReactiveObject, IValidatableViewModel
{
    private bool _isVisible = true;
    private int _depth;
    private bool _isReadOnly;
    private ValidationContext? _validationContext;

    private static readonly IBrush[] DocumentBrushes;

    static DocumentBaseViewModel()
    {
        DocumentBrushes =
        [
            new ImmutableSolidColorBrush(Color.FromRgb(0, 0, 0)),
            new ImmutableSolidColorBrush(Color.FromRgb(25, 25, 25)),
            new ImmutableSolidColorBrush(Color.FromRgb(50, 50, 50)),
            new ImmutableSolidColorBrush(Color.FromRgb(75, 75, 75)),
            new ImmutableSolidColorBrush(Color.FromRgb(50, 50, 50)),
            new ImmutableSolidColorBrush(Color.FromRgb(25, 25, 25)),
        ];
    }

    /// <summary>
    /// An editor, shown and writable to begin with
    /// </summary>
    protected DocumentBaseViewModel()
    {
    }

    /// <summary>
    /// Whether the editor is shown; what attribute appliers and descs hide is hidden, a plugin's as well as TT Lab's
    /// </summary>
    public bool IsVisible
    {
        get => _isVisible;
        set => this.RaiseAndSetIfChanged(ref _isVisible, value);
    }

    internal int Depth
    {
        get => _depth;
        set
        {
            if (_depth == value)
            {
                return;
            }

            this.RaiseAndSetIfChanged(ref _depth, value);
            this.RaisePropertyChanged(nameof(DepthDependentBrush));
        }
    }

    /// <summary>
    /// Whether the editor shows its value without letting it be changed (the property's <see cref="PropertyGraph.PropertyNode.IsReadOnly"/>
    /// to begin with)
    /// </summary>
    public bool IsReadOnly
    {
        get => _isReadOnly;
        set
        {
            if (_isReadOnly == value)
            {
                return;
            }

            this.RaiseAndSetIfChanged(ref _isReadOnly, value);
            this.RaisePropertyChanged(nameof(CanWrite));
        }
    }

    internal bool CanWrite => !IsReadOnly;

    internal IBrush DepthDependentBrush => DocumentBrushes[Depth % DocumentBrushes.Length];

    /// <summary>
    /// ReactiveUI.Validation's context of the editor's rules, made the first time it's asked for
    /// </summary>
    public IValidationContext ValidationContext => _validationContext ??= new ValidationContext();

    private protected bool HasValidationContext => _validationContext != null;
}
