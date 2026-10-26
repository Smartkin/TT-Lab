using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Threading;
using AvaloniaEdit;
using AvaloniaEdit.Document;
using TT_Lab.AgentLab;
using TT_Lab.Assets;
using TT_Lab.Assets.Code;
using Twinsanity.AgentLab;
using Twinsanity.AgentLab.Syntax;

namespace TT_Lab.Tests.Editor;

// A blueprint's fields show a part of a script (a condition, a value, a command line): their completion, hints and navigation are the
// script's at that place, through the text around them (AgentLabTextContext)
public class AgentLabSnippetContextTests
{
    private const string Definitions = "ActionDefinitionsPs2.lab";

    private const string Script =
        "behaviour TEST {\n" +
        "   const Speed = 2.5;\n" +
        "   packet P {\n" +
        "   }\n" +
        "   [ControlPacket(P)]\n" +
        "   state Idle(COM_X) {\n" +
        "      if IsCollidable() > 0.5 {\n" +
        "         window = 0.2;\n" +
        "         DoAnimation({slotCount = 1}, 0.2, 0.0, 0.0, 0.0, {});\n" +
        "         execute Chase;\n" +
        "      }\n" +
        "      else {\n" +
        "         DestroyMe();\n" +
        "         execute Idle;\n" +
        "      }\n" +
        "   }\n" +
        "   state Chase() {\n" +
        "      if FocusActorEquals(CRASH) > 0.5 {\n" +
        "         DestroyMe();\n" +
        "      }\n" +
        "      else {\n" +
        "         execute Idle;\n" +
        "      }\n" +
        "   }\n" +
        "}\n";

    private static readonly string[] BodyKeywords = ["window", "weight", "threshold", "restart", "execute"];

    private static AgentLabScript Parsed => AgentLabScript.Parse(Script, Definitions);

    // A one line editor of a part of the script, the caret where the text has its |
    private sealed class Field : IDisposable
    {
        public Field(AgentLabTextContext context, string text, Func<AgentLabReferenceKind, IEnumerable<AgentLabCompletionItem>>? references = null)
        {
            var caret = text.IndexOf('|');
            Editor = new TextEditor { Document = new TextDocument(text.Replace("|", string.Empty)) };
            Window = new Window { Content = Editor, Width = 800, Height = 200 };
            Window.Show();
            Completion = new AgentLabCodeCompletion(Editor, Definitions, false, references, context);
            Editor.TextArea.Focus();
            Editor.CaretOffset = caret < 0 ? Editor.Document.TextLength : caret;
        }

        public Window Window { get; }
        public TextEditor Editor { get; }
        public AgentLabCodeCompletion Completion { get; }

        public List<string> Suggestions => Completion.CompletionWindow!.CompletionList.CompletionData.Select(data => data.Text).ToList();

        public void Type(string text)
        {
            foreach (var character in text)
            {
                Window.KeyTextInput(character.ToString());
            }
        }

        public void Dispose()
        {
            Completion.Dispose();
            Window.Close();
        }
    }

