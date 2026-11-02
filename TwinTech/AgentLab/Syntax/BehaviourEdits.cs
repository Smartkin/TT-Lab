using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using Twinsanity.TwinsanityInterchange.Common.AgentLab;

namespace Twinsanity.AgentLab.Syntax;

/// <summary>
/// A value of a body: in an if body's head (its threshold) or a statement of its own
/// </summary>
public enum BodyValue
{
    /// <summary>
    /// What the condition's result is compared with: an if body's is in its head, an else or completion body's is
    /// <c>threshold = value;</c>
    /// </summary>
    Threshold,

    /// <summary>
    /// <c>window = value;</c>, the time window the event conditions read
    /// </summary>
    Window,

    /// <summary>
    /// <c>weight = value;</c>, what the passing body's result is weighed by, 1 / threshold when it isn't written
    /// </summary>
    Weight
}

/// <summary>
/// A block of a control packet
/// </summary>
public enum PacketBlock
{
    /// <summary>
    /// <c>settings { ... }</c>, how the packet moves the object
    /// </summary>
    Settings,

    /// <summary>
    /// <c>data { ... }</c>, the values the motion reads
    /// </summary>
    Data
}

/// <summary>
/// The edits a behaviour graph's script takes from its blueprint: each takes the <see cref="AgentLabScript"/> of the text as it is and
/// gives the <see cref="ScriptChange"/> making the edit, or throws an <see cref="AgentLabEditException"/> saying why it isn't made.
/// They change only the text they're about: what's around their edits stays as it was, a name or value replaced is that token alone
/// (never the whitespace and comments around it), an element goes with its lines (the comment lines right above it, its trailing comment,
/// and a state its own control packet declared right above it) and the blank lines its neighbours have between them stay. New text is
/// the decompiler's (<see cref="AgentLabFormat"/>), at the indent of its neighbours with the script's end of line, a list sharing its
/// block's lines spread onto lines of its own first. States are named, bodies and commands counted from 0 in their state and body.
/// A change always leaves a script that reads
/// </summary>
public static partial class BehaviourEdits
{
    /// <summary>
    /// Adds a state without bodies after the last state: <c>state Name() { }</c>, <see cref="NewStateName"/> when no name is given
    /// </summary>
    /// <exception cref="AgentLabEditException">The name can't be a state's (<see cref="WhyNotStateName"/>)</exception>
    public static ScriptChange AddState(AgentLabScript script, string actionDefinitionsFile, string name = null)
    {
        var editing = new Editing(script);
        name ??= NewStateName(script, actionDefinitionsFile);
        var reasons = WhyNotStateName(script, name, actionDefinitionsFile);
        if (reasons.Count > 0)
        {
            throw new AgentLabEditException($"A state can't be named {name}: {string.Join("; ", reasons)}");
        }

        editing.EnsureLineBased(e => BehaviourBlock(e.Behaviour));
        var lines = editing.Lines;
        var behaviour = editing.Behaviour;
        var states = StateItems(lines, behaviour);
        var text = AgentLabFormat.Text(new[] { new FormattedLine(0, AgentLabFormat.StateHeader(name, null)), new FormattedLine(0, AgentLabFormat.CloseBrace) },
            IndentFor(lines, states, states.Count, behaviour.OpenBrace), lines.IndentUnit, lines.NewLine);
        var edits = editing.NewEdits();
        Insert(edits, lines, states, states.Count, text, StateSeparators, lines.Of(behaviour.CloseBrace.Start));
        editing.Apply(edits);
        return editing.Finish($"Added state {name}");
    }

    /// <summary>
    /// Copies the state under a new name (<see cref="NewStateName"/> when none is given) after the last state: its lines (the comment lines
    /// right above it, its attributes and bodies) with its name and the <c>execute</c>s going to it replaced, its control packet shared
    /// with it
    /// </summary>
    /// <exception cref="AgentLabEditException">The new name can't be a state's (<see cref="WhyNotStateName"/>)</exception>
    public static ScriptChange CopyState(AgentLabScript script, string state, string actionDefinitionsFile, string newName = null)
    {
        var editing = new Editing(script);
        editing.State(state);
        newName ??= NewStateName(script, actionDefinitionsFile);
        var reasons = WhyNotStateName(script, newName, actionDefinitionsFile);
        if (reasons.Count > 0)
        {
            throw new AgentLabEditException($"A state can't be named {newName}: {string.Join("; ", reasons)}");
        }

        editing.EnsureLineBased(e => BehaviourBlock(e.Behaviour));
        var source = editing.State(state);
        var lines = editing.Lines;
        var item = ItemOf(lines, source.Span);
        // The behaviour takes lines of its own, so a state sharing its lines shares them with a member: it's copied alone at its indent
        var indent = lines.Indent(lines.Of(source.Span.Start));
        var start = item.IsLineBased ? lines.Start(item.First) : source.Span.Start - indent.Length;
        var text = item.IsLineBased ? lines.TextOf(item.First, item.Last) : indent + lines.Text.Substring(source.Span.Start, source.Span.Length) + lines.NewLine;
        // From the last name on, so the places before stay
        var names = source.Bodies.Where(body => body.Execute?.Target == state).Select(body => body.Execute.TargetSpan).Append(source.NameSpan)
            .OrderByDescending(span => span.Start);
        foreach (var name in names)
        {
            text = text[..(name.Start - start)] + newName + text[(name.Start - start + name.Length)..];
        }
        var states = StateItems(lines, editing.Behaviour);
        var edits = editing.NewEdits();
        Insert(edits, lines, states, states.Count, text, StateSeparators, lines.Of(editing.Behaviour.CloseBrace.Start));
        editing.Apply(edits);
        return editing.Finish($"Copied state {state} as {newName}");
    }

    /// <summary>
    /// Takes the state out with its own control packet (unless it's to be kept, a blueprint's packet node), every <c>execute</c> of a body
    /// going to it and a <c>[StartFrom]</c> naming it (the first state starts the behaviour then)
    /// </summary>
    public static ScriptChange RemoveState(AgentLabScript script, string state, bool keepPacket = false)
    {
        var editing = new Editing(script);
        var behaviour = editing.Behaviour;
        var removed = editing.State(state);
        var lines = editing.Lines;
        var items = StateItems(lines, behaviour);
        var item = items[removed.Index];
        if (keepPacket)
        {
            // Its packet declared right above it stays, the blank lines between them are the ones before the state
            item.Top = item.First;
            item.Mid = 0;
        }

        var edits = editing.NewEdits();
        foreach (var attribute in behaviour.Attributes.Where(attribute => attribute.Kind == AttributeKind.StartFrom && attribute.Value == state))
        {
            RemoveAttribute(edits, lines, attribute);
        }

        foreach (var other in behaviour.States.Where(other => other != removed))
        {
            foreach (var body in other.Bodies.Where(body => body.Execute?.Target == state))
            {
                RemoveStatement(edits, lines, body, body.Execute.Span);
            }
        }

        Remove(edits, lines, items, removed.Index);
        editing.Apply(edits);
        // A packet of its own declared elsewhere goes once nothing uses it
        if (!keepPacket && removed.ControlPacket?.Value is { } packet && item.Top == item.First)
        {
            RemoveUnusedPacket(editing, packet);
        }

        return editing.Finish($"Removed state {state}");
    }

