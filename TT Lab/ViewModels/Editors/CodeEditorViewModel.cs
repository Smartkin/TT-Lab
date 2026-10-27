using System;
using System.Collections.Generic;
using System.Linq;
using System.Reactive.Concurrency;
using System.Reactive.Disposables;
using System.Reactive.Disposables.Fluent;
using System.Reactive.Linq;
using ReactiveUI;
using ReactiveUI.SourceGenerators;
using ReactiveUI.Validation.Extensions;
using TT_Lab.Assets;
using TT_Lab.Assets.Code;
using TT_Lab.Assets.Code.Resolvers;
using TT_Lab.Attributes;
using TT_Lab.ViewModels.Editors.Behaviour;
using TT_Lab.ViewModels.Editors.PropertyGraph;
using Twinsanity.AgentLab;
using Twinsanity.AgentLab.Resolvers.Interfaces.Compiler;

namespace TT_Lab.ViewModels.Editors;

internal partial class CodeEditorViewModel(DocumentViewModel document, PropertyNode code, params DocumentNodeViewModel[] dependencies) : DocumentDataViewModel<string>(document, code, dependencies)
{
    private static readonly TimeSpan CheckDelay = TimeSpan.FromMilliseconds(300);

    // The Xbox version's scripts have commands with more arguments, the PS2 version's those the project's engine sources add: the asset's
    // version's definitions, taken again once the project's change
    [Reactive(SetModifier = AccessModifier.Private)]
    private string _actionDefinitionsFile = Project.Project.GetActionDefinitionsFile(document.DocumentModel as IAsset);

    [Reactive]
    private String _code;

    [Reactive(SetModifier = AccessModifier.Private)]
    private AgentLabCompiler.CompilerStatus _codeStatus = new();

    // What the compiler leaves out or can't check (a URI out of the package's scope, a number nothing has): told under the error, never
    // keeping the editor from closing
    [Reactive(SetModifier = AccessModifier.Private)]
    private string _warningText = string.Empty;

    private bool _canClose = true;
    private int _checks;

    public bool IsAgentLabCode => GetEditorParameter(ValidateAgentLabCode, false);

    // A behaviour graph's script in its document's side pane has the document's session of it (its BehaviourEditorViewModel's): checked
    // once per pause there for the code and the blueprint both, the status is its first error, and F2 renames states through it
    internal Func<BehaviourScriptSession?>? SessionSource { get; init; }

    public BehaviourScriptSession? Session => SessionSource?.Invoke();

    // How many times the editor checked the script itself, which the tests count
    internal int Checks => _checks;

    // The asset the code belongs to, whose package tells what the script can name of behaviours, objects, surfaces and particle systems
    public IAsset? Asset => DocumentViewModel.GetOwningAsset(Property) ?? Document.DocumentModel as IAsset;

    // What a reference finds the way the build finds it (ScriptReferences), null for nothing
    public ScriptTarget? FindReference(AgentLabReference reference) => ScriptReferences.Find(Asset, reference);

    public IReadOnlyList<AgentLabCompletionItem> GetReferenceSuggestions(AgentLabReferenceKind kind) => Asset is { } asset ? ScriptReferences.GetCompletionItems(asset, kind) : [];

    // What a reference finds and where, or why it finds nothing, for its hover
    public string DescribeReference(AgentLabReference reference) => ScriptReferences.Describe(Asset, reference);

    // Typing on keeps changing the same step of the document's history, the editor ends it when the caret goes elsewhere
    public void EndTypingStep() => Document.History.CloseStep();

    // Code that can only be a list of commands, which can be empty as well
    public bool IsAgentLabCommandList => GetEditorParameter(AgentLabCommandsOnly, false);

    protected override void ApplyValidationRules(CompositeDisposable disposables)
    {
        base.ApplyValidationRules(disposables);

        if (!IsAgentLabCode)
        {
            return;
        }

        this.ValidationRule(x => x.Code, this.WhenAnyValue(x => x.CodeStatus), status => !status.IsError, FormatError)
            .DisposeWith(FullDeactivationDisposables);

        this.IsValid().Subscribe(x =>
        {
            _canClose = x;
        }).DisposeWith(FullDeactivationDisposables);
    }