    [Fact]
    public void ContextsAreTheScriptAroundTheirElement()
    {
        var script = Parsed;
        var idle = script.Behaviour!.FindState("Idle")!;
        var chase = script.Behaviour!.FindState("Chase")!;
        var body = idle.Bodies[0];
        var command = body.Commands[0];

        var context = AgentLabTextContext.Of(script, command);

        Assert.Equal(Script, context.ScriptOf(command.Text));
        Assert.Equal(Script[..command.Span.Start], context.Prefix);
        Assert.Equal(FragmentKind.Commands, context.Kind);
        Assert.Equal(command.Span.Start + 3, context.ToScript(3));
        Assert.Equal((Script, command.Span.Start + 3), context.InScript(command.Text, 3));
        Assert.Equal(3, context.ToEditor(command.Span.Start + 3));
        Assert.Equal(new TextSpan(0, "DoAnimation".Length), context.ToEditor(command.NameSpan, command.Text.Length));
        Assert.Null(context.ToEditor(body.HeadSpan, command.Text.Length));
        Assert.Throws<ArgumentOutOfRangeException>(() => AgentLabTextContext.Around("abc", new TextSpan(2, 2)));

        // Each element's own place, of the kind its fragment is read as
        Assert.Equal(Script, AgentLabTextContext.Of(script, body.Condition!).ScriptOf("IsCollidable()"));
        Assert.Equal(FragmentKind.ConditionCall, AgentLabTextContext.Of(script, body.Condition!).Kind);
        Assert.Equal(Script, AgentLabTextContext.OfParameter(script, chase.Bodies[0].Condition!).ScriptOf("CRASH"));
        Assert.Equal(Script, AgentLabTextContext.Of(script, body.Window!).ScriptOf("0.2"));
        Assert.Equal(Script, AgentLabTextContext.Of(script, idle.Child).ScriptOf("COM_X"));
        Assert.Equal(FragmentKind.BehaviourReference, AgentLabTextContext.Of(script, idle.Child).Kind);
        Assert.Equal(Script, AgentLabTextContext.ForCondition(script, "Idle", 0).ScriptOf("IsCollidable()"));
        Assert.Equal(Script, AgentLabTextContext.ForValue(script, "Idle", 0, BodyValue.Window).ScriptOf("0.2"));
        Assert.Equal(Script, AgentLabTextContext.ForValue(script, "Idle", 0, BodyValue.Threshold).ScriptOf("0.5"));
        Assert.Equal(Script, AgentLabTextContext.OfCommands(script, "Idle", 0).ScriptOf(command.Text));

        // What isn't written yet is where the blueprint's edit of the field's text puts it
        Assert.Equal(BehaviourEdits.InsertCommands(script, "Idle", 0, 1, "DestroyMe();").NewText,
            AgentLabTextContext.ForNewCommand(script, "Idle", 0, 1).ScriptOf("DestroyMe();"));
        Assert.Equal(BehaviourEdits.InsertCommands(script, "Idle", 1, 0, "DestroyMe();").NewText,
            AgentLabTextContext.ForNewCommand(script, "Idle", 1, 0).ScriptOf("DestroyMe();"));
        Assert.Equal(BehaviourEdits.InsertCommands(script, "Chase", 1, 0, "DestroyMe(); DestroyMe();").NewText.Replace("DestroyMe();\n         DestroyMe();", "TWO"),
            AgentLabTextContext.OfCommands(script, "Chase", 1).ScriptOf("TWO"));
        Assert.Equal(BehaviourEdits.SetCondition(script, "Idle", 1, "IsCollidable", null, false, "0.5").NewText,
            AgentLabTextContext.ForCondition(script, "Idle", 1).ScriptOf("IsCollidable()"));
        Assert.Equal(BehaviourEdits.SetBodyValue(script, "Idle", 0, BodyValue.Weight, "4").NewText,
            AgentLabTextContext.ForValue(script, "Idle", 0, BodyValue.Weight).ScriptOf("4"));
        Assert.Equal(BehaviourEdits.SetBodyValue(script, "Chase", 1, BodyValue.Threshold, "0.25").NewText,
            AgentLabTextContext.ForValue(script, "Chase", 1, BodyValue.Threshold).ScriptOf("0.25"));
        Assert.Throws<AgentLabEditException>(() => AgentLabTextContext.ForCondition(script, "Missing", 0));
        Assert.Throws<AgentLabEditException>(() => AgentLabTextContext.ForNewCommand(script, "Idle", 5, 0));
    }

    // At a command's place a body takes its values and execute too, which a field of commands doesn't write
    [AvaloniaFact]
    public void ACommandLineIsCompletedLikeTheScriptWithoutABodysOtherStatements()
    {
        var context = AgentLabTextContext.ForNewCommand(Parsed, "Idle", 0, 1);
        using var field = new Field(context, "");

        field.Window.KeyPressQwerty(PhysicalKey.Space, RawInputModifiers.Control);

        var scripts = AgentLabCompletion.GetCompletions(context.ScriptOf(""), context.ToScript(0), Definitions).Items.Select(item => item.Text).ToList();
        Assert.Contains("execute", scripts);
        Assert.Contains("weight", scripts);
        Assert.Equal(scripts.Where(text => !BodyKeywords.Contains(text)), field.Suggestions);
        Assert.Contains("DestroyMe", field.Suggestions);

        // A word typed from the field's start is the word completed
        field.Window.KeyPressQwerty(PhysicalKey.Escape, RawInputModifiers.None);
        field.Type("Des");
        Assert.Contains("DestroyMe", field.Suggestions);
        Assert.StartsWith("Des", field.Completion.CompletionWindow!.CompletionList.SelectedItem!.Text);
        field.Type("troyM");
        field.Window.KeyPressQwerty(PhysicalKey.Enter, RawInputModifiers.None);
        Assert.Equal("DestroyMe", field.Editor.Text);
    }