    /// <summary>
    /// Renames the state where it's declared, where a body's <c>execute</c> goes to it and where <c>[StartFrom]</c> names it
    /// </summary>
    /// <exception cref="AgentLabEditException">The new name can't be a state's (<see cref="WhyNotStateName"/>)</exception>
    public static ScriptChange RenameState(AgentLabScript script, string state, string newName, string actionDefinitionsFile)
    {
        var editing = new Editing(script);
        var behaviour = editing.Behaviour;
        var renamed = editing.State(state);
        var description = $"Renamed state {state} to {newName}";
        if (newName == state)
        {
            return editing.Finish(description);
        }

        var reasons = WhyNotStateName(script, newName, actionDefinitionsFile, state);
        if (reasons.Count > 0)
        {
            throw new AgentLabEditException($"{state} can't be renamed to {newName}: {string.Join("; ", reasons)}");
        }

        var edits = editing.NewEdits();
        foreach (var attribute in behaviour.Attributes.Where(attribute => attribute.Kind == AttributeKind.StartFrom && attribute.Value == state))
        {
            edits.Replace(attribute.ValueSpan.Value, newName);
        }

        edits.Replace(renamed.NameSpan, newName);
        foreach (var body in behaviour.States.SelectMany(other => other.Bodies).Where(body => body.Execute?.Target == state))
        {
            edits.Replace(body.Execute.TargetSpan, newName);
        }

        editing.Apply(edits);
        return editing.Finish(description, new Dictionary<string, string> { [state] = newName });
    }

    /// <summary>
    /// Makes the state the one the behaviour starts in: <c>[StartFrom]</c>'s state replaced, or the attribute put in as the behaviour's first;
    /// null takes the attribute off, the first state starting the behaviour
    /// </summary>
    public static ScriptChange SetStartState(AgentLabScript script, string state)
    {
        var editing = new Editing(script);
        var behaviour = editing.Behaviour;
        var edits = editing.NewEdits();
        if (state == null)
        {
            foreach (var attribute in behaviour.Attributes.Where(attribute => attribute.Kind == AttributeKind.StartFrom))
            {
                RemoveAttribute(edits, editing.Lines, attribute);
            }

            editing.Apply(edits);
            return editing.Finish("Made the first state the start state");
        }

        editing.State(state);
        if (behaviour.StartFrom != null)
        {
            edits.Replace(behaviour.StartFrom.ValueSpan.Value, state);
        }
        else
        {
            InsertAttribute(edits, editing.Lines, behaviour.Span.Start, AgentLabFormat.StartFromAttribute(state));
        }

        editing.Apply(edits);
        return editing.Finish($"Made {state} the start state");
    }

    /// <summary>
    /// Adds a body without commands to the state: an if body (of the condition, its parameter as it's written or none, &lt; when
    /// inverted, and the threshold as it's written, 0.5 when none is given) or an else body after its last body, a completion body as its
    /// first
    /// </summary>
    /// <exception cref="AgentLabEditException">An if body without a condition, a condition's call or threshold that doesn't read, or a
    /// completion body for a state whose first body runs on completion already</exception>
    public static ScriptChange AddBody(AgentLabScript script, string state, BodyKind kind, string condition = null, string parameter = null, bool isNot = false,
        string threshold = null)
    {
        var editing = new Editing(script);
        var owner = editing.State(state);
        string head;
        switch (kind)
        {
            case BodyKind.If:
                threshold ??= AgentLabFormat.Float(TwinBehaviourCondition.DefaultThreshold);
                CheckCall(condition, parameter);
                CheckValue(threshold, "The threshold");
                head = AgentLabFormat.IfHead(condition, parameter, isNot, threshold);
                break;
            case BodyKind.Else:
                head = AgentLabFormat.ElseHead;
                break;
            case BodyKind.Completion:
                if (HasCompletionBody(owner))
                {
                    throw new AgentLabEditException($"The first body of {state} runs on completion already");
                }

                head = AgentLabFormat.CompletionHead;
                break;
            default:
                throw new ArgumentOutOfRangeException(nameof(kind), kind, "Not a kind of body");
        }

        editing.EnsureLineBased(e => BehaviourBlock(e.Behaviour), e => StateBlock(e.State(state)));
        owner = editing.State(state);
        var lines = editing.Lines;
        var bodies = ItemsOf(lines, owner.Bodies.Select(body => body.Span));
        var index = kind == BodyKind.Completion ? 0 : bodies.Count;
        var text = AgentLabFormat.Text(new[] { new FormattedLine(0, head), new FormattedLine(0, AgentLabFormat.CloseBrace) },
            IndentFor(lines, bodies, index, owner.OpenBrace), lines.IndentUnit, lines.NewLine);
        var edits = editing.NewEdits();
        Insert(edits, lines, bodies, index, text, NoSeparators, lines.Of(owner.CloseBrace.Start));
        editing.Apply(edits);
        return editing.Finish($"Added {Article(kind)} body to {state}");
    }

    /// <summary>
    /// Takes the body out of the state
    /// </summary>
    public static ScriptChange RemoveBody(AgentLabScript script, string state, int body)
    {
        var editing = new Editing(script);
        var owner = editing.State(state);
        BodyAt(owner, body);
        var lines = editing.Lines;
        var edits = editing.NewEdits();
        Remove(edits, lines, ItemsOf(lines, owner.Bodies.Select(b => b.Span)), body);
        editing.Apply(edits);
        return editing.Finish($"Removed body {body} of {state}");
    }

    /// <summary>
    /// Moves the body with its lines to the place it's to have among the state's bodies
    /// </summary>
    /// <exception cref="AgentLabEditException">The state's first body runs on completion, and the move would take it from there or put
    /// another body before it</exception>
    public static ScriptChange MoveBody(AgentLabScript script, string state, int body, int to)
    {
        var editing = new Editing(script);
        var owner = editing.State(state);
        BodyAt(owner, body);
        BodyAt(owner, to);
        var description = $"Moved body {body} of {state} to {to}";
        if (body == to)
        {
            return editing.Finish(description);
        }

        if (HasCompletionBody(owner) && (body == 0 || to == 0))
        {
            throw new AgentLabEditException($"The first body of {state} runs on completion, it stays the first");
        }

        editing.EnsureLineBased(e => BehaviourBlock(e.Behaviour), e => StateBlock(e.State(state)));
        Move(editing, e => e.State(state).Bodies.Select(b => b.Span).ToList(), body, to, e => e.State(state).CloseBrace);
        return editing.Finish(description);
    }

