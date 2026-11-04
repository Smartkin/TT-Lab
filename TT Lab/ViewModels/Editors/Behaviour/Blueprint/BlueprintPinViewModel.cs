using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using Avalonia;
using Avalonia.Media;
using ReactiveUI;
using ReactiveUI.SourceGenerators;
using TT_Lab.Blueprints;
using Twinsanity.AgentLab.Syntax;

namespace TT_Lab.ViewModels.Editors.Behaviour.Blueprint;

/// <summary>
/// A pin of a node, kept by its key while the node shows it (its view and focus stay through edits and typed code): its connector, coloured
/// and shaped by its type, and for an input of a value the editor of its value while nothing is wired to it, by the pin's
/// <see cref="BlueprintPin.Editor"/>: a number or hex word typed and checked as it's typed (<see cref="ValueSlot.Format"/>), never committed
/// while it doesn't read, a check box, a list of choices or a reference's searchable list. Each commit is one step of the document's
/// history through the canvas (<see cref="BlueprintGraphEdits.SetValue"/>)
/// </summary>
internal sealed partial class BlueprintPinViewModel : BlueprintRowViewModel
{
    // What a choice standing for nothing written is shown as: an object slot's none, a priority left out
    internal const string NothingChoice = "(none)";

    // While the pin shows a new model's value the editors' changes aren't the user's
    private bool _isShowing;
    private bool _isChecked;
    private string? _selectedChoice;
    private bool _isProperty;
    private string _text = string.Empty;

    public BlueprintPinViewModel(BlueprintNodeViewModel node, BlueprintPin pin) : base(node)
    {
        _pin = pin;
        Show(pin);
    }

    public BlueprintViewModel Canvas => Node.Canvas;

    // The model shown, of the canvas's graph
    [Reactive(SetModifier = AccessModifier.Private)]
    private BlueprintPin _pin;

    public BlueprintPinKey Key => Pin.Key;

    public string Label => Pin.Label;

    public bool IsInput => Pin.Direction == BlueprintPinDirection.In;

    public BlueprintPinType Type => Pin.Type;

    public IBrush Brush => BlueprintLook.BrushOf(Pin.Type);

    public BlueprintPinShape Shape => BlueprintLook.ShapeOf(Pin.Type);

    private Point _anchor;

    // Where its connector is on the canvas, which its wires go from or to: its connector's while its node's view is in the canvas, the metrics'
    // while it isn't made or is out of it (PlaceAnchor), when what a connector writes is passed over
    public Point Anchor
    {
        get => _anchor;
        set
        {
            if (!Node.AnchorsByMetrics)
            {
                this.RaiseAndSetIfChanged(ref _anchor, value);
            }
        }
    }

    [Reactive(SetModifier = AccessModifier.Private)]
    private bool _isConnected;

    private bool? _fits;

    // While a wire is dragged: whether it fits the pin (lit), doesn't (dimmed), none for the pin it's dragged from and while none is
    public bool? Fits
    {
        get => _fits;
        set
        {
            if (_fits == value)
            {
                return;
            }

            this.RaiseAndSetIfChanged(ref _fits, value);
            this.RaisePropertyChanged(nameof(LightsUp));
            this.RaisePropertyChanged(nameof(Dims));
        }
    }

    public bool LightsUp => Fits == true;

    public bool Dims => Fits == false;

    public bool IsArrow => Shape == BlueprintPinShape.Arrow;

    public bool IsSquare => Shape == BlueprintPinShape.Square;

    public bool IsCircle => Shape == BlueprintPinShape.Circle;

    // What's wrong with the script at the pin's value
    [Reactive(SetModifier = AccessModifier.Private)]
    private string? _problems;

    [Reactive(SetModifier = AccessModifier.Private)]
    private bool _hasErrors;

    [Reactive(SetModifier = AccessModifier.Private)]
    private bool _hasWarnings;

    // Why what's typed doesn't read, said next to it: it isn't committed
    [Reactive(SetModifier = AccessModifier.Private)]
    private string? _typedError;

    // The const's value pin is typed on the node, no wire goes to it
    public bool HasConnector => !(Node.Kind == BlueprintNodeKind.Const && Key.Name == BlueprintGraph.ConstValue);

    public BlueprintPinEditor EditorKind => Pin.Editor;

    // An input's editor shows while nothing is wired to it
    public bool ShowsEditor => IsInput && !IsConnected && Pin.Editor != BlueprintPinEditor.None;

    public bool IsGrayed => Pin.IsGrayed;

    public bool IsEditable => Node.IsEditable;

    // A tagged value's or a packet's data's switch between a value and one of the instance's own (Prop(n), InstanceFloat[n])
    public bool CanBeProperty => Pin.Slot?.PropertyForm is AgentLabPropertyForm.Prop or AgentLabPropertyForm.InstanceFloat;

    public string PropertyLabel => Pin.Slot?.PropertyForm == AgentLabPropertyForm.Prop ? "Prop" : "Inst";

    public string? Watermark => IsProperty ? "index" : Pin.Value == null ? Pin.Slot?.DefaultValue ?? "not given" : null;