    protected override void OnActivated(CompositeDisposable disposables)
    {
        base.OnActivated(disposables);

        RxSchedulers.MainThreadScheduler.Schedule(this, (_, viewModel) =>
        {
            Code = new String(CurrentValue);
            return viewModel.WhenAnyValue(x => x.Code).ObserveOn(RxSchedulers.MainThreadScheduler)
                .Skip(1)
                .Subscribe(code =>
                {
                    SetValueCommand.Execute(code);
                });
        }).DisposeWith(disposables);

        if (!IsAgentLabCode)
        {
            return;
        }

        FollowDefinitions(disposables);
        if (Session is { } session)
        {
            void ShowStatus() => Show(session.Diagnostics);
            session.DiagnosticsChanged += ShowStatus;
            Disposable.Create(() => session.DiagnosticsChanged -= ShowStatus).DisposeWith(disposables);
            if (session.Diagnostics != null)
            {
                ShowStatus();
            }

            return;
        }

        // Checking reads the action definitions every time so it's only done once the typing stops, and again with the project's new ones. The
        // references are looked up like the build looks them up, a resolver per check
        var asset = Asset;
        Func<string, string, AgentLabDiagnostics> check = IsAgentLabCommandList
            ? (code, definitions) => AgentLabCompiler.DiagnoseCommands(code, definitions, References(asset))
            : (code, definitions) => AgentLabCompiler.Diagnose(code, definitions, References(asset));
        this.WhenAnyValue(x => x.Code, x => x.ActionDefinitionsFile)
            .Where(checkedCode => checkedCode.Item1 != null)
            .Throttle(CheckDelay, RxSchedulers.TaskpoolScheduler)
            .Select(checkedCode => Observable.Start(() =>
            {
                System.Threading.Interlocked.Increment(ref _checks);
                return check(checkedCode.Item1, checkedCode.Item2);
            }, RxSchedulers.TaskpoolScheduler))
            .Switch()
            .ObserveOn(RxSchedulers.MainThreadScheduler)
            .Subscribe(Show)
            .DisposeWith(disposables);
    }

    // The first error is the status, which keeps the editor from closing, the warnings are told under it
    private void Show(AgentLabDiagnostics? diagnostics)
    {
        CodeStatus = AgentLabCompiler.CompilerStatus.Of(diagnostics);
        WarningText = FormatWarnings(diagnostics?.Warnings ?? []);
    }

    // The project's definitions of the asset's version while the editor's shown: an engine/agentlab.json changed meanwhile or now
    private void FollowDefinitions(CompositeDisposable disposables)
    {
        void Take() => ActionDefinitionsFile = Project.Project.GetActionDefinitionsFile(Document.DocumentModel as IAsset);

        Take();
        if (Project.ProjectContext.Current is not Project.Project project)
        {
            return;
        }

        var agentLab = project.AgentLab;
        void OnDefinitionsChanged() => RxSchedulers.MainThreadScheduler.Schedule(Take);
        agentLab.DefinitionsChanged += OnDefinitionsChanged;
        Disposable.Create(() => agentLab.DefinitionsChanged -= OnDefinitionsChanged).DisposeWith(disposables);
    }

    private static IReferenceResolver? References(IAsset? asset) => asset == null ? null : new LabReferenceResolver(asset);

    // The document's history and other editors of the value change it from outside the editor
    protected override void OnCurrentValueChanged()
    {
        Code = CurrentValue ?? string.Empty;
    }

    internal override Boolean CanClose()
    {
        return _canClose;
    }

    private static string FormatError(AgentLabCompiler.CompilerStatus status)
    {
        if (!status.IsError)
        {
            return string.Empty;
        }

        return status.Line > 0 ? $"Line {status.Line}, column {status.Column}: {GetErrorText(status)}" : status.Message;
    }

    private const int MostWarningsTold = 3;

    private static string FormatWarnings(IReadOnlyList<AgentLabDiagnostic> warnings)
    {
        var lines = warnings.Take(MostWarningsTold)
            .Select(warning => warning.Line > 0 ? $"Warning, line {warning.Line}, column {warning.Column}: {warning.Message}" : $"Warning: {warning.Message}")
            .ToList();
        if (warnings.Count > MostWarningsTold)
        {
            lines.Add($"And {warnings.Count - MostWarningsTold} more warnings");
        }

        return string.Join("\n", lines);
    }

    // Positioned errors carry the position in their message as well
    private static string GetErrorText(AgentLabCompiler.CompilerStatus status)
    {
        var prefix = $"({status.Line}:{status.Column}) ";
        return status.Message.StartsWith(prefix) ? status.Message[prefix.Length..] : status.Message;
    }

    public const string ValidateAgentLabCode = EditorParams.ValidateAgentLabCode;
    public const string AgentLabCommandsOnly = EditorParams.AgentLabCommandsOnly;
}
