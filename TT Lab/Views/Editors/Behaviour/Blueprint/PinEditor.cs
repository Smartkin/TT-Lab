using System;
using System.ComponentModel;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.VisualTree;
using TT_Lab.Blueprints;
using TT_Lab.Controls;
using TT_Lab.ViewModels.Editors.Behaviour.Blueprint;

namespace TT_Lab.Views.Editors.Behaviour.Blueprint;

/// <summary>
/// An input pin's value typed without code while nothing is wired to it, the control its pin's editor kind takes made only for it: a box of
/// a number, hex word or text checked as it's typed (what doesn't read gets an error sign saying why and isn't committed; Enter, Tab or
/// leaving commits, Escape puts the value back), a check box, a combo box of the choices, a reference's searchable list with a button
/// opening what it refers to, and a tagged value's or packet data's switch to an instance's own value. Each commit is one step
/// </summary>
internal sealed class PinEditor : Decorator
{
    private BlueprintPinViewModel? _pin;
    private BlueprintPinEditor? _builtFor;
    private bool _builtWithProperty;
    private bool _syncing;
    private TextBox? _box;
    private ErrorSign? _sign;
    private DockPanel? _line;
    private ToggleButton? _property;
    private CheckBox? _check;
    private ComboBox? _choices;
    private Button? _reference;
    private TextBlock? _referenceText;
    private Button? _open;

    public PinEditor()
    {
        VerticalAlignment = VerticalAlignment.Center;
    }

    internal BlueprintPinViewModel? Pin => _pin;

    // The text box of a number, hex word or text, none for the other editors
    internal TextBox? Box => _box;

    internal CheckBox? Check => _check;

    internal ComboBox? ChoiceBox => _choices;

    internal Button? ReferenceButton => _reference;

    internal Button? OpenButton => _open;

    internal ToggleButton? PropertySwitch => _property;

    internal ErrorSign? Sign => _sign;

