using System;
using System.Collections.Generic;
using TT_Lab.AgentLab;
using TT_Lab.Assets.Code;
using Twinsanity.AgentLab;
using Twinsanity.AgentLab.Syntax;

namespace TT_Lab.ViewModels.Editors.Behaviour.Blueprint;

// The node editors a row opens (BodyRowViewModel.EditCondition, EditCommands): one at a time, closed with its row and while the script doesn't
// parse, following the canvas's check of the script; and what they, the code editor alike, ask the project of the references the script
// writes (ScriptReferences, for the graph's asset)
internal sealed partial class BlueprintViewModel
{
    private BodyRowViewModel? _editing;

    // What opening what a reference found does, which the tests see: a default particle system in the default chunk's inspector, the rest in
    // its editor
    internal static Action<Assets.IAsset?, ScriptTarget> Open { get; set; } = ScriptTargets.Open;

    // The row whose editor is open, null for none
    internal BodyRowViewModel? EditingRow => _editing;

    // A row's editor opened: another row's closes, what's typed in it that reads committed
    internal void EditorOpened(BodyRowViewModel row)
    {
        if (_editing != null && _editing != row)
        {
            _editing.CloseEditor(true);
        }

        _editing = row;
    }

    /// <summary>
    /// The canvas's check of the script, when it's of the script's text given
    /// </summary>
    internal AgentLabDiagnostics? DiagnosticsOf(AgentLabScript? script) =>
        script != null && _diagnosedText == script.Text && _session.Diagnostics is { SyntaxError: null } diagnostics ? diagnostics : null;

    /// <summary>
    /// What the graph's script can refer to of a kind, what the code editor suggests
    /// </summary>
    public IReadOnlyList<AgentLabCompletionItem> GetReferenceSuggestions(AgentLabReferenceKind kind) =>
        Asset is { } asset ? ScriptReferences.GetCompletionItems(asset, kind) : [];

    // What a reference finds and where, or why it finds nothing
    public string DescribeReference(AgentLabReference reference) => ScriptReferences.Describe(Asset, reference);

    // What a reference finds, null for nothing
    public ScriptTarget? FindReference(AgentLabReference reference) => ScriptReferences.Find(Asset, reference);

    public void OpenTarget(ScriptTarget target) => Open(Asset, target);

    private void CloseEditor()
    {
        _editing?.CloseEditor(false);
        _editing = null;
    }

    private void RecheckEditor() => _editing?.Editor?.Recheck();
}