    /// <summary>
    /// Gives the body the head <c>if Condition(parameter) &gt; threshold</c> (&lt; when inverted), the parameter and threshold as they're
    /// written: an if body's condition's name, parameter, comparison and threshold that changed replaced, an else or completion body's
    /// keyword made the head, its <c>threshold = value;</c> taken out
    /// </summary>
    /// <exception cref="AgentLabEditException">The condition's call or the threshold doesn't read</exception>
    public static ScriptChange SetCondition(AgentLabScript script, string state, int body, string condition, string parameter, bool isNot, string threshold)
    {
        var editing = new Editing(script);
        var target = editing.Body(state, body);
        CheckCall(condition, parameter);
        CheckValue(threshold, "The threshold");
        var edits = editing.NewEdits();
        if (target.Kind == BodyKind.If)
        {
            var current = target.Condition;
            if (current.Name != condition)
            {
                edits.Replace(current.NameSpan, condition);
            }

            if ((current.ParameterText ?? string.Empty) != (parameter ?? string.Empty))
            {
                edits.Replace(current.ParameterSpan, parameter ?? string.Empty);
            }

            if (target.IsNot != isNot)
            {
                edits.Replace(target.ComparisonSpan.Value, isNot ? "<" : ">");
            }

            if (target.Threshold.Text != threshold)
            {
                edits.Replace(target.Threshold.ValueSpan, threshold);
            }
        }
        else
        {
            edits.Replace(target.HeadSpan, AgentLabFormat.IfCondition(condition, parameter, isNot, threshold));
            if (target.Threshold?.StatementSpan is { } statement)
            {
                RemoveStatement(edits, editing.Lines, target, statement);
            }
        }

        editing.Apply(edits);
        return editing.Finish($"Changed the condition of body {body} of {state}");
    }

    /// <summary>
    /// Makes the body an else body or the state's completion body (only its first can be): the head made the keyword, an if body's
    /// threshold other than 0.5 written as <c>threshold = value;</c>
    /// </summary>
    /// <exception cref="AgentLabEditException">A completion body that isn't the state's first</exception>
    public static ScriptChange SetBodyKind(AgentLabScript script, string state, int body, BodyKind kind)
    {
        if (kind is not (BodyKind.Else or BodyKind.Completion))
        {
            throw new ArgumentOutOfRangeException(nameof(kind), kind, "A body gets its condition from SetCondition");
        }

        var editing = new Editing(script);
        var target = editing.Body(state, body);
        if (kind == BodyKind.Completion && body != 0)
        {
            throw new AgentLabEditException($"Only the first body of {state} can run on completion");
        }

        var description = $"Made body {body} of {state} {(kind == BodyKind.Else ? "an else body" : "the completion body")}";
        if (target.Kind == kind)
        {
            return editing.Finish(description);
        }

        var threshold = target.Kind == BodyKind.If && !IsDefaultThreshold(target.Threshold.Text) ? target.Threshold.Text : null;
        if (threshold != null)
        {
            editing.EnsureLineBased(e => BehaviourBlock(e.Behaviour), e => StateBlock(e.State(state)), e => BodyBlock(e.Body(state, body)));
            target = editing.Body(state, body);
        }

        var lines = editing.Lines;
        var edits = editing.NewEdits();
        edits.Replace(target.HeadSpan, kind == BodyKind.Else ? AgentLabFormat.ElseKeyword : AgentLabFormat.CompletionKeyword);
        if (threshold != null)
        {
            InsertStatement(edits, lines, target, StatementKind.Threshold, AgentLabFormat.ThresholdStatement(threshold));
        }

        editing.Apply(edits);
        return editing.Finish(description);
    }

    /// <summary>
    /// Sets a value of the body as it's written: an if body's threshold in its head, the other values as statements put in where the
    /// decompiler writes them (threshold, window, weight, restart, then the commands) or replaced; null takes a statement out (the value
    /// what the game's scripts have without it)
    /// </summary>
    /// <exception cref="AgentLabEditException">The value doesn't read, or an if body's threshold taken out</exception>
    public static ScriptChange SetBodyValue(AgentLabScript script, string state, int body, BodyValue value, string text)
    {
        var editing = new Editing(script);
        var target = editing.Body(state, body);
        var what = value.ToString().ToLowerInvariant();
        if (text != null)
        {
            CheckValue(text, $"The {what}");
        }

        var description = text == null ? $"Took the {what} out of body {body} of {state}" : $"Set the {what} of body {body} of {state} to {text}";
        if (value == BodyValue.Threshold && target.Kind == BodyKind.If)
        {
            if (text == null)
            {
                throw new AgentLabEditException("An if body's threshold is in its head, it stays");
            }

            return SetInHead(editing, target.Threshold, text, description);
        }

        var kind = value switch
        {
            BodyValue.Threshold => StatementKind.Threshold,
            BodyValue.Window => StatementKind.Window,
            BodyValue.Weight => StatementKind.Weight,
            _ => throw new ArgumentOutOfRangeException(nameof(value), value, "Not a value of a body")
        };
        var statement = text == null ? null : kind switch
        {
            StatementKind.Threshold => AgentLabFormat.ThresholdStatement(text),
            StatementKind.Window => AgentLabFormat.WindowStatement(text),
            _ => AgentLabFormat.WeightStatement(text)
        };
        return SetStatement(editing, state, body, kind, text, statement, description);
    }

    /// <summary>
    /// Makes a jump of the body to its own state enter it again: <c>restart = true;</c> put in where the decompiler writes it, or taken out
    /// </summary>
    public static ScriptChange SetRestart(AgentLabScript script, string state, int body, bool restart)
    {
        var editing = new Editing(script);
        editing.Body(state, body);
        var description = restart ? $"Made body {body} of {state} restart its state" : $"Made body {body} of {state} not restart its state";
        return SetStatement(editing, state, body, StatementKind.Restart, restart ? "true" : null, restart ? AgentLabFormat.RestartStatement(true) : null, description);
    }

    /// <summary>
    /// Puts commands into the body before its command of the index (after its last for the number of commands), each command on lines
    /// of its own (two written on one line become two), the comments with them kept. A command written over lines keeps them, with
    /// the script's end of line: each line after its first as far past the indent the command goes at as it's past the indent of the
    /// line the command starts on in the text (a string's own line ends stay as they are)
    /// </summary>
    /// <exception cref="AgentLabEditException">The text isn't commands</exception>
    public static ScriptChange InsertCommands(AgentLabScript script, string state, int body, int index, string commands)
    {
        var editing = new Editing(script);
        var target = editing.Body(state, body);
        if (index < 0 || index > target.Commands.Count)
        {
            throw new AgentLabEditException($"Body {body} of {state} has {target.Commands.Count} commands, none go in at {index}");
        }

        var written = CommandLines(commands);
        editing.EnsureLineBased(e => BehaviourBlock(e.Behaviour), e => StateBlock(e.State(state)), e => BodyBlock(e.Body(state, body)));
        target = editing.Body(state, body);
        var lines = editing.Lines;
        var statements = StatementsOf(target);
        var items = ItemsOf(lines, statements.Select(statement => statement.Span));
        var at = StatementIndexOfCommand(statements, index);
        var edits = editing.NewEdits();
        Insert(edits, lines, items, at, Indented(written.Lines, IndentFor(lines, items, at, target.OpenBrace), lines), NoSeparators, lines.Of(target.CloseBrace.Start));
        editing.Apply(edits);
        return editing.Finish($"Added {Count(written.Count, "command")} to body {body} of {state}");
    }