    protected override void OnDataContextChanged(EventArgs e)
    {
        base.OnDataContextChanged(e);
        Follow(VisualRoot != null ? DataContext as BlueprintPinViewModel : null);
    }

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        Follow(DataContext as BlueprintPinViewModel);
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        Follow(null);
        base.OnDetachedFromVisualTree(e);
    }

    private void Follow(BlueprintPinViewModel? pin)
    {
        if (_pin == pin)
        {
            return;
        }

        if (_pin != null)
        {
            _pin.PropertyChanged -= OnPinChanged;
        }

        _pin = pin;
        if (pin != null)
        {
            pin.PropertyChanged += OnPinChanged;
        }

        Build();
    }

    // The editor of the pin's kind, made again only when its kind changes
    private void Build()
    {
        if (_pin is not { } pin)
        {
            return;
        }

        if (_builtFor != pin.EditorKind || _builtWithProperty != pin.CanBeProperty)
        {
            _builtFor = pin.EditorKind;
            _builtWithProperty = pin.CanBeProperty;
            _box = null;
            _sign = null;
            _line = null;
            _property = null;
            _check = null;
            _choices = null;
            _reference = null;
            _referenceText = null;
            _open = null;
            Child = pin.EditorKind switch
            {
                BlueprintPinEditor.Number or BlueprintPinEditor.Hex or BlueprintPinEditor.Text => MakeBox(pin),
                BlueprintPinEditor.CheckBox => _check = MakeCheck(),
                BlueprintPinEditor.Choices => _choices = MakeChoices(),
                BlueprintPinEditor.Reference => MakeReference(),
                _ => null
            };
        }

        Show();
    }

    // What the pin has now shown by its editor
    private void Show()
    {
        if (_pin is not { } pin)
        {
            return;
        }

        _syncing = true;
        try
        {
            IsVisible = pin.ShowsEditor;
            IsEnabled = pin.IsEditable;
            if (_box != null)
            {
                if (_box.Text != pin.Text)
                {
                    _box.Text = pin.Text;
                }

                _box.Watermark = pin.Watermark;
                ShowError(pin.TypedError);
            }

            if (_property != null)
            {
                _property.IsChecked = pin.IsProperty;
                _property.Content = pin.PropertyLabel;
            }

            if (_check != null)
            {
                _check.IsChecked = pin.IsChecked;
            }

            if (_choices != null)
            {
                if (!ReferenceEquals(_choices.ItemsSource, pin.Choices))
                {
                    _choices.ItemsSource = pin.Choices;
                }

                _choices.SelectedItem = pin.SelectedChoice;
            }

            if (_reference != null)
            {
                _referenceText!.Text = pin.ReferenceText;
                _open!.IsVisible = pin.Pin.Value != null;
            }
        }
        finally
        {
            _syncing = false;
        }
    }

    private void OnPinChanged(object? sender, PropertyChangedEventArgs e)
    {
        switch (e.PropertyName)
        {
            case nameof(BlueprintPinViewModel.EditorKind) or nameof(BlueprintPinViewModel.CanBeProperty):
                Build();
                break;
            case nameof(BlueprintPinViewModel.Text) or nameof(BlueprintPinViewModel.TypedError) or nameof(BlueprintPinViewModel.ShowsEditor) or
                nameof(BlueprintPinViewModel.IsEditable) or nameof(BlueprintPinViewModel.IsChecked) or nameof(BlueprintPinViewModel.Choices) or
                nameof(BlueprintPinViewModel.SelectedChoice) or nameof(BlueprintPinViewModel.IsProperty) or nameof(BlueprintPinViewModel.Watermark) or
                nameof(BlueprintPinViewModel.ReferenceText):
                Show();
                break;
        }
    }

    private Control MakeBox(BlueprintPinViewModel pin)
    {
        _box = new TextBox { Classes = { "pinBox" } };
        _box.TextChanged += (_, _) =>
        {
            if (!_syncing && _pin != null)
            {
                _pin.Text = _box.Text ?? string.Empty;
            }
        };
        _box.AddHandler(KeyDownEvent, OnBoxKeyDown, RoutingStrategies.Tunnel);
        _box.LostFocus += (_, _) => _pin?.CommitText();
        var line = new DockPanel { LastChildFill = true };
        if (pin.CanBeProperty)
        {
            _property = new ToggleButton { Classes = { "pinProperty" } };
            ToolTip.SetTip(_property, pin.Pin.Slot?.PropertyForm == Twinsanity.AgentLab.Syntax.AgentLabPropertyForm.Prop
                ? "The instance's property of the index typed, Prop(n), in place of a value"
                : "The instance's float of the index typed, InstanceFloat[n], in place of a value");
            _property.IsCheckedChanged += (_, _) =>
            {
                if (!_syncing && _pin != null)
                {
                    _pin.IsProperty = _property.IsChecked == true;
                }
            };
            DockPanel.SetDock(_property, Avalonia.Controls.Dock.Right);
            line.Children.Add(_property);
        }

        line.Children.Add(_box);
        _line = line;
        return line;
    }

    private CheckBox MakeCheck()
    {
        var check = new CheckBox { Classes = { "pinCheck" } };
        check.IsCheckedChanged += (_, _) =>
        {
            if (!_syncing && _pin != null)
            {
                _pin.IsChecked = check.IsChecked == true;
            }
        };
        return check;
    }

    private ComboBox MakeChoices()
    {
        var choices = new ComboBox { Classes = { "pinChoices" } };
        choices.SelectionChanged += (_, _) =>
        {
            // What the combo box hands back while it's shown a value is its own
            if (!_syncing && _pin != null && choices.SelectedItem is string choice)
            {
                _pin.SelectedChoice = choice;
            }
        };
        choices.AddHandler(PointerPressedEvent, KeepPress);
        return choices;
    }

    // A combo box opens its list as the press it got is let go of, which it never got: it leaves the press unhandled, and Nodify's container
    // took the press and the pointer to pick and drag the node, so only the Simple theme's arrow, a button handling its press, opened it. Its
    // press is its own, the pointer held until it's let go of (Nodify's editor lets go of a press's implicit capture before it reaches it)
    private static void KeepPress(object? sender, PointerPressedEventArgs e)
    {
        if (sender is ComboBox choices && e.GetCurrentPoint(choices).Properties.IsLeftButtonPressed)
        {
            e.Pointer.Capture(choices);
            e.Handled = true;
        }
    }

    private Control MakeReference()
    {
        var text = _referenceText = new TextBlock { TextTrimming = Avalonia.Media.TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Center };
        var arrow = new TextBlock { Text = "▾", Margin = new Thickness(4, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center };
        DockPanel.SetDock(arrow, Avalonia.Controls.Dock.Right);
        _reference = new Button { Classes = { "pinReference" }, Content = new DockPanel { Children = { arrow, text } } };
        ToolTip.SetTip(_reference, "Picks what it refers to from a list");
        _reference.Click += (_, _) =>
        {
            if (_pin != null)
            {
                _pin.Canvas.OpenReferenceChoices(_pin);
            }
        };
        _open = new Button { Classes = { "pinOpen" }, Content = "→" };
        ToolTip.SetTip(_open, "Opens what it refers to");
        _open.Click += (_, _) =>
        {
            if (_pin != null)
            {
                _pin.Canvas.OpenReference(_pin);
            }
        };
        DockPanel.SetDock(_open, Avalonia.Controls.Dock.Right);
        return new DockPanel { Children = { _open, _reference } };
    }

    // The error sign is made once there's an error to show: most pins never have one
    private void ShowError(string? error)
    {
        if (_sign == null && error != null && _line != null)
        {
            _sign = new ErrorSign();
            DockPanel.SetDock(_sign, Avalonia.Controls.Dock.Right);
            _line.Children.Insert(_line.Children.IndexOf(_box!), _sign);
        }

        if (_sign != null)
        {
            _sign.Text = error;
        }

        _box?.Classes.Set("invalid", error != null);
    }

    // Enter and Tab commit what's typed (Tab moving the focus on), Escape puts the value back and gives the canvas the keys again
    private void OnBoxKeyDown(object? sender, KeyEventArgs e)
    {
        if (_pin == null)
        {
            return;
        }

        switch (e.Key)
        {
            case Key.Enter:
                _pin.CommitText();
                e.Handled = true;
                break;
            case Key.Tab:
                _pin.CommitText();
                break;
            case Key.Escape:
                _pin.ShowValueAgain();
                this.FindAncestorOfType<BlueprintView>()?.Focus();
                e.Handled = true;
                break;
        }
    }
}
