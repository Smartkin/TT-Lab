using TT_Lab.ViewModels.Editors.Descs;

namespace TT_Lab.ViewModels.Editors.Behaviour;

// A behaviour graph's script: its code and its blueprint in the document's side pane, the code alone inline in an inspector
internal record BehaviourEditorDesc : EditorDesc
{
    public override bool ShowsInSidePane => true;

    protected override DocumentNodeViewModel ConstructInternal() => new BehaviourEditorViewModel(Document, Node);
}