    /// <summary>
    /// Puts commands in the place of the body's command of the index, each on lines of its own the way <see cref="InsertCommands"/>
    /// lays them out
    /// </summary>
    /// <exception cref="AgentLabEditException">The text isn't commands</exception>
    public static ScriptChange ReplaceCommand(AgentLabScript script, string state, int body, int index, string commands)
    {
        var editing = new Editing(script);
        var target = editing.Body(state, body);
        var command = CommandAt(target, state, index);
        var written = CommandLines(commands);
        var description = $"Changed command {index} of body {body} of {state}";
        // A comment would take in what's after the command on its line
        if (written.Lines.Count == 1 && !written.Commented)
        {
            var edits = editing.NewEdits();
            edits.Replace(command.Span, written.Lines[0]);
            editing.Apply(edits);
            return editing.Finish(description);
        }

        editing.EnsureLineBased(e => BehaviourBlock(e.Behaviour), e => StateBlock(e.State(state)), e => BodyBlock(e.Body(state, body)));
        command = editing.Body(state, body).Commands[index];
        var lines = editing.Lines;
        // The first line in the command's place, the others on lines of their own after it; what's after the command on its line stays
        var rest = Indented(written.Lines.Skip(1), lines.Indent(lines.Of(command.Span.Start)), lines);
        var replacement = editing.NewEdits();
        replacement.Replace(command.Span, written.Lines[0] + (rest.Length == 0 ? string.Empty : lines.NewLine + rest[..^lines.NewLine.Length]));
        editing.Apply(replacement);
        return editing.Finish(description);
    }

    /// <summary>
    /// Puts commands in the place of all of the body's commands: the text from its first command to its last (what's between them
    /// included) replaced by the commands, laid out the way <see cref="ReplaceCommand"/> lays them out, so the comment lines above its first
    /// command and what's after its last on its line stay. A body without commands gets them the way <see cref="InsertCommands"/> puts them
    /// in, and a text of no commands takes the body's commands out with their lines (<see cref="RemoveCommand"/>)
    /// </summary>
    /// <exception cref="AgentLabEditException">The text isn't commands</exception>
    public static ScriptChange ReplaceCommands(AgentLabScript script, string state, int body, string commands)
    {
        var editing = new Editing(script);
        var target = editing.Body(state, body);
        // Nothing written is no commands, which no fragment of commands reads as
        var written = commands.Trim().Length == 0 ? (Lines: new List<string>(), Count: 0, Commented: false) : CommandLines(commands);
        var description = $"Changed the commands of body {body} of {state}";
        if (target.Commands.Count == 0)
        {
            return written.Lines.Count == 0 ? editing.Finish(description) : InsertCommands(script, state, body, 0, commands);
        }

        // The grammar has a body's values before its commands and its execute after them: from the first command to the last is commands
        if (written.Lines.Count == 0)
        {
            for (var index = target.Commands.Count - 1; index >= 0; index--)
            {
                var lines = editing.Lines;
                var current = StatementsOf(editing.Body(state, body));
                var removal = editing.NewEdits();
                Remove(removal, lines, ItemsOf(lines, current.Select(statement => statement.Span)), current.FindIndex(statement => statement.Command == index));
                editing.Apply(removal);
            }

            return editing.Finish(description);
        }

        // A comment would take in what's after the commands on their line
        if (written.Lines.Count == 1 && !written.Commented)
        {
            var edits = editing.NewEdits();
            edits.Replace(TextSpan.FromBounds(target.Commands[0].Span.Start, target.Commands[^1].Span.End), written.Lines[0]);
            editing.Apply(edits);
            return editing.Finish(description);
        }

        editing.EnsureLineBased(e => BehaviourBlock(e.Behaviour), e => StateBlock(e.State(state)), e => BodyBlock(e.Body(state, body)));
        var laidOut = editing.Body(state, body).Commands;
        var layout = editing.Lines;
        // The first line in the first command's place, the others on lines of their own after it at its indent
        var rest = Indented(written.Lines.Skip(1), layout.Indent(layout.Of(laidOut[0].Span.Start)), layout);
        var replacement = editing.NewEdits();
        replacement.Replace(TextSpan.FromBounds(laidOut[0].Span.Start, laidOut[^1].Span.End),
            written.Lines[0] + (rest.Length == 0 ? string.Empty : layout.NewLine + rest[..^layout.NewLine.Length]));
        editing.Apply(replacement);
        return editing.Finish(description);
    }

    /// <summary>
    /// Takes the body's command of the index out
    /// </summary>
    public static ScriptChange RemoveCommand(AgentLabScript script, string state, int body, int index)
    {
        var editing = new Editing(script);
        var target = editing.Body(state, body);
        CommandAt(target, state, index);
        var lines = editing.Lines;
        var statements = StatementsOf(target);
        var edits = editing.NewEdits();
        Remove(edits, lines, ItemsOf(lines, statements.Select(statement => statement.Span)), statements.FindIndex(statement => statement.Command == index));
        editing.Apply(edits);
        return editing.Finish($"Removed command {index} of body {body} of {state}");
    }

    /// <summary>
    /// Moves the body's command with its lines to the place it's to have among the body's commands
    /// </summary>
    public static ScriptChange MoveCommand(AgentLabScript script, string state, int body, int index, int to)
    {
        var editing = new Editing(script);
        var target = editing.Body(state, body);
        CommandAt(target, state, index);
        CommandAt(target, state, to);
        var description = $"Moved command {index} of body {body} of {state} to {to}";
        if (index == to)
        {
            return editing.Finish(description);
        }

        editing.EnsureLineBased(e => BehaviourBlock(e.Behaviour), e => StateBlock(e.State(state)), e => BodyBlock(e.Body(state, body)));
        var lines = editing.Lines;
        var statements = StatementsOf(editing.Body(state, body));
        var items = ItemsOf(lines, statements.Select(statement => statement.Span));
        var from = statements.FindIndex(statement => statement.Command == index);
        var moved = items[from];
        var text = lines.TextOf(moved.First, moved.Last);
        var removal = editing.NewEdits();
        Remove(removal, lines, items, from);
        editing.Apply(removal);
        lines = editing.Lines;
        var current = editing.Body(state, body);
        statements = StatementsOf(current);
        var insertion = editing.NewEdits();
        Insert(insertion, lines, ItemsOf(lines, statements.Select(statement => statement.Span)), StatementIndexOfCommand(statements, to), text, NoSeparators,
            lines.Of(current.CloseBrace.Start));
        editing.Apply(insertion);
        return editing.Finish(description);
    }

    /// <summary>
    /// Makes the body go to the state: its <c>execute</c>'s state replaced, or <c>execute State;</c> put in after its last statement; null
    /// takes the execute out
    /// </summary>
    /// <exception cref="AgentLabEditException">The state isn't a name a state can have</exception>
    public static ScriptChange SetExecute(AgentLabScript script, string state, int body, string target)
    {
        var editing = new Editing(script);
        editing.Body(state, body);
        if (target != null && (!AgentLabLexer.IsIdentifier(target) || AgentLabLexer.IsReservedKeyword(target)))
        {
            throw new AgentLabEditException($"{target} isn't a name a state can have");
        }

        var description = target == null ? $"Body {body} of {state} goes nowhere" : $"Body {body} of {state} goes to {target}";
        return SetStatement(editing, state, body, StatementKind.Execute, target, target == null ? null : AgentLabFormat.Execute(target), description);
    }