    // A context that isn't a field of commands offers what the script does (here a whole body's text)
    [AvaloniaFact]
    public void OnlyCommandsLeaveTheBodysStatementsOut()
    {
        var script = Parsed;
        var body = script.Behaviour!.FindState("Idle")!.Bodies[1];
        var inside = TextSpan.FromBounds(body.OpenBrace.End, body.CloseBrace.Start);
        using var field = new Field(AgentLabTextContext.Around(Script, inside), Script.Substring(inside.Start, inside.Length));
        field.Editor.CaretOffset = 1;

        field.Window.KeyPressQwerty(PhysicalKey.Space, RawInputModifiers.Control);

        Assert.Contains("execute", field.Suggestions);
        Assert.Contains("DestroyMe", field.Suggestions);
    }

    [AvaloniaFact]
    public void ACommandsFieldsLiteralsAndParametersAreTheScripts()
    {
        var script = Parsed;
        var command = script.Behaviour!.FindState("Idle")!.Bodies[0].Commands[0];
        var context = AgentLabTextContext.Of(script, command);

        using (var field = new Field(context, "DoAnimation({|"))
        {
            field.Type("s");
            Assert.Contains("slotCount", field.Suggestions);
        }

        using (var field = new Field(context, "DoAnimation({slotCount = 1}, |"))
        {
            field.Type("P");
            Assert.Contains("Prop", field.Suggestions);
        }

        using (var field = new Field(context, "DoAnimation(1, 2, 3, 4, 5, 6);|"))
        {
            Assert.Null(field.Completion.SignatureWindow);
            field.Editor.CaretOffset = "DoAnimation(1, 2, ".Length;
            Assert.NotNull(field.Completion.SignatureWindow);
            Assert.Equal("Parameter 3 of 6", field.Completion.SignatureWindow!.Provider.CurrentContent);
        }
    }

    [AvaloniaFact]
    public void AConditionsFieldIsCompletedWithConditionsAndShowsItsParameter()
    {
        var script = Parsed;
        // An else body's condition, as it goes in once it's written
        using (var field = new Field(AgentLabTextContext.ForCondition(script, "Idle", 1), ""))
        {
            field.Type("IsCo");
            Assert.Contains("IsCollidable", field.Suggestions);
            Assert.DoesNotContain("DestroyMe", field.Suggestions);
            field.Window.KeyPressQwerty(PhysicalKey.Enter, RawInputModifiers.None);
            Assert.Equal("IsCollidable", field.Editor.Text);
        }

        // A parameter's field is inside its condition's call
        using (var field = new Field(AgentLabTextContext.OfParameter(script, script.Behaviour!.FindState("Chase")!.Bodies[0].Condition!), "CRASH"))
        {
            field.Editor.CaretOffset = 2;
            Assert.NotNull(field.Completion.SignatureWindow);
            Assert.Equal("Parameter 1 of 1", field.Completion.SignatureWindow!.Provider.CurrentContent);
        }
    }

