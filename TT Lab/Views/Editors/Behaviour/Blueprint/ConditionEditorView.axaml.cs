using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Threading;
using TT_Lab.ViewModels.Editors.Behaviour.Blueprint;
using Twinsanity.AgentLab.Syntax;

namespace TT_Lab.Views.Editors.Behaviour.Blueprint;

internal partial class ConditionEditorView : UserControl
{
    public ConditionEditorView()
    {
        InitializeComponent();
    }

    // The field opened on, the condition's name of an 'if' body or its threshold, has the focus once the flyout's laid out
    protected override void OnLoaded(RoutedEventArgs e)
    {
        base.OnLoaded(e);
        if (DataContext is not ConditionEditorViewModel editor)
        {
            return;
        }

        var field = editor.Focus switch
        {
            BodyValue.Window => WindowField,
            BodyValue.Weight => WeightField,
            BodyValue.Threshold => ThresholdField,
            _ => editor.IsIf ? NameField : ThresholdField
        };
        Dispatcher.UIThread.Post(field.FocusText);
    }
}
