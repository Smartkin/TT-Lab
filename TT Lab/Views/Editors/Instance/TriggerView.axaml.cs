using System;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Markup.Xaml;
using Avalonia.Markup.Xaml.Templates;
using TT_Lab.ViewModels.Editors.Instance;

namespace TT_Lab.Views.Editors.Instance;

internal partial class TriggerView : BurnBridgeControl<TriggerViewModel>
{
    public TriggerView()
    {
        InitializeComponent();
    }
}