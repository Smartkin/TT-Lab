using System;
using System.Collections.Generic;

namespace TT_Lab.ViewModels.Editors.Behaviour.Blueprint;

/// <summary>
/// An entry of a blueprint's context menus, which the canvas's view makes a menu item of: a node's, a pin's, a body's, a wire's, a frame's,
/// a note's and the canvas's own. A null entry of a list is a separator
/// </summary>
internal sealed record BlueprintMenuItem(string Header, Action? Run = null)
{
    public bool IsEnabled { get; init; } = true;

    // Checked or not for an entry that switches something, null for one that doesn't
    public bool? IsChecked { get; init; }

    public string? ToolTip { get; init; }

    public string? Gesture { get; init; }

    public IReadOnlyList<BlueprintMenuItem?>? Children { get; init; }
}
