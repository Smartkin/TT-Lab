using Avalonia;
using Avalonia.Styling;

namespace TT_Lab.Controls;

/// <summary>
/// TT Lab's look, the ModManager's too: both compile it from Shared/Look (with TtLabLook.axaml, which their App.axaml includes first)
/// </summary>
internal static class TtLabLook
{
    /// <summary>
    /// What the look sets in code, once the application's XAML is loaded: the dark variant, tooltips fitting their windows and dropdowns
    /// keeping their scroll requests to themselves
    /// </summary>
    public static void Apply(Application application)
    {
        application.RequestedThemeVariant = ThemeVariant.Dark;
        ComboBoxDropDowns.KeepScrollRequestsInside();
        application.Styles.Add(ToolTips.FitInWindows());
    }
}