    /// <summary>
    /// Puts <c>[Interrupting]</c> on the state where the decompiler writes it, or takes it off
    /// </summary>
    public static ScriptChange SetInterrupting(AgentLabScript script, string state, bool interrupting)
    {
        return SetStateFlag(script, state, AttributeKind.Interrupting, interrupting, AgentLabFormat.InterruptingAttribute,
            interrupting ? $"Made {state} interrupting" : $"Made {state} not interrupting");
    }

    /// <summary>
    /// Makes the state run the behaviour as its child: what's in its parentheses replaced by the reference (<see cref="AgentLabFormat.Reference"/>,
    /// nothing for null), the object slot it ran instead taken off. A name or URI: a child written as its number is set by its index
    /// (<see cref="SetChild(AgentLabScript, string, int)"/>)
    /// </summary>
    /// <exception cref="AgentLabEditException">The reference has both quote characters</exception>
    public static ScriptChange SetChild(AgentLabScript script, string state, string child)
    {
        var editing = new Editing(script);
        var owner = editing.State(state);
        string reference;
        try
        {
            reference = child == null ? string.Empty : AgentLabFormat.Reference(child);
        }
        catch (ArgumentException exception)
        {
            throw new AgentLabEditException(exception.Message, exception);
        }

        ReplaceChild(editing, owner, reference);
        return editing.Finish(child == null ? $"Took the child behaviour of {state} away" : $"Made {state} run {child}");
    }

    /// <summary>
    /// Makes the state run the behaviour of the index as its child, written as its number the way the decompiler writes a child nothing
    /// names (<see cref="AgentLabFormat.ChildReference"/>): what's in its parentheses replaced, the object slot it ran instead taken off;
    /// <see cref="AgentLabFormat.NoChild"/> takes the child away
    /// </summary>
    /// <exception cref="AgentLabEditException">The index isn't one a state's child can be, 0 to 32767</exception>
    public static ScriptChange SetChild(AgentLabScript script, string state, int child)
    {
        var editing = new Editing(script);
        var owner = editing.State(state);
        if (child < AgentLabFormat.NoChild || child > AgentLabReferenceSlot.ChildBehaviourMost)
        {
            throw new AgentLabEditException(FormattableString.Invariant(
                $"A state's child behaviour is 0 to {AgentLabReferenceSlot.ChildBehaviourMost} ({AgentLabFormat.NoChild} for none), not {child}"));
        }

        var reference = AgentLabFormat.ChildReference(child, null);
        ReplaceChild(editing, owner, reference ?? string.Empty);
        return editing.Finish(reference == null ? $"Took the child behaviour of {state} away" : $"Made {state} run behaviour {reference}");
    }

    // What's in the state's parentheses replaced by the reference as it's written, the object slot it ran instead taken off
    private static void ReplaceChild(Editing editing, StateSyntax owner, string reference)
    {
        var edits = editing.NewEdits();
        foreach (var attribute in owner.Attributes.Where(attribute => attribute.Kind == AttributeKind.UseObjectSlot))
        {
            RemoveAttribute(edits, editing.Lines, attribute);
        }

        edits.Replace(owner.Child.Span, reference);
        editing.Apply(edits);
    }

    /// <summary>
    /// Makes the state run the object's behaviour slot instead of a child: <c>[UseObjectSlot(slot)]</c> put in where the decompiler writes
    /// it or its slot replaced, the parentheses emptied like the decompiler leaves them; null takes the attribute off
    /// </summary>
    /// <exception cref="AgentLabEditException">The slot isn't a name</exception>
    public static ScriptChange SetObjectSlot(AgentLabScript script, string state, string slot)
    {
        var editing = new Editing(script);
        var owner = editing.State(state);
        if (slot != null && (!AgentLabLexer.IsIdentifier(slot) || AgentLabLexer.IsReservedKeyword(slot)))
        {
            throw new AgentLabEditException($"{slot} isn't an object slot's name");
        }

        var edits = editing.NewEdits();
        var slots = owner.Attributes.Where(attribute => attribute.Kind == AttributeKind.UseObjectSlot).ToList();
        if (slot == null)
        {
            foreach (var attribute in slots)
            {
                RemoveAttribute(edits, editing.Lines, attribute);
            }
        }
        else
        {
            if (slots.Count > 0)
            {
                edits.Replace(slots[^1].ValueSpan.Value, slot);
            }
            else
            {
                InsertStateAttribute(edits, editing.Lines, owner, AttributeKind.UseObjectSlot, AgentLabFormat.ObjectSlotAttribute(slot));
            }

            edits.Replace(owner.Child.Span, string.Empty);
        }

        editing.Apply(edits);
        return editing.Finish(slot == null ? $"Made {state} run no object slot" : $"Made {state} run the object's slot {slot}");
    }

    /// <summary>
    /// Gives the state a control packet: the decompiler's new packet (<see cref="AgentLabFormat.NewControlPacket"/>) declared right above
    /// the state and <c>[ControlPacket(name)]</c>, <see cref="NewControlPacketName(AgentLabScript, string)"/> when no name is given
    /// </summary>
    /// <exception cref="AgentLabEditException">The state has a control packet, or the name can't be a packet's</exception>
    public static ScriptChange AddControlPacket(AgentLabScript script, string state, string name = null)
    {
        var editing = new Editing(script);
        var owner = editing.State(state);
        if (owner.ControlPacket != null)
        {
            throw new AgentLabEditException($"{state} has a control packet, {owner.ControlPacket.Value}");
        }

        name ??= NewControlPacketName(script, state);
        CheckPacketName(editing.Behaviour, name);
        var description = $"Gave {state} the control packet {name}";
        return AddPacket(editing, state, AgentLabFormat.NewControlPacket(name), name, null, description);
    }

    /// <summary>
    /// Takes the state's control packet off: its <c>[ControlPacket]</c>, and the packet's declaration once no other state uses it
    /// </summary>
    /// <exception cref="AgentLabEditException">The state has no control packet</exception>
    public static ScriptChange RemoveControlPacket(AgentLabScript script, string state)
    {
        var editing = new Editing(script);
        var owner = editing.State(state);
        var name = owner.ControlPacket?.Value ?? throw new AgentLabEditException($"{state} has no control packet");
        var lines = editing.Lines;
        var item = StateItems(lines, editing.Behaviour)[owner.Index];
        var edits = editing.NewEdits();
        if (item.Top != item.First)
        {
            // The blank lines on either side of it stay, its state's own and the ones before it
            edits.Replace(lines.Start(item.Top), lines.Start(item.First - item.Mid), string.Empty);
        }

        foreach (var attribute in owner.Attributes.Where(attribute => attribute.Kind == AttributeKind.ControlPacket))
        {
            RemoveAttribute(edits, lines, attribute);
        }

        editing.Apply(edits);
        if (item.Top == item.First)
        {
            RemoveUnusedPacket(editing, name);
        }

        return editing.Finish($"Took the control packet {name} off {state}");
    }