    // The field's word is the script's: an action, a const declared elsewhere in it, an object referred to, a behaviour
    [AvaloniaFact]
    public void HintsOfAFieldAreTheScripts()
    {
        var script = Parsed;
        var idle = script.Behaviour!.FindState("Idle")!;
        var command = idle.Bodies[0].Commands[0];

        Assert.StartsWith("action DoAnimation(", Hover(AgentLabTextContext.Of(script, command), command.Text, 3)!.Title);
        Assert.Equal("const Speed", Hover(AgentLabTextContext.Of(script, idle.Bodies[0].Window!), "Speed", 2)!.Title);
        var reference = Hover(AgentLabTextContext.OfParameter(script, script.Behaviour!.FindState("Chase")!.Bodies[0].Condition!), "CRASH", 2)!;
        Assert.Equal(AgentLabReferenceKind.Object, reference.Reference!.Kind);
        Assert.Equal("CRASH", reference.Reference.Reference);
        Assert.Equal("Runs res://COM_X", Hover(AgentLabTextContext.Of(script, idle.Child), "COM_X", 2, child => $"Runs res://{child.Reference}")!.Description);
        Assert.Null(Hover(AgentLabTextContext.Of(script, command), command.Text, command.Text.Length - 1));

        static AgentLabHover? Hover(AgentLabTextContext context, string text, int offset, Func<AgentLabReference, string>? describe = null)
        {
            var editor = new TextEditor { Document = new TextDocument(text) };
            var window = new Window { Content = editor, Width = 800, Height = 200 };
            window.Show();
            using var hints = new AgentLabHoverHints(editor, Definitions, describe, context);
            var hover = hints.GetHover(offset);
            window.Close();
            return hover;
        }
    }

    [AvaloniaFact]
    public void NavigationOfAFieldGoesWhereTheScriptsWould()
    {
        var script = Parsed;
        var idle = script.Behaviour!.FindState("Idle")!;
        var chase = script.Behaviour!.FindState("Chase")!;
        var target = new ScriptTarget(AgentLabReferenceKind.Behaviour, new BehaviourGraph(), null, 0x10);
        var opened = new List<ScriptTarget>();

        // The behaviour a child's field names opens, by Ctrl+click or F12 like in the code
        using (var field = new Field(AgentLabTextContext.Of(script, idle.Child), "COM_X"))
        {
            using var navigation = new AgentLabNavigation(field.Editor, Definitions, reference => reference.Reference == "COM_X" ? target : null, opened.Add,
                AgentLabTextContext.Of(script, idle.Child));
            field.Editor.CaretOffset = 2;
            field.Window.KeyPressQwerty(PhysicalKey.F12, RawInputModifiers.None);
            Assert.Equal([target], opened);
        }

        // A state declared in the field's text is selected there
        var both = TextSpan.FromBounds(idle.Span.Start, chase.Span.End);
        var text = Script.Substring(both.Start, both.Length);
        var executed = text.IndexOf("execute Chase", StringComparison.Ordinal) + "execute ".Length;
        using (var field = new Field(AgentLabTextContext.Around(Script, both), text))
        {
            using var navigation = new AgentLabNavigation(field.Editor, Definitions, _ => null, _ => { }, AgentLabTextContext.Around(Script, both));
            using var hints = new AgentLabHoverHints(field.Editor, Definitions, null, AgentLabTextContext.Around(Script, both));
            Assert.EndsWith("Ctrl+click or F12 goes to it", hints.GetHover(executed + 1)!.Description);
            Assert.True(navigation.GoToDefinition(executed + 1));
            Assert.Equal((text.IndexOf("state Chase", StringComparison.Ordinal) + "state ".Length, "Chase"), (field.Editor.SelectionStart, field.Editor.SelectedText));
        }

        // One outside it can't be, and the hint doesn't say it can
        var idleText = Script.Substring(idle.Span.Start, idle.Span.Length);
        var idleExecuted = idleText.IndexOf("execute Chase", StringComparison.Ordinal) + "execute ".Length;
        using (var field = new Field(AgentLabTextContext.Around(Script, idle.Span), idleText))
        {
            using var navigation = new AgentLabNavigation(field.Editor, Definitions, _ => null, _ => { }, AgentLabTextContext.Around(Script, idle.Span));
            using var hints = new AgentLabHoverHints(field.Editor, Definitions, null, AgentLabTextContext.Around(Script, idle.Span));
            Assert.False(navigation.GoToDefinition(idleExecuted + 1));
            Assert.Equal(0, field.Editor.SelectionLength);
            Assert.Equal("state Chase", hints.GetHover(idleExecuted + 1)!.Title);
            Assert.DoesNotContain("goes to it", hints.GetHover(idleExecuted + 1)!.Description);
        }

        Dispatcher.UIThread.RunJobs();
    }
}
