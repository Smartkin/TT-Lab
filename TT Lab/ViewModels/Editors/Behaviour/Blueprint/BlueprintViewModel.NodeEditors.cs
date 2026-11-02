using System;
using System.Collections.Generic;
using System.Linq;
using TT_Lab.AgentLab;
using TT_Lab.Assets.Code;
using Twinsanity.AgentLab;
using Twinsanity.AgentLab.Syntax;

namespace TT_Lab.ViewModels.Editors.Behaviour.Blueprint;

// The parts of the cards typed in their place (a row's or a card's ScriptFieldViewModel): one at a time, made when a part is clicked or a
// menu asks for it, closed with its row or card and while the script doesn't parse, following the canvas's check of the script; and what
// they, the code editor alike, ask the project of the references the script writes (ScriptReferences, for the graph's asset)
internal sealed partial class BlueprintViewModel
{
    private ScriptFieldViewModel? _editing;

    // What opening what a reference found does, which the tests see: a default particle system in the default chunk's inspector, the rest in
    // its editor
    internal static Action<Assets.IAsset?, ScriptTarget> Open { get; set; } = ScriptTargets.Open;

    // The field typed in its part's place, null for none
    internal ScriptFieldViewModel? EditingField => _editing;

    /// <summary>
    /// Opens a field in its part's place, the one open closed first (what's typed in it committed when it reads, a card's name being typed over
    /// renamed when it can be); none while the script doesn't parse or the field's element isn't there
    /// </summary>
    internal T? OpenEditor<T>(T field) where T : ScriptFieldViewModel
    {
        if (IsReadOnly)
        {
            Notice = ReadOnlyNotice;
            return null;
        }

        CloseEditor(commit: true);
        // A rename made the cards over
        foreach (var card in _cards.Where(card => card.IsRenaming).ToList())
        {
            if (!card.CommitRenaming())
            {
                card.CancelRenaming();
            }
        }

        if (IsReadOnly || !_cards.Contains(field.Card) || (field.Row != null && !field.Card.Rows.Contains(field.Row)) || !field.Open())
        {
            field.Dispose();
            return null;
        }

        _editing = field;
        return field;
    }

    /// <summary>
    /// Closes the field open, what's typed in it committed when told and it reads, dropped otherwise
    /// </summary>
    internal void CloseEditor(bool commit = false)
    {
        if (_editing != null)
        {
            CloseEditor(_editing, commit);
        }
    }

    // A field closing (committed, cancelled, its element gone): its part shown again
    internal void CloseEditor(ScriptFieldViewModel field, bool commit = false)
    {
        if (_editing != field)
        {
            return;
        }

        _editing = null;
        if (commit)
        {
            field.CommitIfItReads();
        }

        field.Closed();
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

    private void RecheckEditor() => _editing?.Recheck();
}