    /// <summary>
    /// Gives the state a copy of the control packet it shares with other states: the declaration copied under a new name
    /// (<see cref="NewControlPacketName(AgentLabScript, string)"/> when none is given) right above the state, its <c>[ControlPacket]</c> naming the copy
    /// </summary>
    /// <exception cref="AgentLabEditException">The state has no packet, no other state uses it, or the name can't be a packet's</exception>
    public static ScriptChange CopyControlPacket(AgentLabScript script, string state, string name = null)
    {
        var editing = new Editing(script);
        var owner = editing.State(state);
        var shared = owner.ControlPacket?.Value ?? throw new AgentLabEditException($"{state} has no control packet");
        var packet = PacketNamed(editing.Behaviour, shared);
        if (packet.UsedBy.Count < 2)
        {
            throw new AgentLabEditException($"Only {state} uses {shared}, it's its own already");
        }

        name ??= NewControlPacketName(script, state);
        CheckPacketName(editing.Behaviour, name);
        return AddPacket(editing, state, null, name, shared, $"Gave {state} a copy of {shared}, {name}");
    }

    /// <summary>
    /// Sets a value of the control packet's settings or data: its value replaced, or <c>Name = value;</c> put in (a setting where the
    /// decompiler writes it, data after the block's last, the block made when the packet has none), null taking the line out
    /// </summary>
    /// <exception cref="AgentLabEditException">The packet isn't declared once, the name isn't one, or the value doesn't read</exception>
    public static ScriptChange SetPacketValue(AgentLabScript script, string packet, PacketBlock block, string name, string value)
    {
        var editing = new Editing(script);
        var declaration = PacketNamed(editing.Behaviour, packet);
        if (!AgentLabLexer.IsIdentifier(name) || AgentLabLexer.IsReservedKeyword(name))
        {
            throw new AgentLabEditException($"{name} isn't a name of a packet's {(block == PacketBlock.Settings ? "settings" : "data")}");
        }

        if (value != null)
        {
            CheckValue(value, $"{name}'s value");
        }

        var description = value == null ? $"Took {name} out of {packet}" : $"Set {name} of {packet} to {value}";
        var values = ValuesOf(declaration, block);
        var existing = values.FirstOrDefault(line => line.Name == name);
        var edits = editing.NewEdits();
        if (existing != null)
        {
            if (value == null)
            {
                var valueLines = editing.Lines;
                Remove(edits, valueLines, ItemsOf(valueLines, values.Select(line => line.Span)), values.ToList().IndexOf(existing));
            }
            else if (existing.ValueText != value)
            {
                edits.Replace(existing.ValueSpan, value);
            }

            editing.Apply(edits);
            return editing.Finish(description);
        }

        if (value == null)
        {
            return editing.Finish(description);
        }

        var line = AgentLabFormat.PacketValue(name, value);
        if ((block == PacketBlock.Settings ? declaration.SettingsBraces : declaration.DataBraces) != null)
        {
            editing.EnsureLineBased(e => BehaviourBlock(e.Behaviour), e => PacketContainer(e.Lines, PacketNamed(e.Behaviour, packet)),
                e => ValuesContainer(PacketNamed(e.Behaviour, packet), block));
            declaration = PacketNamed(editing.Behaviour, packet);
            var lines = editing.Lines;
            values = ValuesOf(declaration, block);
            var items = ItemsOf(lines, values.Select(v => v.Span));
            var index = block == PacketBlock.Settings ? SettingIndex(values, name) : values.Count;
            var close = (block == PacketBlock.Settings ? declaration.SettingsBraces : declaration.DataBraces).Value.End - 1;
            edits = editing.NewEdits();
            Insert(edits, lines, items, index, IndentFor(lines, items, index, new TextSpan(close, 1)) + line + lines.NewLine, NoSeparators, lines.Of(close));
        }
        else
        {
            editing.EnsureLineBased(e => BehaviourBlock(e.Behaviour), e => PacketContainer(e.Lines, PacketNamed(e.Behaviour, packet)));
            declaration = PacketNamed(editing.Behaviour, packet);
            var lines = editing.Lines;
            var blocks = ItemsOf(lines, BlocksOf(lines, declaration));
            var index = block == PacketBlock.Settings ? 0 : blocks.Count;
            var text = AgentLabFormat.Text(new[]
            {
                new FormattedLine(0, block == PacketBlock.Settings ? AgentLabFormat.SettingsHead : AgentLabFormat.DataHead), new FormattedLine(1, line),
                new FormattedLine(0, AgentLabFormat.CloseBrace)
            }, IndentFor(lines, blocks, index, declaration.OpenBrace), lines.IndentUnit, lines.NewLine);
            edits = editing.NewEdits();
            Insert(edits, lines, blocks, index, text, NoSeparators, lines.Of(declaration.CloseBrace.Start));
        }

        editing.Apply(edits);
        return editing.Finish(description);
    }

    /// <summary>
    /// Sets the behaviour's <c>[Priority(n)]</c> (its starter's when it has one): its number replaced or the attribute put in after
    /// <c>[StartFrom]</c>, null taking it off
    /// </summary>
    /// <exception cref="AgentLabEditException">A priority below 0</exception>
    public static ScriptChange SetPriority(AgentLabScript script, int? priority)
    {
        return SetBehaviourPriority(script, AttributeKind.Priority, priority, priority is { } value ? AgentLabFormat.PriorityAttribute(value) : null);
    }

    /// <summary>
    /// Sets the behaviour's <c>[GraphPriority(n)]</c>, the graph's own priority next to its starter's: its number replaced or the attribute
    /// put in after <c>[Priority]</c>, null taking it off
    /// </summary>
    /// <exception cref="AgentLabEditException">A priority below 0</exception>
    public static ScriptChange SetGraphPriority(AgentLabScript script, int? priority)
    {
        return SetBehaviourPriority(script, AttributeKind.GraphPriority, priority, priority is { } value ? AgentLabFormat.GraphPriorityAttribute(value) : null);
    }

    private static ScriptChange SetBehaviourPriority(AgentLabScript script, AttributeKind kind, int? priority, string attribute)
    {
        var editing = new Editing(script);
        if (priority < 0)
        {
            throw new AgentLabEditException("A priority is 0 or more");
        }

        var behaviour = editing.Behaviour;
        var edits = editing.NewEdits();
        var present = behaviour.Attributes.Where(a => a.Kind == kind).ToList();
        var what = kind == AttributeKind.Priority ? "priority" : "graph priority";
        if (priority == null)
        {
            foreach (var existing in present)
            {
                RemoveAttribute(edits, editing.Lines, existing);
            }
        }
        else if (present.Count > 0)
        {
            edits.Replace(present[0].ValueSpan.Value, priority.Value.ToString(CultureInfo.InvariantCulture));
        }
        else
        {
            var lines = editing.Lines;
            var later = behaviour.Attributes.FirstOrDefault(a => BehaviourAttributeOrder(a.Kind) > BehaviourAttributeOrder(kind));
            InsertAttribute(edits, lines, later?.Span.Start ?? BehaviourKeyword(lines, behaviour), attribute);
        }

        editing.Apply(edits);
        return editing.Finish(priority == null ? $"Took the behaviour's {what} off" : $"Set the behaviour's {what} to {priority}");
    }

