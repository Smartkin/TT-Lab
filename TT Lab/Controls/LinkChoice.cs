using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Linq;
using Avalonia;
using Avalonia.Input;
using TT_Lab.Assets.Replace;
using TT_Lab.ViewModels.Editors.PropertyGraph;

namespace TT_Lab.Controls;

// A row of a tree of links to tick (Replace links, Replace everywhere): a part holding links, ticked when every link under it that can be is,
// or one of the links. A link that can't be ticked says why
internal sealed class LinkChoice : INotifyPropertyChanged
{
    private bool? _isChecked = false;

    public event PropertyChangedEventHandler? PropertyChanged;

    // Ticking or unticking anywhere in the tree, for the pickers to follow
    internal event Action? Ticked;

    public required string Caption { get; init; }
    public string? Target { get; init; }

    // A link of an asset Replace links shows
    public ReplaceableLink? Link { get; init; }

    // A link to what Replace everywhere replaces
    public ReplaceUsage? Usage { get; init; }

    // Why the link can't be ticked, none when it can
    public string? Reason { get; init; }
    public LinkChoice? Parent { get; init; }
    public bool IsExpanded { get; set; } = true;
    public List<LinkChoice> Children { get; } = [];

    public bool IsLink => Link != null || Usage != null;

    // A part can be ticked while a link under it can
    public bool IsEnabled => IsLink ? Reason == null : Children.Any(child => child.IsEnabled);

    // A click on a partly ticked branch unticks it, like any ticked one
    public bool? IsChecked
    {
        get => _isChecked;
        set
        {
            if (!IsEnabled)
            {
                PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(IsChecked)));
                return;
            }

            SetDown(value == true);
            Parent?.FollowChildren();
            Root.Ticked?.Invoke();
        }
    }

    public IEnumerable<LinkChoice> Descendants => Children.SelectMany(child => child.Descendants.Prepend(child));

    // What Shift and a click goes by: the links written the same way (to the same asset, through the same alias)
    private string? Written => Link?.Original.ToString() ?? Usage?.Usage.Location.Text;

    private LinkChoice Root
    {
        get
        {
            var root = this;
            while (root.Parent != null)
            {
                root = root.Parent;
            }

            return root;
        }
    }

    // A link ticked with every link of the tree written the same way that can be ticked, or unticked with them when it's ticked
    internal void TickEveryLinkToTheSame()
    {
        if (!IsLink || !IsEnabled)
        {
            return;
        }

        var isChecked = _isChecked != true;
        var root = Root;
        foreach (var choice in root.Descendants.Where(choice => choice.IsLink && choice.IsEnabled && choice.Written == Written))
        {
            choice.Set(isChecked);
            choice.Parent?.FollowChildren();
        }

        root.Ticked?.Invoke();
    }

    // Shift and a click on a link of a tree: caught tunnelling, before the link's check box or the tree's selection take it
    internal static void TickTheSameOnShiftClick(object? sender, PointerPressedEventArgs e)
    {
        if (!e.KeyModifiers.HasFlag(KeyModifiers.Shift) || !e.GetCurrentPoint(sender as Visual).Properties.IsLeftButtonPressed
            || (e.Source as StyledElement)?.DataContext is not LinkChoice { IsLink: true } choice)
        {
            return;
        }

        e.Handled = true;
        choice.TickEveryLinkToTheSame();
    }

    private void SetDown(bool isChecked)
    {
        Set(isChecked && IsEnabled);
        foreach (var child in Children)
        {
            child.SetDown(isChecked);
        }
    }

    // What can be ticked under it decides
    private void FollowChildren()
    {
        var states = Children.Where(child => child.IsEnabled).Select(child => child._isChecked).Distinct().ToList();
        Set(states.Count == 1 ? states[0] : states.Count == 0 ? false : null);
        Parent?.FollowChildren();
    }

    private void Set(bool? isChecked)
    {
        if (_isChecked == isChecked)
        {
            return;
        }

        _isChecked = isChecked;
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(IsChecked)));
    }
}
