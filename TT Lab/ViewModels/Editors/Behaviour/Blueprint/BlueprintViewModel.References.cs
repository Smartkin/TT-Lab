using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using TT_Lab.AgentLab;
using TT_Lab.Assets;
using TT_Lab.Assets.Code;
using TT_Lab.Blueprints;
using Twinsanity.AgentLab;
using Twinsanity.AgentLab.Syntax;

namespace TT_Lab.ViewModels.Editors.Behaviour.Blueprint;

// What the reference pins ask the project of the references the script writes (ScriptReferences, for the graph's asset), the code editor
// alike: the searchable list of what a place can refer to, what a reference finds and opening it
internal sealed partial class BlueprintViewModel
{
    // How scripts write a reference place's none and any
    internal const string NoneWord = "none";
    internal const string AnyWord = "any";

    // What opening what a reference found does, which the tests see: a default particle system in the default chunk's inspector, the rest in
    // its editor
    internal static Action<IAsset?, ScriptTarget> Open { get; set; } = ScriptTargets.Open;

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

    /// <summary>
    /// The reference a pin's value is where the script (a loose node's own) writes it, none for a pin of no reference or nothing written
    /// </summary>
    internal AgentLabReference? ReferenceOf(BlueprintPinViewModel pin)
    {
        if (pin.Pin.Type.Kind != BlueprintPinKind.Reference || pin.Pin.Value == null || (pin.Node.Node.Script ?? _graph?.Script) is not { } script)
        {
            return null;
        }

        TextSpan? span = pin.Key.Name == BlueprintGraph.Child
            ? script.Behaviour?.FindState(pin.Node.Title)?.Child is { Reference: not null } child ? child.Span : null
            : pin.Pin.Site is { } site ? ValueSites.SpanOf(script, site) : null;
        return span is { } at ? AgentLabCompletion.GetReference(script.Text, at.Start, Definitions) : null;
    }

    /// <summary>
    /// What the pin's reference finds opened, its editor or a default particle system's place; what finds nothing says why
    /// </summary>
    public void OpenReference(BlueprintPinViewModel pin)
    {
        if (ReferenceOf(pin) is not { } reference)
        {
            return;
        }

        if (FindReference(reference) is { } target)
        {
            OpenTarget(target);
            return;
        }

        Notice = DescribeReference(reference);
    }

    // Whether the pin's reference finds something to open
    internal bool CanOpenReference(BlueprintPinViewModel pin) => ReferenceOf(pin) is { } reference && FindReference(reference) != null;

    /// <summary>
    /// A reference pin's searchable list: its place's none and any, then what the graph can refer to of its kind (a child behaviour: none, then
    /// the behaviours in scope, a name several have by its URI); a pick is one step
    /// </summary>
    public void OpenReferenceChoices(BlueprintPinViewModel pin)
    {
        var choices = new List<BlueprintChoice>();
        AgentLabReferenceKind kind;
        if (pin.Key.Name == BlueprintGraph.Child)
        {
            kind = AgentLabReferenceKind.Behaviour;
            choices.Add(new BlueprintChoice(BlueprintPinViewModel.NothingChoice, "No child behaviour: the state runs its control packet alone", null));
        }
        else if (pin.Pin.Reference is { } spec)
        {
            kind = spec.Kind;
            if (spec.None is { } none)
            {
                choices.Add(new BlueprintChoice(NoneWord, $"The value {Number(none)}: nothing", NoneWord));
            }

            if (spec.Any is { } any)
            {
                choices.Add(new BlueprintChoice(AnyWord, $"The value {Number(any)}: every one", AnyWord));
            }
        }
        else
        {
            return;
        }

        choices.AddRange(GetReferenceSuggestions(kind).Select(item => new BlueprintChoice(item.Text, item.Description, item.InsertText)));
        OpenChoices(new BlueprintChoicesViewModel(pin.Label, choices, choice => SetValue(pin, choice.Value)) { Pin = pin });

        // In hex like the definitions write them
        static string Number(long value) => value >= 0 ? $"0x{value:X}" : value.ToString(CultureInfo.InvariantCulture);
    }

    /// <summary>
    /// The behaviour the state runs as its child opened (a name, a string or a number finding one), what Ctrl+click on it in the code opens
    /// </summary>
    public void OpenChild(BlueprintNodeViewModel state)
    {
        if (state.PinNamed(BlueprintGraph.Child) is { } child)
        {
            OpenReference(child);
        }
    }
}