    // A value or the execute set as a statement of the body: replaced, put in where the decompiler writes it, or taken out for null
    private static ScriptChange SetStatement(Editing editing, string state, int body, StatementKind kind, string value, string statement, string description)
    {
        var target = editing.Body(state, body);
        var existing = kind switch
        {
            StatementKind.Threshold => target.Threshold,
            StatementKind.Window => target.Window,
            StatementKind.Weight => target.Weight,
            StatementKind.Restart => target.Restart,
            _ => null
        };
        var existingSpan = kind == StatementKind.Execute ? target.Execute?.Span : existing?.StatementSpan;
        var edits = editing.NewEdits();
        if (existingSpan is { } span)
        {
            if (value == null)
            {
                RemoveStatement(edits, editing.Lines, target, span);
            }
            else if (kind == StatementKind.Execute)
            {
                edits.Replace(target.Execute.TargetSpan, value);
            }
            else if (existing.Text != value)
            {
                edits.Replace(existing.ValueSpan, value);
            }

            editing.Apply(edits);
            return editing.Finish(description);
        }

        if (value == null)
        {
            return editing.Finish(description);
        }

        editing.EnsureLineBased(e => BehaviourBlock(e.Behaviour), e => StateBlock(e.State(state)), e => BodyBlock(e.Body(state, body)));
        edits = editing.NewEdits();
        InsertStatement(edits, editing.Lines, editing.Body(state, body), kind, statement);
        editing.Apply(edits);
        return editing.Finish(description);
    }

    private static ScriptChange SetInHead(Editing editing, ValueSyntax value, string text, string description)
    {
        if (value.Text != text)
        {
            var edits = editing.NewEdits();
            edits.Replace(value.ValueSpan, text);
            editing.Apply(edits);
        }

        return editing.Finish(description);
    }

    private static ScriptChange SetStateFlag(AgentLabScript script, string state, AttributeKind kind, bool on, string attribute, string description)
    {
        var editing = new Editing(script);
        var owner = editing.State(state);
        var present = owner.Attributes.Where(a => a.Kind == kind).ToList();
        var edits = editing.NewEdits();
        if (on && present.Count == 0)
        {
            InsertStateAttribute(edits, editing.Lines, owner, kind, attribute);
        }
        else if (!on)
        {
            foreach (var existing in present)
            {
                RemoveAttribute(edits, editing.Lines, existing);
            }
        }

        editing.Apply(edits);
        return editing.Finish(description);
    }

    // A state's attribute put in where the decompiler writes it: before the first of the state's attributes that comes after it in its
    // order (packet, slot, interrupting), else before the state's keyword
    private static void InsertStateAttribute(EditList edits, Lines lines, StateSyntax state, AttributeKind kind, string attribute)
    {
        var later = state.Attributes.FirstOrDefault(a => StateAttributeOrder(a.Kind) > StateAttributeOrder(kind));
        InsertAttribute(edits, lines, later?.Span.Start ?? state.HeaderSpan.Start, attribute);
    }

    private static int StateAttributeOrder(AttributeKind kind)
    {
        return kind switch
        {
            AttributeKind.ControlPacket => 0,
            AttributeKind.UseObjectSlot => 1,
            AttributeKind.Interrupting => 2,
            _ => 3
        };
    }

    private static int BehaviourAttributeOrder(AttributeKind kind)
    {
        return kind switch
        {
            AttributeKind.StartFrom => 0,
            AttributeKind.Priority => 1,
            AttributeKind.GraphPriority => 2,
            _ => 3
        };
    }

    // Where the behaviour keyword starts: the behaviour's own start without attributes, else the token before its name
    private static int BehaviourKeyword(Lines lines, BehaviourSyntax behaviour)
    {
        if (behaviour.Attributes.Count == 0)
        {
            return behaviour.Span.Start;
        }

        var start = lines.KeywordBefore(behaviour.NameSpan.Start, AgentLabToken.TokenType.Behaviour);
        return start < 0 ? behaviour.NameSpan.Start : start;
    }

    // A packet's lines (the decompiler's new one, or a copy of the one shared) put right above the state, which names it
    private static ScriptChange AddPacket(Editing editing, string state, IReadOnlyList<FormattedLine> packet, string name, string copyOf, string description)
    {
        editing.EnsureLineBased(e => BehaviourBlock(e.Behaviour));
        var owner = editing.State(state);
        var lines = editing.Lines;
        var indent = lines.Indent(lines.Of(owner.Span.Start));
        var text = packet != null
            ? AgentLabFormat.Text(packet, indent, lines.IndentUnit, lines.NewLine)
            : CopyOfPacket(lines, PacketNamed(editing.Behaviour, copyOf), name, indent);
        var edits = editing.NewEdits();
        InsertAbove(edits, lines, ItemOf(lines, owner.Span), text);
        if (copyOf == null)
        {
            InsertStateAttribute(edits, lines, owner, AttributeKind.ControlPacket, AgentLabFormat.ControlPacketAttribute(name));
        }
        else
        {
            edits.Replace(owner.ControlPacket.ValueSpan.Value, name);
        }

        editing.Apply(edits);
        return editing.Finish(description);
    }

    // The packet's lines under another name, at the indent given
    private static string CopyOfPacket(Lines lines, ControlPacketSyntax packet, string name, string indent)
    {
        var first = lines.Of(packet.Span.Start);
        var last = lines.Of(packet.Span.End - 1);
        var nameStart = packet.NameSpan.Start - lines.Start(first);
        var copy = lines.TextOf(first, last);
        copy = copy.Substring(0, nameStart) + name + copy.Substring(nameStart + packet.NameSpan.Length);
        var oldIndent = lines.Indent(first);
        var text = new StringBuilder();
        foreach (var line in SplitLines(copy))
        {
            text.Append(line.StartsWith(oldIndent, StringComparison.Ordinal) && line.Trim().Length > 0 ? indent + line.Substring(oldIndent.Length) : line);
        }

        return text.ToString();
    }

    // The lines of a text, each with its end of line
    private static IEnumerable<string> SplitLines(string text)
    {
        var start = 0;
        while (start < text.Length)
        {
            var end = text.IndexOf('\n', start);
            end = end < 0 ? text.Length : end + 1;
            yield return text.Substring(start, end - start);
            start = end;
        }
    }

    // The packet of the name taken out when no state uses it any more, as an element among the behaviour's members
    private static void RemoveUnusedPacket(Editing editing, string name)
    {
        var packet = editing.Behaviour.ControlPackets.FirstOrDefault(p => p.Name == name);
        if (packet == null || packet.UsedBy.Count > 0)
        {
            return;
        }

        var members = BehaviourBlock(editing.Behaviour).Members;
        var lines = editing.Lines;
        var edits = editing.NewEdits();
        Remove(edits, lines, ItemsOf(lines, members), members.ToList().IndexOf(packet.Span));
        editing.Apply(edits);
    }

    // Moves the element of the list (found again in the script as it is) with its lines to the place it's to have
    private static void Move(Editing editing, Func<Editing, IReadOnlyList<TextSpan>> list, int index, int to, Func<Editing, TextSpan> closeBrace)
    {
        var lines = editing.Lines;
        var items = ItemsOf(lines, list(editing));
        var moved = items[index];
        var text = lines.TextOf(moved.First, moved.Last);
        var removal = editing.NewEdits();
        Remove(removal, lines, items, index);
        editing.Apply(removal);
        lines = editing.Lines;
        items = ItemsOf(lines, list(editing));
        var insertion = editing.NewEdits();
        Insert(insertion, lines, items, to, text, NoSeparators, lines.Of(closeBrace(editing).Start));
        editing.Apply(insertion);
    }