    // What a number, hex or text box holds: the value as it's written, a property's index
    public string Text
    {
        get => _text;
        set
        {
            if (_text == value)
            {
                return;
            }

            this.RaiseAndSetIfChanged(ref _text, value);
            if (!_isShowing)
            {
                TypedError = Check(value, out _);
            }
        }
    }

    public bool IsChecked
    {
        get => _isChecked;
        set
        {
            if (_isChecked == value)
            {
                return;
            }

            this.RaiseAndSetIfChanged(ref _isChecked, value);
            if (!_isShowing)
            {
                Commit(value ? "true" : "false");
            }
        }
    }

    public IReadOnlyList<string> Choices { get; private set; } = [];

    public string? SelectedChoice
    {
        get => _selectedChoice;
        set
        {
            if (_isShowing || value == null || _selectedChoice == value)
            {
                return;
            }

            this.RaiseAndSetIfChanged(ref _selectedChoice, value);
            Commit(value == NothingChoice ? null : value);
        }
    }

    public bool IsProperty
    {
        get => _isProperty;
        set
        {
            if (_isProperty == value)
            {
                return;
            }

            this.RaiseAndSetIfChanged(ref _isProperty, value);
            this.RaisePropertyChanged(nameof(Watermark));
            if (_isShowing)
            {
                return;
            }

            // An instance's value from its first, or the value a new node has
            Commit(value ? PropertyText("0") : Pin.NewValue ?? Pin.Slot?.DefaultValue ?? (Pin.Slot?.IsOptional == true ? null : "0"));
        }
    }

    // What the reference's box shows: its value as written; left out, what the game reads there (its place's none, else its any, else 0)
    // marked so, a child behaviour's none
    public string ReferenceText => Pin.Value ?? (Key.Name == BlueprintGraph.Child ? NothingChoice
        : $"{(Pin.Reference?.None != null ? BlueprintViewModel.NoneWord : Pin.Reference?.Any != null ? BlueprintViewModel.AnyWord : "0")} (left out)");

    public string ToolTip => _toolTip ??= MakeToolTip();

    // The tooltip with what's wrong at the pin's value
    public string Tip => Problems == null ? ToolTip : $"{ToolTip}\n{Problems}";

    private string? _toolTip;

    /// <summary>
    /// The pin's model of the canvas's new graph: its editors show its value, but what's typed and doesn't read while the value stays
    /// </summary>
    internal void Show(BlueprintPin pin)
    {
        var old = _pin;
        var watermark = Watermark;
        Pin = pin;
        _isShowing = true;
        try
        {
            // Every graph has pins of its own, and most show what they did: only what changed is told (a large graph's every pin told all of
            // it took most of an edit's time)
            if (!ReferenceEquals(old, pin))
            {
                Tell(old.Label != pin.Label, nameof(Label));
                Tell(old.Type != pin.Type, nameof(Type), nameof(Brush), nameof(Shape), nameof(IsArrow), nameof(IsSquare), nameof(IsCircle));
                Tell(old.Editor != pin.Editor, nameof(EditorKind), nameof(ShowsEditor));
                Tell(old.IsGrayed != pin.IsGrayed, nameof(IsGrayed));
                Tell(old.Slot?.PropertyForm != pin.Slot?.PropertyForm, nameof(CanBeProperty), nameof(PropertyLabel));
                Tell(old.Value != pin.Value, nameof(ReferenceText));
                if (_toolTip != null && MakeToolTip() is var tip && tip != _toolTip)
                {
                    _toolTip = tip;
                    Tell(true, nameof(ToolTip), nameof(Tip));
                }
            }

            var property = pin.IsProperty;
            if (_isProperty != property)
            {
                _isProperty = property;
                this.RaisePropertyChanged(nameof(IsProperty));
            }

            if (TypedError == null || old.Value != pin.Value || ReferenceEquals(old, pin))
            {
                Text = property ? IndexOf(pin.Value!) : pin.Value ?? string.Empty;
                TypedError = null;
            }

            Tell(Watermark != watermark, nameof(Watermark));
            var isChecked = (pin.Value ?? pin.Slot?.DefaultValue) == "true";
            if (_isChecked != isChecked)
            {
                _isChecked = isChecked;
                this.RaisePropertyChanged(nameof(IsChecked));
            }

            var choices = ChoicesOf(pin);
            if (!choices.SequenceEqual(Choices))
            {
                Choices = choices;
                this.RaisePropertyChanged(nameof(Choices));
            }

            var selected = pin.Value ?? pin.Slot?.DefaultValue ?? (choices.Contains(NothingChoice) ? NothingChoice : null);
            if (_selectedChoice != selected)
            {
                _selectedChoice = selected;
                this.RaisePropertyChanged(nameof(SelectedChoice));
            }
        }
        finally
        {
            _isShowing = false;
        }
    }

    private void Tell(bool changed, params string[] properties)
    {
        if (!changed)
        {
            return;
        }

        foreach (var property in properties)
        {
            this.RaisePropertyChanged(property);
        }
    }

