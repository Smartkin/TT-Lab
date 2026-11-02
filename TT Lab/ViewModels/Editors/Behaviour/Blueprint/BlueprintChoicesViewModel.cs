using System;
using System.Collections.Generic;
using System.Linq;
using ReactiveUI;
using ReactiveUI.SourceGenerators;
using TT_Lab.Blueprints;

namespace TT_Lab.ViewModels.Editors.Behaviour.Blueprint;

// An entry of a searchable list: what it shows, what it says of itself and the value picking it gives
internal sealed record BlueprintChoice(string Text, string? Description, string? Value)
{
    public override string ToString() => Text;
}

/// <summary>
/// A searchable list the canvas opens (commands, conditions, a reference's assets, a child behaviour): what's typed in its box keeps the
/// entries with every word of it in their text or description, those with every word in their text first; the arrows move the highlight,
/// Enter or a click picks, Escape closes it. Opened at a place of the canvas (a wire let go of over nothing, the canvas's menu) or under a
/// pin's box
/// </summary>
internal sealed partial class BlueprintChoicesViewModel : ReactiveObject
{
    private readonly IReadOnlyList<BlueprintChoice> _choices;
    private readonly Action<BlueprintChoice> _pick;

    public BlueprintChoicesViewModel(string title, IReadOnlyList<BlueprintChoice> choices, Action<BlueprintChoice> pick)
    {
        Title = title;
        _choices = choices;
        _pick = pick;
        _shown = choices;
        _highlighted = choices.FirstOrDefault();
    }

    public string Title { get; }

    // Where it's opened on the canvas, none for one under a pin's box
    public BlueprintPoint? Place { get; init; }

    // The pin whose box it's under
    public BlueprintPinViewModel? Pin { get; init; }

    [Reactive(SetModifier = AccessModifier.Private)]
    private IReadOnlyList<BlueprintChoice> _shown;

    [Reactive]
    private BlueprintChoice? _highlighted;

    private string _search = string.Empty;

    public string Search
    {
        get => _search;
        set
        {
            if (_search == value)
            {
                return;
            }

            this.RaiseAndSetIfChanged(ref _search, value);
            Shown = Filter(_choices, value);
            Highlighted = Shown.FirstOrDefault();
        }
    }

    public bool IsClosed { get; private set; }

    public event Action? Closed;

    public void MoveHighlight(int by)
    {
        if (Shown.Count == 0)
        {
            return;
        }

        var at = Highlighted == null ? -1 : IndexOf(Highlighted);
        Highlighted = Shown[Math.Clamp(at + by, 0, Shown.Count - 1)];
    }

    public bool PickHighlighted()
    {
        if (Highlighted is not { } choice)
        {
            return false;
        }

        Pick(choice);
        return true;
    }

    public void Pick(BlueprintChoice choice)
    {
        Close();
        _pick(choice);
    }

    public void Close()
    {
        if (IsClosed)
        {
            return;
        }

        IsClosed = true;
        Closed?.Invoke();
    }

    // Every word typed in an entry's text or description, ignoring case: the entries with them all in their text first, each in its order
    internal static IReadOnlyList<BlueprintChoice> Filter(IReadOnlyList<BlueprintChoice> choices, string search)
    {
        var words = search.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
        if (words.Length == 0)
        {
            return choices;
        }

        bool AllIn(string? text) => text != null && words.All(word => text.Contains(word, StringComparison.OrdinalIgnoreCase));
        var byText = choices.Where(choice => AllIn(choice.Text)).ToList();
        var byDescription = choices.Where(choice => !AllIn(choice.Text) && words.All(word =>
            choice.Text.Contains(word, StringComparison.OrdinalIgnoreCase) || (choice.Description?.Contains(word, StringComparison.OrdinalIgnoreCase) ?? false)));
        return [.. byText, .. byDescription];
    }

    private int IndexOf(BlueprintChoice choice)
    {
        for (var i = 0; i < Shown.Count; i++)
        {
            if (ReferenceEquals(Shown[i], choice))
            {
                return i;
            }
        }

        return -1;
    }
}