    private static IReadOnlyList<PacketValueSyntax> ValuesOf(ControlPacketSyntax packet, PacketBlock block)
    {
        return block == PacketBlock.Settings ? packet.Settings : packet.Data;
    }

    // Where a setting goes among the block's: before the first that comes after it in the decompiler's order, a setting it doesn't write
    // last
    private static int SettingIndex(IReadOnlyList<PacketValueSyntax> settings, string name)
    {
        var order = AgentLabFormat.PacketSettings(new TwinBehaviourControlPacket()).Select(setting => setting.Key).ToList();
        int OrderOf(string setting)
        {
            var index = order.IndexOf(setting);
            return index < 0 ? int.MaxValue : index;
        }

        var place = OrderOf(name);
        for (var i = 0; i < settings.Count; i++)
        {
            if (OrderOf(settings[i].Name) > place)
            {
                return i;
            }
        }

        return settings.Count;
    }

    // Where a command of the index goes among the statements: before the command of the index, after the last command for the number of
    // commands, after the values without commands
    private static int StatementIndexOfCommand(List<(StatementKind Kind, TextSpan Span, int Command)> statements, int index)
    {
        var at = statements.FindIndex(statement => statement.Command == index);
        if (at >= 0)
        {
            return at;
        }

        var last = statements.FindLastIndex(statement => statement.Kind == StatementKind.Command);
        return last >= 0 ? last + 1 : statements.FindLastIndex(statement => statement.Kind < StatementKind.Command) + 1;
    }

    // The lines commands written as text become, without the indent they go at: each command on lines of its own with the comment
    // trailing it, the comments on lines of their own kept as lines; how many commands they are, and whether they have a comment
    private static (List<string> Lines, int Count, bool Commented) CommandLines(string commands)
    {
        var fragment = AgentLabFragment.Parse(FragmentKind.Commands, commands);
        if (fragment.Error != null)
        {
            throw new AgentLabEditException($"The commands don't read, {fragment.Error}");
        }

        var tokens = AgentLabLexer.Tokenize(commands);
        var comments = SyntaxModelBuilder.Comments(tokens);
        var lines = new List<string>();
        var next = 0;
        void TakeCommentsBefore(int end)
        {
            for (; next < comments.Count && comments[next].Span.Start < end; next++)
            {
                if (comments[next].IsTrailing && lines.Count > 0)
                {
                    lines[^1] += " " + comments[next].Text;
                }
                else
                {
                    lines.Add(comments[next].Text);
                }
            }
        }

        var token = 0;
        foreach (var command in fragment.Commands)
        {
            TakeCommentsBefore(command.Span.Start);
            while (tokens.Tokens[token].Start < command.Span.Start)
            {
                token++;
            }

            lines.AddRange(CommandTextLines(tokens, token, command.Span.End));
            // The comments between its tokens are in its lines
            for (; next < comments.Count && comments[next].Span.Start < command.Span.End; next++)
            {
            }
        }

        TakeCommentsBefore(commands.Length + 1);
        return (lines, fragment.Commands.Count, comments.Count > 0);
    }

    // A command's lines from its first token through the one ending it: split where a line ends between its tokens (a string's own line
    // ends stay in it), each line after the first indented as far as it's past the indent of the line the command starts on, a line of
    // nothing empty
    private static List<string> CommandTextLines(AgentLabTokenList tokens, int first, int end)
    {
        var text = tokens.Text;
        var start = tokens.Tokens[first].Start;
        var lineStart = start == 0 ? 0 : text.LastIndexOf('\n', start - 1) + 1;
        var indentEnd = lineStart;
        while (indentEnd < start && Lines.IsIndent(text[indentEnd]))
        {
            indentEnd++;
        }

        var commandIndent = text[lineStart..indentEnd];
        var lines = new List<string>();
        var line = new StringBuilder();
        var hasText = false;
        var startsLine = false;
        void Add(ReadOnlySpan<AgentLabTrivia> trivia)
        {
            foreach (var piece in trivia)
            {
                var written = tokens.GetText(piece);
                if (piece.Kind == AgentLabTrivia.TriviaKind.EndOfLine)
                {
                    lines.Add(hasText ? line.ToString() : string.Empty);
                    line.Clear();
                    hasText = false;
                    startsLine = true;
                    continue;
                }

                if (piece.Kind == AgentLabTrivia.TriviaKind.Whitespace && startsLine)
                {
                    written = written.StartsWith(commandIndent, StringComparison.Ordinal) ? written[commandIndent.Length..] : string.Empty;
                }

                line.Append(written);
                hasText |= piece.Kind == AgentLabTrivia.TriviaKind.Comment;
                startsLine = false;
            }
        }

        for (var i = first; tokens.Tokens[i].Start < end; i++)
        {
            if (i > first)
            {
                Add(tokens.TrailingTrivia(i - 1));
                Add(tokens.LeadingTrivia(i));
            }

            line.Append(tokens.GetText(tokens.Tokens[i]));
            hasText = true;
            startsLine = false;
        }

        lines.Add(line.ToString());
        return lines;
    }

    // The lines at the indent, each with the script's end of line, one of nothing without the indent
    private static string Indented(IEnumerable<string> lines, string indent, Lines layout)
    {
        return AgentLabFormat.Text(lines.Select(line => new FormattedLine(0, line)), indent, layout.IndentUnit, layout.NewLine);
    }

    private static void CheckCall(string condition, string parameter)
    {
        if (string.IsNullOrEmpty(condition))
        {
            throw new AgentLabEditException("An if body needs a condition");
        }

        var call = $"{condition}({parameter})";
        var fragment = AgentLabFragment.Parse(FragmentKind.ConditionCall, call);
        if (fragment.Error != null)
        {
            throw new AgentLabEditException($"{call} isn't a condition's call, {fragment.Error}");
        }

        if (HasComment(call))
        {
            throw new AgentLabEditException($"{call} has a comment, it would take in what's after it");
        }
    }

    private static void CheckValue(string value, string what)
    {
        var fragment = AgentLabFragment.Parse(FragmentKind.Factor, value ?? string.Empty);
        if (fragment.Error != null)
        {
            throw new AgentLabEditException($"{what} {value} doesn't read, {fragment.Error}");
        }

        if (HasComment(value))
        {
            throw new AgentLabEditException($"{what} {value} has a comment, it would take in what's after it");
        }
    }

    // A text put in among others' tokens has no comment: it would run to its line's end over them
    private static bool HasComment(string text) => SyntaxModelBuilder.Comments(AgentLabLexer.Tokenize(text)).Count > 0;

    private static bool HasCompletionBody(StateSyntax state)
    {
        return state.Bodies.Count > 0 && state.Bodies[0].Kind == BodyKind.Completion;
    }

    // Whether the threshold is the 0.5 an else or completion body has without a statement
    private static bool IsDefaultThreshold(string threshold)
    {
        return float.TryParse(threshold, NumberStyles.Float, CultureInfo.InvariantCulture, out var value) && value == TwinBehaviourCondition.DefaultThreshold;
    }

    private static string Article(BodyKind kind)
    {
        return kind switch
        {
            BodyKind.If => "an if",
            BodyKind.Else => "an else",
            _ => "a completion"
        };
    }

    private static string Count(int count, string what) => count == 1 ? $"1 {what}" : $"{count} {what}s";
}