    // Where the metrics put the anchor while its node's view isn't in the canvas
    internal void PlaceAnchor(Point anchor) => this.RaiseAndSetIfChanged(ref _anchor, anchor, nameof(Anchor));

    internal void ShowConnected(bool connected)
    {
        if (IsConnected == connected)
        {
            return;
        }

        IsConnected = connected;
        this.RaisePropertyChanged(nameof(ShowsEditor));
    }

    internal void ShowProblems(IReadOnlyList<(string Message, bool IsError)>? problems)
    {
        var (text, hasErrors) = BlueprintProblems.Of(problems);
        if (text == Problems && hasErrors == HasErrors)
        {
            return;
        }

        Problems = text;
        HasErrors = hasErrors;
        HasWarnings = !hasErrors && text != null;
        this.RaisePropertyChanged(nameof(Tip));
    }

    internal void RaiseEditable() => this.RaisePropertyChanged(nameof(IsEditable));

    /// <summary>
    /// What's typed committed (Enter, Tab or the box left): one step when it reads and isn't the value already, nothing when it doesn't read
    /// (said next to it, kept typed)
    /// </summary>
    public bool CommitText()
    {
        if (Check(Text, out var value) is { } why)
        {
            TypedError = why;
            return false;
        }

        if (IsSameAsShown(value))
        {
            ShowValueAgain();
            return true;
        }

        return Commit(value);
    }

    /// <summary>
    /// What's typed put back to the value (Escape)
    /// </summary>
    public void ShowValueAgain()
    {
        _isShowing = true;
        try
        {
            Text = IsProperty ? IndexOf(Pin.Value!) : Pin.Value ?? string.Empty;
            TypedError = null;
        }
        finally
        {
            _isShowing = false;
        }
    }

    // Why the text doesn't read for the pin (null when it does) and the value it writes: nothing typed leaves out what can be left out
    private string? Check(string text, out string? value)
    {
        value = null;
        var typed = text.Trim();
        if (IsProperty)
        {
            typed = typed.Length == 0 ? typed : PropertyText(typed);
        }

        if (typed.Length == 0)
        {
            return Pin.Slot is not { } empty || empty.IsOptional || empty.DefaultValue != null ? null : $"{Pin.Label} needs a value";
        }

        // A tagged literal const's number alone, its tag the script's
        if (Pin.Tag is { } tag)
        {
            value = TaggedLiterals.Number(tag, typed, Pin.Label, out var wrong);
            return wrong;
        }

        if (Pin.Slot is not { } slot)
        {
            value = typed;
            return null;
        }

        value = slot.Format(typed, out var why);
        return value == null ? why : null;
    }

    private bool IsSameAsShown(string? value)
    {
        if (value == null || Pin.Value == null)
        {
            return value == Pin.Value;
        }

        if (Pin.Tag is { } tag)
        {
            return TaggedLiterals.Number(tag, Pin.Value, Pin.Label, out _) == value;
        }

        return Pin.Slot?.SameValue(value, Pin.Value) ?? value == Pin.Value;
    }

    // The value committed, one step; a value the edit refuses is said in the canvas's notice and typed back to the pin's
    private bool Commit(string? value)
    {
        if (Canvas.SetValue(this, value))
        {
            return true;
        }

        Show(Pin);
        return false;
    }

    private string PropertyText(string index) => Pin.Slot?.PropertyForm == AgentLabPropertyForm.Prop ? $"Prop({index})" : $"InstanceFloat[{index}]";

    private static string IndexOf(string property)
    {
        var start = property.IndexOfAny(['(', '[']) + 1;
        var end = property.IndexOfAny([')', ']'], start);
        return start > 0 && end > start ? property[start..end].Trim() : property;
    }

    // An enum's or a priority's choices, with none where nothing written is a value of its own (an object slot: no attribute)
    private static IReadOnlyList<string> ChoicesOf(BlueprintPin pin)
    {
        if (pin.Editor != BlueprintPinEditor.Choices)
        {
            return [];
        }

        var choices = pin.Choices;
        return pin.Key.Name == BlueprintGraph.Slot || (pin.Slot is { IsOptional: true, DefaultValue: null }) ? [NothingChoice, .. choices] : choices;
    }

    private string MakeToolTip()
    {
        var text = new StringBuilder();
        text.Append(BlueprintLook.NameOf(Pin.Type));
        if (Pin.Description is { } description)
        {
            text.Append(": ").Append(description);
        }

        if (Pin.WhyGrayed is { } why)
        {
            text.Append('\n').Append(why);
        }

        if (IsInput && !Pin.Type.IsStructural && HasConnector)
        {
            text.Append('\n').Append(Pin.TakesConstants ? "Takes a const of its type: drag a const's output onto it" : Pin.WhyNoConstants ?? "Takes no const");
        }

        if (Pin.IsEmptySlot)
        {
            text.Append('\n').Append(Pin.Type == BlueprintPinType.Command
                ? "An empty place: a command wired in runs here, the ones after it later; drag out of it onto the canvas to add one"
                : "An empty place: an assigner wired in is the starter's here");
        }

        return text.ToString();
    }

    public override string ToString() => $"{Key} {Pin.Value}";
}
